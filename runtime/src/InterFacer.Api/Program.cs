using InterFacer.Api.Bootstrap;

var builder = WebApplication.CreateBuilder(args);
var (_, webApiOptions, pathResolver) = builder.Services.AddInterFacerWebServices(builder.Configuration);

var app = builder.Build();
app.UseInterFacerWebPipeline(webApiOptions, pathResolver);
app.Run();

public partial class Program;
