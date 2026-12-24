using System.Collections.Concurrent;

namespace ClickTrail.Core.Video;

/// <summary>Where the skin of a figure is: what another one lays its hand on.</summary>
internal static class FigureSkin
{
    private static readonly ConcurrentDictionary<(string Figure, FigureBone Bone, V3 Way, double High), V3> Known = new();

    private static readonly ConcurrentDictionary<(string Figure, int Side), double> Thick = new();

    /// <summary>How far the skin of a palm is from the middle of the hand, in the figure's own size.</summary>
    public static double Palm(SolidFigure figure, int side) => Thick.GetOrAdd((figure.Key, side), _ =>
    {
        var b = figure.Bones;
        int mover = b.Number(FigurePose.On(FigureBone.HandL, side));
        var it = b.Movers[mover];
        var rest = b.Skeleton.Pose();
        V3 way = new(-FigurePose.Sign(side), 0, 0), palm = b.PalmAt(side);
        double far = 0, near = 0.020 * b.Tall;
        foreach (var skin in figure.Parts.Select(p => p.Mesh.Skin).OfType<SolidSkin>())
            for (int p = 0; p < skin.Points.Length / SolidMesh.Stride; p++)
            {
                int main = p * 4;
                for (int k = main + 1; k < p * 4 + 4; k++) if (skin.Shares[k] > skin.Shares[main]) main = k;
                int at = skin.Bones[skin.Follows[main]];
                if (b.OwnerOf(at) != mover) continue;
                V3 q = it.Align.Back.Of(b.Stand.Of(rest[at].After(skin.Back[skin.Follows[main]]).Of(new(skin.Points[p * SolidMesh.Stride], skin.Points[p * SolidMesh.Stride + 1], skin.Points[p * SolidMesh.Stride + 2]))) - it.Rest) - palm;
                double out_ = q.Dot(way);
                if ((q - way * out_).Length < near && out_ > far) far = out_;
            }
        return far is > 0 and var is_ && is_ < 0.03 * b.Tall ? far : 0.0135 * b.Tall / 1.7;
    });

    /// <summary>The outermost point of a part of the body to one side, at a height over its joint, in the part's own directions and in the figure's own size.</summary>
    public static V3 Out(SolidFigure figure, FigureBone bone, V3 way, double high) => Known.GetOrAdd((figure.Key, bone, way, high), _ =>
    {
        var b = figure.Bones;
        int mover = bone == FigureBone.Spine ? b.ChestAt : b.Number(bone);
        var it = b.Movers[mover];
        var rest = b.Skeleton.Pose();
        double most = double.MinValue, band = 0.022 * b.Tall;
        V3 best = way * (0.05 * b.Tall) + V3.Up * high;
        foreach (var skin in figure.Parts.Select(p => p.Mesh.Skin).OfType<SolidSkin>())
            for (int p = 0; p < skin.Points.Length / SolidMesh.Stride; p++)
            {
                int main = p * 4;
                for (int k = main + 1; k < p * 4 + 4; k++) if (skin.Shares[k] > skin.Shares[main]) main = k;
                int at = skin.Bones[skin.Follows[main]];
                if (b.OwnerOf(at) != mover) continue;
                V3 q = it.Align.Back.Of(b.Stand.Of(rest[at].After(skin.Back[skin.Follows[main]]).Of(new(skin.Points[p * SolidMesh.Stride], skin.Points[p * SolidMesh.Stride + 1], skin.Points[p * SolidMesh.Stride + 2]))) - it.Rest);
                if (Math.Abs(q.Z - high) < band && q.Dot(way) is var far && far > most) (most, best) = (far, q);
            }
        return best;
    });
}

/// <summary>What two characters do together: they shake hands, dance, and one lifts the other.</summary>
internal sealed partial class FigurePlanner
{
    /// <summary>How thick a hand is from the middle of its bones to the skin of its palm.</summary>
    private static double Thick(FigureActor a, int side) => FigureSkin.Palm(a.Figure, side) * a.Scale;

