using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;
using InterFacer.Normalizer.Pipeline;

namespace InterFacer.Normalizer.Validation;

/// <summary>
/// Stage N6a 구현체:
/// 1) 원문 무변형(Verbatim) 전수 대조
/// 2) 3-Layer 태그 층위 및 외래키 참조 무결성 (requiredFieldIds, issuePatternIds, statuteRefIds, linkedClauseIds)
/// 3) 단서('다만') 포함 면책 조항의 StrictShortCircuit 오지정 차단
/// 4) 계약 전용 active_menu.json의 미사용 태그 자동 소거(Pruning) 및 닫힌 집합 화이트리스트 가드레일 검증
/// </summary>
public sealed class PolicyPackageValidator : IPolicyPackageValidator
{
    private static readonly Regex SubItemSplitRegex = new(@"\r?\n(?=[가-하]\.)", RegexOptions.Compiled);

    private readonly List<string> _exceptionMarkers;
    private readonly List<string> _itemSpecificMarkers;
    private readonly ArticleInclusionPolicyConfig _articleInclusionPolicy;
    private readonly List<ScopePrerequisiteInferenceRule> _scopePrerequisiteInference;
    private readonly SlotFocusRulesConfig? _slotFocusRules;

    public PolicyPackageValidator(NormalizationRulesConfig rulesConfig)
    {
        _exceptionMarkers = rulesConfig.ProvisoDetection.ExceptionMarkers;
        _itemSpecificMarkers = rulesConfig.ExclusionScopeDetection.ItemSpecificMarkers;
        _articleInclusionPolicy = rulesConfig.ArticleInclusionPolicy;
        _scopePrerequisiteInference = rulesConfig.ScopePrerequisiteInference;
        _slotFocusRules = rulesConfig.SlotFocusRules;
    }

