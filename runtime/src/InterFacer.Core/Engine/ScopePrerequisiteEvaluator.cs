using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 선택특약(Rider) 전제조건 동적 평가기.
/// - 시트의 RiderStates 원본(Unasked 등)을 절대 덮어쓰거나 파괴하지 않고,
///   매 턴 현재 상담 시트 상태에 따라 전제조건이 명백히 배제된 특약만 일시 보류(Suppressed) 판정합니다.
/// - 추후 이용자가 번복(Conflict)하거나 새로운 사실(예: 비급여 항목 발견, 산정특례 질환 언급)을 추가하면
///   보류가 즉시 해제되어 해당 특약 조항 활성화와 특약 가입 확인이 자동으로 복구됩니다.
/// </summary>
public static class ScopePrerequisiteEvaluator
{
    public static HashSet<string> GetTemporarilySuppressedScopes(
        ContractPolicyPackage contract,
        ConsultationSheet sheet,
        IReadOnlySet<string>? currentTurnDirectTags = null)
    {
        return GetSuppressedScopeViolatedFieldIds(contract, sheet, currentTurnDirectTags)
            .Keys
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// 일시 보류(Suppressed)된 특약 scopeId별 위반 전제조건 fieldId 목록을 반환합니다.
    /// (이용자가 이미 가입(Subscribed)한 특약이 전제조건 미충족으로 보류된 경우,
    /// 최종 브리핑에서 비해당 근거 원문(Definition)을 인용할 수 있도록 보존 판단에 활용됩니다.)
    /// </summary>
    public static Dictionary<string, HashSet<string>> GetSuppressedScopeViolatedFieldIds(
        ContractPolicyPackage contract,
        ConsultationSheet sheet,
        IReadOnlySet<string>? currentTurnDirectTags = null)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(sheet);

        var suppressedByScope = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (sheet.Fields.Count == 0)
        {
            return suppressedByScope;
        }

        var fieldsById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);

        // 이번 턴 직접 발화에서 닫혀 있던(NotApplicable) 전제 필드의 핵심 태그가 새로 언급된 경우 재오픈(복구)
        if (currentTurnDirectTags is { Count: > 0 })
        {
            foreach (var scope in contract.Manifest.Scopes)
            {
                if (scope.IsMandatory || scope.Prerequisites.Count == 0)
                {
                    continue;
                }

                foreach (var rule in scope.Prerequisites)
                {
                    if (rule.ReopenWhenDirectTagIn.Count == 0 ||
                        !fieldsById.TryGetValue(rule.FieldId, out var existingField) ||
                        existingField.Status != SheetFieldStatus.NotApplicable)
                    {
                        continue;
                    }

                    if (rule.ReopenWhenDirectTagIn.Any(currentTurnDirectTags.Contains))
                    {
                        existingField.Status = SheetFieldStatus.Pending;
                    }
                }
            }
        }

        foreach (var scope in contract.Manifest.Scopes)
        {
            if (scope.IsMandatory || scope.Prerequisites.Count == 0)
            {
                continue;
            }

            foreach (var rule in scope.Prerequisites)
            {
                if (IsRuleViolated(rule, fieldsById, sheet.ActivatedTags, currentTurnDirectTags))
                {
                    if (!suppressedByScope.TryGetValue(scope.ScopeId, out var violatedFields))
                    {
                        violatedFields = new HashSet<string>(StringComparer.Ordinal);
                        suppressedByScope[scope.ScopeId] = violatedFields;
                    }

                    if (!string.IsNullOrWhiteSpace(rule.FieldId))
                    {
                        violatedFields.Add(rule.FieldId);
                    }
                }
            }
        }

