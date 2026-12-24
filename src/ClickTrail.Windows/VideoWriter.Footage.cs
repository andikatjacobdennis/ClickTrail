using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Export;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>Recorded screens: the voice and the sounds recorded with them, and what is worth knowing about them.</summary>
public sealed partial class VideoWriter
{
    private static readonly List<(string Key, PcmAudio Voice)> KeptVoices = new();

    /// <summary>
    /// A whole recorded voice with the clean-up the video asks for, at an even loudness: done once for the whole recording, so that its
    /// scenes sound alike and go on from one another. The last two are kept.
    /// </summary>
    private static PcmAudio RecordedVoice(string path, VoiceLayer voice, CancellationToken ct)
    {
        string key = string.Create(CultureInfo.InvariantCulture, $"{Mp4Facts.Stamp(path)}|{voice.Denoise}|{voice.QuietBreaths}|{voice.Gate}|{voice.Loudness}");
        lock (KeptVoices) if (KeptVoices.Find(k => k.Key == key).Voice is { } known) return known;
        var sound = AudioFiles.ReadAsync(path, ct).GetAwaiter().GetResult();
        if (voice.Denoise is > 0 and var much) sound = NoiseReduction.Apply(sound, much);
        sound = Cleaned(sound, voice);
        if (voice.Loudness) sound = sound.Normalize();
        // Hours of recorded voice are kept on the disk: each scene reads what it needs.
        sound = SoundRoom.InFile(sound);
        lock (KeptVoices)
        {
            KeptVoices.Insert(0, (key, sound));
            if (KeptVoices.Count > 2) KeptVoices.RemoveAt(2);
        }
        return sound;
    }

    public Task<WatchedClip?> WatchClipAsync(string path, WatchWish wish, IProgress<int>? progress, CancellationToken ct) => Task.Run(async () =>
    {
        try { return (WatchedClip?)await ClipWatcher.WatchAsync(path, wish, progress, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is COMException or InvalidDataException) { throw new ExportException(ExportError.WriteFailed, $"The video \"{Path.GetFileName(path)}\" could not be looked through ({ex.Message})"); }
    }, ct);

    public IReadOnlyList<(double Start, double End)>? Heard(string path, CancellationToken ct)
    {
        try { return SpeechTiming.Voiced(NoiseReduction.Apply(AudioFiles.ReadAsync(path, ct).GetAwaiter().GetResult(), 0.6)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or COMException or ExportException) { return null; }
    }

    /// <summary>A sound file, or the sound of a video, as it was made. Hours of it are kept on the disk.</summary>
    public PcmAudio? Sound(string path, CancellationToken ct)
    {
        try { return SoundRoom.InFile(AudioFiles.ReadAsync(path, ct).GetAwaiter().GetResult()); }
        catch (Exception ex) when (ex is InvalidDataException or COMException) { throw new ExportException(ExportError.WriteFailed, T($"The sound of \"{Path.GetFileName(path)}\" could not be read ({ex.Message.TrimEnd('.')}).")); }
    }

    public IReadOnlyList<Core.Model.PixelRect> Blackened(string screenshot, int most) => ClipWatcher.Blackened(screenshot, most);

    /// <summary>The voice recorded with each footage scene's screen, cut to what the scene shows.</summary>
    private static void FootageVoices(VideoComposition c, Dictionary<int, PcmAudio> narrations, CancellationToken ct, SoundRoom? room)
    {
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (!Footages.Speaks(c, i) || Footages.Of(c, c.Scenes[i]) is not { Recording.Microphone: { } microphone } shown) continue;
            ct.ThrowIfCancellationRequested();
            try
            {
                var heard = FootageSound.Cut(RecordedVoice(microphone.File, c.Voice, ct), microphone.Start, shown, SceneClock.For(c.Scenes[i]), Footages.GoesOn(c, i - 1), Footages.GoesOn(c, i));
                narrations[i] = Rested(room, microphone.Volume == 1 ? heard : heard with { Samples = Array.ConvertAll(heard.Samples, v => (short)Math.Clamp(Math.Round(v * microphone.Volume), short.MinValue, short.MaxValue)) });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or COMException)
            {
                throw new ExportException(ExportError.WriteFailed, $"The voice recorded with the screen, \"{Path.GetFileName(microphone.File)}\", {(File.Exists(microphone.File) ? $"could not be read ({ex.Message.TrimEnd('.')})" : "was not found")}. Name another file in \"screenRecordings\", or take \"microphone\" out.");
            }
        }
    }

    /// <summary>The other sounds recorded with the screens that are shown.</summary>
    private static IEnumerable<string> FootageSounds(VideoComposition c) => c.Scenes.Where(s => s.Footage is { Volume: > 0 })
        .Select(s => Footages.RecordingOf(c, s)).OfType<ScreenRecording>().SelectMany(r => new[] { r.Computer, r.Program }).OfType<RecordedSound>().Where(s => s.Heard).Select(s => s.File).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>What an author should know of the recorded screens: a stretch past the recording's end, a camera's picture that covers the pointer, a background that cannot be told apart.</summary>
    internal static IEnumerable<ContentNote> FootageNotes(CompositionTimeline t, CompositionRenderer drawer)
    {
        var c = t.Composition;
        string At(int i, double local) => string.Create(CultureInfo.InvariantCulture, $"Scene {c.Scenes[i].Number ?? i + 1} ({(int)((t.Starts[i] + local) / 60)}:{(int)((t.Starts[i] + local) % 60):00})");
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (t.FootageOf(i) is not { } shown) continue;
            var facts = drawer.Clips.Facts(shown.Recording.Clip);
            if (facts is { Seconds: > 0 } f && shown.To > f.Seconds + 0.25)
                yield return new ContentNote(i, "recording", string.Create(CultureInfo.InvariantCulture, $"{At(i, 0)}: the recording ends at {f.Seconds:0.0} s and the scene shows it up to {shown.To:0.0} s, so its last picture stands still at the end. Set \"to\" to {f.Seconds:0.0} or less."), t.Starts[i]);
            if (shown.Recording.Pointer is { Length: > 0 } && Footages.TrackOf(shown.Recording) is null)
                yield return new ContentNote(i, "recording", $"{At(i, 0)}: the recorded pointer \"{Path.GetFileName(shown.Recording.Pointer)}\" could not be read, so no pointer is drawn.", t.Starts[i]);
            if (Footages.NotLooked(c, i) is var (bare, until))
                yield return new ContentNote(i, "private", string.Create(CultureInfo.InvariantCulture, $"{At(i, 0)} shows {bare:0.0} to {until:0.0} s of the recording, which was not looked through for private text. Look at it, or have it covered again (\"ClickTrail video hide\", or Cover private places in the editor)."), t.Starts[i]);
            if (drawer.WebcamCovers(i) is { Count: >= 3 } covers)
                yield return new ContentNote(i, "webcam", string.Create(CultureInfo.InvariantCulture, $"{At(i, covers[0])}: the camera's picture covers the pointer or what is pressed for {covers.Count / 10.0:0.0} s. Make it smaller, or switch it off here with \"webcam\": {{ \"moves\": [{{ \"at\": {covers[0]:0.0}, \"layout\": \"off\" }}] }}."), t.Starts[i] + covers[0]);
            if (WebcamLayer.Of(c.Scenes[i].Webcam, c.Webcam) is { Background: WebcamBackground.Blur or WebcamBackground.Remove } && shown.Recording.Camera is { Room: null, RoomAt: null })
                yield return new ContentNote(i, "webcam", $"{At(i, 0)}: the camera's background stays as it is. To blur it or take it out, give the recording a picture of the empty room (\"room\") or the seconds in which the room is empty (\"roomAt\").", t.Starts[i]);
        }
    }

