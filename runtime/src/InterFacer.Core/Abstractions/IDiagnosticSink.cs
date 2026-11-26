using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

public interface IDiagnosticSink
{
    string? JsonlFilePath { get; }
    string? ReadableLogFilePath { get; }
    bool LogFullLlmPayloads { get; }
    void Emit(DiagnosticEvent diagnosticEvent);
}

public sealed class NullDiagnosticSink : IDiagnosticSink
{
    public static NullDiagnosticSink Instance { get; } = new();

    private NullDiagnosticSink()
    {
    }

    public string? JsonlFilePath => null;
    public string? ReadableLogFilePath => null;
    public bool LogFullLlmPayloads => false;
    public void Emit(DiagnosticEvent diagnosticEvent)
    {
    }
}
