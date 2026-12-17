using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Core.Engine;

/// <summary>
/// Stage 0 / Stage 1 / Stage 2 프롬프트 블록 동적 조립기.
/// - KV/Prompt Cache 최적화: 불변 시스템 지시문·메뉴판을 메시지 상단(system)에 고정하고,
///   매 턴 변하는 시트 스냅샷·최근 대화창·디렉티브를 하단에 배치합니다.
/// - Stage 2: 00_common_rules.md + 확정된 단일 행동 모드(mode_questionize / mode_conflict / mode_final_briefing)를 결합하며,
///   [SOURCE_CLAUSES](판정 기준 원문)와 [OPERATIONAL_CONTEXT_ISSUES](보조 쟁점)를 물리적으로 분리 주입합니다.
/// </summary>
public sealed class PromptBlockComposer
{
    private static readonly JsonSerializerOptions PromptJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IPromptProvider _promptProvider;
    private readonly InterFacerSettings _settings;

    public PromptBlockComposer(IPromptProvider promptProvider, InterFacerSettings settings)
    {
        _promptProvider = promptProvider ?? throw new ArgumentNullException(nameof(promptProvider));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public IReadOnlyList<LlmChatMessage> BuildStage0Messages(
        ConsultationSheet sheet,
        string currentUserMessage,
        IReadOnlyList<ContractPolicyPackage> allContracts,
        ContractMatchResult matchResult)
    {
        var profile = _settings.Llm.ResolveEffectiveProfile(LlmStageRole.Stage0Context);
        var templatePath = !string.IsNullOrWhiteSpace(profile.SystemPromptPath)
            ? profile.SystemPromptPath
            : "data/prompts/stage0_context_gathering.md";

        var supportedCatalog = allContracts.Select(c => new
        {
            contractGroupId = c.ContractGroupId,
            displayName = c.Manifest.DisplayName,
            aliases = c.Manifest.Aliases,
            productTags = c.Manifest.ProductTags,
            categoryKeywords = c.Manifest.CategoryKeywords,
            versionCount = c.Manifest.Versions.Count,
            hasMultipleVersions = c.Manifest.Versions.Count > 1
        });

        var systemPrompt = _promptProvider.LoadPrompt(templatePath)
            .Replace("{{SUPPORTED_CONTRACTS_JSON}}", JsonSerializer.Serialize(supportedCatalog, PromptJsonOptions));

        var messages = new List<LlmChatMessage>
        {
            LlmChatMessage.System(systemPrompt)
        };

        AppendRecentHistory(messages, sheet);

        var dynamicPayload = new
        {
            currentSituation = new
            {
                userGoal = sheet.UserGoal,
                situationSummary = sheet.SituationSummary
            },
            contractMatchCandidates = matchResult.Candidates.Select(c => new
            {
                contractGroupId = c.ContractGroupId,
                displayName = c.DisplayName,
                matchedTerm = c.MatchedTerm,
                matchSource = c.MatchSource.ToString()
            }),
            latestUserMessage = currentUserMessage
        };

        var userContent = new StringBuilder();
        userContent.AppendLine("## 현재 초반 파악 상태 및 후보 상품 (`[CONTEXT_GATHERING_INPUT]`)");
        userContent.AppendLine(JsonSerializer.Serialize(dynamicPayload, PromptJsonOptions));
        messages.Add(LlmChatMessage.User(userContent.ToString().TrimEnd()));

        return messages;
    }

    public IReadOnlyList<LlmChatMessage> BuildStage1Messages(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        string utteranceToAnalyze,
        bool isMergedContextGatheringTurn,
        DomainMasterTemplates? templates = null,
        IReadOnlyList<LexicalTagHint>? lexicalHints = null)
    {
        var profile = _settings.Llm.ResolveEffectiveProfile(LlmStageRole.Stage1Analyzer);
        var templatePath = !string.IsNullOrWhiteSpace(profile.SystemPromptPath)
            ? profile.SystemPromptPath
            : "data/prompts/stage1_analyzer.md";

        var effectiveMenu = contract.GetActiveMenuForVersion(
            sheet.ContractContext.ActiveBaseVersionId,
            sheet.ContractContext.VersionResolutionState);
        var compactMenuJson = ActiveMenuWhitelistGuard.RenderCompactPromptMenuJson(effectiveMenu);
        var routingExamplesJson = RenderTagRoutingExamplesJson(templates, effectiveMenu);
        var rawTemplate = _promptProvider.LoadPrompt(templatePath);

        // 정적 프리픽스 고정: 시스템 프롬프트에는 계약 전용 메뉴판과 태그 탐색 예시만 고정하고, 매 턴 바뀌는 시트는 하단 user 메시지에 배치
        var systemPrompt = rawTemplate
            .Replace("{{ACTIVE_CONTRACT_MENU_JSON}}", compactMenuJson)
            .Replace("{{TAG_ROUTING_EXAMPLES_JSON}}", routingExamplesJson)
            .Replace("{{CURRENT_SHEET_SUMMARY_JSON}}", "(아래 사용자 메시지의 [CURRENT_SHEET_SUMMARY] 참조)");

        var messages = new List<LlmChatMessage>
        {
            LlmChatMessage.System(systemPrompt)
        };

        AppendRecentHistory(messages, sheet);

        var availableRiders = contract.GetActiveScopesForVersion(sheet.ContractContext.ActiveBaseVersionId)
            .Where(s => !s.IsMandatory)
            .Select(s => new
            {
                scopeId = s.ScopeId,
                displayName = s.DisplayName,
                currentState = sheet.ContractContext.RiderStates.TryGetValue(s.ScopeId, out var st)
                    ? st.ToString()
                    : RiderSubscriptionState.Unasked.ToString()
            });

        var sheetSummary = new
        {
            userGoal = sheet.UserGoal,
            situationSummary = sheet.SituationSummary,
            contract = new
            {
                contractGroupId = contract.ContractGroupId,
                displayName = contract.Manifest.DisplayName,
                versionResolutionState = sheet.ContractContext.VersionResolutionState.ToString(),
                confirmedSubscriptionDate = sheet.ContractContext.ConfirmedSubscriptionDate,
                currentlyAskedRiderScopeIds = sheet.ContractContext.LastAskedRiderScopeIds,
                availableRiders
            },
            fields = sheet.Fields.Select(f => new
            {
                fieldId = f.FieldId,
                title = f.Title,
                status = f.Status.ToString(),
                recordedContent = f.RecordedContent,
                conflictingContent = f.ConflictingContent
            })
        };

        var sb = new StringBuilder();
        sb.AppendLine("## 현재 상담 시트 요약 및 열린 항목 (`[CURRENT_SHEET_SUMMARY]`)");
        sb.AppendLine(JsonSerializer.Serialize(sheetSummary, PromptJsonOptions));
        sb.AppendLine();
        sb.AppendLine(isMergedContextGatheringTurn
            ? "## 분석 대상 이용자 누적 발화 (초반 상황 수집 + 계약 확정 통합 컨텍스트)"
            : "## 분석 대상 이용자 최신 발화");
        sb.AppendLine(utteranceToAnalyze);
        AppendLexicalCandidateHintsSection(sb, lexicalHints);

        messages.Add(LlmChatMessage.User(sb.ToString().TrimEnd()));
        return messages;
    }

    public IReadOnlyList<LlmChatMessage> BuildFactCollectionMessages(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        DomainMasterTemplates templates,
        string utteranceToAnalyze,
        bool isMergedContextGatheringTurn,
        IReadOnlyList<LexicalTagHint>? lexicalHints = null)
    {
        var templatePath = !string.IsNullOrWhiteSpace(_settings.Engine.FactCollectionPromptPath)
            ? _settings.Engine.FactCollectionPromptPath
            : "data/prompts/stage1_fact_collection.md";

        var schemaJson = templates.FactCollectionSchema is not null
            ? JsonSerializer.Serialize(templates.FactCollectionSchema, PromptJsonOptions)
            : "{}";
        var effectiveMenu = contract.GetActiveMenuForVersion(
            sheet.ContractContext.ActiveBaseVersionId,
            sheet.ContractContext.VersionResolutionState);
        var compactMenuJson = ActiveMenuWhitelistGuard.RenderCompactPromptMenuJson(effectiveMenu);
        var routingExamplesJson = RenderTagRoutingExamplesJson(templates, effectiveMenu);

        var rawTemplate = _promptProvider.LoadPrompt(templatePath);
        var systemPrompt = rawTemplate
            .Replace("{{FACT_COLLECTION_SCHEMA_JSON}}", schemaJson)
            .Replace("{{ACTIVE_CONTRACT_MENU_JSON}}", compactMenuJson)
            .Replace("{{TAG_ROUTING_EXAMPLES_JSON}}", routingExamplesJson);

        var messages = new List<LlmChatMessage>
        {
            LlmChatMessage.System(systemPrompt)
        };

        AppendRecentHistory(messages, sheet);

        var availableRiders = contract.GetActiveScopesForVersion(sheet.ContractContext.ActiveBaseVersionId)
            .Where(s => !s.IsMandatory)
            .Select(s => new
            {
                scopeId = s.ScopeId,
                displayName = s.DisplayName,
                currentState = sheet.ContractContext.RiderStates.TryGetValue(s.ScopeId, out var st)
                    ? st.ToString()
                    : RiderSubscriptionState.Unasked.ToString()
            });

        var hasMultipleVersions = contract.Manifest.Versions.Count > 1;
        var needsSubscriptionDateCheck =
            hasMultipleVersions &&
            sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved &&
            !sheet.CollectedFacts.SubscriptionDateAsked;

        var payload = new
        {
            userGoal = sheet.UserGoal,
            situationSummary = sheet.SituationSummary,
            contract = new
            {
                contractGroupId = contract.ContractGroupId,
                displayName = contract.Manifest.DisplayName,
                hasMultipleVersions,
                needsSubscriptionDateCheck,
                versionResolutionState = sheet.ContractContext.VersionResolutionState.ToString(),
                activeBaseVersionId = sheet.ContractContext.ActiveBaseVersionId,
                confirmedSubscriptionDate = sheet.ContractContext.ConfirmedSubscriptionDate,
                availableVersionRanges = hasMultipleVersions
                    ? contract.Manifest.Versions.Select(v => new
                    {
                        versionId = v.VersionId,
                        generationLabel = v.GenerationLabel,
                        effectiveFrom = v.EffectiveFrom,
                        effectiveTo = v.EffectiveTo ?? "현재"
                    })
                    : null,
                availableRiders
            },
            collectedFacts = sheet.CollectedFacts
        };

        var sb = new StringBuilder();
        sb.AppendLine("## 현재 기초 사실 수집 상태 (`[FACT_COLLECTION_STATE]`)");
        sb.AppendLine(JsonSerializer.Serialize(payload, PromptJsonOptions));
        sb.AppendLine();
        sb.AppendLine(isMergedContextGatheringTurn
            ? "## 분석 대상 이용자 누적 발화 (초반 상황 수집 + 계약 확정 통합 컨텍스트)"
            : "## 분석 대상 이용자 최신 발화");
        sb.AppendLine(utteranceToAnalyze);
        AppendLexicalCandidateHintsSection(sb, lexicalHints);

        messages.Add(LlmChatMessage.User(sb.ToString().TrimEnd()));
        return messages;
    }

    public IReadOnlyList<LlmChatMessage> BuildStage2Messages(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        DomainMasterTemplates templates,
        TurnDirective directive,
        IReadOnlyList<string> newlyComposedFieldIds,
        string latestUserUtterance,
        string? retryGuidance = null,
        IReadOnlyList<string>? editableFieldIds = null)
    {
        var stage2Dir = string.IsNullOrWhiteSpace(_settings.Engine.Stage2PromptsDirectory)
            ? "data/prompts/stage2"
            : _settings.Engine.Stage2PromptsDirectory;

        var profile = _settings.Llm.ResolveEffectiveProfile(LlmStageRole.Stage2Reasoner);
        var commonPath = !string.IsNullOrWhiteSpace(profile.SystemPromptPath)
            ? profile.SystemPromptPath
            : Path.Combine(stage2Dir, "00_common_rules.md");

        var modeFileName = directive.ActionMode switch
        {
            TurnActionMode.ResolveConflict => "mode_conflict.md",
            TurnActionMode.FinalBriefing => "mode_final_briefing.md",
            _ => "mode_questionize.md"
        };

        var modePath = Path.Combine(stage2Dir, modeFileName);
        var commonBlock = _promptProvider.LoadPrompt(commonPath);
        var modeBlock = _promptProvider.LoadPrompt(modePath);

        // 정적 프리픽스: 00_common_rules.md + 단일 활성 행동 모드 결합
        var systemPrompt = $"{commonBlock.TrimEnd()}\n\n{modeBlock.TrimStart()}";

        var messages = new List<LlmChatMessage>
        {
            LlmChatMessage.System(systemPrompt)
        };

        AppendRecentHistory(messages, sheet);

        var effectiveEditableFieldIds = editableFieldIds
            ?? sheet.Fields
                .Where(f => f.Status == SheetFieldStatus.Pending ||
                            newlyComposedFieldIds.Contains(f.FieldId, StringComparer.Ordinal))
                .Select(f => f.FieldId)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        var useExplorationOutline = _settings.Engine.EnableExplorationOutlineMode &&
                                    directive.ActionMode != TurnActionMode.FinalBriefing;

        ClauseContextProjector.ExplorationClauseProjection? explorationProjection = null;
        ClauseContextProjector.FinalBriefingClauseProjection? briefingProjection = null;
        IReadOnlyList<ActiveClauseContext> statuteSourceClauses;

        if (useExplorationOutline)
        {
            explorationProjection = ClauseContextProjector.BuildExplorationProjection(
                sheet,
                directive,
                effectiveEditableFieldIds,
                _settings.Engine.ExplorationOutlinePreviewChars);
            statuteSourceClauses = explorationProjection.FocusClauses;
        }
        else
        {
            briefingProjection = ClauseContextProjector.BuildFinalBriefingProjection(directive);
            statuteSourceClauses = directive.ActiveClauses;
        }

        static object ProjectFullClause(ActiveClauseContext c) => new
        {
            clauseId = c.Clause.ClauseId,
            scopeId = c.Clause.ScopeId,
            clauseRole = c.Clause.ClauseRole,
            coverageItem = c.Clause.CoverageItem,
            exclusionMode = c.Bookmark.ExclusionMode,
            exclusionScope = c.Bookmark.EffectiveExclusionScope,
            statuteRefIds = c.Bookmark.StatuteRefIds.Count > 0 ? c.Bookmark.StatuteRefIds : null,
            clauseSpecificNote = c.Bookmark.ClauseSpecificNote,
            articleTitle = c.Clause.ArticleTitle,
            breadcrumb = c.Clause.Breadcrumb,
            parentLeadText = c.Clause.ParentLeadText,
            text = c.Clause.Text
        };

        // 활성 조항들에 찍힌 법령 좌표(statuteRefIds) 중 법령 사전(master_statute_template.json)에 등록된 항목만 추출
        var referencedStatutesPayload = statuteSourceClauses
            .SelectMany(c => c.Bookmark.StatuteRefIds.Select(statuteRefId => (StatuteRefId: statuteRefId, ClauseId: c.Clause.ClauseId)))
            .GroupBy(x => x.StatuteRefId, StringComparer.Ordinal)
            .Where(g => templates.StatuteEntriesById.ContainsKey(g.Key))
            .Select(g =>
            {
                var entry = templates.StatuteEntriesById[g.Key];
                return new
                {
                    statuteRefId = entry.StatuteRefId,
                    lawTitle = entry.LawTitle,
                    lawCategory = entry.LawCategory,
                    provisions = entry.Provisions,
                    contentText = entry.ContentText,
                    checkPointNote = entry.CheckPointNote,
                    citedByClauseIds = g.Select(x => x.ClauseId).Distinct(StringComparer.Ordinal).ToList()
                };
            })
            .ToList();

        var pendingRiderScopes = directive.PendingRiderScopeIds.Select(scopeId => new
        {
            scopeId,
            displayName = contract.ScopesById.TryGetValue(scopeId, out var def) ? def.DisplayName : scopeId
        });

        var suppressedForUnknown = ScopePrerequisiteEvaluator.GetSuppressedScopeViolatedFieldIds(
            contract,
            sheet,
            null);

        var activeVersionScopeIds = contract.GetActiveScopeIdsForVersion(sheet.ContractContext.ActiveBaseVersionId);
        var unknownRiderScopes = sheet.ContractContext.RiderStates
            .Where(kvp => activeVersionScopeIds.Contains(kvp.Key) &&
                          kvp.Value == RiderSubscriptionState.Unknown &&
                          !suppressedForUnknown.ContainsKey(kvp.Key))
            .Select(kvp => new
            {
                scopeId = kvp.Key,
                displayName = contract.ScopesById.TryGetValue(kvp.Key, out var def) ? def.DisplayName : kvp.Key
            })
            .ToList();

        PolicyVersionEntry? activeVersionInfo = null;
        if (!string.IsNullOrWhiteSpace(sheet.ContractContext.ActiveBaseVersionId) &&
            contract.VersionsById.TryGetValue(sheet.ContractContext.ActiveBaseVersionId, out var activeVerPkg))
        {
            activeVersionInfo = activeVerPkg.VersionInfo;
        }

        var hasVersionDiffCaveat =
            contract.Manifest.Versions.Count > 1 &&
            sheet.ContractContext.VersionResolutionState == VersionResolutionState.Ambiguous &&
            directive.MatchedDiffs.Count > 0;

        // 가입시기 미상(Ambiguous) + Diff 해당 시, 현재 활성 조항 중 다른 판매기간 버전과 원문이 실제로 달라진 조항을
        // C#이 결정론적으로 대조 추출(면책 모드 변화 > Exclusion > Coverage/Limit 우선순위)하여 Stage 2에 독립 섹션으로 주입
        var versionDiffClauseComparisons = new List<object>();
        if (hasVersionDiffCaveat &&
            !string.IsNullOrWhiteSpace(sheet.ContractContext.ActiveBaseVersionId) &&
            contract.VersionsById.TryGetValue(sheet.ContractContext.ActiveBaseVersionId, out var currentVersionPkg))
        {
            var activatedTagSet = sheet.ActivatedTags.ToHashSet(StringComparer.Ordinal);
            var comparisons = CrossVersionClauseComparer.FindComparisonsForActiveClauses(
                contract,
                currentVersionPkg,
                directive.ActiveClauses,
                activatedTagSet,
                maxResults: 8);

            foreach (var cmp in comparisons)
            {
                versionDiffClauseComparisons.Add(new
                {
                    matchKind = cmp.MatchKind,
                    clauseId = cmp.CurrentClause.ClauseId,
                    articleTitle = cmp.CurrentClause.ArticleTitle,
                    clauseRole = cmp.CurrentClause.ClauseRole,
                    currentVersionId = cmp.CurrentVersionInfo.VersionId,
                    currentGeneration = cmp.CurrentVersionInfo.GenerationLabel,
                    currentEffectiveRange = $"{cmp.CurrentVersionInfo.EffectiveFrom} ~ {cmp.CurrentVersionInfo.EffectiveTo ?? "현재"}",
                    currentExclusionMode = cmp.CurrentBookmark.ExclusionMode,
                    otherVersionId = cmp.OtherVersionInfo.VersionId,
                    otherGeneration = cmp.OtherVersionInfo.GenerationLabel,
                    otherEffectiveRange = $"{cmp.OtherVersionInfo.EffectiveFrom} ~ {cmp.OtherVersionInfo.EffectiveTo ?? "현재"}",
                    otherClauseId = cmp.OtherClause.ClauseId,
                    otherArticleTitle = cmp.OtherClause.ArticleTitle,
                    otherClauseRole = cmp.OtherClause.ClauseRole,
                    otherExclusionMode = cmp.OtherExclusionMode,
                    matchedLayer3Tags = cmp.MatchedLayer3Tags.Count > 0 ? cmp.MatchedLayer3Tags : null,
                    otherVersionText = cmp.OtherClause.Text
                });
            }
        }

        var sheetPayload = new
        {
            userGoal = sheet.UserGoal,
            situationSummary = sheet.SituationSummary,
            collectedFacts = sheet.CollectedFacts.HasAnyData ? sheet.CollectedFacts : null,
            contractContext = new
            {
                contractGroupId = contract.ContractGroupId,
                displayName = contract.Manifest.DisplayName,
                activeBaseVersionId = sheet.ContractContext.ActiveBaseVersionId,
                activeVersionGenerationLabel = activeVersionInfo?.GenerationLabel,
                activeVersionEffectiveRange = activeVersionInfo is not null
                    ? $"{activeVersionInfo.EffectiveFrom} ~ {activeVersionInfo.EffectiveTo ?? "현재"}"
                    : null,
                versionResolutionState = sheet.ContractContext.VersionResolutionState.ToString(),
                confirmedSubscriptionDate = sheet.ContractContext.ConfirmedSubscriptionDate,
                hasVersionDiffCaveat,
                riderStates = sheet.ContractContext.RiderStates
                    .Where(kvp => activeVersionScopeIds.Contains(kvp.Key))
                    .ToDictionary(
                        kvp => kvp.Key,
                        kvp => new
                        {
                            displayName = contract.ScopesById.TryGetValue(kvp.Key, out var sd) ? sd.DisplayName : kvp.Key,
                            state = kvp.Value.ToString()
                        })
            },
            newlyComposedFieldIds,
            editableFieldIds = effectiveEditableFieldIds,
            fields = sheet.Fields.Select(f =>
            {
                templates.SheetFieldsById.TryGetValue(f.FieldId, out var tpl);
                var isProviso = SheetComposer.IsProvisoFieldId(f.FieldId);
                return new
                {
                    fieldId = f.FieldId,
                    title = f.Title,
                    status = f.Status.ToString(),
                    recordedContent = f.RecordedContent,
                    conflictingContent = f.ConflictingContent,
                    triggersExclusion = f.TriggersExclusion,
                    triggeredExclusionClauseIds = f.TriggeredExclusionClauseIds,
                    sourceClauseIds = f.SourceClauseIds,
                    writingGuide = tpl?.WritingGuide ?? (isProviso
                        ? "연결된 sourceClauseIds 원문의 예외 단서('다만, ~는 보상' 등 기한·조건) 충족 사실을 기입. 이용자 발화에 아직 단서 사실이 없으면 임의 추정 금지, Pending 유지 후 질문."
                        : null),
                    questionHint = tpl?.QuestionHint ?? (isProviso
                        ? "원문 예외 단서 조건(분만예정일·가입일 간격, 진단코드, 허가사항 등)을 비전문가 일상어로 확인 질문 (모른다고 답하면 Unknown 처리)"
                        : null),
                    documentCheckHint = f.DocumentCheckHint ?? tpl?.DefaultDocHint
                };
            })
        };

        var directivesPayload = new
        {
            actionMode = directive.ActionMode.ToString(),
            requireVersionResolution = directive.RequireVersionResolution,
            pendingBoundaryDates = directive.PendingBoundaryDates,
            matchedDiffSummaries = directive.MatchedDiffs.Select(d => new
            {
                diffId = d.DiffId,
                boundaryDate = d.BoundaryDate,
                summary = d.Summary
            }),
            versionDiffClauseComparisons = versionDiffClauseComparisons.Count > 0
                ? versionDiffClauseComparisons
                : null,
            requireRiderResolution = directive.RequireRiderResolution,
            pendingRiderScopes,
            unknownRiderScopes,
            conflictFieldIds = directive.ConflictFieldIds,
            pendingFieldIds = directive.PendingFieldIds,
            decisiveUnknownFieldIds = directive.DecisiveUnknownFieldIds,
            shortCircuitExcluded = directive.ShortCircuitExcluded,
            shortCircuitBlockedByProviso = directive.ShortCircuitBlockedByProviso,
            shortCircuitClauseIds = directive.ShortCircuitClauseIds,
            versionSwitchNotice = directive.VersionSwitchNotice,
            retryGuidance
        };

        var operationalIssuesPayload = sheet.DetectedIssues.Select(i => new
        {
            issueId = i.IssueId,
            sourceClauseId = i.SourceClauseId,
            title = i.Title,
            summary = i.Summary,
            documentCheckPoints = i.DocumentCheckPoints
        });

        var sb = new StringBuilder();
        if (useExplorationOutline && explorationProjection is not null)
        {
            sb.AppendLine("## 1-A. 탐색·면책 판별 핵심 원문 (`[EXPLORATION_FOCUS_CLAUSES]` — 시트 기입·단서 질문·면책 마킹 기준)");
            sb.AppendLine(JsonSerializer.Serialize(explorationProjection.FocusClauses.Select(ProjectFullClause), PromptJsonOptions));
            sb.AppendLine();
            if (explorationProjection.OutlineIndex.Count > 0)
            {
                sb.AppendLine("## 1-B. 기타 활성 약관 경량 목차 (`[EXPLORATION_CLAUSE_INDEX]` — 내부 탐색 참조용, 최종 브리핑에서 전문 확인이 꼭 필요한 조항은 requestedClauseIds에 기재)");
                var outlinePayload = explorationProjection.OutlineIndex.Select(o => new
                {
                    clauseId = o.ClauseId,
                    scopeId = o.ScopeId,
                    clauseRole = o.ClauseRole,
                    coverageItem = o.CoverageItem,
                    articleTitle = o.ArticleTitle,
                    breadcrumb = o.Breadcrumb,
                    exclusionMode = o.ExclusionMode,
                    exclusionScope = o.ExclusionScope,
                    briefPreview = o.BriefPreview
                });
                sb.AppendLine(JsonSerializer.Serialize(outlinePayload, PromptJsonOptions));
                sb.AppendLine();
            }
        }
        else if (briefingProjection is not null)
        {
            sb.AppendLine("## 1-A. 보장·정의·한도 원문 (`[SOURCE_CLAUSES: COVERAGE_AND_LIMIT]` — 특칙 조항이 일반 보장보다 우선 적용)");
            sb.AppendLine(JsonSerializer.Serialize(briefingProjection.CoverageAndLimitClauses.Select(ProjectFullClause), PromptJsonOptions));
            sb.AppendLine();
            sb.AppendLine("## 1-B. 보상 제외(면책) 및 예외 단서 원문 (`[SOURCE_CLAUSES: EXCLUSION_AND_PROVISO]` — 면책·예외 단서 독립 보존 영역)");
            sb.AppendLine(JsonSerializer.Serialize(briefingProjection.ExclusionClauses.Select(ProjectFullClause), PromptJsonOptions));
            sb.AppendLine();
            if (briefingProjection.ProcedureAndSpecialClauses.Count > 0)
            {
                sb.AppendLine("## 1-C. 계약 특칙·절차 원문 (`[SOURCE_CLAUSES: PROCEDURE_AND_SPECIAL]` — 계약 후 알릴 의무·청구 절차 등)");
                sb.AppendLine(JsonSerializer.Serialize(briefingProjection.ProcedureAndSpecialClauses.Select(ProjectFullClause), PromptJsonOptions));
                sb.AppendLine();
            }
        }
        if (referencedStatutesPayload.Count > 0)
        {
            sb.AppendLine("## 1-D. 약관 내 인용 법령·시행령·고시 사전 (`[REFERENCED_STATUTES]` — 원문 내 법령 용어·범위 해석 참조)");
            sb.AppendLine(JsonSerializer.Serialize(referencedStatutesPayload, PromptJsonOptions));
            sb.AppendLine();
        }
        sb.AppendLine("## 2. 현재 상담 시트 (`[CONSULTATION_SHEET]`)");
        sb.AppendLine(JsonSerializer.Serialize(sheetPayload, PromptJsonOptions));
        sb.AppendLine();
        sb.AppendLine("## 3. C# 엔진 행동 지시 (`[ENGINE_DIRECTIVES]`)");
        sb.AppendLine(JsonSerializer.Serialize(directivesPayload, PromptJsonOptions));
        sb.AppendLine();
        sb.AppendLine("## 4. 보조 실무 맥락 쟁점 (`[OPERATIONAL_CONTEXT_ISSUES]` — 원문에 없는 신규 면책 요건 창작 절대 금지, 서류 가이던스 전용)");
        sb.AppendLine(JsonSerializer.Serialize(operationalIssuesPayload, PromptJsonOptions));
        sb.AppendLine();
        sb.AppendLine("## 5. 이용자 최신 발화 (`[LATEST_USER_UTTERANCE]`)");
        sb.AppendLine(latestUserUtterance);
        if (versionDiffClauseComparisons.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 6. [최우선 주의] 가입시기 미확인(Ambiguous) — 이전 판매기간·세대 약관 원문 차이 (`[CROSS_VERSION_DIFF_WARNING]`)");
            sb.AppendLine("※ 이용자의 가입시기가 확인되지 않아 최신 약관으로 우선 조회했으나, 아래 조항은 이전 판매기간·세대와 보장/면책 기준 자체가 다릅니다. 반드시 본문 첫 결론과 [추가 확인이 필요한 사항] 모두에서 경계일(boundaryDate) 이전 세대/기간 원문 기준과 이후 세대/기간 원문 기준(보상 가능/제외 여부 및 핵심 한도·공제 차이 포함)을 양쪽으로 명확히 분기 안내하십시오.");
            sb.AppendLine(JsonSerializer.Serialize(versionDiffClauseComparisons, PromptJsonOptions));
        }
        if (!string.IsNullOrWhiteSpace(directive.VersionSwitchNotice))
        {
            sb.AppendLine();
            sb.AppendLine("## [최우선 주의] 적용 약관 버전 전환 재판단 (`[VERSION_SWITCH_RE_EVALUATE]`)");
            sb.AppendLine(directive.VersionSwitchNotice);
        }

        messages.Add(LlmChatMessage.User(sb.ToString().TrimEnd()));
        return messages;
    }

    public string RenderOutOfCatalogRangeMessage(
        ContractPolicyPackage contract,
        string? subscriptionDateText,
        string supportedRangeText)
    {
        ArgumentNullException.ThrowIfNull(contract);

        var dateLabel = string.IsNullOrWhiteSpace(subscriptionDateText)
            ? "말씀하신 시기"
            : subscriptionDateText.Trim();
        var productName = string.IsNullOrWhiteSpace(contract.Manifest.DisplayName)
            ? contract.ContractGroupId
            : contract.Manifest.DisplayName.Trim();
        var rangeLabel = string.IsNullOrWhiteSpace(supportedRangeText)
            ? "공시된 계약서 판매기간"
            : supportedRangeText.Trim();

        string? template = null;
        var path = _settings.Engine.OutOfCatalogRangePath;
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                template = _promptProvider.LoadPrompt(path);
            }
            catch
            {
                template = null;
            }
        }

