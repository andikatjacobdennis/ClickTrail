namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>A set-up by its name ("distillation", "titration" …), or pieces with a comma between them ("beaker, burette").</summary>
    public string? Lab { get; set; }
    /// <summary>What the vessels of a set-up hold, by the name of the piece: { "conical flask": "NaOH(aq)" }.</summary>
    public Dictionary<string, string>? Contents { get; set; }
}

/// <summary>One line drawing: path data on the drawing's grid.</summary>
internal sealed record LabShape(string Data, string Edge = "ink", string Fill = "none", double Thick = 4);

/// <summary>Line drawings of pieces of glass and metal. x is the middle and y the foot, unless it says otherwise.</summary>
internal static class LabDrawings
{
    private static string F(FormattableString s) => FormattableString.Invariant(s);
    public const string Liquid = "info-soft";

    public static string Beaker(double x, double y, double w, double h)
    {
        double l = x - w / 2, r = x + w / 2, t = y - h;
        return F($"M{l - 10},{t} Q{l},{t} {l},{t + 12} L{l},{y - 12} Q{l},{y} {l + 12},{y} L{r - 12},{y} Q{r},{y} {r},{y - 12} L{r},{t + 12} Q{r},{t} {r + 10},{t}");
    }

    public static string InBeaker(double x, double y, double w, double level)
    {
        double l = x - w / 2, r = x + w / 2;
        return F($"M{l},{y - level} L{r},{y - level} L{r},{y - 12} Q{r},{y} {r - 12},{y} L{l + 12},{y} Q{l},{y} {l},{y - 12} Z");
    }

    /// <summary>Half as wide as a conical flask is at a height, up to its neck.</summary>
    private static double Cone(double w, double h, double neck, double at) => w / 2 - 6 + Math.Clamp((at - 14) / (0.7 * h - 14), 0, 1) * (neck / 2 - w / 2 + 6);

    public static string Conical(double x, double y, double w, double h, double neck = 46)
    {
        double l = x - w / 2, r = x + w / 2, n = neck / 2, t = y - h, s = y - 0.7 * h;
        return F($"M{x - n - 7},{t} L{x - n},{t + 6} L{x - n},{s} L{l + 6},{y - 14} Q{l},{y} {l + 16},{y} L{r - 16},{y} Q{r},{y} {r - 6},{y - 14} L{x + n},{s} L{x + n},{t + 6} L{x + n + 7},{t}");
    }

    public static string InConical(double x, double y, double w, double h, double level, double neck = 46)
    {
        double l = x - w / 2, r = x + w / 2, half = Cone(w, h, neck, level);
        return F($"M{x - half},{y - level} L{x + half},{y - level} L{r - 6},{y - 14} Q{r},{y} {r - 16},{y} L{l + 16},{y} Q{l},{y} {l + 6},{y - 14} Z");
    }

    /// <param name="cy">The middle of the round part.</param>
    /// <param name="top">Where the neck ends.</param>
    public static string Round(double x, double cy, double r, double top, double neck = 46)
    {
        double n = neck / 2, s = cy - Math.Sqrt(r * r - n * n);
        return F($"M{x - n - 6},{top} L{x - n},{top} L{x - n},{s:0.##} A{r},{r} 0 1 0 {x + n},{s:0.##} L{x + n},{top} L{x + n + 6},{top}");
    }

    public static string InRound(double x, double cy, double r, double level)
    {
        double half = Math.Sqrt(r * r - (level - cy) * (level - cy));
        return F($"M{x - half:0.##},{level} L{x + half:0.##},{level} A{r},{r} 0 {(level < cy ? 1 : 0)} 1 {x - half:0.##},{level} Z");
    }

    /// <summary>A stopper in a neck whose rim is at y.</summary>
    public static LabShape Stopper(double x, double y, double neck = 46) => new(F($"M{x - neck / 2 - 4},{y - 16} L{x + neck / 2 + 4},{y - 16} L{x + neck / 2 - 3},{y + 16} L{x - neck / 2 + 3},{y + 16} Z"), "ink", "head", 3.5);

    public static IEnumerable<LabShape> Thermometer(double x, double top, double bulb, double warm)
    {
        yield return new(F($"M{x - 7},{bulb - 8} L{x - 7},{top} Q{x - 7},{top - 7} {x},{top - 7} Q{x + 7},{top - 7} {x + 7},{top} L{x + 7},{bulb - 8}"), "ink", "back", 3);
        yield return new(F($"M{x},{bulb} L{x},{warm}"), "bad", "none", 4);
        yield return new(F($"M{x - 10},{bulb} A10,10 0 1 0 {x + 10},{bulb} A10,10 0 1 0 {x - 10},{bulb} Z"), "bad", "bad", 2);
    }

    public static IEnumerable<LabShape> Tripod(double x, double y, double top, double half = 88)
    {
        yield return new(F($"M{x - half},{top} L{x + half},{top} M{x - half + 14},{top} L{x - half - 4},{y} M{x + half - 14},{top} L{x + half + 4},{y}"), "ink", "none", 6);
    }

