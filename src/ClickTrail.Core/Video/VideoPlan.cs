using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>An output frame size. Screenshots are fitted inside it with bars (letterboxing), never stretched.</summary>
public sealed record VideoResolution(string Name, int Width, int Height)
{
    public override string ToString() => $"{Name} ({Width} × {Height})";

    public static IReadOnlyList<VideoResolution> Presets { get; } = new[]
    {
        new VideoResolution("VGA", 640, 480),
        new VideoResolution("XGA", 1024, 768),
        new VideoResolution("WXGA", 1280, 800),
        new VideoResolution("SXGA", 1280, 1024),
        new VideoResolution("HD", 1280, 720),
        new VideoResolution("Full HD", 1920, 1080),
        new VideoResolution("QHD", 2560, 1440),
        new VideoResolution("4K UHD", 3840, 2160),
        new VideoResolution("8K UHD", 7680, 4320),
    };

    public static VideoResolution Find(string? name) =>
        Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Presets[5];
}

/// <summary>The kind of video made from the steps.</summary>
public enum VideoStyle { Simple, Tutorial }

/// <summary>How a video made from the steps looks.</summary>
public sealed record VideoOptions
{
    public string Resolution { get; init; } = "Full HD";
    public int FramesPerSecond { get; init; } = 30;
    /// <summary>How long each step is shown.</summary>
    public double SecondsPerStep { get; init; } = 3.0;
    /// <summary>Zoom towards the click, then back out.</summary>
    public bool ZoomToClick { get; init; } = true;
    /// <summary>The step's title in a bar along the bottom.</summary>
    public bool StepTitles { get; init; } = true;
    /// <summary>Keyboard shortcuts shown as a badge.</summary>
    public bool KeyOverlay { get; init; } = true;
    /// <summary>A ring that grows where the click was.</summary>
    public bool ClickRipple { get; init; } = true;
    /// <summary>Cross-fade between steps.</summary>
    public bool Fade { get; init; } = true;
    /// <summary>Steps without a screenshot (notes) are shown as a title card.</summary>
    public bool NoteCards { get; init; } = true;
    /// <summary>Also record a real video of the screen while steps are recorded.</summary>
    public bool RecordScreen { get; init; }
    /// <summary>Draw the mouse pointer in the screen video.</summary>
    public bool ShowCursorInVideo { get; init; } = true;
    /// <summary>A voice reads each step's text in videos made from the steps (spoken on this computer).</summary>
    public bool Narrate { get; init; }
    /// <summary>The voice to read with (its name as shown in Settings); null for the default voice.</summary>
    public string? Voice { get; init; }
    /// <summary>A soft click sound where each click happens.</summary>
    public bool ClickSounds { get; init; }
    /// <summary>Simple (the steps one after another) or tutorial (a presenter's video: title card, framed screen, pointer, narration, closing card).</summary>
    public VideoStyle Style { get; init; } = VideoStyle.Simple;
    /// <summary>The presenter persona of tutorial videos (its id); null for the default.</summary>
    public string? Persona { get; init; }
    /// <summary>The design of tutorial videos (a template id); null for the plain design.</summary>
    public string? Template { get; init; }
    /// <summary>Show ClickTrail's 3D presenter character in tutorial videos.</summary>
    public bool Presenter { get; init; }
    /// <summary>The pointer is kept beside the screen video instead of in its picture. Read and set through <see cref="Pointer"/>.</summary>
    public bool PointerApart { get; init; }
    /// <summary>How well the screen video and videos made from the steps are coded.</summary>
    public VideoQuality Quality { get; init; } = VideoQuality.Balanced;
    /// <summary>The most the file of a video made from the steps may take, in megabytes; null: as much as its quality needs.</summary>
    public double? Megabytes { get; init; }
    /// <summary>What is recorded beside the screen video: a microphone, the computer's sound, a camera.</summary>
    public VideoSources Sources { get; init; } = VideoSources.None;

    /// <summary>What happens to the pointer in the screen video. Kept as two settings, so files of older versions read as they were meant.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public VideoPointer Pointer
    {
        get => !ShowCursorInVideo ? VideoPointer.Hidden : PointerApart ? VideoPointer.Apart : VideoPointer.InPicture;
        init { ShowCursorInVideo = value != VideoPointer.Hidden; PointerApart = value == VideoPointer.Apart; }
    }

