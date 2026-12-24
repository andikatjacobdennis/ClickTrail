using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>The best moment shown first as a hook, before the intro.</summary>
public sealed class ColdOpen
{
    /// <summary>The scene to show (counted from 1).</summary>
    public int Scene { get; set; }
    /// <summary>Where in that scene's action to start (seconds).</summary>
    public double From { get; set; }
    /// <summary>How long the hook lasts.</summary>
    public double Seconds { get; set; } = 5;
    /// <summary>Keep the scene's narration (only when starting from its beginning). Off: the music and the action alone.</summary>
    public bool Narration { get; set; }
    /// <summary>A small label in the corner while it plays; "" for none.</summary>
    public string? Label { get; set; }
}

/// <summary>A recap card before the closing card, made from the chapter titles.</summary>
public sealed class RecapCard
{
    public string Title { get; set; } = "What you learned";
    /// <summary>Say the list aloud (in the video's voice) as each point appears.</summary>
    public bool Say { get; set; }
    /// <summary>Seconds each point stays alone before the next appears.</summary>
    public double PointSeconds { get; set; } = 1.2;
    /// <summary>
    /// Also a short card at the end of each chapter with the key terms said in it ("terms"), each with what it
    /// means, before the next chapter starts. A chapter whose words say none of them gets none.
    /// </summary>
    public bool Chapters { get; set; }
    /// <summary>The title of each chapter's card (its subtitle is the chapter's name).</summary>
    public string ChapterTitle { get; set; } = "Key terms";
}

/// <summary>
/// The goals card: "By the end you can…" after the intro, its goals one at a time, and the same card before the
/// closing card with each goal ticked off.
/// </summary>
public sealed class GoalsCard
{
    public string Title { get; set; } = "By the end you can";
    /// <summary>The goals, one line each ("store money exactly"); the chapter names when left out.</summary>
    public List<string>? Items { get; set; }
    /// <summary>The ticked-off card before the closing card (true unless set to false).</summary>
    public bool End { get; set; } = true;
    /// <summary>Say the goals aloud in the video's voice.</summary>
    public bool Say { get; set; }
    /// <summary>Seconds each goal stays alone before the next appears.</summary>
    public double PointSeconds { get; set; } = 1.2;
}

/// <summary>Something about the video's pace worth a look: a still picture, a long intro, a silence, a place for a break, a pace.</summary>
public sealed record PacingNote(int? Scene, double At, string Kind, string Text);

/// <summary>
/// Checks of a video's pace before it is rendered, as an editor watches a rough cut: pictures that stay still too
/// long, a long way to the first thing that teaches, long silences, stretches with nothing new (where a zoom, a picture
/// or a new view would win attention back), and how fast the narration goes.
/// </summary>
public static class Pacing
{
    /// <summary>A picture with nothing moving or appearing for longer than this feels stuck.</summary>
    public const double StillSeconds = 12;
    /// <summary>Viewers leave when the lesson takes longer than this to start.</summary>
    public const double IntroSeconds = 20;
    /// <summary>No voice for longer than this (outside a countdown or the end screen) feels like a mistake.</summary>
    public const double SilenceSeconds = 3;
    /// <summary>Something new for the eye every 20 to 40 seconds; past this, a break is suggested.</summary>
    public const double BreakSeconds = 40;
    /// <summary>A comfortable pace for a tutorial's narration when the video sets none.</summary>
    public const double UsualWordsPerMinute = 150;

