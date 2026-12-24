using System.Diagnostics;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// How much memory a video takes to make, however long it is. The videos of hours are made only when asked for: set
/// CT_LONG to their lengths in hours ("0.17;1;3").
/// </summary>
public sealed class LongRenderTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private void Say(string text)
    {
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable("CT_SAY") is { Length: > 0 } file) File.AppendAllText(file, text + Environment.NewLine);
    }

    /// <summary>Speaks each word as a short tone of its own.</summary>
    private sealed class Teller : INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };

        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            const int rate = 22_050;
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var samples = new short[(int)(words.Length * 0.4 * rate)];
            for (int i = 0; i < samples.Length; i++)
            {
                double t = i / (double)rate, within = t % 0.4;
                double hz = 150 + words[Math.Min(words.Length - 1, (int)(t / 0.4))].Length * 11;
                samples[i] = within < 0.3 ? (short)(6000 * Math.Sin(2 * Math.PI * hz * t) * Math.Sin(within / 0.3 * Math.PI)) : (short)0;
            }
            return Task.FromResult<PcmAudio?>(new PcmAudio(rate, samples));
        }
    }

    /// <summary>The most memory in use in each step of a render.</summary>
    private sealed class Watcher : IRenderProgress, IDisposable
    {
        private readonly Process _me = Process.GetCurrentProcess();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _watching;
        private readonly Stopwatch _time = Stopwatch.StartNew();
        private volatile string _step = "before";
        public List<string> Steps { get; } = new() { "before" };
        public Dictionary<string, (long Private, long Managed, double From, double To)> Most { get; } = new();

        public Watcher()
        {
            _watching = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested) { Look(); await Task.Delay(100); }
            });
        }

        public void Look()
        {
            lock (Most)
            {
                _me.Refresh();
                var was = Most.GetValueOrDefault(_step, (0, 0, _time.Elapsed.TotalSeconds, 0));
                Most[_step] = (Math.Max(was.Item1, _me.PrivateMemorySize64), Math.Max(was.Item2, GC.GetTotalMemory(false)), was.Item3, _time.Elapsed.TotalSeconds);
            }
        }

        public void Begin(string step, string unit, int total) { lock (Most) { _step = step; if (!Steps.Contains(step)) Steps.Add(step); } }
        public void Report(int value) { }
        public void Dispose() { _stop.Cancel(); _watching.Wait(); _me.Dispose(); }
    }

    /// <summary>A course of <paramref name="hours"/>: cards, code, a terminal and pictures by turns, spoken over, with music and sounds.</summary>
    private VideoComposition Course(double hours)
    {
        var c = new VideoComposition
        {
            Title = "A long course",
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 },
            Voice = new VoiceLayer { Effects = true },
            Music = new MusicLayer { Style = "calm" },
        };
        int scenes = (int)Math.Round(hours * 3600 / 30);
        for (int i = 0; i < scenes; i++)
        {
            var scene = (i % 4) switch
            {
                0 => new Scene { Kind = SceneKind.Card, Title = $"Part {i / 4 + 1}", Subtitle = "What it is, and where it is used" },
                1 => new Scene { Kind = SceneKind.Code, Title = $"Example{i}.cs", TypingSeconds = 14, Code = string.Join('\n', Enumerable.Range(0, 9).Select(k => $"var value{i + k} = Work({i * k}); // step {k}")) },
                2 => new Scene { Kind = SceneKind.Terminal, Title = "Terminal", Steps = { new SceneStep { Command = $"run {i}", Output = Enumerable.Range(0, 6).Select(k => $"line {k} of run {i}").ToList() } } },
                _ => new Scene { Kind = SceneKind.Image, Title = $"Picture {i}", Image = Picture(i) },
            };
            if (i % 20 == 0) scene.Chapter = $"Chapter {i / 20 + 1}";
            scene.Narration = string.Join(' ', Enumerable.Range(0, 62).Select(k => new[] { "this", "is", "the", "value", "of", "number", "and", "here", "again" }[(i * 7 + k * k) % 9]));
            scene.Seconds = 30;
            c.Scenes.Add(scene);
        }
        return c;
    }

    /// <summary>A picture of its own for every fourth scene, as large as a screen.</summary>
    private string Picture(int number)
    {
        var path = Path.Combine(_dir.Path, $"picture-{number}.png");
        if (File.Exists(path)) return path;
        const int w = 1280, h = 720;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int p = (y * w + x) * 4;
                (pixels[p], pixels[p + 1], pixels[p + 2], pixels[p + 3]) = ((byte)(x / 5 + number), (byte)(y / 3), (byte)((x ^ y) / 6 + number * 3), 255);
            }
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4)));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    private (double Minutes, long Most, double Seconds) Make(double hours)
    {
        var c = Course(hours);
        Assert.Empty(c.Validate());
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        var file = Path.Combine(_dir.Path, $"long-{hours}.mp4");
        using var watcher = new Watcher();
        watcher.Look();
        long before = watcher.Most["before"].Private;
        var time = Stopwatch.StartNew();
        double minutes, sound;
        int frames;
        using (var fs = File.Create(file))
        using (var made = new VideoWriter(new Teller()) { CacheFolder = null }.WriteComposition(fs, c, null, new Dictionary<int, string>(), false, watcher, CancellationToken.None))
        {
            (minutes, sound, frames) = (made.Timeline.Duration / 60, made.SoundSeconds!.Value, made.Timeline.FrameCount);
            Say($"{minutes:0} minutes of video ({made.Timeline.FrameCount} frames, {c.Scenes.Count} scenes) made in {time.Elapsed.TotalMinutes:0.0} minutes, {fs.Length / 1048576.0:0} MB; before it: {before / 1048576.0:0} MB in use");
        }
        Assert.Null(Mp4Pieces.SyncProblem(file, frames, 15, sound));
        foreach (var step in watcher.Steps.Where(watcher.Most.ContainsKey))
            Say($"    {step}: at most {watcher.Most[step].Private / 1048576.0:0} MB in use, {watcher.Most[step].Managed / 1048576.0:0} MB of it objects; from {watcher.Most[step].From:0} to {watcher.Most[step].To:0} s");
        File.Delete(file);
        return (minutes, watcher.Most.Values.Max(m => m.Private) - before, time.Elapsed.TotalSeconds);
    }

    [Fact]
    public void A_video_of_hours_takes_no_more_memory_than_a_short_one()
    {
        if (Environment.GetEnvironmentVariable("CT_LONG") is not { Length: > 0 } asked) return;
        var made = asked.Split(';').Select(h => Make(double.Parse(h, System.Globalization.CultureInfo.InvariantCulture))).ToList();
        foreach (var m in made) Say($"{m.Minutes:0} minutes: {m.Most / 1048576.0:0} MB more than before it");
        Assert.True(made[^1].Most < made[0].Most * 1.6 + (300L << 20), $"{made[^1].Most / 1048576.0:0} MB against {made[0].Most / 1048576.0:0} MB");
    }
}
