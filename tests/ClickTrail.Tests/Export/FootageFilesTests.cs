using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Tests.Core;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Finished videos of recorded screens, read back; and videos that are brought in.</summary>
[Collection("Made screen")]
public sealed class FootageFilesTests : IDisposable
{
    private readonly string _made;
    private readonly ITestOutputHelper _output;
    private readonly TempDir _dir = new();
    public FootageFilesTests(MadeFiles made, ITestOutputHelper output) => (_made, _output) = (made.Folder, output);
    public void Dispose() => _dir.Dispose();

    private async Task<string> Written(string name, VideoComposition c)
    {
        Assert.Empty(c.Validate());
        c.Voice.Loudness = false;
        string path = Path.Combine(_dir.Path, name);
        await Task.Run(() =>
        {
            using var file = File.Create(path);
            new VideoWriter().WriteComposition(file, c, null, new Dictionary<int, string>(), soundOnly: false, null, default);
        });
        return path;
    }

    /// <summary>When the pictures of two videos begin to differ, each time after they were the same for half a second.</summary>
    private static List<double> Differ(string one, string other)
    {
        var found = new List<double>();
        double same = 0;
        using var a = new ClipReader(one, 100_000);
        using var b = new ClipReader(other, 100_000);
        while (a.Next() is { } p && b.Next() is { } q)
        {
            Assert.Equal(p.At, q.At, 3);
            int off = 0;
            for (int i = 0; i < p.Pixels.Length; i += 4) if (Math.Abs(p.Pixels[i + 1] - q.Pixels[i + 1]) > 70 || Math.Abs(p.Pixels[i] - q.Pixels[i]) > 90) off++;
            if (off < 12) continue;
            if (p.At - same > 0.5) found.Add(p.At);
            same = p.At;
        }
        return found;
    }

    private async Task InStep(string name, VideoComposition c, double[] presses)
    {
        var plain = VideoComposition.FromJson(c.ToJson());
        c.Pointer = new PointerStyle { Rings = true };
        plain.Pointer = new PointerStyle { Rings = false };
        string file = await Written(name + ".mp4", c), without = await Written(name + " without.mp4", plain);
        var rings = Differ(file, without);
        var beeps = FootageTests.Begins(await AudioFiles.ReadAsync(file), 1000, 0.02);
        string All(IEnumerable<double> x) => string.Join(", ", x.Select(v => v.ToString("0.000", CultureInfo.InvariantCulture)));
        _output.WriteLine($"{name}: pressed at {All(presses)}; rings from {All(rings)}; beeps at {All(beeps)}");
        if (Environment.GetEnvironmentVariable("CLICKTRAIL_LOOK") is { } keep) File.Copy(file, Path.Combine(keep, name + ".mp4"), overwrite: true);
        // A ring is in the first picture after the press.
        FootageTests.Near(presses, rings, 1.0 / c.Canvas.Fps + 0.002, "ring");
        Assert.All(presses.Zip(rings), p => Assert.True(p.Second > p.First - 0.002, $"a ring at {p.Second:0.000} before the press at {p.First:0.000}"));
        FootageTests.Near(presses, beeps, 0.04, "beep");
    }

