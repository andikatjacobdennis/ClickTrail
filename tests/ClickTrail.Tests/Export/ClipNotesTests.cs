using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>What a check says about filmed clips before a video is rendered.</summary>
public sealed class ClipNotesTests(ITestOutputHelper output)
{
    private const int W = 640, H = 360, N = 48;
    private static readonly Lazy<DrawnTown> Town = new(() => new DrawnTown());
    /// <summary>The whole town in a small picture.</summary>
    private static readonly Shift Half = Shift.Of(0, 0, 0, 0.5);

    /// <summary>The sections about clips, of a video that shows a clip with a repair.</summary>
    private (string[] Found, string Done) Said(string film, string repair, string more = "")
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30 }, "scenes": [ { "kind": "card", "title": "-", "seconds": 1 },
              { "kind": "card", "title": "-", "seconds": 2, "elements": [ { "type": "image", "clip": "{{film.Replace('\\', '/')}}", "style": "full", "repair": {{repair}} }{{more}} ] } ] }
            """);
        Assert.Empty(c.Validate());
        var check = new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).Checked(c, measure: false);
        Assert.Empty(check.Problems);
        var one = check.Sections.Single(s => s.Name == "Filmed clips");
        string done = one.Found.Count == 0 ? one.None : check.Sections.Single(s => s.Name == "What is done to them").None;
        foreach (var n in one.Found) output.WriteLine($"{n.At:0.00}: {n.Text}");
        output.WriteLine("— " + done);
        Assert.All(one.Found, n => { Assert.Equal(1, n.Scene); Assert.StartsWith("Scene 2: ", n.Text); Assert.InRange(n.At!.Value, 1, 3); });
        return (one.Found.Select(n => n.Text).ToArray(), done);
    }

    private static Task<string> Film(TempDir dir, string name, Func<int, Shift> seen, double noise = 5, Action<byte[], int>? draw = null, Func<int, double>? light = null) =>
        DrawnFilms.SaveAsync(Path.Combine(dir.Path, name), W, H, 30, N, i =>
        {
            var px = Town.Value.Look(Half.Then(seen(i)), W, H, light?.Invoke(i) ?? 1).Pixels;
            draw?.Invoke(px, i);
            return PaintOutTests.Grainy(px, noise, i + 1);
        });

    [Fact]
    public async Task What_is_done_is_said_with_what_it_cuts_off()
    {
        using var dir = new TempDir();
        var film = await Film(dir, "walk.mp4", i => ClipSteadyTests.Shaken(i / 30.0), light: i => i % 3 == 0 ? 0.9 : 1);
        var (found, done) = Said(film, "\"steady clean even\"");
        Assert.Empty(found);
        Assert.Matches("^\"walk.mp4\": steadied, grain cleaned, light evened; [0-9.]+% of its width and height cut off$", done);
        // The same clip, shown again in the same way, is told once.
        Assert.Equal(done, Said(film, "\"steady clean even\"", $$""", { "type": "image", "clip": "{{film.Replace('\\', '/')}}", "repair": "steady clean even" }""").Done);
    }

    [Fact]
    public async Task What_changes_nothing_is_to_be_left_out()
    {
        using var dir = new TempDir();
        var film = await Film(dir, "calm.mp4", _ => Shift.Of(0.02, 0, 0, 1), noise: 0);
        var (found, _) = Said(film, "\"steady clean even\"");
        Assert.Equal(3, found.Length);
        Assert.Contains("hardly shakes", found[0]);
        Assert.Contains("leave out \"steady\"", found[0]);
        Assert.Contains("hardly any grain", found[1]);
        Assert.Contains("leave out \"even\"", found[2]);
    }

    [Fact]
    public async Task A_camera_that_moves_too_far_cannot_be_held_still_and_a_hard_shake_is_taken_out_in_part()
    {
        using var dir = new TempDir();
        var pan = await Film(dir, "pan.mp4", i => Shift.Of(-0.012 * i, 0, 0, 1));
        var (found, _) = Said(pan, "\"stand\"");
        Assert.Contains("moves too far to be held still", Assert.Single(found));
        Assert.Contains("\"steady\": true in place of \"stand\"", found[0]);
        Assert.DoesNotContain(Said(pan, "\"steady\"").Found, f => f.Contains("only in part"));

        var hard = await Film(dir, "hard.mp4", i => ClipSteadyTests.Shaken(i / 30.0, 4));
        var (part, _) = Said(hard, """{ "steady": true, "crop": 0.06 }""");
        Assert.Matches("is steadied only in part from [0-9.]+ to [0-9.]+ s: all of it would cut off [0-9.]+% of the picture \\(\"crop\": 0\\.[0-9]+ allows it\\)", Assert.Single(part));
        // What it says to write is enough.
        string crop = System.Text.RegularExpressions.Regex.Match(part[0], "\"crop\": (0\\.[0-9]+)").Groups[1].Value;
        Assert.DoesNotContain(Said(hard, $$"""{ "steady": true, "crop": {{crop}} }""").Found, f => f.Contains("only in part"));
    }

    [Fact]
    public async Task Something_that_is_lost_and_what_is_made_up_are_named_with_the_box_to_write()
    {
        using var dir = new TempDir();
        // A van stands still for a while behind something that comes between, and then is somewhere else.
        static (double X, double Y) Van(int i) => i < 16 ? (150 + 4 * i, 270) : i < 32 ? (-400, 270) : (330 + 4 * (i - 32), 270);
        var film = await Film(dir, "van.mp4", _ => Shift.Of(0.02, 0.01, 0, 1), 2, (px, i) => PaintOutTests.Van(px, W, H, Van(i).X, Van(i).Y, 90));
        var (found, done) = Said(film, """{ "remove": [0.15, 0.62, 0.17, 0.25] }""");
        Assert.Contains(found, f => f.Contains("is not found again from") && f.Contains("\"also\": [{ \"at\": ") && f.Contains("\"box\": ["));
        Assert.Contains("one thing painted out", done);

        // One that never moves away from what it hides.
        var sign = await Film(dir, "sign.mp4", _ => Shift.Of(0.02, 0.01, 0, 1), 2, (px, _) => PaintOutTests.Sign(px, W, H, 200, 190, 60));
        var (made, _) = Said(sign, """{ "remove": { "box": [0.25, 0.43, 0.13, 0.55] } }""");
        Assert.Contains("is never seen from 0 to 1.6 s: there it is filled in from what is round it", Assert.Single(made));
    }

    [Fact]
    public async Task A_clip_without_a_sky_is_said_and_where_to_say_it_is()
    {
        using var dir = new TempDir();
        // Looking down at the street: houses up to the top edge.
        var film = await Film(dir, "street.mp4", _ => Shift.Of(-0.03, -0.32, 0, 1.25));
        var (found, _) = Said(film, """{ "sky": ["#1E3A8A", "#FDBA74"] }""");
        Assert.Matches("sky was found in \"street.mp4\"|the sky of \"street.mp4\" is doubtful", Assert.Single(found));
        Assert.Contains("\"keep\": [[0.5, 0.1]]", found[0]);
        var fair = await Film(dir, "fair.mp4", _ => Shift.Of(0.02, 0.01, 0, 1));
        var (none, done) = Said(fair, """{ "sky": ["#1E3A8A", "#FDBA74"] }""");
        Assert.Empty(none);
        Assert.Matches("\"fair.mp4\": a new sky on 2[0-9]% of the picture$", done);
    }

    [Fact]
    public async Task Lines_that_are_not_straight_are_told()
    {
        using var dir = new TempDir();
        var seen = Shift.Of(0.02, -0.01, 0.01, 1);
        var film = await Film(dir, "wide.mp4", _ => seen);
        double[] Place(double x, double y) { var (u, v) = DrawnTown.Seen(Half.Then(seen), x, y, W, H); return new[] { u / W, v / H }; }
        static string Text(double[][] line) => "[" + string.Join(", ", line.Select(p => FormattableString.Invariant($"[{p[0]:0.000}, {p[1]:0.000}]"))) + "]";
        // The lens is straight, and so is where the pavement begins.
        var (hardly, _) = Said(film, $$"""{ "lens": { "lines": [{{Text(new[] { Place(620, 1011), Place(1150, 1011), Place(1770, 1011) })}}] } }""");
        Assert.Contains("are hardly bent", Assert.Single(hardly));
        // Places that belong to different things: up over a roof and down again, and one that goes the other way.
        var (off, _) = Said(film, """{ "lens": { "lines": [[[0.1, 0.5], [0.5, 0.3], [0.9, 0.5]], [[0.1, 0.55], [0.5, 0.75], [0.9, 0.55]], [[0.1, 0.8], [0.3, 0.95], [0.6, 0.7], [0.9, 0.95]]] } }""");
        Assert.True(off.Length == 1 && (off[0].Contains("do not get straight") || off[0].Contains("more than can be put right")), string.Join(" | ", off));
    }

    [Fact]
    public async Task Clips_in_letters_and_the_signer_are_put_right_too()
    {
        using var dir = new TempDir();
        var film = await Film(dir, "walk.mp4", i => ClipSteadyTests.Shaken(i / 30.0));
        string named = film.Replace('\\', '/');
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30, "titleFill": { "clip": "{{named}}", "repair": "steady" } },
              "signer": { "clip": "{{named}}", "repair": "stand clean" },
              "scenes": [ { "kind": "card", "title": "WALK", "seconds": 1.5 },
              { "kind": "card", "title": "-", "seconds": 1.5, "elements": [ { "type": "text", "text": "TOWN", "textFill": { "clip": "{{named}}", "repair": { "steady": 0.8, "clean": 0.3 } } } ] } ] }
            """);
        Assert.Empty(c.Validate());
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(0.8, again.Scenes[1].Elements![0].TextFill!.Repair!.Steady!.Value);
        Assert.True(again.Canvas.TitleFill!.Repair!.Steady!.Usual && again.Signer!.Repair!.Steady!.Stand);
        var t = new CompositionTimeline(c);
        var (found, done) = ClipNotes.Find(t, default);
        output.WriteLine(done);
        Assert.Empty(found);
        Assert.Equal(3, done.Split("; \"").Length);
        Assert.Contains("\"walk.mp4\": held still, grain cleaned", done);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        foreach (int f in new[] { 20, 40, 70 }) { var both = await r.BothAsync(f); Assert.Equal(both.Described, both.Drawn); }
        // A picture is not a clip.
        c.Canvas.TitleFill = new TextFill { Image = "sea.png", Repair = new ClipRepair { Steady = true } };
        Assert.Contains(c.Validate(), p => p.Contains("\"canvas.titleFill.repair\" is for a \"clip\""));
    }

    [Fact]
    public async Task What_is_tied_to_something_in_a_clip_stays_on_it_when_the_clip_is_steadied()
    {
        using var dir = new TempDir();
        var film = await Film(dir, "walk.mp4", i => ClipSteadyTests.Shaken(i / 30.0, 2), 2, (px, i) =>
        {
            var (x, y) = DrawnTown.Seen(Half.Then(ClipSteadyTests.Shaken(i / 30.0, 2)), 1130, 980, W, H);
            PaintOutTests.Van(px, W, H, x, y, 60);
        });
        var (sx, sy) = DrawnTown.Seen(Half.Then(ClipSteadyTests.Shaken(0, 2)), 1130, 980, W, H);
        var c = VideoComposition.FromJson(FormattableString.Invariant($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30 }, "scenes": [ { "kind": "card", "title": "-", "seconds": 1.6, "elements": [
              { "id": "walk", "type": "image", "clip": "{{film.Replace('\\', '/')}}", "style": "full", "repair": "stand", "enter": "none" },
              { "id": "mark", "type": "shape", "shape": "circle", "x": 0, "y": 0, "width": 0.03, "color": "#FF00FF", "enter": "none", "track": { "on": "walk", "x": {{sx / W:0.0000}}, "y": {{sy / H:0.0000}}, "size": 0.08 } } ] } ] }
            """));
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var way = new List<(double X, double Y)>();
        for (int f = 4; f < 44; f += 2)
        {
            var px = (await r.RenderAsync(f)).ToArray();
            double n = 0, x = 0, y = 0;
            for (int i = 0; i < W * H; i++) if (px[i * 4] > 200 && px[i * 4 + 2] > 200 && px[i * 4 + 1] < 90) { n++; x += i % W; y += i / W; }
            Assert.True(n > 60, $"{f}: {n}");
            way.Add((x / n, y / n));
        }
        // The picture stands still now, so what is on the van stands still too.
        double wide = way.Max(p => p.X) - way.Min(p => p.X), high = way.Max(p => p.Y) - way.Min(p => p.Y);
        var raw = Enumerable.Range(4, 40).Select(i => DrawnTown.Seen(Half.Then(ClipSteadyTests.Shaken(i / 30.0, 2)), 1130, 980, W, H)).ToArray();
        output.WriteLine($"the mark moves within {wide:0.0} × {high:0.0} pixels; in the clip as filmed its place moves within {raw.Max(p => p.X) - raw.Min(p => p.X):0.0} × {raw.Max(p => p.Y) - raw.Min(p => p.Y):0.0}");
        Assert.True(wide < 2.5 && high < 2.5, $"{wide} {high}");
    }
}
