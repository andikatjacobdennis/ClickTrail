namespace ClickTrail.Windows;

/// <summary>
/// How a lens bends straight lines: they bulge outwards (above 0, a wide lens) or inwards (below 0). A place's distance from
/// the middle is measured in half diagonals of the picture, so the corners are at 1.
/// </summary>
internal readonly record struct Lens(double Bend)
{
    public bool Straight => Math.Abs(Bend) < 1e-6;

    /// <summary>Where a place of a straight picture is in the filmed one (places from the middle, in widths of the picture).</summary>
    /// <param name="height">The picture's height, in widths.</param>
    public (double X, double Y) Filmed(double x, double y, double height)
    {
        if (Straight) return (x, y);
        double half2 = (1 + height * height) / 4, r2 = (x * x + y * y) / half2, q = 1 + 4 * Bend * r2;
        // Of the two answers, the one that goes on from the middle.
        double k = q <= 0 ? 2 : 2 / (1 + Math.Sqrt(q));
        return (x * k, y * k);
    }

    /// <summary>Where a place of the filmed picture is in the straight one.</summary>
    public (double X, double Y) Straightened(double x, double y, double height)
    {
        if (Straight) return (x, y);
        double half2 = (1 + height * height) / 4, k = 1 / Math.Max(0.05, 1 - Bend * (x * x + y * y) / half2);
        return (x * k, y * k);
    }
}

/// <summary>
/// Where each picture of a clip is shown so that a shaky shot becomes a steady one and bent lines straight, and how much
/// larger all of it is shown so that no edge ever comes into view.
/// </summary>
internal sealed class ClipSteady
{
    public required int First { get; init; }
    /// <summary>For each picture: from a place as it is shown (before it is made larger) to where it was filmed, the lens left out.</summary>
    public required Shift[] Back { get; init; }
    /// <summary>How many times as large as filmed it is shown.</summary>
    public required double Zoom { get; init; }
    public required Lens Lens { get; init; }
    /// <summary>The picture's height, in widths.</summary>
    public required double Height { get; init; }
    /// <summary>How much of the steadying each picture has: 1 all of it; less where it would have cost too much of the edges.</summary>
    public required double[] Kept { get; init; }

    /// <summary>The share of the width and height that is cut off.</summary>
    public double Cost { get; private init; }
    /// <summary>The share that would be cut off if all of the shake were taken out.</summary>
    public double Wish { get; private init; }
    /// <summary>How far the pictures are moved to be steady, on average, in widths of the picture.</summary>
    public double Taken { get; private init; }

    /// <summary>From a place that is shown to where it was filmed. Places from the middle, in widths of the picture.</summary>
    public (double X, double Y) Filmed(int number, double x, double y)
    {
        (x, y) = Back[Math.Clamp(number - First, 0, Back.Length - 1)].At(x / Zoom, y / Zoom);
        return Lens.Filmed(x, y, Height);
    }

    /// <summary>From a place in the filmed picture to where it is shown.</summary>
    public (double X, double Y) Shown(int number, double x, double y)
    {
        (x, y) = Lens.Straightened(x, y, Height);
        (x, y) = Back[Math.Clamp(number - First, 0, Back.Length - 1)].Back().At(x, y);
        return (x * Zoom, y * Zoom);
    }

    /// <summary>The widest a strength of 1 looks to either side, in seconds.</summary>
    internal const double Widest = 1.2;

