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

/// <summary>The video editor without its window: made-up sound, dialogs and microphone, real drawing, and a folder of its own.</summary>
internal sealed class StudioDesk : IDisposable
{
    public readonly TempDir Dir = new();
    public readonly FakeMessages Messages = new();
    public readonly FakeFiles Files = new();
    public readonly NullShell Shell = new();
    public readonly FakePlayer Player = new();
    public readonly FakeMicrophone Microphone = new();
    public DateTime Now = new(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc);
    public readonly StudioServices Services;
    public readonly StudioViewModel Vm;
    public readonly List<(int Width, int Height)> Drawn = new();

    private StudioDesk(ISpeechReader? listener)
    {
        var video = new VideoWriter(new ToneNarrator(), listener);
        Services = new StudioServices(video, video, Messages, Files, Shell, () => Player, Microphone, At("data")) { Rest = TimeSpan.Zero, VoiceRest = TimeSpan.Zero, Now = () => Now };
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

    public async Task UntilAsync(Func<bool> done, string what, int seconds = 60)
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
