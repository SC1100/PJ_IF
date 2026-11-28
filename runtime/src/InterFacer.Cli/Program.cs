using System.Diagnostics;
using System.Text;
using System.Text.Json;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Config;
using InterFacer.Infrastructure.Diagnostics;
using InterFacer.Infrastructure.Llm;
using InterFacer.Infrastructure.Prompts;
using InterFacer.Infrastructure.Storage.Json;

namespace InterFacer.Cli;

internal static class Program
{
    private static readonly string ResponseDivider = new('─', 20);

    private static async Task<int> Main(string[] args)
    {
        ConfigureConsoleEncoding();

        var pathResolver = new WorkspacePathResolver();
        AppSettingsLoadResult loaded;
        try
        {
            var explicitConfigPath = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
            loaded = JsonAppSettingsLoader.Load(explicitConfigPath, pathResolver);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[설정 로드 오류] {ex.Message}");
            PauseBeforeExitIfInteractive();
            return 1;
        }

        var validation = loaded.Settings.ValidateLlmConnectionConfig();
        if (!validation.IsValid)
        {
            PrintMissingConfigGuide(loaded, pathResolver, validation);
            PauseBeforeExitIfInteractive();
            return 0;
        }

        using var jsonlSink = loaded.Settings.Diagnostics.Enabled
            ? new JsonlDiagnosticSink(loaded.Settings.Diagnostics, pathResolver)
            : null;
        IDiagnosticSink diagnosticSink = (IDiagnosticSink?)jsonlSink ?? NullDiagnosticSink.Instance;

        IPromptProvider promptProvider = new FilePromptProvider(pathResolver);
        IPolicyRepository policyRepository = new JsonPolicyRepository(loaded.Settings.Storage, pathResolver);
        ISessionRepository sessionRepository = new JsonSessionRepository(loaded.Settings.Storage, pathResolver);
        IContractCatalogMatcher catalogMatcher = new ContractCatalogMatcher();
        var promptComposer = new PromptBlockComposer(promptProvider, loaded.Settings);
        var guardrail = new ResponseGuardrail(promptProvider, loaded.Settings);

        using var llmClient = new ConfigurableLlmClient(loaded.Settings, diagnosticSink: diagnosticSink);
        var orchestrator = new TurnOrchestrator(
            llmClient,
            policyRepository,
            sessionRepository,
            catalogMatcher,
            promptComposer,
            guardrail,
            loaded.Settings,
            diagnosticSink);

        var loadedContracts = policyRepository.GetAllContracts();
        var inspectorLaunched = TryLaunchInspectorWindow(loaded.Settings.Diagnostics, diagnosticSink, pathResolver);
        var sheetWindowLaunched = TryLaunchSheetMirrorWindow(loaded.Settings.Diagnostics, diagnosticSink, pathResolver);

        diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = orchestrator.SessionId,
            Stage = "Session",
            EventType = "SessionStarted",
            Severity = DiagnosticSeverity.Info,
            Summary = $"CLI 상담 세션 시작 ({loaded.Settings.Llm.Default.ModelName}, 계약 DB {loadedContracts.Count}건 로드)",
            Metrics = new Dictionary<string, string>
            {
                ["Workspace"] = pathResolver.WorkspaceRoot,
                ["Config"] = loaded.PrimaryConfigPath,
                ["LocalOverride"] = loaded.LocalOverridePath ?? "(없음)",
                ["Model"] = loaded.Settings.Llm.Default.ModelName,
                ["Provider"] = loaded.Settings.Llm.Default.ProviderType,
                ["LoadedContracts"] = loadedContracts.Count > 0
                    ? string.Join(", ", loadedContracts.Select(c => c.Manifest.DisplayName))
                    : "(없음)",
                ["InspectorWindow"] = inspectorLaunched ? "자동 실행됨" : "미실행",
                ["SheetWindow"] = sheetWindowLaunched ? "자동 실행됨" : "미실행",
                ["ReadableLog"] = diagnosticSink.ReadableLogFilePath ?? "(비활성)",
                ["JsonlStream"] = diagnosticSink.JsonlFilePath ?? "(비활성)",
                ["SheetLog"] = diagnosticSink.SheetLogFilePath ?? "(비활성)"
            }
        });

        orchestrator.EmitInitialSheetMirror();

        PrintBanner(loaded, pathResolver, orchestrator, loadedContracts.Count, diagnosticSink, inspectorLaunched, sheetWindowLaunched);
        WriteAssistantReply(orchestrator.GetOpeningMessage(), leadingBlankLine: false);

        try
        {
            while (true)
            {
                Console.Write("You> ");
                var input = Console.ReadLine();
                if (input is null)
                {
                    break;
                }

                var trimmed = input.Trim().TrimStart('\uFEFF');
                if (string.IsNullOrEmpty(trimmed))
                {
                    continue;
                }

                if (trimmed.Equals("/exit", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("/quit", StringComparison.OrdinalIgnoreCase))
                {
                    WriteAssistantReply("상담을 종료합니다.");
                    break;
                }

                if (trimmed.Equals("/help", StringComparison.OrdinalIgnoreCase))
                {
                    PrintHelp();
                    continue;
                }

                if (trimmed.Equals("/new", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("/clear", StringComparison.OrdinalIgnoreCase))
                {
                    orchestrator.ResetSession();
                    Console.WriteLine();
                    Console.WriteLine($"[새 상담 시작] 세션 ID: {orchestrator.SessionId}");
                    WriteAssistantReply(orchestrator.GetOpeningMessage(), leadingBlankLine: false);
                    continue;
                }

                if (trimmed.Equals("/sheet", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(orchestrator.RenderSheetSummary());
                    Console.WriteLine();
                    continue;
                }

                if (trimmed.Equals("/sessions", StringComparison.OrdinalIgnoreCase))
                {
                    await PrintSavedSessionsAsync(orchestrator);
                    continue;
                }

                if (trimmed.Equals("/resume", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("/resume ", StringComparison.OrdinalIgnoreCase))
                {
                    var targetId = trimmed.Length > "/resume".Length
                        ? trimmed["/resume".Length..].Trim()
                        : string.Empty;

                    if (string.IsNullOrWhiteSpace(targetId))
                    {
                        Console.WriteLine("[안내] 사용법: /resume <세션ID>  (먼저 /sessions 로 목록을 확인해 주세요)");
                        Console.WriteLine();
                        continue;
                    }

                    var resumed = await orchestrator.ResumeSessionAsync(targetId);
                    if (!resumed)
                    {
                        Console.WriteLine($"[안내] 저장된 세션을 찾을 수 없습니다: '{targetId}'");
                        Console.WriteLine();
                        continue;
                    }

                    Console.WriteLine($"[세션 이어하기 완료] {orchestrator.SessionId} [{orchestrator.StateLabel}]");
                    Console.WriteLine(orchestrator.RenderSheetSummary());
                    WriteAssistantReply("추가로 확인하신 내용이나 변경 사항을 이어서 입력해 주세요.");
                    continue;
                }

                if (trimmed.Equals("/json-test", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("/json-test ", StringComparison.OrdinalIgnoreCase))
                {
                    var sample = trimmed.Length > "/json-test".Length
                        ? trimmed["/json-test".Length..].Trim()
                        : "어제 병원에서 비타민 수액을 맞고 약을 처방받았습니다.";
                    await RunJsonSelfTestAsync(llmClient, promptProvider, diagnosticSink, orchestrator.SessionId, sample);
                    continue;
                }

                try
                {
                    Console.WriteLine();
                    var turnResponse = await RunWithDynamicSpinnerAsync(
                        "상담 내용 처리 중",
                        (progress, ct) => orchestrator.ProcessTurnAsync(trimmed, progress, ct));

                    WriteAssistantReply(turnResponse.AssistantMessage, leadingBlankLine: false);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or FileNotFoundException or LlmStructuredOutputException)
                {
                    diagnosticSink.Emit(new DiagnosticEvent
                    {
                        SessionId = orchestrator.SessionId,
                        Stage = "Cli",
                        EventType = "TurnError",
                        Severity = DiagnosticSeverity.Error,
                        Summary = $"턴 실행 오류 ({ex.GetType().Name})",
                        DetailText = ex.Message
                    });

                    Console.WriteLine($"[호출 오류] {ex.Message}");
                    Console.WriteLine();
                }
            }
        }
        finally
        {
            diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = orchestrator.SessionId,
                Stage = "Session",
                EventType = "SessionEnded",
                Severity = DiagnosticSeverity.Info,
                Summary = "CLI 세션이 종료되었습니다. 로그 확인 후 Inspector 창을 닫으셔도 됩니다."
            });
        }

        return 0;
    }

    private static void WriteAssistantReply(string message, bool leadingBlankLine = true)
    {
        if (leadingBlankLine)
        {
            Console.WriteLine();
        }

        Console.WriteLine(ResponseDivider);
        Console.WriteLine();
        Console.WriteLine($"InterFacer> {message}");
        Console.WriteLine();
        Console.WriteLine(ResponseDivider);
        Console.WriteLine();
    }

    private static async Task PrintSavedSessionsAsync(TurnOrchestrator orchestrator)
    {
        var sessions = await orchestrator.ListSavedSessionsAsync(20);
        Console.WriteLine($"[저장된 상담 세션 목록 ({sessions.Count}건)]");
        if (sessions.Count == 0)
        {
            Console.WriteLine("  (저장된 세션이 없습니다)");
        }
        else
        {
            foreach (var s in sessions)
            {
                var goal = string.IsNullOrWhiteSpace(s.UserGoal) ? "(목적 미기입)" : DiagnosticEventFormatter.TruncatePreview(s.UserGoal, 50);
                Console.WriteLine($"  - {s.SessionId} | {s.State} | {s.UpdatedAt.ToLocalTime():yyyy-MM-dd HH:mm} | {goal}");
            }

            Console.WriteLine("  ※ 이어하기: /resume <세션ID>");
        }

        Console.WriteLine();
    }

    private static async Task RunJsonSelfTestAsync(
        ILlmClient llmClient,
        IPromptProvider promptProvider,
        IDiagnosticSink diagnosticSink,
        string sessionId,
        string sampleInput)
    {
        diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = sessionId,
            Stage = "JsonSelfTest",
            EventType = "UserInputReceived",
            Severity = DiagnosticSeverity.Step,
            Summary = $"/json-test 요청 실행 ({sampleInput.Length}자)",
            DetailText = sampleInput
        });

        var systemPrompt = promptProvider.LoadPrompt("data/prompts/json_selftest.md");
        var request = new LlmCompletionRequest
        {
            StageRole = LlmStageRole.Stage1Analyzer,
            RequireJsonObject = true,
            SessionId = sessionId,
            Messages = new[]
            {
                LlmChatMessage.System(systemPrompt),
                LlmChatMessage.User($"다음 문장을 스키마에 맞게 JSON으로 반환해 주세요: {sampleInput}")
            }
        };

        try
        {
            var (parsed, raw) = await RunWithDynamicSpinnerAsync(
                "JSON 구조화 호출 점검 중",
                (_, ct) => llmClient.CompleteStructuredAsync<JsonConnectivityProbe>(
                    request,
                    dto => string.IsNullOrWhiteSpace(dto.Status) || string.IsNullOrWhiteSpace(dto.Summary)
                        ? "status와 summary 필드는 비어 있을 수 없습니다."
                        : null,
                    ct));

            var prettyJson = JsonSerializer.Serialize(parsed, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

            diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = sessionId,
                Stage = "JsonSelfTest",
                EventType = "JsonSelfTestCompleted",
                Severity = DiagnosticSeverity.Metric,
                Summary = $"/json-test 성공 ({raw.ElapsedMs}ms, 보정 재시도 {raw.RepairAttemptsUsed}회)",
                Metrics = new Dictionary<string, string>
                {
                    ["ElapsedMs"] = $"{raw.ElapsedMs}ms",
                    ["RepairAttempts"] = raw.RepairAttemptsUsed.ToString(),
                    ["PromptTokens"] = raw.PromptTokens?.ToString() ?? "-",
                    ["CompletionTokens"] = raw.CompletionTokens?.ToString() ?? "-"
                },
                DetailText = prettyJson
            });

            Console.WriteLine("[JSON 구조화 점검 성공]");
            Console.WriteLine(prettyJson);
            Console.WriteLine();
        }
        catch (Exception ex) when (ex is LlmStructuredOutputException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = sessionId,
                Stage = "JsonSelfTest",
                EventType = "JsonSelfTestFailed",
                Severity = DiagnosticSeverity.Error,
                Summary = $"/json-test 실패 ({ex.GetType().Name})",
                DetailText = ex.Message
            });

            Console.WriteLine($"[JSON 구조화 점검 실패] {ex.Message}");
            Console.WriteLine();
        }
    }

    private static bool TryLaunchInspectorWindow(
        DiagnosticsSettings diagnostics,
        IDiagnosticSink diagnosticSink,
        WorkspacePathResolver pathResolver)
    {
        if (!diagnostics.Enabled ||
            !diagnostics.LaunchInspectorWindow ||
            Console.IsOutputRedirected ||
            string.IsNullOrWhiteSpace(diagnosticSink.JsonlFilePath))
        {
            return false;
        }

        var inspectorExePath = ResolveInspectorExecutablePath(pathResolver);
        if (string.IsNullOrWhiteSpace(inspectorExePath))
        {
            return false;
        }

        try
        {
            var argsBuilder = new StringBuilder();
            argsBuilder.Append($"--file \"{diagnosticSink.JsonlFilePath}\"");
            if (!string.IsNullOrWhiteSpace(diagnosticSink.ReadableLogFilePath))
            {
                argsBuilder.Append($" --log \"{diagnosticSink.ReadableLogFilePath}\"");
            }

            argsBuilder.Append($" --parent-pid {Environment.ProcessId}");

            var startInfo = new ProcessStartInfo
            {
                FileName = inspectorExePath,
                Arguments = argsBuilder.ToString(),
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(inspectorExePath) ?? pathResolver.WorkspaceRoot
            };

            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryLaunchSheetMirrorWindow(
        DiagnosticsSettings diagnostics,
        IDiagnosticSink diagnosticSink,
        WorkspacePathResolver pathResolver)
    {
        if (!diagnostics.Enabled ||
            !diagnostics.LaunchSheetWindow ||
            Console.IsOutputRedirected ||
            string.IsNullOrWhiteSpace(diagnosticSink.JsonlFilePath))
        {
            return false;
        }

        var inspectorExePath = ResolveInspectorExecutablePath(pathResolver);
        if (string.IsNullOrWhiteSpace(inspectorExePath))
        {
            return false;
        }

        try
        {
            var argsBuilder = new StringBuilder();
            argsBuilder.Append($"--mode sheet --file \"{diagnosticSink.JsonlFilePath}\"");
            if (!string.IsNullOrWhiteSpace(diagnosticSink.SheetLogFilePath))
            {
                argsBuilder.Append($" --sheet-log \"{diagnosticSink.SheetLogFilePath}\"");
            }

            argsBuilder.Append($" --parent-pid {Environment.ProcessId}");

            var startInfo = new ProcessStartInfo
            {
                FileName = inspectorExePath,
                Arguments = argsBuilder.ToString(),
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(inspectorExePath) ?? pathResolver.WorkspaceRoot
            };

            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveInspectorExecutablePath(WorkspacePathResolver pathResolver)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "InterFacer.Inspector.exe"),
            pathResolver.ResolvePath(Path.Combine("runtime", "dist", "InterFacer.Inspector.exe")),
            pathResolver.ResolvePath(Path.Combine("runtime", "src", "InterFacer.Inspector", "bin", "Debug", "net8.0", "InterFacer.Inspector.exe")),
            pathResolver.ResolvePath(Path.Combine("runtime", "src", "InterFacer.Inspector", "bin", "Release", "net8.0", "InterFacer.Inspector.exe"))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<T> RunWithDynamicSpinnerAsync<T>(
        string initialStatusText,
        Func<IProgress<string>, CancellationToken, Task<T>> action)
    {
        using var cts = new CancellationTokenSource();
        var isInteractive = !Console.IsOutputRedirected;
        var currentStatus = initialStatusText;
        var maxRenderedWidth = initialStatusText.Length + 16;

        var progress = new Progress<string>(status =>
        {
            if (!string.IsNullOrWhiteSpace(status))
            {
                Volatile.Write(ref currentStatus, status);
            }
        });

        Task? spinnerTask = null;
        if (isInteractive)
        {
            spinnerTask = Task.Run(async () =>
            {
                char[] frames = ['|', '/', '-', '\\'];
                var idx = 0;
                while (!cts.Token.IsCancellationRequested)
                {
                    var text = Volatile.Read(ref currentStatus);
                    var line = $"[{frames[idx % frames.Length]}] {text}...";
                    var pad = Math.Max(0, maxRenderedWidth - line.Length);
                    maxRenderedWidth = Math.Max(maxRenderedWidth, line.Length + 8);
                    Console.Write($"\r{line}{new string(' ', pad)}");
                    idx++;
                    try
                    {
                        await Task.Delay(120, cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            });
        }

        try
        {
            return await action(progress, CancellationToken.None);
        }
        finally
        {
            cts.Cancel();
            if (spinnerTask is not null)
            {
                await spinnerTask;
                Console.Write("\r" + new string(' ', maxRenderedWidth + 4) + "\r");
            }
        }
    }

    private static void PrintBanner(
        AppSettingsLoadResult loaded,
        WorkspacePathResolver pathResolver,
        IChatSessionService sessionService,
        int contractCount,
        IDiagnosticSink diagnosticSink,
        bool inspectorLaunched,
        bool sheetWindowLaunched)
    {
        var profile = loaded.Settings.Llm.Default;
        Console.WriteLine("============================================================");
        Console.WriteLine("  InterFacer CLI (2-Stage Consultation Pipeline)");
        Console.WriteLine("============================================================");
        Console.WriteLine($"  Workspace : {pathResolver.WorkspaceRoot}");
        Console.WriteLine($"  Config    : {loaded.PrimaryConfigPath}");
        if (loaded.LocalOverridePath is not null)
        {
            Console.WriteLine($"  Override  : {loaded.LocalOverridePath}");
        }

        Console.WriteLine($"  Model     : {profile.ModelName} ({profile.ProviderType})");
        Console.WriteLine($"  Policy DB : {contractCount}개 계약 패키지 로드 완료");
        Console.WriteLine($"  Session   : {sessionService.SessionId} [{sessionService.StateLabel}]");
        if (!string.IsNullOrWhiteSpace(diagnosticSink.ReadableLogFilePath))
        {
            Console.WriteLine($"  Log File  : {diagnosticSink.ReadableLogFilePath}");
            if (!string.IsNullOrWhiteSpace(diagnosticSink.SheetLogFilePath))
            {
                Console.WriteLine($"  Sheet Log : {diagnosticSink.SheetLogFilePath}");
            }

            Console.WriteLine($"  Inspector : {(inspectorLaunched ? "별도 창 자동 실행됨" : "비활성 / 로그 파일만 기록")}");
            Console.WriteLine($"  Sheet Win : {(sheetWindowLaunched ? "실시간 미러링 창 자동 실행됨" : "비활성 / 시트 로그 파일만 기록")}");
        }

        Console.WriteLine("  Commands  : /sheet, /sessions, /resume <id>, /new, /help, /exit");
        Console.WriteLine("============================================================");
        Console.WriteLine();
    }

    private static void PrintMissingConfigGuide(
        AppSettingsLoadResult loaded,
        WorkspacePathResolver pathResolver,
        LlmConnectionValidationResult validation)
    {
        var sourceSettingsPath = pathResolver.ResolvePath(
            Path.Combine("runtime", "src", "InterFacer.Cli", "appsettings.json"));
        var sourceLocalPath = pathResolver.ResolvePath(
            Path.Combine("runtime", "src", "InterFacer.Cli", "appsettings.Local.json"));
        var configDir = Path.GetDirectoryName(loaded.PrimaryConfigPath) ?? AppContext.BaseDirectory;
        var siblingLocalPath = Path.Combine(configDir, "appsettings.Local.json");
        var isBinBuildOutput = loaded.PrimaryConfigPath.Contains(
            $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase);

        Console.WriteLine("============================================================");
        Console.WriteLine("  InterFacer CLI — LLM 연결 설정 입력 안내");
        Console.WriteLine("============================================================");
        Console.WriteLine("필수 LLM 연결 설정이 비어 있거나 올바르지 않아 실행을 중단합니다.");
        Console.WriteLine();
        Console.WriteLine("[확인이 필요한 항목]");
        foreach (var issue in validation.Issues)
        {
            Console.WriteLine($"  - {issue}");
        }

        Console.WriteLine();
        Console.WriteLine("[현재 참조된 설정 파일]");
        Console.WriteLine($"  - 기본 설정    : {loaded.PrimaryConfigPath}");
        if (loaded.LocalOverridePath is not null)
        {
            Console.WriteLine($"  - 로컬 덮어쓰기: {loaded.LocalOverridePath}");
        }
        else
        {
            Console.WriteLine($"  - 로컬 덮어쓰기: (없음 — 아래 경로에 생성하면 재배포 시에도 유지됩니다)");
            Console.WriteLine($"    {siblingLocalPath}");
        }

        if (isBinBuildOutput && !string.Equals(loaded.PrimaryConfigPath, sourceSettingsPath, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine();
            Console.WriteLine("[소스 프로젝트 설정 파일 경로 (dotnet run 시 자동 복사됨)]");
            Console.WriteLine($"  - {sourceSettingsPath}");
            Console.WriteLine($"  - 또는 로컬 전용: {sourceLocalPath}");
        }

        Console.WriteLine();
        Console.WriteLine("[설정 예시 — appsettings.Local.json 또는 appsettings.json]");
        Console.WriteLine("""
            {
              "Llm": {
                "Default": {
                  "BaseUrl": "http://localhost:11434/v1",
                  "ModelName": "your-model-name",
                  "ApiKey": ""
                }
              }
            }
            """);
        Console.WriteLine("※ ApiKey는 로컬 무인증 시 \"\", 환경변수 사용 시 \"ENV:환경변수명\" 형식을 지원합니다.");
        Console.WriteLine("============================================================");
    }

    private static void PrintHelp()
    {
        Console.WriteLine("[사용 가능한 명령어]");
        Console.WriteLine("  /sheet               현재 상담 시트(상태·항목·쟁점) 요약 보기");
        Console.WriteLine("  /sessions            저장된 상담 세션 목록 보기");
        Console.WriteLine("  /resume <세션ID>     저장된 상담 세션 불러와 이어하기");
        Console.WriteLine("  /new (또는 /clear)   현재 상담 초기화 및 새 상담 시작");
        Console.WriteLine("  /json-test [문장]    JSON 구조화 출력·정제·복구 파이프라인 즉시 점검");
        Console.WriteLine("  /help                도움말 표시");
        Console.WriteLine("  /exit                프로그램 종료");
        Console.WriteLine();
    }

    private static void ConfigureConsoleEncoding()
    {
        try
        {
            // Windows 대화형 콘솔(conhost.exe)에서 InputEncoding=UTF8(CP65001)은 한글 IME 입력을 손상시키므로
            // UTF-16(Encoding.Unicode)을 지정해 네이티브 ReadConsoleW 경로로 한글을 온전하게 수신한다.
            Console.InputEncoding = OperatingSystem.IsWindows() && !Console.IsInputRedirected
                ? Encoding.Unicode
                : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (IOException)
        {
            // 비대화형 리다이렉트 환경에서는 인코딩 변경을 건너뜀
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

    private sealed class JsonConnectivityProbe
    {
        public string Status { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public List<string> Keywords { get; set; } = new();
    }
}
