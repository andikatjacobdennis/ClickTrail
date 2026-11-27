using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Storage;

namespace StepsRecorder.Core.Editing;

public interface IImageDecoder
{
    /// <summary>Decodes a PNG into a BGRA frame whose bounds are image coordinates (origin 0,0).</summary>
    CapturedFrame DecodePng(Stream source);
}

/// <summary>Edits a finished recording before it is shared. All edits are permanent in the session store.</summary>
public interface ISessionEditor
{
    /// <summary>Removes a step and its screenshot, then renumbers the remaining steps 1..n.</summary>
    bool RemoveStep(RecordingSession session, int stepNumber);

    /// <summary>
    /// Permanently covers areas of a step's screenshot with solid black. Rectangles are in image pixels.
    /// The original pixels are not kept anywhere.
    /// </summary>
    bool Redact(RecordingSession session, int stepNumber, IReadOnlyList<PixelRect> imageRects);
}

public sealed class SessionEditor : ISessionEditor
{
    private readonly IRecordingStore _store;
    private readonly IImageEncoder _encoder;
    private readonly IImageDecoder _decoder;

    public SessionEditor(IRecordingStore store, IImageEncoder encoder, IImageDecoder decoder)
    {
        _store = store;
        _encoder = encoder;
        _decoder = decoder;
    }

    public bool RemoveStep(RecordingSession session, int stepNumber)
    {
        var step = session.Steps.FirstOrDefault(s => s.Number == stepNumber);
        if (step is null) return false;
        session.Steps.Remove(step);
        if (step.ScreenshotFile is { } file)
        {
            try { _store.DeleteScreenshot(session.Id, file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed with the session later */ }
        }
        if (step.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped && session.FailedCaptures > 0)
            session.FailedCaptures--;
        // Renumber so shared output has no gaps. Screenshot files keep their stored names; exports name
        // images by the new step number.
        for (int i = 0; i < session.Steps.Count; i++) session.Steps[i].Number = i + 1;
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }

    public bool Redact(RecordingSession session, int stepNumber, IReadOnlyList<PixelRect> imageRects)
    {
        var step = session.Steps.FirstOrDefault(s => s.Number == stepNumber);
        if (step is not { HasScreenshot: true } || imageRects.Count == 0) return false;
        var path = _store.ResolveScreenshot(session.Id, step.ScreenshotFile)
                   ?? throw new FileNotFoundException("The screenshot file is missing from the session store.");

        CapturedFrame frame;
        using (var fs = File.OpenRead(path)) frame = _decoder.DecodePng(fs);
        using (frame)
        {
            int applied = Redaction.Apply(frame, imageRects);
            if (applied == 0) return false;
            _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(frame, s));
            step.RedactedAreas += applied;
        }
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }
}

/// <summary>Solid, irreversible redaction (no blur or pixelation, which can leak text).</summary>
public static class Redaction
{
    /// <returns>The number of rectangles that covered at least one pixel.</returns>
    public static int Apply(CapturedFrame frame, IEnumerable<PixelRect> imageRects)
    {
        int applied = 0;
        var image = new PixelRect(0, 0, frame.Width, frame.Height);
        foreach (var rect in imageRects)
        {
            var r = rect.Intersect(image);
            if (r.IsEmpty) continue;
            applied++;
            var px = frame.Pixels;
            for (int y = r.Y; y < r.Bottom; y++)
            {
                int row = y * frame.Stride;
                for (int x = r.X; x < r.Right; x++)
                {
                    int i = row + x * 4;
                    px[i] = 0;
                    px[i + 1] = 0;
                    px[i + 2] = 0;
                    px[i + 3] = 255;
                }
            }
        }
        return applied;
    }
}

/// <summary>Maps a rectangle drawn over a displayed (scaled) image to image pixels.</summary>
public static class RedactionGeometry
{
    /// <summary>
    /// Converts a view rectangle (any corner order) to image pixels, rounding outwards so the drawn area is fully
    /// covered, and clips it to the image. Returns an empty rectangle when nothing remains.
    /// </summary>
    public static PixelRect ViewToImage(double x1, double y1, double x2, double y2,
        double viewWidth, double viewHeight, int imageWidth, int imageHeight)
    {
        if (viewWidth <= 0 || viewHeight <= 0 || imageWidth <= 0 || imageHeight <= 0) return default;
        double sx = imageWidth / viewWidth, sy = imageHeight / viewHeight;
        double left = Math.Min(x1, x2) * sx, right = Math.Max(x1, x2) * sx;
        double top = Math.Min(y1, y2) * sy, bottom = Math.Max(y1, y2) * sy;
        int l = (int)Math.Floor(left), t = (int)Math.Floor(top);
        int r = (int)Math.Ceiling(right), b = (int)Math.Ceiling(bottom);
        return new PixelRect(l, t, r - l, b - t).Intersect(new PixelRect(0, 0, imageWidth, imageHeight));
    }

    /// <summary>Image pixels back to view units (for drawing pending redactions).</summary>
    public static (double X, double Y, double Width, double Height) ImageToView(PixelRect r,
        double viewWidth, double viewHeight, int imageWidth, int imageHeight)
    {
        double sx = viewWidth / imageWidth, sy = viewHeight / imageHeight;
        return (r.X * sx, r.Y * sy, r.Width * sx, r.Height * sy);
    }
}