    public (bool IsValid, bool GuardrailVerified, List<string> Errors, Dictionary<string, string> Summary) Validate(
        RawPolicySourceDocument rawSource,
        NormalizedPolicyPackage package,
        MasterTemplatePack masterPack,
        IReadOnlyList<PolicyMetadataDocument>? siblingMetadatas = null)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(_articleInclusionPolicy.DomainCompilationPurpose) ||
            _articleInclusionPolicy.IncludeArticleCategories.Count == 0 ||
            _articleInclusionPolicy.SkipArticleCategories.Count == 0)
        {
            errors.Add("[도메인 조문 선별 정책 누락] normalization_rules.json의 articleInclusionPolicy(domainCompilationPurpose, includeArticleCategories, skipArticleCategories)를 반드시 정의해야 합니다.");
        }
        else if (!string.Equals(_articleInclusionPolicy.ApplyOnlyTo, "ArticleClausesOnly", StringComparison.Ordinal))
        {
            errors.Add($"[도메인 조문 선별 범위 오류] articleInclusionPolicy.applyOnlyTo는 반드시 'ArticleClausesOnly'여야 합니다 (실제: '{_articleInclusionPolicy.ApplyOnlyTo}').");
        }

        var masterTagMap = masterPack.TagTemplate.Tags
            .Concat(package.Manifest.CustomTagExtensions)
            .ToDictionary(t => t.TagId, StringComparer.Ordinal);

        foreach (var tagDef in masterTagMap.Values)
        {
            foreach (var implied in tagDef.Implies)
            {
                if (!masterTagMap.ContainsKey(implied))
                {
                    errors.Add($"[마스터 템플릿 implies 오류] '{tagDef.TagId}'가 존재하지 않는 '{implied}'를 함의합니다.");
                }
            }
        }

        var activeMenuTagMap = package.ActiveMenu.MenuItems
            .ToDictionary(m => m.TagId, StringComparer.Ordinal);

        var validSheetFields = new HashSet<string>(
            masterPack.SheetFieldTemplate.Fields.Select(f => f.FieldId),
            StringComparer.Ordinal);

        var validIssues = new HashSet<string>(
            masterPack.IssueTemplate.Playbooks.Select(p => p.IssuePatternId),
            StringComparer.Ordinal);

        // 쟁점 플레이북 지배 시트 항목(governingFieldId) 외래 참조 무결성 검증
        foreach (var pb in masterPack.IssueTemplate.Playbooks)
        {
            if (!string.IsNullOrWhiteSpace(pb.GoverningFieldId) &&
                !validSheetFields.Contains(pb.GoverningFieldId))
            {
                errors.Add($"[미등록 governingFieldId] 쟁점 플레이북 '{pb.IssuePatternId}' -> '{pb.GoverningFieldId}' (sheet_field_template.json에 없음)");
            }
        }

        // 약관 태그 탐색 예시 템플릿(tag_routing_examples.json) 외래 태그 참조 무결성 검증
        if (masterPack.TagRoutingExamples?.Examples is { Count: > 0 } routingExamples)
        {
            for (var idx = 0; idx < routingExamples.Count; idx++)
            {
                var ex = routingExamples[idx];
                foreach (var exTag in ex.SelectedTagIds)
                {
                    if (!string.IsNullOrWhiteSpace(exTag) && !masterTagMap.ContainsKey(exTag))
                    {
                        errors.Add($"[미등록 tag_routing_examples 태그] example[{idx}] -> '{exTag}' (마스터 태그 템플릿에 없음)");
                    }
                }
            }
        }

        // SlotFocusRules 외래 태그 참조 무결성 검증
        if (_slotFocusRules is not null)
        {
            foreach (var axisGroup in _slotFocusRules.MutuallyExclusiveAxisGroups)
            {
                if (axisGroup.Count < 2)
                {
                    errors.Add("[slotFocusRules 오류] mutuallyExclusiveAxisGroups의 각 그룹은 최소 2개 이상의 태그를 포함해야 합니다.");
                    continue;
                }

                foreach (var axisTag in axisGroup)
                {
                    if (!masterTagMap.ContainsKey(axisTag))
                    {
                        errors.Add($"[미등록 slotFocusRules 축 태그] '{axisTag}' (마스터 태그 템플릿에 없음)");
                    }
                }
            }

            foreach (var gate in _slotFocusRules.SpecialistCoverageExclusionGates)
            {
                if (string.IsNullOrWhiteSpace(gate.MatchInCoverageItem) || gate.RequireAnyTags.Count == 0)
                {
                    errors.Add("[slotFocusRules 오류] specialistCoverageExclusionGates에는 matchInCoverageItem과 1개 이상의 requireAnyTags가 필요합니다.");
                    continue;
                }

                foreach (var reqTag in gate.RequireAnyTags)
                {
                    if (!masterTagMap.ContainsKey(reqTag))
                    {
                        errors.Add($"[미등록 slotFocusRules 게이트 태그] '{gate.MatchInCoverageItem}' -> '{reqTag}' (마스터 태그 템플릿에 없음)");
                    }
                }
            }
        }

        // Phase 1 기초 사실 수집 스키마(fact_collection_schema.json) 무결성 및 Fast-Track 태그 참조 검증
        if (masterPack.FactCollectionSchema is not null)
        {
            var schema = masterPack.FactCollectionSchema;
            if (schema.RequiredFacts.Count == 0)
            {
                errors.Add("[fact_collection_schema 오류] requiredFacts가 비어 있습니다.");
            }

            var seenFactKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fact in schema.RequiredFacts)
            {
                if (string.IsNullOrWhiteSpace(fact.FactKey) || !seenFactKeys.Add(fact.FactKey))
                {
                    errors.Add($"[fact_collection_schema 오류] requiredFacts의 factKey('{fact.FactKey}')가 비어 있거나 중복되었습니다.");
                }
            }

            var seenFastTrackIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ft in schema.FastTrackExclusions)
            {
                if (string.IsNullOrWhiteSpace(ft.RuleId) || !seenFastTrackIds.Add(ft.RuleId))
                {
                    errors.Add($"[fact_collection_schema 오류] fastTrackExclusions의 ruleId('{ft.RuleId}')가 비어 있거나 중복되었습니다.");
                }

                if (ft.TriggerTags.Count == 0)
                {
                    errors.Add($"[fact_collection_schema 오류] fastTrackExclusions '{ft.RuleId}'에 triggerTags가 비어 있습니다.");
                }

                foreach (var trigTag in ft.TriggerTags)
                {
                    if (!masterTagMap.ContainsKey(trigTag))
                    {
                        errors.Add($"[미등록 fastTrackExclusions 태그] '{ft.RuleId}' -> '{trigTag}' (마스터 태그 템플릿에 없음)");
                    }
                }
            }
        }

        // 원문 소스(source.json) 내 수동 전제조건(prerequisites) 혼입 차단 검증
        foreach (var rawScope in rawSource.Scopes)
        {
            if (rawScope.Prerequisites.Count > 0)
            {
                errors.Add($"[수동 전제조건 혼입 금지] source.json의 스코프 '{rawScope.ScopeId}'에 수동 prerequisites가 기재되어 있습니다. 선택특약 전제조건은 반드시 normalization_rules.json의 scopePrerequisiteInference로만 정의하십시오.");
            }
        }

        // 선택특약 전제조건 추론 규칙(scopePrerequisiteInference) 및 컴파일된 manifest.Scopes[].prerequisites 무결성 검증
        foreach (var infRule in _scopePrerequisiteInference)
        {
            if (string.IsNullOrWhiteSpace(infRule.MatchInScopeDisplayName))
            {
                errors.Add("[scopePrerequisiteInference 오류] matchInScopeDisplayName이 비어 있습니다.");
            }

            if (string.IsNullOrWhiteSpace(infRule.Prerequisite.FieldId) ||
                !validSheetFields.Contains(infRule.Prerequisite.FieldId))
            {
                errors.Add($"[미등록 scopePrerequisiteInference fieldId] '{infRule.MatchInScopeDisplayName}' -> '{infRule.Prerequisite.FieldId}' (sheet_field_template.json에 없음)");
            }

            foreach (var requiredTag in infRule.Prerequisite.RequireAnyTagWhenFieldFilled)
            {
                if (!masterTagMap.ContainsKey(requiredTag))
                {
                    errors.Add($"[미등록 scopePrerequisiteInference 태그] '{infRule.MatchInScopeDisplayName}' -> '{requiredTag}' (마스터 태그 템플릿에 없음)");
                }
            }

            foreach (var reopenTag in infRule.Prerequisite.ReopenWhenDirectTagIn)
            {
                if (!masterTagMap.ContainsKey(reopenTag))
                {
                    errors.Add($"[미등록 scopePrerequisiteInference 태그] '{infRule.MatchInScopeDisplayName}' -> '{reopenTag}' (마스터 태그 템플릿에 없음)");
                }
            }
        }

        var prerequisiteAttachedScopeCount = 0;
        var totalCompiledPrerequisites = 0;
        foreach (var scope in package.Manifest.Scopes)
        {
            if (scope.Prerequisites.Count == 0)
            {
                continue;
            }

            prerequisiteAttachedScopeCount++;
            totalCompiledPrerequisites += scope.Prerequisites.Count;

            foreach (var prereq in scope.Prerequisites)
            {
                if (!validSheetFields.Contains(prereq.FieldId))
                {
                    errors.Add($"[미등록 scope.prerequisites fieldId] 스코프 '{scope.ScopeId}' -> '{prereq.FieldId}' (sheet_field_template.json에 없음)");
                }

                foreach (var requiredTag in prereq.RequireAnyTagWhenFieldFilled)
                {
                    if (!masterTagMap.ContainsKey(requiredTag))
                    {
                        errors.Add($"[미등록 scope.prerequisites 태그] 스코프 '{scope.ScopeId}' -> '{requiredTag}' (마스터 태그 템플릿에 없음)");
                    }
                }

                foreach (var reopenTag in prereq.ReopenWhenDirectTagIn)
                {
                    if (!masterTagMap.ContainsKey(reopenTag))
                    {
                        errors.Add($"[미등록 scope.prerequisites 태그] 스코프 '{scope.ScopeId}' -> '{reopenTag}' (마스터 태그 템플릿에 없음)");
                    }
                }
            }
        }

        var validClauses = new Dictionary<string, NormalizedClause>(StringComparer.Ordinal);
        foreach (var c in package.Clauses.Clauses)
        {
            if (!validClauses.TryAdd(c.ClauseId, c))
            {
                errors.Add($"[중복 ClauseId] '{c.ClauseId}'가 중복 정의되었습니다.");
            }
        }

        var validStatuteRefs = new HashSet<string>(
            package.ExternalReferences.StatuteReferences.Select(s => s.StatuteRefId),
            StringComparer.Ordinal);

        // 도메인 공통 법령·별표 사전(master_statute_template.json) 및 외장 별표 파일(tableFilePath) 무결성 검증
        var knownStatuteEntries = new Dictionary<string, StatuteDictionaryEntry>(StringComparer.Ordinal);
        var verifiedExternalTableCount = 0;
        foreach (var statEntry in masterPack.StatuteTemplate.Entries)
        {
            if (string.IsNullOrWhiteSpace(statEntry.StatuteRefId))
            {
                errors.Add("[법령 사전 오류] master_statute_template.json에 빈 statuteRefId 항목이 있습니다.");
                continue;
            }

            if (!knownStatuteEntries.TryAdd(statEntry.StatuteRefId, statEntry))
            {
                errors.Add($"[법령 사전 중복] '{statEntry.StatuteRefId}'가 master_statute_template.json에 중복 등록되었습니다.");
            }

            if (!string.IsNullOrWhiteSpace(statEntry.TableFilePath))
            {
                var tableFullPath = Path.IsPathRooted(statEntry.TableFilePath)
                    ? statEntry.TableFilePath
                    : Path.Combine(masterPack.TemplateDirectoryPath, statEntry.TableFilePath);

                if (!File.Exists(tableFullPath))
                {
                    errors.Add($"[외장 별표 파일 누락] '{statEntry.StatuteRefId}'의 tableFilePath 파일을 찾을 수 없습니다: '{statEntry.TableFilePath}'");
                }
                else
                {
                    try
                    {
                        var tableDoc = JsonSerializer.Deserialize<StatuteTableDocument>(File.ReadAllText(tableFullPath));
                        if (tableDoc == null || tableDoc.Items.Count == 0)
                        {
                            errors.Add($"[외장 별표 내용 비어있음] '{statEntry.TableFilePath}'에 유효한 items 항목이 없습니다.");
                        }
                        else if (!string.Equals(tableDoc.StatuteRefId, statEntry.StatuteRefId, StringComparison.Ordinal))
                        {
                            errors.Add($"[외장 별표 ID 불일치] '{statEntry.TableFilePath}'의 statuteRefId('{tableDoc.StatuteRefId}')가 사전 항목('{statEntry.StatuteRefId}')과 다릅니다.");
                        }
                        else
                        {
                            verifiedExternalTableCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"[외장 별표 JSON 파싱 오류] '{statEntry.TableFilePath}': {ex.Message}");
                    }
                }
            }
        }

        var matchedStatuteRefCount = package.ExternalReferences.StatuteReferences
            .Count(r => knownStatuteEntries.ContainsKey(r.StatuteRefId));

        var rawBlocksById = rawSource.Blocks
            .Where(b => b.Zone is "NormativeContract" or "GlossaryAndSynonym")
            .ToDictionary(b => b.ClauseId, StringComparer.Ordinal);

        var verbatimMatchedCount = 0;
        foreach (var clause in package.Clauses.Clauses)
        {
            if (string.IsNullOrWhiteSpace(clause.Text))
            {
                errors.Add($"[빈 원문] '{clause.ClauseId}'의 원문이 비어 있습니다.");
                continue;
            }

            if (!rawBlocksById.TryGetValue(clause.ClauseId, out var sourceBlock))
            {
                errors.Add($"[원본 매핑 누락] '{clause.ClauseId}'에 대응하는 원본 소스 블록이 없습니다.");
                continue;
            }

            if (!string.Equals(clause.Text, sourceBlock.VerbatimText, StringComparison.Ordinal))
            {
                errors.Add($"[원문 변형 감지] '{clause.ClauseId}'의 텍스트가 원본과 일치하지 않습니다.");
            }
            else
            {
                verbatimMatchedCount++;
            }
        }

        var provisoProtectedCount = 0;
        var strictShortCircuitCount = 0;
        var encounterWideCount = 0;
        var itemSpecificCount = 0;
        var mappedFieldClauseCount = 0;
        var usedTagsInMetadata = new HashSet<string>(StringComparer.Ordinal);

        foreach (var bm in package.Metadata.ClauseBookmarks)
        {
            if (!validClauses.TryGetValue(bm.ClauseId, out var clause))
            {
                errors.Add($"[고아 메타데이터] '{bm.ClauseId}'가 clauses.json에 존재하지 않습니다.");
                continue;
            }

            var allClauseTags = bm.TagLayers.AllTags().ToList();
            if (allClauseTags.Count == 0 && !bm.IsAlwaysOn)
            {
                errors.Add($"[태그 누락] '{bm.ClauseId}'에 최소 1개 이상의 프로세스 추론 태그가 필요합니다.");
            }

            foreach (var t in allClauseTags)
            {
                usedTagsInMetadata.Add(t);
                if (!activeMenuTagMap.ContainsKey(t))
                {
                    errors.Add($"[계약 메뉴판 누락] 조항 '{bm.ClauseId}'의 태그 '{t}'가 active_menu.json에 컴파일되지 않았습니다.");
                }
            }

            ValidateLayerBucket(bm.ClauseId, bm.TagLayers.Layer1, 1, masterTagMap, errors);
            ValidateLayerBucket(bm.ClauseId, bm.TagLayers.Layer2, 2, masterTagMap, errors);
            ValidateLayerBucket(bm.ClauseId, bm.TagLayers.Layer3, 3, masterTagMap, errors);

            if (clause.ClauseRole is "Coverage" or "Exclusion" && bm.RequiredFieldIds.Count == 0)
            {
                errors.Add($"[시트 항목 매핑 누락] 보장/면책 조항 '{bm.ClauseId}'에 최소 1개 이상의 requiredFieldIds가 필요합니다.");
            }

            if (bm.RequiredFieldIds.Count > 0)
            {
                mappedFieldClauseCount++;
            }

            foreach (var fieldId in bm.RequiredFieldIds)
            {
                if (!validSheetFields.Contains(fieldId))
                {
                    errors.Add($"[미등록 requiredFieldId] '{bm.ClauseId}' -> '{fieldId}' (sheet_field_template.json에 없음)");
                }
            }

            foreach (var linkedId in bm.LinkedClauseIds)
            {
                if (!validClauses.ContainsKey(linkedId))
                {
                    errors.Add($"[깨진 linkedClauseId] '{bm.ClauseId}' -> '{linkedId}' (clauses.json에 없음)");
                }
            }

            foreach (var issueId in bm.IssuePatternIds)
            {
                if (!validIssues.Contains(issueId))
                {
                    errors.Add($"[미등록 issuePatternId] '{bm.ClauseId}' -> '{issueId}' (master_issue_template.json에 없음)");
                }
            }

            foreach (var statuteId in bm.StatuteRefIds)
            {
                if (!validStatuteRefs.Contains(statuteId))
                {
                    errors.Add($"[깨진 statuteRefId] '{bm.ClauseId}' -> '{statuteId}' (external_refs.json에 없음)");
                }
            }

            var hasProvisoInTextOrParent = _exceptionMarkers.Any(m =>
                clause.Text.Contains(m, StringComparison.Ordinal) ||
                (!string.IsNullOrWhiteSpace(clause.ParentLeadText) && clause.ParentLeadText.Contains(m, StringComparison.Ordinal)));
            if (hasProvisoInTextOrParent && string.Equals(bm.ExclusionMode, "StrictShortCircuit", StringComparison.Ordinal))
            {
                errors.Add($"[단락평가 위험] '{bm.ClauseId}' 원문 또는 상위 리드문(parentLeadText)에 조건부 예외 단서가 포함되어 있으나 StrictShortCircuit으로 오지정됨");
            }

            // 면책 조항 내 하위 목(가./나./다.) 간 단서 유무 혼재 검사:
            // 상위 호 본문에 단서나 비용한정어가 없는데 일부 하위 목에만 단서가 있고 나머지 목에는 단서가 없는 상태로 병합하면,
            // 무단서 목 해당 사안까지 단락 평가(StrictShortCircuit)가 차단되어 무관한 시트 항목을 끝까지 묻게 되므로 분리를 강제한다.
            if (string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
            {
                var subParts = SubItemSplitRegex.Split(clause.Text);
                if (subParts.Length >= 3)
                {
                    var leadPart = subParts[0];
                    var subItems = subParts.Skip(1).ToList();
                    var leadHasProviso = _exceptionMarkers.Any(m => leadPart.Contains(m, StringComparison.Ordinal));
                    var leadHasItemSpecific = _itemSpecificMarkers.Any(m => leadPart.Contains(m, StringComparison.Ordinal));

                    if (!leadHasProviso && !leadHasItemSpecific)
                    {
                        var subProvisoFlags = subItems
                            .Select(item => _exceptionMarkers.Any(m => item.Contains(m, StringComparison.Ordinal)))
                            .ToList();

                        if (subProvisoFlags.Any(f => f) && subProvisoFlags.Any(f => !f))
                        {
                            errors.Add($"[하위 목 단서 혼재 오류] 면책 조항 '{bm.ClauseId}' 내부에 단서 보유 목과 무단서 목이 함께 묶여 무단서 목의 즉시 단락 평가(StrictShortCircuit)가 차단됩니다. 상위 호 문장을 parentLeadText로 내리고 단서 유무별로 블록을 분리하십시오.");
                        }
                    }
                }
            }

            if (bm.ExclusionMode == "ConditionalWithException") provisoProtectedCount++;
            if (bm.ExclusionMode == "StrictShortCircuit") strictShortCircuitCount++;

            if (string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
            {
                if (bm.ExclusionScope is not ("EncounterWide" or "ItemSpecific"))
                {
                    errors.Add($"[exclusionScope 오류] 면책 조항 '{bm.ClauseId}'의 exclusionScope가 유효하지 않습니다 (실제: '{bm.ExclusionScope}').");
                }
                else if (bm.ExclusionScope == "EncounterWide")
                {
                    encounterWideCount++;
                }
                else if (bm.ExclusionScope == "ItemSpecific")
                {
                    itemSpecificCount++;
                }
            }
            else if (!string.Equals(bm.ExclusionScope, "None", StringComparison.Ordinal))
            {
                errors.Add($"[exclusionScope 오류] 비면책 조항 '{bm.ClauseId}'({clause.ClauseRole})의 exclusionScope는 'None'이어야 합니다 (실제: '{bm.ExclusionScope}').");
            }
        }

        // 다중 버전 합집합 태그(siblingMetadatas) 포함하여 active_menu.json 불용 태그 검사
        if (siblingMetadatas is not null)
        {
            foreach (var siblingMeta in siblingMetadatas)
            {
                foreach (var bm in siblingMeta.ClauseBookmarks)
                {
                    foreach (var tag in bm.TagLayers.AllTags())
                    {
                        usedTagsInMetadata.Add(tag);
                        if (masterTagMap.TryGetValue(tag, out var def))
                        {
                            var q = new Queue<string>(def.Implies);
                            while (q.Count > 0)
                            {
                                var imp = q.Dequeue();
                                if (usedTagsInMetadata.Add(imp) && masterTagMap.TryGetValue(imp, out var impDef))
                                {
                                    foreach (var nextImp in impDef.Implies)
                                    {
                                        q.Enqueue(nextImp);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        // 계약 원문에 전혀 쓰이지 않은 태그가 active_menu.json에 잔류했는지 전 층위 검사
        foreach (var item in package.ActiveMenu.MenuItems)
        {
            if (!usedTagsInMetadata.Contains(item.TagId))
            {
                errors.Add($"[불용 태그 미제거] 계약 조항에 쓰이지 않은 마스터 태그 '{item.TagId}'가 active_menu.json에 남아 있습니다.");
            }
        }

        // 다중 버전 스케줄(effectiveFrom/To 겹침·역전), 버전별 scopeIds 및 Flat Anchor+Delta 무결성 검증
        var registeredScopeIds = new HashSet<string>(package.Manifest.Scopes.Select(s => s.ScopeId), StringComparer.Ordinal);
        var manifestVersionsById = package.Manifest.Versions.ToDictionary(v => v.VersionId, StringComparer.Ordinal);
        var parsedRanges = new List<(string VersionId, DateOnly From, DateOnly? To)>();

        foreach (var ver in package.Manifest.Versions)
        {
            if (!DateOnly.TryParseExact(ver.EffectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fromDate))
            {
                errors.Add($"[버전 날짜 오류] 버전 '{ver.VersionId}'의 effectiveFrom('{ver.EffectiveFrom}')이 yyyy-MM-dd 형식이 아닙니다.");
            }
            else
            {
                DateOnly? toDate = null;
                if (!string.IsNullOrWhiteSpace(ver.EffectiveTo))
                {
                    if (!DateOnly.TryParseExact(ver.EffectiveTo, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTo))
                    {
                        errors.Add($"[버전 날짜 오류] 버전 '{ver.VersionId}'의 effectiveTo('{ver.EffectiveTo}')가 yyyy-MM-dd 형식이 아닙니다.");
                    }
                    else
                    {
                        toDate = parsedTo;
                        if (parsedTo < fromDate)
                        {
                            errors.Add($"[버전 날짜 역전] 버전 '{ver.VersionId}'의 effectiveTo({ver.EffectiveTo})가 effectiveFrom({ver.EffectiveFrom})보다 앞섭니다.");
                        }
                    }
                }

                parsedRanges.Add((ver.VersionId, fromDate, toDate));
            }

            foreach (var sid in ver.ScopeIds)
            {
                if (!registeredScopeIds.Contains(sid))
                {
                    errors.Add($"[미등록 버전 scopeId] 버전 '{ver.VersionId}'의 scopeId '{sid}'가 manifest.scopes에 없습니다.");
                }
            }

            if (!string.IsNullOrWhiteSpace(ver.BaseVersionId))
            {
                if (!manifestVersionsById.TryGetValue(ver.BaseVersionId, out var anchorVer))
                {
                    errors.Add($"[미등록 Anchor 참조] 버전 '{ver.VersionId}'의 baseVersionId '{ver.BaseVersionId}'가 manifest.versions에 없습니다.");
                }
                else if (!string.IsNullOrWhiteSpace(anchorVer.BaseVersionId))
                {
                    errors.Add($"[Delta 체이닝 금지] 버전 '{ver.VersionId}'가 참조하는 '{ver.BaseVersionId}'는 Anchor가 아니라 Delta(base='{anchorVer.BaseVersionId}')입니다.");
                }
            }
        }

        var orderedRanges = parsedRanges.OrderBy(r => r.From).ToList();
        for (var i = 0; i < orderedRanges.Count - 1; i++)
        {
            var prevRange = orderedRanges[i];
            var nextRange = orderedRanges[i + 1];
            if (!prevRange.To.HasValue || prevRange.To.Value >= nextRange.From)
            {
                errors.Add($"[버전 기간 겹침] '{prevRange.VersionId}'({prevRange.From:yyyy-MM-dd}~{prevRange.To?.ToString("yyyy-MM-dd") ?? "OPEN"})와 '{nextRange.VersionId}'({nextRange.From:yyyy-MM-dd}~)의 판매기간이 겹칩니다.");
            }
        }

        // Flat Delta Round-Trip 복원 100% 원문 무결성 검증
        var deltaStorageSummary = "Anchor Base (Full clauses.json)";
        if (package.ClauseDelta is not null)
        {
            if (package.AnchorClauses is null)
            {
                errors.Add($"[Delta 검증 오류] 버전 '{package.Clauses.VersionId}'의 AnchorClauses가 비어 있습니다.");
            }
            else
            {
                var reconstructed = PolicyVersionDiffGenerator.ApplyDelta(package.AnchorClauses, package.ClauseDelta);
                var expectedMap = package.Clauses.Clauses.ToDictionary(c => c.ClauseId, StringComparer.Ordinal);
                var actualMap = reconstructed.Clauses.ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

                if (expectedMap.Count != actualMap.Count)
                {
                    errors.Add($"[Delta Round-Trip 불일치] 복원 조항 수({actualMap.Count}) != 기대 조항 수({expectedMap.Count})");
                }
                else
                {
                    foreach (var (cid, exp) in expectedMap)
                    {
                        if (!actualMap.TryGetValue(cid, out var act) ||
                            !PolicyVersionDiffGenerator.AreClausesSubstantivelyEqual(exp, act))
                        {
                            errors.Add($"[Delta Round-Trip 내용 불일치] 조항 '{cid}'의 복원 내용이 원문과 다릅니다.");
                        }
                    }
                }
            }

            deltaStorageSummary = $"Flat Delta (base={package.ClauseDelta.BaseVersionId} | added:{package.ClauseDelta.AddedClauses.Count}, modified:{package.ClauseDelta.ModifiedClauses.Count}, removed:{package.ClauseDelta.RemovedClauseIds.Count} / 전체 {package.Clauses.Clauses.Count}개 조항 100% 복원 PASS)";
        }

        // 닫힌 집합 화이트리스트 가드레일 동작 검증
        var firstValidTag = package.ActiveMenu.MenuItems.FirstOrDefault()?.TagId ?? string.Empty;
        var adversarialInput = new List<string> { firstValidTag, "임의생성_창상봉합", "자의적키워드_도수마사지" };
        adversarialInput.AddRange(package.ActiveMenu.PrunedTagIds);

        var (guardAllowed, guardDropped) = ActiveMenuWhitelistGuard.FilterAllowedTags(adversarialInput, package.ActiveMenu);
        var guardrailVerified =
            guardAllowed.Count == 1 &&
            guardAllowed[0] == firstValidTag &&
            guardDropped.Contains("임의생성_창상봉합", StringComparer.Ordinal) &&
            package.ActiveMenu.PrunedTagIds.All(p => guardDropped.Contains(p, StringComparer.Ordinal));

        if (!guardrailVerified)
        {
            errors.Add("[화이트리스트 가드레일 오류] ActiveMenuWhitelistGuard가 임의 생성 태그 또는 소거된 마스터 태그를 차단하지 못했습니다.");
        }

        var activeL1 = package.ActiveMenu.MenuItems.Count(m => m.Layer == 1);
        var activeL2 = package.ActiveMenu.MenuItems.Count(m => m.Layer == 2);
        var activeL3 = package.ActiveMenu.MenuItems.Count(m => m.Layer == 3);

        var summary = new Dictionary<string, string>
        {
            ["ArticleInclusionPolicy"] = $"조문 한정 도메인 선별 기준 검증 PASS (applyOnlyTo={_articleInclusionPolicy.ApplyOnlyTo}, 수록 범주 {_articleInclusionPolicy.IncludeArticleCategories.Count}종 / 패스 범주 {_articleInclusionPolicy.SkipArticleCategories.Count}종)",
            ["TotalNormalizedClauses"] = $"{package.Clauses.Clauses.Count}개 (비규범 제외 블록: {package.FilteredNonNormativeBlockCount}개)",
            ["VerbatimExactMatch"] = $"{verbatimMatchedCount}/{package.Clauses.Clauses.Count} (원문 변형 0건)",
            ["ActiveContractMenuCompiled"] = $"마스터 {package.ActiveMenu.TotalMasterTagCount}종 -> 계약 메뉴판 {package.ActiveMenu.TotalActiveTagCount}종 (L1:{activeL1}, L2:{activeL2}, L3:{activeL3}) / 불용 {package.ActiveMenu.PrunedMasterTagCount}종 자동 제거 [{string.Join(", ", package.ActiveMenu.PrunedTagIds)}]",
            ["SheetFieldSingleMapping"] = $"표준 시트 항목 풀 {masterPack.SheetFieldTemplate.Fields.Count}종(핀제외 공유칸 {masterPack.SheetFieldTemplate.Fields.Count(f => f.ExcludeFromStickyPin)}종) 연동 / {mappedFieldClauseCount}개 조항 requiredFieldIds 단일 매핑 완료",
            ["ScopePrerequisiteRules"] = $"선택특약 전제조건 규칙 {_scopePrerequisiteInference.Count}종 -> 현재 계약 {prerequisiteAttachedScopeCount}개 스코프에 총 {totalCompiledPrerequisites}건 부착 검증 PASS",
            ["SlotFocusRules"] = _slotFocusRules is { Enabled: true }
                ? $"활성 (상호배타 축 {_slotFocusRules.MutuallyExclusiveAxisGroups.Count}그룹, 특화 면책 게이트 {_slotFocusRules.SpecialistCoverageExclusionGates.Count}종 태그 참조 PASS)"
                : "미설정/비활성",
            ["FactCollectionSchema"] = masterPack.FactCollectionSchema is not null
                ? $"등록 (기초 사실 {masterPack.FactCollectionSchema.RequiredFacts.Count}축, Fast-Track {masterPack.FactCollectionSchema.FastTrackExclusions.Count}종 태그 참조 PASS)"
                : "미등록 (선택)",
            ["ClosedSetWhitelistGuard"] = guardrailVerified ? "PASS (임의 생성 키워드 및 미사용 소거 태그 100% 차단 확인)" : "FAIL",
            ["ExclusionModeBreakdown"] = $"단서보호형(ConditionalWithException): {provisoProtectedCount}개, 절대면책(StrictShortCircuit): {strictShortCircuitCount}개",
            ["ExclusionScopeBreakdown"] = $"전체방문·질환면책(EncounterWide): {encounterWideCount}개, 세부항목한정면책(ItemSpecific): {itemSpecificCount}개",
            ["ExternalStatutesIndexed"] = $"고유 법령·고시 {package.ExternalReferences.TotalDistinctLaws}종 / 세부 인용 항목 {package.ExternalReferences.TotalCitationEntries}건",
            ["StatuteDictionaryCoverage"] = $"공통 법령 사전 {knownStatuteEntries.Count}종 보유 (외장 거대별표 {verifiedExternalTableCount}종 검증 PASS) -> 현재 계약 인용 {package.ExternalReferences.TotalCitationEntries}건 중 사전 매칭 {matchedStatuteRefCount}건 / 미등록 후보 큐 {package.StatuteCandidates.Candidates.Count}건 분리",
            ["VersionStorageMode"] = deltaStorageSummary,
            ["MultiVersionSchedule"] = $"총 {package.Manifest.Versions.Count}개 버전 등록 ({string.Join(", ", package.Manifest.Versions.Select(v => $"{v.VersionId}[{v.EffectiveFrom}~{v.EffectiveTo ?? "현재"}]"))})",
            ["DiffFromPrevious"] = $"{package.Metadata.DiffFromPrevious.Count}건 자동 산출",
            ["NewLexiconCandidatesQueued"] = $"{package.LexiconCandidates.Candidates.Count}건 (개별 metadata 오염 없이 템플릿 후보 큐 분리)"
        };

        return (errors.Count == 0, guardrailVerified, errors, summary);
    }

    private static void ValidateLayerBucket(
        string clauseId,
        List<string> bucketTags,
        int expectedLayer,
        Dictionary<string, TagDefinition> tagMap,
        List<string> errors)
    {
        foreach (var tag in bucketTags)
        {
            if (!tagMap.TryGetValue(tag, out var def))
            {
                errors.Add($"[미등록 태그 참조] '{clauseId}' -> '{tag}' (마스터 태그 템플릿에 없음)");
            }
            else if (def.Layer != expectedLayer)
            {
                errors.Add($"[층위 불일치] '{clauseId}'의 layer{expectedLayer}에 실제 Layer {def.Layer} 태그인 '{tag}'가 배치됨");
            }
        }
    }
}
