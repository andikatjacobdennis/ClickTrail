using System.Globalization;
using System.Text.Json;

namespace ClickTrail.Core.Video;

/// <summary>The shape of a video's frame.</summary>
public enum VideoShape { Wide, Square, Portrait, Vertical }

/// <summary>Frame shapes: which shape a size is, the size of a shape, and how text grows on the taller ones.</summary>
public static class VideoShapes
{
    /// <summary>The shape a frame of this size has: wide (16:9 and wider), square (1:1), portrait (4:5) or vertical (9:16).</summary>
    public static VideoShape Of(int width, int height)
    {
        double ratio = width / (double)Math.Max(1, height);
        return ratio >= 1.25 ? VideoShape.Wide : ratio >= 0.9 ? VideoShape.Square : ratio >= 0.7 ? VideoShape.Portrait : VideoShape.Vertical;
    }

    /// <summary>The frame size of a shape whose short side is <paramref name="shortSide"/> pixels (1080 unless given).</summary>
    public static (int Width, int Height) Size(VideoShape shape, int shortSide = 1080)
    {
        int Even(double v) => (int)Math.Round(v / 2) * 2;
        return shape switch
        {
            VideoShape.Square => (shortSide, shortSide),
            VideoShape.Portrait => (shortSide, Even(shortSide * 5 / 4.0)),
            VideoShape.Vertical => (shortSide, Even(shortSide * 16 / 9.0)),
            _ => (Even(shortSide * 16 / 9.0), shortSide),
        };
    }

    /// <summary>"wide", "square", "portrait" or "vertical" (or 16:9, 1:1, 4:5, 9:16); null when it is none of them.</summary>
    public static VideoShape? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "wide" or "16:9" or "landscape" => VideoShape.Wide,
        "square" or "1:1" => VideoShape.Square,
        "portrait" or "4:5" => VideoShape.Portrait,
        "vertical" or "9:16" or "upright" => VideoShape.Vertical,
        _ => null,
    };

    public static string Name(VideoShape shape) => shape switch
    {
        VideoShape.Square => "square (1:1)",
        VideoShape.Portrait => "portrait (4:5)",
        VideoShape.Vertical => "vertical (9:16)",
        _ => "wide (16:9)",
    };

    /// <summary>
    /// How much larger text, margins and the presenter are than on a wide video with the same short side. Square,
    /// portrait and vertical videos are watched on a phone held upright, about as wide as the phone: their text has to
    /// be larger to be read at that size.
    /// </summary>
    public static double TextScale(VideoShape shape) => shape == VideoShape.Wide ? 1 : 1.2;

    /// <summary>How much larger captions are again on those shapes: they are often watched without sound.</summary>
    public static double CaptionScale(VideoShape shape) => shape == VideoShape.Wide ? 1 : 1.15;
}

/// <summary>The video codec an MP4 is written with.</summary>
public enum VideoCodec { H264, Hevc }

/// <summary>
/// How the video is coded. Off unless given: H.264 at a bit rate set for sharp screen text (HEVC above 4K, where H.264
/// encoders stop).
/// </summary>
public sealed class EncodingLayer
{
    /// <summary>"h264" (plays everywhere) or "hevc" (about the same picture in a smaller file; needs the computer's HEVC encoder).</summary>
    public VideoCodec Codec { get; set; } = VideoCodec.H264;

    /// <summary>
    /// 1–100: code to this quality instead of a set bit rate. Each part of the video gets the bits it needs, so calm
    /// scenes take little room and busy ones stay sharp. Null: 90, which keeps text and still frames sharp and steady.
    /// </summary>
    public int? Quality { get; set; }

    /// <summary>
    /// "auto": the graphics card's own video encoder where there is one (the same picture in a smaller file), and the
    /// system's otherwise. "software": always the system's, for a graphics card whose videos show faults.
    /// </summary>
    public VideoEncoder Encoder { get; set; } = VideoEncoder.Auto;

    /// <summary>
    /// The most the video's file may take, in megabytes (0.5 or more), such as 25 for a mail. The video is made at its usual quality first; when that is
    /// too large, a few parts are tried at lower qualities and the picture is coded once more, each part as good as the room allows, never below
    /// quality 25. The result says what it came to. Null: as large as the quality needs.
    /// </summary>
    public double? Megabytes { get; set; }
}

public enum VideoEncoder { Auto, Software }

/// <summary>Ready-made settings for where a video is going.</summary>
public sealed record DeliveryPreset(string Id, string Name, VideoShape Shape, int ShortSide, VideoCodec Codec, int? Quality, string About)
{
    /// <summary>What it changes, for a preset that keeps the video's own size, shape and coding.</summary>
    public Func<VideoComposition, VideoComposition>? Change { get; init; }
}

