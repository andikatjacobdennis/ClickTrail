using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A made-up microphone: the test says what it hears.</summary>
internal sealed class FakeMicrophone : IVoiceInput
{
    private Action<short[]>? _heard;
    public string? Asked;
    public string? Fails;
    public int Stops;
    public IReadOnlyList<string> Microphones => new[] { "Desk", "Headset" };
    public int Rate => 16_000;
    public void Start(string? microphone, Action<short[]> heard) { if (Fails is not null) throw new IOException(Fails); (Asked, _heard) = (microphone, heard); }
    public void Stop() { Stops++; _heard = null; }
    public bool IsOn => _heard is not null;

    public void Say(double seconds, int loud)
    {
        var x = new short[(int)(seconds * Rate)];
        for (int k = 0; k < x.Length; k++) x[k] = (short)Math.Clamp(loud * Math.Sin(k * 0.09) * (1 + 0.3 * Math.Sin(k * 0.002)), -32768, 32767);
        for (int k = 0; k < x.Length; k += 800) _heard?.Invoke(x[k..Math.Min(x.Length, k + 800)]);
    }
}

/// <summary>The form of every setting, read from the schema.</summary>
public sealed class SettingsBookTests
{
    private static JsonObject Video(string scenes = """{ "kind": "card", "title": "A", "narration": "Hello there.", "elements": [ { "type": "text", "text": "Hi", "x": 0.5 } ] }""") =>
        SceneEdits.Read($$"""{ "schema": "clicktrail.video.v1", "title": "T", "canvas": { "resolution": "HD", "fps": 30 }, "scenes": [ {{scenes}} ] }""");

    private static Setting Of(JsonObject c, string path, string name) => SettingsBook.Of(c, path).Single(s => s.Name == name);

    [Fact]
    public void Every_part_of_a_video_has_a_form_with_an_explanation_for_nearly_every_setting()
    {
        var c = Video();
        foreach (var path in new[] { "", "canvas", "voice", "music", "brand", "scenes[0]", "scenes[0].elements[0]" })
        {
            var form = SettingsBook.Of(c, path);
            Assert.True(form.Count >= 5, $"\"{path}\" has {form.Count} settings");
            int told = form.Count(s => s.About is { Length: > 3 });
            Assert.True(told >= form.Count * 0.6, $"\"{path}\": only {told} of {form.Count} settings are explained");
            Assert.DoesNotContain(form, s => s.Name is "schema" or "scenes");
        }
        Assert.Empty(SettingsBook.Of(c, "nothing"));
        Assert.Equal("Pause after", Of(c, "scenes[0]", "pauseAfter").Label);
        Assert.Equal((SettingKind.Text, "A", true), (Of(c, "scenes[0]", "title").Kind, Of(c, "scenes[0]", "title").Value, Of(c, "scenes[0]", "title").Given));
        Assert.Equal((SettingKind.Number, "0.5"), (Of(c, "scenes[0].elements[0]", "x").Kind, Of(c, "scenes[0].elements[0]", "x").Value));
        Assert.Equal(SettingKind.YesNo, Of(c, "canvas", "captions").Kind);
        Assert.Contains("fade", Of(c, "scenes[0]", "transition").Choices);
        Assert.Equal(SettingKind.Moment, Of(c, "scenes[0].elements[0]", "at").Kind);
        Assert.Equal(SettingKind.File, Of(c, "scenes[0].elements[0]", "image").Kind);
        Assert.False(Of(c, "voice", "pace").Given);
    }

