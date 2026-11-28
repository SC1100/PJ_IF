using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Core.Engine;

/// <summary>
/// InterFacer 본 2-Stage 상담 파이프라인 오케스트레이터 (IChatSessionService 정식 구현체).
/// - 초반 계약 미특정 구간: 경량 Stage 0 + IContractCatalogMatcher
/// - 최초 계약 매칭 턴(디테일 ①): 앞선 ContextGathering 누적 유저 발화 전체를 합산해 선매칭 + Stage 1 분석
/// - 본 턴 루프: KeywordTagMatcher + Stage 1 -> C# 결정론적 엔진 -> Stage 2 -> (필요 시 당일 턴 ReadyForBriefing -> mode_final_briefing 즉시 전환, 최대 1회) -> ResponseGuardrail -> 세션 자동 저장
/// </summary>
public sealed class TurnOrchestrator : IChatSessionService
{
    private static readonly Regex IsoDateRegex = new(@"\b(?<y>\d{4})[-./년\s]*(?<m>\d{1,2})[-./월\s]*(?<d>\d{1,2})?", RegexOptions.Compiled);

    private readonly ILlmClient _llmClient;
    private readonly IPolicyRepository _policyRepository;
    private readonly ISessionRepository _sessionRepository;
    private readonly IContractCatalogMatcher _catalogMatcher;
    private readonly ClauseActivationEngine _activationEngine;
    private readonly SheetComposer _sheetComposer;
    private readonly VersionAndRiderScanner _versionAndRiderScanner;
    private readonly SheetRuleEvaluator _ruleEvaluator;
    private readonly PromptBlockComposer _promptComposer;
    private readonly ResponseGuardrail _guardrail;
    private readonly SessionStateMachine _stateMachine;
    private readonly InterFacerSettings _settings;
    private readonly IDiagnosticSink _diagnosticSink;

    private ConsultationSheet _sheet;
    private int _turnCounter;
    private SheetTurnDiff? _lastTurnDiff;

    public ConsultationSheet CurrentSheet => _sheet;
    public string SessionId => _sheet.SessionId;
    public string StateLabel => _sheet.State.ToString();

    public TurnOrchestrator(
        ILlmClient llmClient,
        IPolicyRepository policyRepository,
        ISessionRepository sessionRepository,
        IContractCatalogMatcher catalogMatcher,
        PromptBlockComposer promptComposer,
        ResponseGuardrail guardrail,
        InterFacerSettings settings,
        IDiagnosticSink? diagnosticSink = null,
        ClauseActivationEngine? activationEngine = null,
        SheetComposer? sheetComposer = null,
        VersionAndRiderScanner? versionAndRiderScanner = null,
        SheetRuleEvaluator? ruleEvaluator = null,
        SessionStateMachine? stateMachine = null)
    {
        _llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _policyRepository = policyRepository ?? throw new ArgumentNullException(nameof(policyRepository));
        _sessionRepository = sessionRepository ?? throw new ArgumentNullException(nameof(sessionRepository));
        _catalogMatcher = catalogMatcher ?? throw new ArgumentNullException(nameof(catalogMatcher));
        _promptComposer = promptComposer ?? throw new ArgumentNullException(nameof(promptComposer));
        _guardrail = guardrail ?? throw new ArgumentNullException(nameof(guardrail));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _diagnosticSink = diagnosticSink ?? NullDiagnosticSink.Instance;
        _activationEngine = activationEngine ?? new ClauseActivationEngine();
        _sheetComposer = sheetComposer ?? new SheetComposer();
        _versionAndRiderScanner = versionAndRiderScanner ?? new VersionAndRiderScanner();
        _ruleEvaluator = ruleEvaluator ?? new SheetRuleEvaluator();
        _stateMachine = stateMachine ?? new SessionStateMachine();

        _sheet = ConsultationSheet.CreateNew();
    }

    public string GetOpeningMessage()
    {
        return "안녕하세요! 어떤 부분이 궁금하시고 현재 어떤 상황이신지 편하게 말씀해 주세요.";
    }

    public Task<ChatTurnResponse> ProcessTurnAsync(string userMessage, CancellationToken ct = default)
        => ProcessTurnAsync(userMessage, null, ct);

    public async Task<ChatTurnResponse> ProcessTurnAsync(
        string userMessage,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            throw new ArgumentException("사용자 입력이 비어 있습니다.", nameof(userMessage));
        }

        var trimmedInput = userMessage.Trim();
        var turnNumber = ++_turnCounter;
        var turnStopwatch = Stopwatch.StartNew();
        var beforeTurnSnapshot = SheetTurnSnapshot.Capture(_sheet);

