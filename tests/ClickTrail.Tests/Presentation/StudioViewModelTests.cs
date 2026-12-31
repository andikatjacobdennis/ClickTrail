using System.Windows.Input;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The video editor: everything it does to a video, without its window.</summary>
public sealed class StudioViewModelTests
{
    internal const string Lesson = """
        {
          // A lesson to work on.
          "schema": "clicktrail.video.v1",
          "title": "Loops",
          "canvas": { "resolution": "VGA", "fps": 30 },
          "scenes": [
            { "kind": "card", "title": "Loops", "narration": "A loop repeats its steps.", "chapter": "Start" },
            // The code.
            { "kind": "code", "title": "for", "language": "csharp", "code": "for (int i = 0; i < 3; i++)\n    Print(i);", "narration": "First it counts. Then it prints the number.",
              "overlays": [ { "type": "text", "text": "Note", "x": 40, "y": 60, "at": "prints", "end": 20 } ] },
            { "kind": "card", "title": "End", "seconds": 6,
              "elements": [ { "id": "ball", "type": "shape", "shape": "circle", "x": 0.2, "y": 0.5, "width": 0.1, "height": 0.1, "moves": [ { "at": 1, "seconds": 1, "x": 0.6 }, { "at": 3, "seconds": 0.5, "y": 0.2 } ] } ] }
          ]
        }
        """;

    private static void Run(Func<StudioDesk, Task> test) => StudioDesk.Run(test);

