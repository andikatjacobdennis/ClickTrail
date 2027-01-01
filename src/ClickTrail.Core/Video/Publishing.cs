using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A link for the video's description.</summary>
public sealed class VideoLink
{
    public string Text { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>When to show one of the video site's cards (a link to another video or a page) during the video.</summary>
public sealed class CardCue
{
    /// <summary>The scene the card shows in (counted from 1); without one, <see cref="At"/> counts from the video's start.</summary>
    public int? Scene { get; set; }
    /// <summary>Seconds into the scene (or the video).</summary>
    public double At { get; set; }
    /// <summary>What the card is for, such as "Part 2: undoing changes".</summary>
    public string Text { get; set; } = "";
    public string? Link { get; set; }
}

public enum ThumbnailSide { Left, Right }

/// <summary>A part of a picture, in its own pixels.</summary>
public sealed class CropBox
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>
/// A thumbnail (1280 × 720): a few big words with an outline beside a cropped screen. Up to three can be made, to
/// compare at the small sizes they are seen at in lists; the first is the video's cover picture.
/// </summary>
public sealed class ThumbnailSpec
{
    /// <summary>The big words (a few read best at small sizes); the video's title when not given.</summary>
    public string? Text { get; set; }
    /// <summary>A smaller line above the big words.</summary>
    public string? Subtitle { get; set; }
    /// <summary>The scene whose screen or picture is shown (counted from 1).</summary>
    public int? Scene { get; set; }
    /// <summary>A picture (PNG or JPEG) to show instead of a scene's.</summary>
    public string? Image { get; set; }
    /// <summary>The part of the picture to show, in its pixels; around the scene's click or focus when not given.</summary>
    public CropBox? Crop { get; set; }
    /// <summary>The colour of the big words (white unless given).</summary>
    public string? Color { get; set; }
    /// <summary>The colour of the outline round the big words (near-black unless given).</summary>
    public string? Outline { get; set; }
    /// <summary>Which side the words go; the picture takes the other.</summary>
    public ThumbnailSide Side { get; set; } = ThumbnailSide.Left;
}

/// <summary>
/// What goes with a video when it is put on a video site: the description ready to paste (opening lines, links,
/// chapters, credits, hashtags), the times to set its cards and end screen, the credits for what it uses, and checks
/// against the limits video sites keep.
/// </summary>
public static class PublishSheet
{
    /// <summary>Video sites' limits: title length, the part of the title shown in lists, description length, the
    /// first part of the description shown before "more", tags, hashtags and cards.</summary>
    public const int TitleMost = 100, TitleShown = 70, DescriptionMost = 5000, AboveMore = 150, TagsMost = 500, HashtagsMost = 15, CardsMost = 5;

    /// <summary>Chapters show on video sites when there are at least three, the first at 0:00 and each at least 10 s long.</summary>
    public const int ChaptersLeast = 3;
    public const double ChapterSecondsLeast = 10;

    /// <summary>An end screen lasts 5 to 20 seconds at the very end of a video of at least 25 seconds.</summary>
    public const double EndScreenLeast = 5, EndScreenMost = 20, EndScreenVideoLeast = 25;

    /// <summary>The description, ready to paste: the opening lines, links, chapters, credits and hashtags.</summary>
    public static string Description(VideoComposition c, CompositionTimeline t) => Description(c, t, c.Description, c.PlainTitle, c.Phrases, label => label);

    /// <summary>
    /// The title and then the description in one of the video's other languages, ready to paste where a video site takes
    /// them in several; null when that language has none.
    /// </summary>
    public static string? InLanguage(VideoComposition c, CompositionTimeline t, LanguageLayer other)
    {
        if (!other.HasDetails) return null;
        // A chapter may carry how hard it is after its name ("Boxing (easy)"): the name is translated and that stays.
        string Named(string label)
        {
            if (other.Chapters is not { } names) return label;
            var found = names.Where(n => !string.IsNullOrWhiteSpace(n.Value) && (label.Equals(n.Key.Trim(), StringComparison.OrdinalIgnoreCase) || label.StartsWith(n.Key.Trim() + " (", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(n => n.Key.Length).FirstOrDefault();
            return found.Value is { } own ? own.Trim() + label[found.Key.Trim().Length..] : label;
        }
        string title = other.Title is { Length: > 0 } theirs ? theirs.Trim() : (c.PlainTitle ?? "").Trim();
        return title + "\n\n" + Description(c, t, other.Description is { Length: > 0 } d ? d : title, title, other.Phrases ?? new(), Named);
    }

    private static string Description(VideoComposition c, CompositionTimeline t, string? words, string? title, Dictionary<string, string>? phrases, Func<string, string> chapterName)
    {
        string Phrase(string english) => OwnPhrases.Say(phrases, english);
        var sb = new StringBuilder();
        string opening = words is { Length: > 0 } d ? d.Trim() : (title ?? "").Trim();
        if (opening.Length > 0) sb.Append(opening).Append("\n\n");
        var needed = Needed(c);
        if (needed.Count > 0) sb.Append(Phrase("What you need")).Append('\n').Append(string.Join("\n", needed.Select(n => "- " + n))).Append("\n\n");
        if (c.Links is { Count: > 0 } links)
        {
            sb.Append(Phrase("Links")).Append('\n');
            foreach (var l in links) sb.Append(l.Text is { Length: > 0 } text ? text.Trim() + ": " : "").Append(l.Url.Trim()).Append('\n');
            sb.Append('\n');
        }
        var chapters = string.Join("\n", t.ChapterList().Select(x => Clock(x.Start) + " " + chapterName(x.Label)));
        if (chapters.Length > 0) sb.Append(Phrase("Chapters")).Append('\n').Append(chapters).Append("\n\n");
        // Each chapter's pages to read, after the chapters: a site reads the times best with nothing between them.
        var reading = c.Scenes.Where(s => s.Links is { Count: > 0 }).ToList();
        if (reading.Count > 0)
        {
            sb.Append(Phrase("To read")).Append('\n');
            foreach (var s in reading)
                foreach (var l in s.Links!)
                    sb.Append(s.Chapter is { Length: > 0 } chapter ? chapterName(chapter.Trim()) + (l.Text.Trim().Length > 0 ? ", " : ": ") : "")
                      .Append(l.Text.Trim().Length > 0 ? l.Text.Trim() + ": " : "").Append(l.Url.Trim()).Append('\n');
            sb.Append('\n');
        }
        var credits = Credits(c);
        if (credits.Count > 0) sb.Append(Phrase("Credits")).Append('\n').Append(string.Join("\n", credits)).Append("\n\n");
        var tags = Hashtags(c.Tags);
        if (tags.Count > 0) sb.Append(string.Join(" ", tags)).Append('\n');
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>What viewers need to follow along: the tools the composition names, what to know first, and the practice files when it makes them.</summary>
    public static IReadOnlyList<string> Needed(VideoComposition c)
    {
        var list = (c.Tools ?? new()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList();
        if ((c.Needs ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList() is { Count: > 0 } know) list.Add(c.Phrase("To know first: {0}", string.Join(", ", know)));
        if (c.Practice && Handouts.Practice(c).Count > 0) list.Add(c.Phrase("The practice files that come with this video"));
        return list;
    }

    /// <summary>
    /// A comment ready to pin: the chapters, where the practice files are, the answers to the video's questions, and a
    /// question for viewers. Null when the video has nothing of these to say.
    /// </summary>
    public static string? Comment(VideoComposition c, CompositionTimeline t)
    {
        var parts = new List<string>();
        var chapters = t.ChapterList();
        if (chapters.Count >= ChaptersLeast) parts.Add("Chapters\n" + t.Timestamps().Trim());
        if (c.Practice && Handouts.Practice(c).Count > 0)
        {
            var link = (c.Links ?? new()).FirstOrDefault(l => l.Text.Contains("practice", StringComparison.OrdinalIgnoreCase) || l.Text.Contains("files", StringComparison.OrdinalIgnoreCase));
            parts.Add("Practice files: " + (link is not null ? link.Url.Trim() : "the link is in the description"));
        }
        var questions = Courses.Questions(t);
        if (questions.Count > 0)
            parts.Add("Answers to the questions (try them first)\n" + string.Join("\n", questions.Select((q, n) =>
                $"{n + 1}. {Clock(q.At)} {q.Question}\n    {q.Answer}" + (q.Note is { Length: > 0 } note ? ". " + note : ""))));
        if (c.Question is { Length: > 0 } ask) parts.Add(ask.Trim());
        // The chapters alone are in the description already.
        return parts.Count == 0 || parts.Count == 1 && chapters.Count >= ChaptersLeast ? null : string.Join("\n\n", parts) + "\n";
    }

    /// <summary>Hashtags from the tags: letters and digits only, each once, at most <see cref="HashtagsMost"/>.</summary>
    public static IReadOnlyList<string> Hashtags(IEnumerable<string>? tags) =>
        (tags ?? Array.Empty<string>()).Select(t => new string(t.Where(char.IsLetterOrDigit).ToArray())).Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(HashtagsMost).Select(t => "#" + t).ToList();

    /// <summary>
    /// A line for each piece of music, picture and sound the video uses, with the credit given for it: what was made by
    /// ClickTrail needs none; a file without one is listed so a credit can be added if its licence asks for it.
    /// </summary>
    public static IReadOnlyList<string> Credits(VideoComposition c)
    {
        // Each file once, with the first credit given for it anywhere.
        var order = new List<(string Kind, string Key)>();
        var found = new Dictionary<(string, string), (string? File, string? Credit)>();
        void Add(string kind, string? file, string? credit)
        {
            credit = string.IsNullOrWhiteSpace(credit) ? null : credit.Trim();
            if (string.IsNullOrWhiteSpace(file) && credit is null) return;
            var key = (kind, (file ?? credit!).ToLowerInvariant());
            if (found.TryGetValue(key, out var known)) { if (known.Credit is null && credit is not null) found[key] = (file, credit); return; }
            order.Add(key);
            found[key] = (file, credit);
        }
        if (c.Music is { } m)
        {
            if (m.File.Length > 0) Add("Music", m.File, m.Credit);
            else if (m.Credit is { Length: > 0 }) Add("Music", null, m.Credit);
        }
        foreach (var s in c.Scenes)
        {
            if (s.Kind is SceneKind.Image or SceneKind.Card or SceneKind.Code && s.Image is { Length: > 0 } picture) Add("Picture", picture, s.Credit);
            foreach (var o in s.Overlays)
                if (o.Type == OverlayType.Image && o.Image is { Length: > 0 } overlay) Add("Picture", overlay, o.Credit);
            foreach (var sound in s.Sounds)
                if (sound.File is { Length: > 0 } file) Add("Sound", file, sound.Credit);
        }
        if (c.Presenter is { Image.Length: > 0, IsMascot: false } p) Add("Presenter", p.Image, p.Credit);
        var lines = order.Select(k => found[k] is { Credit: { } given } ? $"{k.Kind}: {given}"
            : $"{k.Kind}: {Path.GetFileName(found[k].File)} (no credit given: add one if its licence asks for it)").ToList();
        foreach (var extra in c.Credits ?? new List<string>())
            if (extra.Trim() is { Length: > 0 } line && !lines.Contains(line)) lines.Add(line);
        return lines;
    }

    /// <summary>The times to set the video site's cards to, in order.</summary>
    public static IReadOnlyList<(double At, string Text, string? Link)> CardTimes(VideoComposition c, CompositionTimeline t) =>
        (c.Cards ?? new List<CardCue>())
            .Select(k => (At: k.Scene is int n && SceneIndex(t, n) is int i ? t.Starts[i] + k.At : k.At, k.Text.Trim(), k.Link))
            .OrderBy(k => k.At).ToList();

    /// <summary>
    /// Where scene <paramref name="number"/> (counted from 1, as written) is in the video made: a hook before it or a
    /// recap card moves it. The hook's clip of a scene is not the scene.
    /// </summary>
    internal static int? SceneIndex(CompositionTimeline t, int number)
    {
        var scenes = t.Composition.Scenes;
        bool moved = scenes.Any(s => s.Number is not null);
        for (int i = 0; i < scenes.Count; i++)
            if (moved ? scenes[i].Number == number && scenes[i].CutAt is null : i + 1 == number) return i;
        return null;
    }

    /// <summary>When the end screen shows: the closing card laid out for it, if the video has one.</summary>
    public static (double Start, double End)? EndScreen(VideoComposition c, CompositionTimeline t)
    {
        // The scenes of the video made, which a hook or a recap may have moved.
        var made = t.Composition.Scenes;
        for (int i = made.Count - 1; i >= 0; i--)
            if (made[i] is { Kind: SceneKind.Card, Layout: CardLayout.EndScreen })
                return (t.Starts[i], t.Starts[i] + t.Lengths[i]);
        return null;
    }

    /// <summary>Checks against video sites' limits: true for each that passes, with what was found.</summary>
    public static IReadOnlyList<(bool Ok, string Text)> Checks(VideoComposition c, CompositionTimeline t, string description)
    {
        var checks = new List<(bool, string)>();
        string title = (c.PlainTitle ?? "").Trim();
        if (title.Length == 0) checks.Add((false, "The video has no title."));
        else if (title.Length > TitleMost) checks.Add((false, $"The title is {title.Length} characters: video sites take {TitleMost} at most."));
        else if (title.Length > TitleShown) checks.Add((false, $"The title is {title.Length} characters: lists and search results may cut it after about {TitleShown}. Put the key words first."));
        else checks.Add((true, $"The title is {title.Length} characters, short enough to show whole in lists."));
        if (title.IndexOfAny(['<', '>']) >= 0 || description.IndexOfAny(['<', '>']) >= 0)
            checks.Add((false, "The title or description has a < or >: video sites do not take them."));

        checks.Add(description.Length <= DescriptionMost
            ? (true, $"The description is {description.Length} characters (at most {DescriptionMost}).")
            : (false, $"The description is {description.Length} characters: video sites take {DescriptionMost} at most."));

        var keys = KeyWords(c);
        if (keys.Count > 0)
        {
            string top = description.Length > AboveMore ? description[..AboveMore] : description;
            var missing = keys.Where(k => top.IndexOf(k, StringComparison.OrdinalIgnoreCase) < 0).ToList();
            checks.Add(missing.Count == 0
                ? (true, "The key words (" + string.Join(", ", keys) + ") are in the first lines, which show before \"more\".")
                : (false, "Not in the first lines, which show before \"more\": " + string.Join(", ", missing) + ". Put them in the first sentence."));
        }

        var chapters = t.ChapterList();
        if (chapters.Count == 0) checks.Add((false, "The video has no chapters: give scenes a \"chapter\" so viewers can jump to each part."));
        else if (chapters.Count < ChaptersLeast) checks.Add((false, $"The video has {chapters.Count} chapter{(chapters.Count == 1 ? "" : "s")}: video sites show chapters from {ChaptersLeast}."));
        else if (chapters.FirstOrDefault(ch => ch.End - ch.Start < ChapterSecondsLeast) is { Label: { } shortOne } brief)
            checks.Add((false, $"The chapter \"{shortOne}\" is {brief.End - brief.Start:0.#} s: video sites show chapters only when each is at least {ChapterSecondsLeast:0} s."));
        else checks.Add((true, $"{chapters.Count} chapters, the first at 0:00, each at least {ChapterSecondsLeast:0} s."));

        int hashtags = (c.Tags ?? new List<string>()).Select(x => new string(x.Where(char.IsLetterOrDigit).ToArray())).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (hashtags > HashtagsMost) checks.Add((false, $"There are {hashtags} tags: only the first {HashtagsMost} become hashtags (video sites ignore every hashtag on a video with more)."));
        int tagLength = (c.Tags ?? new List<string>()).Sum(x => x.Trim().Length + (x.Contains(' ') ? 2 : 0)) + Math.Max(0, (c.Tags?.Count ?? 0) - 1);
        if (tagLength > TagsMost) checks.Add((false, $"The tags come to {tagLength} characters: video sites take {TagsMost} at most."));

        foreach (var l in c.Links ?? new List<VideoLink>())
            if (!Uri.TryCreate(l.Url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
                checks.Add((false, $"The link \"{l.Url}\" is not a full web address (https://…)."));

        var cards = CardTimes(c, t);
        var end = EndScreen(c, t);
        if (cards.Count > CardsMost) checks.Add((false, $"There are {cards.Count} cards: video sites show {CardsMost} at most."));
        foreach (var (at, text, _) in cards)
        {
            if (at < 0 || at > t.Duration) checks.Add((false, $"The card \"{text}\" at {Clock(at)} is outside the video ({Clock(t.Duration)})."));
            else if (end is { } e && at >= e.Start) checks.Add((false, $"The card \"{text}\" at {Clock(at)} falls in the end screen, where cards do not show."));
        }
        if (end is { } screen)
        {
            double length = screen.End - screen.Start;
            if (t.Duration < EndScreenVideoLeast) checks.Add((false, $"The video is {t.Duration:0} s: an end screen needs a video of at least {EndScreenVideoLeast:0} s."));
            else if (length < EndScreenLeast || length > EndScreenMost)
                checks.Add((false, $"The end screen lasts {length:0.#} s: video sites take {EndScreenLeast:0} to {EndScreenMost:0} s."));
            else if (t.Duration - screen.End > 0.05) checks.Add((false, "The end screen is not the last thing in the video."));
            else checks.Add((true, $"The end screen lasts {length:0.#} s at the end ({EndScreenLeast:0} to {EndScreenMost:0} s)."));
            var covered = OverEndLinks(t);
            checks.Add(covered.Count == 0 ? (true, "Nothing lies where the end screen's links go.") : (false, "The end screen's links would cover " + string.Join(", ", covered) + ". Move it to the top or the bottom."));
        }
        // Captions that go by faster than they can be read.
        if (t.NarrationSeconds.Count > 0)
        {
            var fast = CaptionFiles.TooFast(CaptionFiles.Cues(t, soundCues: false));
            checks.Add(fast.Count == 0
                ? (true, $"Every caption can be read in time (at most {CaptionFiles.MostCharactersPerSecond:0} characters a second, on screen for at least {CaptionFiles.LeastSeconds:0.0} s).")
                : (false, $"{fast.Count} caption{(fast.Count == 1 ? "" : "s")} may go by too fast to read; the first, at {Clock(fast[0].Cue.Start)} (\"{Short(fast[0].Cue.Text)}\"), {fast[0].Problem}. A slower pace or fewer words there will help."));
        }
        return checks;

        static string Short(string text) => text.Length <= 40 ? text : text[..37].TrimEnd() + "…";
    }

    /// <summary>Where the end screen's three links go, in shares of a wide frame: a video, the round one, a video.</summary>
    internal static readonly (string Name, double Left, double Top, double Right, double Bottom)[] EndLinks =
        { ("the left video", 0.085, 0.43, 0.385, 0.73), ("the round link", 0.435, 0.464, 0.565, 0.696), ("the right video", 0.615, 0.43, 0.915, 0.73) };

    /// <summary>What the closing card has where the end screen's links go: elements, pictures laid over it, and a presenter who is too large.</summary>
    internal static IReadOnlyList<string> OverEndLinks(CompositionTimeline t)
    {
        var scenes = t.Composition.Scenes;
        int at = scenes.FindLastIndex(s => s is { Kind: SceneKind.Card, Layout: CardLayout.EndScreen });
        var found = new List<string>();
        if (at < 0) return found;
        void Look(string what, double x, double y, double w, double h)
        {
            foreach (var (name, left, top, right, bottom) in EndLinks)
                if (x + w / 2 > left && x - w / 2 < right && y + h / 2 > top && y - h / 2 < bottom) { found.Add($"{what} (at {name})"); return; }
        }
        foreach (var e in Elements.Of(scenes[at]))
            if (e.Type is not (ElementType.Particles or ElementType.Adjust) && !e.Behind)
                Look(e.Id is { Length: > 0 } id ? $"\"{id}\"" : e.Text is { Length: > 0 } text ? $"\"{Shortened(text)}\"" : "the " + JsonName(e.Type), e.X ?? 0.5, e.Y ?? 0.5, e.Width ?? 0.08, e.Height ?? 0.08);
        foreach (var o in scenes[at].Overlays)
            if (o.Type == OverlayType.Image && o.X is <= 1 && o.Y is <= 1) Look("the picture laid over it", o.X.Value, o.Y.Value, o.Width ?? 0.2, o.Width ?? 0.2);
        // A presenter stands in a corner, as tall as "size" says: a large one reaches up to the links. A picture stands a little higher than the pen.
        if (t.Composition.Presenter is { OnCards: true } p && p.StandsIn(vertical: false) is Corner.BottomLeft or Corner.BottomRight && p.Size > (p.IsMascot ? 0.25 : 0.23) - Under(p)) found.Add("the presenter");
        return found;

        // How much higher it stands on a logo or a name in its corner.
        double Under(PresenterLayer p)
        {
            var (corner, brand) = (p.StandsIn(vertical: false), t.Composition.Brand);
            if (brand.Logo is { Length: > 0 } && brand.LogoCorner == corner) return 0.07;
            return brand.Watermark is { Length: > 0 } && brand.WatermarkCorner == corner ? 0.04 : 0;
        }

        static string Shortened(string text) => text.Length <= 30 ? text : text[..27].TrimEnd() + "…";
        static string JsonName(ElementType type) => System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(type.ToString()).Replace('-', ' ');
    }

    /// <summary>The words a viewer would search for: the tags; else the title's longer words.</summary>
    public static IReadOnlyList<string> KeyWords(VideoComposition c)
    {
        var tags = (c.Tags ?? new List<string>()).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        if (tags.Count > 0) return tags;
        return (c.PlainTitle ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray())).Where(w => w.Length >= 5)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
    }

    /// <summary>A file made with the video that a site is given: its name, what it is, its size in bytes and, for a picture, its width and height.</summary>
    public sealed record UploadFile(string Name, string Kind, long Bytes = 0, int Width = 0, int Height = 0);

    /// <summary>A thumbnail as video sites want it: 1280 × 720 or larger in the same shape, and at most 2 MB.</summary>
    public const int ThumbnailWidth = 1280;
    public const long ThumbnailBytesMost = 2_000_000;

    /// <summary>What to do when the video is put on a site, in order: each file to give it, and the settings to choose.</summary>
    internal static IEnumerable<string> Checklist(VideoComposition c, CompositionTimeline t, IReadOnlyList<UploadFile> files)
    {
        var (w, h) = c.Size;
        foreach (var f in files.Where(f => f.Kind == "video")) yield return $"[ ] The video: {f.Name} ({w} × {h}, {Clock(t.Duration)})";
        yield return "[ ] The title above, and the description (its file is named at the end of this sheet)";
        var thumbnails = files.Where(f => f.Kind == "thumbnail").ToList();
        if (thumbnails.Count == 0) yield return "[ ] A thumbnail: none was made. \"thumbnails\" makes up to three to compare";
        foreach (var f in thumbnails)
            yield return $"[ ] Thumbnail: {f.Name}, {f.Width} × {f.Height}, {Size(f.Bytes)}" +
                (f.Width < ThumbnailWidth || Math.Abs(f.Width / (double)Math.Max(1, f.Height) - 16 / 9.0) > 0.02 ? $". Video sites want {ThumbnailWidth} × 720 or larger in that shape"
                    : f.Bytes > ThumbnailBytesMost ? $". Video sites take up to {Size(ThumbnailBytesMost)}: use a smaller picture in it" : " (as video sites want it)");
        var captions = files.Where(f => f.Kind == "captions").ToList();
        if (captions.Count == 0 && t.NarrationSeconds.Count > 0) yield return "[ ] Captions: none were made";
        foreach (var f in captions) yield return $"[ ] Captions: {f.Name}";
        foreach (var f in files.Where(f => f.Kind == "sound")) yield return $"[ ] Another sound track: {f.Name}";
        yield return "[ ] The playlist, the language of the video, and its category (education, for a lesson)";
        yield return "[ ] The site's own questions: is it made for children, is anything in it paid for, does it show made-up scenes that look real";
        if (EndScreen(c, t) is not null) yield return "[ ] The end screen: a video, the round link and a video, over the frames of the closing card";
        if (CardTimes(c, t).Count > 0) yield return "[ ] The cards, at the times below";
        foreach (var f in files.Where(f => f.Kind == "translation")) yield return $"[ ] Under translations: the title and description in {f.Name}";
        foreach (var f in files.Where(f => f.Kind == "comment")) yield return $"[ ] After it is public: post {f.Name} as a comment, and pin it";

        static string Size(long bytes) => bytes >= 1_000_000 ? (bytes / 1e6).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : (bytes / 1e3).ToString("0", CultureInfo.InvariantCulture) + " KB";
    }

    /// <summary>The publishing sheet: the title, the checks, what to upload and set, the card and end-screen times, and the credits.</summary>
    public static string Sheet(VideoComposition c, CompositionTimeline t, string description, string descriptionFile, IReadOnlyList<UploadFile>? files = null)
    {
        var sb = new StringBuilder();
        string title = (c.PlainTitle ?? "").Trim();
        sb.Append("# Putting \"").Append(title.Length > 0 ? title : "the video").Append("\" on a video site\n\n");
        sb.Append("## Title (").Append(title.Length.ToString(CultureInfo.InvariantCulture)).Append(" characters)\n\n").Append(title).Append("\n\n");
        sb.Append("## Checks\n\n");
        foreach (var (ok, text) in Checks(c, t, description)) sb.Append(ok ? "- OK: " : "- To look at: ").Append(text).Append('\n');
        if (files is not null)
        {
            sb.Append("\n## Upload checklist\n\n");
            foreach (var line in Checklist(c, t, files)) sb.Append("- ").Append(line).Append('\n');
        }
        var choices = TitleIdeas.For(c, t);
        if (choices.Titles.Count > 0)
        {
            sb.Append("\n## Other titles to choose from\n\n");
            foreach (var other in choices.Titles) sb.Append("- ").Append(other).Append(" (").Append(other.Length.ToString(CultureInfo.InvariantCulture)).Append(")\n");
        }
        sb.Append("\n## Cards\n\n");
        var cards = CardTimes(c, t);
        if (cards.Count == 0) sb.Append("No cards. Add \"cards\" (a scene, the seconds into it, and what the card is for) to have their times here.\n");
        foreach (var (at, text, link) in cards) sb.Append(Clock(at)).Append("  ").Append(text).Append(link is { Length: > 0 } l ? " (" + l + ")" : "").Append('\n');
        sb.Append("\n## End screen\n\n");
        if (EndScreen(c, t) is { } e)
            sb.Append("From ").Append(Clock(e.Start)).Append(" to the end (").Append(Clock(e.End)).Append(", ")
              .Append((e.End - e.Start).ToString("0.#", CultureInfo.InvariantCulture))
              .Append(" s). Place the video site's end-screen links over the frames on the closing card: a video on the left, the round one in the middle, a video on the right.\n");
        else sb.Append("None. A closing card with \"layout\": \"end-screen\" leaves room for the video site's end-screen links.\n");
        sb.Append("\n## Credits\n\n");
        var credits = Credits(c);
        if (credits.Count == 0) sb.Append("Nothing to credit: everything in the video was made by ClickTrail or recorded by you. The text uses this computer's own fonts.\n");
        foreach (var line in credits) sb.Append("- ").Append(line).Append('\n');
        sb.Append("\nThe description to paste, with the chapters, links, credits and hashtags, is in ").Append(descriptionFile).Append(".\n");
        return sb.ToString();
    }

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes}:{t.Seconds:00}");
    }
}
