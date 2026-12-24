using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What is said in a recording goes into a scene: as its text, and as the times of the words that are said earlier or later than is worked out.</summary>
public class SpokenScenesTests
{
    private static readonly MadeSpeech Speech = new();
    private static readonly List<TimedWord> Said = MadeSpeech.Timed(MadeSpeech.Words(60), word: 0.36, pause: 0.7);
    private static readonly double Lasts = Said[^1].End + 0.6;
    private static readonly PcmAudio Sound = Speech.Sound(Lasts, Said);
    private static readonly IReadOnlyList<(double Start, double End)> Voiced = SpeechTiming.Voiced(Sound);
    private static readonly string All = string.Join(' ', Said.Select(w => w.Text));
    private static readonly HeardScene Heard = new(1, Said, Lasts, Voiced);

    private static string Told(IEnumerable<TimedWord> words) => string.Join(' ', words.Select(w => w.Text));
    private static JsonObject Json(string scene) => SceneEdits.Read($$"""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ {{scene}} ] }""");

    /// <summary>The words of a scene are where they were heard, once its voice was looked at and before.</summary>
    private static void Near(string narration, IReadOnlyList<WordTime>? times, IReadOnlyList<TimedWord> heard, double lasts, IReadOnlyList<(double Start, double End)> voiced)
    {
        foreach (var (where, near) in new[] { (voiced, 0.155), (null, 0.31) })
            foreach (var w in SpeechTiming.Words(narration, lasts, where, times))
                if (heard.Where(h => LessonSchedule.Plain(h.Text) == LessonSchedule.Plain(w.Text)).Select(h => (double?)h.Start).FirstOrDefault() is { } at)
                    Assert.True(Math.Abs(w.Start - at) <= near, $"\"{w.Text}\" is said at {at:0.00} s and is shown at {w.Start:0.00} s ({(where is null ? "before the voice was looked at" : "with its pauses")})");
    }

    [Fact]
    public void A_scene_without_a_text_gets_what_is_said_and_few_times()
    {
        var w = SpokenScenes.Of(Heard, new Scene())!;
        Assert.Equal((1, All, false), (w.Scene, w.Narration, w.Differs));
        Assert.InRange(w.Times.Count, 1, Said.Count / 3);
        Near(All, w.Times, Said, Lasts, Voiced);
        // The same through its file.
        var c = Json("""{ "kind": "card", "title": "A" }""");
        SpokenScenes.Put(c, w);
        var read = VideoComposition.FromJson(c.ToJsonString()).Scenes[0];
        var mine = new Scene();
        SpokenScenes.Put(mine, w);
        Assert.Equal((All, All), (read.Narration, mine.Narration));
        Assert.Equal(w.Times.Select(t => (t.Word, t.Occurrence, t.At)), read.WordTimes!.Select(t => (t.Word, t.Occurrence, t.At)));
        Assert.Equal(w.Times.Count, mine.WordTimes!.Count);
        Assert.Throws<ArgumentException>(() => SpokenScenes.Put(c, w with { Scene = 2 }));
        // Nothing was heard: nothing changes.
        Assert.Null(SpokenScenes.Of(Heard with { Words = Array.Empty<TimedWord>() }, new Scene()));
    }

    [Fact]
    public void A_word_that_is_said_often_is_told_apart()
    {
        var said = MadeSpeech.Timed("Go on. We go and go, then we go. So go.", word: 0.3, gap: 0.5, pause: 0.6);
        var voiced = SpeechTiming.Voiced(Speech.Sound(12, said));
        var w = SpokenScenes.Of(new HeardScene(1, said, 12, voiced), new Scene())!;
        foreach (var (where, near) in new[] { (voiced, 0.155), (null, 0.31) })
            foreach (var (made, heard) in SpeechTiming.Words(w.Narration!, 12, where, w.Times).Zip(said)) Assert.InRange(made.Start, heard.Start - near, heard.Start + near);
    }

