using System.Text.Json.Serialization;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Editing;

/// <summary>What a mark on a screenshot does.</summary>
public enum MarkKind
{
    /// <summary>Solid black box: the safe way to hide something.</summary>
    Hide,
    /// <summary>Large mosaic blocks. Weaker than <see cref="Hide"/>: short text can sometimes be guessed.</summary>
    Pixelate,
    /// <summary>Soft blur. The weakest: use it for faces and backgrounds, never for text that must stay secret.</summary>
    Blur,
    Box,
    Ellipse,
    Arrow,
    Text,
    /// <summary>A numbered circle (1, 2, 3...) to refer to in the step text.</summary>
    Number,
    /// <summary>Translucent yellow marker over an area.</summary>
    Highlight,
}

/// <summary>
/// One mark on a screenshot, in image pixels. An arrow points from <see cref="From"/> to <see cref="To"/>; text and
/// numbers are placed at <see cref="From"/>; every other kind covers the rectangle between the two points.
/// </summary>
public sealed record ImageMark(MarkKind Kind, PixelPoint From, PixelPoint To, string? Text = null, int Number = 0)
{
    [JsonIgnore]
    public PixelRect Area
    {
        get
        {
            int l = Math.Min(From.X, To.X), t = Math.Min(From.Y, To.Y);
            return new PixelRect(l, t, Math.Abs(To.X - From.X), Math.Abs(To.Y - From.Y));
        }
    }

    [JsonIgnore]
    public bool IsRedaction => Kind is MarkKind.Hide or MarkKind.Pixelate or MarkKind.Blur;

    /// <summary>Arrows, text and numbers are points or lines; the rest need some area.</summary>
    [JsonIgnore]
    public bool IsUsable => Kind switch
    {
        MarkKind.Text => !string.IsNullOrWhiteSpace(Text),
        MarkKind.Number => Number > 0,
        MarkKind.Arrow => Math.Abs(To.X - From.X) + Math.Abs(To.Y - From.Y) >= 6,
        _ => Area.Width >= 2 && Area.Height >= 2,
    };
}

/// <summary>A magnified copy of <see cref="Source"/> drawn at <see cref="Target"/> on the same screenshot.</summary>
public sealed record CloseUp(PixelRect Source, PixelRect Target);

/// <summary>Everything applied to one screenshot in one go.</summary>
public sealed record ImageEdit(IReadOnlyList<ImageMark> Marks, PixelRect? Crop = null, CloseUp? CloseUp = null)
{
    [JsonIgnore]
    public bool IsEmpty => Marks.Count == 0 && Crop is null && CloseUp is null;
    [JsonIgnore]
    public int RedactionCount => Marks.Count(m => m.IsRedaction);
    [JsonIgnore]
    public bool HasDrawing => CloseUp is not null || Marks.Any(m => !m.IsRedaction);
}

/// <summary>Draws arrows, shapes, text, numbers and close-ups onto a frame (anti-aliased; needs a UI toolkit).</summary>
public interface IImageAnnotator
{
    void Draw(CapturedFrame frame, IReadOnlyList<ImageMark> marks, CloseUp? closeUp);
}

/// <summary>Pixel operations used by image editing. All work in place on opaque BGRA frames.</summary>
public static class ImageOps
{
    /// <summary>Replaces the area with blocks of their average colour. The block size grows with the area.</summary>
    public static bool Pixelate(CapturedFrame frame, PixelRect area)
    {
        var r = area.Intersect(new PixelRect(0, 0, frame.Width, frame.Height));
        if (r.IsEmpty) return false;
        int block = Math.Clamp(Math.Min(r.Width, r.Height) / 6, 10, 48);
        var px = frame.Pixels;
        for (int by = r.Y; by < r.Bottom; by += block)
        for (int bx = r.X; bx < r.Right; bx += block)
        {
            int ex = Math.Min(bx + block, r.Right), ey = Math.Min(by + block, r.Bottom);
            long b = 0, g = 0, rd = 0, n = 0;
            for (int y = by; y < ey; y++)
            for (int x = bx, i = y * frame.Stride + bx * 4; x < ex; x++, i += 4) { b += px[i]; g += px[i + 1]; rd += px[i + 2]; n++; }
            byte ab = (byte)(b / n), ag = (byte)(g / n), ar = (byte)(rd / n);
            for (int y = by; y < ey; y++)
            for (int x = bx, i = y * frame.Stride + bx * 4; x < ex; x++, i += 4) { px[i] = ab; px[i + 1] = ag; px[i + 2] = ar; px[i + 3] = 255; }
        }
        return true;
    }

