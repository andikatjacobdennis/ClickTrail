using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>
/// The text of a scene with a voice recorded with its screen: whatever is done to the video, each scene has the words that are heard in it, and each word is where it
/// is said in the recording.
/// </summary>
public class SpokenTextTests
{
    private const double Lasts = 60;

    /// <summary>What was said while the screen was recorded, in seconds of its video.</summary>
    private static readonly List<TimedWord> Said = MadeSpeech.Timed(MadeSpeech.Words(170), start: 0.8, word: 0.36, pause: 0.7).Where(w => w.End < Lasts - 0.5).ToList();
    private static readonly IReadOnlyList<(double Start, double End)> Voiced = SpeechTiming.Voiced(new MadeSpeech().Sound(Lasts, Said));

    private static string Num(double x) => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A video of one recording: a scene for each stretch.</summary>
    private static JsonObject Video(params (double From, double To, string More)[] scenes) => SceneEdits.Read($$"""
        { "schema": "clicktrail.video.v1", "title": "T", "screenRecordings": [ { "clip": "screen.mp4", "microphone": { "file": "voice.wav" } } ],
          "scenes": [ {{string.Join(",", scenes.Select(s => $$"""{ "kind": "footage", "footage": { "from": {{Num(s.From)}}, "to": {{Num(s.To)}} }{{(s.More.Length > 0 ? ", " + s.More : "")}} }"""))}} ] }
        """);

    private static VideoComposition Read(JsonObject c, string after = "")
    {
        var read = VideoComposition.FromJson(c.ToJsonString());
        Assert.True(!read.Validate().Any(), $"{after}: {string.Join(" ", read.Validate())}\n{c.ToJsonString()}");
        return read;
    }

    /// <summary>Laid out as the editor does it: before anybody has looked at the voice, or when it is known where it speaks.</summary>
    private static CompositionTimeline Lay(JsonObject c, bool looked = false, string after = "")
    {
        var read = Read(c, after);
        if (!looked) return new CompositionTimeline(read, Pacing.EstimatedNarration(read));
        var voiced = Enumerable.Range(0, read.Scenes.Count).Where(i => Footages.Speaks(read, i))
            .ToDictionary(i => i, i => SpokenScenes.OnScreen(i + 1, Said, Voiced, Footages.Of(read, read.Scenes[i])!, SceneClock.For(read.Scenes[i])).Voiced);
        return new CompositionTimeline(read, Pacing.EstimatedNarration(read), voiced: voiced);
    }

    /// <summary>Gives every scene the words that are heard in it, each with its time.</summary>
    private static JsonObject Written(JsonObject c, bool each = true)
    {
        var read = Read(c);
        for (int i = 0; i < read.Scenes.Count; i++)
        {
            if (!Footages.Speaks(read, i)) continue;
            var heard = SpokenScenes.OnScreen(i + 1, Said, Voiced, Footages.Of(read, read.Scenes[i])!, SceneClock.For(read.Scenes[i]));
            if (SpokenScenes.Of(heard, read.Scenes[i], again: true) is not { } w) continue;
            if (each) w = w with { Times = heard.Words.Select(x => new WordTime { Word = LessonSchedule.Bare(x.Text), At = Math.Round(x.Start, 3) }).ToList() };
            SpokenScenes.Put(c, w);
        }
        return c;
    }

