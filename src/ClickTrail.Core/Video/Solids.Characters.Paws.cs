namespace ClickTrail.Core.Video;

/// <summary>How a four-legged animal rests.</summary>
internal enum BeastRest { Stands, Sits, Lies }

/// <summary>Where a paw is at one moment.</summary>
/// <param name="At">The ground under the middle of its pad, or that place in the air.</param>
/// <param name="Swings">How far it is on its way to its next place (0 to 1); 0 when it stands.</param>
/// <param name="Far">How far that way is.</param>
internal readonly record struct BeastPaw(V3 At, double Yaw, double Swings = 0, double Far = 0);

/// <summary>How the body of a four-legged animal is carried at a moment.</summary>
internal readonly record struct BeastCarriage(V3 At, double Yaw)
{
    /// <summary>How much lower it is than when it stands, in its own measure, and how far it is tipped: the front up, in degrees.</summary>
    public double Low { get; init; }
    public double Pitch { get; init; }
    /// <summary>How far it sits, and how far it lies (0 to 1).</summary>
    public double Sits { get; init; }
    public double Lies { get; init; }
    /// <summary>How far it is on its way (0 it stands, 1 it goes), and in which part of its round of steps.</summary>
    public double Goes { get; init; }
    public double Round { get; init; }
    /// <summary>How far it trots.</summary>
    public double Trots { get; init; }
    /// <summary>How high it is in the air.</summary>
    public double Flies { get; init; }
}

/// <summary>What the four paws do for a while: left and right behind, left and right in front.</summary>
internal sealed record BeastSteps(IReadOnlyList<FigurePlant>[] Plants, Func<double, BeastCarriage> Body)
{
    /// <summary>How high a paw is lifted on its way.</summary>
    public double Lift { get; init; }
    /// <summary>How high the whole animal is in the air, and how far it draws its paws up there.</summary>
    public Func<double, double>? Flies { get; init; }
    public double Tuck { get; init; }

    public BeastPaw Paw(int paw, double t)
    {
        var plants = Plants[paw];
        int k = plants.Count - 1;
        while (k > 0 && plants[k].From > t) k--;
        var p = plants[k];
        if (t <= p.To || k + 1 >= plants.Count) return new(p.At, p.Yaw);
        var n = plants[k + 1];
        // It sets out softly and is still again when it touches the ground: so it does not slide.
        double u = (t - p.To) / (n.From - p.To), goes = u - Math.Sin(2 * Math.PI * u) / (2 * Math.PI), up = Math.Pow(Math.Sin(Math.PI * u), 1.25);
        V3 at = p.At.To(n.At, goes);
        double over = 0.6 * Math.Abs(n.At.Z - p.At.Z), high = Flies is null ? (Lift + over) * up : Flies(t) + Tuck * up;
        return new(at with { Z = at.Z + high }, p.Yaw + (n.Yaw - p.Yaw) * goes, u, (n.At - p.At).Length);
    }
}

/// <summary>A way of going on four legs.</summary>
/// <param name="Stands">How much of each round a paw stands.</param>
/// <param name="Sets">When in the round each sets down: left and right behind, left and right in front.</param>
/// <param name="Long">How far a round goes, in the measure of the dog as it was made.</param>
/// <param name="Each">How long a round takes.</param>
internal sealed record BeastGait(string Does, double Stands, double[] Sets, double Long, double Each, double Lift, double Low)
{
    /// <summary>One paw after the other: behind on the left, in front on the left, behind on the right, in front on the right.</summary>
    public static readonly BeastGait Walk = new("walk", 0.66, new[] { 0, 0.5, 0.25, 0.75 }, 0.62, 0.70, 0.045, 0.017);
    /// <summary>Two by two across, with a moment in the air between them.</summary>
    public static readonly BeastGait Trot = new("run", 0.46, new[] { 0, 0.5, 0.5, 0 }, 0.93, 0.44, 0.066, 0.036);
    public static readonly BeastGait Turn = new("turn", 0.66, new[] { 0, 0.5, 0.25, 0.75 }, 0.40, 0.62, 0.040, 0.010);
}

