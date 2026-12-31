using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>A video made ready to be looked at while it is edited: any frame at once, small, and its sound.</summary>
public interface IVideoPreview : IDisposable
{
    CompositionTimeline Timeline { get; }
    /// <summary>The size of its pictures.</summary>
    int Width { get; }
    int Height { get; }
    /// <summary>True when the narration was read (its times are exact); false when they are worked out from the words.</summary>
    bool Spoken { get; }
    /// <summary>The picture at a time: BGRA, premultiplied, top row first. Read it only.</summary>
    Task<byte[]> FrameAsync(double time);
    /// <summary>A character that a face before the camera moves in the frames, not in the still pictures of scenes; null when none does.</summary>
    LiveCharacter? Live { get => null; set { } }
    /// <summary>The picture that shows a scene best (by its place, from 0), drawn apart from the frames being played.</summary>
    Task<byte[]> StillAsync(int scene);
    /// <summary>Each scene's narration as it is heard, by its place.</summary>
    IReadOnlyDictionary<int, PcmAudio> Voices { get; }
    /// <summary>For each scene with a recording of your own: which part of it each moment of its voice is.</summary>
    IReadOnlyDictionary<int, RecordingMap> Recordings { get; }
    /// <summary>The whole sound, mixed now. Whoever asks for it lets it go.</summary>
    PlayableSound Sound();
    /// <summary>What there is to know: a picture that is missing, a take that was chosen.</summary>
    IReadOnlyList<string> Notes { get; }
}

/// <summary>
/// Makes previews of a video as it is edited: small pictures of the very same drawing as the finished video. What a
/// scene's words took to say is remembered, so a preview without a voice keeps the times of all that did not change.
/// </summary>
public sealed class Previewer : IDisposable
{
    private readonly ICompositionWriter _composer;
    private readonly Dictionary<string, double> _said = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _one = new(1, 1);
    private (string Path, DateTime Written, string Folder, RecordingSession Session, IReadOnlyDictionary<int, string> Screenshots)? _recording;

    public Previewer(ICompositionWriter composer) => _composer = composer;

    /// <param name="height">The shorter side of its pictures (360 is quick, 720 sharp); never more than the video itself has.</param>
    /// <param name="speak">Reads the narration (slower the first time), for exact times and the sound.</param>
    public async Task<IVideoPreview> MakeAsync(VideoComposition composition, int height, bool speak, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var small = Small(composition, height);
                var (session, screenshots) = Recording(composition.Recording);
                var made = _composer.Preview(small, session, screenshots, speak ? null : Guess, ct) ?? throw new ExportException(ExportError.WriteFailed, T("This computer cannot draw the preview."));
                foreach (var (i, voice) in made.Voices)
                    if (made.Timeline.Composition.Scenes[i] is { Narration: { } } s) lock (_said) _said[Key(made.Timeline.Composition, s)] = voice.Seconds;
                return made;
            }, ct).ConfigureAwait(false);
        }
        finally { _one.Release(); }
    }

    /// <summary>A copy with a small picture: everything in it is placed and sized by the picture's own size, so it looks the same.</summary>
    internal static VideoComposition Small(VideoComposition composition, int height)
    {
        var c = DeliveryPresets.Copy(composition);
        var (w, h) = c.Size;
        double scale = Math.Min(1, height / (double)Math.Min(w, h));
        static int Even(double x) => Math.Max(16, (int)Math.Round(x / 2) * 2);
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.ForPreview) = (Even(w * scale), Even(h * scale), true);
        return c;
    }

    private static string Key(VideoComposition c, Scene s) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{c.Voice.Name}|{c.Voice.Persona}|{c.Voice.Pace}|{c.Voice.WordsPerMinute}|{c.Voice.CodePace}|{c.Voice.RecordingPace}|{c.Voice.LongestPause}|{s.Pace}|{s.Speaker}|{s.NarrationFile}|{string.Join(",", s.VoiceCuts?.SelectMany(x => x) ?? Array.Empty<double>())}|{s.Narration}");

    /// <summary>How long each scene's narration takes: as it was last heard, else worked out from its words.</summary>
    private IReadOnlyDictionary<int, double> Guess(VideoComposition laid)
    {
        var made = new Dictionary<int, double>(Pacing.EstimatedNarration(laid));
        lock (_said)
            foreach (int i in made.Keys.ToList()) if (!Footages.Speaks(laid, i) && _said.TryGetValue(Key(laid, laid.Scenes[i]), out double known)) made[i] = known;
        return made;
    }

    /// <summary>The recording the video shows, opened once in a folder of its own and kept open until another is named.</summary>
    private (RecordingSession? Session, IReadOnlyDictionary<int, string> Screenshots) Recording(string? path)
    {
        if (string.IsNullOrEmpty(path)) return (null, new Dictionary<int, string>());
        if (!path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new ArgumentException("\"recording\" must be an existing ClickTrail project (" + ProjectFile.Extension + "): " + path);
        var written = File.GetLastWriteTimeUtc(path);
        if (_recording is { } open && open.Path == path && open.Written == written) return (open.Session, open.Screenshots);
        CloseRecording();
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-preview-" + Guid.NewGuid().ToString("N"));
        var store = new FileRecordingStore(folder);
        var session = ProjectFile.Import(path, store);
        var screenshots = new RecordingExporter(store).Screenshots(session);
        _recording = (path, written, folder, session, screenshots);
        return (session, screenshots);
    }

    private void CloseRecording()
    {
        if (_recording is not { } open) return;
        _recording = null;
        try { if (Directory.Exists(open.Folder)) Directory.Delete(open.Folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() { CloseRecording(); _one.Dispose(); }
}
