using InterFacer.Api.Contracts;
using InterFacer.Api.Services;

namespace InterFacer.Api.Endpoints;

public static class SessionEndpoints
{
    public static RouteGroupBuilder MapSessionEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/sessions", async (WebConsultationService service, CancellationToken ct) =>
        {
            var created = await service.CreateSessionAsync(ct);
            return Results.Created($"/api/sessions/{created.SessionId}", created);
        }).WithName("CreateSession");

        api.MapGet("/sessions", async (int? limit, WebConsultationService service, CancellationToken ct) =>
        {
            var sessions = await service.ListSessionsAsync(limit, ct);
            return Results.Ok(sessions);
        }).WithName("ListSessions");

        api.MapGet("/sessions/{sessionId}", async (string sessionId, WebConsultationService service, CancellationToken ct) =>
        {
            var detail = await service.GetSessionAsync(sessionId, ct);
            return detail is null
                ? Results.NotFound(new ApiErrorDto("SESSION_NOT_FOUND", $"세션을 찾을 수 없습니다: '{sessionId}'"))
                : Results.Ok(detail);
        }).WithName("GetSessionDetail");

        api.MapDelete("/sessions/{sessionId}", async (string sessionId, WebConsultationService service, CancellationToken ct) =>
        {
            var deleted = await service.DeleteSessionAsync(sessionId, ct);
            return deleted
                ? Results.NoContent()
                : Results.NotFound(new ApiErrorDto("SESSION_NOT_FOUND", $"세션을 찾을 수 없습니다: '{sessionId}'"));
        }).WithName("DeleteSession");

        return api;
    }
}
