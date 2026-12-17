using System.Text.Json.Serialization;

namespace InterFacer.Normalizer.Options;

/// <summary>
/// appsettings.json의 루트 설정 바인딩 모델 (하드코딩 배제 원칙 준수)
/// </summary>
public sealed class AppSettingsRoot
{
    [JsonPropertyName("Normalizer")]
    public NormalizerAppOptions Normalizer { get; set; } = new();
}

public sealed class NormalizerAppOptions
{
    [JsonPropertyName("DomainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("TemplatesRootPath")]
    public string TemplatesRootPath { get; set; } = string.Empty;

    [JsonPropertyName("PoliciesRootPath")]
    public string PoliciesRootPath { get; set; } = string.Empty;

    [JsonPropertyName("SourceFilePath")]
    public string SourceFilePath { get; set; } = string.Empty;

    [JsonPropertyName("GoldenQueriesFilePath")]
    public string GoldenQueriesFilePath { get; set; } = string.Empty;

    [JsonPropertyName("LexiconCandidatesOutputPath")]
    public string LexiconCandidatesOutputPath { get; set; } = string.Empty;

    [JsonPropertyName("StatuteCandidatesOutputPath")]
    public string StatuteCandidatesOutputPath { get; set; } = string.Empty;

    [JsonPropertyName("ValidationReportOutputPath")]
    public string ValidationReportOutputPath { get; set; } = string.Empty;
}

/// <summary>
/// data/templates/{domainId}/normalization_rules.json 외부 프로세스 규칙 설정 모델
/// </summary>
public sealed class NormalizationRulesConfig
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("articleInclusionPolicy")]
    public ArticleInclusionPolicyConfig ArticleInclusionPolicy { get; set; } = new();

    [JsonPropertyName("provisoDetection")]
    public ProvisoDetectionConfig ProvisoDetection { get; set; } = new();

    [JsonPropertyName("exclusionScopeDetection")]
    public ExclusionScopeDetectionConfig ExclusionScopeDetection { get; set; } = new();

    [JsonPropertyName("textMaskingForTagScan")]
    public TextMaskingConfig TextMaskingForTagScan { get; set; } = new();

    [JsonPropertyName("scopeStructuralInference")]
    public List<ScopeInferenceRule> ScopeStructuralInference { get; set; } = new();

    [JsonPropertyName("scopePrerequisiteInference")]
    public List<ScopePrerequisiteInferenceRule> ScopePrerequisiteInference { get; set; } = new();

    [JsonPropertyName("autoLinkingRules")]
    public List<AutoLinkingRule> AutoLinkingRules { get; set; } = new();

    [JsonPropertyName("statuteExtraction")]
    public StatuteExtractionConfig StatuteExtraction { get; set; } = new();

    [JsonPropertyName("scoring")]
    public ScoringConfig Scoring { get; set; } = new();

    [JsonPropertyName("singleCharKoreanParticles")]
    public List<string> SingleCharKoreanParticles { get; set; } = new();

    [JsonPropertyName("llmAnnotator")]
    public LlmAnnotatorConfig LlmAnnotator { get; set; } = new();

    [JsonPropertyName("slotFocusRules")]
    public SlotFocusRulesConfig? SlotFocusRules { get; set; }
}

public sealed class ProvisoDetectionConfig
{
    [JsonPropertyName("exceptionMarkers")]
    public List<string> ExceptionMarkers { get; set; } = new();
}

public sealed class ExclusionScopeDetectionConfig
{
    [JsonPropertyName("itemSpecificMarkers")]
    public List<string> ItemSpecificMarkers { get; set; } = new();
}

public sealed class TextMaskingConfig
{
    [JsonPropertyName("ignoredParentheticalPatterns")]
    public List<string> IgnoredParentheticalPatterns { get; set; } = new();
}

public sealed class ScopeInferenceRule
{
    [JsonPropertyName("matchInScopeOrParent")]
    public string? MatchInScopeOrParent { get; set; }

    [JsonPropertyName("matchInCoverageItem")]
    public string? MatchInCoverageItem { get; set; }

    [JsonPropertyName("onlyForRoles")]
    public List<string> OnlyForRoles { get; set; } = new();

    [JsonPropertyName("onlyWhenLayer3Empty")]
    public bool OnlyWhenLayer3Empty { get; set; }

    [JsonPropertyName("addTag")]
    public string AddTag { get; set; } = string.Empty;
}

public sealed class ScopePrerequisiteInferenceRule
{
    [JsonPropertyName("matchInScopeDisplayName")]
    public string MatchInScopeDisplayName { get; set; } = string.Empty;

    [JsonPropertyName("onlyNonMandatory")]
    public bool OnlyNonMandatory { get; set; } = true;

