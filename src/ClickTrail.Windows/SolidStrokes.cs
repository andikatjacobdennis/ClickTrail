using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The colours and the light of a look: what paper is under it, with what ink lines are drawn, and how bright the lamps and the sky are.</summary>
internal sealed class SolidColours
{
    private readonly FigureInks _inks;
    private readonly Dictionary<string, (float R, float G, float B)> _known = new(StringComparer.Ordinal);

    public SolidLook Look { get; private init; }
    public bool Light { get; private init; }
    public (float R, float G, float B) Paper { get; private init; }
    public (float R, float G, float B) Ink { get; private init; }
    public double Lamp { get; private init; } = 0.80;
    public double Sky { get; private init; } = 0.44;
    public double Fill { get; private init; } = 0.05;
    /// <summary>How large a lamp of size 1 looks from the scene: the softness of its shadows.</summary>
    public double LampSize { get; private init; } = 0.085;

    private SolidColours(FigureInks inks) => _inks = inks;

    public const string BlueprintPaper = "#1B4B8A";

    public static SolidColours Of(SolidLook look, FigureInks inks)
    {
        var (paper, ink, light) = look == SolidLook.Blueprint ? (BlueprintPaper, "#EAF3FF", false) : (inks.Back, inks.Light ? "#1E293B" : "#E2E8F0", inks.Light);
        return look switch
        {
            SolidLook.Flat => new SolidColours(inks) { Look = look, Light = light, Paper = Lit(paper), Ink = Lit(ink), LampSize = 0.012, Sky = 0.40 },
            SolidLook.Clay => new SolidColours(inks) { Look = look, Light = light, Paper = Lit(paper), Ink = Lit(ink), Lamp = 0.62, Sky = 0.60, LampSize = 0.16 },
            SolidLook.Realistic => new SolidColours(inks) { Look = look, Light = light, Paper = Lit(paper), Ink = Lit(ink), Lamp = 0.86, Sky = 0.40, LampSize = 0.10 },
            SolidLook.Cartoon => new SolidColours(inks) { Look = look, Light = light, Paper = Lit(paper), Ink = Lit(ink), LampSize = 0.015 },
            _ => new SolidColours(inks) { Look = look, Light = light, Paper = Lit(paper), Ink = Lit(ink) },
        };
    }

    private static (float R, float G, float B) Lit(string hex)
    {
        var (r, g, b) = FigureInks.Parts(hex);
        static float L(int v) { double c = v / 255.0; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }
        return (L(r), L(g), L(b));
    }

    /// <summary>A colour as it is on the screen, from 0 to 1.</summary>
    public (double R, double G, double B) Screen(string name) { var (r, g, b) = FigureInks.Parts(_inks.Hex(name)); return (r / 255.0, g / 255.0, b / 255.0); }

    /// <summary>A colour as light: numbers that can be added.</summary>
    public (float R, float G, float B) Linear(string name)
    {
        if (!_known.TryGetValue(name, out var c)) _known[name] = c = Lit(_inks.Hex(name));
        return c;
    }

    public (float R, float G, float B) Linear((string From, string To, double Share) c)
    {
        var to = Linear(c.To);
        if (c.Share >= 1 || c.From == c.To) return to;
        var from = Linear(c.From);
        float s = (float)Math.Clamp(c.Share, 0, 1);
        return (from.R + (to.R - from.R) * s, from.G + (to.G - from.G) * s, from.B + (to.B - from.B) * s);
    }

    /// <summary>The colour of a shape's edges: its own, much darker on light paper and lighter on dark; or the look's ink.</summary>
    public (float R, float G, float B) EdgeOf((string From, string To, double Share) colour, double lit)
    {
        if (Look is SolidLook.Blueprint or SolidLook.Sketch) return Ink;
        var c = Linear(colour);
        double most = Math.Max(c.R, Math.Max(c.G, c.B));
        (double r, double g, double b) = Look == SolidLook.Cartoon ? (c.R * 0.07 + 0.004, c.G * 0.07 + 0.005, c.B * 0.07 + 0.010) : Light || Look == SolidLook.Flat
            ? (c.R * 0.16 + 0.006, c.G * 0.16 + 0.007, c.B * 0.16 + 0.012)
            : (c.R * 0.45 + 0.42, c.G * 0.45 + 0.44, c.B * 0.45 + 0.47);
        if (lit > 0)
        {
            var a = Linear("accent");
            (r, g, b) = (r + (a.R - r) * lit, g + (a.G - g) * lit, b + (a.B - b) * lit);
        }
        _ = most;
        return ((float)r, (float)g, (float)b);
    }
}