    /// <summary>The wire gauze on a tripod whose top is at y.</summary>
    public static LabShape Gauze(double x, double y, double half = 88) => new(F($"M{x - half + 8},{y - 6} L{x + half - 8},{y - 6}"), "soft", "none", 5);

    public static LabShape Burner(double x, double y) => new(F($"M{x - 48},{y} L{x + 48},{y} L{x + 36},{y - 14} L{x - 36},{y - 14} Z M{x - 10},{y - 14} L{x - 10},{y - 100} L{x + 10},{y - 100} L{x + 10},{y - 14} M{x - 14},{y - 34} L{x + 14},{y - 34} L{x + 14},{y - 48} L{x - 14},{y - 48} Z M{x - 10},{y - 22} L{x - 58},{y - 22}"));

    public static IEnumerable<LabShape> Flame(double x, double y, double h = 74)
    {
        yield return new(F($"M{x},{y - h} C{x + 12},{y - h * 0.7} {x + 24},{y - h * 0.5} {x + 18},{y - 14} Q{x + 12},{y} {x},{y} Q{x - 12},{y} {x - 18},{y - 14} C{x - 24},{y - h * 0.5} {x - 12},{y - h * 0.7} {x},{y - h} Z"), "warn", "warn-soft", 3);
        yield return new(F($"M{x},{y - h * 0.5} C{x + 6},{y - h * 0.34} {x + 10},{y - h * 0.22} {x + 8},{y - 8} Q{x + 4},{y - 2} {x},{y - 2} Q{x - 4},{y - 2} {x - 8},{y - 8} C{x - 10},{y - h * 0.22} {x - 6},{y - h * 0.34} {x},{y - h * 0.5} Z"), "info", "info-soft", 2.5);
    }

    /// <summary>A stand: the rod at x from the plate at y up to the top, the plate from <paramref name="left"/> to <paramref name="right"/>.</summary>
    public static LabShape Stand(double x, double y, double top, double left, double right) => new(F($"M{left},{y} L{right},{y} L{right},{y - 14} L{left},{y - 14} Z M{x - 5},{y - 14} L{x - 5},{top} L{x + 5},{top} L{x + 5},{y - 14}"), "ink", "head", 3);

    /// <summary>A clamp from a rod to a tube.</summary>
    public static LabShape Clamp(double rod, double x, double y, double half) => new(F($"M{rod - 14},{y - 13} L{rod + 14},{y - 13} L{rod + 14},{y + 13} L{rod - 14},{y + 13} Z M{rod + 14},{y} L{x - half - 6},{y} M{x - half - 6},{y - 12} L{x - half - 6},{y + 12} M{x + half + 6},{y - 12} L{x + half + 6},{y + 12} M{x - half - 6},{y - 12} L{x + half + 6},{y - 12}"), "soft", "none", 5);

    /// <summary>A burette from <paramref name="top"/> on: a tube of <paramref name="h"/>, the tap and the tip.</summary>
    public static IEnumerable<LabShape> Burette(double x, double top, double h, double w = 26)
    {
        double l = x - w / 2, r = x + w / 2, b = top + h;
        yield return new(F($"M{l - 5},{top} L{l},{top + 5} L{l},{b} L{x - 5},{b + 18} L{x - 5},{b + 72} L{x - 2},{b + 92} M{r + 5},{top} L{r},{top + 5} L{r},{b} L{x + 5},{b + 18} L{x + 5},{b + 72} L{x + 2},{b + 92}"), "ink", "none", 3.5);
        yield return new(string.Join(" ", Enumerable.Range(0, 11).Select(k => F($"M{r},{top + 24 + k * (h - 44) / 10:0.#} L{r - (k % 5 == 0 ? 15 : 9)},{top + 24 + k * (h - 44) / 10:0.#}"))), "ink", "none", 2);
        yield return new(F($"M{x - 22},{b + 44} L{x + 22},{b + 44} M{x + 22},{b + 34} L{x + 22},{b + 54}"), "ink", "none", 6);
    }

    public static string InBurette(double x, double top, double h, double level, double w = 26) => F($"M{x - w / 2},{level} L{x + w / 2},{level} L{x + w / 2},{top + h} L{x + 5},{top + h + 18} L{x + 5},{top + h + 42} L{x - 5},{top + h + 42} L{x - 5},{top + h + 18} L{x - w / 2},{top + h} Z");

