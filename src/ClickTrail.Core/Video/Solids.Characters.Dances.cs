using System.Collections.Concurrent;

namespace ClickTrail.Core.Video;

/// <summary>
/// Recorded movements of our own, for scenes that have no file: "sample:dance" and "sample:stretch". They are recorded from a
/// tall, slim figure, thirty times a second, and are taken up by others as the movements of a file are.
/// </summary>
internal static class FigureDances
{
    public static readonly IReadOnlyList<string> Names = new[] { "dance", "stretch" };

    private static readonly FigureBuild Tall = new("dancer")
    {
        Ankle = 0.09, Knee = 0.56, HipJoint = 1.02, Hips = 1.07, Waist = 1.15, Chest = 1.27, Shoulder = 1.40, Neck = 1.46, Head = 1.545, Skull = 1.665, HeadSize = 1.05, ShoulderX = 0.18, Upper = 0.33, Fore = 0.30,
    };

    private static readonly ConcurrentDictionary<string, FigureMotion> Known = new(StringComparer.OrdinalIgnoreCase);

    public static bool Is(string file) => file.Trim().StartsWith("sample:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The movement of a name ("sample:dance"); null when there is none like that.</summary>
    public static FigureMotion? Of(string file) => Names.FirstOrDefault(n => n.Equals(file.Trim()[7..].Trim(), StringComparison.OrdinalIgnoreCase)) is { } name ? Known.GetOrAdd(name, Recorded) : null;

    private static FigureMotion Recorded(string name)
    {
        var who = new FigureActor(name, FigureOwn.Of(Tall), 1, new FigureSpot(V3.Zero, 0));
        double seconds = name == "dance" ? Dances(who) : Stretches(who);
        const double rate = 30;
        int frames = (int)Math.Round(seconds * rate) + 1;
        var skeleton = who.Bones.Skeleton;
        int many = skeleton.Joints.Count;
        var times = Enumerable.Range(0, frames).Select(f => (float)(f / rate)).ToArray();
        var turns = Enumerable.Range(0, many).Select(_ => new float[frames * 4]).ToArray();
        var moves = Enumerable.Range(0, many).Select(_ => new float[frames * 3]).ToArray();
        for (int f = 0; f < frames; f++)
        {
            var joints = who.Bones.Joints(who.Bones.Place(who.At(f / rate).Pose, 1));
            for (int j = 0; j < many; j++)
            {
                int on = skeleton.Joints[j].Parent;
                var own = on < 0 ? joints[j] : joints[on].Back.After(joints[j]);
                var q = SolidTurn.Of(own);
                (turns[j][f * 4], turns[j][f * 4 + 1], turns[j][f * 4 + 2], turns[j][f * 4 + 3]) = ((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);
                (moves[j][f * 3], moves[j][f * 3 + 1], moves[j][f * 3 + 2]) = ((float)own.At.X, (float)own.At.Y, (float)own.At.Z);
            }
        }
        var tracks = Enumerable.Range(0, many).SelectMany(j => new[]
        {
            new SolidMotionTrack { Joint = j, Kind = SolidTrackKind.Turn, Way = SolidTrackWay.Line, Times = times, Values = turns[j] },
            new SolidMotionTrack { Joint = j, Kind = SolidTrackKind.Move, Way = SolidTrackWay.Line, Times = times, Values = moves[j] },
        }).ToList();
        return new FigureMotion { Name = name, Key = $"sample {name}", Seconds = (frames - 1) / rate, Bones = who.Bones, Its = new SolidMotion(name, (frames - 1) / rate, tracks) };
    }

    /// <summary>Steps to one side and back, the arms swing up in turn, and the hips go along: ten seconds, a beat every 0.6 seconds.</summary>
    private static double Dances(FigureActor a)
    {
        const double seconds = 10.6, beat = 0.6;
        double k = a.Tall / 1.73, wide = 0.33 * k;
        var feet = new List<FigurePlant>[] { new(), new() };
        var stands = new[] { a.Gait.FootAt(a.First, 0), a.Gait.FootAt(a.First, 1) };
        double at = 0.5;
        V3 side = V3.Zero;
        for (int s = 0; s < 2; s++) feet[s].Add(new(double.NegativeInfinity, double.PositiveInfinity, stands[s].At, stands[s].Yaw, 0, 14));
        for (int n = 0; at + 2 * beat < seconds - 0.4; n++)
        {
            // Out to one side, the other foot follows; then back again.
            int lead = n % 2;
            side += new V3((lead == 0 ? 1 : -1) * wide, 0, 0);
            foreach (int s in new[] { lead, 1 - lead })
            {
                double lands = at + (s == lead ? 0.7 : 1.7) * beat;
                feet[s][^1] = feet[s][^1] with { To = lands - 0.62 * beat };
                feet[s].Add(new(lands, double.PositiveInfinity, stands[s].At + side, stands[s].Yaw, 0, 14));
            }
            at += 2 * beat;
        }
        V3 Middle(double t) => ((a.Gait.Feet.At(feet[0], t, 0.03 * k).Ankle + a.Gait.Feet.At(feet[1], t, 0.03 * k).Ankle) / 2) with { Z = 0 };
        // It begins and ends softly.
        double Much(double t) => FigureFeet.Soft(t - 0.2, 0.7) * (1 - FigureFeet.Soft(t - (seconds - 0.9), 0.7));
        a.Legs.Add(new FigureLegs
        {
            Does = "dance", Start = 0, End = seconds, FootL = feet[0], FootR = feet[1], Lift = 0.03 * k, Ends = a.First,
            Body = t => new FigureCarriage(Middle(t), 0)
            {
                Low = 0.035 * k * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / beat)) * Much(t), Goes = 1, HipYaw = 11 * Math.Sin(Math.PI * t / beat) * Much(t), Twist = -14 * Math.Sin(Math.PI * t / beat) * Much(t), Bears = (0.5, 0.5),
            },
        });
        foreach (int s in new[] { 0, 1 })
            a.Gestures.Add(new FigureGesture
            {
                Side = s, Does = "swing", From = 0.2, In = 0.7, To = seconds - 1, Out = 0.7,
                Arm = (now, t) => { double u = Math.Sin(Math.PI * t / beat + s * Math.PI); return new FigureArm { Wrist = now.From(s, 0.42, 0.38 + 0.08 * u, 0.10 + 0.46 * u), Elbow = now.Way(s, 0.8, -0.2, -0.6), Curl = new[] { 0.1, 0.2, 0.25, 0.3, 0.35 } }; },
            });
        return seconds;
    }