    public static IReadOnlyList<int> FrameRates { get; } = new[] { 15, 24, 30, 60 };
    public static VideoOptions Defaults { get; } = new();

    public IEnumerable<string> Validate()
    {
        if (!VideoResolution.Presets.Any(p => string.Equals(p.Name, Resolution, StringComparison.OrdinalIgnoreCase)))
            yield return T("Choose one of the video sizes.");
        if (!FrameRates.Contains(FramesPerSecond)) yield return T("The frame rate must be 15, 24, 30 or 60.");
        if (SecondsPerStep is < 1 or > 30) yield return T("Each step must be shown for 1 to 30 seconds.");
        if (!Enum.IsDefined(Quality)) yield return T("Choose one of the video qualities.");
        if (Megabytes is { } most && !(most is >= SizeLimit.Least and <= SizeLimit.Most)) yield return T($"The largest file must be {SizeLimit.Least} MB or more.");
        foreach (var problem in (Sources ?? VideoSources.None).Validate()) yield return problem;
    }
}

/// <summary>A rectangle in screenshot pixels, with fractions (the camera moves smoothly).</summary>
public readonly record struct ViewRect(double X, double Y, double Width, double Height)
{
    public static ViewRect Lerp(ViewRect a, ViewRect b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Width + (b.Width - a.Width) * t, a.Height + (b.Height - a.Height) * t);
}

/// <summary>One step's part of the video.</summary>
public sealed record VideoSegment(int StepNumber, int Index, double Start, double Duration, int ImageWidth, int ImageHeight,
    PixelPoint? Click, string Title, string? Keys, bool IsCard);

/// <summary>What one frame shows: the step (and the previous one while fading), the camera, and the overlays.</summary>
public sealed record FrameState(double Time, VideoSegment Segment, ViewRect Camera, VideoSegment? FadingFrom, ViewRect FadingFromCamera,
    double FadeIn, double Ripple, PixelPoint? RippleAt, double TitleOpacity);

/// <summary>
/// The timeline of a video made from the steps: each step is held for a while, the camera eases in towards the click
/// and back out, steps cross-fade, and overlays appear on cue. Pure arithmetic, so every frame can be tested.
/// </summary>
public sealed class VideoPlan
{
    public const double FadeSeconds = 0.4;
    public const double ZoomFactor = 1.8;

    public VideoPlan(IReadOnlyList<VideoSegment> segments, VideoOptions options)
    {
        Segments = segments;
        Options = options;
        Duration = segments.Count == 0 ? 0 : segments[^1].Start + segments[^1].Duration;
        FrameCount = (int)Math.Ceiling(Duration * options.FramesPerSecond);
    }

    public IReadOnlyList<VideoSegment> Segments { get; }
    public VideoOptions Options { get; }
    /// <summary>The language of the steps' titles; null for English.</summary>
    public string? Language { get; init; }
    public double Duration { get; }
    public int FrameCount { get; }

    /// <summary>The steps of a recording that appear in its video (left-out steps never do).</summary>
    /// <param name="imageSize">The pixel size of a step's screenshot, or null when it has none.</param>
    /// <param name="minimumSeconds">How long a step must at least last (so its narration fits), or null.</param>
    public static VideoPlan Build(RecordingSession session, VideoOptions options, Func<RecordedStep, (int Width, int Height)?> imageSize,
        Func<RecordedStep, double>? minimumSeconds = null)
    {
        var list = new List<VideoSegment>();
        double t = 0;
        foreach (var s in session.Steps.Where(s => !s.ExcludeFromExport))
        {
            var size = s.HasScreenshot ? imageSize(s) : null;
            bool card = size is null;
            if (card && !options.NoteCards) continue;
            var title = Text.StepText.Heading(s);
            double duration = card ? Math.Min(options.SecondsPerStep, 2.5) : options.SecondsPerStep;
            if (minimumSeconds is not null) duration = Math.Max(duration, minimumSeconds(s));
            var click = size is { } z ? Editing.ImageOps.ClickInImage(s, z.Width, z.Height) : null;
            list.Add(new VideoSegment(s.Number, list.Count, t, duration, size?.Width ?? 0, size?.Height ?? 0, click,
                title, s.Action == ActionKind.KeyPress ? s.KeyChord : null, card));
            t += duration;
        }
        return new VideoPlan(list, options) { Language = session.Language };
    }

