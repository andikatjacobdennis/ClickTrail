using System.Collections.Concurrent;

namespace ClickTrail.Core.Video;

/// <summary>
/// ClickTrail's own drawn characters (a child and a grown-up) in four views, and props, made of simple shapes: not a
/// copy of anyone's character. Their colours are slots the composition can change.
/// </summary>
public static class CharacterSamples
{
    public static readonly string[] Names = { "kid", "grown" };
    public static readonly string[] Views = { "front", "three-quarter", "side", "back" };
    public static readonly string[] Hands = { "open", "fist", "point", "thumb" };
    public static readonly string[] Props = { "book", "cup", "ball", "letter", "key", "apple" };
    public static readonly string[] Slots = { "skin", "hair", "shirt", "trousers", "shoes" };

    private static readonly ConcurrentDictionary<string, Rig> Made = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"sample:kid" gives "kid"; "sample" the child.</summary>
    public static string? NameOf(string? rig) => rig is null or "" or "sample" ? "kid"
        : rig.StartsWith("sample:", StringComparison.OrdinalIgnoreCase) ? rig[7..].Trim().ToLowerInvariant() : null;

    /// <summary>A sample in a view, or null for a name or view it does not have.</summary>
    public static Rig? Sample(string name, string view)
    {
        if (!Names.Contains(name, StringComparer.OrdinalIgnoreCase) || !Views.Contains(view, StringComparer.OrdinalIgnoreCase)) return null;
        return Made.GetOrAdd(name + "|" + view, _ => Build(name.ToLowerInvariant(), view.ToLowerInvariant()));
    }

    private sealed record Body(double HeadY, double HeadRx, double HeadRy, double Neck, double ShoulderX, double ShoulderY, double Upper,
        double Fore, double HipY, double TorsoW, double LegX, double Thigh, double Shin, double Hand, string Shirt, string Hair, string Trousers);

    private static readonly Body Kid = new(-82, 15, 15.5, -66, 11.5, -63, 13, 12, -40, 11, 5, 17, 17, 3.8, "#E0533D", "#3B2A20", "#2E4A7D");
    private static readonly Body Grown = new(-87.5, 11.5, 12.5, -75, 12.5, -72.5, 15, 14, -45, 12, 5.5, 20, 19, 3.6, "#3E8E7E", "#6B4A2B", "#3A3F4B");