    public static IReadOnlyList<PacingNote> Check(CompositionTimeline t)
    {
        var c = t.Composition;
        var notes = new List<PacingNote>();
        var changes = Changes(t);

        // A still picture: the longest wait inside each scene between things that move or appear.
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind == SceneKind.Card && (s.Layout == CardLayout.EndScreen || s.Countdown is > 0)) continue;
            if (s.Overlays.Any(o => o.Type == OverlayType.Countdown)) continue;
            double from = t.Starts[i], to = from + t.Lengths[i];
            var inside = changes.Where(x => x.At >= from && x.At < to).Select(x => x.At).Append(from).Append(to).Distinct().OrderBy(x => x).ToList();
            for (int k = 1; k < inside.Count; k++)
            {
                double gap = inside[k] - inside[k - 1];
                if (gap <= StillSeconds) continue;
                notes.Add(new PacingNote(i, inside[k - 1], "still",
                    $"Scene {i + 1} shows the same picture for {gap:0} s ({Clock(inside[k - 1])}–{Clock(inside[k])}): a zoom, a highlight or a move of the pointer there would keep it alive."));
                break;
            }
        }

        // The way to the first scene that teaches: anything but the opening cards.
        // A question card teaches, as a scene of code does.
        int first = c.Scenes.FindIndex(s => !(s.Kind == SceneKind.Card && s.Choices is null && (s.Role is "intro" or null)) || s.Chapter is { Length: > 0 } && s.Role is not "intro");
        if (first > 0 && t.Starts[first] > IntroSeconds)
            notes.Add(new PacingNote(first, t.Starts[first], "intro",
                $"The lesson starts {t.Starts[first]:0} s in (scene {first + 1}): keep the opening under {IntroSeconds:0} s, or show the best moment first (\"coldOpen\")."));

        // Silences between the voice's words, where nothing is meant to be quiet.
        var voice = Enumerable.Range(0, c.Scenes.Count)
            .Where(i => t.NarrationSeconds.ContainsKey(i))
            .Select(i => (Scene: i, From: t.Starts[i] + t.VoiceStart(i), To: t.Starts[i] + t.VoiceStart(i) + t.NarrationSeconds[i]))
            .OrderBy(x => x.From).ToList();
        for (int k = 1; k < voice.Count; k++)
        {
            double gap = voice[k].From - voice[k - 1].To;
            if (gap <= SilenceSeconds) continue;
            // Quiet on purpose: a countdown, an end screen, a freeze to read, or a stretch with music and action.
            bool meant = Enumerable.Range(voice[k - 1].Scene, voice[k].Scene - voice[k - 1].Scene + 1).Any(i =>
                c.Scenes[i].Countdown is > 0 || c.Scenes[i].Try || c.Scenes[i].Layout == CardLayout.EndScreen || c.Scenes[i].Freezes.Count > 0 || c.Scenes[i].SpeedUps.Count > 0 || c.Scenes[i].TimeCurve is not null
                || c.Scenes[i].Overlays.Any(o => o.Type == OverlayType.Countdown));
            if (meant) continue;
            // Something appearing on the screen while nobody speaks is showing, not dead air: what counts is the
            // longest stretch with neither words nor anything new.
            var marks = changes.Where(x => x.At > voice[k - 1].To && x.At < voice[k].From).Select(x => x.At)
                .Append(voice[k - 1].To).Append(voice[k].From).OrderBy(x => x).ToList();
            if (marks.Zip(marks.Skip(1), (a, b) => b - a).Max() <= SilenceSeconds) continue;
            notes.Add(new PacingNote(voice[k - 1].Scene, voice[k - 1].To, "silence",
                $"Nobody speaks for {gap:0.#} s ({Clock(voice[k - 1].To)}–{Clock(voice[k].From)}): shorten the scene, add a line, or let music carry it."));
        }

        // Attention: big changes (a new scene, a zoom, a picture, a punch-in, a freeze) every 20 to 40 seconds.
        var big = changes.Where(x => x.Big).Select(x => x.At).Append(0).Append(t.Duration).Distinct().OrderBy(x => x).ToList();
        for (int k = 1; k < big.Count; k++)
        {
            double gap = big[k] - big[k - 1];
            if (gap <= BreakSeconds) continue;
            var (scene, _) = t.At(big[k - 1] + 30);
            notes.Add(new PacingNote(scene, big[k - 1] + 30, "break",
                $"Nothing new appears for {gap:0} s from {Clock(big[k - 1])}: around {Clock(big[k - 1] + 30)} (scene {scene + 1}) a zoom, a picture or a new view would win attention back."));
        }

        // The narration's pace: words a minute in each scene against the target, when the video sets one.
        double target = c.Voice.WordsPerMinute ?? UsualWordsPerMinute;
        foreach (var (i, seconds) in c.Voice.WordsPerMinute is null ? Enumerable.Empty<KeyValuePair<int, double>>() : t.NarrationSeconds.OrderBy(x => x.Key))
        {
            if (seconds < 3 || c.Scenes[i].Narration is not { Length: > 0 } text) continue;
            int words = Words(text);
            double wpm = words / seconds * 60;
            if (Math.Abs(wpm - target) <= target * 0.15) continue;
            double pace = Math.Clamp((c.Scenes[i].Pace ?? c.Voice.Pace) * target / wpm, 0.5, 2);
            notes.Add(new PacingNote(i, t.Starts[i], "pace",
                $"Scene {i + 1} is said at {wpm:0} words a minute (target {target:0}): \"pace\": {pace.ToString("0.00", CultureInfo.InvariantCulture)} would bring it there."));
        }
        return notes.OrderBy(n => n.At).ToList();
    }

    /// <summary>
    /// When the first thing after the start of the video appears or moves (a later scene, a point, a zoom, the hand),
    /// at least <paramref name="after"/> seconds in; null when nothing does.
    /// </summary>
    public static double? FirstChange(CompositionTimeline t, double after) =>
        Changes(t).Where(x => x.At >= after).Select(x => (double?)x.At).DefaultIfEmpty(null).Min();

    /// <summary>How long each scene's narration takes, from its words and the voice's pace, without speaking it.</summary>
    public static Dictionary<int, double> EstimatedNarration(VideoComposition c) =>
        Enumerable.Range(0, c.Scenes.Count).Where(i => !string.IsNullOrWhiteSpace(c.Scenes[i].Narration))
            .ToDictionary(i => i, i => RecordedWithScreen(c, i) ?? ReadingSeconds(c.Scenes[i].Narration, c.Voice.WordsPerMinute ?? UsualWordsPerMinute) / Math.Clamp(c.Scenes[i].Pace ?? c.Voice.Pace, 0.5, 2));

    /// <summary>How long the voice of a scene is that was recorded with its screen: as long as the scene shows of it. Null for any other voice.</summary>
    internal static double? RecordedWithScreen(VideoComposition c, int scene) =>
        Footages.Speaks(c, scene) ? Footages.Of(c, c.Scenes[scene])?.Lasts(SceneClock.For(c.Scenes[scene])) : null;

    /// <summary>How long a narration takes to read at <paramref name="wordsPerMinute"/>.</summary>
    public static double ReadingSeconds(string? text, double wordsPerMinute = UsualWordsPerMinute) =>
        Words(text) / Math.Max(60, wordsPerMinute) * 60;

    public static int Words(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : VoiceMarks.Words(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    /// <summary>When something moves or appears, in video seconds; big ones change the whole view.</summary>
    private static List<(double At, bool Big)> Changes(CompositionTimeline t)
    {
        var c = t.Composition;
        var list = new List<(double, bool)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            double start = t.Starts[i];
            double Seen(double action) => start + t.SeenTime(i, action);
            list.Add((start, true));
            foreach (var z in s.Zooms) { list.Add((Seen(Math.Max(0, z.Start)), true)); if (z.End is { } e) list.Add((Seen(Math.Max(0, e)), true)); }
            foreach (var o in s.Overlays) list.Add((Seen(o.Start), o.Type is OverlayType.Image or OverlayType.Spotlight));
            if (s.PunchIn is { } punch) list.Add((Seen(punch.At), true));
            foreach (var f in s.Freezes) list.Add((Seen(f.At), true));
            foreach (var p in s.Points) if (p.Start is { } at) list.Add((Seen(at), false));
            for (int k = 0; k < s.Points.Count; k++) list.Add((start + t.PointStart(i, k), false));
            foreach (var at in t.Lesson(i)?.Diagram?.Nodes ?? Array.Empty<double>()) list.Add((Seen(at), false));
            // A question: its choices coming in, the ring ticking each second, and the answer.
            if (s.Choices is { } choices) for (int k = 0; k < choices.Count; k++) list.Add((start + 0.5 + 0.22 * k, false));
            foreach (var mark in t.Countdowns(i))
                for (double at = 0; at < mark.Seconds; at += 1) list.Add((start + mark.Start + at, false));
            if (t.RevealAt(i) is { } reveal) list.Add((start + reveal, true));
            if (s.Wrong is not null) list.Add((start + 0.8, true));                          // the right way comes in
            if (s.Asked is not null) list.Add((start + 0.35, false));                        // the question's bubble pops in
            if (s.Try) for (double at = 1; at < t.Lengths[i]; at += 1) list.Add((start + at, false));   // the time left counts down
            // Terminal and memory steps, and a code change, are something new on the screen.
            if (t.Lesson(i) is { } lesson)
            {
                foreach (var at in lesson.Steps) list.Add((Seen(at), false));
                if (lesson.Family is FigurePlan drawn)
                    foreach (var (from, to) in drawn.Sheet.Busy)
                        for (double at = from; at <= to; at += 1) list.Add((Seen(at), false));
                foreach (var f in lesson.Focus) list.Add((Seen(f.Start), f.Zoom));
                if (lesson.Diff is { } diff) list.Add((Seen(diff.ChangeAt), false));
                // A flow's items coming in and being stacked at the end; a stack of layers lifting apart and closing.
                if (lesson.Flow is { } flow)
                    foreach (var item in flow.Items) { list.Add((Seen(item.Made), false)); list.Add((Seen(item.Done), false)); }
                if (lesson.Layers is { } layers)
                {
                    list.Add((Seen(layers.Apart), true));
                    if (layers.Together is { } close) list.Add((Seen(close), true));
                    foreach (var stop in layers.Request?.Stops ?? Array.Empty<LayerRequestTimes.Stop>()) list.Add((Seen(stop.From), false));
                }
                // A chart building in, a part each moment, its values called out and its trend line drawn.
                if (lesson.Chart is { } chart)
                {
                    for (double at = chart.BuildStart; at < chart.BuildEnd; at += 0.5) list.Add((Seen(at), false));
                    foreach (var (from, _) in chart.Callouts) list.Add((Seen(from), false));
                    if (chart.Trend is { } trend) list.Add((Seen(trend), false));
                }
            }
            // Things coming in, moving, counting and playing, and the scene's own camera.
            if (t.Elements(i) is { } plan)
            {
                foreach (var p in plan.Items)
                {
                    if (p.Element.Type == ElementType.Adjust) continue;
                    list.Add((Seen(p.Start), p.Element.Type is ElementType.Image or ElementType.Compare));
                    foreach (double at in p.ItemTimes) list.Add((Seen(at), false));
                    foreach (var (_, from, _) in p.Phrases) list.Add((Seen(from), false));
                    double leaves = double.IsInfinity(p.End) ? t.Lengths[i] : p.End;
                    foreach (var (from, to) in p.Motion.Spans)
                        for (double at = from; at < Math.Min(to, leaves); at += 1) list.Add((Seen(at), false));
                    // A clip that plays, and what is always moving (snow, a flag, a clock).
                    if (p.Element.Clip is not null && p.Element.Play?.Play != "hold" || p.Element.Type is ElementType.Particles or ElementType.Bodies or ElementType.Flag or ElementType.Rope or ElementType.Timer)
                        for (double at = p.Start; at < Math.Min(leaves, p.Start + 120); at += 2) list.Add((Seen(at), false));
                    // A drawing moves while its drawings change.
                    if (p.Element is { Type: ElementType.Drawing, Drawing: { } film } && p.Element.Play?.Play != "hold" && film.Open(out _) is { Turns.Count: > 1 } reel)
                        for (double at = p.Start, to = Math.Min(leaves, at + Math.Min(120, (p.Element.Play ?? new()).Lasts(reel.Seconds(c.Canvas.Fps)))); at < to; at += 1) list.Add((Seen(at), false));
                }
                foreach (var (from, to) in plan.Camera?.Spans ?? Array.Empty<(double, double)>())
                    for (double at = from; at < to; at += 1) list.Add((Seen(at), at == from));
            }
            // The hand moving: every second of its moves counts as something happening.
            if (t.Hands[i] is { } hand)
                for (double at = 0; at < hand.Busy; at += 1) list.Add((Seen(at), false));
            if (s.Reveal && s.TypingSeconds is { } typing)
                for (double at = 0.3; at < 0.3 + typing; at += 1) list.Add((Seen(at), false));
            // Captions changing are not enough to call a picture alive; word-by-word captions are.
            if (c.Canvas.CaptionWords && t.NarrationSeconds.TryGetValue(i, out var said))
                for (double at = 0; at < said; at += 2) list.Add((start + t.VoiceStart(i) + at, false));
        }
        return list;
    }

    private static string Clock(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}");
}

