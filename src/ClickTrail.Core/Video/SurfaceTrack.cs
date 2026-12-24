using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>Elements that lie on a surface in a filmed clip and stay on it as the camera moves.</summary>
public sealed partial class ElementTrack
{
    /// <summary>In place of x and y: a flat surface in the clip (a wall, a sign, a screen, the floor) by its four corners, clockwise from its upper left one, each [x, y] in shares of the clip's picture. The element lies on it, and is moved, turned and tilted with it. Its own x, y, width and height are then shares of the surface.</summary>
    public List<double[]>? Corners { get; set; }
    /// <summary>In place of x and y: a place that is seen straight on or is far away, as [x, y, width, height] in shares of the clip's picture. The element is moved, turned and made larger or smaller with it, but never tilted. Its own x, y, width and height are then shares of the box.</summary>
    public double[]? Box { get; set; }

    /// <summary>True for a surface that the element lies on, false for something small whose middle is followed.</summary>
    [JsonIgnore] public bool OnSurface => Corners is not null || Box is not null;

    /// <summary>The four corners of the surface, clockwise from its upper left one, in shares of the clip's picture.</summary>
    [JsonIgnore]
    public (double X, double Y)[]? Marked =>
        Corners is { Count: 4 } c && c.All(p => p is { Length: 2 }) ? c.Select(p => (p[0], p[1])).ToArray()
        : Box is { Length: 4 } b ? new[] { (b[0], b[1]), (b[0] + b[2], b[1]), (b[0] + b[2], b[1] + b[3]), (b[0], b[1] + b[3]) }
        : null;

    internal IEnumerable<string> SurfaceProblems()
    {
        const string corners = "\"track\": \"corners\" are the four corners of the surface, clockwise from its upper left one, in shares of the clip's picture (0 to 1), such as [[0.2, 0.3], [0.5, 0.28], [0.5, 0.6], [0.2, 0.62]].";
        const string box = "\"track\": \"box\" is [x, y, width, height] in shares of the clip's picture (0 to 1), such as [0.4, 0.2, 0.2, 0.15].";
        if (!OnSurface) yield break;
        string name = Corners is null ? "box" : "corners";
        if (Corners is not null && Box is not null) { yield return "\"track\": give \"corners\" (a surface, also one seen from the side) or \"box\" (a place seen straight on), not both."; yield break; }
        if (X != 0.5 || Y != 0.5 || Size != 0.08) yield return $"\"track\": \"x\", \"y\" and \"size\" are for something small whose middle is followed; leave them out with \"{name}\". Where the element lies on the surface is said by its own \"x\" and \"y\" (0.5, 0.5 is the middle of the surface).";
        if (Corners is { } c)
        {
            if (c.Count != 4 || c.Any(p => p is not { Length: 2 } || p.Any(v => !double.IsFinite(v) || v is < -1 or > 2))) { yield return corners; yield break; }
            // Clockwise all the way round, with no corner pushed in.
            double Turn(int i) => (c[(i + 1) % 4][0] - c[i][0]) * (c[(i + 2) % 4][1] - c[(i + 1) % 4][1]) - (c[(i + 1) % 4][1] - c[i][1]) * (c[(i + 2) % 4][0] - c[(i + 1) % 4][0]);
            if (Enumerable.Range(0, 4).Any(i => Turn(i) <= 1e-6)) { yield return "\"track\": \"corners\" go round the surface clockwise: its upper left corner, then its upper right, lower right and lower left one. These cross, go the other way, or lie on one line."; yield break; }
        }
        else if (Box is not { Length: 4 } b || b.Any(v => !double.IsFinite(v) || v is < -1 or > 2) || b[2] <= 0 || b[3] <= 0) { yield return box; yield break; }
        var all = Marked!;
        double area = Math.Abs(Enumerable.Range(0, 4).Sum(i => all[i].X * all[(i + 1) % 4].Y - all[(i + 1) % 4].X * all[i].Y)) / 2;
        if (area < 0.0006) yield return $"\"track\": the surface marked by \"{name}\" is too small to be followed. Mark a larger part of the same flat thing, such as the wall that a small sign is on, and place the element on it with \"x\", \"y\" and \"width\".";
        if (all.Average(p => p.X) is < 0 or > 1 || all.Average(p => p.Y) is < 0 or > 1) yield return $"\"track\": the middle of the surface marked by \"{name}\" is outside the picture. Mark it at a second of the clip (\"at\") at which most of it is seen.";
    }
}

/// <summary>What lies on surfaces in filmed clips: what is wrong with it in a scene.</summary>
internal static class SurfaceTracks
{
    /// <summary>What can lie on a surface: things of a size of their own. What fills the frame or belongs to its edge cannot.</summary>
    private static readonly ElementType[] Lies =
    {
        ElementType.Text, ElementType.Image, ElementType.Shape, ElementType.Icon, ElementType.Badge, ElementType.Chips, ElementType.Panel, ElementType.Counter, ElementType.Timer, ElementType.Meter,
        ElementType.Compare, ElementType.Sticker, ElementType.Logo,
    };

    /// <summary>True when something in a scene lies on a surface in a clip.</summary>
    public static bool In(Scene s) => s.Elements?.Any(e => e.Track is { OnSurface: true }) == true;

    public static IEnumerable<string> Problems(Scene s, string at)
    {
        var all = s.Elements ?? new();
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i];
            string where = $"{at}: element {i + 1} ({Name(e.Type)})";
            if (e.With is { } with && Find(with) is { Track.OnSurface: true }) yield return $"{where}: \"with\": \"{with}\" lies on a surface in a clip. Give this element the same \"track\" in place of \"with\", and it lies on the surface too.";
            if (e.Track is not { OnSurface: true } track) continue;
            if (!Lies.Contains(e.Type)) yield return $"{where}: it cannot lie on a surface in a clip (\"track\" with \"{(track.Box is null ? "corners" : "box")}\"). These can: {string.Join(", ", Lies.Select(Name))}.";
            if (e.Behind || e.Behind.Of is not null) yield return $"{where}: what lies on a surface in a clip cannot be \"behind\" something as well: leave out \"behind\".";
            if (e.Mask?.With is { } matte && Find(matte) is { } m && m.Track?.OnSurface != true) yield return $"{where}: its mask's \"with\": \"{matte}\" does not lie on the surface. Give it the same \"track\", or give the mask a \"shape\".";
            // One clip may lie on a surface in another, but not in itself.
            var seen = new HashSet<Element> { e };
            for (var on = Find(track.On); on is not null; on = on.Track is { OnSurface: true } next ? Find(next.On) : null)
                if (!seen.Add(on)) { yield return $"{where}: \"track\" goes round in a circle: a clip cannot lie on a surface in itself."; break; }
        }
        Element? Find(string id) => all.FirstOrDefault(x => x.Id == id);
        static string Name(ElementType t) => JsonNamingPolicy.KebabCaseLower.ConvertName(t.ToString());
    }
}
