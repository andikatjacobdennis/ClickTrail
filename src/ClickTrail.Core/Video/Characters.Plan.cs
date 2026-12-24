namespace ClickTrail.Core.Video;

/// <summary>
/// How a drawn character looks at a moment: the view drawn, where it stands, each part's turn, its face and colours.
/// A point of its art (ax, ay) is on the screen at x = X·width + Facing·Squash.X·(ax − Anchor.X)·scale and
/// y = Floor·height + Squash.Y·(ay − Anchor.Y)·scale, with scale = Size·height / Rig.Height.
/// </summary>
public sealed record StagePose
{
    public required Rig Rig { get; init; }
    public double X { get; init; }
    public int Facing { get; init; } = 1;
    public (double X, double Y) Squash { get; init; } = (1, 1);
    public (double X, double Y) Move { get; init; }
    public required double[] Angles { get; init; }
    public (double X, double Y) Anchor { get; init; }
    public double Size { get; init; }
    public IReadOnlyDictionary<int, string> Drawings { get; init; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<int, double> Layers { get; init; } = new Dictionary<int, double>();
    public Face Face { get; init; }
    /// <summary>How open each eye is (0 shut … 1), the left and right of the drawing.</summary>
    public double EyeL { get; init; } = 1;
    public double EyeR { get; init; } = 1;
    public double BrowL { get; init; }
    public double BrowR { get; init; }
    /// <summary>Where the eyes look, on the screen: −1 … 1 across and down; (0, 0) at the viewer.</summary>
    public (double X, double Y) Gaze { get; init; }
    public string Mouth { get; init; } = "rest";
    public bool Talking { get; init; }
    /// <summary>How far the mouth is open, 0 to 1, when a film moves it (see <see cref="FaceFilm"/>); else <see cref="Mouth"/> tells its shape.</summary>
    public double? MouthOpen { get; init; }
    /// <summary>How far the face is turned to the side and down on the head: −1 to 1, as the art is drawn.</summary>
    public (double X, double Y) Turned { get; init; }
    public IReadOnlyDictionary<string, (byte R, byte G, byte B)> Colours { get; init; } = new Dictionary<string, (byte, byte, byte)>();

    /// <summary>Where a point of the art is, as shares of the frame (x of its width, y of its height), for a frame of this shape.</summary>
    public (double X, double Y) OnScreen(double ax, double ay, double aspect, double floor)
    {
        double s = Size / Rig.Height;
        return (X + Facing * Squash.X * (ax - Anchor.X) * s / aspect, floor + Squash.Y * (ay - Anchor.Y) * s);
    }

    /// <summary>The art point at a place of the frame (shares), the inverse of <see cref="OnScreen"/>.</summary>
    public (double X, double Y) InArt(double x, double y, double aspect, double floor)
    {
        double s = Size / Rig.Height;
        return (Anchor.X + (x - X) * aspect / (Facing * Squash.X * s), Anchor.Y + (y - floor) / (Squash.Y * s));
    }
}

/// <summary>A stage scene worked out: when each step happens, and how each character and prop is at any moment.</summary>
public sealed partial class StagePlan
{
    internal StagePlan(Stage stage, double aspect) { Stage = stage; Aspect = aspect; }

    public Stage Stage { get; }
    public double Aspect { get; }
    public IReadOnlyList<string> Names => Actors.Select(a => a.Name).ToList();
    internal List<Actor> Actors { get; } = new();
    public (double Start, double End)[] StepTimes { get; internal set; } = Array.Empty<(double, double)>();
    public IReadOnlyList<string> Notes { get; internal set; } = Array.Empty<string>();
    public IReadOnlyList<(double At, string Sound)> Sounds { get; internal set; } = Array.Empty<(double, string)>();
    public double Last { get; internal set; }
    internal Dictionary<string, List<(double At, int Holder, string Hand)>> PropTimes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Who holds a prop at a moment, in which hand ("L" or "R"); a holder of −1 means it lies at its "at" (or is not there).</summary>
    public (int Holder, string Hand) PropAt(string prop, double t)
    {
        if (!PropTimes.TryGetValue(prop, out var times)) return (-1, "");
        var last = times.LastOrDefault(x => x.At <= t + 1e-9);
        return times.Count == 0 || last.At > t + 1e-9 ? (-1, "") : (last.Holder, last.Hand);
    }

    internal sealed class Travel
    {
        public double T0, T1, X0, X1, StepTime, Lead, Lift, Bob;
        public int Swings, Facing;
        public bool Run, InPlace;
    }

    internal sealed class Jump
    {
        public double T0, Height, X0, X1, Air;
        public double End => T0 + 0.28 + Air + 0.45;
    }

    internal sealed class ArmAction
    {
        public double T0, T1;
        public required string Kind;
        public bool Left, Right, Hold;
        public string? Target;
        public (double X, double Y)? Point;
        public string? Prop;
        public Dictionary<int, double>? Angles;
        public double Apex;
        public int Other = -1;
    }

    internal sealed class Actor
    {
        public required string Name;
        public required StageCharacter Spec;
        public required Dictionary<string, Rig> Rigs;
        public double Theta0, X0;
        public readonly List<(double At, double Theta)> Turns = new();
        public readonly List<Travel> Travels = new();
        public readonly List<Jump> Jumps = new();
        public readonly List<ArmAction> Arms = new();
        public readonly List<(double At, double Until, string? Target, (double X, double Y)? Point)> Looks = new();
        public readonly List<(double T0, bool Shake)> Nods = new();
        public readonly List<(double At, Face Face)> Feels = new();
        public readonly List<(double T0, double T1, Face Face, double Weight)> Reacts = new();
        public readonly List<double> Blinks = new();
        public readonly List<(double T0, double T1, bool Left)> Winks = new();
        public readonly List<(double T0, double T1, double L, double R)> Brows = new();
        public readonly List<(double T0, double T1)> Speaking = new();
        public readonly List<(double At, string Shape)> Shapes = new();
        public readonly List<(double T0, double T1, string Shape)> MouthBy = new();
        public readonly List<(double At, string Slot, (byte R, byte G, byte B) Colour)> Colours = new();
        public readonly List<(double At, string Part, string? Drawing, string? Layer)> Swaps = new();
        public float[] Lean = Array.Empty<float>();
        public Dictionary<string, float[]> Soft = new(StringComparer.OrdinalIgnoreCase);
        public Rig Front => Rigs.GetValueOrDefault("front") ?? Rigs.Values.First();
    }
}
