using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What is worked out from films of faces, against heads drawn by the tests, of which it is known in every picture how they
/// are held. They are drawn, not people: how well it works with somebody in front of a camera is not shown by this.
/// </summary>
public class FilmedFaceTests(ITestOutputHelper output)
{
    private const int W = 640, H = 480;

    private static Task<string> Film(TempDir dir, string name, int n, DrawnPerson who, Func<int, DrawnFace?> face, double noise = 2.5, double focal = 0.87, Action<byte[], int>? over = null)
    {
        var room = DrawnHead.Room(W, H);
        return DrawnFilms.SaveAsync(Path.Combine(dir.Path, name), W, H, 30, n, i =>
        {
            var px = DrawnHead.Picture(room, W, H, who, face(i), over is null ? noise : 0, i + 1, focal);
            if (over is null) return px;
            over(px, i);
            return PaintOutTests.Grainy(px, noise, i + 1);
        });
    }

    private FaceWay Way(string film, FaceFilm? set = null)
    {
        using var frames = new ClipFrames();
        var facts = frames.Facts(film)!.Value;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var way = FaceTracker.Of(film, $"test {Guid.NewGuid()}", set ?? new FaceFilm { Clip = film }, 0, facts.Seconds, facts)!;
        output.WriteLine($"{watch.Elapsed.TotalSeconds:0.0} s for {way.Moves.Length} pictures{(way.Trouble is { } t ? $"; {t}" : "")}");
        return way;
    }

    private static double Middle(IEnumerable<double> values) { var v = values.OrderBy(x => x).ToArray(); return v[v.Length / 2]; }

    /// <summary>How well two rows of numbers rise and fall together.</summary>
    private static double Together(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++) { ab += (a[i] - ma) * (b[i] - mb); aa += (a[i] - ma) * (a[i] - ma); bb += (b[i] - mb) * (b[i] - mb); }
        return ab / Math.Sqrt(Math.Max(1e-12, aa * bb));
    }

    private sealed record Marks(double Tilt, double Turn, double Nod, double TurnMost, double Step, double Mouth, double MouthOff, double Brows, int Blinks, int Seen, int Wrong);

    /// <summary>How far what was found is from the truth: each against how the head usually is held.</summary>
    private Marks Off(FaceWay way, Func<int, DrawnFace> truth, int n, string what)
    {
        var real = Enumerable.Range(0, n).Select(truth).ToArray();
        var found = Enumerable.Range(0, n).Select(i => way.At(i)).ToArray();
        double[] Of(Func<DrawnFace, double> t, Func<FaceMove, double> f)
        {
            double usual = Middle(real.Select(t)), was = Middle(found.Select(f));
            return Enumerable.Range(0, n).Select(i => f(found[i]) - was - (t(real[i]) - usual)).ToArray();
        }
        double Mean(double[] v) => v.Average(Math.Abs);
        var (tilt, turn, nod) = (Of(t => t.Tilt, f => f.Tilt), Of(t => t.Turn, f => f.Turn), Of(t => t.Nod, f => f.Nod));
        double size = Middle(real.Select(r => r.Size));
        var step = Of(t => t.X / (size * 2.4), f => f.X);
        double[] mouth = real.Select(r => Math.Clamp(r.Mouth / 0.33, 0, 1)).ToArray(), open = found.Select(f => f.Mouth).ToArray();
        var (brow, brows) = (real.Select(r => (r.BrowL + r.BrowR) / 2).ToArray(), found.Select(f => (f.BrowL + f.BrowR) / 2).ToArray());
        // A blink counts as seen when the eyes are nearly shut in one of its pictures, or in the one before or after it.
        int blinks = 0, seen = 0, wrong = 0;
        for (int i = 0; i < n; i++)
            if (real[i].EyeL < 0.2 && (i == 0 || real[i - 1].EyeL >= 0.2)) { blinks++; if (Enumerable.Range(Math.Max(0, i - 2), 7).Any(k => k < n && found[k].EyeL < 0.3 && found[k].EyeR < 0.3)) seen++; }
        for (int i = 0; i < n; i++) if ((found[i].EyeL < 0.35 || found[i].EyeR < 0.35) && Enumerable.Range(Math.Max(0, i - 2), 5).All(k => k >= n || real[k].EyeL > 0.8)) wrong++;
        var marks = new Marks(Mean(tilt), Mean(turn), Mean(nod), turn.Max(Math.Abs), Mean(step), Together(mouth, open), Enumerable.Range(0, n).Average(i => Math.Abs(mouth[i] - open[i])), Together(brow, brows), blinks, seen, wrong);
        output.WriteLine($"{what}: off by {marks.Tilt:0.00} (tilt), {marks.Turn:0.00} (turn, {marks.TurnMost:0.0} at most of {real.Max(r => r.Turn) - real.Min(r => r.Turn):0}), {marks.Nod:0.00} (nod) degrees, {marks.Step * 100:0.0} % of a head aside; "
            + $"mouth {marks.Mouth:0.00} together, {marks.MouthOff:0.00} off; brows {marks.Brows:0.00} together, {brows.Min():0.00} to {brows.Max():0.00}; {marks.Seen} of {marks.Blinks} blinks seen, {marks.Wrong} pictures wrongly shut; seen in {found.Count(f => f.Seen > 0.5)} of {n}");
        return marks;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Somebody_who_speaks_is_followed(int person)
    {
        using var dir = new TempDir();
        const int n = 135;
        var who = DrawnPerson.All[person];
        DrawnFace Of(int i) => DrawnHead.Speaking(i / 30.0 + person * 0.7, W, H, 74);
        var way = Way(await Film(dir, "speaks.mp4", n, who, i => Of(i)));
        var off = Off(way, Of, n, who.Name);
        Assert.Null(way.Trouble);
        Assert.InRange(off.Tilt, 0, 3.2);
        Assert.InRange(off.Turn, 0, 6);
        Assert.InRange(off.Nod, 0, 2.5);
        Assert.Equal(off.Blinks, off.Seen);
        Assert.InRange(off.Wrong, 0, 2);
        Assert.True(off.Mouth > 0.68, $"mouth {off.Mouth:0.00}");
        Assert.True(off.Brows > 0.7, $"brows {off.Brows:0.00}");
    }
}
