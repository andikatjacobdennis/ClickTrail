using ClickTrail.Core.Recording;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Somebody before a camera is followed while the camera films: drawn people, so that it is known what they really did.</summary>
public sealed class LiveFaceTests(ITestOutputHelper output)
{
    private const int W = 640, H = 480;
    private static readonly byte[] Room = DrawnHead.Room(W, H);

    /// <summary>The pictures of a camera: how light each dot is, and nothing said about the colours.</summary>
    private static byte[][] Pictures(double seconds, int rate, Func<double, (DrawnPerson Who, DrawnFace Face)?> before, Func<double, bool>? covered = null)
    {
        var all = new byte[(int)(seconds * rate)][];
        Parallel.For(0, all.Length, i =>
        {
            double t = i / (double)rate;
            var who = before(t);
            var px = DrawnHead.Picture(Room, W, H, who?.Who ?? DrawnPerson.All[0], who?.Face, 2.5, i + 1);
            if (covered?.Invoke(t) == true)
                for (int y = 60; y < 360; y++) for (int x = 180; x < 460; x++) { int o = (y * W + x) * 4; (px[o], px[o + 1], px[o + 2]) = ((byte)(96 + x % 7), (byte)(120 + y % 5), (byte)(168 + (x + y) % 6)); }
            var light = new byte[W * H * 3 / 2];
            for (int p = 0, o = 0; p < W * H; p++, o += 4) light[p] = (byte)(px[o] * 0.114 + px[o + 1] * 0.587 + px[o + 2] * 0.299 + 0.5);
            all[i] = light;
        });
        return all;
    }

    private static float[] Light(byte[] picture) { var made = new float[W * H]; for (int i = 0; i < made.Length; i++) made[i] = picture[i]; return made; }

    /// <summary>Looks into the camera, still, and then speaks and looks about more and more.</summary>
    private static DrawnFace Speaks(double t, double still, double size = 74, double lively = 1) =>
        t < still ? DrawnHead.Speaking(t * 0.5, W, H, size, 0.12) with { EyeL = 1, EyeR = 1, BrowL = 0, BrowR = 0, Mouth = 0 } : DrawnHead.Speaking(t - still, W, H, size, lively * Math.Clamp((t - still) / 0.6, 0.12, 1));

