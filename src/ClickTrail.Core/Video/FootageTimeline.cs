using System.Globalization;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Video;

public sealed partial class CompositionTimeline
{
    private readonly ShownFootage?[] _footage;
    private readonly Dictionary<int, FootagePlan?> _footagePlans = new();

    /// <summary>What a footage scene shows of its recording; null for other scenes.</summary>
    public ShownFootage? FootageOf(int scene) => _footage[scene];

    /// <summary>A footage scene's recording with its pointer made ready to draw, in the clip's own pixels; null for other scenes.</summary>
    public FootagePlan? Footage(int scene)
    {
        if (_footage[scene] is not { } shown) return null;
        lock (_footagePlans)
        {
            if (_footagePlans.TryGetValue(scene, out var known)) return known;
            var size = _screenSize?.Invoke(scene) ?? (Mp4Facts.Of(shown.Recording.Clip) is { } facts ? (facts.Width, facts.Height) : null);
            return _footagePlans[scene] = new FootagePlan(shown, Footages.PointerOf(Composition, Composition.Scenes[scene]), size?.Width ?? 1920, size?.Height ?? 1080);
        }
    }

    /// <summary>Where the voice is heard in a scene's narration, in seconds from when it starts; null when it is not known.</summary>
    public IReadOnlyList<(double Start, double End)>? VoicedIn(int scene) => _voiced?.GetValueOrDefault(scene);

    /// <summary>The places a picture that follows the pointer goes to, on the clock of the scene's action, each when the pointer sets off for it.</summary>
    private IEnumerable<(double At, double X, double Y)> FollowedPlaces(int scene)
    {
        if (Composition.Scenes[scene].Footage is not { Follow: true } || Footage(scene) is not { Path: not null } f) yield break;
        double from = f.Shown.From;
        foreach (var (off, _, x, y) in f.Path.Stops(from, f.Shown.To))
        {
            var (px, py) = f.OnClip(x, y);
            // A hand is quicker than a calm picture: the picture sets off a little before it, but not before what was pressed there last has been seen.
            double pressed = f.Track!.Presses.Where(p => p.At <= off).Select(p => p.At + 0.35).DefaultIfEmpty(0).Max();
            yield return (Math.Min(off, Math.Max(off - 0.3, pressed)) - from, px, py);
        }
    }

    /// <summary>How much room a place keeps to the edge of a picture that moves to it, as a share of the picture: more when it follows a recorded pointer.</summary>
    private double RoomRound(int scene) => Composition.Scenes[scene].Footage is { Follow: true } ? 0.16 : CutMargin;

    /// <summary>What a footage scene is about when nothing else says so: its first press, or where its pointer is.</summary>
    private PixelPoint? PointerFocus(int scene)
    {
        if (Footage(scene) is not { Path: not null } f) return null;
        var first = f.Presses.FirstOrDefault();
        var (x, y) = first is not null ? f.OnClip(first.X, first.Y) : f.At(0) is { } at ? at : (double.NaN, double.NaN);
        return double.IsNaN(x) ? null : new PixelPoint((int)Math.Round(x), (int)Math.Round(y));
    }
}

/// <summary>
/// A footage scene's recording and pointer: where the pointer is at each moment of the scene's action, what it looks like and what it
/// presses, in the pixels of the clip.
/// </summary>
public sealed class FootagePlan
{
    private readonly (double X, double Y, double Width, double Height) _area;
    private readonly double _scale;

