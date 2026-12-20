namespace ClickTrail.Core.Video;

/// <summary>An edge drawn as a quadratic curve from S to E, bent towards C (C halfway between them for a straight edge).</summary>
public readonly record struct EdgeCurve(double SX, double SY, double CX, double CY, double EX, double EY)
{
    /// <summary>The point a share <paramref name="u"/> of the way along.</summary>
    public (double X, double Y) At(double u)
    {
        double a = (1 - u) * (1 - u), b = 2 * (1 - u) * u, c = u * u;
        return (a * SX + b * CX + c * EX, a * SY + b * CY + c * EY);
    }
}

public static partial class Structures
{
    /// <summary>Where along its edge a tag may go, tried in this order: the middle first.</summary>
    private static readonly double[] TagShares = { 0.5, 0.43, 0.57, 0.36, 0.64, 0.3, 0.7 };

    /// <summary>
    /// Where each edge's tag (its weight) goes along the edge, as a share of its length, so that it is plainly that
    /// edge's. As Kakoulis and Tollis place edge labels ("A unified approach to automatic label placement", 2003), each
    /// tag has a few places along its own edge to choose from (<see cref="TagShares"/>). The choice is by least energy,
    /// one tag at a time and then once more each with all the others in place (discrete gradient descent, one of the
    /// methods compared by Christensen, Marks and Shieber, "An empirical study of algorithms for point-feature label
    /// placement", 1995):
    /// E = 10 × (other edges under it) + 20 × (nodes and other tags it touches) + 4 × |u − ½|,
    /// with a margin of a quarter of its height round it. An edge under a tag, or a tag beside a crossing, could belong to
    /// either edge; the last term keeps a tag in the middle when nothing is in the way. Edges with no curve or no tag
    /// keep ½.
    /// </summary>
    public static double[] TagPlaces(IReadOnlyList<EdgeCurve?> curves, IReadOnlyList<(double W, double H)?> tags,
        IReadOnlyList<(double X, double Y)> nodes, double radius)
    {
        int m = curves.Count;
        var place = Enumerable.Repeat(0.5, m).ToArray();
        // Each curve as a line of 12 pieces.
        var lines = curves.Select(c => c is { } curve ? Enumerable.Range(0, 13).Select(i => curve.At(i / 12.0)).ToArray() : null).ToArray();
        bool[] has = Enumerable.Range(0, m).Select(k => curves[k] is not null && tags[k] is not null).ToArray();
        (double L, double T, double R, double B) Box(int k, double u)
        {
            var (x, y) = curves[k]!.Value.At(u);
            var (w, h) = tags[k]!.Value;
            double margin = h / 4;
            return (x - w / 2 - margin, y - h / 2 - margin, x + w / 2 + margin, y + h / 2 + margin);
        }
        static bool Meets((double L, double T, double R, double B) box, (double X, double Y) a, (double X, double Y) b)
        {
            // Liang and Barsky: the part of the piece inside the box, as shares of the piece.
            double lo = 0, hi = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            foreach (var (p, q) in new[] { (-dx, a.X - box.L), (dx, box.R - a.X), (-dy, a.Y - box.T), (dy, box.B - a.Y) })
            {
                if (Math.Abs(p) < 1e-12) { if (q < 0) return false; continue; }
                double r = q / p;
                if (p < 0) lo = Math.Max(lo, r); else hi = Math.Min(hi, r);
                if (lo > hi) return false;
            }
            return true;
        }
        double Energy(int k, double u, bool others)
        {
            var box = Box(k, u);
            double energy = 4 * Math.Abs(u - 0.5);
            for (int j = 0; j < m; j++)
            {
                if (j == k || lines[j] is not { } line) continue;
                for (int i = 0; i + 1 < line.Length; i++)
                    if (Meets(box, line[i], line[i + 1])) { energy += 10; break; }
            }
            foreach (var (x, y) in nodes)
            {
                double nx = Math.Clamp(x, box.L, box.R) - x, ny = Math.Clamp(y, box.T, box.B) - y;
                if (nx * nx + ny * ny < radius * radius) energy += 20;
            }
            for (int j = 0; j < m; j++)
            {
                if (j == k || !has[j] || (!others && j > k)) continue;
                var o = Box(j, place[j]);
                if (box.L < o.R && o.L < box.R && box.T < o.B && o.T < box.B) energy += 20;
            }
            return energy;
        }
        for (int pass = 0; pass < 2; pass++)
            for (int k = 0; k < m; k++)
            {
                if (!has[k]) continue;
                double best = place[k], least = double.MaxValue;
                foreach (double u in TagShares)
                {
                    double energy = Energy(k, u, pass > 0);
                    if (energy < least - 1e-9) { least = energy; best = u; }
                }
                place[k] = best;
            }
        return place;
    }
}
