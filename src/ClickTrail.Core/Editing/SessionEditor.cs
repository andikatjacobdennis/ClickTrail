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
    /// As <see cref="PurgeRemovedScreenshots(RecordingSession)"/>, but keeps <paramref name="stillNeeded"/>: files of
    /// removed steps that undo can still bring back.
    /// </summary>
    int PurgeRemovedScreenshots(RecordingSession session, IReadOnlyCollection<string> stillNeeded) => PurgeRemovedScreenshots(session);

    /// <summary>
    /// Lets go of what is kept for a recording the review is done with: its list of removed screenshots, and the
    /// earlier versions of its edited screenshots (their files are deleted).
    /// </summary>
    void Forget(RecordingSession session) { }

    /// <summary>
    /// Permanently covers areas of a step's screenshot with solid black. Rectangles are in image pixels.
    /// The original pixels are not kept anywhere.
    /// </summary>
    bool Redact(RecordingSession session, int stepNumber, IReadOnlyList<PixelRect> imageRects);

    /// <summary>
    /// Applies marks, a close-up and a crop to a step's screenshot. Edits without hiding can be reverted with
    /// <see cref="RevertImage"/>; hiding (box, pixelate, blur) also throws away every earlier version of the image.
    /// </summary>
    bool EditImage(RecordingSession session, int stepNumber, ImageEdit edit) => false;
    /// <summary>Uses another picture as the step's screenshot (the previous one can be restored with <see cref="RevertImage"/>).</summary>
    bool ReplaceScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => false;
    /// <summary>
    /// For a session being built (an import): puts the picture in place for the step without keeping a version to
    /// go back to and without saving the session; the caller saves once when every picture is in.
    /// </summary>
    bool PutScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => ReplaceScreenshot(session, stepNumber, image);
    bool CanRevertImage(RecordingSession session, int stepNumber) => false;
    /// <summary>Restores the screenshot as it was before the last image edit or replacement.</summary>
    bool RevertImage(RecordingSession session, int stepNumber) => false;
}

public sealed class SessionEditor : ISessionEditor
{
    private readonly IRecordingStore _store;
    private readonly IImageEncoder _encoder;
    private readonly IImageDecoder _decoder;

    private readonly IImageAnnotator? _annotator;

    private readonly Dictionary<Guid, HashSet<string>> _removedFiles = new();

    private sealed record ImageVersion(string Backup, PixelRect? Bounds, int Redacted);

    /// <summary>Earlier versions of edited screenshots, newest last, per session and screenshot file.</summary>
    private readonly Dictionary<(Guid Session, string File), List<ImageVersion>> _versions = new();
    public const int MaxVersions = 10;

    public SessionEditor(IRecordingStore store, IImageEncoder encoder, IImageDecoder decoder, IImageAnnotator? annotator = null)
    {
        _store = store;
        _encoder = encoder;
        _decoder = decoder;
        _annotator = annotator;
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

    public int PurgeRemovedScreenshots(RecordingSession session) => PurgeRemovedScreenshots(session, Array.Empty<string>());

    public int PurgeRemovedScreenshots(RecordingSession session, IReadOnlyCollection<string> stillNeeded)
    {
        if (!_removedFiles.TryGetValue(session.Id, out var set)) return 0;
        var referenced = session.Steps.Select(s => s.ScreenshotFile).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keep = new HashSet<string>(referenced.Concat(stillNeeded), StringComparer.OrdinalIgnoreCase);
        int deleted = 0;
        foreach (var file in set.Where(f => !keep.Contains(f)).ToList())
        {
            try { _store.DeleteScreenshot(session.Id, file); deleted++; set.Remove(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed with the session later */ }
        }
        // Back in a step (undone): no longer removed. Kept only for undo: still removed, purged once undo is gone.
        set.RemoveWhere(referenced.Contains);
        return deleted;
    }

    public void Forget(RecordingSession session)
    {
        _removedFiles.Remove(session.Id);
        foreach (var key in _versions.Keys.Where(k => k.Session == session.Id).ToList()) DropVersions(key.Session, key.File);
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
        DropVersions(session.Id, step.ScreenshotFile!);
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }

    public bool EditImage(RecordingSession session, int stepNumber, ImageEdit edit)
    {
        var step = session.Steps.FirstOrDefault(s => s.Number == stepNumber);
        if (step is not { HasScreenshot: true } || edit.IsEmpty) return false;
        var drawn = edit.Marks.Where(m => !m.IsRedaction && m.IsUsable).ToList();
        if ((drawn.Count > 0 || edit.CloseUp is not null) && _annotator is null)
            throw new NotSupportedException("Drawing on screenshots is not available.");
        var path = _store.ResolveScreenshot(session.Id, step.ScreenshotFile)
                   ?? throw new FileNotFoundException("The screenshot file is missing from the session store.");

        CapturedFrame frame;
        using (var fs = File.OpenRead(path)) frame = _decoder.DecodePng(fs);
        using (frame)
        {
            int hidden = 0;
            // Hiding first, so a close-up or a crop can never show what was hidden.
            foreach (var m in edit.Marks.Where(m => m.IsRedaction && m.IsUsable))
            {
                bool done = m.Kind switch
                {
                    MarkKind.Hide => Redaction.Apply(frame, new[] { m.Area }) > 0,
                    MarkKind.Pixelate => ImageOps.Pixelate(frame, m.Area),
                    _ => ImageOps.Blur(frame, m.Area),
                };
                if (done) hidden++;
            }
            if (drawn.Count > 0 || edit.CloseUp is not null) _annotator!.Draw(frame, drawn, edit.CloseUp);

            var whole = new PixelRect(0, 0, frame.Width, frame.Height);
            PixelRect? crop = edit.Crop?.Intersect(whole);
            if (crop is { } c && (c.Width < 8 || c.Height < 8 || c == whole)) crop = null;
            if (hidden == 0 && drawn.Count == 0 && edit.CloseUp is null && crop is null) return false;

            if (hidden == 0) KeepVersion(session.Id, step, path);
            if (crop is { } cr)
            {
                using var cropped = frame.Crop(cr);
                _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(cropped, s));
                if (step.ScreenshotBounds is { Width: > 0, Height: > 0 } b)
                {
                    double sx = b.Width / (double)frame.Width, sy = b.Height / (double)frame.Height;
                    step.ScreenshotBounds = new PixelRect(b.X + (int)Math.Round(cr.X * sx), b.Y + (int)Math.Round(cr.Y * sy),
                        Math.Max(1, (int)Math.Round(cr.Width * sx)), Math.Max(1, (int)Math.Round(cr.Height * sy)));
                }
            }
            else
            {
                _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(frame, s));
            }
            if (hidden > 0)
            {
                step.RedactedAreas += hidden;
                DropVersions(session.Id, step.ScreenshotFile!);
            }
        }
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }

