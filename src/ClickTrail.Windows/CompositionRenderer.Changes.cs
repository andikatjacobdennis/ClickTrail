using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The changes of scene worked out pixel by pixel from the two scenes, each drawn whole: through black or white, a wipe
/// with a soft or shaped edge, a circle in the accent colour, a fast swing sideways, something passing close to the
/// camera, a dissolve in patches, a page that turns, and a ripple from the last click.
/// </summary>
public sealed partial class CompositionRenderer
{
    private (string Key, float[] Field)? _changeField;
    private (int Index, double Local, (double X, double Y)? At)? _leftAt;

    /// <summary>Where a change starts, in shares of the frame: where the scene says; for a ripple else the last click of the scene before; else the middle.</summary>
    private (double X, double Y) ChangeFrom(int from, double fromLocal, Scene s, TransitionKind kind)
    {
        if (s.TransitionAt is { Length: 2 } said) return (said[0], said[1]);
        if (kind != TransitionKind.Ripple) return (0.5, 0.5);
        if (_leftAt is not { } kept || kept.Index != from || kept.Local != fromLocal) _leftAt = kept = (from, fromLocal, Clicked());
        return kept.At ?? (0.5, 0.5);

        (double, double)? Clicked()
        {
            var click = SceneChanges.LastClick(_timeline, from);
            if (click is null && C.Scenes[from].Step is { } n && _clicks.TryGetValue(n, out var recorded) && recorded is { } r) click = (r.X, r.Y);
            if (click is not { } at) return null;
            // Drawing the scene (without painting it) says where its picture lies in the frame at its end.
            SceneDrawing(from, fromLocal);
            if (_screenMap is not { } map) return null;
            var seen = _sceneView.Transform(map(at.X, at.Y));
            return (Math.Clamp(seen.X / _width, 0, 1), Math.Clamp(seen.Y / _height, 0, 1));
        }
    }

    private BitmapSource Changed(int from, double fromLocal, int to, double toLocal, double t)
    {
        var s = C.Scenes[to];
        var kind = C.TransitionInto(to);
        var place = ChangeFrom(from, fromLocal, s, kind);
        if (_describing && SceneId(from, fromLocal, last: true) is { } before && SceneId(to, toLocal, last: false) is { } after)
        {
            _standIn = true;
            string starts = kind is TransitionKind.Ripple or TransitionKind.Circle ? FormattableString.Invariant($"|{place.X:R},{place.Y:R}") : "";
            if (kind == TransitionKind.Shader) starts = "|" + (s.TransitionShader is { } file ? SolidOwn.From(file)?.Signature : null) + "|" + HexOf(Color.FromRgb(Paper.R, Paper.G, Paper.B));
            return PictureFingerprint.StandIn(FormattableString.Invariant($"change|{before}|{after}|{kind}|{s.TransitionFrom}|{s.TransitionShape}{starts}|{Accent}|{C.Canvas.Fps * _timeline.TransitionLength(to):R}|{t:R}"));
        }
        var a = SceneBefore(from, fromLocal).Pixels;
        // Through black or white the new scene is not seen in the first half, nor the old one in the second.
        if (kind is TransitionKind.Black or TransitionKind.White)
        {
            byte to8 = kind == TransitionKind.White ? (byte)255 : (byte)0;
            double p = VideoPlan.Ease(t);
            return Picture(p < 0.5 ? Toward(a, to8, p * 2) : Toward(ScenePixels(to, toLocal), to8, 2 - p * 2));
        }
        var b = ScenePixels(to, toLocal);
        var way = SceneChanges.Way(s.TransitionFrom, kind);
        return Picture(kind switch
        {
            TransitionKind.SoftWipe => Wiped(a, b, s.TransitionShape, way, t),
            TransitionKind.Circle => Circled(a, b, place, t),
            TransitionKind.Swing => Swung(a, b, way, t, 1 / Math.Max(2, C.Canvas.Fps * _timeline.TransitionLength(to))),
            TransitionKind.Dissolve => Wiped(a, b, s.TransitionFrom is null ? "noise" : "noise-from", way, t),
            TransitionKind.Ripple => PixelEffectWork.Rippled(a, b, _width, _height, place.X * _width, place.Y * _height, t),
            TransitionKind.Shader => ChangedByShader(a, b, s, t, _timeline.TransitionLength(to)),
            TransitionKind.Page => PixelEffectWork.Turned(a, b, _width, _height, way.X, way.Y, PageLean(way), t),
            _ => Passed(a, b, way, t),
        });
    }