    [Fact]
    public void What_is_typed_is_written_the_way_the_file_wants_it()
    {
        var c = Video();
        void Set(string path, string name, string? typed) => SettingsBook.Set(c, path, Of(c, path, name), typed);
        Set("voice", "pause", "0.5");                                       // a part that was not there is made
        Set("scenes[0]", "seconds", "7");
        Set("scenes[0].elements[0]", "at", "there");
        Set("canvas", "captions", "true");
        Set("scenes[0]", "transition", "slide");
        Assert.Equal("0.5 7 there true slide", $"{c["voice"]!["pause"]} {c["scenes"]![0]!["seconds"]} {c["scenes"]![0]!["elements"]![0]!["at"]} {c["canvas"]!["captions"]} {c["scenes"]![0]!["transition"]}");
        Assert.Empty(VideoComposition.FromJson(c.ToJsonString()).Validate());

        Set("scenes[0].elements[0]", "at", "1.25");
        Assert.Equal(1.25, (double)c["scenes"]![0]!["elements"]![0]!["at"]!);
        Set("scenes[0].elements[0]", "at", """{ "word": "there", "after": 0.2 }""");
        Assert.Equal(0.2, (double)c["scenes"]![0]!["elements"]![0]!["at"]!["after"]!);
        Set("scenes[0]", "transition", " ");
        Assert.Null(c["scenes"]![0]!["transition"]);
        // A part written as text.
        Set("scenes[0].elements[0]", "moves", """[ { "at": 2, "x": 0.8 } ]""");
        Assert.Equal(0.8, (double)c["scenes"]![0]!["elements"]![0]!["moves"]![0]!["x"]!);

        Assert.Contains("must be a number", Assert.Throws<ArgumentException>(() => Set("scenes[0]", "seconds", "long")).Message);
        Assert.Contains("cannot be read", Assert.Throws<ArgumentException>(() => Set("scenes[0].elements[0]", "moves", "[ { ")).Message);
    }

    [Fact]
    public void A_value_written_another_way_than_the_form_knows_is_shown_as_it_is()
    {
        var c = Video("""{ "kind": "card", "title": "A", "narration": "Hello there.", "elements": [ { "type": "text", "text": "Hi", "at": { "word": "there" } } ] }""");
        var at = Of(c, "scenes[0].elements[0]", "at");
        Assert.Contains("there", at.Value);
        Assert.Equal(SettingKind.Part, Of(c, "scenes[0]", "elements").Kind);
        Assert.StartsWith("[", Of(c, "scenes[0]", "elements").Value);
    }
}