    private static Rig Build(string name, string view)
    {
        var b = name == "grown" ? Grown : Kid;
        bool front = view == "front", back = view == "back", side = view == "side", three = view == "three-quarter";
        var parts = new List<RigPart>();
        int Add(string part, string? parent, (double, double) pivot, double z, IReadOnlyList<RigShape> shapes, IReadOnlyDictionary<string, IReadOnlyList<RigShape>>? swaps = null, bool soft = false)
        {
            parts.Add(new RigPart
            {
                Name = part, Parent = parent is null ? -1 : parts.FindIndex(p => p.Name == parent), Pivot = pivot, Z = z, Shapes = shapes, Soft = soft,
                ShapeSwaps = swaps ?? new Dictionary<string, IReadOnlyList<RigShape>>(),
            });
            return parts.Count - 1;
        }
        static RigShape Cap(string fill, double x1, double y1, double x2, double y2, double r) => new(RigShapeKind.Capsule, fill, new[] { x1, y1, x2, y2 }, r);
        static RigShape Box(string fill, double x, double y, double w, double h, double r) => new(RigShapeKind.Box, fill, new[] { x, y, w, h }, r);
        static RigShape Oval(string fill, double x, double y, double rx, double ry, bool outline = true) => new(RigShapeKind.Ellipse, fill, new[] { x, y, rx, ry }, 0, outline);

        // Seen from the side or three-quarter (facing right), the arm and leg on the left of the drawing are the near
        // ones; the far ones are drawn behind, a shade darker ("slot-").
        double torsoW = side ? b.TorsoW * 0.72 : three ? b.TorsoW * 0.88 : b.TorsoW;
        double torsoX = three ? 0.8 : 0;
        double shoulderTop = b.ShoulderY - 4, hipBottom = b.HipY + 5;
        Add("hips", null, (0, b.HipY), 2, new[] { Box("trousers", -torsoW + 1 + torsoX, b.HipY - 4, 2 * torsoW - 2, 10, 4) });
        Add("torso", "hips", (0, b.HipY - 2), 3, new[] { Box("shirt", -torsoW + torsoX, shoulderTop, 2 * torsoW, hipBottom - shoulderTop - 4, 7) });

        // The grown-up's tie hangs from its collar and swings after the body (every view has the same parts, in the
        // same order; from behind it is not seen).
        if (name == "grown")
        {
            double tx = side ? torsoW - 1.2 : three ? torsoX + torsoW * 0.35 : 0, ty = shoulderTop + 1.5, w = side ? 0.6 : 1;
            Add("tie", "torso", (tx, ty), 3.5, back ? Array.Empty<RigShape>() : new[]
            {
                new RigShape(RigShapeKind.Polygon, "#B83A3A", new[] { tx - 1.3 * w, ty + 2.2, tx + 1.3 * w, ty + 2.2, tx + 2.2 * w, ty + 16, tx, ty + 18.5, tx - 2.2 * w, ty + 16 }),
                new RigShape(RigShapeKind.Polygon, "#B83A3A", new[] { tx - 1.7 * w, ty - 0.6, tx + 1.7 * w, ty - 0.6, tx + 1.2 * w, ty + 2.6, tx - 1.2 * w, ty + 2.6 }),
            }, soft: true);
        }
        double headX = side ? 1 : three ? 1.5 : 0;
        var head = new List<RigShape> { Cap("skin", 0, b.Neck - 4, 0, b.Neck + 2, 3.5), Oval("skin", headX, b.HeadY, b.HeadRx * (side ? 0.97 : 1), b.HeadRy) };
        if (side) head.Add(Oval("skin", headX + b.HeadRx * 0.97, b.HeadY + 1.5, 2, 2.3));                       // the nose
        head.Add(new RigShape(RigShapeKind.Polygon, "hair", Hair(b, view, headX)));
        if (side || three) head.Add(Oval("skin-", headX - b.HeadRx * (side ? 0.22 : 0.45), b.HeadY + 2.5, 1.9, 2.7));   // the ear
        Add("head", "torso", (0, b.Neck), 5, head);

        foreach (var (s, sign) in new[] { ("L", -1.0), ("R", 1.0) })
        {
            bool near = front || back || s == "L";
            string shade = near ? "" : "-";
            double sx = side ? 0 : three ? (s == "L" ? -b.ShoulderX * 0.7 : b.ShoulderX * 0.6) : sign * b.ShoulderX;
            double armZ = near ? 4 : 0.5, legZ = near ? 1.5 : 1;
            double elbowY = b.ShoulderY + b.Upper, wristY = elbowY + b.Fore;
            double ex = sx + sign * (front || back ? 0.5 : 0), wx = ex + sign * (front || back ? 0.5 : 0);
            Add("upperArm" + s, "torso", (sx, b.ShoulderY), armZ, new[] { Cap("shirt" + shade, sx, b.ShoulderY, ex, elbowY, 4) });
            Add("forearm" + s, "upperArm" + s, (ex, elbowY), armZ + 0.1, new[] { Cap("skin" + shade, ex, elbowY, wx, wristY, 3) });
            double hy = wristY + 1;
            var open = new RigShape[] { Oval("skin" + shade, wx, hy + 2.5, b.Hand, b.Hand * 1.1) };
            var hands = new Dictionary<string, IReadOnlyList<RigShape>>
            {
                ["open"] = open,
                ["fist"] = new[] { Oval("skin" + shade, wx, hy + 2.2, b.Hand * 0.95, b.Hand * 0.95) },
                ["point"] = new[] { Cap("skin" + shade, wx, hy + 2.5, wx, hy + 8.5, 1.3), Oval("skin" + shade, wx, hy + 2.2, b.Hand * 0.9, b.Hand * 0.9) },
                ["thumb"] = new[] { Cap("skin" + shade, wx - sign * 2.5, hy + 2, wx - sign * 4.5, hy - 2.5, 1.4), Oval("skin" + shade, wx, hy + 2.2, b.Hand * 0.95, b.Hand * 0.95) },
            };
            Add("hand" + s, "forearm" + s, (wx, hy), armZ + 0.2, open, hands);

            double lx = side ? sign * 1 : three ? (s == "L" ? -3.5 : 4) : sign * b.LegX;
            double knee = b.HipY + 2 + b.Thigh, ankle = knee + b.Shin;
            Add("thigh" + s, "hips", (lx, b.HipY + 2), legZ, new[] { Cap("trousers" + shade, lx, b.HipY + 2, lx, knee, 4.6) });
            Add("shin" + s, "thigh" + s, (lx, knee), legZ + 0.1, new[] { Cap("trousers" + shade, lx, knee, lx, ankle - 1, 4) });
            var shoe = front || back ? Box("shoes" + shade, lx - 4 + sign * 1, ankle - 1.5, 8, 5.5, 2.5) : Box("shoes" + shade, lx - 3.5, ankle - 1.5, 11.5, 5.5, 2.5);
            Add("foot" + s, "shin" + s, (lx, ankle), legZ + 0.2, new[] { shoe });
        }

        // The face: eyes and mouth where the view puts them.
        double ey = b.HeadY + 1, my = b.HeadY + b.HeadRy * 0.45, gap = b.HeadRx * 0.38;
        var eyes = back ? Array.Empty<(double, double, double)>()
            : side ? new[] { (headX + b.HeadRx * 0.62, ey, 0.75) }
            : three ? new[] { (headX + b.HeadRx * 0.05, ey, 1.0), (headX + b.HeadRx * 0.68, ey, 0.75) }
            : new[] { (-gap, ey, 1.0), (gap, ey, 1.0) };
        var mouth = side ? (headX + b.HeadRx * 0.72, my) : three ? (headX + b.HeadRx * 0.42, my) : (0.0, my);
        return new Rig
        {
            Parts = parts, Ground = 0, Top = -100, View = view, Sample = true, Eyes = eyes, MouthAt = mouth,
            MouthWidth = side ? 3.6 : three ? 5.5 : 7,
            Colours = new Dictionary<string, string>
            {
                ["skin"] = "#F2C9A0", ["hair"] = b.Hair, ["shirt"] = b.Shirt, ["trousers"] = b.Trousers, ["shoes"] = "#2B2B2B",
            },
        };
    }

