using System.Text.Json;
using System.Text.Json.Nodes;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Config;

public sealed record AppSettingsLoadResult(
    InterFacerSettings Settings,
    string PrimaryConfigPath,
    string? LocalOverridePath);

/// <summary>
/// 외부 NuGet 의존성 없이 System.Text.Json으로 appsettings.json과
/// 동일 경로의 선택적 appsettings.Local.json을 키 단위 딥 머지하여 로드합니다.
/// </summary>
public static class JsonAppSettingsLoader
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static AppSettingsLoadResult Load(
        string? explicitConfigPath = null,
        WorkspacePathResolver? pathResolver = null)
    {
        var primaryPath = ResolvePrimaryConfigPath(explicitConfigPath, pathResolver);
        var baseJson = File.ReadAllText(primaryPath);

        var configDirectory = Path.GetDirectoryName(primaryPath) ?? Directory.GetCurrentDirectory();
        var candidateLocalPath = Path.Combine(configDirectory, "appsettings.Local.json");
        string? loadedLocalPath = null;
        string? localJson = null;

        if (File.Exists(candidateLocalPath))
        {
            loadedLocalPath = Path.GetFullPath(candidateLocalPath);
            localJson = File.ReadAllText(loadedLocalPath);
        }

        var settings = LoadFromJsonStrings(baseJson, localJson);
        return new AppSettingsLoadResult(settings, Path.GetFullPath(primaryPath), loadedLocalPath);
    }

    public static InterFacerSettings LoadFromJsonStrings(string baseJson, string? localOverrideJson = null)
    {
        var baseNode = JsonNode.Parse(baseJson, documentOptions: DocumentOptions) as JsonObject
            ?? throw new InvalidDataException("appsettings.json의 루트는 JSON 객체여야 합니다.");

        if (!string.IsNullOrWhiteSpace(localOverrideJson))
        {
            var localNode = JsonNode.Parse(localOverrideJson, documentOptions: DocumentOptions) as JsonObject
                ?? throw new InvalidDataException("appsettings.Local.json의 루트는 JSON 객체여야 합니다.");

            JsonDeepMerger.MergeInto(baseNode, localNode);
        }

        return baseNode.Deserialize<InterFacerSettings>(SerializerOptions)
            ?? new InterFacerSettings();
    }

    private static string ResolvePrimaryConfigPath(
        string? explicitConfigPath,
        WorkspacePathResolver? pathResolver)
    {
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            var fullExplicit = Path.GetFullPath(explicitConfigPath);
            if (!File.Exists(fullExplicit))
            {
                throw new FileNotFoundException($"지정된 설정 파일을 찾을 수 없습니다: {fullExplicit}", fullExplicit);
            }

            return fullExplicit;
        }

        var resolver = pathResolver ?? new WorkspacePathResolver();
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"),
            resolver.ResolvePath(Path.Combine("runtime", "src", "InterFacer.Cli", "appsettings.json"))
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new FileNotFoundException(
            $"appsettings.json을 찾을 수 없습니다. 탐색 경로: {string.Join(", ", candidates)}");
    }
}
