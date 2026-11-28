using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Diagnostics;

/// <summary>
/// 진단 이벤트를 최초 작성 시각(yyyyMMdd-HH-mm-ss) 기반으로
/// 텍스트 로그(logs/*.log), 구조화 스트림(logs/jsonl/*.jsonl),
/// 그리고 시트 미러 누적 로그(logs/sheet/*.log)에 동시에 실시간 기록·플러시하며,
/// 각 폴더의 파일 수가 MaxRetainedLogFiles를 초과하면 가장 오래된 파일부터 자동 제거합니다.
/// </summary>
public sealed class JsonlDiagnosticSink : IDiagnosticSink, IDisposable
{
    public const string SheetMirrorEventType = "SheetMirrorUpdated";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _writeLock = new();
    private readonly bool _enabled;
    private readonly StreamWriter? _jsonlWriter;
    private readonly StreamWriter? _readableLogWriter;
    private readonly StreamWriter? _sheetLogWriter;
    private bool _disposed;

    public string? JsonlFilePath { get; }
    public string? ReadableLogFilePath { get; }
    public string? SheetLogFilePath { get; }
    public bool LogFullLlmPayloads { get; }

    public JsonlDiagnosticSink(
        DiagnosticsSettings settings,
        WorkspacePathResolver pathResolver,
        DateTimeOffset? createdAt = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(pathResolver);

        _enabled = settings.Enabled;
        LogFullLlmPayloads = settings.LogFullLlmPayloads;

        if (!_enabled)
        {
            return;
        }

        var logDir = pathResolver.ResolvePath(
            string.IsNullOrWhiteSpace(settings.LogDirectory) ? "logs" : settings.LogDirectory);
        var jsonlDir = string.IsNullOrWhiteSpace(settings.JsonlSubDirectory)
            ? logDir
            : Path.GetFullPath(Path.Combine(logDir, settings.JsonlSubDirectory.Trim()));
        var sheetDir = string.IsNullOrWhiteSpace(settings.SheetLogSubDirectory)
            ? Path.GetFullPath(Path.Combine(logDir, "sheet"))
            : Path.GetFullPath(Path.Combine(logDir, settings.SheetLogSubDirectory.Trim()));

        Directory.CreateDirectory(logDir);
        Directory.CreateDirectory(jsonlDir);
        Directory.CreateDirectory(sheetDir);

        var timestamp = (createdAt ?? DateTimeOffset.Now).ToLocalTime();
        var (jsonlPath, readablePath, sheetPath) = AllocateLogFilePaths(logDir, jsonlDir, sheetDir, timestamp);

        JsonlFilePath = jsonlPath;
        ReadableLogFilePath = readablePath;
        SheetLogFilePath = sheetPath;

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        var jsonlStream = new FileStream(jsonlPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _jsonlWriter = new StreamWriter(jsonlStream, utf8NoBom) { AutoFlush = true };

        var logStream = new FileStream(readablePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _readableLogWriter = new StreamWriter(logStream, utf8NoBom) { AutoFlush = true };

        var sheetStream = new FileStream(sheetPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _sheetLogWriter = new StreamWriter(sheetStream, utf8NoBom) { AutoFlush = true };

        _readableLogWriter.WriteLine("================================================================");
        _readableLogWriter.WriteLine($"  InterFacer Live Diagnostic Log ({timestamp:yyyy-MM-dd HH:mm:ss})");
        _readableLogWriter.WriteLine($"  Text Log     : {readablePath}");
        _readableLogWriter.WriteLine($"  JSONL Stream : {jsonlPath}");
        _readableLogWriter.WriteLine($"  Sheet Log    : {sheetPath}");
        _readableLogWriter.WriteLine("================================================================");
        _readableLogWriter.Flush();

        _sheetLogWriter.WriteLine("================================================================");
        _sheetLogWriter.WriteLine($"  InterFacer Live Sheet Log ({timestamp:yyyy-MM-dd HH:mm:ss})");
        _sheetLogWriter.WriteLine($"  Sheet Log    : {sheetPath}");
        _sheetLogWriter.WriteLine($"  Main Log     : {readablePath}");
        _sheetLogWriter.WriteLine("================================================================");
        _sheetLogWriter.WriteLine();
        _sheetLogWriter.Flush();

        if (settings.MaxRetainedLogFiles > 0)
        {
            PruneExcessFiles(logDir, "*.log", settings.MaxRetainedLogFiles, readablePath);
            PruneExcessFiles(jsonlDir, "*.jsonl", settings.MaxRetainedLogFiles, jsonlPath);
            PruneExcessFiles(sheetDir, "*.log", settings.MaxRetainedLogFiles, sheetPath);
        }
    }

    public void Emit(DiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);

        if (!_enabled || _disposed)
        {
            return;
        }

        var eventToRecord = LogFullLlmPayloads || diagnosticEvent.RawPayloadJson is null
            ? diagnosticEvent
            : diagnosticEvent with { RawPayloadJson = null };

        var isSheetMirrorEvent = string.Equals(
            eventToRecord.EventType,
            SheetMirrorEventType,
            StringComparison.OrdinalIgnoreCase);

        var jsonLine = JsonSerializer.Serialize(eventToRecord, JsonOptions);
        var formattedLines = isSheetMirrorEvent
            ? Array.Empty<string>()
            : DiagnosticEventFormatter.FormatLines(eventToRecord);

        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            _jsonlWriter?.WriteLine(jsonLine);
            _jsonlWriter?.Flush();

            if (isSheetMirrorEvent && _sheetLogWriter is not null)
            {
                var timeText = eventToRecord.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
                var turnTag = eventToRecord.TurnNumber.HasValue ? $"[Turn {eventToRecord.TurnNumber.Value}] " : string.Empty;
                _sheetLogWriter.WriteLine($"[{timeText}] {turnTag}{eventToRecord.Summary}");
                if (!string.IsNullOrWhiteSpace(eventToRecord.DetailText))
                {
                    _sheetLogWriter.WriteLine(eventToRecord.DetailText.TrimEnd());
                }

                _sheetLogWriter.WriteLine();
                _sheetLogWriter.Flush();
            }
            else if (_readableLogWriter is not null)
            {
                foreach (var line in formattedLines)
                {
                    _readableLogWriter.WriteLine(line);
                }

                _readableLogWriter.Flush();

                if (string.Equals(eventToRecord.EventType, "SessionEnded", StringComparison.OrdinalIgnoreCase) &&
                    _sheetLogWriter is not null)
                {
                    var timeText = eventToRecord.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
                    _sheetLogWriter.WriteLine("================================================================");
                    _sheetLogWriter.WriteLine($"[{timeText}] {eventToRecord.Summary}");
                    _sheetLogWriter.WriteLine("================================================================");
                    _sheetLogWriter.Flush();
                }
            }
        }
    }

    public static (string JsonlPath, string ReadableLogPath, string SheetLogPath) AllocateLogFilePaths(
        string logDirectory,
        string jsonlDirectory,
        string sheetLogDirectory,
        DateTimeOffset createdAt)
    {
        var baseStamp = createdAt.ToLocalTime().ToString("yyyyMMdd-HH-mm-ss");
        var candidateStem = baseStamp;
        var suffix = 2;

        while (File.Exists(Path.Combine(jsonlDirectory, $"{candidateStem}.jsonl")) ||
               File.Exists(Path.Combine(logDirectory, $"{candidateStem}.log")) ||
               File.Exists(Path.Combine(sheetLogDirectory, $"{candidateStem}.log")))
        {
            candidateStem = $"{baseStamp}-{suffix}";
            suffix++;
        }

        return (
            Path.GetFullPath(Path.Combine(jsonlDirectory, $"{candidateStem}.jsonl")),
            Path.GetFullPath(Path.Combine(logDirectory, $"{candidateStem}.log")),
            Path.GetFullPath(Path.Combine(sheetLogDirectory, $"{candidateStem}.log")));
    }

    public static void PruneExcessFiles(
        string directory,
        string searchPattern,
        int maxRetainedCount,
        string? protectedFilePath = null)
    {
        if (maxRetainedCount <= 0 || !Directory.Exists(directory))
        {
            return;
        }

        var fullProtectedPath = string.IsNullOrWhiteSpace(protectedFilePath)
            ? null
            : Path.GetFullPath(protectedFilePath);

        var files = new DirectoryInfo(directory)
            .GetFiles(searchPattern, SearchOption.TopDirectoryOnly)
            .OrderBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.CreationTimeUtc)
            .ToList();

        var excessCount = files.Count - maxRetainedCount;
        if (excessCount <= 0)
        {
            return;
        }

        var deleted = 0;
        foreach (var file in files)
        {
            if (deleted >= excessCount)
            {
                break;
            }

            if (fullProtectedPath is not null &&
                string.Equals(file.FullName, fullProtectedPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                file.Delete();
                deleted++;
            }
            catch (IOException)
            {
                // 다른 뷰어가 사용 중인 파일은 건너뜀
            }
            catch (UnauthorizedAccessException)
            {
                // 권한 제약 시 건너뜀
            }
        }
    }

    public void Dispose()
    {
        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _jsonlWriter?.Dispose();
            _readableLogWriter?.Dispose();
            _sheetLogWriter?.Dispose();
        }
    }
}
