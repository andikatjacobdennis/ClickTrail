namespace ClickTrail.Core.Video;

/// <summary>
/// A punch-in: the picture jumps closer on a cut, as an editor hides a jump within the same shot. With "transition":
/// "cut" on a scene that carries on from the same screen, the join is not seen.
/// </summary>
public sealed class PunchIn
{
    /// <summary>How much closer (1.15 = 15 % closer).</summary>
    public double Scale { get; set; } = 1.15;
    /// <summary>When it jumps in, in seconds of the scene's action: 0 on the cut into the scene.</summary>
    public double At { get; set; }
    /// <summary>What to keep in the middle, in screenshot pixels: the scene's click or focus when not given.</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
}

/// <summary>The picture stops while a call-out explains what is on it, then it plays on.</summary>
public sealed class FreezeFrame
{
    /// <summary>When the picture stops, in seconds of the scene's action.</summary>
    public double At { get; set; }
    /// <summary>How long it stays stopped.</summary>
    public double Seconds { get; set; } = 3;
    /// <summary>What the call-out says.</summary>
    public string? Text { get; set; }
    /// <summary>What the call-out points at, in screenshot pixels; it sits low in the middle when not given.</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
}

/// <summary>A stretch of the scene's action played faster, easing into and out of the faster speed.</summary>
public sealed class SpeedUp
{
    /// <summary>Where the faster stretch starts and ends, in seconds of the scene's action.</summary>
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>How much faster (4 = four times).</summary>
    public double Rate { get; set; } = 4;
    /// <summary>Seconds of the action spent easing up to speed and back down; 0 jumps straight to it.</summary>
    public double Ramp { get; set; } = 1;
    /// <summary>A small "4×" badge in the corner while it plays faster.</summary>
    public bool Badge { get; set; } = true;
}

/// <summary>
/// A scene's own clock when its action is stopped (freeze frames) or played faster (speed-ups): maps the time the
/// viewer sees (seconds into the scene) to the time of the action (where overlays, zooms, clicks and the hand are
/// placed), and back. The narration, captions and presenter keep the viewer's time.
/// </summary>
public sealed class SceneClock
{
    // Corners of the mapping, in order: between two, the action runs at a steady speed. A freeze is two corners at
    // the same action time.
    private readonly double[] _action, _seen;

    public IReadOnlyList<FreezeFrame> Freezes { get; }
    public IReadOnlyList<SpeedUp> SpeedUps { get; }

    /// <summary>The clock of a scene; null when its action plays as it is.</summary>
    public static SceneClock? For(Scene s) =>
        s.TimeCurve is { Count: > 1 } curve ? new SceneClock(curve, s.ActionFrom ?? 0)
        : s.Freezes is { Count: > 0 } || s.SpeedUps is { Count: > 0 } || s.Cuts is { Count: > 0 } || s.ActionFrom is > 0
            ? new SceneClock(s.Freezes ?? new(), s.SpeedUps ?? new(), s.ActionFrom ?? 0, s.Cuts) : null;

    /// <summary>Where the viewer's first moment falls on the action's own clock (a clip shown from part way in).</summary>
    private readonly double _shift;

    /// <summary>Easing pieces per ramp: enough that the speed changes smoothly frame to frame.</summary>
    private const int RampPieces = 24;

    /// <summary>Parts are left out: at a cut the action jumps while the viewer's time stands still.</summary>
    private readonly bool _jumps;

    /// <summary>
    /// The first <paramref name="seconds"/> of the action in pieces of one steady speed each, in the order they are seen: when a piece
    /// starts for the viewer and in the action, and how long it lasts for each. A freeze is a piece in which the action stands still.
    /// </summary>
    public static IReadOnlyList<(double Seen, double Action, double Lasts, double Plays)> Pieces(SceneClock? clock, double seconds)
    {
        if (clock is null) return new[] { (0.0, 0.0, seconds, seconds) };
        var pieces = new List<(double, double, double, double)>();
        for (int k = 1; k <= clock._action.Length; k++)
        {
            double a0 = clock._action[k - 1], s0 = clock._seen[k - 1];
            if (a0 >= seconds) break;
            // After the last corner it goes on as it is.
            double a1 = k < clock._action.Length ? clock._action[k] : seconds, s1 = k < clock._seen.Length ? clock._seen[k] : s0 + Math.Max(0, seconds - a0);
            if (s1 - s0 < 1e-9) continue;   // a cut
            if (a1 > seconds) (s1, a1) = (s0 + (s1 - s0) * (seconds - a0) / (a1 - a0), seconds);
            double skipped = Math.Max(0, clock._shift - s0);
            if (skipped >= s1 - s0) continue;
            double share = skipped / (s1 - s0);
            pieces.Add((s0 + skipped - clock._shift, a0 + (a1 - a0) * share, (s1 - s0) * (1 - share), (a1 - a0) * (1 - share)));
        }
        return pieces;
    }

