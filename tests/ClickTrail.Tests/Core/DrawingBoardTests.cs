using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>The drawing board: what the pen, the eraser and the paint bucket leave, the drawings and their holds, the faint ones beside them, and undo.</summary>
public sealed class DrawingBoardTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static DrawingBoard Empty() => new(new DrawnFilm(), 30);

    private static void Draw(DrawingBoard board, params (double X, double Y)[] way)
    {
        board.Down(new PenPoint(way[0].X, way[0].Y));
        foreach (var (x, y) in way.Skip(1)) board.To(new PenPoint(x, y));
        board.Up();
    }

    private static void Click(DrawingBoard board, double x, double y, bool shift = false) { board.Down(new PenPoint(x, y), null, shift); board.Up(); }

    private static (double X, double Y)[] Circle(double x, double y, double r, double turns = 1) =>
        Enumerable.Range(0, 61).Select(i => (x + r * Math.Cos(i * turns * Math.PI / 30), y + r * Math.Sin(i * turns * Math.PI / 30))).ToArray();

    private static List<DrawnStroke> Strokes(DrawingBoard board) => board.Page.Picture.Strokes!;

    [Fact]
    public void The_pen_leaves_a_steady_line_in_its_colour_and_width()
    {
        var board = Empty();
        Assert.False(board.IsChanged || board.CanUndo || board.IsBusy);
        (board.Colour, board.PenWidth, board.Unit) = ("#E53935", 12, 1.5);
        board.Down(new PenPoint(100, 100));
        Assert.True(board.IsBusy);
        for (int i = 1; i <= 100; i++) board.To(new PenPoint(100 + i * 4, 100 + (i % 2 == 0 ? 3 : -3)));
        var hand = board.InHand!;
        board.Up();
        var line = Assert.Single(Strokes(board));
        Assert.Equal(hand, line);
        Assert.Equal(("#E53935", 12, null), (line.Color, line.Width, line.Fill));
        var way = line.Ways()[0].Points;
        // The trembling of three units is gone, and with it most of the points.
        Assert.All(way.Skip(3).SkipLast(3), p => Assert.InRange(p.Y, 98.8, 101.2));
        Assert.True(DrawnLines.Points(line.Line, out _)!.Count < 30, line.Line);
        Assert.Equal((100, 500), (way[0].X, way[^1].X));
        Assert.True(board.IsChanged && board.CanUndo && board.UndoName == "Draw a line");

        // A touch is a dot. With Shift the line is straight, and level when it nearly is.
        Click(board, 50, 60);
        Assert.Equal("50 60", Strokes(board)[1].Line);
        board.Down(new PenPoint(10, 10), null, shift: true);
        foreach (int x in new[] { 40, 90, 210 }) board.To(new PenPoint(x, 10 + x * 0.04));
        board.Up();
        Assert.True(Strokes(board)[2] is { Straight: true } level && level.Line.StartsWith("10 10, 210.", StringComparison.Ordinal) && level.Line.EndsWith(" 10", StringComparison.Ordinal), Strokes(board)[2].Line);
        // As with a brush: thin where it begins and ends.
        board.Tapers = true;
        Draw(board, (100, 300), (200, 305), (300, 300), (400, 302), (500, 300));
        var brush = DrawnLines.Points(Strokes(board)[3].Line, out _)!;
        Assert.True(brush[0].Press < 0.3 && brush[^1].Press < 0.3 && brush.Max(p => p.Press) > 0.95);
        // What was not finished leaves nothing.
        board.Down(new PenPoint(0, 0));
        board.To(new PenPoint(90, 90));
        board.Drop();
        Assert.Equal(4, Strokes(board).Count);
        Assert.Empty(board.Film().Problems());
    }

    [Fact]
    public void The_eraser_cuts_lines_and_leaves_colour_unless_only_colour_is_under_it()
    {
        var board = Empty();
        Draw(board, (100, 400), (500, 400), (900, 400));
        Draw(board, (100, 700), (900, 700));
        board.Down(new PenPoint(500, 300), DrawTool.Eraser);
        board.To(new PenPoint(500, 500));
        Assert.Equal(3, board.Working.Strokes!.Count);
        Assert.Equal(2, Strokes(board).Count);              // nothing is changed before the eraser is lifted
        board.Up();
        Assert.Equal(3, Strokes(board).Count);
        Assert.Equal("Rub out", board.UndoName);
        // What is left ends, round ends and all, where the eraser was: 20 beside its way, and 4 for the line itself.
        Assert.InRange(Strokes(board)[0].Ways()[0].Points[^1].X, 470, 476.5);
        Assert.InRange(Strokes(board)[1].Ways()[0].Points[0].X, 523.5, 530);
        board.Undo();
        Assert.Equal(2, Strokes(board).Count);
        board.Down(new PenPoint(500, 200), DrawTool.Eraser);
        board.Up();
        Assert.True(board.CanRedo, "Rubbing where nothing is changes nothing.");

        // A patch stays while a line over it is rubbed out, and goes when it alone is under the eraser.
        board = Empty();
        Draw(board, Circle(800, 450, 200));
        (board.Tool, board.Colour) = (DrawTool.Fill, "#FFCC00");
        Click(board, 800, 450);
        Assert.Equal(new[] { true, false }, Strokes(board).Select(s => s.IsPatch));
        board.Tool = DrawTool.Eraser;
        board.Down(new PenPoint(1000, 450));
        board.To(new PenPoint(800, 450));
        board.Up();
        Assert.Contains(Strokes(board), s => s.IsPatch);
        Click(board, 800, 450);
        Assert.DoesNotContain(Strokes(board), s => s.IsPatch);

        // A shape with a colour of its own loses its line where it is rubbed, not its colour.
        board = new DrawingBoard(new DrawnFilm { Frames = new() { new DrawnFrame { Strokes = new() { new DrawnStroke { Line = "M 100 100 L 500 100 500 500 100 500 Z", Color = "#000000", Fill = "#00FF00" } } } } }, 30);
        board.Down(new PenPoint(300, 80), DrawTool.Eraser);
        board.To(new PenPoint(300, 130));
        board.Up();
        Assert.Equal(new[] { "none #00FF00", "#000000 " }, Strokes(board).Select(s => s.Color + " " + s.Fill));
        Assert.InRange(DrawnLines.Length(Strokes(board)[1].Ways()[0].Points), 1540, 1560);
    }

    [Fact]
    public void Colour_is_poured_under_the_lines_and_never_runs_out_unasked()
    {
        var board = Empty();
        Draw(board, Circle(800, 450, 200, 0.99));
        (board.Tool, board.Colour) = (DrawTool.Fill, "#FFCC00");
        Click(board, 800, 450);
        Assert.Equal(("none", "#FFCC00", true), (Strokes(board)[0].Color, Strokes(board)[0].Fill, DrawnLines.Inside(Strokes(board)[0].Ways(), 900, 500)));
        // Once more it is only another colour, not another patch.
        board.Colour = "#1E88E5";
        Click(board, 700, 400);
        Assert.Equal(new[] { "#1E88E5", null }, Strokes(board).Select(s => s.Fill));
        // On the line itself, the line gets it.
        Click(board, 600, 450);
        Assert.Equal("#1E88E5", Strokes(board)[1].Color);
        // Outside it would run over the whole paper: it is said, and nothing is done.
        Click(board, 100, 100);
        Assert.Contains("have a gap", board.Notice, StringComparison.Ordinal);
        Assert.Equal(2, Strokes(board).Count);
        Click(board, 100, 100, shift: true);
        Assert.Null(board.Notice);
        Assert.Equal(3, Strokes(board).Count);
        Assert.False(DrawnLines.Inside(Strokes(board)[1].Ways(), 800, 450));
        // A small place is not closed by the gaps that are let pass elsewhere.
        board = Empty();
        Draw(board, Circle(300, 300, 24));
        (board.Tool, board.Gap, board.Colour) = (DrawTool.Fill, 60, null);
        Click(board, 300, 300);
        Assert.Equal("text", Strokes(board)[0].Fill);
        var patch = Strokes(board)[0].Ways();
        Assert.True(DrawnLines.Inside(patch, 300, 300) && !DrawnLines.Inside(patch, 340, 300));
        Assert.Empty(board.Film().Problems());
        // An empty paper is filled at once.
        board = Empty();
        board.Tool = DrawTool.Fill;
        Click(board, 10, 10);
        Assert.Single(Strokes(board));
    }

    [Fact]
    public void A_colour_is_picked_up_and_what_is_drawn_can_be_moved()
    {
        var board = new DrawingBoard(new DrawnFilm { Frames = new() { new DrawnFrame { Strokes = new() { new DrawnStroke { Line = "M 100 100 L 500 100 500 500 100 500 Z", Color = "none", Fill = "#00FF00" }, new DrawnStroke { Line = "100 100 1.5, 500 100", Color = "#E53935", Width = 20 } } } } }, 30) { Tool = DrawTool.Picker };
        Click(board, 300, 300);
        Assert.Equal(("#00FF00", DrawTool.Pen), (board.Colour, board.Tool));
        board.Down(new PenPoint(300, 105), DrawTool.Picker);
        Assert.Equal(("#E53935", 20), (board.Colour, board.PenWidth));
        board.Down(new PenPoint(900, 700), DrawTool.Picker);
        Assert.Contains("no colour", board.Notice, StringComparison.Ordinal);
        Assert.False(board.CanUndo);

        board.Tool = DrawTool.Move;
        board.Down(new PenPoint(700, 700));
        board.To(new PenPoint(720, 690));
        board.To(new PenPoint(750, 710.5));
        Assert.Equal("150 110.5 1.5, 550 110.5", board.Working.Strokes![1].Line);
        board.Up();
        Assert.Equal(new[] { "M 150 110.5 L 550 110.5 550 510.5 150 510.5 Z", "150 110.5 1.5, 550 110.5" }, Strokes(board).Select(s => s.Line));
        // Only the line under the pointer.
        board.Down(new PenPoint(400, 112), null, shift: true);
        board.To(new PenPoint(400, 12));
        board.Up();
        Assert.Equal(new[] { "M 150 110.5 L 550 110.5 550 510.5 150 510.5 Z", "150 10.5 1.5, 550 10.5" }, Strokes(board).Select(s => s.Line));
        board.Undo();
        board.Undo();
        Assert.False(board.IsChanged);
    }

    [Fact]
    public void Drawings_are_added_copied_shown_again_moved_and_taken_out()
    {
        var board = Empty();
        Draw(board, (10, 10), (100, 10));                   // A
        board.Copy();                                       // A B
        Assert.Equal((1, 2, 1), (board.At, board.Pages.Count, board.Shown));
        Draw(board, (10, 50), (100, 50));
        Assert.Equal(new[] { 1, 2 }, board.Pages.Select(p => p.Picture.Strokes!.Count));
        board.Go(0);
        board.Again();                                      // A B A
        Assert.Equal((2, 3, 2), (board.At, board.Pages.Count, board.Shown));
        // A change shows wherever the drawing is.
        Draw(board, (10, 90), (100, 90));
        Assert.Contains("shown 2 times", board.Notice, StringComparison.Ordinal);
        Assert.Equal(new[] { 2, 2, 2 }, board.Pages.Select(p => p.Picture.Strokes!.Count));
        var film = board.Film();
        Assert.Equal(new int?[] { null, null, 1 }, film.Frames!.Select(f => f.Same));
        Assert.Empty(film.Problems());

        // The first of the two moves behind the other: the film still says it once.
        board.Go(0);
        board.Shift(2);                                     // B A A
        Assert.Equal(2, board.At);
        Assert.Equal(new int?[] { null, null, 2 }, board.Film().Frames!.Select(f => f.Same));
        board.Separate();
        Draw(board, (10, 200), (100, 200));
        Assert.Equal((new[] { 2, 2, 3 }, 1), (board.Pages.Select(p => p.Picture.Strokes!.Count).ToArray(), board.Shown), new Lengths());
        board.Add(before: true);
        Assert.Equal((2, 4, 0), (board.At, board.Pages.Count, Strokes(board).Count));
        board.Delete();
        Assert.Equal((2, 3), (board.At, board.Pages.Count));
        board.Delete();
        board.Delete();
        board.Delete();                                     // the last one stays, empty
        Assert.Equal((0, 1, 0), (board.At, board.Pages.Count, Strokes(board).Count));
        int steps = 0;
        while (board.CanUndo) { board.Undo(); steps++; }
        Assert.Equal((0, false, 13), (Strokes(board).Count, board.IsChanged, steps));
        while (board.CanRedo) board.Redo();
        Assert.Equal((0, 1, 0), (board.At, board.Pages.Count, Strokes(board).Count));
    }

    private sealed class Lengths : IEqualityComparer<(int[] Counts, int Shown)>
    {
        public bool Equals((int[] Counts, int Shown) a, (int[] Counts, int Shown) b) => a.Shown == b.Shown && a.Counts.SequenceEqual(b.Counts);
        public int GetHashCode((int[] Counts, int Shown) x) => x.Shown;
    }

    [Fact]
    public void Undo_shows_the_drawing_that_changed()
    {
        var board = Empty();
        for (int i = 0; i < 4; i++) { Draw(board, (10, 10), (100 + i, 10)); board.Add(); }
        board.Go(1);
        Draw(board, (10, 90), (100, 90));
        board.Go(3);
        board.Undo();
        Assert.Equal((1, 1), (board.At, Strokes(board).Count));
        board.Go(4);
        board.Redo();
        Assert.Equal((1, 2), (board.At, Strokes(board).Count));
        board.Go(2);
        board.Delete();
        board.Go(0);
        board.Undo();
        Assert.Equal((2, 5), (board.At, board.Pages.Count));
        // While the pen is down, undo only takes away what it is doing.
        board.Down(new PenPoint(0, 0));
        board.To(new PenPoint(50, 50));
        board.Undo();
        Assert.Equal((false, 5, 1), (board.IsBusy, board.Pages.Count, Strokes(board).Count));
        // Going on to another drawing with the pen down keeps the line.
        board.Down(new PenPoint(0, 0));
        board.To(new PenPoint(50, 50));
        board.Go(0);
        Assert.Equal(2, board.Pages[2].Picture.Strokes!.Count);
        // A film that was put into the video is not changed any more; undoing that is a change.
        board.Saved();
        Assert.False(board.IsChanged);
        board.Undo();
        Assert.True(board.IsChanged);
    }

    [Fact]
    public void Each_drawing_stays_as_long_as_it_is_told()
    {
        var board = Empty();
        for (int i = 0; i < 3; i++) { Draw(board, (10, 10), (100 + i, 10)); if (i < 2) board.Add(); }
        Assert.Equal((2, 0.2), (board.Hold, Math.Round(board.Seconds, 6)));
        board.StayUsually(3);
        board.Stay(6);
        Assert.Equal((new[] { 3, 3, 6 }, 0.4), (new[] { board.HoldOf(0), board.HoldOf(1), board.HoldOf(2) }, Math.Round(board.Seconds, 6)), new Holds());
        Assert.Equal("000111222222000", string.Concat(Enumerable.Range(0, 15).Select(k => board.Playing(k / 30.0))));
        // The usual number needs no number of its own.
        board.Stay(3);
        Assert.Null(board.Page.Hold);
        board.Stay(0);
        Assert.Equal(1, board.HoldOf(2));
        board.Stay(null);
        Assert.Equal((3, (int?)null), (board.Film().Hold!.Value, board.Film().Frames![2].Hold));
        board.Undo(); board.Undo(); board.Undo(); board.Undo(); board.Undo();
        Assert.Equal((2, "How long drawings stay"), (board.Hold, board.RedoName));
    }

    private sealed class Holds : IEqualityComparer<(int[] Holds, double Seconds)>
    {
        public bool Equals((int[] Holds, double Seconds) a, (int[] Holds, double Seconds) b) => a.Seconds == b.Seconds && a.Holds.SequenceEqual(b.Holds);
        public int GetHashCode((int[] Holds, double Seconds) x) => x.Seconds.GetHashCode();
    }

    [Fact]
    public void Drawings_before_and_after_are_seen_faintly()
    {
        var board = Empty();
        for (int i = 0; i < 6; i++) { Draw(board, (10, 10), (100 + i, 10)); if (i < 5) board.Add(); }
        string Seen() => string.Join(' ', board.Faint().Select(f => f.Away));
        board.Go(2);
        Assert.Equal("1 -1", Seen());
        (board.Earlier, board.Later) = (3, 2);
        Assert.Equal("2 -2 1 -1", Seen());                  // the nearest on top; there are only two before it
        Assert.Same(board.Pages[1].Picture, board.Faint()[^1].Picture);
        board.Go(0);
        Assert.Equal("2 1", Seen());
        board.GoesRound = true;
        Assert.Equal("-3 2 -2 1 -1", Seen());
        Assert.Same(board.Pages[5].Picture, board.Faint()[^1].Picture);
        board.ShowsFaint = false;
        Assert.Empty(board.Faint());
        // Neither the drawing itself nor an empty one is shown.
        board.ShowsFaint = true;
        board.GoesRound = false;
        (board.Earlier, board.Later) = (1, 1);
        board.Again();
        board.Add();
        Assert.Equal("-1", Seen());
        board.Shift(6);
        Assert.Equal("1 -1", Seen());
        board.Go(5);
        Assert.Equal("-1", Seen());
    }

    [Fact]
    public void A_film_comes_back_from_the_board_as_it_was_and_is_kept_in_files_beside_the_video()
    {
        const string json = """
            { "schema": "clicktrail.drawing.v1", "width": 900, "height": 1600, "hold": 3, "fps": 24, "frames": [
              { "hold": 5, "note": "wait", "strokes": [ { "line": "1 2, 3 4 1.5" }, { "line": "M 1 1 L 5 1 5 5 Z", "color": "none", "fill": "#E53935" } ] }, { }, { "same": 1 }, { "same": 3, "hold": 1 } ] }
            """;
        var film = DrawnFiles.Read(json);
        var board = new DrawingBoard(film, 60);
        Assert.Equal(DrawnFiles.Write(new DrawnFilm { Width = 900, Height = 1600, Hold = 3, Fps = 24, Frames = new() { film.Frames![0], new DrawnFrame(), new DrawnFrame { Same = 1 }, new DrawnFrame { Same = 1, Hold = 1 } } }), DrawnFiles.Write(board.Film()));
        Assert.Equal((4, 3, 12 / 24.0), (board.Pages.Count, board.Shown, board.Seconds));
        Assert.Equal(new[] { "#E53935" }, board.Colours());

        string video = Path.Combine(_dir.Path, "My lesson.video.json");
        Assert.Equal(Path.Combine(_dir.Path, "My lesson drawings", "drawing-1.drawing.json"), DrawingFiles.Save(video, film));
        DrawnFiles.Save(DrawingFiles.UnfinishedOf(video), film);
        File.WriteAllText(Path.Combine(DrawingFiles.FolderOf(video), "drawing-9.drawing.json"), json);
        File.WriteAllText(Path.Combine(DrawingFiles.FolderOf(video), "drawing-old.drawing.json"), json);
        Assert.Equal("drawing-10.drawing.json", Path.GetFileName(DrawingFiles.Save(video, film)));
    }

    [Fact]
    public void A_long_film_stays_quick_to_draw_in()
    {
        // 300 drawings with 60 lines each; then a long line, and rubbing over all of it.
        var random = new Random(5);
        var film = new DrawnFilm { Frames = Enumerable.Range(0, 300).Select(_ => new DrawnFrame { Strokes = Enumerable.Range(0, 60).Select(_ => new DrawnStroke { Line = DrawnLines.Write(Enumerable.Range(0, 12).Select(i => new PenPoint(random.Next(1500), random.Next(850))).ToList()) }).ToList() }).ToList() };
        var board = new DrawingBoard(film, 30);
        board.Down(new PenPoint(0, 0));
        for (int i = 0; i < 1500; i++) board.To(new PenPoint(800 + 600 * Math.Sin(i / 40.0), 450 + 350 * Math.Cos(i / 57.0)));
        // (The middle one of twenty. A computer that is busy with something else makes single ones slow; a film that is too long makes all slow.)
        static double Each(Action<int> move) => Enumerable.Range(0, 20).Select(i =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            move(i);
            return clock.Elapsed.TotalMilliseconds;
        }).ToList().Order().ElementAt(10);
        double line = Each(i => { board.To(new PenPoint(700 + i, 300)); Assert.NotNull(board.InHand); });
        board.Up();
        board.Down(new PenPoint(100, 100), DrawTool.Eraser);
        double rub = Each(i => board.To(new PenPoint(100 + i * 50, 100 + i * 30)));
        board.Up();
        // A picture on the screen lasts 16 ms; twice that is allowed for a computer that is busy with something else.
        Assert.True(line < 32 && rub < 60, $"{line:0.0} ms for a line, {rub:0.0} ms for the eraser");
    }
}
