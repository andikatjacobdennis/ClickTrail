using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Work on composition files: the files they name, names not known, versions, search, find and replace, and scene edits.</summary>
public sealed class CompositionToolsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string At(string name) => Path.Combine(_dir.Path, name);

    private string Saved(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
        File.WriteAllText(At(name), text);
        return At(name);
    }

    private VideoTools Tools() => new(() => throw new InvalidOperationException("Nothing is drawn here."), new VersionHistory(At("versions")));

    // ------------------------------------------------------------------ files

    [Fact]
    public void Every_file_a_composition_names_is_listed_with_its_scene_and_made_whole()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "brand": { "logo": "logo.png" }, "music": { "file": "tune.wav" },
              "thumbnails": [ { "image": "thumb.png" } ],
              "scenes": [ { "kind": "image", "image": "a.png", "sounds": [ { "at": 1, "file": "ding.wav" } ] },
                          { "kind": "diagram", "nodes": [ { "id": "Api", "image": "api.svg" } ] },
                          { "kind": "game", "game": { "tiles": "sample:tiles", "sprites": { "hero": { "sheet": "hero.png" } } } },
                          { "kind": "card", "title": "End", "overlays": [ { "type": "image", "image": "C:/pictures/pen.png" } ] } ] }
            """);
        var files = CompositionFiles.Of(c);
        Assert.Equal(new[] { "logo.png", "tune.wav", "thumb.png", "a.png", "ding.wav", "api.svg", "hero.png", "C:/pictures/pen.png" }, files.Select(f => f.Path));
        Assert.Equal(new int?[] { null, null, null, 0, 0, 1, 2, 3 }, files.Select(f => f.Scene));
        Assert.Equal("Scene 2", files[5].Where);
        c.ResolvePaths(_dir.Path);
        Assert.Equal(At("a.png"), c.Scenes[0].Image);
        Assert.Equal(At("hero.png"), c.Scenes[2].Game!.Sprites["hero"].Sheet);
        Assert.Equal("sample:tiles", c.Scenes[2].Game!.Tiles);
        Assert.Equal("C:/pictures/pen.png", c.Scenes[3].Overlays[0].Image);
        Assert.Equal(8, CompositionFiles.Missing(c).Count);
    }

    [Fact]
    public void A_composition_and_its_files_are_collected_in_one_folder_and_found_again()
    {
        File.WriteAllText(At("one.png"), "1");
        Directory.CreateDirectory(At("other"));
        File.WriteAllText(At("other/one.png"), "2");
        var file = Saved("lesson.json", """
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "image", "image": "one.png" }, { "kind": "image", "image": "other/one.png" },
              { "kind": "image", "image": "one.png" }, { "kind": "image", "image": "gone.png" } ] }
            """);
        var (text, code) = Tools().Run("collect", new[] { file, "--out", At("all") });
        Assert.Equal(0, code);
        Assert.Contains("lesson.json and 2 files", text);
        Assert.Contains("Scene 4: the picture was not found", text);
        var made = VideoComposition.FromJson(File.ReadAllText(At("all/lesson.json")));
        Assert.Equal(new[] { "pictures/one.png", "pictures/one (2).png", "pictures/one.png" }, made.Scenes.Take(3).Select(s => s.Image));
        Assert.Equal("1", File.ReadAllText(At("all/pictures/one.png")));
        Assert.Equal("2", File.ReadAllText(At("all/pictures/one (2).png")));

        // The missing one turns up elsewhere: only its path changes in the file, and the comment stays.
        var broken = Saved("broken.json", "{ \"schema\": \"clicktrail.video.v1\", // mine\n  \"scenes\": [ { \"kind\": \"image\", \"image\": \"pics/gone.png\" } ] }");
        Directory.CreateDirectory(At("found/pics"));
        Directory.CreateDirectory(At("found/old"));
        File.WriteAllText(At("found/pics/gone.png"), "3");
        File.WriteAllText(At("found/old/gone.png"), "4");
        (text, code) = Tools().Run("relink", new[] { broken, "--in", At("found") });
        Assert.Equal(0, code);
        Assert.Contains("is now", text);
        // The one whose folder has the same name is the one meant.
        Assert.Equal("{ \"schema\": \"clicktrail.video.v1\", // mine\n  \"scenes\": [ { \"kind\": \"image\", \"image\": \"found/pics/gone.png\" } ] }", File.ReadAllText(broken));
        Assert.Contains("is where it says", Tools().Run("relink", new[] { broken, "--in", At("found") }).Text);
    }

    // ------------------------------------------------------------------ names not known

    [Fact]
    public void A_misspelt_setting_is_named_with_the_one_probably_meant()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "_mine": 1, "tittle": "Lists",
              "scenes": [ { "kind": "code", "code": "x", "highlightLine": [1], "overlays": [ { "type": "box", "widht": 4, "x": 1 } ] },
                          { "kind": "card", "title": "End", "zzz": true, "at": 3 } ] }
            """);
        Assert.Contains(c.Unknown, u => u.StartsWith("\"tittle\" is not known here", StringComparison.Ordinal) && u.EndsWith("Did you mean \"title\"?", StringComparison.Ordinal));
        Assert.Contains(c.Unknown, u => u.StartsWith("Scene 1: \"highlightLine\"", StringComparison.Ordinal) && u.Contains("\"highlight", StringComparison.Ordinal));
        Assert.Contains(c.Unknown, u => u.Contains("overlays 1: \"widht\"", StringComparison.Ordinal) && u.EndsWith("\"width\"?", StringComparison.Ordinal));
        Assert.Contains(c.Unknown, u => u == "Scene 2: \"zzz\" is not known here, so it does nothing.");
        Assert.DoesNotContain(c.Unknown, u => u.Contains("_mine", StringComparison.Ordinal));
        // What a composition writes itself has no such names.
        Assert.Empty(VideoComposition.FromJson(c.ToJson()).Unknown);
    }

    // ------------------------------------------------------------------ comparing

    private static VideoComposition Three(string narration = "First we open the file.", string title = "Files") => new()
    {
        Title = title,
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "Opening", Narration = "Welcome to the lesson." },
            new Scene { Kind = SceneKind.Code, Code = "var a = 1;\nvar b = 2;", Narration = narration },
            new Scene { Kind = SceneKind.Card, Title = "Closing", Narration = "That is all for today." },
        },
    };

    [Fact]
    public void Two_versions_are_compared_scene_by_scene()
    {
        Assert.False(CompositionDiff.Of(Three(), Three()).Any);
        Assert.Equal("Nothing changed.\n", CompositionDiff.Of(Three(), Three()).Text());

        var after = Three("First we open the file, then we read it.", "Files, again");
        after.Scenes[1].Code = "var a = 1;\nvar b = 3;\nvar c = 4;";
        after.Scenes.Insert(1, new Scene { Kind = SceneKind.Card, Title = "What you need" });
        after.Scenes.RemoveAt(3);
        var d = CompositionDiff.Of(Three(), after);
        Assert.Equal(new[] { SceneChangeKind.Same, SceneChangeKind.Added, SceneChangeKind.Changed, SceneChangeKind.Removed }, d.Scenes.Select(s => s.Kind));
        Assert.Equal("title: “Files” → “Files, again”", Assert.Single(d.Video));
        var changed = d.Scenes[2];
        Assert.Equal((2, 3), (changed.Before, changed.After));
        Assert.Contains("code: 2 lines added, 1 taken out", changed.Details);
        var text = d.Text();
        Assert.Contains("Scene 2 is new: card “What you need”", text);
        Assert.Contains("Scene 3 changed (it was scene 2)", text);
        Assert.Contains("Scene 3 was taken out: card “Closing”", text);
    }

    [Fact]
    public void A_scene_that_only_moved_is_said_to_have_moved()
    {
        var after = Three();
        var last = after.Scenes[2];
        after.Scenes.RemoveAt(2);
        after.Scenes.Insert(0, last);
        var moved = CompositionDiff.Of(Three(), after).Scenes.Where(s => s.Kind != SceneChangeKind.Same).ToList();
        Assert.Equal((SceneChangeKind.Moved, 3, 1), (Assert.Single(moved).Kind, moved[0].Before, moved[0].After));
    }

    [Fact]
    public void Versions_are_kept_compared_and_taken_back()
    {
        var file = Saved("v.json", Three().ToJson());
        var history = new VersionHistory(At("versions"));
        Assert.True(history.Keep(file, new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc)));
        Assert.False(history.Keep(file));   // the same: not kept twice
        File.WriteAllText(file, Three(title: "Files 2").ToJson());
        Assert.True(history.Keep(file, new DateTime(2026, 1, 2, 8, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new[] { 1, 2 }, history.Of(file).Select(v => v.Number));
        Assert.Empty(history.Of(At("another.json")));

        var (text, code) = Tools().Run("compare", new[] { file });
        Assert.Equal(0, code);
        Assert.Contains("Since version 1", text);
        Assert.Contains("“Files” → “Files 2”", text);
        (text, code) = Tools().Run("restore", new[] { file, "--version", "1" });
        Assert.Equal(0, code);
        Assert.Equal("Files", VideoComposition.FromJson(File.ReadAllText(file)).Title);
        Assert.Equal(3, history.Of(file).Count);   // what it was before going back is still there
        Assert.Equal(2, Tools().Run("restore", new[] { file, "--version", "9" }).Code);

        // Only so many are kept: the oldest go.
        for (int i = 0; i < VersionHistory.Most + 3; i++)
        {
            File.WriteAllText(file, Three(title: "T" + i).ToJson());
            history.Keep(file, new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc).AddMinutes(i));
        }
        Assert.Equal(VersionHistory.Most, history.Of(file).Count);
    }

    // ------------------------------------------------------------------ words

    [Fact]
    public void Words_are_replaced_in_what_viewers_see_and_the_rest_of_the_file_stays_as_it_was()
    {
        const string json = """
            {
              "schema": "clicktrail.video.v1", // a comment that stays
              "title": "The cat class",
              "scenes": [
                { "kind": "image",  "image": "cat.png", "narration": "A cat is not a catalogue. \"Cat\" is a class." },
                { "kind": "code", "code": "var cat = new Cat();\ncat.Speak();" }
              ]
            }
            """;
        var file = Saved("cats.json", json);
        var (text, code) = Tools().Run("replace", new[] { file, "--find", "cat", "--with", "dog", "--whole-words", "--match-case" });
        Assert.Equal(0, code);
        Assert.Contains("Changed in 3 places", text);
        Assert.Contains("Scene 1: narration", text);
        Assert.Equal(json.Replace("The cat class", "The dog class").Replace("A cat is", "A dog is").Replace("var cat", "var dog").Replace("\\ncat.Speak", "\\ndog.Speak"),
            File.ReadAllText(file));
        Assert.Equal(2, Tools().Run("replace", new[] { file, "--find", "horse", "--with", "cow" }).Code);
        // Any case, inside words too.
        var (all, places) = JsonTextEdit.FindAndReplace(json, "CAT", "dog", wholeWords: false, matchCase: false);
        Assert.Contains("dogalogue", all);
        Assert.Contains("\"image\": \"cat.png\"", all);
        Assert.Equal(3, places.Count);
    }

    [Fact]
    public void Every_video_that_explains_a_word_is_found_with_its_scene_and_time()
    {
        Saved("a/boxing.json", """
            { "schema": "clicktrail.video.v1", "title": "Values and references", "terms": [ { "term": "boxing", "meaning": "a value put in an object" } ],
              "scenes": [ { "kind": "card", "title": "Start", "seconds": 5 }, { "kind": "card", "title": "Why it costs", "narration": "It is slow. Boxing makes a new object each time. So avoid it." } ] }
            """);
        Saved("b/list.json", """
            { "schema": "clicktrail.playlist.v1", "title": "Course", "videos": [ { "title": "Lists", "scenes": [ { "kind": "code", "code": "// no boxing here\nvar x = 1;" } ] } ] }
            """);
        Saved("b/other.json", "{ \"boxing\": true }");
        var found = VideoSearch.Find("boxing", new[] { _dir.Path });
        Assert.Equal(new[] { "key term", "narration", "code" }, found.Select(f => f.What));
        Assert.Equal("boxing: a value put in an object", found[0].Text);
        Assert.Equal((2, "Boxing makes a new object each time."), (found[1].Scene, found[1].Text));
        Assert.InRange(found[1].Time, 4, 6);
        Assert.Equal("Lists", found[2].Title);
        Assert.Single(VideoSearch.Find("object slow", new[] { _dir.Path }));   // both words, in one scene
        Assert.Contains("scene 2 (about 0:05), narration", Tools().Run("find", new[] { "boxing", "--in", _dir.Path }).Text);
        Assert.Equal(2, Tools().Run("find", new[] { "monads", "--in", _dir.Path }).Code);
    }

    // ------------------------------------------------------------------ scenes

    private static JsonObject Lesson() => SceneEdits.Read("""
        { "schema": "clicktrail.video.v1", "thumbnails": [ { "scene": 2 }, { "scene": 3 } ],
          "scenes": [
            { "kind": "card", "title": "Start" },
            { "kind": "terminal", "chapter": "Run it", "narration": "First we build it. Then we run it. At last we test it again.",
              "steps": [ { "command": "build" }, { "command": "run" }, { "command": "test", "at": "test" } ],
              "overlays": [ { "type": "text", "text": "early", "start": 1, "end": 2 }, { "type": "text", "text": "late", "start": 6, "end": 8 },
                            { "type": "text", "text": "word", "at": { "word": "it", "occurrence": 3 } } ] },
            { "kind": "card", "title": "End" } ] }
        """);

    private static string[] Titles(JsonObject c) => VideoComposition.FromJson(SceneEdits.Write(c)).Scenes.Select(s => s.Title ?? s.Narration ?? "").ToArray();

    [Fact]
    public void A_scene_is_split_where_a_sentence_ends_and_everything_goes_to_its_half()
    {
        var c = Lesson();
        SceneEdits.Split(c, 2, 1, 2.5);
        var v = VideoComposition.FromJson(SceneEdits.Write(c));
        Assert.Equal(4, v.Scenes.Count);
        Assert.Equal(("First we build it.", "Then we run it. At last we test it again."), (v.Scenes[1].Narration, v.Scenes[2].Narration));
        Assert.Equal(("Run it", null), (v.Scenes[1].Chapter, v.Scenes[2].Chapter));
        Assert.Equal(new[] { "build" }, v.Scenes[1].Steps.Select(s => s.Command));
        Assert.Equal(new[] { "run", "test" }, v.Scenes[2].Steps.Select(s => s.Command));
        Assert.Equal(new[] { "early" }, v.Scenes[1].Overlays.Select(o => o.Text));
        Assert.Equal(new[] { "late", "word" }, v.Scenes[2].Overlays.Select(o => o.Text));
        // The second half's voice starts 0.35 s after its picture, as every scene's does: what follows the words keeps its place beside them.
        Assert.Equal((3.85, 5.85), (v.Scenes[2].Overlays[0].Start, v.Scenes[2].Overlays[0].End));
        // "it" was said once in the first half: its third time is the second time now.
        Assert.Equal(2, v.Scenes[2].Overlays[1].At!.Occurrence);
        Assert.Equal(new int?[] { 2, 4 }, v.Thumbnails!.Select(t => t.Scene));
        Assert.Throws<ArgumentException>(() => SceneEdits.Split(Lesson(), 1, 1, 1));

        // Joined again, the words follow on and what named a word still means the same one.
        SceneEdits.Join(c, 2, 2.15);
        v = VideoComposition.FromJson(SceneEdits.Write(c));
        Assert.Equal("First we build it. Then we run it. At last we test it again.", v.Scenes[1].Narration);
        Assert.Equal(new[] { "build", "run", "test" }, v.Scenes[1].Steps.Select(s => s.Command));
        Assert.Equal(3, v.Scenes[1].Overlays.Single(o => o.Text == "word").At!.Occurrence);
        Assert.Equal(6, v.Scenes[1].Overlays.Single(o => o.Text == "late").Start);
        Assert.Contains("only two of one kind", Assert.Throws<ArgumentException>(() => SceneEdits.Join(c, 1, 1)).Message);
    }

    [Fact]
    public void Times_that_are_set_for_words_go_along_when_scenes_are_joined()
    {
        var c = SceneEdits.Read("""
            { "schema": "clicktrail.video.v1", "scenes": [
                { "kind": "card", "title": "A", "narration": "Open it. Then save it.", "seconds": 5, "wordTimes": [ { "word": "it", "occurrence": 2, "at": 3 } ] },
                { "kind": "card", "title": "A", "narration": "Close it and open it again.", "seconds": 4, "wordTimes": [ { "word": "close", "at": 0.5 }, { "word": "it", "at": 0.9 }, { "word": "open", "at": 1.6 } ] } ] }
            """);
        SceneEdits.Join(c, 1, 5);
        var s = Assert.Single(VideoComposition.FromJson(SceneEdits.Write(c)).Scenes);
        Assert.Equal("Open it. Then save it. Close it and open it again.", s.Narration);
        // "it" was said twice before, and "open" once: they are the third and the second now.
        Assert.Equal(new[] { ("it", 2, 3.0), ("close", 1, 5.5), ("it", 3, 5.9), ("open", 2, 6.6) }, s.WordTimes!.Select(w => (w.Word, w.Occurrence, w.At)));
        var words = SpeechTiming.Words(s.Narration!, 9, null, s.WordTimes);
        Assert.Equal((5.5, 5.9, 6.6), (words[5].Start, words[6].Start, words[8].Start));
    }

    [Fact]
    public void Scenes_are_copied_moved_and_taken_out_and_thumbnails_follow_them()
    {
        var c = Lesson();
        SceneEdits.Copy(c, 1);
        Assert.Equal(new[] { "Start", "Start", "First we build it. Then we run it. At last we test it again.", "End" }, Titles(c));
        SceneEdits.Remove(c, 1);
        SceneEdits.Move(c, 3, 1);
        Assert.Equal("End", Titles(c)[0]);
        Assert.Equal(new int?[] { 3, 1 }, VideoComposition.FromJson(SceneEdits.Write(c)).Thumbnails!.Select(t => t.Scene));
        Assert.Throws<ArgumentException>(() => SceneEdits.Move(c, 1, 9));
        var file = Saved("s.json", SceneEdits.Write(Lesson()));
        Assert.Contains("split after sentence 2", Tools().Run("scenes", new[] { file, "--split", "2", "--after", "2" }).Text);
        Assert.Equal(4, VideoComposition.FromJson(File.ReadAllText(file)).Scenes.Count);
        Assert.Equal(1, Tools().Run("scenes", new[] { file }).Code);
        Assert.Contains("Unknown option", Tools().Run("scenes", new[] { file, "--explode", "2" }).Text);
    }

    // ------------------------------------------------------------------ room on the disk

    [Fact]
    public void The_disk_space_a_render_needs_is_said_before_it_starts()
    {
        (string Text, bool Stop)? Check(long free, double seconds = 600) => DiskRoom.Check(1920, 1080, 30, seconds, @"C:\cache", @"C:\videos\a.mp4", _ => free);
        Assert.Null(Check(20L << 30));
        var tight = Check(1L << 30)!.Value;
        Assert.False(tight.Stop);
        Assert.Contains("may need up to 1.1 GB on C:", tight.Text);
        var none = Check(300L << 20)!.Value;
        Assert.True(none.Stop);
        Assert.Contains("300 MB is free", none.Text);
        // Each drive is counted for what it holds: here the finished video's drive is the full one.
        var other = DiskRoom.Check(1920, 1080, 30, 600, @"C:\cache", @"D:\a.mp4", p => p.StartsWith("D", StringComparison.Ordinal) ? 200L << 20 : 90L << 30)!.Value;
        Assert.Contains("free on D:", other.Text);
        Assert.Null(DiskRoom.Check(1920, 1080, 30, 600, @"\\server\share", null, _ => 0));
        Assert.Null(DiskRoom.Low(new[] { "C:\\x", null }, _ => 1L << 30));
        Assert.Contains("almost full (100 MB free)", DiskRoom.Low(new[] { "C:\\x" }, _ => 100L << 20));
    }

    [Fact]
    public void The_scenes_that_took_longest_to_draw_are_named()
    {
        Assert.Null(DrawingReport.Note(new[] { (10.0, 100), (20.0, 100) }));   // quick: nothing to say
        Assert.Null(DrawingReport.Note(new[] { (50.0, 100), (50.0, 100), (50.0, 100) }));   // none stands out
        Assert.Equal("Slowest to draw: scene 2 (1 min 40 s, 1000 ms a frame).", DrawingReport.Note(new[] { (5.0, 100), (100.0, 100), (5.0, 100) }));
    }
}