/// <summary>The ways of a four-legged animal over the ground. Each paw stands where the body is in the middle of the time it stands there: so none slides.</summary>
internal static class BeastWays
{
    /// <summary>Where a paw stands when the animal is at rest there.</summary>
    public static V3 Home(FigureGait g, FigureSpot spot, int paw)
    {
        double side = FigurePose.Sign(paw % 2), k = g.Scale;
        var (x, y) = FigureBeast.Homes(spot.Rest, paw / 2);
        V3 at = spot.At + spot.Left * (side * x * k) - spot.Front * (y * k);
        return at with { Z = g.Ground(at) };
    }

    private static FigurePlant At(FigureGait g, FigureSpot spot, int paw, double from, double to) => new(from, to, Home(g, spot, paw), spot.Yaw);

    /// <summary>How many rounds of steps a way takes, and how long each is.</summary>
    public static (double Rounds, double Each) Counted(BeastGait how, double k, double far, double? seconds)
    {
        double length = how.Long * k, each = how.Each * Math.Sqrt(k);
        // It gains its speed in one round, and loses it in one.
        double Of(double way) => way + 1 is var n && n >= 2 ? n : Math.Max(1.6, 2 * Math.Sqrt(way));
        if (seconds is not { } given) return (Of(far / length), each);
        double best = 2, least = double.MaxValue;
        for (double n = 1.6; n < 80; n += 0.1)
        {
            double long_ = far / (n - Math.Min(1, n / 2)), a = Math.Log(Math.Max(1e-6, long_) / length), b = Math.Log(given / n / each), cost = (a > 0 ? 2.2 : 0.7) * a * a + b * b;
            if (cost < least) (least, best) = (cost, n);
        }
        return (best, given / best);
    }

    /// <summary>From standing to standing: the way is told by how much of it is behind it.</summary>
    private static FigureLegs Steps(FigureGait g, BeastGait how, double start, FigureSpot here, FigureSpot ends, double rounds, double each, Func<double, (V3 At, double Yaw)> way)
    {
        double ramp = Math.Min(1, rounds / 2), end = start + rounds * each, k = g.Scale;
        double Up(double x) { double u = Math.Clamp(x / ramp, 0, 1); return ramp * u * u * u * (1 - u / 2); }
        double Gone(double p) => Math.Clamp((p <= ramp ? Up(p) : p >= rounds - ramp ? rounds - ramp - Up(rounds - p) : p - ramp / 2) / (rounds - ramp), 0, 1);
        FigureSpot Spot(double p) { var (at, yaw) = way(Gone(p)); return new(at, yaw); }
        List<FigurePlant> Paw(int i)
        {
            var made = new List<FigurePlant>();
            double sets = how.Sets[i], lifts = sets + how.Stands - 1, from = double.NegativeInfinity;
            // In the middle of a step it would have begun before: it lifts now, or stays until the next one.
            if (lifts < 0) { if (sets >= 0.2) lifts = 0; else { lifts = sets + how.Stands; sets += 1; } }
            var place = here;
            while (true)
            {
                double left = rounds - sets;
                made.Add(At(g, place, i, from, start + lifts * each));
                bool last = left <= how.Stands + 0.2;
                // It comes to its last place at the latest when the body stands.
                if (left < 0) { sets = rounds; last = true; }
                (from, place) = (start + sets * each, last ? ends : Spot(sets + how.Stands / 2));
                if (last) { made.Add(At(g, ends, i, from, double.PositiveInfinity)); return made; }
                lifts = sets + how.Stands;
                sets += 1;
            }
        }
        var plants = Enumerable.Range(0, 4).Select(i => (IReadOnlyList<FigurePlant>)Paw(i)).ToArray();
        BeastCarriage Body(double t)
        {
            double p = Math.Clamp((t - start) / each, 0, rounds), goes = FigureFeet.Soft(p, 0.6) * FigureFeet.Soft(rounds - p, 0.6);
            var (at, yaw) = way(Gone(p));
            return new(at, yaw) { Goes = goes, Round = p, Low = how.Low * goes, Trots = how == BeastGait.Trot ? goes : 0 };
        }
        return Legs(g, how.Does, start, end, ends, new BeastSteps(plants, Body) { Lift = how.Lift * k });
    }