    /// <summary>The other one of two who do something together.</summary>
    private FigureRole? Other(FigureRole r, SolidStep s, string does, string where)
    {
        if (s.Target is not { Length: > 0 } to) { Wrong($"{where}say with whom {r.Name} {does}: \"target\", the name of another character."); return null; }
        if (Split(to, where).Role is not { } other || other == r) { Wrong($"{where}{r.Name} {does} with another character: \"{to.Trim()}\" is not one. Write its name as \"target\"."); return null; }
        if (other.Actor.Bones.Beast is not null || other.Actor.Figure.Own) { Wrong($"{where}{r.Name} {does} with a person; {other.Name} is none."); return null; }
        return other;
    }

    /// <summary>They stand face to face, that far from each other.</summary>
    private double Meet(FigureRole r, FigureRole other, double apart, double t, string where)
    {
        double end = Rises(r, t), ready = Rises(other, t);
        V3 d = (other.Actor.Last.At - r.Actor.Last.At) with { Z = 0 };
        if (d.Length > apart * 1.05 || d.Length < apart * 0.95)
        {
            V3 goal = Beside(r, other.Actor.Last.At, apart, apart * 1.03, -d);
            double yaw = Yaw((other.Actor.Last.At - goal) with { Z = 0 });
            // A step or two to a place near by, also backwards, it goes without turning away.
            if ((goal - r.Actor.Last.At).Length < 0.24 * r.Actor.Tall && Off(yaw, r.Actor.Last.Yaw) < 70)
            {
                Steps(r, r.Actor.Gait.Turn(Math.Max(end, ready), r.Actor.Last, yaw, null, goal));
                end = r.Actor.Legs[^1].End;
            }
            else end = Goes(r, goal, yaw, Math.Max(end, ready), null, false, null, where);
        }
        d = (other.Actor.Last.At - r.Actor.Last.At) with { Z = 0 };
        end = Turns(r, Yaw(d), end, null);
        ready = Turns(other, Yaw(-d), Math.Max(ready, end - 0.8), null);
        t = Math.Max(end, ready);
        r.Busy(t, "legs");
        other.Busy(t, "legs");
        return t;
    }

    private bool Hands(FigureRole r, FigureRole other, string where, string what, params int[] sides) => sides.Any(a => Holding(r, a, where, what) || Holding(other, a, where, what));

    /// <summary>A hand whose palm is laid flat on something: its middle there, its skin on it.</summary>
    /// <param name="on">The place it touches.</param>
    /// <param name="palm">Which way the palm looks: into what it touches.</param>
    private static FigureArm Laid(FigureMoment now, int side, V3 on, V3 fingers, V3 palm, IReadOnlyList<double> curl, V3? elbow = null, double spread = 0.12)
    {
        palm = palm.Unit;
        var hand = now.Hand(side, fingers - palm * palm.Dot(fingers), palm);
        V3 middle = on - palm * Thick(now.Actor, side);
        return new FigureArm { Wrist = middle - hand.Of(now.B.PalmAt(side) * now.K), Palm = middle, Hand = hand, Curl = curl, Elbow = elbow, Spread = spread };
    }

    private static readonly double[] Clasp = { 0.30, 0.36, 0.40, 0.44, 0.46 }, Rests_ = { 0.0, 0.10, 0.10, 0.11, 0.14 }, Lies = { 0.0, 0.10, 0.10, 0.10, 0.12 };

    // ------------------------------------------------------------------ a handshake

