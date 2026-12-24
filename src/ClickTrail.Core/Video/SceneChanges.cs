namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>
    /// The side a soft wipe, a swing, a passing object, a page or a dissolve starts from: "left", "right", "top", "bottom", a
    /// corner such as "top-left", or degrees as text ("0" from the left, "90" from the top). A page turns from the right and a
    /// dissolve comes everywhere at once when it is left out.
    /// </summary>
    public string? TransitionFrom { get; set; }
    /// <summary>
    /// Where a ripple or a circle starts, as shares of the frame: [0.5, 0.5] is its middle. Left out, a ripple starts at the
    /// last click of the scene before (the middle when there was none), and a circle in the middle.
    /// </summary>
    public double[]? TransitionAt { get; set; }
    /// <summary>The edge of a soft wipe: "line", "wave", "zigzag", "blinds", "circle", "clock" or "blocks".</summary>
    public string? TransitionShape { get; set; }
    /// <summary>For the transition "shader": a shader file of your own (HLSL) that makes the new scene out of the old one.</summary>
    public OwnShader? TransitionShader { get; set; }
    /// <summary>
    /// How long the change into this scene takes; left out: "canvas.transitionSeconds", and never less than 0.7 for a dissolve,
    /// 0.8 for a ripple and 1 for a page.
    /// </summary>
    public double? TransitionSeconds { get; set; }
}

/// <summary>The changes of scene that are worked out for each pixel: which way they go, and when each place changes.</summary>
public static class SceneChanges
{
    public static readonly IReadOnlyList<string> Sides = new[] { "left", "right", "top", "bottom", "top-left", "top-right", "bottom-left", "bottom-right" };
    public static readonly IReadOnlyList<string> Shapes = new[] { "line", "wave", "zigzag", "blinds", "circle", "clock", "blocks" };

    /// <summary>True for the changes made from both scenes as pictures, pixel by pixel.</summary>
    public static bool OfPixels(TransitionKind kind) => kind is TransitionKind.Black or TransitionKind.White or TransitionKind.SoftWipe or TransitionKind.Circle or TransitionKind.Swing or TransitionKind.Pass
        or TransitionKind.Dissolve or TransitionKind.Page or TransitionKind.Ripple or TransitionKind.Shader;

    /// <summary>How long a change takes when only the video's usual time is given: some need longer to be seen well.</summary>
    public static double Usual(TransitionKind kind, double seconds) => Math.Max(seconds, kind switch { TransitionKind.Dissolve => 0.7, TransitionKind.Ripple => 0.8, TransitionKind.Page => 1, _ => 0 });

    internal static IEnumerable<string> Problems(Scene s)
    {
        if (s.TransitionSeconds is < 0.1 or > 3) yield return "\"transitionSeconds\" must be between 0.1 and 3.";
        if (s.TransitionFrom is { } from && Read(from) is null) yield return $"\"transitionFrom\" must be {string.Join(", ", Sides)}, or degrees such as \"45\", not \"{from}\".";
        if (s.TransitionShape is { } shape && !Shapes.Contains(shape, StringComparer.OrdinalIgnoreCase)) yield return $"\"transitionShape\" must be {string.Join(", ", Shapes)}, not \"{shape}\".";
        if (s.TransitionShader is null && s.Transition == TransitionKind.Shader) yield return "the transition \"shader\" needs \"transitionShader\": a shader file of your own (.hlsl).";
        else if (s.TransitionShader is not null && s.Transition != TransitionKind.Shader) yield return "\"transitionShader\" is for the transition \"shader\".";
        else if (s.TransitionShader is { } own) foreach (var p in ShaderFile.Problems(ShaderUse.Change, own)) yield return p;
        if (s.TransitionShape is not null && s.Transition != TransitionKind.SoftWipe) yield return "\"transitionShape\" is for the transition \"soft-wipe\".";
        if (s.TransitionAt is { } at)
        {
            if (at.Length != 2 || at.Any(v => v is not (>= 0 and <= 1))) yield return "\"transitionAt\" is two shares of the frame, from its left and from its top: [0.5, 0.5] is its middle.";
            else if (s.Transition is not (TransitionKind.Ripple or TransitionKind.Circle)) yield return "\"transitionAt\" is for the transitions \"ripple\" and \"circle\".";
        }
    }

    /// <summary>The last click in a scene: its place in the picture's pixels, or null when nothing is clicked.</summary>
    public static (double X, double Y)? LastClick(CompositionTimeline timeline, int scene)
    {
        (double At, double X, double Y)? last = null;
        double length = timeline.Lengths[scene];
        void See(double at, double? x, double? y) { if (x is { } px && y is { } py && at <= length && (last is not { } l || at >= l.At)) last = (at, px, py); }
        bool hand = timeline.Hands.Count > scene && timeline.Hands[scene] is { Visible: true };
        if (hand) foreach (var c in timeline.Hands[scene]!.Clicks) See(c.At, c.X, c.Y);
        foreach (var o in timeline.Composition.Scenes[scene].Overlays)
        {
            if (o.Type == OverlayType.Ripple) See(o.Start, o.X, o.Y);
            // A pointer without a hand presses where it ends.
            else if (o.Type == OverlayType.Pointer && !hand) See(o.End ?? length, o.ToX ?? o.X, o.ToY ?? o.Y);
        }
        return last is { } found ? (found.X, found.Y) : null;
    }

    /// <summary>The way a change goes, as a direction of length 1 (x to the right, y down).</summary>
    public static (double X, double Y) Way(string? from, TransitionKind kind) =>
        from is not null && Read(from) is { } way ? way : kind is TransitionKind.Swing or TransitionKind.Page ? (-1, 0) : (1, 0);

