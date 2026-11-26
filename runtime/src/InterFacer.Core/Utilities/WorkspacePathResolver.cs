namespace InterFacer.Core.Utilities;

/// <summary>
/// 실행 위치(dotnet run, bin/Debug/net8.0 등)와 무관하게 InterFacer 워크스페이스 루트를 탐색하고
/// 상대 경로(data/..., logs/...)를 절대 경로로 해석합니다.
/// </summary>
public sealed class WorkspacePathResolver
{
    public string WorkspaceRoot { get; }

    public WorkspacePathResolver(string? workspaceRoot = null)
    {
        WorkspaceRoot = string.IsNullOrWhiteSpace(workspaceRoot)
            ? DiscoverWorkspaceRoot()
            : Path.GetFullPath(workspaceRoot);
    }

    public string ResolvePath(string relativeOrAbsolutePath)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolutePath))
        {
            throw new ArgumentException("경로 값이 비어 있습니다.", nameof(relativeOrAbsolutePath));
        }

        return Path.IsPathRooted(relativeOrAbsolutePath)
            ? Path.GetFullPath(relativeOrAbsolutePath)
            : Path.GetFullPath(Path.Combine(WorkspaceRoot, relativeOrAbsolutePath));
    }

    public static string DiscoverWorkspaceRoot(string? startDirectory = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(startDirectory))
        {
            candidates.Add(startDirectory);
        }
        else
        {
            candidates.Add(AppContext.BaseDirectory);
            candidates.Add(Directory.GetCurrentDirectory());
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = WalkUpForMarker(candidate);
            if (found is not null)
            {
                return found;
            }
        }

        return Path.GetFullPath(startDirectory ?? Directory.GetCurrentDirectory());
    }

    private static string? WalkUpForMarker(string startPath)
    {
        var current = new DirectoryInfo(Path.GetFullPath(startPath));
        while (current is not null)
        {
            var slnPath = Path.Combine(current.FullName, "InterFacer.sln");
            if (File.Exists(slnPath))
            {
                return current.FullName;
            }

            var dataDir = Path.Combine(current.FullName, "data");
            if (Directory.Exists(dataDir) &&
                (Directory.Exists(Path.Combine(dataDir, "prompts")) ||
                 Directory.Exists(Path.Combine(dataDir, "templates")) ||
                 Directory.Exists(Path.Combine(dataDir, "policies"))))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }
}