/// <summary>A plain-language finding in the narration: where it is, what, and a plainer way.</summary>
public sealed record PlainNote(int Scene, string Kind, string Text);

/// <summary>
/// Checks narration for a worldwide audience: long sentences, words with a plainer everyday form, and idioms a viewer
/// who learnt English as another language may not know.
/// </summary>
public static class PlainLanguage
{
    /// <summary>Sentences longer than this are hard to follow when heard once.</summary>
    public const int LongSentence = 22;

    private static readonly Dictionary<string, string> Plainer = new(StringComparer.OrdinalIgnoreCase)
    {
        ["utilize"] = "use", ["utilise"] = "use", ["utilization"] = "use", ["commence"] = "start", ["terminate"] = "end or stop",
        ["approximately"] = "about", ["subsequently"] = "later", ["facilitate"] = "help", ["endeavour"] = "try", ["endeavor"] = "try",
        ["sufficient"] = "enough", ["numerous"] = "many", ["prior to"] = "before", ["in order to"] = "to", ["regarding"] = "about",
        ["purchase"] = "buy", ["obtain"] = "get", ["assist"] = "help", ["additional"] = "more", ["demonstrate"] = "show",
        ["indicate"] = "show", ["modify"] = "change", ["ascertain"] = "find out", ["nevertheless"] = "but", ["notwithstanding"] = "despite",
        ["henceforth"] = "from now on", ["therefore"] = "so", ["consequently"] = "so", ["furthermore"] = "also", ["moreover"] = "also",
        ["leverage"] = "use", ["paradigm"] = "model", ["robust"] = "strong", ["seamless"] = "smooth", ["seamlessly"] = "smoothly",
        ["optimal"] = "best", ["prioritize"] = "put first", ["initiate"] = "start", ["implement"] = "build or add", ["inquire"] = "ask",
        ["accomplish"] = "do", ["anticipate"] = "expect", ["comprehend"] = "understand", ["constitute"] = "make up", ["designate"] = "name",
        ["eliminate"] = "remove", ["encounter"] = "meet", ["equivalent"] = "equal", ["expedite"] = "speed up", ["in the event that"] = "if",
        ["at this point in time"] = "now", ["due to the fact that"] = "because", ["in spite of the fact that"] = "although",
        ["with regard to"] = "about", ["a number of"] = "some", ["the majority of"] = "most", ["whilst"] = "while", ["amongst"] = "among",
    };

