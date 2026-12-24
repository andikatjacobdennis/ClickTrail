using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>
    /// Beside the video, a page that plays it in any browser: its chapters, a transcript to search and click, captions,
    /// its questions as buttons to press, and the scenes' "hotspots".
    /// </summary>
    public bool Player { get; set; }
    /// <summary>Also pack that page and the video as a training package (SCORM 1.2) for a learning system, which is told the score.</summary>
    public bool Scorm { get; set; }
}

public sealed partial class Scene
{
    /// <summary>Places on the picture that can be pressed in the player page.</summary>
    public List<Hotspot>? Hotspots { get; set; }
}

/// <summary>A place on the picture the viewer can press in the player page: it shows words, goes to another time, or opens a page.</summary>
public sealed class Hotspot
{
    /// <summary>Its left top corner and its size, as shares of the frame (0 to 1).</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 0.2;
    public double Height { get; set; } = 0.1;
    /// <summary>When it can be pressed: seconds into the scene or a spoken word (the whole scene, unless given).</summary>
    public Moment? At { get; set; }
    public Moment? Until { get; set; }
    /// <summary>What it is, shown when the pointer is over it and read to people who cannot see it.</summary>
    public string Text { get; set; } = "";
    /// <summary>Where pressing it goes: a chapter's name, a scene ("scene 7") or a time ("1:20").</summary>
    public string? To { get; set; }
    /// <summary>A web page pressing it opens.</summary>
    public string? Link { get; set; }
    /// <summary>The video waits here until it is pressed: "press Save to go on".</summary>
    public bool Wait { get; set; }
}

