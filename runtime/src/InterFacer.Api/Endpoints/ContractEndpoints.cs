using InterFacer.Api.Services;

namespace InterFacer.Api.Endpoints;

public static class ContractEndpoints
{
    public static RouteGroupBuilder MapContractEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/contracts", (WebConsultationService service) =>
            Results.Ok(service.GetContracts()))
            .WithName("GetContracts");

        return api;
    }
}