    private static readonly string[] Idioms =
    {
        "piece of cake", "under the hood", "out of the box", "on the fly", "ballpark", "at the end of the day", "low-hanging fruit",
        "kill two birds", "bells and whistles", "hit the ground running", "in a nutshell", "touch base", "the whole nine yards",
        "a no-brainer", "no brainer", "rule of thumb", "back to square one", "cut corners", "get the ball rolling", "on the same page",
        "the bottom line", "call it a day", "go the extra mile", "a walk in the park", "behind the scenes", "by the book",
        "learn the ropes", "up and running", "nuts and bolts", "from scratch", "jump the gun", "hands down", "spot on", "a game changer",
        "game-changer", "rocket science", "the icing on the cake", "off the top of my head", "under the weather", "bite the bullet",
        "in the same boat", "out of the woods", "the elephant in the room", "the tip of the iceberg", "a deep dive", "deep dive",
        "boil the ocean", "move the needle", "circle back", "drill down", "heads up", "ring a bell", "make sense of", "on top of that",
        "long story short", "rinse and repeat", "easy peasy", "sweet spot", "silver bullet", "breathe new life",
    };

    public static IReadOnlyList<PlainNote> Check(VideoComposition c)
    {
        var notes = new List<PlainNote>();
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Narration is { Length: > 0 } text)
                foreach (var (kind, note) in Check(VoiceMarks.Words(text))) notes.Add(new PlainNote(i, kind, $"Scene {i + 1}: {note}"));
        return notes;
    }

    public static IEnumerable<(string Kind, string Text)> Check(string text)
    {
        var clean = Regex.Replace(text, @"\[pause\]", " ", RegexOptions.IgnoreCase);
        foreach (var sentence in Regex.Split(clean, @"(?<=[.!?])\s+"))
        {
            int words = Pacing.Words(sentence);
            if (words > LongSentence)
                yield return ("long", $"a sentence of {words} words (\"{Start(sentence)}…\"): split it in two; a heard sentence is best under {LongSentence} words.");
        }
        string lower = " " + Regex.Replace(clean.ToLowerInvariant(), @"[^\p{L}\p{N}'\- ]+", " ") + " ";
        foreach (var (hard, plain) in Plainer)
            if (lower.Contains(" " + hard + " ", StringComparison.Ordinal))
                yield return ("word", $"\"{hard}\": \"{plain}\" is plainer.");
        foreach (var idiom in Idioms)
            if (lower.Contains(" " + idiom + " ", StringComparison.Ordinal) || lower.Contains(" " + idiom + "s ", StringComparison.Ordinal))
                yield return ("idiom", $"\"{idiom}\" is an idiom some viewers will not know: say what it means.");
    }

    private static string Start(string sentence)
    {
        var words = sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Take(6));
    }
}

/// <summary>A first composition from a written script, to see its shape and length before the screens are made.</summary>
public static class RoughCut
{
    /// <summary>
    /// One placeholder scene per paragraph, read in the video's voice and lasting as long as reading it takes at
    /// <paramref name="wordsPerMinute"/>; a line starting with # begins a chapter with a title card. A title card opens
    /// it and a closing card ends it.
    /// </summary>
    public static VideoComposition FromScript(string script, string? title = null, double wordsPerMinute = Pacing.UsualWordsPerMinute)
    {
        if (string.IsNullOrWhiteSpace(script)) throw new InvalidDataException("The script is empty.");
        var lines = script.Replace("\r\n", "\n").Split('\n');
        var c = new VideoComposition { Title = title, Voice = { WordsPerMinute = wordsPerMinute } };
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = "intro", Title = title ?? "Title", Seconds = 3 });
        string? chapter = null;
        var paragraph = new StringBuilder();
        void Flush()
        {
            var text = Regex.Replace(paragraph.ToString(), @"\s+", " ").Trim();
            paragraph.Clear();
            if (text.Length == 0) return;
            // The placeholder shows what the scene is about until a screen or picture replaces it.
            var first = text.Split(new[] { '.', '!', '?', ':' }, 2)[0].Trim();
            c.Scenes.Add(new Scene
            {
                Kind = SceneKind.Card, Layout = CardLayout.Left, Title = first.Length > 60 ? first[..57].TrimEnd() + "…" : first,
                Subtitle = "Placeholder: show the screen here", Narration = text, Chapter = chapter,
                Seconds = Math.Max(2, Math.Round(Pacing.ReadingSeconds(text, wordsPerMinute) + 0.8, 1)),
            });
            chapter = null;
        }
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                Flush();
                var heading = line.TrimStart('#').Trim();
                if (heading.Length == 0) continue;
                if (title is null && c.Scenes.Count == 1 && line.StartsWith("# ", StringComparison.Ordinal) && !line.StartsWith("##", StringComparison.Ordinal))
                {
                    c.Title = heading;
                    c.Scenes[0].Title = heading;
                    continue;
                }
                c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = heading, Chapter = heading, Seconds = 2.5 });
                continue;
            }
            if (line.Length == 0) { Flush(); continue; }
            paragraph.Append(' ').Append(line);
        }
        Flush();
        if (c.Scenes.Count == 1) throw new InvalidDataException("The script has no paragraphs to make scenes from.");
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thanks for watching", Seconds = 3 });
        return c;
    }
}

