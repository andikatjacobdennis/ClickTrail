using System.IO.Pipes;
using System.Reflection;
using System.Windows.Threading;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What ClickTrail sets up, it lets go of: drawing threads, the screen video's file after a failure, the copy that
/// answers later launches. And nothing waits or spins for nothing.
/// </summary>
public sealed class LeakAndHangTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static VideoComposition Cards(double seconds = 20) => new()
    {
        Canvas = { Resolution = "HD", Fps = 30, ProgressBar = true },
        Scenes = { new Scene { Kind = SceneKind.Card, Title = "One", Seconds = seconds } },
    };

    private static Thread ThreadOf(CompositionRenderer r) =>
        (Thread)typeof(CompositionRenderer).GetField("_thread", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(r)!;

    [Fact]
    public async Task A_drawer_thread_lets_go_of_what_drawing_set_up_on_it()
    {
        var r = new CompositionRenderer(new CompositionTimeline(Cards()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        await r.RenderAsync(3);
        var dispatcher = Dispatcher.FromThread(ThreadOf(r));
        Assert.NotNull(dispatcher);   // drawing made one
        r.Dispose();
        Assert.True(dispatcher!.HasShutdownFinished, "the thread's dispatcher (and its hidden window) outlives the drawer");
    }

    [Fact]
    public async Task Stopping_a_drawer_gives_up_frames_not_yet_begun()
    {
        var r = new CompositionRenderer(new CompositionTimeline(Cards()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        await r.RenderAsync(0);
        // Each frame moves the progress bar, so none is a copy of the one before.
        var frames = Enumerable.Range(1, 120).Select(f => r.RenderAsync(f)).ToList();
        var stopped = System.Diagnostics.Stopwatch.StartNew();
        r.Dispose();
        stopped.Stop();
        await Task.WhenAll(frames.Select(f => f.ContinueWith(_ => { })));
        Assert.DoesNotContain(frames, f => f.IsFaulted);
        int given = frames.Count(f => f.IsCanceled);
        Assert.True(given > 60, $"only {given} of 120 queued frames given up; stopping took {stopped.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_screen_video_that_fails_part_way_still_lets_go_of_its_file()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        int grabs = 0;
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorder = new ScreenVideoRecorder { GrabFrame = g => ++grabs <= 10 ? g.Grab() : throw new IOException("The screen went away.") };
        recorder.Failed += (_, ex) => failed.TrySetResult(ex);
        recorder.Start(path, DisplayInfo.GetMonitors()[0].Bounds, VideoOptions.Defaults with { Resolution = "VGA", FramesPerSecond = 15 });
        Assert.Equal("The screen went away.", (await failed.Task.WaitAsync(TimeSpan.FromSeconds(30))).Message);
        await Task.Delay(1000);   // the encoder winds down after the failure
        Assert.True(recorder.IsRecording, "after a failure the recorder must still be stopped: stopping lets go of the file");
        double seconds = await recorder.StopAsync();
        Assert.False(recorder.IsRecording);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // nothing holds it
        // What was recorded until then is kept: ten pictures, of which a busy computer leaves some more time to each.
        Assert.InRange(recorder.EndsEarlyAt!.Value, 0.6, seconds - 0.5);
        Assert.Equal(recorder.EndsEarlyAt.Value, ClickTrail.Core.Video.Mp4Pieces.Read(path)[0].Seconds, 3);
        recorder.Dispose();
    }

    [Fact]
    public async Task A_screen_video_that_cannot_start_leaves_nothing_behind_and_the_next_one_starts()
    {
        using var recorder = new ScreenVideoRecorder();
        var area = DisplayInfo.GetMonitors()[0].Bounds;
        var options = VideoOptions.Defaults with { Resolution = "VGA", FramesPerSecond = 15 };
        Assert.Throws<DirectoryNotFoundException>(() => recorder.Start(Path.Combine(_dir.Path, "no such folder", "a.mp4"), area, options));
        Assert.False(recorder.IsRecording);
        var path = Path.Combine(_dir.Path, "b.mp4");
        recorder.Start(path, area, options);
        Assert.True(recorder.IsRecording);
        await recorder.StopAsync();
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    /// <summary>Runs <paramref name="body"/> on a thread of its own (a claim belongs to the thread that made it).</summary>
    private static Thread OnThread(Action body)
    {
        var t = new Thread(() => body()) { IsBackground = true };
        t.Start();
        return t;
    }

    [Fact]
    public void A_launch_that_gets_no_answer_waits_for_the_running_copy_to_close_and_takes_its_place()
    {
        string name = "test-" + Guid.NewGuid();
        using var claimed = new ManualResetEventSlim();
        using var close = new ManualResetEventSlim();
        var first = OnThread(() =>
        {
            using var one = SingleInstance.Claim(name);
            Assert.True(one.IsFirst);
            claimed.Set();
            close.Wait();
        });
        claimed.Wait();
        using var second = SingleInstance.Claim(name);
        Assert.False(second.IsFirst);
        Assert.False(second.Forward(new[] { "/start" }, timeoutMs: 200));   // the first is not listening
        Assert.False(second.TakeOver(TimeSpan.FromMilliseconds(200)));      // and is still running: no second copy
        close.Set();
        Assert.True(second.TakeOver(TimeSpan.FromSeconds(10)));               // it closed: this one carries on
        Assert.True(second.IsFirst);
        first.Join();
    }

    [Fact]
    public void A_launch_takes_the_place_of_a_copy_that_ended_without_letting_go()
    {
        string name = "test-" + Guid.NewGuid();
        OnThread(() => Assert.True(SingleInstance.Claim(name).IsFirst)).Join();   // ends holding the claim
        using var next = SingleInstance.Claim(name);
        Assert.True(next.TakeOver(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Listening_for_later_launches_waits_after_an_error_instead_of_spinning()
    {
        using var one = SingleInstance.Claim("test-" + Guid.NewGuid());
        one.GetType().GetProperty("RetryAfter", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(one, TimeSpan.FromMilliseconds(200));
        // Another pipe of the same name, allowing one instance only: listening cannot make its own.
        using var taken = new NamedPipeServerStream(one.PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
        int errors = 0;
        one.Listen(_ => { }, (_, _) => Interlocked.Increment(ref errors));
        await Task.Delay(1000);
        Assert.InRange(Volatile.Read(ref errors), 1, 10);
    }

    [Fact]
    public async Task A_later_launch_hands_its_arguments_to_the_running_copy()
    {
        string name = "test-" + Guid.NewGuid();
        using var one = SingleInstance.Claim(name);
        var got = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        one.Listen(args => got.TrySetResult(args));
        string[]? sent = null;
        OnThread(() =>
        {
            using var two = SingleInstance.Claim(name);
            if (!two.IsFirst && two.Forward(new[] { "/stop", "/output", "x.zip" })) sent = new[] { "ok" };
        }).Join();
        Assert.NotNull(sent);
        Assert.Equal(new[] { "/stop", "/output", "x.zip" }, await got.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_process_name_is_found_once_and_a_missing_process_has_none()
    {
        ProcessNames.Forget();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Assert.Equal(me.ProcessName, ProcessNames.Of(me.Id));
        Assert.Equal(me.ProcessName, ProcessNames.Of(me.Id));
        Assert.Null(ProcessNames.Of(int.MaxValue - 1));
    }
}
