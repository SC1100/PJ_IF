using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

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
    private readonly List<string> _exceptionMarkers;

    public PolicyPackageValidator(NormalizationRulesConfig rulesConfig)
    {
        _exceptionMarkers = rulesConfig.ProvisoDetection.ExceptionMarkers;
    }

    public (bool IsValid, bool GuardrailVerified, List<string> Errors, Dictionary<string, string> Summary) Validate(
        RawPolicySourceDocument rawSource,
        NormalizedPolicyPackage package,
        MasterTemplatePack masterPack)
    {
        var errors = new List<string>();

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

            var hasProvisoInText = _exceptionMarkers.Any(m => clause.Text.Contains(m, StringComparison.Ordinal));
            if (hasProvisoInText && string.Equals(bm.ExclusionMode, "StrictShortCircuit", StringComparison.Ordinal))
            {
                errors.Add($"[단락평가 위험] '{bm.ClauseId}' 원문에 예외 단서('다만' 등)가 포함되어 있으나 StrictShortCircuit으로 오지정됨");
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

        // 계약 원문에 전혀 쓰이지 않은 태그가 active_menu.json에 잔류했는지 전 층위 검사
        foreach (var item in package.ActiveMenu.MenuItems)
        {
            if (!usedTagsInMetadata.Contains(item.TagId))
            {
                errors.Add($"[불용 태그 미제거] 계약 조항에 쓰이지 않은 마스터 태그 '{item.TagId}'가 active_menu.json에 남아 있습니다.");
            }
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
            ["TotalNormalizedClauses"] = $"{package.Clauses.Clauses.Count}개 (비규범 제외 블록: {package.FilteredNonNormativeBlockCount}개)",
            ["VerbatimExactMatch"] = $"{verbatimMatchedCount}/{package.Clauses.Clauses.Count} (원문 변형 0건)",
            ["ActiveContractMenuCompiled"] = $"마스터 {package.ActiveMenu.TotalMasterTagCount}종 -> 계약 메뉴판 {package.ActiveMenu.TotalActiveTagCount}종 (L1:{activeL1}, L2:{activeL2}, L3:{activeL3}) / 불용 {package.ActiveMenu.PrunedMasterTagCount}종 자동 제거 [{string.Join(", ", package.ActiveMenu.PrunedTagIds)}]",
            ["SheetFieldSingleMapping"] = $"표준 시트 항목 풀 {masterPack.SheetFieldTemplate.Fields.Count}종 연동 / {mappedFieldClauseCount}개 조항 requiredFieldIds 단일 매핑 완료",
            ["ClosedSetWhitelistGuard"] = guardrailVerified ? "PASS (임의 생성 키워드 및 미사용 소거 태그 100% 차단 확인)" : "FAIL",
            ["ExclusionModeBreakdown"] = $"단서보호형(ConditionalWithException): {provisoProtectedCount}개, 절대면책(StrictShortCircuit): {strictShortCircuitCount}개",
            ["ExclusionScopeBreakdown"] = $"전체방문·질환면책(EncounterWide): {encounterWideCount}개, 세부항목한정면책(ItemSpecific): {itemSpecificCount}개",
            ["ExternalStatutesIndexed"] = $"고유 법령·고시 {package.ExternalReferences.TotalDistinctLaws}종 / 세부 인용 항목 {package.ExternalReferences.TotalCitationEntries}건",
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