    /// <summary>Hair over the top of the head with a fringe; seen from behind, over all of it.</summary>
    private static double[] Hair(Body b, string view, double headX)
    {
        var points = new List<double>();
        double rx = b.HeadRx + 0.8, ry = b.HeadRy + 0.8, cy = b.HeadY;
        if (view == "back")
        {
            for (int k = 0; k <= 32; k++)
            {
                double a = Math.PI + Math.PI * 1.08 * k / 32 - 0.04 * Math.PI;
                points.Add(headX + rx * Math.Cos(a)); points.Add(cy + ry * Math.Sin(a));
            }
            points.AddRange(new[] { headX + rx * 0.9, cy + ry * 0.55, headX, cy + ry * 0.68, headX - rx * 0.9, cy + ry * 0.55 });
            return points.ToArray();
        }
        double from = view == "side" ? 0.92 : view == "three-quarter" ? 0.97 : 1.0, to = view == "side" ? 2.12 : 2.0;
        for (int k = 0; k <= 32; k++)
        {
            double a = Math.PI * (from + (to - from) * k / 32);
            points.Add(headX + rx * Math.Cos(a)); points.Add(cy + ry * Math.Sin(a));
        }
        // The fringe, from the forehead's side back across: well above the eyes.
        double fy = cy - b.HeadRy * 0.38;
        if (view == "side")
            points.AddRange(new[] { headX + rx * 0.62, fy, headX + rx * 0.2, fy - 1.5, headX - rx * 0.35, fy + 3, headX - rx * 0.8, cy + ry * 0.2 });
        else
        {
            double l = view == "three-quarter" ? -rx * 0.85 : -rx, r = rx;
            points.AddRange(new[] { headX + r * 0.86, fy + 1, headX + r * 0.45, fy - 0.5, headX + r * 0.05, fy + 1.2, headX + l * 0.35, fy - 0.8, headX + l * 0.75, fy + 1.5 });
        }
        return points.ToArray();
    }