/// <summary>Takes of a scene's words, recorded and kept.</summary>
public sealed class TakesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void A_take_keeps_what_was_said_without_the_silence_at_its_ends()
    {
        var mic = new FakeMicrophone();
        var recorder = new TakeRecorder(mic);
        Assert.Null(recorder.Stop());
        recorder.Start("Headset");
        Assert.True(recorder.IsRecording);
        Assert.Equal("Headset", mic.Asked);
        mic.Say(1.5, 4);
        Assert.InRange(recorder.Level, 0, 0.45);
        mic.Say(2, 9000);
        Assert.InRange(recorder.Level, 0.7, 1);
        Assert.False(recorder.TooLoud);
        mic.Say(2, 4);
        Assert.Equal(5.5, recorder.Seconds, 2);
        var take = recorder.Stop()!;
        Assert.InRange(take.Seconds, 2, 2.7);
        Assert.Equal(1, mic.Stops);
        Assert.False(recorder.IsRecording);

        recorder.Start();
        mic.Say(1, 40_000);
        Assert.True(recorder.TooLoud);
        Assert.NotNull(recorder.Stop());
        recorder.Start();
        Assert.False(recorder.TooLoud);
        mic.Say(1, 3);
        Assert.Null(recorder.Stop());                                      // nothing was said
        mic.Fails = "No microphone was found.";
        Assert.Contains("No microphone", Assert.Throws<IOException>(() => recorder.Start()).Message);
        Assert.False(recorder.IsRecording);
    }

    private static PcmAudio Tone(double seconds) => new(16_000, Enumerable.Range(0, (int)(16_000 * seconds)).Select(k => (short)(8000 * Math.Sin(k * 0.1))).ToArray());

    [Fact]
    public void Each_take_is_a_file_of_its_own_and_the_last_one_is_used_until_another_is_chosen()
    {
        string folder = Path.Combine(_dir.Path, "voice");
        Assert.Empty(TakeFiles.All(folder, 3));
        Assert.Equal("scene-03.wav", Path.GetFileName(TakeFiles.Save(folder, 3, Tone(1))));
        Assert.Equal("scene-03-take2-best.wav", Path.GetFileName(TakeFiles.Save(folder, 3, Tone(2))));
        Assert.Equal("scene-03-take3-best.wav", Path.GetFileName(TakeFiles.Save(folder, 3, Tone(3))));
        TakeFiles.Save(folder, 4, Tone(1));
        var all = TakeFiles.All(folder, 3);
        Assert.Equal(new[] { 1, 2, 3 }, all.Select(t => t.Take.Number));
        Assert.Equal(new[] { false, false, true }, all.Select(t => t.Take.Best));
        TakeFiles.Use(folder, 3, all[0].Take.Path);
        Assert.Equal(new[] { true, false, false }, TakeFiles.All(folder, 3).Select(t => t.Take.Best));
        // The video says the chosen one.
        var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card" }, { "kind": "card" }, { "kind": "card", "narration": "One." } ] }""");
        Assert.EndsWith(" voice", TakeFiles.FolderOf(c, Path.Combine(_dir.Path, "Lesson.video.json")));
        Assert.Equal("Lesson voice", Path.GetFileName(TakeFiles.FolderOf(c, Path.Combine(_dir.Path, "Lesson.video.json"))));
        c.Voice.Recordings = folder;
        Assert.Equal(folder, TakeFiles.FolderOf(c, "x.json"));
        Assert.Equal(3, c.RecordingParts(2).Single().Takes.Count);
    }

    [Fact]
    public void The_player_reads_the_sound_faster_slower_and_to_its_end()
    {
        // 2 seconds at 1,000 a second: the left side counts up, the right side down.
        var sound = new PlayableSound(Enumerable.Range(0, 2000).SelectMany(k => new[] { (short)k, (short)-k }).ToArray(), 1000, 2);
        var block = new short[200];
        Assert.True(WavePlayer.Fill(block, sound, 0.01, 1, 0));
        Assert.Equal(((short)10, (short)-10, (short)109), (block[0], block[1], block[198]));
        Assert.True(WavePlayer.Fill(block, sound, 0, 0.5, 0));
        Assert.Equal(((short)1, (short)49), (block[4], block[196]));
        Assert.True(WavePlayer.Fill(block, sound, 0, 1, 100));            // the block after it goes on where it ended
        Assert.Equal((short)100, block[0]);
        Assert.True(WavePlayer.Fill(block, sound, 1.95, 2, 0));
        Assert.Equal(((short)1998, (short)0, (short)0), (block[48], block[60], block[61]));   // past its end it is silent
        Assert.False(WavePlayer.Fill(block, sound, 2, 1, 0));
        // Backward it is read from its end to its start.
        Assert.True(WavePlayer.Fill(block, sound, 1, -1, 0));
        Assert.Equal(((short)1000, (short)999), (block[0], block[2]));
    }
}

