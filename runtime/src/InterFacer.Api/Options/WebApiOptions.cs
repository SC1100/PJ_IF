namespace InterFacer.Api.Options;

public sealed class WebApiOptions
{
    public const string SectionName = "WebApi";

    public List<string> AllowedOrigins { get; set; } = new()
    {
        "http://localhost:5173",
        "http://127.0.0.1:5173"
    };

    public int DefaultSessionListLimit { get; set; } = 20;
    public int MaxSessionListLimit { get; set; } = 100;
    public int MaxMessageLength { get; set; } = 4000;
    public int TurnTimeoutSeconds { get; set; } = 180;
    public bool ExposeDetailedErrors { get; set; }
    public string StaticFilesRoot { get; set; } = string.Empty;
}
