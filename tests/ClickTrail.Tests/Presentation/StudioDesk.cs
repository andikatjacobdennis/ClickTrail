using System.Windows.Threading;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Studio;
using ClickTrail.Tests.Core;
using ClickTrail.Windows;

namespace ClickTrail.Tests.Presentation;

/// <summary>A voice of tones: 0.3 seconds a word.</summary>
internal sealed class ToneNarrator : INarrator
{
    public bool IsAvailable => true;
    public IReadOnlyList<string> Voices => new[] { "Test" };
    public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
    {
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var x = new short[(int)(24_000 * 0.3 * words)];
        for (int k = 0; k < x.Length; k++) x[k] = (short)(9000 * Math.Sin(k * 0.05) * (k % 7200 < 6000 ? 1 : 0));
        return Task.FromResult<PcmAudio?>(new PcmAudio(24_000, x));
    }
}

/// <summary>A player that only notes what it was asked.</summary>
internal sealed class FakePlayer : ISoundPlayer
{
    public PlayableSound? Loaded;
    public List<string> Asked { get; } = new();
    public double? At { get; set; }
    public void Load(PlayableSound? sound) { Loaded?.Dispose(); Loaded = sound; }
    public void Play(double from, double speed) => Asked.Add(FormattableString.Invariant($"play {from:0.00} {speed:0.##}"));
    public void Stop() { if (Asked.Count == 0 || Asked[^1] != "stop") Asked.Add("stop"); }
    public void Dispose() { }
}

/// <summary>A camera with somebody before it who does what a test says.</summary>
internal sealed class MadeUpFaceCamera : IFaceCamera
{
    private Action<FaceSight>? _seen;
    private Action<Exception>? _failed;
    private TrackClock? _clock;

    public List<string> All { get; } = new() { "Front camera", "Desk camera" };
    /// <summary>What it was asked, in order.</summary>
    public List<string> Asked { get; } = new();
    /// <summary>Why it cannot be opened, cannot film, or cannot end the film; null when it can.</summary>
    public string? OpensNot, FilmsNot, EndsNot;
    /// <summary>What opening and reading wait for.</summary>
    public Task Opening = Task.CompletedTask, Reading = Task.CompletedTask;
    /// <summary>The moment of the film's first picture, on its clock; null when no picture came.</summary>
    public double? Begins = 0;
    /// <summary>What is said about a film when it is read, and what the face does in it.</summary>
    public string? Trouble;
    public Func<double, FaceMove> InFilm = _ => FaceMove.None;
    public string? Path { get; private set; }
    public bool IsOpen { get; private set; }
    public bool IsFilming { get; private set; }

    public Task<IReadOnlyList<string>> CamerasAsync() => Task.FromResult<IReadOnlyList<string>>(All.ToArray());

    public async Task<string> OpenAsync(string? name, Action<FaceSight> seen, Action<Exception> failed)
    {
        Asked.Add("open " + (name ?? "the first"));
        await Opening;
        if (OpensNot is { } why) throw new IOException(why);
        (_seen, _failed, IsOpen) = (seen, failed, true);
        return All.Contains(name!) ? name! : All[0];
    }

    public void StartOver() => Asked.Add("again");

    public void Film(string path, TrackClock clock)
    {
        if (FilmsNot is { } why) throw new IOException(why);
        File.WriteAllBytes(path, new byte[100]);
        (Path, _clock, IsFilming) = (path, clock, true);
        Asked.Add("film");
    }

    public Task<(double Start, double Seconds)?> CutAsync(double seconds)
    {
        IsFilming = false;
        Asked.Add(seconds > 0 ? "end" : "drop");
        if (EndsNot is { } why) return Task.FromException<(double Start, double Seconds)?>(new IOException(why));
        return Task.FromResult<(double Start, double Seconds)?>(Begins is { } from ? (from, seconds - from) : null);
    }

    public async Task<FilmedFace> ReadAsync(FaceFilm film, double length, CancellationToken ct = default)
    {
        Asked.Add(FormattableString.Invariant($"read {length:0.0} s from {film.Start:0.0}"));
        await Reading.WaitAsync(ct);
        return new FilmedFace(Trouble, InFilm);
    }

    public Task CloseAsync()
    {
        if (IsOpen) Asked.Add("close");
        (_seen, _failed, IsOpen, IsFilming) = (null, null, false, false);
        return Task.CompletedTask;
    }

    public bool IsDisposed { get; private set; }
    public void Dispose() => IsDisposed = true;

    /// <summary>The camera breaks.</summary>
    public void Fail(string why) => _failed!(new IOException(why));

    /// <summary>The camera sees somebody.</summary>
    public void See(LiveFaceState state, FaceMove? move = null) => See(state, _ => move);