    /// <summary>A tube along a line with corners: both of its sides, bent with a radius.</summary>
    public static LabShape Tube(double half, double bend, params (double X, double Y)[] p)
    {
        string Side(int s)
        {
            var at = new List<(double X, double Y)>();
            for (int i = 0; i < p.Length; i++)
            {
                (double X, double Y) Along(int a, int b) { double dx = p[b].X - p[a].X, dy = p[b].Y - p[a].Y, l = Math.Sqrt(dx * dx + dy * dy); return (dx / l, dy / l); }
                var u = i == 0 ? Along(0, 1) : Along(i - 1, i);
                var v = i == p.Length - 1 ? u : Along(i, i + 1);
                // The corner of a side lies where the two shifted lines meet.
                double nx = -(u.Y + v.Y), ny = u.X + v.X, n = Math.Sqrt(nx * nx + ny * ny), k = (nx * -u.Y + ny * u.X) / n;
                at.Add((p[i].X + s * nx / n * half / k, p[i].Y + s * ny / n * half / k));
            }
            var data = new System.Text.StringBuilder(F($"M{at[0].X:0.#},{at[0].Y:0.#}"));
            for (int i = 1; i < at.Count; i++)
            {
                if (i == at.Count - 1) { data.Append(F($" L{at[i].X:0.#},{at[i].Y:0.#}")); break; }
                (double X, double Y) To(int j) { double dx = at[j].X - at[i].X, dy = at[j].Y - at[i].Y, l = Math.Sqrt(dx * dx + dy * dy), r = Math.Min(bend, l / 2); return (at[i].X + dx / l * r, at[i].Y + dy / l * r); }
                var (a, b) = (To(i - 1), To(i + 1));
                data.Append(F($" L{a.X:0.#},{a.Y:0.#} Q{at[i].X:0.#},{at[i].Y:0.#} {b.X:0.#},{b.Y:0.#}"));
            }
            return data.ToString();
        }
        return new(Side(1) + " " + Side(-1), "ink", "none", 3.5);
    }

    /// <summary>A condenser along a line: the jacket with its water around the tube, water going in at the lower end and out at the upper one.</summary>
    public static IEnumerable<LabShape> Condenser((double X, double Y) from, (double X, double Y) to, double jacket = 30, double side = 1)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, l = Math.Sqrt(dx * dx + dy * dy), ux = dx / l, uy = dy / l, nx = uy, ny = -ux;
        (double X, double Y) At(double along, double off) => (from.X + ux * along + nx * off, from.Y + uy * along + ny * off);
        string P((double X, double Y) p) => F($"{p.X:0.#},{p.Y:0.#}");
        // Water around the tube.
        yield return new($"M{P(At(0, jacket))} L{P(At(l, jacket))} L{P(At(l, 11))} L{P(At(0, 11))} Z M{P(At(0, -jacket))} L{P(At(l, -jacket))} L{P(At(l, -11))} L{P(At(0, -11))} Z", "none", Liquid, 1);
        yield return new($"M{P(At(0, 11))} L{P(At(0, jacket))} L{P(At(l, jacket))} L{P(At(l, 11))} M{P(At(0, -11))} L{P(At(0, -jacket))} L{P(At(l, -jacket))} L{P(At(l, -11))}", "ink", "none", 3.5);
        // The two short tubes for the water.
        double low = l - 34, high = 34;
        yield return new($"M{P(At(low - 8, -jacket * side))} L{P(At(low - 8, (-jacket - 34) * side))} M{P(At(low + 8, -jacket * side))} L{P(At(low + 8, (-jacket - 34) * side))} M{P(At(high - 8, jacket * side))} L{P(At(high - 8, (jacket + 34) * side))} M{P(At(high + 8, jacket * side))} L{P(At(high + 8, (jacket + 34) * side))}", "ink", "none", 3.5);
    }

    public static string Funnel(double x, double top, double half, double neck, double stem) => F($"M{x - half},{top} L{x - 12},{neck} L{x - 12},{stem - 12} L{x + 12},{stem} L{x + 12},{neck} L{x + half},{top}");

    public static string Jar(double x, double y, double w, double h, bool down)
    {
        double l = x - w / 2, r = x + w / 2, t = y - h;
        return down ? F($"M{l - 14},{y} L{l},{y} L{l},{t + 16} Q{l},{t} {l + 16},{t} L{r - 16},{t} Q{r},{t} {r},{t + 16} L{r},{y} L{r + 14},{y}") : F($"M{l - 14},{t} L{l},{t} L{l},{y - 16} Q{l},{y} {l + 16},{y} L{r - 16},{y} Q{r},{y} {r},{y - 16} L{r},{t} L{r + 14},{t}");
    }

    public static string Head(double x, double y, double dx, double dy, double size = 20)
    {
        double l = Math.Sqrt(dx * dx + dy * dy);
        (dx, dy) = (dx / l, dy / l);
        return F($"M{x - dx * size - dy * size * 0.6:0.#},{y - dy * size + dx * size * 0.6:0.#} L{x},{y} L{x - dx * size + dy * size * 0.6:0.#},{y - dy * size - dx * size * 0.6:0.#}");
    }
}

/// <summary>A piece of a set-up: when it comes, how it is drawn, where its name stands and what the line from it points to.</summary>
/// <param name="Levels">Liquid or gas that changes later: boxes by their middle; they come before the shapes.</param>
internal sealed record LabPart(string Name, int Step, (double X, double Y) To, (double X, double Y) At, string Align, IReadOnlyList<LabShape> Shapes, string? Holds = null, IReadOnlyList<(double X, double Y, double W, double H, string Fill)>? Levels = null);

/// <summary>A set-up that is drawn piece by piece on a grid of 1600 by 820.</summary>
/// <param name="Frame">The part of the grid that has drawings, without the names.</param>
/// <param name="Notes">What is said with each step.</param>
internal sealed record LabSetUp(string Name, (double L, double T, double R, double B) Frame, IReadOnlyList<LabPart> Parts, IReadOnlyList<string> Notes, Action<LabStage> Way);

