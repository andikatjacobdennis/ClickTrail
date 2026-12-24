using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>Titles and opening lines to choose from, made from what a video holds, each within video sites' lengths and with the words people search for first.</summary>
public static class TitleIdeas
{
    /// <summary>Titles, and first lines for the description (short enough to show before "more").</summary>
    public sealed record Choices(IReadOnlyList<string> Titles, IReadOnlyList<string> Openings);

    public static Choices For(VideoComposition c, CompositionTimeline t)
    {
        string own = (c.PlainTitle ?? "").Trim();
        string? subject = Subject(c, own);
        if (subject is null) return new Choices(Array.Empty<string>(), Array.Empty<string>());
        string? language = c.Scenes.Where(s => s.Kind == SceneKind.Code && s.Language is { Length: > 0 }).GroupBy(s => SceneWords.LanguageName(s.Language!)).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        bool named = language is not null && Has(subject, language);
        string within = language is null || named ? subject : $"{subject} in {language}";
        var chapters = Restructure.ChapterNames(c).Where(x => !x.Equals(subject, StringComparison.OrdinalIgnoreCase)).ToList();
        var goals = (c.Goals?.Items ?? new()).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim().TrimEnd('.')).ToList();
        int minutes = (int)Math.Round(t.Duration / 60);
        bool beginner = c.Level is { } level && level.Contains("begin", StringComparison.OrdinalIgnoreCase);
        int mistakes = Handouts.Mistakes(c).Count;