    [JsonPropertyName("prerequisite")]
    public Models.ScopePrerequisiteRule Prerequisite { get; set; } = new();
}

public sealed class AutoLinkingRule
{
    [JsonPropertyName("ruleId")]
    public string RuleId { get; set; } = string.Empty;

    [JsonPropertyName("whenClauseRoleIn")]
    public List<string> WhenClauseRoleIn { get; set; } = new();

    [JsonPropertyName("whenTextContainsAny")]
    public List<string> WhenTextContainsAny { get; set; } = new();

    [JsonPropertyName("targetClauseRole")]
    public string TargetClauseRole { get; set; } = string.Empty;

    [JsonPropertyName("targetTextMustContain")]
    public string? TargetTextMustContain { get; set; }

    [JsonPropertyName("sameScopeOnly")]
    public bool SameScopeOnly { get; set; }
}

public sealed class StatuteExtractionConfig
{
    [JsonPropertyName("validTitleIndicators")]
    public List<string> ValidTitleIndicators { get; set; } = new();

    [JsonPropertyName("ignoredBracketTitles")]
    public List<string> IgnoredBracketTitles { get; set; } = new();

    [JsonPropertyName("categoryRules")]
    public List<StatuteCategoryRule> CategoryRules { get; set; } = new();

    [JsonPropertyName("lawSlugMap")]
    public Dictionary<string, string> LawSlugMap { get; set; } = new();
}

public sealed class StatuteCategoryRule
{
    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;
}

public sealed class ScoringConfig
{
    [JsonPropertyName("layer1Weight")]
    public int Layer1Weight { get; set; } = 6;

    [JsonPropertyName("layer2Weight")]
    public int Layer2Weight { get; set; } = 4;

    [JsonPropertyName("layer3Weight")]
    public int Layer3Weight { get; set; } = 16;

    [JsonPropertyName("lexicalMatchBoost")]
    public int LexicalMatchBoost { get; set; } = 3;

    [JsonPropertyName("minActivationScore")]
    public int MinActivationScore { get; set; } = 6;

    [JsonPropertyName("capLayer1WhenLayer3Unmatched")]
    public bool CapLayer1WhenLayer3Unmatched { get; set; } = true;

    [JsonPropertyName("defaultMaxActiveClauses")]
    public int DefaultMaxActiveClauses { get; set; } = 24;

    [JsonPropertyName("defaultMaxActiveClausesCharBudget")]
    public int DefaultMaxActiveClausesCharBudget { get; set; } = 16000;

    [JsonPropertyName("unmatchedLayer3ExclusionPenalty")]
    public int UnmatchedLayer3ExclusionPenalty { get; set; } = 12;

    [JsonPropertyName("notApplicableFieldPenalty")]
    public int NotApplicableFieldPenalty { get; set; } = 6;

    [JsonPropertyName("directTermInClauseBoost")]
    public int DirectTermInClauseBoost { get; set; } = 6;

    [JsonPropertyName("sampleKeywordsPerMenuItem")]
    public int SampleKeywordsPerMenuItem { get; set; } = 8;
}

public sealed class ArticleInclusionPolicyConfig
{
    [JsonPropertyName("domainCompilationPurpose")]
    public string DomainCompilationPurpose { get; set; } = string.Empty;

    [JsonPropertyName("applyOnlyTo")]
    public string ApplyOnlyTo { get; set; } = "ArticleClausesOnly";

    [JsonPropertyName("nonArticlePolicyNote")]
    public string NonArticlePolicyNote { get; set; } = string.Empty;

    [JsonPropertyName("includeArticleCategories")]
    public List<string> IncludeArticleCategories { get; set; } = new();

    [JsonPropertyName("skipArticleCategories")]
    public List<string> SkipArticleCategories { get; set; } = new();
}

public sealed class LlmAnnotatorConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("baseUrl")]
    public string BaseUrl { get; set; } = string.Empty;

    [JsonPropertyName("modelName")]
    public string ModelName { get; set; } = string.Empty;

    [JsonPropertyName("promptPath")]
    public string PromptPath { get; set; } = string.Empty;

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 60;
}

public sealed class SlotFocusRulesConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("mutuallyExclusiveAxisGroups")]
    public List<List<string>> MutuallyExclusiveAxisGroups { get; set; } = new();

    [JsonPropertyName("specialistCoverageExclusionGates")]
    public List<SpecialistExclusionGateConfig> SpecialistCoverageExclusionGates { get; set; } = new();
}

public sealed class SpecialistExclusionGateConfig
{
    [JsonPropertyName("matchInCoverageItem")]
    public string MatchInCoverageItem { get; set; } = string.Empty;

    [JsonPropertyName("requireAnyTags")]
    public List<string> RequireAnyTags { get; set; } = new();
}
