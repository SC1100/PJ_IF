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
    private static readonly Regex IsoDateRegex = new(@"\b(?<y>\d{4})(?:[-./년\s]+(?<m>\d{1,2})(?:[-./월\s]+(?<d>\d{1,2}))?)?", RegexOptions.Compiled);
    private static readonly Regex ShortYearDateRegex = new(@"(?<!\d)(?<y>\d{2})\s*년(?:\s*(?<m>\d{1,2})\s*월(?:\s*(?<d>\d{1,2})\s*일?)?)?", RegexOptions.Compiled);
    private static readonly Regex YearOnlyRegex = new(@"(?<y>(?:19|20)\d{2})\s*년?", RegexOptions.Compiled);
    private static readonly Regex YearsAgoRegex = new(@"(?<n>\d{1,2})\s*년\s*전", RegexOptions.Compiled);
    private static readonly Regex KcdCodeRegex = new(@"\b[A-Z]\d{2}(?:\.\d+)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] RiderContextKeywords =
    {
        "특약", "담보", "증권", "비급여 특약", "비급여 담보", "3대비급여", "선택특약", "가입했는지", "가입 여부", "들었는지", "넣었는지"
    };
    private static readonly string[] PromptPlaceholderMarkers =
    {
        "변동 없으면 기존 유지",
        "이용자가 확인하고자 하는 목적 한 줄 요약",
        "현재까지 파악된 사실 상황 요약"
    };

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
        LlmCompletionResult? stage0CompletionRaw = null;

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
                stage0CompletionRaw = stage0Raw;
                if (!string.IsNullOrWhiteSpace(stage0Dto.MentionedSubscriptionDate))
                {
                    _sheet.ContractContext.ConfirmedSubscriptionDate = stage0Dto.MentionedSubscriptionDate.Trim();
                }
                else if (stage0Dto.IsSubscriptionDateUnknown)
                {
                    _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
                }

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
        // Phase B: 계약 확정 이후 (FactCollection -> ActiveExploration)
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

        if (stage0CompletionRaw is not null)
        {
            AccumulateTokens(stage0CompletionRaw);
        }

        // Stage 0에서 이미 공시 범위 밖 가입시기가 확인된 채 계약이 매칭된 경우 즉시 대기 안내 반환
        if (isFirstContractMatchTurn &&
            _sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange)
        {
            return await BuildOutOfCatalogRangeResponseAsync(
                contract,
                turnNumber,
                trimmedInput,
                beforeTurnSnapshot,
                turnStopwatch,
                stage0CompletionRaw,
                hasTokenMetrics ? totalPromptTokens : null,
                hasTokenMetrics ? totalCompletionTokens : null,
                ct);
        }

        // =====================================================================
        // Phase 1 (FactCollection): 약관 원문 로딩 없이 큰 뼈대 사실 선(先)수집 + 절대 면책 Fast-Track
        // =====================================================================
        var promotedFromFactCollection = false;
        FastTrackExclusionRule? matchedFastTrackRule = null;

        if (_sheet.State == SessionPhase.FactCollection)
        {
            progress?.Report("1/2 기초 진료 상황 파악 중");
            var preFactMenu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var preFactMatcher = new KeywordTagMatcher(preFactMenu);
            var factHintTarget = StripContractProductNames(analysisUtterance, contract);
            var factLexicalHints = preFactMatcher.MatchUtteranceHints(factHintTarget);

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "KeywordMatcher",
                EventType = "LexicalTagsMatched",
                Severity = DiagnosticSeverity.Step,
                Summary = $"Phase 1 1차 후보 힌트 추출 ({factLexicalHints.Count}개 -> Stage 1 LLM 문맥 검수 전달)",
                Metrics = new Dictionary<string, string>
                {
                    ["ProposedHints"] = FormatLexicalHints(factLexicalHints)
                }
            });

            var factMessages = _promptComposer.BuildFactCollectionMessages(
                _sheet,
                contract,
                templates,
                analysisUtterance,
                isFirstContractMatchTurn,
                factLexicalHints);

            var (factDto, factRaw) = await _llmClient.CompleteStructuredAsync<Stage1FactCollectionResponseDto>(
                new LlmCompletionRequest
                {
                    StageRole = LlmStageRole.Stage1FactCollection,
                    Messages = factMessages,
                    RequireJsonObject = true,
                    SessionId = _sheet.SessionId,
                    TurnNumber = turnNumber
                },
                dto => !dto.ReadyForPolicyLookup &&
                       string.IsNullOrWhiteSpace(dto.FastTrackExclusionRuleId) &&
                       string.IsNullOrWhiteSpace(dto.ResponseMessage)
                    ? "약관 조회 준비(readyForPolicyLookup)가 완료되지 않았을 때는 responseMessage에 이용자에게 보낼 질문이 반드시 포함되어야 합니다."
                    : null,
                ct);

            AccumulateTokens(factRaw);
            UpdateGoalAndSituation(factDto.DetectedGoalSummary, factDto.SituationSummary);
            ApplyStage1ContractClues(contract, factDto.DetectedContractClues, analysisUtterance, turnNumber);
            var factMenu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            MergeCollectedFacts(factDto, factMenu);

            if (_sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange)
            {
                return await BuildOutOfCatalogRangeResponseAsync(
                    contract,
                    turnNumber,
                    trimmedInput,
                    beforeTurnSnapshot,
                    turnStopwatch,
                    factRaw,
                    hasTokenMetrics ? totalPromptTokens : null,
                    hasTokenMetrics ? totalCompletionTokens : null,
                    ct);
            }

            version = _policyRepository.ResolveVersion(
                contract.ContractGroupId,
                _sheet.ContractContext.ActiveBaseVersionId,
                _settings.Engine.DefaultBaseVersionStrategy) ?? version;

            if (!string.IsNullOrWhiteSpace(factDto.FastTrackExclusionRuleId) &&
                templates.FactCollectionSchema is not null)
            {
                matchedFastTrackRule = templates.FactCollectionSchema.FastTrackExclusions.FirstOrDefault(r =>
                    string.Equals(r.RuleId, factDto.FastTrackExclusionRuleId.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            var hasAllThreeCoreFacts =
                !string.IsNullOrWhiteSpace(_sheet.CollectedFacts.CauseAndCondition) &&
                !string.IsNullOrWhiteSpace(_sheet.CollectedFacts.VisitType) &&
                !string.IsNullOrWhiteSpace(_sheet.CollectedFacts.TreatmentsAndCost);

            var needsSubscriptionDateBeforeLookup =
                contract.Manifest.Versions.Count > 1 &&
                _sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved &&
                !_sheet.CollectedFacts.SubscriptionDateAsked &&
                matchedFastTrackRule is null;

            var readyToPromote = (matchedFastTrackRule is { SkipRemainingFacts: true }) ||
                                 (!needsSubscriptionDateBeforeLookup &&
                                  (factDto.ReadyForPolicyLookup || hasAllThreeCoreFacts));

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "FactCollection",
                EventType = "FactCollectionEvaluated",
                Severity = DiagnosticSeverity.Step,
                Summary = matchedFastTrackRule is not null
                    ? $"Phase 1 절대 면책 Fast-Track 감지 ({matchedFastTrackRule.RuleId}) -> Phase 2 즉시 승격"
                    : (readyToPromote
                        ? $"Phase 1 기초 사실 수집 완료 (긍정 태그 {_sheet.CollectedFacts.PositiveFactTags.Count}개, 버전={_sheet.ContractContext.ActiveBaseVersionId}) -> Phase 2 즉시 승격"
                        : $"Phase 1 기초 사실 추가 수집 (원문 조항 0개, 긍정 태그 {_sheet.CollectedFacts.PositiveFactTags.Count}개, 가입시기확인필요={needsSubscriptionDateBeforeLookup})"),
                Metrics = new Dictionary<string, string>
                {
                    ["CauseAxis"] = _sheet.CollectedFacts.CauseAxis ?? "(미확정)",
                    ["CauseAndCondition"] = _sheet.CollectedFacts.CauseAndCondition ?? "(미수집)",
                    ["VisitType"] = _sheet.CollectedFacts.VisitType ?? "(미수집)",
                    ["TreatmentsAndCost"] = _sheet.CollectedFacts.TreatmentsAndCost ?? "(미수집)",
                    ["VersionState"] = $"{_sheet.ContractContext.ActiveBaseVersionId} ({_sheet.ContractContext.VersionResolutionState})",
                    ["NeedsSubscriptionDate"] = needsSubscriptionDateBeforeLookup ? "true" : "false",
                    ["FastTrackRuleId"] = matchedFastTrackRule?.RuleId ?? "(없음)",
                    ["PositiveFactTags"] = _sheet.CollectedFacts.PositiveFactTags.Count > 0
                        ? string.Join(", ", _sheet.CollectedFacts.PositiveFactTags)
                        : "(없음)",
                    ["ReadyToPromote"] = readyToPromote ? "true" : "false"
                }
            });

            if (!readyToPromote)
            {
                if (contract.Manifest.Versions.Count > 1 &&
                    _sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved)
                {
                    _sheet.CollectedFacts.SubscriptionDateAsked = true;
                }

                var fallbackAsk = needsSubscriptionDateBeforeLookup && hasAllThreeCoreFacts
                    ? "말씀해 주신 상황은 잘 확인했습니다. 판매 시기에 따라 약관 기준이 달라질 수 있어, 해당 보험에 대략 언제(몇 년 몇 월쯤) 가입하셨는지 알려주실 수 있을까요? 정확히 기억나지 않으시면 모른다고 편하게 말씀해 주세요."
                    : (needsSubscriptionDateBeforeLookup
                        ? "정확히 확인해 드리기 위해 어디가 불편하시거나 다쳐서 병원에 가셨는지, 입원인지 외래인지, 어떤 검사나 치료를 받으셨는지와 함께 보험 가입시기(몇 년 몇 월쯤)도 편하게 말씀해 주실 수 있을까요?"
                        : "정확히 확인해 드리기 위해 어디가 불편하시거나 다쳐서 병원에 가셨는지, 입원인지 외래인지, 어떤 검사나 치료를 받으셨는지 편하게 말씀해 주실 수 있을까요?");

                var reply = string.IsNullOrWhiteSpace(factDto.ResponseMessage)
                    ? fallbackAsk
                    : factDto.ResponseMessage.Trim();

                CommitTurnMessages(turnNumber, trimmedInput, reply, citedClauseIds: null);
                await _sessionRepository.SaveAsync(_sheet, ct);
                turnStopwatch.Stop();

                _lastTurnDiff = SheetTurnDiff.Compute(beforeTurnSnapshot, _sheet);
                EmitSheetMirrorDiagnostic(turnNumber, $"사용자 입력: {DiagnosticEventFormatter.TruncatePreview(trimmedInput, 60)}");
                EmitTurnCompletedDiagnostic(turnNumber, turnStopwatch.ElapsedMilliseconds, factRaw, reply);

                return new ChatTurnResponse
                {
                    AssistantMessage = reply,
                    SessionId = _sheet.SessionId,
                    StateLabel = StateLabel,
                    ElapsedMs = turnStopwatch.ElapsedMilliseconds,
                    ExtractedThinking = factRaw.ExtractedThinking,
                    PromptTokens = hasTokenMetrics ? totalPromptTokens : null,
                    CompletionTokens = hasTokenMetrics ? totalCompletionTokens : null
                };
            }

            if (matchedFastTrackRule is not null)
            {
                _sheet.CollectedFacts.FastTrackExclusionRuleId = matchedFastTrackRule.RuleId;
            }

            _sheet.CollectedFacts.IsComplete = true;
            _stateMachine.OnFactCollectionCompleted(_sheet);
            promotedFromFactCollection = true;
        }

        // =====================================================================
        // Phase 2 (ActiveExploration): 시트 기반 약관 원문 조회 및 정밀 검증
        // =====================================================================
        var prePassPendingFieldIds = _sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Pending)
            .Select(f => f.FieldId)
            .ToHashSet(StringComparer.Ordinal);

        var previousActivatedTags = _sheet.ActivatedTags.ToHashSet(StringComparer.Ordinal);
        List<string> effectiveLexicalTags;
        List<string> effectiveSemanticTags;
        List<string> effectiveConfirmedMatchedTerms;
        List<SheetFieldUpdateInput> stage1FieldInputs;
        var stage2UtteranceContext = analysisUtterance;

        var previousVersionIdBeforePhase2 = _sheet.ContractContext.ActiveBaseVersionId;
        string? versionSwitchNotice = null;

        if (promotedFromFactCollection)
        {
            // Phase 1 -> Phase 2 동일 턴 승격 시 중복 Stage 1 호출 없이 정제된 기초 팩트 시트 + 긍정 태그로 즉시 원문 조회
            var factLookupText = BuildFactLookupText(_sheet.CollectedFacts, _sheet.UserGoal, _sheet.SituationSummary, analysisUtterance);
            // 어휘 선매칭에는 situationSummary/userGoal을 제외하고 순수 의료 팩트만 사용하며, 계약 상품명·별칭은 마스킹하여 '의료비보험 -> 비보험' 오발화를 차단
            var lexicalLookupText = StripContractProductNames(
                BuildFactLookupText(_sheet.CollectedFacts, string.Empty, string.Empty, analysisUtterance),
                contract);
            var versionActiveMenu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var keywordMatcher = new KeywordTagMatcher(versionActiveMenu);
            // 1차 기계 후보 힌트 중 KCD 코드는 결정론 확정, 일반 어휘는 LLM(PositiveFactTags)이 채택한 교집합에만 부스트 복원
            var promotedHints = keywordMatcher.MatchUtteranceHints(lexicalLookupText);
            var promotedKcdTags = promotedHints
                .Where(h => h.IsKcdCode)
                .Select(h => h.TagId)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var rawSemanticSeed = new List<string>(_sheet.CollectedFacts.PositiveFactTags);
            if (matchedFastTrackRule is not null)
            {
                rawSemanticSeed.AddRange(matchedFastTrackRule.TriggerTags);
            }

            var (allowedPromotedTags, _) = ActiveMenuWhitelistGuard.FilterAllowedTags(rawSemanticSeed, versionActiveMenu);
            effectiveSemanticTags = allowedPromotedTags.ToList();
            var promotedAllowedSet = effectiveSemanticTags.ToHashSet(StringComparer.Ordinal);
            var promotedAcceptedHints = promotedHints
                .Where(h => !h.IsKcdCode && promotedAllowedSet.Contains(h.TagId))
                .Select(h => h.TagId)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var promotedRejectedHints = promotedHints
                .Where(h => !h.IsKcdCode && !promotedAllowedSet.Contains(h.TagId))
                .ToList();

            effectiveLexicalTags = promotedKcdTags
                .Concat(promotedAcceptedHints)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            effectiveConfirmedMatchedTerms = promotedHints
                .Where(h => h.IsKcdCode || promotedAllowedSet.Contains(h.TagId))
                .Select(h => h.MatchedTerm)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            stage1FieldInputs = new List<SheetFieldUpdateInput>();
            stage2UtteranceContext = $"{analysisUtterance}\n\n[Phase 1 수집 기초 사실 요약]\n{factLookupText}";

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "KeywordMatcher",
                EventType = "LexicalTagsMatched",
                Severity = DiagnosticSeverity.Step,
                Summary = $"Phase 1 2단 검수 완료 (KCD {promotedKcdTags.Count}개, 힌트 채택 {promotedAcceptedHints.Count}개 / 기각 {promotedRejectedHints.Count}개, LLM 확정 {effectiveSemanticTags.Count}개)",
                Metrics = new Dictionary<string, string>
                {
                    ["PromotedFromFactCollection"] = "true",
                    ["FastTrackRuleId"] = matchedFastTrackRule?.RuleId ?? "(없음)",
                    ["ProposedHints"] = FormatLexicalHints(promotedHints),
                    ["AcceptedHints"] = promotedAcceptedHints.Count > 0 ? string.Join(", ", promotedAcceptedHints) : "(없음)",
                    ["RejectedHints"] = FormatLexicalHints(promotedRejectedHints),
                    ["LexicalTags"] = effectiveLexicalTags.Count > 0 ? string.Join(", ", effectiveLexicalTags) : "(없음)",
                    ["SemanticTags"] = effectiveSemanticTags.Count > 0 ? string.Join(", ", effectiveSemanticTags) : "(없음)"
                }
            });
        }
        else
        {
            // 1) 1차 0-토큰 C# 후보 힌트 추출 (KCD 코드는 결정론 확정, 일반 어휘는 Stage 1 LLM 문맥 검수 후보로 전달)
            progress?.Report("1/2 상담 내용 분석 중");
            var preStage1Menu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var keywordMatcher = new KeywordTagMatcher(preStage1Menu);
            var lexicalTargetUtterance = StripContractProductNames(analysisUtterance, contract);
            var candidateHints = keywordMatcher.MatchUtteranceHints(lexicalTargetUtterance);
            var kcdDeterministicTags = candidateHints
                .Where(h => h.IsKcdCode)
                .Select(h => h.TagId)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "KeywordMatcher",
                EventType = "LexicalTagsMatched",
                Severity = DiagnosticSeverity.Step,
                Summary = $"1차 후보 힌트 추출 완료 (후보 {candidateHints.Count}개 / KCD 확정 {kcdDeterministicTags.Count}개{(isFirstContractMatchTurn ? ", 초반 누적 발화 합산 적용" : string.Empty)})",
                Metrics = new Dictionary<string, string>
                {
                    ["MergedContextGathering"] = isFirstContractMatchTurn ? "true" : "false",
                    ["ProposedHints"] = FormatLexicalHints(candidateHints),
                    ["KcdConfirmedTags"] = kcdDeterministicTags.Count > 0 ? string.Join(", ", kcdDeterministicTags) : "(없음)"
                }
            });

            // 2) Stage 1: 경량 분석(1차 후보 힌트 문맥 검수 포함) 및 기존 시트 1차 기입
            var stage1Messages = _promptComposer.BuildStage1Messages(
                _sheet,
                contract,
                analysisUtterance,
                isFirstContractMatchTurn,
                templates,
                candidateHints);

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
            ApplyStage1ContractClues(contract, stage1Dto.DetectedContractClues, analysisUtterance, turnNumber);

            if (_sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange)
            {
                return await BuildOutOfCatalogRangeResponseAsync(
                    contract,
                    turnNumber,
                    trimmedInput,
                    beforeTurnSnapshot,
                    turnStopwatch,
                    stage1Raw,
                    hasTokenMetrics ? totalPromptTokens : null,
                    hasTokenMetrics ? totalCompletionTokens : null,
                    ct);
            }

            // 가입시기 확정으로 활성 버전이 변경되었을 수 있으므로 버전 재해석
            version = _policyRepository.ResolveVersion(
                contract.ContractGroupId,
                _sheet.ContractContext.ActiveBaseVersionId,
                _settings.Engine.DefaultBaseVersionStrategy) ?? version;

            var postStage1Menu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var (allowedSemanticTags, droppedSemanticTags) = ActiveMenuWhitelistGuard.FilterAllowedTags(
                stage1Dto.SelectedTagIds ?? Enumerable.Empty<string>(),
                postStage1Menu);

            var allowedSet = allowedSemanticTags.ToHashSet(StringComparer.Ordinal);
            var acceptedHints = candidateHints
                .Where(h => !h.IsKcdCode && allowedSet.Contains(h.TagId))
                .Select(h => h.TagId)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var rejectedHints = candidateHints
                .Where(h => !h.IsKcdCode && !allowedSet.Contains(h.TagId))
                .ToList();

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "Stage1",
                EventType = "Stage1Analyzed",
                Severity = DiagnosticSeverity.Step,
                Summary = $"Stage 1 문맥 검수 완료 (허용 태그 {allowedSemanticTags.Count}개, 힌트 채택 {acceptedHints.Count}개 / 기각 {rejectedHints.Count}개, 차단 {droppedSemanticTags.Count}개, 시트 업데이트 {stage1Dto.FieldUpdates.Count}건)",
                Metrics = new Dictionary<string, string>
                {
                    ["AllowedTags"] = allowedSemanticTags.Count > 0 ? string.Join(", ", allowedSemanticTags) : "(없음)",
                    ["AcceptedHints"] = acceptedHints.Count > 0 ? string.Join(", ", acceptedHints) : "(없음)",
                    ["RejectedHints"] = FormatLexicalHints(rejectedHints),
                    ["DroppedTags"] = droppedSemanticTags.Count > 0 ? string.Join(", ", droppedSemanticTags) : "(없음)",
                    ["FieldUpdates"] = stage1Dto.FieldUpdates.Count.ToString()
                }
            });

            stage1FieldInputs = ConvertStage1FieldUpdates(stage1Dto.FieldUpdates);
            if (!string.IsNullOrWhiteSpace(previousVersionIdBeforePhase2) &&
                !string.Equals(previousVersionIdBeforePhase2, _sheet.ContractContext.ActiveBaseVersionId, StringComparison.Ordinal))
            {
                // 버전 전환 직전 구버전 기준 proviso::* 업데이트는 신버전에 무효이므로 차단
                stage1FieldInputs.RemoveAll(u => u.FieldId.StartsWith("proviso::", StringComparison.Ordinal));
                versionSwitchNotice =
                    $"이번 턴에 적용 약관 버전이 {previousVersionIdBeforePhase2}에서 {_sheet.ContractContext.ActiveBaseVersionId}로 전환되었습니다. " +
                    "이전 대화의 구버전 기준 결론·예외 단서·보상 한도를 절대 승계하지 말고, 오직 현재 제공된 [SOURCE_CLAUSES] 원문만을 기준으로 처음부터 새로 판단하십시오.";
            }
            // KCD 확정 태그 + LLM이 문맥 확인 후 채택한 1차 후보 힌트에만 LexicalMatchBoost(+3) 안전 부여
            effectiveLexicalTags = kcdDeterministicTags
                .Concat(acceptedHints)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            effectiveSemanticTags = allowedSemanticTags.ToList();
            effectiveConfirmedMatchedTerms = candidateHints
                .Where(h => h.IsKcdCode || allowedSet.Contains(h.TagId))
                .Select(h => h.MatchedTerm)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // RE-01: 2턴 이후 AI 확인 질문에 대해 이용자가 단순 부정("안 맞았어요" 등)하여
            // Stage 1이 해당 시트 항목을 즉시 NotApplicable로 닫은 경우, 그 항목의 전용 트리거 태그가
            // 신규 Layer 3 고득점 태그로 역점화·영구 누적되는 현상을 데이터 기반(sheet_field_template)으로 차단
            if (turnNumber > 1 && stage1FieldInputs.Count > 0)
            {
                var closedToNotApplicableFieldIds = stage1FieldInputs
                    .Where(u => u.Status == SheetFieldStatus.NotApplicable)
                    .Select(u => u.FieldId)
                    .ToHashSet(StringComparer.Ordinal);

                if (closedToNotApplicableFieldIds.Count > 0)
                {
                    var activeFilledOrPendingTags = _sheet.Fields
                        .Where(f => !closedToNotApplicableFieldIds.Contains(f.FieldId) &&
                                    f.Status != SheetFieldStatus.NotApplicable)
                        .SelectMany(f => templates.SheetFieldsById.TryGetValue(f.FieldId, out var tpl)
                            ? tpl.TriggerAnyTags
                            : Enumerable.Empty<string>())
                        .ToHashSet(StringComparer.Ordinal);

                    var suppressedNewTags = closedToNotApplicableFieldIds
                        .SelectMany(fid => templates.SheetFieldsById.TryGetValue(fid, out var tpl)
                            ? tpl.TriggerAnyTags
                            : Enumerable.Empty<string>())
                        .Where(t => !previousActivatedTags.Contains(t) && !activeFilledOrPendingTags.Contains(t))
                        .ToHashSet(StringComparer.Ordinal);

                    if (suppressedNewTags.Count > 0)
                    {
                        effectiveLexicalTags.RemoveAll(suppressedNewTags.Contains);
                        effectiveSemanticTags.RemoveAll(suppressedNewTags.Contains);
                        var suppressedTerms = candidateHints
                            .Where(h => suppressedNewTags.Contains(h.TagId))
                            .Select(h => h.MatchedTerm)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
                        effectiveConfirmedMatchedTerms.RemoveAll(suppressedTerms.Contains);
                    }
                }
            }

            if (stage1FieldInputs.Count > 0)
            {
                SheetRuleEvaluator.ApplyFieldUpdates(_sheet, new SheetEvaluationInput { FieldUpdates = stage1FieldInputs });
            }
        }

        // 3) 중간 C# 결정론적 엔진 (토큰 0원)
        var activationResult = _activationEngine.Activate(
            contract,
            version,
            _sheet,
            templates.NormalizationRules.Scoring,
            _settings.Engine,
            effectiveLexicalTags,
            effectiveSemanticTags,
            templates,
            effectiveConfirmedMatchedTerms);

        var composeResult = _sheetComposer.Compose(_sheet, activationResult.ActiveClauses, templates);
        var combinedNewlyAddedFieldIds = new List<string>(composeResult.NewlyAddedFieldIds);

        // 이번 턴 Stage 1이 이미 추출해 둔 업데이트 중 방금 신규 조립된 필드에 해당하는 항목이 있으면 누락 없이 반영
        if (stage1FieldInputs.Count > 0 && composeResult.NewlyAddedFieldIds.Count > 0)
        {
            var newlyAddedSet = composeResult.NewlyAddedFieldIds.ToHashSet(StringComparer.Ordinal);
            var lateMatchedUpdates = stage1FieldInputs
                .Where(u => newlyAddedSet.Contains(u.FieldId))
                .ToList();
            if (lateMatchedUpdates.Count > 0)
            {
                SheetRuleEvaluator.ApplyFieldUpdates(_sheet, new SheetEvaluationInput { FieldUpdates = lateMatchedUpdates });
            }
        }

        // Phase 1 -> Phase 2 승격 시(Fast-Track 제외): 조립된 정밀 시트 + 특약 목록을 대상으로
        // Phase 1 누적 발화를 Stage 1 Analyzer로 1회 사전 스윕하여 이미 말한 사실·특약·가입시기를 먼저 채워 넣고 재평가
        if (promotedFromFactCollection && matchedFastTrackRule is null && _sheet.Fields.Count > 0)
        {
            progress?.Report("1/2 기초 사실 시트 사전 기입 중");
            var accumulatedPhase1Utterance = BuildAccumulatedContextGatheringUtterance(trimmedInput);
            var sweepUtterance = $"{accumulatedPhase1Utterance}\n\n[Phase 1 수집 기초 사실 요약]\n{BuildFactLookupText(_sheet.CollectedFacts, _sheet.UserGoal, _sheet.SituationSummary, accumulatedPhase1Utterance)}";
            var preSweepMenu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var sweepHints = new KeywordTagMatcher(preSweepMenu)
                .MatchUtteranceHints(StripContractProductNames(accumulatedPhase1Utterance, contract));

            var sweepMessages = _promptComposer.BuildStage1Messages(
                _sheet,
                contract,
                sweepUtterance,
                isMergedContextGatheringTurn: true,
                templates,
                sweepHints);

            var (sweepDto, sweepRaw) = await _llmClient.CompleteStructuredAsync<Stage1AnalyzerResponseDto>(
                new LlmCompletionRequest
                {
                    StageRole = LlmStageRole.Stage1Analyzer,
                    Messages = sweepMessages,
                    RequireJsonObject = true,
                    SessionId = _sheet.SessionId,
                    TurnNumber = turnNumber
                },
                customValidator: null,
                ct);

            AccumulateTokens(sweepRaw);
            UpdateGoalAndSituation(sweepDto.DetectedGoalSummary, sweepDto.SituationSummary);
            ApplyStage1ContractClues(contract, sweepDto.DetectedContractClues, accumulatedPhase1Utterance, turnNumber);

            version = _policyRepository.ResolveVersion(
                contract.ContractGroupId,
                _sheet.ContractContext.ActiveBaseVersionId,
                _settings.Engine.DefaultBaseVersionStrategy) ?? version;

            var sweepFieldInputs = ConvertStage1FieldUpdates(sweepDto.FieldUpdates);
            if (sweepFieldInputs.Count > 0)
            {
                SheetRuleEvaluator.ApplyFieldUpdates(_sheet, new SheetEvaluationInput { FieldUpdates = sweepFieldInputs });
                stage1FieldInputs = sweepFieldInputs;
            }

            var sweepMenu = contract.GetActiveMenuForVersion(
                _sheet.ContractContext.ActiveBaseVersionId,
                _sheet.ContractContext.VersionResolutionState);
            var (sweepSemanticTags, _) = ActiveMenuWhitelistGuard.FilterAllowedTags(
                sweepDto.SelectedTagIds ?? Enumerable.Empty<string>(),
                sweepMenu);
            var sweepAllowedSet = sweepSemanticTags.ToHashSet(StringComparer.Ordinal);
            var sweepAcceptedLexical = sweepHints
                .Where(h => h.IsKcdCode || sweepAllowedSet.Contains(h.TagId))
                .Select(h => h.TagId)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var sweepConfirmedTerms = sweepHints
                .Where(h => h.IsKcdCode || sweepAllowedSet.Contains(h.TagId))
                .Select(h => h.MatchedTerm)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 사전 기입된 특약(NotSubscribed)·일반질환(NotApplicable) 및 스윕 검수 태그를 즉시 반영해 재평가·재조립
            activationResult = _activationEngine.Activate(
                contract,
                version,
                _sheet,
                templates.NormalizationRules.Scoring,
                _settings.Engine,
                sweepAcceptedLexical,
                sweepSemanticTags,
                templates,
                sweepConfirmedTerms);

            var sweepComposeResult = _sheetComposer.Compose(_sheet, activationResult.ActiveClauses, templates);
            foreach (var fid in sweepComposeResult.NewlyAddedFieldIds)
            {
                if (!combinedNewlyAddedFieldIds.Contains(fid, StringComparer.Ordinal))
                {
                    combinedNewlyAddedFieldIds.Add(fid);
                }
            }

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "Stage1PromotionSweep",
                EventType = "PromotionSheetPreFilled",
                Severity = DiagnosticSeverity.Step,
                Summary = $"Phase 2 시트 조립 후 사전 스윕 완료 (사전 기입 {sweepFieldInputs.Count}건, 재평가 후 조항 {activationResult.ActiveClauses.Count}개 ON)",
                Metrics = new Dictionary<string, string>
                {
                    ["PreFilledFieldUpdates"] = sweepFieldInputs.Count.ToString(),
                    ["RemainingPendingFields"] = _sheet.Fields.Count(f => f.Status == SheetFieldStatus.Pending).ToString(),
                    ["ActiveClausesAfterSweep"] = activationResult.ActiveClauses.Count.ToString()
                }
            });
        }

        // Phase 1 절대 면책 Fast-Track (Q1-4): 여지없는 절대 면책 감지 시 의미없는 추가 질문 없이 원문 조회 후 즉시 최종 면책 안내
        List<string>? fastTrackMatchedExclusionClauseIds = null;
        if (matchedFastTrackRule is { ForceImmediateBriefing: true } && _settings.Engine.EnableShortCircuitExclusion)
        {
            fastTrackMatchedExclusionClauseIds = ApplyFastTrackExclusionMarkers(
                _sheet,
                activationResult.ActiveClauses,
                matchedFastTrackRule);
        }

        // 단서 보유 면책 조항(ConditionalWithException) 트리거 감지 시 동적 단서 확인 항목(proviso::<clauseId>) 자동 조립
        var pass1ProvisoIds = _sheetComposer.ComposeProvisoFields(_sheet, activationResult.ActiveClauses, templates);
        foreach (var pid in pass1ProvisoIds)
        {
            if (!combinedNewlyAddedFieldIds.Contains(pid, StringComparer.Ordinal))
            {
                combinedNewlyAddedFieldIds.Add(pid);
            }
        }

        // Phase 2 가입시기(개정 경계일) 질문 횟수 상한 적용: 이미 상한만큼 질문했는데도 미확정이면 Ambiguous(분기 안내)로 안전 전환하여 반복 추궁 루프 차단
        if (_sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved &&
            _settings.Engine.MaxVersionQuestionTurns > 0 &&
            _sheet.ContractContext.VersionQuestionAskedCount >= _settings.Engine.MaxVersionQuestionTurns)
        {
            _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = _sheet.SessionId,
                TurnNumber = turnNumber,
                Stage = "ContractContext",
                EventType = "VersionQuestionCapReached",
                Severity = DiagnosticSeverity.Step,
                Summary = $"가입시기 재질문 상한({_settings.Engine.MaxVersionQuestionTurns}회) 도달 -> Ambiguous(경계 분기 안내)로 자동 전환"
            });
        }

        var scanResult = _versionAndRiderScanner.Scan(contract, _sheet, activationResult.ActiveClauses, _settings.Engine);

        var pass1Directive = _ruleEvaluator.Evaluate(
            _sheet,
            activationResult.ActiveClauses,
            scanResult,
            templates,
            _settings.Engine,
            evaluationInput: null,
            checkUnverifiedProvisoPreGuard: true);

        if (matchedFastTrackRule is { ForceImmediateBriefing: true } &&
            fastTrackMatchedExclusionClauseIds is { Count: > 0 } &&
            pass1Directive.ActionMode != TurnActionMode.FinalBriefing)
        {
            _sheet.ShortCircuitExcluded = true;
            _sheet.ShortCircuitBlockedByProviso = false;
            _sheet.ExcludesEntireGoal = true;
            pass1Directive = pass1Directive with
            {
                ActionMode = TurnActionMode.FinalBriefing,
                ShortCircuitExcluded = true,
                ShortCircuitBlockedByProviso = false,
                ShortCircuitReason = $"Phase 1 Fast-Track 절대 면책 확정 ({matchedFastTrackRule.RuleId})",
                ShortCircuitClauseIds = fastTrackMatchedExclusionClauseIds,
                DecisiveUnknownFieldIds = Array.Empty<string>()
            };
        }

        if (versionSwitchNotice is not null)
        {
            pass1Directive = pass1Directive with { VersionSwitchNotice = versionSwitchNotice };
        }

        EmitDeterministicEngineDiagnostics(turnNumber, activationResult, composeResult, scanResult, pass1Directive);

        // 4) Stage 2: 신규 조립 시트 기입·판단 및 질문/3축 브리핑 생성
        progress?.Report(pass1Directive.ActionMode == TurnActionMode.FinalBriefing
            ? "2/2 약관 원문 기반 최종 브리핑 작성 중"
            : "2/2 약관 원문 대조 중");

        // 범위 잠금(Scope Lock): Pending 항목 + 신규 조립 항목 + 이번 턴에 Stage 1이 방금 갱신한 항목(Conflict 제외)까지
        // (버전 전환 턴에는 구버전 면책 마커가 초기화되었으므로 기존 Filled 항목도 신버전 원문 기준 재평가를 위해 개방)
        var stage1NonConflictFieldIds = stage1FieldInputs
            .Where(u => u.Status != SheetFieldStatus.Conflict)
            .Select(u => u.FieldId)
            .ToHashSet(StringComparer.Ordinal);

        var scopeLockedFieldIds = _sheet.Fields
            .Where(f => f.Status != SheetFieldStatus.Conflict &&
                        (versionSwitchNotice is not null ||
                         f.Status == SheetFieldStatus.Pending ||
                         combinedNewlyAddedFieldIds.Contains(f.FieldId, StringComparer.Ordinal) ||
                         prePassPendingFieldIds.Contains(f.FieldId) ||
                         stage1NonConflictFieldIds.Contains(f.FieldId)))
            .Select(f => f.FieldId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var activeDirective = pass1Directive;
        var (stage2Dto, stage2Raw) = await InvokeStage2Async(
            contract,
            templates,
            activeDirective,
            combinedNewlyAddedFieldIds,
            scopeLockedFieldIds,
            stage2UtteranceContext,
            turnNumber,
            retryGuidance: null,
            ct);
        AccumulateTokens(stage2Raw);

        // Fast-Track으로 이미 최종 브리핑을 직접 생성한 경우 Pass 2 재평가로 브리핑이 덮이지 않도록 유지
        var isFastTrackDirectBriefing = matchedFastTrackRule is { ForceImmediateBriefing: true } &&
                                        activeDirective.ActionMode == TurnActionMode.FinalBriefing;

        var finalStage2Dto = stage2Dto;
        var finalStage2Raw = stage2Raw;
        var finalDirective = activeDirective;

        if (!isFastTrackDirectBriefing)
        {
            // 탐색 턴에서 Stage 2가 경량 목차를 보고 전문 열람을 요청한 clauseId는 세션에 보존해 Pass 2·최종 브리핑에서 최우선 보호
            if (stage2Dto.RequestedClauseIds is { Count: > 0 })
            {
                foreach (var reqId in stage2Dto.RequestedClauseIds)
                {
                    var trimmedReq = reqId?.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmedReq) &&
                        version.ClausesById.ContainsKey(trimmedReq) &&
                        !_sheet.RequestedClauseIds.Contains(trimmedReq, StringComparer.Ordinal))
                    {
                        _sheet.RequestedClauseIds.Add(trimmedReq);
                    }
                }
            }

            // Stage 2의 신규 시트 항목 기입 + ExcludesEntireGoal을 C# 엔진(Pass 2)에 반영 및 검증
            var stage2FieldInputs = ConvertStage2FieldUpdates(stage2Dto.NewFieldUpdates, scopeLockedFieldIds, _sheet);
            if (stage2FieldInputs.Count > 0)
            {
                // Stage 2가 이번 턴에 NotApplicable/Filled로 갱신한 시트 내용을 먼저 반영한 뒤 특약 스캐너 및 규칙 엔진 평가
                _ruleEvaluator.Evaluate(
                    _sheet,
                    activationResult.ActiveClauses,
                    scanResult,
                    templates,
                    _settings.Engine,
                    new SheetEvaluationInput
                    {
                        FieldUpdates = stage2FieldInputs,
                        ExcludesEntireGoal = stage2Dto.ExcludesEntireGoal
                    });
            }

            // 시트 갱신으로 특약 전제조건이 제외/복구되었을 수 있으므로 재활성화 및 재스캔
            var pass2Activation = _activationEngine.Activate(
                contract,
                version,
                _sheet,
                templates.NormalizationRules.Scoring,
                _settings.Engine,
                Array.Empty<string>(),
                Array.Empty<string>(),
                templates);

            // Stage 2가 방금 마킹한 TriggeredExclusionClauseIds 중 ConditionalWithException 조항이 있으면 동적 단서 확인 항목(proviso::*) 자동 개설
            var pass2ProvisoIds = _sheetComposer.ComposeProvisoFields(_sheet, pass2Activation.ActiveClauses, templates);
            foreach (var pid in pass2ProvisoIds)
            {
                if (!scopeLockedFieldIds.Contains(pid, StringComparer.Ordinal))
                {
                    scopeLockedFieldIds.Add(pid);
                }
            }

            var pass2Scan = _versionAndRiderScanner.Scan(contract, _sheet, pass2Activation.ActiveClauses, _settings.Engine);
            var pass2Directive = _ruleEvaluator.Evaluate(
                _sheet,
                pass2Activation.ActiveClauses,
                pass2Scan,
                templates,
                _settings.Engine,
                stage2FieldInputs.Count == 0
                    ? new SheetEvaluationInput { ExcludesEntireGoal = stage2Dto.ExcludesEntireGoal }
                    : null);

            if (versionSwitchNotice is not null)
            {
                pass2Directive = pass2Directive with { VersionSwitchNotice = versionSwitchNotice };
            }

            finalDirective = pass2Directive;

            // 5) 디테일 ②: mode_questionize 호출 후 ReadyForBriefing / 잔여 Pending 0 / 결격 확정 시
            //    같은 턴 내에 즉시 mode_final_briefing으로 전환 (무한루프 방지를 위해 턴당 최대 1회)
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
                        Array.Empty<string>(),
                        stage2UtteranceContext,
                        turnNumber,
                        retryGuidance: null,
                        ct);
                    AccumulateTokens(briefingRaw);

                    finalStage2Dto = briefingDto;
                    finalStage2Raw = briefingRaw;
                    if (versionSwitchNotice is not null)
            {
                pass2Directive = pass2Directive with { VersionSwitchNotice = versionSwitchNotice };
            }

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
                        pass2ProvisoIds,
                        scopeLockedFieldIds,
                        stage2UtteranceContext,
                        turnNumber,
                        retryGuidance: blockReason,
                        ct);
                    AccumulateTokens(questionRaw);

                    finalStage2Dto = questionDto;
                    finalStage2Raw = questionRaw;
                    if (versionSwitchNotice is not null)
            {
                pass2Directive = pass2Directive with { VersionSwitchNotice = versionSwitchNotice };
            }

            finalDirective = pass2Directive;
                }
            }
            else if (activeDirective.ActionMode == TurnActionMode.FinalBriefing &&
                     pass2Directive.ActionMode != TurnActionMode.FinalBriefing)
            {
                // Pass 1이 FinalBriefing으로 진입했으나, Stage 2의 triggersExclusion 마킹 등으로
                // Pass 2에서 동적 단서 확인(proviso::*) 등 미해결 Pending/Conflict 항목이 새로 개설되어
                // ActiveExploration으로 강등된 경우 -> 기존 브리핑 초안을 폐기하고 질문/충돌 모드로 1회 보정 호출
                var downgradeReason = BuildEarlyBriefingBlockGuidance(pass2Directive);
                _diagnosticSink.Emit(new DiagnosticEvent
                {
                    SessionId = _sheet.SessionId,
                    TurnNumber = turnNumber,
                    Stage = "Pipeline",
                    EventType = "FinalBriefingDowngradedByPass2",
                    Severity = DiagnosticSeverity.Warning,
                    Summary = "Pass 2에서 신규 미확인 항목(예외 단서 등)이 개설되어 브리핑을 중단하고 질문 모드로 보정 호출",
                    DetailText = downgradeReason
                });

                progress?.Report("2/2 추가 확인 질문 작성 중");
                var (questionDto, questionRaw) = await InvokeStage2Async(
                    contract,
                    templates,
                    pass2Directive,
                    pass2ProvisoIds,
                    scopeLockedFieldIds,
                    stage2UtteranceContext,
                    turnNumber,
                    retryGuidance: downgradeReason,
                    ct);
                AccumulateTokens(questionRaw);

                finalStage2Dto = questionDto;
                finalStage2Raw = questionRaw;
                if (versionSwitchNotice is not null)
            {
                pass2Directive = pass2Directive with { VersionSwitchNotice = versionSwitchNotice };
            }

            finalDirective = pass2Directive;
            }
        }

        // 6) 후검증 가드레일 (무응답 데드락 원천 차단 폴백 + 원문 ClauseId 실존 검증 + DB 원문/면책 고지 비파괴 결합)
        var isFinalBriefing = finalDirective.ActionMode == TurnActionMode.FinalBriefing;
        if (!isFinalBriefing && string.IsNullOrWhiteSpace(finalStage2Dto.ResponseMessage))
        {
            finalStage2Dto.NextAction = Stage2NextActions.AskQuestion;
            finalStage2Dto.ResponseMessage = BuildDeterministicFallbackQuestion(finalDirective, contract, templates);
        }

        _sheet.ContractContext.LastAskedRiderScopeIds = isFinalBriefing
            ? new List<string>()
            : finalDirective.PendingRiderScopeIds.ToList();

        if (!isFinalBriefing && finalDirective.RequireVersionResolution)
        {
            _sheet.ContractContext.VersionQuestionAskedCount++;
        }

        var rendered = _guardrail.Apply(
            finalStage2Dto,
            finalDirective,
            version,
            isFinalBriefing,
            contract,
            _sheet.ContractContext.VersionResolutionState);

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

        if (_sheet.CollectedFacts.HasAnyData)
        {
            sb.AppendLine();
            sb.AppendLine($"[기초 사실 수집 (Phase 1, 완료={(_sheet.CollectedFacts.IsComplete ? "Y" : "N")})]");
            if (!string.IsNullOrWhiteSpace(_sheet.CollectedFacts.CauseAxis) || !string.IsNullOrWhiteSpace(_sheet.CollectedFacts.CauseAndCondition))
            {
                var axis = string.IsNullOrWhiteSpace(_sheet.CollectedFacts.CauseAxis) ? string.Empty : $"[{_sheet.CollectedFacts.CauseAxis}] ";
                sb.AppendLine($"  - 원인/증상 : {axis}{_sheet.CollectedFacts.CauseAndCondition ?? "(미수집)"}");
            }
            if (!string.IsNullOrWhiteSpace(_sheet.CollectedFacts.VisitType))
            {
                sb.AppendLine($"  - 진료 형태 : {_sheet.CollectedFacts.VisitType}");
            }
            if (!string.IsNullOrWhiteSpace(_sheet.CollectedFacts.TreatmentsAndCost))
            {
                sb.AppendLine($"  - 처치/비용 : {_sheet.CollectedFacts.TreatmentsAndCost}");
            }
            if (!string.IsNullOrWhiteSpace(_sheet.CollectedFacts.FastTrackExclusionRuleId))
            {
                sb.AppendLine($"  - FastTrack : {_sheet.CollectedFacts.FastTrackExclusionRuleId}");
            }
        }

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
        IReadOnlyList<string> editableFieldIds,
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
            retryGuidance,
            editableFieldIds);

        var forbidReadyForBriefing = !string.IsNullOrWhiteSpace(retryGuidance);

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
                if (forbidReadyForBriefing && isReady)
                {
                    return "C# 엔진 가드에 의해 아직 미해결 확인 사항이 남아 있으므로 ReadyForBriefing을 반환할 수 없습니다. nextAction을 AskQuestion으로 설정하고 responseMessage에 이용자에게 전달할 답변과 질문을 작성해 주세요.";
                }

                if ((!isReady || forbidReadyForBriefing) && string.IsNullOrWhiteSpace(dto.ResponseMessage))
                {
                    return "이용자에게 전달할 응답 본문(responseMessage)이 비어 있을 수 없습니다.";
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
        var priorSubscriptionDate = _sheet.ContractContext.ConfirmedSubscriptionDate;
        var wasAmbiguous = _sheet.ContractContext.VersionResolutionState == VersionResolutionState.Ambiguous;

        ContractCatalogMatcher.InitializeContractContext(
            _sheet,
            contract,
            _settings.Engine.DefaultBaseVersionStrategy);

        // Stage 0에서 미리 확보된 가입시기 단서가 있으면 즉시 해당 판매기간 버전 및 스코프로 동기화
        if (!string.IsNullOrWhiteSpace(priorSubscriptionDate))
        {
            _sheet.ContractContext.ConfirmedSubscriptionDate = priorSubscriptionDate;
            var dateEval = EvaluateSubscriptionDate(contract, priorSubscriptionDate);
            if (dateEval.MatchedVersion is not null)
            {
                _sheet.ContractContext.ActiveBaseVersionId = dateEval.MatchedVersion.VersionId;
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
                ContractCatalogMatcher.SyncRiderStatesForVersion(_sheet, contract, dateEval.MatchedVersion.VersionId);
            }
            else if (dateEval.IsOutOfCatalogRange)
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.OutOfCatalogRange;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = priorSubscriptionDate;
            }
        }
        else if (wasAmbiguous && contract.Manifest.Versions.Count > 1)
        {
            _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
        }

        var templates = _policyRepository.GetDomainTemplates(contract.DomainId);
        var enterFactCollection = _settings.Engine.EnableFactFirstPhase &&
                                  templates.FactCollectionSchema is { RequiredFacts.Count: > 0 } &&
                                  !_sheet.CollectedFacts.IsComplete;

        _stateMachine.OnContractMatched(_sheet, enterFactCollection);
    }

    private void MergeCollectedFacts(Stage1FactCollectionResponseDto dto, ContractActiveMenuDocument activeMenu)
    {
        if (!string.IsNullOrWhiteSpace(dto.CauseAndCondition))
        {
            _sheet.CollectedFacts.CauseAndCondition = dto.CauseAndCondition.Trim();
        }

        if (!string.IsNullOrWhiteSpace(dto.CauseAxis))
        {
            _sheet.CollectedFacts.CauseAxis = dto.CauseAxis.Trim();
        }

        if (!string.IsNullOrWhiteSpace(dto.VisitType))
        {
            _sheet.CollectedFacts.VisitType = dto.VisitType.Trim();
        }

        if (!string.IsNullOrWhiteSpace(dto.TreatmentsAndCost))
        {
            _sheet.CollectedFacts.TreatmentsAndCost = dto.TreatmentsAndCost.Trim();
        }

        if (!string.IsNullOrWhiteSpace(dto.FastTrackExclusionRuleId))
        {
            _sheet.CollectedFacts.FastTrackExclusionRuleId = dto.FastTrackExclusionRuleId.Trim();
        }

        var (allowedTags, _) = ActiveMenuWhitelistGuard.FilterAllowedTags(
            dto.PositiveFactTags ?? Enumerable.Empty<string>(),
            activeMenu);

        foreach (var tag in allowedTags)
        {
            if (!_sheet.CollectedFacts.PositiveFactTags.Contains(tag, StringComparer.Ordinal))
            {
                _sheet.CollectedFacts.PositiveFactTags.Add(tag);
            }
        }
    }

    private static string BuildFactLookupText(
        CollectedFactSheet facts,
        string userGoal,
        string situationSummary,
        string rawUtterance)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(facts.CauseAxis))
        {
            parts.Add($"원인 구분: {facts.CauseAxis}");
        }

        if (!string.IsNullOrWhiteSpace(facts.CauseAndCondition))
        {
            parts.Add($"진단·증상: {facts.CauseAndCondition}");
        }

        if (!string.IsNullOrWhiteSpace(facts.VisitType))
        {
            parts.Add($"진료 형태: {facts.VisitType}");
        }

        if (!string.IsNullOrWhiteSpace(facts.TreatmentsAndCost))
        {
            parts.Add($"처치·비용: {facts.TreatmentsAndCost}");
        }

        if (!string.IsNullOrWhiteSpace(situationSummary))
        {
            parts.Add($"상황 요약: {situationSummary}");
        }

        if (!string.IsNullOrWhiteSpace(userGoal))
        {
            parts.Add($"청구 목적: {userGoal}");
        }

        // 원 발화에 명시된 KCD 코드(예: G47.3, C22 등)는 Phase 1 요약에서 생략되더라도 100% 보존
        if (!string.IsNullOrWhiteSpace(rawUtterance))
        {
            var kcdCodes = KcdCodeRegex.Matches(rawUtterance)
                .Select(m => m.Value.ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (kcdCodes.Count > 0)
            {
                parts.Add($"진단코드: {string.Join(", ", kcdCodes)}");
            }
        }

        return string.Join("\n", parts);
    }

    public static string StripContractProductNames(string text, ContractPolicyPackage contract)
    {
        if (string.IsNullOrWhiteSpace(text) || contract is null)
        {
            return text ?? string.Empty;
        }

        var productNames = new List<string>();
        if (!string.IsNullOrWhiteSpace(contract.Manifest.DisplayName))
        {
            productNames.Add(contract.Manifest.DisplayName);
        }

        if (contract.Manifest.Aliases is { Count: > 0 })
        {
            productNames.AddRange(contract.Manifest.Aliases);
        }

        return KeywordTagMatcher.StripProductNames(text, productNames);
    }

    private static string FormatLexicalHints(IReadOnlyList<LexicalTagHint> hints)
    {
        if (hints is null || hints.Count == 0)
        {
            return "(없음)";
        }

        return string.Join(", ", hints.Select(h => $"{h.TagId}[{h.MatchedTerm}]"));
    }

    private static List<string> ApplyFastTrackExclusionMarkers(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        FastTrackExclusionRule rule)
    {
        var triggerSet = rule.TriggerTags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToHashSet(StringComparer.Ordinal);

        var strictMatchedIds = activeClauses
            .Where(c => string.Equals(c.Bookmark.ExclusionMode, ExclusionModes.StrictShortCircuit, StringComparison.OrdinalIgnoreCase) &&
                        (c.Bookmark.TagLayers.Layer3.Any(triggerSet.Contains) || c.Bookmark.TagLayers.Layer2.Any(triggerSet.Contains)))
            .Select(c => c.Clause.ClauseId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var matchedIds = strictMatchedIds.Count > 0
            ? strictMatchedIds
            : activeClauses
                .Where(c => string.Equals(c.Clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) &&
                            (c.Bookmark.TagLayers.Layer3.Any(triggerSet.Contains) || c.Bookmark.TagLayers.Layer2.Any(triggerSet.Contains)))
                .Select(c => c.Clause.ClauseId)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        if (matchedIds.Count == 0)
        {
            return matchedIds;
        }

        var matchedSet = matchedIds.ToHashSet(StringComparer.Ordinal);
        sheet.ExcludesEntireGoal = true;

        var summaryContent = !string.IsNullOrWhiteSpace(sheet.SituationSummary)
            ? $"{rule.Title} ({sheet.SituationSummary})"
            : rule.Title;

        foreach (var field in sheet.Fields)
        {
            if (!field.SourceClauseIds.Any(matchedSet.Contains))
            {
                continue;
            }

            field.Status = SheetFieldStatus.Filled;
            if (string.IsNullOrWhiteSpace(field.RecordedContent))
            {
                field.RecordedContent = summaryContent;
            }

            field.TriggersExclusion = true;
            foreach (var cid in field.SourceClauseIds.Where(matchedSet.Contains))
            {
                if (!field.TriggeredExclusionClauseIds.Contains(cid, StringComparer.Ordinal))
                {
                    field.TriggeredExclusionClauseIds.Add(cid);
                }
            }
        }

        return matchedIds;
    }

    private static bool UtteranceMentionsRiderContext(string? utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return false;
        }

        return RiderContextKeywords.Any(kw => utterance.Contains(kw, StringComparison.Ordinal));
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
        if (!string.IsNullOrWhiteSpace(goalSummary) && !IsPromptPlaceholderText(goalSummary))
        {
            _sheet.UserGoal = goalSummary.Trim();
        }

        if (!string.IsNullOrWhiteSpace(situationSummary) && !IsPromptPlaceholderText(situationSummary))
        {
            _sheet.SituationSummary = situationSummary.Trim();
        }
    }

    private static bool IsPromptPlaceholderText(string value)
    {
        var trimmed = value.Trim();
        return PromptPlaceholderMarkers.Any(marker => trimmed.Contains(marker, StringComparison.Ordinal));
    }

    private async Task<ChatTurnResponse> BuildOutOfCatalogRangeResponseAsync(
        ContractPolicyPackage contract,
        int turnNumber,
        string trimmedInput,
        SheetTurnSnapshot beforeTurnSnapshot,
        Stopwatch turnStopwatch,
        LlmCompletionResult? lastRaw,
        int? totalPromptTokens,
        int? totalCompletionTokens,
        CancellationToken ct)
    {
        var supportedRange = FormatSupportedVersionRange(contract);
        var dateText = _sheet.ContractContext.UnregisteredSubscriptionDateText
            ?? _sheet.ContractContext.ConfirmedSubscriptionDate
            ?? string.Empty;

        var reply = _promptComposer.RenderOutOfCatalogRangeMessage(contract, dateText, supportedRange);

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "ContractContext",
            EventType = "OutOfCatalogRangeDetected",
            Severity = DiagnosticSeverity.Warning,
            Summary = $"공시 계약서 범위 밖 가입시기 감지 ({dateText} / 공시 범위: {supportedRange}) -> 세션 대기 안내 반환",
            Metrics = new Dictionary<string, string>
            {
                ["MentionedSubscriptionDate"] = dateText,
                ["SupportedRange"] = supportedRange,
                ["VersionResolutionState"] = _sheet.ContractContext.VersionResolutionState.ToString()
            }
        });

        CommitTurnMessages(turnNumber, trimmedInput, reply, citedClauseIds: null);
        await _sessionRepository.SaveAsync(_sheet, ct);
        turnStopwatch.Stop();

        _lastTurnDiff = SheetTurnDiff.Compute(beforeTurnSnapshot, _sheet);
        EmitSheetMirrorDiagnostic(turnNumber, $"사용자 입력: {DiagnosticEventFormatter.TruncatePreview(trimmedInput, 60)}");
        EmitTurnCompletedDiagnostic(turnNumber, turnStopwatch.ElapsedMilliseconds, lastRaw, reply);

        return new ChatTurnResponse
        {
            AssistantMessage = reply,
            SessionId = _sheet.SessionId,
            StateLabel = StateLabel,
            ElapsedMs = turnStopwatch.ElapsedMilliseconds,
            ExtractedThinking = lastRaw?.ExtractedThinking,
            PromptTokens = totalPromptTokens,
            CompletionTokens = totalCompletionTokens
        };
    }

    private void ApplyStage1ContractClues(
        ContractPolicyPackage contract,
        Stage1ContractCluesDto? clues,
        string userUtterance,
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
            var dateEval = EvaluateSubscriptionDate(contract, rawDate);
            if (dateEval.MatchedVersion is not null)
            {
                var previousVersionId = _sheet.ContractContext.ActiveBaseVersionId;
                var newVersionId = dateEval.MatchedVersion.VersionId;
                var versionChanged = !string.IsNullOrWhiteSpace(previousVersionId) &&
                                     !string.Equals(previousVersionId, newVersionId, StringComparison.Ordinal);

                _sheet.ContractContext.ActiveBaseVersionId = newVersionId;
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
                ContractCatalogMatcher.SyncRiderStatesForVersion(_sheet, contract, newVersionId);

                if (versionChanged)
                {
                    var removedProvisoCount = ResetVersionBoundSheetState(_sheet);
                    changes.Add($"VersionSwitched({previousVersionId}->{newVersionId}, ResetProviso={removedProvisoCount})");
                }

                changes.Add($"SubscriptionDate={rawDate} -> Version={newVersionId}");
            }
            else if (dateEval.IsOutOfCatalogRange)
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.OutOfCatalogRange;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = rawDate;
                changes.Add($"SubscriptionDate={rawDate} -> OutOfCatalogRange({dateEval.SupportedRangeText})");
            }
            else if (contract.Manifest.Versions.Count <= 1)
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
                changes.Add($"SubscriptionDate={rawDate} (단일버전 유지)");
            }
            else if (clues.IsSubscriptionDateUnknown)
            {
                _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
                _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
                changes.Add($"SubscriptionDate={rawDate} -> Ambiguous");
            }
            else
            {
                // 예: "2026년"처럼 연도만 답해 복수 버전 경계에 걸린 경우 -> Phase 2 Diff 스캔 시 경계일 기준 전/후 확인 가능하도록 Unresolved 유지
                if (_sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange)
                {
                    _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Unresolved;
                    _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
                }
                changes.Add($"SubscriptionDate={rawDate} -> 경계 미확정(Unresolved 유지)");
            }
        }
        else if (clues.IsSubscriptionDateUnknown &&
                 (_sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved ||
                  _sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange))
        {
            _sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
            _sheet.ContractContext.UnregisteredSubscriptionDateText = null;
            changes.Add("VersionResolutionState=Ambiguous(가입시기 모름)");
        }

        if (clues.RiderUpdates is { Count: > 0 })
        {
            var activeVersionScopeIds = contract.GetActiveScopeIdsForVersion(_sheet.ContractContext.ActiveBaseVersionId);
            var askedSet = _sheet.ContractContext.LastAskedRiderScopeIds
                .ToHashSet(StringComparer.Ordinal);
            var anyAskedMarkedUnknown = false;

            foreach (var ru in clues.RiderUpdates)
            {
                if (string.IsNullOrWhiteSpace(ru.ScopeId) ||
                    !activeVersionScopeIds.Contains(ru.ScopeId.Trim()) ||
                    !contract.ScopesById.TryGetValue(ru.ScopeId.Trim(), out var scope) ||
                    scope.IsMandatory)
                {
                    continue;
                }

                if (!Enum.TryParse<RiderSubscriptionState>(ru.State?.Trim(), ignoreCase: true, out var parsedState) ||
                    parsedState == RiderSubscriptionState.Unasked)
                {
                    continue;
                }

                // RE-04: 묻지도 않은 특약(EligibilityRider / OptionalRider)을 이용자가 특약·담보 맥락을 언급하지 않았는데
                // 선제적으로 Unknown 처리하여 특약 질문 자체를 생략시켜 버리는 현상 차단
                if (parsedState == RiderSubscriptionState.Unknown &&
                    !askedSet.Contains(scope.ScopeId))
                {
                    if (string.Equals(scope.ScopeType, "EligibilityRider", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!UtteranceMentionsRiderContext(userUtterance))
                    {
                        continue;
                    }
                }

                _sheet.ContractContext.RiderStates[scope.ScopeId] = parsedState;
                changes.Add($"Rider[{scope.ScopeId}]={parsedState}");

                if (parsedState == RiderSubscriptionState.Unknown && askedSet.Contains(scope.ScopeId))
                {
                    anyAskedMarkedUnknown = true;
                }
            }

            // 포괄 질문에 대해 이용자가 "모름/아마 있을걸" 등 불확실 응답을 했을 때
            // 직전 질문 대상 특약 중 일부만 Unknown으로 바뀌고 나머지가 Unasked로 남아 데드락이 걸리는 현상 동기화
            if (anyAskedMarkedUnknown && askedSet.Count > 1)
            {
                var explicitlyUpdatedIds = clues.RiderUpdates
                    .Where(u => !string.IsNullOrWhiteSpace(u.ScopeId))
                    .Select(u => u.ScopeId.Trim())
                    .ToHashSet(StringComparer.Ordinal);

                foreach (var askedScopeId in askedSet)
                {
                    if (explicitlyUpdatedIds.Contains(askedScopeId))
                    {
                        continue;
                    }

                    if (_sheet.ContractContext.RiderStates.TryGetValue(askedScopeId, out var cur) &&
                        cur == RiderSubscriptionState.Unasked)
                    {
                        _sheet.ContractContext.RiderStates[askedScopeId] = RiderSubscriptionState.Unknown;
                        changes.Add($"Rider[{askedScopeId}]=Unknown(동반질문 동기화)");
                    }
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

    public sealed record SubscriptionDateMatchResult(
        PolicyVersionEntry? MatchedVersion,
        bool IsParsedDate,
        bool IsOutOfCatalogRange,
        string SupportedRangeText);

    public static string FormatSupportedVersionRange(ContractPolicyPackage contract)
    {
        if (contract?.Manifest?.Versions is null || contract.Manifest.Versions.Count == 0)
        {
            return string.Empty;
        }

        var validVersions = contract.Manifest.Versions
            .Where(v => contract.VersionsById.ContainsKey(v.VersionId) &&
                        DateOnly.TryParse(v.EffectiveFrom, out _))
            .ToList();

        if (validVersions.Count == 0)
        {
            return string.Empty;
        }

        var minFrom = validVersions
            .Select(v => DateOnly.Parse(v.EffectiveFrom))
            .Min();

        var hasOpenEnded = validVersions.Any(v => string.IsNullOrWhiteSpace(v.EffectiveTo));
        if (hasOpenEnded)
        {
            return $"{minFrom:yyyy-MM-dd} ~ 현재";
        }

        var maxTo = validVersions
            .Where(v => DateOnly.TryParse(v.EffectiveTo, out _))
            .Select(v => DateOnly.Parse(v.EffectiveTo!))
            .DefaultIfEmpty(minFrom)
            .Max();

        return $"{minFrom:yyyy-MM-dd} ~ {maxTo:yyyy-MM-dd}";
    }

    public static int ResetVersionBoundSheetState(ConsultationSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var removedProvisoCount = sheet.Fields.RemoveAll(
            f => f.FieldId.StartsWith("proviso::", StringComparison.Ordinal));

        foreach (var field in sheet.Fields)
        {
            field.TriggersExclusion = false;
            field.TriggeredExclusionClauseIds.Clear();
        }

        sheet.ShortCircuitExcluded = false;
        sheet.ShortCircuitBlockedByProviso = false;
        sheet.ExcludesEntireGoal = false;
        sheet.DetectedIssues.Clear();
        sheet.ActivatedClauseIds.Clear();
        sheet.RequestedClauseIds.Clear();
        return removedProvisoCount;
    }

    public static PolicyVersionEntry? MatchVersionByDate(ContractPolicyPackage contract, string rawDateText)
        => EvaluateSubscriptionDate(contract, rawDateText).MatchedVersion;

    public static SubscriptionDateMatchResult EvaluateSubscriptionDate(ContractPolicyPackage contract, string rawDateText)
    {
        var supportedRange = FormatSupportedVersionRange(contract);
        if (string.IsNullOrWhiteSpace(rawDateText) || contract?.Manifest?.Versions is null)
        {
            return new SubscriptionDateMatchResult(null, false, false, supportedRange);
        }

        var currentYear = DateTimeOffset.Now.Year;
        int? year = null;
        int? month = null;
        int? day = null;

        var isoMatch = IsoDateRegex.Match(rawDateText);
        if (isoMatch.Success && isoMatch.Groups["m"].Success)
        {
            year = int.Parse(isoMatch.Groups["y"].Value);
            month = int.Parse(isoMatch.Groups["m"].Value);
            if (isoMatch.Groups["d"].Success && int.TryParse(isoMatch.Groups["d"].Value, out var dVal))
            {
                day = dVal;
            }
        }
        else
        {
            var yearMatch = YearOnlyRegex.Match(rawDateText);
            if (yearMatch.Success)
            {
                year = int.Parse(yearMatch.Groups["y"].Value);
            }
            else
            {
                var shortMatch = ShortYearDateRegex.Match(rawDateText);
                if (shortMatch.Success && int.TryParse(shortMatch.Groups["y"].Value, out var shortY))
                {
                    year = shortY >= 90 ? 1900 + shortY : 2000 + shortY;
                    if (shortMatch.Groups["m"].Success && int.TryParse(shortMatch.Groups["m"].Value, out var sm))
                    {
                        month = sm;
                    }
                    if (shortMatch.Groups["d"].Success && int.TryParse(shortMatch.Groups["d"].Value, out var sd))
                    {
                        day = sd;
                    }
                }
                else if (rawDateText.Contains("재작년", StringComparison.Ordinal))
                {
                    year = currentYear - 2;
                }
                else if (rawDateText.Contains("작년", StringComparison.Ordinal) ||
                         rawDateText.Contains("전년", StringComparison.Ordinal) ||
                         rawDateText.Contains("지난해", StringComparison.Ordinal))
                {
                    year = currentYear - 1;
                }
                else if (rawDateText.Contains("올해", StringComparison.Ordinal) ||
                         rawDateText.Contains("금년", StringComparison.Ordinal))
                {
                    year = currentYear;
                }
                else
                {
                    var agoMatch = YearsAgoRegex.Match(rawDateText);
                    if (agoMatch.Success && int.TryParse(agoMatch.Groups["n"].Value, out var yearsAgo))
                    {
                        year = currentYear - yearsAgo;
                    }
                }
            }
        }

        if (!year.HasValue)
        {
            return new SubscriptionDateMatchResult(null, false, false, supportedRange);
        }

        var validVersions = contract.Manifest.Versions
            .Where(v => contract.VersionsById.ContainsKey(v.VersionId) &&
                        DateOnly.TryParse(v.EffectiveFrom, out _))
            .ToList();

        DateOnly? minCatalogFrom = validVersions.Count > 0
            ? validVersions.Select(v => DateOnly.Parse(v.EffectiveFrom)).Min()
            : null;
        DateOnly? maxCatalogTo = validVersions.Count > 0 && validVersions.All(v => !string.IsNullOrWhiteSpace(v.EffectiveTo) && DateOnly.TryParse(v.EffectiveTo, out _))
            ? validVersions.Select(v => DateOnly.Parse(v.EffectiveTo!)).Max()
            : null;

        // 월 정보가 없는 연도 단위 발화("작년", "2025년")는 해당 연도 전체(1월 1일 ~ 12월 31일)가 단일 버전 구간에 속할 때만 확정
        if (!month.HasValue)
        {
            if (!DateOnly.TryParse($"{year.Value:D4}-01-01", out var yearStart) ||
                !DateOnly.TryParse($"{year.Value:D4}-12-31", out var yearEnd))
            {
                return new SubscriptionDateMatchResult(null, false, false, supportedRange);
            }

            foreach (var v in contract.Manifest.Versions.OrderByDescending(v => v.EffectiveFrom, StringComparer.Ordinal))
            {
                var fromOk = DateOnly.TryParse(v.EffectiveFrom, out var fromDate) && yearStart >= fromDate;
                var toOk = string.IsNullOrWhiteSpace(v.EffectiveTo) ||
                           (DateOnly.TryParse(v.EffectiveTo, out var toDate) && yearEnd <= toDate);

                if (fromOk && toOk && contract.VersionsById.ContainsKey(v.VersionId))
                {
                    return new SubscriptionDateMatchResult(v, true, false, supportedRange);
                }
            }

            var yearOutOfRange = (minCatalogFrom.HasValue && yearEnd < minCatalogFrom.Value) ||
                                 (maxCatalogTo.HasValue && yearStart > maxCatalogTo.Value);

            return new SubscriptionDateMatchResult(null, true, yearOutOfRange, supportedRange);
        }

        var clampedDay = Math.Clamp(day ?? 1, 1, 28);
        if (!DateOnly.TryParse($"{year.Value:D4}-{month.Value:D2}-{clampedDay:D2}", out var parsedDate))
        {
            return new SubscriptionDateMatchResult(null, false, false, supportedRange);
        }

        foreach (var v in contract.Manifest.Versions.OrderByDescending(v => v.EffectiveFrom, StringComparer.Ordinal))
        {
            var fromOk = DateOnly.TryParse(v.EffectiveFrom, out var fromDate) && parsedDate >= fromDate;
            var toOk = string.IsNullOrWhiteSpace(v.EffectiveTo) ||
                       (DateOnly.TryParse(v.EffectiveTo, out var toDate) && parsedDate <= toDate);

            if (fromOk && toOk && contract.VersionsById.ContainsKey(v.VersionId))
            {
                return new SubscriptionDateMatchResult(v, true, false, supportedRange);
            }
        }

        var dateOutOfRange = (minCatalogFrom.HasValue && parsedDate < minCatalogFrom.Value) ||
                             (maxCatalogTo.HasValue && parsedDate > maxCatalogTo.Value);

        return new SubscriptionDateMatchResult(null, true, dateOutOfRange, supportedRange);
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
        IReadOnlyList<string> allowedScopeLockedFieldIds,
        ConsultationSheet sheet)
    {
        var result = new List<SheetFieldUpdateInput>();
        if (updates is null || updates.Count == 0)
        {
            return result;
        }

        var allowedSet = new HashSet<string>(allowedScopeLockedFieldIds, StringComparer.Ordinal);
        var existingById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);

        foreach (var u in updates)
        {
            var fieldId = u.FieldId?.Trim();
            if (string.IsNullOrWhiteSpace(fieldId) || !allowedSet.Contains(fieldId))
            {
                continue;
            }

            if (existingById.TryGetValue(fieldId, out var currentField) &&
                currentField.Status == SheetFieldStatus.Conflict)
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

    private static string BuildDeterministicFallbackQuestion(
        TurnDirective directive,
        ContractPolicyPackage contract,
        DomainMasterTemplates templates)
    {
        if (directive.PendingFieldIds.Count > 0)
        {
            var firstFieldId = directive.PendingFieldIds[0];
            if (templates.SheetFieldsById.TryGetValue(firstFieldId, out var tpl) &&
                !string.IsNullOrWhiteSpace(tpl.Title))
            {
                return $"정확한 약관 대조를 위해 한 가지만 더 확인 부탁드립니다. {tpl.Title} 관련 내용을 편하게 알려주실 수 있을까요? (잘 모르시면 '모름'이라고 답해 주셔도 괜찮습니다.)";
            }
        }

        if (directive.RequireRiderResolution && directive.PendingRiderScopeIds.Count > 0)
        {
            var names = directive.PendingRiderScopeIds
                .Select(id => contract.ScopesById.TryGetValue(id, out var s) ? s.DisplayName : id)
                .ToList();
            return $"말씀해 주신 내용을 바탕으로 확인 중입니다. 혹시 가입하신 보험에 {string.Join(", ", names)} 담보가 포함되어 있는지 아시나요? (보험증권 확인이 어렵거나 잘 모르시면 '모름'이라고 말씀해 주셔도 조건별로 안내해 드릴 수 있습니다.)";
        }

        if (directive.RequireVersionResolution && directive.PendingBoundaryDates.Count > 0)
        {
            return $"약관 개정 기준일({string.Join(", ", directive.PendingBoundaryDates)}) 전후에 따라 기준이 달라질 수 있어, 대략적인 보험 가입 시기를 알고 계신지 여쭤봅니다. (잘 모르시면 '모름'이라고 말씀해 주셔도 괜찮습니다.)";
        }

        return "정확한 안내를 위해 어떤 증상이나 진단으로 병원에서 어떤 진료를 받으셨는지 조금만 더 말씀해 주실 수 있을까요?";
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
            var provisoPending = directive.PendingFieldIds.Where(SheetComposer.IsProvisoFieldId).ToList();
            if (provisoPending.Count > 0)
            {
                reasons.Add($"예외 단서('다만, ~는 보상') 충족 여부 확인이 필요한 항목이 열려 있습니다({string.Join(", ", provisoPending)}). 임의로 미충족을 추정하지 말고 해당 조항 원문의 예외 조건을 이용자에게 직접 질문해 주세요.");
            }

            var normalPending = directive.PendingFieldIds.Where(id => !SheetComposer.IsProvisoFieldId(id)).ToList();
            if (normalPending.Count > 0)
            {
                reasons.Add($"아직 미작성(Pending) 항목이 남아 있습니다({string.Join(", ", normalPending)}).");
            }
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
        var totalActiveChars = activation.ActiveClauses.Sum(c => c.Clause.Text?.Length ?? 0);
        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = _sheet.SessionId,
            TurnNumber = turnNumber,
            Stage = "DetEngine",
            EventType = "DeterministicEngineEvaluated",
            Severity = DiagnosticSeverity.Step,
            Summary = $"C# 엔진 완료 (조항 {activation.ActiveClauses.Count}개 ON / {totalActiveChars:N0}자, 신규 시트항목 {compose.NewlyAddedFieldIds.Count}개, Action={directive.ActionMode})",
            Metrics = new Dictionary<string, string>
            {
                ["CumulativeTags"] = string.Join(", ", activation.CumulativeTags),
                ["ActiveChars"] = $"{totalActiveChars}",
                ["ConfirmedMatchedTerms"] = _sheet.ConfirmedMatchedTerms.Count > 0 ? string.Join(", ", _sheet.ConfirmedMatchedTerms) : "(없음)",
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

    private void EmitTurnCompletedDiagnostic(int turnNumber, long elapsedMs, LlmCompletionResult? lastRaw, string storedSummary)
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
                ["LastLlmElapsedMs"] = $"{lastRaw?.ElapsedMs ?? 0}ms"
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
