using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class CanvasLayer
{
    /// <summary>
    /// Captions that are easy to read: a clear font, more space between letters, words and lines, whole phrases on a
    /// solid box, and never all in capitals, whatever the caption look says.
    /// </summary>
    public bool EasyCaptions { get; set; }
}

public sealed partial class VoiceLayer
{
    /// <summary>
    /// One more sound track with the narration read slower (0.6 to 0.95 of its pace; 0.85 suits viewers who are learning
    /// the language), at the same pitch. Scenes last long enough for it.
    /// </summary>
    public double? SlowTrack { get; set; }
    /// <summary>How fast your own recordings are played (0.6 to 1.5; 1 as they are), at the same pitch.</summary>
    public double? RecordingPace { get; set; }
}

public sealed partial class VideoComposition
{
    /// <summary>A signer's video, shown beside the picture: the picture is drawn a little smaller, so nothing is covered.</summary>
    public SignerLayer? Signer { get; set; }
    /// <summary>
    /// Other versions saved with the video, each made from this same composition: a delivery preset ("high-contrast",
    /// "slower", "short", …), or several joined with a plus ("square+high-contrast").
    /// </summary>
    public List<string>? Copies { get; set; }
}

public sealed partial class Scene
{
    /// <summary>The signer's clip for this scene alone; it starts with the scene.</summary>
    public string? Signer { get; set; }
}

/// <summary>The side of the picture a signer stands on.</summary>
public enum SignerSide { Right, Left }

/// <summary>A place on the frame, in whole pixels.</summary>
public readonly record struct FrameCell(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>A signer's video beside the picture: one clip for the whole video, a clip for each scene, or both.</summary>
public sealed class SignerLayer
{
    /// <summary>The signer's video, filmed along with the finished video (a scene's own "signer" is used in its place).</summary>
    public string? Clip { get; set; }
    /// <summary>When the clip starts, in seconds of the video.</summary>
    public double Start { get; set; }
    /// <summary>Where in the clip to begin, in seconds.</summary>
    public double From { get; set; }
    public SignerSide Side { get; set; } = SignerSide.Right;
    /// <summary>The signer's share of the frame (0.15 to 0.35): of its width in a wide video, of its height in the others.</summary>
    public double Size { get; set; } = 0.24;
    /// <summary>Fixes for the clip: "key" makes a green screen see-through, "auto" evens the light.</summary>
    public PictureFix? Fix { get; set; }
    /// <summary>A shaky, grainy or flickering clip put right: "steady clean", as "repair" of an image element.</summary>
    public ClipRepair? Repair { get; set; }

    /// <summary>The composition's signer, when any scene shows one; null otherwise.</summary>
    public static SignerLayer? Of(VideoComposition c) =>
        c.Signer is { } s && (s.Clip is { Length: > 0 } || c.Scenes.Any(x => x.Signer is { Length: > 0 })) ? s
        : c.Signer is null && c.Scenes.Any(x => x.Signer is { Length: > 0 }) ? new SignerLayer() : null;

    /// <summary>
    /// Where the picture and the signer go in a frame of a size: the picture keeps its shape, and the two never overlap
    /// (in a vertical video the signer stands above it, over the part of it that is always kept empty).
    /// </summary>
    /// <param name="shape">The clip's width over its height. It is never cut narrower than a square, so the hands stay in view.</param>
    public (FrameCell Picture, FrameCell Signer) Layout(int width, int height, double shape)
    {
        double share = Math.Clamp(Size, 0.15, 0.35);
        int margin = Math.Max(2, (int)Math.Round(Math.Min(width, height) * 0.025));
        shape = double.IsFinite(shape) && shape > 0 ? shape : 1;
        if (VideoShapes.Of(width, height) == VideoShape.Wide)
        {
            int column = Even(width * share), w = Even(width - column - margin * 3), h = Even(w * (double)height / width);
            int left = Side == SignerSide.Right ? margin : width - margin - w, top = (height - h) / 2;
            // A wide clip is cut to a square at most; a tall one may be as high as the picture.
            int tall = Math.Min(h, Even(column / Math.Min(1, shape)));
            return (new(left, top, w, h), new(Side == SignerSide.Right ? width - margin - column : margin, top + h - tall, column, tall));
        }
        double across = Math.Clamp(shape, 0.6, 4 / 3.0);
        if (VideoShapes.Of(width, height) == VideoShape.Vertical)
        {
            // Video sites cover the top and the bottom of a vertical video. The picture's own covered parts are lined up
            // with the frame's at the bottom, and the signer stands in the room this leaves at the top.
            int h = Even(height * (1 - share)), w = Even(h * (double)width / height), top = (int)Math.Round((height - h) * SafeAreas.VerticalBottom);
            int from = (int)Math.Round(height * SafeAreas.VerticalTop) + margin / 2, to = top + (int)Math.Round(h * SafeAreas.VerticalTop) - margin / 2;
            int tall = Even(to - from), wide = Math.Min(width - margin * 2, Even(tall * across));
            return (new((width - w) / 2, top, w, h), new((width - wide) / 2, from, wide, tall));
        }
        else
        {
            int strip = Even(height * share), h = Even(height - strip - margin * 3), w = Even(h * (double)width / height);
            int wide = Math.Min(width - margin * 2, Even(strip * across));
            return (new((width - w) / 2, margin, w, h), new(Side == SignerSide.Right ? (width + w) / 2 - wide : (width - w) / 2, height - margin - strip, wide, strip));
        }
    }

    private static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);
}

