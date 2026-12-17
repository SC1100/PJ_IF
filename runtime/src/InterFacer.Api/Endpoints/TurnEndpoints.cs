using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using InterFacer.Api.Contracts;
using InterFacer.Api.Options;
using InterFacer.Api.Services;
using InterFacer.Core.Models;

namespace InterFacer.Api.Endpoints;

public static class TurnEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static RouteGroupBuilder MapTurnEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/sessions/{sessionId}/turns", async (
            string sessionId,
            SendTurnRequestDto request,
            WebConsultationService service,
            WebApiOptions webApiOptions,
            CancellationToken ct) =>
        {
            try
            {
                var result = await service.ProcessTurnAsync(sessionId, request.Message, progress: null, ct);
                return Results.Ok(result);
            }
            catch (ApiBusinessException ex)
            {
                return Results.Json(new ApiErrorDto(ex.ErrorCode, ex.Message), statusCode: ex.StatusCode);
            }
            catch (Exception ex)
            {
                var (statusCode, error) = MapRuntimeException(ex, webApiOptions.ExposeDetailedErrors);
                return Results.Json(error, statusCode: statusCode);
            }
        }).WithName("SendTurn");

        api.MapPost("/sessions/{sessionId}/turns/stream", async (
            string sessionId,
            SendTurnRequestDto request,
            HttpContext httpContext,
            WebConsultationService service,
            WebApiOptions webApiOptions,
            CancellationToken ct) =>
        {
            var response = httpContext.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.Headers.ContentType = "text/event-stream; charset=utf-8";
            response.Headers.CacheControl = "no-cache";
            response.Headers["X-Accel-Buffering"] = "no";

            var stopwatch = Stopwatch.StartNew();
            var progressChannel = Channel.CreateUnbounded<SseProgressEventDto>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });

            var progress = new ChannelProgress(progressChannel.Writer, stopwatch);

            // 초기 연결 확인용 진행 상태 즉시 flush
            progress.Report("상담 요청 접수 중");

            var writerTask = Task.Run(async () =>
            {
                await foreach (var evt in progressChannel.Reader.ReadAllAsync(ct))
                {
                    await WriteSseEventAsync(response, "progress", evt, ct);
                }
            }, ct);

            TurnResultDto? turnResult = null;
            ApiErrorDto? errorDto = null;

            try
            {
                turnResult = await service.ProcessTurnAsync(sessionId, request.Message, progress, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // 클라이언트가 스트림을 중단한 경우 정상 종료
            }
            catch (ApiBusinessException ex)
            {
                errorDto = new ApiErrorDto(ex.ErrorCode, ex.Message);
            }
            catch (Exception ex)
            {
                var (_, mapped) = MapRuntimeException(ex, webApiOptions.ExposeDetailedErrors);
                errorDto = mapped;
            }
            finally
            {
                progressChannel.Writer.TryComplete();
            }

            try
            {
                await writerTask;
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (errorDto is not null)
            {
                await WriteSseEventAsync(response, "error", errorDto, ct);
            }
            else if (turnResult is not null)
            {
                await WriteSseEventAsync(response, "result", turnResult, ct);
            }
        }).WithName("SendTurnStream");

        return api;
    }

    private static async Task WriteSseEventAsync<T>(
        HttpResponse response,
        string eventName,
        T payload,
        CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, SseJsonOptions);
        await response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }

    private static (int StatusCode, ApiErrorDto Error) MapRuntimeException(Exception ex, bool exposeDetails)
    {
        return ex switch
        {
            OperationCanceledException or TimeoutException => (
                StatusCodes.Status504GatewayTimeout,
                new ApiErrorDto("LLM_TIMEOUT", "응답 생성 시간이 초과되었습니다. 잠시 후 다시 시도해 주세요.")),
            HttpRequestException => (
                StatusCodes.Status502BadGateway,
                new ApiErrorDto("LLM_CONNECTION_ERROR", exposeDetails
                    ? $"LLM 서버 연결 오류: {ex.Message}"
                    : "AI 모델 서버에 연결하지 못했습니다. 설정과 서버 상태를 확인해 주세요.")),
            LlmStructuredOutputException => (
                StatusCodes.Status502BadGateway,
                new ApiErrorDto("LLM_OUTPUT_INVALID", "AI 응답 형식을 해석하는 중 일시적인 오류가 발생했습니다. 다시 시도해 주세요.")),
            FileNotFoundException => (
                StatusCodes.Status500InternalServerError,
                new ApiErrorDto("RESOURCE_NOT_FOUND", exposeDetails
                    ? $"필요한 데이터/프롬프트 파일을 찾을 수 없습니다: {ex.Message}"
                    : "서버의 프롬프트 또는 약관 데이터 파일을 찾을 수 없습니다.")),
            _ => (
                StatusCodes.Status500InternalServerError,
                new ApiErrorDto("INTERNAL_ERROR", exposeDetails
                    ? ex.Message
                    : "상담 처리 중 예기치 않은 오류가 발생했습니다."))
        };
    }

    private sealed class ChannelProgress : IProgress<string>
    {
        private readonly ChannelWriter<SseProgressEventDto> _writer;
        private readonly Stopwatch _stopwatch;

        public ChannelProgress(ChannelWriter<SseProgressEventDto> writer, Stopwatch stopwatch)
        {
            _writer = writer;
            _stopwatch = stopwatch;
        }

        public void Report(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            _writer.TryWrite(new SseProgressEventDto(value.Trim(), _stopwatch.ElapsedMilliseconds));
        }
    }
}
