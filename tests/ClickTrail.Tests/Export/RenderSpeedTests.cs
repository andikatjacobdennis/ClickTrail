using System.Diagnostics;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Faster rendering that makes the same video: repeated frames copied, and narration kept for next time.</summary>
[Collection("Kept speech")]   // tests that choose where speech is kept run one after the other
public sealed class RenderSpeedTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class CountingNarrator : INarrator
    {
        public int Calls;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            var s = new short[2400 + text.Length];
            for (int i = 0; i < s.Length; i++) s[i] = (short)(i * 7 % 3000 - 1500);
            return Task.FromResult<PcmAudio?>(new PcmAudio(24_000, s));
        }
    }

    private static VideoComposition Busy() => new()
    {
        Canvas = new CanvasLayer { Width = 640, Height = 360, Fps = 10, ProgressBar = true, TransitionSeconds = 0.5 },
        Presenter = new PresenterLayer { Style = "mascot", Appears = PresenterAppearance.Always },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "First", Subtitle = "a card", Seconds = 1.5 },
            new Scene { Kind = SceneKind.Card, Title = "Second", Seconds = 1.5, Transition = TransitionKind.Slide,
                        Overlays = { new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Start = 0.2 } } },
            new Scene { Kind = SceneKind.Code, Code = "var x = 1;\nConsole.WriteLine(x);", Seconds = 1.5, Transition = TransitionKind.Wipe },
        },
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Frames_copied_because_they_repeat_match_frames_drawn_afresh(bool presenter)
    {
        var c = Busy();
        c.Canvas.ProgressBar = false;
        if (!presenter) c.Presenter = null;
        var t = new CompositionTimeline(c);
        var speech = Enumerable.Range(0, t.FrameCount + 1).Select(i => i < 8 ? 0.6f : 0f).ToArray();
        var none = new Dictionary<int, PixelPoint?>();
        using var drawn = new CompositionRenderer(t, new Dictionary<int, string>(), none, speech: speech) { ReuseRepeats = false };
        using var reused = new CompositionRenderer(t, new Dictionary<int, string>(), none, speech: speech);
        for (int f = 0; f < t.FrameCount; f++)
        {
            var a = await drawn.RenderAsync(f);
            var b = await reused.RenderAsync(f);
            Assert.True(a.AsSpan().SequenceEqual(b), $"frame {f} differs");
        }
        Assert.Equal(0, drawn.Reused);
        if (!presenter) Assert.True(reused.Reused > t.FrameCount / 3, $"only {reused.Reused} of {t.FrameCount} frames copied");
    }

    [Fact]
    public void Narration_is_spoken_once_and_reused_for_the_same_words_voice_and_pace()
    {
        var (folder, any) = (SpeechCache.Folder, SpeechCache.AnyNarrator);
        SpeechCache.Folder = Path.Combine(_dir.Path, "speech");
        SpeechCache.AnyNarrator = true;
        try
        {
            var n = new CountingNarrator();
            var first = SpeechCache.Speak(n, "Hello there.", "Test voice", 1, default)!;
            var again = SpeechCache.Speak(n, "Hello there.", "Test voice", 1, default)!;
            Assert.Equal(1, n.Calls);
            Assert.Equal(first.SampleRate, again.SampleRate);
            Assert.Equal(first.Samples, again.Samples);
            SpeechCache.Speak(n, "Hello there!", "Test voice", 1, default);   // other words
            SpeechCache.Speak(n, "Hello there.", "Other voice", 1, default);  // another voice
            SpeechCache.Speak(n, "Hello there.", "Test voice", 1.1, default); // another pace
            Assert.Equal(4, n.Calls);
            Assert.Equal(4, Directory.GetFiles(SpeechCache.Folder, "*.wav").Length);
        }
        finally
        {
            (SpeechCache.Folder, SpeechCache.AnyNarrator) = (folder, any);
        }
    }

    [Fact]
    public void Narrators_other_than_this_computers_voices_are_not_kept()
    {
        var folder = SpeechCache.Folder;
        SpeechCache.Folder = Path.Combine(_dir.Path, "speech");
        try
        {
            var n = new CountingNarrator();
            SpeechCache.Speak(n, "Hello.", null, 1, default);
            SpeechCache.Speak(n, "Hello.", null, 1, default);
            Assert.Equal(2, n.Calls);
            Assert.False(Directory.Exists(SpeechCache.Folder));
        }
        finally
        {
            SpeechCache.Folder = folder;
        }
    }

    /// <summary>Test narrator that says how it speaks, and takes a moment over it.</summary>
    private sealed class SlowNarrator : INarrator
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Said = new();
        public string? How = "tone 1";
        public string? Broken;
        public Action<string>? Speaking;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public string? Recipe(string text, string? voice, double pace) => How;
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public async Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
        {
            Said.Enqueue(text);
            Speaking?.Invoke(text);
            await Task.Delay(30, ct);
            if (text == Broken) throw new InvalidOperationException("No breath left.");
            return new PcmAudio(24_000, Enumerable.Range(0, 12_000).Select(i => (short)(i * 7 % 3000 - 1500)).ToArray());
        }
    }

    private async Task WithSpeechKept(Func<Task> test)
    {
        var (folder, any) = (SpeechCache.Folder, SpeechCache.AnyNarrator);
        (SpeechCache.Folder, SpeechCache.AnyNarrator) = (Path.Combine(_dir.Path, "speech"), true);
        try { await test(); }
        finally { (SpeechCache.Folder, SpeechCache.AnyNarrator) = (folder, any); }
    }

    private static VideoPlaylist Series(params string[] words) => new()
    {
        Title = "Series",
        Videos = words.Select((w, i) => new VideoComposition
        {
            Title = "Part " + (i + 1),
            Canvas = new CanvasLayer { Width = 320, Height = 240, Fps = 15 },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = w, Narration = w + " one." }, new Scene { Kind = SceneKind.Card, Title = w, Narration = w + " two." } },
        }).ToList(),
    };

    [Fact]
    public Task Words_wanted_twice_at_once_are_spoken_once() => WithSpeechKept(async () =>
    {
        var n = new SlowNarrator();
        var both = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => SpeechCache.Speak(n, "Together.", "Test voice", 1, default)!)));
        Assert.Single(n.Said);
        Assert.All(both, b => Assert.Equal(both[0].Samples, b.Samples));
    });

    [Fact]
    public void Kept_speech_depends_on_how_it_is_made_not_on_the_build_when_the_narrator_says_how()
    {
        var n = new SlowNarrator();
        var first = SpeechCache.Key(n, "Hello.", "Test voice", 1);
        Assert.Equal(first, SpeechCache.Key(n, "Hello.", "Test voice", 1));
        n.How = "tone 2";
        Assert.NotEqual(first, SpeechCache.Key(n, "Hello.", "Test voice", 1));
        n.How = null; // cannot say: the build counts instead
        Assert.NotEqual(first, SpeechCache.Key(n, "Hello.", "Test voice", 1));
    }

    [Fact]
    public Task A_playlist_speaks_the_next_videos_while_one_is_made_and_nothing_twice() => WithSpeechKept(async () =>
    {
        var n = new SlowNarrator();
        var folder = Path.Combine(_dir.Path, "series");
        bool ahead = false;
        // The last video's words are being spoken before the first video is finished.
        n.Speaking = text => ahead |= text.StartsWith("Three", StringComparison.Ordinal) && !File.Exists(Path.Combine(folder, "02 - Part 2.mp4"));
        var made = await new ClickTrail.Export.Ai.VideoStudio(new VideoWriter(n) { CacheFolder = null }).RenderPlaylistAsync(Series("One", "Two", "Three"), folder, overwrite: false);
        Assert.Equal(3, made.Count);
        Assert.True(ahead);
        Assert.Equal(6, n.Said.Count);
        Assert.Equal(6, n.Said.Distinct().Count());
    });

    [Fact]
    public Task Words_that_cannot_be_spoken_ahead_fail_their_own_video_not_the_ones_before() => WithSpeechKept(async () =>
    {
        var n = new SlowNarrator { Broken = "Two one." };
        var folder = Path.Combine(_dir.Path, "broken");
        await Assert.ThrowsAnyAsync<Exception>(() => new ClickTrail.Export.Ai.VideoStudio(new VideoWriter(n) { CacheFolder = null })
            .RenderPlaylistAsync(Series("One", "Two"), folder, overwrite: false));
        Assert.True(File.Exists(Path.Combine(folder, "01 - Part 1.mp4")));
        Assert.False(File.Exists(Path.Combine(folder, "02 - Part 2.mp4")));
    });

    [Fact]
    public Task A_stopped_playlist_stops_speaking_ahead_too() => WithSpeechKept(async () =>
    {
        using var stop = new CancellationTokenSource();
        var n = new SlowNarrator { Speaking = text => { if (text == "Two one.") stop.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ClickTrail.Export.Ai.VideoStudio(new VideoWriter(n) { CacheFolder = null })
            .RenderPlaylistAsync(Series("One", "Two", "Three", "Four"), Path.Combine(_dir.Path, "stopped"), overwrite: false, ct: stop.Token));
        int said = n.Said.Count;
        await Task.Delay(150);
        Assert.Equal(said, n.Said.Count);
        Assert.DoesNotContain("Four two.", n.Said);
    });

    /// <summary>
    /// Speech made by natural voices is kept between builds, so a change to how it is finished must be told apart by
    /// its version. When this fails: raise <see cref="NaturalVoices.Finish"/>, and put the new hash here.
    /// </summary>
    [Fact]
    public void A_change_to_how_natural_speech_is_finished_raises_its_version()
    {
        static float[] Tone(int length, double gain) => Enumerable.Range(0, length)
            .Select(i => i < 900 || i > length - 700 ? 0f : (float)(gain * ((i * 37 % 200) / 100.0 - 1))).ToArray();
        var clip = NaturalVoices.Joined(new[] { ("One.", Tone(9000, 0.3), 0.45), ("Two.", Tone(7000, 0.9), 0.8), ("Three.", Tone(5000, 0.05), 0.0) }, 24_000)!;
        // A little rounding is allowed for: the hash is of the sound to about 0.1%.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(clip.Samples.Select(s => (short)Math.Round(s / 32.0)).ToArray().AsSpan())))[..16];
        Assert.Equal((1, clip.Samples.Length, "C092AD26C0AF3462"), (NaturalVoices.Finish, clip.Samples.Length, hash));
        Assert.Null(NaturalVoices.Joined(new[] { ("One.", new float[100], 0.5) }, 24_000));
    }

    /// <summary>
    /// With CT_SPEED_JSON set to a composition (and CT_SPEED_FRAMES to how many frames, 600 by default), draws runs of
    /// frames from across the video with every frame drawn, then with repeated frames copied, checks the frames are
    /// the same, and writes the speeds to speed.txt beside the composition.
    /// </summary>
    [Fact]
    public async Task Speed_with_and_without_copying_repeated_frames_on_a_real_video()
    {
        if (Environment.GetEnvironmentVariable("CT_SPEED_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        int count = int.TryParse(Environment.GetEnvironmentVariable("CT_SPEED_FRAMES"), out var c) ? c : 600;
        var video = VideoComposition.FromJson(File.ReadAllText(json));
        video.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        var spoken = new Dictionary<int, double>();
        for (int i = 0; i < video.Scenes.Count; i++)
            if (video.Scenes[i].Narration is { Length: > 0 } n) spoken[i] = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / 2.3;
        var t = new CompositionTimeline(video, spoken);
        var speech = new float[t.FrameCount + 1];
        for (int i = 0; i < speech.Length; i++) speech[i] = (float)(0.5 + 0.5 * Math.Sin(i * 0.7)); // the presenter moves while talking
        var none = new Dictionary<int, PixelPoint?>();
        // Runs of 30 frames in a row, spread over the whole video, as the encoder asks for them.
        var frames = Enumerable.Range(0, count / 30).SelectMany(k => Enumerable.Range((int)((long)t.FrameCount * k / (count / 30)), 30)).ToArray();

        var report = new List<string> { $"{frames.Length} frames of {t.FrameCount:N0}, {video.Size.Width} x {video.Size.Height}" };
        byte[][]? reference = null;
        foreach (bool reuse in new[] { false, true })
        {
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), none, speech: speech) { ReuseRepeats = reuse };
            await r.RenderAsync(frames[^1]); // warm up: fonts and a first picture
            var clock = Stopwatch.StartNew();
            var made = new byte[frames.Length][];
            for (int k = 0; k < frames.Length; k++) made[k] = await r.RenderAsync(frames[k]);
            double fps = frames.Length / clock.Elapsed.TotalSeconds;
            int differ = reference is null ? 0 : Enumerable.Range(0, made.Length).Count(k => !made[k].AsSpan().SequenceEqual(reference[k]));
            report.Add($"{(reuse ? "repeats copied" : "all drawn")}: {fps:0.0} frames a second, {r.Reused} copied, frames that differ: {differ}");
            reference ??= made;
        }
        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(json))!, "speed.txt"), report);
    }

    /// <summary>
    /// With CT_VOICE_JSON set to a composition and the natural voices installed, speaks the narration of a few of its
    /// scenes with one engine on all its threads, then with two engines side by side on half the threads each, and
    /// writes the times to voice-speed.txt beside the composition.
    /// </summary>
    [Fact]
    public async Task Speed_of_one_voice_engine_and_of_two_side_by_side()
    {
        if (Environment.GetEnvironmentVariable("CT_VOICE_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        if (!new NaturalVoices().IsAvailable) return;
        var video = VideoComposition.FromJson(File.ReadAllText(json));
        var texts = video.Scenes.Where(s => s.Narration is { Length: > 0 }).Skip(40).Take(12)
            .Select(s => VideoText.ForSpeech(video.Voice.Spoken(s.Narration!))).ToList();
        var voice = video.Voice.Name ?? "Lewis";
        var report = new List<string> { $"{texts.Count} scenes, {texts.Sum(t => t.Length)} letters, voice {voice}" };

        var one = new NaturalVoices();
        await one.SpeakAsync("Warm up.", voice, 1, default);
        var clock = Stopwatch.StartNew();
        double seconds = 0;
        foreach (var t in texts) seconds += (await one.SpeakAsync(t, voice, 1, default))!.Seconds;
        report.Add($"one engine, {one.Threads} threads: {clock.Elapsed.TotalSeconds:0} s for {seconds:0} s of speech");

        var two = new[] { new NaturalVoices { Threads = Math.Max(1, one.Threads / 2) }, new NaturalVoices { Threads = Math.Max(1, one.Threads / 2) } };
        await Task.WhenAll(two.Select(e => e.SpeakAsync("Warm up.", voice, 1, default)));
        clock.Restart();
        await Task.WhenAll(two.Select((e, k) => Task.Run(async () =>
        {
            for (int i = k; i < texts.Count; i += 2) await e.SpeakAsync(texts[i], voice, 1, default);
        })));
        report.Add($"two engines, {two[0].Threads} threads each: {clock.Elapsed.TotalSeconds:0} s");
        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(json))!, "voice-speed.txt"), report);
    }
}
