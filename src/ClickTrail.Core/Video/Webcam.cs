using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>How the camera's picture is shown: a round bubble or a card in a corner, beside the screen, over the whole frame, or not at all.</summary>
public enum WebcamLayout { Bubble, Card, Side, Full, Off }

/// <summary>What is done with what lies behind the person: kept, blurred, or taken out.</summary>
public enum WebcamBackground { Keep, Blur, Remove }

/// <summary>A change of the camera's picture within a scene.</summary>
public class WebcamPlace
{
    /// <summary>"bubble" (the usual), "card", "side" (beside the screen, which is drawn smaller), "full" or "off".</summary>
    public WebcamLayout? Layout { get; set; }
    /// <summary>The corner of a bubble or card, and the side of "side" (bottom-right when left out).</summary>
    public Corner? Corner { get; set; }
    /// <summary>How large it is: a share of the frame's shorter side for a bubble or card (0.12 to 0.6; 0.26 when left out), of the frame's width for "side" (0.15 to 0.5; 0.3 when left out).</summary>
    public double? Size { get; set; }
}

/// <summary>A change of the camera's picture at a moment of the scene.</summary>
public sealed class WebcamMove : WebcamPlace
{
    /// <summary>When it begins to change, in seconds of the scene.</summary>
    public double At { get; set; }
    /// <summary>How long the change takes (0.6 seconds when left out; 0 changes at once).</summary>
    public double? Seconds { get; set; }
}

/// <summary>The camera's picture on a recorded screen. Every setting can be left out.</summary>
public sealed class WebcamLayer : WebcamPlace
{
    /// <summary>The colour of a thin line round a bubble or card, or "none" (white when left out).</summary>
    public string? Border { get; set; }
    /// <summary>A soft shadow under a bubble or card (true when left out).</summary>
    public bool? Shadow { get; set; }
    /// <summary>true turns the picture round as in a mirror.</summary>
    public bool? Mirror { get; set; }
    /// <summary>"keep", "blur" or "remove": found by comparing with the empty room (the recording's "room" or "roomAt"), so the camera must stand still and the light must stay the same.</summary>
    public WebcamBackground? Background { get; set; }
    /// <summary>true keeps a bubble or card in its corner even when it covers the pointer or what is pressed; otherwise it moves to another corner in time.</summary>
    public bool? Fixed { get; set; }
    /// <summary>Changes within a scene.</summary>
    public List<WebcamMove>? Moves { get; set; }

    [JsonIgnore] public WebcamState Start => new(Layout ?? WebcamLayout.Bubble, Corner ?? Video.Corner.BottomRight, Size);

    /// <summary>A scene's settings over the video's. Changes within a scene are the scene's own.</summary>
    public static WebcamLayer? Of(WebcamLayer? own, WebcamLayer? video) => own is null && video is null ? null : new()
    {
        Layout = own?.Layout ?? video?.Layout, Corner = own?.Corner ?? video?.Corner, Size = own?.Size ?? video?.Size, Border = own?.Border ?? video?.Border,
        Shadow = own?.Shadow ?? video?.Shadow, Mirror = own?.Mirror ?? video?.Mirror, Background = own?.Background ?? video?.Background, Fixed = own?.Fixed ?? video?.Fixed,
        Moves = own?.Moves,
    };

    internal static IEnumerable<string> Problems(WebcamLayer? w, bool whole)
    {
        if (w is null) yield break;
        if (Size(w, w.Layout) is { } size) yield return size;
        if (w.Border is { } border && !border.Equals("none", StringComparison.OrdinalIgnoreCase) && Colour.Parse(border) is null) yield return "\"border\" must be a colour like \"#FFFFFF\", or \"none\".";
        if (whole && w.Moves is { Count: > 0 }) yield return "\"moves\" belong to a scene's own \"webcam\": their times are seconds of that scene.";
        foreach (var m in w.Moves ?? new())
        {
            if (!(m.At is >= 0 and <= VideoComposition.MaxSceneSeconds)) yield return "each of \"moves\" needs \"at\", in seconds of the scene.";
            if (m.Seconds is { } seconds && !(seconds is >= 0 and <= 5)) yield return "a move's \"seconds\" must be 0 to 5.";
            if (m.Layout is null && m.Corner is null && m.Size is null) yield return "each of \"moves\" needs a \"layout\", a \"corner\" or a \"size\" to change to.";
            if (Size(m, m.Layout ?? w.Layout) is { } wrong) yield return wrong;
        }
        static string? Size(WebcamPlace p, WebcamLayout? layout) => p.Size is not { } s ? null
            : layout == WebcamLayout.Side ? s is >= 0.15 and <= 0.5 ? null : "\"size\" beside the screen must be 0.15 to 0.5 of the frame's width."
            : s is >= 0.12 and <= 0.6 ? null : "\"size\" must be 0.12 to 0.6 of the frame's shorter side.";
    }
}

