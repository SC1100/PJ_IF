using System.Text.Json;
using InterFacer.Core.Models;
using InterFacer.Core.Utilities;

namespace InterFacer.Core.Options;

public sealed class InterFacerSettings
{
    public LlmSettings Llm { get; set; } = new();
    public EngineSettings Engine { get; set; } = new();
    public StorageSettings Storage { get; set; } = new();
    public DiagnosticsSettings Diagnostics { get; set; } = new();

    public LlmConnectionValidationResult ValidateLlmConnectionConfig(Func<string, string?>? envVarGetter = null)
    {
        var missingOrInvalid = new List<string>();
        var warnings = new List<string>();
        var profile = Llm?.Default;

        if (profile is null)
        {
            missingOrInvalid.Add("Llm.Default (섹션 누락)");
            return new LlmConnectionValidationResult(false, missingOrInvalid, warnings);
        }

        if (string.IsNullOrWhiteSpace(profile.BaseUrl))
        {
            missingOrInvalid.Add("Llm.Default.BaseUrl (예: http://localhost:11434/v1)");
        }
        else if (!Uri.TryCreate(profile.BaseUrl.Trim(), UriKind.Absolute, out var uri) ||
                 (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            missingOrInvalid.Add($"Llm.Default.BaseUrl (유효한 http/https URL 형식이 아님: '{profile.BaseUrl}')");
        }

        if (string.IsNullOrWhiteSpace(profile.ModelName))
        {
            missingOrInvalid.Add("Llm.Default.ModelName (사용할 LLM 모델 호출명)");
        }

        if (profile.TimeoutSeconds <= 0)
        {
            missingOrInvalid.Add("Llm.Default.TimeoutSeconds (1 이상의 초 단위 값 필요)");
        }

        if (!string.IsNullOrWhiteSpace(profile.ApiKey) &&
            profile.ApiKey.Trim().StartsWith("ENV:", StringComparison.OrdinalIgnoreCase))
        {
            var envName = profile.ApiKey.Trim()[4..].Trim();
            if (string.IsNullOrWhiteSpace(envName))
            {
                missingOrInvalid.Add("Llm.Default.ApiKey ('ENV:' 뒤에 환경변수 이름이 비어 있음)");
            }
            else
            {
                var getter = envVarGetter ?? Environment.GetEnvironmentVariable;
                var envValue = getter(envName);
                if (string.IsNullOrWhiteSpace(envValue))
                {
                    missingOrInvalid.Add($"Llm.Default.ApiKey (지정된 환경변수 '{envName}' 값이 설정되지 않음)");
                }
            }
        }

        return new LlmConnectionValidationResult(missingOrInvalid.Count == 0, missingOrInvalid, warnings);
    }
}

public sealed record LlmConnectionValidationResult(
    bool IsValid,
    IReadOnlyList<string> Issues,
    IReadOnlyList<string> Warnings);

public sealed class LlmSettings
{
    public LlmEndpointProfile Default { get; set; } = new();
    public LlmStageOverrideProfile? Stage0Override { get; set; }
    public LlmStageOverrideProfile? Stage1Override { get; set; }
    public LlmStageOverrideProfile? Stage2Override { get; set; }

