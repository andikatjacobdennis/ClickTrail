using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Storage;
using static ClickTrail.Core.Text.AppWords;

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
    /// What a picture of this size could keep of the step's screenshot (its marks, hidden areas, crop, close-up and the
    /// place of the click); null when there is nothing to keep or the picture has another shape.
    /// </summary>
    KeptEdits? KeptFor(RecordingSession session, int stepNumber, int width, int height) => null;
    /// <summary>As <see cref="ReplaceScreenshot"/>, with everything on the new picture that <see cref="KeptFor"/> names.</summary>
    bool ReplaceAndKeep(RecordingSession session, int stepNumber, CapturedFrame image) => ReplaceScreenshot(session, stepNumber, image);
    /// <summary>
    /// Takes the step's own screenshot back after it was changed in another program. What is hidden stays counted, and the
    /// place of the click stays when the picture has the same shape. The one before can be restored with <see cref="RevertImage"/>.
    /// </summary>
    bool TakeBack(RecordingSession session, int stepNumber, CapturedFrame image) => false;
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

    private sealed record ImageVersion(string Backup, PixelRect? Bounds, int Redacted, List<MadeEdit>? Edits);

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
                   ?? throw new FileNotFoundException(T("The screenshot file is missing from the session store."));

        CapturedFrame frame;
        using (var fs = File.OpenRead(path)) frame = _decoder.DecodePng(fs);
        using (frame)
        {
            int applied = Redaction.Apply(frame, imageRects);
            if (applied == 0) return false;
            _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(frame, s));
            step.RedactedAreas += applied;
            Remember(step, new ImageEdit(imageRects.Select(r => new ImageMark(MarkKind.Hide, new PixelPoint(r.X, r.Y), new PixelPoint(r.Right, r.Bottom))).ToList()), frame, step.ScreenshotBounds);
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
        var path = _store.ResolveScreenshot(session.Id, step.ScreenshotFile)
                   ?? throw new FileNotFoundException(T("The screenshot file is missing from the session store."));

        CapturedFrame frame;
        using (var fs = File.OpenRead(path)) frame = _decoder.DecodePng(fs);
        using (frame)
        {
            if (Make(frame, edit) is not { } made) return false;
            if (made.Hidden == 0) KeepVersion(session.Id, step, path);
            var before = step.ScreenshotBounds;
            if (made.Cut is { } cut)
            {
                using var cropped = frame.Crop(cut);
                _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(cropped, s));
                step.ScreenshotBounds = MadeEdit.Cut(before, cut, frame.Width, frame.Height);
            }
            else
            {
                _store.ReplaceScreenshot(session.Id, step.ScreenshotFile!, s => _encoder.EncodePng(frame, s));
            }
            Remember(step, edit, frame, before);
            if (made.Hidden > 0)
            {
                step.RedactedAreas += made.Hidden;
                DropVersions(session.Id, step.ScreenshotFile!);
            }
        }
        session.IsSaved = false;
        _store.Save(session);
        return true;
    }

    /// <summary>
    /// Puts hidden areas, marks and a close-up on the picture in memory. Gives how many areas were hidden and where the
    /// picture is still to be cut; null when the edit changes nothing.
    /// </summary>
    private (int Hidden, PixelRect? Cut)? Make(CapturedFrame frame, ImageEdit edit)
    {
        var drawn = edit.Marks.Where(m => !m.IsRedaction && m.IsUsable).ToList();
        if ((drawn.Count > 0 || edit.CloseUp is not null) && _annotator is null)
            throw new NotSupportedException(T("Drawing on screenshots is not available."));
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
        PixelRect? cut = edit.Crop?.Intersect(whole);
        if (cut is { } c && (c.Width < 8 || c.Height < 8 || c == whole)) cut = null;
        return hidden == 0 && drawn.Count == 0 && edit.CloseUp is null && cut is null ? null : (hidden, cut);
    }

    /// <summary>Keeps an edit with what the picture was before it. Past the most, nothing more is kept: a part of them would be wrong.</summary>
    private static void Remember(RecordedStep step, ImageEdit edit, CapturedFrame before, PixelRect? bounds)
    {
        var made = step.ImageEdits ?? new();
        if (made.Count < MadeEdit.Most) step.ImageEdits = made.Append(new MadeEdit(edit, before.Width, before.Height, bounds)).ToList();
    }

    /// <summary>
    /// Where a picture of this size fits in: before which edit the old picture was like it. Exactly its size comes first,
    /// then its shape; the earliest edit wins, because then all of them can be made again. -1 when it fits nowhere.
    /// </summary>
    private int FitsBefore(RecordingSession session, RecordedStep step, int width, int height)
    {
        var sizes = (step.ImageEdits ?? new()).Select(m => (m.Width, m.Height)).ToList();
        if (_store.ResolveScreenshot(session.Id, step.ScreenshotFile) is { } path && PngSize(path) is { } now) sizes.Add(now);
        int exact = sizes.FindIndex(s => s == (width, height));
        return exact >= 0 ? exact : sizes.FindIndex(s => MadeEdit.SameShape(s.Item1, s.Item2, width, height));
    }

    /// <summary>A picture's size from the first bytes of its file.</summary>
    private static (int Width, int Height)? PngSize(string path)
    {
        Span<byte> head = stackalloc byte[24];
        using var file = File.OpenRead(path);
        if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head[12..16].SequenceEqual("IHDR"u8)) return null;
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[16..]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[20..]));
    }

    public KeptEdits? KeptFor(RecordingSession session, int stepNumber, int width, int height)
    {
        if (session.Steps.FirstOrDefault(s => s.Number == stepNumber) is not { HasScreenshot: true } step) return null;
        int from = FitsBefore(session, step, width, height);
        if (from < 0) return null;
        var made = step.ImageEdits ?? new();
        var edits = made.Skip(from).Select(m => m.Edit).ToList();
        var marks = edits.SelectMany(e => e.Marks).Where(m => m.IsUsable).ToList();
        var bounds = from < made.Count ? made[from].Bounds : step.ScreenshotBounds;
        var kept = new KeptEdits(from, marks.Count(m => !m.IsRedaction), marks.Count(m => m.IsRedaction), edits.Any(e => e.Crop is not null), edits.Any(e => e.CloseUp is not null),
            step.Pointer is { } p && bounds is { } b && b.Contains(p));
        return kept.Count == 0 ? null : kept;
    }

    public bool ReplaceAndKeep(RecordingSession session, int stepNumber, CapturedFrame image)
    {
        if (KeptFor(session, stepNumber, image.Width, image.Height) is not { } kept) return Put(session, stepNumber, image, building: false);
        var step = session.Steps.First(s => s.Number == stepNumber);
        var made = step.ImageEdits ?? new();
        var bounds = kept.From < made.Count ? made[kept.From].Bounds : step.ScreenshotBounds;
        var again = new List<MadeEdit>();
        int hidden = 0;
        // All in memory: the new picture is never stored without what has to be hidden on it.
        var frame = image.Crop(new PixelRect(0, 0, image.Width, image.Height));
        try
        {
            foreach (var m in made.Skip(kept.From))
            {
                var edit = m.For(frame.Width, frame.Height);
                again.Add(new MadeEdit(edit, frame.Width, frame.Height, bounds));
                if (Make(frame, edit) is not { } done) continue;
                hidden += done.Hidden;
                if (done.Cut is not { } cut) continue;
                bounds = MadeEdit.Cut(bounds, cut, frame.Width, frame.Height);
                var part = frame.Crop(cut);
                frame.Dispose();
                frame = part;
            }
            return Put(session, stepNumber, frame, building: false, s => (s.ScreenshotBounds, s.RedactedAreas, s.ImageEdits) = (bounds, hidden, again.Count == 0 ? null : again));
        }
        finally { frame.Dispose(); }
    }

    public bool TakeBack(RecordingSession session, int stepNumber, CapturedFrame image)
    {
        if (session.Steps.FirstOrDefault(s => s.Number == stepNumber) is not { HasScreenshot: true } step) return false;
        var now = _store.ResolveScreenshot(session.Id, step.ScreenshotFile) is { } path ? PngSize(path) : null;
        var bounds = now is { } n && MadeEdit.SameShape(n.Width, n.Height, image.Width, image.Height) ? step.ScreenshotBounds : null;
        var (hidden, edits) = (step.RedactedAreas, step.ImageEdits);
        return Put(session, stepNumber, image, building: false, s => (s.ScreenshotBounds, s.RedactedAreas, s.ImageEdits) = (bounds, hidden, edits));
    }

    public bool ReplaceScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => Put(session, stepNumber, image, building: false);

    public bool PutScreenshot(RecordingSession session, int stepNumber, CapturedFrame image) => Put(session, stepNumber, image, building: true);

    /// <param name="keep">Says what the new picture has of the old one, before the session is saved.</param>
    private bool Put(RecordingSession session, int stepNumber, CapturedFrame image, bool building, Action<RecordedStep>? keep = null)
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
        step.ImageEdits = null;
        keep?.Invoke(step);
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
        step.ImageEdits = last.Edits;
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
        list.Add(new ImageVersion(rel, step.ScreenshotBounds, step.RedactedAreas, step.ImageEdits));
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
