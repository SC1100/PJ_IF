using System.Text.RegularExpressions;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// ON된 조항들의 requiredFieldIds 단일 매핑 합집합과 업로드된 sheet_field_template.json을 결합해
/// AI 호출 없이 목적별 최소 상담 시트 항목(fields)을 동적 조립·증분 갱신합니다.
/// </summary>
public sealed class SheetComposer
{
    public const string ProvisoFieldPrefix = "proviso::";

    public static bool IsProvisoFieldId(string? fieldId) =>
        !string.IsNullOrWhiteSpace(fieldId) &&
        fieldId.StartsWith(ProvisoFieldPrefix, StringComparison.Ordinal);

    public SheetComposeResult Compose(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        DomainMasterTemplates templates)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(activeClauses);
        ArgumentNullException.ThrowIfNull(templates);

        var existingById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);
        var newlyAdded = new List<string>();
        var totalRequired = new List<string>();
        var seenRequired = new HashSet<string>(StringComparer.Ordinal);
        var activatedTagSet = sheet.ActivatedTags.ToHashSet(StringComparer.Ordinal);

        // 변두리(Layer 2 공통 태그만으로 슬롯 끝에 걸린 조항) 때문에 무관한 시트 빈칸이 폭발하는 현상 방지:
        // Layer 1 또는 Layer 3 토픽 태그가 실제 매칭된 핵심 조항(또는 AlwaysOn / 순수 L2 정의 조항)만 시트 항목을 열도록 제한
        var topicGroundedClauses = activeClauses
            .Where(c => IsTopicGrounded(c, activatedTagSet))
            .ToList();

        var composingClauses = topicGroundedClauses.Count > 0
            ? topicGroundedClauses
            : activeClauses;

        foreach (var activeClause in composingClauses)
        {
            var clauseId = activeClause.Clause.ClauseId;
            foreach (var fieldId in activeClause.Bookmark.RequiredFieldIds)
            {
                if (!templates.SheetFieldsById.TryGetValue(fieldId, out var fieldTemplate))
                {
                    continue;
                }

                // 시트 항목 자체가 직접 태그 점화를 요구하는 경우(예: 간병비·제증명료 등 절대 면책 부대비용 항목):
                // 조항이 다른 공통 태그(예: '검사촬영')로 활성화되었더라도, 해당 항목 고유 태그('부대비진료비용')가
                // 실제 이용자 발화에 점화되지 않았다면 불필요한 헛질문을 막기 위해 시트 항목을 열지 않음
                if (fieldTemplate.RequireActivatedFieldTag &&
                    fieldTemplate.TriggerAnyTags.Count > 0 &&
                    !existingById.ContainsKey(fieldId) &&
                    !fieldTemplate.TriggerAnyTags.Any(activatedTagSet.Contains))
                {
                    continue;
                }

                if (seenRequired.Add(fieldId))
                {
                    totalRequired.Add(fieldId);
                }

                if (existingById.TryGetValue(fieldId, out var existingField))
                {
                    if (!existingField.SourceClauseIds.Contains(clauseId, StringComparer.Ordinal))
                    {
                        existingField.SourceClauseIds.Add(clauseId);
                    }
                }
                else
                {
                    var newField = new SheetField
                    {
                        FieldId = fieldTemplate.FieldId,
                        Title = fieldTemplate.Title,
                        SourceClauseIds = new List<string> { clauseId },
                        Status = SheetFieldStatus.Pending,
                        RecordedContent = null,
                        ConflictingContent = null,
                        TriggersExclusion = false,
                        DocumentCheckHint = fieldTemplate.DefaultDocHint
                    };

                    sheet.Fields.Add(newField);
                    existingById[fieldId] = newField;
                    newlyAdded.Add(fieldId);
                }
            }
        }

        return new SheetComposeResult
        {
            NewlyAddedFieldIds = newlyAdded,
            TotalRequiredFieldIds = totalRequired
        };
    }

    /// <summary>
    /// 단서 보유 면책 조항(ConditionalWithException)이 실제 면책으로 트리거되었을 때,
    /// 원문의 예외 단서("다만, ~는 보상") 충족 여부를 독립적으로 확인하기 위한 동적 시트 항목(proviso::&lt;clauseId&gt;)을
    /// 세션당 1회만 Pending 상태로 자동 생성합니다 (토큰 0원 · 도메인 무관 · 무한루프 방지).
    /// </summary>
    public List<string> ComposeProvisoFields(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        DomainMasterTemplates? templates = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(activeClauses);

        var newlyAddedProvisoIds = new List<string>();
        if (sheet.Fields.Count == 0 || activeClauses.Count == 0)
        {
            return newlyAddedProvisoIds;
        }

        var existingById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);
        var activeById = activeClauses.ToDictionary(c => c.Clause.ClauseId, StringComparer.Ordinal);

        // 기존 일반 시트 항목(proviso:: 자체 제외) 중 Filled 상태인 항목을 검사:
        // - TriggersExclusion == true: Stage 2 명시 TriggeredExclusionClauseIds 또는 KCD 매칭
        // - TriggersExclusion == false (Pass 1 Stage 1 선기입 단계): SourceClauseIds 중 ConditionalWithException 조항의
        //   KCD 범위 코드(예: O00-O99, N96-N98, F04-F99, K00-K08)와 결정론적으로 일치하는 경우 선제 개설하여
        //   Pass 1이 단서 미확인 상태로 FinalBriefing에 오진입하는 현상을 원천 차단
        var candidateFields = sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Filled &&
                        !IsProvisoFieldId(f.FieldId))
            .ToList();

        foreach (var field in candidateFields)
        {
            var targetClauseIds = ResolveTriggeredProvisoClauseIds(field, activeById);
            foreach (var clauseId in targetClauseIds)
            {
                if (!activeById.TryGetValue(clauseId, out var activeClause) ||
                    !string.Equals(activeClause.Bookmark.ExclusionMode, ExclusionModes.ConditionalWithException, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Silent Flagging 쟁점(예: 의료법상 의과 '의사' vs 한의사/치과의사 면허 경계)이
                // 이용자 직접 질문을 금지(suppressProvisoQuestion=true)하도록 지정한 조항은
                // proviso:: Pending 질문 항목을 열지 않고 최종 브리핑 서류 점검 가이던스로 분리
                if (IsProvisoSuppressedBySilentIssue(activeClause, templates))
                {
                    continue;
                }

                var provisoFieldId = $"{ProvisoFieldPrefix}{clauseId}";
                if (existingById.ContainsKey(provisoFieldId))
                {
                    continue;
                }

                var provisoField = new SheetField
                {
                    FieldId = provisoFieldId,
                    Title = $"[예외 단서 확인] {activeClause.Clause.ArticleTitle}",
                    SourceClauseIds = new List<string> { clauseId },
                    Status = SheetFieldStatus.Pending,
                    RecordedContent = null,
                    ConflictingContent = null,
                    TriggersExclusion = false,
                    DocumentCheckHint = field.DocumentCheckHint
                };

                sheet.Fields.Add(provisoField);
                existingById[provisoFieldId] = provisoField;
                newlyAddedProvisoIds.Add(provisoFieldId);
            }
        }

        return newlyAddedProvisoIds;
    }

    private static readonly Regex KcdCodeTokenRegex = new(@"(?<![A-Za-z0-9])([A-Za-z])(\d{2})(?:\.(\d+))?(?![A-Za-z0-9])", RegexOptions.Compiled);
    private static readonly Regex KcdRangeSpecRegex = new(@"^([A-Za-z])(\d{2})\s*[-~∼]\s*([A-Za-z])(\d{2})$", RegexOptions.Compiled);

    private static IReadOnlyList<string> ResolveTriggeredProvisoClauseIds(
        SheetField field,
        IReadOnlyDictionary<string, ActiveClauseContext> activeById)
    {
        // 1순위: Stage 2가 원문 대조로 명시 지정한 TriggeredExclusionClauseIds 사용
        if (field.TriggersExclusion && field.TriggeredExclusionClauseIds.Count > 0)
        {
            return field.TriggeredExclusionClauseIds;
        }

        // 2순위: RecordedContent의 질병코드가 SourceClauseIds 중 ConditionalWithException 조항의 ExtractedKcdCodes와 정확히 일치하는 경우 결정론적 매칭
        // (TriggersExclusion == false인 Pass 1 단계에서는 단일 예외코드(G47.3 등) 오개설을 막기 위해 KCD 범위 코드(O00-O99 등)만 매칭)
        if (string.IsNullOrWhiteSpace(field.RecordedContent))
        {
            return Array.Empty<string>();
        }

        var rangeOnly = !field.TriggersExclusion;
        var matchedIds = new List<string>();
        foreach (var sourceId in field.SourceClauseIds)
        {
            if (!activeById.TryGetValue(sourceId, out var ac) ||
                !string.Equals(ac.Bookmark.ExclusionMode, ExclusionModes.ConditionalWithException, StringComparison.OrdinalIgnoreCase) ||
                ac.Bookmark.ExtractedKcdCodes.Count == 0)
            {
                continue;
            }

            if (MatchesAnyKcdCode(field.RecordedContent, ac.Bookmark.ExtractedKcdCodes, rangeOnly))
            {
                matchedIds.Add(sourceId);
            }
        }

        return matchedIds;
    }

    private static bool MatchesAnyKcdCode(string content, IReadOnlyList<string> kcdSpecs, bool rangeOnly = false)
    {
        var matches = KcdCodeTokenRegex.Matches(content);
        if (matches.Count == 0)
        {
            return false;
        }

        foreach (Match m in matches)
        {
            var letter = char.ToUpperInvariant(m.Groups[1].Value[0]);
            var num = int.Parse(m.Groups[2].Value);
            var fullCode = m.Value.ToUpperInvariant();

            foreach (var rawSpec in kcdSpecs)
            {
                var spec = rawSpec.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(spec))
                {
                    continue;
                }

                var rangeMatch = KcdRangeSpecRegex.Match(spec);
                if (rangeMatch.Success)
                {
                    var startLetter = char.ToUpperInvariant(rangeMatch.Groups[1].Value[0]);
                    var startNum = int.Parse(rangeMatch.Groups[2].Value);
                    var endLetter = char.ToUpperInvariant(rangeMatch.Groups[3].Value[0]);
                    var endNum = int.Parse(rangeMatch.Groups[4].Value);
                    if (letter >= startLetter && letter <= endLetter && num >= startNum && num <= endNum)
                    {
                        return true;
                    }
                }
                else if (!rangeOnly &&
                         (string.Equals(fullCode, spec, StringComparison.Ordinal) ||
                          fullCode.StartsWith(spec + ".", StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsProvisoSuppressedBySilentIssue(
        ActiveClauseContext activeClause,
        DomainMasterTemplates? templates)
    {
        if (templates is null || activeClause.Bookmark.IssuePatternIds.Count == 0)
        {
            return false;
        }

        foreach (var issueId in activeClause.Bookmark.IssuePatternIds)
        {
            if (templates.IssuePlaybooksById.TryGetValue(issueId, out var playbook) &&
                playbook.SuppressProvisoQuestion)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTopicGrounded(ActiveClauseContext clauseContext, HashSet<string> activatedTags)
    {
        if (clauseContext.IsAlwaysOn)
        {
            return true;
        }

        var layers = clauseContext.Bookmark.TagLayers;
        if (layers.Layer1.Count == 0 && layers.Layer3.Count == 0)
        {
            return true;
        }

        return layers.Layer1.Any(activatedTags.Contains) ||
               layers.Layer3.Any(activatedTags.Contains);
    }
}
