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

    /// <summary>Crops a frame to a screen rectangle. Returns the same frame when nothing changes or nothing is left.</summary>
    public static CapturedFrame Crop(CapturedFrame frame, PixelRect screenRect)
    {
        var overlap = screenRect.Intersect(frame.Bounds);
        if (overlap.IsEmpty || overlap == frame.Bounds) return frame;
        double sx = frame.Width / (double)frame.Bounds.Width, sy = frame.Height / (double)frame.Bounds.Height;
        var image = new PixelRect((int)Math.Floor((overlap.X - frame.Bounds.X) * sx), (int)Math.Floor((overlap.Y - frame.Bounds.Y) * sy),
            Math.Max(1, (int)Math.Ceiling(overlap.Width * sx)), Math.Max(1, (int)Math.Ceiling(overlap.Height * sy)));
        var cropped = frame.Crop(image);
        cropped.Scale = frame.Scale;
        return cropped;
    }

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
