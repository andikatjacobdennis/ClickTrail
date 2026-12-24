namespace ClickTrail.Core.Video;

/// <summary>
/// What the colours of a picture are like: where its black, its white and its middle lie in red, green and blue, and how
/// colourful it is.
/// </summary>
public sealed class PictureColours
{
    /// <summary>For blue, green and red: the value 1 in 100 pixels is under, and the value 1 in 100 is over.</summary>
    internal double[] Low { get; } = new double[3];
    internal double[] High { get; } = new double[3];
    /// <summary>For each: how many pixels have each value, as a share of all.</summary>
    private readonly double[][] _shares = new double[3][];
    /// <summary>How far apart red, green and blue are on average, in all that is neither black nor white (0 to 1).</summary>
    internal double Colourful { get; }

    /// <summary>What is nearly black or nearly white says nothing about the middle.</summary>
    private const double Edge = 0.06;

    /// <summary>With less than this between black and white, a channel is nearly one value.</summary>
    internal const double Flat = 24;

    private PictureColours(byte[] p, int count, int step)
    {
        for (int c = 0; c < 3; c++)
        {
            var many = Counted(p, count, step, c);
            double all = many.Sum();
            _shares[c] = many.Select(n => n / all).ToArray();
            Low[c] = Rank(_shares[c], 0.01);
            High[c] = Rank(_shares[c], 0.99);
        }
        Colourful = Apart(p, count, step);
    }

    /// <summary>
    /// The middle of what is neither black nor white, 0 to 1 of the way, once each value is raised to a power (1: as it is);
    /// null when nearly all of the picture is black or white.
    /// </summary>
    internal double? Middle(int c, double power = 1)
    {
        double room = High[c] - Low[c], some = 0, seen = 0;
        if (room < Flat) return null;
        double At(int v) => Math.Pow(Math.Clamp((v - Low[c]) / room, 0, 1), power);
        for (int v = 0; v < 256; v++) if (At(v) is > Edge and < 1 - Edge) some += _shares[c][v];
        if (some < 0.01) return null;
        for (int v = 0; v < 256; v++) if (At(v) is > Edge and < 1 - Edge && (seen += _shares[c][v]) >= some / 2) return At(v);
        return null;
    }

    /// <summary>The colours of a picture (straight BGRA pixels), or null when it is nearly all see-through.</summary>
    public static PictureColours? Of(byte[] bgra, int width, int height)
    {
        int count = Math.Min(width * height, bgra.Length / 4), step = Math.Max(1, count / 500_000);
        return count < 1 || Counted(bgra, count, step, 0).Sum() < 16 ? null : new PictureColours(bgra, count, step);
    }

    private static long[] Counted(byte[] p, int count, int step, int channel)
    {
        var many = new long[256];
        for (int k = 0; k < count; k += step) if (p[k * 4 + 3] >= 200) many[p[k * 4 + channel]]++;
        return many;
    }

    /// <summary>The value that this share of the pixels reach or are under.</summary>
    private static double Rank(double[] shares, double want)
    {
        double seen = 0;
        for (int v = 0; v < 256; v++) if (shares[v] > 0 && (seen += shares[v]) >= want) return v;
        return 255;
    }

    internal static double Apart(byte[] p, int count, int step)
    {
        double sum = 0;
        long n = 0;
        for (int k = 0; k < count; k += step)
        {
            int i = k * 4;
            if (p[i + 3] < 200) continue;
            int most = Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])), least = Math.Min(p[i], Math.Min(p[i + 1], p[i + 2]));
            if (most < 16 || least > 239) continue;
            sum += most - least;
            n++;
        }
        return n == 0 ? 0 : sum / n / 255;
    }
}

/// <summary>
/// Brings the colours of one picture to those of another, so that screenshots of two machines (one with a warmer, a paler
/// or a darker screen) sit well together: its black, white and middle in red, green and blue go to where the other's lie,
/// then its colours are made as strong. Each step has a limit, so pictures of quite different things come nearer and are
/// not spoilt.
/// </summary>
public sealed class PictureMatch
{
    /// <summary>For blue, green and red: where each value goes (0 to 255, not rounded).</summary>
    private readonly double[][] _maps;
    private readonly double _more, _strength;

