using System.Text.RegularExpressions;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N4 구현체: 수동 입력 데이터 없이 도메인 공통 템플릿(data/templates/{domainId}/)과
/// 정규화 규칙(normalization_rules.json)만으로 약관 조항의 3-Layer 순수 책갈피 태그,
/// 최소 상담 시트 조립용 단일 매핑(requiredFieldIds), 상호 참조 링크, 실무 쟁점 포인터를 자동 생성한다.
/// </summary>
public sealed class DomainTagAndIssueMapper : ITagAndIssueMapper
{
    private readonly NormalizationRulesConfig _rulesConfig;
    private readonly ISemanticClauseAnnotator _semanticAnnotator;
    private readonly List<Regex> _maskingPatterns;

    public DomainTagAndIssueMapper(
        NormalizationRulesConfig rulesConfig,
        ISemanticClauseAnnotator semanticAnnotator)
    {
        _rulesConfig = rulesConfig;
        _semanticAnnotator = semanticAnnotator;
        _maskingPatterns = _rulesConfig.TextMaskingForTagScan.IgnoredParentheticalPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Regex(p, RegexOptions.Compiled))
            .ToList();
    }

    public List<ClauseBookmarkGuide> BuildBookmarkGuides(
        RawPolicySourceDocument rawSource,
        IReadOnlyList<RawSourceBlock> rawBlocks,
        IReadOnlyList<NormalizedClause> clauses,
        IReadOnlyDictionary<string, IReadOnlyList<string>> clauseToKcdCodes,
        IReadOnlyDictionary<string, string> clauseToExclusionMode,
        IReadOnlyDictionary<string, string> clauseToExclusionScope,
        IReadOnlyDictionary<string, List<string>> clauseToStatuteIds,
        MasterTemplatePack masterPack)
    {
        var tagDefs = masterPack.TagTemplate.Tags
            .ToDictionary(t => t.TagId, StringComparer.Ordinal);

        var fieldDefs = masterPack.SheetFieldTemplate.Fields
            .ToDictionary(f => f.FieldId, StringComparer.Ordinal);

        var scopesById = rawSource.Scopes
            .ToDictionary(s => s.ScopeId, StringComparer.Ordinal);

        var bookmarks = new List<ClauseBookmarkGuide>(clauses.Count);

        for (var i = 0; i < clauses.Count; i++)
        {
            var rawBlock = rawBlocks[i];
            var clause = clauses[i];
            var kcdCodes = clauseToKcdCodes.TryGetValue(clause.ClauseId, out var codes)
                ? codes
                : Array.Empty<string>();
            var exclusionMode = clauseToExclusionMode.TryGetValue(clause.ClauseId, out var mode)
                ? mode
                : "None";
            var exclusionScope = clauseToExclusionScope.TryGetValue(clause.ClauseId, out var scope)
                ? scope
                : "None";
            var statuteIds = clauseToStatuteIds.TryGetValue(clause.ClauseId, out var sIds)
                ? sIds
                : new List<string>();

            var (semanticTags, semanticFieldIds) = _semanticAnnotator.SelectFromMasterTemplates(
                clause,
                masterPack.TagTemplate,
                masterPack.SheetFieldTemplate);

            var collectedTags = InferClauseTags(
                clause,
                kcdCodes,
                semanticTags,
                scopesById,
                tagDefs,
                masterPack);

            var layers = DistributeIntoLayers(collectedTags, tagDefs);
            var requiredFieldIds = MatchRequiredSheetFields(
                clause,
                collectedTags,
                semanticFieldIds,
                fieldDefs,
                masterPack.SheetFieldTemplate);
            var linkedClauseIds = ResolveAutoLinks(clause, clauses);
            var issuePatternIds = MatchIssuePlaybooks(clause, collectedTags, masterPack.IssueTemplate);

            bookmarks.Add(new ClauseBookmarkGuide
            {
                ClauseId = clause.ClauseId,
                TagLayers = layers,
                RequiredFieldIds = requiredFieldIds,
                ExclusionMode = exclusionMode,
                ExclusionScope = exclusionScope,
                ExtractedKcdCodes = kcdCodes.ToList(),
                IsAlwaysOn = rawBlock.IsAlwaysOn,
                LinkedClauseIds = linkedClauseIds,
                IssuePatternIds = issuePatternIds,
                StatuteRefIds = statuteIds.Distinct(StringComparer.Ordinal).ToList(),
                ClauseSpecificNote = null
            });
        }

        return bookmarks;
    }

    public LexiconCandidatesDocument CollectNewLexiconCandidates(
        RawPolicySourceDocument source,
        MasterLexiconTemplateDocument existingLexicon)
    {
        var knownTerms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in existingLexicon.Entries)
        {
            foreach (var t in entry.PolicySignals) knownTerms.Add(t);
            foreach (var s in entry.EverydayTerms) knownTerms.Add(s);
        }

        var candidates = new List<LexiconCandidateItem>();
        foreach (var pair in source.PurifiedTermPairs)
        {
            var hasOriginal = knownTerms.Contains(pair.OriginalTerm);
            var hasPurified = knownTerms.Contains(pair.PurifiedTerm);

            if (!hasOriginal || !hasPurified)
            {
                candidates.Add(new LexiconCandidateItem
                {
                    PolicyTerm = pair.OriginalTerm,
                    PurifiedOrEverydayTerm = pair.PurifiedTerm,
                    SourcePage = pair.SourcePage,
                    ReviewStatus = "PendingTemplateMerge"
                });
            }
        }

        return new LexiconCandidatesDocument
        {
            DomainId = source.DomainId,
            GeneratedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            SourceContractGroupId = source.ContractGroupId,
            SourceVersionId = source.VersionId,
            Candidates = candidates
        };
    }

    private HashSet<string> InferClauseTags(
        NormalizedClause clause,
        IReadOnlyList<string> extractedKcdCodes,
        IReadOnlyList<string> semanticTags,
        IReadOnlyDictionary<string, PolicyScopeDefinition> scopesById,
        IReadOnlyDictionary<string, TagDefinition> tagDefs,
        MasterTemplatePack masterPack)
    {
        var collected = new HashSet<string>(StringComparer.Ordinal);

        scopesById.TryGetValue(clause.ScopeId, out var scopeDef);
        var scopeAndParentContext = $"{scopeDef?.DisplayName ?? string.Empty} {clause.ParentLeadText ?? string.Empty}";

        // 1) 담보 스코프 및 상위 리드문 기반 구조적 책갈피 추론 (일반 규칙)
        foreach (var rule in _rulesConfig.ScopeStructuralInference)
        {
            if (rule.OnlyWhenLayer3Empty)
            {
                continue;
            }

            if (rule.OnlyForRoles.Count > 0 &&
                !rule.OnlyForRoles.Contains(clause.ClauseRole, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var scopeMatched = !string.IsNullOrWhiteSpace(rule.MatchInScopeOrParent) &&
                               scopeAndParentContext.Contains(rule.MatchInScopeOrParent, StringComparison.OrdinalIgnoreCase);

            var coverageMatched = !string.IsNullOrWhiteSpace(rule.MatchInCoverageItem) &&
                                  clause.CoverageItem.Contains(rule.MatchInCoverageItem, StringComparison.OrdinalIgnoreCase);

            if ((scopeMatched || coverageMatched) && !string.IsNullOrWhiteSpace(rule.AddTag))
            {
                collected.Add(rule.AddTag);
            }
        }

        // 2) 비교·제외 괄호 문구(예: '(3대비급여는 제외합니다)') 마스킹 후 policySignals 및 KCD 코드 스캔
        var maskedBody = MaskIgnoredParentheticals(clause.Text);
        var scanSurface = $"{clause.ArticleTitle}\n{clause.ParentLeadText ?? string.Empty}\n{maskedBody}";

        foreach (var entry in masterPack.LexiconTemplate.Entries)
        {
            var codeHit = extractedKcdCodes.Any(code =>
                entry.CodePatterns.Contains(code, StringComparer.OrdinalIgnoreCase));

            var signalHit = entry.PolicySignals.Any(sig =>
                !string.IsNullOrWhiteSpace(sig) &&
                scanSurface.Contains(sig, StringComparison.OrdinalIgnoreCase));

            if (codeHit || signalHit)
            {
                collected.Add(entry.TagId);
            }
        }

        // 3) 선택적 LLM 보조 태깅 결합
        foreach (var semTag in semanticTags)
        {
            if (tagDefs.ContainsKey(semTag))
            {
                collected.Add(semTag);
            }
        }

        // 3b) 세부 특칙(Layer 3) 미보유 조항 한정 구조적 추론 (예: 타 세부 질환·시술 L3 면책 조항의 범용 검사 태그 과점 방지)
        var hasAnyLayer3 = collected.Any(t => tagDefs.TryGetValue(t, out var d) && d.Layer == 3);
        if (!hasAnyLayer3)
        {
            foreach (var rule in _rulesConfig.ScopeStructuralInference.Where(r => r.OnlyWhenLayer3Empty))
            {
                if (rule.OnlyForRoles.Count > 0 &&
                    !rule.OnlyForRoles.Contains(clause.ClauseRole, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var scopeMatched = !string.IsNullOrWhiteSpace(rule.MatchInScopeOrParent) &&
                                   scopeAndParentContext.Contains(rule.MatchInScopeOrParent, StringComparison.OrdinalIgnoreCase);

                var coverageMatched = !string.IsNullOrWhiteSpace(rule.MatchInCoverageItem) &&
                                      clause.CoverageItem.Contains(rule.MatchInCoverageItem, StringComparison.OrdinalIgnoreCase);

                if ((scopeMatched || coverageMatched) && !string.IsNullOrWhiteSpace(rule.AddTag))
                {
                    collected.Add(rule.AddTag);
                }
            }
        }

        // 4) 한도(Limit) 조항에 L1 진입축이 비어 있으면 계약특칙 자동 보강
        if (string.Equals(clause.ClauseRole, "Limit", StringComparison.OrdinalIgnoreCase) &&
            !collected.Any(t => tagDefs.TryGetValue(t, out var d) && d.Layer == 1))
        {
            collected.Add("계약특칙");
        }

        // 5) implies 확정 함의 연쇄 확장
        var queue = new Queue<string>(collected);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!tagDefs.TryGetValue(current, out var def)) continue;

            foreach (var imp in def.Implies)
            {
                if (collected.Add(imp))
                {
                    queue.Enqueue(imp);
                }
            }
        }

        return collected;
    }

    private string MaskIgnoredParentheticals(string text)
    {
        var masked = text;
        foreach (var rx in _maskingPatterns)
        {
            masked = rx.Replace(masked, " ");
        }
        return masked;
    }

    private static ClauseTagLayers DistributeIntoLayers(
        IEnumerable<string> collectedTags,
        IReadOnlyDictionary<string, TagDefinition> tagDefs)
    {
        var layers = new ClauseTagLayers();

        foreach (var tagId in collectedTags)
        {
            if (!tagDefs.TryGetValue(tagId, out var def))
            {
                layers.Layer1.Add(tagId);
                continue;
            }

            switch (def.Layer)
            {
                case 1:
                    layers.Layer1.Add(tagId);
                    break;
                case 2:
                    layers.Layer2.Add(tagId);
                    break;
                case 3:
                    layers.Layer3.Add(tagId);
                    break;
            }
        }

        layers.Layer1 = layers.Layer1.Distinct(StringComparer.Ordinal).ToList();
        layers.Layer2 = layers.Layer2.Distinct(StringComparer.Ordinal).ToList();
        layers.Layer3 = layers.Layer3.Distinct(StringComparer.Ordinal).ToList();
        return layers;
    }

    private List<string> MatchRequiredSheetFields(
        NormalizedClause clause,
        HashSet<string> collectedTags,
        IReadOnlyList<string> semanticFieldIds,
        IReadOnlyDictionary<string, SheetFieldTemplateEntry> fieldDefs,
        SheetFieldTemplateDocument sheetFieldTemplate)
    {
        var matchedFieldIds = new List<string>();
        var maskedBody = MaskIgnoredParentheticals(clause.Text);
        var combinedText = $"{clause.ParentLeadText ?? string.Empty}\n{maskedBody}";

        foreach (var field in sheetFieldTemplate.Fields)
        {
            if (field.TriggerClauseRoles.Count > 0 &&
                !field.TriggerClauseRoles.Contains(clause.ClauseRole, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (field.TriggerAnyTags.Count > 0 &&
                !field.TriggerAnyTags.Any(collectedTags.Contains))
            {
                continue;
            }

            if (field.TriggerTextKeywords.Count > 0 &&
                !field.TriggerTextKeywords.Any(kw => combinedText.Contains(kw, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!matchedFieldIds.Contains(field.FieldId, StringComparer.Ordinal))
            {
                matchedFieldIds.Add(field.FieldId);
            }
        }

        foreach (var semField in semanticFieldIds)
        {
            if (fieldDefs.ContainsKey(semField) && !matchedFieldIds.Contains(semField, StringComparer.Ordinal))
            {
                matchedFieldIds.Add(semField);
            }
        }

        return matchedFieldIds;
    }

    private List<string> ResolveAutoLinks(
        NormalizedClause sourceClause,
        IReadOnlyList<NormalizedClause> allClauses)
    {
        var linkedIds = new List<string>();
        var combinedSourceText = $"{sourceClause.ParentLeadText ?? string.Empty}\n{sourceClause.Text}";

        foreach (var rule in _rulesConfig.AutoLinkingRules)
        {
            if (rule.WhenClauseRoleIn.Count > 0 &&
                !rule.WhenClauseRoleIn.Contains(sourceClause.ClauseRole, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (rule.WhenTextContainsAny.Count > 0 &&
                !rule.WhenTextContainsAny.Any(kw => combinedSourceText.Contains(kw, StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (var candidate in allClauses)
            {
                if (string.Equals(candidate.ClauseId, sourceClause.ClauseId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (rule.SameScopeOnly &&
                    !string.Equals(candidate.ScopeId, sourceClause.ScopeId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(rule.TargetClauseRole) &&
                    !string.Equals(candidate.ClauseRole, rule.TargetClauseRole, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(rule.TargetTextMustContain) &&
                    !candidate.Text.Contains(rule.TargetTextMustContain, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!linkedIds.Contains(candidate.ClauseId, StringComparer.Ordinal))
                {
                    linkedIds.Add(candidate.ClauseId);
                }
            }
        }

        return linkedIds;
    }

    private static List<string> MatchIssuePlaybooks(
        NormalizedClause clause,
        HashSet<string> collectedTags,
        MasterIssueTemplateDocument issueTemplate)
    {
        var matchedIssues = new List<string>();
        var combinedText = $"{clause.ParentLeadText ?? string.Empty}\n{clause.Text}";

        foreach (var playbook in issueTemplate.Playbooks)
        {
            if (playbook.TriggerClauseRoles.Count > 0 &&
                !playbook.TriggerClauseRoles.Contains(clause.ClauseRole, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (playbook.TriggerAnyTags.Count > 0 &&
                !playbook.TriggerAnyTags.Any(collectedTags.Contains))
            {
                continue;
            }

            if (playbook.TriggerTextKeywords.Count > 0 &&
                !playbook.TriggerTextKeywords.Any(kw => combinedText.Contains(kw, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!matchedIssues.Contains(playbook.IssuePatternId, StringComparer.Ordinal))
            {
                matchedIssues.Add(playbook.IssuePatternId);
            }
        }

        return matchedIssues;
    }
}
