using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;

namespace ClickTrail.Core.Recording;

/// <summary>A visible top-level window, for masking chosen programs in screenshots.</summary>
public sealed record VisibleWindow(PixelRect Bounds, string? ProcessName);

/// <summary>
/// Decides which input belongs to the recording (scope and ignore list), what part of the screen a screenshot keeps,
/// and which windows are blacked out. Pure rules, so they are tested without hooks or screens.
/// </summary>
public static class RecordingScope
{
    /// <summary>True when the options can skip input (so process names have to be looked up).</summary>
    public static bool Filters(RecordingOptions o) => o.Scope != RecordScope.Everything || o.IgnoredApps.Count > 0;

    /// <summary>Whether an action in <paramref name="processName"/> at <paramref name="point"/> is recorded.</summary>
    /// <param name="point">The click point; null for keyboard input (then the window's bounds are used).</param>
    public static bool Accepts(RecordingOptions o, string? processName, PixelPoint? point, PixelRect? windowBounds,
        IReadOnlyList<PixelRect> monitors)
    {
        if (ProgramNames.Contains(o.IgnoredApps, processName)) return false;
        switch (o.Scope)
        {
            case RecordScope.OneApp:
                return processName is not null && ProgramNames.Normalize(processName) == ProgramNames.Normalize(o.ScopeApp);
            case RecordScope.Region when o.ScopeRegion is { } region:
                return point is { } p ? region.Contains(p) : windowBounds is { } wb && !wb.Intersect(region).IsEmpty;
            case RecordScope.Monitor:
                if (o.ScopeMonitor < 0 || o.ScopeMonitor >= monitors.Count) return true; // screen gone: do not lose input
                var m = monitors[o.ScopeMonitor];
                return point is { } q ? m.Contains(q) : windowBounds is { } b && !b.Intersect(m).IsEmpty;
            default:
                return true;
        }
    }

    /// <summary>The part of a screenshot to keep, in screen pixels; null keeps the whole screenshot.</summary>
    public static PixelRect? CropFor(RecordingOptions o, PixelRect? windowBounds) => o.Scope switch
    {
        RecordScope.OneApp => windowBounds is { IsEmpty: false } w ? w : null,
        RecordScope.Region => o.ScopeRegion,
        _ => null,
    };

    /// <summary>
    /// Crops a frame to a screen rectangle. Returns the same frame when it lies wholly inside, and null when none of
    /// the rectangle is on this frame: then nothing may be kept, since all of it is outside what is recorded.
    /// </summary>
    public static CapturedFrame? Crop(CapturedFrame frame, PixelRect screenRect)
    {
        var overlap = screenRect.Intersect(frame.Bounds);
        if (overlap.IsEmpty) return null;
        if (overlap == frame.Bounds) return frame;
        double sx = frame.Width / (double)frame.Bounds.Width, sy = frame.Height / (double)frame.Bounds.Height;
        int x = Math.Clamp((int)Math.Floor((overlap.X - frame.Bounds.X) * sx), 0, frame.Width - 1);
        int y = Math.Clamp((int)Math.Floor((overlap.Y - frame.Bounds.Y) * sy), 0, frame.Height - 1);
        // Rounding outwards must not reach past the frame's edge.
        int w = Math.Clamp((int)Math.Ceiling(overlap.Width * sx), 1, frame.Width - x);
        int h = Math.Clamp((int)Math.Ceiling(overlap.Height * sy), 1, frame.Height - y);
        var cropped = frame.Crop(new PixelRect(x, y, w, h));
        cropped.Scale = frame.Scale;
        return cropped;
    }

    /// <summary>
    /// The part of the screen a screenshot taken apart from a click may keep (a comment's, one taken on request): the
    /// recorded area, the recorded program's front window, or the recorded screen. Null when that cannot be found
    /// (the program has no window open), so nothing outside the recording is kept.
    /// </summary>
    public static PixelRect? AllowedArea(RecordingOptions o, PixelRect frameBounds, IReadOnlyList<VisibleWindow> windows, IReadOnlyList<PixelRect> monitors) =>
        o.Scope switch
        {
            RecordScope.Region => o.ScopeRegion,
            RecordScope.OneApp => windows.FirstOrDefault(w => !w.Bounds.IsEmpty && w.ProcessName is not null
                && ProgramNames.Normalize(w.ProcessName) == ProgramNames.Normalize(o.ScopeApp))?.Bounds,
            RecordScope.Monitor when o.ScopeMonitor >= 0 && o.ScopeMonitor < monitors.Count => monitors[o.ScopeMonitor],
            _ => frameBounds,
        };

    /// <summary>Blacks out the windows of masked programs. Returns how many areas were covered.</summary>
    public static int Mask(CapturedFrame frame, RecordingOptions o, IReadOnlyList<VisibleWindow> windows)
    {
        if (o.MaskedApps.Count == 0 || windows.Count == 0) return 0;
        double sx = frame.Width / (double)frame.Bounds.Width, sy = frame.Height / (double)frame.Bounds.Height;
        var rects = new List<PixelRect>();
        foreach (var w in windows)
        {
            if (!ProgramNames.Contains(o.MaskedApps, w.ProcessName)) continue;
            var overlap = w.Bounds.Intersect(frame.Bounds);
            if (overlap.IsEmpty) continue;
            rects.Add(new PixelRect((int)Math.Floor((overlap.X - frame.Bounds.X) * sx), (int)Math.Floor((overlap.Y - frame.Bounds.Y) * sy),
                (int)Math.Ceiling(overlap.Width * sx), (int)Math.Ceiling(overlap.Height * sy)));
        }
        return rects.Count == 0 ? 0 : Redaction.Apply(frame, rects);
    }
}