/// <summary>Draws on the sheet what is given on the set-up's grid.</summary>
internal sealed class LabStage(FigureSheet sheet, double scale, double left, double top, IReadOnlyList<double> steps)
{
    /// <summary>When the last step comes: the set-up at work.</summary>
    public double At => steps[^1];
    public IReadOnlyList<double> Steps => steps;
    public Dictionary<string, List<Figure>> Drawn { get; } = new(StringComparer.Ordinal);
    public (double X, double Y) On(double x, double y) => (left + x * scale, top + y * scale);
    public Figure Path(LabShape s)
    {
        var f = sheet.Path(left + 800 * scale, top + 410 * scale, 1600 * scale, 820 * scale, s.Data, 1600, 820, s.Edge, s.Fill, Math.Max(1.5, s.Thick * scale));
        // Liquids lie behind the glass.
        if (s.Edge == "none") f.Layer = -1;
        return f;
    }
    public Figure Box(double x, double y, double w, double h, string fill, string edge = "none")
    {
        var (sx, sy) = On(x, y);
        var f = sheet.Box(sx, sy, w * scale, h * scale, "", fill, edge);
        f.Corner = 0;
        return f;
    }
    /// <summary>Changes a box to another height or width on the grid.</summary>
    public void Change(Figure f, double when, double x, double y, double w, double h, double seconds)
    {
        var (sx, sy) = On(x, y);
        f.Resize(when, w * scale, h * scale, seconds);
        f.Move(when, sx, sy, seconds);
    }
    /// <summary>Drops or bubbles that go from one place to another, one after the other.</summary>
    public void Drops(double x, double y, double toX, double toY, int n, double seconds, string ink, double r, double from, bool hollow = false)
    {
        var (sx, sy) = On(x, y);
        var (tx, ty) = On(toX, toY);
        for (int k = 0; k < n; k++)
        {
            double t = from + k * 0.45;
            var f = sheet.Box(sx, sy, r * 2 * scale, r * 2 * scale, "", hollow ? "none" : ink, hollow ? ink : "none");
            f.Shape = "circle";
            f.Thick = 2.5;
            f.Show(t, "fade", 0.1).Move(t + 0.05, tx, ty, seconds);
            f.Hide(t + 0.05 + seconds, 0.12);
        }
    }
    public void Arrow(string data, double x, double y, double dx, double dy, double seconds)
    {
        Path(new(data, "accent", "none", 6)).Show(At, "draw", seconds);
        Path(new(LabDrawings.Head(x, y, dx, dy), "accent", "none", 6)).Show(At + seconds, "fade", 0.15);
    }
}

internal static class LabSetUps
{
    private static IReadOnlyList<LabShape> Of(params object[] shapes) => shapes.SelectMany(s => s is LabShape one ? new[] { one } : s is string line ? new[] { new LabShape(line) } : (IEnumerable<LabShape>)s).ToList();
    private static LabShape Fluid(string data, string fill = LabDrawings.Liquid) => new(data, "none", fill, 1);

    private static LabSetUp Distillation()
    {
        // The way of the vapour: a side arm of the flask that goes down to the right, through the condenser.
        const double x = 470, y = 650, cy = 372, r = 80;
        (double X, double Y) s = (x + 23, 236);
        double ux = 0.9366, uy = 0.3503;
        (double X, double Y) P(double d) => (s.X + ux * d, s.Y + uy * d);
        return new("distillation", (360, 60, 1110, 660), new LabPart[]
        {
            new("tripod and gauze", 0, (x - 86, 540), (330, 540), "right", Of(LabDrawings.Tripod(x, y, 460), LabDrawings.Gauze(x, 460))),
            new("round flask", 0, (x - r - 2, cy), (330, cy - 16), "right", Of(Fluid(LabDrawings.InRound(x, cy, r - 2, cy - 6)), LabDrawings.Round(x, cy, r, 172)), "mixture"),
            new("burner", 1, (x - 60, y - 22), (330, y - 26), "right", Of(LabDrawings.Burner(x, y), LabDrawings.Flame(x, y - 104))),
            new("thermometer", 2, (x + 9, 96), (560, 84), "left", Of(LabDrawings.Stopper(x, 172), LabDrawings.Thermometer(x, 66, 238, 140))),
            new("condenser", 3, (P(250).X + 11, P(250).Y - 29), (800, 230), "left", Of(LabDrawings.Condenser(P(90), P(440)), LabDrawings.Tube(11, 34, s, (1012, s.Y + (1012 - s.X) * uy / ux), (1012, 520)))),
            new("receiver", 4, (1086, 610), (1130, 594), "left", Of(Fluid(LabDrawings.InConical(1012, y, 170, 180, 34)), LabDrawings.Conical(1012, y, 170, 180, 50)), "distillate"),
        }, new[]
        {
            "The mixture stands in a round flask on a gauze, which spreads the heat.", "The burner heats it: the liquid with the lower boiling point boils first.", "The bulb of the thermometer is beside the side arm: it shows how hot the vapour is.",
            "Cold water runs through the jacket of the condenser, in at the lower end and out at the upper one.", "What comes out is collected.", "Vapour goes over and turns back to a liquid in the condenser: the distillate.",
        }, stage =>
        {
            stage.Arrow(FormattableString.Invariant($"M{x - 12},340 L{x - 12},262 Q{x - 10},{s.Y + 2} {s.X + 14},{s.Y + 5} L{P(500).X:0.#},{P(500).Y:0.#} Q1012,{P(552).Y:0.#} 1012,470 L1012,590"), 1012, 590, 0, 1, 2.2);
        });
    }

