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
        bool isMergedContextGatheringTurn)
    {
        var profile = _settings.Llm.ResolveEffectiveProfile(LlmStageRole.Stage1Analyzer);
        var templatePath = !string.IsNullOrWhiteSpace(profile.SystemPromptPath)
            ? profile.SystemPromptPath
            : "data/prompts/stage1_analyzer.md";

        var effectiveMenu = contract.GetActiveMenuForVersion(
            sheet.ContractContext.ActiveBaseVersionId,
            sheet.ContractContext.VersionResolutionState);
        var compactMenuJson = ActiveMenuWhitelistGuard.RenderCompactPromptMenuJson(effectiveMenu);
        var rawTemplate = _promptProvider.LoadPrompt(templatePath);

        // 정적 프리픽스 고정: 시스템 프롬프트에는 계약 전용 메뉴판만 고정하고, 매 턴 바뀌는 시트는 하단 user 메시지에 배치
        var systemPrompt = rawTemplate
            .Replace("{{ACTIVE_CONTRACT_MENU_JSON}}", compactMenuJson)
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

        messages.Add(LlmChatMessage.User(sb.ToString().TrimEnd()));
        return messages;
    }

    public IReadOnlyList<LlmChatMessage> BuildFactCollectionMessages(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        DomainMasterTemplates templates,
        string utteranceToAnalyze,
        bool isMergedContextGatheringTurn)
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

        var rawTemplate = _promptProvider.LoadPrompt(templatePath);
        var systemPrompt = rawTemplate
            .Replace("{{FACT_COLLECTION_SCHEMA_JSON}}", schemaJson)
            .Replace("{{ACTIVE_CONTRACT_MENU_JSON}}", compactMenuJson);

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

        var sourceClausesPayload = directive.ActiveClauses.Select(c => new
        {
            clauseId = c.Clause.ClauseId,
            scopeId = c.Clause.ScopeId,
            clauseRole = c.Clause.ClauseRole,
            exclusionMode = c.Bookmark.ExclusionMode,
            exclusionScope = c.Bookmark.EffectiveExclusionScope,
            statuteRefIds = c.Bookmark.StatuteRefIds.Count > 0 ? c.Bookmark.StatuteRefIds : null,
            clauseSpecificNote = c.Bookmark.ClauseSpecificNote,
            articleTitle = c.Clause.ArticleTitle,
            breadcrumb = c.Clause.Breadcrumb,
            parentLeadText = c.Clause.ParentLeadText,
            text = c.Clause.Text
        });

        // 활성 조항들에 찍힌 법령 좌표(statuteRefIds) 중 법령 사전(master_statute_template.json)에 등록된 항목만 추출
        var referencedStatutesPayload = directive.ActiveClauses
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

        var effectiveEditableFieldIds = editableFieldIds
            ?? sheet.Fields
                .Where(f => f.Status == SheetFieldStatus.Pending ||
                            newlyComposedFieldIds.Contains(f.FieldId, StringComparer.Ordinal))
                .Select(f => f.FieldId)
                .Distinct(StringComparer.Ordinal)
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
                    writingGuide = tpl?.WritingGuide,
                    questionHint = tpl?.QuestionHint,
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
        sb.AppendLine("## 1. 판정 기준 약관 원문 (`[SOURCE_CLAUSES]` — 보장·면책 판단의 유일한 기준)");
        sb.AppendLine(JsonSerializer.Serialize(sourceClausesPayload, PromptJsonOptions));
        sb.AppendLine();
        if (referencedStatutesPayload.Count > 0)
        {
            sb.AppendLine("## 1-B. 약관 내 인용 법령·시행령·고시 사전 (`[REFERENCED_STATUTES]` — 원문 내 법령 용어·범위 해석 참조)");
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

        messages.Add(LlmChatMessage.User(sb.ToString().TrimEnd()));
        return messages;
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
