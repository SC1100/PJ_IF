using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N2 구현체: 원문(VerbatimText)을 한 글자도 수정하지 않고 보존하면서,
/// 하위 항·호 분해 시 문맥 유실을 방지하는 계층 경로(breadcrumb)와 상위 리드문을 결합한다.
/// </summary>
public sealed class ClauseDecompositionService : IClauseDecomposer
{
    public NormalizedClause ComposeClause(RawSourceBlock block)
    {
        var breadcrumb = block.HierarchyPath.Count > 0
            ? string.Join(" > ", block.HierarchyPath)
            : block.ArticleTitle;

        return new NormalizedClause
        {
            ClauseId = block.ClauseId,
            ScopeId = block.ScopeId,
            CoverageItem = block.CoverageItem,
            ClauseRole = block.ClauseRole,
            ArticleTitle = block.ArticleTitle,
            Breadcrumb = breadcrumb,
            ParentLeadText = string.IsNullOrWhiteSpace(block.ParentLeadText) ? null : block.ParentLeadText,
            // 핵심 원칙: 원문 스트링은 트림·치환·요약 없이 100% 그대로 보존
            Text = block.VerbatimText,
            SourcePage = block.SourcePage
        };
    }
}