/// <summary>Which way the camera's picture is shown.</summary>
public readonly record struct WebcamState(WebcamLayout Layout, Corner Corner, double? Size);

/// <summary>A place on the frame for the camera's picture: its box, how round its corners are, how much of it shows, and how much room the screen gives up for it.</summary>
/// <param name="Round">The radius of its corners as a share of half its shorter side: 1 is a circle or a pill.</param>
/// <param name="Show">0 (not there) to 1.</param>
/// <param name="Screen">Where the screen is drawn: the whole room, or less beside the camera.</param>
/// <param name="Frameless">Over the whole frame: 1 without a line and a shadow, 0 with both.</param>
public readonly record struct WebcamBox(ViewRect Box, double Round, double Show, ViewRect Screen, double Frameless);

/// <summary>
/// Where the camera's picture is at each moment of a scene: as its author wrote it, and moved to another corner in good time when the
/// pointer or something pressed would come under it.
/// </summary>
public sealed class WebcamPlan
{
    /// <summary>How long a change takes, unless its author says so.</summary>
    public const double Usual = 0.6;

    private readonly List<(double At, double Seconds, WebcamState To)> _changes = new();
    private readonly WebcamState _first;
    private readonly Func<WebcamState, WebcamBox> _box;

    /// <summary>The changes, each when it begins.</summary>
    public IReadOnlyList<(double At, double Seconds, WebcamState To)> Changes => _changes;
    public WebcamState First => _first;
    /// <summary>Times, in seconds of the scene, at which it still covers the pointer or what is pressed.</summary>
    public IReadOnlyList<double> Covers { get; }

    /// <param name="layer">The scene's settings (see <see cref="WebcamLayer.Of"/>).</param>
    /// <param name="seconds">How long the scene lasts.</param>
    /// <param name="box">Where each way of showing it is on the frame (see <see cref="Box"/>).</param>
    /// <param name="busy">What must not be covered at a moment: places on the frame, with room round them. Null when the pointer is not known.</param>
    /// <param name="before">How it was at the end of the scene before, when that shows the same camera: it goes on from there rather than jumping.</param>
    /// <param name="asked">The scene itself says where it wants it; otherwise it stays where it was, as long as nothing is covered.</param>
    /// <param name="taken">Corners something else stands in.</param>
    /// <param name="movesAt">When each of the scene's own moves is seen, when its action runs on a clock of its own.</param>
    /// <param name="going">What was still changing at the end of the scene before (see <see cref="Going"/>): it goes on here.</param>
    public WebcamPlan(WebcamLayer layer, double seconds, Func<WebcamState, WebcamBox> box, Func<double, IReadOnlyList<ViewRect>>? busy, WebcamState? before = null, bool asked = true,
        IReadOnlyList<Corner>? taken = null, IReadOnlyList<double>? movesAt = null, (WebcamState From, IReadOnlyList<(double At, double Seconds, WebcamState To)> Changes)? going = null)
        : this(layer, seconds, box, busy, before, asked, taken, movesAt)
    {
        if (going is not { Changes.Count: > 0 } g) return;
        _first = g.From;
        _changes.InsertRange(0, g.Changes);
    }

