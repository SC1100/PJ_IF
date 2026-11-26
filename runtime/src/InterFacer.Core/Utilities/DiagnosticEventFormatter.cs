using InterFacer.Core.Models;

namespace InterFacer.Core.Utilities;

/// <summary>
/// DiagnosticEvent를 인스펙터 콘솔 화면과 실시간 텍스트 로그(.log) 파일에
/// 동일한 가독성 포맷으로 렌더링합니다.
/// </summary>
public static class DiagnosticEventFormatter
{
    public static IReadOnlyList<string> FormatLines(DiagnosticEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);

        var lines = new List<string>();
        var timeText = ev.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
        var turnTag = ev.TurnNumber.HasValue ? $"[Turn {ev.TurnNumber.Value}] " : string.Empty;
        var stageTag = string.IsNullOrWhiteSpace(ev.Stage) ? string.Empty : $"[{ev.Stage}] ";

        if (string.Equals(ev.EventType, "UserInputReceived", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(new string('-', 64));
        }
        else if (string.Equals(ev.EventType, "SessionEnded", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(new string('=', 64));
        }

        lines.Add($"[{timeText}] {turnTag}{stageTag}{ev.EventType} — {ev.Summary}");

        if (ev.Metrics is { Count: > 0 })
        {
            foreach (var kvp in ev.Metrics)
            {
                lines.Add($"    {kvp.Key}: {kvp.Value}");
            }
        }

        if (!string.IsNullOrWhiteSpace(ev.DetailText))
        {
            var normalized = ev.DetailText.Replace("\r\n", "\n").TrimEnd();
            foreach (var detailLine in normalized.Split('\n'))
            {
                lines.Add($"    | {detailLine}");
            }
        }

        if (string.Equals(ev.EventType, "SessionEnded", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(new string('=', 64));
        }

        return lines;
    }

    public static string TruncatePreview(string? text, int maxLength = 240)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var singleLine = text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
        return singleLine.Length <= maxLength
            ? singleLine
            : singleLine[..maxLength] + "...";
    }
}
