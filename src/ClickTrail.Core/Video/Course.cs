using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>Where the video is published ("https://…"): its article, its comment to pin and its course's pages link to it.</summary>
    public string? Url { get; set; }
    /// <summary>What viewers need to follow along ("A code editor", "Version 10 of the tools or later"): listed in the description.</summary>
    public List<string>? Tools { get; set; }
    /// <summary>A question for viewers, at the end of the comment to pin.</summary>
    public string? Question { get; set; }
    /// <summary>Where the video sits in its course: a card after the intro ("Video 4 of 12") with what the viewer knows so far.</summary>
    public CoursePlace? Place { get; set; }
    /// <summary>Terms of earlier videos, asked again so they are remembered.</summary>
    public RecallCard? Recall { get; set; }
    /// <summary>A short question at the end of each chapter, made from the video's key terms.</summary>
    public ChapterQuiz? Quizzes { get; set; }
    /// <summary>Exercises, easiest first, the first worked through: a card before the end, the practice files and the cheat sheet have them.</summary>
    public List<Exercise>? Exercises { get; set; }
}

public sealed partial class Scene
{
    /// <summary>How hard the chapter this scene starts is: "easy", "medium" or "hard". It shows after the chapter's name, so viewers can skip what they know.</summary>
    public string? ChapterLevel { get; set; }
    /// <summary>The common mistake this scene warns of, in a few words: the course's list of common mistakes gathers them.</summary>
    public string? Mistake { get; set; }
    /// <summary>Pages to read for the chapter this scene starts (each a "text" and a "url"): listed in the description.</summary>
    public List<VideoLink>? Links { get; set; }
}

public sealed partial class VideoPlaylist
{
    /// <summary>The playlist as a course: cards that say where each video sits, and terms that come back.</summary>
    public CourseSettings? Course { get; set; }
}

/// <summary>What a playlist adds to its videos as a course.</summary>
public sealed class CourseSettings
{
    /// <summary>The number of the first video here, when the playlist is a part of a longer course.</summary>
    public int First { get; set; } = 1;
    /// <summary>How many videos the whole course has (the playlist's own number, unless given).</summary>
    public int? Of { get; set; }
    /// <summary>A card after each video's intro: "Video 4 of 12", with what the viewer knows so far.</summary>
    public bool Place { get; set; }
    /// <summary>What viewers know before the first video here, when the playlist is a part of a longer course.</summary>
    public List<string>? Known { get; set; }
    /// <summary>Near each video's end, terms of earlier videos asked again.</summary>
    public bool Recall { get; set; }
    /// <summary>How many videos later a term comes back: 1, 3, 7 and 15 unless given.</summary>
    public List<int>? Gaps { get; set; }
    /// <summary>A short question at the end of every chapter of every video, made from its key terms.</summary>
    public bool Quizzes { get; set; }
}

/// <summary>A card after the intro that says where the video sits in its course.</summary>
public sealed class CoursePlace
{
    public int Number { get; set; } = 1;
    public int? Of { get; set; }
    /// <summary>The course's name.</summary>
    public string? Course { get; set; }
    public string Title { get; set; } = "What you know so far";
    /// <summary>What the viewer knows from the videos before (up to 5), each with a tick.</summary>
    public List<string>? Known { get; set; }
    /// <summary>Say it aloud in the video's voice.</summary>
    public bool Say { get; set; }
    /// <summary>Seconds each line stays alone before the next appears.</summary>
    public double PointSeconds { get; set; } = 0.5;
}

/// <summary>A term of an earlier video that is asked again.</summary>
public sealed class RecalledTerm
{
    public string Term { get; set; } = "";
    public string Meaning { get; set; } = "";
    /// <summary>Where it was explained ("Video 2: Value types").</summary>
    public string? From { get; set; }
    /// <summary>Meanings of other terms, for the wrong answers.</summary>
    public List<string>? Others { get; set; }
}

/// <summary>Questions about terms of earlier videos.</summary>
public sealed class RecallCard
{
    public List<RecalledTerm> Terms { get; set; } = new();
    /// <summary>Where they are asked: "end" (before the recap, the usual) or "start" (after the intro).</summary>
    public string At { get; set; } = "end";
    /// <summary>Seconds to think.</summary>
    public double Seconds { get; set; } = 4;
    /// <summary>How many answers to choose from (2 to 4).</summary>
    public int Choices { get; set; } = 3;
    /// <summary>Ask aloud in the video's voice.</summary>
    public bool Say { get; set; }
}