        if (string.IsNullOrWhiteSpace(template))
        {
            template =
                "말씀하신 {{SUBSCRIPTION_DATE}} 가입 계약은 현재 해당 보험사에서 공시된 '{{PRODUCT_NAME}}' 계약서(약관) 범위({{SUPPORTED_RANGE}}) 밖의 기간에 해당하여, 약관 원문과 직접 대조해 정확한 보장 기준을 안내해 드리기 어렵습니다.\n\n" +
                "혹시 가입일(또는 전환·재가입일)을 잘못 기억하셨거나 정정하실 날짜가 있다면 바로 이어서 말씀해 주시면 즉시 다시 확인해 드리겠습니다.";
        }

        return template
            .Replace("{{SUBSCRIPTION_DATE}}", dateLabel)
            .Replace("{{PRODUCT_NAME}}", productName)
            .Replace("{{SUPPORTED_RANGE}}", rangeLabel)
            .Trim();
    }

    private static void AppendLexicalCandidateHintsSection(
        StringBuilder sb,
        IReadOnlyList<LexicalTagHint>? lexicalHints)
    {
        if (lexicalHints is not { Count: > 0 })
        {
            return;
        }

        var payload = lexicalHints.Select(h => new
        {
            tagId = h.TagId,
            matchedTerm = h.MatchedTerm,
            isKcdCode = h.IsKcdCode
        });

        sb.AppendLine();
        sb.AppendLine("## 1차 단순 문자열 매칭 후보 힌트 (`[LEXICAL_CANDIDATE_HINTS]` — 반드시 문맥 검수 후 실제 해당하는 것만 채택)");
        sb.AppendLine("※ 아래 목록은 1차 C# 단순 문자열 매칭이 놓치지 않도록 건져 올린 후보입니다. 동음이의어(예: '이상해서'→'상해')나 부정 발화(예: '주사는 안 맞음', '전동킥보드 탄 건 아님') 오탐이 섞여 있을 수 있으므로, 반드시 각 후보의 matchedTerm과 이용자 원문 문맥을 대조하여 실제로 겪은 긍정 사실만 채택하고 무관·부정 후보는 반드시 버리십시오. 반대로 후보에 없더라도 일상 비유·문맥상 해당하는 태그는 `[ACTIVE_CONTRACT_MENU]`에서 추가 선택하십시오.");
        sb.AppendLine(JsonSerializer.Serialize(payload, PromptJsonOptions));
    }

    private static string RenderTagRoutingExamplesJson(
        DomainMasterTemplates? templates,
        ContractActiveMenuDocument effectiveMenu)
    {
        if (templates?.TagRoutingExamples?.Examples is not { Count: > 0 } rawExamples)
        {
            return "[]";
        }

        var validTagIds = effectiveMenu.MenuItems
            .Select(m => m.TagId)
            .ToHashSet(StringComparer.Ordinal);

        var filtered = rawExamples
            .Select(ex => new
            {
                utterance = ex.Utterance,
                selectedTagIds = ex.SelectedTagIds.Where(validTagIds.Contains).Distinct(StringComparer.Ordinal).ToList(),
                note = ex.Note
            })
            .Where(ex => !string.IsNullOrWhiteSpace(ex.utterance) && ex.selectedTagIds.Count > 0)
            .ToList();

        return filtered.Count > 0
            ? JsonSerializer.Serialize(filtered, PromptJsonOptions)
            : "[]";
    }

    private void AppendRecentHistory(List<LlmChatMessage> target, ConsultationSheet sheet)
    {
        if (sheet.Messages.Count == 0)
        {
            return;
        }

        var maxTurns = _settings.Engine.RecentHistoryWindowTurns;
        IEnumerable<TurnMessage> slice = sheet.Messages;
        if (maxTurns > 0)
        {
            var maxMessages = maxTurns * 2;
            if (sheet.Messages.Count > maxMessages)
            {
                slice = sheet.Messages.Skip(sheet.Messages.Count - maxMessages);
            }
        }

        foreach (var msg in slice)
        {
            if (string.Equals(msg.Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(LlmChatMessage.User(msg.Content));
            }
            else if (string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(LlmChatMessage.Assistant(msg.Content));
            }
        }
    }
}
