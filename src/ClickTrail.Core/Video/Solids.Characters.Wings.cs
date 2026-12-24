namespace ClickTrail.Core.Video;

/// <summary>
/// Two wings on the back: folded they lie down along it, and "flap" opens them, beats them and folds them again. Their joints
/// are drawn to where the beat has them and lag behind by their weight, so they also give way when the body moves.
/// </summary>
internal sealed class FigureWings : FigureWear
{
    /// <summary>Its feathers: how far along the wing each has its root (0 the back, 1 the elbow, 2 the wrist, 3 the end), its length and width, and how far it is spread when the wing is open and when it is folded.</summary>
    private readonly record struct Feather(double Root, double Long, double Wide, double Open, double Folded, int Row);

    private static readonly Feather[] Feathers = Made();
    private const double Pace = 1.45;
    private readonly SoftPoints[] _bones = new SoftPoints[2];
    private readonly FigureTrace _trace;
    private readonly FigureBuild _b;
    private readonly double _k;

    private static Feather[] Made()
    {
        var made = new List<Feather>();
        // Long ones: those of the hand fan out, those of the arm hang down side by side.
        for (int n = 0; n < 9; n++) { double u = n / 8.0; made.Add(new(2.0 + 0.95 * (1 - u), 0.50 - 0.10 * u, 0.074, 8 + 66 * u, 86 + 3 * u, 0)); }
        for (int n = 0; n < 9; n++) { double u = n / 8.0; made.Add(new(1.95 - 1.75 * u, 0.39 - 0.13 * u, 0.080, 78 + 14 * u, 90 + 2 * u, 0)); }
        // Shorter ones lie over their roots.
        for (int n = 0; n < 12; n++) { double u = n / 11.0; made.Add(new(2.75 - 2.5 * u, 0.24 - 0.05 * u, 0.082, 26 + 62 * u, 86 + 4 * u, 1)); }
        for (int n = 0; n < 12; n++) { double u = n / 11.0; made.Add(new(2.55 - 2.35 * u, 0.125, 0.074, 34 + 56 * u, 86 + 4 * u, 2)); }
        return made.ToArray();
    }

    public FigureWings(FigureTrace trace, FigureBuild b)
    {
        (_trace, _b, _k) = (trace, b, trace.Actor.Scale * trace.Actor.Bones.Tall / 1.73);
        for (int s = 0; s < 2; s++)
        {
            int side = s;
            var first = Goals(trace[0].At, 0, side);
            _bones[s] = new SoftPoints
            {
                First = first, Holds = new[] { 0 }, Rounds = 3, Air = 1.2, Settles = 1.5,
                Ties = new SoftPoints.Tie[] { new(0, 1, (first[1] - first[0]).Length), new(1, 2, (first[2] - first[1]).Length), new(2, 3, (first[3] - first[2]).Length) },
                Thick = new double[4], Pull = new[] { 0, 1500.0, 900, 380 },
                Meets = k => { var at = trace[k]; var goals = Goals(at.At, (double)k / SoftPoints.Rate, side); return new SoftFrame(goals[..1], Array.Empty<SoftLimb>(), goals, at.Ground); },
            };
        }
    }

    /// <summary>How far they are open at a moment (0 to 1), and how far they are forward (−1) or back (1) in their beat.</summary>
    internal (double Open, double Beat) Now(double t, double late = 0)
    {
        double open = 0, beat = 0;
        foreach (var (from, to) in _trace.Actor.Flaps)
        {
            double o = FigureFeet.Soft(t - from, 0.55) * (1 - FigureFeet.Soft(t - to, 0.8));
            if (o <= open) continue;
            // They beat only while they are open, and come to rest softly.
            double u = t - late - from - 0.35, much = FigureFeet.Soft(u, 0.4) * (1 - FigureFeet.Soft(t - late - (to - 0.35), 0.5));
            // The stroke forward is quicker than the way back.
            double turn = 2 * Math.PI * Pace * u;
            (open, beat) = (o, much * Math.Sin(turn - 0.35 * Math.Sin(turn)));
        }
        return (open, beat);
    }

    private static double Mix(double folded, double open, double share) => folded + (open - folded) * share;

    /// <summary>Which way is out, which way is up in the wing, and which way it faces, for a part of it that is late in the beat.</summary>
    private (V3 Out, V3 Up, V3 Face) Plane(SolidTurn chest, double t, int side, double late)
    {
        var (open, beat) = Now(t, late);
        double s = FigurePose.Sign(side), back = Mix(38, 24, open) + (beat > 0 ? 34 : 30) * beat * open, a = back * Math.PI / 180;
        // It swings forward and back about a line that leans: forward it also comes down a little.
        var leans = SolidTurn.About(V3.Away, -s * 9 * beat * open);
        V3 way = new(s * Math.Cos(a), Math.Sin(a), 0);
        return (chest.Of(leans.Of(way)), chest.Of(leans.Of(new V3(0, 0.06, 1).Unit)), chest.Of(leans.Of(new V3(-s * Math.Sin(a), Math.Cos(a), 0))));
    }