    private WebcamPlan(WebcamLayer layer, double seconds, Func<WebcamState, WebcamBox> box, Func<double, IReadOnlyList<ViewRect>>? busy, WebcamState? before, bool asked,
        IReadOnlyList<Corner>? taken, IReadOnlyList<double>? movesAt)
    {
        _box = box;
        var start = layer.Start;
        var written = new List<(double At, double Seconds, WebcamState To)>();
        var now = start;
        foreach (var (m, at) in (layer.Moves ?? new()).Select((m, i) => (Move: m, At: movesAt?[i] ?? m.At)).Where(m => m.At < seconds).OrderBy(m => m.At))
        {
            now = new WebcamState(m.Layout ?? now.Layout, m.Corner ?? now.Corner, m.Size ?? (m.Layout is null || m.Layout == now.Layout ? now.Size : null));
            written.Add((at, m.Seconds ?? Usual, now));
        }
        // Another place than in the scene before: it goes there from where it was.
        bool Corners(WebcamState s) => s.Layout is WebcamLayout.Bubble or WebcamLayout.Card;
        if (before is { } was && !asked && Corners(was) && Corners(start)) start = start with { Corner = was.Corner };
        _first = start;
        if (layer.Fixed == true || busy is null)
        {
            if (before is { } from && from != start) { _first = from; _changes.Add((0, Usual, start)); }
            _changes.AddRange(written);
            Covers = busy is null ? Array.Empty<double>() : Covered(seconds, busy);
            return;
        }

        // Ten looks a second: at which of them would each corner cover something?
        const double step = 0.1;
        int n = Math.Max(1, (int)Math.Ceiling(seconds / step));
        var corners = new[] { Corner.TopLeft, Corner.TopRight, Corner.BottomLeft, Corner.BottomRight };
        var blocked = new bool[n, 4];
        WebcamState Written(double t) { var s = start; foreach (var (at, _, to) in written) if (t >= at) s = to; return s; }
        for (int i = 0; i < n; i++)
        {
            double t = i * step;
            var state = Written(t);
            if (state.Layout is not (WebcamLayout.Bubble or WebcamLayout.Card)) continue;
            var places = busy(t);
            for (int c = 0; c < 4; c++)
            {
                var at = box(state with { Corner = corners[c] }).Box;
                blocked[i, c] = taken?.Contains(corners[c]) == true && corners[c] != start.Corner || places.Any(p => p.X < at.X + at.Width && p.X + p.Width > at.X && p.Y < at.Y + at.Height && p.Y + p.Height > at.Y);
            }
        }
        // It keeps its corner while that is free; before it is not, it goes to the corner that stays free longest, and stays there for a while.
        int Free(int from, int corner) { int k = from; while (k < n && !blocked[k, corner]) k++; return k - from; }
        int Of(Corner c) => Array.IndexOf(corners, c);
        var here = start.Corner;
        // At the start it is where it stays longest, when its own corner is needed at once.
        if (blocked[0, Of(here)] || Free(0, Of(here)) < Math.Min(n, 12)) here = Best(0, here);
        _first = start with { Corner = here };
        var made = new List<(double At, double Seconds, WebcamState To)>();
        double moved = -10;
        if (before is { } b && b != _first) { made.Add((0, Usual, _first)); _first = b; moved = 0; }
        int w = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i * step;
            while (w < written.Count && t >= written[w].At)
            {
                // What the author asks for comes first; its corner too, when it is free.
                var to = written[w].To;
                bool corner = w == 0 ? to.Corner != start.Corner : to.Corner != written[w - 1].To.Corner;
                if (corner) here = to.Corner;
                made.Add((written[w].At, written[w].Seconds, to with { Corner = here }));
                moved = written[w].At;
                w++;
            }
            var state = made.Count > 0 ? made[^1].To : _first;
            if (state.Layout is not (WebcamLayout.Bubble or WebcamLayout.Card)) continue;
            // It has to be gone when the pointer comes: it leaves a second before, or as soon as it can.
            int soon = Math.Min(n - 1, i + (int)Math.Ceiling((Usual + 0.4) / step));
            bool needed = false;
            for (int k = i; k <= soon && !needed; k++) needed = blocked[k, Of(here)];
            if (!needed || t - moved < 1.2 && !blocked[i, Of(here)]) continue;
            var next = Best(soon, here);
            if (next == here) continue;
            here = next;
            made.Add((t, Usual, state with { Corner = here }));
            moved = t;
        }
        _changes = made;
        Covers = Covered(seconds, busy);

