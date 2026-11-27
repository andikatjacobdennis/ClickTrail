using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Editing;

public interface IImageDecoder
{
    /// <summary>Decodes a PNG into a BGRA frame whose bounds are image coordinates (origin 0,0).</summary>
    CapturedFrame DecodePng(Stream source);
}

/// <summary>Edits a finished recording before it is shared. All edits are permanent in the session store.</summary>
public interface ISessionEditor
{
    /// <summary>
    /// Removes a step and renumbers the remaining steps 1..n. Its screenshot file stays in the session store until
    /// <see cref="PurgeRemovedScreenshots"/> (so the removal can be undone); it is never exported.
    /// </summary>
    bool RemoveStep(RecordingSession session, int stepNumber);

    /// <summary>Deletes screenshot files of removed steps that no step refers to any more. Returns the number deleted.</summary>
    int PurgeRemovedScreenshots(RecordingSession session) => 0;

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

    private readonly Dictionary<Guid, HashSet<string>> _removedFiles = new();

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
            if (!_removedFiles.TryGetValue(session.Id, out var set)) _removedFiles[session.Id] = set = new(StringComparer.OrdinalIgnoreCase);
            set.Add(file);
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

    public int PurgeRemovedScreenshots(RecordingSession session)
    {
        if (!_removedFiles.TryGetValue(session.Id, out var set)) return 0;
        var referenced = session.Steps.Select(s => s.ScreenshotFile).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        int deleted = 0;
        foreach (var file in set.Where(f => !referenced.Contains(f)).ToList())
        {
            try { _store.DeleteScreenshot(session.Id, file); deleted++; set.Remove(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed with the session later */ }
        }
        set.RemoveWhere(referenced.Contains);
        return deleted;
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