/// <summary>
/// The cold open and the recap card: scenes the video gains before it is laid out, from its "coldOpen" and "recap"
/// settings. Each scene keeps the number it had, so your recordings (scene-NN) and thumbnails still find it.
/// </summary>
public static class Restructure
{
    public static VideoComposition Apply(VideoComposition composition, List<string>? notes = null)
    {
        if (composition.ColdOpen is null && composition.Recap is null && composition.Goals is null && !Courses.Adds(composition) && !composition.Voice.Describe
            && !composition.Scenes.Any(s => (s.Try || s.Asked is not null) && s.Chapter is null)) return composition;
        var c = DeliveryPresets.Copy(composition);
        for (int i = 0; i < c.Scenes.Count; i++) c.Scenes[i].Number = composition.Scenes[i].Number ?? i + 1;
        // What is drawn, in words, for the audio-description track: where a scene has no description of its own.
        if (c.Voice.Describe)
        {
            foreach (var s in c.Scenes) if (string.IsNullOrWhiteSpace(s.Description) && SceneWords.Drawn(s)) s.Description = SceneWords.For(s);
            c.Voice.Describe = false;
        }
        // Pause and try: a chapter of its own, so viewers can find the task again.
        foreach (var s in c.Scenes) if (s.Try && s.Chapter is null) s.Chapter = c.Phrase("Try it");
        // A viewer's question: the first of a row starts "Your questions".
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i] is { Asked: not null, Chapter: null } asked && (i == 0 || c.Scenes[i - 1].Asked is null)) asked.Chapter = c.Phrase("Your questions");
        // A question at the end of each chapter, before the card with what its terms mean.
        if (composition.Quizzes is { } quiz)
        {
            var cards = Courses.QuizScenes(c, quiz);
            foreach (var group in cards.GroupBy(x => x.At).OrderByDescending(g => g.Key)) c.Scenes.InsertRange(group.Key, group.Select(x => x.Card));
            if (cards.Count > 0) notes?.Add(cards.Count == 1 ? "One question was added, at the end of a chapter." : $"{cards.Count} questions were added at the ends of chapters.");
        }
        if (composition.Recap is { Chapters: true } chapterRecap)
        {
            var cards = ChapterRecaps(c, chapterRecap);
            // From the last, so the places of the earlier ones stay where they were.
            foreach (var (at, end) in cards.OrderByDescending(x => x.At)) c.Scenes.Insert(at, end);
            if (cards.Count > 0) notes?.Add($"A card with the key terms ends {cards.Count} chapter{(cards.Count == 1 ? "" : "s")}.");
        }
        // Terms of earlier videos, asked again before the recap (or after the intro).
        var remembered = composition.Recall is { } recall ? Courses.RecallScenes(c, recall) : new List<Scene>();
        bool askedFirst = composition.Recall?.At.Trim().Equals("start", StringComparison.OrdinalIgnoreCase) == true;
        if (!askedFirst) c.Scenes.InsertRange(Closing(c), remembered);
        if (composition.Recap is { } recap && RecapScene(c, recap) is { } card) c.Scenes.Insert(Closing(c), card);
        if (Courses.ExerciseScene(c) is { } exercises) c.Scenes.Insert(Closing(c), exercises);
        if (askedFirst) c.Scenes.InsertRange(c.Scenes.FindIndex(s => s.Role == "intro") + 1, remembered);
        if (composition.Goals is { } goals && GoalsScenes(c, goals) is { } made)
        {
            if (goals.End) c.Scenes.Insert(Closing(c), made.End);
            int intro = c.Scenes.FindIndex(s => s.Role == "intro");
            c.Scenes.Insert(intro + 1, made.Start);
        }
        if (composition.Place is { } place) c.Scenes.Insert(c.Scenes.FindIndex(s => s.Role == "intro") + 1, Courses.PlaceScene(c, place, c.Brand.Accent));
        if (composition.ColdOpen is { } open)
        {
            int index = open.Scene - 1;
            if (index < 0 || index >= composition.Scenes.Count)
                throw new InvalidDataException($"\"coldOpen\": scene {open.Scene} is not one of the video's {composition.Scenes.Count} scenes.");
            var hook = DeliveryPresets.Copy(new VideoComposition { Scenes = { composition.Scenes[index] } }).Scenes[0];
            hook.Number = composition.Scenes[index].Number ?? index + 1;
            hook.ActionFrom = open.From > 0 ? open.From : null;
            hook.CutAt = Math.Clamp(open.Seconds, 1, 30);
            hook.Seconds = Math.Min(hook.Seconds, hook.CutAt.Value);
            bool talk = open.Narration && open.From <= 0;
            if (!talk)
            {
                hook.Narration = null;
                hook.NarrationFile = null;
                hook.NoRecording = true;
                hook.Translations = null;
                hook.Description = null;
            }
            hook.Countdown = null;
            hook.Overlays.RemoveAll(o => o.Type == OverlayType.Countdown);   // a short clip has no time to think in
            hook.Role = null;
            hook.Chapter = composition.Scenes.Any(s => s.Chapter is { Length: > 0 }) ? c.Phrase("Coming up") : null;
            hook.Transition = TransitionKind.Cut;
            hook.VoiceEarly = null;   // the video starts with it, and it is cut before any voice could carry on
            hook.VoiceCarry = null;
            hook.Label = open.Label ?? c.Phrase("Coming up");
            // The intro after the hook comes in with a quick zoom.
            if (c.Scenes[0].Transition == TransitionKind.Cut) c.Scenes[0].Transition = TransitionKind.Zoom;
            c.Scenes.Insert(0, hook);
            notes?.Add($"The video opens on {hook.CutAt:0.#} s of scene {open.Scene} as a hook.");
        }
        c.ColdOpen = null;
        c.Recap = null;
        c.Goals = null;
        c.Place = null;
        c.Recall = null;
        c.Quizzes = null;
        c.Exercises = null;
        return c;
    }

    /// <summary>Where the closing cards start (the outro and the end screen): what ends the lesson goes before them.</summary>
    private static int Closing(VideoComposition c)
    {
        int at = c.Scenes.Count;
        while (at > 0 && c.Scenes[at - 1] is { Kind: SceneKind.Card } s && (s.Role == "outro" || s.Layout == CardLayout.EndScreen)) at--;
        return at;
    }

    /// <summary>
    /// Each chapter that teaches: its scenes (from the first to before the last), its name, and the key terms its words
    /// say, in the order first said; a term belongs to the first chapter that says it.
    /// </summary>
    internal static List<(int From, int To, string Chapter, List<KeyTerm> Terms)> ChapterTerms(VideoComposition c)
    {
        var found = new List<(int, int, string, List<KeyTerm>)>();
        int closing = Closing(c);
        var heads = Enumerable.Range(0, closing)
            .Where(i => c.Scenes[i].Chapter is { Length: > 0 } name && c.Scenes[i].Role is not ("intro" or "outro") && !NotAChapter(c, name)).ToList();
        var said = new HashSet<KeyTerm>();
        for (int k = 0; k < heads.Count; k++)
        {
            int from = heads[k];
            int to = k + 1 < heads.Count ? heads[k + 1] : closing;
            // A later scene with a chapter not counted as one (an outro's "Thanks"): the chapter ends there.
            for (int i = from + 1; i < to; i++) if (c.Scenes[i].Chapter is { Length: > 0 }) { to = i; break; }
            string words = string.Join(" ", c.Scenes.Skip(from).Take(to - from).Select(s => s.Narration ?? ""));
            found.Add((from, to, c.Scenes[from].Chapter!.Trim(), (c.Terms ?? new())
                .Select(t => (Term: t, At: FirstSaid(words, t.Say is { Length: > 0 } say ? say : t.Term)))
                .Where(x => x.At >= 0 && x.Term.Term.Length > 0 && said.Add(x.Term))
                .OrderBy(x => x.At).Select(x => x.Term).ToList()));
        }
        return found;
    }

    private static readonly string[] MadeChapters = { "Coming up", "Recap", "Exercises", "Try it", "Your questions" };

    /// <summary>A chapter that teaches nothing itself: a greeting, a goodbye, or one ClickTrail made (in the video's words too).</summary>
    private static bool NotAChapter(VideoComposition c, string name) =>
        Regex.IsMatch(name.Trim(), @"^(intro|introduction|welcome|outro|goodbye|thanks?( for watching)?|coming up|recap|exercises|try it|your questions)$", RegexOptions.IgnoreCase)
        || c.Phrases is not null && MadeChapters.Any(m => c.Phrase(m).Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The card at the end of each chapter: the key terms its words say, in the order first said, each with what it
    /// means. Returned with the place it goes (the index of the scene it comes before).
    /// </summary>
    internal static List<(int At, Scene Card)> ChapterRecaps(VideoComposition c, RecapCard recap)
    {
        var found = new List<(int, Scene)>();
        double each = Math.Clamp(recap.PointSeconds, 0.4, 5);
        foreach (var (_, to, chapter, all) in ChapterTerms(c))
        {
            var inChapter = all.Take(6).ToList();
            if (inChapter.Count == 0) continue;
            var card = new Scene
            {
                Kind = SceneKind.Card, Layout = CardLayout.Left, Title = c.PhraseOr(recap.ChapterTitle, "Key terms"), Subtitle = chapter, NoRecording = true,
                Seconds = 1.2 + each * inChapter.Count + 1.5,
                Points = inChapter.Select((t, n) => new CardPoint
                {
                    Text = t.Meaning is { Length: > 0 } m ? $"{t.Term}: {m}" : t.Term,
                    Start = recap.Say ? null : 0.8 + each * n,
                }).ToList(),
            };
            if (recap.Say)
                card.Narration = c.Phrase("The key terms in {0}: {1}.", chapter, c.Listed(inChapter.Select(Spoken).ToList()));
            found.Add((to, card));
        }
        return found;

        static string Spoken(KeyTerm t) => t.Say is { Length: > 0 } say ? say : t.Term;
    }

    /// <summary>Where <paramref name="term"/> is first written in <paramref name="words"/> as a whole word (any case), or -1.</summary>
    private static int FirstSaid(string words, string term)
    {
        if (term.Trim().Length == 0) return -1;
        var m = Regex.Match(words, @"(?<![\w])" + Regex.Escape(term.Trim()) + @"(?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success ? m.Index : -1;
    }

    /// <summary>The chapter names of a video, in order, each once: not its intro, outro or "coming up".</summary>
    public static List<string> ChapterNames(VideoComposition c) =>
        c.Scenes.Where(s => s.Role is not ("intro" or "outro") && s.Chapter is { Length: > 0 })
            .Select(s => s.Chapter!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !NotAChapter(c, x)).ToList();

    /// <summary>The goals card after the intro and its ticked-off copy for the end; null with no goals.</summary>
    internal static (Scene Start, Scene End)? GoalsScenes(VideoComposition c, GoalsCard goals)
    {
        var items = goals.Items?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() ?? ChapterNames(c);
        if (items.Count == 0) return null;
        double each = Math.Clamp(goals.PointSeconds, 0.4, 5);
        Scene Card(bool end)
        {
            var card = new Scene
            {
                Kind = SceneKind.Card, Layout = CardLayout.Left, Title = c.PhraseOr(goals.Title, "By the end you can"), NoRecording = true, Ticks = end,
                Subtitle = c.Phrase(end ? "Done" : "Goals"),
                Seconds = 1.2 + each * items.Count + 1.5,
                Points = items.Select((x, k) => new CardPoint { Text = x, Start = goals.Say ? null : 0.8 + each * k }).ToList(),
            };
            if (goals.Say)
                card.Narration = c.Phrase(end ? "Now you can {0}." : "By the end of this video, you can {0}.", c.Listed(items));
            return card;
        }
        return (Card(false), Card(true));
    }

    /// <summary>The recap card: a title and the chapter names, one at a time, optionally said aloud.</summary>
    internal static Scene? RecapScene(VideoComposition c, RecapCard recap)
    {
        var chapters = ChapterNames(c);
        if (chapters.Count < 2) return null;
        double each = Math.Clamp(recap.PointSeconds, 0.4, 5);
        var card = new Scene
        {
            // Made here, it has no recording of yours: scene-NN of its place is another scene's.
            Kind = SceneKind.Card, Layout = CardLayout.Left, Title = c.PhraseOr(recap.Title, "What you learned"), Chapter = c.Phrase("Recap"), NoRecording = true,
            Seconds = 1.2 + each * chapters.Count + 1.5,
            Points = chapters.Select((x, k) => new CardPoint { Text = x, Start = recap.Say ? null : 0.8 + each * k }).ToList(),
        };
        if (recap.Say)
            card.Narration = c.Phrase("To recap, you learned about {0}.", c.Listed(chapters));
        return card;
    }
}

/// <summary>A teaser: a quick look at each chapter, a few seconds each, to share before or with the full video.</summary>
public static class Teaser
{
    public static VideoComposition Cut(VideoComposition composition, double secondsEach = 3, List<string>? notes = null)
    {
        var c = DeliveryPresets.Copy(composition);
        var chapters = new List<(int Index, string Name)>();
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Chapter is { Length: > 0 } name && c.Scenes[i].Role is not ("intro" or "outro"))
            {
                // The chapter's first scene with a screen, code or picture: a title card says little on its own.
                int pick = i;
                for (int k = i; k < c.Scenes.Count && (k == i || c.Scenes[k].Chapter is null); k++)
                    if (c.Scenes[k].Kind != SceneKind.Card) { pick = k; break; }
                chapters.Add((pick, name.Trim()));
            }
        if (chapters.Count == 0) throw new InvalidDataException("A teaser is made from the chapters, and this video has none: give scenes a \"chapter\".");
        double each = Math.Clamp(secondsEach, 1.5, 8);
        var scenes = new List<Scene>
        {
            new() { Kind = SceneKind.Card, Title = c.Title ?? "Coming soon", Seconds = 2, Transition = TransitionKind.Cut, NoRecording = true },
        };
        foreach (var (index, name) in chapters)
        {
            var s = DeliveryPresets.Copy(new VideoComposition { Scenes = { c.Scenes[index] } }).Scenes[0];
            s.Number = composition.Scenes[index].Number ?? index + 1;
            // From just before the scene's first click, zoom or call-out, so each clip shows something happening.
            double moment = Moment(s);
            s.ActionFrom = moment > 0.6 ? moment - 0.6 : null;
            s.CutAt = each;
            s.Seconds = each;
            s.Narration = null;
            s.NarrationFile = null;
            s.NoRecording = true;
            s.Translations = null;
            s.Description = null;
            s.Countdown = null;
            s.Overlays.RemoveAll(o => o.Type == OverlayType.Countdown);
            s.Chapter = null;
            s.Role = null;
            s.Label = name;
            s.Transition = TransitionKind.Zoom;
            // Without its words, a clip has no voice to start early or carry on.
            s.VoiceEarly = null;
            s.VoiceCarry = null;
            scenes.Add(s);
        }
        scenes.Add(new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Watch the full lesson", Subtitle = c.Title, Seconds = 2.5, Transition = TransitionKind.Zoom, NoRecording = true });
        c.Scenes = scenes;
        c.Canvas.Captions = false;
        c.ColdOpen = null;
        c.Recap = null;
        c.Languages = null;
        c.Music ??= new MusicLayer { Style = "upbeat" };
        notes?.Add($"A teaser of {chapters.Count} chapters, {each:0.#} s each.");
        return c;
    }

    /// <summary>The first moment something happens in a scene's action: a click, a zoom or a call-out.</summary>
    internal static double Moment(Scene s)
    {
        var times = s.Overlays.Select(o => o.Start).Concat(s.Zooms.Select(z => z.Start)).Where(x => x >= 0).ToList();
        return times.Count > 0 ? times.Min() : 0;
    }
}

/// <summary>Where the beats of the music fall, so cuts can land on them.</summary>
public static class Beats
{
    /// <summary>The beat of a generated music style, in seconds.</summary>
    public static double? OfStyle(string? style) => style?.Trim().ToLowerInvariant() switch
    {
        "calm" or "bright" => 0.75,  // 80 beats a minute
        "upbeat" => 0.5,             // 120
        "focused" => 1.0,            // 60
        _ => null,
    };

    /// <summary>
    /// The beat of recorded music: how far apart the beats are and where the first falls (seconds), found from where
    /// the sound gets suddenly louder; null when no steady beat between 40 and 180 a minute stands out.
    /// </summary>
    public static (double Origin, double Seconds)? Find(PcmAudio music, double seconds = 60)
    {
        // The low drum alone says it best, when most of its hits keep to an even grid.
        if (DrumBeat.Find(music) is { Good: true } drums) return (drums.Origin, drums.Seconds);
        int per = Math.Max(1, (int)(music.SampleRate * 0.01));
        double hop = per / (double)music.SampleRate;           // about 10 ms, exactly a whole number of samples
        var samples = music.Samples;
        int frames = (int)Math.Min(samples.Length / per, seconds / hop);
        if (frames < 400) return null;
        // How much louder each 10 ms is than the one before (only rises count).
        var energy = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int k = f * per; k < (f + 1) * per; k++) sum += (double)samples[k] * samples[k];
            energy[f] = Math.Log10(1 + sum / per);
        }
        var onset = new double[frames];
        for (int f = 1; f < frames; f++) onset[f] = Math.Max(0, energy[f] - energy[f - 1]);
        double mean = onset.Average();
        for (int f = 0; f < frames; f++) onset[f] -= mean;
        // The repeat that matches best, from 0.33 s (180 a minute) to 1.5 s (40 a minute).
        double total = onset.Sum(x => x * x);
        if (total <= 0) return null;
        int lo = (int)Math.Ceiling(0.33 / hop), hi = (int)Math.Floor(1.5 / hop);
        var scores = new double[hi + 2];
        int best = 0;
        for (int lag = lo - 1; lag <= hi + 1; lag++)
        {
            double score = 0;
            for (int f = lag; f < frames; f++) score += onset[f] * onset[f - lag];
            scores[lag] = score / (frames - lag);
            if (lag >= lo && lag <= hi && (best == 0 || scores[lag] > scores[best])) best = lag;
        }
        if (best == 0 || scores[best] * frames / total < 0.15) return null;
        // Between whole steps: the top of a curve through the best and its neighbours, so the beats do not drift.
        double a = scores[best - 1], b = scores[best], c = scores[best + 1], bend = a - 2 * b + c;
        double period = best + (bend < 0 ? Math.Clamp(0.5 * (a - c) / bend, -0.5, 0.5) : 0);
        // Where the beats fall: the offset whose every beat lands on the most rise.
        int phase = 0;
        double phaseScore = double.MinValue;
        for (int p = 0; p < (int)Math.Ceiling(period); p++)
        {
            double score = 0;
            for (int k = 0; ; k++)
            {
                int f = (int)Math.Round(p + k * period);
                if (f >= frames) break;
                score += onset[f];
            }
            if (score > phaseScore) (phaseScore, phase) = (score, p);
        }
        return (phase * hop, period * hop);
    }

    /// <summary>The first beat at or after <paramref name="time"/> on a grid starting at <paramref name="origin"/>.</summary>
    public static double Next(double time, double origin, double beat) =>
        beat <= 0 ? time : origin + Math.Ceiling((time - origin) / beat - 1e-6) * beat;
}

