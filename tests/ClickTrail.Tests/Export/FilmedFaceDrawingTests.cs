using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Drawn characters that do what a film of a (drawn) face shows, and what the check says about such films.</summary>
public sealed class FilmedFaceDrawingTests(ITestOutputHelper output)
{
    private const int W = 480, H = 360, N = 96;

    private static DrawnFace Speaks(int i) => DrawnHead.Speaking(i / 30.0 + 0.4, W, H, 58);

    private static Task<string> FilmAsync(TempDir dir, Func<int, DrawnFace?>? face = null, int person = 0, Action<byte[], int>? over = null)
    {
        var room = DrawnHead.Room(W, H);
        return DrawnFilms.SaveAsync(Path.Combine(dir.Path, "me.mp4"), W, H, 30, N, i =>
        {
            var px = DrawnHead.Picture(room, W, H, DrawnPerson.All[person], face is null ? Speaks(i) : face(i), 2, i + 1, 0.87);
            over?.Invoke(px, i);
            return px;
        });
    }

    private static VideoComposition Stage(string face, string more = "", double seconds = 2) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30, "captions": false, "progressBar": false }, "scenes": [ { "kind": "stage", "seconds": {{FormattableString.Invariant($"{seconds}")}}, "stage": {
          "characters": { "maya": { "rig": "sample:grown", "x": 0.5, "size": 0.9{{more}}{{(face.Length > 0 ? $", \"face\": {face}" : "")}} } }, "steps": [ { "at": 0.3, "who": "maya", "do": "nod" } ] } } ] }
        """);

    private static VideoComposition Presenter(string face) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30, "captions": false, "progressBar": false }, "presenter": { "style": "mascot", "onCards": true, "size": 0.6{{(face.Length > 0 ? $", \"face\": {face}" : "")}} },
          "scenes": [ { "kind": "card", "title": "-", "seconds": 2 } ] }
        """);

    private static CompositionRenderer Renderer(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        return new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
    }

    private static string Json(string film) => $"\"{film.Replace('\\', '/')}\"";

    /// <summary>How many pixels differ between two pictures.</summary>
    private static int Apart(byte[] a, byte[] b) { int n = 0; for (int o = 0; o < a.Length; o += 4) if (Math.Abs(a[o] - b[o]) + Math.Abs(a[o + 1] - b[o + 1]) + Math.Abs(a[o + 2] - b[o + 2]) > 40) n++; return n; }

    [Theory]
    [InlineData(", \"view\": \"front\"")]
    [InlineData(", \"view\": \"three-quarter\"")]
    [InlineData(", \"view\": \"side\", \"left\": true")]
    [InlineData(", \"rig\": \"sample:kid\"")]
    [InlineData(", \"rig\": \"sample:pal\"")]
    [InlineData(null)]
    public async Task A_character_moves_as_the_face_in_the_film(string? more)
    {
        using var dir = new TempDir();
        string film = Json(await FilmAsync(dir));
        if (more?.Contains("rig") == true) more = more.Replace(", \"rig\"", ", \"holding\": null, \"rig\"");
        VideoComposition Of(string face) => more is null ? Presenter(face) : more.Contains("rig") ? VideoComposition.FromJson(Stage(face).ToJson().Replace("sample:grown", more.Contains("kid") ? "sample:kid" : "sample:pal")) : Stage(face, more);
        using var with = Renderer(Of(film));
        using var without = Renderer(Of(""));
        byte[]? last = null;
        foreach (int i in new[] { 6, 20, 33, 47, 55 })
        {
            // The 3D presenter's picture has the time in its name: each of its frames is a new one, with a film or without.
            if (more is not null)
            {
                var (described, drawn) = await with.BothAsync(i);
                Assert.Equal(described, drawn);
            }
            var (px, plain) = (await with.RenderAsync(i), await without.RenderAsync(i));
            int moved = Apart(px, plain), since = last is null ? -1 : Apart(px, last);
            output.WriteLine($"picture {i}: {moved} pixels are not as without the film, {since} not as in the one before");
            if (more is null && i < 15) continue;
            Assert.True(moved > 60, $"picture {i}: {moved}");
            if (last is not null) Assert.True(since > 60, $"picture {i}: {since}");
            last = px;
        }
    }

    [Fact]
    public async Task A_strength_of_nothing_changes_nothing_and_only_what_is_named_follows()
    {
        using var dir = new TempDir();
        string film = Json(await FilmAsync(dir));
        using var plain = Renderer(Stage(""));
        using var all = Renderer(Stage(film));
        using var mouth = Renderer(Stage($"{{ \"clip\": {film}, \"only\": [\"mouth\"] }}"));
        int most = 0, least = int.MaxValue;
        foreach (int i in new[] { 8, 22, 36, 50 })
        {
            var (was, now, some) = (await plain.RenderAsync(i), await all.RenderAsync(i), await mouth.RenderAsync(i));
            (most, least) = (Math.Max(most, Apart(was, some)), Math.Min(least, Apart(was, now)));
            Assert.True(Apart(was, some) < Apart(was, now));
        }
        output.WriteLine($"only the mouth: {most} pixels at most; everything: {least} at least");
    }

    private (string[] Found, string Done) Said(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        var check = new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).Checked(c, measure: false);
        Assert.Empty(check.Problems);
        var one = check.Sections.Single(s => s.Name == "Filmed clips");
        string done = one.Found.Count == 0 ? one.None : check.Sections.SingleOrDefault(s => s.Name == "What is done to them")?.None ?? "";
        foreach (var n in one.Found) output.WriteLine($"{n.At:0.00}: {n.Text}");
        output.WriteLine("— " + done);
        return (one.Found.Select(n => n.Text).ToArray(), done);
    }

    [Fact]
    public async Task What_follows_a_film_is_said_for_a_character_and_for_the_presenter()
    {
        using var dir = new TempDir();
        string film = Json(await FilmAsync(dir));
        var (found, done) = Said(Stage(film));
        Assert.Empty(found);
        Assert.Matches("^the face of \"maya\" follows \"me.mp4\" for [23][0-9.]* s$", done);
        (found, done) = Said(Presenter(film));
        Assert.Empty(found);
        Assert.StartsWith("the presenter's face follows \"me.mp4\" for ", done);
        // It begins later in the scene, and the film is used from its second second on: it is over before the scene ends.
        (found, done) = Said(Stage($"{{ \"clip\": {film}, \"from\": 1, \"start\": 0.2 }}", seconds: 4));
        Assert.Contains("ends 2.4 s into the scene; from there on \"maya\" moves as without it", Assert.Single(found));
        (found, _) = Said(Stage($"{{ \"clip\": {film}, \"from\": 7 }}"));
        Assert.Contains("is 3.2 s long, so nothing of it is left at \"from\": 7", Assert.Single(found));
        Assert.StartsWith("Scene 1: the face of \"maya\": ", found[0]);
    }

    [Fact]
    public async Task A_film_without_a_face_and_one_where_it_is_covered_are_told_with_what_to_do()
    {
        using var dir = new TempDir();
        string empty = Json(await FilmAsync(dir, _ => null));
        var one = Assert.Single(Said(Stage(empty)).Found);
        Assert.Contains("does not follow \"me.mp4\": no face was found in it", one);
        Assert.Contains("\"box\"", one);
        // Drawn all the same, as without the film.
        using (var with = Renderer(Stage(empty)))
        using (var without = Renderer(Stage(""))) Assert.Equal(await without.RenderAsync(20), await with.RenderAsync(20));
        // From picture 20 to 43 a hand is held before the camera.
        using var other = new TempDir();
        string covered = Json(await FilmAsync(other, over: (px, i) => { if (i is >= 20 and < 44) for (int o = 0; o < px.Length; o += 4) (px[o], px[o + 1], px[o + 2]) = (70, 90, 130); }));
        var (found, done) = Said(Stage(covered));
        Assert.Matches("in \"me.mp4\" the face is not seen from 0\\.[567] to 1\\.[456] s\\. There \"maya\" moves as without it", Assert.Single(found));
        Assert.Matches("follows \"me.mp4\" for [12][0-9.]* s", done);
    }

    [Fact]
    public async Task A_face_is_followed_from_a_box_when_the_author_marks_it()
    {
        using var dir = new TempDir();
        string film = await FilmAsync(dir, person: 2);
        var f = Speaks(24);
        // From the hairline to the chin and from ear to ear.
        double wide = f.Size * 2.3, high = f.Size * 2.9;
        var set = new FaceFilm { Clip = film, At = 24 / 30.0, Box = new[] { (f.X - wide / 2) / W, (f.Y - high * 0.4) / H, wide / W, high / H } };
        using var frames = new ClipFrames();
        var facts = frames.Facts(film)!.Value;
        var way = FaceTracker.Of(film, "box " + Guid.NewGuid(), set, 0, facts.Seconds, facts)!;
        Assert.Null(way.Trouble);
        Assert.Empty(way.Unseen(0, N - 1));
        double Turn(int i) => way.At(i).Turn;
        var usual = Enumerable.Range(0, N).Select(i => Speaks(i).Turn - Turn(i)).OrderBy(x => x).ElementAt(N / 2);
        double off = Enumerable.Range(0, N).Average(i => Math.Abs(Speaks(i).Turn - Turn(i) - usual));
        output.WriteLine($"turned {off:0.00} degrees off on average");
        Assert.InRange(off, 0, 4);
        // A box beside the face finds nothing, and says so.
        var beside = FaceTracker.Of(film, "box " + Guid.NewGuid(), new FaceFilm { Clip = film, At = 0.8, Box = new[] { 0.02, 0.05, 0.12, 0.2 } }, 0, facts.Seconds, facts)!;
        Assert.Contains("no eyes were found in the box", beside.Trouble);
    }
}