    /// <summary>A page turned from a side leans a little at first, so that its lower corner (or its right one) lifts before the rest; from a corner it goes straight.</summary>
    private static double PageLean((double X, double Y) way) => way switch { ( < -0.999, _) => 16, ( > 0.999, _) => -16, (_, > 0.999) => 12, (_, < -0.999) => -12, _ => 0 };

    private static byte[] Toward(byte[] px, byte colour, double share)
    {
        int k = (int)Math.Round(Math.Clamp(share, 0, 1) * 256);
        var made = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, 16, part =>
        {
            for (int i = (int)((long)px.Length / 4 * part / 16) * 4, end = (int)((long)px.Length / 4 * (part + 1) / 16) * 4; i < end; i += 4)
            {
                for (int c = 0; c < 3; c++) made[i + c] = (byte)(px[i + c] + (((colour - px[i + c]) * k + 128) >> 8));
                made[i + 3] = (byte)(px[i + 3] + (((255 - px[i + 3]) * k + 128) >> 8));
            }
        });
        return made;
    }

    private byte[] Wiped(byte[] a, byte[] b, string? shape, (double X, double Y) way, double t)
    {
        string key = FormattableString.Invariant($"{shape}|{way.X:R}|{way.Y:R}");
        if (_changeField?.Key != key) _changeField = (key, SceneChanges.Field(shape, way, _width, _height));
        var field = _changeField!.Value.Field;
        float soft = (float)SceneChanges.Softness(shape), at = (float)(VideoPlan.Ease(t) * (1 + soft)), per = 1 / soft;
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        int w = _width;
        Parallel.For(0, _height, y =>
        {
            for (int x = 0, i = y * w * 4, f = y * w; x < w; x++, i += 4, f++)
            {
                float v = Math.Clamp((at - field[f]) * per, 0, 1);
                int k = (int)(v * v * (3 - 2 * v) * 256 + 0.5f);
                for (int c = 0; c < 4; c++) made[i + c] = (byte)(a[i + c] + (((b[i + c] - a[i + c]) * k + 128) >> 8));
            }
        });
        return made;
    }

    /// <summary>A disc of the accent colour grows from a place (the middle, when none is given), and the new scene grows inside it.</summary>
    private byte[] Circled(byte[] a, byte[] b, (double X, double Y) from, double t)
    {
        double mx = from.X * _width, my = from.Y * _height, wide = Math.Max(mx, _width - mx), high = Math.Max(my, _height - my);
        double far = Math.Sqrt(wide * wide + high * high) + 2;
        double outer = far * VideoPlan.Ease(Math.Clamp(t / 0.78, 0, 1)), inner = far * VideoPlan.Ease(Math.Clamp((t - 0.22) / 0.78, 0, 1));
        var tone = Accent;
        var colour = new[] { tone.B, tone.G, tone.R, (byte)255 };
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        int w = _width, h = _height;
        Parallel.For(0, h, y =>
        {
            double cy = y + 0.5 - my;
            for (int x = 0, i = y * w * 4; x < w; x++, i += 4)
            {
                double cx = x + 0.5 - mx, r = Math.Sqrt(cx * cx + cy * cy);
                int disc = (int)(Math.Clamp(outer - r + 0.5, 0, 1) * 256), hole = (int)(Math.Clamp(inner - r + 0.5, 0, 1) * 256);
                if (inner <= 0) hole = 0;
                if (outer <= 0) disc = 0;
                for (int c = 0; c < 4; c++)
                {
                    int v = a[i + c] + (((colour[c] - a[i + c]) * disc + 128) >> 8);
                    made[i + c] = (byte)(v + (((b[i + c] - v) * hole + 128) >> 8));
                }
            }
        });
        return made;
    }

    /// <summary>
    /// The camera swings fast to the next scene beside this one: both slide by, blurred along the way as far as the picture
    /// moves in one frame.
    /// </summary>
    private byte[] Swung(byte[] a, byte[] b, (double X, double Y) way, double t, double frame)
    {
        static double Go(double p)
        {
            p = Math.Clamp(p, 0, 1);
            return p < 0.5 ? 16 * p * p * p * p * p : 1 - Math.Pow(2 - 2 * p, 5) / 2;
        }
        bool upright = Math.Abs(way.Y) > Math.Abs(way.X);
        bool forward = upright ? way.Y > 0 : way.X > 0;   // the pictures move right (or down): the new scene comes from the left (or the top)
        int w = _width, h = _height, length = upright ? h : w;
        int moved = (int)Math.Round(length * Go(t));
        int blur = (int)Math.Round(length * (Go(t + frame / 2) - Go(t - frame / 2)) * 0.45);
        blur = Math.Min(blur, length / 3);
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        // The two scenes lie side by side along the way: position p of the strip is the first scene up to its end, then
        // the second. What the camera sees starts "from" along that strip.
        var first = forward ? b : a;
        var second = forward ? a : b;
        int start = forward ? length - moved : moved;
        int span = 2 * blur + 1;
        if (!upright)
        {
            Parallel.For(0, h, y =>
            {
                int row = y * w * 4;
                Span<int> sum = stackalloc int[4];
                for (int p = start - blur; p <= start + blur; p++) Add(sum, first, second, row, p, w, 1);
                for (int x = 0; x < w; x++)
                {
                    for (int c = 0; c < 4; c++) made[row + x * 4 + c] = (byte)((sum[c] + span / 2) / span);
                    Add(sum, first, second, row, start + x + blur + 1, w, 1);
                    Add(sum, first, second, row, start + x - blur, w, -1);
                }
            });
            return made;
        }
        int stride = w * 4;
        Parallel.For(0, 16, part =>
        {
            int lo = (int)((long)w * part / 16) * 4, hi = (int)((long)w * (part + 1) / 16) * 4;
            var sums = new int[hi - lo];
            void Row(int p, int sign)
            {
                p = Math.Clamp(p, 0, 2 * h - 1);
                var from = p < h ? first : second;
                int at = (p < h ? p : p - h) * stride;
                for (int i = lo; i < hi; i++) sums[i - lo] += sign * from[at + i];
            }
            for (int p = start - blur; p <= start + blur; p++) Row(p, 1);
            for (int y = 0; y < h; y++)
            {
                for (int i = lo; i < hi; i++) made[y * stride + i] = (byte)((sums[i - lo] + span / 2) / span);
                Row(start + y + blur + 1, 1);
                Row(start + y - blur, -1);
            }
        });
        return made;

        static void Add(Span<int> sum, byte[] first, byte[] second, int row, int p, int w, int sign)
        {
            p = Math.Clamp(p, 0, 2 * w - 1);
            var from = p < w ? first : second;
            int i = row + (p < w ? p : p - w) * 4;
            for (int c = 0; c < 4; c++) sum[c] += sign * from[i + c];
        }
    }

    /// <summary>Something dark and out of focus passes close to the camera, and the new scene is there behind it.</summary>
    private byte[] Passed(byte[] a, byte[] b, (double X, double Y) way, double t)
    {
        var tone = Accent;
        // A little of the accent colour in a near-black, so it belongs to the video.
        double[] colour = { 10 + tone.B * 0.07, 9 + tone.G * 0.07, 8 + tone.R * 0.07, 255 };
        double reach = Math.Abs(way.X) * _width + Math.Abs(way.Y) * _height, half = 0.3, soft = 0.13;
        double p = -half - soft + (1 + 2 * (half + soft)) * (t * 0.55 + VideoPlan.Ease(t) * 0.45);
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        int w = _width, h = _height;
        Parallel.For(0, h, y =>
        {
            for (int x = 0, i = y * w * 4; x < w; x++, i += 4)
            {
                double cx = x + 0.5 - w / 2.0, cy = y + 0.5 - h / 2.0;
                // Leaning a little, and uneven at its edges, as nothing real is a straight bar.
                double d = (cx * way.X + cy * way.Y) / reach + 0.5, q = (cy * way.X - cx * way.Y) / Math.Max(1, Math.Abs(way.X) * h + Math.Abs(way.Y) * w);
                double off = d - p + q * 0.09 + 0.02 * Math.Sin(q * 7);
                double v = Math.Clamp((half + soft - Math.Abs(off)) / soft, 0, 1);
                int k = (int)(v * v * (3 - 2 * v) * 256 + 0.5);
                var from = off < 0 ? b : a;
                double lit = 1 + 0.5 * Math.Max(0, 1 - Math.Abs(off + half * 0.45) / (half * 0.6));   // a soft sheen along one side
                for (int c = 0; c < 4; c++)
                {
                    int over = (int)Math.Min(255, c < 3 ? colour[c] * lit : 255);
                    made[i + c] = (byte)(from[i + c] + (((over - from[i + c]) * k + 128) >> 8));
                }
            }
        });
        return made;
    }
}
