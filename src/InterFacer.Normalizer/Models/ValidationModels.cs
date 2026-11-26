using System.Text.Json.Serialization;

namespace InterFacer.Normalizer.Models;

public sealed class GoldenQuerySuiteDocument
{
    [JsonPropertyName("suiteName")]
    public string SuiteName { get; set; } = string.Empty;

    [JsonPropertyName("maxActiveClauses")]
    public int MaxActiveClauses { get; set; } = 8;

    [JsonPropertyName("queries")]
    public List<GoldenQueryCase> Queries { get; set; } = new();
}

public sealed class GoldenQueryCase
{
    [JsonPropertyName("caseId")]
    public string CaseId { get; set; } = string.Empty;

    [JsonPropertyName("userUtterance")]
    public string UserUtterance { get; set; } = string.Empty;

    [JsonPropertyName("simulatedStage1SemanticTags")]
    public List<string> SimulatedStage1SemanticTags { get; set; } = new();

    [JsonPropertyName("expectedClauseIds")]
    public List<string> ExpectedClauseIds { get; set; } = new();

    [JsonPropertyName("expectedForbiddenTags")]
    public List<string> ExpectedForbiddenTags { get; set; } = new();

    [JsonPropertyName("expectedExclusionModeForTopExclusion")]
    public string? ExpectedExclusionModeForTopExclusion { get; set; }

    [JsonPropertyName("expectedExclusionScopeForTopExclusion")]
    public string? ExpectedExclusionScopeForTopExclusion { get; set; }

    [JsonPropertyName("expectedIssuePatternIds")]
    public List<string> ExpectedIssuePatternIds { get; set; } = new();
}

public sealed class ValidationAndRecallReport
{
    [JsonPropertyName("validatedAt")]
    public string ValidatedAt { get; set; } = string.Empty;

    [JsonPropertyName("contractGroupId")]
    public string ContractGroupId { get; set; } = string.Empty;

    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("isIntegrityValid")]
    public bool IsIntegrityValid { get; set; }

    [JsonPropertyName("activeMenuGuardrailVerified")]
    public bool ActiveMenuGuardrailVerified { get; set; }

    [JsonPropertyName("prunedMasterTagIds")]
    public List<string> PrunedMasterTagIds { get; set; } = new();

    [JsonPropertyName("integrityErrors")]
    public List<string> IntegrityErrors { get; set; } = new();

    [JsonPropertyName("integrityChecksSummary")]
    public Dictionary<string, string> IntegrityChecksSummary { get; set; } = new();

    [JsonPropertyName("totalGoldenCases")]
    public int TotalGoldenCases { get; set; }

    [JsonPropertyName("passedGoldenCases")]
    public int PassedGoldenCases { get; set; }

    [JsonPropertyName("recallRatePercent")]
    public double RecallRatePercent { get; set; }

    [JsonPropertyName("caseResults")]
    public List<GoldenQuerySimulationResult> CaseResults { get; set; } = new();
}

public sealed class GoldenQuerySimulationResult
{
    [JsonPropertyName("caseId")]
    public string CaseId { get; set; } = string.Empty;

    [JsonPropertyName("userUtterance")]
    public string UserUtterance { get; set; } = string.Empty;

    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("lexicalMatchedTags")]
    public List<string> LexicalMatchedTags { get; set; } = new();

    [JsonPropertyName("droppedArbitraryStage1Tags")]
    public List<string> DroppedArbitraryStage1Tags { get; set; } = new();

    [JsonPropertyName("impliedAddedTags")]
    public List<string> ImpliedAddedTags { get; set; } = new();

    [JsonPropertyName("combinedTags")]
    public List<string> CombinedTags { get; set; } = new();

    [JsonPropertyName("activatedClauseIds")]
    public List<string> ActivatedClauseIds { get; set; } = new();

    [JsonPropertyName("assembledSheetFieldIds")]
    public List<string> AssembledSheetFieldIds { get; set; } = new();

    [JsonPropertyName("missingExpectedClauseIds")]
    public List<string> MissingExpectedClauseIds { get; set; } = new();

    [JsonPropertyName("detectedIssuePatternIds")]
    public List<string> DetectedIssuePatternIds { get; set; } = new();

    [JsonPropertyName("triggeredStatuteRefs")]
    public List<string> TriggeredStatuteRefs { get; set; } = new();

    [JsonPropertyName("unresolvedCandidateTagsForQuestionize")]
    public List<string> UnresolvedCandidateTagsForQuestionize { get; set; } = new();

    [JsonPropertyName("shortCircuitBlockedByProviso")]
    public bool ShortCircuitBlockedByProviso { get; set; }

    [JsonPropertyName("topExclusionMode")]
    public string? TopExclusionMode { get; set; }

    [JsonPropertyName("topExclusionScope")]
    public string? TopExclusionScope { get; set; }

    [JsonPropertyName("failureReason")]
    public string? FailureReason { get; set; }
}