    /// <param name="moves">How the clip moves; null to correct only the lens.</param>
    /// <param name="strength">0 to 1.</param>
    /// <param name="stand">It should not move at all.</param>
    /// <param name="most">The largest share of the width and height that may be cut off.</param>
    public static ClipSteady Of(ClipMoves? moves, double rate, double height, double strength, bool stand, double most, Lens lens)
    {
        double least = ZoomFor(Shift.None, lens, height), largest = Math.Max(least, 1 / (1 - Math.Clamp(most, 0, 0.6)) * Math.Min(1, least));
        if (moves is null || !stand && strength <= 0)
            return Made(moves?.First ?? 0, new[] { Shift.None }, least, new[] { 1.0 });

        int n = moves.Count;
        double[][] way = { new double[n], new double[n], new double[n], new double[n] };
        for (int i = 0; i < n; i++)
        {
            var m = moves.To[i];
            double turn = m.Angle;
            // Round and round: no jump from half a turn to minus half a turn.
            if (i > 0) turn += 2 * Math.PI * Math.Round((way[2][i - 1] - turn) / (2 * Math.PI));
            (way[0][i], way[1][i], way[2][i], way[3][i]) = (m.X, m.Y, turn, Math.Log(m.Scale));
        }
        // What could not be found again (a flash, a blur) lies between its neighbours.
        for (int i = 1; i < n; i++)
        {
            if (moves.Sure[i] > 0 || moves.Cut[i]) continue;
            int to = i;
            while (to < n && moves.Sure[to] <= 0 && !moves.Cut[to]) to++;
            if (to < n && !moves.Cut[to]) foreach (var v in way) for (int k = i; k < to; k++) v[k] = v[i - 1] + (v[to] - v[i - 1]) * (k - i + 1) / (to - i + 1);
            i = to;
        }
        double spread = (0.1 + (Widest - 0.1) * Math.Clamp(strength, 0, 1)) * rate;
        var smooth = way.Select(v => stand ? Still(v, moves.Cut) : ClipMoves.Smooth(v, spread, moves.Cut)).ToArray();

        Shift At(int i, double share)
        {
            Shift Of(Func<int, double> v) => Shift.Of(v(0), v(1), v(2), Math.Exp(v(3)));
            return Of(c => way[c][i] + (smooth[c][i] - way[c][i]) * share).Back().Then(Of(c => way[c][i]));
        }
        var kept = Enumerable.Repeat(1.0, n).ToArray();
        var need = new double[n];
        Parallel.For(0, n, i => need[i] = ZoomFor(At(i, 1), lens, height));
        double wish = need.Max();
        if (wish > largest)
        {
            // Too much of the edges would go: where that is so, less of the shake is taken out, coming and going softly.
            var room = new double[n];
            Parallel.For(0, n, i =>
            {
                double lo = 0, hi = 1;
                if (need[i] <= largest) lo = 1;
                else for (int k = 0; k < 24; k++) { double mid = (lo + hi) / 2; if (ZoomFor(At(i, mid), lens, height) <= largest) lo = mid; else hi = mid; }
                room[i] = lo;
            });
            int reach = Math.Max(2, (int)(rate * 0.5));
            var low = new double[n];
            for (int i = 0; i < n; i++)
            {
                double v = 1;
                for (int j = i; j >= 0 && i - j <= reach; j--) { v = Math.Min(v, room[j]); if (moves.Cut[j]) break; }
                for (int j = i + 1; j < n && j - i <= reach && !moves.Cut[j]; j++) v = Math.Min(v, room[j]);
                low[i] = v;
            }
            for (int i = 0; i < n; i++)
            {
                double sum = 0, all = 0;
                for (int j = Math.Max(0, i - reach); j <= Math.Min(n - 1, i + reach); j++) { double k = 1 + Math.Cos(Math.PI * (j - i) / (reach + 1.0)); sum += k * low[j]; all += k; }
                kept[i] = Math.Min(room[i], sum / all);
            }
            Parallel.For(0, n, i => need[i] = ZoomFor(At(i, kept[i]), lens, height));
        }
        return Made(moves.First, Enumerable.Range(0, n).Select(i => At(i, kept[i])).ToArray(), Math.Max(least, need.Max()), kept, wish);

        ClipSteady Made(int first, Shift[] back, double zoom, double[] share, double all = 0)
        {
            var one = new ClipSteady { First = first, Back = back, Zoom = zoom, Lens = lens, Height = height, Kept = share };
            // What is seen of the filmed picture along its two middle lines, picture by picture.
            double seen = 0;
            for (int i = 0; i < back.Length; i++)
            {
                double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
                seen += (Far(one.Filmed(first + i, -0.5, 0), one.Filmed(first + i, 0.5, 0)) + Far(one.Filmed(first + i, 0, -height / 2), one.Filmed(first + i, 0, height / 2)) / height) / 2;
            }
            double cost = Math.Max(0, 1 - seen / back.Length);
            return new ClipSteady
            {
                First = first, Back = back, Zoom = zoom, Lens = lens, Height = height, Kept = share, Cost = cost, Wish = all > zoom ? 1 - (1 - cost) * zoom / all : cost,
                Taken = back.Average(b => { var (x, y) = b.At(0.25, 0); return Math.Sqrt((x - 0.25) * (x - 0.25) + y * y); }),
            };
        }
    }

    /// <summary>The middle of the way, held through each shot.</summary>
    private static double[] Still(double[] v, bool[] cut)
    {
        var made = new double[v.Length];
        for (int from = 0; from < v.Length;)
        {
            int to = from + 1;
            while (to < v.Length && !cut[to]) to++;
            double middle = (v[from..to].Min() + v[from..to].Max()) / 2;
            Array.Fill(made, middle, from, to - from);
            from = to;
        }
        return made;
    }

    /// <summary>How much larger a picture has to be shown so that none of its edges comes into view.</summary>
    internal static double ZoomFor(Shift back, Lens lens, double height)
    {
        double lo = 0.4, hi = 4;
        if (!Inside(hi)) return hi;
        for (int k = 0; k < 26; k++) { double mid = (lo + hi) / 2; if (Inside(mid)) hi = mid; else lo = mid; }
        return hi;

        bool Inside(double zoom)
        {
            // Corners, and places along the edges: those of a bent picture are not straight.
            int parts = lens.Straight ? 1 : 8;
            for (int side = 0; side < 4; side++)
                for (int k = 0; k < parts; k++)
                {
                    double t = k / (double)parts - 0.5;
                    var (x, y) = side switch { 0 => (t, -height / 2), 1 => (0.5, t * height), 2 => (-t, height / 2), _ => (-0.5, -t * height) };
                    (x, y) = back.At(x / zoom, y / zoom);
                    (x, y) = lens.Filmed(x, y, height);
                    if (Math.Abs(x) > 0.5 + 1e-7 || Math.Abs(y) > height / 2 + 1e-7) return false;
                }
            return true;
        }
    }
}
