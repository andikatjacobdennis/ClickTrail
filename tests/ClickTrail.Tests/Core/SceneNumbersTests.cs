using System.IO;
using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A video that takes scenes from another file has more scenes than its own file: what is changed in the file is the scene that was meant.</summary>
public sealed class SceneNumbersTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _file;
    /// <summary>What is said while the screen is recorded: 14 s with "um" as the third word of the second sentence.</summary>
    private static readonly List<TimedWord> Said = MadeSpeech.Timed("Bafo balu bemi beno bipa. Dafo dalu um demi deno. Gafo galu gemi geno gipa.", start: 0.8, word: 0.36, pause: 0.7);

    public SceneNumbersTests()
    {
        File.WriteAllText(Path.Combine(_dir.Path, "intro.json"), """
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "One", "narration": "Um, hello." }, { "kind": "card", "title": "Two" }, { "kind": "card", "title": "Three" } ] }
            """);
        _file = Path.Combine(_dir.Path, "video.json");
        string times = string.Join(", ", Said.Select(w => $$"""{ "word": "{{LessonSchedule.Bare(w.Text)}}", "at": {{w.Start.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }"""));
        File.WriteAllText(_file, $$"""
            { "schema": "clicktrail.video.v1", "title": "T", "voice": { "recordings": "voice" },
              "screenRecordings": [ { "clip": "screen.mp4", "microphone": { "file": "voice.wav" } } ],
              "scenes": [
                { "kind": "card", "title": "Hello" },
                { "use": "intro.json" },
                { "kind": "footage", "footage": { "from": 0, "to": 12 }, "narration": "{{string.Join(' ', Said.Select(w => w.Text))}}", "wordTimes": [ {{times}} ] },
                { "use": "intro.json", "part": "2" },
                { "kind": "card", "title": "End", "narration": "Um, this is the end." }
              ] }
            """);
    }

    public void Dispose() => _dir.Dispose();

    private VideoComposition Read() => VideoComposition.FromFile(_file);
    private JsonObject Json() => SceneEdits.Read(File.ReadAllText(_file));
    private static JsonObject Scene(JsonObject c, int number) => (JsonObject)c["scenes"]![number - 1]!;
    private static CompositionTimeline Lay(VideoComposition c) => new(c, Pacing.EstimatedNarration(c));

    /// <summary>All scenes but these are as they were.</summary>
    private static void Only(JsonObject before, JsonObject after, params int[] changed)
    {
        for (int n = 1; n <= 5; n++) Assert.True(JsonNode.DeepEquals(Scene(before, n), Scene(after, n)) != changed.Contains(n), $"scene {n}: {Scene(after, n).ToJsonString()}");
    }

    [Fact]
    public void Each_scene_knows_its_place_in_the_file()
    {
        var c = Read();
        Assert.Equal(new[] { "Hello", "One", "Two", "Three", null, "Two", "End" }, c.Scenes.Select(s => s.Title));
        int?[] places = { 1, null, null, null, 3, null, 5 };
        Assert.Equal(places, c.Scenes.Select((_, i) => c.PlaceInFile(i)));
        Assert.Equal(new[] { 0, -1, 4, -1, 6, -1 }, Enumerable.Range(1, 6).Select(c.SceneInFile));
        Assert.Equal(places, c.Scenes.Select((_, i) => Lay(c).NumberOf(i)));
        // A copy, and a video whose blocks were opened before, keep them.
        var copy = DeliveryPresets.Copy(c);
        copy.ResolvePaths(_dir.Path);
        Assert.Equal(places, copy.Scenes.Select((_, i) => copy.PlaceInFile(i)));
        // Without blocks a scene's place is its number.
        var plain = VideoComposition.FromText("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "A" }, { "kind": "card", "title": "B" } ] }""");
        Assert.Equal(new int?[] { 1, 2 }, plain.Scenes.Select((_, i) => plain.PlaceInFile(i)));
        Assert.All(plain.Scenes, s => Assert.Null(s.InFile));
        Assert.Equal(1, plain.SceneInFile(2));
        Assert.Equal(new int?[] { 1, 2 }, plain.Scenes.Select((_, i) => Lay(plain).NumberOf(i)));
    }

    [Fact]
    public void How_many_scenes_a_scene_of_the_file_stands_for()
    {
        int Stands(string scene, string? folder) => SceneBlocks.Stands((JsonObject)JsonNode.Parse(scene)!, folder);
        Assert.Equal(3, Stands("""{ "use": "intro.json" }""", _dir.Path));
        Assert.Equal(2, Stands("""{ "use": "intro.json", "part": "2-3" }""", _dir.Path));
        Assert.Equal(1, Stands("""{ "kind": "card", "title": "A" }""", _dir.Path));
        // One that cannot be opened counts as one.
        Assert.Equal(1, Stands("""{ "use": "none.json" }""", _dir.Path));
        Assert.Equal(1, Stands("""{ "use": "intro.json" }""", null));
    }

    [Fact]
    public void Your_recordings_stay_with_their_scenes()
    {
        // The recordings count the scenes of the opened video: the last card is the seventh.
        Directory.CreateDirectory(Path.Combine(_dir.Path, "voice"));
        foreach (int n in new[] { 1, 7 }) File.WriteAllBytes(Path.Combine(_dir.Path, "voice", $"scene-0{n}.wav"), new byte[44]);
        var c = Json();
        var there = RecordingNumbers.Of(c, _file);
        Assert.Equal(new[] { 1, 7 }, there.Order());
        RecordingNumbers.Keep(c, there, x => ((JsonArray)x["scenes"]!).RemoveAt(0), _file);
        Assert.Equal(7, (int?)Scene(c, 4)["recordedAs"]);
        Assert.Null(Scene(c, 2)["recordedAs"]);
        Assert.Null(Scene(c, 1)["recordedAs"]);
        // A new scene in the first place would speak with the voice of the one that was there.
        RecordingNumbers.Keep(c, there, x => ((JsonArray)x["scenes"]!).Insert(0, new JsonObject { ["kind"] = "card", ["title"] = "New" }), _file);
        Assert.Equal(8, (int?)Scene(c, 1)["recordedAs"]);
        Assert.Null(Scene(c, 5)["recordedAs"]);   // it is the seventh again
        Assert.DoesNotContain("\u0001", c.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_written_down_goes_into_the_scene_it_was_heard_in()
    {
        var (c, before) = (Json(), Json());
        SpokenScenes.Put(c, new WrittenDown(3, "Other words.", Array.Empty<WordTime>()));
        Only(before, c, 3);
        Assert.Equal("Other words.", (string?)Scene(c, 3)["narration"]);
        Assert.Null(Scene(c, 3)["wordTimes"]);
    }

    [Fact]
    public void Places_are_hidden_in_the_scene_that_shows_them()
    {
        var (c, before) = (Json(), Json());
        var seen = new WatchedClip(640, 480, 12, 15, Array.Empty<PictureChange>(), new[] { new HiddenPlace("email address", 100, 20, new[] { new double[] { 40, 60, 2 }, new double[] { 40, 60, 5 } }) }, Array.Empty<double>(), 30);
        Assert.Equal(1, FootageEdits.Hide(c, Read(), _ => seen, blur: false));
        Only(before, c, 3);
        Assert.Equal("cover", (string?)Assert.Single((JsonArray)Scene(c, 3)["overlays"]!)!["type"]);
    }

    [Fact]
    public void Filler_words_leave_the_scenes_of_this_file_and_a_recorded_screen_loses_their_moment()
    {
        string json = File.ReadAllText(_file);
        var found = RecordingTidy.Look(Read(), new Dictionary<int, PcmAudio>());
        Assert.Equal(new[] { (3, "um"), (5, "Um,") }, found.Select(f => (f.Scene, f.Text!)));   // "Um, hello." is in the other file
        var after = SceneEdits.Read(RecordingTidy.Take(json, found, 1));
        Only(Json(), after, 3, 5);
        Assert.Equal("This is the end.", (string?)Scene(after, 5)["narration"]);
        Assert.Equal("Bafo balu bemi beno bipa. Dafo dalu demi deno. Gafo galu gemi geno gipa.", (string?)Scene(after, 3)["narration"]);
        // The "um" is cut out of the picture and the sound, and every other word is where it is said.
        var um = Said[7];
        var cut = (JsonObject)Assert.Single((JsonArray)Scene(after, 3)["cuts"]!)!;
        Assert.InRange((double)cut["start"]!, um.Start - 0.05, um.Start + 0.01);
        Assert.InRange((double)cut["end"]!, um.End, Said[8].Start + 0.01);
        double gone = (double)cut["end"]! - (double)cut["start"]!;
        var made = VideoComposition.FromJson(after.ToJsonString());
        var words = SpeechTiming.Words(made.Scenes[2].Narration!, 12 - gone, null, made.Scenes[2].WordTimes);
        foreach (var (w, k) in Said.Where(w => w != um).Select((w, k) => (w, k))) Assert.Equal(w.Start - (w.Start > um.Start ? gone : 0), words[k].Start, 2);
        Assert.Contains("Scene 3", RecordingTidy.Report(found, 1, recordings: false), StringComparison.Ordinal);
    }

    [Fact]
    public void A_filler_word_whose_moment_nobody_knows_leaves_only_the_text()
    {
        string json = File.ReadAllText(_file);
        var c = SceneEdits.Read(json);
        Scene(c, 3).Remove("wordTimes");
        var read = VideoComposition.FromJson(c.ToJsonString());
        var found = RecordingTidy.Look(read, new Dictionary<int, PcmAudio>());
        var um = found.Single(f => f.Text == "um");
        Assert.Equal((0, 0, null), (um.From, um.To, um.Until));
        var after = Scene(SceneEdits.Read(RecordingTidy.Take(c.ToJsonString(), found, 1)), 3);
        Assert.DoesNotContain(" um ", (string?)after["narration"], StringComparison.Ordinal);
        Assert.Null(after["cuts"]);
    }

    [Fact]
    public void Edits_on_the_timeline_change_the_scene_that_is_meant()
    {
        // Words are deleted.
        var (c, before) = (Json(), Json());
        StudioEdits.DeleteWords(c, 3, 5, 5, Lay(Read()));
        Only(before, c, 3);
        Assert.Equal("Bafo balu bemi beno bipa. Gafo galu gemi geno gipa.", (string?)Scene(c, 3)["narration"]);
        // A scene is split where it plays: the fifth of the video, the third of the file.
        c = Json();
        var t = Lay(Read());
        StudioEdits.SplitAt(c, t.Starts[4] + 6.2, t);
        Assert.Equal(6, ((JsonArray)c["scenes"]!).Count);
        Assert.Equal(("footage", "footage"), ((string?)Scene(c, 3)["kind"], (string?)Scene(c, 4)["kind"]));
        Assert.Equal("intro.json", (string?)Scene(c, 5)["use"]);
        // What comes from the other file cannot be changed here.
        Assert.Throws<ArgumentException>(() => StudioEdits.SplitAt(Json(), t.Starts[2] + 1, t));
        Assert.Throws<ArgumentException>(() => StudioEdits.AddMarker(Json(), t.Starts[3] + 1, t));
        // Nothing of this file follows the third scene directly.
        Assert.Throws<ArgumentException>(() => StudioEdits.JoinNext(Json(), 3, t));
    }
}