        var titles = new List<string?>
        {
            $"{within}, explained step by step",
            minutes is >= 2 and <= 30 ? $"{within} explained in {minutes} minutes" : null,
            goals.Count > 0 ? $"{within}: how to {Lower(goals[0])}" : null,
            goals.Count > 0 ? $"How to {Lower(goals[0])}{(language is null || Has(goals[0], language) ? "" : " in " + language)}" : null,
            beginner ? $"{within} for beginners" : null,
            chapters.Count >= 2 ? $"{within}: {string.Join(", ", chapters.Take(chapters.Count > 2 ? 2 : 1))} and {chapters[chapters.Count > 2 ? 2 : 1]}" : null,
            mistakes >= 2 ? $"{within}: {mistakes} common mistakes and how to fix them" : null,
        };
        var kept = titles.OfType<string>().Select(x => char.ToUpperInvariant(x[0]) + x[1..]).Where(x => x.Length <= PublishSheet.TitleShown && !x.Equals(own, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var openings = new List<string?>
        {
            goals.Count > 0 ? $"{within}, step by step: {Listed(goals.Take(3).Select(Lower).ToList())}." : null,
            goals.Count > 1 && minutes is >= 2 and <= 60 ? $"Learn to {Lower(goals[0])} and {Lower(goals[1])} in {minutes} minutes." : null,
            chapters.Count >= 2 ? $"{within}: {Listed(chapters.Take(4).ToList())}{(beginner ? ", for beginners" : "")}." : null,
        };
        var first = openings.OfType<string>().Select(x => char.ToUpperInvariant(x[0]) + x[1..]).Where(x => x.Length <= PublishSheet.AboveMore).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new Choices(kept, first);
    }

    /// <summary>What the video is about: its title before a colon or a dash when that is short, else its first tag, else its title.</summary>
    private static string? Subject(VideoComposition c, string title)
    {
        string head = Regex.Split(title, @"\s*(?::|\s[-–—|]\s)\s*", RegexOptions.CultureInvariant)[0].Trim();
        // "Lesson 4" or "Part 2" says nothing to someone who searches.
        if (Regex.IsMatch(head, @"^(lesson|part|video|episode|chapter|day)\s*\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) head = title[(title.IndexOf(head, StringComparison.Ordinal) + head.Length)..].Trim(' ', ':', '-', '–', '—', '|');
        if (head.Length is >= 3 and <= 45) return head;
        if ((c.Tags ?? new()).Select(x => x.Trim()).FirstOrDefault(x => x.Length is >= 3 and <= 45) is { } tag) return char.ToUpperInvariant(tag[0]) + tag[1..];
        return title.Length >= 3 ? title : null;
    }

    private static bool Has(string text, string word) => Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(word) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The first letter small, unless the word is a name or an abbreviation ("LINQ").</summary>
    private static string Lower(string text) => text.Length > 1 && char.IsUpper(text[0]) && !text.Split(' ')[0].Skip(1).Any(char.IsUpper) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    private static string Listed(IReadOnlyList<string> items) => items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
}

/// <summary>A stretch of a long video that would stand on its own as a short: its scenes (from 1), when it starts, how long it is, why it was picked, and a title.</summary>
public sealed record ShortIdea(int FirstScene, int LastScene, double Start, double Seconds, string Why, string Title);

/// <summary>Picks stretches of a long video that make good short clips: a mistake and its fix, a question and its answer, code and what it prints, an idea drawn.</summary>
public static class ShortIdeas
{
    /// <summary>A short that holds: long enough to teach one thing, short enough to be watched whole.</summary>
    public const double Least = 12, Most = 60;

    public static IReadOnlyList<ShortIdea> Find(CompositionTimeline t, int most = 5)
    {
        var c = t.Composition;
        var scenes = c.Scenes;
        var found = new List<(double Score, ShortIdea Idea)>();
        for (int i = 0; i < scenes.Count; i++)
        {
            if (Skips(scenes[i])) continue;
            for (int j = i; j < Math.Min(scenes.Count, i + 4); j++)
            {
                // One chapter, with nothing in it that only belongs to the long video.
                if (Skips(scenes[j]) || j > i && scenes[j].Chapter is { Length: > 0 }) break;
                double start = t.Starts[i], seconds = t.Starts[j] + t.Lengths[j] - start;
                if (seconds > Most) break;
                if (seconds < Least) continue;
                if (Score(scenes, i, j) is not { } best) continue;
                double score = best.Score + (Alone(scenes[i]) ? 1.5 : -2) + (seconds is >= 18 and <= 45 ? 1 : 0) - 0.3 * (j - i);
                int first = scenes[i].Number ?? i + 1, last = scenes[j].Number ?? j + 1;
                if (last < first) continue;
                found.Add((score, new ShortIdea(first, last, start, seconds, best.Why, Named(scenes, i, j, c))));
            }
        }
        // The best first, none sharing a scene with a better one.
        var picked = new List<ShortIdea>();
        foreach (var (score, idea) in found.OrderByDescending(f => f.Score).ThenBy(f => f.Idea.Start))
        {
            if (picked.Count == most || score < 2) break;
            if (picked.All(p => idea.LastScene < p.FirstScene || idea.FirstScene > p.LastScene)) picked.Add(idea);
        }
        return picked;
    }

    private static bool Skips(Scene s) => s.Role is "intro" or "outro" || s.Layout == CardLayout.EndScreen || s.CutAt is not null || s.Try || s.NoRecording;

    private static (double Score, string Why)? Score(IReadOnlyList<Scene> scenes, int from, int to)
    {
        var part = Enumerable.Range(from, to - from + 1).Select(i => scenes[i]).ToList();
        if (part.FindIndex(s => s.Bug) is >= 0 and var bug) return (6 - 0.5 * bug, "a bug found and fixed");
        if (part.Any(s => s.Wrong is { Length: > 0 } || s.Mistake is { Length: > 0 })) return (5.5, "a common mistake and the right way");
        if (part.Any(s => s.Choices is { Count: > 0 } || s.Gap is not null)) return (5, "a question and its answer");
        for (int i = 0; i + 1 < part.Count; i++)
            if (part[i].Kind == SceneKind.Code && part[i + 1].Kind == SceneKind.Terminal) return (4.5, "code and what it prints");
        if (part.Any(s => s.Kind == SceneKind.Code && s.Before is not null)) return (4, "code made better");
        if (part.Any(SceneWords.Drawn)) return (3, "an idea drawn");
        return null;
    }

    /// <summary>Its first words make sense with nothing before them.</summary>
    private static bool Alone(Scene s) => s.Narration is { Length: > 0 } words
        && !Regex.IsMatch(VoiceMarks.Words(words).TrimStart(), @"^(so|and|but|now|then|this|that|these|those|it|they|here|again|as (we|you) saw|next|also|finally|back)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Named(IReadOnlyList<Scene> scenes, int from, int to, VideoComposition c)
    {
        for (int i = from; i <= to; i++)
        {
            var s = scenes[i];
            string? words = s.Mistake ?? s.Caption ?? (s.Kind == SceneKind.Card || SceneWords.Drawn(s) ? s.Title : null);
            if (words is { Length: > 0 } && TitleMarks.Plain(words).Trim() is { Length: >= 4 and <= 70 } plain) return plain;
        }
        for (int i = from; i >= 0; i--) if (scenes[i].Chapter is { Length: > 0 } chapter) return chapter.Trim();
        return c.PlainTitle ?? "A short clip";
    }
}

/// <summary>A short copy of a lesson for revision: each chapter's key scenes and the recap, without the questions, the breaks and the way in.</summary>
public static class Revision
{
    /// <summary>How much of each chapter is kept, as a share of its length (at least its best scene).</summary>
    public const double Share = 0.35;

    public static VideoComposition Cut(VideoComposition composition, List<string> notes, IReadOnlyDictionary<int, double>? spoken = null)
    {
        var chapters = Restructure.ChapterTerms(composition);
        if (chapters.Count == 0) throw new InvalidDataException("A revision copy is made from the chapters: give scenes a \"chapter\".");
        var t = new CompositionTimeline(composition, Shorts.Seconds(composition, spoken));
        var kept = new List<int>();
        foreach (var (from, to, _, terms) in chapters)
        {
            var candidates = Enumerable.Range(from, to - from).Where(i => Score(composition, i, to, terms) > 0).OrderByDescending(i => Score(composition, i, to, terms)).ThenBy(i => i).ToList();
            double whole = Enumerable.Range(from, to - from).Sum(i => t.Lengths[i]), used = 0;
            foreach (var i in candidates)
            {
                if (used > 0 && used + t.Lengths[i] > whole * Share) continue;
                kept.Add(i);
                used += t.Lengths[i];
            }
        }
        if (kept.Count == 0) throw new InvalidDataException("The chapters have no scenes a revision copy could keep.");
        kept.Sort();
        var c = DeliveryPresets.Copy(composition);
        for (int i = 0; i < c.Scenes.Count; i++) c.Scenes[i].Number = composition.Scenes[i].Number ?? i + 1;
        var scenes = new List<Scene>
        {
            new() { Kind = SceneKind.Card, Role = "intro", Title = composition.Title, Subtitle = "Revision", Seconds = 2.5, NoRecording = true },
        };
        // A chapter's name goes on to its first scene kept.
        foreach (var (from, to, chapter, _) in chapters)
        {
            var mine = kept.Where(i => i >= from && i < to).ToList();
            for (int k = 0; k < mine.Count; k++)
            {
                var s = c.Scenes[mine[k]];
                s.Chapter = k == 0 ? chapter : null;
                s.ChapterLevel = k == 0 ? composition.Scenes[from].ChapterLevel : null;
                s.VoiceEarly = null;
                s.VoiceCarry = null;
                s.PauseAfter = null;
                scenes.Add(s);
            }
        }
        c.Scenes = scenes;
        c.Title = (composition.Title is { Length: > 0 } title ? title : "Lesson") + " (revision)";
        c.ColdOpen = null;
        c.Goals = null;
        c.Quizzes = null;
        c.Recall = null;
        c.Place = null;
        c.Exercises = null;
        c.CheatSheet = false;
        c.Practice = false;
        c.Thumbnails = null;
        c.Cards = null;
        c.Recap ??= chapters.Count > 1 ? new RecapCard() : null;
        double before = t.Duration, now = new CompositionTimeline(Restructure.Apply(c), Pacing.EstimatedNarration(Restructure.Apply(c))).Duration;
        notes.Add(string.Create(CultureInfo.InvariantCulture, $"The revision copy keeps {kept.Count} of {composition.Scenes.Count} scenes: about {Clock(now)} instead of {Clock(before)}."));
        return c;

        static string Clock(double s) => s >= 60 ? string.Create(CultureInfo.InvariantCulture, $"{(int)(s / 60)} min {(int)(s % 60)} s") : string.Create(CultureInfo.InvariantCulture, $"{s:0} s");
    }

    /// <summary>How much a scene is worth when revising: finished code, a picture of the idea, a mistake to avoid, the place where a term is explained.</summary>
    private static double Score(VideoComposition c, int i, int to, IReadOnlyList<KeyTerm> terms)
    {
        var s = c.Scenes[i];
        if (s.Role is "intro" or "outro" || s.Try || s.Asked is not null || s.Choices is { Count: > 0 } || s.Gap is not null || s.Layout == CardLayout.EndScreen) return 0;
        double score = SceneWords.Drawn(s) ? 3 : s.Kind switch { SceneKind.Code => 3, SceneKind.Terminal => 1.5, SceneKind.Card when s.Points.Count > 0 => 2, SceneKind.Card => 0.5, _ => 1 };
        if (s.Wrong is not null || s.Bug || s.Mistake is not null) score += 1.5;
        // Code that a later scene of the chapter only adds to is not finished yet.
        if (s.Kind == SceneKind.Code && s.Code is { } code && Enumerable.Range(i + 1, Math.Max(0, to - i - 1)).Any(k => c.Scenes[k] is { Kind: SceneKind.Code, Code: { } later } && later.Length > code.Length && later.Contains(code.Trim(), StringComparison.Ordinal))) score -= 2;
        string words = VoiceMarks.Words(s.Narration);
        score += Math.Min(1.5, 0.75 * terms.Count(k => words.Contains(k.Say is { Length: > 0 } say ? say : k.Term, StringComparison.OrdinalIgnoreCase)));
        return score;
    }
}
