using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>A step's text before and after the text helper wrote it anew.</summary>
public sealed record StepRewrite(int Number, string Before, string After);

/// <summary>
/// What the text helper is asked to do: fill in translations, write a guide's steps as clear instructions, write its
/// introduction. Each says what it changed; nothing is used before the user has seen it.
/// </summary>
public static partial class TextTasks
{
    private const int Rounds = 60, AtOnce = 40;

    private static string English(string code) => LanguageCodes.Culture(code)?.EnglishName ?? code;

    // ------------------------------------------------------------------------------------------------ translations

    /// <summary>Fills in every empty translation of a words file. Says how many were filled in, and what is still open and why.</summary>
    public static async Task<(int Filled, IReadOnlyList<string> Notes)> FillAsync(ITextHelper helper, WordsFile words, IProgress<(int Done, int All)>? progress = null, CancellationToken ct = default)
    {
        string from = English(words.From), to = English(words.To);
        var open = words.Texts.Select((e, i) => (Entry: e, Id: i + 1)).Where(x => x.Entry.Translation.Trim().Length == 0).ToList();
        var notes = new List<string>();
        int filled = 0;
        if (open.Count > 0)
        {
            string task = $"""
                Translate each text from {from} into {to}. They belong together: they are the words of one {(words.Timed is not null || words.Texts.Any(t => t.Where?.Any(w => w.Contains("narration", StringComparison.Ordinal)) == true) ? "teaching video" : "step-by-step guide")}{(string.IsNullOrWhiteSpace(words.Title) ? "" : $", \"{words.Title.Trim()}\"")}.
                - Write what a person who speaks {to} would say: natural, plain and short, in the same tone. Do not explain, add or leave out anything.
                - Use the same translation for the same term every time.
                - Keep code, commands, file names, key names and everything between `backticks` as they are. Keep numbers and units.
                - Keep words in braces such as {"{0}"} or {"{NAME}"} as they are, and *stars*, ==marks== and [pause] marks around or before the same words.
                - Names between “quotation marks” that are buttons, menus or windows stay as they are: they are what the screen shows.
                - A text marked as narration is read aloud: write it to be heard.
                """;
            int done = 0;
            // Some at a time: what is translated is in the file already when a later request fails.
            foreach (var part in open.Chunk(AtOnce))
            {
                var asked = part.Select(x => new HelperText(x.Id, x.Entry.Text, x.Entry.Where is { Count: > 0 } where ? string.Join("; ", where.Take(3)) : null, x.Entry.Note)).ToList();
                var answers = await helper.EachAsync(task, asked, ct: ct).ConfigureAwait(false);
                notes.AddRange(answers.Notes);
                foreach (var (entry, id) in part)
                {
                    if (!answers.Texts.TryGetValue(id, out var text)) continue;
                    var lost = Lost(entry.Text, text);
                    if (lost.Count > 0) { notes.Add(T($"{Place(entry)}: the translation lost {string.Join(", ", lost)}, so it is still open.")); continue; }
                    entry.Translation = text;
                    filled++;
                }
                progress?.Report((done += part.Length, open.Count));
            }
        }
        filled += await FillTimedAsync(helper, words, to, notes, ct).ConfigureAwait(false);
        return (filled, notes);
    }

    private static string Place(WordsEntry e) => e.Where is { Count: > 0 } where ? char.ToUpperInvariant(where[0][0]) + where[0][1..] : $"“{(e.Text.Length > 50 ? e.Text[..50].TrimEnd() + "…" : e.Text)}”";

    /// <summary>What must come through a translation unchanged and did not: words in braces and code between backticks.</summary>
    internal static IReadOnlyList<string> Lost(string text, string translation) =>
        Fixed().Matches(text).Select(m => m.Value).Distinct().Where(v => !translation.Contains(v, StringComparison.Ordinal)).ToList();

    [GeneratedRegex(@"\{[^{}\s]{1,60}\}|`[^`\n]{1,120}`")]
    private static partial Regex Fixed();

