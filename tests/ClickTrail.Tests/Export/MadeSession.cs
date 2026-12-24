using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The made screen, its pointer, sounds and camera, drawn once for all tests that need them.</summary>
public sealed class MadeFiles : IDisposable
{
    private readonly TempDir _temp = new();
    public string Folder => _temp.Path;
    public MadeFiles() => Task.Run(() => MadeScreen.Make(Folder)).Wait();

    private readonly Lazy<Task<string>> _long = new(() => Task.Run(async () => { var to = Path.Combine(Path.GetTempPath(), "ClickTrail-long-" + Guid.NewGuid().ToString("N")); await MadeLong.Make(to); return to; }));
    /// <summary>The folder of the made screen told slowly.</summary>
    public Task<string> Long => _long.Value;
    public void Dispose()
    {
        _temp.Dispose();
        if (_long.IsValueCreated && _long.Value is { IsCompletedSuccessfully: true, Result: var folder }) Directory.Delete(folder, recursive: true);
    }
}

[CollectionDefinition("Made screen")]
public sealed class MadeScreenCollection : ICollectionFixture<MadeFiles> { }

/// <summary>A recording as the recorder leaves it, made from the made screen: it was recorded on a second screen, left of the first one.</summary>
internal static class MadeSession
{
    /// <summary>Where the recorded screen lies on the desktop.</summary>
    public const int Left = -1280, Top = 120;

    public static (RecordingSession Session, string Folder, FileRecordingStore Store) Make(string root, string made, bool pointer = true, bool voice = true, bool computer = true, bool camera = false, Action<RecordingSession>? more = null)
    {
        var store = new FileRecordingStore(root);
        var s = new RecordingSession { Id = Guid.NewGuid(), StartedAt = new DateTimeOffset(2026, 5, 4, 9, 0, 0, TimeSpan.Zero), Title = "Write a report", ScreenVideoFile = "screen.mp4", ScreenVideoSeconds = MadeScreen.Seconds };
        RecordedStep Step(double at, ActionKind kind, string name, double[] box, double dx = 0, double dy = 0) => new()
        {
            Number = s.Steps.Count + 1, Elapsed = TimeSpan.FromSeconds(at), Timestamp = s.StartedAt.AddSeconds(at), Action = kind, TargetName = name, TargetControlType = kind == ActionKind.MouseWheel ? "List" : "Button", ApplicationName = "Reports",
            Description = $"{(kind == ActionKind.MouseWheel ? "Scroll in" : "Click")} “{name}”", TargetBounds = new PixelRect(Left + (int)box[0], Top + (int)box[1], (int)box[2], (int)box[3]),
            Pointer = new PixelPoint(Left + (int)(box[0] + box[2] / 2 + dx), Top + (int)(box[1] + box[3] / 2 + dy)),
        };
        s.Steps.Add(Step(MadeScreen.PressNew, ActionKind.LeftClick, "New", MadeScreen.New, 6, 3));
        s.Steps.Add(Step(MadeScreen.PressField, ActionKind.LeftClick, "Name", MadeScreen.Field, 520 - 640));
        s.Steps.Add(Step(MadeScreen.PressCreate, ActionKind.LeftClick, "Create", MadeScreen.Create, 0, 2));
        s.Steps.Add(Step(MadeScreen.ScrollFrom, ActionKind.MouseWheel, "Reports", new double[] { 40, 180, 600, 460 }));
        store.Create(s);
        string folder = store.SessionFolder(s.Id);
        void Track(TrackKind kind, string file) { File.Copy(Path.Combine(made, file), Path.Combine(folder, file)); s.Tracks.Add(new RecordedTrack(kind, file, 0, MadeScreen.Seconds, null)); }
        File.Copy(Path.Combine(made, "screen.mp4"), Path.Combine(folder, "screen.mp4"));
        if (pointer) Track(TrackKind.Pointer, "pointer.json");
        if (voice) Track(TrackKind.Microphone, "voice.wav");
        if (computer) Track(TrackKind.System, "computer.wav");
        if (camera) Track(TrackKind.Camera, "camera.mp4");
        more?.Invoke(s);
        store.Save(s);
        return (s, folder, store);
    }

    /// <summary>The recording of the made screen told slowly.</summary>
    public static (RecordingSession Session, string Folder, FileRecordingStore Store) MakeLong(string root, string made, bool voice = true) => Make(root, made, voice: voice, more: s =>
    {
        s.ScreenVideoSeconds = MadeLong.Seconds;
        s.Steps[2].Elapsed = TimeSpan.FromSeconds(MadeLong.PressCreate);
        s.Steps[3].Elapsed = TimeSpan.FromSeconds(MadeLong.ScrollFrom);
    });
}

/// <summary>Reads the made screen's list without a mistake: it knows what stands where at each moment, and is asked for parts of the picture.</summary>
internal sealed class MadeReader : ITextRecognizer
{
    public int Reads;
    /// <summary>Moments that cannot be read.</summary>
    public Func<double, bool> Fails = _ => false;
    public bool IsAvailable { get; init; } = true;

    public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        Reads++;
        // look-<milliseconds>-<x>-<y>-<width>-<height>-<how much larger>.bmp
        var n = Path.GetFileNameWithoutExtension(imagePath).Split('-').Skip(1).Select(int.Parse).ToArray();
        double t = n[0] / 1000.0;
        int k = n[5];
        if (Fails(t)) throw new IOException("made up");
        double shift = MadeScreen.ScrollAt(t);
        var lines = new List<OcrLine>();
        for (int i = 0; i < MadeScreen.Lines.Length; i++)
        {
            double y = MadeScreen.ListTop + i * MadeScreen.LineHeight - shift;
            if (y < MadeScreen.ListTop - 4 || y + 24 > MadeScreen.ListBottom || y + 4 < n[2] || y + 22 > n[2] + n[4]) continue;
            string line = MadeScreen.Lines[i];
            lines.Add(new OcrLine(line.Split(' ').Select((w, place) => { var (x, wide) = MadeScreen.Word(line, place); return new OcrWord(w, new PixelRect((int)((x - n[1]) * k), ((int)y + 9 - n[2]) * k, (int)Math.Ceiling(wide * k), 16 * k)); }).ToList()));
        }
        return Task.FromResult<IReadOnlyList<OcrLine>>(lines);
    }
}

public class MadeSessionFiles
{
    /// <summary>For looking at: with CLICKTRAIL_MADE_SESSION set to a folder, a whole recording is written there.</summary>
    [Fact]
    public async Task Written_when_asked_for()
    {
        if (Environment.GetEnvironmentVariable("CLICKTRAIL_MADE_SESSION") is not { Length: > 0 } root) return;
        var made = Environment.GetEnvironmentVariable("CLICKTRAIL_MADE_FROM")!;
        await Task.Run(() => MadeSession.Make(root, made, camera: true));
        Assert.True(Directory.Exists(root));
    }
}