    private static FigureLegs Legs(FigureGait g, string does, double start, double end, FigureSpot ends, BeastSteps steps, Func<double, double>? flies = null) => new()
    {
        Does = does, Start = start, End = end, FootL = steps.Plants[2], FootR = steps.Plants[3], Ends = ends, Paws = steps, Lift = 0.02 * g.Tall, Flies = flies,
        Body = t => { var b = steps.Body(t); return new FigureCarriage(b.At with { Z = g.Ground(b.At) + b.Flies }, b.Yaw) { Goes = b.Goes, Bears = (0.5, 0.5) }; },
    };

    /// <summary>It walks or trots a way.</summary>
    public static FigureLegs Go(FigureGait g, bool run, double start, FigureSpot here, IReadOnlyList<V3> to, double? facing, double? seconds)
    {
        var how = run ? BeastGait.Trot : BeastGait.Walk;
        var path = new FigurePath(to.Prepend(here.At).ToList());
        double far = path.Long, k = g.Scale;
        double off = SolidStage.Nearer(0, here.Yaw - path.Yaw(0)), last = path.Yaw(far), then = SolidStage.Nearer(0, (facing ?? last) - last), bend = Math.Min(far / 2, 0.85 * k);
        // Which way it points in every part of the way: it is as long as it is, so it goes round a corner in a bow.
        const int parts = 240;
        double[] turned = new double[parts + 1], yaws = new double[parts + 1], gone = new double[parts + 1];
        for (int i = 0; i <= parts; i++) yaws[i] = i == 0 ? path.Yaw(0) : SolidStage.Nearer(yaws[i - 1], path.Yaw(far * i / parts));
        int wide = (int)Math.Clamp(0.30 * k / far * parts, 1, parts / 2);
        for (int i = 0; i <= parts; i++)
        {
            double sum = 0, all = 0;
            for (int j = -wide; j <= wide; j++) { double w = 1 - Math.Abs(j) / (wide + 1.0); sum += w * yaws[Math.Clamp(i + j, 0, parts)]; all += w; }
            double s = far * i / parts;
            turned[i] = sum / all + off * (1 - FigureFeet.Soft(s, bend)) + then * FigureFeet.Soft(s - (far - bend), bend);
            // Where it turns, its steps are shorter.
            if (i > 0) gone[i] = gone[i - 1] + far / parts + 0.46 * k * Math.Abs(turned[i] - turned[i - 1]) * Math.PI / 180;
        }
        var (rounds, each) = Counted(how, k, gone[parts], seconds);
        (V3, double) Way(double share)
        {
            double g = share * gone[parts];
            int low = 0, high = parts;
            while (high - low > 1) { int mid = (low + high) / 2; if (gone[mid] <= g) low = mid; else high = mid; }
            double u = Math.Clamp((g - gone[low]) / Math.Max(1e-12, gone[high] - gone[low]), 0, 1);
            return (path.At(far * (low + u) / parts), turned[low] + (turned[high] - turned[low]) * u);
        }
        V3 at = path.At(far);
        return Steps(g, how, start, here, new FigureSpot(at with { Z = g.Ground(at) }, turned[parts]), rounds, each, Way);
    }

    public static FigureLegs Turn(FigureGait g, double start, FigureSpot here, double yaw, double? seconds)
    {
        double by = SolidStage.Nearer(0, yaw - here.Yaw), rounds = 1.6 + Math.Abs(by) / 72, each = seconds is { } given ? given / rounds : BeastGait.Turn.Each * Math.Sqrt(g.Scale);
        return Steps(g, BeastGait.Turn, start, here, here with { Yaw = here.Yaw + by }, rounds, each, share => (here.At, here.Yaw + by * share));
    }

