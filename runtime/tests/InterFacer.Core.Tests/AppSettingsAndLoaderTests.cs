using System.Text.Json;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Config;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class AppSettingsAndLoaderTests
{
    [Fact]
    public void ValidateLlmConnectionConfig_RejectsEmptyDefaults()
    {
        const string emptyConfigJson = """
            {
              "Llm": {
                "Default": {
                  "ProviderType": "OpenAiCompatible",
                  "BaseUrl": "",
                  "ModelName": "",
                  "ApiKey": "",
                  "TimeoutSeconds": 60
                }
              }
            }
            """;

        var settings = JsonAppSettingsLoader.LoadFromJsonStrings(emptyConfigJson);

        Assert.Equal(string.Empty, settings.Llm.Default.BaseUrl);
        Assert.Equal(string.Empty, settings.Llm.Default.ModelName);
        Assert.Equal(string.Empty, settings.Llm.Default.ApiKey);

        var validation = settings.ValidateLlmConnectionConfig();
        Assert.False(validation.IsValid);
        Assert.Contains(validation.Issues, issue => issue.Contains("Llm.Default.BaseUrl", StringComparison.Ordinal));
        Assert.Contains(validation.Issues, issue => issue.Contains("Llm.Default.ModelName", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateLlmConnectionConfig_ReportsMissingEnvironmentVariable_WhenApiKeyUsesEnvPrefix()
    {
        var settings = new InterFacerSettings
        {
            Llm = new LlmSettings
            {
                Default = new LlmEndpointProfile
                {
                    BaseUrl = "http://localhost:11434/v1",
                    ModelName = "test-model",
                    ApiKey = "ENV:MISSING_TEST_KEY",
                    TimeoutSeconds = 30
                }
            }
        };

        var validation = settings.ValidateLlmConnectionConfig(_ => null);

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Issues, i => i.Contains("MISSING_TEST_KEY", StringComparison.Ordinal));
    }

    [Fact]
    public void LoadFromJsonStrings_DeepMergesLocalOverride_PreservingUnspecifiedKeys()
    {
        const string baseJson = """
            {
              "Llm": {
                "Default": {
                  "ProviderType": "OpenAiCompatible",
                  "BaseUrl": "",
                  "ModelName": "",
                  "ApiKey": "",
                  "TimeoutSeconds": 60,
                  "SystemPromptPath": "data/prompts/chat_default.md",
                  "AdditionalParameters": {
                    "temperature": 0.2,
                    "top_p": 0.9,
                    "options": {
                      "num_ctx": 8192,
                      "repeat_penalty": 1.1
                    }
                  }
                },
                "Stage0Override": {
                  "SystemPromptPath": "data/prompts/stage0_context_gathering.md",
                  "AdditionalParameters": {
                    "temperature": 0.25
                  }
                },
                "Stage1Override": {
                  "SystemPromptPath": "data/prompts/stage1_analyzer.md",
                  "AdditionalParameters": {
                    "temperature": 0.0,
                    "options": {
                      "num_ctx": 4096
                    }
                  }
                }
              },
              "Engine": {
                "MaxActiveClauses": 8,
                "MaxJsonRetryCount": 2
              }
            }
            """;

        const string localOverrideJson = """
            {
              "Llm": {
                "Default": {
                  "BaseUrl": "http://localhost:11434/v1",
                  "ModelName": "local-test-model",
                  "AdditionalParameters": {
                    "keep_alive": "15m",
                    "options": {
                      "num_ctx": 16384
                    }
                  }
                }
              }
            }
            """;

        var merged = JsonAppSettingsLoader.LoadFromJsonStrings(baseJson, localOverrideJson);

        Assert.Equal("http://localhost:11434/v1", merged.Llm.Default.BaseUrl);
        Assert.Equal("local-test-model", merged.Llm.Default.ModelName);
        Assert.Equal(60, merged.Llm.Default.TimeoutSeconds);
        Assert.Equal("data/prompts/chat_default.md", merged.Llm.Default.SystemPromptPath);
        Assert.Equal(8, merged.Engine.MaxActiveClauses);
        Assert.True(merged.ValidateLlmConnectionConfig().IsValid);

        // Default + Local 딥 머지 확인
        var defaultProfile = merged.Llm.ResolveEffectiveProfile(LlmStageRole.DefaultChat);
        Assert.Equal(0.2, defaultProfile.AdditionalParameters["temperature"].GetDouble(), 4);
        Assert.Equal(0.9, defaultProfile.AdditionalParameters["top_p"].GetDouble(), 4);
        Assert.Equal("15m", defaultProfile.AdditionalParameters["keep_alive"].GetString());
        Assert.Equal(16384, defaultProfile.AdditionalParameters["options"].GetProperty("num_ctx").GetInt32());
        Assert.Equal(1.1, defaultProfile.AdditionalParameters["options"].GetProperty("repeat_penalty").GetDouble(), 4);

        // Stage0Override 슬롯 확인
        var stage0Profile = merged.Llm.ResolveEffectiveProfile(LlmStageRole.Stage0Context);
        Assert.Equal("local-test-model", stage0Profile.ModelName);
        Assert.Equal("data/prompts/stage0_context_gathering.md", stage0Profile.SystemPromptPath);
        Assert.Equal(0.25, stage0Profile.AdditionalParameters["temperature"].GetDouble(), 4);

        // Stage1Override 중첩 딥 머지 확인
        var stage1Profile = merged.Llm.ResolveEffectiveProfile(LlmStageRole.Stage1Analyzer);
        Assert.Equal(0.0, stage1Profile.AdditionalParameters["temperature"].GetDouble(), 4);
        Assert.Equal(4096, stage1Profile.AdditionalParameters["options"].GetProperty("num_ctx").GetInt32());
        Assert.Equal(1.1, stage1Profile.AdditionalParameters["options"].GetProperty("repeat_penalty").GetDouble(), 4);
    }

    [Fact]
    public void Load_ReadsSiblingLocalOverrideFile_AndReportsBothPaths()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_cfg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var primaryFile = Path.Combine(tempDir, "appsettings.json");
            var localFile = Path.Combine(tempDir, "appsettings.Local.json");

            File.WriteAllText(primaryFile, """
                {
                  "Llm": {
                    "Default": {
                      "BaseUrl": "",
                      "ModelName": "",
                      "ApiKey": ""
                    }
                  }
                }
                """);

            File.WriteAllText(localFile, """
                {
                  "Llm": {
                    "Default": {
                      "BaseUrl": "http://127.0.0.1:11434/v1",
                      "ModelName": "demo-model"
                    }
                  }
                }
                """);

            var result = JsonAppSettingsLoader.Load(primaryFile);

            Assert.Equal(Path.GetFullPath(primaryFile), result.PrimaryConfigPath);
            Assert.Equal(Path.GetFullPath(localFile), result.LocalOverridePath);
            Assert.Equal("http://127.0.0.1:11434/v1", result.Settings.Llm.Default.BaseUrl);
            Assert.Equal("demo-model", result.Settings.Llm.Default.ModelName);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void WorkspacePathResolver_FindsSolutionRoot_AndResolvesPromptFile()
    {
        var resolver = new WorkspacePathResolver();
        var promptPath = resolver.ResolvePath("data/prompts/chat_default.md");

        Assert.True(File.Exists(Path.Combine(resolver.WorkspaceRoot, "InterFacer.sln")));
        Assert.True(File.Exists(promptPath));
    }
}