    /// <summary>Each scene has the words that are heard in it, and each is where it is said.</summary>
    /// <param name="all">False when the video may show more of the recording than is written down.</param>
    /// <param name="cut">So many words may be off by up to a whole one, or on the other side of a cut that went through them.</param>
    private static void Fits(JsonObject c, double near = 0.012, bool all = true, string after = "", bool looked = false, int cut = 0)
    {
        var t = Lay(c, looked, after);
        var off = new List<string>();
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
        {
            if (!Footages.Speaks(t.Composition, i)) continue;
            var clock = SceneClock.For(t.Composition.Scenes[i]);
            var shown = Footages.Of(t.Composition, t.Composition.Scenes[i])!;
            var stretches = FootageSound.Heard(shown, clock);
            var heard = SpokenScenes.OnScreen(i + 1, Said, Voiced, shown, clock).Words;
            var text = t.NarrationWords(i);
            string where = $"{after}: scene {i + 1} ({Num(shown.From)}-{Num(shown.To)}) of {c.ToJsonString()}";
            var (said, written) = (Plain(heard).Split(' ', StringSplitOptions.RemoveEmptyEntries), Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (all) Assert.True(said.Except(written).Count() + written.Except(said).Count() <= cut, $"{where}\nis heard: {Plain(heard)}\nis written: {Plain(text)}");
            Assert.Equal(written.Intersect(said), said.Intersect(written));   // in the same order
            foreach (var w in text)
            {
                // The words are all different, so each has one moment. Half of it must be heard; as long as nobody has looked at the voice, a part of it.
                var its = Said.First(h => LessonSchedule.Plain(h.Text) == LessonSchedule.Plain(w.Text));
                double about = looked && cut == 0 ? 0 : 0.1;
                var begins = stretches.Where(s => looked && cut == 0 ? (its.Start + its.End) / 2 is var middle && middle >= s.At - 1e-6 && middle < s.At + s.Seconds : its.End > s.At - about && its.Start < s.At + s.Seconds + about)
                    .Select(s => s.Seen + Math.Clamp(its.Start - s.At, 0, s.Seconds)).ToList();
                Assert.True(begins.Count > 0, $"{where}\n\"{w.Text}\" is not heard there");
                double by = begins.Min(b => Math.Abs(b - w.Start));
                if (by > near) off.Add($"{where}\n\"{w.Text}\" is heard at {string.Join(", ", begins.Select(Num))} and written at {w.Start:0.000}");
                Assert.True(by <= Math.Max(near, 0.45), off.LastOrDefault());
            }
        }
        Assert.True(off.Count <= cut, off.FirstOrDefault());
    }

    private static string Plain(IEnumerable<TimedWord> words) => string.Join(' ', words.Select(w => LessonSchedule.Plain(w.Text)));

    private static StudioItem Item(JsonObject c, string path) => new StudioTimeline(c, Lay(c)).Items.Single(i => i.Path == path);
    private static double Middle(int word) => (Said[word].Start + Said[word].End) / 2;
    private static string Text(JsonObject c, int scene) => (string?)c["scenes"]![scene - 1]!["narration"] ?? "";

    // ------------------------------------------------------------------ one edit at a time

    [Fact]
    public void Scenes_have_the_words_that_are_heard_in_them()
    {
        var c = Written(Video((0, 14, ""), (14, 30, "\"cuts\": [ { \"start\": 3, \"end\": 6.5 } ], \"speedUps\": [ { \"start\": 9, \"end\": 11, \"speed\": 3 } ]"), (30, 60, "")));
        Fits(c);
        Assert.True(Said.Count > 100);
        // What is cut out or played fast is not heard.
        int written = Lay(c).NarrationWords(1).Count, inAll = Said.Count(w => (w.Start + w.End) / 2 is >= 14 and < 30);
        Assert.InRange(inAll - written, 8, 22);
    }

    [Fact]
    public void Few_times_are_enough_and_they_hold_after_edits_too()
    {
        foreach (bool looked in new[] { false, true })
        {
            var c = Written(Video((0, 14, ""), (14, 40, ""), (40, 60, "")), each: false);
            Fits(c, 0.31, looked: looked);
            Assert.True(((JsonArray)c["scenes"]![1]!["wordTimes"]!).Count < Lay(c).NarrationWords(1).Count / 2);
            StudioEdits.SplitAt(c, 25, Lay(c, looked));
            Fits(c, 0.32, all: false, after: "split", looked: looked, cut: 1);
            Trims.Roll(c, 1, 3.3, Lay(c, looked));
            Fits(c, 0.32, all: false, after: "roll", looked: looked, cut: 1);
            Assert.Equal(Said.Count, Enumerable.Range(0, 4).Sum(i => Lay(c).NarrationWords(i).Count));
        }
    }

    [Fact]
    public void A_stretch_that_is_taken_out_takes_its_words_along()
    {
        var c = Written(Video((0, 20, ""), (20, 40, "")));
        double from = Said[12].Start - 0.03, to = Said[21].End + 0.02;
        Assert.Equal("10 words deleted", StudioEdits.DeleteRange(c, from, to, Lay(c)));
        Fits(c);
        Assert.Equal(20 - (to - from), Lay(c).Lengths[0], 1);
        // Over the cut between two scenes.
        var t = Lay(c);
        StudioEdits.DeleteRange(c, t.Starts[1] - 2.5, t.Starts[1] + 1.7, t);
        Fits(c);
        // A pause alone: no word goes.
        int before = Lay(c).NarrationWords(0).Count;
        int pause = Enumerable.Range(1, 10).First(k => Said[k + 1].Start - Said[k].End > 0.5);
        Assert.Equal("Cut out", StudioEdits.DeleteRange(c, Said[pause].End + 0.1, Said[pause + 1].Start - 0.1, Lay(c)));
        Fits(c);
        Assert.Equal(before, Lay(c).NarrationWords(0).Count);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    [InlineData(3, 4)]
    [InlineData(4, 1)]    // the last of a sentence
    [InlineData(5, 5)]    // a whole sentence
    [InlineData(11, 99)]  // to the end
    public void Words_that_are_deleted_are_not_heard_any_more_and_the_others_stay(int first, int count)
    {
        foreach (bool looked in new[] { false, true })
        {
            var c = Written(Video((0, 10, ""), (10, 20, "")));
            var before = Lay(c).NarrationWords(0);
            int many = Math.Min(count, before.Count - first);
            StudioEdits.DeleteWords(c, 1, first, many, Lay(c, looked));
            Fits(c, after: $"{first}+{many}", looked: looked);
            Assert.Equal(Plain(before.Where((_, k) => k < first || k >= first + many)), Plain(Lay(c).NarrationWords(0)));
            double less = Said[first + many - 1].End - Said[first].Start;
            Assert.InRange(10 - Lay(c).Lengths[0], less - 0.05, less + 0.75);
        }
    }

    [Fact]
    public void A_long_pause_after_a_deleted_word_stays_because_something_may_be_done_in_it()
    {
        var c = Written(Video((0, 10, "")));
        StudioEdits.DeleteWords(c, 1, 4, 1, Lay(c, looked: true));   // the last of the first sentence
        Fits(c, looked: true);
        Assert.InRange(10 - Lay(c).Lengths[0], 0.5, 0.62);
        // Before anybody has looked for the pauses, too: the word is gone, and most of a long pause stays.
        c = Written(Video((0, 10, "")));
        c["scenes"]![0]!["narration"] = "Wait here.";
        c["scenes"]![0]!["wordTimes"] = JsonNode.Parse("""[ { "word": "wait", "at": 1 }, { "word": "here", "at": 7 } ]""");
        StudioEdits.DeleteWords(c, 1, 0, 1, Lay(c));
        double less = 10 - Lay(c).Lengths[0];
        Assert.InRange(less, 0.5, 0.8);
        Assert.InRange(Lay(c).NarrationWords(0)[0].Start, 7 - less - 0.04, 7 - less + 0.04);
    }

    [Fact]
    public void Faster_parts_and_stops_are_moved_stretched_and_taken_out()
    {
        var c = Written(Video((0, 30, "\"cuts\": [ { \"start\": 5, \"end\": 8 } ], \"speedUps\": [ { \"start\": 15, \"end\": 19, \"speed\": 2 } ], \"freezes\": [ { \"at\": 23, \"seconds\": 2 } ]")));
        Fits(c);
        foreach (string path in new[] { "scenes[0].speedUps[0]", "scenes[0].freezes[0]" })
        {
            var item = Item(c, path);
            StudioEdits.Move(c, item, item.Start + 1.4, Lay(c));
            Fits(c, all: false, after: "moved " + path, cut: 1);
            item = Item(c, path);
            StudioEdits.Stretch(c, item, item.End + 1.1, Lay(c));
            Fits(c, all: false, after: "stretched " + path, cut: 2);
        }
        int before = Lay(c).NarrationWords(0).Count;
        foreach (string path in new[] { "scenes[0].freezes[0]", "scenes[0].speedUps[0]" })
        {
            StudioEdits.Remove(c, Item(c, path), Lay(c));
            Fits(c, all: false, after: "removed " + path, cut: 3);   // what is heard again is not written down by itself
        }
        Assert.Equal(before, Lay(c).NarrationWords(0).Count);
        Assert.Null(c["scenes"]![0]!["speedUps"]);
    }

    [Theory]
    [InlineData(2.35)]
    [InlineData(-3.1)]
    [InlineData(0.1)]
    [InlineData(-30)]
    [InlineData(30)]
    public void Words_go_over_the_cut_with_the_picture(double by)
    {
        foreach (bool looked in new[] { false, true })
        {
            var c = Written(Video((4, 20, ""), (20, 41, "")));
            double moved = Trims.Roll(c, 1, by, Lay(c, looked));
            Fits(c, after: $"rolled by {moved}", looked: looked, cut: 1);
            Trims.Roll(c, 1, -moved, Lay(c, looked));
            Fits(c, after: "and back", looked: looked, cut: 2);
            var first = Written(Video((4, 20, ""), (20, 41, "")));
            Assert.Equal((Text(first, 1), Text(first, 2)), (Text(c, 1), Text(c, 2)));
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-4)]
    [InlineData(1)]
    [InlineData(-7.5)]
    public void Only_the_border_moves_and_what_was_cut_out_stays_out(double by)
    {
        const string first = "\"cuts\": [ { \"start\": 9, \"end\": 12.5 } ], \"speedUps\": [ { \"start\": 14, \"end\": 15, \"rate\": 4, \"ramp\": 0 } ], \"markers\": [ { \"name\": \"early\", \"at\": 13.2 } ], \"sounds\": [ { \"effect\": \"ding\", \"at\": 1 } ]";
        const string second = "\"cuts\": [ { \"start\": 0, \"end\": 1.5 }, { \"start\": 3, \"end\": 5 } ], \"freezes\": [ { \"at\": 6, \"seconds\": 1 } ], \"zooms\": [ { \"start\": 2, \"end\": 7, \"x\": 10, \"y\": 10, \"width\": 400, \"height\": 250 } ], \"markers\": [ { \"name\": \"late\", \"at\": 2.2 } ], \"sounds\": [ { \"effect\": \"tick\", \"at\": 1.1 } ]";
        var c = Written(Video((2, 20, first), (20, 45, second)));
        var before = Lay(c);
        Assert.Equal(by, Trims.Roll(c, 1, by, before), 3);
        var after = Lay(c);
        Assert.Equal(before.Duration, after.Duration, 1);
        Assert.InRange(after.Starts[1], before.Starts[1] + by - 0.04, before.Starts[1] + by + 0.04);
        // Each moment of the video shows the same moment of the recording as before.
        for (double at = 0.053; at < before.Duration - 0.1; at += 0.1)
            Assert.True(Math.Abs(Recorded(before, at) - Recorded(after, at)) < 0.08, $"at {at:0.00} s of the video: {Recorded(before, at):0.00} s of the recording before, {Recorded(after, at):0.00} s after\n{c.ToJsonString()}");
        foreach (var name in new[] { "early", "late" }) Assert.InRange(Marked(after, name), Marked(before, name) - 0.04, Marked(before, name) + 0.04);
        Assert.Equal(2, after.Composition.Scenes.Sum(s => s.Sounds.Count));
        Assert.Contains(after.Composition.Scenes, s => s.Zooms.Count > 0);
        Fits(c, after: $"rolled by {by}", cut: 2);
        // And back again.
        Trims.Roll(c, 1, -by, after);
        var again = Lay(c);
        for (double at = 0.053; at < before.Duration - 0.1; at += 0.1) Assert.Equal(Recorded(before, at), Recorded(again, at), 0.1);

        static double Recorded(CompositionTimeline t, double at) { var (i, local) = t.At(at); return t.FootageOf(i)!.From + t.ActionTime(i, local); }
        static double Marked(CompositionTimeline t, string name)
        {
            int i = t.Composition.Scenes.FindIndex(s => s.Markers?.Any(m => m.Name == name) == true);
            return t.Starts[i] + t.SeenTime(i, t.Composition.Scenes[i].Markers!.Single(m => m.Name == name).At!.Seconds!.Value);
        }
    }

    [Fact]
    public void A_scene_that_begins_with_a_cut_never_shows_what_was_cut_out()
    {
        var t = Lay(Video((10, 20, "\"cuts\": [ { \"start\": 0, \"end\": 2 } ]")));
        Assert.Equal(2, t.ActionTime(0, 0), 5);
        Assert.Equal(2.5, t.ActionTime(0, 0.5), 5);
        Assert.Equal(8, t.Lengths[0], 5);
    }

    [Fact]
    public void Between_two_stretches_that_do_not_follow_each_other_no_word_goes_over()
    {
        var c = Written(Video((4, 20, ""), (30, 45, "")));
        Trims.Roll(c, 1, -2.2, Lay(c, looked: true));
        Fits(c, all: false, looked: true, cut: 1);
        Assert.Equal(Said.Count(w => Middle(Said.IndexOf(w)) is >= 4 and < 17.8), Lay(c).NarrationWords(0).Count);
        Assert.Equal(Said.Count(w => Middle(Said.IndexOf(w)) is >= 30 and < 45), Lay(c).NarrationWords(1).Count);
    }

    [Fact]
    public void A_scene_made_shorter_loses_its_last_words_and_made_longer_no_word_moves()
    {
        var c = Written(Video((0, 20, ""), (30, 45, "")));
        Trims.Ripple(c, 1, 12.4, Lay(c));
        Fits(c);
        int left = Lay(c).NarrationWords(0).Count;
        Trims.Ripple(c, 1, 16, Lay(c));
        Fits(c, all: false);
        Assert.Equal(left, Lay(c).NarrationWords(0).Count);
        Assert.Equal(16, Lay(c).Lengths[0], 1);
    }

    /// <summary>What is still to be written down of a scene, as the command and the editor do it.</summary>
    private static WrittenDown? Missing(JsonObject c, int scene)
    {
        var read = Read(c);
        var (s, clock) = (read.Scenes[scene - 1], SceneClock.For(read.Scenes[scene - 1]));
        return SpokenScenes.Of(SpokenScenes.OnScreen(scene, Said, Voiced, Footages.Of(read, s)!, clock), s);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_scene_that_shows_more_than_its_text_says_gets_the_words_that_are_missing(bool each)
    {
        var c = Written(Video((0, 20, ""), (30, 45, "")), each);
        // Somebody has read it through and put in a comma.
        c["scenes"]![0]!["narration"] = Text(c, 1).Replace("bebe ", "bebe, ", StringComparison.Ordinal);
        Assert.Null(Missing(c, 1));
        Trims.Ripple(c, 1, 12.4, Lay(c, looked: true));
        Assert.Null(Missing(c, 1));
        Trims.Ripple(c, 1, 22, Lay(c, looked: true));
        // The cut over the part between them that nobody has seen yet.
        Trims.Roll(c, 1, -3, Lay(c, looked: true));
        Fits(c, each ? 0.012 : 0.16, all: false, looked: true, cut: 1);
        var (first, second) = (Lay(c).NarrationWords(0).Count, Lay(c).NarrationWords(1).Count);
        foreach (int scene in new[] { 1, 2 }) SpokenScenes.Put(c, Missing(c, scene)!);
        Fits(c, 0.16, after: "completed", looked: true);
        Fits(c, 0.4, after: "completed");   // the comma lets a pause be expected where there is none
        Assert.InRange(Lay(c).NarrationWords(0).Count - first, 12, 18);
        Assert.InRange(Lay(c).NarrationWords(1).Count - second, 4, 8);
        Assert.StartsWith("Beba bebe, bebi", Text(c, 1), StringComparison.Ordinal);
        Assert.Null(Missing(c, 1));
        Assert.Null(Missing(c, 2));
    }

    [Fact]
    public void A_sentence_that_is_missing_in_the_middle_goes_between_the_others()
    {
        var c = Written(Video((0, 20, "")));
        var scene = (JsonObject)c["scenes"]![0]!;
        string all = Text(c, 1);
        var words = all.Split(' ').ToList();
        scene["narration"] = string.Join(' ', words.Take(10).Concat(words.Skip(15)));
        foreach (var w in ((JsonArray)scene["wordTimes"]!).Skip(10).Take(5).ToList()) ((JsonArray)scene["wordTimes"]!).Remove(w);
        Assert.Equal(10, SpokenScenes.Unwritten(Read(c).Scenes[0], 20, Voiced).Single().After);
        SpokenScenes.Put(c, Missing(c, 1)!);
        Assert.Equal(all, Text(c, 1));
        Fits(c, 0.16, looked: true);
        Fits(c, 0.31);
        // A word or two that nobody says any more, or that were left out on purpose, are no gap.
        scene["narration"] = string.Join(' ', words.Take(10).Concat(words.Skip(12)));
        foreach (var w in ((JsonArray)scene["wordTimes"]!).Skip(10).Take(2).ToList()) ((JsonArray)scene["wordTimes"]!).Remove(w);
        Assert.Null(Missing(c, 1));
    }

    [Fact]
    public void What_is_left_of_words_that_were_cut_through_moves_no_other_word()
    {
        // The scene begins in the last part of a word, and ends in the first part of another.
        double from = Said[9].End - 0.12, to = Said[30].Start + 0.1;
        var c = Written(Video((from, to, "")), each: false);
        Assert.Equal((Plain(Said.Skip(10).Take(20)), 20), (Plain(Lay(c).NarrationWords(0)), Lay(c).NarrationWords(0).Count));
        Fits(c, 0.16, looked: true);
        Fits(c, 0.31);
        // It begins with most of a word: that is the first of its text, from the very beginning.
        c = Written(Video((Said[9].Start + 0.15, to, "")), each: false);
        Assert.Equal(21, Lay(c).NarrationWords(0).Count);
        Fits(c, 0.16, looked: true);
        Fits(c, 0.31);
    }

    [Fact]
    public void A_scene_is_split_in_the_pause_between_sentences_and_joined_again()
    {
        var c = Written(Video((2, 26, "\"cuts\": [ { \"start\": 5, \"end\": 8 } ]"), (26, 40, "")));
        string text = Text(c, 1);
        int times = ((JsonArray)c["scenes"]![0]!["wordTimes"]!).Count;
        double at = StudioEdits.SplitAt(c, 11, Lay(c));
        Fits(c, after: "split");
        Assert.EndsWith(".", Text(c, 1), StringComparison.Ordinal);
        Assert.Equal(text, Text(c, 1) + " " + Text(c, 2));
        // No word is touched by the cut.
        var laid = Lay(c);
        Assert.Equal(at, laid.Starts[1], 1);
        Assert.InRange(laid.NarrationWords(1)[0].Start, 0.1, 0.6);
        StudioEdits.JoinNext(c, 1, laid);
        Fits(c, after: "joined");
        Assert.Equal(text, Text(c, 1));
        Assert.Equal(times, ((JsonArray)c["scenes"]![0]!["wordTimes"]!).Count);
    }

    [Fact]
    public void Two_stretches_with_a_gap_between_them_become_one_scene_and_the_gap_stays_out()
    {
        var c = Written(Video((17, 32.3, "\"zooms\": [ { \"start\": 10, \"end\": 20, \"x\": 10, \"y\": 10, \"width\": 200, \"height\": 150 } ]"),
            (35, 57, "\"cuts\": [ { \"start\": 3, \"end\": 5 } ], \"overlays\": [ { \"type\": \"text\", \"text\": \"Look\", \"start\": 8, \"end\": 9 } ]")));
        string both = Text(c, 1) + " " + Text(c, 2);
        double lasts = Lay(c).Lengths.Sum();
        StudioEdits.JoinNext(c, 1, Lay(c));
        var scene = (JsonObject)Assert.Single((JsonArray)c["scenes"]!)!;
        Fits(c, after: "joined");
        Assert.Equal(both, Text(c, 1));
        Assert.Equal(lasts, Lay(c).Lengths[0], 1);
        (double, double) Span(JsonNode? x) => ((double)x!["start"]!, (double)x["end"]!);
        Assert.Equal(new[] { (15.3, 18.0), (21.0, 23.0) }, ((JsonArray)scene["cuts"]!).Select(Span));
        Assert.Equal((10.0, 15.3), Span(Assert.Single((JsonArray)scene["zooms"]!)));       // it ended with its scene
        Assert.Equal((26.0, 27.0), Span(Assert.Single((JsonArray)scene["overlays"]!)));    // the same moment of the recording
        // The other way round they do not follow each other.
        var back = Video((35, 57, ""), (17, 32.3, ""));
        Assert.Throws<ArgumentException>(() => StudioEdits.JoinNext(back, 1, Lay(back)));
    }

    [Fact]
    public void Words_of_your_own_in_the_text_and_marks_keep_their_places()
    {
        // The text says it better than was spoken: "well" is not said, and one word is stressed.
        var c = Written(Video((0, 12, "")));
        var words = Text(c, 1).Split(' ');
        c["scenes"]![0]!["narration"] = string.Join(' ', words.Take(3)) + " well *" + words[3] + "* " + string.Join(' ', words.Skip(4));
        double Start(string word) => Lay(c).NarrationWords(0).First(w => LessonSchedule.Plain(w.Text) == LessonSchedule.Plain(word)).Start;
        double before = Start(words[6]);
        StudioEdits.DeleteRange(c, Said[0].Start - 0.05, Said[1].End + 0.03, Lay(c));
        Assert.Equal(before - (Said[1].End - Said[0].Start + 0.08), Start(words[6]), 1);
        Assert.Contains("well *" + words[3] + "*", Text(c, 1), StringComparison.Ordinal);
        Assert.DoesNotContain(words[0] + " ", Text(c, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_voice_whose_words_have_no_times_yet_is_followed_once_it_was_looked_at()
    {
        var c = Written(Video((0, 20, ""), (20, 40, "")));
        foreach (var s in (JsonArray)c["scenes"]!) ((JsonObject)s!).Remove("wordTimes");
        string both = Text(c, 1) + " " + Text(c, 2);
        // Nobody knows where the words are: the texts stay as they are.
        var guess = (JsonObject)c.DeepClone();
        Trims.Roll(guess, 1, 4, Lay(guess));
        Assert.Equal(both, Text(guess, 1) + " " + Text(guess, 2));
        Assert.Equal(Text(c, 1), Text(guess, 1));
        // Where the voice speaks is known: they follow, near enough.
        Trims.Roll(c, 1, 4, Lay(c, looked: true));
        Assert.Equal(both, Text(c, 1) + " " + Text(c, 2));
        int over = Said.Count(w => Middle(Said.IndexOf(w)) is >= 20 and < 24), moved = Text(c, 1).Split(' ').Length - Text(guess, 1).Split(' ').Length;
        Assert.InRange(moved, over - 2, over + 2);
    }

    [Fact]
    public void Pauses_that_are_cut_out_or_played_faster_leave_every_word_at_its_moment()
    {
        var c = Written(Video((0, 30, "")));
        var scene = (JsonObject)c["scenes"]![0]!;
        var text = SpokenText.Of(scene, Read(c).Scenes[0], 30)!;
        string before = Text(c, 1);
        (double From, double To) Pause(int sentence) => (Said[sentence * 5 - 1].End + 0.05, Said[sentence * 5].Start - 0.05);
        scene["cuts"] = JsonNode.Parse($$"""[ { "start": {{Num(Pause(2).From)}}, "end": {{Num(Pause(2).To)}} }, { "start": {{Num(Pause(7).From)}}, "end": {{Num(Pause(7).To)}} } ]""");
        scene["speedUps"] = JsonNode.Parse($$"""[ { "start": {{Num(Pause(4).From)}}, "end": {{Num(Pause(4).To)}}, "speed": 4 } ]""");
        text.Stay();
        Fits(c);
        Assert.Equal(before, Text(c, 1));
        Assert.InRange(30 - Lay(c).Lengths[0], 1.4, 1.7);
    }

    // ------------------------------------------------------------------ many edits, one after another

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    public void Whatever_is_done_each_word_stays_where_it_is_said(int seed, bool each)
    {
        var random = new Random(seed);
        int done = 0;
        for (int round = 0; round < 40; round++)
        {
            var c = Written(Video((0, 17, ""), (17, 33.5, "\"cuts\": [ { \"start\": 4, \"end\": 6 } ]"), (33.5, 60, "")), each);
            string way = "";
            for (int step = 0; step < 7; step++)
            {
                var next = (JsonObject)c.DeepClone();
                var t = Lay(next, looked: random.Next(2) == 0);
                int scenes = t.Composition.Scenes.Count, scene = random.Next(1, scenes + 1), kind = random.Next(6);
                double at = random.NextDouble() * t.Duration;
                try
                {
                    switch (kind)
                    {
                        case 0: way += $" split at {at:0.00}"; StudioEdits.SplitAt(next, at, t); break;
                        case 1: way += $" join {scene}"; StudioEdits.JoinNext(next, scene, t); break;
                        case 2: double by = random.NextDouble() * 8 - 4; way += $" roll {scene} by {by:0.00}"; Trims.Roll(next, scene, by, t); break;
                        case 3: double length = t.Lengths[scene - 1] * (0.4 + 0.6 * random.NextDouble()); way += $" shorten {scene} to {length:0.00}"; Trims.Ripple(next, scene, length, t); break;
                        case 4: double to = at + random.NextDouble() * 4; way += $" delete {at:0.00}-{to:0.00}"; StudioEdits.DeleteRange(next, at, to, t); break;
                        default:
                            int count = t.NarrationWords(scene - 1).Count;
                            if (count == 0) continue;
                            int first = random.Next(count), many = random.Next(1, Math.Min(6, count - first) + 1);
                            way += $" words {first}+{many} of {scene}";
                            StudioEdits.DeleteWords(next, scene, first, many, t);
                            break;
                    }
                    Read(next, $"seed {seed}, round {round}:{way}\nfrom {c.ToJsonString()}\nto");
                }
                catch (ArgumentException) { way += " (refused)"; continue; }
                // A roll between stretches that do not follow each other can show more of the recording than is written down. A cut can go through a word.
                foreach (bool looked in new[] { false, true })
                    Fits(next, near: each ? 0.03 : 0.35, all: false, after: $"seed {seed}, round {round}:{way}", cut: 2 * (step + 2), looked: looked);
                c = next;
                done++;
            }
        }
        Assert.True(done > 150, $"{done} edits were done");
    }
}
