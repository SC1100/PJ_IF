using InterFacer.Api.Services;

namespace InterFacer.Api.Endpoints;

public static class HealthEndpoints
{
    public static RouteGroupBuilder MapHealthEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/health", (WebConsultationService service) =>
            Results.Ok(service.GetHealth()))
            .WithName("GetHealth");

        return api;
    }
}