    /// <summary>The state of frame <paramref name="frame"/> (0-based).</summary>
    public FrameState Frame(int frame)
    {
        if (Segments.Count == 0) throw new InvalidOperationException("The video has no steps.");
        double time = Math.Min(frame / (double)Options.FramesPerSecond, Math.Max(0, Duration - 1e-9));
        int i = Segments.Count - 1;
        for (int k = 0; k < Segments.Count; k++)
        {
            if (time < Segments[k].Start + Segments[k].Duration) { i = k; break; }
        }
        var seg = Segments[i];
        double local = time - seg.Start;
        var camera = Camera(seg, local);
        VideoSegment? from = null;
        ViewRect fromCamera = default;
        double fadeIn = 1;
        if (Options.Fade && i > 0 && local < FadeSeconds)
        {
            from = Segments[i - 1];
            fromCamera = Camera(from, from.Duration);
            fadeIn = Ease(local / FadeSeconds);
        }
        double ripple = 0;
        if (Options.ClickRipple && seg.Click is not null && !seg.IsCard)
        {
            // The ripple plays once the zoom has arrived: from 35% to 65% of the step.
            double r = (local / seg.Duration - 0.35) / 0.3;
            ripple = r is > 0 and < 1 ? r : 0;
        }
        double titleOpacity = Options.StepTitles ? Math.Clamp(local / 0.3, 0, 1) * Math.Clamp((seg.Duration - local) / 0.3, 0, 1) : 0;
        return new FrameState(time, seg, camera, from, fromCamera, fadeIn, ripple, seg.Click, titleOpacity);
    }

    /// <summary>
    /// The visible part of the screenshot: the whole image, easing to a 1.8× close view around the click between 15%
    /// and 40% of the step, holding, and easing back out over the last 25%.
    /// </summary>
    public ViewRect Camera(VideoSegment seg, double local)
    {
        var full = new ViewRect(0, 0, Math.Max(1, seg.ImageWidth), Math.Max(1, seg.ImageHeight));
        if (!Options.ZoomToClick || seg.Click is not { } c || seg.IsCard) return full;
        double w = full.Width / ZoomFactor, h = full.Height / ZoomFactor;
        var close = new ViewRect(Math.Clamp(c.X - w / 2, 0, full.Width - w), Math.Clamp(c.Y - h / 2, 0, full.Height - h), w, h);
        double p = seg.Duration <= 0 ? 0 : local / seg.Duration;
        double amount = p < 0.15 ? 0 : p < 0.4 ? Ease((p - 0.15) / 0.25) : p < 0.75 ? 1 : Ease(1 - (p - 0.75) / 0.25);
        return ViewRect.Lerp(full, close, amount);
    }

    /// <summary>Smooth start and stop (cubic ease in and out).</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    /// <summary>Where the image goes inside the frame: as large as possible, centred, same proportions.</summary>
    public static (double X, double Y, double Width, double Height) Letterbox(double contentWidth, double contentHeight, int frameWidth, int frameHeight)
    {
        double scale = Math.Min(frameWidth / contentWidth, frameHeight / contentHeight);
        double w = contentWidth * scale, h = contentHeight * scale;
        return ((frameWidth - w) / 2, (frameHeight - h) / 2, w, h);
    }
}