public static class DeliveryPresets
{
    public static IReadOnlyList<DeliveryPreset> All { get; } = new[]
    {
        new DeliveryPreset("long", "Long video", VideoShape.Wide, 1080, VideoCodec.H264, null,
            "1920 × 1080, H.264: the usual long video for a video site."),
        new DeliveryPreset("short", "Vertical short", VideoShape.Vertical, 1080, VideoCodec.H264, null,
            "1080 × 1920 with large word-by-word captions, screens cut to the upright frame around each click, and text kept clear of the parts video sites cover."),
        new DeliveryPreset("square", "Square post", VideoShape.Square, 1080, VideoCodec.H264, null,
            "1080 × 1080 with larger captions, for posts in a feed (often watched without sound)."),
        new DeliveryPreset("portrait", "Portrait post", VideoShape.Portrait, 1080, VideoCodec.H264, null,
            "1080 × 1350 (4:5) with larger captions: the tallest shape most feeds show whole."),
        new DeliveryPreset("master", "4K master", VideoShape.Wide, 2160, VideoCodec.Hevc, 90,
            "3840 × 2160, HEVC coded to a high quality: a copy to keep and to make other versions from."),
        new DeliveryPreset("high-contrast", "High contrast", VideoShape.Wide, 0, VideoCodec.H264, null,
            "The same video on plain black (or white) with stronger colours and larger captions on a solid box, for viewers with low vision.") { Change = AccessCopies.HighContrast },
        new DeliveryPreset("slower", "Slower voice", VideoShape.Wide, 0, VideoCodec.H264, null,
            "The same video with every voice at 85% of its pace, for viewers who are learning the language.") { Change = AccessCopies.SlowerVoice },
        new DeliveryPreset("email", "For an e-mail", VideoShape.Wide, 0, VideoCodec.H264, null,
            "The same video, at most 720 pixels on its short side, in a file of at most 18 MB: what a mail of up to 25 MB can carry, because files grow by a third in a mail.") { Change = ForMail },
    };

    /// <summary>The most a file may take to go into a mail of 25 MB, the limit of many mail services: a file grows by a third in a mail.</summary>
    public const double MailMegabytes = 18;

    /// <summary>Changes a copy so that it can be sent by mail: a smaller picture that plays everywhere, in a small file.</summary>
    private static VideoComposition ForMail(VideoComposition c)
    {
        var (w, h) = c.Size;
        if (Math.Min(w, h) > 720)
        {
            double less = 720.0 / Math.Min(w, h);
            (c.Canvas.Width, c.Canvas.Height) = ((int)Math.Round(w * less / 2) * 2, (int)Math.Round(h * less / 2) * 2);
        }
        c.Encoding ??= new EncodingLayer();
        (c.Encoding.Codec, c.Encoding.Megabytes) = (VideoCodec.H264, Math.Min(MailMegabytes, c.Encoding.Megabytes ?? MailMegabytes));
        return c;
    }

