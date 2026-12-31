using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>What is known about the files of a recording while it runs: enough to use them after a crash.</summary>
public sealed record TrackJournal(IReadOnlyList<RecordedTrack> Tracks, IReadOnlyList<VideoPause> Pauses);

/// <summary>The files recorded beside the steps: their names, and how they are found again after a crash.</summary>
public static class TrackFiles
{
    public const string Screen = "screen.mp4", Pointer = "pointer.json", Microphone = "microphone.wav", System = "computer.wav", App = "program.wav", Camera = "camera.mp4", Journal = "tracks.json";

    public static string NameOf(TrackKind kind) => kind switch
    {
        TrackKind.Screen => Screen, TrackKind.Pointer => Pointer, TrackKind.Microphone => Microphone, TrackKind.System => System, TrackKind.App => App, _ => Camera,
    };

    /// <summary>What a source is called in a sentence: "the microphone".</summary>
    public static string Words(TrackKind kind) => kind switch
    {
        TrackKind.Screen => T("the screen"), TrackKind.Pointer => T("the pointer"), TrackKind.Microphone => T("the microphone"), TrackKind.System => T("the computer's sound"),
        TrackKind.App => T("the program's sound"), _ => T("the camera"),
    };

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Keeps what is known, while the recording runs. Called at the start, and when something changes.</summary>
    public static void Keep(string folder, TrackJournal journal) =>
        ResilientIO.WriteAtomic(Path.Combine(folder, Journal), s => JsonSerializer.Serialize(s, journal, Json));

    /// <summary>The recording was stopped as it should be: its session says all of it.</summary>
    public static void Forget(string folder) => ResilientIO.TryDelete(Path.Combine(folder, Journal));

    /// <summary>
    /// After a crash: the files that can still be used are put into the session. All of them lose their last moments at most: a video
    /// is written in fragments while it is recorded, and an ordinary one is made of them here (see <see cref="Mp4Pieces.Finish(string, PictureTimes)"/>).
    /// </summary>
    /// <returns>True when a screen video was being recorded and is lost.</returns>
    public static bool Recover(string folder, RecordingSession session)
    {
        Clean(folder, session);
        TrackJournal? journal = null;
        try
        {
            var file = Path.Combine(folder, Journal);
            if (File.Exists(file)) journal = JsonSerializer.Deserialize<TrackJournal>(File.ReadAllBytes(file), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { }
        bool lost = false;
        if (session.ScreenVideoFile is null && File.Exists(Path.Combine(folder, Screen)))
        {
            if (Quietly(() => Finished(Path.Combine(folder, Screen))) is { } seconds)
            {
                (session.ScreenVideoFile, session.ScreenVideoSeconds) = (Screen, seconds);
                session.VideoPauses = (journal?.Pauses ?? Array.Empty<VideoPause>()).Where(p => p is not null).ToList();
            }
            else lost = true;
        }
        foreach (var kind in new[] { TrackKind.Pointer, TrackKind.Microphone, TrackKind.System, TrackKind.App, TrackKind.Camera })
        {
            var path = Path.Combine(folder, NameOf(kind));
            if (!File.Exists(path) || session.Tracks.Any(t => t.Kind == kind)) continue;
            double? seconds = Quietly(() => kind switch
            {
                TrackKind.Pointer => PointerTrack.Load(path) is { Path.Count: > 0 } track ? track.Path[^1][0] : null,
                TrackKind.Camera => Finished(path),
                _ => SoundTrackFile.Repair(path),
            });
            if (seconds is not { } length) continue;
            var known = journal?.Tracks?.FirstOrDefault(t => t is not null && t.Kind == kind);
            session.Tracks.Add(new RecordedTrack(kind, NameOf(kind), Math.Max(0, known?.Start ?? 0), length, Text.UntrustedText.SingleLine(known?.Name, 200)));
        }
        return lost;
    }

    /// <summary>Makes an ordinary video of one that was cut short. Returns its length in seconds; null when there is nothing in it.</summary>
    private static double? Finished(string path) => ResilientIO.Run(() => Mp4Pieces.Finish(path)) is { } seconds && seconds > 0 ? seconds : null;

    private static double? Quietly(Func<double?> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    /// <summary>Leaves out tracks whose file is gone or is not one of the recording's own folder: what a file says is not taken on trust.</summary>
    public static void Clean(string folder, RecordingSession session)
    {
        bool Own(string? file) => file is { Length: > 0 and < 100 } && file == Path.GetFileName(file) && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && File.Exists(Path.Combine(folder, file));
        session.Tracks = (session.Tracks ?? new()).Where(t => t is not null && Own(t.File) && double.IsFinite(t.Start) && double.IsFinite(t.Seconds)).ToList();
        if (session.ScreenVideoFile is not null && !Own(session.ScreenVideoFile)) (session.ScreenVideoFile, session.ScreenVideoSeconds) = (null, 0);
    }

    /// <summary>
    /// The pointer keeps the names of what was pressed. When names were taken out of the steps (private words were hidden, a step was
    /// removed), they are taken out here too: it never says more than the steps do. Returns true when something was changed.
    /// </summary>
    public static bool KeepNamesOfSteps(string folder, RecordingSession session)
    {
        if (session.Tracks?.FirstOrDefault(t => t.Kind == TrackKind.Pointer) is not { } track) return false;
        var path = Path.Combine(folder, Path.GetFileName(track.File));
        if (!File.Exists(path)) return false;
        var pointer = PointerTrack.Load(path);
        var names = session.Steps.Select(s => s.TargetName).Where(n => !string.IsNullOrEmpty(n)).ToHashSet(StringComparer.Ordinal);
        if (pointer.Presses.All(p => p.Name is null || names.Contains(p.Name))) return false;
        pointer.Presses = pointer.Presses.Select(p => p.Name is null || names.Contains(p.Name) ? p : p with { Name = null }).ToList();
        pointer.Save(path);
        return true;
    }

}