        Corner Best(int from, Corner now)
        {
            // The corner it is in, and the ones beside it, before the one across.
            int mine = Of(now);
            return corners.Select((c, k) => (Corner: c, Free: Math.Min(Free(from, k), 100), Far: k == mine ? 0 : k == (mine ^ 1) || k == (mine ^ 2) ? 1 : 2))
                .OrderByDescending(x => x.Free).ThenBy(x => x.Far).First().Corner;
        }
    }

    private List<double> Covered(double seconds, Func<double, IReadOnlyList<ViewRect>> busy)
    {
        var found = new List<double>();
        for (double t = 0; t < seconds; t += 0.1)
        {
            var now = At(t);
            if (now.Show < 0.5 || State(t).Layout is not (WebcamLayout.Bubble or WebcamLayout.Card)) continue;
            if (_changes.Any(x => t > x.At - 0.05 && t < x.At + x.Seconds + 0.05)) continue;   // on its way
            // The middle of what is busy counts: the room round it may be touched.
            if (busy(t).Any(p => p.X + p.Width / 2 is var x && p.Y + p.Height / 2 is var y && x > now.Box.X && x < now.Box.X + now.Box.Width && y > now.Box.Y && y < now.Box.Y + now.Box.Height)) found.Add(Math.Round(t, 2));
        }
        return found;
    }

    /// <summary>The changes that are not done at a moment, with their times from then on, and how it was before them.</summary>
    public (WebcamState From, IReadOnlyList<(double At, double Seconds, WebcamState To)> Changes) Going(double t)
    {
        int k = _changes.FindIndex(c => c.At < t && c.At + c.Seconds > t);
        return k < 0 ? (State(t), Array.Empty<(double, double, WebcamState)>())
            : (k == 0 ? _first : _changes[k - 1].To, _changes.Skip(k).Where(c => c.At < t).Select(c => c with { At = c.At - t }).ToList());
    }

    /// <summary>The way it is shown (or changes to) at a moment.</summary>
    public WebcamState State(double t)
    {
        var s = _first;
        foreach (var (at, _, to) in _changes) if (t >= at) s = to;
        return s;
    }

    /// <summary>Where it is at a moment: on its way from one place to the next during a change.</summary>
    public WebcamBox At(double t)
    {
        var now = _box(_first);
        foreach (var (at, takes, to) in _changes)
        {
            if (t < at) break;
            double share = takes <= 0 ? 1 : VideoPlan.Ease(Math.Clamp((t - at) / takes, 0, 1));
            var next = _box(to);
            // One that comes or goes grows out of, and shrinks into, the middle of its own place.
            if (now.Show <= 0 && next.Show > 0) now = now with { Box = Shrunk(next.Box), Round = next.Round, Frameless = next.Frameless };
            else if (next.Show <= 0 && now.Show > 0) next = next with { Box = Shrunk(now.Box), Round = now.Round, Frameless = now.Frameless };
            now = share >= 1 ? next : new WebcamBox(ViewRect.Lerp(now.Box, next.Box, share), now.Round + (next.Round - now.Round) * share, now.Show + (next.Show - now.Show) * share,
                ViewRect.Lerp(now.Screen, next.Screen, share), now.Frameless + (next.Frameless - now.Frameless) * share);
        }
        return now;
        static ViewRect Shrunk(ViewRect r) => new(r.X + r.Width * 0.1, r.Y + r.Height * 0.1, r.Width * 0.8, r.Height * 0.8);
    }

    /// <summary>How far it stands from the edge of its room, as a share of the frame's smaller side.</summary>
    public const double Margin = 0.035;

    /// <summary>The place of a way of showing it, on a frame of a size.</summary>
    /// <param name="room">What of the frame it may use: clear of captions, and of the parts that video sites cover (the whole frame when left out).</param>
    public static WebcamBox Box(WebcamState s, double width, double height, ViewRect? room = null)
    {
        double small = Math.Min(width, height), margin = small * Margin;
        var whole = new ViewRect(0, 0, width, height);
        var free = room ?? whole;
        double above = free.Y, below = height - free.Y - free.Height, right = width - free.X - free.Width;
        switch (s.Layout)
        {
            case WebcamLayout.Off: return new(new(width / 2, height / 2, 0, 0), 1, 0, whole, 0);
            case WebcamLayout.Full: return new(whole, 0, 1, whole, 1);
            case WebcamLayout.Side:
            {
                double share = s.Size ?? 0.3;
                bool left = s.Corner is Corner.TopLeft or Corner.BottomLeft;
                if (width >= height)
                {
                    double w = width * share, h = Math.Min(free.Height - margin * 4, w * 1.25);
                    return new(new(left ? margin : width - margin - w, free.Y + (free.Height - h) / 2, w, h), 0.12, 1, new(left ? w + margin * 2 : 0, 0, width - w - margin * 2, height), 0);
                }
                // In an upright frame it stands over the screen, or under it.
                double tall = height * Math.Min(share, 0.36), wide = Math.Min(free.Width - margin * 2, tall * 4 / 3);
                bool top = s.Corner is Corner.TopLeft or Corner.TopRight;
                double y = top ? free.Y + margin : free.Y + free.Height - margin - tall;
                // The screen keeps the rest of the room, with the captions' strip where it was.
                double used = tall + margin * 2, share2 = (free.Height - used) / free.Height;
                return new(new(free.X + (free.Width - wide) / 2, y, wide, tall), 0.12, 1, new(0, (top ? free.Y + used : free.Y) - free.Y * share2, width, height * share2), 0);
            }
            default:
            {
                double h = small * (s.Size ?? 0.26), w = s.Layout == WebcamLayout.Card ? h * 1.34 : h;
                double x = s.Corner is Corner.TopLeft or Corner.BottomLeft ? free.X + margin : width - margin - w - right, y = s.Corner is Corner.TopLeft or Corner.TopRight ? margin + above : height - margin - h - below;
                return new(new(x, y, w, h), s.Layout == WebcamLayout.Card ? 0.16 : 1, 1, whole, 0);
            }
        }
    }

    public override string ToString() => string.Join("; ", _changes.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.At:0.0} s: {c.To.Layout} {c.To.Corner}")).Prepend($"{_first.Layout} {_first.Corner}"));
}
