namespace ClickTrail.Core.Video;

/// <summary>
/// Finds a free place for the words of a drawing: of the places that would do, the one with the most room to the lines and
/// to the words that are there already. The first ones that are asked for win when there is room enough at several.
/// </summary>
internal sealed class LabelSpots
{
    private readonly List<(double X1, double Y1, double X2, double Y2)> _lines = new(), _faint = new();
    private readonly List<(double L, double T, double R, double B)> _boxes = new();
    private readonly (double L, double T, double R, double B) _sheet;

    public LabelSpots(double left, double top, double right, double bottom) => _sheet = (left, top, right, bottom);

    /// <summary>A line that words must not lie on; on a faint one they may, when there is no better place.</summary>
    public void Line(double x1, double y1, double x2, double y2, bool faint = false) => (faint ? _faint : _lines).Add((x1, y1, x2, y2));

    public void Way(IReadOnlyList<(double X, double Y)> points, bool faint = false)
    {
        for (int k = 1; k < points.Count; k++) Line(points[k - 1].X, points[k - 1].Y, points[k].X, points[k].Y, faint);
    }

    /// <summary>A place that is taken.</summary>
    public void Box(double x, double y, double w, double h) => _boxes.Add((x - w / 2, y - h / 2, x + w / 2, y + h / 2));

    /// <summary>How much room words of this size have at a place: 0 when they touch something or leave the sheet.</summary>
    public double Room(double x, double y, double w, double h)
    {
        var b = (L: x - w / 2, T: y - h / 2, R: x + w / 2, B: y + h / 2);
        if (b.L < _sheet.L || b.T < _sheet.T || b.R > _sheet.R || b.B > _sheet.B) return 0;
        double least = double.PositiveInfinity;
        foreach (var o in _boxes)
        {
            double dx = Math.Max(0, Math.Max(o.L - b.R, b.L - o.R)), dy = Math.Max(0, Math.Max(o.T - b.B, b.T - o.B));
            least = Math.Min(least, Math.Sqrt(dx * dx + dy * dy));
            if (least <= 0) return 0;
        }
        foreach (var l in _lines)
        {
            least = Math.Min(least, Far(l, b));
            if (least <= 0) return 0;
        }
        return least;
    }

    /// <summary>The best of the places, which is then taken.</summary>
    /// <param name="enough">More room than this is not better.</param>
    public (double X, double Y) Place(IEnumerable<(double X, double Y)> places, double w, double h, double enough = 9)
    {
        (double X, double Y) best = default;
        double most = double.NegativeInfinity;
        int k = 0;
        foreach (var (x, y) in places)
        {
            double score = Math.Min(enough, Room(x, y, w, h)) - 0.12 * k++;
            if (score > most && _faint.Count > 0) score -= Math.Max(0, 5 - _faint.Min(l => Far(l, (x - w / 2, y - h / 2, x + w / 2, y + h / 2))));
            if (score <= most) continue;
            (most, best) = (score, (x, y));
        }
        Box(best.X, best.Y, w, h);
        return best;
    }

    /// <summary>How far a line is from a box; 0 when it goes through it.</summary>
    private static double Far((double X1, double Y1, double X2, double Y2) l, (double L, double T, double R, double B) b)
    {
        // The part of the line inside the box's columns and rows, if there is one.
        double dx = l.X2 - l.X1, dy = l.Y2 - l.Y1, from = 0, to = 1;
        bool misses = false;
        foreach (var (p, q) in new[] { (-dx, l.X1 - b.L), (dx, b.R - l.X1), (-dy, l.Y1 - b.T), (dy, b.B - l.Y1) })
        {
            if (Math.Abs(p) < 1e-12) { if (q < 0) misses = true; continue; }
            double r = q / p;
            if (p < 0) from = Math.Max(from, r); else to = Math.Min(to, r);
        }
        if (!misses && from <= to) return 0;
        double least = double.PositiveInfinity;
        foreach (var (x, y) in new[] { (b.L, b.T), (b.R, b.T), (b.R, b.B), (b.L, b.B) }) least = Math.Min(least, FromLine(x, y, l));
        foreach (var (x, y) in new[] { (l.X1, l.Y1), (l.X2, l.Y2) })
        {
            double ox = Math.Max(0, Math.Max(b.L - x, x - b.R)), oy = Math.Max(0, Math.Max(b.T - y, y - b.B));
            least = Math.Min(least, Math.Sqrt(ox * ox + oy * oy));
        }
        return least;
    }

    private static double FromLine(double x, double y, (double X1, double Y1, double X2, double Y2) l)
    {
        double dx = l.X2 - l.X1, dy = l.Y2 - l.Y1, whole = dx * dx + dy * dy;
        double p = whole < 1e-12 ? 0 : Math.Clamp(((x - l.X1) * dx + (y - l.Y1) * dy) / whole, 0, 1), ox = x - l.X1 - dx * p, oy = y - l.Y1 - dy * p;
        return Math.Sqrt(ox * ox + oy * oy);
    }
}