/// <summary>Chapters and captions next to a video, from the step titles.</summary>
public static partial class VideoText
{
    public static string Time(double seconds, bool vtt)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return vtt ? $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}"
                   : $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";
    }

    /// <summary>WebVTT chapters: one cue per step.</summary>
    public static string Chapters(VideoPlan plan)
    {
        var sb = new System.Text.StringBuilder("WEBVTT\n\n");
        foreach (var s in plan.Segments)
            sb.Append("Step ").Append(s.StepNumber).Append('\n').Append(Time(s.Start, true)).Append(" --> ").Append(Time(s.Start + s.Duration, true))
              .Append('\n').Append(Cue(s)).Append("\n\n");
        return sb.ToString();
    }

    /// <summary>SubRip captions with each step's title (for players that show captions).</summary>
    public static string Captions(VideoPlan plan)
    {
        var sb = new System.Text.StringBuilder();
        int n = 1;
        foreach (var s in plan.Segments)
            sb.Append(n++).Append('\n').Append(Time(s.Start, false)).Append(" --> ").Append(Time(s.Start + s.Duration, false))
              .Append('\n').Append(Cue(s)).Append("\n\n");
        return sb.ToString();
    }

    /// <summary>"0:00 Step 1 — Click Save" lines, the form video sites use for chapters in a description.</summary>
    public static string Timestamps(VideoPlan plan)
    {
        var sb = new System.Text.StringBuilder();
        var words = Text.LanguageWords.Of(plan.Language);
        foreach (var s in plan.Segments)
        {
            var t = TimeSpan.FromSeconds(s.Start);
            sb.Append(t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}")
              .Append(' ').Append(words.T($"Step {s.StepNumber} — {s.Title}")).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>What the voice says for a step: its title (shortcut names spelled out) and its first line of comment.</summary>
    public static string Narration(RecordedStep s)
    {
        var text = Text.StepText.Heading(s);
        if (s.Action == ActionKind.KeyPress && s.KeyChord is { Length: > 0 } && !s.DescriptionEdited && string.IsNullOrWhiteSpace(s.Heading)) text = Text.StepText.SaidKeys(s);
        if (s.Comment is { Length: > 0 } comment)
        {
            var line = comment.Trim().Split('\n')[0].Trim();
            // A comment step is its comment; other steps add their comment after the action.
            if (line.Length > 0) text = s.Action == ActionKind.Comment && !s.DescriptionEdited ? line : text + ". " + line;
        }
        return Text.UntrustedText.SingleLine(Marks().Replace(text, ""), 400) ?? "";
    }

    /// <summary>Quotation marks of any language, with the space that French has inside them.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"[“”„""]|«[\u00A0\u202F ]?|[\u00A0\u202F ]?»")]
    private static partial System.Text.RegularExpressions.Regex Marks();

    /// <summary>
    /// Text made easier to read aloud: symbols a voice stumbles on are spelled out ("C#" → "C sharp", "&lt;T&gt;" → "of T"),
    /// and Markdown marks are dropped.
    /// </summary>
    /// <summary>The same for narration in <paramref name="language"/>: in a language other than English, only emoji and Markdown marks are dropped.</summary>
    public static string ForSpeech(string text, string? language)
    {
        if (language is null || LanguageCodes.Same(language, "en")) return ForSpeech(text);
        var t = EmojiText.Strip(text).Replace("`", "").Replace("**", "").Replace("__", "");
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    }

    public static string ForSpeech(string text)
    {
        // Emoji are for the captions: a voice would read their names out ("floppy disk").
        var t = EmojiText.Strip(text).Replace("`", "").Replace("**", "").Replace("__", "");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<![A-Za-z])C#", "C sharp");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<![A-Za-z])F#", "F sharp");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<![A-Za-z])\.NET\b", "dot net");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<\s*([A-Z][A-Za-z]*)\s*,\s*([A-Z][A-Za-z]*)\s*>", " of $1 and $2");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<\s*([A-Z][A-Za-z]*)\s*>", " of $1");
        t = t.Replace("e.g.", "for example").Replace("i.e.", "that is").Replace("=>", " goes to ");
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>"Ctrl+Shift+Esc" → "Control Shift Escape" (so the voice does not say "plus" or spell abbreviations).</summary>
    public static string SpokenKeys(string chord) => string.Join(", then ", KeyStrokes.Groups(chord).Select(keys => string.Join(" ", keys.Select(k => k switch
        {
            "Ctrl" => "Control",
            "Esc" => "Escape",
            "Del" => "Delete",
            "Ins" => "Insert",
            "PgUp" => "Page Up",
            "PgDn" => "Page Down",
            "Win" => "Windows key",
            "Bksp" or "Backspace" => "Backspace",
            _ when k.StartsWith("Num ", StringComparison.Ordinal) && Text.KeyPrints.Sign(k[4..]) is { } sign => "Num " + sign,
            _ => Text.KeyPrints.Sign(k) ?? k,
        }))));

    private static string Cue(VideoSegment s) => (s.Title + (s.Keys is { Length: > 0 } k && !s.Title.Contains(k, StringComparison.Ordinal) ? " (" + k + ")" : ""))
        .Replace("-->", "->").Replace("\n", " ");
}
