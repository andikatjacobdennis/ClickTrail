using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Text;

/// <summary>A guide put into another language: the new guide, how many texts it has in it, and where a text is still as it was.</summary>
public sealed record TranslatedGuide(RecordingSession Session, int Put, IReadOnlyList<string> Left);

/// <summary>
/// The words of a recorded guide (title, introduction, steps, comments, and the fixed words of its documents), gathered in
/// one file to be put into another language, and put back in as a guide of its own.
/// </summary>
public static class GuideTexts
{
    /// <summary>Where the fixed words of a saved guide stand in its words file.</summary>
    public static string Fixed => T("in every saved guide");

    /// <summary>The words of a guide to be put into <paramref name="to"/>; translations of an earlier file are kept.</summary>
    public static WordsFile Collect(RecordingSession session, string to, WordsFile? before = null)
    {
        if (LanguageCodes.Culture(to) is not { } target) throw new ArgumentException($"\"{to}\" is not a language code (such as \"fr\" or \"es\").");
        string from = LanguageCodes.Culture(session.Language)?.Name ?? "en";
        if (from == target.Name) throw new ArgumentException($"The guide is in {LanguageCodes.NativeName(to)} already.");
        var words = new WordsFile { From = from, To = to.Trim(), Title = session.DisplayTitle };
        var by = new Dictionary<string, WordsEntry>(StringComparer.Ordinal);
        void Add(string? text, string where, string? note = null)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter)) return;
            if (!by.TryGetValue(text, out var entry)) words.Texts.Add(by[text] = entry = new WordsEntry { Text = text, Where = new(), Note = note });
            if (!entry.Where!.Contains(where)) entry.Where.Add(where);
            entry.Note ??= note;
        }
        // What ClickTrail can say in that language itself stands there already.
        var known = LanguageWords.Of(target.Name);
        bool speaks = LanguageCodes.Same(known.Language, target.Name);
        void Fill(string text, string own)
        {
            if (speaks && by.TryGetValue(text, out var entry) && entry.Translation.Length == 0) entry.Translation = own;
        }
        static string? Names(string text, RecordedStep? step = null) => !text.Contains('“', StringComparison.Ordinal) && !text.Contains('«', StringComparison.Ordinal) ? null
            : step?.Action == ActionKind.TypeText ? T("What stands in “…” is typed, or shown on the screen: keep it as it is.") : T("Names in “…” are what the screen shows: keep them as they are.");

        Add(session.DisplayTitle, T("title"));
        if (string.IsNullOrWhiteSpace(session.Title)) Fill(session.DisplayTitle, known.T(RecordingSession.DefaultTitle));
        Add(session.Summary, T("introduction"));
        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            if (s.IsNote) { Add(s.Description, T($"step {s.Number}: note")); continue; }
            var heading = StepText.Heading(s);
            Add(heading, T($"step {s.Number}: heading"), Names(heading, s));
            if (s.Action != ActionKind.Comment) Add(s.Description, T($"step {s.Number}: what is done"), Names(s.Description, s));
            Add(s.Comment, T($"step {s.Number}: comment"));
            // Sentences that ClickTrail wrote, and nobody changed.
            if (s.DescriptionEdited || s.Heading is not null) continue;
            var there = s.Clone();
            there.Language = target.Name;
            Fill(heading, StepText.Heading(there));
            if (s.Description == StepText.Describe(s)) Fill(s.Description, StepText.Describe(there));
        }
        foreach (var text in GuideWords.All)
            Add(text, Fixed, !text.Contains("{0}", StringComparison.Ordinal) ? null
                : text.Contains("{1}", StringComparison.Ordinal) ? T("Keep {0} and {1}: what they stand for is put there.") : T("Keep {0}: what they stand for is put there."));
        foreach (var text in GuideWords.All) Fill(text, GuideWords.In(known, text));

        if (before is null) return words;
        var earlier = before.Texts.Concat(before.Earlier ?? new()).Where(e => e.Translation.Trim().Length > 0).GroupBy(e => e.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Translation, StringComparer.Ordinal);
        foreach (var e in words.Texts) if (earlier.Remove(e.Text, out var old)) e.Translation = old;
        if (earlier.Count > 0) words.Earlier = earlier.Select(p => new WordsEntry { Text = p.Key, Translation = p.Value }).ToList();
        return words;
    }

    /// <summary>The guide in the words file's language, as a guide of its own; a text without a translation stays as it is.</summary>
    public static TranslatedGuide Translate(RecordingSession session, WordsFile words)
    {
        var given = words.Texts.Where(e => e.Translation.Trim().Length > 0).GroupBy(e => e.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Translation.Trim(), StringComparer.Ordinal);
        var left = new List<string>();
        int put = 0;
        string? Of(string? text, string where)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter)) return null;
            if (given.TryGetValue(text, out var own)) { put++; return own; }
            left.Add(where);
            return null;
        }

        var made = session.Copy();
        made.Language = LanguageCodes.Culture(words.To)?.Name;
        if (Of(session.DisplayTitle, T("title")) is { } title) made.Title = UntrustedText.Sentence(title);
        if (Of(session.Summary, T("introduction")) is { } intro) made.Summary = UntrustedText.Multiline(intro);
        foreach (var s in made.Steps)
        {
            if (s.IsNote) { if (Of(s.Description, T($"step {s.Number}: note")) is { } note) s.Description = UntrustedText.Multiline(note); continue; }
            var heading = StepText.Heading(s);
            if (Of(heading, T($"step {s.Number}: heading")) is { } own) s.Heading = UntrustedText.Sentence(own);
            if (s.Action != ActionKind.Comment && Of(s.Description, T($"step {s.Number}: what is done")) is { } done) s.Description = UntrustedText.Sentence(done, 500) ?? s.Description;
            if (Of(s.Comment, T($"step {s.Number}: comment")) is { } comment) s.Comment = UntrustedText.Multiline(comment);
            // Sentences that are written later, when something in the step changes, are in the new language too.
            if (s.Heading is not null) s.Language = made.Language;
        }
        made.FixedWords = GuideWords.All.Where(w => given.TryGetValue(w, out var own) && GuideWords.Fits(w, own)).ToDictionary(w => w, w => given[w], StringComparer.Ordinal);
        int missing = GuideWords.All.Count - made.FixedWords.Count;
        if (made.FixedWords.Count == 0) made.FixedWords = null;
        if (missing > 0) left.Add(T($"{missing} of the {GuideWords.All.Count} fixed words of saved guides"));
        return new TranslatedGuide(made, put, left);
    }
}