    private static LabSetUp Reflux()
    {
        const double x = 760, y = 660, cy = 390, r = 78;
        return new("reflux", (640, 20, 880, 670), new LabPart[]
        {
            new("tripod and gauze", 0, (x + 86, 550), (900, 550), "left", Of(LabDrawings.Tripod(x, y, 476), LabDrawings.Gauze(x, 476))),
            new("round flask", 0, (x + r + 2, cy), (900, cy - 16), "left", Of(Fluid(LabDrawings.InRound(x, cy, r - 2, cy - 4)), LabDrawings.Round(x, cy, r, 266)), "reaction mixture"),
            new("condenser", 1, (x + 32, 150), (900, 150), "left", Of(LabDrawings.Condenser((x, 66), (x, 244), 32), LabDrawings.Tube(11, 10, (x, 32), (x, 290)))),
            new("burner", 2, (x + 48, y - 8), (900, y - 20), "left", Of(LabDrawings.Burner(x, y), LabDrawings.Flame(x, y - 104, 70))),
        }, new[]
        {
            "The mixture has to boil for a long time without being lost.", "The condenser stands upright on the flask. It is open at the top, so that no pressure builds up.", "The burner keeps the mixture boiling.",
            "The vapour rises, turns to liquid in the condenser and drops back into the flask.",
        }, stage =>
        {
            stage.Arrow(FormattableString.Invariant($"M{x - 5},366 L{x - 5},150"), x - 5, 146, 0, -1, 1.2);
            stage.Drops(x + 5, 160, x + 5, 372, 5, 0.9, "info", 5, stage.At + 1.2);
        });
    }

    private static LabSetUp Titration()
    {
        const double x = 790, y = 644, rod = 650;
        return new("titration", (590, 20, 900, 670), new LabPart[]
        {
            new("conical flask", 0, (x + 76, 600), (930, 556), "left", Of(Fluid(LabDrawings.InConical(x, y, 176, 160, 46, 52), "pink-soft"), LabDrawings.Conical(x, y, 176, 160, 52)), "alkali with an indicator"),
            new("white tile", 0, (x + 96, y + 5), (930, y + 10), "left", Of(new LabShape(FormattableString.Invariant($"M{x - 100},{y} L{x + 100},{y} L{x + 100},{y + 9} L{x - 100},{y + 9} Z"), "ink", "panel", 2.5))),
            new("stand and clamp", 1, (rod - 7, 300), (560, 300), "right", Of(LabDrawings.Stand(rod, y + 24, 24, 610, 905), LabDrawings.Clamp(rod, x, 170, 13))),
            new("burette", 1, (x + 15, 110), (930, 94), "left", Of(Fluid(FormattableString.Invariant($"M{x - 13},398 L{x + 13},398 L{x + 13},400 L{x + 5},418 L{x + 5},472 L{x + 2},490 L{x - 2},490 L{x - 5},472 L{x - 5},418 L{x - 13},400 Z")), LabDrawings.Burette(x, 40, 360)), "acid", new[] { (x, 232.0, 26.0, 336.0, LabDrawings.Liquid) }),
            new("tap", 2, (x + 25, 444), (930, 444), "left", Of()),
        }, new[]
        {
            "A pipette puts an exact volume into the flask. The white tile lets you see the colour well.", "The burette is filled with the other solution and its level is read.", "The tap lets the solution run in, at the end drop by drop, while the flask is swirled.",
            "At the end point the indicator changes colour: close the tap and read the burette again.",
        }, stage =>
        {
            // The level in the burette falls while the drops run, and the colour in the flask changes at the end.
            double open = stage.Steps[2] + 0.4, shut = stage.Steps[3];
            stage.Change(stage.Drawn["burette"][0], open, x, 308, 26, 184, Math.Max(1.5, shut - open));
            stage.Drops(x, 496, x, 590, Math.Clamp((int)((shut - open) / 0.45), 3, 14), 0.4, "info", 5, open);
            var filled = stage.Path(Fluid(LabDrawings.InConical(x, y, 176, 160, 58, 52), "pink-soft"));
            filled.Show(open + 0.5, "fade", Math.Max(1, shut - open - 0.6));
            var after = stage.Path(Fluid(LabDrawings.InConical(x, y, 176, 160, 58, 52), "teal-soft"));
            after.Show(shut + 0.4, "fade", 0.6);
            stage.Drawn["conical flask"][0].Hide(shut + 0.4, 0.5);
            filled.Hide(shut + 0.4, 0.5);
        });
    }