    /// <summary>A prop's shapes in a box one unit high, centred on its middle; held at its middle.</summary>
    public static IReadOnlyList<RigShape>? Prop(string name) => name.ToLowerInvariant() switch
    {
        "book" => new[]
        {
            new RigShape(RigShapeKind.Box, "#2F6DB5", new[] { -0.38, -0.5, 0.76, 1.0 }, 0.06),
            new RigShape(RigShapeKind.Box, "#F4EFE2", new[] { -0.3, -0.42, 0.62, 0.84 }, 0.03, false),
            new RigShape(RigShapeKind.Box, "#2F6DB5", new[] { -0.38, -0.5, 0.12, 1.0 }, 0.04),
        },
        "cup" => new[]
        {
            new RigShape(RigShapeKind.Capsule, "#F4EFE2", new[] { 0.3, -0.15, 0.3, 0.15 }, 0.16),
            new RigShape(RigShapeKind.Box, "#F4EFE2", new[] { -0.32, -0.42, 0.62, 0.9 }, 0.12),
            new RigShape(RigShapeKind.Box, "#E0533D", new[] { -0.32, -0.12, 0.62, 0.2 }, 0, false),
        },
        "ball" => new[]
        {
            new RigShape(RigShapeKind.Ellipse, "#F2B134", new[] { 0, 0, 0.5, 0.5 }),
            new RigShape(RigShapeKind.Capsule, "#E0533D", new[] { -0.47, 0, 0.47, 0 }, 0.07, false),
        },
        "letter" => new[]
        {
            new RigShape(RigShapeKind.Box, "#F4EFE2", new[] { -0.5, -0.33, 1.0, 0.66 }, 0.04),
            new RigShape(RigShapeKind.Polygon, "#D9D1BE", new[] { -0.48, -0.31, 0, 0.05, 0.48, -0.31 }),
        },
        "key" => new[]
        {
            new RigShape(RigShapeKind.Ellipse, "#E3B23C", new[] { 0, -0.3, 0.2, 0.2 }),
            new RigShape(RigShapeKind.Capsule, "#E3B23C", new[] { 0, -0.12, 0, 0.48 }, 0.07),
            new RigShape(RigShapeKind.Capsule, "#E3B23C", new[] { 0, 0.3, 0.15, 0.3 }, 0.06),
            new RigShape(RigShapeKind.Capsule, "#E3B23C", new[] { 0, 0.44, 0.12, 0.44 }, 0.06),
        },
        "apple" => new[]
        {
            new RigShape(RigShapeKind.Capsule, "#5A3A22", new[] { 0, -0.5, 0.04, -0.32 }, 0.04),
            new RigShape(RigShapeKind.Ellipse, "#D8352A", new[] { 0, 0.05, 0.45, 0.42 }),
            new RigShape(RigShapeKind.Ellipse, "#4C9A3B", new[] { 0.14, -0.4, 0.13, 0.06 }),
        },
        _ => null,
    };
}