    [Fact]
    public async Task In_a_finished_video_rings_and_beeps_are_where_the_button_was_pressed()
    {
        string At(string f) => Path.Combine(_made, f).Replace('\\', '/');
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "title": "Papers", "canvas": { "resolution": "VGA", "fps": 30 },
              "screenRecordings": [{ "clip": "{{At("screen.mp4")}}", "pointer": "{{At("pointer.json")}}", "microphone": { "file": "{{At("voice.wav")}}" }, "computer": { "file": "{{At("computer.wav")}}" } }],
              "scenes": [
                { "kind": "card", "title": "Papers", "seconds": 1.5 },
                { "kind": "footage", "transition": "cut", "footage": { "from": 1.2, "to": 11 }, "freezes": [ { "at": 1, "seconds": 0.7 } ],
                  "speedUps": [ { "start": 3.6, "end": 6.8, "rate": 2, "ramp": 0 } ], "zooms": [ { "start": 2, "end": 9, "x": 400, "y": 200, "width": 480, "height": 270 } ] } ] }
            """);
        // Worked out by hand: the scene begins at 1.5 s with the recording's second 1.2; it stands still for 0.7 s before the first press, and gains 1.6 s before the third.
        await InStep("wide", c, new[] { 1.5 + 2.5 - 1.2 + 0.7, 1.5 + 4 - 1.2 + 0.7, 1.5 + 9.5 - 1.2 + 0.7 - 1.6 });
    }

    [Fact]
    public async Task An_upright_video_made_from_a_recording_is_in_step_too()
    {
        var (session, folder, _) = MadeSession.Make(Path.Combine(_dir.Path, "recordings"), _made);
        var made = await new FootageStudio(new VideoWriter()).FromRecordingAsync(session, folder, new RecordingVideoOptions { Upright = true, Titles = false }, hide: false, null, null, default);
        var c = made.Video;
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.Fps) = (360, 640, 30);
        Assert.True(c.Scenes.Count >= 2);
        var timeline = new CompositionTimeline(c);
        var presses = Enumerable.Range(0, c.Scenes.Count).Where(i => timeline.Footage(i) is not null)
            .SelectMany(i => timeline.Footage(i)!.Presses.Where(p => p.At >= timeline.Footage(i)!.Shown.From && p.At < timeline.Footage(i)!.Shown.To).Select(p => timeline.Starts[i] + timeline.SeenTime(i, p.At - timeline.Footage(i)!.Shown.From))).ToArray();
        Assert.Equal(3, presses.Length);
        await InStep("upright", c, presses);
    }

    // ------------------------------------------------------------------ a video that is there already

    private const string Text = """
        # Queues
        A queue is a fair line. The first one in is the first one out. New ones wait at the tail. Nobody jumps ahead of the others.
        # Stacks
        A stack is a pile of plates. You always take the one on top. The last one in leaves first. Both hold things for later.
        """;

    /// <summary>A film with a voice of tones: a tone for each word, as long as the word, and a pause after each sentence.</summary>
    private async Task<(string File, List<TimedWord> Words, List<(double From, double To)> Sentences, double Seconds)> Talk()
    {
        var words = new List<TimedWord>();
        var sentences = new List<(double From, double To)>();
        double t = 0.6, began = t;
        foreach (var word in string.Join(' ', Text.Split('\n', StringSplitOptions.TrimEntries).Where(l => !l.StartsWith('#'))).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            double lasts = word.Trim('.').Length * 0.058 + 0.07;
            words.Add(new TimedWord(word, t, t + lasts));
            t += lasts + 0.09;
            if (!word.EndsWith('.')) continue;
            sentences.Add((began, t - 0.09));
            began = t += 0.75;
        }
        double seconds = Math.Ceiling(t), second = (sentences[3].To + sentences[4].From) / 2 + 0.2, within = (sentences[5].From + sentences[5].To) / 2;
        string clip = Path.Combine(_dir.Path, "talk-silent.mp4"), voice = Path.Combine(_dir.Path, "talk.wav");
        await MadeScreen.Video(clip, 640, 360, seconds, (dc, at) =>
        {
            // The picture is another from the second subject on, and once more in the middle of a sentence.
            dc.DrawRectangle(at < second ? Brushes.White : at < within ? Brushes.SteelBlue : Brushes.Wheat, null, new Rect(0, 0, 640, 360));
            dc.DrawEllipse(Brushes.Tomato, null, new Point(320 + 200 * Math.Sin(at), 180), 20, 20);
        });
        await File.WriteAllBytesAsync(voice, MadeScreen.Tones(seconds, words.Select(w => (w.Start, w.End, 210.0)).ToArray()).ToWav());
        var c = new VideoComposition { Title = "Talk", ScreenRecordings = new() { new ScreenRecording { Clip = clip, Microphone = new RecordedSound { File = voice } } } };
        (c.Canvas.Width, c.Canvas.Height) = (640, 360);
        c.Scenes.Add(new Scene { Kind = SceneKind.Footage, Footage = new FootageStretch() });
        return (await Written("talk.mp4", c), words, sentences, seconds);
    }

    [Fact]
    public async Task A_video_that_is_there_is_parted_in_its_pauses_with_its_text_and_its_own_sound()
    {
        var (file, words, sentences, seconds) = await Talk();
        var (c, notes) = await new FootageStudio(new VideoWriter()).ImportAsync(file, new RecordingVideo.ImportOptions { Text = Text, Title = "Lines and piles" }, hide: false, null, null, default);
        Assert.Empty(c.Validate());
        Assert.Equal("Lines and piles", c.Title);
        var shown = c.Scenes.Select(s => s.Footage!).ToList();
        _output.WriteLine(string.Join("; ", c.Scenes.Select(s => $"{s.Footage!.From:0.00}-{s.Footage.To:0.00} [{s.Chapter}] {s.Narration}")) + "\n" + string.Join("\n", notes));
        // All of it is there, once, and no sentence is cut in two.
        Assert.Equal(0, shown[0].From);
        Assert.Equal(seconds, shown[^1].To!.Value, 0);
        for (int i = 1; i < shown.Count; i++)
        {
            Assert.Equal(shown[i - 1].To, shown[i].From);
            Assert.DoesNotContain(sentences, s => shown[i].From > s.From - 0.05 && shown[i].From < s.To + 0.05);
        }
        Assert.Equal(new[] { "Queues", "Stacks" }, c.Scenes.Select(s => s.Chapter).OfType<string>().ToArray());
        Assert.Contains(c.Scenes, s => s.Chapter == "Stacks" && s.Footage!.From > sentences[3].To && s.Footage.From < sentences[4].From);

        // Every word is in the scene in which it is said, close to when it is said.
        Assert.True(await Off(c, words) < 0.35, "the captions are off");
        // Its own sound, in step.
        var pauses = sentences.Select(s => s.From).ToArray();
        FootageTests.Near(pauses, Sentences(FootageTests.Heard(c)), 0.03, "sentence");

        // Split in the third sentence: the second half goes on with the fourth, and nothing is heard of it.
        var root = JsonNode.Parse(c.ToJson())!.AsObject();
        double cut = StudioEdits.SplitAt(root, sentences[2].To - 0.2, await Laid(c));
        Assert.InRange(cut, sentences[2].To, sentences[3].From);
        var split = VideoComposition.FromJson(root.ToJsonString());
        Assert.Equal(c.Scenes.Count + 1, split.Scenes.Count);
        Assert.EndsWith("New ones wait at the tail.", split.Scenes[0].Narration);
        Assert.StartsWith("Nobody jumps", split.Scenes[1].Narration);
        FootageTests.Near(pauses, Sentences(FootageTests.Heard(split)), 0.03, "sentence after the split");
        Assert.True(await Off(split, words) < 0.35, "the captions are off after the split");
        StudioEdits.JoinNext(root, 1, await Laid(split));
        var joined = VideoComposition.FromJson(root.ToJsonString());
        Assert.Equal(c.Scenes[0].Narration, joined.Scenes[0].Narration);
        Assert.Equal((c.Scenes[0].Footage!.From, c.Scenes[0].Footage!.To), (joined.Scenes[0].Footage!.From, joined.Scenes[0].Footage!.To));
        Assert.Null(joined.Scenes[0].Cuts);

        // Words are taken out as from any recording: the picture and the sound of them go together.
        var laid = await Laid(c);
        double before = laid.Duration;
        StudioEdits.DeleteRange(root = JsonNode.Parse(c.ToJson())!.AsObject(), sentences[1].From - 0.1, sentences[1].To + 0.1, laid);
        var shorter = VideoComposition.FromJson(root.ToJsonString());
        Assert.DoesNotContain("first one in is", shorter.Scenes[0].Narration);
        double gone = sentences[1].To - sentences[1].From + 0.2;
        Assert.Equal(before - gone, new CompositionTimeline(shorter).Duration, 1);
        FootageTests.Near(pauses.Where((_, i) => i != 1).Select(p => p > sentences[1].From ? p - gone : p).ToArray(), Sentences(FootageTests.Heard(shorter)), 0.04, "sentence after one was taken out");
    }

    [Fact]
    public async Task Captions_beside_a_video_keep_their_times_and_what_cannot_be_read_is_refused()
    {
        var (file, _, sentences, _) = await Talk();
        string When(double t) => TimeSpan.FromSeconds(t).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
        var lines = string.Join(' ', Text.Split('\n', StringSplitOptions.TrimEntries).Where(l => !l.StartsWith('#'))).Split(". ", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().TrimEnd('.') + ".").ToArray();
        Assert.Equal(sentences.Count, lines.Length);
        string captions = string.Join("\n\n", sentences.Select((s, i) => $"{i + 1}\n{When(s.From)} --> {When(s.To)}\n{lines[i]}"));
        var (c, _) = await new FootageStudio(new VideoWriter()).ImportAsync(file, new RecordingVideo.ImportOptions { Text = captions }, hide: false, null, null, default);
        foreach (var s in c.Scenes)
        {
            var said = sentences.Select((q, i) => (q, i)).Where(q => q.q.From >= s.Footage!.From && q.q.To <= s.Footage.To).Select(q => lines[q.i]);
            Assert.Equal(string.Join(" ", said), s.Narration ?? "");
        }
        string broken = Path.Combine(_dir.Path, "broken.mp4");
        await File.WriteAllTextAsync(broken, "no video");
        await Assert.ThrowsAnyAsync<Exception>(() => new FootageStudio(new VideoWriter()).ImportAsync(broken, new RecordingVideo.ImportOptions(), hide: false, null, null, default));
    }

    private static List<double> Sentences(PcmAudio a)
    {
        var all = FootageTests.Begins(a, 210, 0.03);
        var ends = FootageTests.Begins(new PcmAudio(a.SampleRate, a.Samples.Reverse().ToArray()), 210, 0.03).Select(t => a.Samples.Length / (double)a.SampleRate - t).OrderBy(t => t).ToList();
        return all.Where(t => !ends.Any(e => e < t && t - e < 0.4)).ToList();
    }

    /// <summary>The video laid out with what is heard in each scene, as when it is made.</summary>
    private static async Task<CompositionTimeline> Laid(VideoComposition c)
    {
        var (voiced, seconds) = (new Dictionary<int, IReadOnlyList<(double Start, double End)>>(), new Dictionary<int, double>());
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (Footages.Of(c, c.Scenes[i]) is not { Recording.Microphone: { } microphone } shown) continue;
            var heard = FootageSound.Cut(await AudioFiles.ReadAsync(microphone.File), microphone.Start, shown, SceneClock.For(c.Scenes[i]));
            (voiced[i], seconds[i]) = (SpeechTiming.Voiced(heard), heard.Samples.Length / (double)heard.SampleRate);
        }
        return new CompositionTimeline(c, seconds, null, voiced);
    }

    /// <summary>How far the words of a video's captions are from when they are said, at most.</summary>
    private static async Task<double> Off(VideoComposition c, List<TimedWord> said)
    {
        var t = await Laid(c);
        var shown = Enumerable.Range(0, c.Scenes.Count).SelectMany(i => t.NarrationWords(i).Select(w => (w.Text, At: t.Starts[i] + w.Start))).ToList();
        Assert.Equal(said.Select(w => w.Text), shown.Select(w => w.Text));
        return said.Zip(shown).Max(p => Math.Abs(p.First.Start - p.Second.At));
    }
}