    private static LabSetUp OverWater()
    {
        const double x = 430, y = 650, jar = 970;
        return new("gas over water", (330, 200, 1190, 660), new LabPart[]
        {
            new("conical flask", 0, (x - 92, 612), (300, 588), "right", Of(Fluid(LabDrawings.InConical(x, y, 200, 210, 56, 50)), LabDrawings.Conical(x, y, 200, 210, 50)), "a solid and an acid"),
            new("trough of water", 1, (1174, 590), (1212, 590), "left", Of(Fluid("M762,520 L1172,520 L1172,646 L762,646 Z"), new LabShape("M758,470 L758,636 Q758,650 772,650 L1162,650 Q1176,650 1176,636 L1176,470", "ink", "none", 4))),
            new("gas jar", 2, (jar + 58, 300), (1070, 284), "left", Of(new LabShape(LabDrawings.Jar(jar, 604, 112, 370, true)), new LabShape($"M{jar - 82},610 L{jar - 24},610 M{jar + 24},610 L{jar + 82},610 M{jar - 78},610 L{jar - 78},648 M{jar + 78},610 L{jar + 78},648", "soft", "none", 6)), null, new[] { (jar, 420.0, 108.0, 366.0, LabDrawings.Liquid) }),
            new("delivery tube", 3, (620, 372), (620, 336), "center", Of(LabDrawings.Stopper(x, 440, 50), LabDrawings.Tube(8, 26, (x, 476), (x, 382), (812, 382), (812, 628), (jar, 628), (jar, 602)))),
        }, new[]
        {
            "The gas is made in the flask.", "The trough holds water.", "The gas jar is full of water and stands upside down on a shelf with a hole.", "The stopper closes the flask: the gas can only leave through the delivery tube.",
            "Bubbles rise into the jar and push the water out. This works for a gas that hardly dissolves in water.",
        }, stage =>
        {
            stage.Change(stage.Drawn["gas jar"][0], stage.At + 0.8, jar, 509, 108, 188, 2.6);
            stage.Drops(jar, 592, jar - 6, 430, 6, 0.8, "accent", 8, stage.At + 0.2, true);
        });
    }

    private static LabSetUp Syringe()
    {
        const double x = 470, y = 640;
        return new("gas syringe", (370, 270, 1360, 650), new LabPart[]
        {
            new("conical flask", 0, (x - 92, 602), (340, 578), "right", Of(Fluid(LabDrawings.InConical(x, y, 200, 210, 56, 50)), LabDrawings.Conical(x, y, 200, 210, 50)), "a solid and an acid"),
            new("gas syringe", 1, (960, 302), (960, 244), "center", Of(new LabShape("M806,308 L824,308 L824,396 L806,396 Z M824,352 L1190,352 M1190,324 L1190,380", "ink", "head", 4), new LabShape("M800,340 L770,340 M800,364 L770,364 M800,340 L800,304 L1130,304 M800,364 L800,400 L1130,400 M1130,290 L1130,414", "ink", "none", 4), new LabShape(string.Join(" ", Enumerable.Range(0, 11).Select(k => $"M{824 + k * 28},400 L{824 + k * 28},{(k % 5 == 0 ? 380 : 388)}")), "ink", "none", 2)), null, new[] { (803.0, 352.0, 4.0, 92.0, "accent-soft") }),
            new("delivery tube", 2, (620, 342), (620, 306), "center", Of(LabDrawings.Stopper(x, 430, 50), LabDrawings.Tube(8, 26, (x, 466), (x, 352), (772, 352)))),
        }, new[]
        {
            "The gas is made in the flask.", "The syringe has marks: they show the volume of the gas.", "The stopper and the tube let no gas out.", "The gas pushes the plunger out. Its volume is read at regular times.",
        }, stage =>
        {
            var parts = stage.Drawn["gas syringe"];
            parts[1].Move(stage.At + 0.3, parts[1].X + stage.On(150, 0).X - stage.On(0, 0).X, parts[1].Y, 2.6);
            stage.Change(parts[0], stage.At + 0.3, 878, 352, 154, 92, 2.6);
        });
    }

    private static LabSetUp Heating()
    {
        const double x = 780, y = 656;
        return new("heating", (660, 130, 900, 666), new LabPart[]
        {
            new("burner", 0, (x + 48, y - 8), (930, y - 16), "left", Of(LabDrawings.Burner(x, y))),
            new("tripod and gauze", 1, (x + 98, 540), (930, 540), "left", Of(LabDrawings.Tripod(x, y, 456, 104), LabDrawings.Gauze(x, 456, 104))),
            new("beaker", 2, (x + 92, 360), (930, 344), "left", Of(Fluid(LabDrawings.InBeaker(x, 446, 180, 110)), LabDrawings.Beaker(x, 446, 180, 180)), "solution"),
        }, new[]
        {
            "The burner stands on a mat that does not burn.", "The gauze on the tripod spreads the heat.", "The beaker stands on the gauze.", "The burner is lit: the water leaves as vapour, and what was dissolved stays.",
        }, stage =>
        {
            foreach (var f in LabDrawings.Flame(x, y - 104, 82)) stage.Path(f).Show(stage.At, "fade", 0.4);
            for (int k = 0; k < 3; k++)
            {
                double sx = x - 46 + k * 46;
                stage.Path(new(FormattableString.Invariant($"M{sx},318 C{sx + 22},288 {sx - 22},262 {sx},232 C{sx + 22},202 {sx - 22},186 {sx},160"), "soft", "none", 4.5)).Show(stage.At + 1 + k * 0.3, "draw", 1.1);
            }
        });
    }