    private static (double X, double Y)? Read(string from)
    {
        double d = Math.Sqrt(0.5);
        switch (from.Trim().ToLowerInvariant())
        {
            case "left": return (1, 0);
            case "right": return (-1, 0);
            case "top": return (0, 1);
            case "bottom": return (0, -1);
            case "top-left": return (d, d);
            case "top-right": return (-d, d);
            case "bottom-left": return (d, -d);
            case "bottom-right": return (-d, -d);
        }
        return double.TryParse(from, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double turn) && turn is >= -360 and <= 360
            ? (Math.Cos(turn * Math.PI / 180), Math.Sin(turn * Math.PI / 180)) : null;
    }

    /// <summary>How wide the soft edge of each shape is, as a share of the whole way.</summary>
    public static double Softness(string? shape) => (shape ?? "line").ToLowerInvariant() switch
    {
        "wave" => 0.07, "zigzag" => 0.02, "blinds" => 0.16, "circle" => 0.16, "clock" => 0.035, "blocks" => 0.22, "noise" or "noise-from" => 0.2, _ => 0.24,
    };

    /// <summary>
    /// When each pixel of a dissolve changes: clouds of every size, so that patches of the new scene appear and grow
    /// together. As much of the frame changes in each part of the time. <paramref name="sided"/>: from one side to the other.
    /// </summary>
    private static float[] Clouds(bool sided, (double X, double Y) way, int w, int h)
    {
        var field = new float[w * h];
        double reach = Math.Abs(way.X) * w + Math.Abs(way.Y) * h;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                // Each size of cloud is turned another way, so no straight edges of its grid are seen.
                double sum = 0, high = 1, size = Math.Sqrt((double)w * h) / 5.5;
                for (int n = 0; n < 5; n++, high *= 0.55, size *= 0.45)
                {
                    double cos = Turns[n].Cos, sin = Turns[n].Sin;
                    sum += high * Cloud((x * cos - y * sin) / size + 40 + n * 17.3, (x * sin + y * cos) / size + 40 + n * 9.7);
                }
                double v = sum / 2.11;
                if (sided) v = v * 0.7 + (((x + 0.5 - w / 2.0) * way.X + (y + 0.5 - h / 2.0) * way.Y) / reach + 0.5) * 0.9;
                field[y * w + x] = (float)v;
            }
        });
        // Ranked: a value says what share of the frame has changed before it.
        const int steps = 4096;
        float low = field.Min(), span = Math.Max(1e-6f, field.Max() - low);
        var count = new int[steps + 1];
        foreach (float v in field) count[(int)((v - low) / span * (steps - 1)) + 1]++;
        for (int i = 1; i <= steps; i++) count[i] += count[i - 1];
        Parallel.For(0, h, y =>
        {
            for (int k = y * w; k < (y + 1) * w; k++)
            {
                float at = (field[k] - low) / span * (steps - 1);
                int i = (int)at;
                field[k] = (count[i] + (count[i + 1] - count[i]) * (at - i)) / field.Length;
            }
        });
        return field;
    }

    private static readonly (double Cos, double Sin)[] Turns = new[] { 0.5, 1.75, 2.9, 4.3, 5.6 }.Select(a => (Math.Cos(a), Math.Sin(a))).ToArray();

    /// <summary>Smooth noise from 0 to 1: a number at each whole place, and a soft way between them.</summary>
    private static double Cloud(double x, double y)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        double top = Chance(ix, iy) + (Chance(ix + 1, iy) - Chance(ix, iy)) * fx, low = Chance(ix, iy + 1) + (Chance(ix + 1, iy + 1) - Chance(ix, iy + 1)) * fx;
        return top + (low - top) * fy;
    }

    /// <summary>When each pixel changes: 0 first, 1 last.</summary>
    public static float[] Field(string? shape, (double X, double Y) way, int w, int h)
    {
        if (shape is "noise" or "noise-from") return Clouds(shape == "noise-from", way, w, h);
        var field = new float[w * h];
        double reach = Math.Abs(way.X) * w + Math.Abs(way.Y) * h, across = Math.Abs(way.X) * h + Math.Abs(way.Y) * w;
        double far = Math.Sqrt((double)w * w + (double)h * h) / 2, cell = Math.Max(8, w / 16.0);
        string kind = (shape ?? "line").ToLowerInvariant();
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double cx = x + 0.5 - w / 2.0, cy = y + 0.5 - h / 2.0;
                double d = (cx * way.X + cy * way.Y) / reach + 0.5, q = (cy * way.X - cx * way.Y) / Math.Max(1, across) + 0.5;
                field[y * w + x] = (float)Math.Clamp(kind switch
                {
                    "wave" => (d + 0.06 + 0.06 * Math.Sin(q * Math.PI * 5)) / 1.12,
                    "zigzag" => (d + 0.1 * Math.Abs(q * 8 - Math.Floor(q * 8) - 0.5) * 2) / 1.1,
                    "blinds" => (d * 9 - Math.Floor(Math.Min(d, 0.99999) * 9)) * 0.6 + d * 0.4,
                    "circle" => Math.Sqrt(cx * cx + cy * cy) / far,
                    "clock" => (Math.Atan2(cx, -cy) / (2 * Math.PI) + 1) % 1,
                    "blocks" => Chance((int)(x / cell), (int)(y / cell)) * 0.75 + d * 0.25,
                    _ => d,
                }, 0, 1);
            }
        });
        return field;
    }

    /// <summary>A number from 0 to 1 for a block, the same on every run.</summary>
    private static double Chance(int x, int y)
    {
        uint k = (uint)(x * 374761393 + y * 668265263);
        k = (k ^ (k >> 13)) * 1274126177;
        return ((k ^ (k >> 16)) & 0xFFFF) / 65535.0;
    }
}