    [Fact]
    public void Every_action_has_a_command_a_name_and_keys_of_its_own() => Run(d =>
    {
        Assert.Equal(StudioActions.All.Count, d.Vm.Actions.Count);
        Assert.Equal(StudioActions.All.Count, StudioActions.All.Select(a => a.Id).Distinct().Count());
        Assert.DoesNotContain(StudioActions.All, a => a.Title.Length == 0);
        Assert.Equal("save", d.Vm.Keys.For(Key.S, ModifierKeys.Control)!.Id);
        Assert.Equal("saveAs", d.Vm.Keys.For(Key.S, ModifierKeys.Control | ModifierKeys.Shift)!.Id);
        Assert.Equal("split", d.Vm.Keys.For(Key.S, ModifierKeys.None)!.Id);
        Assert.Equal("zoomIn", d.Vm.Keys.For(Key.OemPlus, ModifierKeys.Control)!.Id);
        Assert.Equal("redo", d.Vm.Keys.For(Key.Z, ModifierKeys.Control | ModifierKeys.Shift)!.Id);
        Assert.Equal("scenes", d.Vm.Keys.For(Key.D1, ModifierKeys.Control)!.Id);
        Assert.Null(d.Vm.Keys.For(Key.Q, ModifierKeys.None));
        // While text is typed, letters are letters; what has no meaning in a text still works.
        Assert.True(StudioActions.BelongsToText(Key.S, ModifierKeys.None));
        Assert.True(StudioActions.BelongsToText(Key.Z, ModifierKeys.Control));
        Assert.False(StudioActions.BelongsToText(Key.S, ModifierKeys.Control));
        Assert.False(StudioActions.BelongsToText(Key.F7, ModifierKeys.None));
        Assert.Equal(StudioActions.All.Count - 1, d.Vm.PaletteEntries().Count);
        // With nothing open, only what starts something can be done.
        Assert.True(d.Vm.Actions["open"].CanExecute());
        Assert.False(d.Vm.Actions["save"].CanExecute());
        Assert.False(d.Vm.Press(Key.Space, ModifierKeys.None, false));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_start_page_lists_what_was_opened_and_what_was_not_saved() => Run(async d =>
    {
        Assert.True(d.Vm.IsStart);
        Assert.False(d.Vm.HasRecent || d.Vm.HasUnsaved);
        Assert.NotEmpty(d.Vm.Templates);
        await d.OpenAsync(Lesson);
        Assert.False(d.Vm.IsStart);
        Assert.Equal("lesson.video.json - ClickTrail", d.Vm.Title);
        d.Vm.SceneTitle = "Loops, step by step";
        d.Now = d.Now.AddSeconds(2);
        d.Vm.Watch();                                                       // kept in case the program ends now
        d.Services.Editors.Clear();                                             // as after a crash
        using (var next = d.Make())
        {
            Assert.Equal("lesson.video.json", next.Recent.Single().Name);
            var draft = next.Unsaved.Single();
            Assert.Equal("lesson.video.json", draft.Name);
            next.OpenEntry(draft);
            Assert.Equal("Loops, step by step", next.SceneTitle);
            Assert.StartsWith("• ", next.Title);
            Assert.False(next.HasUnsaved && next.Unsaved.Count > 1);
        }
        d.Messages.Answers.Enqueue(PromptResult.Cancel);
        d.Do("start");
        Assert.True(d.Vm.IsOpen);                                          // "Cancel" stays
        d.Messages.Answers.Enqueue(PromptResult.No);
        d.Do("start");
        Assert.True(d.Vm.IsStart && d.Vm.Laid is null && d.Vm.Cards.Count == 0);
        // A file that is gone is taken off the list, with a word about it.
        d.Vm.OpenFile(d.At("gone.json"));
        Assert.Contains("could not be opened", d.Messages.Errors.Last());
        Assert.True(d.Vm.StatusIsBad);
        d.Vm.ForgetEntry(d.Vm.Recent.Single());
        Assert.Empty(d.Vm.Recent);
    });

    [Fact]
    public void A_new_video_starts_from_nothing_from_a_look_or_from_a_script() => Run(async d =>
    {
        d.Do("new");
        await d.SettleAsync();
        Assert.True(d.Vm is { IsOpen: true, SceneCount: 1, Problem: null } && d.Vm.Laid is not null);
        Assert.StartsWith("New video", d.Vm.Title);
        Assert.True(d.Vm.NewFrom(d.Vm.Templates[0]));
        Assert.Contains(d.Vm.Templates[0].Name, d.Vm.Status);
        File.WriteAllText(d.At("talk.txt"), "# Start\n\nA first part that says what a loop is.\n\nA second part that shows one.\n");
        d.Files.OpenPath = d.At("talk.txt");
        d.Do("script");
        Assert.True(d.Vm.SceneCount >= 2, d.Vm.Status);
        await d.SettleAsync();
        Assert.Null(d.Vm.Problem);
        // Saved, it is found again; its look can be kept for others.
        d.Files.SaveFilePath = d.At("Talk.video.json");
        d.Do("save");
        Assert.True(File.Exists(d.At("Talk.video.json")) && d.Vm.Title == "Talk.video.json - ClickTrail");
        d.Files.SaveFilePath = d.At("My look.json");
        d.Do("template");
        Assert.Contains(d.Vm.Templates, t => t.Name == "My look");
        Assert.True(File.Exists(d.At("My look.json")));
    });

    [Fact]
    public void A_problem_report_is_saved_from_the_editor() => Run(async d =>
    {
        await d.OpenAsync(Lesson, "lesson.json");
        string title = d.Vm.Document!.Composition!.Title!, zip = Path.Combine(d.Vm.Document.Folder, "report.zip");
        d.Files.SaveFilePath = null;
        d.Do("report");
        Assert.False(File.Exists(zip));
        d.Files.SaveFilePath = zip;
        d.Do("report");
        await d.UntilAsync(() => d.Messages.Told.Count > 0, "the report");
        Assert.Contains("made-up words", d.Messages.Told[^1]);
        using var z = System.IO.Compression.ZipFile.OpenRead(zip);
        Assert.NotNull(z.GetEntry("about.txt"));
        using var r = new StreamReader(z.GetEntry("video/video.json")!.Open());
        Assert.DoesNotContain(title, r.ReadToEnd());
    });

    [Fact]
    public void Fields_change_the_file_keep_its_comments_and_can_be_undone() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        d.Vm.SelectScene(2);
        Assert.Equal(("Scene 2 of 3 - Code", "for", "First it counts. Then it prints the number."), (d.Vm.SceneHeading, d.Vm.SceneTitle, d.Vm.SceneWords));
        d.Vm.SceneTitle = "The for loop";
        d.Vm.SceneChapter = "Code";
        d.Vm.SceneSeconds = "9.5";
        d.Vm.SceneNote = "Ask a friend.";
        var text = d.Vm.Document!.Text;
        Assert.Contains("// The code.", text);
        Assert.Contains("\"title\": \"The for loop\"", text);
        Assert.Contains("\"seconds\": 9.5", text);
        Assert.Equal(5, d.Vm.Edits.Count);
        Assert.Equal("Undo: Note for yourself of scene 2", d.Vm.UndoTip);
        d.Vm.SceneSeconds = "soon";
        Assert.True(d.Vm.StatusIsBad && d.Vm.SceneSeconds == 9.5.ToString(System.Globalization.CultureInfo.CurrentCulture));
        d.Do("undo");
        d.Do("undo");
        Assert.Equal(("", ""), (d.Vm.SceneNote, d.Vm.SceneSeconds));
        d.Vm.GoToEdit(d.Vm.Edits.Last());
        Assert.Equal(Lesson, d.Vm.Document!.Text);
        d.Do("redo");
        Assert.Equal("The for loop", d.Vm.SceneTitle);

        // As text, comments and all.
        d.Do("asText");
        Assert.StartsWith("{ \"kind\": \"code\"", d.Vm.SceneText);
        d.Vm.SceneText = d.Vm.SceneText.Replace("The for loop", "Counting", StringComparison.Ordinal);
        Assert.Equal("Counting", d.Vm.SceneTitle);
        d.Vm.SceneText = "{ \"kind\": ";
        Assert.True(d.Vm.StatusIsBad);
        Assert.Equal("Counting", d.Vm.SceneTitle);
        d.Vm.PutSymbol(SymbolList.Find("alpha").First(), 0);
        Assert.StartsWith("α", d.Vm.SceneWords);
    });