    private static LabSetUp Filtration()
    {
        const double x = 780, y = 656;
        return new("filtration", (640, 90, 920, 666), new LabPart[]
        {
            new("conical flask", 0, (x + 100, 610), (950, 586), "left", Of(LabDrawings.Conical(x, y, 220, 262, 62)), "filtrate"),
            new("funnel", 1, (x + 104, 240), (950, 224), "left", Of(LabDrawings.Funnel(x, 220, 122, 408, 500)), "mixture"),
            new("filter paper", 2, (x - 78, 268), (610, 252), "right", Of(new LabShape(FormattableString.Invariant($"M{x - 106},228 L{x},392 L{x + 106},228"), "soft", "none", 5)), "keeps the residue"),
        }, new[]
        {
            "The clean liquid is collected in the flask.", "The funnel stands in its neck.", "The filter paper is folded to a cone.", "The liquid runs through the paper: the filtrate. The solid stays in it: the residue.",
        }, stage =>
        {
            stage.Path(Fluid(FormattableString.Invariant($"M{x - 74},272 L{x + 74},272 L{x},386 Z"))).Show(stage.At, "fade", 0.5).Hide(stage.At + 3.4, 0.8);
            stage.Path(Fluid(FormattableString.Invariant($"M{x - 26},346 L{x + 26},346 L{x},386 Z"), "warn-soft")).Show(stage.At + 0.4, "fade", 0.8);
            stage.Drops(x + 4, 508, x + 4, 616, 6, 0.55, "info", 6, stage.At + 0.8);
            stage.Path(Fluid(LabDrawings.InConical(x, y, 220, 262, 58, 62))).Show(stage.At + 2, "fade", 1.4);
        });
    }

    public static readonly IReadOnlyList<LabSetUp> All = new[] { Distillation(), Reflux(), Titration(), OverWater(), Syringe(), Heating(), Filtration() };

    // ------------------------------------------------------------------------------------------------ single pieces

    /// <summary>A piece on its own: its drawing with the middle at 0 and the foot at 0, how wide and high it is, and what it is for.</summary>
    internal sealed record Piece(string Name, double W, double H, IReadOnlyList<LabShape> Shapes, string Use);

    // Drawn around (800, 500) of the grid, and moved to their places.
    private const double X = 800, Y = 500;