    private SceneClock(List<FreezeFrame> freezes, List<SpeedUp> speedUps, double from, List<StretchCut>? cuts = null)
    {
        Freezes = freezes.OrderBy(f => f.At).ToList();
        SpeedUps = speedUps.Where(u => u.End > u.Start).OrderBy(u => u.Start).ToList();
        var action = new List<double> { 0 };
        var seen = new List<double> { 0 };
        double a = 0, s = 0;
        void Corner() { action.Add(a); seen.Add(s); }
        void To(double target, double rate)
        {
            if (target <= a) return;
            s += (target - a) / rate;
            a = target;
            Corner();
        }
        var events = Freezes.Select(f => (At: f.At, Freeze: (FreezeFrame?)f, Up: (SpeedUp?)null, Cut: (StretchCut?)null))
            .Concat(SpeedUps.Select(u => (At: u.Start, Freeze: (FreezeFrame?)null, Up: (SpeedUp?)u, Cut: (StretchCut?)null)))
            .Concat((cuts ?? new()).Where(c => c.End > c.Start && c.Start >= 0).Select(c => (At: c.Start, Freeze: (FreezeFrame?)null, Up: (SpeedUp?)null, Cut: (StretchCut?)c)))
            .OrderBy(e => e.At).ToList();
        _jumps = cuts is { Count: > 0 };
        foreach (var (at, freeze, up, cut) in events)
        {
            if (at < a) continue;                   // overlaps the one before: the checks report it
            To(at, 1);
            if (cut is not null)
            {
                a = cut.End;
                Corner();
                continue;
            }
            if (freeze is not null)
            {
                s += Math.Max(0, freeze.Seconds);
                Corner();
                continue;
            }
            double rate = Math.Max(1, up!.Rate), ramp = Math.Clamp(up.Ramp, 0, (up.End - up.Start) / 2);
            for (int k = 0; k < RampPieces && ramp > 0; k++)
                To(up.Start + ramp * (k + 1) / RampPieces, 1 + (rate - 1) * Smooth((k + 0.5) / RampPieces));
            To(up.End - ramp, rate);
            for (int k = 0; k < RampPieces && ramp > 0; k++)
                To(up.End - ramp + ramp * (k + 1) / RampPieces, 1 + (rate - 1) * Smooth(1 - (k + 0.5) / RampPieces));
        }
        _action = action.ToArray();
        _seen = seen.ToArray();
        _shift = from > 0 ? BaseSeen(from) : 0;
    }

    /// <summary>True when a curve sets the action's time: it may hold, or go back, so a moment can be seen more than once.</summary>
    private readonly bool _curved;

    /// <summary>
    /// A clock from points of a curve. Between them the action goes smoothly and never past them: where it stops or turns
    /// it slows to a stop first.
    /// </summary>
    private SceneClock(List<double[]> curve, double from)
    {
        (Freezes, SpeedUps, _curved) = (Array.Empty<FreezeFrame>(), Array.Empty<SpeedUp>(), true);
        var points = curve.OrderBy(p => p[0]).Select(p => (Seen: p[0], Action: p[1])).ToList();
        // Before its first point the action leads up to it as usual.
        if (points[0].Seen > 1e-6) points.Insert(0, (0, Math.Max(0, points[0].Action - points[0].Seen)));
        int n = points.Count;
        var slope = new double[n - 1];
        for (int k = 0; k < n - 1; k++) slope[k] = (points[k + 1].Action - points[k].Action) / Math.Max(1e-6, points[k + 1].Seen - points[k].Seen);
        var speed = new double[n];
        (speed[0], speed[n - 1]) = (slope[0], slope[n - 2]);
        for (int k = 1; k < n - 1; k++)
        {
            double a = slope[k - 1], b = slope[k], wa = points[k].Seen - points[k - 1].Seen, wb = points[k + 1].Seen - points[k].Seen;
            speed[k] = a * b <= 0 ? 0 : (3 * (wa + wb)) / ((2 * wb + wa) / a + (wb + 2 * wa) / b);
        }
        var action = new List<double> { points[0].Action };
        var seen = new List<double> { points[0].Seen };
        for (int k = 0; k < n - 1; k++)
        {
            double w = points[k + 1].Seen - points[k].Seen;
            for (int i = 1; i <= RampPieces; i++)
            {
                double u = i / (double)RampPieces, u2 = u * u, u3 = u2 * u;
                action.Add(slope[k] == 0 ? points[k].Action
                    : (2 * u3 - 3 * u2 + 1) * points[k].Action + (u3 - 2 * u2 + u) * w * speed[k] + (3 * u2 - 2 * u3) * points[k + 1].Action + (u3 - u2) * w * speed[k + 1]);
                seen.Add(points[k].Seen + w * u);
            }
        }
        (_action, _seen) = (action.ToArray(), seen.ToArray());
        _shift = from > 0 ? BaseSeen(from) : 0;
    }

