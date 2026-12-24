using System.Globalization;
using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>One group of check findings: its name, what it found, and what to say when it found nothing.</summary>
public sealed record CheckSection(string Name, IReadOnlyList<ContentNote> Found, string None);

/// <summary>Everything a check found: how long the video is, what must be fixed, notes, the groups of findings, and the timeline they speak of.</summary>
public sealed record VideoCheck(string Length, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, IReadOnlyList<CheckSection> Sections, CompositionTimeline? Timeline);

/// <summary>
/// All the checks of a video on one page: each group with its findings, and for each finding with a scene or a time a
/// still of that moment and its time, so a problem can be seen without opening the video. The page stands alone (the
/// stills are inside it) and loads nothing from elsewhere.
/// </summary>
public static class CheckPage
{
    /// <summary>The most stills on one page.</summary>
    public const int MostStills = 40;
    /// <summary>How wide each still is, in pixels.</summary>
    public const int StillWidth = 480;

    /// <summary>
    /// The moment to show for a finding, and its scene (from 0): its own time, or a little into its scene; never in the
    /// first second of a scene, while it is still coming in.
    /// </summary>
    public static (double Time, int Scene) When(ContentNote n, CompositionTimeline t)
    {
        int last = Math.Max(0, t.Starts.Count - 1);
        double at = n.At ?? t.Starts[Math.Clamp(n.Scene ?? 0, 0, last)] + 1.5;
        int i = n.Scene is { } given ? Math.Clamp(given, 0, last) : 0;
        if (n.Scene is null) while (i < last && t.Starts[i + 1] <= at) i++;
        at = Math.Clamp(at, t.Starts[i] + Math.Min(1.0, t.Lengths[i] / 2), t.Starts[i] + Math.Max(0, t.Lengths[i] - 0.1));
        return (Math.Round(at, 1), i);
    }

    /// <summary>The most pictures of single layers and paths on one page.</summary>
    public const int MostLayers = 24;

