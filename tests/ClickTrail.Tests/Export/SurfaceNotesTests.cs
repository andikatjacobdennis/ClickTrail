using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;
using Camera = ClickTrail.Tests.Export.DrawnSign.Camera;

namespace ClickTrail.Tests.Export;

/// <summary>What a check says about things that lie on a surface in a clip, before the video is rendered.</summary>
public sealed class SurfaceNotesTests(ITestOutputHelper output)
{
    private const int W = 640, H = 360, N = 60;
    private static Camera Walk(int i) => new(-0.2 + 0.006 * i, 0, 0.004 * i, -3 + 0.1 * i, 0, 0);

    private static Task<string> Film(TempDir dir, DrawnSign sign, Func<int, Camera> camera, Func<int, Action<byte[]>?>? before = null) =>
        DrawnFilms.SaveAsync(Path.Combine(dir.Path, "shop.mp4"), W, H, 30, N, i => sign.Look(camera(i), W, H, noise: 2, seed: i + 1, before: before?.Invoke(i)));

    private static string Marked(DrawnSign sign, Camera camera) =>
        "[" + string.Join(", ", sign.Corners(camera, W, H).Select(c => FormattableString.Invariant($"[{c.X / W:0.0000}, {c.Y / H:0.0000}]"))) + "]";

    private (string[] Found, string Done) Said(string film, string corners, string thing)
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 1280, "height": 720, "fps": 30 }, "scenes": [ { "kind": "card", "title": "-", "seconds": 1 },
              { "kind": "card", "title": "-", "seconds": 2, "elements": [ { "id": "shop", "type": "image", "clip": "{{film.Replace('\\', '/')}}", "style": "full" },
                { {{thing}}, "track": { "on": "shop", "corners": {{corners}} } } ] } ] }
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

    [Fact]
    public async Task What_is_followed_all_the_time_needs_no_word()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 14);
        var (found, done) = Said(await Film(dir, sign, Walk), Marked(sign, Walk(0)), "\"type\": \"text\", \"text\": \"Open\"");
        Assert.Empty(found);
        Assert.Contains("lies on a surface in \"shop.mp4\", followed all the time it shows", done);
    }

    [Fact]
    public async Task Where_it_is_lost_is_said_with_the_second_and_the_place()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 14);
        // From picture 18 to 38 somebody stands before all of it.
        var film = await Film(dir, sign, Walk, i => i is >= 18 and < 39 ? DrawnSign.Passing(W, H, 0.02, 0.99) : null);
        var (found, done) = Said(film, Marked(sign, Walk(0)), "\"id\": \"open\", \"type\": \"text\", \"text\": \"Open\"");
        var one = Assert.Single(found);
        Assert.Matches("the surface that \"open\" lies on is lost from 0\\.[56][0-9]* to 1\\.[23][0-9]* s of \"shop.mp4\"", one);
        Assert.Contains("something passes in front", one);
        Assert.Contains("\"until\"", one);
        Assert.Contains("seen and followed for", done);
    }

    [Fact]
    public async Task What_is_outside_most_of_the_time_and_what_cannot_be_read_is_said()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 14);
        var away = await Film(dir, sign, i => new(0, 0, 0, 2.6 * i, 0, 0));
        Assert.Contains(Said(away, Marked(sign, new(0, 0, 0, 0, 0, 0)), "\"type\": \"text\", \"text\": \"Open\"").Found, f => f.Contains("outside the picture"));
        var small = await Film(dir, sign, i => new(0.001 * i, 0, -9.5, 0, 0, 0));
        var found = Said(small, Marked(sign, new(0, 0, -9.5, 0, 0, 0)), "\"type\": \"text\", \"text\": \"Fresh bread, rolls and cakes every morning from seven, also on Sundays, and coffee to take away until eight in the evening\"").Found;
        Assert.Contains(found, f => f.Contains("pixels high") && f.Contains("fewer words"));
    }

    [Fact]
    public async Task A_plain_place_is_held_by_what_is_round_it_and_that_is_said()
    {
        using var dir = new TempDir();
        var wall = new DrawnSign(width: 3.4, height: 2.2, turn: 10, z: 4, face: (u, v) => Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v)) < 0.06 ? (90, 70, 60) : (206, 200, 190));
        var corners = wall.Corners(Walk(0), W, H);
        var on = Plane.Of(new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }, corners)!.Value;
        // The bare middle of a wall that has only a dark rim.
        string middle = "[" + string.Join(", ", new[] { (0.3, 0.3), (0.7, 0.3), (0.7, 0.7), (0.3, 0.7) }.Select(q => on.At(q.Item1, q.Item2)).Select(p => FormattableString.Invariant($"[{p.X / W:0.0000}, {p.Y / H:0.0000}]"))) + "]";
        Assert.Contains(Said(await Film(dir, wall, Walk), middle, "\"type\": \"text\", \"text\": \"Open\"").Found, f => f.Contains("too plain to be followed"));
    }
}
