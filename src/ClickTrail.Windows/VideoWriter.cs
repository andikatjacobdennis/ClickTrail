using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Makes a video from the steps: frames are drawn with WPF on one STA thread (screenshot, camera move, fade, title bar,
/// keys badge, click ripple) and encoded as MP4 with the encoder built into Windows, or as an animated GIF. MP4s can
/// have a sound track: each step's text read aloud by a voice on this computer, and click sounds.
/// </summary>
public sealed partial class VideoWriter : IVideoWriter, ICompositionWriter
{
    private readonly INarrator? _narrator;

    public IReadOnlyList<string> Voices => _narrator?.Voices ?? Array.Empty<string>();

    public void WriteThumbnail(Stream png, VideoComposition composition, string title, string? subtitle)
    {
        // The video's own design (layout, colours), at thumbnail size and without the progress bar.
        var canvas = System.Text.Json.JsonSerializer.Deserialize<CanvasLayer>(
            System.Text.Json.JsonSerializer.Serialize(composition.Canvas, VideoComposition.Json), VideoComposition.Json)!;
        (canvas.Width, canvas.Height, canvas.Fps, canvas.ProgressBar, canvas.Padding) = (1280, 720, 30, false, 0);
        var card = new VideoComposition
        {
            Canvas = canvas,
            Brand = composition.Brand,
            Scenes = { new Scene { Kind = SceneKind.Card, Title = title, Subtitle = subtitle, Seconds = 2 } },
        };
        var none = new Dictionary<int, string>();
        using var renderer = new CompositionRenderer(new CompositionTimeline(card), none, new Dictionary<int, PixelPoint?>(), poster: true);
        var pixels = renderer.RenderAsync(30).GetAwaiter().GetResult();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, PixelFormats.Bgra32, null, pixels, 1280 * 4)));
        encoder.Save(png);
    }

    public IReadOnlyList<ContentNote> CheckLook(CompositionTimeline timeline, CancellationToken ct)
    {
        var c = timeline.Composition;
        // Drawn without screenshots (a check has no recording), so the colours behind the text of a step scene are not known.
        using var renderer = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        return FootageNotes(timeline, renderer).Concat(LookCheck.Find(timeline, renderer, ct)
            .Where(p => !(p.Kind == "contrast" && c.Scenes[p.Scene].Kind == SceneKind.Step))
            .Select(p => new ContentNote(p.Scene, p.Kind, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Scene {p.Scene + 1} ({(int)(p.Time / 60)}:{(int)(p.Time % 60):00}): {p.Text}"), p.Time)))
            .ToList();
    }

    public IReadOnlyList<byte[]?> Stills(CompositionTimeline timeline, IReadOnlyList<double> times, int width, CancellationToken ct)
    {
        var (w, h) = timeline.Composition.Size;
        int fps = timeline.Composition.Canvas.Fps;
        using var renderer = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var made = new List<byte[]?>();
        foreach (var time in times)
        {
            ct.ThrowIfCancellationRequested();
            int frame = Math.Clamp((int)Math.Floor(time * fps), 0, Math.Max(0, timeline.FrameCount - 1));
            var pixels = renderer.RenderAsync(frame).GetAwaiter().GetResult();
            var full = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            double scale = Math.Min(1, width / (double)w);
            var small = new TransformedBitmap(full, new ScaleTransform(scale, scale));
            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(small));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            made.Add(ms.ToArray());
        }
        return made;
    }

    /// <summary>Pictures for the page of checks: the way each moving element takes, and each element of a scene alone.</summary>
    public IReadOnlyList<LayerPicture> LayerPictures(CompositionTimeline timeline, int most, int width, CancellationToken ct)
    {
        var made = new List<LayerPicture>();
        int fps = timeline.Composition.Canvas.Fps;
        using var renderer = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        byte[] Draw(double time)
        {
            var (w, h) = timeline.Composition.Size;
            var pixels = renderer.RenderAsync(Math.Clamp((int)Math.Floor(time * fps), 0, Math.Max(0, timeline.FrameCount - 1))).GetAwaiter().GetResult();
            double k = Math.Min(1, width / (double)w);
            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4), new ScaleTransform(k, k))));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        for (int i = 0; i < timeline.Composition.Scenes.Count && made.Count < most; i++)
        {
            if (timeline.Elements(i) is not { Items.Count: > 0 } plan) continue;
            double length = timeline.Lengths[i];
            for (int e = 0; e < plan.Items.Count && made.Count < most; e++)
            {
                ct.ThrowIfCancellationRequested();
                var p = plan.Items[e];
                if (p.Element.Moves?.Any(m => m.X is not null || m.Y is not null || m.Path is not null) != true && p.Element.Track is null && p.Element.With is null) continue;
                renderer.WayOf = (i, e);
                double end = Math.Min(length - 0.05, double.IsInfinity(p.End) ? Math.Max(p.Motion.End, p.Start + 0.5) : p.End - 0.05);
                made.Add(new LayerPicture(i, "way", CompositionRenderer.NameOf(p.Element), timeline.Starts[i] + timeline.SeenTime(i, end), Draw(timeline.Starts[i] + timeline.SeenTime(i, end))));
                renderer.WayOf = null;
            }
            if (plan.Items.Count < 2) continue;
            for (int e = 0; e < plan.Items.Count && made.Count < most; e++)
            {
                ct.ThrowIfCancellationRequested();
                var p = plan.Items[e];
                if (p.Element.Type == ElementType.Adjust) continue;
                double middle = Math.Min(length - 0.05, double.IsInfinity(p.End) ? Math.Max(p.Busy, p.Start + 0.6) : (p.Start + p.End) / 2);
                renderer.Alone = (i, e);
                made.Add(new LayerPicture(i, "layer", CompositionRenderer.NameOf(p.Element), timeline.Starts[i] + timeline.SeenTime(i, middle), Draw(timeline.Starts[i] + timeline.SeenTime(i, middle))));
                renderer.Alone = null;
            }
        }
        return made;
    }

    public (string? Accent, string Note) AccentOf(VideoComposition composition) => LogoColour.For(composition);

    public Func<string, IReadOnlyList<Misspelling>>? Spelling(string? language) => SystemSpelling.For(language);

    /// <summary>The thumbnails the composition asks for: big words beside the screen of the scene named, cropped round its click.</summary>
    public IReadOnlyList<byte[]> MakeThumbnails(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, List<string> notes)
    {
        var made = new List<byte[]>();
        CompositionTimeline? timeline = null;
        foreach (var spec in (composition.Thumbnails ?? new List<ThumbnailSpec>()).Take(3))
        {
            string? picture = spec.Image;
            PixelPoint? focus = null;
            List<Rect>? hidden = null;
            string? still = null;
            if (picture is null && spec.Scene is int n && n >= 1 && n <= composition.Scenes.Count)
            {
                var scene = composition.Scenes[n - 1];
                picture = scene.Kind == SceneKind.Step ? (scene.Step is int step && screenshots.TryGetValue(step, out var shot) ? shot : null) : scene.Image;
                if (scene.Kind == SceneKind.Footage) picture = still = FootageStill(timeline ??= new CompositionTimeline(composition), n - 1, out _);
                // Whatever the scene blurs at any moment stays blurred in its thumbnail, everywhere a moving blur goes.
                hidden = scene.Overlays.Where(o => o.Type is OverlayType.Blur or OverlayType.Cover && o.Width is > 0 && o.Height is > 0).SelectMany(o =>
                {
                    if (o.Moves is not { Count: > 0 } && o.Points is null) return new[] { o };
                    timeline ??= new CompositionTimeline(composition);
                    double length = timeline.Lengths[n - 1];
                    return Enumerable.Range(0, 61).Select(k => timeline.Moved(o, length * k / 60).Overlay);
                }).Where(o => o.Width is > 0 && o.Height is > 0).Select(o => new Rect(o.X ?? 0, o.Y ?? 0, o.Width!.Value, o.Height!.Value)).Distinct().ToList();
                if (picture is not null && ImageSize(picture) is { } size)
                {
                    PixelPoint? click = scene.Step is int s && session?.Steps.FirstOrDefault(x => x.Number == s) is { } recorded
                        ? Core.Editing.ImageOps.ClickInImage(recorded, size.Width, size.Height) : null;
                    timeline ??= new CompositionTimeline(composition);
                    focus = timeline.Focus(n - 1, new ViewRect(0, 0, size.Width, size.Height), click);
                }
            }
            string? note;
            try { made.Add(ThumbnailMaker.Make(composition, spec, picture, focus, out note, hidden)); }
            finally { if (still is not null) try { File.Delete(still); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
            if (note is not null) notes.Add($"Thumbnail {made.Count}: {note}");
        }
        return made;
    }

    public byte[]? CompareSheet(IReadOnlyList<byte[]> thumbnails) => thumbnails.Count == 0 ? null : ThumbnailMaker.CompareSheet(thumbnails);

    /// <summary>How long each scene's narration lasts, as it will be heard (your recordings, else the computer's voice).</summary>
    public IReadOnlyDictionary<int, double>? NarrationSeconds(VideoComposition composition, CancellationToken ct) =>
        Narrations(composition, null, null, ct).All.ToDictionary(n => n.Key, n => n.Value.Seconds);

    /// <summary>Your own recording of each scene that has one, its best takes joined, before any edit.</summary>
    public double? ClipSeconds(string path)
    {
        using var clips = new ClipFrames();
        return clips.Facts(path)?.Seconds;
    }

    public IReadOnlyDictionary<int, PcmAudio>? Recordings(VideoComposition composition, CancellationToken ct)
    {
        var found = new Dictionary<int, PcmAudio>();
        for (int i = 0; i < composition.Scenes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (composition.RecordingParts(i) is not { Count: > 0 } parts) continue;
            int number = composition.Scenes[i].Number ?? i + 1;
            try { found[i] = Retakes.Join(Retakes.Choose(parts, composition.Scenes[i].Narration, file => AudioFiles.ReadAsync(file, ct).GetAwaiter().GetResult(), number, null)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new ExportException(ExportError.WriteFailed, $"The recording for scene {number} could not be read ({ex.Message}).");
            }
        }
        return found;
    }

    /// <summary>
    /// The narration of every scene that has some: your own recording when a scene has one, otherwise the computer's
    /// voice at the scene's pace (kept, so asking again is quick). Where a recording stops dead in the middle of a
    /// sound, the moment before is faded so it does not click. <c>Recorded</c>: the scenes read from your recordings.
    /// </summary>
    /// <param name="takes">Is told which take was kept of each recording with more than one, for the render's notes.</param>
    /// <param name="maps">Gets, for each recording, which part of it each moment of the finished voice is.</param>
    /// <param name="room">Where the speech of a long video is laid down, so it does not all stay in memory.</param>
    private (Dictionary<int, PcmAudio> All, HashSet<int> Recorded) Narrations(VideoComposition composition, IProgress<int>? progress, List<string>? takes, CancellationToken ct, Dictionary<int, RecordingMap>? maps = null,
        SoundRoom? room = null)
    {
        var narrations = new Dictionary<int, PcmAudio>();
        for (int i = 0; i < composition.Scenes.Count; i++)
        {
            if (composition.RecordingParts(i) is not { Count: > 0 } parts) continue;
            int number = composition.Scenes[i].Number ?? i + 1;
            try
            {
                // One file, or a sentence a file: the best take of each, joined with a short natural gap.
                var kept = Retakes.Choose(parts, composition.Scenes[i].Narration, file => AudioFiles.ReadAsync(file, ct).GetAwaiter().GetResult(), number, takes);
                var (edited, map) = RecordingEdits.Apply(Retakes.Join(kept), composition.Scenes[i], composition.Voice);
                if (maps is not null) maps[i] = map.Paced(composition.Voice.RecordingPace ?? 1);
                narrations[i] = Rested(room, VoiceShaping.Paced(Cleaned(edited, composition.Voice).SoftCuts(), composition.Voice.RecordingPace ?? 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new ExportException(ExportError.WriteFailed, $"The recording for scene {number} could not be read ({ex.Message}).");
            }
        }
        FootageVoices(composition, narrations, ct, room);
        var recorded = narrations.Keys.ToHashSet();
        var toSpeak = Enumerable.Range(0, composition.Scenes.Count)
            .Where(i => !narrations.ContainsKey(i) && !string.IsNullOrWhiteSpace(composition.Scenes[i].Narration)).ToList();
        if (toSpeak.Count > 0)
        {
            if (_narrator is not { IsAvailable: true })
                throw new ExportException(ExportError.WriteFailed, "This computer has no voice to read the narration. Add a voice (Settings > Video), record the narration yourself, or remove it.");
            var voice = VoiceOf(composition, _narrator);
            var steps = progress as IRenderProgress;
            steps?.Begin("voice", "scenes", toSpeak.Count);
            int spoken = 0;
            foreach (var i in toSpeak)
            {
                ct.ThrowIfCancellationRequested();
                if (SpeakScene(composition, composition.Scenes[i], voice, _narrator, ct) is { Length: > 0 } speech) narrations[i] = Rested(room, speech);
                steps?.Report(++spoken);
            }
        }
        return (narrations, recorded);
    }

    private static PcmAudio Rested(SoundRoom? room, PcmAudio speech) => room?.Rest(speech) ?? speech;

    /// <summary>The voice that reads the video: the one it names, or its presenter's when this computer has it.</summary>
    private static string? VoiceOf(VideoComposition c, INarrator narrator) =>
        Named(c.Voice.Name, narrator, c.Language)
        // A video in another language is read by a voice that speaks it, when this computer has one.
        ?? (c.Language is { Length: > 0 } language && !LanguageCodes.Same(language, "en") ? narrator.VoicesFor(language).FirstOrDefault() : null)
        ?? (Personas.Find(c.Voice.Persona)?.Voice is { } preferred && narrator.Voices.Contains(preferred) ? preferred : null);

    /// <summary>The full name of a voice the video names ("Heart" is enough); null when this computer does not have it, and then a note says so.</summary>
    private static string? Named(string? name, INarrator narrator, string? language)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        // A narrator that does not list its voices gets the name as it is.
        return narrator.Voices is { Count: > 0 } voices ? VoiceNames.Find(name, voices, language is { Length: > 0 } ? narrator.VoicesFor(language) : null) : name;
    }

    /// <summary>A scene's narration read aloud. One spoken by one of the video's speakers is read in that speaker's voice and pace.</summary>
    /// <param name="slower">What the pace is multiplied by (0.85 for the slower track).</param>
    private static PcmAudio? SpeakScene(VideoComposition composition, Scene scene, string? voice, INarrator narrator, CancellationToken ct, double slower = 1)
    {
        var speaker = SpeakerOf(composition, scene);
        double pace = (scene.Pace ?? speaker?.Pace ?? composition.Voice.Pace) * slower;
        return Spoken(scene.Narration!, composition, composition.Language, scene.Language, Named(speaker?.Voice, narrator, composition.Language) ?? voice, pace, narrator, ct);
    }

    /// <summary>The narration once more, slower, for a sound track of its own: read again by the voice, and your own recordings slowed.</summary>
    private Dictionary<int, PcmAudio> SlowerNarration(VideoComposition composition, Dictionary<int, PcmAudio> narrations, IReadOnlySet<int> recorded, IProgress<int>? progress, CancellationToken ct, SoundRoom room)
    {
        var made = new Dictionary<int, PcmAudio>();
        if (composition.Voice.SlowTrack is not { } slower) return made;
        var voice = _narrator is { IsAvailable: true } ? VoiceOf(composition, _narrator) : null;
        var steps = progress as IRenderProgress;
        steps?.Begin("slower voice", "scenes", narrations.Count);
        foreach (var (i, said) in narrations.OrderBy(n => n.Key))
        {
            ct.ThrowIfCancellationRequested();
            // A voice recorded with a screen stays in step with its picture, so it is not slowed.
            if (Footages.Speaks(composition, i)) made[i] = said;
            else if (recorded.Contains(i)) made[i] = room.Rest(VoiceShaping.Paced(said, slower));
            else if (_narrator is { IsAvailable: true } && SpeakScene(composition, composition.Scenes[i], voice, _narrator, ct, slower) is { Length: > 0 } speech) made[i] = room.Rest(speech);
            steps?.Report(made.Count);
        }
        return made;
    }

    /// <summary>
    /// Words read by the computer's voice, with the marks written in them: the voice says the plain words, then the marked
    /// stretches are slowed, sped up, leaned on or softened where they are said.
    /// </summary>
    private static PcmAudio? Spoken(string words, VideoComposition composition, string? language, string? code, string? voice, double pace, INarrator narrator, CancellationToken ct)
    {
        var (text, marks) = VoiceMarks.Read(words, composition.Voice.CodePace ?? 1);
        var speech = composition.Voice.WithReading(SpeechCache.Speak(narrator, composition.Voice.ForSpeech(text, code, language), voice, pace, ct), words, code, language);
        if (speech is not { Samples.Length: > 0 } || marks.Count == 0) return speech;
        var times = SpeechTiming.Words(words, speech.Seconds, SpeechTiming.Voiced(speech));
        return VoiceShaping.Apply(speech, marks.Where(m => m.First < times.Count)
            .Select(m => (times[m.First].Start, times[Math.Min(times.Count, m.First + m.Words) - 1].End, m.Pace, m.Decibels)).ToList());
    }

    /// <summary>
    /// Speaks everything the video will say and keeps it, so the render that follows finds it ready. Does nothing for
    /// a narrator whose speech is not kept. Scenes read from your own recordings are left to the render.
    /// </summary>
    public void PrepareSpeech(VideoComposition composition, CancellationToken ct)
    {
        if (_narrator is not { IsAvailable: true } narrator || !SpeechCache.Keeps(narrator)) return;
        composition = Restructure.Apply(composition);
        var voice = VoiceOf(composition, narrator);
        for (int i = 0; i < composition.Scenes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var scene = composition.Scenes[i];
            if (!string.IsNullOrWhiteSpace(scene.Narration) && composition.RecordingParts(i).Count == 0 && !Footages.Speaks(composition, i))
            {
                SpeakScene(composition, scene, voice, narrator, ct);
                if (composition.Voice.SlowTrack is { } slower) SpeakScene(composition, scene, voice, narrator, ct, slower);
            }
        }
        var notes = new List<string>();
        OtherLanguages(composition, null, notes, ct);
        Descriptions(composition, notes, ct);
    }

    private static SpeakerLayer? SpeakerOf(VideoComposition c, Scene s) => s.Speaker is { Length: > 0 } name
        ? c.Speakers?.FirstOrDefault(x => string.Equals(x.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) : null;

    private static string? TranslationOf(Scene s, string code) =>
        s.Translations?.FirstOrDefault(t => string.Equals(t.Key, code, StringComparison.OrdinalIgnoreCase)).Value is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>
    /// The narration in each of the video's other languages, scene by scene, read by a voice on this computer that
    /// speaks it (the one the language names, else the first found). A language no voice here speaks, or scenes
    /// without its words, are noted and left quiet on its track.
    /// </summary>
    private List<(LanguageLayer Layer, Dictionary<int, PcmAudio> Speech)> OtherLanguages(VideoComposition composition, IProgress<int>? progress,
        List<string> notes, CancellationToken ct, SoundRoom? room = null)
    {
        var made = new List<(LanguageLayer, Dictionary<int, PcmAudio>)>();
        foreach (var layer in composition.Languages ?? new List<LanguageLayer>())
        {
            var speech = new Dictionary<int, PcmAudio>();
            var narrated = Enumerable.Range(0, composition.Scenes.Count).Where(i => !string.IsNullOrWhiteSpace(composition.Scenes[i].Narration)).ToList();
            var missing = narrated.Where(i => TranslationOf(composition.Scenes[i], layer.Code) is null).Select(i => i + 1).ToList();
            string? voice = _narrator is null ? null : VoiceNames.Find(layer.Voice, _narrator.Voices, _narrator.VoicesFor(layer.Code)) ?? _narrator.VoicesFor(layer.Code).FirstOrDefault();
            if (voice is null)
            {
                notes.Add($"No voice on this computer speaks {layer.DisplayName} ({layer.Code}), so its sound track was not made.");
                continue;
            }
            if (missing.Count > 0)
                notes.Add($"The {layer.DisplayName} sound track is quiet in scene{(missing.Count == 1 ? "" : "s")} {string.Join(", ", missing)}: {(missing.Count == 1 ? "it has" : "they have")} no \"{layer.Code}\" translation.");
            var steps = progress as IRenderProgress;
            steps?.Begin("voice " + layer.Code, "scenes", narrated.Count - missing.Count);
            int done = 0;
            foreach (var i in narrated)
            {
                ct.ThrowIfCancellationRequested();
                if (TranslationOf(composition.Scenes[i], layer.Code) is not { } words) continue;
                double pace = composition.Scenes[i].Pace ?? layer.Pace ?? composition.Voice.Pace;
                if (Spoken(words, composition, layer.Code, composition.Scenes[i].Language, voice, pace, _narrator!, ct) is { Length: > 0 } said)
                    speech[i] = Rested(room, said);
                steps?.Report(++done);
            }
            made.Add((layer, speech));
        }
        return made;
    }

    /// <summary>Each scene's description, read by the describer's voice (or the narration's), for the audio-description track.</summary>
    private Dictionary<int, PcmAudio> Descriptions(VideoComposition composition, List<string> notes, CancellationToken ct, SoundRoom? room = null)
    {
        var said = new Dictionary<int, PcmAudio>();
        var scenes = Enumerable.Range(0, composition.Scenes.Count).Where(i => !string.IsNullOrWhiteSpace(composition.Scenes[i].Description)).ToList();
        if (scenes.Count == 0) return said;
        if (_narrator is not { IsAvailable: true })
        {
            notes.Add("This computer has no voice to read the descriptions, so the audio-description track was not made.");
            return said;
        }
        var voice = Named(composition.Voice.Describer, _narrator, composition.Language) ?? VoiceOf(composition, _narrator);
        foreach (var i in scenes)
        {
            ct.ThrowIfCancellationRequested();
            if (SpeechCache.Speak(_narrator, VideoText.ForSpeech(composition.Scenes[i].Description!, composition.Language), voice, composition.Voice.Pace, ct) is { Length: > 0 } speech)
                said[i] = Rested(room, speech);
        }
        return said;
    }

    /// <summary>A sound track coded as AAC in an .m4a, in memory.</summary>
    private static byte[] Coded(SoundSamples sound, int channels, CancellationToken ct)
    {
        using var m4a = new MemoryStream();
        EncodeSoundAsync(m4a, sound, channels, ct).GetAwaiter().GetResult();
        return m4a.ToArray();
    }

    /// <summary>
    /// A composition made ready to draw: its scenes in order, its voice spoken, its sounds read and its scenes timed.
    /// </summary>
    private sealed record Ready(VideoComposition Composition, CompositionTimeline Timeline, LookBook? Looks,
        Dictionary<int, PcmAudio> Narrations, IReadOnlySet<int>? AsRecorded, Dictionary<int, double> Seconds,
        List<(LanguageLayer Layer, Dictionary<int, PcmAudio> Speech)> Languages, Dictionary<int, PcmAudio> Descriptions,
        Dictionary<string, PcmAudio> SoundFiles, PcmAudio? Music, Dictionary<int, PixelPoint?> Clicks, IReadOnlyDictionary<int, string> Screenshots) : IDisposable
    {
        private float[]? _speech;
        private readonly Lazy<float[]?> _levels = new(() =>
            Composition.Scenes.Any(s => Elements.Of(s).Any(e => e.Follow?.Any(f => f.Sound == "music") == true))
                ? CompositionSound.MusicLevels(Timeline, Music, Composition.Canvas.Fps, Timeline.FrameCount) : null);

        /// <summary>How loud the voice is at each frame.</summary>
        public float[] Speech => _speech ??= SpeechEnvelope(Timeline, Narrations);

        /// <summary>The narration once more, slower, for a sound track of its own.</summary>
        public Dictionary<int, PcmAudio> Slower { get; init; } = new();

        /// <summary>For each scene with your own recording: which part of it each moment of its voice is.</summary>
        public Dictionary<int, RecordingMap> Maps { get; init; } = new();

        /// <summary>The pictures of the clips it plays, read once for all the drawers.</summary>
        public ClipFrames Clips { get; init; } = new();

        /// <summary>Where the speech of a long video lies until it is mixed.</summary>
        public SoundRoom? Room { get; init; }

        /// <summary>A drawer for the video's frames.</summary>
        public CompositionRenderer Drawer() => new(Timeline, Screenshots, Clicks, speech: Speech, looks: Looks, music: _levels.Value) { Clips = Clips };

        /// <summary>Lets go of the clips (they open again if a drawer still asks for one) and of the speech.</summary>
        public void Dispose()
        {
            Clips.Dispose();
            Room?.Dispose();
        }
    }

    /// <summary>
    /// Makes a composition ready to draw (see <see cref="Ready"/>), adding what is worth knowing to
    /// <paramref name="extraNotes"/>. A picture that is missing or broken gets a placeholder and a sound that cannot be
    /// read is left out, each with a note naming its scene and file: one bad file does not stop a long render.
    /// </summary>
    private Ready Prepare(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, bool soundOnly,
        List<string> extraNotes, IProgress<int>? progress, CancellationToken ct, Func<VideoComposition, IReadOnlyDictionary<int, double>>? guess = null)
    {
        var room = new SoundRoom();
        try { return PrepareIn(room, composition, session, screenshots, soundOnly, extraNotes, progress, ct, guess); }
        catch
        {
            room.Dispose();
            throw;
        }
    }

    private Ready PrepareIn(SoundRoom room, VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, bool soundOnly,
        List<string> extraNotes, IProgress<int>? progress, CancellationToken ct, Func<VideoComposition, IReadOnlyDictionary<int, double>>? guess)
    {
        var problems = composition.Validate(session is null ? null : n => screenshots.ContainsKey(n)).ToList();
        if (problems.Count > 0)
            throw new ExportException(ExportError.WriteFailed, "The video composition has problems:\n• " + string.Join("\n• ", problems));
        // Files are named by the author's scene numbers, before a cold open or a recap card moves them along.
        var named = CompositionFiles.Of(composition);
        var clips = new ClipFrames();
        if (!soundOnly) extraNotes.AddRange(BrokenPictures(named, clips));
        // A cold open and a recap card become scenes of their own (each scene keeps its number for your recordings):
        // first, as everything after counts scenes by their place.
        try { composition = Restructure.Apply(composition, extraNotes); }
        catch (InvalidDataException ex) { throw new ExportException(ExportError.WriteFailed, ex.Message, ex); }
        // The looks are made ready once for every drawer, before the long work: a look file that cannot be used stops
        // the video here, not after the voice is made.
        LookBook? looks = null;
        if (!soundOnly)
        {
            try { looks = LookBook.Prepare(composition); }
            catch (InvalidDataException ex) { throw new ExportException(ExportError.WriteFailed, ex.Message, ex); }
        }

        var takes = new List<string>();
        // A quick look while editing: nothing is read, and the words are timed by a guess.
        bool quick = guess is not null;
        var maps = new Dictionary<int, RecordingMap>();
        var (narrations, recorded) = quick ? (new Dictionary<int, PcmAudio>(), new HashSet<int>()) : Narrations(composition, progress, takes, ct, maps, room);
        extraNotes.AddRange(takes.Distinct());
        if (!quick && _narrator is { IsAvailable: true }) extraNotes.AddRange(VoiceNames.Unknown(composition, _narrator.Voices).Select(n => n.Text));
        // The other languages and the descriptions are said first too: scenes last long enough for them as well.
        var languages = quick ? new() : OtherLanguages(composition, progress, extraNotes, ct, room);
        var descriptions = quick ? new() : Descriptions(composition, extraNotes, ct, room);
        var slower = quick ? new() : SlowerNarration(composition, narrations, recorded, progress, ct, room);
        var longest = new Dictionary<int, double>();
        foreach (var speech in languages.Select(l => l.Speech).Append(slower))
            foreach (var (i, audio) in speech) longest[i] = Math.Max(longest.GetValueOrDefault(i), audio.Seconds);
        var extra = new ExtraSpeech(longest.Count > 0 ? longest : null, descriptions.Count > 0 ? descriptions.ToDictionary(d => d.Key, d => d.Value.Seconds) : null);
        // Sounds placed by hand from files, read once each.
        var soundFiles = new Dictionary<string, PcmAudio>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in composition.Scenes.SelectMany(s => s.Sounds).Select(x => x.File).OfType<string>().Where(f => f.Length > 0).Concat(quick ? Array.Empty<string>() : FootageSounds(composition)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { soundFiles[file] = SoundRoom.InFile(AudioFiles.ReadAsync(file, ct).GetAwaiter().GetResult()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                extraNotes.Add($"{Wheres(named, file)}: the sound \"{Path.GetFileName(file)}\" {(File.Exists(file) ? $"could not be read ({ex.Message.TrimEnd('.')})" : "was not found")}, so it is left out.");
            }
        }
        // Clips that are heard as well as seen.
        foreach (var film in composition.Scenes.SelectMany(s => Elements.Of(s)).Where(e => e.Clip is { Length: > 0 } && e.Play is { Volume: > 0 }).Select(e => e.Clip!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (soundFiles.ContainsKey(film) || !File.Exists(film)) continue;
            try { soundFiles[film] = AudioFiles.ReadAsync(film, ct).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or COMException)
            {
                extraNotes.Add($"{Wheres(named, film)}: the clip \"{Path.GetFileName(film)}\" has no sound that can be read, so it plays without.");
            }
        }
        // With "loudness" off, recordings keep the level they were made at.
        // The voice recorded with a screen has been brought to one level as a whole.
        IReadOnlySet<int>? asRecorded = composition.Voice.Loudness ? recorded.Where(i => Footages.Speaks(composition, i)).ToHashSet() : recorded;
        var seconds = guess?.Invoke(composition).ToDictionary(n => n.Key, n => n.Value) ?? narrations.ToDictionary(n => n.Key, n => n.Value.Seconds);
        // The pointer's pace, and whether it carries on from one screen to the next, depend on the screens' sizes.
        var sizes = new Dictionary<string, (int Width, int Height)?>(StringComparer.OrdinalIgnoreCase);
        (int Width, int Height)? SizeOf(string? path) => path is null ? null
            : sizes.TryGetValue(path, out var known) ? known : sizes[path] = ImageSize(path);
        PcmAudio? music = null;
        if (composition.Music is { File.Length: > 0 } m)
        {
            try { music = PcmAudio.FromWav(File.ReadAllBytes(m.File)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                extraNotes.Add($"The music \"{Path.GetFileName(m.File)}\" {(File.Exists(m.File) ? $"could not be read ({ex.Message.TrimEnd('.')}; use a 16-bit WAV file)" : "was not found")}, so the video has none.");
            }
        }
        // Cuts on the beat of your own music: its beat is found from where it gets suddenly louder.
        (double Origin, double Seconds)? beat = null;
        if (composition.Canvas.CutsOnBeat && music is not null)
        {
            beat = Beats.Find(music);
            if (beat is null) extraNotes.Add("No steady beat was found in the music, so the cuts are where the scenes end.");
        }
        // Where the voice is heard in each narration: captions and subtitles follow it word by word.
        var voiced = narrations.ToDictionary(n => n.Key, n => SpeechTiming.Voiced(n.Value));
        var timeline = new CompositionTimeline(composition, seconds, i => composition.Scenes[i] switch
        {
            { Kind: SceneKind.Step, Step: { } n } => SizeOf(screenshots.TryGetValue(n, out var shot) ? shot : null),
            { Kind: SceneKind.Image, Image: { } image } => SizeOf(image),
            { Kind: SceneKind.Footage } film when Footages.RecordingOf(composition, film) is { } shown && clips.Facts(shown.Clip) is { } facts => (facts.Width, facts.Height),
            _ => null,
        }, voiced, extra, beat);
        var clicksAt = new Dictionary<int, PixelPoint?>();
        if (session is not null)
            foreach (var step in session.Steps)
                if (screenshots.TryGetValue(step.Number, out var shot) && ImageSize(shot) is { } size)
                    clicksAt[step.Number] = Core.Editing.ImageOps.ClickInImage(step, size.Width, size.Height);
        if (!soundOnly) extraNotes.AddRange(SignerNotes(composition, timeline, clips));
        if (!soundOnly && composition.Scenes.Any(s => s.Kind == SceneKind.Footage))
        {
            using var drawer = new CompositionRenderer(timeline, screenshots, clicksAt) { Clips = clips };
            extraNotes.AddRange(FootageNotes(timeline, drawer).Select(n => n.Text));
        }
        return new Ready(composition, timeline, looks, narrations, asRecorded, seconds, languages, descriptions, soundFiles, music, clicksAt, screenshots) { Clips = clips, Slower = slower, Maps = maps, Room = room };
    }

    /// <summary>Whether the signer's clips last as long as what they sign.</summary>
    private static IEnumerable<string> SignerNotes(VideoComposition c, CompositionTimeline t, ClipFrames clips)
    {
        if (SignerLayer.Of(c) is not { } signer) yield break;
        string Seconds(double s) => s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
        if (signer.Clip is { Length: > 0 } whole && clips.Facts(whole) is { Seconds: > 0 } facts)
        {
            double ends = signer.Start + facts.Seconds - signer.From;
            if (Math.Abs(ends - t.Duration) > 1.5)
                yield return $"The signer's video ends at {Seconds(ends)} and the video at {Seconds(t.Duration)}: check that the signing still goes with the words.";
        }
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Signer is { Length: > 0 } own && clips.Facts(own) is { Seconds: > 0 } clip && clip.Seconds > t.Lengths[i] + 0.5)
                yield return $"Scene {c.Scenes[i].Number ?? i + 1}: the signer's clip lasts {Seconds(clip.Seconds)} and the scene {Seconds(t.Lengths[i])}, so its end is not seen. Give the scene \"seconds\": {Math.Ceiling(clip.Seconds).ToString(System.Globalization.CultureInfo.InvariantCulture)}.";
    }

    /// <summary>A note for each picture or clip the composition names that is not there or cannot be read, naming its first scene and the others.</summary>
    private static IEnumerable<string> BrokenPictures(IReadOnlyList<NamedFile> named, ClipFrames clips)
    {
        foreach (var group in named.Where(f => f.Kind is NamedFileKind.Picture or NamedFileKind.Clip).GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (group.First().Kind == NamedFileKind.Clip ? clips.Facts(group.Key) is not null : CanShow(group.Key)) continue;
            bool there = File.Exists(group.Key), logo = group.All(f => f.What is "the logo" or "the camera's video" or "the picture of the empty room");
            yield return $"{Wheres(named, group.Key)}: {group.First().What} \"{Path.GetFileName(group.Key)}\" {(there ? "could not be read" : "was not found")}, so {(logo ? "it is left out" : "a placeholder stands in for it")}.";
        }
    }

    /// <summary>"Scene 4", or "Scene 4 (also in scenes 6 and 9)" for a file named more than once.</summary>
    private static string Wheres(IReadOnlyList<NamedFile> named, string path)
    {
        var at = named.Where(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (at.Count == 0) return "The video";
        var others = at.Skip(1).Select(f => f.Scene).OfType<int>().Where(s => s != at[0].Scene).Distinct().Select(s => (s + 1).ToString(CultureInfo.InvariantCulture)).ToList();
        return at[0].Where + (others.Count == 0 ? "" : others.Count == 1 ? $" (also in scene {others[0]})"
            : others.Count > 5 ? $" (also in {others.Count} other scenes)" : $" (also in scenes {string.Join(", ", others.SkipLast(1))} and {others[^1]})");
    }

    /// <summary>True when a picture can be drawn: it is there, and it opens.</summary>
    private static bool CanShow(string path)
    {
        // Light of a room or the sky, which 3D scenes read themselves.
        if (path.EndsWith(".hdr", StringComparison.OrdinalIgnoreCase)) return SolidSurroundings.Of(new SolidAround { File = path }, out _) is not null;
        if (!path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return ImageSize(path) is not null;
        try { return File.Exists(path) && ThumbnailMaker.OnSta(() => SvgPicture.Load(path, 16) is not null); }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or InvalidDataException) { return false; }
    }

    /// <summary>Renders a composed video: voice-over first (scenes last until it is said), then frames layer by layer.</summary>
    public ComposedVideo WriteComposition(Stream destination, VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, bool soundOnly, IProgress<int>? progress, CancellationToken ct, string? watch = null) =>
        Compose(destination, composition, session, screenshots, soundOnly, coded: false, progress, ct, watch);

    public ComposedVideo WriteCodedSound(Stream destination, VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, IProgress<int>? progress, CancellationToken ct) =>
        Compose(destination, composition, session, screenshots, soundOnly: true, coded: true, progress, ct, null);

    private ComposedVideo Compose(Stream destination, VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, bool soundOnly, bool coded, IProgress<int>? progress, CancellationToken ct, string? watch)
    {
        var kept = new SoundsKept();
        try { return Compose(kept, destination, composition, session, screenshots, soundOnly, coded, progress, ct, watch) with { Kept = kept }; }
        catch
        {
            kept.Dispose();
            throw;
        }
    }

    private ComposedVideo Compose(SoundsKept kept, Stream destination, VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, bool soundOnly, bool coded, IProgress<int>? progress, CancellationToken ct, string? watch)
    {
        var extraNotes = new List<string>();
        using var ready = Prepare(composition, session, screenshots, soundOnly, extraNotes, progress, ct);
        composition = ready.Composition;
        var (timeline, looks, narrations, asRecorded, seconds) = (ready.Timeline, ready.Looks, ready.Narrations, ready.AsRecorded, ready.Seconds);
        var (languages, descriptions, soundFiles, music) = (ready.Languages, ready.Descriptions, ready.SoundFiles, ready.Music);
        // Music in a style is made by the mix itself, to the video's length.
        // The sound of a long video takes a while to mix and to code: it is a step of its own then.
        // A file that must not become larger than asked: its sound tracks share out their part of it.
        var megabytes = composition.Encoding?.Megabytes;
        int tracks = soundOnly ? 1 : 1 + languages.Count(l => l.Speech.Count > 0) + (ready.Slower.Count > 0 ? 1 : 0) + (descriptions.Count > 0 ? 1 : 0);
        if (megabytes is not null) kept.Rate = sides => SizeLimit.SoundRate(megabytes, timeline.Duration, tracks, sides, soundOnly ? 0.95 : 1 / 3.0);
        if (!soundOnly && SizeLimit.Problem(composition, timeline.Duration) is { } narrow) (progress as IRenderProgress)?.Note(narrow);
        bool longSound = timeline.Duration >= SoundRoom.LongSeconds;
        if (longSound) (progress as IRenderProgress)?.Begin("sound", "minutes", (int)Math.Ceiling(timeline.Duration / 60));
        Action<double>? soundCoded = longSound ? s => progress?.Report((int)(s / 60)) : null;
        // Every sound counts: voice, music, clicks, typing keys, a countdown's ticks and the sound effects. A video with
        // none of them gets no sound track at all.
        var mixed = kept.Keep(CompositionSound.MixAll(timeline, narrations, music, asRecorded, soundFiles, ct: ct));
        var sound = mixed.Mix.Silent ? null : mixed.Mix;
        int channels = mixed.Channels;
        string? loudness = sound is null ? null : LoudnessMeter.Report(sound, SoundTrack.SampleRate, channels, timeline.ChapterList(), composition.PlainTitle, ct);
        if (loudness is not null && mixed.Stereo is { } sides)
        {
            loudness = loudness.TrimEnd() + Environment.NewLine + sides.Text + Environment.NewLine;
            if (!sides.Fine) extraNotes.Add(sides.Text);
        }
        if (loudness is not null && mixed.OnBeat is { } cuts)
        {
            string said = string.Create(CultureInfo.InvariantCulture, $"Cuts on the beat: {cuts.On} of {cuts.Of} have a low drum within 0.05 s in the finished sound ({cuts.Off * 1000:0} ms off in the middle of them all).");
            loudness = loudness.TrimEnd() + Environment.NewLine + said + Environment.NewLine;
            if (cuts.On < cuts.Of * 0.7) extraNotes.Add(said + " If the cuts look late or early, turn \"canvas.cutsOnBeat\" off.");
        }
        var stems = mixed.Voice is null ? null : new[] { new SoundStem("voice", mixed.Voice, 1), new SoundStem("music", mixed.Music!, 1), new SoundStem("effects", mixed.Effects!, channels) };
        if (soundOnly)
        {
            if (sound is null) throw new ExportException(ExportError.WriteFailed, "The sound track is empty: the composition has no narration, music, clicks, typing or sound effects.");
            var clean = CleanEnd(sound, SoundTrack.SampleRate, channels: channels);
            if (coded)
            {
                using var file = File.OpenRead(kept.Code(clean, channels, ct, soundCoded));
                file.CopyTo(destination);
            }
            else PcmAudio.WriteWav(destination, clean.Span, SoundTrack.SampleRate, channels, timeline.ChapterList().Select(c => (c.Start, c.Label)).ToList());
            progress?.Report(timeline.FrameCount);
            return new ComposedVideo(timeline, seconds, loudness, stems, SoundSeconds: clean.Length / (double)channels / SoundTrack.SampleRate, Note: extraNotes.Count > 0 ? string.Join(" ", extraNotes) : null);
        }
        double? soundSeconds = sound is null ? null : sound.Length / (double)channels / SoundTrack.SampleRate;
        // Coded once, before the pictures: from here on the sound takes no memory (unless its parts are wanted).
        string? soundFile = sound is null ? null : kept.Code(sound, channels, ct, soundCoded);
        sound = null;
        if (stems is null) kept.LetGo(mixed);
        mixed = null!;

        // The other sound tracks: the same music and sounds under each language's narration, and the narration with
        // the descriptions said in its pauses. Each is coded on its own, to go in the video beside the main sound.
        var extras = new List<ExtraSound>();
        foreach (var (layer, speech) in languages)
        {
            if (speech.Count == 0) continue;
            ct.ThrowIfCancellationRequested();
            using var mix = CompositionSound.MixAll(timeline, speech, music, null, soundFiles, stems: false, ct: ct);
            var cues = CaptionFiles.CuesFor(timeline, i => TranslationOf(composition.Scenes[i], layer.Code), speech.ToDictionary(s => s.Key, s => s.Value.Seconds),
                speech.ToDictionary(s => s.Key, s => SpeechTiming.Voiced(s.Value)));
            extras.Add(new ExtraSound(layer.Code, layer.DisplayName, ExtraSoundKind.Language, kept.Code(mix.Mix, mix.Channels, ct), cues));
        }
        if (ready.Slower.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            using var mix = CompositionSound.MixAll(timeline, ready.Slower, music, asRecorded, soundFiles, stems: false, ct: ct);
            var cues = CaptionFiles.CuesFor(timeline, i => composition.Scenes[i].Narration, ready.Slower.ToDictionary(s => s.Key, s => s.Value.Seconds),
                ready.Slower.ToDictionary(s => s.Key, s => SpeechTiming.Voiced(s.Value)));
            string spoken = new LanguageLayer { Code = composition.Language ?? "en" }.DisplayName;
            extras.Add(new ExtraSound(composition.Language ?? "en", spoken + " (slower)", ExtraSoundKind.Slower, kept.Code(mix.Mix, mix.Channels, ct), cues));
        }
        if (descriptions.Count > 0)
        {
            using var mix = CompositionSound.MixAll(timeline, narrations, music, asRecorded, soundFiles, stems: false, descriptions: descriptions, ct: ct);
            extras.Add(new ExtraSound(composition.Language ?? "en", "Audio description", ExtraSoundKind.Description, kept.Code(mix.Mix, mix.Channels, ct)));
        }

        if (composition.Canvas.Transparent)
            extraNotes.Add("An MP4 cannot be see-through, so its background is black: \"ClickTrail video frames\" saves the frames as clear pictures.");
        // The space it will need, before the long work: a note when it may run out, and a stop when it surely would.
        string? destinationFile = (destination as FileStream)?.Name;
        if (DiskRoom.Check(composition.Size.Width, composition.Size.Height, composition.Canvas.Fps, timeline.Duration, CacheFolder ?? Path.GetTempPath(), destinationFile, FreeSpace) is { } tight)
        {
            if (tight.Stop) throw new ExportException(ExportError.DiskFull, tight.Text);
            extraNotes.Add(tight.Text);
            (progress as IRenderProgress)?.Note(tight.Text);
        }
        // Several drawers share out the frames in short runs and work ahead of the encoder. Inside a run, a frame that
        // repeats the one before is copied, not drawn again. The video is made in pieces of a few seconds: pieces made
        // before (in an earlier render, or before a crash) are used again rather than drawn.
        double reused;
        int piecesMade;
        var drawing = new (double Seconds, int Frames)[composition.Scenes.Count];
        EncodingLayer? coding;
        string? codingNote;
        bool twice = false;
        // What is left for the picture once the sound tracks and the details are in.
        long? pictureRoom = megabytes is not { } most ? null
            : (long)(most * SizeLimit.Megabyte) - SizeLimit.Details(composition) - extras.Select(x => x.File).Append(soundFile).OfType<string>().Sum(f => new FileInfo(f).Length);
        {
            var cache = CacheFolder;
            var render = cache is null ? null : RenderFingerprint.Of(composition, screenshots, narrations, timeline.FrameCount);
            (coding, codingNote) = Coding(composition);
            while (true)
            {
                using var drawers = new FrameWorkers(FrameWorkers.For(composition.Size.Width, composition.Size.Height, Drawers), ready.Drawer);
                (progress as IRenderProgress)?.Begin("frames", "frames", timeline.FrameCount);
                var pieces = new VideoPieces(drawers, composition.Canvas.Fps, timeline.FrameCount, cache, render, progress, coding, timeline.PieceCuts())
                {
                    LowRoom = () => DiskRoom.Low(new[] { cache ?? Path.GetTempPath(), destinationFile }, FreeSpace),
                    Room = pictureRoom,
                };
                try
                {
                    pieces.WriteAsync(destination, soundFile, watch, ct).GetAwaiter().GetResult();
                    reused = pieces.ReusedSeconds;
                    piecesMade = pieces.Pieces;
                    if (pieces.Fitted is { } fitted) extraNotes.Add(SizeLimit.Quality(megabytes!.Value, fitted.Usual, fitted.Least, fitted.Most, fitted.Fits));
                    drawers.AddSceneTimes(drawing);
                    break;
                }
                catch (Mp4MismatchException) when (!twice)
                {
                    // Pieces kept from before were coded differently and have been let go (or the encoder was changed for
                    // another on the way): made again whole, keeping nothing.
                    (cache, render, twice) = (null, null, true);
                }
            }
        }
        // A check render: where the text crosses the safe-area guides.
        string? safe = null;
        if (composition.Canvas.SafeAreas)
        {
            using var checker = ready.Drawer();
            safe = SafeAreaCheck.Report(timeline, checker);
        }
        if (DrawingReport.Note(drawing) is { } slow) extraNotes.Add(slow);
        if (SolidPainter.Note is { } solid && composition.Scenes.Any(s => s.Solid is not null)) extraNotes.Add(solid);
        if (OwnShaders.Note is { } shaders && CompositionFiles.Of(composition).Any(f => f.Kind == NamedFileKind.Shader)) extraNotes.Add(shaders);
        var note = string.Join(" ", new[] { codingNote }.Concat(extraNotes).OfType<string>());
        byte[]? contact = null;
        if (composition.ContactSheet)
        {
            using var drawer = ready.Drawer();
            contact = ContactSheet.Make(timeline, f => drawer.RenderAsync(f).GetAwaiter().GetResult(), ct);
        }
        // A video joined from several pieces is looked at once more when it is whole: a frame of each chapter, as drawn.
        string? Look(string file, CancellationToken stop)
        {
            if (piecesMade < 2) return null;
            try
            {
                using var drawer = ready.Drawer();
                return VideoFrames.Problem(file, timeline, f => drawer.RenderAsync(f).GetAwaiter().GetResult(), stop);
            }
            finally { ready.Dispose(); }   // this is after the render: the clips it opened again are let go
        }
        var top = new HashSet<int>();
        // Where the picture shows each scene's captions, so the caption files put them in the same place.
        if (composition.Canvas.Captions && composition.Scenes.Any(s => (s.CaptionPlace ?? composition.Canvas.CaptionPlace) != CaptionPlace.Bottom))
        {
            using var placer = ready.Drawer();
            for (int i = 0; i < composition.Scenes.Count; i++) if (placer.CaptionOnTop(i)) top.Add(i);
        }
        return new ComposedVideo(timeline, seconds, loudness, stems, safe, soundSeconds, reused, note.Length > 0 ? note : null, extras, top, contact, Look);
    }

    /// <summary>The space free on a path's drive (null: not known); tests give their own.</summary>
    internal Func<string, long?> FreeSpace { get; init; } = DiskRoom.Free;

    public byte[]? MakeContactSheet(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots,
        List<string> notes, IProgress<int>? progress, CancellationToken ct)
    {
        using var ready = PrepareQuietly(composition, session, screenshots, notes, progress, ct).Ready;
        using var drawer = ready.Drawer();
        return ContactSheet.Make(ready.Timeline, f => drawer.RenderAsync(f).GetAwaiter().GetResult(), ct);
    }

    public byte[]? MakeEffectSheet(IProgress<int>? progress, CancellationToken ct) => EffectSheet.Make(progress, ct);

    public byte[]? SmallPicture(byte[] picture, int maxWidth) => ImageResizer.Jpeg(picture, maxWidth, 82);

    public bool ReviewCopy(string mp4, string copy, int width, int height, int fps, CancellationToken ct) =>
        VideoFrames.ReviewCopyAsync(mp4, copy, width, height, fps, ct).GetAwaiter().GetResult();

    /// <summary>Saves frames as numbered PNGs ("frame-000120.png", numbered from the start of the video), with a clear background where the canvas has one.</summary>
    public int WriteFrames(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, string folder,
        double? from, double? to, int every, List<string> notes, IProgress<int>? progress, CancellationToken ct)
    {
        using var ready = Prepare(composition, session, screenshots, soundOnly: false, notes, progress, ct);
        var (w, h) = ready.Composition.Size;
        int fps = ready.Composition.Canvas.Fps, last = ready.Timeline.FrameCount - 1;
        int first = Math.Clamp((int)Math.Round((from ?? 0) * fps), 0, last), end = Math.Clamp((int)Math.Round((to ?? double.MaxValue / 1000) * fps), first, last);
        var frames = Enumerable.Range(first, end - first + 1).Where(f => (f - first) % Math.Max(1, every) == 0).ToList();
        Directory.CreateDirectory(folder);
        using var drawers = new FrameWorkers(FrameWorkers.For(w, h, Drawers), ready.Drawer);
        (progress as IRenderProgress)?.Begin("frames", "frames", frames.Count);
        int saved = 0;
        // A few at a time, in order: each drawer draws ahead while the pictures before are saved.
        foreach (var group in frames.Chunk(FrameWorkers.Run * drawers.Count))
        {
            var drawn = group.Select(f => (Frame: f, Pixels: drawers.RenderAsync(f))).ToList();
            foreach (var (frame, pixels) in drawn)
            {
                ct.ThrowIfCancellationRequested();
                if (saved % 50 == 0 && DiskRoom.Low(new[] { folder }, FreeSpace) is { } low) throw new ExportException(ExportError.DiskFull, low);
                var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels.GetAwaiter().GetResult(), w * 4);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(ready.Composition.Canvas.Transparent ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)));
                using var fs = new FileStream(Path.Combine(folder, "frame-" + frame.ToString("D6", CultureInfo.InvariantCulture) + ".png"), FileMode.Create, FileAccess.Write, FileShare.None);
                encoder.Save(fs);
                saved++;
                progress?.Report(saved);
            }
        }
        return saved;
    }

    /// <summary>Your own recording with the clean-up the composition asks for (each off unless asked for): fewer breaths and clicks, and the noise gate.</summary>
    internal static PcmAudio Cleaned(PcmAudio recording, VoiceLayer voice)
    {
        if (!voice.QuietBreaths && !voice.Gate || recording.Length == 0) return recording;
        var samples = Array.ConvertAll(recording.Samples, s => (float)s);
        if (voice.QuietBreaths) VoicePolish.QuietBreaths(samples, recording.SampleRate);
        if (voice.Gate) VoicePolish.Gate(samples, recording.SampleRate);
        var output = new short[samples.Length];
        for (int k = 0; k < samples.Length; k++) output[k] = (short)Math.Clamp(Math.Round(samples[k]), short.MinValue, short.MaxValue);
        return recording with { Samples = output };
    }

    /// <param name="narrator">The voices of this computer.</param>
    /// <param name="listener">Writes down what is said in recordings.</param>
    public VideoWriter(INarrator? narrator = null, ISpeechReader? listener = null) => (_narrator, Listener) = (narrator, listener);

    public ISpeechReader? Listener { get; }

    /// <summary>How many threads draw a composed video's frames (null: chosen for this computer).</summary>
    public int? Drawers { get; set; }

    /// <summary>Where pieces of composed videos are kept between renders (null: nothing is kept).</summary>
    public string? CacheFolder { get; set; } = RenderCache.DefaultFolder;

    public VideoPlan Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots, ExportFormat format,
        VideoOptions options, IProgress<int>? progress, CancellationToken ct)
    {
        var sizes = new Dictionary<int, (int, int)>();
        foreach (var (step, path) in screenshots)
            if (ImageSize(path) is { } s) sizes[step] = s;

        // Narration first: a step lasts at least as long as its narration.
        var narrations = new Dictionary<int, PcmAudio>();
        bool sound = format is ExportFormat.Mp4 or ExportFormat.Wav or ExportFormat.M4a;
        if (sound && options.Narrate)
        {
            if (_narrator is not { IsAvailable: true })
                throw new ExportException(ExportError.WriteFailed, T("This computer has no voice to read the steps aloud. Turn narration off in Settings > Video, or add a voice in the Windows speech settings."));
            var voice = Named(options.Voice, _narrator, session.Language);
            // A guide in another language is read by a voice that speaks it, when this computer has one.
            if (session.Language is { Length: > 0 } language && !LanguageCodes.Same(language, "en") && _narrator.VoicesFor(language) is { Count: > 0 } able && !able.Contains(voice ?? "")) voice = able[0];
            foreach (var step in session.Steps.Where(s => !s.ExcludeFromExport))
            {
                ct.ThrowIfCancellationRequested();
                var text = VideoText.Narration(step);
                if (text.Length > 0 && _narrator.SpeakAsync(text, voice, ct).GetAwaiter().GetResult() is { Samples.Length: > 0 } speech)
                    narrations[step.Number] = speech;
            }
        }
        var plan = VideoPlan.Build(session, options, s => sizes.TryGetValue(s.Number, out var z) ? z : null,
            narrations.Count == 0 ? null : s => SoundTrack.MinimumSeconds(narrations.GetValueOrDefault(s.Number)));
        if (plan.Segments.Count == 0) throw new ExportException(ExportError.WriteFailed, T("There are no steps to put in a video."));
        short[]? track = sound && (narrations.Count > 0 || options.ClickSounds) ? SoundTrack.Mix(plan, narrations, options.ClickSounds) : null;

        if (format is ExportFormat.Wav or ExportFormat.M4a)
        {
            if (track is null)
                throw new ExportException(ExportError.WriteFailed, T("The sound track is empty. Turn on narration or click sounds in Settings > Video."));
            destination.Write(format == ExportFormat.M4a ? Coded(track, 1, ct) : new PcmAudio(SoundTrack.SampleRate, track).ToWav());
            progress?.Report(plan.FrameCount);
            return plan;
        }

        var resolution = VideoResolution.Find(options.Resolution);
        using var renderer = new FrameRenderer(screenshots);
        (progress as IRenderProgress)?.Begin("frames", "frames", plan.FrameCount);
        if (format == ExportFormat.Gif)
        {
            WriteGif(destination, plan, renderer, resolution, progress, ct);
            return plan;
        }
        uint sides = SizeLimit.SoundRate(options.Megabytes, plan.FrameCount / (double)plan.Options.FramesPerSecond, 1, 1);
        void Code(Stream into, int quality) => EncodeMp4Async(into, resolution.Width, resolution.Height, plan.Options.FramesPerSecond, plan.FrameCount,
            i => renderer.RenderAsync(plan, i, resolution.Width, resolution.Height), track, progress, ct,
            coding: new EncodingLayer { Quality = quality }, soundRate: sides).GetAwaiter().GetResult();
        int usual = plan.Options.Quality.Level();
        if (options.Megabytes is { } most) WriteWithin(destination, most, plan.FrameCount, options.FramesPerSecond, usual, Code, progress, ct);
        else Code(destination, usual);
        return plan;
    }

    /// <summary>
    /// A video made in one piece whose file must not be larger than asked: coded at its usual quality and, when that is too
    /// large, at lower ones until it fits (see <see cref="SizeFit"/>).
    /// </summary>
    private static void WriteWithin(Stream destination, double megabytes, int frames, int fps, int usual, Action<Stream, int> code, IProgress<int>? progress, CancellationToken ct)
    {
        // For the captions, which go in afterwards.
        const long details = 30_000;
        var folder = Directory.CreateTempSubdirectory("ClickTrail-fit-").FullName;
        try
        {
            string At(int quality)
            {
                var file = Path.Combine(folder, quality.ToString(CultureInfo.InvariantCulture) + ".mp4");
                if (File.Exists(file)) return file;
                if (quality != usual) (progress as IRenderProgress)?.Begin(RenderProgressText.Fitting, "frames", frames);
                using var fs = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                code(fs, quality);
                return file;
            }
            var made = At(usual);
            long picture = Mp4Pieces.PictureBytes(made), room = (long)(megabytes * SizeLimit.Megabyte) - (new FileInfo(made).Length - picture) - details;
            if (picture > room)
            {
                var fit = new SizeFit(new[] { (picture, frames) }, usual, room);
                while (fit.Next() is { } quality)
                {
                    (progress as IRenderProgress)?.Begin(RenderProgressText.Trying, "frames", frames);
                    var tried = TryQualityAsync(made, frames, null, fps, new EncodingLayer { Quality = quality }, folder, n => progress?.Report(n), ct).GetAwaiter().GetResult();
                    fit.Tried(quality, new[] { tried?.Bytes ?? Mp4Pieces.PictureBytes(At(quality)) });
                }
                fit.Done(0, Mp4Pieces.PictureBytes(At(fit.QualityOf(0))));
                while (fit.Again() is { Count: > 0 } again) fit.Done(0, Mp4Pieces.PictureBytes(At(again[0].Quality)));
                made = At(fit[0]);
            }
            using var whole = File.OpenRead(made);
            whole.CopyTo(destination);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// A sound track that stops soon after its last sound: the quiet after it cut to <paramref name="tail"/> seconds,
    /// the last tenth of a second faded out (in place) so the end is clean. A track with no quiet at its end is left as
    /// it is.
    /// </summary>
    internal static SoundSamples CleanEnd(SoundSamples sound, int rate, double tail = 0.4, int channels = 1)
    {
        const int quiet = 400; // about −38 dBFS
        var all = sound.Span;
        int last = all.Length - 1;
        while (last >= 0 && Math.Abs((int)all[last]) < quiet) last--;
        if (last < 0) return sound;
        int length = (int)Math.Min(all.Length, (last / channels + 1L + (int)(tail * rate)) * channels);
        if (length == all.Length) return sound;
        var ended = System.Runtime.InteropServices.MemoryMarshal.AsMemory(sound.Memory[..length]);
        var kept = ended.Span;
        int fade = Math.Min(length / channels, rate / 10);
        for (int i = 0; i < fade; i++)
            for (int c = 0; c < channels; c++)
            {
                int k = length - (i + 1) * channels + c;
                kept[k] = (short)(kept[k] * (i / (double)fade));
            }
        return new SoundSamples(ended);
    }

    /// <summary>Reads a PNG's pixel size without decoding the pixels.</summary>
    private static (int Width, int Height)? ImageSize(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ MP4

    /// <summary>
    /// Video coding sessions open at once in the whole program. Graphics drivers' encoders can fail inside the driver
    /// when many sessions run at once (two renders, or a render and the tool server), and that takes the program down
    /// with it; one render codes two pieces at a time, so two keeps a render at full speed.
    /// </summary>
    internal const int CodingSessions = 2;

    /// <summary>
    /// Whether the graphics card's own encoder is asked for. False once it could not be started: the system's own makes
    /// the videos from then on, for as long as the program runs (pieces of one video must be coded by the same encoder).
    /// </summary>
    internal static bool UseHardware { get => _useHardware; set => _useHardware = value; }
    private static volatile bool _useHardware = true;

    /// <summary>Tests: the graphics card's encoder does not start.</summary>
    internal static bool HardwareFails { get; set; }
    private static readonly SemaphoreSlim Sessions = new(CodingSessions, CodingSessions);

    /// <summary>
    /// What a video that is there already would take at another quality: its pictures are read back and coded once more, which takes a small part of the
    /// time of drawing them, and what comes out is only measured. Null when it cannot be read back on this computer.
    /// </summary>
    /// <param name="count">How many pictures it has.</param>
    /// <param name="which">The pictures that are coded, by their numbers in order; null for all of them.</param>
    /// <param name="folder">Where the trial may be written; it is deleted again.</param>
    /// <returns>
    /// About the bytes of the picture when it is drawn (what was coded once before has lost a little, and comes out about 3 % smaller), and whether what was
    /// coded could be joined to the video it was read from.
    /// </returns>
    internal static async Task<(long Bytes, bool Joins)?> TryQualityAsync(string mp4, int count, int[]? which, int fps, EncodingLayer coding, string folder,
        Action<int>? coded, CancellationToken ct)
    {
        var file = Path.Combine(folder, "try-" + Guid.NewGuid().ToString("N") + ".mp4");
        ClipReader? reader = null;
        var turn = new object();
        bool closed = false;
        Task<byte[]> before = Task.FromResult(Array.Empty<byte>());
        try
        {
            reader = new ClipReader(mp4, int.MaxValue);
            int read = 0;
            // A picture's array is used again once the encoder is done with the picture after it.
            var waiting = new System.Collections.Concurrent.ConcurrentQueue<byte[]>();
            var free = new System.Collections.Concurrent.ConcurrentQueue<byte[]>();
            byte[]? last = null;
            byte[] Take(int number)
            {
                free.TryDequeue(out var into);
                for (; ; read++)
                {
                    into = (reader.Next(into) ?? throw new InvalidDataException("The video ends early.")).Pixels;
                    if (read == number) break;
                }
                read++;
                waiting.Enqueue(into);
                return into;
            }
            // Read one after another, in the order they are asked for.
            Task<byte[]> Frame(int i)
            {
                lock (turn)
                {
                    if (closed) return Task.FromException<byte[]>(new OperationCanceledException());
                    var earlier = before;
                    return before = Task.Run(async () =>
                    {
                        await earlier.ConfigureAwait(false);
                        return Take(which is null ? i : which[i]);
                    }, CancellationToken.None);
                }
            }
            void Taken()
            {
                if (!waiting.TryDequeue(out var done)) return;
                if (last is not null) free.Enqueue(last);
                last = done;
            }
            using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await EncodeMp4Async(fs, reader.Width, reader.Height, fps, which?.Length ?? count, Frame, null, coded is null ? null : new Counted(coded), ct,
                    ahead: 2, taken: Taken, coding: coding).ConfigureAwait(false);
            return ((long)(Mp4Pieces.PictureBytes(file) * 1.03), Mp4Pieces.CodedAlike(file, mp4));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or UnauthorizedAccessException or InvalidDataException or ExportException
                                       or System.Runtime.InteropServices.COMException) { return null; }
        finally
        {
            Task reading;
            lock (turn) (closed, reading) = (true, before);
            try { await reading.ConfigureAwait(false); }
            catch (Exception) when (reading.IsFaulted || reading.IsCanceled) { } // already told
            reader?.Dispose();
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed class Counted(Action<int> coded) : IProgress<int>
    {
        public void Report(int value) => coded(value);
    }

    /// <summary>Encodes frames (BGRA, top row first) and optional 48 kHz mono sound as an MP4.</summary>
    internal static async Task EncodeMp4Async(Stream destination, int w, int h, int fps, int frameCount, Func<int, Task<byte[]>> render,
        short[]? sound, IProgress<int>? progress, CancellationToken ct, int ahead = 0, int channels = 1, Action? taken = null, EncodingLayer? coding = null, uint? soundRate = null)
    {
        // Waits for a session before anything is drawn, so a coding that waits holds no frames another one needs.
        await Sessions.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EncodeMp4InSessionAsync(destination, w, h, fps, frameCount, render, sound, progress, ct, ahead, channels, taken, coding, soundRate).ConfigureAwait(false);
        }
        finally
        {
            Sessions.Release();
        }
    }

    private static async Task EncodeMp4InSessionAsync(Stream destination, int w, int h, int fps, int frameCount, Func<int, Task<byte[]>> render,
        short[]? sound, IProgress<int>? progress, CancellationToken ct, int ahead, int channels, Action? taken, EncodingLayer? coding, uint? soundRate)
    {
        // <taken> is told each time the encoder is done with a frame (made into a sample, or not drawn).
        // Frames are asked for one at a time, in order. Up to <ahead> later frames are started early, so drawing
        // goes on while the encoder takes each finished frame.
        var pending = new Dictionary<int, Task<byte[]>>();
        int started = -1;
        Task<byte[]> Frame(int index)
        {
            lock (pending)
            {
                while (started < Math.Min(frameCount - 1, index + ahead)) { started++; pending[started] = render(started); }
                pending.Remove(index, out var task);
                return task ?? render(index);
            }
        }
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)w, (uint)h);
        input.FrameRate.Numerator = (uint)fps;
        input.FrameRate.Denominator = 1;
        // Where an encoder gets its frames and sound from; each one that is tried needs its own.
        MediaStreamSource Source()
        {
            var videoStream = new VideoStreamDescriptor(input);
            var made = sound is null ? new MediaStreamSource(videoStream)
                : new MediaStreamSource(videoStream, new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(SoundTrack.SampleRate, (uint)channels, 16)));
            made.BufferTime = TimeSpan.Zero;
            made.Duration = TimeSpan.FromSeconds(frameCount / (double)fps);
            made.CanSeek = false;
            made.SampleRequested += Asked;
            return made;
        }
        int next = 0, nextSound = 0, sent = 0;
        long frameTicks = TimeSpan.TicksPerSecond / fps;
        // The first frame that could not be drawn: the video ends there, and the export then fails with this reason
        // rather than leaving a video whose picture stops early.
        Exception? failure = null;
        // A frame that repeats the one before is the same array: its flipped copy is reused, not made again.
        byte[]? lastFrame = null, lastFlipped = null;
        // A render of the queue that was paused rests here, between two frames.
        var gate = ClickTrail.Core.Studio.RenderGate.Current;
        Task<byte[]> Drawn(int index) =>
            gate?.WhenOpen(ct) is { IsCompletedSuccessfully: false } rest ? rest.ContinueWith(_ => Frame(index), TaskScheduler.Default).Unwrap() : Frame(index);
        void Asked(MediaStreamSource from, MediaStreamSourceSampleRequestedEventArgs e)
        {
            if (e.Request.StreamDescriptor is AudioStreamDescriptor)
            {
                e.Request.Sample = sound is null || ct.IsCancellationRequested ? null : SoundPiece(sound, ref nextSound, channels);
                return;
            }
            if (next >= frameCount || ct.IsCancellationRequested || Volatile.Read(ref failure) is not null)
            {
                e.Request.Sample = null; // end of stream
                return;
            }
            var deferral = e.Request.GetDeferral();
            int index = next++;
            Drawn(index).ContinueWith(t =>
            {
                try
                {
                    if (t.IsCompletedSuccessfully)
                    {
                        // Uncompressed RGB frames are read bottom row first by the encoder: flip so the video is upright.
                        byte[] flipped;
                        lock (pending)
                        {
                            if (!ReferenceEquals(t.Result, lastFrame)) (lastFrame, lastFlipped) = (t.Result, Flipped(t.Result, w * 4));
                            flipped = lastFlipped!;
                        }
                        var sample = MediaStreamSample.CreateFromBuffer(flipped.AsBuffer(), TimeSpan.FromTicks(index * frameTicks));
                        sample.Duration = TimeSpan.FromTicks(frameTicks);
                        sample.KeyFrame = index % (fps * 2) == 0;
                        e.Request.Sample = sample;
                        Interlocked.Increment(ref sent);
                        progress?.Report(index + 1);
                    }
                    else
                    {
                        Interlocked.CompareExchange(ref failure, t.Exception?.GetBaseException() ?? new OperationCanceledException(), null);
                        e.Request.Sample = null;
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref failure, ex, null);
                    e.Request.Sample = null;
                }
                finally
                {
                    taken?.Invoke();
                    deferral.Complete();
                }
            }, TaskScheduler.Default);
        }

        // H.264 encoders stop around 4096 × 2304; larger sizes (8K) need the HEVC encoder when it is installed.
        bool large = (long)w * h > 4096L * 2304;
        bool hevc = large || coding?.Codec == VideoCodec.Hevc;
        var profile = hevc ? MediaEncodingProfile.CreateHevc(VideoEncodingQuality.Auto) : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        profile.Audio = sound is null ? null : AudioEncodingProperties.CreateAac(SoundTrack.SampleRate, (uint)channels, soundRate ?? SizeLimit.UsualSoundRate(channels));
        profile.Video.Width = (uint)w;
        profile.Video.Height = (uint)h;
        profile.Video.FrameRate.Numerator = (uint)fps;
        profile.Video.FrameRate.Denominator = 1;
        // Coded to a quality: each part of the video gets the bits it needs. At a fixed bitrate the encoder spends its
        // bits in a repeating cycle, so on a still frame the edges of text and window borders shimmer a few times a
        // second; to a quality, a still frame stays still and the file is smaller too. The bitrate stays as the
        // fallback for an encoder that takes no quality setting: about 0.08 bits per pixel per frame keeps text crisp.
        profile.Video.Bitrate = (uint)Math.Clamp((long)w * h * fps * 8 / 100, 1_000_000, 200_000_000);
        ToQuality(profile, coding?.Quality ?? DefaultQuality);
        // Pictures in the order they are shown: the system's own encoder otherwise shows each a frame late, and repeats
        // could not be put in (see StillFrames). Graphics cards' encoders do it this way already.
        profile.Video.Properties[BetweenPictures] = 0u;
        if (!hevc) profile.Video.Properties[ArithmeticCoding] = 1u;

        // Not disposed: that would close the caller's file before it is flushed and checked.
        var output = destination.AsRandomAccessStream();
        bool graphics = UseHardware && coding?.Encoder != VideoEncoder.Software;
        async Task<PrepareTranscodeResult> Prepared(bool hardware) =>
            await new MediaTranscoder { HardwareAccelerationEnabled = hardware }.PrepareMediaStreamSourceTranscodeAsync(Source(), output, profile).AsTask(ct).ConfigureAwait(false);
        var prepared = graphics && HardwareFails ? null : await Prepared(graphics).ConfigureAwait(false);
        if (graphics && prepared?.CanTranscode != true)
        {
            // Nothing has been drawn yet: the system's own encoder makes it instead.
            prepared = await Prepared(false).ConfigureAwait(false);
            if (prepared.CanTranscode) UseHardware = false;
        }
        if (!prepared!.CanTranscode)
            throw new ExportException(ExportError.WriteFailed, large
                ? T($"This computer has no video encoder for {w} × {h}. Choose 4K or smaller, or install the HEVC video encoder.")
                : hevc ? T($"This computer's HEVC video encoder could not be started ({prepared.FailureReason}). Choose H.264 (\"codec\": \"h264\").")
                : T($"This computer's video encoder could not be started ({prepared.FailureReason})."));
        await prepared.TranscodeAsync().AsTask(ct).ConfigureAwait(false);
        await output.FlushAsync().AsTask(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref failure) is { } failed)
            throw failed is ExportException ? failed : new ExportException(ExportError.WriteFailed, T($"Frame {Volatile.Read(ref sent) + 1} of the video could not be drawn ({failed.Message})."));
        if (Volatile.Read(ref sent) != frameCount)
            throw new ExportException(ExportError.WriteFailed, T($"Only {Volatile.Read(ref sent)} of the video's {frameCount} frames were written."));
    }

    // The encoder settings for coding to a quality (the rate control mode, "quality", and the quality level 1-100).
    private static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423"), QualityLevel = new("fcbf57a3-7ea5-4b0c-9644-69b40c39c391");
    private const uint RateControlQuality = 3;
    // How many pictures in a row the encoder may work out from the ones on both sides of them.
    private static readonly Guid BetweenPictures = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    // Arithmetic coding (CABAC): the same picture in about a tenth less.
    private static readonly Guid ArithmeticCoding = new("ee6cad62-d305-4248-a50e-e1b255f7caf8");

    /// <summary>Sets a profile to code to a quality (1 to 100) rather than to its bitrate, which stays as the fallback.</summary>
    internal static void ToQuality(MediaEncodingProfile profile, int quality)
    {
        profile.Video.Properties[RateControlMode] = RateControlQuality;
        profile.Video.Properties[QualityLevel] = (uint)Math.Clamp(quality, 1, 100);
    }
    /// <summary>The quality a video is coded to when its composition gives none: text and edges sharp and steady.</summary>
    internal const int DefaultQuality = 90;

    private static bool? _hevcEncoder;

    /// <summary>Whether this computer has an HEVC video encoder (looked up once). Tests can set it.</summary>
    internal static bool HasHevcEncoder
    {
        get
        {
            if (_hevcEncoder is { } known) return known;
            try
            {
                var found = new CodecQuery().FindAllAsync(CodecKind.Video, CodecCategory.Encoder, CodecSubtypes.VideoFormatHevc).AsTask().GetAwaiter().GetResult();
                return (_hevcEncoder = found.Count > 0).Value;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException) { return (_hevcEncoder = false).Value; }
        }
        set => _hevcEncoder = value;
    }

    /// <summary>
    /// The coding to use: the composition's, or H.264 with a note when it asks for HEVC and this computer has no HEVC
    /// encoder (sizes above 4K need HEVC anyway, and say so when it is missing).
    /// </summary>
    internal static (EncodingLayer? Coding, string? Note) Coding(VideoComposition composition)
    {
        var coding = composition.Encoding;
        if (coding?.Codec != VideoCodec.Hevc || HasHevcEncoder) return (coding, null);
        var (w, h) = composition.Size;
        if ((long)w * h > 4096L * 2304) return (coding, null);
        return (new EncodingLayer { Codec = VideoCodec.H264, Quality = coding.Quality, Encoder = coding.Encoder, Megabytes = coding.Megabytes },
            "This computer has no HEVC video encoder, so the video was coded as H.264.");
    }

    /// <summary>Codes a sound track (48 kHz, 16-bit, channels interleaved) on its own, as AAC in an .m4a.</summary>
    /// <param name="coded">Told how many seconds of it are coded.</param>
    /// <param name="rate">Bits a second (96,000, 128,000, 160,000 or 192,000); null for the usual rate.</param>
    internal static async Task EncodeSoundAsync(Stream destination, SoundSamples sound, int channels, CancellationToken ct, Action<double>? coded = null, uint? rate = null)
    {
        var audioStream = new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(SoundTrack.SampleRate, (uint)channels, 16));
        var source = new MediaStreamSource(audioStream)
        {
            BufferTime = TimeSpan.Zero,
            Duration = TimeSpan.FromSeconds(sound.Length / (double)channels / SoundTrack.SampleRate),
            CanSeek = false,
        };
        int next = 0;
        source.SampleRequested += (_, e) =>
        {
            e.Request.Sample = ct.IsCancellationRequested ? null : SoundPiece(sound, ref next, channels);
            coded?.Invoke(next / (double)channels / SoundTrack.SampleRate);
        };
        var profile = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
        profile.Audio = AudioEncodingProperties.CreateAac(SoundTrack.SampleRate, (uint)channels, rate ?? SizeLimit.UsualSoundRate(channels));
        // Not disposed: that would close the caller's file before it is flushed.
        var output = destination.AsRandomAccessStream();
        var transcoder = new MediaTranscoder();
        var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile).AsTask(ct).ConfigureAwait(false);
        if (!prepared.CanTranscode)
            throw new ExportException(ExportError.WriteFailed, T($"This computer's sound encoder could not be started ({prepared.FailureReason})."));
        await prepared.TranscodeAsync().AsTask(ct).ConfigureAwait(false);
        await output.FlushAsync().AsTask(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (next < sound.Length)
            throw new ExportException(ExportError.WriteFailed, T("The sound track was not all coded."));
    }

    /// <summary>The next tenth of a second of sound (16-bit PCM, channels interleaved), timed by sample count; null at the end.</summary>
    internal static MediaStreamSample? SoundPiece(SoundSamples sound, ref int next, int channels = 1)
    {
        int chunk = SoundTrack.SampleRate / 10 * channels;
        if (next >= sound.Length) return null;
        int count = Math.Min(chunk, sound.Length - next);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(sound.Span.Slice(next, count)).ToArray();
        var piece = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), TimeSpan.FromTicks((long)(next / channels) * TimeSpan.TicksPerSecond / SoundTrack.SampleRate));
        piece.Duration = TimeSpan.FromTicks((long)(count / channels) * TimeSpan.TicksPerSecond / SoundTrack.SampleRate);
        next += count;
        return piece;
    }

    /// <summary>How loud the voice is at each frame (0 to 1), smoothed so movement follows words rather than single sounds.</summary>
    internal static float[] SpeechEnvelope(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations)
    {
        int fps = timeline.Composition.Canvas.Fps;
        var env = new float[timeline.FrameCount + 1];
        foreach (var (scene, audio) in narrations)
        {
            var samples = audio.Samples;
            int per = Math.Max(1, audio.SampleRate / fps);
            int first = (int)Math.Floor((timeline.Starts[scene] + timeline.VoiceStart(scene)) * fps);
            for (int f = 0; f * per < samples.Length; f++)
            {
                int from = f * per, to = Math.Min(samples.Length, from + per);
                double sum = 0;
                for (int k = from; k < to; k++) sum += (double)samples[k] * samples[k];
                double rms = Math.Sqrt(sum / Math.Max(1, to - from)) / 32768;
                int frame = first + f;
                if (frame >= 0 && frame < env.Length) env[frame] = (float)Math.Min(1, rms * 5);
            }
        }
        for (int i = 1; i < env.Length; i++) env[i] = Math.Max(env[i], env[i - 1] * 0.75f);
        return env;
    }

    /// <summary>
    /// A copy with the rows in reverse order. The frame itself is not changed: a drawer may hand the same frame
    /// out again when the next one repeats it.
    /// </summary>
    internal static byte[] Flipped(byte[] pixels, int stride)
    {
        int rows = pixels.Length / stride;
        var flipped = GC.AllocateUninitializedArray<byte>(pixels.Length);
        for (int row = 0; row < rows; row++)
            Buffer.BlockCopy(pixels, row * stride, flipped, (rows - 1 - row) * stride, stride);
        return flipped;
    }

    // ------------------------------------------------------------------ GIF

    /// <summary>
    /// GIFs get big quickly, so they are kept to at most 960 pixels wide and 10 frames per second, and identical
    /// frames in a row are merged into one longer frame.
    /// </summary>
    private static void WriteGif(Stream destination, VideoPlan plan, FrameRenderer renderer, VideoResolution res, IProgress<int>? progress, CancellationToken ct)
    {
        double scale = Math.Min(1.0, 960.0 / res.Width);
        int w = Math.Max(2, (int)(res.Width * scale)), h = Math.Max(2, (int)(res.Height * scale));
        int step = Math.Max(1, plan.Options.FramesPerSecond / 10);
        // A GIF counts time in hundredths of a second. Each frame lasts from its start to the next frame's start, both
        // rounded to hundredths, so the rounding never adds up: the GIF lasts as long as the video.
        int Hundredths(int frame) => (int)Math.Round(100.0 * Math.Min(frame, plan.FrameCount) / plan.Options.FramesPerSecond);
        var gif = new AnimatedGif(destination, w, h);
        byte[]? previous = null;
        int pendingStart = 0;
        byte[]? pendingFrame = null;
        for (int f = 0; f < plan.FrameCount; f += step)
        {
            ct.ThrowIfCancellationRequested();
            var pixels = renderer.RenderAsync(plan, f, w, h).GetAwaiter().GetResult();
            if (previous is null || !pixels.AsSpan().SequenceEqual(previous))
            {
                if (pendingFrame is not null) gif.AddFrame(pendingFrame, Math.Max(1, Hundredths(f) - Hundredths(pendingStart)));
                pendingFrame = pixels;
                pendingStart = f;
                previous = pixels;
            }
            progress?.Report(f + 1);
        }
        if (pendingFrame is not null) gif.AddFrame(pendingFrame, Math.Max(1, Hundredths(plan.FrameCount) - Hundredths(pendingStart)));
        gif.Finish();
    }

    // ------------------------------------------------------------------ drawing

    /// <summary>Draws frames on its own STA thread; keeps the two screenshots in use decoded.</summary>
    internal sealed class FrameRenderer : IDisposable
    {
        private readonly IReadOnlyDictionary<int, string> _screenshots;
        private readonly BlockingCollection<Action> _work = new();
        private readonly Thread _thread;
        private readonly Dictionary<int, BitmapSource> _cache = new();
        private RenderTargetBitmap? _target;
        private static readonly Typeface TitleFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private static readonly Typeface KeysFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        public FrameRenderer(IReadOnlyDictionary<int, string> screenshots)
        {
            _screenshots = screenshots;
            _thread = StaThreads.Start(_work, "ClickTrail video renderer");
        }

        public Task<byte[]> RenderAsync(VideoPlan plan, int frame, int width, int height)
        {
            var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() =>
            {
                try { tcs.SetResult(Render(plan.Frame(frame), width, height)); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            return tcs.Task;
        }

        private BitmapSource? Image(int step)
        {
            if (_cache.TryGetValue(step, out var cached)) return cached;
            if (!_screenshots.TryGetValue(step, out var path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            if (_cache.Count >= 3) _cache.Remove(_cache.Keys.Min());
            _cache[step] = bmp;
            return bmp;
        }

        internal byte[] Render(FrameState state, int width, int height)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            double unit = height / 1080.0; // sizes are designed for 1080 lines and scaled
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)), null, new Rect(0, 0, width, height));
                if (state.FadingFrom is { } from) DrawSegment(dc, from, state.FadingFromCamera, width, height, unit, 1, null, 0);
                dc.PushOpacity(state.FadeIn);
                DrawSegment(dc, state.Segment, state.Camera, width, height, unit, state.TitleOpacity, state.RippleAt, state.Ripple);
                dc.Pop();
            }
            if (_target is null || _target.PixelWidth != width || _target.PixelHeight != height)
                _target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            else
                _target.Clear();
            _target.Render(visual);
            var pixels = new byte[width * height * 4];
            _target.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        private void DrawSegment(DrawingContext dc, VideoSegment seg, ViewRect camera, int width, int height, double unit,
            double titleOpacity, PixelPoint? rippleAt, double ripple)
        {
            if (seg.IsCard || Image(seg.StepNumber) is not { } image)
            {
                var card = Text(seg.Title, 56 * unit, Brushes.White, TitleFace, width * 0.8);
                var number = Text("Step " + seg.StepNumber.ToString(CultureInfo.InvariantCulture), 30 * unit,
                    new SolidColorBrush(Color.FromRgb(0xF5, 0xC2, 0x3D)), TitleFace, width * 0.8);
                double top = (height - card.Height - number.Height - 16 * unit) / 2;
                dc.DrawText(number, new Point((width - number.Width) / 2, top));
                dc.DrawText(card, new Point((width - card.Width) / 2, top + number.Height + 16 * unit));
                return;
            }
            var (x, y, w, h) = VideoPlan.Letterbox(camera.Width, camera.Height, width, height);
            double s = w / camera.Width;
            dc.PushClip(new RectangleGeometry(new Rect(x, y, w, h)));
            dc.DrawImage(image, new Rect(x - camera.X * s, y - camera.Y * s, image.PixelWidth * s, image.PixelHeight * s));
            dc.Pop();

            if (rippleAt is { } c && ripple > 0)
            {
                var center = new Point(x + (c.X - camera.X) * s, y + (c.Y - camera.Y) * s);
                var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 * (1 - ripple)), 0xF5, 0xC2, 0x3D)), 6 * unit);
                dc.DrawEllipse(null, pen, center, (14 + 70 * ripple) * unit, (14 + 70 * ripple) * unit);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(160 * (1 - ripple)), 0xF5, 0xC2, 0x3D)), null, center, 10 * unit, 10 * unit);
            }

            if (seg.Keys is { Length: > 0 } keys)
            {
                var k = Text(keys, 40 * unit, Brushes.White, KeysFace, width * 0.5);
                double pad = 18 * unit;
                var box = new Rect(width - k.Width - pad * 3, pad * 2, k.Width + pad * 2, k.Height + pad);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x10, 0x10)), null, box, 10 * unit, 10 * unit);
                dc.DrawText(k, new Point(box.X + pad, box.Y + pad / 2));
            }

            if (titleOpacity > 0)
            {
                var title = Text("Step " + seg.StepNumber.ToString(CultureInfo.InvariantCulture) + "  ·  " + seg.Title, 36 * unit, Brushes.White, TitleFace, width * 0.86);
                double pad = 22 * unit;
                var bar = new Rect(width * 0.05, height - title.Height - pad * 3, Math.Min(width * 0.9, title.Width + pad * 2), title.Height + pad * 1.4);
                dc.PushOpacity(titleOpacity);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0x12, 0x12, 0x12)), null, bar, 12 * unit, 12 * unit);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF5, 0xC2, 0x3D)), null, new Rect(bar.X, bar.Y, 6 * unit, bar.Height));
                dc.DrawText(title, new Point(bar.X + pad, bar.Y + pad * 0.7));
                dc.Pop();
            }
        }

        private static FormattedText Text(string text, double size, Brush brush, Typeface face, double maxWidth) =>
            new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(8, size), brush, 1.0)
            {
                MaxTextWidth = Math.Max(50, maxWidth), MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis,
            };

        public void Dispose()
        {
            _work.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }
}

