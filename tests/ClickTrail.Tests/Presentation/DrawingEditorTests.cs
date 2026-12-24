using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Drawing by hand in the video editor: the board opens over a scene, and what is drawn on it goes into the video.</summary>
public sealed class DrawingEditorTests
{
    private const string Lesson = StudioViewModelTests.Lesson;

    private static void Run(Func<StudioDesk, Task> test) => StudioDesk.Run(test);

    private static void Draw(DrawingBoard board, params (double X, double Y)[] way)
    {
        board.Down(new PenPoint(way[0].X, way[0].Y));
        foreach (var (x, y) in way.Skip(1)) board.To(new PenPoint(x, y));
        board.Up();
    }

    private static JsonObject Element(StudioDesk d, int scene, int element) => (JsonObject)SceneEdits.Read(d.Vm.Document!.Text)["scenes"]![scene]!["elements"]![element]!;

    /// <summary>A film in a file of its own: a dot that jumps, three drawings.</summary>
    private static string Dot(StudioDesk d, string name = "dot.drawing.json")
    {
        DrawnFiles.Save(d.At(name), new DrawnFilm
        {
            Hold = 3,
            Frames = new() { new() { Strokes = new() { new() { Line = "200 600", Width = 60 } } }, new() { Hold = 9, Strokes = new() { new() { Line = "800 200", Width = 60 } } }, new() { Same = 1 } },
        });
        return name;
    }

    private static string With(string elements) => Lesson.Replace("\"seconds\": 6,", "\"seconds\": 6, ", StringComparison.Ordinal).Replace("\"elements\": [ { \"id\": \"ball\"", "\"elements\": [ " + elements + ", { \"id\": \"ball\"", StringComparison.Ordinal);

    private static async Task OpenDrawingAsync(StudioDesk d, string elements)
    {
        await d.OpenAsync(With(elements));
        var item = d.Vm.Tracks!.Items.First(x => x.Track == StudioTrack.Elements && x.Path == "scenes[2].elements[0]");
        d.Vm.Select(item);
        Assert.True(d.Vm.HasDrawing);
        d.Do("draw");
    }

    [Fact]
    public void What_is_drawn_comes_into_the_scene_at_the_moment_and_can_be_undone() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        vm.SelectScene(3);
        vm.JumpTo(vm.Laid!.Starts[2] + 1.5);
        d.Do("draw");
        var board = vm.Drawing!.Board;
        Assert.True(vm.IsDrawing);
        Assert.Equal((1600, 1200, 1, 2), (board.Width, board.Height, board.Pages.Count, board.Hold));
        Assert.Contains("scene 3", vm.Drawing.Title, StringComparison.Ordinal);
        Assert.False(vm.Actions["draw"].CanExecute());

        // Three drawings, the last one a pause.
        Draw(board, (100, 100), (400, 130), (700, 100));
        vm.Drawing.Actions["copy"].Execute();
        Draw(board, (100, 300), (700, 300));
        vm.Drawing.Actions["add"].Execute();
        Draw(board, (100, 500), (700, 500));
        for (int i = 0; i < 4; i++) vm.Drawing.Actions["longer"].Execute();
        Assert.Equal(new[] { "×2", "×2", "×6" }, vm.Drawing.Rows.Select(r => r.Hold));
        Assert.Equal((2, "6"), (vm.Drawing.At, vm.Drawing.HoldText));
        vm.Drawing.Actions["done"].Execute();

        Assert.False(vm.IsDrawing);
        var made = Element(d, 2, 1);
        Assert.Equal("""{"type":"drawing","drawing":"lesson drawings/drawing-1.drawing.json","at":1.5}""", made.ToJsonString());
        var film = DrawnFiles.Open(d.At("lesson drawings/drawing-1.drawing.json"), out var wrong)!;
        Assert.Null(wrong);
        Assert.Equal(new[] { 1, 2, 1 }, film.Frames!.Select(f => f.Strokes!.Count));
        Assert.Equal(6, film.Frames![2].Hold);
        Assert.Contains("3 drawings are in the scene", vm.Status, StringComparison.Ordinal);

