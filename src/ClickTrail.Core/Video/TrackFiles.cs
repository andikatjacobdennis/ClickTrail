using System.Buffers.Binary;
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
    /// After a crash: the files that can still be used are put into the session. Sounds and the pointer lose their last moments at
    /// most; a video that was not finished cannot be played, as what says where its pictures are is written at its end.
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
            if (Quietly(() => Mp4Seconds(Path.Combine(folder, Screen))) is { } seconds)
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
                TrackKind.Camera => Mp4Seconds(path),
                _ => SoundTrackFile.Repair(path),
            });
            if (seconds is not { } length) continue;
            var known = journal?.Tracks?.FirstOrDefault(t => t is not null && t.Kind == kind);
            session.Tracks.Add(new RecordedTrack(kind, NameOf(kind), Math.Max(0, known?.Start ?? 0), length, Text.UntrustedText.SingleLine(known?.Name, 200)));
        }
        return lost;
    }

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

    /// <summary>The length of an MP4 file; null when it was not finished.</summary>
    internal static double? Mp4Seconds(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[16];
        for (long at = 0; at + 8 <= f.Length;)
        {
            f.Position = at;
            int got = f.ReadAtLeast(head, 8, throwOnEndOfStream: false);
            if (got < 8) return null;
            long size = BinaryPrimitives.ReadUInt32BigEndian(head), body = at + 8;
            if (size == 1) { if (got < 16) return null; size = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8)); body = at + 16; }
            if (size == 0) size = f.Length - at;
            if (size < 8 || at + size > f.Length) return null;
            if (head.AsSpan(4, 4).SequenceEqual("moov"u8))
            {
                var b = new byte[(int)Math.Min(size - (body - at), 4096)];
                f.Position = body;
                f.ReadExactly(b);
                int k = b.AsSpan().IndexOf("mvhd"u8);
                if (k < 0 || k + 36 > b.Length) return null;
                bool wide = b[k + 4] == 1;
                uint scale = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(k + (wide ? 24 : 16)));
                double length = wide ? BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(k + 28)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(k + 20));
                return scale == 0 || length <= 0 ? null : length / scale;
            }
            at += size;
        }
        return null;
    }
}