/// <summary>
/// An animated GIF built from single-frame GIFs that WPF encodes (and palettises). Each frame keeps its own colour
/// table, gets a delay, and the animation loops forever.
/// </summary>
internal sealed class AnimatedGif
{
    private readonly Stream _out;
    private readonly int _width, _height;
    private bool _started;

    public AnimatedGif(Stream destination, int width, int height)
    {
        _out = destination;
        _width = width;
        _height = height;
    }

    /// <param name="bgra">Premultiplied BGRA pixels of an opaque frame.</param>
    /// <param name="delayCs">How long the frame shows, in hundredths of a second.</param>
    public void AddFrame(byte[] bgra, int delayCs)
    {
        var source = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Bgr32, null, bgra, _width * 4);
        var encoder = new GifBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var single = new MemoryStream();
        encoder.Save(single);
        var g = single.ToArray();

        // Header (6), logical screen descriptor (7), optional global colour table.
        int flags = g[10];
        bool hasGlobal = (flags & 0x80) != 0;
        int globalSize = hasGlobal ? 3 * (1 << ((flags & 0x07) + 1)) : 0;
        var colours = g.AsSpan(13, globalSize).ToArray();
        int p = 13 + globalSize;

        if (!_started)
        {
            _started = true;
            _out.Write("GIF89a"u8);
            WriteShort(_width);
            WriteShort(_height);
            _out.Write(new byte[] { 0x00, 0x00, 0x00 }); // no global table: every frame has its own
            // Loop forever.
            _out.Write(new byte[] { 0x21, 0xFF, 0x0B });
            _out.Write("NETSCAPE2.0"u8);
            _out.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
        }

