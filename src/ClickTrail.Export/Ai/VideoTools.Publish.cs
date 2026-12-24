using System.Globalization;
using System.Net;
using System.Text;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>The commands that make things from a video besides the video: titles, short clips, a revision copy, an article, slides, pictures, the player page and a course's files.</summary>
public sealed partial class VideoTools
{
    private static string Notes(IEnumerable<string> notes) => string.Concat(notes.Distinct().Select(n => "\n" + n));

    private static string Clock(double seconds) => PublishSheet.Clock(seconds);

    private Outcome Publish(string command, string input, string? output, Options o, IRenderProgress? progress, CancellationToken ct)
    {
        bool overwrite = o.Has("--overwrite");
        var notes = new List<string>();
        // A file to write: its full path, or why it cannot be.
        string? Refused(string path) => File.Exists(path) && !overwrite ? $"\"{path}\" already exists. Add --overwrite to replace it." : null;
        CompositionTimeline Laid(VideoComposition c)
        {
            var made = Restructure.Apply(c);
            return new CompositionTimeline(made, Pacing.EstimatedNarration(made));
        }

        switch (command)
        {
            case "titles":
            {
                var c = ReadComposition(input);
                var ideas = TitleIdeas.For(c, Laid(c));
                if (ideas.Titles.Count + ideas.Openings.Count == 0) return Say("Give the video a \"title\", its \"goals\" or \"tags\" first: titles are made from those.", Failed);
                return Say($"Titles (at most {PublishSheet.TitleShown} letters, so lists show them whole):\n• " + string.Join("\n• ", ideas.Titles.Select(t => $"{t}  ({t.Length})"))
                    + (ideas.Openings.Count == 0 ? "" : $"\n\nFirst lines for the description (at most {PublishSheet.AboveMore} letters, what shows before \"more\"):\n• " + string.Join("\n• ", ideas.Openings)));
            }
            case "shorts":
            {
                var c = ReadComposition(input);
                var found = ShortIdeas.Find(Laid(c), o.Has("--count") ? o.Number("--count") : 5);
                if (found.Count == 0) return Say("No stretch of this video stands well on its own as a short of 12 to 60 seconds. A mistake with its fix, a question or a drawing explained in one place makes a good one.", Failed);
                var sb = new StringBuilder("Good places for short clips (times are about right until the video is made):\n");
                foreach (var f in found) sb.Append($"• Scenes {f.FirstScene}-{f.LastScene}, {Clock(f.Start)} for {f.Seconds:0} s: {f.Title} ({f.Why})\n");
                if (output is null) return Say(sb.Append("Make one with: ClickTrail video render <composition.json> --scenes ").Append(found[0].FirstScene).Append('-').Append(found[0].LastScene).Append(" --out short.mp4").ToString());
                var folder = Path.GetFullPath(output);
                Directory.CreateDirectory(folder);
                var home = Path.GetDirectoryName(Path.GetFullPath(input))!;
                for (int i = 0; i < found.Count; i++)
                {
                    var path = Path.Combine(folder, $"short-{i + 1:00}-{Article.Slug(found[i].Title)}.json");
                    if (Refused(path) is { } no) return Say(no, Failed);
                    var made = Shorts.Cut(c, new ShortCut { FirstScene = found[i].FirstScene, LastScene = found[i].LastScene, Title = found[i].Title }, out var cutNotes);
                    foreach (var n in cutNotes) notes.Add(n);
                    File.WriteAllText(path, made.ToJson(), new UTF8Encoding(false));
                    sb.Append("Saved ").Append(path).Append('\n');
                }
                return Say(sb.ToString().TrimEnd() + Notes(notes));
            }
            case "revise":
            {
                if (output is null || !output.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <file.json>.", Usage);
                var path = Path.GetFullPath(output);
                if (Refused(path) is { } no) return Say(no, Failed);
                var made = Revision.Cut(ReadComposition(input), notes);
                File.WriteAllText(path, made.ToJson(), new UTF8Encoding(false));
                return Say("Saved " + path + Notes(notes));
            }
            case "article":
            {
                if (output is null) return Say("Add --out <folder>.", Usage);
                var folder = Path.GetFullPath(output);
                foreach (var name in new[] { "article.html", "article.md" }) if (Refused(Path.Combine(folder, name)) is { } no) return Say(no, Failed);
                var c = ReadComposition(input);
                if (Wrong(c) is { } wrong) return wrong;
                IReadOnlyList<ArticleBlock> blocks = Array.Empty<ArticleBlock>();
                var set = _studio().PicturesAsync(c, t => (blocks = Article.Of(c, t)).Where(b => b.Part == ArticlePart.Picture).Select(b => b.At!.Value).ToList(), 1600, png: true, exact: c.Url is { Length: > 0 }, notes, progress, ct).GetAwaiter().GetResult();
                Directory.CreateDirectory(folder);
                var pictures = blocks.Where(b => b.Part == ArticlePart.Picture).ToList();
                for (int i = 0; i < pictures.Count; i++)
                {
                    var path = Path.Combine(folder, pictures[i].File!.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    ResilientIO.WriteAtomic(path, s => s.Write(set.Pictures[i]));
                }
                string accent = CourseFiles.ReadableOnWhite(c.Brand.Accent ?? "#1D4ED8");
                File.WriteAllText(Path.Combine(folder, "article.md"), Article.Markdown(blocks, c.Url), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(folder, "article.html"), Article.Html(blocks, c.Url, accent), new UTF8Encoding(false));
                return Say($"Saved article.html, article.md and {pictures.Count} picture{(pictures.Count == 1 ? "" : "s")} in {folder}" + (c.Url is null ? "\nAdd the video's address (\"url\") and each chapter links to its time in it." : "") + Notes(notes));
            }
            case "slides":
            {
                if (output is null || !output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <slides.pdf>.", Usage);
                var path = Path.GetFullPath(output);
                if (Refused(path) is { } no) return Say(no, Failed);
                var c = ReadComposition(input);
                if (Wrong(c) is { } wrong) return wrong;
                IReadOnlyList<Slide> slides = Array.Empty<Slide>();
                var set = _studio().PicturesAsync(c, t => (slides = SlideSet.Of(t)).Select(s => s.At).ToList(), 1920, png: true, exact: false, notes, progress, ct).GetAwaiter().GetResult();
                if (slides.Count == 0) return Say("The video has no scenes to make slides from.", Failed);
                using var pdf = new MemoryStream();
                PdfDocumentWriter.WriteSlides(pdf, c.PlainTitle ?? "Slides", slides.Select((s, i) => new SlidePage(set.Pictures[i], s.Title, s.Words, set.Exact ? s.At : null)).ToList(), o.Has("--notes"), _studio().Fonts, ct);
                ResilientIO.WriteAtomic(path, s => s.Write(pdf.GetBuffer(), 0, (int)pdf.Length));
                return Say($"Saved {slides.Count} slides in {path}" + Notes(notes));
            }
            case "picture":
            {
                var type = Path.GetExtension(output)?.ToLowerInvariant();
                if (output is null || type is not (".svg" or ".png" or ".gif")) return Say("Add --out <file.svg> or <file.png>; a 3D scene that goes round (--loop <seconds>) is a .png or a .gif.", Usage);
                double? loop = type == ".gif" ? 6 : null;
                if (o["--loop"] is { } round && (loop = Shorts.Time(round)) is null) return Say("Give --loop as the seconds in which it goes round once (6).", Usage);
                if (loop is not null && type == ".svg") return Say("A loop is saved as .png or .gif.", Usage);
                var path = Path.GetFullPath(output);
                if (Refused(path) is { } no) return Say(no, Failed);
                double? at = null;
                if (o["--at"] is { } moment && (at = Shorts.Time(moment)) is null) return Say("Give --at as seconds into the scene (4.5).", Usage);
                var background = o["--background"];
                bool clear = background is null || background.Equals("none", StringComparison.OrdinalIgnoreCase);
                var data = _studio().SharpPictureAsync(ReadComposition(input), new PictureWanted(o.Number("--scene"), at, path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase), clear ? null : background, clear, loop, type == ".gif"), notes, ct).GetAwaiter().GetResult();
                ResilientIO.WriteAtomic(path, s => s.Write(data));
                return Say($"Saved {path} ({data.Length / 1024.0:0.#} KB)" + (background is null && type != ".gif" ? "\nIts background is clear. On a white page, add --background \"#FFFFFF\": its lines and words are then dark." : "") + Notes(notes));
            }
            case "player":
            {
                if (output is null || !output.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <file.html>.", Usage);
                var path = Path.GetFullPath(output);
                if (Refused(path) is { } no) return Say(no, Failed);
                var c = ReadComposition(input);
                if (Wrong(c) is { } wrong) return wrong;
                var home = Path.GetDirectoryName(path)!;
                // The video of the same name beside the page, unless another is named.
                var video = o["--video"] ?? Path.Combine(home, Path.GetFileNameWithoutExtension(path).Replace(".player", "", StringComparison.OrdinalIgnoreCase) + ".mp4");
                var t = _studio().TimedAsync(c, notes, ct).GetAwaiter().GetResult();
                string address = video.Contains("://", StringComparison.Ordinal) ? video : Relative(home, Path.GetFullPath(video));
                // The thumbnail made with the video, when it is there, is shown until the video is started.
                var cover = video.Contains("://", StringComparison.Ordinal) ? null : Path.ChangeExtension(Path.GetFullPath(video), ".thumbnail.png");
                File.WriteAllText(path, PlayerPage.Html(t, address, CaptionFiles.Cues(t, t.NarrationSeconds), cover: cover is not null && File.Exists(cover) ? Relative(home, cover) : null), new UTF8Encoding(false));
                bool there = video.Contains("://", StringComparison.Ordinal) || File.Exists(video);
                return Say("Saved " + path + (there ? "" : $"\nIt plays {Path.GetFileName(video)}, which is not there yet: render the video with that name beside it.") + Notes(notes));
            }
            case "course":
            {
                if (output is null) return Say("Add --out <folder>.", Usage);
                var playlist = VideoPlaylist.FromFile(input);
                if (playlist.Validate().ToList() is { Count: > 0 } problems) return Say("The playlist has problems:\n• " + string.Join("\n• ", problems), Failed);
                var folder = Path.GetFullPath(output);
                foreach (var name in CourseFiles.Names.Append(CourseFiles.Glossary)) if (Refused(Path.Combine(folder, name)) is { } no) return Say(no, Failed);
                var made = _studio().WriteCourseAsync(playlist, folder, notes, null, ct).GetAwaiter().GetResult();
                return Say($"Saved {string.Join(", ", made.Select(Path.GetFileName))} in {folder}" + (playlist.Videos.All(v => v.Needs is not { Count: > 0 }) ? "\nGive each video \"needs\" (the titles or terms of videos before it) and the map shows what builds on what." : "") + Notes(notes));
            }
            case "links":
            {
                var found = LinkCheck.Of(File.ReadAllText(input));
                if (found.Count == 0) return Say("No web links are named in it.");
                var (text, bad) = LinkCheck.Run(found, Http ?? new HttpClientHandler { AllowAutoRedirect = true }, ct);
                return Say(text, bad > 0 ? Failed : 0);
            }
            default:
                return Say("Unknown video command: " + command, Usage);
        }

        Outcome? Wrong(VideoComposition c) => c.Validate().ToList() is { Count: > 0 } problems ? Say("The composition has problems:\n• " + string.Join("\n• ", problems), Failed) : null;
    }

    /// <summary>How pages are asked for when links are checked; tests answer themselves.</summary>
    internal HttpMessageHandler? Http { get; init; }
}

/// <summary>Opens the web links a composition or playlist names, when asked to: a link that no longer works is better found before the video is public.</summary>
internal static class LinkCheck
{
    /// <summary>Each address in the file, once, with where it is named ("scenes 3, links").</summary>
    public static IReadOnlyList<(string Url, string Where)> Of(string json)
    {
        var found = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        JsonTextEdit.Replace(json, (where, text) =>
        {
            if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !text.Contains(' ') && seen.Add(uri.AbsoluteUri)) found.Add((text.Trim(), where.ToString()));
            return null;
        });
        return found;
    }

    /// <summary>Asks for each address (its head first, the page itself when a site does not answer that) and says what came back.</summary>
    public static (string Text, int Bad) Run(IReadOnlyList<(string Url, string Where)> links, HttpMessageHandler handler, CancellationToken ct)
    {
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LinkCheck/1.0");
        var results = new (bool Good, string Text)[links.Count];
        Parallel.For(0, links.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i => results[i] = One(http, links[i].Url, ct));
        var sb = new StringBuilder();
        for (int i = 0; i < links.Count; i++) sb.Append(results[i].Good ? "✓ " : "✗ ").Append(links[i].Url).Append(results[i].Good ? "" : $"\n    {results[i].Text} ({links[i].Where})").Append('\n');
        int bad = results.Count(r => !r.Good);
        return (sb.Append(bad == 0 ? $"All {links.Count} links open." : $"{bad} of {links.Count} links did not open.").ToString(), bad);
    }

    private static (bool, string) One(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var head = http.Send(new HttpRequestMessage(HttpMethod.Head, url), HttpCompletionOption.ResponseHeadersRead, ct);
            var status = head.StatusCode;
            if ((int)status is >= 200 and < 400) return (true, "");
            using var page = http.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead, ct);
            status = page.StatusCode;
            // Some sites answer programs with "forbidden" or "too many requests" while the page is there for people.
            if ((int)status is >= 200 and < 400) return (true, "");
            return (false, status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized ? $"The site would not answer a program ({(int)status}): open it yourself to be sure" : $"The site answered {(int)status}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSupportedException && !ct.IsCancellationRequested)
        {
            return (false, ex is TaskCanceledException ? "No answer within 20 seconds" : ex.Message);
        }
    }
}