    /// <summary>They go to each other and shake hands: the palms of their right hands meet at one place, that goes up and down for both.</summary>
    private double ShakesHands(FigureRole r, SolidStep s, double t, string where)
    {
        if (Other(r, s, "shakes hands", where) is not { } other || Hands(r, other, where, "shake hands", 1)) return t;
        t = Math.Max(t, Math.Max(other.Free("legs", FigureRole.Arm(1)), r.Free(FigureRole.Arm(1))));
        double began = t, tall = (r.Actor.Tall + other.Actor.Tall) / 2;
        t = Meet(r, other, 0.46 * tall, t, where);
        FigureMoment a = Still(r), b = Still(other);
        V3 way = (other.Actor.Last.At - r.Actor.Last.At) with { Z = 0 }, left = V3.Up.Cross(way.Unit);
        double high = (a.Shoulder(1).Z - 0.50 * a.Arm + b.Shoulder(1).Z - 0.50 * b.Arm) / 2;
        V3 meets = r.Actor.Last.At.To(other.Actor.Last.At, a.Arm / (a.Arm + b.Arm)) with { Z = high };
        const double fast = 2.1;
        double there = t + 0.85, shakes = Math.Max(1, Math.Round((s.Seconds ?? 1.5) * fast)) / fast, leaves = there + shakes + 0.15;
        V3 Meets(double u) => meets + V3.Up * (0.016 * tall * Math.Sin(2 * Math.PI * fast * (u - there)) * FigureFeet.Soft(u - there, 0.2) * (1 - FigureFeet.Soft(u - there - shakes + 0.2, 0.2)));
        foreach (var (x, sign) in new[] { (r, 1.0), (other, -1.0) })
        {
            V3 ahead = way.Unit * sign, palm = left * sign;
            var closing = Clasp;
            Gesture(x, FigureHands.Goes(1, "shake hands", t, there, leaves, 0.8, (now, u) =>
            {
                double shut = FigureFeet.Soft(u - there + 0.14, 0.22) * (1 - FigureFeet.Soft(u - leaves + 0.1, 0.2));
                return Laid(now, 1, Meets(u), ahead + V3.Up * 0.24, palm, closing.Select((c, f) => FigureArm.Flat[f] + (c - FigureArm.Flat[f]) * shut).ToArray(), now.Level(1, 0.35, -0.5, -0.9));
            }));
            x.Busy(leaves + 0.6, "legs", FigureRole.Arm(1));
        }
        Sees(r, began, leaves + 0.6, 2, u => other.Actor.At(u).Eyes);
        Sees(other, Math.Max(began, t - 0.6), leaves + 0.6, 2, u => r.Actor.At(u).Eyes);
        return leaves + 0.6;
    }

    // ------------------------------------------------------------------ a dance