    /// <summary>The camera sees somebody who does what belongs to the moment at which the picture is taken.</summary>
    public void See(LiveFaceState state, Func<long, FaceMove?> does)
    {
        var picture = Somebody;
        _seen?.Invoke(new FaceSight(does(picture.At) ?? new FaceMove(1, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0), state, picture, state == LiveFaceState.Looking ? null : (0.5, 0.48, 0.3, 0.62)));
    }

    /// <summary>What the clock of the film shows at a moment of the time itself.</summary>
    public double OnFilm(long ticks) => _clock!.At(ticks);

    /// <summary>A small picture of a head and shoulders, in greys.</summary>
    private static CameraPicture Somebody
    {
        get
        {
            const int w = 160, h = 90;
            var px = new byte[w * h * 3 / 2];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double head = Math.Pow((x - 80) / 19.0, 2) + Math.Pow((y - 42) / 24.0, 2), body = Math.Pow((x - 80) / 46.0, 2) + Math.Pow((y - 96) / 32.0, 2);
                    bool eye = Math.Pow((Math.Abs(x - 80) - 8) / 3.0, 2) + Math.Pow((y - 38) / 1.8, 2) < 1, mouth = Math.Abs(x - 80) < 7 && Math.Abs(y - 53) < 1.5;
                    px[y * w + x] = (byte)(eye || mouth ? 60 : head < 1 ? 196 : body < 1 ? 92 : 40 + y / 4);
                }
            return new CameraPicture(px, w, h, TrackClock.Now);
        }
    }
}

/// <summary>The video editor without its window: made-up sound, dialogs, microphone and camera, real drawing, and a folder of its own.</summary>
internal sealed class StudioDesk : IDisposable
{
    public readonly TempDir Dir = new();
    public readonly FakeMessages Messages = new();
    public readonly FakeFiles Files = new();
    public readonly NullShell Shell = new();
    public readonly FakePlayer Player = new();
    public readonly FakeMicrophone Microphone = new();
    public readonly MadeUpFaceCamera Face = new();
    public DateTime Now = new(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc);
    public readonly StudioServices Services;
    public readonly StudioViewModel Vm;
    public readonly List<(int Width, int Height)> Drawn = new();

    private StudioDesk(ISpeechReader? listener)
    {
        var video = new VideoWriter(new ToneNarrator(), listener);
        Services = new StudioServices(video, video, Messages, Files, Shell, () => Player, Microphone, At("data")) { Rest = TimeSpan.Zero, VoiceRest = TimeSpan.Zero, Now = () => Now, NewFaceCamera = () => Face, Count = TimeSpan.Zero };
        Vm = Make();
        Vm.Drawn += (_, w, h) => Drawn.Add((w, h));
    }

    public StudioViewModel Make() => new(Services);
    public string At(string name) => Path.Combine(Dir.Path, name);

    public string Saved(string name, string json)
    {
        File.WriteAllText(At(name), json);
        return At(name);
    }

    /// <summary>Opens a video and waits until its preview is there.</summary>
    public async Task OpenAsync(string json, string name = "lesson.video.json")
    {
        Xunit.Assert.True(Vm.OpenFile(Saved(name, json)), string.Join("; ", Messages.Errors));
        await SettleAsync();
        Xunit.Assert.True(Vm.Laid is not null, Vm.Problem ?? Vm.PreviewNote ?? "No preview.");
    }

    /// <summary>Waits until the preview is made of all that was changed.</summary>
    public async Task SettleAsync()
    {
        for (var t = Vm.Settled; ; t = Vm.Settled) { await t; if (t == Vm.Settled) break; }
    }

    /// <summary>Waits for it: a moment, and up to three minutes on a computer that is very busy.</summary>
    public async Task UntilAsync(Func<bool> done, string what, int seconds = 180)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); !done(); await Task.Delay(20))
            if (DateTime.UtcNow > end) throw new TimeoutException("Waited in vain for " + what);
    }

    public void Do(string id)
    {
        Xunit.Assert.True(Vm.Actions[id].CanExecute(), $"\"{id}\" cannot be done now. {Vm.Problem}");
        Vm.Actions[id].Execute();
    }

    public void Dispose()
    {
        Vm.Dispose();
        Dir.Dispose();
    }

    /// <summary>Runs a test on a thread of its own with a message loop, as the app's windows have.</summary>
    /// <param name="listener">Writes down what is said in recordings.</param>
    public static void Run(Func<StudioDesk, Task> test, ISpeechReader? listener = null)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            MadeUpWords.UseChosen();
            var frame = new DispatcherFrame();
            async Task All()
            {
                using var desk = new StudioDesk(listener);
                try { await test(desk); }
                catch (Exception ex) { failed = ex; }
            }
            _ = All().ContinueWith(t => { failed ??= t.Exception?.InnerException; frame.Continue = false; }, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }
}