        // Skip the frame's own extensions up to its image descriptor.
        while (p < g.Length && g[p] == 0x21)
        {
            p += 2;
            while (p < g.Length && g[p] != 0) p += g[p] + 1;
            p++;
        }
        if (p >= g.Length || g[p] != 0x2C) throw new InvalidDataException(T("The frame could not be encoded as GIF."));

        // Graphic control extension: the delay.
        _out.Write(new byte[] { 0x21, 0xF9, 0x04, 0x00 });
        WriteShort(Math.Clamp(delayCs, 2, 65535));
        _out.Write(new byte[] { 0x00, 0x00 });

        // Image descriptor with a local colour table (the frame's own palette).
        var descriptor = g.AsSpan(p, 10).ToArray();
        int localFlags = descriptor[9];
        if (hasGlobal && (localFlags & 0x80) == 0)
            descriptor[9] = (byte)(0x80 | (flags & 0x07) | (localFlags & 0x40));
        _out.Write(descriptor);
        p += 10;
        if ((localFlags & 0x80) == 0) _out.Write(colours);
        else
        {
            int localSize = 3 * (1 << ((localFlags & 0x07) + 1));
            _out.Write(g.AsSpan(p, localSize));
            p += localSize;
        }
        // LZW minimum code size and the data sub-blocks, up to and including the terminator.
        int start = p;
        p++;
        while (p < g.Length && g[p] != 0) p += g[p] + 1;
        _out.Write(g.AsSpan(start, p + 1 - start));
    }

    public void Finish()
    {
        if (!_started) throw new InvalidDataException(T("The animation has no frames."));
        _out.WriteByte(0x3B);
    }

    private void WriteShort(int v)
    {
        _out.WriteByte((byte)(v & 0xFF));
        _out.WriteByte((byte)((v >> 8) & 0xFF));
    }
}