/// <summary>A short question at the end of each chapter: what one of its key terms means, with other terms' meanings as the wrong answers.</summary>
public sealed class ChapterQuiz
{
    /// <summary>Questions for each chapter (1 to 3).</summary>
    public int Questions { get; set; } = 1;
    /// <summary>How many answers to choose from (2 to 4).</summary>
    public int Choices { get; set; } = 3;
    /// <summary>Seconds to think.</summary>
    public double Seconds { get; set; } = 4;
    /// <summary>Ask aloud in the video's voice.</summary>
    public bool Say { get; set; }
}

/// <summary>Something for viewers to do themselves.</summary>
public sealed class Exercise
{
    public string Title { get; set; } = "";
    /// <summary>What to do, in a sentence or two.</summary>
    public string? Task { get; set; }
    /// <summary>"easy", "medium" or "hard": they are given in this order.</summary>
    public string? Level { get; set; }
    public string? Hint { get; set; }
    /// <summary>The code to start from, and the code that solves it.</summary>
    public string? Start { get; set; }
    public string? Solution { get; set; }
    public string? Language { get; set; }
    /// <summary>The code's file name ("Program.cs").</summary>
    public string? FileName { get; set; }
    /// <summary>How it is worked through, a step a line: for the first one, which shows the way.</summary>
    public List<string>? Steps { get; set; }
}

/// <summary>
/// A playlist as a course: what each video gains from the ones before it, and the questions made from key terms. The
/// cards become scenes when a video is laid out (see <see cref="Restructure"/>), so the composition stays as written.
/// </summary>
public static class Courses
{
    public static readonly IReadOnlyList<string> Levels = new[] { "easy", "medium", "hard" };

    /// <summary>How many videos later a term comes back, each gap about twice the one before.</summary>
    private static readonly int[] UsualGaps = { 1, 3, 7, 15 };

    /// <summary>The most lines of "what you know so far", and the most terms asked again in one video.</summary>
    public const int KnownMost = 5, RecalledMost = 3;