    /// <summary>The presets in a choice such as "short" or "square+high-contrast", in order; null when one of them is not known.</summary>
    public static IReadOnlyList<DeliveryPreset>? Several(string? choice)
    {
        var parts = (choice ?? "").Split(new[] { '+', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = parts.Select(Find).OfType<DeliveryPreset>().ToList();
        return found.Count == 0 || found.Count < parts.Length ? null : found;
    }

    /// <summary>What the file of a version is called after the video's own name: "square-high-contrast".</summary>
    public static string FileTag(string choice) => Several(choice) is { } several ? string.Join("-", several.Select(p => p.Id)) : choice.Trim().ToLowerInvariant();

    public static DeliveryPreset? Find(string? id) =>
        id is null ? null : All.FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)
                                                    || string.Equals(p.Name, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A copy of the composition made for a destination: its size, shape, captions and coding.</summary>
    public static VideoComposition Apply(VideoComposition composition, DeliveryPreset preset)
    {
        if (preset.Change is { } change) return change(Copy(composition));
        var c = Reshape(composition, preset.Shape, preset.ShortSide);
        c.Encoding = new EncodingLayer
        {
            Codec = preset.Codec, Quality = preset.Quality ?? composition.Encoding?.Quality, Encoder = composition.Encoding?.Encoder ?? VideoEncoder.Auto,
            Megabytes = composition.Encoding?.Megabytes,
        };
        if (preset.Shape != VideoShape.Wide) c.Canvas.Captions = true;
        if (preset.Shape == VideoShape.Vertical) c.Canvas.CaptionWords = true;
        return c;
    }

    /// <summary>A copy of the composition in another shape (the same frame rate, look and scenes).</summary>
    public static VideoComposition Reshape(VideoComposition composition, VideoShape shape, int shortSide = 1080)
    {
        var c = Copy(composition);
        (c.Canvas.Width, c.Canvas.Height) = VideoShapes.Size(shape, shortSide);
        // A floating screen needs less room around it in a narrow frame.
        if (shape != VideoShape.Wide) c.Canvas.Padding = Math.Min(c.Canvas.Padding, 0.03);
        // An end screen is for wide videos on a video site; other shapes end on a plain closing card.
        if (shape != VideoShape.Wide)
            foreach (var s in c.Scenes)
                if (s.Kind == SceneKind.Card && s.Layout == CardLayout.EndScreen) s.Layout = null;
        return c;
    }

    /// <summary>A separate copy, so changing it leaves the original as it was.</summary>
    public static VideoComposition Copy(VideoComposition composition)
    {
        var copy = JsonSerializer.Deserialize<VideoComposition>(composition.ToJson(), VideoComposition.Json)
                   ?? throw new InvalidDataException("The composition could not be copied.");
        // What a file never holds is carried over too: a clip's cut and starting moment, its tag, and which scene of
        // the video it was (your recordings are found by that number).
        if (copy.Scenes.Count == composition.Scenes.Count)
            for (int i = 0; i < copy.Scenes.Count; i++)
            {
                var (from, to) = (composition.Scenes[i], copy.Scenes[i]);
                to.Number = from.Number;
                to.InFile = from.InFile;
                to.ActionFrom = from.ActionFrom;
                to.CutAt = from.CutAt;
                to.NoRecording = from.NoRecording;
                to.Label = from.Label;
            }
        return copy;
    }
}

/// <summary>Which part of a long video a short is cut from: a chapter, a run of scenes, or a stretch of time.</summary>
public sealed class ShortCut
{
    /// <summary>The chapter to use, by its name.</summary>
    public string? Chapter { get; set; }
    /// <summary>The first and last scene to use (counted from 1).</summary>
    public int? FirstScene { get; set; }
    public int? LastScene { get; set; }
    /// <summary>A stretch of the long video, in seconds: the scenes mostly inside it are used.</summary>
    public double? From { get; set; }
    public double? To { get; set; }
    /// <summary>The short's title; the long video's when not given.</summary>
    public string? Title { get; set; }
    /// <summary>A last card pointing to the long video; null for the usual one, "" for none.</summary>
    public string? Closing { get; set; }
}

/// <summary>Short vertical videos cut from a long one.</summary>
public static class Shorts
{
    /// <summary>The longest a vertical short usually can be on video sites (3 minutes).</summary>
    public const double MostSeconds = 180;

    /// <summary>A time as seconds ("80", "80.5"), minutes and seconds ("1:20") or hours too ("1:02:03"); null when it is none of these.</summary>
    public static double? Time(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length > 3) return null;
        double total = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0 || !double.IsFinite(n)) return null;
            total = total * 60 + n;
        }
        return total;
    }

    /// <summary>
    /// A vertical short made from part of a long video: the scenes of the moment chosen, in a 1080 × 1920 frame, with
    /// large word-by-word captions, each screen cut to the upright frame around what is clicked, and a closing card
    /// pointing to the long video. <paramref name="spoken"/> gives each scene's narration length in seconds (scenes
    /// left out are estimated from their words) for a cut by time. Notes say what to look at.
    /// </summary>
    public static VideoComposition Cut(VideoComposition composition, ShortCut cut, out List<string> notes,
        IReadOnlyDictionary<int, double>? spoken = null)
    {
        notes = new List<string>();
        if (composition.Scenes.Count == 0) throw new InvalidDataException("The video has no scenes to cut a short from.");
        var (first, last) = Pick(composition, cut, spoken);
        var c = DeliveryPresets.Apply(composition, DeliveryPresets.Find("short")!);
        // Each scene keeps its number in the long video, so your recording of it is still found.
        for (int i = 0; i < c.Scenes.Count; i++) c.Scenes[i].Number = composition.Scenes[i].Number ?? i + 1;
        // A hook and a recap belong to the long video: their scene numbers mean nothing in the short.
        c.ColdOpen = null;
        c.Recap = null;
        var timeline = new CompositionTimeline(composition, Seconds(composition, spoken));
        // The chapter the first scene sits in carries on into the short.
        string? chapter = timeline.ChapterAt(timeline.Starts[first] + 0.01) is { } at ? at.Label : null;
        // The long video's closing cards are left out, read from the original: the preset has already laid them out plainly.
        c.Scenes = Enumerable.Range(first, last - first + 1)
            .Where(i => composition.Scenes[i] is not { Kind: SceneKind.Card } s || !(s.Role is "outro" || s.Layout == CardLayout.EndScreen))
            .Select(i => c.Scenes[i])
            .ToList();
        if (c.Scenes.Count == 0) throw new InvalidDataException("The part chosen has only closing cards: choose scenes with something to show.");
        if (c.Scenes[0].Chapter is null && chapter is not null && c.Scenes[0].Kind != SceneKind.Card) c.Scenes[0].Chapter = chapter;
        // The short starts and ends with its own scenes: no voice comes in from a scene before or runs on past the end.
        c.Scenes[0].VoiceEarly = null;
        c.Scenes[^1].VoiceCarry = null;
        c.Title = cut.Title is { Length: > 0 } t ? t : composition.Title;
        string closing = cut.Closing ?? "Watch the full lesson";
        if (closing.Length > 0)
            c.Scenes.Add(new Scene
            {
                Kind = SceneKind.Card, Role = "outro", Title = closing, NoRecording = true,
                Subtitle = composition.Title is { Length: > 0 } whole && whole != c.Title ? whole : null, Seconds = 2.5,
            });
        double length = new CompositionTimeline(c, Seconds(c, null)).Duration;
        if (length > MostSeconds)
            notes.Add($"The short is about {Clock(length)} long: video sites take vertical shorts of up to {Clock(MostSeconds)}. Choose fewer scenes.");
        notes.Add($"Cut from scenes {first + 1}–{last + 1} of the long video (about {Clock(length)}).");
        return c;
    }

    private static (int First, int Last) Pick(VideoComposition c, ShortCut cut, IReadOnlyDictionary<int, double>? spoken)
    {
        int count = c.Scenes.Count;
        if (cut.Chapter is { Length: > 0 } name)
        {
            int first = c.Scenes.FindIndex(s => string.Equals(s.Chapter?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (first < 0)
                throw new InvalidDataException($"No chapter is called \"{name}\". The chapters are: "
                    + string.Join(", ", c.Scenes.Select(s => s.Chapter).OfType<string>().Distinct()) + ".");
            int last = first;
            while (last + 1 < count && c.Scenes[last + 1].Chapter is null) last++;
            return (first, last);
        }
        if (cut.FirstScene is not null || cut.LastScene is not null)
        {
            int first = (cut.FirstScene ?? 1) - 1, last = (cut.LastScene ?? count) - 1;
            if (first < 0 || last >= count || first > last)
                throw new InvalidDataException($"The scenes must be from 1 to {count}, the first no later than the last.");
            return (first, last);
        }
        if (cut.From is not null || cut.To is not null)
        {
            if (cut.From is double f && !double.IsFinite(f) || cut.To is double g && !double.IsFinite(g))
                throw new InvalidDataException("Give the start and end of the part as times in seconds.");
            // Times as the viewer sees them in the long video: after the hook a cold open puts first, and with the
            // recap card. Each scene of that video is traced back to the scene as written (the hook's clip and the
            // recap are not scenes of their own).
            var made = Restructure.Apply(c);
            bool moved = !ReferenceEquals(made, c);
            int Original(int i) => !moved ? i : made.Scenes[i].CutAt is null && made.Scenes[i].Number is int n ? n - 1 : -1;
            var heard = spoken is null ? null
                : Enumerable.Range(0, made.Scenes.Count).Where(i => Original(i) >= 0 && spoken.ContainsKey(Original(i))).ToDictionary(i => i, i => spoken[Original(i)]);
            var t = new CompositionTimeline(made, Seconds(made, heard));
            double from = Math.Max(0, cut.From ?? 0), to = Math.Min(t.Duration, cut.To ?? t.Duration);
            if (to <= from) throw new InvalidDataException("The end of the part must come after its start.");
            // The scenes whose middle lies in the stretch; the one the stretch starts in when none does.
            var all = Enumerable.Range(0, made.Scenes.Count).Where(i => Original(i) >= 0).ToList();
            var inside = all.Where(i => t.Starts[i] + t.Lengths[i] / 2 is var mid && mid >= from && mid <= to).Select(Original).ToList();
            if (inside.Count == 0) inside.Add(all.Where(i => t.Starts[i] <= from).Select(Original).DefaultIfEmpty(0).Last());
            return (inside.Min(), inside.Max());
        }
        throw new InvalidDataException("Say which part to cut: a chapter, the first and last scene, or a start and end time.");
    }

    /// <summary>Each scene's narration length: as measured where known, otherwise estimated from its words.</summary>
    internal static Dictionary<int, double> Seconds(VideoComposition c, IReadOnlyDictionary<int, double>? spoken)
    {
        var seconds = new Dictionary<int, double>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (spoken?.TryGetValue(i, out var s) == true) { seconds[i] = s; continue; }
            if (c.Scenes[i].Narration is not { Length: > 0 } words) continue;
            int count = VoiceMarks.Words(words).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            double pace = Math.Clamp(c.Scenes[i].Pace ?? c.Voice.Pace, 0.5, 2);
            seconds[i] = count / (2.5 * pace);
        }
        return seconds;
    }

    private static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalMinutes >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalMinutes} min {t.Seconds} s") : string.Create(CultureInfo.InvariantCulture, $"{t.Seconds} s");
    }
}
