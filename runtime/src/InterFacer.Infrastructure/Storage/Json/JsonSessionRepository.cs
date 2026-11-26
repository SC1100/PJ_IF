using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Storage.Json;

/// <summary>
/// 상담 시트(ConsultationSheet)를 data/sessions/&lt;sessionId&gt;.json으로 저장·복원하는 1차 JSON 저장소.
/// </summary>
public sealed class JsonSessionRepository : ISessionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _sessionsDirectory;

    public JsonSessionRepository(StorageSettings storageSettings, WorkspacePathResolver pathResolver)
    {
        ArgumentNullException.ThrowIfNull(storageSettings);
        ArgumentNullException.ThrowIfNull(pathResolver);

        var root = string.IsNullOrWhiteSpace(storageSettings.SessionsRootPath)
            ? "data/sessions"
            : storageSettings.SessionsRootPath;
        _sessionsDirectory = pathResolver.ResolvePath(root);
    }

    public async Task SaveAsync(ConsultationSheet sheet, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (string.IsNullOrWhiteSpace(sheet.SessionId))
        {
            throw new ArgumentException("SessionId가 비어 있습니다.", nameof(sheet));
        }

        Directory.CreateDirectory(_sessionsDirectory);
        sheet.UpdatedAt = DateTimeOffset.Now;

        var targetPath = ResolveSessionFilePath(sheet.SessionId);
        var tempPath = targetPath + ".tmp";
        var json = JsonSerializer.Serialize(sheet, JsonOptions);

        await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    public async Task<ConsultationSheet?> LoadAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        var path = ResolveSessionFilePath(sessionId);
        if (!File.Exists(path))
        {
            return null;
        }

        var json = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
        return JsonSerializer.Deserialize<ConsultationSheet>(json, JsonOptions);
    }

    public async Task<IReadOnlyList<SessionSummary>> ListRecentAsync(int maxCount = 20, CancellationToken ct = default)
    {
        if (!Directory.Exists(_sessionsDirectory))
        {
            return Array.Empty<SessionSummary>();
        }

        var files = Directory.GetFiles(_sessionsDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(Math.Max(1, maxCount));

        var summaries = new List<SessionSummary>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var json = await File.ReadAllTextAsync(file, Encoding.UTF8, ct);
                var sheet = JsonSerializer.Deserialize<ConsultationSheet>(json, JsonOptions);
                if (sheet is null)
                {
                    continue;
                }

                summaries.Add(new SessionSummary(
                    sheet.SessionId,
                    sheet.State,
                    sheet.UserGoal,
                    sheet.ContractContext.ContractGroupId,
                    sheet.UpdatedAt,
                    sheet.Messages.Count));
            }
            catch (JsonException)
            {
                // 손상된 세션 파일은 목록 조회를 중단시키지 않고 건너뜀
            }
        }

        return summaries
            .OrderByDescending(s => s.UpdatedAt)
            .Take(Math.Max(1, maxCount))
            .ToList();
    }

    public Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Task.FromResult(false);
        }

        var path = ResolveSessionFilePath(sessionId);
        if (!File.Exists(path))
        {
            return Task.FromResult(false);
        }

        File.Delete(path);
        return Task.FromResult(true);
    }

    private string ResolveSessionFilePath(string sessionId)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(sessionId.Trim().Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray());
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized is "." or "..")
        {
            throw new ArgumentException($"유효하지 않은 SessionId입니다: '{sessionId}'", nameof(sessionId));
        }

        return Path.Combine(_sessionsDirectory, $"{sanitized}.json");
    }
}