    /// <summary>A picture of a recorded screen as a file of its own, for a thumbnail: the moment of the scene's first press, or its middle. The caller deletes it.</summary>
    internal static string? FootageStill(CompositionTimeline t, int scene, out double local)
    {
        local = 0;
        if (t.Footage(scene) is not { } film) return null;
        using var clips = new ClipFrames();
        if (clips.Facts(film.Shown.Recording.Clip) is not { } facts) return null;
        local = film.Presses.FirstOrDefault() is { } first ? Math.Max(0, first.At - film.Shown.From) : film.Shown.Seconds / 2;
        if (clips.Get(film.Shown.Recording.Clip, film.NumberAt(local, facts.Rate), facts.Width) is not { } picture) return null;
        // What is hidden in the scene is hidden in its thumbnail too.
        double at = local;
        var hidden = t.Composition.Scenes[scene].Overlays.Where(o => o.Type is OverlayType.Cover or OverlayType.Blur && t.OverlayOpacity(scene, o, at) > 0).Select(o => t.Moved(o, at).Overlay).ToList();
        if (hidden.Count > 0)
        {
            var covered = new DrawingVisual();
            using (var dc = covered.RenderOpen())
            {
                dc.DrawImage(picture, new Rect(0, 0, picture.PixelWidth, picture.PixelHeight));
                foreach (var o in hidden) dc.DrawRectangle(Brushes.SlateGray, null, new Rect(o.X ?? 0, o.Y ?? 0, Math.Max(0, o.Width ?? 0), Math.Max(0, o.Height ?? 0)));
            }
            var still = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            still.Render(covered);
            still.Freeze();
            picture = still;
        }
        string path = Path.Combine(Path.GetTempPath(), $"clicktrail-still-{Guid.NewGuid():N}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using (var file = File.Create(path)) encoder.Save(file);
        return path;
    }
}