    /// <summary>The words that something in a video waits for: the ones that say the same in the translated sentence.</summary>
    private static async Task<int> FillTimedAsync(ITextHelper helper, WordsFile words, string to, List<string> notes, CancellationToken ct)
    {
        var asked = new List<(TimedEntry Entry, string Said, HelperText Text)>();
        foreach (var t in words.Timed ?? new())
        {
            if (t.Translation.Trim().Length > 0) continue;
            string place = (t.Video is { } v ? $"video {v}, " : "") + $"scene {t.Scene}: narration";
            if (words.Texts.FirstOrDefault(e => e.Where?.Contains(place) == true && e.Translation.Trim().Length > 0) is not { } said) continue;
            asked.Add((t, said.Translation, new HelperText(asked.Count + 1, t.Text, null, $"The sentences: {said.Translation}\nIn the original: {said.Text}")));
        }
        if (asked.Count == 0) return 0;
        var answers = await helper.EachAsync($"""
            Each text is one or a few words of a narration, and its note has the narration in {to} and in the original. Find the words of the {to} narration that say the same.
            - Copy them exactly as they stand there: one to three words that follow each other.
            """, asked.Select(a => a.Text).ToList(), ct: ct).ConfigureAwait(false);
        int filled = 0;
        foreach (var (entry, said, text) in asked)
            if (answers.Texts.TryGetValue(text.Id, out var found) && Bare(found) is { Length: > 0 } bare && said.Contains(bare, StringComparison.OrdinalIgnoreCase)) { entry.Translation = bare; filled++; }
        // One that was not found takes the word at the same place of the sentence: "video translate" says so.
        return filled;

        static string Bare(string s) => s.Trim().Trim('"', '“', '”', '„', '«', '»', '.', ',', ';', ':', '!', '?', '*', ' ', '\u00A0');
    }


    // ------------------------------------------------------------------------------------------------ a guide's steps