    /// <summary>Three box-blur passes (close to a Gaussian). Radius grows with the area so text is unreadable.</summary>
    public static bool Blur(CapturedFrame frame, PixelRect area)
    {
        var r = area.Intersect(new PixelRect(0, 0, frame.Width, frame.Height));
        if (r.IsEmpty) return false;
        int radius = Math.Clamp(Math.Min(r.Width, r.Height) / 8, 6, 30);
        int w = r.Width, h = r.Height;
        var a = new byte[w * h * 4];
        var b = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(frame.Pixels, (r.Y + y) * frame.Stride + r.X * 4, a, y * w * 4, w * 4);
        for (int pass = 0; pass < 3; pass++)
        {
            BoxPass(a, b, w, h, radius, horizontal: true);
            BoxPass(b, a, w, h, radius, horizontal: false);
        }
        for (int y = 0; y < h; y++) Buffer.BlockCopy(a, y * w * 4, frame.Pixels, (r.Y + y) * frame.Stride + r.X * 4, w * 4);
        return true;
    }

    private static void BoxPass(byte[] src, byte[] dst, int w, int h, int radius, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        int step = horizontal ? 4 : w * 4;
        for (int line = 0; line < lines; line++)
        {
            int start = horizontal ? line * w * 4 : line * 4;
            for (int c = 0; c < 3; c++)
            {
                int sum = 0;
                for (int k = -radius; k <= radius; k++) sum += src[start + Math.Clamp(k, 0, length - 1) * step + c];
                int window = radius * 2 + 1;
                for (int i = 0; i < length; i++)
                {
                    dst[start + i * step + c] = (byte)(sum / window);
                    int add = Math.Min(i + radius + 1, length - 1), remove = Math.Max(i - radius, 0);
                    sum += src[start + add * step + c] - src[start + remove * step + c];
                }
            }
            for (int i = 0; i < length; i++) dst[start + i * step + 3] = 255;
        }
    }

    /// <summary>
    /// Where to put a close-up of the area around a click: a 2× enlargement in the corner farthest from the click,
    /// at most 40% of the screenshot wide. Null when the screenshot is too small for it to help.
    /// </summary>
    public static CloseUp? CloseUpFor(int imageWidth, int imageHeight, PixelPoint click)
    {
        if (imageWidth < 320 || imageHeight < 200) return null;
        if (click.X < 0 || click.Y < 0 || click.X >= imageWidth || click.Y >= imageHeight) return null;
        int targetW = Math.Min((int)(imageWidth * 0.4), 640), targetH = (int)(targetW * 0.625);
        if (targetH > imageHeight * 0.45) { targetH = (int)(imageHeight * 0.45); targetW = (int)(targetH / 0.625); }
        int sourceW = targetW / 2, sourceH = targetH / 2;
        int sx = Math.Clamp(click.X - sourceW / 2, 0, imageWidth - sourceW);
        int sy = Math.Clamp(click.Y - sourceH / 2, 0, imageHeight - sourceH);
        const int margin = 12;
        int tx = click.X < imageWidth / 2 ? imageWidth - targetW - margin : margin;
        int ty = click.Y < imageHeight / 2 ? imageHeight - targetH - margin : margin;
        return new CloseUp(new PixelRect(sx, sy, sourceW, sourceH), new PixelRect(tx, ty, targetW, targetH));
    }

