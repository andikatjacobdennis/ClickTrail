using System.Runtime.InteropServices;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Privacy;

/// <summary>What came of hiding things.</summary>
/// <param name="Pictures">A screenshot was changed. That cannot be undone.</param>
/// <param name="Texts">How many texts were changed.</param>
/// <param name="Failed">What could not be hidden, and why, in words.</param>
public sealed record HidingResult(bool Pictures, int Texts, IReadOnlyList<string> Failed);

/// <summary>Hides what the privacy check found: black boxes on screenshots, "[hidden]" in texts.</summary>
public static class PrivacyHiding
{
    public const string Mark = "[hidden]";

    /// <param name="replace">Rewrites every text of the recording, and tells how many changed.</param>
    /// <param name="pictured">Called when screenshots were changed, before the texts are.</param>
    public static HidingResult Hide(RecordingSession session, IReadOnlyList<PrivacyFinding> found, ISessionEditor editor, Func<RecordingSession, Func<string?, string?>, int> replace,
        Action? pictured = null)
    {
        bool pictures = false;
        var failed = new List<string>();
        foreach (var group in found.Where(f => f.Area is not null).GroupBy(f => f.StepNumber))
        {
            var marks = group.Select(f => new ImageMark(MarkKind.Hide, new PixelPoint(f.Area!.Value.X, f.Area.Value.Y), new PixelPoint(f.Area.Value.Right, f.Area.Value.Bottom))).ToList();
            try
            {
                if (!editor.EditImage(session, group.Key, new ImageEdit(marks)))
                {
                    failed.Add(T($"step {group.Key}: its screenshot could not be changed."));
                    continue;
                }
                pictures = true;
                session.Steps.FirstOrDefault(s => s.Number == group.Key)?.NoteHidden(group.Select(f => SensitiveText.Describe(f.Kind)));
            }
            // A picture's file that cannot be read tells so in one of these ways.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or COMException or FormatException or ArgumentException)
            {
                failed.Add(T($"step {group.Key}: {ex.Message}"));
            }
        }
        if (pictures) pictured?.Invoke();
        var texts = found.Where(f => f.Area is null && f.Match.Length > 0).Select(f => (f.Match, Whole: f.Kind is SensitiveKind.AccountName or SensitiveKind.CustomTerm)).Distinct()
            .OrderByDescending(m => m.Match.Length).ToList();
        int changed = texts.Count == 0 ? 0 : replace(session, t => t is null ? null : texts.Aggregate(t, (text, m) => Without(text, m.Match, m.Whole)));
        return new HidingResult(pictures, changed, failed);
    }

    /// <summary>The text without a word. A name is only taken away where it stands alone: "Ada" is not in "Adana".</summary>
    private static string Without(string text, string match, bool whole)
    {
        if (!whole) return text.Replace(match, Mark, StringComparison.Ordinal);
        for (int at = 0; (at = text.IndexOf(match, at, StringComparison.Ordinal)) >= 0;)
        {
            int end = at + match.Length;
            bool alone = !(at > 0 && char.IsLetterOrDigit(match[0]) && char.IsLetterOrDigit(text[at - 1])) && !(end < text.Length && char.IsLetterOrDigit(match[^1]) && char.IsLetterOrDigit(text[end]));
            if (alone) text = text[..at] + Mark + text[end..];
            at += alone ? Mark.Length : 1;
        }
        return text;
    }

    /// <summary>"e-mail address (step 2), word from your list (steps 4 and 7)". What was found is not repeated.</summary>
    public static string Places(IReadOnlyList<PrivacyFinding> found)
    {
        var kinds = found.GroupBy(f => f.KindText).Select(g =>
        {
            var steps = g.Select(f => f.StepNumber).Distinct().Order().ToList();
            string where = Steps(steps.Where(n => n > 0).ToList());
            if (steps.Contains(0)) where = where.Length == 0 ? T("the title or introduction") : T($"the title or introduction, {where}");
            return $"{g.Key} ({where})";
        }).ToList();
        string first = string.Join(", ", kinds.Take(4));
        return kinds.Count > 4 ? T($"{first} and more") : first;
    }

    private static string Steps(IReadOnlyList<int> numbers) => numbers.Count switch
    {
        0 => "",
        1 => T($"step {numbers[0]}"),
        <= 4 => T($"steps {string.Join(", ", numbers.SkipLast(1))} and {numbers[^1]}"),
        _ => T($"{numbers.Count} steps, the first is {numbers[0]}"),
    };

    /// <summary>What to say about screenshots that could not be looked at; null when all of them were.</summary>
    /// <param name="steps">What <see cref="PrivacyScanner.ScanAsync"/> tells of them.</param>
    /// <param name="reads">Text in pictures can be read on this computer at all.</param>
    public static string? Unseen(IReadOnlyCollection<int> steps, bool reads) => steps.Count == 0 ? null
        : reads ? T($"These screenshots could not be looked at: {Steps(steps.Distinct().Order().ToList())}. Look through them yourself before sharing.")
        : T("Text inside screenshots could not be read on this computer, so only the step texts were checked. Look through the screenshots yourself before sharing.");
}