    internal FootagePlan(ShownFootage shown, PointerStyle style, int width, int height)
    {
        (Shown, Style, Width, Height) = (shown, style, width, height);
        Track = Footages.TrackOf(shown.Recording);
        _area = (0, 0, width, height);
        _scale = 1;
        if (Track is not { } track) return;
        Path = Smoothed(track, style.Smooth ?? PointerStyle.UsualSmooth);
        if (track.Width > 0 && track.Height > 0)
        {
            _area = VideoPlan.Letterbox(track.Width, track.Height, width, height);
            _scale = _area.Width / track.Width;
        }
        Presses = track.Presses.Where(p => (p.Until ?? p.At) + 1 >= shown.From && p.At <= shown.To).ToList();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PointerTrack, Dictionary<double, PointerPath>> Paths = new();

    /// <summary>A track's way made smooth, worked out once for all the scenes that show it.</summary>
    private static PointerPath Smoothed(PointerTrack track, double smooth)
    {
        var known = Paths.GetValue(track, _ => new());
        lock (known) return known.TryGetValue(smooth, out var path) ? path : known[smooth] = new PointerPath(track, smooth);
    }

    public ShownFootage Shown { get; }
    public PointerStyle Style { get; }
    /// <summary>The clip's size.</summary>
    public int Width { get; }
    public int Height { get; }
    /// <summary>The recorded pointer; null when it is in the picture itself.</summary>
    public PointerTrack? Track { get; }
    public PointerPath? Path { get; }
    /// <summary>The presses that show in the scene, at their times in the recording and their recorded places.</summary>
    public IReadOnlyList<PointerPress> Presses { get; } = Array.Empty<PointerPress>();
    /// <summary>How many of the clip's pixels a pixel of the screen is.</summary>
    public double Scale => _scale;

    /// <summary>A place of the recorded screen, in the clip's pixels (the clip may be smaller, with black edges).</summary>
    public (double X, double Y) OnClip(double x, double y) => (_area.X + x * _scale, _area.Y + y * _scale);

    /// <summary>What was pressed, in the clip's pixels.</summary>
    public ViewRect? BoundsOf(PointerPress p) => p.Bounds is { } b && OnClip(b[0], b[1]) is var (x, y) ? new ViewRect(x, y, b[2] * _scale, b[3] * _scale) : null;

    /// <summary>The recording's own second at a moment of the scene's action: never past the last one shown.</summary>
    public double RecordingAt(double action) => Math.Clamp(Shown.From + action, 0, Shown.To);

    /// <summary>Where the pointer is at a moment of the scene's action, in the clip's pixels.</summary>
    public (double X, double Y)? At(double action) => Path?.At(RecordingAt(action)) is { } p ? OnClip(p.X, p.Y) : null;

    /// <summary>What it looks like then.</summary>
    public PointerShape ShapeAt(double action) => Track?.ShapeAt(RecordingAt(action)) ?? PointerShape.Arrow;

    /// <summary>How much of it shows then, 0 to 1.</summary>
    public double ShownAt(double action)
    {
        if (Path is null || Style.Hidden == true) return 0;
        return Path.Shown(RecordingAt(action), Style.HideAfter, Style.HideTyping == true, Shown.Recording.Typing);
    }

    /// <summary>Which picture of the clip shows at a moment of the scene's action.</summary>
    public int NumberAt(double action, double rate) => (int)Math.Floor(Math.Min(Shown.From + Math.Max(0, action), Math.Max(Shown.From, Shown.To - 0.5 / rate)) * rate + 1e-6);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{System.IO.Path.GetFileName(Shown.Recording.Clip)} {Shown.From:0.0}-{Shown.To:0.0} s");
}

/// <summary>The checks of overlays that lie on a screen's picture: covers that move with what they hide, and magnifiers.</summary>
internal static class ScreenMarks
{
    /// <summary>How much larger a magnifier shows a place, unless its author says so.</summary>
    public const double Usual = 2;

    public static IEnumerable<string> Problems(Overlay o)
    {
        string kind = o.Type.ToString().ToLowerInvariant();
        if (o.Type is OverlayType.Blur or OverlayType.Cover && o.Points is { } way)
        {
            if (way.Count < 2 || way.Any(p => p is not { Length: 3 })) yield return $"a {kind} overlay's \"points\" are where its corner is at each moment: [x, y, seconds of the scene], two or more.";
            else if (way.Zip(way.Skip(1)).Any(p => p.Second[2] < p.First[2])) yield return $"a {kind} overlay's times (the third numbers of \"points\") must not go backwards.";
        }
        if (o.Type != OverlayType.Magnifier) yield break;
        if (o.Size is { } size && !(size is >= 1.2 and <= 8)) yield return "a magnifier's \"size\" must be 1.2 to 8 (2 shows things twice as large).";
        if (o.Width is { } width && !(width > 0)) yield return "a magnifier's \"width\" is how wide a place it shows, in the screen's pixels.";
        if (o.X is null != o.Y is null) yield return "a magnifier needs both \"x\" and \"y\" (the middle of what it shows), or neither: it then follows the pointer.";
        if (o.ToX is null != o.ToY is null) yield return "a magnifier needs both \"toX\" and \"toY\" (where the glass is), or neither.";
    }

    /// <summary>A cover or blur at a moment of the scene: one with a way of its own is where that says.</summary>
    public static Overlay At(Overlay o, double action)
    {
        if (o.Type is not (OverlayType.Blur or OverlayType.Cover) || o.Points is not { Count: >= 2 } way) return o;
        int k = 1;
        while (k < way.Count - 1 && way[k][2] < action) k++;
        var (a, b) = (way[k - 1], way[k]);
        double share = b[2] > a[2] ? Math.Clamp((action - a[2]) / (b[2] - a[2]), 0, 1) : 1;
        return o.Placed(a[0] + (b[0] - a[0]) * share, a[1] + (b[1] - a[1]) * share);
    }
}