/// <summary>The lines of a 3D picture as the painter takes them: the edges of shapes, the outlines of bent ones, and lines of their own.</summary>
internal static class SolidStrokes
{
    /// <summary>Sixteen numbers for each straight piece (see "Stroke" in the shaders).</summary>
    public static List<float> Of(SolidFrame f, SolidColours look, int height, int width, double unit)
    {
        var made = new List<float>();
        var (_, zoom) = f.Camera.Zoom(width / (double)height);
        double perUnit = zoom * height / 2; // pixels a unit takes at distance 1
        int number = 0;

        void Piece(V3 a, V3 b, double wide, double dash, (float R, float G, float B) c, double strong, double from, double to, double behind, int own)
        {
            made.Add((float)a.X); made.Add((float)a.Y); made.Add((float)a.Z); made.Add((float)wide);
            made.Add((float)b.X); made.Add((float)b.Y); made.Add((float)b.Z); made.Add((float)dash);
            made.Add(c.R); made.Add(c.G); made.Add(c.B); made.Add((float)strong);
            made.Add((float)from); made.Add((float)to); made.Add((float)behind); made.Add(own);
        }

        // Dashes keep their place on the thing, so they do not creep along it as it turns.
        double Dash(V3 near) => 15 * unit * Math.Max(0.1, (near - f.Camera.Eye).Length) / perUnit;

        // What is being built has lines only as far as it has got.
        static bool Built(ref V3 a, ref V3 b, double top)
        {
            if (a.Z > top && b.Z > top) return false;
            if (a.Z > top) a = b.To(a, (top - b.Z) / (a.Z - b.Z)); else if (b.Z > top) b = a.To(b, (top - a.Z) / (b.Z - a.Z));
            return true;
        }

        void Way(IReadOnlyList<V3> points, bool closed, double wide, bool dashed, (float, float, float) c, double strong, double behind, double drawn = 1, double top = double.MaxValue)
        {
            if (points.Count < 2 || strong <= 0.003) return;
            int n = closed ? points.Count : points.Count - 1, own = number++;
            double all = 0;
            for (int i = 0; i < n; i++) all += (points[(i + 1) % points.Count] - points[i]).Length;
            if (all < 1e-9) return;
            double dash = Dash(points[0]);
            // A whole number of dashes, so that a ring closes neatly.
            dash = all / Math.Max(1, Math.Round(all / dash));
            double at = 0, end = all * Math.Clamp(drawn, 0, 1);
            for (int i = 0; i < n && at < end - 1e-9; i++)
            {
                V3 a = points[i], b = points[(i + 1) % points.Count];
                double one = (b - a).Length, to = at + one;
                if (to > end) { b = a.To(b, (end - at) / one); to = end; }
                if (one > 1e-9 && Built(ref a, ref b, top)) Piece(a, b, wide, dashed ? dash : -dash, c, strong, at, to, behind, own);
                at = to;
            }
        }

        var outline = new List<(V3 A, V3 B)>();
        foreach (var p in f.Parts)
        {
            double strong = p.Lines * Math.Min(1, p.Opacity * 1.6) * (1 - p.Quiet * 0.72);
            if (strong <= 0.003) continue;
            var c = look.EdgeOf(p.Color, p.Lit);
            double wide = (look.Look is SolidLook.Flat ? 3.2 : look.Look is SolidLook.Cartoon ? 4.6 : look.Look is SolidLook.Sketch ? 1.9 : 2.3) * (1 + p.Lit * (look.Look is SolidLook.Cartoon ? 0.4 : 0.7)), behind = p.Hidden ? 0.62 : 0, top = p.Dress?.Scan?.Level ?? double.MaxValue;
            // Through waves the far edges of the water would look like cracks in it.
            if (p.Dress?.Ripples > 0) strong *= 0.25;
            if (p.Material.Name == "hologram") { strong *= 0.8; behind = Math.Max(behind, 0.4); c = look.Linear(p.Color); }
            foreach (var chain in p.Mesh.Edges)
                Way(chain.Points.Select(p.At.Of).ToList(), chain.Closed, chain.Guide ? wide * 0.7 : wide, false, c, chain.Guide ? strong * 0.55 : strong, behind, top: top);
            if (!p.Mesh.Bent && !p.Mesh.Ball) continue;
            outline.Clear();
            p.Mesh.Outline(p.At.Back.Of(f.Camera.Eye), outline);
            int own = number++;
            double at = 0;
            foreach (var (a, b) in outline)
            {
                V3 x = p.At.Of(a), y = p.At.Of(b);
                // Moved away from the viewer, a line is hidden by all that is close behind the edge; half of it lies on the body itself.
                // (The shaders draw every line a little nearer than it is: that is taken back too.)
                if (p.Outer > 0) { V3 to = x - f.Camera.Eye, on = y - f.Camera.Eye; x += to * 0.0045 + to.Unit * p.Outer; y += on * 0.0045 + on.Unit * p.Outer; }
                double one = (y - x).Length;
                if (Built(ref x, ref y, top)) Piece(x, y, wide * (look.Look is SolidLook.Cartoon ? 1.25 : 1.12) * (p.Outer > 0 ? 1.7 : 1), -1, c, strong, at, at + one, 0, own);
                at += one;
            }
        }
        foreach (var l in f.Lines) Way(l.Points, l.Closed, l.Width, l.Dashed, look.Linear(l.Color), l.Opacity, l.Hidden ? 0.6 : 0, l.Drawn);
        return made;
    }
}
