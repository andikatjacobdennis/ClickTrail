using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>Zones and packages round boxes (nested), components, and the interfaces they provide and require.</summary>
public static partial class Diagrams
{
    /// <summary>"zone Cloud: Gateway, Api", "zone Private in Cloud: Api, Db", "package Billing: Invoice, Payment".</summary>
    [GeneratedRegex(@"^(?<kind>zone|package)\s+(?<z>" + Name + @")(?:\s+in\s+(?<p>" + Name + @"))?\s*:\s*(?<list>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ZoneLine();

    /// <summary>"Orders provides IOrders", "Billing requires IOrders".</summary>
    [GeneratedRegex(@"^(?<a>" + Name + @")\s+(?<verb>provides|requires)\s+(?<b>" + Name + @")$", RegexOptions.CultureInvariant)]
    private static partial Regex InterfaceLine();

    /// <summary>A zone path made neat: its parts trimmed, empty parts dropped ("Cloud / Private" is "Cloud/Private"); "" for none.</summary>
    public static string ZonePath(string? zone) =>
        zone is null ? "" : string.Join('/', zone.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>
    /// Reads a zone line, if it is one: each box listed goes into the zone (inside its parent zone, if "in" names one).
    /// A box listed in a zone and in a zone inside it is in the inner one.
    /// </summary>
    private static bool ReadZone(string line, int li, Func<string, DiagramNode> box, Dictionary<string, string> paths, List<string> problems)
    {
        if (ZoneLine().Match(line) is not { Success: true } z) return false;
        var name = Unquote(z.Groups["z"].Value);
        string path = name;
        if (z.Groups["p"].Success)
        {
            var parent = Unquote(z.Groups["p"].Value);
            path = (paths.TryGetValue(parent, out var known) ? known : parent) + "/" + name;
        }
        paths[name] = path;
        foreach (var item in z.Groups["list"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var n = box(item);
            var had = ZonePath(n.Zone);
            if (had.Length == 0 || path.StartsWith(had + "/", StringComparison.Ordinal)) n.Zone = path;
            else if (had != path && !had.StartsWith(path + "/", StringComparison.Ordinal))
                problems.Add($"line {li + 1} of \"text\": \"{n.Id}\" is already in \"{had}\"; a box can be in one zone (and the zones round it).");
        }
        return true;
    }

    /// <summary>The zones written as packages ("package Billing: …") or given in "zones", by name.</summary>
    public static Dictionary<string, DiagramZone> ZonesOf(Scene s)
    {
        var zones = new Dictionary<string, DiagramZone>(StringComparer.Ordinal);
        foreach (var line in s.Diagram?.Text ?? new List<string>())
            if (ZoneLine().Match(line.Trim()) is { Success: true } z)
            {
                var name = Unquote(z.Groups["z"].Value);
                zones.TryAdd(name, new DiagramZone { Name = name, Kind = z.Groups["kind"].Value == "package" ? ZoneKind.Package : ZoneKind.Zone });
            }
        foreach (var given in s.Diagram?.Zones ?? new List<DiagramZone>()) zones[given.Name] = given;
        return zones;
    }

    /// <summary>Reads "A provides I" (a ball on a stalk from A) and "B requires I" (a socket from B that cups the ball).</summary>
    private static bool ReadInterface(string line, Func<string, DiagramNode> box, HashSet<string> declared, List<DiagramEdge> edges)
    {
        if (InterfaceLine().Match(line) is not { Success: true } m) return false;
        var a = box(m.Groups["a"].Value);
        var b = box(m.Groups["b"].Value);
        if (declared.Add(a.Id)) a.Kind = NodeKind.Component;
        declared.Add(b.Id);
        b.Kind = NodeKind.Provided;
        edges.Add(new DiagramEdge { From = a.Id, To = b.Id, Style = m.Groups["verb"].Value == "provides" ? EdgeStyle.Line : EdgeStyle.Requires });
        return true;
    }
}

/// <summary>A zone round some boxes: its path, its title (the last part of the path), how deep it is, and where it is.</summary>
public sealed record ZoneBox(string Path, string Title, int Depth, double X, double Y, double W, double H);

public static partial class DiagramLayout
{
    /// <summary>
    /// Lays out boxes in zones: each zone's boxes (and the zones inside it) laid out in layers on their own, then the
    /// zone placed in its parent as one box, so that a zone's boxes stay together and no other box comes inside it.
    /// <paramref name="zones"/> gives each box's zone path ("" or null for none). Each zone has
    /// <paramref name="pad"/> round its boxes and a band of <paramref name="tab"/> at the top for its title, and is at
    /// least as wide as <paramref name="tabWidth"/> says its title needs. Returns where each box and each zone went.
    /// </summary>
    public static (List<(double X, double Y)> Centres, double Width, double Height, List<ZoneBox> Zones) Nested(
        IReadOnlyList<(double W, double H)> sizes, IReadOnlyList<(int Upper, int Lower)> links, IReadOnlyList<string?> zones,
        bool across, double layerGap, double gap, double pad, double tab, Func<string, double>? tabWidth = null)
    {
        int n = sizes.Count;
        var path = Enumerable.Range(0, n).Select(i => Diagrams.ZonePath(i < zones.Count ? zones[i] : null)).ToList();
        var children = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var own = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        void Ensure(string z)
        {
            if (children.ContainsKey(z)) return;
            children[z] = new();
            own[z] = new();
            if (z.Length == 0) return;
            int cut = z.LastIndexOf('/');
            var parent = cut < 0 ? "" : z[..cut];
            Ensure(parent);
            children[parent].Add(z);
        }
        Ensure("");
        for (int i = 0; i < n; i++)
        {
            Ensure(path[i]);
            own[path[i]].Add(i);
        }

        // Which item of a zone holds a box: the box itself, or the zone just inside that holds it.
        int ItemOf(string zone, int node)
        {
            if (path[node] == zone) return own[zone].IndexOf(node);
            if (zone.Length > 0 && !path[node].StartsWith(zone + "/", StringComparison.Ordinal)) return -1;
            var rest = zone.Length == 0 ? path[node] : path[node][(zone.Length + 1)..];
            int cut = rest.IndexOf('/');
            var child = (zone.Length == 0 ? "" : zone + "/") + (cut < 0 ? rest : rest[..cut]);
            int k = children[zone].IndexOf(child);
            return k < 0 ? -1 : own[zone].Count + k;
        }
        var laid = new Dictionary<string, (List<(double X, double Y)> At, double W, double H)>(StringComparer.Ordinal);
        (double W, double H) Outer(string zone)
        {
            var (_, w, h) = laid[zone];
            return (Math.Max(w + 2 * pad, (tabWidth?.Invoke(zone) ?? 0) + pad), h + 2 * pad + tab);
        }
        void Lay(string zone)
        {
            foreach (var c in children[zone]) Lay(c);
            var items = own[zone].Select(i => sizes[i]).Concat(children[zone].Select(Outer)).ToList();
            var itemLinks = new List<(int, int)>();
            foreach (var (u, v) in links)
            {
                if (u < 0 || v < 0 || u >= n || v >= n) continue;
                int a = ItemOf(zone, u), b = ItemOf(zone, v);
                if (a >= 0 && b >= 0 && a != b) itemLinks.Add((a, b));
            }
            var (at, w, h) = items.Count == 0 ? (new List<(double X, double Y)>(), 0.0, 0.0) : Layers(items, itemLinks, across, layerGap, gap);
            laid[zone] = (at, w, h);
        }
        var centres = new (double X, double Y)[n];
        var boxes = new List<ZoneBox>();
        void Put(string zone, double x0, double y0)
        {
            var (at, _, _) = laid[zone];
            for (int k = 0; k < own[zone].Count; k++) centres[own[zone][k]] = (x0 + at[k].X, y0 + at[k].Y);
            for (int k = 0; k < children[zone].Count; k++)
            {
                var c = children[zone][k];
                var (cw, ch) = Outer(c);
                var centre = at[own[zone].Count + k];
                double left = x0 + centre.X - cw / 2, top = y0 + centre.Y - ch / 2;
                boxes.Add(new ZoneBox(c, c[(c.LastIndexOf('/') + 1)..], c.Count(x => x == '/') + 1, left, top, cw, ch));
                Put(c, left + (cw - laid[c].W) / 2, top + tab + pad);
            }
        }
        Lay("");
        Put("", 0, 0);
        return (centres.ToList(), laid[""].W, laid[""].H, boxes.OrderBy(b => b.Depth).ToList());
    }

    /// <summary>
    /// Zones round boxes placed by hand: each zone round its boxes and the zones inside it, with <paramref name="pad"/>
    /// round them and a band of <paramref name="tab"/> at the top for its title. Outer zones first.
    /// </summary>
    public static List<ZoneBox> Round(IReadOnlyList<DiagramBox> boxes, IReadOnlyList<string?> zones, double pad, double tab, Func<string, double>? tabWidth = null)
    {
        var path = Enumerable.Range(0, boxes.Count).Select(i => Diagrams.ZonePath(i < zones.Count ? zones[i] : null)).ToList();
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in path.Where(p => p.Length > 0))
        {
            var parts = p.Split('/');
            for (int k = 1; k <= parts.Length; k++) all.Add(string.Join('/', parts.Take(k)));
        }
        var found = new Dictionary<string, ZoneBox>(StringComparer.Ordinal);
        foreach (var z in all.OrderByDescending(z => z.Count(c => c == '/')).ThenBy(z => z, StringComparer.Ordinal))
        {
            var parts = new List<(double X0, double Y0, double X1, double Y1)>();
            for (int i = 0; i < boxes.Count; i++)
                if (path[i] == z) parts.Add((boxes[i].X, boxes[i].Y, boxes[i].Right, boxes[i].Bottom));
            foreach (var inner in found.Values.Where(f => f.Path.StartsWith(z + "/", StringComparison.Ordinal) && f.Depth == z.Count(c => c == '/') + 2))
                parts.Add((inner.X, inner.Y, inner.X + inner.W, inner.Y + inner.H));
            if (parts.Count == 0) continue;
            double x0 = parts.Min(p => p.X0) - pad, x1 = parts.Max(p => p.X1) + pad;
            double y0 = parts.Min(p => p.Y0) - pad - tab, y1 = parts.Max(p => p.Y1) + pad;
            double least = (tabWidth?.Invoke(z) ?? 0) + pad;
            if (x1 - x0 < least)
            {
                double more = (least - (x1 - x0)) / 2;
                x0 -= more;
                x1 += more;
            }
            found[z] = new ZoneBox(z, z[(z.LastIndexOf('/') + 1)..], z.Count(c => c == '/') + 1, x0, y0, x1 - x0, y1 - y0);
        }
        return found.Values.OrderBy(b => b.Depth).ThenBy(b => b.Path, StringComparer.Ordinal).ToList();
    }
}