    private static double Together(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++) { ab += (a[i] - ma) * (b[i] - mb); aa += (a[i] - ma) * (a[i] - ma); bb += (b[i] - mb) * (b[i] - mb); }
        return ab / Math.Sqrt(Math.Max(1e-12, aa * bb));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Somebody_who_speaks_is_followed_picture_by_picture(int person)
    {
        const int rate = 20;
        const double still = 1.7;
        var who = DrawnPerson.All[person];
        var pictures = Pictures(still + 4.5, rate, t => (who, Speaks(t, still)));
        var face = new LiveFace();
        var (moves, states) = (new FaceMove[pictures.Length], new LiveFaceState[pictures.Length]);
        for (int i = 0; i < pictures.Length; i++) (moves[i], states[i]) = (face.Next(Light(pictures[i]), W, H, i / (double)rate), face.State);

        // Learnt within the time that the person sits still, and never lost from there on.
        int first = Array.IndexOf(states, LiveFaceState.Following);
        Assert.InRange(first / (double)rate, LiveFace.Learn, still + 0.1);
        Assert.All(states[..first], s => Assert.True(s is LiveFaceState.Looking or LiveFaceState.Learning, s.ToString()));
        Assert.All(states[first..], s => Assert.Equal(LiveFaceState.Following, s));
        Assert.NotNull(face.Head);

        int from = first + rate / 2;
        var real = Enumerable.Range(from, pictures.Length - from).Select(i => Speaks(i / (double)rate, still)).ToArray();
        var seen = moves[from..];
        Assert.All(seen, m => Assert.Equal(1, m.Seen));
        // How well it rises and falls with what was done; at most two pictures late.
        double Goes(string name, Func<DrawnFace, double> did, Func<FaceMove, double> says)
        {
            var (a, b) = (real.Select(did).ToArray(), seen.Select(says).ToArray());
            double best = Enumerable.Range(0, 3).Max(late => Together(a[..(a.Length - late)], b[late..]));
            output.WriteLine($"{who.Name}, {name}: {best:0.000}");
            return best;
        }
        double turn = Goes("turn", r => r.Turn, m => m.Turn), nod = Goes("nod", r => r.Nod, m => m.Nod), tilt = Goes("tilt", r => r.Tilt, m => m.Tilt), mouth = Goes("mouth", r => r.Mouth, m => m.Mouth);
        Assert.True(turn > 0.95 && nod > 0.8 && tilt > 0.9 && mouth > 0.5, $"turn {turn:0.00}, nod {nod:0.00}, tilt {tilt:0.00}, mouth {mouth:0.00}");
        // It turns to the side that the person turned to, and about as far.
        double off = real.Zip(seen, (r, m) => Math.Abs(r.Turn - m.Turn)).Average();
        Assert.True(off < 7, $"{off:0.0} degrees off");
        // The eyes shut for a blink, and only then.
        for (int i = 1; i < real.Length - 4; i++)
            if (real[i].EyeL < 0.2 && real[i - 1].EyeL >= 0.2) Assert.Contains(seen[Math.Max(0, i - 1)..(i + 4)], m => m.EyeL < 0.35 && m.EyeR < 0.35);
        int wrong = Enumerable.Range(4, real.Length - 6).Count(i => seen[i].EyeL < 0.35 && real[(i - 4)..(i + 2)].All(r => r.EyeL > 0.8));
        Assert.True(wrong <= 1, $"{wrong} pictures with eyes shut that were open");
    }

    /// <summary>When it changed what it does, and to what.</summary>
    private static List<(double At, LiveFaceState State, FaceMove Move)> Said(byte[][] pictures, int rate, LiveFace face)
    {
        var said = new List<(double, LiveFaceState, FaceMove)>();
        LiveFaceState? was = null;
        for (int i = 0; i < pictures.Length; i++)
        {
            var move = face.Next(Light(pictures[i]), W, H, i / (double)rate);
            if (face.State != was) said.Add((i / (double)rate, face.State, move));
            was = face.State;
        }
        return said;
    }

    [Fact]
    public void An_empty_room_has_no_face_and_somebody_who_comes_later_is_learnt_then()
    {
        const int rate = 12;
        var face = new LiveFace();
        var said = Said(Pictures(4, rate, t => t < 1.5 ? null : (DrawnPerson.All[0], Speaks(t, 9))), rate, face);
        output.WriteLine(string.Join(", ", said.Select(s => $"{s.At:0.0} s {s.State}")));
        Assert.Equal(new[] { LiveFaceState.Looking, LiveFaceState.Learning, LiveFaceState.Following }, said.Select(s => s.State));
        Assert.InRange(said[1].At, 1.5, 1.8);
        Assert.InRange(said[2].At, 3, 3.4);
        // Until then nothing moves.
        Assert.All(said, s => Assert.Equal(0, s.Move.Seen, 6));
    }

    [Fact]
    public void A_covered_face_is_lost_softly_and_found_again()
    {
        const int rate = 15;
        var pictures = Pictures(4.5, rate, t => (DrawnPerson.All[3], Speaks(t, 1.7, lively: 0.4)), t => t is >= 2.6 and < 3.6);
        var face = new LiveFace();
        var moves = new List<FaceMove>();
        var states = new List<LiveFaceState>();
        for (int i = 0; i < pictures.Length; i++) { moves.Add(face.Next(Light(pictures[i]), W, H, i / (double)rate)); states.Add(face.State); }
        int At(double t) => (int)(t * rate);
        Assert.Equal(LiveFaceState.Following, states[At(2.5)]);
        Assert.Equal(LiveFaceState.Lost, states[At(3.4)]);
        Assert.Equal((0, 1, 0), (moves[At(3.4)].Seen, moves[At(3.4)].EyeL, moves[At(3.4)].Mouth));
        Assert.Equal((LiveFaceState.Following, 1), (states[At(4.4)], moves[At(4.4)].Seen));
        // It does not jump from one to the other.
        for (int i = At(2.6); i < At(4.4); i++) Assert.True(Math.Abs(moves[i].Seen - moves[i - 1].Seen) < 0.35, $"{moves[i - 1].Seen} {moves[i].Seen}");
    }