    /// <summary>The click position of a step in its screenshot's pixels, when known.</summary>
    public static PixelPoint? ClickInImage(RecordedStep step, int imageWidth, int imageHeight)
    {
        if (step.Pointer is not { } p || step.ScreenshotBounds is not { Width: > 0, Height: > 0 } b) return null;
        double sx = imageWidth / (double)b.Width, sy = imageHeight / (double)b.Height;
        var point = new PixelPoint((int)Math.Round((p.X - b.X) * sx), (int)Math.Round((p.Y - b.Y) * sy));
        return point.X >= 0 && point.Y >= 0 && point.X < imageWidth && point.Y < imageHeight ? point : null;
    }

    /// <summary>Where the step's element is in its screenshot, in the picture's pixels; null when it is not on it.</summary>
    public static PixelRect? ElementInImage(RecordedStep step, int imageWidth, int imageHeight)
    {
        if (step.TargetBounds is not { IsEmpty: false } e || step.ScreenshotBounds is not { Width: > 0, Height: > 0 } b || e.Intersect(b) is not { IsEmpty: false } seen) return null;
        double sx = imageWidth / (double)b.Width, sy = imageHeight / (double)b.Height;
        return new PixelRect((int)Math.Round((seen.X - b.X) * sx), (int)Math.Round((seen.Y - b.Y) * sy), Math.Max(1, (int)Math.Round(seen.Width * sx)), Math.Max(1, (int)Math.Round(seen.Height * sy)));
    }

    /// <summary>
    /// A drag's path in its screenshot's pixels, as [x, y, seconds] (at most <paramref name="most"/> points, kept a
    /// few pixels apart and inside the picture); null when the step has none. A drag recorded without its path
    /// goes straight from where it began to where it ended.
    /// </summary>
    public static List<double[]>? DragInImage(RecordedStep step, int imageWidth, int imageHeight, int most = 600)
    {
        if (step.Action != ActionKind.Drag || step.ScreenshotBounds is not { Width: > 0, Height: > 0 } b) return null;
        var raw = step.DragPath is { Count: >= 2 } path ? path
            : step.Pointer is { } p && step.DragEndPoint is { } e ? new List<PathPoint> { new(p.X, p.Y, 0), new(e.X, e.Y, 0) } : null;
        if (raw is null) return null;
        double sx = imageWidth / (double)b.Width, sy = imageHeight / (double)b.Height;
        var points = raw.Select(q => new Video.HandPoint(Math.Clamp((q.X - b.X) * sx, 0, imageWidth - 1), Math.Clamp((q.Y - b.Y) * sy, 0, imageHeight - 1), q.Ms / 1000.0)).ToList();
        points = Video.HandMotion.Thin(points, 3);
        if (points.Count > most)
        {
            int every = (int)Math.Ceiling(points.Count / (double)most);
            points = points.Where((_, i) => i % every == 0 || i == points.Count - 1).ToList();
        }
        if (points.Count < 2) return null;
        bool timed = step.DragPath is { Count: >= 2 } && points[^1].T > 0;
        return points.Select(q => timed ? new[] { Math.Round(q.X, 1), Math.Round(q.Y, 1), Math.Round(q.T, 3) } : new[] { Math.Round(q.X, 1), Math.Round(q.Y, 1) }).ToList();
    }
}

public static class RecordingStoreExtensions
{
    /// <summary>A new screenshot file whose name no step uses (step-number names may already be taken after edits).</summary>
    public static Stream CreateUniqueScreenshot(this IRecordingStore store, Guid sessionId, out string relativeName)
    {
        for (int n = 10_000; n < 100_000; n++)
        {
            if (store.ResolveScreenshot(sessionId, $"img/{n:D4}.png") is not null) continue;
            try { return store.CreateScreenshot(sessionId, n, out relativeName); }
            catch (IOException) when (store.ResolveScreenshot(sessionId, $"img/{n:D4}.png") is not null) { /* taken meanwhile */ }
        }
        throw new IOException("No free screenshot name is left in this recording.");
    }
}