    public ResolvedLlmProfile ResolveEffectiveProfile(LlmStageRole role)
    {
        var stageOverride = role switch
        {
            LlmStageRole.Stage0Context => Stage0Override,
            LlmStageRole.Stage1Analyzer => Stage1Override,
            LlmStageRole.Stage1FactCollection => Stage1Override,
            LlmStageRole.Stage2Reasoner => Stage2Override,
            _ => null
        };

        var effectiveModel = !string.IsNullOrWhiteSpace(stageOverride?.ModelName)
            ? stageOverride.ModelName.Trim()
            : Default.ModelName.Trim();

        var effectivePromptPath = !string.IsNullOrWhiteSpace(stageOverride?.SystemPromptPath)
            ? stageOverride.SystemPromptPath.Trim()
            : Default.SystemPromptPath.Trim();

        var mergedParameters = JsonDeepMerger.MergeParameters(
            Default.AdditionalParameters,
            stageOverride?.AdditionalParameters);

        return new ResolvedLlmProfile(
            ProviderType: Default.ProviderType,
            BaseUrl: Default.BaseUrl.Trim(),
            ModelName: effectiveModel,
            ApiKey: Default.ApiKey,
            TimeoutSeconds: Default.TimeoutSeconds,
            SystemPromptPath: effectivePromptPath,
            AdditionalParameters: mergedParameters);
    }
}

public sealed class LlmEndpointProfile
{
    public string ProviderType { get; set; } = "OpenAiCompatible";
    public string BaseUrl { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 60;
    public string SystemPromptPath { get; set; } = string.Empty;
    public Dictionary<string, JsonElement> AdditionalParameters { get; set; } = new(StringComparer.Ordinal);
}

public sealed class LlmStageOverrideProfile
{
    public string? ModelName { get; set; }
    public string? SystemPromptPath { get; set; }
    public Dictionary<string, JsonElement>? AdditionalParameters { get; set; }
}

public sealed record ResolvedLlmProfile(
    string ProviderType,
    string BaseUrl,
    string ModelName,
    string ApiKey,
    int TimeoutSeconds,
    string SystemPromptPath,
    IReadOnlyDictionary<string, JsonElement> AdditionalParameters);

public sealed class EngineSettings
{
    public string Stage2PromptsDirectory { get; set; } = "data/prompts/stage2";
    public bool EnableFactFirstPhase { get; set; } = false;
    public string FactCollectionPromptPath { get; set; } = "data/prompts/stage1_fact_collection.md";
    public int MaxActiveClauses { get; set; } = 24;
    public int MaxActiveClausesCharBudget { get; set; } = 0;
    public bool EnableBucketedSlotSelection { get; set; } = true;
    public SlotBucketBudgetsSettings SlotBucketBudgets { get; set; } = new();
    public bool EnableExplorationOutlineMode { get; set; } = true;
    public int ExplorationOutlinePreviewChars { get; set; } = 100;
    public int MaxActivatedClausesHardCap { get; set; } = 48;
    public int MaxJsonRetryCount { get; set; } = 2;
    public int RecentHistoryWindowTurns { get; set; } = 6;
    public bool EnableLazyVersionResolution { get; set; } = true;
    public bool EnableLazyRiderResolution { get; set; } = true;
    public bool EnableShortCircuitExclusion { get; set; } = true;
    public string DefaultBaseVersionStrategy { get; set; } = "Latest";
    public string DisclaimerPath { get; set; } = "data/prompts/disclaimer.txt";
    public string OutOfCatalogRangePath { get; set; } = "data/prompts/out_of_catalog_range.txt";
    public int MaxVersionQuestionTurns { get; set; } = 1;
}

public sealed class SlotBucketBudgetsSettings
{
    public int CoverageAndLimitMinChars { get; set; } = 6500;
    public int ExclusionMinChars { get; set; } = 5500;
    public int ProcedureAndSpecialMinChars { get; set; } = 2000;
}

public sealed class StorageSettings
{
    public string Provider { get; set; } = "Json";
    public string TemplatesRootPath { get; set; } = "data/templates";
    public string PoliciesRootPath { get; set; } = "data/policies";
    public string SessionsRootPath { get; set; } = "data/sessions";
    public string SqliteConnectionString { get; set; } = "Data Source=data/interfacer.db";
}

public sealed class DiagnosticsSettings
{
    public bool Enabled { get; set; } = true;
    public bool LaunchInspectorWindow { get; set; } = true;
    public bool LaunchSheetWindow { get; set; } = true;
    public string LogDirectory { get; set; } = "logs";
    public string JsonlSubDirectory { get; set; } = "jsonl";
    public string SheetLogSubDirectory { get; set; } = "sheet";
    public int MaxRetainedLogFiles { get; set; } = 20;
    public bool LogFullLlmPayloads { get; set; } = true;
    public int TurnSummaryMaxChars { get; set; } = 0;
}