/// <summary>One take of a recording: its file, its take number (1 when unnumbered) and whether it is marked as the one to use.</summary>
public sealed record Take(string Path, int Number, bool Best);

/// <summary>A part of a scene's recording (the whole scene, or one sentence) and the takes made of it.</summary>
public sealed record RecordedPart(int Sentence, IReadOnlyList<Take> Takes);

/// <summary>
/// Your narration recorded a sentence at a time, with as many takes as you like: scene-03-2.wav is the second
/// sentence of scene 3, scene-03-2-take2.wav another try at it, and -best marks the one to keep. Without a mark the
/// best take is chosen by how it sounds: not clipped, not too quiet, little background noise, and close to the time
/// the sentence takes to read.
/// </summary>
public static class Retakes
{
    private static readonly Regex Name = new(@"^scene-(?<n>\d+)(?:-(?<s>\d+))?(?:-take(?<t>\d+))?(?<best>-best)?\.(wav|m4a|mp3|wma|aac)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The parts of scene <paramref name="number"/>'s recording in the folder, in order. One file a sentence when there are
    /// any; whole-scene takes instead when they were made more recently.
    /// </summary>
    public static IReadOnlyList<RecordedPart> Find(string folder, int number)
    {
        var whole = new List<(Take Take, DateTime When)>();
        var sentences = new SortedDictionary<int, List<(Take Take, DateTime When)>>();
        foreach (var path in Directory.EnumerateFiles(folder, $"scene-*"))
        {
            var m = Name.Match(System.IO.Path.GetFileName(path));
            if (!m.Success || int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) != number) continue;
            var take = new Take(path, m.Groups["t"].Success ? int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture) : 1, m.Groups["best"].Success);
            var when = File.GetLastWriteTimeUtc(path);
            if (!m.Groups["s"].Success) whole.Add((take, when));
            else
            {
                int s = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
                if (!sentences.TryGetValue(s, out var list)) sentences[s] = list = new();
                list.Add((take, when));
            }
        }
        static IReadOnlyList<Take> Ordered(IEnumerable<(Take Take, DateTime When)> takes) =>
            takes.OrderBy(x => x.Take.Number).ThenBy(x => x.Take.Path, StringComparer.OrdinalIgnoreCase).Select(x => x.Take).ToList();
        bool useWhole = whole.Count > 0 && (sentences.Count == 0 || whole.Max(x => x.When) > sentences.Values.SelectMany(x => x).Max(x => x.When));
        if (useWhole) return new[] { new RecordedPart(0, Ordered(whole)) };
        return sentences.Select(p => new RecordedPart(p.Key, Ordered(p.Value))).ToList();
    }

    /// <summary>The sentences of a narration, as a recording is split into them (the recording script lists them the same way).</summary>
    public static IReadOnlyList<string> Sentences(string? narration) =>
        string.IsNullOrWhiteSpace(narration) ? Array.Empty<string>()
            : Regex.Split(Regex.Replace(narration, @"\[pause\]", " ", RegexOptions.IgnoreCase).Trim(), @"(?<=[.!?])\s+")
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

    /// <summary>
    /// How good a take sounds (higher is better): clipping costs most, then being far too quiet, background noise, and a
    /// length far from <paramref name="expected"/> seconds. Later takes win a tie: a take is usually made again for a reason.
    /// </summary>
    public static double Score(PcmAudio take, double? expected, int number)
    {
        var s = take.Samples;
        if (s.Length == 0) return double.MinValue;
        int clipped = 0, peak = 0;
        foreach (var x in s)
        {
            int a = Math.Abs((int)x);
            if (a >= 32000) clipped++;
            if (a > peak) peak = a;
        }
        double score = -400.0 * clipped / s.Length;
        double peakDb = 20 * Math.Log10(Math.Max(1, peak) / 32768.0);
        if (peakDb < -24) score -= (-24 - peakDb) / 3;
        // The background: the quietest tenth of 20 ms pieces.
        int per = Math.Max(1, take.SampleRate / 50);
        var levels = new List<double>();
        for (int from = 0; from + per <= s.Length; from += per)
        {
            double sum = 0;
            for (int k = from; k < from + per; k++) sum += (double)s[k] * s[k];
            levels.Add(10 * Math.Log10(Math.Max(1e-9, sum / per / (32768.0 * 32768.0))));
        }
        if (levels.Count > 0)
        {
            levels.Sort();
            double floor = levels[levels.Count / 10];
            score -= Math.Max(0, floor + 55) / 5;
        }
        if (expected is > 0 and var e) score -= Math.Abs(take.Seconds - e) / e * 3;
        return score + number * 0.05;
    }

    /// <summary>
    /// The take to keep of each part: the one marked -best, else the best sounding. <paramref name="read"/> reads a file;
    /// <paramref name="notes"/> says which was kept where there was a choice.
    /// </summary>
    public static IReadOnlyList<PcmAudio> Choose(IReadOnlyList<RecordedPart> parts, string? narration, Func<string, PcmAudio> read, int scene, List<string>? notes = null)
    {
        var sentences = Sentences(narration);
        bool bySentence = parts.Count > 1 || parts.Count == 1 && parts[0].Sentence > 0;
        var kept = new List<PcmAudio>();
        foreach (var part in parts)
        {
            if (part.Takes.FirstOrDefault(t => t.Best) is { } marked) { kept.Add(read(marked.Path)); continue; }
            if (part.Takes.Count == 1) { kept.Add(read(part.Takes[0].Path)); continue; }
            double? expected = bySentence && part.Sentence >= 1 && part.Sentence <= sentences.Count && parts.Count == sentences.Count
                ? Pacing.ReadingSeconds(sentences[part.Sentence - 1]) : !bySentence ? Pacing.ReadingSeconds(narration) : null;
            var scored = part.Takes.Select(t => (Take: t, Audio: read(t.Path))).Select(x => (x.Take, x.Audio, Score: Score(x.Audio, expected, x.Take.Number))).ToList();
            var best = scored.OrderByDescending(x => x.Score).First();
            kept.Add(best.Audio);
            string what = bySentence ? $"sentence {part.Sentence}" : "the scene";
            notes?.Add($"Scene {scene}: take {best.Take.Number} of {what} kept from {part.Takes.Count} takes.");
        }
        return kept;
    }

    /// <summary>Sentences joined into one narration: each trimmed of silence at its ends, with a short natural gap between.</summary>
    public static PcmAudio Join(IReadOnlyList<PcmAudio> parts, double gap = 0.35)
    {
        if (parts.Count == 1) return parts[0];
        int rate = parts.Max(p => p.SampleRate);
        var all = new List<short>();
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i].Resample(rate).Samples;
            int from = 0, to = p.Length;
            while (from < to && Math.Abs((int)p[from]) < 180) from++;      // about −45 dB
            while (to > from && Math.Abs((int)p[to - 1]) < 180) to--;
            // A few milliseconds of the quiet kept, so the first and last sounds are not cut off.
            from = Math.Max(0, from - rate / 50);
            to = Math.Min(p.Length, to + rate / 20);
            if (i > 0) all.AddRange(new short[(int)(gap * rate)]);
            for (int k = from; k < to; k++) all.Add(p[k]);
        }
        return new PcmAudio(rate, all.ToArray());
    }
}