    /// <param name="shapes">The same moments wide, square and vertical.</param>
    /// <param name="layers">The way moving things take, and single layers.</param>
    public static string Html(string title, string length, IReadOnlyList<string> problems, IReadOnlyList<CheckSection> sections,
        CompositionTimeline t, IReadOnlyDictionary<double, byte[]> stills, IReadOnlyList<ShapeRow>? shapes = null, IReadOnlyList<LayerPicture>? layers = null)
    {
        // Only what must be escaped: the page is UTF-8, so ₹, · and every language stay as written.
        static string E(string s) => s.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);
        static string Clock(double s) => string.Create(CultureInfo.InvariantCulture, $"{(int)(s / 60)}:{(int)(s % 60):00}");
        int total = sections.Sum(s => s.Found.Count) + problems.Count;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
          .Append("<title>Checks: ").Append(E(title)).Append("</title>\n<style>\n")
          .Append(":root{color-scheme:light dark;--ink:#0f172a;--soft:#475569;--line:#e2e8f0;--page:#f8fafc;--card:#fff;--good:#15803d;--warn:#b45309}\n")
          .Append("@media (prefers-color-scheme:dark){:root{--ink:#e2e8f0;--soft:#94a3b8;--line:#334155;--page:#0f172a;--card:#1e293b;--good:#4ade80;--warn:#fbbf24}}\n")
          .Append("body{margin:0;background:var(--page);color:var(--ink);font:16px/1.5 system-ui,sans-serif}\n")
          .Append("main{max-width:1000px;margin:0 auto;padding:32px 20px 64px}\nh1{font-size:28px;margin:0 0 4px}\n.sub{color:var(--soft);margin:0 0 24px}\n")
          .Append("nav{display:flex;flex-wrap:wrap;gap:8px;margin-bottom:28px}\nnav a{padding:4px 10px;border:1px solid var(--line);border-radius:6px;text-decoration:none;color:inherit;font-size:14px}\n")
          .Append("nav a b{color:var(--warn)}\nnav a.ok b{color:var(--good)}\nsection{margin-top:28px}\nh2{font-size:20px;margin:0 0 10px;padding-bottom:6px;border-bottom:1px solid var(--line)}\n")
          .Append(".none{color:var(--good);margin:0}\nol{list-style:none;padding:0;margin:0;display:grid;gap:12px}\n")
          .Append("li{display:flex;gap:16px;align-items:flex-start;background:var(--card);border:1px solid var(--line);border-radius:6px;padding:12px}\n")
          .Append("figure{margin:0;flex:0 0 auto;width:240px}\nfigure img{width:240px;height:auto;display:block;border-radius:4px;border:1px solid var(--line)}\n")
          .Append("figcaption{font-size:13px;color:var(--soft);margin-top:4px;font-variant-numeric:tabular-nums}\nli p{margin:0}\n")
          .Append(".row{display:flex;gap:16px;align-items:flex-end;flex-wrap:wrap;background:var(--card);border:1px solid var(--line);border-radius:6px;padding:12px;margin-bottom:12px}\n.row figure,.row img{width:auto}\n.row img{height:190px}\n")
          .Append(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(280px,1fr));gap:16px}\n.grid figure,.grid img{width:100%}\n")
          .Append("@media (max-width:640px){li{flex-direction:column}figure,figure img{width:100%}}\n</style>\n</head>\n<body>\n<main>\n")
          .Append("<h1>Checks before rendering</h1>\n<p class=\"sub\">").Append(E(title)).Append(" · ").Append(E(length)).Append(" · ")
          .Append(total == 0 ? "nothing to change" : total == 1 ? "1 thing to look at" : total.ToString(CultureInfo.InvariantCulture) + " things to look at").Append("</p>\n<nav>\n");
        int k = 0;
        if (problems.Count > 0) sb.Append("<a href=\"#problems\">Problems to fix <b>").Append(problems.Count).Append("</b></a>\n");
        foreach (var s in sections)
            sb.Append("<a href=\"#s").Append(k++).Append('"').Append(s.Found.Count == 0 ? " class=\"ok\"" : "").Append('>').Append(E(s.Name)).Append(" <b>")
              .Append(s.Found.Count == 0 ? "✓" : s.Found.Count.ToString(CultureInfo.InvariantCulture)).Append("</b></a>\n");
        if (shapes is { Count: > 0 }) sb.Append("<a href=\"#shapes\" class=\"ok\">Wide, square and vertical</a>\n");
        if (layers?.Any(l => l.Kind == "way") == true) sb.Append("<a href=\"#ways\" class=\"ok\">Movement</a>\n");
        if (layers?.Any(l => l.Kind == "layer") == true) sb.Append("<a href=\"#layers\" class=\"ok\">Layers</a>\n");
        sb.Append("</nav>\n");
        if (problems.Count > 0)
        {
            sb.Append("<section id=\"problems\">\n<h2>Problems to fix</h2>\n<ol>\n");
            foreach (var p in problems) sb.Append("<li><p>").Append(E(p)).Append("</p></li>\n");
            sb.Append("</ol>\n</section>\n");
        }
        k = 0;
        foreach (var s in sections)
        {
            sb.Append("<section id=\"s").Append(k++).Append("\">\n<h2>").Append(E(s.Name)).Append("</h2>\n");
            if (s.Found.Count == 0) { sb.Append("<p class=\"none\">✓ ").Append(E(char.ToUpperInvariant(s.None[0]) + s.None[1..])).Append(".</p>\n</section>\n"); continue; }
            sb.Append("<ol>\n");
            foreach (var n in s.Found)
            {
                sb.Append("<li>");
                if (n.At is not null || n.Scene is not null)
                {
                    var (when, scene) = When(n, t);
                    string label = $"{Clock(when)} · scene {scene + 1}";
                    sb.Append("<figure>");
                    if (stills.TryGetValue(when, out var jpeg))
                        sb.Append("<img src=\"data:image/jpeg;base64,").Append(Convert.ToBase64String(jpeg)).Append("\" alt=\"The video at ").Append(E(label)).Append("\">");
                    sb.Append("<figcaption>").Append(E(label)).Append("</figcaption></figure>");
                }
                sb.Append("<p>").Append(E(n.Text)).Append("</p></li>\n");
            }
            sb.Append("</ol>\n</section>\n");
        }
        static string Picture(byte[] jpeg, string alt) => "<img src=\"data:image/jpeg;base64," + Convert.ToBase64String(jpeg) + "\" alt=\"" + alt + "\">";
        if (shapes is { Count: > 0 })
        {
            sb.Append("<section id=\"shapes\">\n<h2>Wide, square and vertical</h2>\n");
            foreach (var row in shapes)
            {
                sb.Append("<div class=\"row\">");
                foreach (var (name, jpeg) in row.Frames)
                    sb.Append("<figure>").Append(Picture(jpeg, $"Scene {row.Scene + 1}, {name.ToLowerInvariant()}")).Append("<figcaption>").Append(E($"{name} · {Clock(row.Time)} · scene {row.Scene + 1}")).Append("</figcaption></figure>");
                sb.Append("</div>\n");
            }
            sb.Append("</section>\n");
        }
        foreach (var (kind, id, name, about) in new[]
                 {
                     ("way", "ways", "Movement", "The way each moving thing takes: a dot for each frame, from green (its start) to red (its end). Dots close together are slow, dots far apart are fast."),
                     ("layer", "layers", "Layers", "Each element of a scene on its own."),
                 })
        {
            var mine = layers?.Where(l => l.Kind == kind).ToList();
            if (mine is not { Count: > 0 }) continue;
            sb.Append("<section id=\"").Append(id).Append("\">\n<h2>").Append(name).Append("</h2>\n<p class=\"sub\">").Append(about).Append("</p>\n<div class=\"grid\">\n");
            foreach (var l in mine)
                sb.Append("<figure>").Append(Picture(l.Jpeg, E($"{l.Name} in scene {l.Scene + 1}"))).Append("<figcaption>").Append(E($"{l.Name} · {Clock(l.Time)} · scene {l.Scene + 1}")).Append("</figcaption></figure>\n");
            sb.Append("</div>\n</section>\n");
        }
        sb.Append("</main>\n</body>\n</html>\n");
        return sb.ToString();
    }
}

/// <summary>One moment of the video in its frame shapes, each a JPEG.</summary>
public sealed record ShapeRow(int Scene, double Time, List<(string Name, byte[] Jpeg)> Frames);
