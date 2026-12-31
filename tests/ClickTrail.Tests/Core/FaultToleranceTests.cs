using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

internal sealed class FakeResources : IResourceMonitor
{
    public ResourceState State = ResourceState.Plenty;
    public bool Throw;
    public ResourceState Current => Throw ? throw new InvalidOperationException("broken sensor") : State;
}

/// <summary>Fault injection: transient file locks, damaged files, resource pressure, lost hooks, error storms.</summary>
public sealed class FaultToleranceTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static IOException Sharing() => new("in use by another process", unchecked((int)0x80070020));
    private static IOException DiskFull() => new("disk full", unchecked((int)0x80070070));

    // ------------------------------------------------------------------ ResilientIO

    [Fact]
    public void Transient_failures_are_retried_with_growing_back_off()
    {
        int calls = 0;
        var waits = new List<TimeSpan>();
        int result = ResilientIO.Run(() => { if (++calls < 4) throw Sharing(); return 42; }, sleep: waits.Add);
        Assert.Equal(42, result);
        Assert.Equal(4, calls);
        Assert.Equal(new[] { 15, 30, 60 }, waits.Select(w => (int)w.TotalMilliseconds));
    }

    [Fact]
    public void Permanent_failures_are_not_retried()
    {
        int calls = 0;
        Assert.Throws<IOException>(() => ResilientIO.Run(() => { calls++; throw DiskFull(); }, sleep: _ => { }));
        Assert.Equal(1, calls);
        Assert.True(ResilientIO.IsDiskFull(DiskFull()));
    }

    [Fact]
    public void Retrying_gives_up_after_the_attempt_limit()
    {
        int calls = 0;
        Assert.Throws<IOException>(() => ResilientIO.Run(() => { calls++; throw Sharing(); }, attempts: 3, sleep: _ => { }));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void Atomic_write_waits_out_a_real_sharing_lock()
    {
        var path = Path.Combine(_dir.Path, "data.json");
        File.WriteAllText(path, "old");
        var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); // like a virus scanner
        // Let go after 120 ms, on a thread of its own: a timer on the shared thread pool was once held up past the
        // write's half second of retries while the whole suite ran.
        var release = new Thread(() => { Thread.Sleep(120); holder.Dispose(); }) { IsBackground = true };
        release.Start();
        ResilientIO.WriteAtomic(path, s => s.Write(Encoding.UTF8.GetBytes("new")));
        release.Join();
        Assert.Equal("new", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_file_that_cannot_be_written_whole_leaves_the_old_one()
    {
        const string mine = "mine: Übung, हिन्दी";
        var path = Path.Combine(_dir.Path, "mine.json");
        ResilientIO.WriteText(path, mine);
        Assert.Equal(Encoding.UTF8.GetBytes(mine), File.ReadAllBytes(path));
        Assert.Throws<IOException>(() => ResilientIO.WriteAtomic(path, s => { s.Write("the new"u8); throw DiskFull(); }));
        Assert.Equal(mine, File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_dir.Path)));
    }

    /// <summary>Where a file is written without waiting for the disk: a log, what lives for a moment, and what can be made again.</summary>
    private static readonly string[] MayBeLost =
    {
        "App.xaml.cs", "AppPaths.cs", "AudioFiles.cs", "ClipWatcher.cs", "CodeBuild.cs", "EffectSheet.cs", "ImageResizer.cs", "McpServer.cs",
        "ModelFiles.cs", "ProblemReport.cs", "RenderCache.cs", "VideoWriter.Footage.cs",
    };

    [Fact]
    public void What_somebody_made_is_only_written_in_a_way_that_cannot_lose_it()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "ClickTrail.Core"))) root = root.Parent;
        Assert.True(root is not null, "The program's own files were not found.");
        var direct = new System.Text.RegularExpressions.Regex(@"\bFile\.(WriteAll\w+|AppendAll\w+|Create|CreateText|OpenWrite)\(");
        var found = Directory.EnumerateFiles(Path.Combine(root!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && direct.IsMatch(File.ReadAllText(f))).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();
        Assert.True(found.Except(MayBeLost).Count() == 0, "Write these with ResilientIO.WriteText or WriteAtomic: " + string.Join(", ", found.Except(MayBeLost)));
        Assert.Equal(MayBeLost.Order(StringComparer.Ordinal), found);
    }

    // ------------------------------------------------------------------ salvage

    private (FileRecordingStore Store, RecordingSession Session) SessionWithJournal(int steps)
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero) };
        store.Create(s);
        for (int n = 1; n <= steps; n++)
        {
            var step = new RecordedStep
            {
                Number = n, Description = "step " + n, Elapsed = TimeSpan.FromSeconds(n),
                Timestamp = s.StartedAt + TimeSpan.FromSeconds(n), ScreenshotStatus = ScreenshotStatus.Disabled,
            };
            s.Steps.Add(step);
            store.AppendStep(s.Id, step);
        }
        return (store, s);
    }

    [Fact]
    public void Damaged_summary_is_rebuilt_from_the_step_journal()
    {
        var (store, s) = SessionWithJournal(3);
        File.WriteAllText(Path.Combine(store.SessionFolder(s.Id), FileRecordingStore.MetadataFile), "{\"id\": \"trunc");
        var loaded = store.Load(s.Id);
        Assert.NotNull(loaded);
        Assert.True(loaded!.RebuiltFromJournal);
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, loaded.Steps.Select(x => x.Description));
        Assert.Equal(s.StartedAt, loaded.StartedAt);
        Assert.False(loaded.IsSaved);
    }

    [Fact]
    public void Missing_summary_falls_back_to_a_complete_temporary_copy()
    {
        var (store, s) = SessionWithJournal(1);
        var meta = Path.Combine(store.SessionFolder(s.Id), FileRecordingStore.MetadataFile);
        s.Title = "from temp";
        store.Save(s);
        File.Move(meta, meta + ".tmp"); // a crash between writing the temp file and renaming it
        var loaded = store.Load(s.Id)!;
        Assert.Equal("from temp", loaded.Title);
        Assert.False(loaded.RebuiltFromJournal);
    }

    [Fact]
    public void Damaged_summary_without_steps_is_skipped_not_thrown()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        store.Create(s);
        File.WriteAllText(Path.Combine(store.SessionFolder(s.Id), FileRecordingStore.MetadataFile), "");
        Assert.Null(store.Load(s.Id));
    }

    // ------------------------------------------------------------------ resource policy

    [Theory]
    [InlineData(4000L, 40, 10_000L, ResourceLevel.Normal)]
    [InlineData(700L, 40, 10_000L, ResourceLevel.Constrained)]
    [InlineData(4000L, 93, 10_000L, ResourceLevel.Constrained)]
    [InlineData(150L, 99, 10_000L, ResourceLevel.LowMemory)]
    [InlineData(4000L, 40, 100L, ResourceLevel.LowDisk)]
    [InlineData(150L, 99, 100L, ResourceLevel.LowDisk)]
    public void Resource_levels_follow_the_thresholds(long memMb, int load, long diskMb, ResourceLevel expected)
        => Assert.Equal(expected, ResourcePolicy.Evaluate(new ResourceState(memMb * ResourcePolicy.MB, load, diskMb * ResourcePolicy.MB)));

    [Fact]
    public void Frames_in_flight_shrink_under_pressure()
    {
        Assert.Equal(4, ResourcePolicy.MaxFramesInFlight(ResourceLevel.Normal, 4));
        Assert.Equal(1, ResourcePolicy.MaxFramesInFlight(ResourceLevel.Constrained, 4));
        Assert.Equal(0, ResourcePolicy.MaxFramesInFlight(ResourceLevel.LowMemory, 4));
        Assert.Null(ResourcePolicy.PausedReason(ResourceLevel.Constrained));
        Assert.Contains("disk", ResourcePolicy.PausedReason(ResourceLevel.LowDisk));
    }

    [Fact]
    public async Task Low_disk_keeps_recording_steps_but_pauses_screenshots_and_recovers()
    {
        var resources = new FakeResources { State = new ResourceState(long.MaxValue, 10, 50 * ResourcePolicy.MB) };
        var input = new FakeInputService();
        var store = new FileRecordingStore(_dir.Path);
        var service = new RecordingService(input, new FakeWindows(), new FakeInspector(), new FakeCapture(), new FakeEncoder(), store,
            new InMemorySettingsService(), new FakeClock(), resources: resources);
        var levels = new List<ResourceLevel>();
        service.ResourceLevelChanged += (_, l) => levels.Add(l);

        await service.StartAsync();
        input.Current.RightClick(x: 1);
        await WaitForPending(input);
        resources.State = ResourceState.Plenty;
        await Task.Delay(SystemResourceMonitor.SampleInterval); // irrelevant for the fake, kept for realism
        input.Current.RightClick(x: 2);
        var session = await service.StopAsync();

        Assert.Equal(2, session.Steps.Count);
        Assert.Equal(ScreenshotStatus.Failed, session.Steps[0].ScreenshotStatus);
        Assert.Contains("disk is almost full", session.Steps[0].ScreenshotNote);
        Assert.Equal(ScreenshotStatus.Captured, session.Steps[1].ScreenshotStatus);
        Assert.Equal(new[] { ResourceLevel.LowDisk, ResourceLevel.Normal }, levels);
        service.CloseSession(deleteData: true);
    }

    [Fact]
    public async Task A_broken_resource_sensor_never_stops_screenshots()
    {
        var resources = new FakeResources { Throw = true };
        var input = new FakeInputService();
        var service = new RecordingService(input, new FakeWindows(), new FakeInspector(), new FakeCapture(), new FakeEncoder(),
            new FileRecordingStore(_dir.Path), new InMemorySettingsService(), new FakeClock(), resources: resources);
        await service.StartAsync();
        input.Current.RightClick();
        var session = await service.StopAsync();
        Assert.Equal(ScreenshotStatus.Captured, Assert.Single(session.Steps).ScreenshotStatus);
        service.CloseSession(deleteData: true);
    }

    private static async Task WaitForPending(FakeInputService input)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (input.Current.Pending > 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        await Task.Delay(100);
    }

    [Fact]
    public void System_monitor_reports_real_values_and_caches_them()
    {
        var monitor = new SystemResourceMonitor(_dir.Path);
        var a = monitor.Current;
        Assert.True(a.AvailableMemoryBytes > 0 && a.AvailableMemoryBytes < long.MaxValue);
        Assert.InRange(a.MemoryLoadPercent, 0, 100);
        Assert.True(a.FreeDiskBytes > 0);
        Assert.Equal(a, monitor.Current); // within the sample interval: the cached value
    }

    // ------------------------------------------------------------------ hook watchdog

    [Theory]
    [InlineData(10_000u, 10_000u, 12_000u, false)]  // the hook saw the latest input
    [InlineData(10_000u, 9_900u, 12_000u, false)]   // within 250 ms: normal callback latency
    [InlineData(10_000u, 5_000u, 12_000u, true)]    // input 2 s ago that no callback saw
    [InlineData(10_000u, 5_000u, 10_500u, false)]   // too recent to judge yet
    [InlineData(10_000u, 5_000u, 90_000u, false)]   // old input (idle user): nothing to judge
    [InlineData(500u, 4_294_966_000u, 2_600u, true)] // tick count wrapped around
    public void Lost_hooks_are_detected(uint lastInput, uint lastCallback, uint now, bool lost)
        => Assert.Equal(lost, LowLevelInputObservationService.HooksLost(lastInput, lastCallback, now));

    // ------------------------------------------------------------------ error storms

    [Fact]
    public void First_error_is_shown_repeats_are_logged_and_a_burst_is_a_storm_once()
    {
        var t = new ErrorThrottle();
        var now = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(ErrorThrottle.Reaction.Show, t.Register(now));
        Assert.Equal(ErrorThrottle.Reaction.LogOnly, t.Register(now.AddSeconds(1)));
        var reactions = Enumerable.Range(2, ErrorThrottle.StormCount).Select(i => t.Register(now.AddMilliseconds(1000 + i * 100))).ToList();
        Assert.Single(reactions, r => r == ErrorThrottle.Reaction.Storm);
        Assert.Equal(ErrorThrottle.Reaction.Show, t.Register(now.AddMinutes(5))); // calm again later
    }

    // ------------------------------------------------------------------ bounded image cache

    [Fact]
    public void Image_cache_is_bounded_least_recently_used_and_notices_rewritten_files()
    {
        StaTest.Run(() =>
        {
            var cache = new ThumbnailCache(2);
            var files = Enumerable.Range(1, 3).Select(i => Path.Combine(_dir.Path, $"{i}.png")).ToList();
            foreach (var f in files) File.WriteAllText(f, "x");
            int loads = 0;
            System.Windows.Media.Imaging.BitmapSource Load(string _) { loads++; return System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4); }

            cache.Get(files[0], Load);
            cache.Get(files[1], Load);
            cache.Get(files[0], Load);           // hit; files[1] is now least recently used
            cache.Get(files[2], Load);           // evicts files[1]
            Assert.Equal(3, loads);
            Assert.Equal(2, cache.Count);
            cache.Get(files[0], Load);           // still cached
            Assert.Equal(3, loads);
            cache.Get(files[1], Load);           // was evicted: decoded again
            Assert.Equal(4, loads);

            File.SetLastWriteTimeUtc(files[1], DateTime.UtcNow.AddMinutes(1)); // replaced (e.g. redacted)
            cache.Get(files[1], Load);
            Assert.Equal(5, loads);
            Assert.Null(cache.Get(Path.Combine(_dir.Path, "missing.png"), Load));
            Assert.Equal(5, loads); // a missing file is never decoded
        });
    }
}