    /// <summary>
    /// The steps written as instructions ("Click “Save” to keep the report."). Notes and comments are the user's own words
    /// and stay; so does a step whose text the user wrote, unless <paramref name="all"/>. The guide itself is not changed.
    /// </summary>
    public static async Task<(IReadOnlyList<StepRewrite> Steps, IReadOnlyList<string> Notes)> RewriteAsync(ITextHelper helper, RecordingSession session, bool all = false, IProgress<(int Done, int All)>? progress = null, CancellationToken ct = default)
    {
        var steps = session.Steps.Where(s => !s.IsNote && s.Action != ActionKind.Comment && (all || !s.DescriptionEdited)).OrderBy(s => s.Number).ToList();
        if (steps.Count == 0) return (Array.Empty<StepRewrite>(), Array.Empty<string>());
        var texts = new List<HelperText>();
        string? window = null, transaction = null;
        foreach (var s in steps)
        {
            var facts = new StringBuilder(s.Description);
            void Fact(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) facts.Append('\n').Append(name).Append(": ").Append(value.Trim()); }
            Fact("kind of element", s.TargetControlType);
            if (s.WindowTitle != window) Fact("window", s.WindowTitle);
            Fact("page", s.PageAddress);
            if (s.Transaction != transaction) Fact("transaction", s.Transaction);
            Fact("keys", s.KeyChord);
            Fact("what the keys do", s.Command);
            Fact("the author's comment", s.Comment is { Length: > 400 } c ? c[..400] : s.Comment);
            (window, transaction) = (s.WindowTitle, s.Transaction);
            texts.Add(new HelperText(s.Number, facts.ToString(), $"step {s.Number}"));
        }
        string language = English(session.Language ?? "en");
        string task = $"""
            Each text holds the facts of one recorded step of a guide{(string.IsNullOrWhiteSpace(session.Title) ? "" : $" called \"{session.Title.Trim()}\"")}; the steps follow each other. Write each step in {language} as an instruction to the reader.
            - One plain sentence of at most 20 words, starting with what to do: click, press, type, drag, scroll, open.
            - Use only the facts. Do not guess why a step is done or what happens next, and leave out what is not needed to do it.
            - Keep the names of buttons, menus, windows and keys exactly as they are written, between the same “quotation marks”.
            - Name the program or window only where the step moves to another one.
            """;
        var made = new List<StepRewrite>();
        var notes = new List<string>();
        int done = 0;
        foreach (var part in steps.Zip(texts).Chunk(AtOnce))
        {
            HelperAnswers answers;
            try { answers = await helper.EachAsync(task, part.Select(p => p.Second).ToList(), longest: _ => ReviewLimit, ct: ct).ConfigureAwait(false); }
            catch (TextHelperException ex) when (made.Count > 0) { notes.Add(T($"Steps from {part[0].First.Number} on are as they were: {ex.Message}")); break; }
            notes.AddRange(answers.Notes);
            foreach (var (s, _) in part)
                if (answers.Texts.TryGetValue(s.Number, out var text) && UntrustedText.SingleLine(text, ReviewLimit) is { } line && line != s.Description) made.Add(new StepRewrite(s.Number, s.Description, line));
            progress?.Report((done += part.Length, steps.Count));
        }
        return (made, notes);
    }

    /// <summary>The longest text a step may have (the review's own limit).</summary>
    private const int ReviewLimit = Core.Editing.ReviewEditor.MaxDescriptionLength;

    /// <summary>Puts rewritten steps into the guide.</summary>
    public static int Put(RecordingSession session, IEnumerable<StepRewrite> steps)
    {
        int put = 0;
        foreach (var r in steps)
        {
            // Only where the text is still the one that was shown.
            if (session.Steps.FirstOrDefault(s => s.Number == r.Number) is not { } step || step.Description != r.Before) continue;
            (step.Description, step.DescriptionEdited, step.Heading) = (r.After, true, null);
            put++;
        }
        return put;
    }

    // ------------------------------------------------------------------------------------------------ a guide's introduction

    /// <summary>A title and an introduction for a guide, from what its steps do.</summary>
    public static async Task<(string Title, string Introduction)> IntroductionAsync(ITextHelper helper, RecordingSession session, CancellationToken ct = default)
    {
        var steps = session.Steps.Where(s => !s.ExcludeFromExport).OrderBy(s => s.Number).ToList();
        if (steps.Count == 0) throw new TextHelperException(T("The guide has no steps to write an introduction from."));
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(session.Title)) text.Append("Title: ").Append(session.Title.Trim()).Append('\n');
        // The start and the end of a very long guide say what it is about.
        foreach (var s in steps.Count > Rounds * 2 ? steps.Take(Rounds).Concat(steps.TakeLast(Rounds)) : steps)
        {
            string line = s.IsNote ? "Note: " + UntrustedText.SingleLine(s.Description) : s.Description;
            text.Append(s.Number).Append(". ").Append(line).Append('\n');
        }
        string language = English(session.Language ?? "en");
        var answers = await helper.EachAsync($"""
            The text is the steps of a guide. Write its title and its introduction in {language}.
            - First line: the title, at most 60 characters, saying what the reader will have done ("Save a report as a PDF").
            - Then an empty line, then the introduction: two or three short, plain sentences: what the guide is for, and what to have ready. Use only what the steps show.
            - No list, no heading, no greeting.
            """, new[] { new HelperText(1, text.ToString(), "the guide") }, longest: _ => 1500, ct: ct).ConfigureAwait(false);
        if (!answers.Texts.TryGetValue(1, out var made)) throw new TextHelperException(answers.Notes.FirstOrDefault() ?? T("No introduction came back."));
        var lines = made.Split('\n', 2);
        string title = UntrustedText.SingleLine(lines[0].Trim().Trim('#', '"', '“', '”', '„', '«', '»', '*', ' ', '\u00A0').TrimEnd('.')) ?? session.DisplayTitle;
        string rest = lines.Length > 1 ? UntrustedText.Multiline(lines[1]).Trim() : "";
        // One paragraph only: it is the introduction.
        return rest.Length == 0 ? (session.DisplayTitle, UntrustedText.Multiline(made).Trim()) : (title, rest);
    }
}
