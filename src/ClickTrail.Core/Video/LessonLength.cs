using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>Who a lesson is for, read from the video's <c>level</c>.</summary>
public enum LessonLevel { NotSaid, Beginner, Middle, Advanced }

/// <summary>What is comfortable for a level: minutes at a time, words a minute, and new terms within one minute.</summary>
public sealed record LevelPace(LessonLevel Level, string For, double Minutes, double WordsPerMinute, int TermsPerMinute);

/// <summary>
/// Advice on a lesson's length and pace for the people it is for: where a long one is best split, a voice that goes too
/// fast for them, and new words that come too close together.
/// </summary>
public static class LessonLength
{
    /// <summary>A voice this much over the level's pace is worth a note.</summary>
    private const double Faster = 1.15;

    /// <summary>The first and the last minute or so of a lesson are no place to split it.</summary>
    private const double ShortestPart = 90;

    public static LevelPace For(string? level)
    {
        bool Has(params string[] words) => words.Any(w => level?.Contains(w, StringComparison.OrdinalIgnoreCase) == true);
        return Has("begin", "basic", "easy", "starter", "first step", "new to") ? new(LessonLevel.Beginner, "beginners", 12, 135, 2)
            : Has("advanc", "expert", "hard", "senior", "deep") ? new(LessonLevel.Advanced, "advanced viewers", 25, 170, 5)
            : Has("inter", "medium", "middle", "some experience") ? new(LessonLevel.Middle, "viewers with some experience", 18, 155, 3)
            : new(LessonLevel.NotSaid, "most viewers", 20, 165, 4);
    }

    /// <summary>What the lesson has, next to what suits its level: one line.</summary>
    public static string Summary(CompositionTimeline t)
    {
        var pace = For(t.Composition.Level);
        var has = new List<string> { Clock(t.Duration) + " long" };
        if (WordsPerMinute(t) is { } words) has.Add($"{words:0} words a minute");
        if (Terms(t).Count is > 0 and var terms) has.Add($"{terms} new term{(terms == 1 ? "" : "s")}");
        return string.Create(CultureInfo.InvariantCulture, $"{string.Join(", ", has)} — comfortable for {pace.For} (up to {pace.Minutes:0} min at a time, about {pace.WordsPerMinute:0} words a minute, {pace.TermsPerMinute} new terms within a minute)")
            + (pace.Level == LessonLevel.NotSaid ? "; give the video a \"level\" (Beginner, Intermediate or Advanced) for advice that fits it" : "");
    }

    public static IReadOnlyList<ContentNote> Notes(CompositionTimeline t)
    {
        var c = t.Composition;
        var pace = For(c.Level);
        var notes = new List<ContentNote>();

        if (t.Duration > pace.Minutes * 60 * 1.1)
        {
            int parts = (int)Math.Ceiling(t.Duration / (pace.Minutes * 60));
            var at = Splits(t, parts);
            string where = at.Count == 0 ? "end one part where one idea is finished, and start the next with a line on what it was"
                : (at.Count == 1 ? "a good place to split it is " : "good places to split it are ") + Join(at.Select(i => $"{Clock(t.Starts[i])}, {(c.Scenes[i].Chapter is { Length: > 0 } name ? $"before “{TitleMarks.Plain(name)}”" : $"before scene {i + 1}")}").ToList());
            notes.Add(new ContentNote(at.Count > 0 ? at[0] : null, "length", $"The lesson is {Clock(t.Duration)} long: {pace.For} follow {pace.Minutes:0} minutes at a time better. {char.ToUpperInvariant(where[0])}{where[1..]}.", at.Count > 0 ? t.Starts[at[0]] : null));
        }

        // The author's own pace ("wordsPerMinute") is checked scene by scene elsewhere.
        if (c.Voice.WordsPerMinute is null && WordsPerMinute(t) is { } words && words > pace.WordsPerMinute * Faster)
        {
            double slower = Math.Clamp(Math.Round(c.Voice.Pace * pace.WordsPerMinute / words / 0.05) * 0.05, 0.5, 2);
            notes.Add(new ContentNote(null, "speed", string.Create(CultureInfo.InvariantCulture, $"The voice goes at about {words:0} words a minute: for {pace.For}, about {pace.WordsPerMinute:0} is easier to follow (\"voice\": {{ \"pace\": {slower:0.##} }}, or shorter sentences).")));
        }

        // New words too close together: the fullest minute, then the next one after it.
        var terms = Terms(t);
        for (int i = 0; i < terms.Count;)
        {
            int last = i;
            while (last + 1 < terms.Count && terms[last + 1].At - terms[i].At < 60) last++;
            int count = last - i + 1;
            if (count <= pace.TermsPerMinute) { i++; continue; }
            var said = terms.Skip(i).Take(count).Select(x => x.Term).ToList();
            var (scene, _) = t.At(terms[i].At);
            notes.Add(new ContentNote(scene, "terms", $"{count} new terms come within a minute, from {Clock(terms[i].At)} ({Join(said.Take(6).ToList())}{(said.Count > 6 ? " and more" : "")}): for {pace.For}, {pace.TermsPerMinute} at a time is enough. Give each an example before the next, or leave some for later.", terms[i].At));
            i = last + 1;
        }
        return notes;
    }

