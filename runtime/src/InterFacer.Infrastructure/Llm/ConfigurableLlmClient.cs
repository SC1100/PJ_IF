using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Llm;

/// <summary>
/// OpenAI 호환 /chat/completions 규격 기반의 설정 주입형 LLM 클라이언트.
/// Stage별 Override 딥 머지, 코어 프로토콜 키 보호, ENV: API 키 해석,
/// &lt;think&gt;/코드펜스 정제, 구조화 JSON 자동 보정 재시도(Repair Retry) 및 실시간 진단 이벤트 기록을 수행합니다.
/// </summary>
public sealed class ConfigurableLlmClient : ILlmClient, IDisposable
{
    private static readonly HashSet<string> AlwaysProtectedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "model",
        "messages",
        "stream"
    };

    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions StructuredJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly InterFacerSettings _settings;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<string, string?> _envVarGetter;
    private readonly IDiagnosticSink _diagnosticSink;

    public ConfigurableLlmClient(
        InterFacerSettings settings,
        HttpClient? httpClient = null,
        Func<string, string?>? envVarGetter = null,
        IDiagnosticSink? diagnosticSink = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _envVarGetter = envVarGetter ?? Environment.GetEnvironmentVariable;
        _diagnosticSink = diagnosticSink ?? NullDiagnosticSink.Instance;

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var timeoutSeconds = Math.Max(1, _settings.Llm.Default.TimeoutSeconds);
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(timeoutSeconds)
            };
            _ownsHttpClient = true;
        }
    }

    public async Task<LlmCompletionResult> CompleteAsync(
        LlmCompletionRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var profile = _settings.Llm.ResolveEffectiveProfile(request.StageRole);
        if (string.IsNullOrWhiteSpace(profile.BaseUrl))
        {
            throw new InvalidOperationException("Llm.Default.BaseUrl 설정이 비어 있습니다.");
        }

        if (string.IsNullOrWhiteSpace(profile.ModelName))
        {
            throw new InvalidOperationException("Llm.Default.ModelName 설정이 비어 있습니다.");
        }

        var endpointUri = BuildChatCompletionsUri(profile.BaseUrl);
        var resolvedApiKey = ResolveApiKey(profile.ApiKey, _envVarGetter);
        var payload = BuildRequestPayload(profile, request.Messages, request.RequireJsonObject);
        var payloadJson = payload.ToJsonString(RequestJsonOptions);

        var requestMetrics = new Dictionary<string, string>
        {
            ["StageRole"] = request.StageRole.ToString(),
            ["Model"] = profile.ModelName,
            ["Endpoint"] = endpointUri.ToString(),
            ["MessageCount"] = request.Messages.Count.ToString(),
            ["RequireJsonObject"] = request.RequireJsonObject ? "true" : "false",
            ["PayloadBytes"] = Encoding.UTF8.GetByteCount(payloadJson).ToString()
        };

        var paramSummary = FormatAdditionalParametersSummary(profile.AdditionalParameters);
        if (!string.IsNullOrWhiteSpace(paramSummary))
        {
            requestMetrics["Parameters"] = paramSummary;
        }

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = request.SessionId ?? string.Empty,
            TurnNumber = request.TurnNumber,
            Stage = "LLM",
            EventType = "LlmRequestSent",
            Severity = DiagnosticSeverity.Step,
            Summary = $"API 요청 전송 ({request.StageRole}, {profile.ModelName})",
            Metrics = requestMetrics,
            RawPayloadJson = _diagnosticSink.LogFullLlmPayloads ? payloadJson : null
        });

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(resolvedApiKey))
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolvedApiKey);
        }

        var stopwatch = Stopwatch.StartNew();
        using var httpResponse = await _httpClient.SendAsync(httpRequest, ct);
        var responseBody = await httpResponse.Content.ReadAsStringAsync(ct);
        stopwatch.Stop();

        if (!httpResponse.IsSuccessStatusCode)
        {
            var preview = responseBody.Length > 500
                ? responseBody[..500] + "..."
                : responseBody;

            _diagnosticSink.Emit(new DiagnosticEvent
            {
                SessionId = request.SessionId ?? string.Empty,
                TurnNumber = request.TurnNumber,
                Stage = "LLM",
                EventType = "LlmHttpError",
                Severity = DiagnosticSeverity.Error,
                Summary = $"API HTTP 오류 ({(int)httpResponse.StatusCode} {httpResponse.ReasonPhrase}, {stopwatch.ElapsedMilliseconds}ms)",
                Metrics = new Dictionary<string, string>
                {
                    ["Endpoint"] = endpointUri.ToString(),
                    ["ElapsedMs"] = $"{stopwatch.ElapsedMilliseconds}ms"
                },
                DetailText = preview,
                RawPayloadJson = _diagnosticSink.LogFullLlmPayloads ? responseBody : null
            });

            throw new HttpRequestException(
                $"LLM API 호출 실패 (HTTP {(int)httpResponse.StatusCode} {httpResponse.ReasonPhrase}, URL: {endpointUri}): {preview}",
                null,
                httpResponse.StatusCode);
        }

        var (rawContent, providerReasoning, promptTokens, completionTokens) = ParseCompletionResponse(responseBody);
        var sanitized = LlmOutputSanitizer.Sanitize(rawContent, extractJsonObject: request.RequireJsonObject);
        var combinedThinking = CombineThinking(providerReasoning, sanitized.ExtractedThinking);

        var totalTokens = promptTokens.HasValue && completionTokens.HasValue
            ? (promptTokens.Value + completionTokens.Value).ToString()
            : "-";

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = request.SessionId ?? string.Empty,
            TurnNumber = request.TurnNumber,
            Stage = "LLM",
            EventType = "LlmResponseReceived",
            Severity = DiagnosticSeverity.Metric,
            Summary = $"API 응답 수신 ({stopwatch.ElapsedMilliseconds}ms, in={promptTokens?.ToString() ?? "-"} / out={completionTokens?.ToString() ?? "-"})",
            Metrics = new Dictionary<string, string>
            {
                ["StageRole"] = request.StageRole.ToString(),
                ["Model"] = profile.ModelName,
                ["ElapsedMs"] = $"{stopwatch.ElapsedMilliseconds}ms",
                ["PromptTokens"] = promptTokens?.ToString() ?? "-",
                ["CompletionTokens"] = completionTokens?.ToString() ?? "-",
                ["TotalTokens"] = totalTokens,
                ["RawChars"] = rawContent.Length.ToString(),
                ["ThinkingChars"] = (combinedThinking?.Length ?? 0).ToString()
            },
            DetailText = string.IsNullOrWhiteSpace(combinedThinking)
                ? null
                : $"[Model Thinking]\n{combinedThinking}",
            RawPayloadJson = _diagnosticSink.LogFullLlmPayloads ? responseBody : null
        });

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = request.SessionId ?? string.Empty,
            TurnNumber = request.TurnNumber,
            Stage = "Sanitizer",
            EventType = "OutputSanitized",
            Severity = DiagnosticSeverity.Step,
            Summary = $"출력 정제 완료 (원문 {rawContent.Length}자 -> 정제 {sanitized.CleanedContent.Length}자)",
            Metrics = new Dictionary<string, string>
            {
                ["ExtractJsonMode"] = request.RequireJsonObject ? "true" : "false",
                ["HasThinking"] = !string.IsNullOrWhiteSpace(combinedThinking) ? "true" : "false",
                ["CleanedPreview"] = DiagnosticEventFormatter.TruncatePreview(sanitized.CleanedContent, 160)
            }
        });

        return new LlmCompletionResult
        {
            RawContent = rawContent,
            CleanedContent = sanitized.CleanedContent,
            ExtractedThinking = combinedThinking,
            ElapsedMs = stopwatch.ElapsedMilliseconds,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            RepairAttemptsUsed = 0
        };
    }

    public async Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(
        LlmCompletionRequest request,
        Func<T, string?>? customValidator = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var maxRetries = Math.Max(0, request.MaxRepairRetries ?? _settings.Engine.MaxJsonRetryCount);
        var conversation = new List<LlmChatMessage>(request.Messages);
        var lastRawOutput = string.Empty;
        var lastValidationError = string.Empty;

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            var attemptRequest = new LlmCompletionRequest
            {
                StageRole = request.StageRole,
                Messages = conversation,
                RequireJsonObject = true,
                MaxRepairRetries = 0,
                SessionId = request.SessionId,
                TurnNumber = request.TurnNumber
            };

            var completion = await CompleteAsync(attemptRequest, ct);
            lastRawOutput = completion.RawContent;

            if (TryDeserializeAndValidate(completion.CleanedContent, customValidator, out var parsed, out var error))
            {
                return (parsed!, completion with { RepairAttemptsUsed = attempt });
            }

            lastValidationError = error!;

            if (attempt < maxRetries)
            {
                _diagnosticSink.Emit(new DiagnosticEvent
                {
                    SessionId = request.SessionId ?? string.Empty,
                    TurnNumber = request.TurnNumber,
                    Stage = "LLM",
                    EventType = "LlmRepairRetry",
                    Severity = DiagnosticSeverity.Warning,
                    Summary = $"JSON 검증 실패 — 보정 재요청 수행 ({attempt + 1}/{maxRetries})",
                    Metrics = new Dictionary<string, string>
                    {
                        ["Attempt"] = $"{attempt + 1}/{maxRetries}",
                        ["ValidationError"] = lastValidationError
                    },
                    DetailText = DiagnosticEventFormatter.TruncatePreview(completion.RawContent, 240)
                });

                conversation.Add(LlmChatMessage.Assistant(
                    string.IsNullOrWhiteSpace(completion.RawContent) ? "{}" : completion.RawContent));

                conversation.Add(LlmChatMessage.User(
                    $"직전 응답의 JSON 검증에 실패했습니다.\n오류 원인: {lastValidationError}\n" +
                    "마크다운 코드블록이나 추가 설명 없이, 요구된 스키마에 맞는 순수 JSON 객체 하나만 다시 출력해 주세요."));
            }
        }

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = request.SessionId ?? string.Empty,
            TurnNumber = request.TurnNumber,
            Stage = "LLM",
            EventType = "LlmStructuredOutputFailed",
            Severity = DiagnosticSeverity.Error,
            Summary = $"구조화 JSON 복구 최종 실패 (총 {maxRetries + 1}회 시도)",
            Metrics = new Dictionary<string, string>
            {
                ["Attempts"] = (maxRetries + 1).ToString(),
                ["LastError"] = lastValidationError
            },
            DetailText = DiagnosticEventFormatter.TruncatePreview(lastRawOutput, 300)
        });

        throw new LlmStructuredOutputException(
            $"구조화 JSON 응답 복구에 실패했습니다 (시도 횟수: {maxRetries + 1}회). 마지막 오류: {lastValidationError}",
            lastRawOutput,
            lastValidationError,
            maxRetries + 1);
    }

    public static Uri BuildChatCompletionsUri(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ArgumentException("BaseUrl이 비어 있습니다.", nameof(baseUrl));
        }

        var trimmed = baseUrl.Trim().TrimEnd('/');
        const string suffix = "/chat/completions";

        var normalized = trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + suffix;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new UriFormatException($"유효한 http/https 엔드포인트 URL이 아닙니다: '{baseUrl}'");
        }

        return uri;
    }

    public static string? ResolveApiKey(string? configuredApiKey, Func<string, string?>? envVarGetter = null)
    {
        if (string.IsNullOrWhiteSpace(configuredApiKey))
        {
            return null;
        }

        var trimmed = configuredApiKey.Trim();
        if (trimmed.StartsWith("ENV:", StringComparison.OrdinalIgnoreCase))
        {
            var envVarName = trimmed[4..].Trim();
            if (string.IsNullOrWhiteSpace(envVarName))
            {
                throw new InvalidOperationException("ApiKey의 'ENV:' 접두어 뒤에 환경변수 이름이 지정되지 않았습니다.");
            }

            var getter = envVarGetter ?? Environment.GetEnvironmentVariable;
            var value = getter(envVarName);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException(
                    $"Llm.Default.ApiKey에 지정된 환경변수 '{envVarName}'가 비어 있거나 설정되지 않았습니다.");
            }

            return value.Trim();
        }

        return trimmed;
    }

    public static JsonObject BuildRequestPayload(
        ResolvedLlmProfile profile,
        IReadOnlyList<LlmChatMessage> messages,
        bool requireJsonObject)
    {
        var payload = new JsonObject
        {
            ["model"] = profile.ModelName
        };

        var messageArray = new JsonArray();
        foreach (var message in messages)
        {
            messageArray.Add(new JsonObject
            {
                ["role"] = message.Role,
                ["content"] = message.Content
            });
        }

        payload["messages"] = messageArray;
        payload["stream"] = false;

        if (requireJsonObject)
        {
            payload["response_format"] = new JsonObject
            {
                ["type"] = "json_object"
            };
        }

        foreach (var kvp in profile.AdditionalParameters)
        {
            if (AlwaysProtectedKeys.Contains(kvp.Key))
            {
                continue;
            }

            if (requireJsonObject && string.Equals(kvp.Key, "response_format", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            payload[kvp.Key] = JsonNode.Parse(kvp.Value.GetRawText());
        }

        return payload;
    }

    private static string FormatAdditionalParametersSummary(IReadOnlyDictionary<string, JsonElement> parameters)
    {
        if (parameters.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(", ", parameters
            .Where(kvp => !AlwaysProtectedKeys.Contains(kvp.Key))
            .Select(kvp => $"{kvp.Key}={kvp.Value.GetRawText()}"));
    }

    private static bool TryDeserializeAndValidate<T>(
        string cleanedJson,
        Func<T, string?>? customValidator,
        out T? parsed,
        out string? error)
    {
        parsed = default;

        if (string.IsNullOrWhiteSpace(cleanedJson))
        {
            error = "응답 본문이 비어 있습니다.";
            return false;
        }

        try
        {
            parsed = JsonSerializer.Deserialize<T>(cleanedJson, StructuredJsonOptions);
        }
        catch (JsonException ex)
        {
            error = $"JSON 파싱 오류: {ex.Message}";
            return false;
        }

        if (parsed is null)
        {
            error = "JSON 역직렬화 결과가 null입니다.";
            return false;
        }

        if (customValidator is not null)
        {
            var validationError = customValidator(parsed);
            if (!string.IsNullOrWhiteSpace(validationError))
            {
                error = $"스키마 검증 오류: {validationError}";
                return false;
            }
        }

        error = null;
        return true;
    }

    private static (string RawContent, string? Reasoning, int? PromptTokens, int? CompletionTokens)
        ParseCompletionResponse(string responseBody)
    {
        using var document = JsonDocument.Parse(responseBody);
        var root = document.RootElement;

        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            throw new InvalidDataException("LLM 응답 JSON에 유효한 'choices' 배열이 없습니다.");
        }

        var firstChoice = choices[0];
        if (!firstChoice.TryGetProperty("message", out var messageElement) ||
            messageElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("LLM 응답 JSON에 'choices[0].message' 객체가 없습니다.");
        }

        var rawContent = ExtractMessageText(messageElement);
        string? reasoning = null;

        if (messageElement.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
        {
            reasoning = rc.GetString();
        }
        else if (messageElement.TryGetProperty("reasoning", out var r) && r.ValueKind == JsonValueKind.String)
        {
            reasoning = r.GetString();
        }

        int? promptTokens = null;
        int? completionTokens = null;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var ptVal))
            {
                promptTokens = ptVal;
            }

            if (usage.TryGetProperty("completion_tokens", out var ct) && ct.TryGetInt32(out var ctVal))
            {
                completionTokens = ctVal;
            }
        }

        return (rawContent, reasoning, promptTokens, completionTokens);
    }

    private static string ExtractMessageText(JsonElement messageElement)
    {
        if (!messageElement.TryGetProperty("content", out var contentElement))
        {
            return string.Empty;
        }

        if (contentElement.ValueKind == JsonValueKind.String)
        {
            return contentElement.GetString() ?? string.Empty;
        }

        if (contentElement.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in contentElement.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object &&
                    part.TryGetProperty("text", out var textPart) &&
                    textPart.ValueKind == JsonValueKind.String)
                {
                    sb.Append(textPart.GetString());
                }
            }

            return sb.ToString();
        }

        return string.Empty;
    }

    private static string? CombineThinking(string? providerReasoning, string? inlineThinking)
    {
        var hasProvider = !string.IsNullOrWhiteSpace(providerReasoning);
        var hasInline = !string.IsNullOrWhiteSpace(inlineThinking);

        if (hasProvider && hasInline)
        {
            return $"{providerReasoning!.Trim()}\n\n{inlineThinking!.Trim()}";
        }

        if (hasProvider)
        {
            return providerReasoning!.Trim();
        }

        return hasInline ? inlineThinking!.Trim() : null;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