    [Fact]
    public void A_small_face_asks_for_larger_pictures()
    {
        const int rate = 10;
        var far = Pictures(1, rate, t => (DrawnPerson.All[0], Speaks(t, 9, size: 34)));
        var face = new LiveFace();
        Said(far, rate, face);
        Assert.InRange(face.Wide, 800, 1280);
        var near = new LiveFace();
        Said(Pictures(1, rate, t => (DrawnPerson.All[0], Speaks(t, 9))), rate, near);
        Assert.Equal((640, LiveFaceState.Learning), (near.Wide, near.State));
        // What it knows is forgotten when it is told to, or when the pictures become others.
        near.StartOver();
        Assert.Equal((LiveFaceState.Looking, null), (near.State, near.Head));
        near.Next(Light(far[0]), W, H, 2);
        Assert.Equal(0, near.Next(new float[320 * 240], 320, 240, 2.1).Seen);
        Assert.Equal(LiveFaceState.Looking, near.State);
    }

    // ------------------------------------------------------------------ the camera

    /// <summary>A camera that gives the pictures a test has for it.</summary>
    private sealed class MadeUpCamera : ILiveCamera, IDisposable
    {
        public Action<CameraPicture>? Seen;
        public bool IsDisposed, IsClosed;
        public Task<IReadOnlyList<string>> CamerasAsync() => Task.FromResult<IReadOnlyList<string>>(new[] { "Front" });
        public Task<string> OpenAsync(string? name, VideoResolution size, Action<CameraPicture> seen, Action<Exception> failed) { Seen = seen; return Task.FromResult(name ?? "Front"); }
        public void Film(string path, TrackClock clock) { }
        public Task<(double Start, double Seconds)?> CutAsync(double seconds) => Task.FromResult<(double Start, double Seconds)?>((0.1, seconds));
        public Task CloseAsync() { IsClosed = true; return Task.CompletedTask; }
        public void Dispose() => IsDisposed = true;
        public void Give(byte[] pixels, double at, int w = W, int h = H) => Seen!(new CameraPicture(pixels, w, h, (long)(at * System.Diagnostics.Stopwatch.Frequency)));
    }

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        for (var end = DateTime.UtcNow.AddSeconds(60); !done(); await Task.Delay(5)) if (DateTime.UtcNow > end) throw new TimeoutException("Waited in vain for " + what);
    }

    [Fact]
    public async Task The_camera_says_what_the_newest_picture_shows()
    {
        var made = new MadeUpCamera();
        using var camera = new FaceCamera(made);
        var sights = new List<FaceSight>();
        Assert.Equal("Front", await camera.OpenAsync(null, s => { lock (sights) sights.Add(s); }, _ => { }));
        int Count() { lock (sights) return sights.Count; }
        // Far more at once than can be looked at: what lies in between is left out, and the last one is not.
        var empty = Pictures(0.1, 10, _ => null)[0];
        for (int i = 1; i <= 60; i++) made.Give(empty, i / 100.0);
        await UntilAsync(() => { lock (sights) return sights.Count > 0 && Math.Abs(TrackClock.Seconds(sights[^1].Picture.At) - 0.6) < 1e-6; }, "the last picture");
        Assert.InRange(Count(), 1, 59);
        Assert.Equal(sights.OrderBy(s => s.Picture.At), sights);
        Assert.All(sights, s => Assert.Equal((LiveFaceState.Looking, null, 0.0), (s.State, s.Head, s.Move.Seen)));

        // One that is broken is only left out.
        int before = Count();
        made.Give(new byte[10], 1);
        await UntilAsync(() => Count() == before + 1, "the broken picture");
        Assert.Equal((LiveFaceState.Looking, FaceMove.None), (sights[^1].State, sights[^1].Move));

        // Somebody comes, one picture after the other: found, learnt and followed. Then learnt again.
        var pictures = Pictures(2.2, 12, t => (DrawnPerson.All[0], Speaks(t, 9)));
        async Task GiveAll(double from)
        {
            for (int i = 0; i < pictures.Length; i++) { int was = Count(); made.Give(pictures[i], from + i / 12.0); await UntilAsync(() => Count() > was, "a picture"); }
        }
        await GiveAll(2);
        Assert.Equal(LiveFaceState.Following, sights[^1].State);
        var head = sights[^1].Head!.Value;
        var real = Speaks((pictures.Length - 1) / 12.0, 9);
        Assert.InRange(head.X, real.X / W - 0.05, real.X / W + 0.05);
        Assert.InRange(head.Y, real.Y / H - 0.08, real.Y / H + 0.12);
        Assert.InRange(head.Width, 2 * real.Size / W, 3 * real.Size / W);
        camera.StartOver();
        int now = Count();
        await GiveAll(5);
        Assert.Equal((LiveFaceState.Learning, LiveFaceState.Following), (sights[now].State, sights[^1].State));

        // Closed: nothing is said any more, whatever still comes.
        await camera.CloseAsync();
        int last = Count();
        made.Give(empty, 9);
        await Task.Delay(60);
        Assert.Equal((last, true, false), (Count(), made.IsClosed, made.IsDisposed));
        camera.Dispose();
        camera.Dispose();
        made.Give(empty, 9.1);
        Assert.True(made.IsDisposed);
    }

    [Theory]
    [InlineData(1280, 720, 640)]
    [InlineData(37, 23, 10)]
    [InlineData(100, 50, 99)]
    public void A_picture_is_made_smaller_by_the_middle_of_all_that_lies_in_each_dot(int w, int h, int wide)
    {
        var random = new Random(5);
        var pixels = new byte[w * h * 3 / 2 + 2];
        random.NextBytes(pixels);
        var (light, width, height) = FaceCamera.Lights(new CameraPicture(pixels, w, h, 0), wide);
        Assert.Equal((wide, (int)Math.Round(h * (double)wide / w)), (width, height));
        double across = w / (double)width, down = h / (double)height;
        foreach (var (x, y) in new[] { (0, 0), (width - 1, height - 1), (width / 2, height / 3), (width / 3, height - 1) })
        {
            double sum = 0;
            for (int r = 0; r < h; r++) for (int c = 0; c < w; c++)
                sum += pixels[r * w + c] * Math.Max(0, Math.Min(c + 1, (x + 1) * across) - Math.Max(c, x * across)) * Math.Max(0, Math.Min(r + 1, (y + 1) * down) - Math.Max(r, y * down));
            Assert.Equal(sum / (across * down), light[y * width + x], 0.02);
        }
        // One that is small enough stays as it is.
        var (same, sw, sh) = FaceCamera.Lights(new CameraPicture(pixels, w, h, 0), w);
        Assert.Equal((w, h, (float)pixels[w + 1]), (sw, sh, same[w + 1]));
    }

    // ------------------------------------------------------------------ in the picture of the video

    private static VideoComposition Video(bool presenter, string face) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "canvas": { "width": 480, "height": 270, "fps": 30, "captions": false, "progressBar": false }{{(presenter ? $", \"presenter\": {{ \"style\": \"mascot\", \"onCards\": true, \"size\": 0.6{face} }}" : "")}},
          "scenes": [ {{(presenter ? "{ \"kind\": \"card\", \"title\": \"-\", \"seconds\": 2 }" : $"{{ \"kind\": \"stage\", \"seconds\": 2, \"stage\": {{ \"characters\": {{ \"maya\": {{ \"rig\": \"sample:grown\", \"x\": 0.5, \"size\": 0.9{face} }} }}, \"steps\": [ {{ \"at\": 0.3, \"who\": \"maya\", \"do\": \"nod\" }} ] }} }}")}} ] }
        """);

    private static IVideoPreview Preview(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        return new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }.Preview(c, null, new Dictionary<int, string>(), null, default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_the_preview_shows_of_a_film_is_what_the_video_shows(bool presenter)
    {
        using var dir = new TempDir();
        const int w = 480, h = 360;
        var room = DrawnHead.Room(w, h);
        string film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "me.mp4"), w, h, 30, 72, i => DrawnHead.Picture(room, w, h, DrawnPerson.All[0], DrawnHead.Speaking(i / 30.0 + 0.4, w, h, 58), 2, i + 1));
        using var camera = new FaceCamera(new MadeUpCamera());
        var read = await camera.ReadAsync(new FaceFilm { Clip = film, From = 0.2 }, 2);
        Assert.Null(read.Trouble);
        using var plain = Preview(Video(presenter, ""));
        using var live = Preview(Video(presenter, ""));
        using var filmed = Preview(Video(presenter, $", \"face\": {{ \"clip\": \"{film.Replace('\\', '/')}\", \"from\": 0.2 }}"));
        static int Apart(byte[] a, byte[] b) { int n = 0; for (int o = 0; o < a.Length; o += 4) if (Math.Abs(a[o] - b[o]) + Math.Abs(a[o + 1] - b[o + 1]) + Math.Abs(a[o + 2] - b[o + 2]) > 24) n++; return n; }
        live.Live = new LiveCharacter(presenter ? null : 0, presenter ? null : "maya", new FaceFilm(), read.At);
        foreach (double t in new[] { 0.7, 1.1, 1.6 })
        {
            var (without, shown, made) = (await plain.FrameAsync(t), await live.FrameAsync(t), await filmed.FrameAsync(t));
            Assert.True(Apart(without, shown) > 40, $"{t} s: {Apart(without, shown)} pixels are not as without the film");
            Assert.Equal(0, Apart(shown, made));
        }
        // The small pictures of the scenes are those of the video as it is written.
        Assert.Equal(0, Apart(await plain.StillAsync(0), await live.StillAsync(0)));
        // While the time stands still, the character does not.
        var turned = new FaceMove(1, 0, 0, 0, 0, 22, 0, 1, 1, 0, 0, 0.8);
        live.Live = live.Live with { Now = _ => FaceMove.None };
        var rests = await live.FrameAsync(1.1);
        live.Live = live.Live with { Now = _ => turned };
        Assert.True(Apart(rests, await live.FrameAsync(1.1)) > 40);
        // Somebody else, or nobody: as it is written.
        live.Live = live.Live with { Scene = 3, Name = "maya" };
        Assert.Equal(0, Apart(await plain.FrameAsync(1.1), await live.FrameAsync(1.1)));
        live.Live = null;
        Assert.Equal(0, Apart(await plain.FrameAsync(1.6), await live.FrameAsync(1.6)));
    }

    [Fact]
    public async Task A_film_that_is_not_there_is_told_and_one_without_a_face_says_what_is_wrong()
    {
        using var dir = new TempDir();
        using var camera = new FaceCamera(new MadeUpCamera());
        await Assert.ThrowsAsync<IOException>(() => camera.ReadAsync(new FaceFilm { Clip = Path.Combine(dir.Path, "none.mp4") }, 2));
        var room = DrawnHead.Room(320, 240);
        string empty = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "empty.mp4"), 320, 240, 30, 30, i => DrawnHead.Picture(room, 320, 240, DrawnPerson.All[0], null, 2, i + 1));
        var read = await camera.ReadAsync(new FaceFilm { Clip = empty }, 1);
        Assert.Contains("no face was found", read.Trouble!, StringComparison.Ordinal);
        Assert.Equal(0, read.At(0.5).Seen);
    }
}
