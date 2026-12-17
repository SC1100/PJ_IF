using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using InterFacer.Api.Contracts;
using InterFacer.Api.Endpoints;
using InterFacer.Api.Options;
using InterFacer.Api.Services;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Config;
using InterFacer.Infrastructure.Diagnostics;
using InterFacer.Infrastructure.Llm;
using InterFacer.Infrastructure.Prompts;
using InterFacer.Infrastructure.Storage.Json;
using Microsoft.Extensions.FileProviders;

namespace InterFacer.Api.Bootstrap;

public static class ApiBootstrapExtensions
{
    public static (InterFacerSettings Settings, WebApiOptions WebApiOptions, WorkspacePathResolver PathResolver)
        AddInterFacerWebServices(
            this IServiceCollection services,
            IConfiguration configuration,
            InterFacerSettings? settingsOverride = null,
            WebApiOptions? webApiOptionsOverride = null)
    {
        var pathResolver = new WorkspacePathResolver();
        InterFacerSettings settings;
        WebApiOptions webApiOptions;

        if (settingsOverride is not null)
        {
            settings = settingsOverride;
            webApiOptions = webApiOptionsOverride ?? new WebApiOptions();
        }
        else
        {
            var explicitConfigPath = configuration["InterFacerConfigPath"];
            var loadedConfig = JsonAppSettingsLoader.Load(explicitConfigPath, pathResolver);
            settings = loadedConfig.Settings;
            webApiOptions = webApiOptionsOverride ?? LoadWebApiOptions(loadedConfig.PrimaryConfigPath, loadedConfig.LocalOverridePath);
        }

        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        });

        services.AddCors(options =>
        {
            options.AddPolicy("InterFacerWeb", policy =>
            {
                if (webApiOptions.AllowedOrigins.Count > 0)
                {
                    policy.WithOrigins(webApiOptions.AllowedOrigins.ToArray())
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                }
            });
        });

        // Singleton 무상태/공유 인프라 등록 (TurnOrchestrator는 절대 Singleton 금지 -> Per-Turn 생성)
        services.AddSingleton(pathResolver);
        services.AddSingleton(settings);
        services.AddSingleton(webApiOptions);

        services.AddSingleton<IDiagnosticSink>(_ =>
            settings.Diagnostics.Enabled
                ? new JsonlDiagnosticSink(settings.Diagnostics, pathResolver)
                : NullDiagnosticSink.Instance);

        services.AddSingleton<IPromptProvider, FilePromptProvider>();
        services.AddSingleton<IPolicyRepository>(sp =>
            new JsonPolicyRepository(sp.GetRequiredService<InterFacerSettings>().Storage, sp.GetRequiredService<WorkspacePathResolver>()));
        services.AddSingleton<ISessionRepository>(sp =>
            new JsonSessionRepository(sp.GetRequiredService<InterFacerSettings>().Storage, sp.GetRequiredService<WorkspacePathResolver>()));
        services.AddSingleton<IContractCatalogMatcher, ContractCatalogMatcher>();
        services.AddSingleton<PromptBlockComposer>();
        services.AddSingleton<ResponseGuardrail>();
        services.AddSingleton<ILlmClient>(sp =>
            new ConfigurableLlmClient(
                sp.GetRequiredService<InterFacerSettings>(),
                diagnosticSink: sp.GetRequiredService<IDiagnosticSink>()));

        services.AddSingleton<SessionExecutionLock>();
        services.AddSingleton<TurnDtoMapper>();
        services.AddSingleton<WebConsultationService>();

        return (settings, webApiOptions, pathResolver);
    }

    public static WebApplication UseInterFacerWebPipeline(
        this WebApplication app,
        WebApiOptions webApiOptions,
        WorkspacePathResolver pathResolver)
    {
        app.UseExceptionHandler(errorApp =>
        {
            errorApp.Run(async context =>
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json; charset=utf-8";
                var error = new ApiErrorDto("INTERNAL_ERROR", "요청 처리 중 서버 내부 오류가 발생했습니다.");
                await context.Response.WriteAsJsonAsync(error);
            });
        });

        app.UseCors("InterFacerWeb");

        var api = app.MapGroup("/api");
        api.MapHealthEndpoints();
        api.MapContractEndpoints();
        api.MapSessionEndpoints();
        api.MapTurnEndpoints();

        if (!string.IsNullOrWhiteSpace(webApiOptions.StaticFilesRoot))
        {
            var staticRoot = pathResolver.ResolvePath(webApiOptions.StaticFilesRoot);
            if (Directory.Exists(staticRoot))
            {
                var provider = new PhysicalFileProvider(staticRoot);
                app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
                app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
                app.MapFallback(async context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        return;
                    }

                    var indexPath = Path.Combine(staticRoot, "index.html");
                    if (File.Exists(indexPath))
                    {
                        context.Response.ContentType = "text/html; charset=utf-8";
                        await context.Response.SendFileAsync(indexPath);
                    }
                    else
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                    }
                });
            }
        }

        return app;
    }

    private static WebApiOptions LoadWebApiOptions(string primaryConfigPath, string? localOverridePath)
    {
        var docOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        var serializerOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        var root = JsonNode.Parse(File.ReadAllText(primaryConfigPath), documentOptions: docOptions) as JsonObject
            ?? new JsonObject();

        if (!string.IsNullOrWhiteSpace(localOverridePath) && File.Exists(localOverridePath))
        {
            var localNode = JsonNode.Parse(File.ReadAllText(localOverridePath), documentOptions: docOptions) as JsonObject;
            if (localNode is not null)
            {
                JsonDeepMerger.MergeInto(root, localNode);
            }
        }

        var section = root[WebApiOptions.SectionName];
        return section?.Deserialize<WebApiOptions>(serializerOptions) ?? new WebApiOptions();
    }
}