    [Fact]
    public void A_text_that_is_there_stays_and_its_words_get_the_times_at_which_they_are_said()
    {
        // The author wrote it better than it was said: one word is another one, one is not there, and there is one more.
        var words = All.Split(' ').ToList();
        words[3] = "another";
        words.Insert(31, "really");
        words.RemoveAt(20);
        string text = string.Join(' ', words);
        var w = SpokenScenes.Of(Heard, new Scene { Narration = text })!;
        Assert.Null(w.Narration);
        Assert.False(w.Differs);
        Assert.InRange(w.Share, 0.95, 1);
        Near(text, w.Times, Said, Lasts, Voiced);
        // Somebody has seen to it: it stays as it is, unless it is asked for again.
        var seen = new Scene { Narration = text, WordTimes = w.Times.ToList() };
        Assert.Null(SpokenScenes.Of(Heard, seen));
        Assert.Equal(All, SpokenScenes.Of(Heard, seen, again: true)!.Narration);
        // In its file only the times change, and those that were there before go.
        var c = Json($$"""{ "kind": "card", "title": "A", "narration": "{{text}}", "wordTimes": [ { "word": "really", "at": 1 } ] }""");
        SpokenScenes.Put(c, w);
        Assert.Equal(text, (string?)c["scenes"]![0]!["narration"]);
        Assert.Equal(w.Times.Count, ((JsonArray)c["scenes"]![0]!["wordTimes"]!).Count);
    }

