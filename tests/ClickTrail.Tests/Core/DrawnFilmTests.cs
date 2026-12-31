using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Drawings made by hand: the lines of the pen, the eraser and the paint bucket, how long each drawing stays, their file, and what is checked.</summary>
public sealed class DrawnFilmTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static IReadOnlyList<PenRun> Ways(string line, bool straight = false, bool closed = false)
    {
        var ways = DrawnLines.Read(line, straight, closed, out var wrong);
        Assert.True(ways is not null, $"{line}: {wrong}");
        return ways!;
    }

    private static double Nearest(IReadOnlyList<PenPoint> way, double x, double y) =>
        Enumerable.Range(1, Math.Max(1, way.Count - 1)).Min(i => DrawnLines.Away(new PenPoint(x, y), way[i - 1], way[Math.Min(i, way.Count - 1)]));

    // ------------------------------------------------------------------ lines

    [Fact]
    public void A_line_is_read_from_its_points_and_from_a_path()
    {
        Assert.Equal(new[] { new PenPoint(120, 45), new PenPoint(130, 50, 1.4), new PenPoint(-3.5, 61, 0) }, DrawnLines.Points("120 45, 130 50 1.4,  -3.5 61 0 ,", out _));
        Assert.Equal("120 45, 130 50 1.4, -3.5 61 0", DrawnLines.Write(DrawnLines.Points("120 45, 130 50 1.4, -3.5 61 0", out _)!));
        // One touch of the pen is a dot.
        Assert.Single(Ways("40 40")[0].Points);

        var path = Ways("M 10 10 h 20 v 30 H 10 Z m 50 0 l 5,5 5-5");
        Assert.Equal(2, path.Count);
        Assert.Equal((true, 4), (path[0].Closed, path[0].Points.Count));
        Assert.Equal((new PenPoint(60, 10), new PenPoint(70, 10), false), (path[1].Points[0], path[1].Points[^1], path[1].Closed));
        // A circle of two arcs stays on its circle, a curve ends where it says, and one goes on from the last without a break.
        var round = Ways("M 10 50 A 40 40 0 1 1 90 50 A 40 40 0 1 1 10 50 Z")[0].Points;
        Assert.All(round, p => Assert.InRange(DrawnLines.Far(p, new PenPoint(50, 50)), 39.9, 40.1));
        Assert.True(round.Count > 40);
        var bend = Ways("M0 0C0 30 60 30 60 0S120-30 120 0Q150 60 180 0T240 0")[0].Points;
        Assert.Equal(new PenPoint(240, 0), bend[^1]);
        Assert.True(Nearest(bend, 60, 0) < 0.01 && Nearest(bend, 90, -22.5) < 0.1 && Nearest(bend, 165, 30) < 6 && Nearest(bend, 210, -30) < 0.2);

        foreach (var (line, says) in new[]
                 {
                     ("", "no \"line\""), ("12", "is not a point"), ("12 x", "is not a point"), ("1 2 3 4", "is not a point"), ("1 2 11", "0 to 10"), ("M", "a number is missing"), ("M 1 2 L 3", "a number is missing"),
                     ("M 1 2 K 3 4", "not a letter of a path"), ("M 1 2 Z 3 4", "belongs"), ("M 1 1 A 5 5 0 2 0 9 9", "0 or 1"), ("NaN 3", "is not a point"), ("1e9 3", "is not a point"),
                     (string.Join(", ", Enumerable.Range(0, DrawnLines.Most + 1).Select(i => $"{i} 0")), "are the most"),
                 })
        {
            Assert.Null(DrawnLines.Read(line, false, false, out var wrong));
            Assert.Contains(says, wrong, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_smooth_line_goes_through_its_points_and_keeps_its_corners()
    {
        var points = new[] { (0, 0), (40, 30), (90, 35), (140, 0), (150, -60) };
        string line = string.Join(", ", points.Select(p => $"{p.Item1} {p.Item2}"));
        var smooth = Ways(line)[0].Points;
        Assert.All(points, p => Assert.True(Nearest(smooth, p.Item1, p.Item2) < 0.01));
        // Nowhere a kink: from one piece to the next it turns by a few degrees at most.
        Assert.True(Turns(smooth).Max() < 12, $"{Turns(smooth).Max():0.0} degrees");
        Assert.Equal(points.Length, Ways(line, straight: true)[0].Points.Count);

        // A square drawn with four points keeps its corners; nothing swings out beyond them.
        var square = Ways("0 0, 100 0, 100 100, 0 100", closed: true)[0];
        Assert.True(square.Closed);
        Assert.All(square.Points, p => Assert.True(p is { X: > -0.01 and < 100.01, Y: > -0.01 and < 100.01 }));
        // Eight points on a circle make a round one, joined without a kink where it closes.
        var ring = Ways(string.Join(", ", Enumerable.Range(0, 8).Select(i => FormattableString.Invariant($"{100 * Math.Cos(i * Math.PI / 4):0.0} {100 * Math.Sin(i * Math.PI / 4):0.0}"))), closed: true)[0].Points;
        Assert.All(ring, p => Assert.InRange(DrawnLines.Far(p, default), 97.5, 102));
        Assert.True(Turns(ring.Append(ring[0]).Append(ring[1]).ToList()).Max() < 12);
        // A point given twice is one.
        Assert.Equal(2, Ways("5 5, 5 5, 9 9, 9 9")[0].Points.Count);
    }

    private static IEnumerable<double> Turns(IReadOnlyList<PenPoint> way)
    {
        for (int i = 1; i < way.Count - 1; i++)
        {
            double a = Math.Atan2(way[i].Y - way[i - 1].Y, way[i].X - way[i - 1].X), b = Math.Atan2(way[i + 1].Y - way[i].Y, way[i + 1].X - way[i].X), d = Math.Abs(a - b) * 180 / Math.PI;
            yield return Math.Min(d, 360 - d);
        }
    }

    [Fact]
    public void A_trembling_hand_is_steadied_and_needless_points_go()
    {
        // A slow arc with the tremble of a hand, and a corner that is meant.
        var random = new Random(3);
        var drawn = Enumerable.Range(0, 200).Select(i => new PenPoint(i * 3 + random.NextDouble() * 3, 100 + 60 * Math.Sin(i / 60.0) + random.NextDouble() * 3)).ToList();
        var steady = DrawnLines.Steady(drawn, 24);
        double Rough(IReadOnlyList<PenPoint> way) => DrawnLines.Length(way) / DrawnLines.Length(Enumerable.Range(0, 200).Select(i => new PenPoint(i * 3, 100 + 60 * Math.Sin(i / 60.0))).ToList());
        Assert.True(Rough(drawn) > 1.07 && Rough(steady) < 1.01, $"{Rough(drawn):0.000} → {Rough(steady):0.000}");
        Assert.All(steady, p => Assert.InRange(p.Y, 100 + 60 * Math.Sin(p.X / 180) - 4, 100 + 60 * Math.Sin(p.X / 180) + 6));
        Assert.Equal((drawn[0], drawn[^1]), (steady[0], steady[^1]));

        var corner = Enumerable.Range(0, 41).Select(i => new PenPoint(i * 5, 0)).Concat(Enumerable.Range(1, 40).Select(i => new PenPoint(200, i * 5))).ToList();
        Assert.True(Nearest(DrawnLines.Steady(corner, 24), 200, 0) < 4);

        var thin = DrawnLines.Thin(steady, 0.6);
        Assert.True(thin.Count < steady.Count / 4, $"{steady.Count} → {thin.Count}");
        Assert.All(steady, p => Assert.True(Nearest(thin, p.X, p.Y) <= 0.61));
        // Where the pen is pressed harder is kept, on a straight line as well.
        var pressed = DrawnLines.Thin(Enumerable.Range(0, 21).Select(i => new PenPoint(i * 10, 0, i == 10 ? 2 : 1)).ToList(), 0.6);
        Assert.Contains(pressed, p => p is { X: 100, Press: 2 });
        Assert.InRange(pressed.Count, 3, 6);
    }

    [Fact]
    public void The_eraser_takes_away_only_what_it_touches()
    {
        var line = Ways("0 0, 300 0", straight: true)[0];
        var two = DrawnLines.Rub(line, new PenPoint(150, -40), new PenPoint(150, 40), 10)!;
        Assert.Equal(2, two.Count);
        Assert.Equal((0, 300), (two[0][0].X, two[1][^1].X));
        Assert.InRange(two[0][^1].X, 137, 140.1);
        Assert.InRange(two[1][0].X, 159.9, 163);
        Assert.Null(DrawnLines.Rub(line, new PenPoint(150, 20), new PenPoint(200, 20), 10));
        Assert.Empty(DrawnLines.Rub(line, new PenPoint(-20, 0), new PenPoint(320, 0), 10)!);
        // A ring that is cut once is one line with two ends, wherever it began.
        var ring = Ways("M 100 0 A 100 100 0 1 1 -100 0 A 100 100 0 1 1 100 0 Z")[0];
        foreach (var (x, y) in new[] { (0, 100), (-100, 0), (70.7, -70.7) })
        {
            var one = Assert.Single(DrawnLines.Rub(ring, new PenPoint(x, y), new PenPoint(x, y), 12)!);
            Assert.InRange(DrawnLines.Length(one), 2 * Math.PI * 100 - 32, 2 * Math.PI * 100 - 22);
            Assert.True(DrawnLines.Far(one[0], one[^1]) is > 22 and < 32);
        }
        Assert.True(DrawnLines.Inside(new[] { ring }, 10, 20) && !DrawnLines.Inside(new[] { ring }, 90, 90));
    }

    // ------------------------------------------------------------------ the paint bucket

    private static string? Pour(double x, double y, double gap, out FillFound found, params (string Line, bool Closed)[] lines) =>
        DrawnFill.Area(lines.Select(l => (Ways(l.Line, false, l.Closed), 8.0)), 1600, 900, x, y, gap, out found);

    private static double Size(IReadOnlyList<PenRun> rings) => rings.Sum(r =>
    {
        double all = 0;
        for (int i = 0, j = r.Points.Count - 1; i < r.Points.Count; j = i++) all += r.Points[j].X * r.Points[i].Y - r.Points[i].X * r.Points[j].Y;
        return all / 2;
    });

    [Fact]
    public void Colour_fills_the_area_that_lines_close_in()
    {
        const string circle = "M 800 250 A 200 200 0 1 1 799 250";                     // not quite closed
        var area = Ways(Pour(800, 450, 12, out var found, (circle, false))!);
        Assert.Equal(FillFound.Area, found);
        Assert.Single(area);
        // It reaches to the middle of the line: no paper shows between the two, and no colour outside it.
        Assert.All(area[0].Points, p => Assert.InRange(DrawnLines.Far(p, new PenPoint(800, 450)), 196, 203.5));
        Assert.InRange(Math.Abs(Size(area)), Math.PI * 197 * 197, Math.PI * 203 * 203);
        Assert.InRange(area[0].Points.Count, 20, 160);

        // A gap as wide as that is closed; a wider one is not, and the colour runs out of it.
        const string open = "M 830 252.3 A 200 200 0 1 1 770 252.3";
        Assert.NotNull(Pour(800, 450, 70, out found, (open, false)));
        Assert.Equal(FillFound.Area, found);
        Pour(800, 450, 12, out found, (open, false));
        Assert.Equal(FillFound.ToTheEdge, found);

        // Something in the middle stays free, and can be filled by itself.
        const string eye = "M 800 400 A 50 50 0 1 1 799 400";
        var ring = Ways(Pour(660, 450, 12, out found, (circle, false), (eye, true))!);
        Assert.Equal((FillFound.Area, 2), (found, ring.Count));
        Assert.True(DrawnLines.Inside(ring, 660, 450) && !DrawnLines.Inside(ring, 800, 450));
        Assert.InRange(Math.Abs(Size(Ways(Pour(800, 450, 12, out _, (circle, false), (eye, true))!))), Math.PI * 47 * 47, Math.PI * 53 * 53);

        // Outside: the whole paper but the circle, right up to its edges.
        var outside = Ways(Pour(20, 20, 12, out found, (circle, false))!);
        Assert.Equal((FillFound.ToTheEdge, 2), (found, outside.Count));
        Assert.Contains(new PenPoint(0, 0), outside.SelectMany(r => r.Points));
        Assert.Contains(new PenPoint(1600, 900), outside.SelectMany(r => r.Points));
        // On a wide line there is nothing to fill.
        Assert.Null(DrawnFill.Area(new[] { (Ways("100 100, 900 100"), 90.0) }, 1600, 900, 500, 100, 12, out found));
        Assert.Equal(FillFound.OnALine, found);
        // Beside a thin one the nearest free place is meant.
        Assert.NotNull(Pour(800, 262, 12, out found, (circle, false)));
        Assert.Equal(FillFound.Area, found);
        // An empty paper is filled whole.
        var all = Assert.Single(Ways(DrawnFill.Area(Array.Empty<(IReadOnlyList<PenRun>, double)>(), 1600, 900, 5, 5, 12, out found)!));
        Assert.Equal(1600 * 900, Math.Abs(Size(new[] { all })), 1.0);
    }

    // ------------------------------------------------------------------ how long each stays

    private static DrawnFilm Film(int? hold, double? fps, params int?[] holds) =>
        new() { Hold = hold, Fps = fps, Frames = holds.Select((h, i) => new DrawnFrame { Hold = h, Strokes = new() { new DrawnStroke { Line = $"{i} {i}" } } }).ToList() };

    private static string Shown(DrawnFilm film, double fps, int pictures, ClipPlay? play = null, double late = 0)
    {
        var reel = film.Open(out var wrong);
        Assert.True(reel is not null, wrong);
        return string.Concat(Enumerable.Range(0, pictures).Select(k => (char)('A' + reel!.At((k + late) / fps, fps, play))));
    }

    [Theory]
    [InlineData(24, 0)]
    [InlineData(24, 0.4)]
    [InlineData(30, 0)]
    [InlineData(30, 0.93)]
    [InlineData(15, 0.2)]
    public void Each_drawing_is_held_for_whole_pictures_wherever_it_begins(double fps, double late)
    {
        // On twos, on threes, and one that stays longer than the others. The last one stays.
        Assert.Equal("AABBCCCCC", Shown(Film(null, null, null, null, null), fps, 9, late: late));
        Assert.Equal("AAABBBCCCC", Shown(Film(3, null, null, null, null), fps, 10, late: late));
        Assert.Equal("ABBBBBCCC", Shown(Film(2, null, 1, 5, null), fps, 9, late: late));
        // Hours later no picture is lost to rounding.
        var reel = Film(2, null, Enumerable.Repeat((int?)null, 7).ToArray()).Open(out _)!;
        var loop = new ClipPlay { Play = "loop" };
        for (int k = 100_000; k < 100_140; k++) Assert.Equal(k / 2 % 7, reel.At((k + late) / fps, fps, loop));
    }

    [Fact]
    public void A_video_with_sixty_pictures_a_second_shows_a_drawing_as_long_as_one_with_thirty()
    {
        Assert.Equal("AAAABBBBCCCC", Shown(Film(2, null, null, null, null), 60, 12));
        var film = Film(2, null, null, null, null).Open(out _)!;
        Assert.Equal((0.2, 0.2, 0.25), (Math.Round(film.Seconds(30), 6), Math.Round(film.Seconds(60), 6), film.Seconds(24)));
        // With "fps" its speed is its own: 12 drawings a second in every video.
        var own = Film(2, 24, null, null, null).Open(out _)!;
        Assert.Equal((0.25, 0.25), (own.Seconds(30), own.Seconds(60)));
        Assert.Equal("AAABBCCC", Shown(Film(2, 24, null, null, null), 30, 8));
    }

    [Fact]
    public void A_drawing_can_go_round_backwards_and_faster_and_show_an_earlier_one_again()
    {
        var film = Film(2, null, null, null, null);
        Assert.Equal("AABBCCAABB", Shown(film, 30, 10, new ClipPlay { Play = "loop" }));
        Assert.Equal("CCBBAAAA", Shown(film, 30, 8, new ClipPlay { Play = "reverse" }));
        Assert.StartsWith("AABBCC", Shown(film, 30, 12, new ClipPlay { Play = "back-and-forth" }), StringComparison.Ordinal);
        Assert.Equal("AAAA", Shown(film, 30, 4, new ClipPlay { Play = "hold" }));
        Assert.Equal("ABCCC", Shown(film, 30, 5, new ClipPlay { Speed = 2 }));
        Assert.Equal("AAAABBBBCCCC", Shown(film, 30, 12, new ClipPlay { Speed = 0.5 }));
        Assert.Equal("BBBB", Shown(film, 30, 4, new ClipPlay { From = 2 / 30.0, To = 4 / 30.0 }));

        film.Frames!.Add(new DrawnFrame { Same = 1, Hold = 3 });
        film.Frames.Add(new DrawnFrame { Same = 4 });
        Assert.Null(film.Problems().FirstOrDefault());
        var reel = film.Open(out _)!;
        Assert.Equal((5, 11), (reel.Turns.Count, reel.Pictures));
        Assert.Same(film.Frames[0], reel.Turns[3].Frame);
        Assert.Same(film.Frames[0], reel.Turns[4].Frame);
    }

    // ------------------------------------------------------------------ in a video

    private static VideoComposition Video(string drawing, string more = "", int fps = 30) => VideoComposition.FromJson($$"""
        { "canvas": { "resolution": "VGA", "fps": {{fps}} }, "scenes": [ { "kind": "card", "title": "A splash", "seconds": 1, "elements": [ { "type": "drawing", "drawing": {{drawing}}{{more}} } ] } ] }
        """);

    private static string Many(int drawings) => """{ "hold": 3, "frames": [ """ + string.Join(", ", Enumerable.Range(0, drawings).Select(i => $$"""{ "strokes": [ { "line": "{{i}} 0, 400 {{i}}", "color": "#E53935" } ] }""")) + " ] }";

    [Fact]
    public void A_scene_lasts_until_its_drawing_is_over()
    {
        var c = Video(Many(40));
        Assert.Empty(c.Validate());
        Assert.InRange(new CompositionTimeline(c).Duration, 4.0, 5.5);
        // One that goes round and round, or has gone before its end, is not waited for.
        Assert.InRange(new CompositionTimeline(Video(Many(40), """, "play": { "play": "loop" }""")).Duration, 1.0, 2);
        // Drawn line by line first, it moves once it is there.
        var drawn = new CompositionTimeline(Video(Many(40), """, "enter": { "kind": "draw", "seconds": 3 }"""));
        Assert.InRange(drawn.Duration, 7.0, 8.5);
        Assert.InRange(new CompositionTimeline(Video(Many(1), """, "enter": "draw" """)).Elements(0)!.Items[0].EnterSeconds, 0.7, 1.5);
        // A minute of a drawing that moves is no still picture.
        var moving = new CompositionTimeline(Video(Many(300)));
        Assert.InRange(moving.Duration, 30, 32);
        for (double at = 1; at < 28; at += 1) Assert.InRange(Pacing.FirstChange(moving, at) ?? 99, at, at + 1.6);
    }

    [Fact]
    public void What_is_wrong_with_a_drawing_is_said_in_words()
    {
        foreach (var (drawing, more, says) in new[]
                 {
                     ("null", "", "needs \"drawing\""), ("{ }", "", "needs \"frames\""), ("""{ "frames": [] }""", "", "needs \"frames\""), ("""{ "file": "a.drawing.json", "frames": [ { } ] }""", "", "not both"),
                     ("""{ "hold": 0, "frames": [ { } ] }""", "", "\"hold\" must be 1 to 600"), ("""{ "fps": 90, "frames": [ { } ] }""", "", "\"fps\" must be 1 to 60"), ("""{ "width": 4, "frames": [ { } ] }""", "", "its paper"),
                     ("""{ "frames": [ { "same": 1 } ] }""", "", "none before it"), ("""{ "frames": [ { }, { "same": 2 } ] }""", "", "an earlier drawing (1 to 1), not 2"),
                     ("""{ "frames": [ { }, { "same": 1, "strokes": [ { "line": "1 1" } ] } ] }""", "", "cannot have \"strokes\""), ("""{ "frames": [ { "strokes": [ { "line": "1 1" }, { "line": "round" } ] } ] }""", "", "drawing 1, stroke 2: \"round\" is not a point"),
                     ("""{ "frames": [ { "strokes": [ { "line": "1 1", "color": "reddish" } ] } ] }""", "", "\"reddish\" is not a colour"), ("""{ "frames": [ { "strokes": [ { "line": "1 1", "color": "none" } ] } ] }""", "", "neither a line nor"),
                     ("""{ "frames": [ { "strokes": [ { "line": "1 1", "width": -2 } ] } ] }""", "", "\"width\" must be"), ("""{ "frames": [ { } ] }""", """, "play": { "hold": 3 }""", "the \"hold\" of \"drawing\""),
                     ("""{ "frames": [ { } ] }""", """, "play": { "volume": 1 }""", "a drawing has no sound"), ("""{ "frames": [ { } ] }""", """, "play": { "speed": 0 }""", "\"speed\" must be"),
                     ("\"C:/no such folder/a.drawing.json\"", "", "was not found"),
                 })
        {
            var problems = Video(drawing, more).Validate().ToList();
            Assert.True(problems.Any(p => p.StartsWith("Scene 1: element 1 (drawing)", StringComparison.Ordinal) && p.Contains(says, StringComparison.Ordinal)), $"{drawing}{more}: {string.Join(" | ", problems)}");
        }
        // An empty paper is a drawing too, and a gap in the list is one.
        Assert.Empty(Video("""{ "frames": [ { }, null, { "strokes": [ null ] } ] }""").Validate());
        Assert.Contains(VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "elements": [ { "type": "text", "text": "x", "drawing": { "frames": [ { } ] } } ] } ] }""").Validate(), p => p.Contains("is for an element of the type \"drawing\"", StringComparison.Ordinal));
        // A name written wrong is told, as everywhere.
        Assert.Contains(Video("""{ "frames": [ { "stroke": [] } ] }""").Unknown!, u => u.Contains("\"stroke\" is not known", StringComparison.Ordinal) && u.Contains("strokes", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ its file

    [Fact]
    public void A_drawing_in_a_file_of_its_own_is_found_collected_and_held_as_the_video_says()
    {
        var film = Film(3, null, null, 6, null);
        film.Frames![1].Note = "wide \"eyes\"";
        film.Frames[2] = new DrawnFrame { Same = 1 };
        film.Frames[0].Strokes!.Add(new DrawnStroke { Line = "M 1 2 L 3 4 Z", Color = "none", Fill = "#80E53935", Width = 3.25, Straight = true, Closed = true });
        string folder = Path.Combine(_dir.Path, "lesson"), file = Path.Combine(folder, "drawings", "splash.drawing.json");
        DrawnFiles.Save(file, film);
        string text = File.ReadAllText(file);
        Assert.StartsWith("{\n  \"schema\": \"clicktrail.drawing.v1\",\n  \"width\": 1600, \"height\": 900,\n  \"hold\": 3,\n  \"frames\": [\n", text, StringComparison.Ordinal);
        Assert.Contains("      { \"line\": \"0 0\" }", text, StringComparison.Ordinal);
        Assert.Equal(text, DrawnFiles.Write(DrawnFiles.Read(text)));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!)));

        string json = """{ "canvas": { "resolution": "VGA" }, "scenes": [ { "kind": "card", "title": "x", "elements": [ { "type": "drawing", "drawing": "drawings/splash.drawing.json" }, { "type": "drawing", "drawing": { "file": "drawings/splash.drawing.json", "hold": 1 } } ] } ] }""";
        var video = Path.Combine(folder, "lesson.video.json");
        File.WriteAllText(video, json);
        var c = VideoComposition.FromFile(video);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { 12, 8 }, c.Scenes[0].Elements!.Select(e => e.Drawing!.Open(out _)!.Pictures));
        // Written again it is what it was: a name where a name was enough.
        var written = JsonNode.Parse(VideoComposition.FromJson(json).ToJson())!["scenes"]![0]!["elements"]!;
        Assert.Equal(("drawings/splash.drawing.json", 1), ((string?)written[0]!["drawing"], (int)written[1]!["drawing"]!["hold"]!));

        // The file is read again when it was changed.
        film.Frames.RemoveAt(2);
        DrawnFiles.Save(file, film);
        Assert.Equal(9, c.Scenes[0].Elements![0].Drawing!.Open(out _)!.Pictures);

        var to = Path.Combine(_dir.Path, "whole");
        var missing = new List<NamedFile>();
        Assert.Equal(new[] { Path.Combine("drawings", "splash.drawing.json") }, CompositionFiles.Collect(c, to, "video.json", missing));
        Assert.Empty(missing);
        Assert.Empty(VideoComposition.FromFile(Path.Combine(to, "video.json")).Validate());

        foreach (var (wrong, says) in new[] { ("{", "not valid JSON"), ("{ }", "no \"frames\""), ("""{ "schema": "clicktrail.video.v1", "frames": [] }""", "it is not a drawing but"), ("""{ "schema": "clicktrail.drawing.v2", "frames": [] }""", "newer ClickTrail"), ("""{ "frames": [ { "hold": "two" } ] }""", "Line 1: \"hold\" (\"frames\" 1) must be a whole number, not \"two\""), ("""{ "file": "b", "frames": [ { } ] }""", "not the name of another file") })
        {
            File.WriteAllText(file, wrong);
            string told = Assert.Single(VideoComposition.FromFile(video).Validate(), p => p.StartsWith("Scene 1: element 1", StringComparison.Ordinal));
            Assert.Contains(says, told, StringComparison.Ordinal);
            Assert.DoesNotContain("..", told, StringComparison.Ordinal);
        }
        File.WriteAllText(file, """{ "frames": [ { "strokes": [ { "line": "oops" } ] } ] }""");
        Assert.Contains("(in splash.drawing.json)", VideoComposition.FromFile(video).Validate().First(), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_problem_report_a_drawing_says_nothing_and_stays_on_its_paper()
    {
        var c = Video("""{ "frames": [ { "note": "my address", "strokes": [ { "line": "100 200, 150 260 2, 190 210", "color": "#E53935", "fill": "#1E88E5" }, { "line": "M 5 5 C 10 20 30 40 50 60 Z" } ] }, { "same": 1 } ] }""");
        var masked = VideoMask.Of(c.ToJson());
        Assert.Empty(masked.Broken);
        var film = VideoComposition.FromJson(masked.Json).Scenes[0].Elements![0].Drawing!;
        Assert.DoesNotContain("address", masked.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("150 260", masked.Json, StringComparison.Ordinal);
        Assert.Equal(("#E53935", "#1E88E5", 1), (film.Frames![0].Strokes![0].Color, film.Frames[0].Strokes![0].Fill, film.Frames[1].Same));
        Assert.All(film.Frames[0].Strokes![0].Ways()[0].Points, p => Assert.True(p is { X: >= 99 and <= 191, Y: >= 190 and <= 270 }));
        var other = Film(2, null, null, null).Masked();
        Assert.Equal(2, other.Frames!.Count);
    }
}
