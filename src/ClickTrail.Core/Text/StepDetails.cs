using System.Globalization;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Text;

/// <summary>
/// The "Additional details" of one step — shown directly under its screenshot in the review, Markdown and MHTML, so
/// all three always list the same facts in the same order. Values are captured text (untrusted): each output escapes
/// them for its own format. Notes (text-only steps) have no details.
/// </summary>
public static class StepDetails
{
    public static IReadOnlyList<(string Label, string Value)> For(RecordedStep s, DateTimeOffset sessionStart)
    {
        var list = new List<(string, string)>();
        if (s.IsNote) return list;
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) list.Add((label, value));
        }
        var inv = CultureInfo.InvariantCulture;

        Add("Time", FormatTime(s.Timestamp, sessionStart));
        Add("Application", s.ApplicationName);
        Add("Page", s.PageAddress);
        Add("Version", s.ProgramVersion);
        Add("Process", s.ProcessName is null ? null : s.ProcessName + (s.ProcessId is { } pid ? $" (PID {pid.ToString(inv)})" : ""));
        if (!string.Equals(s.WindowTitle, s.ApplicationName, StringComparison.Ordinal)) Add("Window", s.WindowTitle);
        if (s.TargetName is not null || s.TargetControlType is not null)
        {
            var element = s.TargetName is null ? "(no name)" : "“" + s.TargetName + "”";
            Add("UI element", s.TargetControlType is null ? element : element + " (" + s.TargetControlType + ")");
        }
        Add("Path", s.TargetPath);
        Add("State", s.TargetState);
        Add("Keys", s.KeyChord);
        if (s.Action == ActionKind.Drag && s.Pointer is { } from && s.DragEndPoint is { } to)
        {
            Add("Drag", $"from {from.X.ToString(inv)}, {from.Y.ToString(inv)} to {to.X.ToString(inv)}, {to.Y.ToString(inv)}"
                        + (s.DropTargetName is null ? "" : " (onto “" + s.DropTargetName + "”)"));
        }
        else if (s.Pointer is { } p)
        {
            Add("Pointer", $"{p.X.ToString(inv)}, {p.Y.ToString(inv)}");
        }
        if (s.TargetBounds is { } b) Add("Element bounds", $"{b.X.ToString(inv)}, {b.Y.ToString(inv)}, {b.Width.ToString(inv)} × {b.Height.ToString(inv)}");
        if (s.CommentRegion is { } r) Add("Highlighted area", $"{r.X.ToString(inv)}, {r.Y.ToString(inv)}, {r.Width.ToString(inv)} × {r.Height.ToString(inv)}");
        if (s.RedactedAreas > 0)
            Add("Redacted areas", s.RedactedAreas.ToString(inv) + (string.IsNullOrEmpty(s.HiddenWhat) ? "" : " (" + s.HiddenWhat + ")"));
        Add("Recorder note", s.InspectionNote);
        return list;
    }

    /// <summary>Time of day in the session's offset; the date is added when it differs from the start date.</summary>
    public static string FormatTime(DateTimeOffset t, DateTimeOffset start)
    {
        var local = t.ToOffset(start.Offset);
        var inv = CultureInfo.InvariantCulture;
        return local.Date == start.Date ? local.ToString("HH:mm:ss", inv) : local.ToString("yyyy-MM-dd HH:mm:ss", inv);
    }

    /// <summary>"Started …, duration …, Windows …" — the recording-level facts shown at the top of every output.</summary>
    public static IReadOnlyList<(string Label, string Value)> ForRecording(RecordingSession session)
    {
        var inv = CultureInfo.InvariantCulture;
        var d = session.Duration < TimeSpan.Zero ? TimeSpan.Zero : session.Duration;
        var list = new List<(string, string)>
        {
            ("Started", session.StartedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", inv)),
            ("Duration", $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}"),
        };
        if (!string.IsNullOrWhiteSpace(session.OperatingSystem)) list.Add(("Operating system", session.OperatingSystem));
        return list;
    }
}