    /// <summary>They dance in the hold of a slow waltz: six steps go round a square and turn a quarter, hand in hand, no foot slides.</summary>
    private double Dances(FigureRole r, SolidStep s, double t, string where)
    {
        if (Other(r, s, "dances", where) is not { } other || Hands(r, other, where, "dance", 0, 1)) return t;
        string[] all = { "legs", "head", FigureRole.Arm(0), FigureRole.Arm(1) };
        t = Math.Max(t, Math.Max(other.Free(all), r.Free(all)));
        foreach (var x in new[] { r, other }) EndsPose(x, t);
        FigureActor lead = r.Actor, with = other.Actor;
        double tall = (lead.Tall + with.Tall) / 2, legs = (lead.Gait.Legs + with.Gait.Legs) / 2, ratio = Math.Min(lead.Tall, with.Tall) / Math.Max(lead.Tall, with.Tall);
        // One who is much smaller is held by both hands.
        bool close = ratio > 0.86;
        t = Meet(r, other, close ? 0.40 * tall : 0.37 * tall, t, where);
        double first = (with.Last.At - lead.Last.At) with { Z = 0 } is var gap ? gap.Length : 0, apart = close ? 0.256 * tall * Math.Min(1, (Still(r).Arm / lead.Tall + 0.3) / 0.6) : first, nearer = first - apart, beside = close ? 0.052 * tall : 0;
        double beat = 0.62 * Math.Sqrt(legs / 1.73), seconds = s.Seconds ?? 12 * beat;
        int turns = Math.Max(2, (int)Math.Round(seconds / beat / 3)), many = 3 * turns, comes = close ? 2 : 0, last = comes + many + comes;
        beat = Math.Clamp(seconds / many, 0.8 * beat, 1.6 * beat);
        double start = t + (close ? 0.3 : 0.7), end = start + (last + 0.4) * beat, yaw0 = Yaw(gap);
        const double turned = 15;
        double wide = 0.17 * legs;
        // Where the first one's middle is after each step, seen from where it began: to its right and ahead; and how far they have turned.
        var at = new (double X, double Y, double Turn)[last + 1];
        for (int k = 1; k <= last; k++)
        {
            // It comes near a little to its left, so that the knees of one go beside those of the other; at the end it steps back.
            if (k <= comes) { at[k] = (-beside * k / comes, nearer * k / comes, 0); continue; }
            if (k > comes + many) { double back = (k - comes - many) / (double)comes; at[k] = (at[comes + many].X + beside * back, at[comes + many].Y - nearer * back, at[k - 1].Turn); continue; }
            var (x, y) = ((k - comes - 1) % 6) switch { 0 => (0.0, 0.55), 1 => (0.5, 1.0), 2 => (1.0, 1.0), 3 => (1.0, 0.45), 4 => (0.5, 0.0), _ => (0.0, 0.0) };
            // Both feet stand the same way at the end.
            at[k] = (x * wide - beside, y * wide + nearer, turned * Math.Min(k - comes, many - 1));
        }
        // Where a foot is put down with each step: beside where the square's corner is.
        (double X, double Y) Corner(int k)
        {
            if (k <= comes) return (-beside, nearer);
            if (k > comes + many) return (at[comes + many].X + beside, at[comes + many].Y - nearer);
            return ((k - comes - 1) % 6) switch { 0 => (-beside, wide + nearer), 1 or 2 => (wide - beside, wide + nearer), 3 => (wide - beside, nearer), _ => (-beside, nearer) };
        }
        // They turn about the middle of their square, so that they stay where they are.
        double px = wide / 2, py = wide / 2 + nearer + apart / 2;
        V3 On(double turn) => SolidTurn.About(V3.Up, yaw0 + turn).Of(-V3.Away);
        V3 middle = lead.Last.At - V3.Up.Cross(On(0)) * px + On(0) * py;
        V3 Place(double x, double y, double turn) { V3 ahead = On(turn), left = V3.Up.Cross(ahead); return middle - left * (x - px) + ahead * (y - py); }
        double Goes(double u, Func<(double X, double Y, double Turn), double> what)
        {
            double sum = what(at[0]);
            for (int k = 1; k <= last; k++) sum += (what(at[k]) - what(at[k - 1])) * FigureFeet.Soft(u - start - (k - 1.15) * beat, 1.6 * beat);
            return sum;
        }
        double Turn(double u) => Goes(u, p => p.Turn);
        V3 Lead(double u, double more = 0) => Place(Goes(u, p => p.X), Goes(u, p => p.Y) + more, Turn(u));
        // The other one stays where it is while the first one comes nearer, and when it steps back again.
        double Its(double u, double begins, Func<(double X, double Y, double Turn), double> what) { double sum = begins; for (int k = comes + 1; k <= comes + many; k++) sum += (what(at[k]) - what(at[k - 1])) * FigureFeet.Soft(u - start - (k - 1.15) * beat, 1.6 * beat); return sum; }
        V3 With(double u) => close ? Place(Its(u, 0, p => p.X), Its(u, first, p => p.Y), Turn(u)) : Lead(u, first);

        FigureLegs Legs(FigureActor a, bool leads)
        {
            var feet = new List<FigurePlant>[2] { new(), new() };
            var ends = new FigureSpot(leads ? Place(at[last].X, at[last].Y, at[last].Turn) : Place(at[comes + many].X + beside, at[comes + many].Y + apart, at[last].Turn), yaw0 + at[last].Turn + (leads ? 0 : 180));
            const double swings = 0.62;
            for (int side = 0; side < 2; side++) { var (p, yaw) = a.Gait.FootAt(a.Last, side); feet[side].Add(new FigurePlant(double.NegativeInfinity, double.PositiveInfinity, p, yaw)); }
            for (int k = 1; k <= last; k++)
            {
                if (!leads && (k <= comes || k > comes + many)) continue;
                // The left foot of the first one goes with the right one of the other, which it faces.
                int side = (k % 2 == 1) == leads ? 0 : 1;
                var (x, y) = Corner(k);
                double turn = at[k].Turn;
                var stands = new FigureSpot(leads ? Place(x, y, turn) : Place(x + beside, y + apart, turn), yaw0 + turn + (leads ? 0 : 180));
                var (p, yaw) = a.Gait.FootAt(stands, side);
                double lands = start + k * beat;
                feet[side][^1] = feet[side][^1] with { To = lands - swings * beat, Out = 9, Up = 0.36 * beat };
                feet[side].Add(new FigurePlant(lands, double.PositiveInfinity, p, yaw, 4, 0, 0.2 * beat));
            }
            FigureCarriage Body(double u)
            {
                double goes = FigureFeet.Soft(u - start, 0.8 * beat) * FigureFeet.Soft(end - u, 0.8 * beat), wave = Math.Cos(2 * Math.PI * (u - start - comes * beat) / (3 * beat));
                return new FigureCarriage((leads ? Lead(u) : With(u)) with { Z = a.Last.At.Z }, yaw0 + Turn(u) + (leads ? 0 : 180))
                {
                    Goes = goes, Low = (0.004 + 0.004 * wave) * a.Gait.Legs * goes, Bears = (0.5, 0.5), Twist = leads && close ? 11 * goes : 0, List = 1.2 * Math.Sin(2 * Math.PI * (u - start - comes * beat) / (6 * beat)) * goes * (leads ? 1 : -1),
                };
            }
            return new FigureLegs { Does = "dance", Start = start, End = end, FootL = feet[0], FootR = feet[1], Body = Body, Ends = ends, Lift = 0.0115 * a.Gait.Legs };
        }
        FigureLegs one = Legs(lead, true), two = Legs(with, false);
        Steps(r, one);
        Steps(other, two);

        // ---------------------------------------------------------------- the hands
        FigureMoment la = Still(r), wa = Still(other);
        double comesUp = close ? start : t, there = close ? start + 2 * beat : t + 0.8, leaves = start + (comes + many) * beat;
        V3 Ahead(double u) => On(Turn(u));
        V3 Left(double u) => V3.Up.Cross(Ahead(u));
        V3 Between(double u) => (Lead(u) + With(u)) / 2;
        void Joined(int side, double aside, double high)
        {
            // One place for both, and one plane between their palms.
            V3 Meets(double u) => (Between(u) + Left(u) * ((side == 0 ? 1 : -1) * aside)) with { Z = high };
            FigureArm Hand(FigureMoment now, double u, bool leads)
            {
                double out_ = side == 0 ? 1 : -1;
                V3 through = (Ahead(u) + V3.Up * (close ? 0.25 : 0)).Unit * (leads ? 1 : -1), fingers = close ? Left(u) * (0.55 * out_) + V3.Up * 0.85 : Ahead(u) * (leads ? 0.55 : -0.55) + V3.Up * (leads ? -0.15 : 0.15);
                if (!close) through = (V3.Up - Left(u) * (0.36 * out_)).Unit * (leads ? 1 : -1);
                return Laid(now, leads ? side : 1 - side, Meets(u), fingers, through, (close ? Clasp : Lies).Select(c => c * FigureFeet.Soft(u - there + 0.2, 0.3) * (1 - FigureFeet.Soft(u - leaves + 0.1, 0.2))).ToArray(), close || !leads ? now.Level(leads ? side : 1 - side, 0.75, -0.15, -0.8) : now.Level(side, 0.22, -0.35, -0.9));
            }
            Gesture(r, FigureHands.Goes(side, "dance", comesUp, there, leaves, 0.9, (now, u) => Hand(now, u, true), false));
            Gesture(other, FigureHands.Goes(1 - side, "dance", comesUp, there, leaves, 0.9, (now, u) => Hand(now, u, false), false));
        }
        if (close)
        {
            Joined(0, 0.255 * tall, (la.Shoulder(0).Z + wa.Shoulder(1).Z) / 2 - 0.03 * tall);
            // Its right hand lies on the other's back, under the shoulder blade; the other's left hand on its shoulder.
            V3 way = new V3(0.80, 0.60, 0), skin = FigureSkin.Out(with.Figure, FigureBone.Spine, way, 0.045 * with.Bones.Tall);
            Gesture(r, FigureHands.Goes(1, "dance", comesUp, there, leaves, 0.9, (now, u) =>
            {
                var body = with.Plain(u).Places;
                V3 out_ = body.ChestTurn.Of(way), on = body.Chest + body.ChestTurn.Of(skin * with.Scale);
                return Laid(now, 1, on + out_ * 0.003, body.ChestTurn.Of(new V3(-0.85, 0.35, 0.18)), -out_, Rests_, now.Level(1, 1, -0.1, -0.35));
            }, false, 0.14 * lead.Tall));
            V3 over = new V3(-0.35, -0.30, 0.89).Unit;
            Gesture(other, FigureHands.Goes(0, "dance", comesUp, there, leaves, 0.9, (now, u) =>
            {
                var body = lead.Plain(u).Places;
                V3 out_ = body.ChestTurn.Of(over), on = body.Of(FigureBone.UpperArmR) + out_ * (0.034 * lead.Tall);
                return Laid(now, 0, on, body.ChestTurn.Of(new V3(-0.15, 1, 0.15)), -out_, new[] { 0.05, 0.2, 0.22, 0.24, 0.28 }, now.Level(0, 0.9, 0.1, -0.6));
            }, false));
        }
        else
        {
            double high = (la.Shoulder(0).Z - 0.42 * la.Arm + wa.Shoulder(0).Z - 0.10 * wa.Arm) / 2;
            Joined(0, 0.125 * tall, high);
            Joined(1, 0.125 * tall, high);
        }
        double done = Math.Max(end, leaves + 0.9);
        Sees(r, t, done, 2, u => with.At(u).Eyes);
        Sees(other, t, done, 2, u => lead.At(u).Eyes);
        r.Busy(done, all);
        other.Busy(done, all);
        return done;
    }