    /// <summary>It sits, lies down or gets up again: the paws that have another place then step there one after the other.</summary>
    public static FigureLegs Rests(FigureGait g, double start, FigureSpot here, BeastRest to, double? seconds)
    {
        double takes = seconds ?? (to == BeastRest.Lies || here.Rest == BeastRest.Lies ? 1.5 : 1.1) * Math.Sqrt(g.Scale), end = start + takes;
        var ends = here with { Rest = to, Seat = to == BeastRest.Stands ? null : here.At.Z + 0.1 * g.Tall };
        var plants = Enumerable.Range(0, 4).Select(i =>
        {
            V3 a = Home(g, here, i), b = Home(g, ends, i);
            if ((a - b).Length < 0.004 * g.Tall) return (IReadOnlyList<FigurePlant>)new[] { At(g, here, i, double.NegativeInfinity, double.PositiveInfinity) };
            // Behind first when it sits down, in front first when it gets up.
            double first = (i / 2 == 0 ? 0.12 : 0.22) + (i % 2) * 0.24;
            return new[] { At(g, here, i, double.NegativeInfinity, start + first * takes), At(g, ends, i, start + (first + 0.36) * takes, double.PositiveInfinity) };
        }).ToArray();
        BeastCarriage Body(double t)
        {
            double u = FigureGesture.Ease5(Math.Clamp((t - start) / takes, 0, 1));
            double Of(BeastRest what) => (here.Rest == what ? 1 - u : 0) + (to == what ? u : 0);
            return new(here.At, here.Yaw) { Sits = Of(BeastRest.Sits), Lies = Of(BeastRest.Lies) };
        }
        return Legs(g, to == BeastRest.Stands ? "stand" : "sit", start, end, ends, new BeastSteps(plants, Body) { Lift = 0.022 * g.Scale });
    }

    /// <summary>It crouches, leaves with its front first, and lands with its front first.</summary>
    public static FigureLegs Jump(FigureGait g, double start, FigureSpot here, V3? to, double high)
    {
        double k = g.Scale, pace = Math.Sqrt(k), crouch = 0.42 * pace, push = 0.20 * pace;
        V3 lands = to is { } p ? p with { Z = g.Ground(p) } : here.At, way = (lands - here.At) with { Z = 0 };
        double rise = Math.Max(0, lands.Z - here.At.Z), fall = Math.Max(0, here.At.Z - lands.Z), top = high + rise, going = Math.Sqrt(2 * top / 9.81), coming = Math.Sqrt(2 * (high + fall) / 9.81), air = going + coming;
        double leaves = start + crouch + push, down = leaves + air, end = down + 0.55 * pace, far = way.Length, tips = Math.Min(20, 7 + 16 * far / k);
        double yaw = far > 0.35 * k ? SolidStage.Nearer(here.Yaw, Math.Atan2(way.X, -way.Y) * 180 / Math.PI) : here.Yaw;
        if (Math.Abs(yaw - here.Yaw) > 50) yaw = here.Yaw;
        var ends = here with { At = lands, Yaw = yaw };
        double Flies(double t) { double a = Math.Clamp(t - leaves, 0, air), b = a - going; return Math.Max(0, top - 9.81 * b * b / 2 - (lands.Z - here.At.Z) * FigureFeet.Soft(a, air)); }
        var plants = Enumerable.Range(0, 4).Select(i => (IReadOnlyList<FigurePlant>)new[]
        {
            At(g, here, i, double.NegativeInfinity, i < 2 ? leaves : start + 0.8 * crouch), At(g, ends, i, i < 2 ? down + 0.05 * pace : down, double.PositiveInfinity),
        }).ToArray();
        BeastCarriage Body(double t)
        {
            double a = t - start, share = Math.Clamp((t - leaves) / air, 0, 1), pushed = FigureFeet.Soft(a - crouch, push), low = 0.095 * (FigureFeet.Soft(a, crouch) - pushed) + 0.075 * (FigureFeet.Soft(t - down, 0.16 * pace) - FigureFeet.Soft(t - down - 0.14 * pace, 0.4 * pace));
            double pitch = tips * (FigureFeet.Soft(a - crouch * 0.7, push + crouch * 0.3) - 1.75 * FigureFeet.Soft(share - 0.25, 0.75) + 0.75 * FigureFeet.Soft(t - down, 0.4 * pace)) - 5 * (FigureFeet.Soft(a, crouch) - pushed);
            return new(here.At.To(lands, share), here.Yaw + (yaw - here.Yaw) * FigureFeet.Soft(share, 1)) { Low = low, Pitch = pitch, Flies = t > leaves && t < down ? Flies(t) : 0, Goes = FigureFeet.Soft(a - crouch, push) * (1 - FigureFeet.Soft(t - down, 0.3 * pace)) * 0.5 };
        }
        return Legs(g, "jump", start, end, ends, new BeastSteps(plants, Body) { Flies = t => t > leaves && t < down ? Flies(t) : 0, Tuck = 0.055 * k }, t => t > leaves && t < down ? Flies(t) : 0);
    }
}
