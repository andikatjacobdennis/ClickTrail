using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Privacy;

/// <summary>A word read from a screenshot, with its place in image pixels.</summary>
public sealed record OcrWord(string Text, PixelRect Bounds);

/// <summary>A line of words read from a screenshot.</summary>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words);

/// <summary>Reads text from screenshots on this computer (nothing is sent anywhere).</summary>
public interface ITextRecognizer
{
    /// <summary>False when the system has no text recognition for the user's languages.</summary>
    bool IsAvailable { get; }
    Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// The words in <paramref name="area"/> of the image (in image pixels), placed in the whole image. Reading a
    /// small area takes a fraction of the time of the whole screen.
    /// </summary>
    Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, Model.PixelRect area, CancellationToken cancellationToken = default) =>
        RecognizeAsync(imagePath, cancellationToken);
}

/// <summary>Where a finding is.</summary>
public enum FindingPlace { Screenshot, Description, Note, WindowTitle, Element, Title, Summary, Page, Text }

/// <summary>
/// One piece of private information. <see cref="Match"/> holds the text found so it can be replaced; it is only kept
/// in memory and never shown in full (the review shows <see cref="Preview"/>).
/// </summary>
public sealed record PrivacyFinding(int StepNumber, SensitiveKind Kind, FindingPlace Place, PixelRect? Area, string Preview, string Match)
{
    public string KindText => T(SensitiveText.Describe(Kind));
    public string PlaceText => Place switch
    {
        FindingPlace.Screenshot => T("screenshot"),
        FindingPlace.Description => T("step text"),
        FindingPlace.Note => T("note"),
        FindingPlace.WindowTitle => T("window title"),
        FindingPlace.Element => T("clicked item"),
        FindingPlace.Title => T("guide title"),
        FindingPlace.Page => T("page address"),
        FindingPlace.Text => T("text in the step"),
        _ => T("introduction"),
    };
    public string StepText => StepNumber == 0 ? T("Guide") : T($"Step {StepNumber}");
}

