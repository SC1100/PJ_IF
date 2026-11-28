using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InterFacer.Core.Models;
using InterFacer.Core.Utilities;

namespace InterFacer.Inspector;

internal static class Program
{
    private const string SheetMirrorEventType = "SheetMirrorUpdated";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static async Task<int> Main(string[] args)
    {
        var (mode, jsonlPath, readableLogPath, sheetLogPath, parentPid) = ParseArguments(args);
        var isSheetMode = string.Equals(mode, "sheet", StringComparison.OrdinalIgnoreCase);

        ConfigureConsole(isSheetMode);

        if (string.IsNullOrWhiteSpace(jsonlPath))
        {
            jsonlPath = DiscoverLatestJsonlFile();
        }

        if (string.IsNullOrWhiteSpace(jsonlPath))
        {
            Console.WriteLine(isSheetMode
                ? "[InterFacer Sheet Mirror] 감시할 진단 로그(.jsonl) 파일을 찾지 못했습니다."
                : "[InterFacer Inspector] 감시할 진단 로그(.jsonl) 파일을 찾지 못했습니다.");
            Console.WriteLine("InterFacer.Cli.exe를 먼저 실행하거나 --file <경로> 인자를 전달해 주세요.");
            PauseBeforeExitIfInteractive();
            return 0;
        }

        if (string.IsNullOrWhiteSpace(readableLogPath))
        {
            readableLogPath = InferReadableLogPath(jsonlPath);
        }

        if (string.IsNullOrWhiteSpace(sheetLogPath))
        {
            sheetLogPath = InferSheetLogPath(jsonlPath);
        }

        if (isSheetMode)
        {
            PrintSheetWaitingHeader(sheetLogPath, parentPid);
        }
        else
        {
            PrintHeader(jsonlPath, readableLogPath, parentPid);
        }

        // 파일이 아직 생성되지 않았다면 최대 5초 대기
        var waitDeadline = DateTime.UtcNow.AddSeconds(5);
        while (!File.Exists(jsonlPath) && DateTime.UtcNow < waitDeadline)
        {
            await Task.Delay(100);
        }

        if (!File.Exists(jsonlPath))
        {
            Console.WriteLine($"[오류] 지정된 로그 파일이 생성되지 않았습니다: {jsonlPath}");
            PauseBeforeExitIfInteractive();
            return 1;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        await TailJsonlFileAsync(jsonlPath, sheetLogPath, parentPid, isSheetMode, cts.Token);
        return 0;
    }

    private static async Task TailJsonlFileAsync(
        string jsonlPath,
        string sheetLogPath,
        int? parentPid,
        bool isSheetMode,
        CancellationToken ct)
    {
        long position = 0;
        var pendingBuffer = new StringBuilder();
        var sessionEndReported = false;

        using var stream = new FileStream(jsonlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);

        while (!ct.IsCancellationRequested)
        {
            if (stream.Length > position)
            {
                stream.Seek(position, SeekOrigin.Begin);
                reader.DiscardBufferedData();

                var chunk = await reader.ReadToEndAsync(ct);
                position = stream.Position;

                if (!string.IsNullOrEmpty(chunk))
                {
                    pendingBuffer.Append(chunk);
                    var fullText = pendingBuffer.ToString();
                    var lastNewLine = fullText.LastIndexOf('\n');
                    if (lastNewLine >= 0)
                    {
                        var completeSegment = fullText[..(lastNewLine + 1)];
                        pendingBuffer.Clear();
                        if (lastNewLine + 1 < fullText.Length)
                        {
                            pendingBuffer.Append(fullText[(lastNewLine + 1)..]);
                        }

                        var lines = completeSegment.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        if (isSheetMode)
                        {
                            DiagnosticEvent? latestSheetEvent = null;
                            DiagnosticEvent? sessionEndedEvent = null;

                            foreach (var rawLine in lines)
                            {
                                var trimmedLine = rawLine.Trim();
                                if (string.IsNullOrEmpty(trimmedLine))
                                {
                                    continue;
                                }

                                if (TryParseEvent(trimmedLine, out var ev) && ev is not null)
                                {
                                    if (string.Equals(ev.EventType, SheetMirrorEventType, StringComparison.OrdinalIgnoreCase))
                                    {
                                        latestSheetEvent = ev;
                                    }
                                    else if (string.Equals(ev.EventType, "SessionEnded", StringComparison.OrdinalIgnoreCase))
                                    {
                                        sessionEndedEvent = ev;
                                    }
                                }
                            }

                            if (latestSheetEvent is not null)
                            {
                                RenderSheetMirror(latestSheetEvent, sheetLogPath);
                            }

                            if (sessionEndedEvent is not null)
                            {
                                RenderSheetSessionEndedFooter();
                                sessionEndReported = true;
                            }
                        }
                        else
                        {
                            foreach (var rawLine in lines)
                            {
                                var trimmedLine = rawLine.Trim();
                                if (string.IsNullOrEmpty(trimmedLine))
                                {
                                    continue;
                                }

                                if (RenderJsonlLine(trimmedLine))
                                {
                                    sessionEndReported = true;
                                }
                            }
                        }
                    }
                }
            }

            if (parentPid.HasValue && !sessionEndReported && !IsProcessAlive(parentPid.Value))
            {
                // 마지막 버퍼를 한 번 더 비운 뒤 종료 안내 표시
                await Task.Delay(200, ct);
                if (stream.Length <= position)
                {
                    if (isSheetMode)
                    {
                        RenderSheetSessionEndedFooter();
                    }
                    else
                    {
                        WriteColoredLine(
                            "\n================================================================\n" +
                            "  CLI 프로세스가 종료되었습니다. 로그 확인 후 이 창을 닫으시면 됩니다.\n" +
                            "================================================================",
                            ConsoleColor.Magenta);
                    }

                    sessionEndReported = true;
                }
            }

            try
            {
                await Task.Delay(120, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static bool TryParseEvent(string jsonLine, out DiagnosticEvent? ev)
    {
        try
        {
            ev = JsonSerializer.Deserialize<DiagnosticEvent>(jsonLine, JsonOptions);
            return ev is not null;
        }
        catch (JsonException)
        {
            ev = null;
            return false;
        }
    }

    private static void RenderSheetMirror(DiagnosticEvent ev, string sheetLogPath)
    {
        if (!Console.IsOutputRedirected)
        {
            try
            {
                Console.Clear();
            }
            catch (IOException)
            {
                // 비대화형 버퍼 환경 무시
            }
        }

        var timeText = ev.Timestamp.ToLocalTime().ToString("HH:mm:ss");
        var turnText = ev.TurnNumber.HasValue ? $"Turn {ev.TurnNumber.Value}" : "초기/전환";
        Console.WriteLine($"[실시간 상담 시트 미러링] 갱신: {timeText} | {turnText} — {ev.Summary}");
        Console.WriteLine($"시트 로그: {sheetLogPath}  (이번 턴 추가/변동 항목은 < > 표시)");
        Console.WriteLine();
        if (!string.IsNullOrWhiteSpace(ev.DetailText))
        {
            Console.WriteLine(ev.DetailText.TrimEnd());
        }
    }

    private static void RenderSheetSessionEndedFooter()
    {
        Console.WriteLine();
        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine("CLI 세션이 종료되었습니다. 최종 시트 확인 후 이 창을 닫으시면 됩니다.");
        Console.WriteLine("------------------------------------------------------------");
    }

    private static bool RenderJsonlLine(string jsonLine)
    {
        DiagnosticEvent? ev;
        try
        {
            ev = JsonSerializer.Deserialize<DiagnosticEvent>(jsonLine, JsonOptions);
        }
        catch (JsonException)
        {
            WriteColoredLine($"[RAW] {jsonLine}", ConsoleColor.DarkGray);
            return false;
        }

        if (ev is null)
        {
            return false;
        }

        // 시트 미러 전용 이벤트는 --mode sheet 창과 logs/sheet/*.log에서 처리하므로 메인 로그 창에는 중복 표시하지 않음
        if (string.Equals(ev.EventType, SheetMirrorEventType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var color = ResolveEventColor(ev);
        var formattedLines = DiagnosticEventFormatter.FormatLines(ev);
        foreach (var line in formattedLines)
        {
            if (line.StartsWith("    | ", StringComparison.Ordinal))
            {
                WriteColoredLine(line, ResolveDetailLineColor(ev, line));
            }
            else if (line.StartsWith("    ", StringComparison.Ordinal))
            {
                WriteColoredLine(line, ConsoleColor.DarkGray);
            }
            else
            {
                WriteColoredLine(line, color);
            }
        }

        return string.Equals(ev.EventType, "SessionEnded", StringComparison.OrdinalIgnoreCase);
    }

    private static ConsoleColor ResolveEventColor(DiagnosticEvent ev)
    {
        if (ev.Severity == DiagnosticSeverity.Error)
        {
            return ConsoleColor.Red;
        }

        if (ev.Severity == DiagnosticSeverity.Warning)
        {
            return ConsoleColor.Yellow;
        }

        return ev.EventType switch
        {
            "UserInputReceived" => ConsoleColor.Cyan,
            "ContractMatchEvaluated" or "LexicalTagsMatched" or "Stage1Analyzed" => ConsoleColor.DarkCyan,
            "DeterministicEngineEvaluated" or "ReadyForBriefingTransitioned" => ConsoleColor.DarkYellow,
            "SheetSnapshot" => ConsoleColor.DarkGreen,
            "LlmRequestSent" => ConsoleColor.Blue,
            "LlmResponseReceived" or "GuardrailApplied" => ConsoleColor.Green,
            "TurnCompleted" => ConsoleColor.White,
            "SessionStarted" or "SessionReset" or "SessionResumed" or "SessionEnded" => ConsoleColor.Magenta,
            _ => ConsoleColor.Gray
        };
    }

    private static ConsoleColor ResolveDetailLineColor(DiagnosticEvent ev, string line)
    {
        if (ev.Severity == DiagnosticSeverity.Error)
        {
            return ConsoleColor.Red;
        }

        if (string.Equals(ev.EventType, "SheetSnapshot", StringComparison.OrdinalIgnoreCase))
        {
            if (line.Contains("[Conflict]", StringComparison.Ordinal) || line.Contains("[충돌]", StringComparison.Ordinal))
            {
                return ConsoleColor.Red;
            }

            if (line.Contains("[면책감지]", StringComparison.Ordinal))
            {
                return ConsoleColor.Yellow;
            }

            if (line.Contains("[Filled]", StringComparison.Ordinal))
            {
                return ConsoleColor.Green;
            }

            if (line.Contains("[Pending]", StringComparison.Ordinal))
            {
                return ConsoleColor.Cyan;
            }

            if (line.Contains("[Unknown]", StringComparison.Ordinal))
            {
                return ConsoleColor.DarkYellow;
            }

            if (line.Contains("[NotApplicable]", StringComparison.Ordinal))
            {
                return ConsoleColor.DarkGray;
            }
        }

        return ConsoleColor.Gray;
    }

    private static void WriteColoredLine(string text, ConsoleColor color)
    {
        if (Console.IsOutputRedirected)
        {
            Console.WriteLine(text);
            return;
        }

        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ForegroundColor = previous;
    }

    private static void PrintHeader(string jsonlPath, string readableLogPath, int? parentPid)
    {
        WriteColoredLine("================================================================", ConsoleColor.Magenta);
        WriteColoredLine("  InterFacer Inspector — 실시간 파이프라인 & 응답/토큰 추적 창", ConsoleColor.Magenta);
        WriteColoredLine("================================================================", ConsoleColor.Magenta);
        Console.WriteLine($"  실시간 텍스트 로그 : {readableLogPath}");
        Console.WriteLine($"  구조화 JSONL 원본  : {jsonlPath}");
        if (parentPid.HasValue)
        {
            Console.WriteLine($"  연동 CLI PID       : {parentPid.Value}");
        }

        Console.WriteLine("  ※ 이 창은 실시간 로그를 표시하며, CLI 종료 후에도 확인용으로 유지됩니다.");
        WriteColoredLine("================================================================", ConsoleColor.Magenta);
        Console.WriteLine();
    }

    private static void PrintSheetWaitingHeader(string sheetLogPath, int? parentPid)
    {
        Console.WriteLine("[실시간 상담 시트 미러링] 초기 시트 수신 대기 중...");
        Console.WriteLine($"시트 로그: {sheetLogPath}");
        if (parentPid.HasValue)
        {
            Console.WriteLine($"연동 CLI PID: {parentPid.Value}");
        }

        Console.WriteLine();
    }

    private static (string Mode, string? JsonlPath, string? ReadableLogPath, string? SheetLogPath, int? ParentPid) ParseArguments(string[] args)
    {
        var mode = "log";
        string? jsonlPath = null;
        string? logPath = null;
        string? sheetLogPath = null;
        int? parentPid = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--mode", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                mode = args[++i];
            }
            else if (arg.Equals("--file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                jsonlPath = args[++i];
            }
            else if (arg.Equals("--log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                logPath = args[++i];
            }
            else if (arg.Equals("--sheet-log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                sheetLogPath = args[++i];
            }
            else if (arg.Equals("--parent-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                     int.TryParse(args[++i], out var pid))
            {
                parentPid = pid;
            }
            else if (string.IsNullOrWhiteSpace(jsonlPath) && !arg.StartsWith('-'))
            {
                jsonlPath = arg;
            }
        }

        return (mode, jsonlPath, logPath, sheetLogPath, parentPid);
    }

    private static string? DiscoverLatestJsonlFile()
    {
        var resolver = new WorkspacePathResolver();
        var logsDir = resolver.ResolvePath("logs");
        if (!Directory.Exists(logsDir))
        {
            return null;
        }

        var jsonlSubDir = Path.Combine(logsDir, "jsonl");
        if (Directory.Exists(jsonlSubDir))
        {
            var latestInSubDir = Directory.GetFiles(jsonlSubDir, "*.jsonl")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (latestInSubDir is not null)
            {
                return latestInSubDir;
            }
        }

        return Directory.GetFiles(logsDir, "*.jsonl")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string InferReadableLogPath(string jsonlPath)
    {
        var fullJsonl = Path.GetFullPath(jsonlPath);
        var fileStem = Path.GetFileNameWithoutExtension(fullJsonl);
        var dir = Path.GetDirectoryName(fullJsonl);
        if (dir is not null)
        {
            var parentDir = Directory.GetParent(dir)?.FullName;
            if (parentDir is not null &&
                string.Equals(Path.GetFileName(dir), "jsonl", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(parentDir, $"{fileStem}.log");
            }
        }

        return Path.ChangeExtension(fullJsonl, ".log");
    }

    private static string InferSheetLogPath(string jsonlPath)
    {
        var fullJsonl = Path.GetFullPath(jsonlPath);
        var fileStem = Path.GetFileNameWithoutExtension(fullJsonl);
        var dir = Path.GetDirectoryName(fullJsonl);
        if (dir is not null)
        {
            var parentDir = Directory.GetParent(dir)?.FullName;
            var logsRoot = parentDir is not null &&
                           string.Equals(Path.GetFileName(dir), "jsonl", StringComparison.OrdinalIgnoreCase)
                ? parentDir
                : dir;
            return Path.Combine(logsRoot, "sheet", $"{fileStem}.log");
        }

        return Path.ChangeExtension(fullJsonl, ".sheet.log");
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void ConfigureConsole(bool isSheetMode)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            if (!Console.IsOutputRedirected)
            {
                Console.Title = isSheetMode
                    ? "InterFacer Sheet Mirror — 실시간 상담 시트"
                    : "InterFacer Inspector — Live Diagnostic Log";
            }
        }
        catch (IOException)
        {
            // 비대화형 리다이렉트 환경 무시
        }
    }

    private static void PauseBeforeExitIfInteractive()
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return;
        }

        Console.WriteLine();
        Console.Write("종료하려면 아무 키나 누르세요...");
        try
        {
            Console.ReadKey(intercept: true);
        }
        catch (InvalidOperationException)
        {
            Console.ReadLine();
        }
    }
}