        var previousState = _sheet.State;
        var currentState = _stateMachine.OnUserMessageReceived(_sheet);

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "Input",
            EventType = "UserInputReceived",
            Severity = DiagnosticSeverity.Step,
            Summary = $"사용자 입력 수신 ({trimmedInput.Length}자, 상태: {previousState} -> {currentState})",
            DetailText = trimmedInput
        });

        var isFirstContractMatchTurn = false;
        var analysisUtterance = trimmedInput;

        // =====================================================================
        // Phase A: 계약 미특정 구간 (ContextGathering)
        // =====================================================================
        if (currentState == SessionPhase.ContextGathering)
        {
            var allContracts = _policyRepository.GetAllContracts();
            var accumulatedUtterance = BuildAccumulatedContextGatheringUtterance(trimmedInput);
            var matchResult = _catalogMatcher.Match(trimmedInput, allContracts);
            if (matchResult.Confidence == ContractMatchConfidence.None &&
                !string.Equals(accumulatedUtterance, trimmedInput, StringComparison.Ordinal))
            {
                matchResult = _catalogMatcher.Match(accumulatedUtterance, allContracts);
            }

            EmitContractMatchDiagnostic(turnNumber, matchResult);

            if (matchResult.Confidence == ContractMatchConfidence.ExactMatch && matchResult.ExactContract is not null)
            {
                LockContractForActiveExploration(matchResult.ExactContract);
                isFirstContractMatchTurn = true;
                analysisUtterance = accumulatedUtterance;
            }
            else
            {
                progress?.Report("상황 파악 및 가입 보험 확인 중");
                var stage0Messages = _promptComposer.BuildStage0Messages(_sheet, trimmedInput, allContracts, matchResult);
                var (stage0Dto, stage0Raw) = await _llmClient.CompleteStructuredAsync<Stage0ContextResponseDto>(
                    new LlmCompletionRequest
                    {
                        StageRole = LlmStageRole.Stage0Context,
                        Messages = stage0Messages,
                        RequireJsonObject = true,
                        SessionId = _sheet.SessionId,
                        TurnNumber = turnNumber
                    },
                    dto => string.IsNullOrWhiteSpace(dto.ResponseMessage) &&
                           string.IsNullOrWhiteSpace(dto.ConfirmedContractGroupId) &&
                           string.IsNullOrWhiteSpace(dto.MentionedProductName)
                        ? "계약이 미확정일 때는 responseMessage가 비어 있을 수 없습니다."
                        : null,
                    ct);

                UpdateGoalAndSituation(stage0Dto.DetectedGoalSummary, stage0Dto.SituationSummary);

                // 1순위: Stage 0가 이용자 긍정·확인("아 그거 맞을거야" 등)을 통해 확정한 contractGroupId 화이트리스트 검증
                if (!string.IsNullOrWhiteSpace(stage0Dto.ConfirmedContractGroupId))
                {
                    var confirmedContract = _policyRepository.GetContract(stage0Dto.ConfirmedContractGroupId.Trim());
                    if (confirmedContract is not null)
                    {
                        EmitContractMatchDiagnostic(
                            turnNumber,
                            new ContractMatchResult(
                                ContractMatchConfidence.ExactMatch,
                                confirmedContract,
                                new[]
                                {
                                    new ContractMatchCandidate(
                                        confirmedContract.ContractGroupId,
                                        confirmedContract.Manifest.DisplayName,
                                        stage0Dto.ConfirmedContractGroupId.Trim(),
                                        ContractMatchSource.DisplayName)
                                }),
                            "Stage0 이용자 동의 계약 확정");

                        LockContractForActiveExploration(confirmedContract);
                        isFirstContractMatchTurn = true;
                        analysisUtterance = accumulatedUtterance;
                    }
                }

                // 2순위: Stage 0가 상품명을 추출했다면 카탈로그 재매칭 시도 -> 유일 일치 시 같은 턴에 즉시 본 파이프라인 진입
                if (_sheet.State == SessionPhase.ContextGathering &&
                    !string.IsNullOrWhiteSpace(stage0Dto.MentionedProductName))
                {
                    var fallbackMatch = _catalogMatcher.Match(stage0Dto.MentionedProductName, allContracts);
                    EmitContractMatchDiagnostic(turnNumber, fallbackMatch, "Stage0 추출 상품명 재매칭");

                    if (fallbackMatch.Confidence == ContractMatchConfidence.ExactMatch && fallbackMatch.ExactContract is not null)
                    {
                        LockContractForActiveExploration(fallbackMatch.ExactContract);
                        isFirstContractMatchTurn = true;
                        analysisUtterance = accumulatedUtterance;
                    }
                }

                if (_sheet.State == SessionPhase.ContextGathering)
                {
                    var reply = string.IsNullOrWhiteSpace(stage0Dto.ResponseMessage)
                        ? "말씀해 주신 상황은 잘 이해했습니다. 정확히 확인해 드리기 위해 가입하신 보험 상품명을 알려주실 수 있을까요?"
                        : stage0Dto.ResponseMessage.Trim();

                    CommitTurnMessages(turnNumber, trimmedInput, reply, citedClauseIds: null);
                    await _sessionRepository.SaveAsync(_sheet, ct);
                    turnStopwatch.Stop();

                    _lastTurnDiff = SheetTurnDiff.Compute(beforeTurnSnapshot, _sheet);
                    EmitSheetMirrorDiagnostic(turnNumber, $"사용자 입력: {DiagnosticEventFormatter.TruncatePreview(trimmedInput, 60)}");
                    EmitTurnCompletedDiagnostic(turnNumber, turnStopwatch.ElapsedMilliseconds, stage0Raw, reply);

                    return new ChatTurnResponse
                    {
                        AssistantMessage = reply,
                        SessionId = _sheet.SessionId,
                        StateLabel = StateLabel,
                        ElapsedMs = turnStopwatch.ElapsedMilliseconds,
                        ExtractedThinking = stage0Raw.ExtractedThinking,
                        PromptTokens = stage0Raw.PromptTokens,
                        CompletionTokens = stage0Raw.CompletionTokens
                    };
                }
            }
        }

        // =====================================================================
        // Phase B: 본 2-Stage 상담 파이프라인 (ActiveExploration)
        // =====================================================================
        var contract = _policyRepository.GetContract(_sheet.ContractContext.ContractGroupId ?? string.Empty)
            ?? throw new InvalidOperationException($"매칭된 계약 패키지를 찾을 수 없습니다: '{_sheet.ContractContext.ContractGroupId}'");

        var templates = _policyRepository.GetDomainTemplates(contract.DomainId);
        var version = _policyRepository.ResolveVersion(
            contract.ContractGroupId,
            _sheet.ContractContext.ActiveBaseVersionId,
            _settings.Engine.DefaultBaseVersionStrategy)
            ?? throw new InvalidOperationException($"계약 버전을 찾을 수 없습니다: '{contract.ContractGroupId}'");

        var totalPromptTokens = 0;
        var totalCompletionTokens = 0;
        var hasTokenMetrics = false;

        void AccumulateTokens(LlmCompletionResult res)
        {
            if (res.PromptTokens.HasValue || res.CompletionTokens.HasValue)
            {
                hasTokenMetrics = true;
                totalPromptTokens += res.PromptTokens ?? 0;
                totalCompletionTokens += res.CompletionTokens ?? 0;
            }
        }

        // 1) 0-토큰 C# KeywordTagMatcher 선매칭 (최초 계약 매칭 턴에는 ContextGathering 누적 발화 전체 사용 — 디테일 ①)
        progress?.Report("1/2 상담 내용 분석 중");
        var keywordMatcher = new KeywordTagMatcher(contract.ActiveMenu);
        var lexicalTags = keywordMatcher.MatchUtterance(analysisUtterance);

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "KeywordMatcher",
            EventType = "LexicalTagsMatched",
            Severity = DiagnosticSeverity.Step,
            Summary = $"0-토큰 선매칭 완료 ({lexicalTags.Count}개 태그{(isFirstContractMatchTurn ? ", 초반 누적 발화 합산 적용" : string.Empty)})",
            Metrics = new Dictionary<string, string>
            {
                ["MergedContextGathering"] = isFirstContractMatchTurn ? "true" : "false",
                ["LexicalTags"] = lexicalTags.Count > 0 ? string.Join(", ", lexicalTags) : "(없음)"
            }
        });

        // 2) Stage 1: 경량 분석 및 기존 시트 1차 기입
        var stage1Messages = _promptComposer.BuildStage1Messages(
            _sheet,
            contract,
            analysisUtterance,
            isFirstContractMatchTurn);

        var (stage1Dto, stage1Raw) = await _llmClient.CompleteStructuredAsync<Stage1AnalyzerResponseDto>(
            new LlmCompletionRequest
            {
                StageRole = LlmStageRole.Stage1Analyzer,
                Messages = stage1Messages,
                RequireJsonObject = true,
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber
            },
            customValidator: null,
            ct);

        AccumulateTokens(stage1Raw);
        UpdateGoalAndSituation(stage1Dto.DetectedGoalSummary, stage1Dto.SituationSummary);
        ApplyStage1ContractClues(contract, stage1Dto.DetectedContractClues, turnNumber);

        // 가입시기 확정으로 활성 버전이 변경되었을 수 있으므로 버전 재해석
        version = _policyRepository.ResolveVersion(
            contract.ContractGroupId,
            _sheet.ContractContext.ActiveBaseVersionId,
            _settings.Engine.DefaultBaseVersionStrategy) ?? version;

        var (allowedSemanticTags, droppedSemanticTags) = ActiveMenuWhitelistGuard.FilterAllowedTags(
            stage1Dto.SelectedTagIds ?? Enumerable.Empty<string>(),
            contract.ActiveMenu);

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "Stage1",
            EventType = "Stage1Analyzed",
            Severity = DiagnosticSeverity.Step,
            Summary = $"Stage 1 분석 완료 (허용 태그 {allowedSemanticTags.Count}개, 차단 {droppedSemanticTags.Count}개, 시트 업데이트 {stage1Dto.FieldUpdates.Count}건)",
            Metrics = new Dictionary<string, string>
            {
                ["AllowedTags"] = allowedSemanticTags.Count > 0 ? string.Join(", ", allowedSemanticTags) : "(없음)",
                ["DroppedTags"] = droppedSemanticTags.Count > 0 ? string.Join(", ", droppedSemanticTags) : "(없음)",
                ["FieldUpdates"] = stage1Dto.FieldUpdates.Count.ToString()
            }
        });

        // 3) 중간 C# 결정론적 엔진 (토큰 0원)
        // 먼저 Stage 1의 기존 시트 업데이트를 안전하게 반영하기 위해 DTO 변환
        var stage1FieldInputs = ConvertStage1FieldUpdates(stage1Dto.FieldUpdates);

        var activationResult = _activationEngine.Activate(
            contract,
            version,
            _sheet,
            templates.NormalizationRules.Scoring,
            _settings.Engine,
            lexicalTags,
            allowedSemanticTags);

        var composeResult = _sheetComposer.Compose(_sheet, activationResult.ActiveClauses, templates);
        var scanResult = _versionAndRiderScanner.Scan(contract, _sheet, activationResult.ActiveClauses, _settings.Engine);

        var pass1Directive = _ruleEvaluator.Evaluate(
            _sheet,
            activationResult.ActiveClauses,
            scanResult,
            templates,
            _settings.Engine,
            new SheetEvaluationInput { FieldUpdates = stage1FieldInputs });

        EmitDeterministicEngineDiagnostics(turnNumber, activationResult, composeResult, scanResult, pass1Directive);

        // 4) Stage 2: 신규 조립 시트 기입·판단 및 질문/3축 브리핑 생성
        progress?.Report(pass1Directive.ActionMode == TurnActionMode.FinalBriefing
            ? "2/2 약관 원문 기반 최종 브리핑 작성 중"
            : "2/2 약관 원문 대조 중");

        // 범위 잠금(Scope Lock): Stage 2는 이번 턴에 새로 조립되었거나 여전히 Pending인 항목만 작성 가능
        var scopeLockedFieldIds = _sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Pending ||
                        composeResult.NewlyAddedFieldIds.Contains(f.FieldId, StringComparer.Ordinal))
            .Select(f => f.FieldId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var activeDirective = pass1Directive;
        var (stage2Dto, stage2Raw) = await InvokeStage2Async(
            contract,
            templates,
            activeDirective,
            composeResult.NewlyAddedFieldIds,
            analysisUtterance,
            turnNumber,
            retryGuidance: null,
            ct);
        AccumulateTokens(stage2Raw);

        // Stage 2의 신규 시트 항목 기입 + ExcludesEntireGoal을 C# 엔진(Pass 2)에 반영 및 검증
        var stage2FieldInputs = ConvertStage2FieldUpdates(stage2Dto.NewFieldUpdates, scopeLockedFieldIds);
        var pass2Scan = _versionAndRiderScanner.Scan(contract, _sheet, activationResult.ActiveClauses, _settings.Engine);
        var pass2Directive = _ruleEvaluator.Evaluate(
            _sheet,
            activationResult.ActiveClauses,
            pass2Scan,
            templates,
            _settings.Engine,
            new SheetEvaluationInput
            {
                FieldUpdates = stage2FieldInputs,
                ExcludesEntireGoal = stage2Dto.ExcludesEntireGoal
            });

        // 5) 디테일 ②: mode_questionize 호출 후 ReadyForBriefing / 잔여 Pending 0 / 결격 확정 시
        //    같은 턴 내에 즉시 mode_final_briefing으로 전환 (무한루프 방지를 위해 턴당 최대 1회)
        var finalStage2Dto = stage2Dto;
        var finalStage2Raw = stage2Raw;
        var finalDirective = pass2Directive;

        if (activeDirective.ActionMode == TurnActionMode.AskQuestion)
        {
            var llmRequestedBriefing = string.Equals(stage2Dto.NextAction, Stage2NextActions.ReadyForBriefing, StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(stage2Dto.NextAction, Stage2NextActions.FinalBriefing, StringComparison.OrdinalIgnoreCase);

            if (pass2Directive.ActionMode == TurnActionMode.FinalBriefing)
            {
                // C# 결정론적 엔진이 종료 조건(전 항목 마감 또는 3대 가드 통과 단락 평가)을 확인 -> 즉시 같은 턴 브리핑 전환!
                _diagnosticSink.Emit(new DiagnosticEvent
                {
                    SessionId = _sheet.SessionId,
                    TurnNumber = turnNumber,
                    Stage = "Pipeline",
                    EventType = "ReadyForBriefingTransitioned",
                    Severity = DiagnosticSeverity.Step,
                    Summary = pass2Directive.ShortCircuitExcluded
                        ? "결격 단락 평가 확정 — 동일 턴 내 mode_final_briefing 즉시 전환"
                        : "전 항목 충족 완료 — 동일 턴 내 mode_final_briefing 즉시 전환",
                    Metrics = new Dictionary<string, string>
                    {
                        ["LlmNextAction"] = stage2Dto.NextAction,
                        ["ShortCircuitExcluded"] = pass2Directive.ShortCircuitExcluded ? "true" : "false"
                    }
                });

                progress?.Report("2/2 최종 원문 브리핑 작성 중");
                var (briefingDto, briefingRaw) = await InvokeStage2Async(
                    contract,
                    templates,
                    pass2Directive,
                    Array.Empty<string>(),
                    analysisUtterance,
                    turnNumber,
                    retryGuidance: null,
                    ct);
                AccumulateTokens(briefingRaw);

                finalStage2Dto = briefingDto;
                finalStage2Raw = briefingRaw;
                finalDirective = pass2Directive;
            }
            else if (llmRequestedBriefing || string.IsNullOrWhiteSpace(stage2Dto.ResponseMessage))
            {
                // LLM이 조기 ReadyForBriefing을 요청했으나 C# 단서 보호/미해결 항목 가드가 차단한 경우 -> 1회 재질문 생성
                var blockReason = BuildEarlyBriefingBlockGuidance(pass2Directive);
                _diagnosticSink.Emit(new DiagnosticEvent
                {
                    SessionId = _sheet.SessionId,
                    TurnNumber = turnNumber,
                    Stage = "Pipeline",
                    EventType = "EarlyBriefingBlockedByCSharpGuard",
                    Severity = DiagnosticSeverity.Warning,
                    Summary = "C# 가드가 조기 브리핑 전환을 차단하여 질문 생성으로 보정 호출",
                    DetailText = blockReason
                });

                var (questionDto, questionRaw) = await InvokeStage2Async(
                    contract,
                    templates,
                    pass2Directive,
                    Array.Empty<string>(),
                    analysisUtterance,
                    turnNumber,
                    retryGuidance: blockReason,
                    ct);
                AccumulateTokens(questionRaw);

                finalStage2Dto = questionDto;
                finalStage2Raw = questionRaw;
                finalDirective = pass2Directive;
            }
        }

        // 6) 후검증 가드레일 (원문 ClauseId 실존 검증 + DB 원문/면책 고지 비파괴 결합)
        var isFinalBriefing = finalDirective.ActionMode == TurnActionMode.FinalBriefing;
        var rendered = _guardrail.Apply(finalStage2Dto, finalDirective, version, isFinalBriefing);

        if (isFinalBriefing)
        {
            _stateMachine.OnFinalBriefingCompleted(_sheet);
        }

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "Guardrail",
            EventType = "GuardrailApplied",
            Severity = rendered.DroppedHallucinatedClauseIds.Count > 0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Step,
            Summary = $"가드레일 검증 완료 (FinalBriefing={isFinalBriefing}, 유효 인용 {rendered.ValidatedCitedClauseIds.Count}건, 차단 {rendered.DroppedHallucinatedClauseIds.Count}건)",
            Metrics = new Dictionary<string, string>
            {
                ["SessionState"] = _sheet.State.ToString(),
                ["ValidatedClauseIds"] = rendered.ValidatedCitedClauseIds.Count > 0 ? string.Join(", ", rendered.ValidatedCitedClauseIds) : "(없음)",
                ["DroppedClauseIds"] = rendered.DroppedHallucinatedClauseIds.Count > 0 ? string.Join(", ", rendered.DroppedHallucinatedClauseIds) : "(없음)"
            }
        });

        // 7) 세션 저장 (이어하기 토큰 비대화 방지를 위해 DB 원문 전문 제외, StoredMessage + CitedClauseIds만 저장)
        CommitTurnMessages(
            turnNumber,
            trimmedInput,
            rendered.StoredMessage,
            rendered.ValidatedCitedClauseIds.Count > 0 ? rendered.ValidatedCitedClauseIds.ToList() : null);

        await _sessionRepository.SaveAsync(_sheet, ct);
        turnStopwatch.Stop();

        _lastTurnDiff = SheetTurnDiff.Compute(beforeTurnSnapshot, _sheet);
        EmitSheetSnapshotDiagnostic(turnNumber, finalDirective);
        EmitSheetMirrorDiagnostic(turnNumber, $"사용자 입력: {DiagnosticEventFormatter.TruncatePreview(trimmedInput, 60)}");
        EmitTurnCompletedDiagnostic(turnNumber, turnStopwatch.ElapsedMilliseconds, finalStage2Raw, rendered.StoredMessage);

        return new ChatTurnResponse
        {
            AssistantMessage = rendered.DisplayMessage,
            SessionId = _sheet.SessionId,
            StateLabel = StateLabel,
            ElapsedMs = turnStopwatch.ElapsedMilliseconds,
            ExtractedThinking = finalStage2Raw.ExtractedThinking,
            PromptTokens = hasTokenMetrics ? totalPromptTokens : null,
            CompletionTokens = hasTokenMetrics ? totalCompletionTokens : null
        };
    }

    public void EmitInitialSheetMirror()
    {
        _lastTurnDiff = null;
        EmitSheetMirrorDiagnostic(turnNumber: null, "세션 시작 (초기 상태)");
    }

    public void ResetSession()
    {
        var previousSessionId = _sheet.SessionId;
        _sheet = ConsultationSheet.CreateNew();
        _turnCounter = 0;
        _lastTurnDiff = null;

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            Stage = "Session",
            EventType = "SessionReset",
            Severity = DiagnosticSeverity.Info,
            Summary = "새 상담 세션 초기화 완료",
            Metrics = new Dictionary<string, string>
            {
                ["PreviousSessionId"] = previousSessionId,
                ["NewSessionId"] = _sheet.SessionId
            }
        });

        EmitSheetMirrorDiagnostic(turnNumber: null, "새 상담 세션 초기화 (/new)");
    }

    public async Task<bool> ResumeSessionAsync(string sessionId, CancellationToken ct = default)
    {
        var loaded = await _sessionRepository.LoadAsync(sessionId, ct);
        if (loaded is null)
        {
            return false;
        }

        _sheet = loaded;
        _turnCounter = _sheet.Messages.Count > 0 ? _sheet.Messages.Max(m => m.Turn) : 0;
        _lastTurnDiff = null;

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            Stage = "Session",
            EventType = "SessionResumed",
            Severity = DiagnosticSeverity.Info,
            Summary = $"저장 세션 복원 완료 ({_sheet.SessionId}, 상태: {_sheet.State}, 기존 턴: {_turnCounter})",
            Metrics = new Dictionary<string, string>
            {
                ["Contract"] = _sheet.ContractContext.ContractGroupId ?? "(미확정)",
                ["FieldCount"] = _sheet.Fields.Count.ToString(),
                ["IssueCount"] = _sheet.DetectedIssues.Count.ToString()
            }
        });

        EmitSheetMirrorDiagnostic(turnNumber: null, $"저장 세션 복원 (/resume {_sheet.SessionId})");
        return true;
    }

    public Task<IReadOnlyList<SessionSummary>> ListSavedSessionsAsync(int maxCount = 20, CancellationToken ct = default)
        => _sessionRepository.ListRecentAsync(maxCount, ct);

    public string RenderSheetSummary()
    {
        var diff = _lastTurnDiff;
        static string WrapIfChanged(string text, bool changed) => changed ? $"<{text}>" : text;

        var sb = new StringBuilder();
        sb.AppendLine("================ 현재 상담 시트 요약 ================");
        sb.AppendLine($"  세션 ID   : {_sheet.SessionId}");
        sb.AppendLine($"  현재 상태 : {WrapIfChanged(_sheet.State.ToString(), diff?.StateChanged == true)}");

        var goalText = string.IsNullOrWhiteSpace(_sheet.UserGoal) ? "(파악 중)" : _sheet.UserGoal;
        sb.AppendLine($"  상담 목적 : {WrapIfChanged(goalText, diff?.UserGoalChanged == true)}");

        var situationText = string.IsNullOrWhiteSpace(_sheet.SituationSummary) ? "(파악 중)" : _sheet.SituationSummary;
        sb.AppendLine($"  상황 요약 : {WrapIfChanged(situationText, diff?.SituationSummaryChanged == true)}");

        var contractText = $"{_sheet.ContractContext.ContractGroupId ?? "(미확정)"} (버전: {_sheet.ContractContext.ActiveBaseVersionId ?? "-"}, 상태: {_sheet.ContractContext.VersionResolutionState})";
        sb.AppendLine($"  매칭 계약 : {WrapIfChanged(contractText, diff?.ContractChanged == true)}");

        if (_sheet.ContractContext.RiderStates.Count > 0)
        {
            var riders = string.Join(", ", _sheet.ContractContext.RiderStates.Select(kvp =>
            {
                var entry = $"{kvp.Key}={kvp.Value}";
                return WrapIfChanged(entry, diff?.ChangedRiderKeys.Contains(kvp.Key) == true);
            }));
            sb.AppendLine($"  선택특약  : {riders}");
        }

        var tagsText = _sheet.ActivatedTags.Count > 0
            ? string.Join(", ", _sheet.ActivatedTags.Select(t => WrapIfChanged(t, diff?.AddedTags.Contains(t) == true)))
            : "(없음)";
        sb.AppendLine($"  활성 태그 : {tagsText}");

        var clauseCountText = $"{_sheet.ActivatedClauseIds.Count}개";
        sb.AppendLine($"  활성 조항 : {WrapIfChanged(clauseCountText, diff?.ActivatedClauseCountChanged == true)}");

        var shortCircuitText = _sheet.ShortCircuitExcluded
            ? "확정"
            : (_sheet.ShortCircuitBlockedByProviso ? "단서 보호 차단" : "해당없음");
        sb.AppendLine($"  단락 결격 : {WrapIfChanged(shortCircuitText, diff?.ShortCircuitChanged == true)}");

        sb.AppendLine();
        sb.AppendLine($"[상담 시트 항목 ({_sheet.Fields.Count}개)]");
        if (_sheet.Fields.Count == 0)
        {
            sb.AppendLine("  (아직 조립된 항목이 없습니다)");
        }
        else
        {
            foreach (var f in _sheet.Fields)
            {
                var isNewField = diff?.AddedFieldIds.Contains(f.FieldId) == true;
                if (isNewField)
                {
                    var exclusionTag = f.TriggersExclusion ? " [면책감지]" : string.Empty;
                    sb.AppendLine($"  - <[{f.Status}] {f.Title} ({f.FieldId}){exclusionTag}>");
                }
                else
                {
                    var statusPart = WrapIfChanged($"[{f.Status}]", diff?.StatusChangedFieldIds.Contains(f.FieldId) == true);
                    var exclusionPart = f.TriggersExclusion
                        ? " " + WrapIfChanged("[면책감지]", diff?.ExclusionChangedFieldIds.Contains(f.FieldId) == true)
                        : string.Empty;
                    sb.AppendLine($"  - {statusPart} {f.Title} ({f.FieldId}){exclusionPart}");
                }

                if (!string.IsNullOrWhiteSpace(f.RecordedContent))
                {
                    var contentChanged = isNewField || diff?.ContentChangedFieldIds.Contains(f.FieldId) == true;
                    sb.AppendLine($"      내용: {WrapIfChanged(f.RecordedContent, contentChanged)}");
                }

                if (!string.IsNullOrWhiteSpace(f.ConflictingContent))
                {
                    var conflictChanged = isNewField || diff?.ConflictChangedFieldIds.Contains(f.FieldId) == true;
                    sb.AppendLine($"      충돌: {WrapIfChanged(f.ConflictingContent, conflictChanged)}");
                }
            }
        }

        if (_sheet.DetectedIssues.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"[포착된 실무 쟁점 ({_sheet.DetectedIssues.Count}개)]");
            foreach (var issue in _sheet.DetectedIssues)
            {
                var issueLine = $"{issue.Title} ({issue.IssueId} <- {issue.SourceClauseId})";
                sb.AppendLine($"  - {WrapIfChanged(issueLine, diff?.AddedIssueIds.Contains(issue.IssueId) == true)}");
            }
        }

        sb.AppendLine("=====================================================");
        return sb.ToString().TrimEnd();
    }

    private async Task<(Stage2ReasonerResponseDto Dto, LlmCompletionResult Raw)> InvokeStage2Async(
        ContractPolicyPackage contract,
        DomainMasterTemplates templates,
        TurnDirective directive,
        IReadOnlyList<string> newlyComposedFieldIds,
        string latestUserUtterance,
        int turnNumber,
        string? retryGuidance,
        CancellationToken ct)
    {
        var messages = _promptComposer.BuildStage2Messages(
            _sheet,
            contract,
            templates,
            directive,
            newlyComposedFieldIds,
            latestUserUtterance,
            retryGuidance);

        return await _llmClient.CompleteStructuredAsync<Stage2ReasonerResponseDto>(
            new LlmCompletionRequest
            {
                StageRole = LlmStageRole.Stage2Reasoner,
                Messages = messages,
                RequireJsonObject = true,
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber
            },
            dto =>
            {
                var isReady = string.Equals(dto.NextAction, Stage2NextActions.ReadyForBriefing, StringComparison.OrdinalIgnoreCase);
                if (!isReady && string.IsNullOrWhiteSpace(dto.ResponseMessage))
                {
                    return "nextAction이 ReadyForBriefing이 아닐 때는 responseMessage를 반드시 작성해야 합니다.";
                }

                if (directive.ActionMode == TurnActionMode.FinalBriefing &&
                    string.IsNullOrWhiteSpace(dto.ResponseMessage))
                {
                    return "FinalBriefing 모드에서는 3축 브리핑 본문(responseMessage)이 비어 있을 수 없습니다.";
                }

                return null;
            },
            ct);
    }

    private void LockContractForActiveExploration(ContractPolicyPackage contract)
    {
        ContractCatalogMatcher.InitializeContractContext(
            _sheet,
            contract,
            _settings.Engine.DefaultBaseVersionStrategy);
        _stateMachine.OnContractMatched(_sheet);
    }

    private string BuildAccumulatedContextGatheringUtterance(string currentUserMessage)
    {
        var priorUserMessages = _sheet.Messages
            .Where(m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => m.Content.Trim())
            .ToList();

        if (priorUserMessages.Count == 0)
        {
            return currentUserMessage;
        }

        priorUserMessages.Add(currentUserMessage);
        return string.Join("\n", priorUserMessages);
    }

    private void UpdateGoalAndSituation(string? goalSummary, string? situationSummary)
    {
        if (!string.IsNullOrWhiteSpace(goalSummary))
        {
            _sheet.UserGoal = goalSummary.Trim();
        }

        if (!string.IsNullOrWhiteSpace(situationSummary))
        {
            _sheet.SituationSummary = situationSummary.Trim();
        }
    }

    private void ApplyStage1ContractClues(
        ContractPolicyPackage contract,
        Stage1ContractCluesDto? clues,
        int turnNumber)
    {
        if (clues is null)
        {
            return;
        }

        var changes = new List<string>();

        if (!string.IsNullOrWhiteSpace(clues.MentionedSubscriptionDate))
        {
            var rawDate = clues.MentionedSubscriptionDate.Trim();
            _sheet.ContractContext.ConfirmedSubscriptionDate = rawDate;
            var matchedVersion = MatchVersionByDate(contract, rawDate);
            if (matchedVersion is not null)
            {
                _sheet.ContractContext.ActiveBaseVersionId = matchedVersion.VersionId;
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
                changes.Add($"SubscriptionDate={rawDate} -> Version={matchedVersion.VersionId}");
            }
            else if (contract.Manifest.Versions.Count <= 1)
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
                changes.Add($"SubscriptionDate={rawDate} (단일버전 유지)");
            }
            else
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
                changes.Add($"SubscriptionDate={rawDate} -> Ambiguous");
            }
        }
        else if (clues.IsSubscriptionDateUnknown &&
                 _sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved)
        {
            _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
            changes.Add("VersionResolutionState=Ambiguous(가입시기 모름)");
        }

        if (clues.RiderUpdates is { Count: > 0 })
        {
            foreach (var ru in clues.RiderUpdates)
            {
                if (string.IsNullOrWhiteSpace(ru.ScopeId) ||
                    !contract.ScopesById.TryGetValue(ru.ScopeId.Trim(), out var scope) ||
                    scope.IsMandatory)
                {
                    continue;
                }

                if (Enum.TryParse<RiderSubscriptionState>(ru.State?.Trim(), ignoreCase: true, out var parsedState) &&
                    parsedState != RiderSubscriptionState.Unasked)
                {
                    _sheet.ContractContext.RiderStates[scope.ScopeId] = parsedState;
                    changes.Add($"Rider[{scope.ScopeId}]={parsedState}");
                }
            }
        }

        if (changes.Count > 0)
        {
            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "ContractContext",
                EventType = "ContractCluesApplied",
                Severity = DiagnosticSeverity.Step,
                Summary = $"계약 단서 반영 완료 ({string.Join(", ", changes)})"
            });
        }
    }

    private static PolicyVersionEntry? MatchVersionByDate(ContractPolicyPackage contract, string rawDateText)
    {
        var match = IsoDateRegex.Match(rawDateText);
        if (!match.Success)
        {
            return null;
        }

        var year = int.Parse(match.Groups["y"].Value);
        var month = int.Parse(match.Groups["m"].Value);
        var day = match.Groups["d"].Success && int.TryParse(match.Groups["d"].Value, out var d) ? d : 1;

        if (!DateOnly.TryParse($"{year:D4}-{month:D2}-{Math.Clamp(day, 1, 28):D2}", out var parsedDate))
        {
            return null;
        }

        foreach (var v in contract.Manifest.Versions.OrderByDescending(v => v.EffectiveFrom, StringComparer.Ordinal))
        {
            var fromOk = DateOnly.TryParse(v.EffectiveFrom, out var fromDate) && parsedDate >= fromDate;
            var toOk = string.IsNullOrWhiteSpace(v.EffectiveTo) ||
                       (DateOnly.TryParse(v.EffectiveTo, out var toDate) && parsedDate <= toDate);

            if (fromOk && toOk && contract.VersionsById.ContainsKey(v.VersionId))
            {
                return v;
            }
        }

        return null;
    }

    private static List<SheetFieldUpdateInput> ConvertStage1FieldUpdates(List<Stage1FieldUpdateDto>? updates)
    {
        var result = new List<SheetFieldUpdateInput>();
        if (updates is null)
        {
            return result;
        }

        foreach (var u in updates)
        {
            if (string.IsNullOrWhiteSpace(u.FieldId) ||
                !Enum.TryParse<SheetFieldStatus>(u.Status?.Trim(), ignoreCase: true, out var status))
            {
                continue;
            }

            result.Add(new SheetFieldUpdateInput
            {
                FieldId = u.FieldId.Trim(),
                Status = status,
                RecordedContent = u.RecordedContent,
                ConflictingContent = u.ConflictingContent
            });
        }

        return result;
    }

    private static List<SheetFieldUpdateInput> ConvertStage2FieldUpdates(
        List<Stage2FieldUpdateDto>? updates,
        IReadOnlyList<string> allowedScopeLockedFieldIds)
    {
        var result = new List<SheetFieldUpdateInput>();
        if (updates is null || updates.Count == 0)
        {
            return result;
        }

        var allowedSet = new HashSet<string>(allowedScopeLockedFieldIds, StringComparer.Ordinal);
        foreach (var u in updates)
        {
            var fieldId = u.FieldId?.Trim();
            if (string.IsNullOrWhiteSpace(fieldId) || !allowedSet.Contains(fieldId))
            {
                continue;
            }

            if (!Enum.TryParse<SheetFieldStatus>(u.Status?.Trim(), ignoreCase: true, out var status) ||
                status == SheetFieldStatus.Conflict)
            {
                continue;
            }

            result.Add(new SheetFieldUpdateInput
            {
                FieldId = fieldId,
                Status = status,
                RecordedContent = u.RecordedContent,
                TriggersExclusion = u.TriggersExclusion,
                TriggeredExclusionClauseIds = u.TriggeredExclusionClauseIds
            });
        }

        return result;
    }

    private static string BuildEarlyBriefingBlockGuidance(TurnDirective directive)
    {
        var reasons = new List<string>();
        if (directive.ShortCircuitBlockedByProviso)
        {
            reasons.Add("단서('다만, ~는 보상') 포함 면책 조항(ConditionalWithException)이므로 예외 요건 항목이 확정되기 전에 조기 브리핑으로 종료할 수 없습니다.");
        }

        if (directive.RequireVersionResolution)
        {
            reasons.Add($"가입시기 확인이 필요합니다(경계일: {string.Join(", ", directive.PendingBoundaryDates)}).");
        }

        if (directive.RequireRiderResolution)
        {
            reasons.Add($"선택특약 가입 여부 확인이 필요합니다({string.Join(", ", directive.PendingRiderScopeIds)}).");
        }

        if (directive.PendingFieldIds.Count > 0)
        {
            reasons.Add($"아직 미작성(Pending) 항목이 남아 있습니다({string.Join(", ", directive.PendingFieldIds)}).");
        }

        if (reasons.Count == 0)
        {
            reasons.Add("아직 구체적인 진료·증상 사실이 파악되지 않아 약관 조항과 상담 시트가 조립되지 않았습니다. 어떤 증상이나 진단으로 어떤 진료를 받으셨는지 먼저 질문해 주세요.");
        }

        return string.Join(" ", reasons) + " nextAction을 AskQuestion으로 설정하고 필요한 1~2개의 일상 경험 질문을 작성해 주세요.";
    }

    private void CommitTurnMessages(
        int turnNumber,
        string userMessage,
        string storedAssistantMessage,
        List<string>? citedClauseIds)
    {
        var now = DateTimeOffset.Now;
        _sheet.Messages.Add(new TurnMessage
        {
            Turn = turnNumber,
            Role = "user",
            Content = userMessage,
            Timestamp = now
        });

        _sheet.Messages.Add(new TurnMessage
        {
            Turn = turnNumber,
            Role = "assistant",
            Content = storedAssistantMessage,
            CitedClauseIds = citedClauseIds,
            Timestamp = now
        });
    }

    private void EmitContractMatchDiagnostic(int turnNumber, ContractMatchResult matchResult, string? label = null)
    {
        var prefix = string.IsNullOrWhiteSpace(label) ? "계약 매칭" : label;
        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "ContractMatch",
            EventType = "ContractMatchEvaluated",
            Severity = DiagnosticSeverity.Step,
            Summary = $"{prefix}: {matchResult.Confidence}" +
                      (matchResult.ExactContract is not null ? $" ({matchResult.ExactContract.Manifest.DisplayName})" : string.Empty),
            Metrics = new Dictionary<string, string>
            {
                ["Confidence"] = matchResult.Confidence.ToString(),
                ["Candidates"] = matchResult.Candidates.Count > 0
                    ? string.Join(", ", matchResult.Candidates.Select(c => $"{c.DisplayName}({c.MatchSource}:{c.MatchedTerm})"))
                    : "(없음)"
            }
        });
    }

    private void EmitDeterministicEngineDiagnostics(
        int turnNumber,
        ClauseActivationResult activation,
        SheetComposeResult compose,
        VersionAndRiderScanResult scan,
        TurnDirective directive)
    {
        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "DetEngine",
            EventType = "DeterministicEngineEvaluated",
            Severity = DiagnosticSeverity.Step,
            Summary = $"C# 엔진 완료 (조항 {activation.ActiveClauses.Count}개 ON, 신규 시트항목 {compose.NewlyAddedFieldIds.Count}개, Action={directive.ActionMode})",
            Metrics = new Dictionary<string, string>
            {
                ["CumulativeTags"] = string.Join(", ", activation.CumulativeTags),
                ["ActiveClauses"] = string.Join(", ", activation.ActiveClauses.Select(c =>
                    $"{c.Clause.ClauseId}({c.Clause.ClauseRole}:{c.ActivationScore}{(c.IsStickyPinned ? ",Pin" : string.Empty)})")),
                ["NewlyComposedFields"] = compose.NewlyAddedFieldIds.Count > 0 ? string.Join(", ", compose.NewlyAddedFieldIds) : "(없음)",
                ["PendingFields"] = directive.PendingFieldIds.Count > 0 ? string.Join(", ", directive.PendingFieldIds) : "(없음)",
                ["ConflictFields"] = directive.ConflictFieldIds.Count > 0 ? string.Join(", ", directive.ConflictFieldIds) : "(없음)",
                ["RequireVersion"] = scan.RequireVersionResolution ? string.Join(",", scan.PendingBoundaryDates) : "false",
                ["RequireRider"] = scan.RequireRiderResolution ? string.Join(",", scan.PendingRiderScopeIds) : "false",
                ["DetectedIssues"] = _sheet.DetectedIssues.Count > 0 ? string.Join(", ", _sheet.DetectedIssues.Select(i => i.IssueId)) : "(없음)",
                ["ShortCircuit"] = directive.ShortCircuitExcluded ? "true" : (directive.ShortCircuitBlockedByProviso ? "blocked_by_proviso" : "false"),
                ["ActionMode"] = directive.ActionMode.ToString()
            }
        });
    }

    private void EmitSheetSnapshotDiagnostic(int turnNumber, TurnDirective directive)
    {
        var filled = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Filled);
        var pending = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Pending);
        var unknown = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Unknown);
        var na = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.NotApplicable);
        var conflict = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Conflict);

        var sb = new StringBuilder();
        sb.AppendLine($"계약: {_sheet.ContractContext.ContractGroupId ?? "(미확정)"} | 버전: {_sheet.ContractContext.ActiveBaseVersionId ?? "-"} ({_sheet.ContractContext.VersionResolutionState}) | 상태: {_sheet.State}");

        if (_sheet.ContractContext.RiderStates.Count > 0)
        {
            var riders = string.Join(", ", _sheet.ContractContext.RiderStates.Select(kvp => $"{kvp.Key}={kvp.Value}"));
            sb.AppendLine($"특약: {riders}");
        }

        sb.AppendLine($"시트 항목 ({_sheet.Fields.Count}개):");
        if (_sheet.Fields.Count == 0)
        {
            sb.AppendLine("  (조립된 항목 없음)");
        }
        else
        {
            foreach (var f in _sheet.Fields)
            {
                var statusLabel = $"[{f.Status}]".PadRight(15);
                var exclusionBadge = f.TriggersExclusion ? " [면책감지]" : string.Empty;
                var contentText = !string.IsNullOrWhiteSpace(f.RecordedContent)
                    ? DiagnosticEventFormatter.TruncatePreview(f.RecordedContent, 120)
                    : "(미작성)";
                sb.AppendLine($"  {statusLabel} {f.FieldId} | {f.Title}{exclusionBadge}");
                sb.AppendLine($"                  -> {contentText}");
                if (!string.IsNullOrWhiteSpace(f.ConflictingContent))
                {
                    sb.AppendLine($"                  -> [충돌] {DiagnosticEventFormatter.TruncatePreview(f.ConflictingContent, 120)}");
                }
            }
        }

        if (directive.ActiveClauses.Count > 0)
        {
            sb.AppendLine($"활성 조항 ({directive.ActiveClauses.Count}개, 논리 정렬 순):");
            foreach (var c in directive.ActiveClauses)
            {
                var flags = new List<string> { c.Clause.ClauseRole, $"score={c.ActivationScore}" };
                if (c.IsStickyPinned) flags.Add("Pin");
                if (c.IsLinked) flags.Add("Link");
                if (!string.Equals(c.Bookmark.ExclusionMode, ExclusionModes.None, StringComparison.OrdinalIgnoreCase))
                {
                    flags.Add($"{c.Bookmark.ExclusionMode}/{c.Bookmark.EffectiveExclusionScope}");
                }

                sb.AppendLine($"  - {c.Clause.ClauseId} ({string.Join(", ", flags)}) : {c.Clause.ArticleTitle}");
            }
        }

        if (_sheet.DetectedIssues.Count > 0)
        {
            sb.AppendLine($"포착 쟁점 ({_sheet.DetectedIssues.Count}개):");
            foreach (var issue in _sheet.DetectedIssues)
            {
                sb.AppendLine($"  - {issue.IssueId} ({issue.SourceClauseId}) : {issue.Title}");
            }
        }

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "Sheet",
            EventType = "SheetSnapshot",
            Severity = DiagnosticSeverity.Info,
            Summary = $"상담 시트 스냅샷 (총 {_sheet.Fields.Count}개: Filled {filled} / Pending {pending} / Unknown {unknown} / N/A {na} / Conflict {conflict}, 쟁점 {_sheet.DetectedIssues.Count}개)",
            DetailText = sb.ToString().TrimEnd()
        });
    }

    private void EmitSheetMirrorDiagnostic(int? turnNumber, string summary)
    {
        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "SheetMirror",
            EventType = "SheetMirrorUpdated",
            Severity = DiagnosticSeverity.Info,
            Summary = summary,
            DetailText = RenderSheetSummary()
        });
    }

    private void EmitTurnCompletedDiagnostic(int turnNumber, long elapsedMs, LlmCompletionResult lastRaw, string storedSummary)
    {
        var maxSummaryChars = _settings.Diagnostics.TurnSummaryMaxChars;
        var detailText = maxSummaryChars > 0
            ? DiagnosticEventFormatter.TruncatePreview(storedSummary, maxSummaryChars)
            : (storedSummary ?? string.Empty).Trim();

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "Pipeline",
            EventType = "TurnCompleted",
            Severity = DiagnosticSeverity.Metric,
            Summary = $"턴 완료 ({elapsedMs}ms, 상태={_sheet.State}, 시트항목 {_sheet.Fields.Count}개)",
            Metrics = new Dictionary<string, string>
            {
                ["State"] = _sheet.State.ToString(),
                ["TotalTurnMs"] = $"{elapsedMs}ms",
                ["FilledFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Filled).ToString(),
                ["PendingFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Pending).ToString(),
                ["UnknownFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Unknown).ToString(),
                ["NotApplicableFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.NotApplicable).ToString(),
                ["ConflictFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Conflict).ToString(),
                ["LastLlmElapsedMs"] = $"{lastRaw.ElapsedMs}ms"
            },
            DetailText = detailText
        });
    }

    private sealed record FieldSnapshotEntry(
        SheetFieldStatus Status,
        string? RecordedContent,
        string? ConflictingContent,
        bool TriggersExclusion);

    private sealed class SheetTurnSnapshot
    {
        public required SessionPhase State { get; init; }
        public required string UserGoal { get; init; }
        public required string SituationSummary { get; init; }
        public required string ContractSignature { get; init; }
        public required Dictionary<string, RiderSubscriptionState> RiderStates { get; init; }
        public required HashSet<string> ActivatedTags { get; init; }
        public required int ActivatedClauseCount { get; init; }
        public required string ShortCircuitLabel { get; init; }
        public required Dictionary<string, FieldSnapshotEntry> FieldsById { get; init; }
        public required HashSet<string> IssueIds { get; init; }

        public static SheetTurnSnapshot Capture(ConsultationSheet sheet)
        {
            return new SheetTurnSnapshot
            {
                State = sheet.State,
                UserGoal = sheet.UserGoal ?? string.Empty,
                SituationSummary = sheet.SituationSummary ?? string.Empty,
                ContractSignature = BuildContractSignature(sheet),
                RiderStates = new Dictionary<string, RiderSubscriptionState>(sheet.ContractContext.RiderStates, StringComparer.Ordinal),
                ActivatedTags = new HashSet<string>(sheet.ActivatedTags, StringComparer.Ordinal),
                ActivatedClauseCount = sheet.ActivatedClauseIds.Count,
                ShortCircuitLabel = BuildShortCircuitLabel(sheet),
                FieldsById = sheet.Fields.ToDictionary(
                    f => f.FieldId,
                    f => new FieldSnapshotEntry(f.Status, f.RecordedContent, f.ConflictingContent, f.TriggersExclusion),
                    StringComparer.Ordinal),
                IssueIds = new HashSet<string>(sheet.DetectedIssues.Select(i => i.IssueId), StringComparer.Ordinal)
            };
        }

        public static string BuildContractSignature(ConsultationSheet sheet)
            => $"{sheet.ContractContext.ContractGroupId ?? string.Empty}|{sheet.ContractContext.ActiveBaseVersionId ?? string.Empty}|{sheet.ContractContext.VersionResolutionState}";

        public static string BuildShortCircuitLabel(ConsultationSheet sheet)
            => sheet.ShortCircuitExcluded ? "확정" : (sheet.ShortCircuitBlockedByProviso ? "단서 보호 차단" : "해당없음");
    }

    private sealed class SheetTurnDiff
    {
        public bool StateChanged { get; init; }
        public bool UserGoalChanged { get; init; }
        public bool SituationSummaryChanged { get; init; }
        public bool ContractChanged { get; init; }
        public bool ActivatedClauseCountChanged { get; init; }
        public bool ShortCircuitChanged { get; init; }
        public HashSet<string> ChangedRiderKeys { get; } = new(StringComparer.Ordinal);
        public HashSet<string> AddedTags { get; } = new(StringComparer.Ordinal);
        public HashSet<string> AddedFieldIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> StatusChangedFieldIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ExclusionChangedFieldIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ContentChangedFieldIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ConflictChangedFieldIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> AddedIssueIds { get; } = new(StringComparer.Ordinal);

        public static SheetTurnDiff Compute(SheetTurnSnapshot before, ConsultationSheet after)
        {
            var diff = new SheetTurnDiff
            {
                StateChanged = before.State != after.State,
                UserGoalChanged = !string.Equals(before.UserGoal, after.UserGoal ?? string.Empty, StringComparison.Ordinal),
                SituationSummaryChanged = !string.Equals(before.SituationSummary, after.SituationSummary ?? string.Empty, StringComparison.Ordinal),
                ContractChanged = !string.Equals(before.ContractSignature, SheetTurnSnapshot.BuildContractSignature(after), StringComparison.Ordinal),
                ActivatedClauseCountChanged = before.ActivatedClauseCount != after.ActivatedClauseIds.Count,
                ShortCircuitChanged = !string.Equals(before.ShortCircuitLabel, SheetTurnSnapshot.BuildShortCircuitLabel(after), StringComparison.Ordinal)
            };

            foreach (var kvp in after.ContractContext.RiderStates)
            {
                if (!before.RiderStates.TryGetValue(kvp.Key, out var prev) || prev != kvp.Value)
                {
                    diff.ChangedRiderKeys.Add(kvp.Key);
                }
            }

            foreach (var tag in after.ActivatedTags)
            {
                if (!before.ActivatedTags.Contains(tag))
                {
                    diff.AddedTags.Add(tag);
                }
            }

            foreach (var field in after.Fields)
            {
                if (!before.FieldsById.TryGetValue(field.FieldId, out var prev))
                {
                    diff.AddedFieldIds.Add(field.FieldId);
                    continue;
                }

                if (prev.Status != field.Status)
                {
                    diff.StatusChangedFieldIds.Add(field.FieldId);
                }

                if (prev.TriggersExclusion != field.TriggersExclusion && field.TriggersExclusion)
                {
                    diff.ExclusionChangedFieldIds.Add(field.FieldId);
                }

                if (!string.Equals(prev.RecordedContent ?? string.Empty, field.RecordedContent ?? string.Empty, StringComparison.Ordinal))
                {
                    diff.ContentChangedFieldIds.Add(field.FieldId);
                }

                if (!string.Equals(prev.ConflictingContent ?? string.Empty, field.ConflictingContent ?? string.Empty, StringComparison.Ordinal))
                {
                    diff.ConflictChangedFieldIds.Add(field.FieldId);
                }
            }

            foreach (var issue in after.DetectedIssues)
            {
                if (!before.IssueIds.Contains(issue.IssueId))
                {
                    diff.AddedIssueIds.Add(issue.IssueId);
                }
            }

            return diff;
        }
    }
}
