namespace ClickTrail.Core.Video;

/// <summary>A turn, a move and a stretch in the plane (x' = A x + C y + E, y' = B x + D y + F), for joining parts.</summary>
public readonly record struct RigMatrix(double A, double B, double C, double D, double E, double F)
{
    public static readonly RigMatrix Identity = new(1, 0, 0, 1, 0, 0);
    public static RigMatrix Move(double x, double y) => new(1, 0, 0, 1, x, y);
    public static RigMatrix Turn(double radians) => new(Math.Cos(radians), Math.Sin(radians), -Math.Sin(radians), Math.Cos(radians), 0, 0);
    public static RigMatrix Stretch(double x, double y) => new(x, 0, 0, y, 0, 0);

    /// <summary>This, then <paramref name="m"/> applied inside it (this × m).</summary>
    public RigMatrix Then(RigMatrix m) => new(
        A * m.A + C * m.B, B * m.A + D * m.B,
        A * m.C + C * m.D, B * m.C + D * m.D,
        A * m.E + C * m.F + E, B * m.E + D * m.F + F);

    public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

    public RigMatrix Inverse()
    {
        double det = A * D - B * C;
        if (Math.Abs(det) < 1e-12) return Identity;
        double a = D / det, b = -B / det, c = -C / det, d = A / det;
        return new(a, b, c, d, -(a * E + c * F), -(b * E + d * F));
    }
}

/// <summary>Circle and oval, a rod with round ends, a box with round corners, or a many-sided shape.</summary>
public enum RigShapeKind { Ellipse, Capsule, Box, Polygon }

/// <summary>
/// A shape of a drawn part, in the art's own coordinates: Ellipse [cx, cy, rx, ry]; Capsule [x1, y1, x2, y2] with
/// <see cref="Radius"/>; Box [x, y, w, h] with <see cref="Radius"/> corners; Polygon [x1, y1, x2, y2, …]. Its fill is a
/// colour slot of the character ("skin", "hair", "shirt", "trousers", "shoes") or a colour ("#2A2230").
/// </summary>
public sealed record RigShape(RigShapeKind Kind, string Fill, double[] Points, double Radius = 0, bool Outline = true);

/// <summary>
/// A part of a cut-out character: its drawing turns about <see cref="Pivot"/> (in the art's coordinates), which sits
/// where it is drawn on its parent. A soft part (a tail, a sleeve, hair) swings after the body and settles.
/// </summary>
public sealed class RigPart
{
    public required string Name { get; init; }
    public int Parent { get; init; } = -1;
    public (double X, double Y) Pivot { get; init; }
    public double Z { get; init; }
    public bool Soft { get; init; }
    /// <summary>The author's picture of it, its top left at <see cref="Offset"/>; or the sample's shapes.</summary>
    public string? Image { get; init; }
    public (double X, double Y) Offset { get; init; }
    public IReadOnlyList<RigShape> Shapes { get; init; } = Array.Empty<RigShape>();
    /// <summary>Other drawings of it by name ("fist", "point", or a view), each a picture or shapes.</summary>
    public IReadOnlyDictionary<string, string> ImageSwaps { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, IReadOnlyList<RigShape>> ShapeSwaps { get; init; } = new Dictionary<string, IReadOnlyList<RigShape>>();
}

/// <summary>
/// A cut-out character in one view: its parts, the ground under its feet and the top of its head (art coordinates,
/// y down), and its colours. Parts are found by name: hips, torso, head, upperArmL, forearmL, handL, thighL, shinL,
/// footL (and R); "L" is the one on the left of the drawing.
/// </summary>
public sealed class Rig
{
    public required IReadOnlyList<RigPart> Parts { get; init; }
    public double Ground { get; init; }
    public double Top { get; init; }
    public double Height => Ground - Top;
    public IReadOnlyDictionary<string, string> Colours { get; init; } = new Dictionary<string, string>();
    /// <summary>The view drawn ("front", "three-quarter", "side", "back"); a sample has all four.</summary>
    public string View { get; init; } = "front";
    /// <summary>Where the mouth is (art coordinates): a sample's face is drawn there, the author's mouth pictures too.</summary>
    public (double X, double Y) MouthAt { get; init; }
    /// <summary>How wide the mouth is drawn, in the art's units.</summary>
    public double MouthWidth { get; init; } = 7;
    /// <summary>A sample's eyes: where each is and how wide (a far eye seen from the side is narrower).</summary>
    public IReadOnlyList<(double X, double Y, double Wide)> Eyes { get; init; } = Array.Empty<(double, double, double)>();
    public bool Sample { get; init; }
    /// <summary>
    /// Drawn as a caricature: ink lines thicker on the side away from the light, each shape lit from above left with
    /// a darker edge, and heavy-lidded eyes that look calm and dry until the face says otherwise.
    /// </summary>
    public bool Toon { get; init; }