    /// <summary>The scenes to split a lesson before, so that its parts are about as long as each other: starts of chapters where there are any.</summary>
    internal static IReadOnlyList<int> Splits(CompositionTimeline t, int parts)
    {
        var c = t.Composition;
        bool Good(int i) => i > 0 && t.Starts[i] >= ShortestPart && t.Duration - t.Starts[i] >= ShortestPart && !(c.Scenes[i].Kind == SceneKind.Card && c.Scenes[i].Role is "outro" or "recap");
        var chapters = Enumerable.Range(0, c.Scenes.Count).Where(i => c.Scenes[i].Chapter is { Length: > 0 } && Good(i)).ToList();
        // A chapter far from where a part should end is no help: any scene of its own then.
        var scenes = Enumerable.Range(0, c.Scenes.Count).Where(Good).ToList();
        var found = new SortedSet<int>();
        double one = t.Duration / parts;
        for (int k = 1; k < parts; k++)
        {
            double wanted = one * k;
            int? Nearest(List<int> from, double within) => from.Where(i => !found.Contains(i) && Math.Abs(t.Starts[i] - wanted) <= within).OrderBy(i => Math.Abs(t.Starts[i] - wanted)).Select(i => (int?)i).FirstOrDefault();
            if ((Nearest(chapters, one * 0.45) ?? Nearest(scenes, one * 0.45)) is { } best) found.Add(best);
        }
        return found.ToList();
    }

    /// <summary>How fast the voice goes over the whole video; null when it says too little to tell.</summary>
    internal static double? WordsPerMinute(CompositionTimeline t)
    {
        int words = 0;
        double seconds = 0;
        foreach (var (i, s) in t.NarrationSeconds)
        {
            int n = Pacing.Words(VoiceMarks.Words(t.Composition.Scenes[i].Narration));
            if (n == 0 || s <= 0) continue;
            words += n;
            seconds += s;
        }
        return words >= 40 && seconds > 10 ? words / seconds * 60 : null;
    }

    private static List<(string Term, double At)> Terms(CompositionTimeline t) =>
        t.TermTimes().Where(x => x.At is not null).Select(x => (x.Term.Term, x.At!.Value)).OrderBy(x => x.Item2).ToList();

    private static string Join(IReadOnlyList<string> items) => items.Count < 2 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    private static string Clock(double seconds)
    {
        int s = (int)Math.Round(seconds);
        return s >= 3600 ? string.Create(CultureInfo.InvariantCulture, $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}") : string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
    }
}