/// <summary>
/// The page that plays a finished video: one file beside it, with nothing fetched from anywhere, so it works from a
/// folder, a web site or a learning system.
/// </summary>
public static class PlayerPage
{
    private sealed record Chapter(double At, string Text);
    private sealed record Line(double At, double End, string? Who, string Text);
    private sealed record Caption(double At, double End, string Text);
    private sealed record Ask(double At, double Answer, string Question, IReadOnlyList<string> Choices, int Right, string? Note);
    private sealed record Spot(double At, double Until, double X, double Y, double W, double H, string Text, double? To, string? Link, bool Wait);
    private sealed record Page(string Title, double Seconds, string Shape, IReadOnlyList<Chapter> Chapters, IReadOnlyList<Line> Lines, IReadOnlyList<Caption> Captions, IReadOnlyList<Ask> Asks, IReadOnlyList<Spot> Spots, bool Scorm);

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.Default };

    /// <summary>Where a hotspot goes, in seconds of the video; null when nothing has that name.</summary>
    internal static double? Goes(CompositionTimeline t, string to)
    {
        to = to.Trim();
        if (Regex.Match(to, @"^scene\s+(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } m && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int n))
        {
            int i = t.Composition.Scenes.FindIndex(s => s.Number == n && s.CutAt is null);
            if (i < 0 && t.Composition.Scenes.All(s => s.Number is null)) i = n - 1;
            return i >= 0 && i < t.Starts.Count ? t.Starts[i] : null;
        }
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
            if (t.Composition.Scenes[i].Chapter is { } chapter && TitleMarks.Plain(chapter).Trim().Equals(to, StringComparison.OrdinalIgnoreCase)) return t.Starts[i];
        return Shorts.Time(to) is { } time && time <= t.Duration ? time : null;
    }

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            int k = 0;
            foreach (var h in c.Scenes[i].Hotspots ?? new())
            {
                string at = $"Scene {i + 1}, hotspot {++k}";
                if (string.IsNullOrWhiteSpace(h.Text) || h.Text.Length > 120) yield return $"{at} needs \"text\" of up to 120 characters: what pressing it does.";
                if (h.X < 0 || h.Y < 0 || h.Width <= 0 || h.Height <= 0 || h.X + h.Width > 1.0001 || h.Y + h.Height > 1.0001 || !double.IsFinite(h.X + h.Y + h.Width + h.Height)) yield return $"{at} must lie inside the frame: \"x\", \"y\", \"width\" and \"height\" are shares of it, from 0 to 1.";
                if (h.To is not null && h.Link is not null) yield return $"{at} has \"to\" and \"link\": give one.";
                if (h.Link is { } link && !(Uri.TryCreate(link.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https")) yield return $"{at}: \"link\" must be a full web address (https://…).";
                if (h.To is { } to && !Named(c, to)) yield return $"{at}: \"to\" is \"{to}\", which is no chapter of this video, no \"scene N\" and no time like \"1:20\".";
                foreach (var (m, name) in new[] { (h.At, "at"), (h.Until, "until") }) if (VideoComposition.MomentProblem(m, $"{at}: \"{name}\"") is { } wrong) yield return wrong;
            }
        }
    }

    private static bool Named(VideoComposition c, string to) =>
        Regex.Match(to.Trim(), @"^scene\s+(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } m ? int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= c.Scenes.Count
        : c.Scenes.Any(s => s.Chapter is { } chapter && TitleMarks.Plain(chapter).Trim().Equals(to.Trim(), StringComparison.OrdinalIgnoreCase)) || Shorts.Time(to) is not null;

    /// <param name="video">The video's address, as seen from the page ("lesson.mp4").</param>
    /// <param name="cues">The captions, as in the video's caption files.</param>
    /// <param name="scorm">Report to the learning system the page is opened in.</param>
    /// <param name="cover">The address of a picture shown until the video is started; null leaves its first frame, often a dark one.</param>
    public static string Html(CompositionTimeline t, string video, IReadOnlyList<CaptionCue> cues, bool scorm = false, string? cover = null)
    {
        var c = t.Composition;
        var (w, h) = c.Size;
        bool named = CaptionFiles.NamesSpeakers(cues);
        // The transcript: captions of one sentence put back together, so it reads as text.
        var lines = new List<Line>();
        foreach (var q in cues.Where(q => !q.Sound))
        {
            string text = Regex.Replace(q.Text, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
            if (text.Length == 0) continue;
            if (lines.Count > 0 && lines[^1] is var last && last.Who == (named ? q.Speaker : null) && q.Start - last.End < 1.2 && last.Text.Length < 160 && !".?!…".Contains(last.Text[^1], StringComparison.Ordinal))
                lines[^1] = last with { End = q.End, Text = last.Text + " " + text };
            else lines.Add(new Line(Math.Round(q.Start, 2), Math.Round(q.End, 2), named ? q.Speaker : null, text));
        }
        var spots = new List<Spot>();
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (var s in c.Scenes[i].Hotspots ?? new())
            {
                var words = t.NarrationWords(i);
                double from = LessonSchedule.Time(s.At, words) ?? 0, until = LessonSchedule.Time(s.Until, words) ?? t.Lengths[i];
                double at = t.Starts[i] + t.SeenTime(i, Math.Clamp(from, 0, t.Lengths[i])), end = t.Starts[i] + Math.Min(t.Lengths[i], t.SeenTime(i, Math.Max(until, from + 0.5)));
                spots.Add(new Spot(Math.Round(at, 2), Math.Round(end, 2), s.X, s.Y, s.Width, s.Height, s.Text.Trim(), s.To is { } to ? Goes(t, to) : null, s.Link?.Trim(), s.Wait));
            }
        var asks = Courses.Questions(t).Where(q => q.AnswerAt > q.At + 0.3).Select(q => new Ask(Math.Round(Math.Max(q.At + 0.3, q.AnswerAt - 0.08), 2), Math.Round(q.AnswerAt + 0.05, 2), q.Question, q.Choices, q.Right, q.Note)).ToList();
        var page = new Page((c.PlainTitle ?? "Video").Trim(), Math.Round(t.Duration, 2), $"{w} / {h}", t.ChapterList().Select(x => new Chapter(Math.Round(x.Start, 2), x.Label)).ToList(), lines,
            cues.Select(q => new Caption(Math.Round(q.Start, 2), Math.Round(q.End, 2), (named && q.Speaker is { Length: > 0 } who ? who + ": " : "") + q.Text)).ToList(), asks, spots, scorm);
        string accent = c.Brand.Accent is { } a && Colour.Parse(a) is { } rgb ? $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}" : "#1D4ED8";
        return Template.Replace("%TITLE%", WebUtility.HtmlEncode(page.Title), StringComparison.Ordinal).Replace("%LANG%", WebUtility.HtmlEncode(c.Language ?? "en"), StringComparison.Ordinal)
            .Replace("%ACCENT%", accent, StringComparison.Ordinal).Replace("%ONACCENT%", FigureInks.Reads(accent), StringComparison.Ordinal).Replace("%SHAPE%", page.Shape, StringComparison.Ordinal).Replace("%VIDEO%", WebUtility.HtmlEncode(Address(video)), StringComparison.Ordinal)
            .Replace("%COVER%", cover is null ? "" : $" poster=\"{WebUtility.HtmlEncode(Address(cover))}\"", StringComparison.Ordinal)
            .Replace("%DATA%", JsonSerializer.Serialize(page, Options), StringComparison.Ordinal);
    }


    /// <summary>A file's name as an address in a page ("My video #2.mp4" has signs an address may not hold).</summary>
    internal static string Address(string file) => file.Contains("://", StringComparison.Ordinal) ? file : string.Join("/", file.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    /// <summary>The list of what is in a training package, as learning systems read it (SCORM 1.2).</summary>
    public static string Manifest(VideoComposition c, string page, IEnumerable<string> files)
    {
        static string X(string text) => new System.Xml.Linq.XText(text).ToString();
        string title = (c.PlainTitle ?? "Video").Trim();
        var id = "CLICKTRAIL-" + Courses.Seed(title).ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n")
          .Append($"<manifest identifier=\"{id}\" version=\"1.0\" xmlns=\"http://www.imsproject.org/xsd/imscp_rootv1p1p2\" xmlns:adlcp=\"http://www.adlnet.org/xsd/adlcp_rootv1p2\">\n")
          .Append("  <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>\n")
          .Append($"  <organizations default=\"{id}-ORG\">\n    <organization identifier=\"{id}-ORG\">\n      <title>{X(title)}</title>\n")
          .Append($"      <item identifier=\"{id}-ITEM\" identifierref=\"{id}-RES\"><title>{X(title)}</title></item>\n    </organization>\n  </organizations>\n")
          .Append($"  <resources>\n    <resource identifier=\"{id}-RES\" type=\"webcontent\" adlcp:scormtype=\"sco\" href=\"{Address(page)}\">\n");
        foreach (var file in files) sb.Append($"      <file href=\"{Address(file)}\"/>\n");
        return sb.Append("    </resource>\n  </resources>\n</manifest>\n").ToString();
    }

    private const string Template = """
        <!DOCTYPE html>
        <html lang="%LANG%">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>%TITLE%</title>
        <style>
        :root { color-scheme: light dark; --ink: #17202b; --soft: #5a6675; --line: #dde3ea; --panel: #f6f8fa; --page: #ffffff; --accent: %ACCENT%; --good: #15803d; --bad: #b91c1c; }
        @media (prefers-color-scheme: dark) { :root { --ink: #e7ecf2; --soft: #9fabb9; --line: #2f3a46; --panel: #1a212a; --page: #11161d; --good: #4ade80; --bad: #f87171; } }
        * { box-sizing: border-box; }
        body { margin: 0; font: 16px/1.5 "Segoe UI", system-ui, sans-serif; color: var(--ink); background: var(--page); }
        main { display: grid; grid-template-columns: minmax(0, 1fr) 360px; gap: 24px; max-width: 1500px; margin: 0 auto; padding: 20px; }
        h1 { font-size: 1.35rem; margin: 14px 0 0; line-height: 1.3; } h2 { font-size: 1rem; margin: 0 0 8px; }
        .stage { position: relative; aspect-ratio: %SHAPE%; max-height: 82vh; margin: 0 auto; background: #000; border-radius: 6px; overflow: hidden; }
        video { width: 100%; height: 100%; display: block; }
        .spot { position: absolute; border: 2px solid var(--accent); border-radius: 6px; background: transparent; cursor: pointer; padding: 0; }
        .spot:hover, .spot:focus-visible { background: color-mix(in srgb, var(--accent) 18%, transparent); outline: none; }
        .spot span { position: absolute; left: 50%; bottom: calc(100% + 6px); transform: translateX(-50%); white-space: nowrap; background: #111827; color: #fff; padding: 3px 9px; border-radius: 4px; font: 14px/1.4 "Segoe UI", system-ui, sans-serif; opacity: 0; transition: opacity .15s; pointer-events: none; }
        .spot:hover span, .spot:focus-visible span, .spot.wait span { opacity: 1; }
        .spot.low span { bottom: auto; top: calc(100% + 6px); }
        .ask { position: absolute; inset: 0; display: grid; place-items: center; background: rgb(15 20 28 / .82); padding: 16px; overflow: auto; }
        .ask form { background: var(--page); border-radius: 6px; padding: 20px 22px; width: min(620px, 100%); margin: 0; }
        .ask p { margin: 0 0 14px; font-weight: 600; font-size: 1.1rem; }
        .ask button { display: block; width: 100%; text-align: left; margin: 0 0 8px; padding: 10px 14px; font: inherit; color: inherit; background: var(--panel); border: 1px solid var(--line); border-radius: 6px; cursor: pointer; }
        .ask button:hover:not(:disabled), .ask button:focus-visible { border-color: var(--accent); outline: none; }
        .ask button.right { border-color: var(--good); box-shadow: inset 4px 0 0 var(--good); } .ask button.wrong { border-color: var(--bad); box-shadow: inset 4px 0 0 var(--bad); }
        .ask .note { font-weight: 400; font-size: 1rem; margin: 6px 0 12px; } .ask .go { text-align: center; background: var(--accent); border-color: var(--accent); color: %ONACCENT%; font-weight: 600; margin: 0; }
        .side { display: flex; flex-direction: column; gap: 20px; min-height: 0; max-height: calc(100vh - 40px); position: sticky; top: 20px; }
        .side section { min-height: 0; display: flex; flex-direction: column; } .side .words { flex: 1 1 auto; } .side .chapters { flex: 0 1 auto; max-height: 40%; }
        ol { list-style: none; margin: 0; padding: 0; overflow: auto; border: 1px solid var(--line); border-radius: 6px; }
        li button { display: grid; grid-template-columns: 52px 1fr; gap: 8px; width: 100%; text-align: left; padding: 7px 10px; font: inherit; font-size: .94rem; color: inherit; background: none; border: 0; border-left: 3px solid transparent; cursor: pointer; }
        li button:hover { background: var(--panel); } li button:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; } li.now button { border-left-color: var(--accent); background: var(--panel); }
        time { color: var(--soft); font-variant-numeric: tabular-nums; } mark { background: color-mix(in srgb, var(--accent) 30%, transparent); color: inherit; }
        input { width: 100%; padding: 8px 10px; margin: 0 0 8px; font: inherit; color: inherit; background: var(--page); border: 1px solid var(--line); border-radius: 6px; } input:focus-visible { outline: 2px solid var(--accent); }
        .score { color: var(--soft); margin: 6px 0 0; } [hidden] { display: none !important; }
        @media (max-width: 960px) { main { grid-template-columns: minmax(0, 1fr); padding: 12px; } .side { position: static; max-height: none; } .side ol { max-height: 46vh; } }
        @media (prefers-reduced-motion: reduce) { * { transition: none !important; scroll-behavior: auto !important; } }
        </style>
        </head>
        <body>
        <main>
          <div>
            <div class="stage"><video controls playsinline preload="metadata" src="%VIDEO%"%COVER%></video><div class="spots"></div><div class="ask" hidden role="dialog" aria-modal="true" aria-label="Question"></div></div>
            <h1>%TITLE%</h1>
            <p class="score" aria-live="polite"></p>
          </div>
          <div class="side">
            <section class="chapters"><h2>Chapters</h2><ol></ol></section>
            <section class="words"><h2>Transcript</h2><input type="search" placeholder="Find words" aria-label="Find words in the transcript"><ol></ol></section>
          </div>
        </main>
        <script type="application/json" id="data">%DATA%</script>
        <script>
        (() => {
          const d = JSON.parse(document.getElementById("data").textContent), $ = s => document.querySelector(s);
          const video = $("video"), ask = $(".ask"), spots = $(".spots"), score = $(".score"), search = $("input");
          const clock = s => { s = Math.floor(s); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), r = String(s % 60).padStart(2, "0"); return h ? h + ":" + String(m).padStart(2, "0") + ":" + r : m + ":" + r; };
          const go = at => { video.currentTime = at + 0.01; video.play().catch(() => {}); };
          const element = (tag, text, cls) => { const e = document.createElement(tag); if (text) e.textContent = text; if (cls) e.className = cls; return e; };

          // ---- chapters and transcript
          const row = (list, at, text) => { const li = element("li"), b = element("button"), t = element("time", clock(at)), s = element("span", text); b.type = "button"; b.append(t, s); b.onclick = () => go(at); li.append(b); list.append(li); return { li, s, text, at }; };
          const chapters = d.chapters.map(c => row($(".chapters ol"), c.at, c.text)), lines = d.lines.map(l => row($(".words ol"), l.at, (l.who ? l.who + ": " : "") + l.text));
          $(".chapters").hidden = chapters.length < 2; $(".words").hidden = lines.length === 0;
          search.oninput = () => {
            const q = search.value.trim().toLowerCase();
            for (const l of lines) {
              const at = q ? l.text.toLowerCase().indexOf(q) : -1;
              l.li.hidden = !!q && at < 0;
              l.s.textContent = "";
              if (at < 0) l.s.textContent = l.text; else l.s.append(l.text.slice(0, at), element("mark", l.text.slice(at, at + q.length)), l.text.slice(at + q.length));
            }
          };
          const mark = (rows, now) => { let k = -1; rows.forEach((r, i) => { if (r.at <= now + 0.05) k = i; }); rows.forEach((r, i) => { const on = i === k; if (r.li.classList.contains("now") !== on) { r.li.classList.toggle("now", on); r.li.firstChild.toggleAttribute("aria-current", on);
            if (on && !search.value && !r.li.parentNode.matches(":hover, :focus-within")) { const p = r.li.parentNode; p.scrollTop = r.li.offsetTop - p.offsetTop - p.clientHeight / 3; } } }); };

          // ---- captions: added here, as a page opened from a folder may not read a caption file
          if (d.captions.length) { const track = video.addTextTrack("captions", "Captions", document.documentElement.lang); for (const c of d.captions) if (c.end > c.at) track.addCue(new VTTCue(c.at, c.end, c.text)); track.mode = "hidden"; }

          // ---- places to press
          for (const s of d.spots) {
            const b = element("button", "", "spot"); b.type = "button"; b.hidden = true; b.append(element("span", s.text)); b.setAttribute("aria-label", s.text);
            Object.assign(b.style, { left: s.x * 100 + "%", top: s.y * 100 + "%", width: s.w * 100 + "%", height: s.h * 100 + "%" });
            if (s.y < 0.12) b.classList.add("low");
            b.onclick = () => { s.done = true; b.classList.remove("wait"); if (s.link) window.open(s.link, "_blank", "noopener"); else if (s.to !== null && s.to !== undefined) go(s.to); else if (s.wait) video.play(); };
            spots.append(b); s.b = b;
          }

          // ---- questions
          let right = 0, answered = 0, last = 0;
          const told = () => { if (d.asks.length) score.textContent = answered + " of " + d.asks.length + (d.asks.length === 1 ? " question" : " questions") + " answered, " + right + " right"; };
          const question = q => {
            video.pause(); if (document.fullscreenElement === video) document.exitFullscreen();
            const f = element("form"); f.onsubmit = e => e.preventDefault(); f.append(element("p", q.question));
            const buttons = q.choices.map((c, i) => { const b = element("button", String.fromCharCode(65 + i) + ") " + c); b.type = "button"; b.onclick = () => {
              if (q.done) return; q.done = true; answered++; if (i === q.right) right++;
              buttons.forEach((x, k) => { x.disabled = true; if (k === q.right) x.classList.add("right"); else if (k === i) x.classList.add("wrong"); });
              f.append(element("p", (i === q.right ? "Right. " : "The answer is " + String.fromCharCode(65 + q.right) + ". ") + (q.note || ""), "note"));
              const on = element("button", "Go on", "go"); on.type = "button"; on.onclick = () => { ask.hidden = true; go(q.answer); }; f.append(on); on.focus(); told(); report();
            }; return b; });
            f.append(...buttons); ask.replaceChildren(f); ask.hidden = false; buttons[0].focus();
          };

          const tick = () => {
            const now = video.currentTime;
            for (const s of d.spots) {
              const on = now >= s.at && now < s.until; s.b.hidden = !on;
              // It waits once each time it is reached by playing, not when the viewer jumps past it.
              if (s.wait && !s.done && last < s.until - 0.12 && now >= s.until - 0.12 && now - last < 1 && !video.paused) { s.b.hidden = false; s.b.classList.add("wait"); video.pause(); video.currentTime = s.until - 0.12; s.b.focus(); }
            }
            for (const q of d.asks) if (!q.done && last < q.at && now >= q.at && now - last < 1) { question(q); break; }
            if (last > now) for (const s of d.spots) if (s.until > now) s.done = false;
            mark(chapters, now); mark(lines, now); last = now;
          };
          const loop = () => { tick(); if (!video.paused) requestAnimationFrame(loop); };
          video.onplay = loop; video.ontimeupdate = tick; video.onseeked = tick; told();

          // ---- a learning system (SCORM 1.2)
          let api = null, seen = 0, ended = false;
          if (d.scorm) {
            for (let w = window, n = 0; n < 12 && !api; n++) { try { api = w.API || null; } catch { } if (w.parent === w) { if (w.opener) w = w.opener; else break; } else w = w.parent; }
            if (api) { api.LMSInitialize(""); if (api.LMSGetValue("cmi.core.lesson_status") === "not attempted") api.LMSSetValue("cmi.core.lesson_status", "incomplete");
              const back = parseFloat(api.LMSGetValue("cmi.core.lesson_location")); if (back > 5 && back < d.seconds - 5) video.addEventListener("loadedmetadata", () => { video.currentTime = last = back; }, { once: true }); }
          }
          const report = () => {
            if (!api) return;
            if (d.asks.length) { api.LMSSetValue("cmi.core.score.min", "0"); api.LMSSetValue("cmi.core.score.max", "100"); api.LMSSetValue("cmi.core.score.raw", String(Math.round(100 * right / d.asks.length))); }
            api.LMSSetValue("cmi.core.lesson_location", String(Math.floor(video.currentTime)));
            // Finished: watched to near its end, and every question answered.
            if (ended && answered === d.asks.length) api.LMSSetValue("cmi.core.lesson_status", "completed");
            api.LMSCommit("");
          };
          video.addEventListener("timeupdate", () => { if (video.currentTime >= d.seconds - 2) ended = true; if (Math.abs(video.currentTime - seen) > 15) { seen = video.currentTime; report(); } });
          video.addEventListener("ended", () => { ended = true; report(); });
          window.addEventListener("pagehide", () => { if (api) { report(); api.LMSFinish(""); api = null; } });
        })();
        </script>
        </body>
        </html>

        """;
}