    public static readonly IReadOnlyList<Piece> Pieces = new Piece[]
    {
        new("beaker", 180, 190, Of(Fluid(LabDrawings.InBeaker(X, Y, 160, 80)), LabDrawings.Beaker(X, Y, 160, 190), new LabShape($"M{X - 80},{Y - 40} L{X - 52},{Y - 40} M{X - 80},{Y - 80} L{X - 52},{Y - 80} M{X - 80},{Y - 120} L{X - 52},{Y - 120}", "soft", "none", 3)), "holds and mixes liquids; its marks are rough"),
        new("conical flask", 180, 210, Of(Fluid(LabDrawings.InConical(X, Y, 180, 210, 60, 50)), LabDrawings.Conical(X, Y, 180, 210, 50)), "is swirled without spilling, as in a titration"),
        new("round flask", 170, 260, Of(Fluid(LabDrawings.InRound(X, Y - 84, 82, Y - 80)), LabDrawings.Round(X, Y - 84, 84, Y - 260)), "is heated evenly, often with a condenser"),
        new("test tube", 50, 210, Of(Fluid($"M{X - 21},{Y - 80} L{X + 21},{Y - 80} L{X + 21},{Y - 22} Q{X + 21},{Y} {X},{Y} Q{X - 21},{Y} {X - 21},{Y - 22} Z"), $"M{X - 29},{Y - 210} L{X - 22},{Y - 204} L{X - 22},{Y - 22} Q{X - 22},{Y} {X},{Y} Q{X + 22},{Y} {X + 22},{Y - 22} L{X + 22},{Y - 204} L{X + 29},{Y - 210}"), "holds small amounts"),
        new("measuring cylinder", 110, 260, Of(Fluid($"M{X - 30},{Y - 130} L{X + 30},{Y - 130} L{X + 30},{Y - 14} L{X - 30},{Y - 14} Z"), $"M{X - 40},{Y - 260} L{X - 30},{Y - 250} L{X - 30},{Y - 14} L{X + 30},{Y - 14} L{X + 30},{Y - 260} M{X - 50},{Y} L{X + 50},{Y} L{X + 42},{Y - 14} L{X - 42},{Y - 14} Z", new LabShape(string.Join(" ", Enumerable.Range(0, 9).Select(k => $"M{X + 30},{Y - 40 - k * 24} L{X + (k % 2 == 0 ? 8 : 16)},{Y - 40 - k * 24}")), "ink", "none", 2.5)), "measures the volume of a liquid"),
        new("burette", 60, 330, Of(Fluid(LabDrawings.InBurette(X, Y - 330, 238, Y - 290)), LabDrawings.Burette(X, Y - 330, 238)), "lets out an exact volume, drop by drop"),
        new("pipette", 50, 330, Of($"M{X - 6},{Y - 330} L{X - 6},{Y - 215} C{X - 24},{Y - 200} {X - 24},{Y - 120} {X - 6},{Y - 105} L{X - 6},{Y - 20} L{X - 2},{Y} M{X + 6},{Y - 330} L{X + 6},{Y - 215} C{X + 24},{Y - 200} {X + 24},{Y - 120} {X + 6},{Y - 105} L{X + 6},{Y - 20} L{X + 2},{Y}", new LabShape($"M{X - 14},{Y - 262} L{X + 14},{Y - 262}", "accent", "none", 3)), "moves one exact volume, up to its mark"),
        new("condenser", 130, 320, Of(LabDrawings.Condenser((X, Y - 280), (X, Y - 50), 30), LabDrawings.Tube(11, 10, (X, Y - 320), (X, Y))), "cools a vapour to a liquid with cold water"),
        new("burner", 120, 200, Of(LabDrawings.Burner(X, Y), LabDrawings.Flame(X, Y - 104, 92)), "heats with a gas flame"),
        new("tripod", 200, 190, Of(LabDrawings.Tripod(X, Y, Y - 184), LabDrawings.Gauze(X, Y - 184)), "holds a vessel on a gauze over the burner"),
        new("stand", 200, 330, Of(LabDrawings.Stand(X - 50, Y, Y - 330, X - 100, X + 90), LabDrawings.Clamp(X - 50, X + 50, Y - 230, 18)), "holds glass with a clamp"),
        new("thermometer", 40, 300, Of(LabDrawings.Thermometer(X, Y - 290, Y - 12, Y - 160)), "measures the temperature"),
        new("funnel", 190, 250, Of(LabDrawings.Funnel(X, Y - 240, 94, Y - 100, Y)), "guides a liquid; with paper it filters"),
        new("gas jar", 130, 250, Of(LabDrawings.Jar(X, Y, 100, 250, false), new LabShape($"M{X - 70},{Y - 258} L{X + 70},{Y - 258}", "soft", "none", 6)), "keeps a gas under a glass plate"),
        new("trough", 260, 130, Of(Fluid($"M{X - 126},{Y - 84} L{X + 126},{Y - 84} L{X + 126},{Y - 4} L{X - 126},{Y - 4} Z"), $"M{X - 130},{Y - 130} L{X - 130},{Y - 14} Q{X - 130},{Y} {X - 116},{Y} L{X + 116},{Y} Q{X + 130},{Y} {X + 130},{Y - 14} L{X + 130},{Y - 130}"), "holds water to collect a gas over it"),
        new("crucible", 140, 130, Of($"M{X - 60},{Y - 100} L{X - 40},{Y - 12} Q{X - 36},{Y} {X - 22},{Y} L{X + 22},{Y} Q{X + 36},{Y} {X + 40},{Y - 12} L{X + 60},{Y - 100} Z M{X - 66},{Y - 108} Q{X},{Y - 128} {X + 66},{Y - 108} Z M{X - 8},{Y - 120} L{X - 8},{Y - 130} L{X + 8},{Y - 130} L{X + 8},{Y - 120}"), "is for heating a solid very strongly"),
        new("evaporating dish", 190, 90, Of(Fluid($"M{X - 74},{Y - 56} L{X + 74},{Y - 56} Q{X + 60},{Y - 4} {X},{Y - 2} Q{X - 60},{Y - 4} {X - 74},{Y - 56} Z"), $"M{X - 96},{Y - 86} L{X - 86},{Y - 80} Q{X - 70},{Y} {X},{Y} Q{X + 70},{Y} {X + 86},{Y - 80} L{X + 96},{Y - 86}"), "is for driving the water off a solution"),
        new("gas syringe", 290, 90, Of(new LabShape($"M{X - 145},{Y - 52} L{X - 122},{Y - 52} M{X - 145},{Y - 34} L{X - 122},{Y - 34} M{X - 122},{Y - 52} L{X - 122},{Y - 80} L{X + 60},{Y - 80} M{X - 122},{Y - 34} L{X - 122},{Y - 6} L{X + 60},{Y - 6} M{X + 60},{Y - 90} L{X + 60},{Y + 4}"), new LabShape($"M{X - 30},{Y - 76} L{X - 14},{Y - 76} L{X - 14},{Y - 10} L{X - 30},{Y - 10} Z M{X - 14},{Y - 43} L{X + 130},{Y - 43} M{X + 130},{Y - 70} L{X + 130},{Y - 16}", "ink", "head", 4)), "measures the volume of a gas"),
    };
}
