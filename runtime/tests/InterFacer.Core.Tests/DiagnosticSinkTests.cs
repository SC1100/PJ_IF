using System.Net;
using System.Text;
using System.Text.Json;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Diagnostics;
using InterFacer.Infrastructure.Llm;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class DiagnosticSinkTests
{
    [Fact]
    public void JsonlDiagnosticSink_UsesTimestampFilename_AndWritesBothLogsRealTimeWithReadWriteSharing()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_diag_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var resolver = new WorkspacePathResolver(tempRoot);
            var settings = new DiagnosticsSettings
            {
                Enabled = true,
                LogDirectory = "logs",
                JsonlSubDirectory = "jsonl",
                SheetLogSubDirectory = "sheet",
                MaxRetainedLogFiles = 20,
                LogFullLlmPayloads = true
            };

            var fixedTime = new DateTimeOffset(2026, 11, 27, 9, 5, 42, TimeSpan.FromHours(9));

            using var sink = new JsonlDiagnosticSink(settings, resolver, fixedTime);

            Assert.Equal("20261127-09-05-42.jsonl", Path.GetFileName(sink.JsonlFilePath));
            Assert.Equal("jsonl", Path.GetFileName(Path.GetDirectoryName(sink.JsonlFilePath)));
            Assert.Equal("20261127-09-05-42.log", Path.GetFileName(sink.ReadableLogFilePath));
            Assert.Equal("logs", Path.GetFileName(Path.GetDirectoryName(sink.ReadableLogFilePath)));
            Assert.Equal("20261127-09-05-42.log", Path.GetFileName(sink.SheetLogFilePath));
            Assert.Equal("sheet", Path.GetFileName(Path.GetDirectoryName(sink.SheetLogFilePath)));

            sink.Emit(new DiagnosticEvent
            {
                Timestamp = fixedTime,
                SessionId = "sess_test",
                TurnNumber = 1,
                Stage = "Input",
                EventType = "UserInputReceived",
                Severity = DiagnosticSeverity.Step,
                Summary = "사용자 입력 수신",
                DetailText = "실손 보험 수액 청구 되나요?",
                RawPayloadJson = "{\"raw\":true}"
            });

            sink.Emit(new DiagnosticEvent
            {
                Timestamp = fixedTime,
                SessionId = "sess_test",
                TurnNumber = 1,
                Stage = "SheetMirror",
                EventType = JsonlDiagnosticSink.SheetMirrorEventType,
                Severity = DiagnosticSeverity.Info,
                Summary = "사용자 입력: 실손 보험 수액 청구 되나요?",
                DetailText = "================ 현재 상담 시트 요약 ================\n  현재 상태 : <ContextGathering>"
            });

            // 싱크가 아직 열려 있는 상태에서 Inspector처럼 FileShare.ReadWrite로 즉시 실시간 읽기 가능해야 함
            string jsonlContent;
            using (var fs = new FileStream(sink.JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                jsonlContent = sr.ReadToEnd();
            }

            string readableContent;
            using (var fs = new FileStream(sink.ReadableLogFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                readableContent = sr.ReadToEnd();
            }

            string sheetContent;
            using (var fs = new FileStream(sink.SheetLogFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                sheetContent = sr.ReadToEnd();
            }

            Assert.Contains("UserInputReceived", jsonlContent, StringComparison.Ordinal);
            Assert.Contains("실손 보험 수액 청구 되나요?", jsonlContent, StringComparison.Ordinal);
            Assert.Contains("\\\"raw\\\":true", jsonlContent, StringComparison.Ordinal);
            Assert.Contains(JsonlDiagnosticSink.SheetMirrorEventType, jsonlContent, StringComparison.Ordinal);

            Assert.Contains("UserInputReceived", readableContent, StringComparison.Ordinal);
            Assert.Contains("실손 보험 수액 청구 되나요?", readableContent, StringComparison.Ordinal);
            Assert.DoesNotContain("\"raw\":true", readableContent, StringComparison.Ordinal);
            Assert.DoesNotContain("현재 상담 시트 요약", readableContent, StringComparison.Ordinal);

            Assert.Contains("[Turn 1] 사용자 입력: 실손 보험 수액 청구 되나요?", sheetContent, StringComparison.Ordinal);
            Assert.Contains("현재 상태 : <ContextGathering>", sheetContent, StringComparison.Ordinal);

            // 동일 초에 두 번째 싱크가 생성되면 -2 접미사로 충돌 회피
            using var secondSink = new JsonlDiagnosticSink(settings, resolver, fixedTime);
            Assert.Equal("20261127-09-05-42-2.jsonl", Path.GetFileName(secondSink.JsonlFilePath));
            Assert.Equal("20261127-09-05-42-2.log", Path.GetFileName(secondSink.ReadableLogFilePath));
            Assert.Equal("20261127-09-05-42-2.log", Path.GetFileName(secondSink.SheetLogFilePath));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void JsonlDiagnosticSink_PrunesOldestFiles_WhenExceedingMaxRetainedLogFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_diag_prune_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var resolver = new WorkspacePathResolver(tempRoot);
            var settings = new DiagnosticsSettings
            {
                Enabled = true,
                LogDirectory = "logs",
                JsonlSubDirectory = "jsonl",
                MaxRetainedLogFiles = 20,
                LogFullLlmPayloads = false
            };

            var start = new DateTimeOffset(2026, 11, 27, 1, 0, 0, TimeSpan.FromHours(9));

            for (var i = 0; i < 23; i++)
            {
                using var sink = new JsonlDiagnosticSink(settings, resolver, start.AddSeconds(i));
                sink.Emit(new DiagnosticEvent
                {
                    SessionId = $"sess_{i}",
                    Stage = "Session",
                    EventType = "SessionStarted",
                    Summary = $"세션 {i}"
                });
            }

            var logFiles = Directory.GetFiles(Path.Combine(tempRoot, "logs"), "*.log")
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            var jsonlFiles = Directory.GetFiles(Path.Combine(tempRoot, "logs", "jsonl"), "*.jsonl")
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            var sheetFiles = Directory.GetFiles(Path.Combine(tempRoot, "logs", "sheet"), "*.log")
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(20, logFiles.Count);
            Assert.Equal(20, jsonlFiles.Count);
            Assert.Equal(20, sheetFiles.Count);

            // 가장 오래된 0~2초 파일 3개가 제거되고 3~22초 파일 20개가 남아야 함
            Assert.Equal("20261127-01-00-03.log", logFiles.First());
            Assert.Equal("20261127-01-00-22.log", logFiles.Last());
            Assert.Equal("20261127-01-00-03.jsonl", jsonlFiles.First());
            Assert.Equal("20261127-01-00-22.jsonl", jsonlFiles.Last());
            Assert.Equal("20261127-01-00-03.log", sheetFiles.First());
            Assert.Equal("20261127-01-00-22.log", sheetFiles.Last());
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void JsonlDiagnosticSink_StripsRawPayload_WhenLogFullLlmPayloadsIsFalse()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_diag_nopayload_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var resolver = new WorkspacePathResolver(tempRoot);
            var settings = new DiagnosticsSettings
            {
                Enabled = true,
                LogDirectory = "logs",
                LogFullLlmPayloads = false
            };

            using var sink = new JsonlDiagnosticSink(settings, resolver);
            sink.Emit(new DiagnosticEvent
            {
                SessionId = "sess_test",
                Stage = "LLM",
                EventType = "LlmRequestSent",
                Summary = "요청 전송",
                RawPayloadJson = "{\"secret\":\"should-not-appear\"}"
            });

            using var fs = new FileStream(sink.JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var text = sr.ReadToEnd();

            Assert.DoesNotContain("should-not-appear", text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void JsonlDiagnosticSink_CreatesNoFiles_WhenDiagnosticsDisabled()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_diag_disabled_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var resolver = new WorkspacePathResolver(tempRoot);
            var settings = new DiagnosticsSettings
            {
                Enabled = false,
                LaunchInspectorWindow = false,
                LogDirectory = "logs",
                JsonlSubDirectory = "jsonl"
            };

            using var sink = new JsonlDiagnosticSink(settings, resolver);
            sink.Emit(new DiagnosticEvent
            {
                SessionId = "sess_disabled",
                Stage = "Session",
                EventType = "SessionStarted",
                Summary = "기록되지 않아야 함"
            });

            Assert.Null(sink.JsonlFilePath);
            Assert.Null(sink.ReadableLogFilePath);
            Assert.Null(sink.SheetLogFilePath);
            Assert.False(Directory.Exists(Path.Combine(tempRoot, "logs")));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task EndToEndTurn_EmitsOrderedPipelineTrace_IncludingLatencyTokensAndThinking()
    {
        var recorded = new List<DiagnosticEvent>();
        var sink = new CapturingDiagnosticSink(recorded);

        var settings = new InterFacerSettings
        {
            Llm = new LlmSettings
            {
                Default = new LlmEndpointProfile
                {
                    BaseUrl = "http://localhost:11434/v1",
                    ModelName = "test-model",
                    SystemPromptPath = "data/prompts/chat_default.md"
                }
            }
        };

        var handler = new StubHandler(_ =>
        {
            var payload = new
            {
                choices = new[]
                {
                    new
                    {
                        message = new
                        {
                            role = "assistant",
                            content = "<think>질문 의도 파악</think>안녕하세요, 도와드리겠습니다."
                        }
                    }
                },
                usage = new { prompt_tokens = 150, completion_tokens = 30 }
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var llmClient = new ConfigurableLlmClient(settings, httpClient, diagnosticSink: sink);
        var promptProvider = new StubPromptProvider("시스템 프롬프트");
        var session = new BasicChatSessionService(llmClient, promptProvider, settings, sink);

        var response = await session.ProcessTurnAsync("안녕하세요");

        Assert.Equal("안녕하세요, 도와드리겠습니다.", response.AssistantMessage);
        Assert.Equal(150, response.PromptTokens);
        Assert.Equal(30, response.CompletionTokens);

        var eventTypes = recorded.Select(e => e.EventType).ToList();
        Assert.Equal(
            new[]
            {
                "UserInputReceived",
                "PromptLoaded",
                "HistoryPrepared",
                "LlmRequestSent",
                "LlmResponseReceived",
                "OutputSanitized",
                "TurnCompleted"
            },
            eventTypes);

        var responseEvent = recorded.Single(e => e.EventType == "LlmResponseReceived");
        Assert.Equal("150", responseEvent.Metrics!["PromptTokens"]);
        Assert.Equal("30", responseEvent.Metrics["CompletionTokens"]);
        Assert.Equal("180", responseEvent.Metrics["TotalTokens"]);
        Assert.Contains("질문 의도 파악", responseEvent.DetailText!, StringComparison.Ordinal);
    }

    private sealed class CapturingDiagnosticSink(List<DiagnosticEvent> target) : IDiagnosticSink
    {
        public string? JsonlFilePath => null;
        public string? ReadableLogFilePath => null;
        public string? SheetLogFilePath => null;
        public bool LogFullLlmPayloads => true;
        public void Emit(DiagnosticEvent diagnosticEvent) => target.Add(diagnosticEvent);
    }

    private sealed class StubPromptProvider(string text) : IPromptProvider
    {
        public string LoadPrompt(string relativeOrAbsolutePath) => text;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
