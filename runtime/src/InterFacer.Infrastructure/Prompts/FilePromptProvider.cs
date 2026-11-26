using System.Collections.Concurrent;
using System.Text;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Prompts;

/// <summary>
/// 외부 마크다운/텍스트 프롬프트 파일을 워크스페이스 기준 경로로 로드하며,
/// 파일 수정 시각(LastWriteTimeUtc) 기반으로 자동 캐싱 및 리로드를 지원합니다.
/// </summary>
public sealed class FilePromptProvider : IPromptProvider
{
    private readonly WorkspacePathResolver _pathResolver;
    private readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, string Content)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public FilePromptProvider(WorkspacePathResolver pathResolver)
    {
        _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
    }

    public string LoadPrompt(string relativeOrAbsolutePath)
    {
        var fullPath = _pathResolver.ResolvePath(relativeOrAbsolutePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                $"외부 프롬프트 파일을 찾을 수 없습니다. 요청 경로: '{relativeOrAbsolutePath}', 해석 경로: '{fullPath}'",
                fullPath);
        }

        var lastWriteUtc = File.GetLastWriteTimeUtc(fullPath);
        if (_cache.TryGetValue(fullPath, out var cached) && cached.LastWriteUtc == lastWriteUtc)
        {
            return cached.Content;
        }

        var content = File.ReadAllText(fullPath, Encoding.UTF8);
        _cache[fullPath] = (lastWriteUtc, content);
        return content;
    }
}
