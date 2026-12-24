using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;

namespace ClickTrail.Tests;

/// <summary>
/// Files with characters and recorded movements, made by code from ClickTrail's own figures: with other names, another
/// stand, another measure and other proportions than those have. So everything that is read from them is known.
/// </summary>
internal static class FigureSamples
{
    /// <summary>One with long legs and long arms.</summary>
    public static readonly FigureBuild Long = new("long")
    {
        Ankle = 0.09, Knee = 0.56, HipJoint = 1.02, Hips = 1.07, Waist = 1.15, Chest = 1.27, Shoulder = 1.40, Neck = 1.46, Head = 1.545, Skull = 1.665, HeadSize = 1.05, ShoulderX = 0.18, Upper = 0.33, Fore = 0.30, Girth = 1.02, Limb = 1.02,
    };

    /// <summary>The ways in which files name the joints of a person.</summary>
    public static readonly string[] Styles = { "words", "dots", "lines", "camel" };

    private static string Name(FigureBones b, int joint, string style, Dictionary<FigureBone, int> seen)
    {
        var m = b.Movers.FirstOrDefault(x => x.Joint == joint);
        string own = b.Skeleton.Joints[joint].Name;
        if (m is null || own.StartsWith("forearmTurn", StringComparison.Ordinal)) return "x_" + own;
        int side = m.Bone is FigureBone.EyeL ? 0 : m.Bone is FigureBone.EyeR ? 1 : m.Bone >= FigureBone.ShoulderR ? 1 : m.Bone >= FigureBone.ShoulderL ? 0 : -1;
        var bone = side == 1 ? FigurePose.Other(m.Bone) : m.Bone;
        string S(string left, string right) => side < 0 ? "" : side == 0 ? left : right;
        if (m.Finger >= 0)
        {
            string finger = new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }[m.Finger], small = finger.ToLowerInvariant();
            int n = m.Segment + 1;
            return style switch { "words" => $"{S("Left", "Right")}Hand{finger}{n}", "dots" => $"{(small == "thumb" ? "" : "f_")}{small}.0{n}.{S("L", "R")}", "lines" => $"{small}_0{n}_{S("l", "r")}", _ => $"{S("left", "right")}{(small == "pinky" ? "Little" : finger)}{new[] { "Proximal", "Intermediate", "Distal", "Tip" }[m.Segment]}" };
        }
        int count = seen[bone] = seen.GetValueOrDefault(bone) + 1;
        return style switch
        {
            "words" => bone switch
            {
                FigureBone.Spine => count == 1 ? "Spine" : $"Spine{count - 1}", FigureBone.ShoulderL => S("Left", "Right") + "Shoulder", FigureBone.UpperArmL => S("Left", "Right") + "Arm", FigureBone.ForearmL => S("Left", "Right") + "ForeArm", FigureBone.ThighL => S("Left", "Right") + "UpLeg",
                FigureBone.ShinL => S("Left", "Right") + "Leg", FigureBone.ToesL => S("Left", "Right") + "ToeBase", FigureBone.EyeL => S("Left", "Right") + "Eye", FigureBone.HandL => S("Left", "Right") + "Hand", FigureBone.FootL => S("Left", "Right") + "Foot", _ => bone.ToString(),
            },
            "dots" => bone switch
            {
                FigureBone.Spine => count == 1 ? "spine" : "chest", FigureBone.ShoulderL => "shoulder." + S("L", "R"), FigureBone.UpperArmL => "upper_arm." + S("L", "R"), FigureBone.ForearmL => "forearm." + S("L", "R"), FigureBone.HandL => "hand." + S("L", "R"), FigureBone.ThighL => "thigh." + S("L", "R"),
                FigureBone.ShinL => "shin." + S("L", "R"), FigureBone.FootL => "foot." + S("L", "R"), FigureBone.ToesL => "toe." + S("L", "R"), FigureBone.EyeL => "eye." + S("L", "R"), _ => bone.ToString().ToLowerInvariant(),
            },
            "lines" => bone switch
            {
                FigureBone.Hips => "pelvis", FigureBone.Spine => $"spine_0{count}", FigureBone.Neck => "neck_01", FigureBone.ShoulderL => "clavicle_" + S("l", "r"), FigureBone.UpperArmL => "upperarm_" + S("l", "r"), FigureBone.ForearmL => "lowerarm_" + S("l", "r"), FigureBone.HandL => "hand_" + S("l", "r"),
                FigureBone.ThighL => "thigh_" + S("l", "r"), FigureBone.ShinL => "calf_" + S("l", "r"), FigureBone.FootL => "foot_" + S("l", "r"), FigureBone.ToesL => "ball_" + S("l", "r"), FigureBone.EyeL => "eye_" + S("l", "r"), _ => bone.ToString().ToLowerInvariant(),
            },
            _ => bone switch
            {
                FigureBone.Spine => count == 1 ? "spine" : count == 2 ? "chest" : "upperChest", FigureBone.ShoulderL => S("left", "right") + "Shoulder", FigureBone.UpperArmL => S("left", "right") + "UpperArm", FigureBone.ForearmL => S("left", "right") + "LowerArm", FigureBone.HandL => S("left", "right") + "Hand",
                FigureBone.ThighL => S("left", "right") + "UpperLeg", FigureBone.ShinL => S("left", "right") + "LowerLeg", FigureBone.FootL => S("left", "right") + "Foot", FigureBone.ToesL => S("left", "right") + "Toes", FigureBone.EyeL => S("left", "right") + "Eye", _ => bone.ToString().ToLowerInvariant(),
            },
        };
    }

    public static string[] Names(FigureBones b, string style) { var seen = new Dictionary<FigureBone, int>(); var all = Enumerable.Range(0, b.Skeleton.Joints.Count).Select(j => Name(b, j, style, seen)).ToArray(); return all; }

    /// <summary>How figures stand in files: the arms stretched out to the sides.</summary>
    public static FigurePose Stretched(FigureBones b)
    {
        var p = new FigurePose { Hips = new(0, 0, b.HipsHigh) };
        p[FigureBone.UpperArmL] = FigureLimits.Turned(FigureBone.UpperArmL, 0, 90, 0);
        p[FigureBone.UpperArmR] = FigureLimits.Turned(FigureBone.UpperArmR, 0, 90, 0);
        return p;
    }

    /// <summary>From z up, looking to −y, to y up, looking to +z, as such files have it.</summary>
    private static V3 Y(V3 v) => new(v.X, v.Z, -v.Y);
    private static SolidTurn Y(SolidTurn t) => new(t.X, t.Z, -t.Y, t.W);

    // ------------------------------------------------------------------ movements

    /// <summary>A movement that is recorded: how long, and how the body is at a moment of it.</summary>
    public sealed record Recorded(double Seconds, Func<double, FigurePose> Pose, Func<double, double>? Talks = null);

    /// <summary>A walk as a figure of such a build does it: on its way, or on the spot.</summary>
    public static Recorded Walk(FigureBuild build, double far, bool onTheSpot = false)
    {
        var a = SolidCharacterMoveTests.Actor(build);
        a.Legs.Add(a.Gait.Walk(0, a.First, new[] { new V3(0, -far, 0) }, null, null));
        double from = onTheSpot ? 0.8 : 0, lasts = a.Legs[0].End - (onTheSpot ? 1.6 : 0);
        return new(lasts, t =>
        {
            var now = a.At(t + from);
            var p = now.Pose.Copy();
            if (onTheSpot) p.Hips -= now.Carried.At;
            return p;
        });
    }

    /// <summary>A small dance: steps to the side and back, arms that swing up, a turn of the hips.</summary>
    public static Recorded Dance(FigureBuild build, double seconds = 6)
    {
        var a = SolidCharacterMoveTests.Actor(build);
        double k = a.Tall / 1.73, beat = 0.6, wide = 0.34 * k;
        var feet = new List<FigurePlant>[] { new(), new() };
        var (l, yl) = a.Gait.FootAt(a.First, 0);
        var (r, yr) = a.Gait.FootAt(a.First, 1);
        double at = 0.5;
        V3 side = V3.Zero;
        feet[0].Add(new(double.NegativeInfinity, at, l, yl, 0, 14)); feet[1].Add(new(double.NegativeInfinity, at + beat, r, yr, 0, 14));
        for (int n = 0; at + 2 * beat < seconds - 0.4; n++)
        {
            // Out to one side, the other foot follows; then back again.
            int lead = n % 2;
            V3 go = new((lead == 0 ? 1 : -1) * wide, 0, 0);
            side += go;
            foreach (int s in new[] { lead, 1 - lead })
            {
                double lands = at + (s == lead ? 0.7 : 1.7) * beat;
                var (p, yaw) = s == 0 ? (l, yl) : (r, yr);
                var last = feet[s][^1];
                feet[s][^1] = last with { To = lands - 0.62 * beat };
                feet[s].Add(new(lands, double.PositiveInfinity, p + side, yaw, 0, 14));
            }
            at += 2 * beat;
        }
        V3 Middle(double t) { V3 sum = V3.Zero; foreach (var f in feet) { var s = a.Gait.Feet.At(f, t, 0.03 * k); sum += s.Ankle; } return (sum / 2) with { Z = 0 }; }
        a.Legs.Add(new FigureLegs
        {
            Does = "dance", Start = 0, End = seconds, FootL = feet[0], FootR = feet[1], Lift = 0.03 * k, Ends = a.First,
            Body = t => new FigureCarriage(Middle(t), 0) { Low = 0.03 * k * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / beat)), Goes = 1, HipYaw = 12 * Math.Sin(Math.PI * t / beat), Twist = -14 * Math.Sin(Math.PI * t / beat), Bears = (0.5, 0.5) },
        });
        foreach (int s in new[] { 0, 1 })
            a.Gestures.Add(new FigureGesture
            {
                Side = s, Does = "swing", From = 0.2, In = 0.5, To = seconds - 0.7, Out = 0.5,
                Arm = (now, t) => { double u = Math.Sin(Math.PI * t / beat + s * Math.PI); return new FigureArm { Wrist = now.From(s, 0.45, 0.35 + 0.1 * u, 0.15 + 0.45 * u), Elbow = now.Way(s, 0.8, -0.2, -0.6) }; },
            });
        return new(seconds, t => a.At(t).Pose.Copy(), t => 0.5 - 0.5 * Math.Cos(2 * Math.PI * t / beat));
    }

    /// <summary>It bends down to the ground and comes up again.</summary>
    public static Recorded Bends(FigureBuild build)
    {
        var a = SolidCharacterMoveTests.Actor(build);
        foreach (int s in new[] { 0, 1 }) a.Gestures.Add(new FigureGesture { Side = s, Does = "reach", From = 0.3, In = 1.1, To = 1.9, Out = 1.1, Helped = true, Arm = (now, t) => new FigureArm { Wrist = new V3(FigurePose.Sign(s) * 0.12, -0.32, 0.22) * (a.Tall / 1.73) } });
        return new(3.2, t => a.At(t).Pose.Copy());
    }

    // ------------------------------------------------------------------ BVH

    /// <summary>What a recording has that a movement by code has not.</summary>
    /// <param name="Shakes">How far each joint shakes from frame to frame, in degrees.</param>
    /// <param name="Lost">One frame in so many has a joint that is far off.</param>
    /// <param name="Slides">How far the whole body drifts to and fro, in metres: so the feet slide.</param>
    public sealed record Faults(double Shakes = 0, int Lost = 0, double Slides = 0);

    /// <summary>A movement as a .bvh file: a skeleton of its own with stretched arms, y up, in centimetres, and turns about z, x and y.</summary>
    public static string Bvh(string folder, string file, FigureBuild build, Recorded moves, Faults? faults = null, string style = "words", double rate = 30, double measure = 100)
    {
        faults ??= new();
        var b = FigureOwn.Of(build).Bones;
        var chance = new Random(7);
        var names = Names(b, style);
        var used = Enumerable.Range(0, names.Length).Where(j => !names[j].StartsWith("x_", StringComparison.Ordinal) && b.Movers.First(m => m.Joint == j).Bone is not (FigureBone.EyeL or FigureBone.EyeR)).ToList();
        var stands = b.Joints(b.Place(Stretched(b), 1));
        int On(int j) { int p = b.Skeleton.Joints[j].Parent; while (p >= 0 && !used.Contains(p)) p = b.Skeleton.Joints[p].Parent; return p; }
        static string N(double v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
        var o = new StringBuilder("HIERARCHY\n");
        var order = new List<int>();
        void Write(int j, int deep)
        {
            string tab = new('\t', deep);
            int on = On(j);
            V3 off = on < 0 ? V3.Zero : Y(stands[j].At - stands[on].At) * measure;
            order.Add(j);
            o.Append($"{tab}{(on < 0 ? "ROOT" : "JOINT")} {names[j]}\n{tab}{{\n{tab}\tOFFSET {N(off.X)} {N(off.Y)} {N(off.Z)}\n{tab}\tCHANNELS {(on < 0 ? "6 Xposition Yposition Zposition" : "3")} Zrotation Xrotation Yrotation\n");
            var below = used.Where(k => On(k) == j).ToList();
            foreach (int k in below) Write(k, deep + 1);
            if (below.Count == 0) { V3 tip = Y(stands[j].At - stands[on].At) * (0.7 * measure); o.Append($"{tab}\tEnd Site\n{tab}\t{{\n{tab}\t\tOFFSET {N(tip.X)} {N(tip.Y)} {N(tip.Z)}\n{tab}\t}}\n"); }
            o.Append(tab).Append("}\n");
        }
        Write(used.First(j => On(j) < 0), 0);
        int frames = (int)Math.Round(moves.Seconds * rate) + 1;
        o.Append($"MOTION\nFrames: {frames}\nFrame Time: {(1 / rate).ToString("0.000000", CultureInfo.InvariantCulture)}\n");
        for (int f = 0; f < frames; f++)
        {
            double t = f / rate;
            var now = b.Joints(b.Place(moves.Pose(t), 1));
            SolidTurn Turned(int j) => j < 0 ? SolidTurn.None : SolidTurn.Of(now[j]).After(SolidTurn.Of(stands[j]).Back);
            var row = new List<string>();
            foreach (int j in order)
            {
                int on = On(j);
                if (on < 0) { V3 p = Y(now[j].At + new V3(faults.Slides * Math.Sin(2.1 * t), faults.Slides * Math.Cos(1.7 * t) - faults.Slides, 0)) * measure; row.AddRange(new[] { N(p.X), N(p.Y), N(p.Z) }); }
                var turn = Y(Turned(on).Back.After(Turned(j)));
                double S() => (chance.NextDouble() + chance.NextDouble() + chance.NextDouble() - 1.5) * faults.Shakes;
                if (faults.Shakes > 0) turn = turn.After(SolidTurn.About(V3.Right, S())).After(SolidTurn.About(V3.Away, S())).After(SolidTurn.About(V3.Up, S()));
                if (faults.Lost > 0 && chance.Next(faults.Lost * order.Count) == 0 && on >= 0) turn = turn.After(SolidTurn.About(V3.Right, 55));
                // R = Rz Rx Ry.
                var m = turn.Placing;
                double x = Math.Asin(Math.Clamp(m.B.Z, -1, 1)), z = Math.Atan2(-m.B.X, m.B.Y), y = Math.Atan2(-m.A.Z, m.C.Z);
                row.AddRange(new[] { z, x, y }.Select(a => N(a * 180 / Math.PI)));
            }
            o.Append(string.Join(' ', row)).Append('\n');
        }
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, file);
        File.WriteAllText(path, o.ToString());
        return path;
    }

    // ------------------------------------------------------------------ glTF

    private sealed class Maker
    {
        private readonly List<byte> _data = new();
        public JsonArray Views { get; } = new();
        public JsonArray Lists { get; } = new();
        public JsonArray Nodes { get; } = new();
        public JsonArray Meshes { get; } = new();
        public JsonArray Materials { get; } = new();
        public JsonArray Animations { get; } = new();
        public JsonArray Skins { get; } = new();

        private int View(byte[] bytes)
        {
            while (_data.Count % 4 != 0) _data.Add(0);
            Views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = _data.Count, ["byteLength"] = bytes.Length });
            _data.AddRange(bytes);
            return Views.Count - 1;
        }

        public int Floats(string type, IReadOnlyList<double> v)
        {
            int wide = type switch { "SCALAR" => 1, "VEC3" => 3, "VEC4" => 4, _ => 16 };
            var bytes = new byte[v.Count * 4];
            for (int k = 0; k < v.Count; k++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(k * 4), (float)v[k]);
            Lists.Add(new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = 5126, ["count"] = v.Count / wide, ["type"] = type });
            return Lists.Count - 1;
        }

        public int Whole(string type, IReadOnlyList<int> v, bool wide)
        {
            var bytes = new byte[v.Count * (wide ? 4 : 2)];
            for (int k = 0; k < v.Count; k++) if (wide) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(k * 4), (uint)v[k]); else BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(k * 2), (ushort)v[k]);
            Lists.Add(new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = wide ? 5125 : 5123, ["count"] = v.Count / (type == "SCALAR" ? 1 : 4), ["type"] = type });
            return Lists.Count - 1;
        }

        public int Stuff(string name, string colour, double rough = 0.8)
        {
            var (r, g, b) = (Convert.ToInt32(colour[1..3], 16) / 255.0, Convert.ToInt32(colour[3..5], 16) / 255.0, Convert.ToInt32(colour[5..7], 16) / 255.0);
            static double Light(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            Materials.Add(new JsonObject { ["name"] = name, ["pbrMetallicRoughness"] = new JsonObject { ["baseColorFactor"] = new JsonArray(Light(r), Light(g), Light(b), 1), ["metallicFactor"] = 0, ["roughnessFactor"] = rough } });
            return Materials.Count - 1;
        }

        public int Node(JsonObject n) { Nodes.Add(n); return Nodes.Count - 1; }

        public string Save(string path, int root)
        {
            var all = new JsonObject { ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "made by code" }, ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(root) }) };
            foreach (var (name, list) in new[] { ("nodes", Nodes), ("meshes", Meshes), ("materials", Materials), ("accessors", Lists), ("bufferViews", Views), ("animations", Animations), ("skins", Skins) }) if (list.Count > 0) all[name] = list;
            while (_data.Count % 4 != 0) _data.Add(0);
            all["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = _data.Count });
            var json = Encoding.UTF8.GetBytes(all.ToJsonString()).ToList();
            while (json.Count % 4 != 0) json.Add(32);
            using var w = new BinaryWriter(File.Create(path));
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + json.Count + 8 + _data.Count));
            w.Write((uint)json.Count); w.Write(0x4E4F534Au); w.Write(json.ToArray());
            w.Write((uint)_data.Count); w.Write(0x004E4942u); w.Write(_data.ToArray());
            return path;
        }
    }

    private static JsonArray List(params double[] v) => new(v.Select(x => (JsonNode)x!).ToArray());

    /// <summary>How the shapes of our own faces are called in such files.</summary>
    private static readonly Dictionary<string, string> Shapes = new() { ["open"] = "jawOpen", ["wide"] = "mouthStretch", ["round"] = "mouthPucker", ["smile"] = "mouthSmile", ["sad"] = "mouthFrown", ["press"] = "mouthClose", ["tuck"] = "mouthRollLower", ["tongue"] = "tongueOut" };

    /// <summary>A person as a .glb file: skeleton, skin, shapes of the face, movements.</summary>
    /// <param name="measure">How many units of the file are a metre (100: it is made in centimetres and made smaller by its first node).</param>
    public static string Person(string folder, string file = "person.glb", string style = "words", FigureBuild? build = null, double measure = 1, IReadOnlyDictionary<string, Recorded>? motions = null, bool faces = true)
    {
        var f = FigureOwn.Of(build ?? Long);
        var b = f.Bones;
        var g = new Maker();
        var names = Names(b, style);
        Placing[] At(FigurePose p, FigureFace? face = null) { var j = b.Joints(b.Place(p, 1)); f.Faces.Put(face ?? new FigureFace(), j); return j; }
        var pose = Stretched(b);
        var stands = At(pose);
        int n = names.Length;
        int On(int j) => b.Skeleton.Joints[j].Parent;
        JsonObject Local(Placing[] all, int j)
        {
            var p = On(j) < 0 ? Placing.Same : all[On(j)];
            var turn = Y(SolidTurn.Of(p).Back.After(SolidTurn.Of(all[j])).Unit);
            V3 at = Y(p.Back.Of(all[j].At)) * measure;
            return new JsonObject { ["translation"] = List(at.X, at.Y, at.Z), ["rotation"] = List(turn.X, turn.Y, turn.Z, turn.W) };
        }
        for (int j = 0; j < n; j++)
        {
            var node = Local(stands, j);
            node["name"] = names[j];
            var below = Enumerable.Range(0, n).Where(k => On(k) == j).ToList();
            if (below.Count > 0) node["children"] = new JsonArray(below.Select(k => (JsonNode)k!).ToArray());
            g.Node(node);
        }
        var meshes = f.Posed(stands);
        var shut = new[] { f.Posed(At(pose, new FigureFace { EyeL = 0 })), f.Posed(At(pose, new FigureFace { EyeR = 0 })) };
        var bodies = new List<int>();
        for (int k = 0; k < f.Parts.Count; k++)
        {
            var (part, mesh) = (f.Parts[k], meshes[k]);
            var skin = part.Mesh.Skin!;
            const int stride = SolidMesh.Stride;
            int count = mesh.Points.Length / stride;
            V3 P(float[] of, int i, int c) => new(of[i * stride + c], of[i * stride + c + 1], of[i * stride + c + 2]);
            var places = new List<double>(); var ways = new List<double>();
            for (int i = 0; i < count; i++) { V3 p = Y(P(mesh.Points, i, 0)) * measure, w = Y(P(mesh.Points, i, 3)); places.AddRange(new[] { p.X, p.Y, p.Z }); ways.AddRange(new[] { w.X, w.Y, w.Z }); }
            var targets = new JsonArray();
            var called = new JsonArray();
            if (faces)
            {
                void Target(string name, Func<int, V3> goes, Func<int, V3> turns)
                {
                    var a = new List<double>(); var c = new List<double>();
                    for (int i = 0; i < count; i++) { V3 p = Y(goes(i)) * measure, w = Y(turns(i)); a.AddRange(new[] { p.X, p.Y, p.Z }); c.AddRange(new[] { w.X, w.Y, w.Z }); }
                    targets.Add(new JsonObject { ["POSITION"] = g.Floats("VEC3", a), ["NORMAL"] = g.Floats("VEC3", c) });
                    called.Add(name);
                }
                foreach (var s in skin.Shapes)
                {
                    var by = new Dictionary<int, int>();
                    for (int i = 0; i < s.Points.Length; i++) by[s.Points[i]] = i * 6;
                    Target(Shapes[s.Name], i => by.TryGetValue(i, out int q) ? new V3(s.By[q], s.By[q + 1], s.By[q + 2]) : V3.Zero, i => by.TryGetValue(i, out int q) ? new V3(s.By[q + 3], s.By[q + 4], s.By[q + 5]) : V3.Zero);
                }
                if (part.Slot == "skin") for (int s = 0; s < 2; s++) { var closed = shut[s][k].Points; Target("eyeBlink" + (s == 0 ? "Left" : "Right"), i => P(closed, i, 0) - P(mesh.Points, i, 0), i => P(closed, i, 3) - P(mesh.Points, i, 3)); }
            }
            string colour = f.Colours.GetValueOrDefault(part.Slot) ?? "#FFFFFF";
            var piece = new JsonObject
            {
                ["attributes"] = new JsonObject { ["POSITION"] = g.Floats("VEC3", places), ["NORMAL"] = g.Floats("VEC3", ways), ["JOINTS_0"] = g.Whole("VEC4", skin.Follows.Select(x => skin.Bones[x]).ToList(), false), ["WEIGHTS_0"] = g.Floats("VEC4", skin.Shares.Select(x => (double)x).ToList()) },
                ["indices"] = g.Whole("SCALAR", mesh.Faces, count > 65000), ["material"] = g.Stuff(part.Slot == "own" ? "mouth" : part.Slot, colour.StartsWith('#') ? colour : "#E9DED6"),
            };
            var made = new JsonObject { ["name"] = part.Slot, ["primitives"] = new JsonArray(piece) };
            if (targets.Count > 0) { piece["targets"] = targets; made["extras"] = new JsonObject { ["targetNames"] = called }; made["weights"] = List(new double[targets.Count]); }
            g.Meshes.Add(made);
            bodies.Add(g.Node(new JsonObject { ["name"] = part.Slot, ["mesh"] = g.Meshes.Count - 1, ["skin"] = 0 }));
        }
        var back = new List<double>();
        for (int j = 0; j < n; j++)
        {
            var turn = Y(SolidTurn.Of(stands[j])).Placing;
            var m = (turn with { At = Y(stands[j].At) * measure }).Back;
            back.AddRange(new[] { m.A.X, m.A.Y, m.A.Z, 0, m.B.X, m.B.Y, m.B.Z, 0, m.C.X, m.C.Y, m.C.Z, 0, m.At.X, m.At.Y, m.At.Z, 1 });
        }
        g.Skins.Add(new JsonObject { ["joints"] = new JsonArray(Enumerable.Range(0, n).Select(k => (JsonNode)k!).ToArray()), ["inverseBindMatrices"] = g.Floats("MAT4", back), ["skeleton"] = 0 });
        foreach (var (name, moves) in motions ?? new Dictionary<string, Recorded>())
        {
            int frames = (int)Math.Round(moves.Seconds * 30) + 1;
            var all = Enumerable.Range(0, frames).Select(i => At(moves.Pose(i / 30.0))).ToList();
            int times = g.Floats("SCALAR", Enumerable.Range(0, frames).Select(i => i / 30.0).ToList());
            var samplers = new JsonArray(); var channels = new JsonArray();
            void Track(int node, string path, string type, List<double> v) { samplers.Add(new JsonObject { ["input"] = times, ["output"] = g.Floats(type, v), ["interpolation"] = "LINEAR" }); channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = node, ["path"] = path } }); }
            for (int j = 0; j < n; j++)
            {
                if (names[j].StartsWith("x_", StringComparison.Ordinal)) continue;
                Track(j, "rotation", "VEC4", all.SelectMany(p => { var t = Y(SolidTurn.Of(On(j) < 0 ? Placing.Same : p[On(j)]).Back.After(SolidTurn.Of(p[j])).Unit); return new[] { t.X, t.Y, t.Z, t.W }; }).ToList());
                if (On(j) < 0) Track(j, "translation", "VEC3", all.SelectMany(p => { V3 v = Y(p[j].At) * measure; return new[] { v.X, v.Y, v.Z }; }).ToList());
            }
            if (moves.Talks is { } talks && faces)
                for (int k = 0; k < bodies.Count; k++)
                    if (g.Meshes[k]!["extras"] is { } extras && extras["targetNames"]!.AsArray().Select(x => x!.GetValue<string>()).ToList() is var called && called.IndexOf("jawOpen") is >= 0 and var open)
                        Track(bodies[k], "weights", "SCALAR", Enumerable.Range(0, frames).SelectMany(i => called.Select((_, c) => c == open ? talks(i / 30.0) : 0)).ToList());
            g.Animations.Add(new JsonObject { ["name"] = name, ["samplers"] = samplers, ["channels"] = channels });
        }
        int root = g.Node(new JsonObject { ["name"] = "figure", ["children"] = new JsonArray(bodies.Prepend(0).Select(k => (JsonNode)k!).ToArray()), ["scale"] = List(1 / measure, 1 / measure, 1 / measure) });
        Directory.CreateDirectory(folder);
        return g.Save(Path.Combine(folder, file), root);
    }

    /// <summary>A desk lamp that is alive: no person, with four joints ("base", "lower", "upper", "shade") and two movements: "Look around" and "Hop".</summary>
    public static string Lamp(string folder)
    {
        var g = new Maker();
        int red = g.Stuff("paint", "#D9483B", 0.45), steel = g.Stuff("steel", "#9AA3AD", 0.35), glow = g.Stuff("bulb", "#FFE9A8", 0.5);
        int Turned(string name, int stuff, params (double R, double H)[] curve)
        {
            var places = new List<double>(); var ways = new List<double>(); var faces = new List<int>();
            const int round = 40;
            for (int k = 1; k < curve.Length; k++)
            {
                var ((r0, h0), (r1, h1)) = (curve[k - 1], curve[k]);
                double l = Math.Sqrt((r1 - r0) * (r1 - r0) + (h1 - h0) * (h1 - h0));
                if (l < 1e-9) continue;
                int first = places.Count / 3;
                for (int a = 0; a <= round; a++)
                {
                    double w = a * 2 * Math.PI / round;
                    foreach (var (r, h) in new[] { (r0, h0), (r1, h1) }) { places.AddRange(new[] { r * Math.Cos(w), h, -r * Math.Sin(w) }); ways.AddRange(new[] { (h1 - h0) / l * Math.Cos(w), -(r1 - r0) / l, -(h1 - h0) / l * Math.Sin(w) }); }
                }
                for (int a = 0; a < round; a++) { int p = first + a * 2; faces.AddRange(new[] { p, p + 2, p + 3, p, p + 3, p + 1 }); }
            }
            g.Meshes.Add(new JsonObject { ["name"] = name, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = g.Floats("VEC3", places), ["NORMAL"] = g.Floats("VEC3", ways) }, ["indices"] = g.Whole("SCALAR", faces, false), ["material"] = stuff }) });
            return g.Meshes.Count - 1;
        }
        // Each arm is a stick from its joint up; the shade opens to the front.
        int foot = g.Node(new JsonObject { ["name"] = "foot", ["mesh"] = Turned("foot", red, (0, 0), (0.17, 0), (0.17, 0.02), (0.15, 0.035), (0.03, 0.05), (0.02, 0.07), (0, 0.07)) });
        int lowStick = g.Node(new JsonObject { ["name"] = "stick 1", ["mesh"] = Turned("stick 1", steel, (0, -0.01), (0.014, -0.01), (0.014, 0.31), (0, 0.31)) }), upStick = g.Node(new JsonObject { ["name"] = "stick 2", ["mesh"] = Turned("stick 2", steel, (0, -0.02), (0.014, -0.02), (0.014, 0.28), (0, 0.28)) });
        int cone = g.Node(new JsonObject { ["name"] = "cone", ["mesh"] = Turned("cone", red, (0, 0.05), (0.04, 0.05), (0.05, 0.02), (0.13, -0.13), (0.12, -0.13), (0.04, 0.0), (0, 0.0)), ["rotation"] = List(-0.5, 0, 0, Math.Sqrt(0.75)) }), bulb = g.Node(new JsonObject { ["name"] = "bulb", ["mesh"] = Turned("bulb", glow, (0, -0.10), (0.035, -0.085), (0.045, -0.055), (0.03, -0.015), (0, 0)), ["rotation"] = List(-0.5, 0, 0, Math.Sqrt(0.75)) });
        static JsonArray Q(double x, double y = 0, double z = 0) { var t = SolidTurn.About(V3.Away, y).After(SolidTurn.About(V3.Right, x)).After(SolidTurn.About(V3.Up, z)); return List(t.X, t.Y, t.Z, t.W); }
        int shade = g.Node(new JsonObject { ["name"] = "shade", ["translation"] = List(0, 0.28, 0), ["rotation"] = Q(-55), ["children"] = new JsonArray(cone, bulb) });
        int upper = g.Node(new JsonObject { ["name"] = "upper", ["translation"] = List(0, 0.31, 0), ["rotation"] = Q(75), ["children"] = new JsonArray(upStick, shade) });
        int lower = g.Node(new JsonObject { ["name"] = "lower", ["translation"] = List(0, 0.06, 0), ["rotation"] = Q(-25), ["children"] = new JsonArray(lowStick, upper) });
        int body = g.Node(new JsonObject { ["name"] = "base", ["children"] = new JsonArray(foot, lower) });
        void Moves(string name, double seconds, params (int Node, string Path, Func<double, JsonArray> Is)[] tracks)
        {
            int frames = (int)Math.Round(seconds * 30) + 1, times = g.Floats("SCALAR", Enumerable.Range(0, frames).Select(i => i / 30.0).ToList());
            var samplers = new JsonArray(); var channels = new JsonArray();
            foreach (var (node, path, at) in tracks)
            {
                samplers.Add(new JsonObject { ["input"] = times, ["output"] = g.Floats(path == "rotation" ? "VEC4" : "VEC3", Enumerable.Range(0, frames).SelectMany(i => at(i / 30.0).Select(v => v!.GetValue<double>())).ToList()) });
                channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = node, ["path"] = path } });
            }
            g.Animations.Add(new JsonObject { ["name"] = name, ["samplers"] = samplers, ["channels"] = channels });
        }
        static double Swing(double t, double each) => Math.Sin(2 * Math.PI * t / each);
        Moves("Look around", 4, (lower, "rotation", t => Q(-25, 35 * Swing(t, 4))), (shade, "rotation", t => Q(-55 + 12 * Swing(t, 2), 20 * Swing(t, 4))));
        Moves("Hop", 1.2, (body, "translation", t => List(0, 0.12 * Math.Max(0, Math.Sin(Math.PI * Math.Clamp((t - 0.45) / 0.45, 0, 1))), 0.25 * Math.Clamp((t - 0.45) / 0.45, 0, 1))), (lower, "rotation", t => Q(-25 - 22 * Math.Sin(Math.PI * Math.Clamp(t / 0.6, 0, 1)))), (upper, "rotation", t => Q(75 + 40 * Math.Sin(Math.PI * Math.Clamp(t / 0.6, 0, 1)))));
        Directory.CreateDirectory(folder);
        return g.Save(Path.Combine(folder, "lamp.glb"), body);
    }
}

/// <summary>Writes the sample files into the folder that CT_FIGURE_FILES names, so that they can be looked at.</summary>
public class FigureSampleFiles
{
    [Xunit.Fact]
    public void Written_when_asked_for()
    {
        if (Environment.GetEnvironmentVariable("CT_FIGURE_FILES") is not { Length: > 0 } folder) return;
        FigureSamples.Person(folder, "person.glb", "words", FigureSamples.Long, 100, new Dictionary<string, FigureSamples.Recorded> { ["Walk"] = FigureSamples.Walk(FigureSamples.Long, 4, true), ["Dance"] = FigureSamples.Dance(FigureSamples.Long), ["Pick up"] = FigureSamples.Bends(FigureSamples.Long) });
        FigureSamples.Lamp(folder);
        FigureSamples.Bvh(folder, "dance.bvh", FigureSamples.Long, FigureSamples.Dance(FigureSamples.Long), new(1.2, 40, 0.03));
        FigureSamples.Bvh(folder, "walk.bvh", FigureSamples.Long, FigureSamples.Walk(FigureSamples.Long, 3), new(0.8, 0, 0.02), "lines", 60, 1);
    }
}
