using System.Diagnostics;
using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>The sound of long videos: it lies in files instead of memory, and is the same to the last bit.</summary>
public sealed class LongSoundTests(ITestOutputHelper output) : IDisposable
{
    private const int Rate = 48_000;
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>Something like speech: bursts of a wavering tone with pauses between them, over a little hiss.</summary>
    internal static PcmAudio Speech(double seconds, int seed, int rate = 22_050, double level = 6000)
    {
        var random = new Random(seed);
        var samples = new short[(int)(seconds * rate)];
        double word = 0, gap = 0, hz = 140 + seed % 60;
        for (int i = 0; i < samples.Length; i++)
        {
            double t = i / (double)rate;
            if (t >= gap) { word = t + 0.15 + random.NextDouble() * 0.35; gap = word + 0.05 + random.NextDouble() * 0.25; }
            double voice = t < word ? Math.Sin(2 * Math.PI * hz * t) + 0.5 * Math.Sin(2 * Math.PI * hz * 3.01 * t) + 0.2 * Math.Sin(2 * Math.PI * 5200 * t) : 0;
            samples[i] = (short)(voice * level / 1.7 + (random.NextDouble() - 0.5) * 60);
        }
        return new PcmAudio(rate, samples);
    }

    private static VideoComposition Lesson(string settings) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", {{settings}}
          "scenes": [
            { "kind": "card", "title": "Opening", "seconds": 4, "chapter": "Start", "narration": "a" },
            { "kind": "card", "title": "First", "seconds": 7, "narration": "b", "sounds": [ { "effect": "ding", "at": 3, "pan": -0.6 }, { "effect": "riser", "at": 4.5, "volume": 0.7 } ] },
            { "kind": "card", "title": "Second", "seconds": 6, "chapter": "Next", "transition": "page", "sounds": [ { "effect": "ding", "at": 1 } ] },
            { "kind": "card", "title": "Last", "seconds": 8, "narration": "c", "transition": "slide" } ] }
        """);

    [Theory]
    [InlineData("one channel", """ "voice": { "effects": true } """)]
    [InlineData("music under it", """ "voice": { "effects": true, "compressor": true, "eq": true }, "music": { "style": "calm" } """)]
    [InlineData("left and right", """ "voice": { "effects": true, "panEffects": true, "roomTone": true }, "music": { "style": "upbeat" } """)]
    [InlineData("wide", """ "voice": { "effects": true, "panEffects": true }, "music": { "style": "calm", "wide": true } """)]
    [InlineData("kept apart", """ "voice": { "effects": true, "stems": true }, "music": { "style": "focused", "wide": true, "endOnTime": false } """)]
    [InlineData("a tune for each chapter", """ "voice": { "gate": true, "deEsser": true, "quietBreaths": true }, "music": { "style": "calm", "chapters": { "Next": "upbeat" }, "crossfade": 1.5 } """)]
    [InlineData("as it comes", """ "voice": { "loudness": false }, "music": { "style": "calm", "duck": false } """)]
    public void A_mix_that_lies_in_files_is_the_same_to_the_last_bit(string what, string settings)
    {
        var c = Lesson(settings + ",");
        Assert.Empty(c.Validate());
        var narrations = new Dictionary<int, PcmAudio> { [0] = Speech(2.6, 1), [1] = Speech(5.2, 2), [3] = Speech(6.5, 3) };
        var t = new CompositionTimeline(c, narrations.ToDictionary(p => p.Key, p => p.Value.Seconds));
        using var plain = CompositionSound.MixAll(t, narrations, null);
        using var files = CompositionSound.MixAll(t, narrations, null, longSeconds: 1);
        output.WriteLine($"{what}: {plain.Channels} channels, {plain.Mix.Length} samples; in files {files.Room?.Files}");
        Assert.True(plain.Mix.Length > 20 * Rate);
        Assert.False(plain.Mix.Silent);
        Assert.Equal(0, plain.Room?.Files ?? 0);
        Assert.True(files.Room!.Files >= (c.Voice.Stems ? 4 : 1), $"{files.Room.Files} files");
        Assert.True(plain.Mix.Span.SequenceEqual(files.Mix.Span), what);
        Assert.Equal(c.Voice.Stems, files.Voice is not null);
        foreach (var (a, b) in new[] { (plain.Voice, files.Voice), (plain.Music, files.Music), (plain.Effects, files.Effects) })
            if (a is not null) Assert.True(a.Span.SequenceEqual(b!.Span), what + ", apart");
        // What is said about the sound is the same too.
        var sections = new[] { (0.0, 8.0, "Start"), (8.0, 20.0, "Next") };
        Assert.Equal(plain.Stereo, files.Stereo);
        Assert.Equal(LoudnessMeter.Report(plain.Mix, Rate, plain.Channels, sections, "x"), LoudnessMeter.Report(files.Mix, Rate, files.Channels, sections, "x"));
    }

    [Fact]
    public void Nothing_is_left_on_the_disk_when_the_sound_is_let_go()
    {
        string[] Left() => Directory.GetFiles(Path.GetTempPath(), "ClickTrail-sound-*.tmp");
        var before = Left().ToHashSet();
        var room = new SoundRoom(1);
        var values = room.Take<float>(3 * Rate);
        var flags = room.Take<bool>(2 * Rate);
        Assert.Equal(2, room.Files);
        Assert.True(values.Span.IndexOfAnyExcept(0f) < 0);
        values.Span[^1] = 2.5f;
        flags.Span[7] = true;
        Assert.Equal((2.5f, true, false), (values.Span[3 * Rate - 1], flags.Span[7], flags.Span[8]));
        // A short one is plain memory.
        Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray<float>(room.Take<float>(100), out _));
        Assert.Equal(2, room.Files);
        room.Release(values);
        Assert.Equal(1, room.Files);
        Assert.ThrowsAny<ObjectDisposedException>(() => values.Span[0]);
        // The first second stays in memory, what is said later rests on the disk.
        var said = Enumerable.Range(0, 4).Select(i => Speech(0.9, i)).ToList();
        var kept = said.Select(room.Rest).ToList();
        Assert.Same(said[0], kept[0]);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal((said[i].Length, said[i].SampleRate), (kept[i].Length, kept[i].SampleRate));
            Assert.Equal(said[i].Samples, kept[i].Samples);
            Assert.Equal(said[i].Resample(Rate).Samples, kept[i].Resample(Rate).Samples);
        }
        Assert.Contains(Left(), f => !before.Contains(f));
        var during = Left().Where(f => !before.Contains(f)).ToList();
        room.Dispose();
        Assert.DoesNotContain(during, File.Exists);
    }

    [Fact]
    public void A_stretch_of_a_sound_is_the_same_in_memory_and_from_the_disk()
    {
        var here = Speech(3, 5);
        var there = SoundRoom.InFile(here, longSeconds: 1);
        Assert.NotSame(here, there);
        Assert.Same(here, SoundRoom.InFile(here));
        foreach (var (from, count) in new[] { (0L, 100), (1234L, 5000), (-50L, 200), (here.Length - 30L, 100), (-500L, 100), (here.Length + 5L, 10), (0L, 0), (0L, here.Length) })
        {
            var expected = Enumerable.Range(0, count).Select(k => from + k >= 0 && from + k < here.Length ? here.Samples[from + k] : (short)0);
            Assert.Equal(expected, here.Part(from, count));
            Assert.Equal(expected, there.Part(from, count));
        }
    }

    [Fact]
    public void A_wav_file_reads_the_same_from_a_stream_and_when_it_is_cut_short()
    {
        var two = new short[200_003 * 2];
        var random = new Random(4);
        for (int i = 0; i < two.Length; i++) two[i] = (short)random.Next(short.MinValue, short.MaxValue);
        using var made = new MemoryStream();
        PcmAudio.WriteWav(made, two, 44_100, 2, new[] { (0.5, "Middle") });
        var file = Path.Combine(_dir.Path, "two.wav");
        File.WriteAllBytes(file, made.ToArray());
        PcmAudio read;
        using (var stream = File.OpenRead(file)) read = PcmAudio.FromWav(stream);
        Assert.Equal((44_100, 200_003), (read.SampleRate, read.Length));
        for (int i = 0; i < read.Length; i++) Assert.Equal((two[2 * i] + two[2 * i + 1]) / 2, read.Samples[i]);
        Assert.Equal(read.Samples, PcmAudio.FromWav(made.ToArray()).Samples);
        // Cut off in the middle: what is there is heard.
        var part = PcmAudio.FromWav(made.ToArray()[..100_044]);
        Assert.Equal(read.Samples.Take(25_000), part.Samples);
        // A file whose sizes were never filled in (its writer was stopped).
        var open = made.ToArray();
        open.AsSpan(40, 4).Fill(0xFF);
        Assert.Equal(read.Samples, PcmAudio.FromWav(open).Samples.Take(read.Length));
        Assert.ThrowsAny<InvalidDataException>(() => PcmAudio.FromWav(new byte[20]));
    }

    [Fact]
    public async Task A_long_sound_stops_being_mixed_when_it_is_cancelled()
    {
        var c = new VideoComposition { Voice = new VoiceLayer { Effects = true }, Music = new MusicLayer { Style = "calm" } };
        for (int i = 0; i < 60; i++) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Card " + i, Seconds = 60 });
        var t = new CompositionTimeline(c);
        using var stop = new CancellationTokenSource();
        var mixing = Task.Run(() => CompositionSound.MixAll(t, new Dictionary<int, PcmAudio>(), null, ct: stop.Token).Dispose());
        await Task.Delay(1500);
        var watch = Stopwatch.StartNew();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mixing);
        output.WriteLine($"stopped after {watch.ElapsedMilliseconds} ms");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
    }

    [Theory]
    [InlineData("calm")]
    [InlineData("upbeat")]
    [InlineData("focused")]
    [InlineData("bright")]
    public void The_music_of_a_long_video_goes_round_without_a_join_that_is_heard(string style)
    {
        const int rate = 8000;
        double seconds = MusicBed.RoundSeconds * 2 + 200;
        var music = MusicBed.Laid(style, seconds, rate, ending: true);
        var whole = MusicBed.Generate(style, MusicBed.RoundSeconds + 30, rate).Samples;
        double[] Heard(double from, double lasts) => Enumerable.Range(0, (int)(lasts * rate)).Select(k => music.At((long)(from * rate) + k)).ToArray();
        // The first round is the music as it is made for a shorter video (at its own level).
        double level = Heard(20, 5).Max() / Enumerable.Range(20 * rate, 5 * rate).Max(k => (double)whole[k]);
        for (int k = 0; k < 30 * rate; k += 97) Assert.InRange(music.At(k) - whole[k] * level, -3, 3);
        // Nowhere, least of all where it starts again, is there a jump larger than the music itself makes.
        double Jump(double from, double lasts) => Heard(from, lasts).Zip(Heard(from, lasts).Skip(1)).Max(p => Math.Abs(p.Second - p.First));
        double usual = Jump(30, 40);
        foreach (double at in new[] { MusicBed.RoundSeconds, MusicBed.RoundSeconds * 2.0, seconds - 3 })
            Assert.True(Jump(at - 1, 2) <= usual * 1.15, $"{style} at {at} s: {Jump(at - 1, 2):0} against {usual:0}");
        // It is there all the way, as loud in the second round as in the first, and it ends with the video.
        double Rms(double from, double lasts) => Math.Sqrt(Heard(from, lasts).Average(v => v * v));
        Assert.Equal(1, Rms(100, 48) / Rms(MusicBed.RoundSeconds + 100, 48), 3);
        Assert.True(Rms(seconds - 6, 1) > 50);
        Assert.True(Math.Abs(music.At((long)(seconds * rate) - 2)) < 60);
        Assert.Equal(0, music.At((long)(seconds * rate) + 5));
    }

}

/// <summary>What the sound of a long video takes: measured with no other test running, as the whole program's memory is what is looked at.</summary>
[Collection(nameof(LongSoundMemoryTests))]
public sealed class LongSoundMemoryTests(ITestOutputHelper output)
{
    [Fact]
    public void The_sound_of_forty_minutes_is_mixed_in_little_memory()
    {
        var c = new VideoComposition { Voice = new VoiceLayer { Effects = true }, Music = new MusicLayer { Style = "calm" } };
        var speech = LongSoundTests.Speech(50, 1);
        var narrations = new Dictionary<int, PcmAudio>();
        for (int i = 0; i < 40; i++)
        {
            c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Card " + i, Seconds = 60 });
            narrations[i] = speech;
        }
        var t = new CompositionTimeline(c, narrations.ToDictionary(p => p.Key, p => p.Value.Seconds));
        GC.Collect();
        using var me = Process.GetCurrentProcess();
        long before = me.PrivateMemorySize64, most = 0;
        using var stop = new CancellationTokenSource();
        var watching = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested) { me.Refresh(); most = Math.Max(most, me.PrivateMemorySize64 - before); await Task.Delay(50); }
        });
        var watch = Stopwatch.StartNew();
        using (var mix = CompositionSound.MixAll(t, narrations, null))
        {
            stop.Cancel();
            output.WriteLine($"{t.Duration / 60:0} minutes mixed in {watch.Elapsed.TotalSeconds:0.0} s; at most {most / 1048576.0:0} MB more in use; {mix.Room!.Files} file for the finished sound");
            Assert.Equal(1, mix.Room.Files);
        }
        // Mixed in memory it takes about 1,150 MB: 40 minutes of samples for the mix, who speaks, and the finished sound.
        // The music's round and what each scene needs is what is left.
        Assert.True(most < 900L * 1048576, $"{most / 1048576.0:0} MB");
    }
}

/// <summary>Music that the scenes choose themselves.</summary>
public sealed class ScenesMusicTests
{
    [Theory]
    [InlineData("upbeat", "upbeat", true)]     // the same in every scene: the video has no other music
    [InlineData("upbeat", null, true)]
    [InlineData("none", "none", false)]
    [InlineData(null, null, false)]
    public void Music_that_only_scenes_ask_for_is_heard(string? first, string? second, bool heard)
    {
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "One", Seconds = 3, Music = first }, new Scene { Kind = SceneKind.Card, Title = "Two", Seconds = 3, Music = second } } };
        Assert.Empty(c.Validate());
        using var mix = CompositionSound.MixAll(new CompositionTimeline(c), new Dictionary<int, PcmAudio>(), null);
        Assert.Equal(heard, !mix.Mix.Silent);
    }
}

[CollectionDefinition(nameof(LongSoundMemoryTests), DisableParallelization = true)]
public sealed class LongSoundMemoryCollection;