    [Fact]
    public void The_preview_is_drawn_played_and_heard() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        await d.UntilAsync(() => d.Drawn.Count > 0, "a picture");
        Assert.Equal((480, 360), d.Drawn[^1]);
        Assert.NotNull(d.Player.Loaded);
        Assert.Equal(new[] { 1, 2, 3 }, d.Vm.Cards.Select(c => c.Number));
        Assert.Equal("1. Loops", d.Vm.Cards[0].Heading);
        await d.UntilAsync(() => d.Vm.Cards.All(c => c.Picture is not null), "the pictures of the scenes");
        Assert.True(d.Vm.Cards[0].IsChosen);

        d.Do("play");
        Assert.True(d.Vm.IsPlaying);
        Assert.Equal("play 0.00 1", d.Player.Asked[^1]);
        d.Vm.Tick(0.5);
        Assert.Equal(0.5, d.Vm.Shuttle.At, 2);
        d.Player.At = 0.9;                                                  // the sound is ahead: the picture catches up a little at a time
        d.Vm.Tick(0.1);
        Assert.InRange(d.Vm.Shuttle.At, 0.6, 0.7);
        d.Do("forward");
        Assert.Equal("play 0.64 2", d.Player.Asked[^1]);
        d.Do("back");
        Assert.Equal("stop", d.Player.Asked[^1]);                          // nothing is heard backwards
        d.Do("stop");
        d.Player.At = null;
        Assert.StartsWith("0:00.6 / 0:", d.Vm.TimeText);

        d.Do("next");
        Assert.Equal(2, d.Vm.Scene_);
        Assert.Equal(d.Vm.Laid!.Starts[1], d.Vm.Shuttle.At, 1);
        Assert.True(d.Vm.Cards[1].IsChosen && !d.Vm.Cards[0].IsChosen);
        d.Do("frame");
        d.Do("previous");
        Assert.Equal(1, d.Vm.Scene_);
        d.Do("last");
        d.Do("play");                                                       // at the end, playing starts over
        d.Vm.Tick(0.2);
        Assert.InRange(d.Vm.Shuttle.At, 0, 0.5);
        d.Do("stop");