    /// <summary>Where the joints of a wing would be without their weight: its root, elbow, wrist and end.</summary>
    private V3[] Goals(FigurePlaces p, double t, int side)
    {
        double s = FigurePose.Sign(side), open = Now(t).Open;
        var made = new V3[4];
        V3 root = new(0.045 * _b.Girth * s, 0.112 * _b.Girth, _b.Chest + 0.075 * _b.Girth), chest = new(0, 0.006 * _b.Girth, _b.Chest);
        made[0] = p.Chest + p.ChestTurn.Of((root - chest) * p.Scale);
        (double Long, double Folded, double Open, double Late)[] bones = { (0.20, 74, 40, 0), (0.25, -66, 14, 0.05), (0.19, -84, -8, 0.11) };
        for (int k = 0; k < 3; k++)
        {
            var (outward, up, _) = Plane(p.ChestTurn, t, side, bones[k].Late);
            double a = Mix(bones[k].Folded, bones[k].Open, open) * Math.PI / 180;
            made[k + 1] = made[k] + (outward * Math.Cos(a) + up * Math.Sin(a)) * (bones[k].Long * _k);
        }
        return made;
    }

    internal override IReadOnlyList<SoftPoints> Soft => _bones;

    public override IEnumerable<(string, SolidMesh, SolidMaterial)> Parts(double t, V3 root)
    {
        var p = _trace.Actor.At(t).Places;
        for (int side = 0; side < 2; side++) yield return ("wings", Wing(p, t, side, root), Hair);
    }

    private const int Along = 6;

    private SolidMesh Wing(FigurePlaces p, double t, int side, V3 root)
    {
        var bones = _bones[side].At(t);
        double open = Now(t).Open;
        var points = new List<(V3 At, V3 Way)>();
        var faces = new List<int>();
        for (int n = 0; n < Feathers.Length; n++)
        {
            var f = Feathers[n];
            int bone = Math.Min(2, (int)f.Root);
            double u = f.Root - bone;
            // It hangs where the bones really are; how it is turned follows the beat a little later, the more so the further out it is.
            var (outward, up, face) = Plane(p.ChestTurn, t, side, 0.05 + 0.035 * f.Root);
            V3 lies = (bones[bone + 1] - bones[bone]).Unit, wing = (bones[3] - bones[0]).Unit;
            V3 at = bones[bone].To(bones[bone + 1], u);
            // Down in the wing, as the bones have it now.
            V3 out2 = (outward * 0.6 + (wing - up * wing.Dot(up)).Unit * 0.4).Unit;
            if (out2.Length < 0.5) out2 = outward;
            V3 facing = up.Cross(out2) is var x && x.Dot(face) < 0 ? -x.Unit : x.Unit;
            double a = Mix(f.Folded, f.Open, open) * Math.PI / 180, spread = Mix(0.62, 1, open), length = f.Long * _k * Mix(f.Row == 0 ? 1.08 : 1, 1, open);
            V3 along = (out2 * Math.Cos(a) - up * Math.Sin(a)).Unit, across = facing.Cross(along).Unit * (side == 0 ? 1 : -1);
            // Each lies a little under the next one, and the short ones on top, on both sides of the wing.
            double under = (n % 21) * 0.0007;
            for (int over = f.Row == 0 ? 0 : -1; over <= (f.Row == 0 ? 0 : 1); over += 2)
            {
                V3 lift = facing * ((over * (0.004 + 0.004 * f.Row) + under * (over == 0 ? 1 : over)) * _k);
                Leaf(points, faces, at + lift, along, across, facing, length, f.Wide * _k * spread, over == 0 ? 0 : over);
            }
        }
        // The arm of the wing itself, under the smallest feathers.
        var all = new float[points.Count * SolidMesh.Stride];
        for (int k = 0; k < points.Count; k++) SoftMesh.Point(all, k, points[k].At - root, points[k].Way);
        return SoftMesh.Of($"wing {side}", all, faces.ToArray());
    }

    /// <summary>One feather: a slim leaf, round at its end, a little bent, with two sides.</summary>
    private static void Leaf(List<(V3, V3)> points, List<int> faces, V3 at, V3 along, V3 across, V3 facing, double length, double wide, int bends)
    {
        int first = points.Count;
        for (int face = 0; face < 2; face++)
            for (int k = 0; k <= Along; k++)
            {
                double u = (double)k / Along, w = wide / 2 * Math.Min(1, 0.45 + 1.5 * u) * Math.Sqrt(Math.Max(0, 1 - Math.Pow(Math.Max(0, (u - 0.72) / 0.28), 2)));
                V3 middle = at + along * (length * u) - facing * (0.05 * length * u * u * (bends == 0 ? 0.6 : bends));
                V3 way = (facing + along * (0.1 * u)).Unit * (face == 0 ? 1 : -1);
                for (int c = -1; c <= 1; c++)
                    // Its middle is a little higher than its edges, like a roof.
                    points.Add((middle + across * (w * c) + facing * ((c == 0 ? 0.0022 : 0) * (face == 0 ? 1 : -1) * wide / 0.075 + (face == 0 ? 0.0006 : -0.0006)), (way + across * (0.28 * c)).Unit));
            }
        int each = (Along + 1) * 3;
        for (int face = 0; face < 2; face++)
            for (int k = 0; k < Along; k++)
                for (int c = 0; c < 2; c++)
                {
                    int a = first + face * each + k * 3 + c, b = a + 1, d = a + 3, e = a + 4;
                    // The way round is told by the way the piece faces.
                    V3 turn = (points[b].Item1 - points[a].Item1).Cross(points[d].Item1 - points[a].Item1);
                    if (turn.Dot(points[a].Item2) >= 0) faces.AddRange(new[] { a, b, e, a, e, d }); else faces.AddRange(new[] { a, e, b, a, d, e });
                }
    }
}
