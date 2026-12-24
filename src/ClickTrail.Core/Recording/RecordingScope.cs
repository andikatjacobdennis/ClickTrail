using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;

namespace ClickTrail.Core.Recording;

/// <summary>A visible top-level window, for masking chosen programs in screenshots.</summary>
public sealed record VisibleWindow(PixelRect Bounds, string? ProcessName)
{
    public long Handle { get; init; }

    /// <summary>Nothing can be seen through it: what lies behind it does not have to be blacked out.</summary>
    public bool Covers { get; init; }

    /// <summary>How far its corners are rounded, in pixels: what lies behind them can be seen.</summary>
    public int Corner { get; init; }
}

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

    /// <summary>Blacks out the windows of masked programs, as far as they can be seen. Returns how many windows were covered.</summary>
    public static int Mask(CapturedFrame frame, RecordingOptions o, IReadOnlyList<VisibleWindow> windows)
    {
        if (o.MaskedApps.Count == 0 || windows.Count == 0) return 0;
        int covered = 0;
        for (int i = 0; i < windows.Count; i++)
        {
            if (!ProgramNames.Contains(o.MaskedApps, windows[i].ProcessName)) continue;
            if (Black(frame, Seen(windows[i].Bounds.Intersect(frame.Bounds), i, windows)) > 0) covered++;
        }
        return covered;
    }

    /// <summary>Where the windows of these programs can be seen in an area of the screen, in screen pixels.</summary>
    public static List<PixelRect> Hidden(IReadOnlyList<string> programs, PixelRect area, IReadOnlyList<VisibleWindow> windows)
    {
        var places = new List<PixelRect>();
        for (int i = 0; i < windows.Count; i++)
            if (ProgramNames.Contains(programs, windows[i].ProcessName)) places.AddRange(Seen(windows[i].Bounds.Intersect(area), i, windows));
        return places;
    }

    /// <summary>
    /// The parts of a place in a window that no window before it covers. The windows are ordered from front to back.
    /// When there would be very many parts, the whole place is given.
    /// </summary>
    public static IReadOnlyList<PixelRect> Seen(PixelRect place, int window, IReadOnlyList<VisibleWindow> windows)
    {
        if (place.IsEmpty) return Array.Empty<PixelRect>();
        var parts = new List<PixelRect> { place };
        for (int i = 0; i < window && i < windows.Count && parts.Count > 0; i++)
        {
            var w = windows[i];
            if (!w.Covers || w.Bounds.Intersect(place).IsEmpty) continue;
            var b = w.Bounds;
            int corner = Math.Min(w.Corner, Math.Min(b.Width, b.Height) / 2);
            // Two bars that leave the rounded corners out.
            if (corner > 0) parts = Without(Without(parts, b with { X = b.X + corner, Width = b.Width - 2 * corner }), b with { Y = b.Y + corner, Height = b.Height - 2 * corner });
            else parts = Without(parts, b);
            if (parts.Count > 64) return new[] { place };
        }
        return parts;
    }

    /// <summary>What is left of areas when a part of the screen is covered.</summary>
    internal static List<PixelRect> Without(IEnumerable<PixelRect> areas, PixelRect cut)
    {
        var left = new List<PixelRect>();
        foreach (var a in areas)
        {
            var c = a.Intersect(cut);
            if (c.IsEmpty) { left.Add(a); continue; }
            if (c.Y > a.Y) left.Add(a with { Height = c.Y - a.Y });
            if (c.Bottom < a.Bottom) left.Add(new PixelRect(a.X, c.Bottom, a.Width, a.Bottom - c.Bottom));
            if (c.X > a.X) left.Add(new PixelRect(a.X, c.Y, c.X - a.X, c.Height));
            if (c.Right < a.Right) left.Add(new PixelRect(c.Right, c.Y, a.Right - c.Right, c.Height));
        }
        return left;
    }

    /// <summary>Blacks out places of the screen on a picture of it, to the edge of every pixel they touch. Returns how many of them are on it.</summary>
    public static int Black(CapturedFrame frame, IEnumerable<PixelRect> places) => Redaction.Apply(frame, places.Select(p => OnPicture(p, frame.Bounds, frame.Width, frame.Height)));

    /// <summary>A place of the screen on a picture of <paramref name="area"/> that is <paramref name="width"/> × <paramref name="height"/> pixels large.</summary>
    public static PixelRect OnPicture(PixelRect place, PixelRect area, int width, int height)
    {
        var o = place.Intersect(area);
        if (o.IsEmpty) return default;
        double sx = width / (double)area.Width, sy = height / (double)area.Height;
        int left = (int)Math.Floor((o.X - area.X) * sx), top = (int)Math.Floor((o.Y - area.Y) * sy);
        return new PixelRect(left, top, (int)Math.Ceiling((o.Right - area.X) * sx) - left, (int)Math.Ceiling((o.Bottom - area.Y) * sy) - top);
    }
}