        d.Drawn.Clear();
        d.Vm.Quality = 2;
        await d.SettleAsync();
        await d.UntilAsync(() => d.Drawn.Contains((640, 480)), "a sharper picture");
        d.Vm.Voice = false;
        await d.SettleAsync();
        Assert.Null(d.Player.Loaded);
    });

    [Fact]
    public void A_mistake_is_told_and_the_last_good_preview_stays() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        double before = d.Vm.Laid!.Duration;
        d.Vm.SelectScene(2);
        d.Do("asText");
        d.Vm.SceneText = d.Vm.SceneText.Replace("\"code\": \"for (int i = 0; i < 3; i++)\\n    Print(i);\",", "", StringComparison.Ordinal);
        await d.SettleAsync();
        Assert.NotNull(d.Vm.Problem);
        Assert.Equal(before, d.Vm.Laid!.Duration, 3);
        Assert.False(d.Vm.MakeVideo(d.At("out.mp4")));
        Assert.Contains("cannot be made yet", d.Messages.Errors.Last());
        d.Do("undo");
        await d.SettleAsync();
        Assert.Null(d.Vm.Problem);
    });

    [Fact]
    public void Things_are_moved_stretched_trimmed_and_marked_on_the_timeline() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        StudioItem Of(StudioTrack track, int k = 0) => vm.Tracks!.Items.Where(x => x.Track == track).ElementAt(k);
        var note = Of(StudioTrack.Overlays);
        vm.Select(note);
        Assert.Equal(2, vm.Scene_);
        Assert.Contains("with the word \"prints\"", vm.SelectedText);
        double word = note.Start;
        Assert.True(vm.MoveItem(note, word + 0.5), vm.Status);
        await d.SettleAsync();
        Assert.Equal(word + 0.5, vm.Selected!.Start, 1);                    // it stays selected
        double end = vm.Selected.End;
        Assert.True(vm.StretchItem(vm.Selected, end - 0.4));
        await d.SettleAsync();
        Assert.Equal(end - 0.4, vm.Selected!.End, 1);
        d.Do("later");
        await d.SettleAsync();
        Assert.InRange(vm.Selected!.Start - word - 0.5, 1 / 30.0 - 0.006, 1 / 30.0 + 0.006);
        d.Do("delete");
        await d.SettleAsync();
        Assert.DoesNotContain(vm.Tracks!.Items, x => x.Track == StudioTrack.Overlays);

        // The last scene is made longer; all of it can be undone.
        double length = vm.Laid!.Duration;
        Assert.True(vm.Trim(TrimTool.Ripple, Of(StudioTrack.Scenes, 2), 2));
        await d.SettleAsync();
        Assert.Equal(length + 2, vm.Laid!.Duration, 1);
        vm.JumpTo(vm.Laid.Starts[2] + 2);
        d.Do("marker");
        await d.SettleAsync();
        Assert.Contains(vm.Tracks!.Items, x => x.Track == StudioTrack.Markers);

        // A scene dropped on another's place.
        Assert.True(vm.MoveItem(Of(StudioTrack.Scenes, 2), 0.01));
        await d.SettleAsync();
        Assert.Equal(new[] { "End", "Loops", "for" }, vm.Cards.Select(c => c.Name));
        Assert.Equal(1, vm.Scene_);
    });

    [Fact]
    public void Scenes_are_added_copied_split_joined_moved_and_deleted() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        string[] Names() => vm.Cards.Select(c => c.Name).ToArray();
        vm.GalleryFilter = "class";
        Assert.NotEmpty(vm.Gallery);
        vm.GalleryFilter = "";
        Assert.True(vm.AddScene(vm.Gallery[0]));
        await d.SettleAsync();
        Assert.Equal((4, 2), (vm.Cards.Count, vm.Scene_));
        d.Do("delete");
        await d.SettleAsync();
        Assert.Equal(new[] { "Loops", "for", "End" }, Names());

        vm.JumpTo(vm.Tracks!.Items.First(x => x.Track == StudioTrack.Words && x.Text == "Then").Start + 0.1);
        Assert.Equal(2, vm.Scene_);
        d.Do("split");
        await d.SettleAsync();
        Assert.Equal((4, 3), (vm.Cards.Count, vm.Scene_));
        Assert.Equal("Then it prints the number.", vm.SceneWords);
        d.Do("up");                                                         // the second half before the first
        await d.SettleAsync();
        d.Do("down");
        await d.SettleAsync();
        vm.SelectScene(2);
        d.Do("join");
        await d.SettleAsync();
        Assert.Equal("First it counts. Then it prints the number.", vm.SceneWords);
        d.Do("copyScene");
        await d.SettleAsync();
        Assert.Equal(new[] { "Loops", "for", "for", "End" }, Names());

        // All between two marks goes, and the marks with it.
        vm.JumpTo(vm.Laid!.Starts[1] + 0.001);
        d.Do("in");
        vm.JumpTo(vm.Laid!.Starts[2] - 0.001);
        d.Do("out");
        d.Do("ripple");
        await d.SettleAsync();
        Assert.False(vm.Shuttle.HasMarks);
        Assert.True(vm.Laid!.Duration > 5);
        d.Do("undo");
        await d.SettleAsync();
        Assert.Equal(4, vm.Cards.Count);
    });

    [Fact]
    public void Words_taken_out_of_the_transcript_leave_the_video_and_filler_words_are_found() => Run(async d =>
    {
        await d.OpenAsync(Lesson.Replace("First it counts.", "First, um, it counts.", StringComparison.Ordinal));
        var vm = d.Vm;
        Assert.Equal(new[] { "1. Loops", "2. for", "3. End" }, vm.Transcript.Select(s => s.Heading));
        Assert.True(vm.Transcript[2].IsSilent);
        var words = vm.Transcript[1].Words;
        Assert.Equal("First, um, it counts. Then it prints the number.", string.Join(" ", words.Select(w => w.Text)));
        Assert.True(words[1].IsFiller);
        vm.JumpTo(words[3].Start + 0.05);
        Assert.True(words[3].IsSaid && !words[2].IsSaid);

        d.Do("tidy");
        await d.UntilAsync(() => vm.HasTidyRows, "what to tidy");
        Assert.Equal(StudioTab.Words, vm.Tab);
        Assert.Contains(vm.TidyRows, r => r.Text.Contains("um", StringComparison.Ordinal));
        foreach (var r in vm.TidyRows) r.Take = true;
        Assert.True(vm.TakeTidied());
        await d.SettleAsync();
        Assert.Equal("First, it counts. Then it prints the number.", d.Vm.Document!.Composition!.Scenes[1].Narration);

        words = vm.Transcript[1].Words;
        vm.SelectWords(words[^1], words[^2]);                               // from right to left too
        Assert.Equal(new WordRange(2, words.Count - 2, 2), vm.SelectedWords);
        Assert.Equal(2, words.Count(w => w.IsChosen));
        d.Do("delete");
        await d.SettleAsync();
        Assert.Equal("First, it counts. Then it prints.", d.Vm.Document!.Composition!.Scenes[1].Narration);
        vm.SelectWords(vm.Transcript[0].Words[2], vm.Transcript[1].Words[1]);
        Assert.Equal(new WordRange(1, 2, 3), vm.SelectedWords);             // to the end of the first scene
        vm.ClearWords();
        Assert.Null(vm.SelectedWords);
    });

    [Fact]
    public void A_word_that_is_put_right_in_the_text_keeps_its_time() => Run(async d =>
    {
        await d.OpenAsync("""
            { "schema": "clicktrail.video.v1", "title": "T", "scenes": [
              { "kind": "card", "title": "A", "narration": "The Bluebirt opens the reports of the week.", "wordTimes": [ { "word": "Bluebirt", "at": 0.9 }, { "word": "the", "occurrence": 3, "at": 2.2 } ] } ] }
            """);
        var vm = d.Vm;
        vm.SelectScene(1);
        vm.SceneWords = "Now Bluebird opens the reports of the week.";
        await d.SettleAsync();
        (string, int, double)[] Times() => vm.Document!.Composition!.Scenes[0].WordTimes!.Select(w => (w.Word, w.Occurrence, w.At)).ToArray();
        Assert.Equal(new[] { ("Bluebird", 1, 0.9), ("the", 2, 2.2) }, Times());
        d.Do("undo");
        await d.SettleAsync();
        Assert.Equal(new[] { ("Bluebirt", 1, 0.9), ("the", 3, 2.2) }, Times());
    });

    [Fact]
    public void Every_setting_can_be_filled_in_and_a_line_stays_where_it_is() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        vm.SelectScene(3);
        Assert.Equal("Scene 3", vm.Part!.Name);
        var seconds = vm.Settings.Single(s => s.Name == "seconds");
        Assert.True(seconds is { Given: true, Value: "6", IsLine: true } && vm.Settings[0].Given);
        seconds.Value = "7.5";
        Assert.Same(seconds, vm.Settings.Single(s => s.Name == "seconds"));
        Assert.Equal("7.5", seconds.Value);
        seconds.Value = "a while";
        Assert.True(vm.StatusIsBad && seconds.Value == "7.5");
        vm.SettingsFilter = "chapter";
        Assert.Contains(vm.Settings, s => s.Name == "chapter");
        Assert.True(vm.Settings.Count < 15);
        vm.SettingsFilter = "";
        vm.Part = vm.Parts.Single(p => p.Path == "canvas");
        var captions = vm.Settings.Single(s => s.Name == "captions");
        captions.On = !(captions.On ?? false);
        Assert.Empty(vm.Document!.Composition!.Validate());
        captions.Clear();
        Assert.False(captions.Given);

        // What is selected on the timeline has a form of its own; a file is named from the video's folder.
        await d.SettleAsync();
        vm.Select(vm.Tracks!.Items.First(x => x.Track == StudioTrack.Elements));
        Assert.Equal(vm.Selected!.Path, vm.Part!.Path);
        d.Files.OpenPath = d.At("pictures\\ball.png");
        vm.Settings.Single(s => s.Name == "image").Browse();
        Assert.Contains("\"image\": \"pictures/ball.png\"", vm.Document!.Text);
        vm.Settings.Single(s => s.Name == "image").Clear();
        Assert.DoesNotContain("ball.png", vm.Document!.Text);
    });

    [Fact]
    public void Your_own_voice_is_recorded_take_by_take_and_the_video_says_it() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        d.Do("record");
        Assert.True(vm.IsRecordingTake);
        Assert.Equal("A loop repeats its steps.", vm.WordsToRead);
        d.Microphone.Say(0.5, 5);
        d.Microphone.Say(2, 9000);
        vm.Tick(0.1);
        Assert.InRange(vm.TakeLevel, 0.5, 1);
        Assert.Equal("0:02.5", vm.TakeTime);
        d.Do("record");                                                     // R again keeps it
        Assert.False(vm.IsRecordingTake);
        await d.SettleAsync();
        Assert.Contains("\"recordings\": \"lesson voice\"", vm.Document!.Text);
        Assert.True(File.Exists(d.At("lesson voice\\scene-01.wav")), vm.Status);
        Assert.True(vm.Transcript[0].Recorded && !vm.Transcript[1].Recorded);
        Assert.InRange(vm.Voices[0].Seconds, 1.8, 2.7);

        d.Do("record");
        d.Microphone.Say(3, 9000);
        d.Do("record");
        await d.SettleAsync();
        Assert.Equal(new[] { false, true }, vm.Takes.Select(t => t.IsUsed));
        Assert.InRange(vm.Voices[0].Seconds, 2.8, 3.4);
        d.Do("nextTake");
        await d.SettleAsync();
        Assert.Equal(new[] { true, false }, vm.Takes.Select(t => t.IsUsed));
        Assert.InRange(vm.Voices[0].Seconds, 1.8, 2.7);

        d.Do("record");
        d.Microphone.Say(1, 9000);
        d.Do("cancelTake");
        Assert.Equal(2, vm.Takes.Count);
        d.Do("record");
        d.Microphone.Say(1, 3);
        d.Do("record");
        Assert.Contains("Nothing was heard", vm.Status);
        d.Microphone.Fails = "No microphone was found.";
        d.Do("record");
        Assert.Contains("No microphone", d.Messages.Errors.Last());
        // A silent scene has nothing to read.
        vm.SelectScene(3);
        Assert.False(vm.Actions["record"].CanExecute());
    });

    [Fact]
    public void Movement_is_shown_dragged_graphed_and_recorded_by_hand() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        vm.SelectScene(3);
        var row = vm.KeyRows.Single();
        Assert.Equal(new[] { 1.0, 3.0 }, row.Row.Keys.Select(k => k.Start));
        Assert.Equal(new[] { MotionValue.X, MotionValue.Y }, vm.Changing);
        Assert.Equal((0.2, 0.6), (Math.Round(vm.Graph!.Least, 3), Math.Round(vm.Graph.Most, 3)));
        Assert.True(vm.MoveKey(row.Row.Keys[0], 1.5));
        await d.SettleAsync();
        Assert.Equal(1.5, vm.KeyRow!.Row.Keys[0].Start, 2);
        Assert.True(vm.StretchKey(vm.KeyRow.Row.Keys[0], 0.8));
        await d.SettleAsync();
        Assert.Equal(2.3, vm.KeyRow!.Row.Keys[0].End, 2);

        // Dragged before it moves: that is where it starts from. After it: a new key.
        vm.JumpToAction(0.5);
        Assert.Equal((0.2, 0.5), (Math.Round(vm.Handles().Single().X, 3), Math.Round(vm.Handles().Single().Y, 3)));
        Assert.True(vm.DragTo(vm.KeyRow, 0.1, 0.4));
        await d.SettleAsync();
        Assert.Equal(0.1, vm.Document!.Composition!.Scenes[2].Elements![0].X);
        vm.JumpToAction(4.5);
        Assert.True(vm.DragTo(vm.KeyRow!, 0.9, 0.9));
        await d.SettleAsync();
        Assert.Equal(3, vm.KeyRow!.Row.Keys.Count);
        Assert.True(vm.RemoveKey(vm.KeyRow.Row.Keys[2]));
        await d.SettleAsync();
        Assert.Equal(2, vm.KeyRow!.Row.Keys.Count);

        // The way of the hand while the video plays.
        vm.JumpToAction(0);
        d.Do("moveRecord");
        Assert.True(vm.IsRecordingMove && !vm.IsPlaying);
        for (int k = 0; k <= 40; k++) { vm.Hand(0.1 + k * 0.02, 0.5 + 0.2 * Math.Sin(k * 0.15)); vm.Tick(0.05); }
        Assert.True(vm.IsPlaying);
        vm.EndMove();
        await d.SettleAsync();
        Assert.False(vm.IsRecordingMove || vm.IsPlaying);
        var m = vm.KeyRow!.Row.Motion.At(1.0);
        Assert.InRange(m[MotionValue.X], 0.44, 0.56);
        Assert.InRange(m[MotionValue.Y], 0.5, 0.75);
        Assert.Null(vm.Problem);
        d.Do("undo");
        await d.SettleAsync();
        Assert.Equal(2, vm.KeyRow!.Row.Keys.Count);
    });

    [Fact]
    public void The_check_lists_what_it_found_and_goes_there() => Run(async d =>
    {
        await d.OpenAsync(Lesson.Replace("Then it prints the number.", "Then it prints the numbr. Write to kim.lee@example.com about it.", StringComparison.Ordinal));
        var vm = d.Vm;
        d.Do("check");
        await d.UntilAsync(() => !vm.IsChecking && vm.HasFindings, "the check");
        Assert.Equal(StudioTab.Checks, vm.Tab);
        Assert.Contains("to look at", vm.CheckText);
        var mail = vm.Findings.SelectMany(g => g.Found).First(f => f.Text.Contains("kim.lee", StringComparison.Ordinal) || f.Text.Contains("e-mail", StringComparison.OrdinalIgnoreCase));
        Assert.True(mail.HasPlace, mail.Text);
        vm.GoTo(mail);
        Assert.Equal(2, vm.Scene_);
        Assert.False(vm.IsCheckOld);
        vm.SceneTitle = "changed";
        Assert.True(vm.IsCheckOld);
    });

    [Fact]
    public void A_video_is_made_from_the_file_as_it_was_while_work_goes_on() => Run(async d =>
    {
        await d.OpenAsync("""{ "schema": "clicktrail.video.v1", "title": "Short", "canvas": { "width": 320, "height": 240, "fps": 15 }, "scenes": [ { "kind": "card", "title": "Short", "seconds": 1 } ] }""");
        var vm = d.Vm;
        vm.SceneTitle = "As it was";
        Assert.True(vm.MakeVideo(d.At("short.mp4")), vm.Status);            // saved first
        Assert.False(vm.Document!.IsChanged);
        vm.SceneTitle = "Changed since";
        await d.UntilAsync(() => vm.Renders.Single().IsDone || vm.Renders.Single().CanAgain, "the video");
        Assert.True(vm.Renders.Single().IsDone, vm.Renders.Single().State);
        Assert.True(new FileInfo(d.At("short.mp4")).Length > 1000);
        Assert.StartsWith("Done", vm.Renders.Single().State);
        vm.PlayRender(vm.Renders.Single());
        vm.ShowRender(vm.Renders.Single());
        Assert.Equal((d.At("short.mp4"), d.At("short.mp4")), (d.Shell.Opened.Single(), d.Shell.Revealed.Single()));
        vm.ClearRenders();
        await d.UntilAsync(() => !vm.HasRenders, "an empty list");
        // What was saved before each time is kept, and can be brought back.
        Assert.Single(vm.Kept);
        Assert.True(vm.BringBack(vm.Kept[0]));
        Assert.Equal("As it was", vm.SceneTitle);
    });

    [Fact]
    public void A_draft_that_could_not_be_kept_is_tried_again() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var drafts = d.Services.Drafts;
        string folder = Path.GetDirectoryName(drafts.FileOf(d.Vm.Document!))!;
        // Something is in the way of the folder.
        Assert.False(Directory.Exists(folder));
        File.WriteAllText(folder, "");
        void Later() { d.Now = d.Now.AddSeconds(2); d.Vm.Watch(); }
        d.Vm.SceneTitle = "Not saved";
        Later();
        Assert.Empty(drafts.All());
        File.Delete(folder);
        Later();
        Later();
        Assert.Contains("Not saved", Assert.Single(drafts.All()).Text);
        // Kept once, it is left alone until something changes.
        string file = drafts.FileOf(d.Vm.Document!);
        var written = File.GetLastWriteTimeUtc(file);
        Later();
        Later();
        Assert.Equal((1, written), (drafts.All().Count, File.GetLastWriteTimeUtc(file)));
    });

    [Fact]
    public void A_change_by_another_program_is_read_or_asked_about() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        var file = vm.Document!.Path!;
        void Outside(string title) { File.WriteAllText(file, Lesson.Replace("\"title\": \"End\"", $"\"title\": \"{title}\"", StringComparison.Ordinal)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5 + title.Length)); }
        Outside("Outside");
        vm.Watch();
        Assert.Contains("Outside", vm.Document.Text);
        Assert.False(vm.ChangedOutside);
        vm.SceneTitle = "Mine";
        Outside("Theirs");
        vm.Watch();
        Assert.True(vm.ChangedOutside);
        vm.Settle(false);
        Assert.Contains("Theirs", vm.Document.Text);
        Assert.NotEqual("Mine", vm.SceneTitle);
        d.Do("undo");
        Assert.Equal("Mine", vm.SceneTitle);
        Outside("Theirs again");
        vm.Watch();
        vm.Settle(true);
        Assert.Equal("Mine", vm.SceneTitle);
        d.Do("save");
        Assert.Contains("Mine", File.ReadAllText(file));
        Assert.False(vm.ChangedOutside || vm.Document.IsChanged);
    });
}