    private static double Smooth(double u) => u * u * (3 - 2 * u);

    /// <summary>The time of the action at <paramref name="seen"/> seconds into the scene.</summary>
    public double Action(double seen) => BaseAction(seen + _shift);

    /// <summary>When the viewer sees the action's moment <paramref name="action"/> (the start of a freeze at its moment).</summary>
    public double Seen(double action) => BaseSeen(action) - _shift;

    private double BaseAction(double seen)
    {
        // At a cut the picture after it shows at once (a frame's time may be a hair before the cut's), also when the scene begins with one.
        if (_jumps) seen += 1e-7;
        if (seen <= 0) return _curved ? _action[0] + seen : seen;
        int j = FirstAtLeast(_seen, seen);
        if (j >= _seen.Length) return _action[^1] + (seen - _seen[^1]);
        if (j == 0) return seen;
        double s0 = _seen[j - 1], s1 = _seen[j];
        return s1 <= s0 ? _action[j] : _action[j - 1] + (_action[j] - _action[j - 1]) * (seen - s0) / (s1 - s0);
    }

    private double BaseSeen(double action)
    {
        if (_curved)
        {
            // The first time the moment is reached; one before the start of the curve is seen before the scene.
            if (action < _action[0] && Array.TrueForAll(_action, a => a > action)) return action - _action[0];
            for (int k = 1; k < _action.Length; k++)
            {
                double p = _action[k - 1], q = _action[k];
                if (action == p) return _seen[k - 1];
                if ((action - p) * (action - q) <= 0 && p != q) return _seen[k - 1] + (_seen[k] - _seen[k - 1]) * (action - p) / (q - p);
            }
            return _seen[^1] + (action - _action[^1]);
        }
        if (action <= 0) return action;
        int j = FirstAtLeast(_action, action);
        if (j >= _action.Length) return _seen[^1] + (action - _action[^1]);
        if (_action[j] == action) return _seen[j];
        double a0 = _action[j - 1], a1 = _action[j];
        return _seen[j - 1] + (_seen[j] - _seen[j - 1]) * (action - a0) / (a1 - a0);
    }

    /// <summary>How fast the action plays at <paramref name="seen"/>: 0 while frozen, 1 as it is, 4 four times faster.</summary>
    public double Rate(double seen)
    {
        seen += _shift;
        if (seen < 0) return 1;
        int j = FirstAtLeast(_seen, seen + 1e-9);
        if (j >= _seen.Length || j == 0) return 1;
        double ds = _seen[j] - _seen[j - 1];
        return ds <= 0 ? 1 : (_action[j] - _action[j - 1]) / ds;
    }

    /// <summary>The freeze showing at <paramref name="seen"/> and how long it has shown, or null.</summary>
    public (FreezeFrame Freeze, double Since)? FrozenAt(double seen)
    {
        foreach (var f in Freezes)
        {
            double from = Seen(f.At);
            if (seen >= from && seen < from + f.Seconds) return (f, seen - from);
        }
        return null;
    }

    /// <summary>The speed-up playing at <paramref name="seen"/>, or null.</summary>
    public SpeedUp? SpeedUpAt(double seen)
    {
        foreach (var u in SpeedUps)
            if (seen >= Seen(u.Start) && seen < Seen(u.End)) return u;
        return null;
    }

    private static int FirstAtLeast(double[] values, double v)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (values[mid] < v) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