    private Dictionary<string, int>? _index;
    public int this[string name] => (_index ??= Parts.Select((p, i) => (p.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase))
        .TryGetValue(name, out var i) ? i : -1;
    public bool Has(params string[] names) => names.All(n => this[n] >= 0);
    public int Root => Parts.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Parent < 0).i;

    /// <summary>
    /// Where every part is, its parts turned by <paramref name="angles"/> (radians, each from how it is drawn), in the
    /// art's coordinates with the root moved by <paramref name="rootMove"/>: the matrix that takes a part's art
    /// coordinates to where it is drawn.
    /// </summary>
    public RigMatrix[] Place(IReadOnlyList<double> angles, (double X, double Y) rootMove, double rootTurn = 0)
    {
        var placed = new RigMatrix[Parts.Count];
        var done = new bool[Parts.Count];
        RigMatrix Of(int i)
        {
            if (done[i]) return placed[i];
            var p = Parts[i];
            double turn = (i < angles.Count ? angles[i] : 0) + (p.Parent < 0 ? rootTurn : 0);
            // Into the parent: to where the pivot is drawn, turned about it, and back.
            var local = RigMatrix.Move(p.Pivot.X, p.Pivot.Y).Then(RigMatrix.Turn(turn)).Then(RigMatrix.Move(-p.Pivot.X, -p.Pivot.Y));
            var outer = p.Parent >= 0 ? Of(p.Parent) : RigMatrix.Move(rootMove.X, rootMove.Y);
            done[i] = true;
            return placed[i] = outer.Then(local);
        }
        for (int i = 0; i < Parts.Count; i++) Of(i);
        return placed;
    }

    /// <summary>The sum of the turns of a part and the parts it hangs from.</summary>
    public double WorldTurn(int part, IReadOnlyList<double> angles, double rootTurn = 0)
    {
        double sum = 0;
        for (int i = part; i >= 0; i = Parts[i].Parent) sum += (i < angles.Count ? angles[i] : 0) + (Parts[i].Parent < 0 ? rootTurn : 0);
        return sum;
    }

    public double Length(string from, string to)
    {
        int a = this[from], b = this[to];
        if (a < 0 || b < 0) return 0;
        return Math.Sqrt(Sq(Parts[b].Pivot.X - Parts[a].Pivot.X) + Sq(Parts[b].Pivot.Y - Parts[a].Pivot.Y));
    }

    private static double Sq(double v) => v * v;
}

/// <summary>Bones: a two-part limb that reaches a point, bending its middle joint to the side asked for.</summary>
public static class RigBones
{
    /// <summary>
    /// The directions (radians) of the two bones of a limb from <paramref name="b"/> with lengths
    /// <paramref name="upper"/> and <paramref name="lower"/> so that its end reaches <paramref name="target"/>, or comes
    /// as near as it can, straight towards it. The middle joint goes to the side of the line from the base to the target
    /// that <paramref name="bend"/> points to.
    /// </summary>
    public static (double Upper, double Lower, (double X, double Y) Middle, (double X, double Y) End) Reach(
        (double X, double Y) b, double upper, double lower, (double X, double Y) target, (double X, double Y) bend)
    {
        double dx = target.X - b.X, dy = target.Y - b.Y, d = Math.Sqrt(dx * dx + dy * dy);
        double toward = d < 1e-9 ? Math.Atan2(bend.Y, bend.X) : Math.Atan2(dy, dx);
        d = Math.Clamp(d, Math.Abs(upper - lower) + 1e-6, upper + lower - 1e-6);
        double cos = Math.Clamp((upper * upper + d * d - lower * lower) / (2 * upper * d), -1, 1);
        double open = Math.Acos(cos);
        // The side of the line the bend hint is on picks which of the two ways the joint bends.
        double side = Math.Sign(Math.Cos(toward) * bend.Y - Math.Sin(toward) * bend.X);
        if (side == 0) side = 1;
        double first = toward + side * open;
        var middle = (b.X + upper * Math.Cos(first), b.Y + upper * Math.Sin(first));
        var end = (b.X + d * Math.Cos(toward), b.Y + d * Math.Sin(toward));
        double second = Math.Atan2(end.Item2 - middle.Item2, end.Item1 - middle.Item1);
        return (first, second, middle, end);
    }
}
