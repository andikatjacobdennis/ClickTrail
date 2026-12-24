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
    /// <param name="words">The fixed words of the guide's language; English when not given.</param>
    public static IReadOnlyList<(string Label, string Value)> For(RecordedStep s, DateTimeOffset sessionStart, GuideWords? words = null)
    {
        var list = new List<(string, string)>();
        if (s.IsNote) return list;
        string T(string english) => words is null ? english : words[english];
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) list.Add((T(label), value));
        }
        var inv = CultureInfo.InvariantCulture;

        Add("Time", FormatTime(s.Timestamp, sessionStart));
        Add("Application", s.ApplicationName);
        Add("Page", s.PageAddress);
        Add("Transaction", s.Transaction);
        Add("Version", s.ProgramVersion);
        Add("Process", s.ProcessName is null ? null : s.ProcessName + (s.ProcessId is { } pid ? $" (PID {pid.ToString(inv)})" : ""));
        if (!string.Equals(s.WindowTitle, s.ApplicationName, StringComparison.Ordinal)) Add("Window", s.WindowTitle);
        if (s.TargetName is not null || s.TargetControlType is not null)
        {
            var element = s.TargetName is null ? T("(no name)") : Quoted(s.TargetName);
            Add("UI element", s.TargetControlType is null ? element : element + " (" + T(s.TargetControlType) + ")");
        }
        Add("Element id", s.TargetId);
        Add("Path", s.TargetPath is { } path && StepText.Around(path) is { } around ? T("in {0}").Replace("{0}", Quoted(around), StringComparison.Ordinal) : s.TargetPath);
        Add("State", s.TargetState is null ? null : T(s.TargetState));
        Add("Keys", s.KeyChord is null || words is null ? s.KeyChord : KeyPrints.Chord(s.KeyChord, words.Shipped));
        Add("Command", words is null || words.Shipped.IsEnglish ? s.Command : StepText.Does(s.Command, words.Shipped));
        if (s.Action == ActionKind.Drag && s.Pointer is { } from && s.DragEndPoint is { } to)
        {
            Add("Drag", T("from {0} to {1}").Replace("{0}", $"{from.X.ToString(inv)}, {from.Y.ToString(inv)}", StringComparison.Ordinal).Replace("{1}", $"{to.X.ToString(inv)}, {to.Y.ToString(inv)}", StringComparison.Ordinal)
                        + (s.DropTargetName is null ? "" : " " + T("(onto {0})").Replace("{0}", Quoted(s.DropTargetName), StringComparison.Ordinal)));
        }
        else if (s.Pointer is { } p)
        {
            Add("Pointer", $"{p.X.ToString(inv)}, {p.Y.ToString(inv)}");
        }
        if (s.TargetBounds is { } b) Add("Element bounds", $"{b.X.ToString(inv)}, {b.Y.ToString(inv)}, {b.Width.ToString(inv)} × {b.Height.ToString(inv)}");
        if (s.CommentRegion is { } r) Add("Highlighted area", $"{r.X.ToString(inv)}, {r.Y.ToString(inv)}, {r.Width.ToString(inv)} × {r.Height.ToString(inv)}");
        if (s.RedactedAreas > 0)
            Add("Redacted areas", s.RedactedAreas.ToString(inv) + (string.IsNullOrEmpty(s.HiddenWhat) ? "" : " (" + Each(s.HiddenWhat, ", ") + ")"));
        Add("Recorder note", s.InspectionNote is null ? null : Each(s.InspectionNote, "; "));
        return list;

        string Quoted(string name) => T("“{0}”").Replace("{0}", name, StringComparison.Ordinal);
        // The recorder keeps its notes in English, one behind the other.
        string Each(string notes, string between) => words is null ? notes : string.Join(between, notes.Split(between).Select(T));
    }

    /// <summary>Time of day in the session's offset; the date is added when it differs from the start date.</summary>
    public static string FormatTime(DateTimeOffset t, DateTimeOffset start)
    {
        var local = t.ToOffset(start.Offset);
        var inv = CultureInfo.InvariantCulture;
        return local.Date == start.Date ? local.ToString("HH:mm:ss", inv) : local.ToString("yyyy-MM-dd HH:mm:ss", inv);
    }

    /// <summary>"Started …, duration …, Windows …" — the recording-level facts shown at the top of every output.</summary>
    public static IReadOnlyList<(string Label, string Value)> ForRecording(RecordingSession session, GuideWords? words = null)
    {
        var inv = CultureInfo.InvariantCulture;
        string T(string english) => words is null ? english : words[english];
        var d = session.Duration < TimeSpan.Zero ? TimeSpan.Zero : session.Duration;
        var list = new List<(string, string)>
        {
            (T("Started"), session.StartedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", inv)),
            (T("Duration"), $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}"),
        };
        if (!string.IsNullOrWhiteSpace(session.OperatingSystem)) list.Add((T("Operating system"), session.OperatingSystem));
        return list;
    }
}