    public bool ReplaceScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => Put(session, stepNumber, image, building: false);

    public bool PutScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => Put(session, stepNumber, image, building: true);

    private bool Put(RecordingSession session, int stepNumber, CapturedFrame image, bool building)
    {
        var step = session.Steps.FirstOrDefault(s => s.Number == stepNumber);
        if (step is null || step.IsNote || image.Width < 1 || image.Height < 1) return false;
        var current = step.ScreenshotFile is null ? null : _store.ResolveScreenshot(session.Id, step.ScreenshotFile);
        if (current is not null)
        {
            if (!building) KeepVersion(session.Id, step, current);
            _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(image, s));
        }
        else
        {
            string rel;
            using (var s = _store.CreateUniqueScreenshot(session.Id, out rel)) _encoder.EncodePng(image, s);
            if (step.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped && session.FailedCaptures > 0) session.FailedCaptures--;
            step.ScreenshotFile = rel;
        }
        step.ScreenshotStatus = ScreenshotStatus.Captured;
        step.ScreenshotNote = null;
        step.ScreenshotBounds = null; // a picture from elsewhere: the click position no longer applies
        step.RedactedAreas = 0;
        session.IsSaved = false;
        if (!building) _store.Save(session);
        return true;
    }

    public bool CanRevertImage(RecordingSession session, int stepNumber) =>
        session.Steps.FirstOrDefault(s => s.Number == stepNumber) is { ScreenshotFile: { } f }
        && _versions.TryGetValue((session.Id, f), out var v) && v.Count > 0;

    public bool RevertImage(RecordingSession session, int stepNumber)
    {
        var step = session.Steps.FirstOrDefault(s => s.Number == stepNumber);
        if (step?.ScreenshotFile is not { } file || !_versions.TryGetValue((session.Id, file), out var list) || list.Count == 0) return false;
        var last = list[^1];
        list.RemoveAt(list.Count - 1);
        var backup = _store.ResolveScreenshot(session.Id, last.Backup);
        if (backup is null) return false;
        var bytes = File.ReadAllBytes(backup);
        _store.ReplaceScreenshot(session.Id, file, s => s.Write(bytes));
        TryDelete(session.Id, last.Backup);
        step.ScreenshotBounds = last.Bounds;
        step.RedactedAreas = last.Redacted;
        step.ScreenshotStatus = ScreenshotStatus.Captured;
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }

    private void KeepVersion(Guid sessionId, RecordedStep step, string currentPath)
    {
        string rel;
        using (var target = _store.CreateUniqueScreenshot(sessionId, out rel))
        using (var source = File.OpenRead(currentPath))
            source.CopyTo(target);
        var key = (sessionId, step.ScreenshotFile!);
        if (!_versions.TryGetValue(key, out var list)) _versions[key] = list = new();
        list.Add(new ImageVersion(rel, step.ScreenshotBounds, step.RedactedAreas));
        while (list.Count > MaxVersions)
        {
            TryDelete(sessionId, list[0].Backup);
            list.RemoveAt(0);
        }
    }

    /// <summary>After hiding something, no earlier version may survive (it would still show what was hidden).</summary>
    private void DropVersions(Guid sessionId, string file)
    {
        if (!_versions.Remove((sessionId, file), out var list)) return;
        foreach (var v in list) TryDelete(sessionId, v.Backup);
    }

    private void TryDelete(Guid sessionId, string rel)
    {
        try { _store.DeleteScreenshot(sessionId, rel); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed with the session */ }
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