/// <summary>Versions of a video for viewers who see, hear or read it differently, each made from the same composition.</summary>
public static class AccessCopies
{
    /// <summary>The contrast text should have in the high-contrast copy (7 to 1: the stricter of the web's two rules).</summary>
    public const double Contrast = 7;
    /// <summary>The pace of the slower copy against the video's own.</summary>
    public const double Slower = 0.85;

    /// <summary>
    /// Changes a copy to high contrast: a plain black background (white, when the video's is light), an accent colour that
    /// stands out on it, larger captions of white on a black box, no glow, pattern, grain or shaded corners, and every
    /// colour pushed away from the middle grey.
    /// </summary>
    public static VideoComposition HighContrast(VideoComposition c)
    {
        bool light = FigureInks.Contrast(c.Canvas.Background, "#000000") > FigureInks.Contrast(c.Canvas.Background, "#FFFFFF");
        string paper = light ? "#FFFFFF" : "#000000", ink = light ? "#000000" : "#FFFFFF";
        var canvas = c.Canvas;
        (canvas.Background, canvas.Background2, canvas.Backdrop, canvas.Drift, canvas.TitleSweep, canvas.TitleColors) = (paper, null, Backdrop.Gradient, false, false, null);
        canvas.AccentGlow = 0;
        c.Brand.Accent = Clear(c.Brand.Accent, paper, ink);
        canvas.CaptionLook = new CaptionLook { Preset = CaptionPreset.Box, Color = "#FFFFFF", Background = "#000000", Highlight = Clear("#FFD400", "#000000", "#FFFFFF"), Capitals = false, Size = Math.Max(1.15, canvas.CaptionLook?.Size ?? 1) };
        c.Look = new LookLayer { Contrast = 0.8, Exposure = light ? 0 : 0.25 };
        PictureWork.Plain(c);
        foreach (var s in c.Scenes)
        {
            (s.Look, s.TitleSweep, s.TitleColors, s.AccentGlow) = (null, null, null, null);
            s.Elements?.RemoveAll(e => e.Type == ElementType.Adjust && e.Id is null && PixelEffects.Dresses(e.Effect));
        }
        return c;
    }

    /// <summary>The colour, brought nearer <paramref name="ink"/> until it stands out on <paramref name="paper"/>.</summary>
    public static string Clear(string? colour, string paper, string ink)
    {
        string from = colour is not null && Colour.Parse(colour) is not null ? colour : "#F5C23D";
        for (int k = 0; k < 20; k++)
        {
            string tried = FigureInks.Mix(from, ink, k / 20.0);
            if (FigureInks.Contrast(tried, paper) >= Contrast) return tried;
        }
        return ink;
    }

    /// <summary>Changes a copy so that every voice in it speaks slower, your own recordings too, at the same pitch.</summary>
    public static VideoComposition SlowerVoice(VideoComposition c)
    {
        static double? Less(double? pace) => pace is { } p ? Math.Max(0.5, Math.Round(p * Slower, 3)) : null;
        var (read, own) = (c.Voice.Pace, c.Voice.RecordingPace ?? 1);
        c.Voice.Pace = Less(c.Voice.Pace)!.Value;
        c.Voice.RecordingPace = Math.Max(0.6, Math.Round(own * Slower, 3));
        c.Voice.SlowTrack = null;
        foreach (var s in c.Speakers ?? new()) s.Pace = Less(s.Pace);
        foreach (var l in c.Languages ?? new()) l.Pace = Less(l.Pace);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            double longer = c.RecordingParts(i).Count > 0 ? own / c.Voice.RecordingPace.Value : (s.Pace ?? read) / (Less(s.Pace) ?? c.Voice.Pace);
            s.Pace = Less(s.Pace);
            // Times that are set for words are of the voice at its old pace. The voice of a recorded screen keeps its own.
            if (s.WordTimes is { } set && !Footages.Speaks(c, i)) s.WordTimes = set.Select(w => new WordTime { Word = w.Word, Occurrence = w.Occurrence, At = Math.Round(w.At * longer, 3) }).ToList();
        }
        return c;
    }

    /// <summary>What is wrong with the signer, the slower track and the copies.</summary>
    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Voice.SlowTrack is { } slow && !(slow is >= 0.6 and <= 0.95)) yield return "\"voice.slowTrack\" must be 0.6 to 0.95 (0.85 is a good start).";
        if (c.Voice.RecordingPace is { } own && !(own is >= 0.6 and <= 1.5)) yield return "\"voice.recordingPace\" must be 0.6 to 1.5.";
        if (c.Signer is { } signer)
        {
            if (!(signer.Size is >= 0.15 and <= 0.35)) yield return "\"signer.size\" must be 0.15 to 0.35.";
            if (!(signer.Start >= 0) || !(signer.From >= 0)) yield return "\"signer\": \"start\" and \"from\" are seconds from 0.";
            if (string.IsNullOrWhiteSpace(signer.Clip) && !c.Scenes.Any(s => s.Signer is { Length: > 0 })) yield return "\"signer\" needs a \"clip\", or scenes with a \"signer\" clip of their own.";
        }
        foreach (var copy in c.Copies ?? new())
            if (DeliveryPresets.Several(copy) is null) yield return $"\"copies\": \"{copy}\" is not a preset. Use {string.Join(", ", DeliveryPresets.All.Select(p => p.Id))}, or two joined with a plus.";
        foreach (var twice in (c.Copies ?? new()).GroupBy(DeliveryPresets.FileTag, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            yield return $"\"copies\": \"{twice.First()}\" is listed twice.";
    }

    /// <summary>Lists what is empty as nothing.</summary>
    internal static void Clean(VideoComposition c)
    {
        c.Copies?.RemoveAll(string.IsNullOrWhiteSpace);
        if (c.Copies is { Count: 0 }) c.Copies = null;
    }
}
