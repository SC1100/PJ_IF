using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// ON된 조항들의 requiredFieldIds 단일 매핑 합집합과 업로드된 sheet_field_template.json을 결합해
/// AI 호출 없이 목적별 최소 상담 시트 항목(fields)을 동적 조립·증분 갱신합니다.
/// </summary>
public sealed class SheetComposer
{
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