/// <summary>A scene keeps its own recordings when its number changes, and halves of a recorded scene say half of it.</summary>
public sealed class RecordingNumbersTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private JsonObject Four(params int[] recorded)
    {
        Directory.CreateDirectory(Path.Combine(_dir.Path, "voice"));
        foreach (int n in recorded) File.WriteAllBytes(Path.Combine(_dir.Path, "voice", $"scene-{n:00}.wav"), new PcmAudio(16_000, new short[16_000]).ToWav());
        return SceneEdits.Read("""
            { "schema": "clicktrail.video.v1", "voice": { "recordings": "voice" }, "scenes": [
              { "kind": "card", "title": "one", "narration": "One is said here. It has two sentences." }, { "kind": "card", "title": "two", "narration": "Two." },
              { "kind": "card", "title": "three", "narration": "Three." }, { "kind": "card", "title": "four", "narration": "Four." } ] }
            """);
    }

    private string File_ => Path.Combine(_dir.Path, "v.json");

    /// <summary>Each scene's title and the recording it says.</summary>
    private string Told(JsonObject c)
    {
        var v = VideoComposition.FromJson(c.ToJsonString());
        v.ResolvePaths(_dir.Path);
        return string.Join(", ", v.Scenes.Select((s, i) => $"{s.Title}:{(v.RecordingFor(i) is { } f ? Path.GetFileNameWithoutExtension(f)[6..] : "-")}"));
    }

    private void Keep(JsonObject c, Action<JsonObject> change) => RecordingNumbers.Keep(c, RecordingNumbers.Of(c, File_), change);

    [Fact]
    public void Recordings_go_with_their_scenes_when_these_are_moved_added_copied_and_taken_out()
    {
        var c = Four(1, 2, 4);
        Assert.Equal(new[] { 1, 2, 4 }, RecordingNumbers.Of(c, File_).Order());
        Assert.Equal("one:01, two:02, three:-, four:04", Told(c));
        Keep(c, x => SceneEdits.Move(x, 4, 1));
        Assert.Equal("four:04, one:01, two:02, three:-", Told(c));
        Keep(c, x => SceneEdits.Insert(x, new JsonObject { ["kind"] = "card", ["title"] = "new", ["narration"] = "New." }, 1));
        Assert.Equal("new:-, four:04, one:01, two:02, three:-", Told(c));
        Keep(c, x => SceneEdits.Copy(x, 3));
        Assert.Equal("new:-, four:04, one:01, one:01, two:02, three:-", Told(c));
        Keep(c, x => SceneEdits.Remove(x, 1));
        Keep(c, x => SceneEdits.Remove(x, 2));
        Keep(c, x => SceneEdits.Move(x, 1, 4));
        Assert.Equal("one:01, two:02, three:-, four:04", Told(c));
        // Back at its place, nothing needs to be said, and no trace of the work is left.
        Assert.DoesNotContain("recordedAs", c.ToJsonString());
        Assert.DoesNotContain("was", c.ToJsonString().Replace("\\u0001", ""));
        // Without recordings nothing is written.
        var plain = Four();
        Directory.Delete(Path.Combine(_dir.Path, "voice"), true);
        Keep(plain, x => SceneEdits.Move(x, 1, 3));
        Assert.DoesNotContain("recordedAs", plain.ToJsonString());
        Assert.Empty(RecordingNumbers.In("voice"));
    }

    [Fact]
    public void Halves_of_a_recorded_scene_say_their_part_and_are_one_again_when_joined()
    {
        var c = Four(1);
        var v = VideoComposition.FromJson(c.ToJsonString());
        v.ResolvePaths(_dir.Path);
        var t = new CompositionTimeline(v, new Dictionary<int, double> { [0] = 4.0 });
        var map = RecordingEdits.Cut(new PcmAudio(16_000, new short[64_000]), null).Map;
        double at = 0;
        Keep(c, x => at = StudioEdits.SplitAt(x, 1.5, t, new Dictionary<int, RecordingMap> { [0] = map }));
        Assert.InRange(at, 1.5, 3);
        var (a, b) = (c["scenes"]![0]!, c["scenes"]![1]!);
        Assert.Equal(("One is said here.", "It has two sentences."), ((string)a["narration"]!, (string)b["narration"]!));
        double cut = (double)a["voiceCuts"]![0]![0]!;
        Assert.InRange(cut, 1.2, 2.8);
        Assert.Equal((0, cut), ((double)b["voiceCuts"]![0]![0]!, (double)b["voiceCuts"]![0]![1]!));
        Assert.Equal((1, "cut"), ((int)b["recordedAs"]!, (string)b["transition"]!));
        Assert.Equal("one:01, one:01, two:-, three:-, four:-", Told(c));

        var again = VideoComposition.FromJson(c.ToJsonString());
        again.ResolvePaths(_dir.Path);
        Keep(c, x => StudioEdits.JoinNext(x, 1, new CompositionTimeline(again, new Dictionary<int, double> { [0] = 2, [1] = 2 })));
        Assert.Equal("One is said here. It has two sentences.", (string)c["scenes"]![0]!["narration"]!);
        Assert.Null(c["scenes"]![0]!["voiceCuts"]);
        Assert.Equal(4, ((JsonArray)c["scenes"]!).Count);

        // Two scenes with a recording each cannot be one.
        c = Four(1, 2);
        v = VideoComposition.FromJson(c.ToJsonString());
        v.ResolvePaths(_dir.Path);
        Assert.Contains("recordings of their own", Assert.Throws<ArgumentException>(() => StudioEdits.JoinNext(c, 1, new CompositionTimeline(v, new Dictionary<int, double> { [0] = 2, [1] = 1 }))).Message);
    }

    [Fact]
    public void A_silent_scene_is_split_where_the_playhead_is_with_its_elements_where_they_have_got_to()
    {
        var c = SceneEdits.Read("""
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "S", "seconds": 10,
              "markers": [ { "name": "a", "at": 2 }, { "name": "b", "at": 7 } ],
              "elements": [
                { "id": "stays", "type": "text", "text": "Stays", "x": 0.2, "enter": "pop", "moves": [ { "at": 1, "seconds": 1, "x": 0.4 }, { "x": 0.6 }, { "at": 8, "x": 0.9 } ] },
                { "id": "early", "type": "text", "text": "Early", "until": 3 }, { "id": "late", "type": "text", "text": "Late", "at": 6.5, "moves": [ { "at": 8, "y": 0.1 } ] } ] } ] }
            """);
        var v = VideoComposition.FromJson(c.ToJsonString());
        Assert.Empty(v.Validate());
        Assert.Equal(5, StudioEdits.SplitAt(c, 5, new CompositionTimeline(v)));
        var made = VideoComposition.FromJson(c.ToJsonString());
        Assert.Empty(made.Validate());
        Assert.Equal((5, 5), (made.Scenes[0].Seconds, made.Scenes[1].Seconds));
        Assert.Equal(new[] { "stays", "early" }, made.Scenes[0].Elements!.Select(e => e.Id));
        Assert.Equal(new[] { "stays", "late" }, made.Scenes[1].Elements!.Select(e => e.Id));
        Assert.Equal(("a", "b"), (made.Scenes[0].Markers!.Single().Name, made.Scenes[1].Markers!.Single().Name));
        Assert.Equal(2, made.Scenes[1].Markers![0].At!.Seconds);
        var stays = made.Scenes[1].Elements![0];
        Assert.Equal((0.6, null, 1), (stays.X, stays.Enter, stays.Moves!.Count));
        Assert.Equal(3, stays.Moves[0].At!.Seconds);
        Assert.Equal(2, made.Scenes[0].Elements![0].Moves!.Count);
        Assert.Equal((1.5, 3.0), (made.Scenes[1].Elements![1].At!.Seconds, made.Scenes[1].Elements![1].Moves![0].At!.Seconds));
        Assert.Contains("too near", Assert.Throws<ArgumentException>(() => StudioEdits.SplitAt(c, 0.05, new CompositionTimeline(made))).Message);
    }

    [Fact]
    public void Words_and_steps_keep_their_moments_when_a_spoken_scene_is_split_and_joined_again()
    {
        var c = SceneEdits.Read("""
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "code", "code": "a();\nb();", "narration": "First we call a. Then we call b.",
              "wordTimes": [ { "word": "we", "at": 0.3 }, { "word": "we", "occurrence": 2, "at": 2.4 } ],
              "overlays": [ { "type": "text", "text": "late", "start": 3, "end": 4 } ] } ] }
            """);
        var v = VideoComposition.FromJson(c.ToJsonString());
        Assert.Empty(v.Validate());
        var t = new CompositionTimeline(v, new Dictionary<int, double> { [0] = 4.0 });
        double second = t.NarrationWords(0)[4].Start;
        StudioEdits.SplitAt(c, 2, t);
        var made = VideoComposition.FromJson(c.ToJsonString());
        Assert.Equal((0.3, 1), (made.Scenes[0].WordTimes!.Single().At, made.Scenes[1].WordTimes!.Single().Occurrence));
        Assert.Equal(2.4 - (second - 0.35), made.Scenes[1].WordTimes![0].At, 2);
        Assert.Empty(made.Scenes[0].Overlays);
        Assert.Equal(3 - (second - 0.35), made.Scenes[1].Overlays[0].Start, 2);
        Assert.Empty(made.Validate());

        StudioEdits.JoinNext(c, 1, new CompositionTimeline(made, new Dictionary<int, double> { [0] = 1.9, [1] = 2 }));
        var joined = VideoComposition.FromJson(c.ToJsonString());
        Assert.Equal("First we call a. Then we call b.", joined.Scenes.Single().Narration);
        Assert.InRange(joined.Scenes[0].Overlays[0].Start, 2.6, 3.4);
    }
}