    [Fact]
    public void When_something_else_is_said_than_the_text_it_is_told_and_nothing_changes()
    {
        const string text = "Quite another story is told here, and none of it was ever said aloud.";
        var w = SpokenScenes.Of(Heard, new Scene { Narration = text })!;
        Assert.True(w.Differs);
        Assert.InRange(w.Share, 0, 0.1);
        var c = Json($$"""{ "kind": "card", "title": "A", "narration": "{{text}}" }""");
        string before = c.ToJsonString();
        SpokenScenes.Put(c, w);
        Assert.Equal(before, c.ToJsonString());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0.3, null)]
    [InlineData(null, 1.25)]
    [InlineData(0.3, 0.8)]
    public void The_words_of_your_own_recording_are_where_the_edited_recording_says_them(double? longestPause, double? pace)
    {
        var s = new Scene { VoiceCuts = new() { new[] { Said[5].Start - 0.05, Said[9].End + 0.1 }, new[] { Said[41].Start - 0.02, Said[41].End + 0.02 } } };
        var voice = new VoiceLayer { LongestPause = longestPause, RecordingPace = pace };
        var made = SpokenScenes.InRecording(3, Said, Sound, s, voice);
        Assert.Equal(3, made.Scene);
        Assert.Equal(Told(Said.Where((_, k) => k is < 5 or > 9 and not 41)), Told(made.Words));
        // What is really heard in it.
        var (sound, _) = RecordingEdits.Apply(Sound, s, voice);
        var heard = new ToneListener(Speech).Read(sound, default);
        Assert.Equal(Told(heard), Told(made.Words));
        for (int k = 0; k < heard.Count; k++) Assert.InRange(made.Words[k].Start, heard[k].Start / (pace ?? 1) - 0.02, heard[k].Start / (pace ?? 1) + 0.02);
        Assert.Equal(sound.Seconds / (pace ?? 1), made.Seconds, 3);
        var w = SpokenScenes.Of(made, s)!;
        Near(w.Narration!, w.Times, made.Words, made.Seconds, made.Voiced);
    }

    [Fact]
    public void What_is_tidied_out_of_a_recording_moves_the_times_of_its_words()
    {
        var said = MadeSpeech.Timed("Open the um reports now. Then wait a little. Um and save it.", word: 0.25, gap: 0.05, pause: 1.8);
        double lasts = said[^1].End + 0.6;
        var sound = Speech.Sound(lasts, said);
        var file = SceneEdits.Read("""{ "schema": "clicktrail.video.v1", "title": "T", "voice": { "recordingPace": 1.1 }, "scenes": [ { "kind": "card", "title": "A" } ] }""");
        var c = VideoComposition.FromJson(file.ToJsonString());
        SpokenScenes.Put(file, SpokenScenes.Of(SpokenScenes.InRecording(1, said, sound, c.Scenes[0], c.Voice), c.Scenes[0])!);
        c = VideoComposition.FromJson(file.ToJsonString());
        // The words are found where they are said in the recording as it was made, although it is played faster.
        var found = RecordingTidy.Look(c, new Dictionary<int, PcmAudio> { [0] = sound }, 0.6);
        var ums = said.Where(w => w.Text.StartsWith("um", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(2, ums.Count);
        Assert.Equal(ums.Select(w => w.Start), found.Where(f => f.Kind == "word").Select(f => f.From), (a, b) => Math.Abs(a - b) < 0.2);
        Assert.Contains(found, f => f.Kind == "pause");

        var after = VideoComposition.FromJson(RecordingTidy.Take(file.ToJsonString(), found, 0.6, new Dictionary<int, PcmAudio> { [1] = sound }, c.Voice));
        Assert.Equal("Open the reports now. Then wait a little. And save it.", after.Scenes[0].Narration);
        Assert.Equal(0.6, after.Voice.LongestPause);
        var played = SpokenScenes.InRecording(1, said, sound, after.Scenes[0], after.Voice);
        Assert.Equal(after.Scenes[0].Narration, Told(played.Words), ignoreCase: true);
        Assert.InRange(played.Seconds, 3, lasts / 1.1 - 2);
        Assert.NotEmpty(after.Scenes[0].WordTimes!);
        Near(after.Scenes[0].Narration!, after.Scenes[0].WordTimes, played.Words, played.Seconds, played.Voiced);
        // The place between two sentences is found in the recording too.
        double end = said.First(w => w.Text == "now.").End, next = said.First(w => w.Text == "Then").Start;
        Assert.InRange(RecordingTidy.After(after.Scenes[0], sound, 1, after.Voice)!.Value, end - 0.05, next + 0.05);
    }

    [Fact]
    public void A_slower_version_has_the_times_of_its_slower_voices()
    {
        const string set = "\"narration\": \"Read this.\", \"wordTimes\": [ { \"word\": \"this\", \"at\": 1 } ]";
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "title": "T", "screenRecordings": [ { "clip": "a.mp4", "microphone": { "file": "a.wav" } } ],
              "scenes": [ { "kind": "card", "title": "A", {{set}} }, { "kind": "card", "title": "B", "pace": 1.2, {{set}} }, { "kind": "card", "title": "C", "narrationFile": "own.wav", {{set}} },
                          { "kind": "footage", "footage": { "from": 0, "to": 5 }, {{set}} } ] }
            """);
        AccessCopies.SlowerVoice(c);
        var at = c.Scenes.Select(s => s.WordTimes![0].At).ToList();
        Assert.All(at.Take(3), t => Assert.InRange(t, 1.17, 1.183));
        Assert.Equal(1, at[3]);   // the voice of a recorded screen goes with its picture
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"cuts\": [ { \"start\": 3.6, \"end\": 7.6 } ]")]
    [InlineData("\"cuts\": [ { \"start\": 0, \"end\": 2.1 } ], \"freezes\": [ { \"at\": 9, \"seconds\": 1.5 } ]")]
    [InlineData("\"speedUps\": [ { \"start\": 6, \"end\": 9, \"rate\": 3 } ], \"cuts\": [ { \"start\": 12, \"end\": 13 } ]")]
    public void The_words_that_were_recorded_with_a_screen_are_where_the_scene_plays_them(string edits)
    {
        // The voice began a little after the picture.
        const double start = 0.4;
        var s = System.Text.Json.JsonSerializer.Deserialize<Scene>("{ " + edits + " }", VideoComposition.Json)!;
        var (shown, clock) = (new ShownFootage(new ScreenRecording(), 5.2, 24, 0.5), SceneClock.For(s));
        var made = SpokenScenes.OnScreen(2, Said.Select(w => w with { Start = w.Start + start, End = w.End + start }).ToList(), Voiced.Select(v => (v.Start + start, v.End + start)).ToList(), shown, clock);
        var played = FootageSound.Cut(Sound, start, shown, clock);
        Assert.Equal(played.Seconds, made.Seconds, 2);
        // Half a word that is left at a cut is heard as a word too, but it is none.
        var heard = new ToneListener(Speech).Read(played, default).ToList();
        foreach (var w in made.Words)
        {
            var its = heard.Where(h => h.Text == w.Text).ToList();
            Assert.True(its.Count == 1, $"\"{w.Text}\" is written once and heard {its.Count} times");
            Assert.InRange(w.Start, its[0].Start - 0.03, its[0].Start + 0.03);
        }
        Assert.InRange(heard.Count - made.Words.Count, 0, 4);
        Assert.All(heard.Where(h => made.Words.All(w => w.Text != h.Text)), h => Assert.True(h.End - h.Start < 0.19, $"\"{h.Text}\" is heard for {h.End - h.Start:0.00} s and is not written"));
        foreach (var (a, b) in SpeechTiming.Voiced(played)) Assert.Contains(made.Voiced, v => v.Start <= a + 0.05 && v.End >= b - 0.05 || Math.Abs(v.Start - a) < 0.05 || Math.Abs(v.End - b) < 0.05);
        var written = SpokenScenes.Of(made, s)!;
        Near(written.Narration!, written.Times, made.Words, made.Seconds, made.Voiced);
        // Its first and last word are held, so that it is seen when the scene shows more of the recording later.
        Assert.Equal((LessonSchedule.Bare(made.Words[0].Text), LessonSchedule.Bare(made.Words[^1].Text)), (written.Times[0].Word, written.Times[^1].Word));
        s.Narration = written.Narration;
        s.WordTimes = written.Times.ToList();
        Assert.Empty(SpokenScenes.Unwritten(s, made.Seconds, made.Voiced));
        Assert.Single(SpokenScenes.Unwritten(s, made.Seconds + 4, made.Voiced.Append((made.Seconds + 0.2, made.Seconds + 3.5)).ToList()));
        // A text of one's own keeps its words, and what it leaves out comes at its place; or it only gets its times.
        var mine = made.Words.Select(w => w.Text).ToList();
        mine[2] = "another";
        string whole = string.Join(' ', mine);
        foreach (var (first, count) in new[] { (mine.Count - 6, 6), (0, 0), (9, 6) })
        {
            var less = new Scene { Narration = string.Join(' ', mine.Where((_, k) => k < first || k >= first + count)) };
            var full = SpokenScenes.Of(made, less)!;
            Assert.Equal(count == 0 ? null : whole, full.Narration);
            Near(whole, full.Times, made.Words, made.Seconds, made.Voiced);
            SpokenScenes.Put(less, full);
            Assert.Null(SpokenScenes.Of(made, less));   // and again: nothing is left to do
            Assert.Null(SpokenScenes.Of(made, new Scene { Narration = string.Join(' ', mine.Where((_, k) => k < first || k >= first + count)) }, complete: false)!.Narration);
        }
    }

    [Fact]
    public void A_long_text_gets_its_times_quickly()
    {
        // Half an hour without a break, spoken unevenly.
        var random = new Random(4);
        double at = 0.5;
        var said = new List<TimedWord>();
        foreach (var w in MadeSpeech.Words(4500).Split(' '))
        {
            double word = 0.2 + random.NextDouble() * 0.25;
            said.Add(new TimedWord(w, at, at + word));
            at += word + (w.EndsWith('.') ? 0.2 + random.NextDouble() * 1.2 : random.Next(12) == 0 ? 0.4 : 0.03);
        }
        var voiced = new List<(double Start, double End)>();
        foreach (var w in said) if (voiced.Count > 0 && w.Start - voiced[^1].End < 0.12) voiced[^1] = (voiced[^1].Start, w.End); else voiced.Add((w.Start, w.End));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var w2 = SpokenScenes.Of(new HeardScene(1, said, at + 1, voiced), new Scene())!;
        double took = clock.Elapsed.TotalSeconds;
        Assert.True(took < 8, $"{took:0.0} s");
        Near(w2.Narration!, w2.Times, said, at + 1, voiced);
        Assert.True(w2.Times.Count < said.Count / 2, $"{w2.Times.Count} of {said.Count} words have a time");
    }
}