    internal static int LevelOf(string? level) => level is null ? -1 : Levels.ToList().FindIndex(l => l.Equals(level.Trim(), StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------------------------------------ the playlist

    /// <summary>Reads a playlist's "course" and gives each video its place, the terms that come back and its quizzes; what a video sets itself stays.</summary>
    internal static void Prepare(VideoPlaylist playlist, JsonNode? course, string json)
    {
        if (course is null) return;
        try { playlist.Course = course.Deserialize<CourseSettings>(VideoComposition.Json); }
        catch (JsonException ex) { throw JsonFault.Of("The playlist's \"course\"", ex, json, typeof(CourseSettings), "course"); }
        if (playlist.Course is not { } settings) return;
        settings.Known?.RemoveAll(string.IsNullOrWhiteSpace);
        int first = Math.Max(1, settings.First), of = settings.Of ?? first - 1 + playlist.Videos.Count;
        var before = new List<string>(settings.Known ?? new());
        for (int v = 0; v < playlist.Videos.Count; v++)
        {
            var video = playlist.Videos[v];
            if (settings.Place && video.Place is null)
                video.Place = new CoursePlace { Number = first + v, Of = of, Course = playlist.Title, Known = before.Count == 0 ? null : before.TakeLast(KnownMost).ToList() };
            if (settings.Quizzes && video.Quizzes is null && video.Terms is { Count: > 1 }) video.Quizzes = new ChapterQuiz();
            if (settings.Recall && video.Recall is null && Recalled(playlist.Videos, v, settings.Gaps is { Count: > 0 } g ? g : UsualGaps, first) is { Count: > 0 } terms)
                video.Recall = new RecallCard { Terms = terms };
            if (video.PlainTitle is { Length: > 0 } title) before.Add(title.Trim());
        }
    }

    /// <summary>The terms that come back in one video: one from the video each gap before it, another one each time that video comes back.</summary>
    internal static List<RecalledTerm> Recalled(IReadOnlyList<VideoComposition> videos, int video, IEnumerable<int> gaps, int first = 1)
    {
        var made = new List<RecalledTerm>();
        int time = 0;
        foreach (var gap in gaps.Where(g => g > 0).Distinct().Order())
        {
            int from = video - gap;
            int turn = time++;
            if (from < 0 || made.Count == RecalledMost) continue;
            var terms = Usable(videos[from]);
            if (terms.Count == 0) continue;
            var term = terms[turn % terms.Count];
            // The wrong answers: other terms of the same video first, then those of the videos around it.
            var others = terms.Concat(Enumerable.Range(0, video).OrderBy(i => Math.Abs(i - from)).Where(i => i != from).SelectMany(i => Usable(videos[i])))
                .Where(t => !Same(t.Term, term.Term) && !Same(t.Meaning, term.Meaning)).Select(t => t.Meaning.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            if (others.Count == 0) continue;
            made.Add(new RecalledTerm
            {
                Term = term.Term.Trim(), Meaning = term.Meaning.Trim(), Others = others,
                From = $"Video {first + from}" + (videos[from].PlainTitle is { Length: > 0 } title ? ": " + title.Trim() : ""),
            });
        }
        return made;
    }

    private static List<KeyTerm> Usable(VideoComposition c) =>
        (c.Terms ?? new()).Where(t => t.Term.Trim().Length > 0 && t.Meaning.Trim().Length > 0).DistinctBy(t => t.Term.Trim(), StringComparer.OrdinalIgnoreCase).ToList();

    private static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------------------------------------ the cards

    /// <summary>Whether a composition gains scenes from its course settings.</summary>
    internal static bool Adds(VideoComposition c) => c.Place is not null || c.Recall is { Terms.Count: > 0 } || c.Quizzes is not null || c.Exercises is { Count: > 0 };

    /// <summary>The card that says where the video sits: its number, what the viewer knows so far, and a dot for each video.</summary>
    internal static Scene PlaceScene(VideoComposition c, CoursePlace place, string accent)
    {
        string where = place.Of is { } of ? c.Phrase("Video {0} of {1}", place.Number, of) : c.Phrase("Video {0}", place.Number);
        var known = (place.Known ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Take(KnownMost).ToList();
        double each = Math.Clamp(place.PointSeconds, 0.2, 5);
        var card = new Scene
        {
            Kind = SceneKind.Card, Layout = CardLayout.Left, NoRecording = true, Ticks = known.Count > 0,
            Title = known.Count > 0 ? c.PhraseOr(place.Title, "What you know so far") : where,
            Subtitle = known.Count > 0 ? where : place.Course is { Length: > 0 } course ? TitleMarks.Plain(course) : null,
            Seconds = known.Count > 0 ? 1.2 + each * known.Count + 1.8 : 2.6,
            Points = known.Select((k, n) => new CardPoint { Text = k, Start = place.Say ? null : 0.7 + each * n }).ToList(),
            Elements = Dots(place, accent),
        };
        if (place.Say)
            card.Narration = (place.Of is { } all ? c.Phrase("This is video {0} of {1}.", place.Number, all) : c.Phrase("This is video {0}.", place.Number))
                + (known.Count == 0 ? "" : " " + c.Phrase("So far you know {0}.", c.Listed(known)));
        return card;
    }

    /// <summary>A dot for each video of the course along the bottom: those behind filled, this one large, those to come in outline.</summary>
    private static List<Element>? Dots(CoursePlace place, string accent)
    {
        if (place.Of is not (> 1 and <= 30) || place.Number < 1 || place.Number > place.Of) return null;
        int of = place.Of.Value;
        double gap = Math.Min(0.045, 0.8 / of), left = 0.5 - gap * (of - 1) / 2;
        return Enumerable.Range(1, of).Select(n => new Element
        {
            Type = ElementType.Shape, Shape = "circle", X = left + gap * (n - 1), Y = 0.93, Width = n == place.Number ? 0.017 : 0.0095, Fixed = true,
            Fill = n <= place.Number ? accent : "none", Color = n <= place.Number ? null : "#94A3B8", Thickness = n <= place.Number ? null : 2, Opacity = n < place.Number ? 0.6 : 1,
            Enter = new Entrance { Kind = n == place.Number ? "pop" : "fade", Seconds = 0.35 }, At = n == place.Number ? new Moment { Seconds = 0.6 } : null,
        }).ToList();
    }

    /// <summary>
    /// A question about a term: what it means, with other meanings as the wrong answers, in an order that is the same
    /// every time it is made. Null when there is no wrong answer to give.
    /// </summary>
    internal static Scene? QuestionScene(VideoComposition c, string term, string? spoken, string meaning, IEnumerable<string> others, int choices, double seconds, bool say, string? subtitle)
    {
        var wrong = others.Select(o => o.Trim()).Where(o => o.Length > 0 && !Same(o, meaning)).Distinct(StringComparer.OrdinalIgnoreCase).Take(Math.Clamp(choices, 2, 4) - 1).ToList();
        if (term.Trim().Length == 0 || meaning.Trim().Length == 0 || wrong.Count == 0) return null;
        int place = Seed(term) % (wrong.Count + 1);
        var all = wrong.ToList();
        all.Insert(place, meaning.Trim());
        return new Scene
        {
            Kind = SceneKind.Card, Layout = CardLayout.Left, NoRecording = true,
            Title = c.Phrase("What does {0} mean?", $"*{Escape(term.Trim())}*"), Subtitle = subtitle, Choices = all, Answer = place + 1,
            Countdown = Math.Clamp(seconds, 2, 30), Seconds = 3,
            Narration = say ? c.Phrase("What does {0} mean?", spoken is { Length: > 0 } s ? s : term.Trim()) : null,
        };
    }

    private static string Escape(string term) => term.Replace("\\", "\\\\").Replace("*", "\\*").Replace("=", "\\=");

    /// <summary>A number from a word, the same on every computer and in every run.</summary>
    internal static int Seed(string text)
    {
        uint h = 2166136261;
        foreach (char c in text.Trim().ToLowerInvariant()) h = (h ^ c) * 16777619;
        return (int)(h % 1_000_003);
    }

    /// <summary>The questions about terms of earlier videos.</summary>
    internal static List<Scene> RecallScenes(VideoComposition c, RecallCard recall) =>
        recall.Terms.Select(t => QuestionScene(c, t.Term, null, t.Meaning, t.Others ?? new(), recall.Choices, recall.Seconds, recall.Say,
            c.Phrase("Do you remember?") + (t.From is { Length: > 0 } from ? " · " + from : ""))).OfType<Scene>().ToList();

    /// <summary>
    /// The questions that end the chapters, each with the scene it goes before. A chapter that already asks something
    /// (choices, a gap, a bug to find), or whose words say no key term, gets none.
    /// </summary>
    internal static List<(int At, Scene Card)> QuizScenes(VideoComposition c, ChapterQuiz quiz)
    {
        var made = new List<(int, Scene)>();
        foreach (var (from, to, chapter, terms) in Restructure.ChapterTerms(c))
        {
            if (c.Scenes.Skip(from).Take(to - from).Any(s => s.Choices is { Count: > 0 } || s.Gap is not null || s.Bug)) continue;
            int asked = 0;
            foreach (var term in terms)
            {
                if (asked == Math.Clamp(quiz.Questions, 1, 3)) break;
                // Wrong answers from the same chapter first: they are the ones a viewer may mix up.
                var others = terms.Concat(c.Terms ?? new()).Where(t => !Same(t.Term, term.Term)).Select(t => t.Meaning);
                if (QuestionScene(c, term.Term, term.Say, term.Meaning, others, quiz.Choices, quiz.Seconds, quiz.Say, c.Phrase("Quick check") + " · " + chapter) is not { } card) continue;
                made.Add((to, card));
                asked++;
            }
        }
        return made;
    }

    /// <summary>A question of a video with its choices, the right one (from 0), a note, its scene, and when it is asked and answered.</summary>
    public sealed record AskedQuestion(string Question, IReadOnlyList<string> Choices, int Right, string? Note, int Scene, double At, double AnswerAt)
    {
        /// <summary>"B) a value copied into an object".</summary>
        public string Answer => $"{(char)('A' + Right)}) {Choices[Right]}";
    }

    /// <summary>Every question with choices the video asks, in order, those made from its key terms included.</summary>
    public static IReadOnlyList<AskedQuestion> Questions(CompositionTimeline t)
    {
        var made = new List<AskedQuestion>();
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
            if (t.Composition.Scenes[i] is { Choices: { Count: > 0 } choices, Answer: { } right } s && right >= 1 && right <= choices.Count)
                made.Add(new AskedQuestion(TitleMarks.Plain(s.Title ?? "Question").Trim(), choices, right - 1, s.AnswerNote?.Trim(), i, t.Starts[i], t.Starts[i] + (t.RevealAt(i) ?? 0)));
        return made;
    }

    /// <summary>An address that opens a video at a moment: a page's ("…&amp;t=125s") or a file's beside it ("lesson.mp4#t=125"); null without one.</summary>
    public static string? LinkAt(string? url, double seconds)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        string at = ((int)Math.Max(0, Math.Floor(seconds))).ToString(CultureInfo.InvariantCulture);
        url = url.Trim();
        return WebAddress(url) ? url + (url.Contains('?') ? "&" : "?") + "t=" + at + "s" : PlayerPage.Address(url) + "#t=" + at;
    }

    /// <summary>The exercises, easiest first; those of one level stay in their order.</summary>
    public static IReadOnlyList<Exercise> Graded(VideoComposition c) =>
        (c.Exercises ?? new()).Where(e => !string.IsNullOrWhiteSpace(e.Title)).OrderBy(e => LevelOf(e.Level) is var l && l < 0 ? 1 : l).ToList();

    /// <summary>The card that names the exercises before the end, each with its level.</summary>
    internal static Scene? ExerciseScene(VideoComposition c)
    {
        var all = Graded(c);
        if (all.Count == 0) return null;
        return new Scene
        {
            Kind = SceneKind.Card, Layout = CardLayout.Left, NoRecording = true, Title = c.Phrase("Your turn"), Subtitle = c.Phrase("Exercises, easiest first"),
            Chapter = c.Scenes.Any(s => s.Chapter is { Length: > 0 }) ? c.Phrase("Exercises") : null,
            Seconds = 1.2 + 0.8 * Math.Min(6, all.Count) + 2,
            Points = all.Take(6).Select((e, k) => new CardPoint { Text = e.Title.Trim() + (e.Level is { Length: > 0 } level ? $" ({c.Phrase(level.Trim().ToLowerInvariant())})" : ""), Start = 0.8 + 0.8 * k }).ToList(),
        };
    }

    // ------------------------------------------------------------------------------------------------ reading and checking

    /// <summary>Fills the gaps JSON may leave (null where a value is expected).</summary>
    internal static void Clean(VideoComposition c)
    {
        c.Tools?.RemoveAll(t => t is null);
        c.Exercises?.RemoveAll(e => e is null);
        foreach (var e in c.Exercises ?? new()) { e.Title ??= ""; e.Steps?.RemoveAll(s => s is null); }
        if (c.Place is { } place) { place.Title ??= ""; place.Known?.RemoveAll(k => k is null); }
        if (c.Recall is { } recall)
        {
            recall.At ??= "end";
            recall.Terms ??= new();
            recall.Terms.RemoveAll(t => t is null);
            foreach (var t in recall.Terms) { t.Term ??= ""; t.Meaning ??= ""; t.Others?.RemoveAll(o => o is null); }
        }
        foreach (var s in c.Scenes)
        {
            s.Links?.RemoveAll(l => l is null);
            foreach (var l in s.Links ?? new()) { l.Text ??= ""; l.Url ??= ""; }
        }
    }

    private static bool WebAddress(string? url) => Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Url is { } url && !(Uri.TryCreate(url.Trim(), UriKind.Absolute, out var page) && page.Scheme is "http" or "https")) yield return "\"url\" must be the video's whole address (https://…).";
        if (c.Tools is { } tools && (tools.Count > 12 || tools.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 100))) yield return "\"tools\" lists up to 12 things viewers need, each up to 100 characters.";
        if (c.Question is { } question && (string.IsNullOrWhiteSpace(question) || question.Length > 200)) yield return "\"question\" must be 1 to 200 characters.";
        if (c.Place is { } place)
        {
            if (place.Number is < 1 or > 9999 || place.Of is < 1 or > 9999 || place.Of < place.Number) yield return "\"place\": \"number\" counts from 1 and is not more than \"of\".";
            if (string.IsNullOrWhiteSpace(place.Title) || place.Title.Length > 80) yield return "\"place.title\" must be 1 to 80 characters.";
            if (place.Known is { } known && (known.Count > KnownMost || known.Any(k => k.Length > 100))) yield return $"\"place.known\" lists up to {KnownMost} things, each up to 100 characters.";
            if (place.PointSeconds is < 0.2 or > 5) yield return "\"place.pointSeconds\" must be 0.2 to 5.";
        }
        if (c.Recall is { } recall)
        {
            if (recall.At.Trim().ToLowerInvariant() is not ("start" or "end")) yield return "\"recall.at\" is \"start\" or \"end\".";
            if (recall.Terms.Count > 5) yield return "\"recall.terms\" lists up to 5 terms.";
            foreach (var t in recall.Terms)
            {
                if (string.IsNullOrWhiteSpace(t.Term) || t.Term.Length > 40 || string.IsNullOrWhiteSpace(t.Meaning) || t.Meaning.Length > 80) yield return "Each of \"recall.terms\" needs a \"term\" (up to 40 characters) and a \"meaning\" (up to 80).";
                else if ((t.Others ?? new()).All(o => string.IsNullOrWhiteSpace(o) || Same(o, t.Meaning))) yield return $"The recalled term \"{t.Term}\" needs \"others\": at least one wrong meaning to choose from.";
            }
            if (recall.Seconds is < 2 or > 30) yield return "\"recall.seconds\" must be 2 to 30.";
            if (recall.Choices is < 2 or > 4) yield return "\"recall.choices\" must be 2 to 4.";
        }
        if (c.Quizzes is { } quiz)
        {
            if (c.Terms is not { Count: > 1 }) yield return "\"quizzes\" are made from the key terms: give the video at least two \"terms\".";
            if (quiz.Questions is < 1 or > 3) yield return "\"quizzes.questions\" must be 1 to 3.";
            if (quiz.Choices is < 2 or > 4) yield return "\"quizzes.choices\" must be 2 to 4.";
            if (quiz.Seconds is < 2 or > 30) yield return "\"quizzes.seconds\" must be 2 to 30.";
        }
        int n = 0;
        foreach (var e in c.Exercises ?? new())
        {
            n++;
            if (string.IsNullOrWhiteSpace(e.Title) || e.Title.Length > 80) yield return $"Exercise {n} needs a \"title\" of up to 80 characters.";
            if (e.Level is { } level && LevelOf(level) < 0) yield return $"Exercise {n}: \"level\" is \"easy\", \"medium\" or \"hard\".";
            if (e.FileName is { Length: > 0 } name && (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.', ' ').Length == 0)) yield return $"Exercise {n}: \"fileName\" is a file's name only (\"Program.cs\").";
        }
        if (c.Exercises is { Count: > 20 }) yield return "\"exercises\" lists up to 20.";
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.ChapterLevel is { } hard)
            {
                if (LevelOf(hard) < 0) yield return $"Scene {i + 1}: \"chapterLevel\" is \"easy\", \"medium\" or \"hard\".";
                else if (string.IsNullOrWhiteSpace(s.Chapter)) yield return $"Scene {i + 1}: \"chapterLevel\" goes with the \"chapter\" the scene starts.";
            }
            if (s.Mistake is { } mistake && (string.IsNullOrWhiteSpace(mistake) || mistake.Length > 160)) yield return $"Scene {i + 1}: \"mistake\" must be 1 to 160 characters.";
            foreach (var l in s.Links ?? new())
                if (!WebAddress(l.Url)) yield return $"Scene {i + 1}: the link \"{l.Url}\" is not a full web address (https://…).";
        }
    }

    internal static IEnumerable<string> Problems(VideoPlaylist p)
    {
        if (p.Course is not { } course) yield break;
        if (course.First is < 1 or > 9999) yield return "\"course.first\" counts from 1.";
        if (course.Of is { } of && of < course.First - 1 + p.Videos.Count) yield return $"\"course.of\" is {of}, but the videos here go up to {course.First - 1 + p.Videos.Count}.";
        if (course.Gaps is { } gaps && (gaps.Count > 8 || gaps.Any(g => g is < 1 or > 500))) yield return "\"course.gaps\" lists up to 8 numbers of videos, each at least 1.";
        if (course.Known is { } known && known.Any(k => k.Length > 100)) yield return "\"course.known\": each line is up to 100 characters.";
    }
}