    /// <summary>Both arms go up, the body leans to one side and to the other, then the hands go down to the toes, and up again: nine seconds.</summary>
    private static double Stretches(FigureActor a)
    {
        const double seconds = 9.4;
        a.Sways.Add((1.2, 5.2, t => new FigureSway(Side: 17 * (FigureFeet.Soft(t - 1.4, 0.9) * (1 - FigureFeet.Soft(t - 2.7, 1.1)) - FigureFeet.Soft(t - 2.9, 1.1) * (1 - FigureFeet.Soft(t - 4.2, 0.9))))));
        foreach (int s in new[] { 0, 1 })
        {
            a.Gestures.Add(new FigureGesture
            {
                Side = s, Does = "up", From = 0.3, In = 1.2, To = 5.0, Out = 1.0,
                Arm = (now, _) => new FigureArm { Wrist = now.From(s, 0.04, 0.12, 0.95), Elbow = now.Way(s, 0.9, 0.2, 0), Hand = now.Hand(s, now.Way(s, -0.1, 0.05, 1), now.Way(s, -1, 0.2, 0)), Curl = FigureArm.Flat },
            });
            double toe = -a.Bones.Foot.Tip - 0.06;
            a.Gestures.Add(new FigureGesture
            {
                Side = s, Does = "toes", From = 5.1, In = 1.5, To = 7.4, Out = 1.5, Helped = true,
                Arm = (now, _) => new FigureArm { Wrist = new V3(FigurePose.Sign(s) * 0.13, toe, 0.26), Hand = now.Hand(s, new V3(0, -0.2, -1), new V3(0, 1, 0)), Curl = FigureArm.Loose },
            });
        }
        return seconds;
    }
}
