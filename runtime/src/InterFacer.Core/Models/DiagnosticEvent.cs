namespace InterFacer.Core.Models;

public enum DiagnosticSeverity
{
    Info = 0,
    Step = 1,
    Metric = 2,
    Warning = 3,
    Error = 4
}

/// <summary>
/// 파이프라인 각 단계의 처리 과정, 성능 지표, 추론 내용, 페이로드를 기록하는 진단 이벤트.
/// JsonlDiagnosticSink를 통해 실시간 .jsonl / .log 파일에 동시 기록되고 Inspector 창에 표시됩니다.
/// </summary>
public sealed record DiagnosticEvent
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public string SessionId { get; init; } = string.Empty;
    public int? TurnNumber { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public DiagnosticSeverity Severity { get; init; } = DiagnosticSeverity.Info;
    public string Summary { get; init; } = string.Empty;
    public Dictionary<string, string>? Metrics { get; init; }
    public string? DetailText { get; init; }
    public string? RawPayloadJson { get; init; }
}