    // ------------------------------------------------------------------ a lift

    /// <summary>How heavy one is, as a share of the weight of another one: it goes with the size in all three directions.</summary>
    internal static double Heavy(FigureActor one, FigureActor other) => Math.Pow(other.Tall / one.Tall, 3);

    /// <summary>One takes a smaller one under the arms, lifts it up, holds it there and sets it down again.</summary>
    private double Lifts(FigureRole r, SolidStep s, double t, string where)
    {
        if (Other(r, s, "lifts", where) is not { } other) return t;
        FigureActor a = r.Actor, c = other.Actor;
        if (c.Tall > 0.8 * a.Tall) { Wrong($"{where}{r.Name} cannot lift {other.Name}, who is too tall for that: let a grown one lift a child (\"rig\": \"sample:kid\"), or give {other.Name} a smaller \"size\"."); return t; }
        if (Hands(r, other, where, "lift", 0, 1)) return t;
        string[] all = { "legs", FigureRole.Arm(0), FigureRole.Arm(1) };
        t = Math.Max(t, Math.Max(other.Free(all), r.Free(all)));
        foreach (var x in new[] { r, other }) EndsPose(x, t);
        t = Meet(r, other, 0.285 * a.Tall, t, where);
        FigureMoment la = Still(r), ca = Still(other);
        double high = Math.Clamp(la.Eyes.Z + 0.02 * a.Tall - ca.Eyes.Z, 0.15 * a.Tall, 0.42 * a.Tall), up = 1.25 * a.Gait.Pace, stays = Math.Max(0.3, s.Seconds ?? 1.8);
        double held = t + 1.05, over = held + 0.15, top = over + up, down = top + stays, lands = down + up, leaves = lands + 0.2;
        V3 way = ((c.Last.At - a.Last.At) with { Z = 0 }), near = a.Last.At + way.Unit * (0.222 * a.Tall);
        double High(double u) => high * (FigureGesture.Ease5(Math.Clamp((u - over) / up, 0, 1)) - FigureGesture.Ease5(Math.Clamp((u - down) / up, 0, 1)));
        // In the air it comes nearer to the one who holds it.
        V3 On(double u) => c.Last.At.To(near with { Z = c.Last.At.Z }, High(u) / high * 0.999) + V3.Up * High(u);
        var stood = c.Last;
        FigureStep Foot(int side, double u)
        {
            var (at, yaw) = c.Gait.FootAt(stood, side);
            var stands = c.Gait.Feet.Standing(at, yaw, 0);
            double h = High(u);
            if (h <= 0) return stands;
            // Its feet leave the ground with the toes last, and hang then; they swing a little as they stop.
            V3 front = stood.Front, hangs = On(u) + stood.Left * (FigurePose.Sign(side) * c.Gait.Wide * 0.9) - front * (0.035 * c.Tall);
            double swing = 0.030 * c.Tall * (Math.Exp(-1.6 * Math.Max(0, u - top)) * Math.Sin(5.2 * (u - top)) * FigureFeet.Soft(u - top, 0.3) * (1 - FigureFeet.Soft(u - down, 0.3))), tips = 34 * FigureFeet.Soft(h, 0.10 * c.Tall);
            var free = new FigureStep(hangs + front * swing + V3.Up * (c.Gait.Feet.High + 0.012 * c.Tall * FigureFeet.Soft(h, 0.08 * c.Tall)), yaw, tips);
            // The way over from standing to hanging keeps the tips of its feet over the ground.
            double much = FigureFeet.Soft(h, 0.12 * c.Tall);
            var mixed = FigureStep.Mixed(stands with { Ankle = stands.Ankle + V3.Up * h }, free, much);
            double least = c.Last.At.Z + c.Gait.Feet.Under(mixed.Pitch, 0);
            return mixed.Ankle.Z < least ? mixed with { Ankle = mixed.Ankle with { Z = least } } : mixed;
        }
        var hung = new FigureLegs
        {
            Does = "lifted", Start = over, End = lands, FootL = Array.Empty<FigurePlant>(), FootR = Array.Empty<FigurePlant>(), Ends = stood, Feet = u => (Foot(0, u), Foot(1, u)),
            Body = u => new FigureCarriage(On(u), stood.Yaw) { Goes = FigureFeet.Soft(High(u), 0.03 * c.Tall), Bears = (0.5, 0.5) },
        };
        Steps(other, hung);
        // The weight of the child is held too: the one who lifts leans back, about half as far as would bring both over the middle of its feet.
        double heavy = Heavy(a, c);
        a.Loads.Add((over, lands, u => (0.5 * heavy * FigureFeet.Soft(High(u), 0.05 * a.Tall), c.Plain(u).Places.Of(FigureBone.Hips).To(c.Plain(u).Places.Chest, 0.6))));
        for (int x = 0; x < 2; x++)
        {
            int side = x;
            // The left hand of one is on the right side of the other.
            double sign = -FigurePose.Sign(side);
            V3 out0 = new V3(sign, 0, 0), skin = FigureSkin.Out(c.Figure, FigureBone.Spine, out0, 0.0);
            Gesture(r, FigureHands.Goes(side, "lift", t + 0.15, held, leaves, 0.8, (now, u) =>
            {
                var body = c.Plain(u).Places;
                V3 out_ = body.ChestTurn.Of(out0), on = body.Chest + body.ChestTurn.Of(skin * c.Scale), ahead = body.ChestTurn.Of(V3.Away);
                return Laid(now, side, on + out_ * 0.002, ahead + V3.Up * 0.35, -out_, new[] { 0.1, 0.24, 0.26, 0.28, 0.3 }, now.Level(side, 0.55, -0.2, -0.8));
            }, true, 0.12 * a.Tall));
            // It holds its arms out to the sides.
            Gesture(other, new FigureGesture
            {
                Side = side, Does = "lifted", From = t, In = 0.75, To = leaves + 0.35, Out = 0.6,
                Arm = (now, u) =>
                {
                    double flies = FigureFeet.Soft(High(u), 0.6 * high), wave = 0.05 * Math.Sin(2 * Math.PI * 1.1 * (u - top)) * FigureFeet.Soft(u - top, 0.4);
                    V3 to = now.Level(side, 0.90, 0.10, -0.34 + 0.30 * flies + wave).Unit;
                    return new FigureArm { Wrist = now.Shoulder(side) + to * (now.Arm * 0.93), Hand = now.Hand(side, to, now.Level(side, 0, 0.35, -1)), Curl = FigureArm.Flat, Spread = 0.45, Elbow = now.Level(side, 0, -0.6, -0.8) };
                },
            });
        }
        Heard(over, "pickup");
        double done = leaves + 0.7;
        Sees(r, t, done, 2, u => c.At(u).Eyes);
        Sees(other, t, done, 2, u => a.At(u).Eyes);
        r.Busy(done, all);
        other.Busy(done, all);
        return done;
    }
}