/// <summary>
/// Looks for private information in a recording: the step texts, and — when text recognition is available — the
/// words visible in each screenshot. Screenshot findings come with the area to hide.
/// </summary>
public static class PrivacyScanner
{
    /// <param name="unseen">Gets the numbers of the steps whose screenshots could not be looked at (see <see cref="PrivacyHiding.Unseen"/>).</param>
    public static async Task<IReadOnlyList<PrivacyFinding>> ScanAsync(RecordingSession session, IRecordingStore store, ITextRecognizer? ocr,
        PrivacyOptions options, IProgress<int>? progress = null, CancellationToken ct = default, ICollection<int>? unseen = null)
    {
        var findings = new List<PrivacyFinding>();
        var terms = options.CustomTerms;
        var accounts = options.FindAccountNames ? AccountSearch.All : AccountSearch.Off;
        void AddText(List<PrivacyFinding> into, int step, FindingPlace place, string? text, IReadOnlyList<string> terms) =>
            PrivacyScanner.AddText(into, step, place, text, terms, accounts);
        AddText(findings, 0, FindingPlace.Title, session.Title, terms);
        AddText(findings, 0, FindingPlace.Summary, session.Summary, terms);
        var steps = session.Steps.ToList();
        for (int i = 0; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var s = steps[i];
            AddText(findings, s.Number, s.IsNote ? FindingPlace.Note : FindingPlace.Description, s.Description, terms);
            AddText(findings, s.Number, FindingPlace.Description, s.Heading, terms);
            AddText(findings, s.Number, FindingPlace.Note, s.IsNote ? null : s.Comment, terms);
            // A short text that was typed is in the step's sentence already.
            PrivacyScanner.AddText(findings, s.Number, FindingPlace.Text, s.Kept is { } kept && (kept.IsBlock || s.Description?.Contains(kept.Text, StringComparison.Ordinal) != true) ? kept.Text : null, terms,
                accounts == AccountSearch.All && s.Kept?.Kind == KeptTextKind.Code ? AccountSearch.OwnNames : accounts);
            AddText(findings, s.Number, FindingPlace.WindowTitle, s.WindowTitle, terms);
            AddText(findings, s.Number, FindingPlace.Element, s.TargetName, terms);
            // Saved guides show the way to the element, where it was dropped and the page's address too.
            AddText(findings, s.Number, FindingPlace.Element, s.TargetPath, terms);
            AddText(findings, s.Number, FindingPlace.Element, s.DropTargetName, terms);
            AddText(findings, s.Number, FindingPlace.Page, s.PageAddress, terms);
            AddText(findings, s.Number, FindingPlace.Element, s.Transaction, terms);
            if (s.HasScreenshot && store.ResolveScreenshot(session.Id, s.ScreenshotFile) is { } path)
            {
                IReadOnlyList<OcrLine>? lines = null;
                try { if (ocr is { IsAvailable: true }) lines = await ocr.RecognizeAsync(path, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                               or System.Runtime.InteropServices.COMException or ArgumentException) { }
                if (lines is null) unseen?.Add(s.Number);
                foreach (var (kind, area, text) in FindInLines(lines ?? Array.Empty<OcrLine>(), terms, options.FindAccountNames))
                    findings.Add(new PrivacyFinding(s.Number, kind, FindingPlace.Screenshot, area, SensitiveText.Preview(text), text));
            }
            progress?.Report((i + 1) * 100 / Math.Max(1, steps.Count));
        }
        return findings;
    }

    private static void AddText(List<PrivacyFinding> into, int step, FindingPlace place, string? text, IReadOnlyList<string> terms, AccountSearch accounts)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var f in SensitiveText.Find(text, terms, accounts))
        {
            var match = text.Substring(f.Start, f.Length);
            into.Add(new PrivacyFinding(step, f.Kind, place, null, SensitiveText.Preview(match), match));
        }
    }

    /// <summary>Runs the detectors over each recognised line and returns the screen area of every match.</summary>
    /// <param name="accounts">Names of accounts too, by the words beside, over and under them.</param>
    public static IEnumerable<(SensitiveKind Kind, PixelRect Area, string Text)> FindInLines(IReadOnlyList<OcrLine> lines, IReadOnlyList<string>? terms = null, bool accounts = true)
    {
        var names = accounts ? AccountNames.OnScreen(lines) : Array.Empty<(PixelRect Area, string Text)>();
        var others = new List<PixelRect>();
        foreach (var line in lines)
        {
            if (line.Words.Count == 0) continue;
            var starts = new int[line.Words.Count];
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < line.Words.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                starts[i] = sb.Length;
                sb.Append(line.Words[i].Text);
            }
            var text = sb.ToString();
            foreach (var f in SensitiveText.Find(text, terms, AccountSearch.Off))
            {
                PixelRect area = default;
                for (int i = 0; i < line.Words.Count; i++)
                {
                    int ws = starts[i], we = ws + line.Words[i].Text.Length;
                    if (ws < f.Start + f.Length && f.Start < we) area = area.Union(line.Words[i].Bounds);
                }
                // The number of an account looks like a phone's: it is told as what it is.
                if (area.IsEmpty || f.Kind == SensitiveKind.Phone && names.Any(n => n.Area.Union(area) == n.Area)) continue;
                others.Add(area);
                yield return (f.Kind, Roomy(area), text.Substring(f.Start, f.Length));
            }
        }
        // What is an address, an id or a key already is not told twice.
        foreach (var (area, text) in names)
            if (!others.Any(o => o.Union(area) == o)) yield return (SensitiveKind.AccountName, Roomy(area), text);

        // A little margin: recognised boxes hug the letters, and hiding should cover them fully.
        static PixelRect Roomy(PixelRect area)
        {
            int pad = Math.Max(2, area.Height / 6);
            return new PixelRect(area.X - pad, area.Y - pad, area.Width + pad * 2, area.Height + pad * 2);
        }
    }

    /// <summary>
    /// Replaces this computer's user name, computer name and user folder in a text with neutral placeholders.
    /// Returns the same instance when nothing changes.
    /// </summary>
    public static string? StripIdentity(string? text, string? userName, string? machineName, string? profilePath)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var result = text;
        if (!string.IsNullOrWhiteSpace(profilePath) && profilePath.Length > 3)
            result = ReplaceIgnoreCase(result, profilePath.TrimEnd('\\'), "%USERPROFILE%");
        if (!string.IsNullOrWhiteSpace(machineName) && machineName.Length >= 3)
            result = ReplaceWord(result, machineName, "[computer]");
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            result = ReplaceWord(result, userName, "[user]");
        return result == text ? text : result;
    }

    private static string ReplaceIgnoreCase(string text, string find, string with)
    {
        int i;
        while ((i = text.IndexOf(find, StringComparison.OrdinalIgnoreCase)) >= 0)
            text = text[..i] + with + text[(i + find.Length)..];
        return text;
    }

    private static string ReplaceWord(string text, string word, string with) => Text.PatternTime.Twice(
        () => System.Text.RegularExpressions.Regex.Replace(text, @"(?<![\w])" + System.Text.RegularExpressions.Regex.Escape(word) + @"(?![\w])", with,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase, Text.PatternTime.Span),
        // Inside longer words too: better too much than too little.
        () => text.Replace(word, with, StringComparison.OrdinalIgnoreCase));
}
