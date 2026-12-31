using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A folder of its own for a test, gone after it.</summary>
public sealed class StudioFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("clicktrail-studio-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

public sealed class CompositionDocumentTests : IDisposable
{
    private readonly StudioFolder _folder = new();
    private DateTime _now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    public void Dispose() => _folder.Dispose();

    private const string Json = """
        {
          "schema": "clicktrail.video.v1", "title": "T",
          // the opening
          "scenes": [
            { "kind": "card", "title": "One", "seconds": 3 },
            { "kind": "card", "title": "Two", "seconds": 4 } // the end
          ]
        }
        """;

    private CompositionDocument Open(string? text = null)
    {
        File.WriteAllText(_folder.File("a.video.json"), text ?? Json);
        return CompositionDocument.Open(_folder.File("a.video.json"), () => _now);
    }

    private static Action<JsonObject> Title(int scene, string title) => c => c["scenes"]![scene]!["title"] = title;

    [Fact]
    public void Edits_have_names_and_can_be_undone_and_the_comments_stay()
    {
        var d = Open();
        Assert.False(d.IsChanged || d.CanUndo);
        Assert.True(d.Edit("Rename scene 1", Title(0, "First")));
        Assert.False(d.Edit("Rename scene 1", Title(0, "First")));   // nothing changes
        _now += TimeSpan.FromSeconds(5);
        d.Edit("Rename scene 2", Title(1, "Second"));
        Assert.Contains("// the opening", d.Text, StringComparison.Ordinal);
        Assert.Contains("// the end", d.Text, StringComparison.Ordinal);
        Assert.Equal(new[] { "Opened", "Rename scene 1", "Rename scene 2" }, d.Edits.Select(e => e.Name));
        Assert.Equal("Second", d.Composition!.Scenes[1].Title);
        Assert.Equal("Rename scene 2", d.UndoName);
        d.Undo();
        Assert.Equal("Two", d.Composition!.Scenes[1].Title);
        Assert.Equal("Rename scene 2", d.RedoName);
        d.Undo();
        Assert.False(d.IsChanged);
        d.Go(2);
        Assert.Equal("Second", d.Composition!.Scenes[1].Title);
        d.Undo();
        d.Edit("Another title", Title(1, "Else"));                   // what was undone is gone
        Assert.False(d.CanRedo);
        Assert.Equal(new[] { "Opened", "Rename scene 1", "Another title" }, d.Edits.Select(e => e.Name));
    }

    [Fact]
    public void A_slider_dragged_is_one_step_of_the_history()
    {
        var d = Open();
        foreach (var t in new[] { 3.5, 4.0, 5.0 }) { d.Edit("Length of scene 1", c => c["scenes"]![0]!["seconds"] = t, "seconds:1"); _now += TimeSpan.FromSeconds(0.2); }
        Assert.Equal(2, d.Edits.Count);
        Assert.Equal(5, d.Composition!.Scenes[0].Seconds);
        _now += TimeSpan.FromSeconds(3);
        d.Edit("Length of scene 1", c => c["scenes"]![0]!["seconds"] = 6, "seconds:1");
        Assert.Equal(3, d.Edits.Count);
        d.Undo();
        Assert.Equal(5, d.Composition!.Scenes[0].Seconds);
        d.Undo();
        Assert.Equal(3, d.Composition!.Scenes[0].Seconds);
    }

    [Fact]
    public void A_half_typed_text_keeps_the_last_good_picture()
    {
        var d = Open();
        int told = 0;
        d.Changed += (_, _) => told++;
        d.Put("Typed", d.Text.Replace("\"One\"", "\"One", StringComparison.Ordinal));
        Assert.NotNull(d.Problem);
        Assert.Equal("One", d.Composition!.Scenes[0].Title);
        Assert.Throws<InvalidDataException>(() => d.Edit("Rename", Title(0, "x")));
        d.Undo();
        Assert.Null(d.Problem);
        Assert.Equal(2, told);
    }

    [Fact]
    public void Saving_writes_the_file_and_a_new_video_asks_for_one()
    {
        var d = Open();
        d.Edit("Rename", Title(0, "First"));
        Assert.True(d.IsChanged);
        d.Save();
        Assert.False(d.IsChanged);
        Assert.Equal(d.Text, File.ReadAllText(d.Path!));
        d.Undo();
        Assert.True(d.IsChanged);
        var made = CompositionDocument.New("My first");
        Assert.Null(made.Problem);
        Assert.Empty(made.Composition!.Validate(null));
        Assert.Throws<InvalidOperationException>(() => made.Save());
        made.Save(_folder.File("b.video.json"));
        Assert.Equal("b.video.json", made.Name);
        Assert.Equal(new[] { "a.video.json", "b.video.json" }, Directory.GetFiles(_folder.Path).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Saved_in_another_folder_a_video_still_finds_what_was_beside_it()
    {
        Directory.CreateDirectory(_folder.File("one/pictures"));
        Directory.CreateDirectory(_folder.File("two/near"));
        File.WriteAllBytes(_folder.File("one/pictures/a.png"), new byte[] { 1 });
        File.WriteAllBytes(_folder.File("two/near/b.png"), new byte[] { 1 });
        string path = _folder.File("one/a.video.json");
        File.WriteAllText(path, """
            {
              "schema": "clicktrail.video.v1", // it stays
              "scenes": [
                { "kind": "image", "image": "pictures/a.png", "caption": "pictures/a.png" },
                { "kind": "image", "image": "../two/near/b.png" },
                { "kind": "image", "image": "pictures/missing.png" }
              ]
            }
            """);
        var d = CompositionDocument.Open(path);
        d.Edit("Another caption", o => o["scenes"]![0]!["caption"] = "A picture");
        d.Save(_folder.File("two/a.video.json"));
        void Finds()
        {
            Assert.Equal(new[] { true, true, false }, d.Composition!.Scenes.Select(s => File.Exists(s.Image)));
            Assert.Contains("\"near/b.png\"", d.Text);                        // beside it now: written so
            Assert.Contains("\"pictures/missing.png\"", d.Text);              // not there: left as it was
            Assert.Contains("// it stays", d.Text);
        }
        Finds();
        Assert.Equal(d.Text, File.ReadAllText(_folder.File("two/a.video.json")));
        Assert.False(d.IsChanged);
        // Undo goes back to the words before, not to the folder before; and a word is never taken for a file.
        d.Undo();
        Finds();
        Assert.Equal("pictures/a.png", d.Composition!.Scenes[0].Caption);
        Assert.Contains("one/pictures/a.png", d.Composition.Scenes[0].Image!.Replace('\\', '/'));
        // The first file is as it was.
        Assert.Contains("\"image\": \"pictures/a.png\"", File.ReadAllText(path));
    }

    [Fact]
    public void A_change_made_outside_is_taken_or_asked_about()
    {
        var d = Open();
        Assert.Equal(OutsideChange.None, d.Look());
        File.WriteAllText(d.Path!, Json.Replace("One", "Outside", StringComparison.Ordinal));
        Assert.Equal(OutsideChange.Taken, d.Look());
        Assert.Equal("Outside", d.Composition!.Scenes[0].Title);
        Assert.False(d.IsChanged);
        d.Undo();
        Assert.Equal("One", d.Composition!.Scenes[0].Title);
        d.Redo();
        d.Edit("Mine", Title(1, "Mine"));
        File.WriteAllText(d.Path!, Json.Replace("One", "Again", StringComparison.Ordinal));
        Assert.Equal(OutsideChange.Conflict, d.Look());
        Assert.Equal("Mine", d.Composition!.Scenes[1].Title);        // nothing is touched
        d.KeepMine();
        Assert.Equal(OutsideChange.None, d.Look());
        Assert.True(d.IsChanged);
        File.WriteAllText(d.Path!, Json.Replace("One", "Third", StringComparison.Ordinal));
        d.TakeOutside();
        Assert.Equal("Third", d.Composition!.Scenes[0].Title);
        d.Undo();
        Assert.Equal("Mine", d.Composition!.Scenes[1].Title);        // mine can be brought back
        File.Delete(d.Path!);
        Assert.Equal(OutsideChange.Gone, d.Look());
    }

    [Fact]
    public void What_was_not_saved_is_still_there_after_a_crash()
    {
        var store = new DraftStore(_folder.File("drafts"));
        var d = Open();
        Assert.False(store.Keep(d));
        d.Edit("Rename", Title(0, "Unsaved"));
        Assert.True(store.Keep(d, _now));
        var fresh = CompositionDocument.New("No file yet");
        fresh.Edit("Rename", Title(0, "New"));
        Assert.True(store.Keep(fresh, _now.AddMinutes(1)));
        // A second new video has a draft of its own.
        var other = CompositionDocument.New("Another");
        other.Edit("Rename", Title(0, "Other"));
        Assert.True(store.Keep(other, _now.AddMinutes(2)));
        Assert.Equal(3, store.All().Count);
        store.Forget(other);
        // Another start of the program.
        var after = new DraftStore(_folder.File("drafts"));
        var drafts = after.All();
        Assert.Equal(new[] { null, d.Path }, drafts.Select(x => x.Path));
        Assert.Equal(d.Text, after.Of(d.Path!)!.Text);
        after.Forget(drafts[0]);
        Assert.Equal(d.Path, Assert.Single(after.All()).Path);
        // Saved: the draft says nothing new.
        d.Save();
        Assert.Null(after.Of(d.Path!));
        store.Keep(d);
        Assert.Empty(Directory.GetFiles(_folder.File("drafts"), "*.draft"));
    }

    [Fact]
    public async Task A_draft_is_written_on_the_side_and_whoever_looks_for_it_waits()
    {
        var store = new DraftStore(_folder.File("drafts"));
        var d = Open();
        for (int i = 0; i < 20; i++)
        {
            d.Edit("Rename", Title(0, "Unsaved " + i));
            _ = store.KeepAsync(d);
        }
        Assert.Equal(d.Text, store.Of(d.Path!)!.Text);
        // One that was let go does not come back.
        _ = store.KeepAsync(d);
        store.Forget(d);
        Assert.Empty(Directory.GetFiles(_folder.File("drafts")));
        _ = store.KeepAsync(d);
        Assert.Single(store.All());
        _ = store.KeepAsync(d);
        store.Drop(store.FileOf(d));
        Assert.Empty(store.All());
        // One that cannot be written says so, and the next ones are written all the same.
        File.WriteAllText(_folder.File("file"), "");
        var other = new DraftStore(_folder.File("file/inside"));
        Assert.False(await other.KeepAsync(d));
        File.Delete(_folder.File("file"));
        Assert.True(await other.KeepAsync(d));
        Assert.Single(other.All());
    }

    [Fact]
    public void A_broken_draft_and_a_folder_that_cannot_be_written_stop_nothing()
    {
        Directory.CreateDirectory(_folder.File("drafts"));
        File.WriteAllText(_folder.File("drafts/x.draft"), "{ half");
        Assert.Empty(new DraftStore(_folder.File("drafts")).All());
        File.WriteAllText(_folder.File("file"), "");
        var d = Open();
        d.Edit("Rename", Title(0, "x"));
        Assert.False(new DraftStore(_folder.File("file/inside")).Keep(d));
    }
}

public sealed class StudioTimelineTests
{
    private const string Json = """
        { "schema": "clicktrail.video.v1", "title": "T", "canvas": { "resolution": "VGA", "fps": 30 }, "voice": { "pause": 0.5 },
          "scenes": [
            { "kind": "card", "title": "Hello", "narration": "Here the bell rings and the lesson starts for all of us.",
              "points": [ { "text": "First" }, { "text": "Second", "start": 2.5 } ],
              "markers": [ { "name": "ring", "at": { "word": "bell" }, "note": "loud" } ],
              "elements": [ { "type": "text", "text": "Ding", "x": 0.5, "y": 0.4, "at": { "word": "bell" }, "until": 4,
                "moves": [ { "at": 2, "seconds": 1, "x": 0.8, "ease": "line" }, { "seconds": 0.5, "y": 0.9 } ] } ],
              "sounds": [ { "effect": "ding", "at": 1 } ] },
            { "kind": "table", "title": "Data", "narration": "A row comes. Another row goes away now.",
              "table": { "name": "t", "columns": [ "id: int", "name" ], "rows": [ [1, "a"], [2, "b"] ], "steps": [ { "add": [3, "c"] }, { "delete": 1, "at": { "word": "goes" } } ] } },
            { "kind": "card", "title": "Quiet", "seconds": 5 } ] }
        """;

    private static readonly Dictionary<int, double> Voice = new() { [0] = 6, [1] = 5 };

    private static CompositionTimeline Lay(JsonObject c)
    {
        var made = VideoComposition.FromJson(c.ToJsonString());
        Assert.Empty(made.Validate(null));
        return new CompositionTimeline(Restructure.Apply(made), Voice.Where(v => v.Key < made.Scenes.Count && made.Scenes[v.Key].Narration is not null).ToDictionary(v => v.Key, v => v.Value));
    }

    private static (JsonObject Json, CompositionTimeline Laid, StudioTimeline Tracks) Make(string? json = null)
    {
        var c = SceneEdits.Read(json ?? Json);
        var t = Lay(c);
        return (c, t, new StudioTimeline(c, t));
    }

    private static StudioItem Find(StudioTimeline t, string path) => Assert.Single(t.Items, x => x.Path == path && x.Word is null);

    [Fact]
    public void Everything_is_on_its_track_with_its_place_in_the_file()
    {
        var (c, laid, t) = Make();
        Assert.Equal(new[] { "Hello", "Data", "Quiet" }, t.Items.Where(x => x.Track == StudioTrack.Scenes).Select(x => x.Text));
        double bell = laid.When(0, new Moment { Word = "bell" })!.Value;
        var element = Find(t, "scenes[0].elements[0]");
        Assert.Equal((StudioTrack.Elements, "Text: Ding", "Comes with the word \"bell\""), (element.Track, element.Text, element.Follows));
        Assert.Equal(bell, element.Start, 3);
        Assert.InRange(element.End, 4, 4.8);
        Assert.Equal(1, Find(t, "scenes[0].sounds[0]").Start, 3);
        var marker = Find(t, "scenes[0].markers[0]");
        Assert.Equal(("ring: loud", bell), (marker.Text, Math.Round(marker.Start, 6) == Math.Round(bell, 6) ? bell : marker.Start));
        // Points: one worked out, one with a time of its own.
        Assert.Equal(2.5, Find(t, "scenes[0].points[1]").Start, 3);
        Assert.Null(Find(t, "scenes[0].points[1]").Follows);
        Assert.NotNull(Find(t, "scenes[0].points[0]").Follows);
        // Steps of a table: with their sentence, or their word.
        double second = laid.Starts[1];
        var steps = new[] { Find(t, "scenes[1].table.steps[0]"), Find(t, "scenes[1].table.steps[1]") };
        Assert.Equal(laid.Lesson(1)!.Steps.Select(x => Math.Round(second + x, 6)), steps.Select(x => Math.Round(x.Start, 6)));
        Assert.All(steps, s => Assert.True(s.CanMove));
        Assert.Equal("Comes with the word \"goes\"", steps[1].Follows);
        Assert.Equal(12 + 8, t.Items.Count(x => x.Track == StudioTrack.Words));
        Assert.Contains(1.0, t.Snaps());
    }

    [Fact]
    public void Dragging_to_a_word_ties_it_to_the_word_and_elsewhere_it_keeps_its_word()
    {
        var (c, laid, t) = Make();
        double rings = laid.NarrationWords(0)[3].Start;
        StudioEdits.Move(c, Find(t, "scenes[0].elements[0]"), rings, laid);
        Assert.Equal("""{"word":"rings"}""", c["scenes"]![0]!["elements"]![0]!["at"]!.ToJsonString());
        var marker = Find(t, "scenes[0].markers[0]");
        StudioEdits.Move(c, marker, marker.Start + 0.15, laid);
        Assert.Equal("""{"word":"bell","after":0.15}""", c["scenes"]![0]!["markers"]![0]!["at"]!.ToJsonString());
        // The second "row" is the second time it is said.
        StudioEdits.Move(c, Find(t, "scenes[1].table.steps[0]"), laid.Starts[1] + laid.NarrationWords(1)[4].Start, laid);
        Assert.Equal("""{"word":"row","occurrence":2}""", c["scenes"]![1]!["table"]!["steps"]![0]!["at"]!.ToJsonString());
        StudioEdits.Move(c, Find(t, "scenes[0].sounds[0]"), 3.333, laid);
        Assert.Equal(3.33, (double)c["scenes"]![0]!["sounds"]![0]!["at"]!);
        StudioEdits.Move(c, Find(t, "scenes[0].points[0]"), 1.7, laid);
        Assert.Equal(1.7, (double)c["scenes"]![0]!["points"]![0]!["start"]!);
        var again = new StudioTimeline(c, Lay(c));
        Assert.Equal(1.7, Find(again, "scenes[0].points[0]").Start, 3);
        // An end that is a word follows too, one in seconds goes along.
        Assert.Equal(4 + rings - laid.When(0, new Moment { Word = "bell" })!.Value, (double)c["scenes"]![0]!["elements"]![0]!["until"]!, 1);
    }

    [Fact]
    public void The_end_of_things_can_be_dragged()
    {
        var (c, laid, t) = Make();
        StudioEdits.Stretch(c, Find(t, "scenes[0].elements[0]"), 5.2, laid);
        Assert.Equal(5.2, (double)c["scenes"]![0]!["elements"]![0]!["until"]!);
        StudioEdits.Stretch(c, Find(t, "scenes[0].elements[0]"), 50, laid);
        Assert.Null(c["scenes"]![0]!["elements"]![0]!["until"]);
        StudioEdits.Stretch(c, Find(t, "scenes[2]"), laid.Starts[2] + 3, laid);
        Assert.Equal(3, (double)c["scenes"]![2]!["seconds"]!);
    }

    [Fact]
    public void Markers_are_added_and_things_are_taken_out()
    {
        var (c, laid, t) = Make();
        Assert.Equal("marker 1", StudioEdits.AddMarker(c, laid.Starts[2] + 1.5, laid, "look here"));
        Assert.Equal("marker 2", StudioEdits.AddMarker(c, laid.Starts[2] + 2, laid));
        Assert.Equal("""[{"name":"marker 1","at":1.5,"note":"look here"},{"name":"marker 2","at":2}]""", c["scenes"]![2]!["markers"]!.ToJsonString());
        StudioEdits.Remove(c, Find(t, "scenes[0].sounds[0]"));
        Assert.Null(c["scenes"]![0]!["sounds"]);
        StudioEdits.Remove(c, Find(t, "scenes[1].table.steps[0]"));
        Assert.Single((JsonArray)c["scenes"]![1]!["table"]!["steps"]!);
        Lay(c);
    }

    // ------------------------------------------------------------------ trims

    [Fact]
    public void Ripple_moves_all_that_comes_after()
    {
        var (c, laid, _) = Make();
        Trims.Ripple(c, 1, laid.Lengths[0] + 2, laid);
        Assert.Equal(laid.Lengths[0] + 2, Lay(c).Lengths[0], 2);
        // Shorter than its voice and its pause: the pause gives way, the voice does not.
        var (d, before, _) = Make("""{ "schema": "clicktrail.video.v1", "title": "T", "voice": { "pause": 0.5 }, "scenes": [ { "kind": "card", "title": "A", "narration": "One two three four five six seven." }, { "kind": "card", "title": "B" } ] }""");
        Trims.Ripple(d, 1, before.Lengths[0] - 0.3, before);
        Assert.Equal(before.Lengths[0] - 0.3, Lay(d).Lengths[0], 2);
        Trims.Ripple(d, 1, 1, before);
        Assert.Equal(before.From(before.VoiceStart(0) + 6), Lay(d).Lengths[0], 2);
    }

    [Theory]
    [InlineData(1.2)]
    [InlineData(-1.1)]
    [InlineData(0.2)]
    public void Roll_moves_the_cut_and_no_word(double by)
    {
        var (c, laid, _) = Make("""{ "schema": "clicktrail.video.v1", "title": "T", "voice": { "pause": 0.5 }, "scenes": [ { "kind": "card", "title": "A", "narration": "One two three four five." }, { "kind": "card", "title": "B", "narration": "Six seven eight nine." }, { "kind": "card", "title": "C" } ] }""");
        Assert.Equal(by, Trims.Roll(c, 1, by, laid), 3);
        var after = Lay(c);
        Assert.Equal(laid.Starts[1] + by, after.Starts[1], 2);
        Assert.Equal(laid.Starts[2], after.Starts[2], 2);
        foreach (int i in new[] { 0, 1 })
            Assert.Equal(laid.NarrationWords(i).Select(w => Math.Round(laid.Starts[i] + w.Start, 2)), after.NarrationWords(i).Select(w => Math.Round(after.Starts[i] + w.Start, 2)));
        // And back again.
        Trims.Roll(c, 1, -by, after);
        var back = Lay(c);
        Assert.Equal(laid.Starts.Select(x => Math.Round(x, 2)), back.Starts.Select(x => Math.Round(x, 2)));
        Assert.Equal(Math.Round(laid.Starts[1] + laid.VoiceStart(1), 2), Math.Round(back.Starts[1] + back.VoiceStart(1), 2));
    }

    [Fact]
    public void Slide_moves_a_scene_between_its_neighbours()
    {
        var (c, laid, _) = Make("""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A", "seconds": 5 }, { "kind": "card", "title": "B", "seconds": 3 }, { "kind": "card", "title": "C", "seconds": 4 } ] }""");
        Assert.Equal(1.5, Trims.Slide(c, 2, 1.5, laid), 3);
        var after = Lay(c);
        Assert.Equal(new[] { 6.5, 3, 2.5 }, after.Lengths.Select(x => Math.Round(x, 2)));
        Assert.Equal(laid.Duration, after.Duration, 2);
        Assert.Equal(2, Trims.Slide(c, 2, 99, after), 3);            // the one after keeps half a second
        Assert.Throws<ArgumentException>(() => Trims.Slide(c, 1, 1, laid));
        Assert.Throws<ArgumentException>(() => Trims.Roll(c, 3, 1, laid));
    }

    [Fact]
    public void Slip_shows_another_part_of_a_clip()
    {
        var c = SceneEdits.Read("""{ "scenes": [ { "elements": [ { "type": "clip", "clip": "a.mp4", "play": { "from": 2, "to": 5 } }, { "type": "clip", "clip": "a.mp4" }, { "type": "text" } ] } ] }""");
        Assert.Equal(1.5, Trims.Slip(c, "scenes[0].elements[0]", 1.5, 10));
        Assert.Equal("""{"from":3.5,"to":6.5}""", StudioEdits.Find(c, "scenes[0].elements[0].play")!.ToJsonString());
        Assert.Equal(3.5, Trims.Slip(c, "scenes[0].elements[0]", 9, 10));
        Assert.Equal(-7, Trims.Slip(c, "scenes[0].elements[0]", -20, 10));
        Assert.Equal("""{"from":0,"to":3}""", StudioEdits.Find(c, "scenes[0].elements[0].play")!.ToJsonString());
        Trims.Slip(c, "scenes[0].elements[1]", 1, null);
        Assert.Equal(1, (double)StudioEdits.Find(c, "scenes[0].elements[1].play.from")!);
        Assert.Throws<ArgumentException>(() => Trims.Slip(c, "scenes[0].elements[2]", 1));
    }

    [Fact]
    public void Ripple_delete_takes_whole_scenes_and_the_words_of_others()
    {
        var (c, laid, _) = Make();
        // From the middle of the first scene to the end of the second.
        double from = laid.NarrationWords(0)[4].Start - 0.01;
        Assert.Equal("1 scene and 8 words deleted", StudioEdits.DeleteRange(c, from, laid.Starts[2], laid));
        Assert.Equal(2, ((JsonArray)c["scenes"]!).Count);
        Assert.Equal("Here the bell rings.", (string)c["scenes"]![0]!["narration"]!);
        Lay(c);
        // A silent scene is made shorter.
        var (d, silent, _) = Make();
        Assert.Equal("Made shorter", StudioEdits.DeleteRange(d, silent.Starts[2] + 1, silent.Starts[2] + 3, silent));
        Assert.Equal(3, Lay(d).Lengths[2], 2);
        Assert.Throws<ArgumentException>(() => StudioEdits.DeleteRange(d, 3, 3, silent));
        Assert.Throws<ArgumentException>(() => { var (e, one, _) = Make("""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A" } ] }"""); StudioEdits.DeleteRange(e, 0, 99, one); });
    }

    // ------------------------------------------------------------------ movement

    [Fact]
    public void Every_key_of_a_scene_is_on_one_view_with_its_graph()
    {
        var (c, laid, _) = Make();
        var row = Assert.Single(MoveKeys.Of(laid, 0));
        Assert.Equal("Text: Ding", row.Name);
        Assert.Equal(new[] { (2.0, 3.0, "x 0.8"), (3.0, 3.5, "y 0.9") }, row.Keys.Select(k => (Math.Round(k.Start, 3), Math.Round(k.End, 3), k.Values)));
        Assert.Equal(new[] { MotionValue.X, MotionValue.Y }, MoveKeys.Changing(row).Where(v => v is MotionValue.X or MotionValue.Y));
        var graph = MoveKeys.Graph(row.Motion, MotionValue.X, 1.5, 3.5, 201);
        Assert.Equal((0.5, 0.8), (Math.Round(graph.Least, 6), Math.Round(graph.Most, 6)));
        Assert.Equal(0.3, graph.Speeds[100], 3);                                     // three tenths of the frame in a second, evenly
        Assert.Equal(0, graph.Speeds[0], 6);
        MoveKeys.Shift(c, row.Keys[1], 3.4, laid.Heard(0));
        MoveKeys.Stretch(c, row.Keys[0], 0.4);
        var after = Assert.Single(MoveKeys.Of(Lay(c), 0));
        Assert.Equal(new[] { (2.0, 2.4), (3.4, 3.9) }, after.Keys.Select(k => (Math.Round(k.Start, 2), Math.Round(k.End, 2))));
    }

    [Fact]
    public void Values_set_at_a_time_become_a_key_or_change_the_one_there()
    {
        var (c, laid, _) = Make();
        var row = Assert.Single(MoveKeys.Of(laid, 0));
        MoveKeys.Set(c, row, 3.5, new Dictionary<MotionValue, double> { [MotionValue.Y] = 0.25 });
        Assert.Equal(0.25, (double)StudioEdits.Find(c, "scenes[0].elements[0].moves[1].y")!);
        MoveKeys.Set(c, row, 1.8, new Dictionary<MotionValue, double> { [MotionValue.X] = 0.1, [MotionValue.Scale] = 2 }, 0.5);
        Assert.Equal("""{"at":1.3,"seconds":0.5,"x":0.1,"scale":2}""", StudioEdits.Find(c, "scenes[0].elements[0].moves[0]")!.ToJsonString());
        Assert.Equal(3, ((JsonArray)StudioEdits.Find(c, "scenes[0].elements[0].moves")!).Count);
        Lay(c);
    }

    [Fact]
    public void A_drag_while_it_plays_becomes_moves_that_follow_the_hand()
    {
        // Along a curve, a rest, and back, sixty times a second with a small tremble.
        var random = new Random(5);
        (double X, double Y) Hand(double t) => t < 1 ? (0.2 + 0.5 * t, 0.5 - 0.3 * Math.Sin(t * Math.PI)) : t < 2 ? (0.7, 0.5) : (0.7 - 0.5 * (t - 2), 0.5);
        var hand = Enumerable.Range(0, 181).Select(k => k / 60.0).Select(t => (t + 4, Hand(t).X + (random.NextDouble() - 0.5) * 0.002, Hand(t).Y + (random.NextDouble() - 0.5) * 0.002)).ToList();
        var moves = MoveKeys.Recorded(hand);
        Assert.InRange(moves.Count, 4, 16);
        var c = SceneEdits.Read("""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A", "seconds": 9, "elements": [ { "type": "text", "text": "x", "x": 0.2, "y": 0.5 } ] } ] }""");
        ((JsonObject)StudioEdits.Find(c, "scenes[0].elements[0]")!)["moves"] = moves;
        var motion = MoveKeys.Of(Lay(c), 0)[0].Motion;
        foreach (var t in new[] { 0.3, 0.5, 0.9, 1.5, 2.4, 2.9 })
        {
            var state = motion.At(4 + t);
            Assert.InRange(Math.Abs(state.X - Hand(t).X) + Math.Abs(state.Y - Hand(t).Y), 0, 0.02);
        }
        Assert.Empty(MoveKeys.Recorded(new[] { (1.0, 0.5, 0.5) }));
    }

    [Fact]
    public void It_snaps_to_what_is_near_and_else_to_frames()
    {
        Assert.Equal(2.5, Snap.To(2.47, new[] { 1, 2.5, 2.6 }, 0.05, 30, out bool on));
        Assert.True(on);
        Assert.Equal(75 / 30.0, Snap.To(2.51, Array.Empty<double>(), 0.05, 30, out on), 6);
        Assert.False(on);
    }
}

public sealed class ShuttleTests
{
    private static Shuttle Made() => new() { Duration = 10, Fps = 30 };

    [Fact]
    public void A_scene_that_starts_between_two_pictures_is_shown_from_its_first_picture()
    {
        var s = Made();
        s.JumpTo(4.013);                                    // nearest: the picture at 4 s
        Assert.Equal(4, s.At, 6);
        s.JumpTo(4.013, 4.013, 6);                          // but that one still shows the scene before
        Assert.Equal(121 / 30.0, s.At, 6);
        s.JumpTo(6, 4.013, 6);                              // and the one at 6 s shows the next
        Assert.Equal(179 / 30.0, s.At, 6);
        s.JumpTo(3, 4, 6);
        Assert.Equal(4, s.At, 6);
        s.JumpTo(9.99, 9.99);
        Assert.Equal(299 / 30.0, s.At, 6);                  // never behind the last picture
        s.JumpTo(double.MaxValue);
        Assert.Equal(299 / 30.0, s.At, 6);
    }

    [Fact]
    public void The_keys_play_faster_with_each_press_both_ways()
    {
        var s = Made();
        s.Forward();
        Assert.Equal(1, s.Speed);
        s.Forward(); s.Forward();
        Assert.Equal(4, s.Speed);
        s.Tick(0.5);
        Assert.Equal(2, s.At, 6);
        s.Backward();
        Assert.Equal(-1, s.Speed);
        s.Tick(0.5);
        Assert.Equal(1.5, s.At, 6);
        Assert.False(Enumerable.Range(0, 100).All(_ => s.Tick(0.1)));
        Assert.Equal((0, 0), (s.At, s.Speed));
        s.Slowly(1);
        s.Tick(1);
        Assert.Equal(0.25, s.At, 6);
        s.Stop();
        Assert.Equal(Math.Round(0.25 * 30) / 30, s.At, 6);
    }

    [Fact]
    public void Frame_by_frame_it_stays_in_the_video()
    {
        var s = Made();
        s.Step(1);
        Assert.Equal(1 / 30.0, s.At, 6);
        s.Step(-5);
        Assert.Equal(0, s.At);
        s.JumpTo(99);
        Assert.Equal(299 / 30.0, s.At, 6);
        s.Step(1);
        Assert.Equal(299 / 30.0, s.At, 6);
        s.Toggle();                       // at the end it starts again
        Assert.Equal((0, 1), (s.At, s.Speed));
    }

    [Fact]
    public void Between_the_marks_it_stops_or_starts_over()
    {
        var s = Made();
        s.JumpTo(2); s.MarkIn();
        s.JumpTo(4); s.MarkOut();
        Assert.Equal((2, 4 + 1 / 30.0), s.Marked);
        s.JumpTo(3);
        s.Toggle();
        while (s.Tick(0.1)) { }
        Assert.Equal(4, s.At, 6);
        s.Loop = true;
        s.Toggle();
        Assert.Equal(2, s.At, 6);
        for (int k = 0; k < 30; k++) s.Tick(0.1);
        Assert.InRange(s.At, 2, 4.1);
        s.JumpTo(1); s.MarkOut();         // before the start: that one goes
        Assert.Null(s.In);
        s.ClearMarks();
        Assert.Equal((0, 10), s.Marked);
        s.JumpTo(8); s.MarkIn();
        s.Duration = 5;
        Assert.Null(s.In);
        Assert.InRange(s.At, 4.9, 5);
    }

    [Fact]
    public void What_plays_for_a_film_takes_no_notice_of_the_marks_and_ends_once()
    {
        var s = Made();
        s.JumpTo(2); s.MarkIn();
        s.JumpTo(4); s.MarkOut();
        s.Loop = s.Whole = true;
        // It starts where it stands, though that is behind the marks.
        s.JumpTo(5);
        s.Toggle();
        Assert.Equal((5, 1), (s.At, s.Speed));
        for (int k = 0; k < 40; k++) s.Tick(0.1);
        Assert.Equal(9, s.At, 6);
        while (s.Tick(0.1)) { }
        Assert.Equal(299 / 30.0, s.At, 6);
        Assert.False(s.Playing);
        // Through both marks from before them.
        s.JumpTo(1);
        s.Toggle();
        for (int k = 0; k < 50; k++) Assert.True(s.Tick(0.1));
        Assert.Equal(6, s.At, 6);
        s.Stop();
        // Afterwards they count again.
        s.Whole = false;
        s.Toggle();
        Assert.Equal(2, s.At, 6);
        for (int k = 0; k < 30; k++) s.Tick(0.1);
        Assert.InRange(s.At, 2, 4.1);
    }
}

public sealed class StudioListsTests
{
    public static TheoryData<string> Scenes() { var all = new TheoryData<string>(); foreach (var g in SceneGallery.All) all.Add(g.Name); return all; }

    [Theory, MemberData(nameof(Scenes))]
    public void Each_ready_made_scene_works_as_it_is(string name)
    {
        var g = Assert.Single(SceneGallery.All, x => x.Name == name);
        var c = SceneEdits.Read(CompositionDocument.New().Text);
        SceneEdits.Insert(c, g.Scene(), 2);
        var made = VideoComposition.FromJson(SceneEdits.Write(c));
        Assert.Empty(made.Validate(null));
        Assert.Equal(2, made.Scenes.Count);
        var t = new CompositionTimeline(Restructure.Apply(made), Pacing.EstimatedNarration(made));
        Assert.InRange(t.Lengths[1], 2, 60);
        Assert.NotEmpty(new StudioTimeline(c, t).Items);
    }

    [Fact]
    public void Every_sign_of_the_picker_can_be_written_in_a_formula()
    {
        Assert.All(SymbolList.All, s => Assert.Null(MathNotation.Problem(s.Tex + " x")));
        Assert.Equal(SymbolList.All.Count, SymbolList.All.Select(s => s.Tex).Distinct().Count());
        Assert.Equal("α", Assert.Single(SymbolList.Find("alpha")).Text);
        Assert.Contains(SymbolList.Find("arrows right"), s => s.Text == "→");
        Assert.All(new[] { "Greek", "Greek capitals", "Operators", "Comparisons", "Sets", "Logic", "Arrows", "Sums and integrals", "Brackets" }, g => Assert.Contains(SymbolList.All, s => s.Group == g));
    }
}

public sealed class RenderQueueTests : IDisposable
{
    private readonly StudioFolder _folder = new();
    public void Dispose() => _folder.Dispose();
    private RenderQueue Queue() => new(_folder.File("queue.json"));

    [Fact]
    public async Task Videos_are_made_in_order_and_one_that_fails_stops_no_other()
    {
        var q = Queue();
        var ids = new[] { "a", "b", "c" }.Select(n => q.Add(_folder.File(n + ".json"), _folder.File(n + ".mp4")).Id).ToArray();
        q.Move(ids[2], 0);
        var made = new List<string>();
        await q.WorkAsync((job, progress, _) =>
        {
            made.Add(job.Name);
            progress.Report(0.5);
            Assert.Equal(0.5, q.Share);
            return job.Name == "a.json" ? throw new InvalidDataException("no such scene") : Task.FromResult<string?>("2 min");
        });
        Assert.Equal(new[] { "c.json", "a.json", "b.json" }, made);
        Assert.Equal(new[] { (RenderState.Done, "2 min"), (RenderState.Failed, "no such scene"), (RenderState.Done, "2 min") }, q.Jobs.Select(j => (j.State, j.Message!)));
        q.Again(ids[0]);
        Assert.Equal(RenderState.Waiting, q.Jobs[^1].State);
        q.Clear();
        Assert.Single(q.Jobs);
        Assert.Single(Queue().Jobs);                 // kept in its file
    }

    [Fact]
    public async Task Paused_it_rests_where_it_is_and_goes_on()
    {
        var q = Queue();
        q.Add(_folder.File("a.json"), _folder.File("a.mp4"));
        q.Add(_folder.File("b.json"), _folder.File("b.mp4"));
        int frames = 0;
        var reached = new TaskCompletionSource();
        var work = q.WorkAsync(async (job, progress, ct) =>
        {
            var gate = RenderGate.Current!;
            for (int k = 0; k < 10; k++)
            {
                await gate.WhenOpen(ct);
                frames++;
                if (frames == 4) { q.Pause(); reached.SetResult(); }
            }
            return null;
        });
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(100);
        Assert.Equal(4, frames);
        Assert.True(q.Paused && q.Working);
        q.Resume();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(20, frames);
        Assert.False(q.Working);
        Assert.Null(RenderGate.Current);
    }

    [Fact]
    public async Task One_can_be_stopped_or_taken_out_while_it_is_made()
    {
        var q = Queue();
        var first = q.Add(_folder.File("a.json"), _folder.File("a.mp4"));
        var second = q.Add(_folder.File("b.json"), _folder.File("b.mp4"));
        q.Add(_folder.File("c.json"), _folder.File("c.mp4"));
        await q.WorkAsync(async (job, _, ct) =>
        {
            if (job.Id == first.Id) q.StopCurrent();
            if (job.Id == second.Id) q.Remove(job.Id);
            if (job.Name != "c.json") await Task.Delay(Timeout.Infinite, ct);
            return null;
        }).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new[] { ("a.json", RenderState.Stopped), ("c.json", RenderState.Done) }, q.Jobs.Select(j => (j.Name, j.State)));
    }

    [Fact]
    public async Task A_guide_with_private_places_waits_until_the_person_has_looked()
    {
        var q = Queue();
        q.Add(_folder.File("a.ctrail"), _folder.File("a.pdf"), form: "pdf");
        q.Add(_folder.File("b.ctrail"), _folder.File("b.pdf"), form: "pdf");
        Task<string?> Make(RenderJob job, IProgress<double> p, CancellationToken ct) =>
            job.Name == "a.ctrail" && !job.Looked ? throw new LookFirstException("1 place looks private") : Task.FromResult<string?>("3 steps");
        await q.WorkAsync(Make);
        Assert.Equal(new[] { (RenderState.Held, "1 place looks private", false), (RenderState.Done, "3 steps", false) }, q.Jobs.Select(j => (j.State, j.Message!, j.Looked)));
        Assert.False(q.Jobs[0].IsOver);
        q.Clear();                                    // what is done goes; what waits for the person stays, also in the file
        Assert.Equal((RenderState.Held, "pdf"), (Assert.Single(Queue().Jobs).State, Queue().Jobs[0].Form));
        q.Again(q.Jobs[0].Id);                        // tried again without looking, it is held again
        await q.WorkAsync(Make);
        Assert.Equal(RenderState.Held, Assert.Single(q.Jobs).State);
        q.Again(q.Jobs[0].Id, looked: true);
        await q.WorkAsync(Make);
        Assert.Equal((RenderState.Done, true), (Assert.Single(q.Jobs).State, q.Jobs[0].Looked));
        // Put on the list again, it is a new guide with a new look.
        var again = q.Add(_folder.File("a.ctrail"), _folder.File("a.pdf"), form: "pdf");
        Assert.Equal((RenderState.Waiting, false), (again.State, again.Looked));
        // The same guide in two forms is two jobs, and none takes a name that waits for another guide.
        q.Add(_folder.File("a.ctrail"), _folder.File("a.docx"), form: "docx");
        Assert.Equal(2, q.Jobs.Count(j => j.State == RenderState.Waiting));
        Assert.Contains("another", Assert.Throws<ArgumentException>(() => q.Add(_folder.File("c.ctrail"), _folder.File("a.docx"), form: "docx")).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task After_the_program_was_closed_the_rest_still_waits()
    {
        var q = Queue();
        q.Add(_folder.File("a.json"), _folder.File("a.mp4"));
        q.Add(_folder.File("b.json"), _folder.File("b.mp4"));
        using var closing = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => q.WorkAsync(async (_, _, ct) => { await closing.CancelAsync(); await Task.Delay(Timeout.Infinite, ct); return null; }, closing.Token));
        Assert.All(q.Jobs, j => Assert.Equal(RenderState.Waiting, j.State));
        // Even when it had no time to say so.
        File.WriteAllText(_folder.File("queue.json"), File.ReadAllText(_folder.File("queue.json")).Replace("\"waiting\"", "\"rendering\"", StringComparison.Ordinal));
        Assert.All(Queue().Jobs, j => Assert.Equal(RenderState.Waiting, j.State));
        File.WriteAllText(_folder.File("queue.json"), "not a list");
        Assert.Empty(Queue().Jobs);
    }

    [Fact]
    public void Two_videos_are_never_saved_over_each_other()
    {
        var q = Queue();
        var a = q.Add(_folder.File("a.json"), _folder.File("out.mp4"));
        Assert.Equal(a.Id, q.Add(_folder.File("A.json"), _folder.File("out.mp4")).Id);
        Assert.Throws<ArgumentException>(() => q.Add(_folder.File("b.json"), _folder.File("OUT.mp4")));
    }
}