        return suppressedByScope;
    }

    private static bool IsRuleViolated(
        ScopePrerequisiteRule rule,
        IReadOnlyDictionary<string, SheetField> fieldsById,
        IReadOnlyCollection<string> activatedTags,
        IReadOnlySet<string>? currentTurnDirectTags)
    {
        if (string.IsNullOrWhiteSpace(rule.FieldId) ||
            !fieldsById.TryGetValue(rule.FieldId, out var field))
        {
            return false;
        }

        // 미확인(Pending/Unknown) 또는 말 번복 확인 중(Conflict)일 때는 절대 성급히 배제하지 않음
        if (field.Status is SheetFieldStatus.Pending or SheetFieldStatus.Unknown or SheetFieldStatus.Conflict)
        {
            return false;
        }

        // 이번 턴 직접 발화로 복구 태그가 들어온 경우 보류 해제
        if (currentTurnDirectTags is { Count: > 0 } &&
            rule.ReopenWhenDirectTagIn.Count > 0 &&
            rule.ReopenWhenDirectTagIn.Any(currentTurnDirectTags.Contains))
        {
            return false;
        }

        if (field.Status == SheetFieldStatus.NotApplicable)
        {
            return rule.SuppressWhenFieldNotApplicable;
        }

        if (field.Status == SheetFieldStatus.Filled)
        {
            var raw = field.RecordedContent;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            // 태그 축 우선 모드(tagAxisPriority == true, 예: field_cost_category의 '비급여'/'건보미적용감면'):
            // 시트에 활성 태그가 기록되어 있다면, LLM이 기입한 괄호 부연 문구("(비급여 언급 없음)" 등)의 문자열 매칭보다
            // Stage 1 + KeywordTagMatcher가 판별한 태그 축(requireAnyTagWhenFieldFilled)을 우선 평가하여 오유지를 원천 차단
            var hasTagAxisContext = rule.RequireAnyTagWhenFieldFilled.Count > 0 &&
                                    (activatedTags.Count > 0 || currentTurnDirectTags is { Count: > 0 });
            if (rule.TagAxisPriority && hasTagAxisContext)
            {
                var hasRequiredTag = rule.RequireAnyTagWhenFieldFilled.Any(req =>
                    !string.IsNullOrWhiteSpace(req) &&
                    (activatedTags.Contains(req, StringComparer.Ordinal) ||
                     (currentTurnDirectTags is not null && currentTurnDirectTags.Contains(req))));

                if (!hasRequiredTag)
                {
                    return true;
                }
            }

            var cleaned = raw;
            foreach (var neg in rule.NegatedPhrasesToStrip)
            {
                if (!string.IsNullOrWhiteSpace(neg))
                {
                    cleaned = cleaned.Replace(neg, " ", StringComparison.OrdinalIgnoreCase);
                }
            }

            // 복합 케이스 보호: 부정 구문을 걷어낸 뒤 긍정 전제어(예: '해당 확인됨', 복합 영수증의 '비급여')가 살아 있으면 활성 유지
            if (rule.KeepActiveWhenFilledContainsAny.Any(term =>
                    !string.IsNullOrWhiteSpace(term) &&
                    cleaned.Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            // 태그 축 기반 보류(기본 순서): 전제 필드가 Filled로 확정되었고 시트에 활성 태그가 기록된 상태에서
            // 필수 태그 축이 전혀 활성화되지 않았다면 자연어 표현 변형("급여 항목 비용 발생" 등)에 관계없이 특약을 일시 보류
            if (hasTagAxisContext)
            {
                var hasRequiredTag = rule.RequireAnyTagWhenFieldFilled.Any(req =>
                    !string.IsNullOrWhiteSpace(req) &&
                    (activatedTags.Contains(req, StringComparer.Ordinal) ||
                     (currentTurnDirectTags is not null && currentTurnDirectTags.Contains(req))));

                if (!hasRequiredTag)
                {
                    return true;
                }
            }

            if (rule.SuppressWhenFilledContainsAny.Any(term =>
                    !string.IsNullOrWhiteSpace(term) &&
                    raw.Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }
}