    private PictureMatch(double[][] maps, double more, double strength) => (_maps, _more, _strength) = (maps, more, strength);

    /// <summary>What brings a picture (straight BGRA pixels) to <paramref name="like"/>; null when it cannot be measured.</summary>
    /// <param name="strength">How much of it: 0 to 1.</param>
    public static PictureMatch? Make(byte[] bgra, int width, int height, PictureColours like, double strength)
    {
        if (PictureColours.Of(bgra, width, height) is not { } own) return null;
        var maps = Enumerable.Range(0, 3).Select(c => Map(own, like, c)).ToArray();
        // How colourful it is once its levels are right, on a part of its pixels.
        int count = Math.Min(width * height, bgra.Length / 4), step = Math.Max(1, count / 200_000), n = (count + step - 1) / step;
        var some = new byte[n * 4];
        for (int k = 0, o = 0; k < count; k += step, o += 4)
        {
            for (int c = 0; c < 3; c++) some[o + c] = (byte)Math.Clamp(Math.Round(maps[c][bgra[k * 4 + c]]), 0, 255);
            some[o + 3] = bgra[k * 4 + 3];
        }
        double now = PictureColours.Apart(some, n, 1);
        return new PictureMatch(maps, now < 0.01 ? 1 : Math.Clamp(like.Colourful / now, 0.6, 1.6), Math.Clamp(strength, 0, 1));
    }

    private static double[] Map(PictureColours own, PictureColours like, int c)
    {
        double low = own.Low[c], high = own.High[c], low2 = like.Low[c], high2 = like.High[c];
        // One of them is nearly one value: it says nothing about black and white.
        if (high - low < PictureColours.Flat || high2 - low2 < PictureColours.Flat) return Enumerable.Range(0, 256).Select(v => (double)v).ToArray();
        // The power that brings its middle to the other's: found again a few times, as what counts as the middle moves with it.
        double power = 1;
        for (int i = 0; i < 6; i++)
            if (own.Middle(c, power) is { } a && like.Middle(c) is { } b) power = Math.Clamp(power * Math.Log(b) / Math.Log(a), 0.6, 1 / 0.6);
        // At most twice, and at least half, as far between black and white.
        double room = Math.Clamp(high2 - low2, (high - low) / 2, (high - low) * 2);
        if (Math.Abs(room - (high2 - low2)) > 1e-9) low2 = Math.Clamp((low2 + high2 - room) / 2, 0, Math.Max(0, 255 - room));
        high2 = Math.Min(255, low2 + room);
        return Enumerable.Range(0, 256).Select(v =>
            v <= low ? low <= 0 ? low2 : low2 * v / low
            : v >= high ? high >= 255 ? high2 : 255 - (255 - high2) * (255 - v) / (255 - high)
            : low2 + (high2 - low2) * Math.Pow((v - low) / (high - low), power)).ToArray();
    }

    /// <summary>Changes a picture's pixels (straight BGRA) in place.</summary>
    public void Apply(byte[] bgra, int width, int height)
    {
        Parallel.For(0, height, y =>
        {
            for (int i = y * width * 4, end = Math.Min(bgra.Length - 3, i + width * 4); i < end; i += 4)
            {
                double b = _maps[0][bgra[i]], g = _maps[1][bgra[i + 1]], r = _maps[2][bgra[i + 2]], l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                bgra[i] = One(bgra[i], l + (b - l) * _more);
                bgra[i + 1] = One(bgra[i + 1], l + (g - l) * _more);
                bgra[i + 2] = One(bgra[i + 2], l + (r - l) * _more);
            }
        });
        byte One(byte was, double now) => (byte)Math.Clamp(Math.Round(was + (now - was) * _strength), 0, 255);
    }
}
