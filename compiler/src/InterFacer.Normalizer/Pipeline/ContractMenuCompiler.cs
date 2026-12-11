using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N5 구현체: 도메인 공통 템플릿(data/templates/{domainId}/)으로부터
/// 해당 계약(전 버전 합집합)의 약관 조항들에 실제로 사용된 태그·단일명사·질병코드만 추출하여
/// 계약 하위 레벨의 전용 태그 메뉴판(active_menu.json)을 컴파일하고 미사용 태그를 전량 소거한다.
/// </summary>
public sealed class ContractMenuCompiler : IContractMenuCompiler
{
    private readonly NormalizationRulesConfig _rulesConfig;

    public ContractMenuCompiler(NormalizationRulesConfig rulesConfig)
    {
        _rulesConfig = rulesConfig;
    }

    public ContractActiveMenuDocument CompileActiveMenu(
        ProductManifestDocument manifest,
        IReadOnlyList<PolicyMetadataDocument> versionMetadatas,
        MasterTemplatePack masterPack)
    {
        AttachScopePrerequisites(manifest);

        var masterTags = masterPack.TagTemplate.Tags
            .Concat(manifest.CustomTagExtensions)
            .GroupBy(t => t.TagId, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        var tagMap = masterTags.ToDictionary(t => t.TagId, StringComparer.Ordinal);
        var lexiconMap = masterPack.LexiconTemplate.Entries
            .ToDictionary(e => e.TagId, StringComparer.Ordinal);

        // 1) 계약 내 모든 버전의 metadata.json에서 실제 사용된 책갈피 태그 합집합 수집
        var activeSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var meta in versionMetadatas)
        {
            foreach (var bm in meta.ClauseBookmarks)
            {
                foreach (var tag in bm.TagLayers.AllTags())
                {
                    activeSet.Add(tag);
                }
            }
        }

        // 2) 사용된 태그가 함의(implies)하는 상위 태그까지 연쇄 포함 (미사용 태그는 층위와 무관하게 전량 제거)
        var queue = new Queue<string>(activeSet);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!tagMap.TryGetValue(current, out var def)) continue;

            foreach (var imp in def.Implies)
            {
                if (activeSet.Add(imp))
                {
                    queue.Enqueue(imp);
                }
            }
        }

        var sampleCount = Math.Max(3, _rulesConfig.Scoring.SampleKeywordsPerMenuItem);
        var menuItems = new List<ActiveMenuItem>();
        var prunedTagIds = new List<string>();

        foreach (var tagDef in masterTags.OrderBy(t => t.Layer))
        {
            if (!activeSet.Contains(tagDef.TagId))
            {
                prunedTagIds.Add(tagDef.TagId);
                continue;
            }

            lexiconMap.TryGetValue(tagDef.TagId, out var lexEntry);
            var everydayTerms = lexEntry?.EverydayTerms ?? new List<string>();
            var codePatterns = lexEntry?.CodePatterns ?? new List<string>();

            menuItems.Add(new ActiveMenuItem
            {
                TagId = tagDef.TagId,
                Layer = tagDef.Layer,
                Implies = tagDef.Implies.Where(activeSet.Contains).ToList(),
                Description = tagDef.Description,
                SampleKeywordsForAi = everydayTerms.Take(sampleCount).ToList(),
                MatcherTerms = everydayTerms.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                CodePatterns = codePatterns.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            });
        }

        return new ContractActiveMenuDocument
        {
            ContractGroupId = manifest.ContractGroupId,
            DomainId = manifest.DomainId,
            CompiledAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            CompiledFromVersionIds = versionMetadatas.Select(m => m.VersionId).Distinct(StringComparer.Ordinal).ToList(),
            TotalMasterTagCount = masterTags.Count,
            TotalActiveTagCount = menuItems.Count,
            PrunedMasterTagCount = prunedTagIds.Count,
            PrunedTagIds = prunedTagIds,
            SingleCharKoreanParticles = _rulesConfig.SingleCharKoreanParticles.ToList(),
            MenuItems = menuItems
        };
    }

    private void AttachScopePrerequisites(ProductManifestDocument manifest)
    {
        if (_rulesConfig.ScopePrerequisiteInference.Count == 0)
        {
            return;
        }

        foreach (var scope in manifest.Scopes)
        {
            foreach (var rule in _rulesConfig.ScopePrerequisiteInference)
            {
                if (rule.OnlyNonMandatory && scope.IsMandatory)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(rule.MatchInScopeDisplayName) ||
                    !scope.DisplayName.Contains(rule.MatchInScopeDisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(rule.Prerequisite.FieldId) ||
                    scope.Prerequisites.Any(p => string.Equals(p.FieldId, rule.Prerequisite.FieldId, StringComparison.Ordinal)))
                {
                    continue;
                }

                scope.Prerequisites.Add(new ScopePrerequisiteRule
                {
                    FieldId = rule.Prerequisite.FieldId,
                    SuppressWhenFieldNotApplicable = rule.Prerequisite.SuppressWhenFieldNotApplicable,
                    SuppressWhenFilledContainsAny = rule.Prerequisite.SuppressWhenFilledContainsAny.ToList(),
                    NegatedPhrasesToStrip = rule.Prerequisite.NegatedPhrasesToStrip.ToList(),
                    KeepActiveWhenFilledContainsAny = rule.Prerequisite.KeepActiveWhenFilledContainsAny.ToList(),
                    RequireAnyTagWhenFieldFilled = rule.Prerequisite.RequireAnyTagWhenFieldFilled.ToList(),
                    TagAxisPriority = rule.Prerequisite.TagAxisPriority,
                    ReopenWhenDirectTagIn = rule.Prerequisite.ReopenWhenDirectTagIn.ToList()
                });
            }
        }
    }
}