        // It is in the video, selected, and opens again with what was drawn.
        await d.SettleAsync();
        Assert.Null(vm.Problem);
        await d.UntilAsync(() => vm.HasDrawing, "the drawing on the timeline");
        Assert.Equal("scenes[2].elements[1]", vm.Selected!.Path);
        d.Do("draw");
        Assert.Equal(3, vm.Drawing!.Board.Pages.Count);
        Assert.False(vm.Drawing.IsChanged);
        vm.Drawing.Actions["cancel"].Execute();
        Assert.Equal(0, d.Messages.Prompts);

        // Undo takes it out of the video; the file stays, for redo.
        d.Do("undo");
        Assert.Single((JsonArray)SceneEdits.Read(vm.Document!.Text)["scenes"]![2]!["elements"]!);
        d.Do("redo");
        Assert.Equal("lesson drawings/drawing-1.drawing.json", (string?)Element(d, 2, 1)["drawing"]);
        Assert.Empty(d.Messages.Errors);
    });

    [Fact]
    public void A_drawing_that_is_changed_goes_into_a_new_file_and_keeps_its_place_and_ways() => Run(async d =>
    {
        Dot(d);
        await OpenDrawingAsync(d, """{ "type": "drawing", "drawing": "dot.drawing.json", "x": 0.3, "width": 0.4, "color": "#E53935", "play": { "play": "loop", "speed": 2 } }""");
        var vm = d.Vm;
        var drawing = vm.Drawing!;
        Assert.Equal(new[] { "×3", "×9", "×3" }, drawing.Rows.Select(r => r.Hold));
        Assert.True(drawing.Rows[0].IsShared && drawing.Rows[2].IsShared && !drawing.Rows[1].IsShared && drawing.Rows[1].IsOwn);
        // Lines without a colour of their own have the element's.
        Assert.Equal(Color.FromRgb(0xE5, 0x39, 0x35), drawing.Ink);
        Assert.Equal("loop", drawing.Plays!.Value);
        Assert.True(drawing.Board.GoesRound);
        // A change of a drawing that is shown twice shows twice, and is told.
        Draw(drawing.Board, (300, 300), (500, 300));
        Assert.Equal(new[] { 2, 1, 2 }, drawing.Board.Pages.Select(p => p.Picture.Strokes!.Count));
        Assert.Contains("2 times", drawing.Notice, StringComparison.Ordinal);
        drawing.Plays = drawing.Ways.First(w => w.Value == "back-and-forth");
        drawing.Actions["done"].Execute();
        var made = Element(d, 2, 0);
        Assert.Equal("""{"type":"drawing","drawing":"lesson drawings/drawing-1.drawing.json","x":0.3,"width":0.4,"color":"#E53935","play":{"play":"back-and-forth","speed":2}}""", made.ToJsonString());
        // The first file is as it was.
        Assert.Single(DrawnFiles.Open(d.At("dot.drawing.json"), out _)!.Frames![0].Strokes!);
        Assert.Equal(1, DrawnFiles.Open(d.At("lesson drawings/drawing-1.drawing.json"), out _)!.Frames![2].Same);

        // Only how it plays: no new file for that. Playing once is what is usual, so nothing is written.
        await d.SettleAsync();
        await d.UntilAsync(() => vm.HasDrawing, "the drawing on the timeline");
        d.Do("draw");
        vm.Drawing!.Plays = vm.Drawing.Ways[0];
        Assert.True(vm.Drawing.IsChanged);
        vm.Drawing.Actions["done"].Execute();
        Assert.Equal("""{"speed":2}""", Element(d, 2, 0)["play"]!.ToJsonString());
        Assert.Single(Directory.GetFiles(d.At("lesson drawings")));
        Assert.Empty(d.Messages.Errors);
    });

    [Fact]
    public void Drawings_that_are_written_in_the_video_stay_in_it() => Run(async d =>
    {
        await OpenDrawingAsync(d, """{ "type": "drawing", "drawing": { "frames": [ { "strokes": [ { "line": "100 100, 900 700" } ] } ] } }""");
        Draw(d.Vm.Drawing!.Board, (100, 700), (900, 100));
        d.Vm.Drawing.Actions["done"].Execute();
        Assert.Equal(2, Element(d, 2, 0)["drawing"]!["frames"]![0]!["strokes"]!.AsArray().Count);
        Assert.False(Directory.Exists(d.At("lesson drawings")));
        await d.SettleAsync();
        Assert.Null(d.Vm.Problem);
    });

    [Fact]
    public void Leaving_asks_only_when_something_was_drawn_and_closing_the_video_offers_to_keep_it() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        var vm = d.Vm;
        d.Do("draw");
        vm.Drawing!.Actions["done"].Execute();
        Assert.False(vm.IsDrawing || vm.Document!.IsChanged);
        Assert.Contains("Nothing was drawn", vm.Status, StringComparison.Ordinal);

        d.Do("draw");
        Draw(vm.Drawing!.Board, (10, 10), (500, 500));
        d.Messages.YesNoAnswer = false;
        vm.Drawing.Actions["cancel"].Execute();
        Assert.True(vm.IsDrawing);
        Assert.Equal(1, d.Messages.Prompts);
        // The window is closed: stay, or keep the drawing.
        d.Messages.Answers.Enqueue(PromptResult.Cancel);
        Assert.False(vm.Leave());
        Assert.True(vm.IsDrawing);
        d.Messages.Answers.Enqueue(PromptResult.Yes);
        d.Messages.Answers.Enqueue(PromptResult.Yes);
        Assert.True(vm.Leave());
        Assert.False(vm.IsDrawing);
        Assert.Contains("drawing-1.drawing.json", File.ReadAllText(d.At("lesson.video.json")), StringComparison.Ordinal);
        d.Messages.YesNoAnswer = true;
        d.Do("draw");
        Draw(vm.Drawing!.Board, (10, 10), (500, 500));
        vm.Drawing.Actions["cancel"].Execute();
        Assert.False(vm.IsDrawing);
        Assert.Single(Directory.GetFiles(d.At("lesson drawings")));
    });

    [Fact]
    public void What_was_being_drawn_when_ClickTrail_ended_is_offered_again_where_it_belongs() => Run(async d =>
    {
        Dot(d);
        await d.OpenAsync(With("""{ "type": "drawing", "drawing": "dot.drawing.json" }"""));
        var vm = d.Vm;
        string fresh = d.At("lesson drawings/unfinished.drawing.json"), changed = d.At("lesson drawings/unfinished dot.drawing.json");
        d.Do("draw");
        vm.Watch();
        Draw(vm.Drawing!.Board, (10, 10), (500, 500));
        d.Now = d.Now.AddSeconds(3);
        vm.Watch();
        await Task.Delay(50);
        Assert.False(File.Exists(fresh));                              // not at once: a hand is still drawing
        d.Now = d.Now.AddSeconds(3);
        vm.Watch();
        await d.UntilAsync(() => File.Exists(fresh), "the copy of what is drawn");
        // Nothing new, nothing to save.
        var saved = File.GetLastWriteTimeUtc(fresh);
        d.Now = d.Now.AddSeconds(9);
        vm.Watch();
        await Task.Delay(50);
        Assert.Equal(saved, File.GetLastWriteTimeUtc(fresh));

        // ClickTrail ends without a word; another one opens the video.
        string kept = File.ReadAllText(fresh);
        using (var next = d.Make())
        {
            Assert.True(next.OpenFile(d.At("lesson.video.json")));
            await next.Settled;
            // A drawing that is there already is another one.
            next.Select(next.Tracks!.Items.First(x => x.Track == StudioTrack.Elements));
            next.Actions["draw"].Execute();
            Assert.Equal((3, 0), (next.Drawing!.Board.Pages.Count, d.Messages.Prompts));
            next.Drawing.Actions["cancel"].Execute();
            Assert.True(File.Exists(fresh));

            next.Select(null);
            next.Actions["draw"].Execute();
            Assert.Contains("1 drawing,", Assert.Single(d.Messages.Questions), StringComparison.Ordinal);
            Assert.Single(next.Drawing!.Board.Page.Picture.Strokes!);
            Assert.True(next.Drawing.IsChanged);
            next.Drawing.Actions["done"].Execute();
            Assert.False(File.Exists(fresh));
            Assert.True(File.Exists(d.At("lesson drawings/drawing-1.drawing.json")));
        }

        // No throws it away; a file that cannot be read is no reason to ask.
        File.WriteAllText(fresh, kept);
        d.Messages.YesNoAnswer = false;
        using (var next = d.Make())
        {
            Assert.True(next.OpenFile(d.At("lesson.video.json")));
            await next.Settled;
            next.Actions["draw"].Execute();
            Assert.Empty(next.Drawing!.Board.Page.Picture.Strokes!);
            Assert.False(next.Drawing.IsChanged || File.Exists(fresh));
            next.Drawing.Actions["cancel"].Execute();
            File.WriteAllText(changed, "not a drawing");
            int asked = d.Messages.Prompts;
            next.Select(next.Tracks!.Items.First(x => x.Track == StudioTrack.Elements));
            next.Actions["draw"].Execute();
            Assert.Equal((asked, 3), (d.Messages.Prompts, next.Drawing!.Board.Pages.Count));
        }
        Assert.Empty(d.Messages.Errors);
    });

    [Fact]
    public void A_video_needs_a_place_first_and_a_drawing_that_cannot_be_read_is_told() => Run(async d =>
    {
        d.Vm.Actions["new"].Execute();
        await d.SettleAsync();
        Assert.True(d.Vm.IsOpen, d.Vm.Status);
        d.Files.SaveFilePath = null;
        d.Do("draw");
        Assert.False(d.Vm.IsDrawing);
        d.Files.SaveFilePath = d.At("mine.video.json");
        d.Do("draw");
        Assert.True(d.Vm.IsDrawing && File.Exists(d.At("mine.video.json")));
        Draw(d.Vm.Drawing!.Board, (10, 10), (500, 500));
        d.Vm.Drawing.Actions["done"].Execute();
        Assert.True(File.Exists(d.At("mine drawings/drawing-1.drawing.json")));
        d.Do("save");

        Dot(d);
        await d.OpenAsync(With("""{ "type": "drawing", "drawing": "dot.drawing.json" }"""), "other.video.json");
        d.Vm.Select(d.Vm.Tracks!.Items.First(x => x.Track == StudioTrack.Elements));
        File.WriteAllText(d.At("dot.drawing.json"), "{ \"frames\": [ { \"strokes\": [ { \"line\": \"here and there\" } ] } ] }");
        d.Do("draw");
        Assert.False(d.Vm.IsDrawing);
        Assert.Contains("could not be opened", Assert.Single(d.Messages.Errors), StringComparison.Ordinal);
    });

    [Fact]
    public void The_scene_without_the_drawing_lies_behind_the_paper_where_it_will_be() => Run(async d =>
    {
        Dot(d);
        // The paper is a third of the frame wide, in the middle of its left half.
        await OpenDrawingAsync(d, """{ "type": "drawing", "drawing": "dot.drawing.json", "x": 0.25, "y": 0.5, "width": 0.3333333, "until": 5 }""");
        var drawing = d.Vm.Drawing!;
        await d.UntilAsync(() => drawing.Behind is not null, "the scene behind the paper");
        var at = drawing.BehindPlace;
        Assert.Equal((4800.0, 3600.0), (Math.Round(at.Width), Math.Round(at.Height)));
        Assert.Equal((-400.0, -1350.0), (Math.Round(at.X), Math.Round(at.Y)));
        // The ball of the scene is in it, the dot is not: neither where the paper lies nor anywhere else.
        var seen = (System.Windows.Media.Imaging.BitmapSource)drawing.Behind!;
        var px = new byte[seen.PixelWidth * seen.PixelHeight * 4];
        seen.CopyPixels(px, seen.PixelWidth * 4, 0);
        int Brightest(double x, double y, double wide, double high) => Enumerable.Range(0, 41).SelectMany(i => Enumerable.Range(0, 41), (i, k) => px[((int)((y + (k / 40.0 - 0.5) * high) * seen.PixelHeight) * seen.PixelWidth + (int)((x + (i / 40.0 - 0.5) * wide) * seen.PixelWidth)) * 4 + 1]).Max();
        Assert.True(Brightest(0.2, 0.5, 0.12, 0.12) > 120, "the ball is not there");
        Assert.True(Brightest(0.25 + 0.3333 * (200.0 / 1600 - 0.5), 0.5 + 0.25 * (600.0 / 900 - 0.5), 0.01, 0.01) < 80, "the dot is there");
        drawing.Actions["cancel"].Execute();

        // A new drawing covers the whole frame.
        d.Vm.Select(null);
        d.Do("draw");
        await d.UntilAsync(() => d.Vm.Drawing!.Behind is not null, "the scene behind the new paper");
        Assert.Equal(new Rect(0, 0, 1600, 1200), d.Vm.Drawing!.BehindPlace);
    });

    [Fact]
    public void Every_key_of_the_board_does_what_its_tip_says() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        d.Do("draw");
        var vm = d.Vm.Drawing!;
        var board = vm.Board;
        bool Key(Key key, ModifierKeys held = ModifierKeys.None, bool typing = false) => vm.Press(key, held, typing);
        Assert.True(Key(System.Windows.Input.Key.E) && vm.Tool == DrawTool.Eraser && vm.WidthText.StartsWith("Eraser", StringComparison.Ordinal));
        double wide = board.EraserWidth;
        Assert.True(Key(System.Windows.Input.Key.OemCloseBrackets) && board.EraserWidth > wide && board.PenWidth == 8);
        Assert.True(Key(System.Windows.Input.Key.F) && vm.Tool == DrawTool.Fill);
        Assert.True(Key(System.Windows.Input.Key.I) && vm.Tool == DrawTool.Picker);
        Assert.True(Key(System.Windows.Input.Key.M) && vm.Tool == DrawTool.Move);
        // A colour is chosen to be used: the pen comes back into the hand.
        vm.Take(vm.Inks.First(i => i.Name == "Red"));
        Assert.Equal((DrawTool.Pen, "#E53935", "Red"), (vm.Tool, board.Colour, vm.ColourName));
        vm.ColourText = "1e88e5";
        Assert.Equal(("#1E88E5", "Blue"), (board.Colour, vm.ColourName));
        vm.ColourText = "no colour";
        Assert.Equal("#1E88E5", board.Colour);
        Assert.False(Key(System.Windows.Input.Key.E, typing: true) || vm.Tool == DrawTool.Eraser);
        Assert.False(Key(System.Windows.Input.Key.Z, ModifierKeys.Control, typing: true));

        Draw(board, (100, 100), (900, 100));
        Assert.True(Key(System.Windows.Input.Key.N) && board.Pages.Count == 2 && board.At == 1);
        Draw(board, (100, 500), (900, 500));
        Assert.True(Key(System.Windows.Input.Key.D) && board.Pages.Count == 3 && board.At == 2);
        Assert.True(Key(System.Windows.Input.Key.Left) && Key(System.Windows.Input.Key.OemComma) && board.At == 0);
        Assert.True(Key(System.Windows.Input.Key.A) && board.Pages.Count == 4 && board.At == 3 && vm.IsShared);
        Assert.True(Key(System.Windows.Input.Key.Left, ModifierKeys.Alt) && board.At == 2);
        Assert.True(Key(System.Windows.Input.Key.OemPlus) && board.HoldOf(2) == 3 && Key(System.Windows.Input.Key.OemMinus) && board.HoldOf(2) == 2);
        Assert.True(Key(System.Windows.Input.Key.Home) && board.At == 0 && Key(System.Windows.Input.Key.End) && board.At == 3);
        Assert.True(Key(System.Windows.Input.Key.Delete) && board.Pages.Count == 3);
        Assert.True(Key(System.Windows.Input.Key.Z, ModifierKeys.Control) && board.Pages.Count == 4 && Key(System.Windows.Input.Key.Y, ModifierKeys.Control) && board.Pages.Count == 3);
        Assert.True(Key(System.Windows.Input.Key.Delete, ModifierKeys.Shift) && board.Pages.Count == 3 && board.Page.Picture.Strokes!.Count == 0);
        Assert.True(Key(System.Windows.Input.Key.O) && !vm.ShowsFaint && Key(System.Windows.Input.Key.O) && vm.ShowsFaint);

        // Playing: 3 drawings, 2 pictures each at 30 a second, again and again; any change stops it.
        Assert.True(Key(System.Windows.Input.Key.Space) && vm.IsPlaying);
        vm.Tick(100);
        Assert.Equal(new[] { 0, 0, 1, 1, 2, 2, 0, 0, 1 }, Enumerable.Range(0, 9).Select(i => { vm.Tick(100 + (i + 0.5) / 30); return vm.At; }));
        Assert.Equal(2, board.At);
        Assert.True(Key(System.Windows.Input.Key.Escape) && !vm.IsPlaying && d.Vm.IsDrawing && vm.At == 2);
        // Esc first lets go of the line that is drawn.
        board.Down(new PenPoint(5, 5));
        board.To(new PenPoint(50, 50));
        Assert.True(Key(System.Windows.Input.Key.Escape) && !board.IsBusy && board.Page.Picture.Strokes!.Count == 0 && d.Vm.IsDrawing);
        Assert.True(Key(System.Windows.Input.Key.Enter, ModifierKeys.Control) && !d.Vm.IsDrawing);
        Assert.True(File.Exists(d.At("lesson drawings/drawing-1.drawing.json")));

        // The hand is as it was when the board is opened again.
        d.Do("draw");
        Assert.Equal(("#1E88E5", DrawTool.Pen), (d.Vm.Drawing!.Board.Colour, d.Vm.Drawing.Tool));
        Assert.True(d.Vm.Drawing.Board.EraserWidth > wide);
    });

    [Fact]
    public void The_mouse_and_the_pen_draw_on_the_paper_and_the_keys_belong_to_the_board() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        using var w = StudioViewTests.Show(d);
        d.Do("draw");
        w.Lay();
        var layer = w.Named<DrawingView>("DrawLayer");
        var paper = layer.Sheet;
        var board = d.Vm.Drawing!.Board;
        Assert.Equal(Visibility.Visible, layer.Visibility);
        // The paper has the frame's shape and stands in the middle.
        var sheet = paper.Sheet;
        Assert.Equal(4.0 / 3, sheet.Width / sheet.Height, 3);
        Assert.InRange(sheet.Height, 500, paper.ActualHeight);
        Assert.Equal(1600 / sheet.Width, board.Unit, 6);

        board.Steadies = 0;
        Point On(double x, double y) => paper.Screen(x, y);
        void Stroke(double press, DrawTool? with, params (double X, double Y)[] way)
        {
            paper.PenDown(On(way[0].X, way[0].Y), press, with);
            foreach (var (x, y) in way.Skip(1)) paper.PenTo(On(x, y), press);
            paper.PenUp();
        }
        Stroke(1, null, (200, 200), (800, 200), (1400, 200));
        var line = Assert.Single(board.Page.Picture.Strokes!);
        Assert.StartsWith("200 200, ", line.Line, StringComparison.Ordinal);
        Assert.EndsWith("1400 200", line.Line, StringComparison.Ordinal);
        // Pressed hard, the pen draws nearly twice as wide; lightly, thin. Half is as the mouse.
        Assert.Equal((0.25, 1, 1.75), (DrawingPaper.Press(0), DrawingPaper.Press(0.5), DrawingPaper.Press(1)));
        Stroke(DrawingPaper.Press(1), null, (200, 400), (1400, 400));
        Assert.All(board.Page.Picture.Strokes![1].Ways()[0].Points, p => Assert.Equal(1.75, p.Press, 2));
        // The right button, or the other end of the pen, rubs out.
        Stroke(1, DrawTool.Eraser, (800, 100), (800, 300));
        Assert.Equal(DrawTool.Pen, board.Tool);
        Assert.Equal(3, board.Page.Picture.Strokes!.Count);
        Assert.InRange(board.Page.Picture.Strokes[0].Ways()[0].Points[^1].X, 770, 777);
        Assert.InRange(board.Page.Picture.Strokes[1].Ways()[0].Points[0].X, 823, 830);

        // Closer: what is under the pointer stays there, and the hand draws finer.
        double unit = board.Unit;
        layer.Press(Key.OemPlus, ModifierKeys.Control, paper);
        Assert.True(board.Unit < unit * 0.85, $"{board.Unit} after {unit}");
        layer.Press(Key.D0, ModifierKeys.None, paper);
        Assert.Equal(unit, board.Unit, 6);

        // Keys go to the board, not to the editor under it: S would split the scene, N is a new drawing.
        Assert.False(w.View.Press(Key.S, ModifierKeys.None, paper));
        Assert.True(w.View.Press(Key.N, ModifierKeys.None, paper));
        Assert.Equal(2, board.Pages.Count);
        Assert.Equal(3, SceneEdits.Read(d.Vm.Document!.Text)["scenes"]!.AsArray().Count);
        // A button that has the focus keeps Space, a list its arrows.
        var play = (ToggleButton)layer.FindName("Plays");
        Assert.False(w.View.Press(Key.Space, ModifierKeys.None, play));
        Assert.False(w.View.Press(Key.Left, ModifierKeys.None, layer.FindName("Wide")));
        w.Lay();
        var strip = (ListBox)layer.FindName("Strip");
        Assert.Equal((2, 1), (strip.Items.Count, strip.SelectedIndex));
        strip.SelectedIndex = 0;
        Assert.Equal(0, board.At);
        Assert.True(w.View.Press(Key.Right, ModifierKeys.None, strip));
        w.Lay();
        Assert.Equal((1, 1), (board.At, strip.SelectedIndex));

        // A colour of one's own is taken with Enter; Esc puts the old one back.
        var own = (TextBox)layer.FindName("Own");
        own.Text = "#00ff00";
        Assert.True(w.View.Press(Key.Enter, ModifierKeys.None, own));
        Assert.Equal("#00FF00", board.Colour);
        own.Text = "#12";
        Assert.True(w.View.Press(Key.Escape, ModifierKeys.None, own));
        Assert.Equal(("#00FF00", "#00FF00"), (board.Colour, own.Text));
        Assert.True(d.Vm.IsDrawing);

        // Playing on the paper stops with a touch, and the touch draws nothing.
        d.Vm.Drawing.IsPlaying = true;
        paper.PenDown(On(100, 100));
        paper.PenUp();
        Assert.False(d.Vm.Drawing.IsPlaying);
        Assert.Empty(board.Page.Picture.Strokes!);

        d.Vm.Drawing.Actions["done"].Execute();
        w.Lay();
        Assert.Equal(Visibility.Collapsed, layer.Visibility);
        Assert.Null(paper.Vm);
        // A double click on it in the timeline opens it again.
        await d.SettleAsync();
        await d.UntilAsync(() => d.Vm.HasDrawing, "the drawing on the timeline");
    });

    [Fact]
    public void Drawing_in_a_long_film_of_full_drawings_follows_the_hand() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        using var w = StudioViewTests.Show(d);
        d.Do("draw");
        w.Lay();
        var paper = w.Named<DrawingView>("DrawLayer").Sheet;
        var vm = d.Vm.Drawing!;
        // Sixty drawings of eighty lines each.
        for (int k = 0; k < 80; k++) Draw(vm.Board, Enumerable.Range(0, 30).Select(i => (100.0 + i * 45, 40.0 + k * 13 + 30 * Math.Sin(i * 0.4 + k))).ToArray());
        for (int k = 0; k < 59; k++) vm.Actions["copy"].Execute();
        (vm.Earlier, vm.Later) = (3, 3);
        w.Lay();
        vm.Board.Go(30);
        w.Lay();
        paper.PenDown(paper.Screen(100, 600));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 1; i <= 200; i++) { paper.PenTo(paper.Screen(100 + i * 6, 600 + 80 * Math.Sin(i * 0.1))); }
        double each = clock.Elapsed.TotalMilliseconds / 200;
        clock.Restart();
        paper.PenUp();
        double up = clock.Elapsed.TotalMilliseconds;
        Assert.True(each < 8, $"{each:0.00} ms for each place of the pen");
        Assert.True(up < 120, $"{up:0.0} ms when the pen is lifted");
        Assert.Equal(81, vm.Board.Page.Picture.Strokes!.Count);
    });

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void The_board_draws_itself_in_every_theme(ThemeVariant variant) => Run(async d =>
    {
        await d.OpenAsync(StudioViewTests.Rich);
        using var w = StudioViewTests.Show(d, variant, 1280, 800);
        var vm = d.Vm;
        vm.SelectScene(3);
        vm.JumpTo(vm.Laid!.Starts[2] + 2.5);
        d.Do("draw");
        var drawing = vm.Drawing!;
        await d.UntilAsync(() => drawing.Behind is not null, "the scene behind the paper");
        var board = drawing.Board;
        // A small figure that waves.
        for (int i = 0; i < 6; i++)
        {
            if (i > 0) drawing.Actions["add"].Execute();
            board.Colour = null;
            board.PenWidth = 10;
            Draw(board, Enumerable.Range(0, 41).Select(k => (800 + 60 * Math.Cos(k * Math.PI / 20), 330 + 60 * Math.Sin(k * Math.PI / 20))).ToArray());
            Draw(board, (800, 390), (800, 560));
            Draw(board, (800, 560), (740, 700));
            Draw(board, (800, 560), (860, 700));
            Draw(board, (800, 430), (700, 500));
            double a = -1.1 + 0.35 * i;
            Draw(board, (800, 430), (800 + 90 * Math.Cos(a), 430 + 90 * Math.Sin(a)), (800 + 90 * Math.Cos(a) + 80 * Math.Cos(a - 0.5), 430 + 90 * Math.Sin(a) + 80 * Math.Sin(a - 0.5)));
            board.Colour = "#FB8C00";
            board.Tool = DrawTool.Fill;
            board.Down(new PenPoint(800, 330));
            board.Tool = DrawTool.Pen;
        }
        board.Go(2);
        board.Stay(8);
        board.Again();
        board.Go(2);
        (drawing.Earlier, drawing.Later) = (2, 2);
        w.Snapshot("board", variant);
        drawing.Tool = DrawTool.Fill;
        board.Down(new PenPoint(200, 200));
        Assert.True(drawing.Notice.Length > 0);
        drawing.BehindHow = drawing.Behinds[2];
        w.Snapshot("board-fill", variant);
        // Everything that can be pressed has a name and a tip.
        foreach (var c in Below(w.Named<DrawingView>("DrawLayer")).OfType<Control>().Where(c => c is ButtonBase or TextBox or ComboBox or Slider or ListBox && c.IsVisible && c.TemplatedParent is null))
        {
            string name = System.Windows.Automation.AutomationProperties.GetName(c) is { Length: > 0 } given ? given : c is ContentControl { Content: string said } ? said : "";
            Assert.True(name.Length > 0 || c is ButtonBase && Below(c).OfType<TextBlock>().Any(t => t.Text.Length > 0), $"a {c.GetType().Name} ({c.Name}, {c.DataContext}) has no name");
            if (c is not ListBox) Assert.True(c.ToolTip is string { Length: > 0 }, $"\"{name}\" does not say what it does");
        }
    });

    [Fact]
    public void In_the_smallest_window_everything_is_still_there() => Run(async d =>
    {
        await d.OpenAsync(Lesson);
        using var w = StudioViewTests.Show(d, ThemeVariant.ModernLight, 980, 600);
        d.Do("draw");
        for (int i = 0; i < 24; i++) d.Vm.Drawing!.Actions["add"].Execute();
        w.Snapshot("board-small", ThemeVariant.ModernLight);
        var layer = w.Named<DrawingView>("DrawLayer");
        Assert.True(layer.Sheet.Sheet.Height > 250, layer.Sheet.Sheet.ToString());
        foreach (var c in Below(layer).OfType<Control>().Where(c => c is ButtonBase or ComboBox && c.IsVisible && c.TemplatedParent is null))
        {
            var at = c.TransformToAncestor(layer).TransformBounds(new Rect(c.RenderSize));
            Assert.True(at.Left >= 0 && at.Right <= 980.5, $"{System.Windows.Automation.AutomationProperties.GetName(c)} ends at {at.Right:0}");
        }
        // The last drawing is the one that is worked on, and its picture is in view.
        var strip = (ListBox)layer.FindName("Strip");
        var last = (ListBoxItem)strip.ItemContainerGenerator.ContainerFromIndex(24);
        Assert.InRange(last.TransformToAncestor(strip).Transform(new Point(0, 0)).X, 0, strip.ActualWidth - last.ActualWidth + 6);
    });

    private static IEnumerable<DependencyObject> Below(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var child = VisualTreeHelper.GetChild(o, i);
            yield return child;
            foreach (var d in Below(child)) yield return d;
        }
    }
}
