using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Video making does not break on odd input and never fails quietly: gaps in the JSON, values of the wrong kind,
/// times out of range, broken sound files, a frame that cannot be drawn, and sounds that were once left out.
/// </summary>
public sealed class VideoReliabilityTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static VideoComposition Read(string json) => VideoComposition.FromJson(json, null, Array.Empty<VideoTemplate>());

    // ------------------------------------------------------------------ the composition file

    [Fact]
    public async Task Nulls_in_the_json_get_the_defaults_and_every_scene_still_draws()
    {
        var c = Read("""
            {"schema":"clicktrail.video.v1","music":{"style":"calm","file":null},"voice":{"pronounce":{"x":null}},
             "canvas":{"resolution":"VGA","fps":15,"background":null},"brand":{"accent":null},
             "scenes":[
               {"kind":"card","title":"A","points":null,"seconds":1},
               null,
               {"kind":"diagram","seconds":1,"nodes":[{"id":"a","title":null,"x":0.5,"y":0.5,"lines":null,"highlights":null},null],"edges":[null]},
               {"kind":"card","title":"B","layout":"end-screen","points":[{"text":null},null]}
             ]}
            """);
        Assert.Equal(3, c.Scenes.Count);
        Assert.Empty(c.Validate());
        Assert.Empty(c.Voice.Pronounce!);
        var timeline = new CompositionTimeline(c);
        using var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        foreach (var start in timeline.Starts)
            Assert.NotEmpty(await r.RenderAsync((int)((start + 0.5) * 15)));
    }

    [Theory]
    [InlineData("""{"schema":"clicktrail.video.v1","template":3,"scenes":[{"kind":"card","title":"A"}]}""")]
    [InlineData("""{"schema":"clicktrail.video.v1","template":"modern","title":5,"scenes":[{"kind":"card","title":"A"}]}""")]
    [InlineData("""{"schema":"clicktrail.video.v1","template":"modern","scenes":[{"kind":"card","title":"A","role":7}]}""")]
    public void A_value_of_the_wrong_kind_is_a_readable_error_not_a_crash(string json) =>
        Assert.Throws<InvalidDataException>(() => Read(json));

    [Fact]
    public void A_playlist_with_a_value_of_the_wrong_kind_is_a_readable_error()
    {
        Assert.Throws<InvalidDataException>(() => VideoPlaylist.FromJson("""{"title":3,"videos":[]}"""));
        Assert.Throws<InvalidDataException>(() => VideoPlaylist.FromJson(
            """{"videos":[{"title":"One","scenes":[{"kind":"card","title":"A"}]},{"title":{"x":1},"scenes":[{"kind":"card","title":"B"}]}]}"""));
    }

    [Theory]
    [InlineData("\"narrationStart\":-0.3", "narrationStart")]
    [InlineData("\"pauseAfter\":-1", "pauseAfter")]
    [InlineData("\"countdown\":5000", "countdown")]
    [InlineData("\"overlays\":[{\"type\":\"text\",\"text\":\"Hi\",\"start\":0,\"end\":99999}]", "overlay's times")]
    [InlineData("\"zooms\":[{\"start\":0,\"end\":5000,\"x\":0,\"y\":0,\"width\":10,\"height\":10}]", "zoom's times")]
    [InlineData("\"zooms\":[{\"start\":-5000,\"x\":0,\"y\":0,\"width\":10,\"height\":10}]", "zoom's times")]
    [InlineData("\"nodes\":[{\"id\":\"a\",\"x\":0.5,\"y\":0.5,\"appear\":-2}]", "appear")]
    public void Times_inside_a_scene_must_be_within_its_longest_length(string field, string named)
    {
        var c = Read("{\"schema\":\"clicktrail.video.v1\",\"scenes\":[{\"kind\":\"card\",\"title\":\"A\"," + field + "}]}");
        Assert.Contains(c.Validate(), p => p.Contains(named));
        var pause = Read("""{"schema":"clicktrail.video.v1","voice":{"pause":20},"scenes":[{"kind":"card","title":"A"}]}""");
        Assert.Contains(pause.Validate(), p => p.Contains("voice.pause"));
    }

    [Fact]
    public void A_close_up_carried_on_from_the_scene_before_is_valid_and_already_in_on_the_first_frame()
    {
        // The schema's own example: a zoom that starts at -2 began before its scene, so the camera is already in.
        var c = Read("""{"schema":"clicktrail.video.v1","scenes":[{"kind":"card","title":"A","seconds":3,"zooms":[{"start":-2,"ease":0.6,"x":0,"y":0,"width":960,"height":540}]}]}""");
        Assert.DoesNotContain(c.Validate(), p => p.Contains("zoom"));
        var view = new CompositionTimeline(c).Camera(0, 0, 1920, 1080, null);
        Assert.Equal(960, view.Width, 3);
        Assert.Equal(540, view.Height, 3);
    }

    // ------------------------------------------------------------------ sound

    [Fact]
    public void A_voice_that_starts_before_its_scene_is_cut_at_the_start_rather_than_crashing()
    {
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 2, Narration = "Hi", NarrationStart = -0.3 } } };
        var voice = new PcmAudio(SoundTrack.SampleRate, Enumerable.Repeat((short)3000, SoundTrack.SampleRate).ToArray());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1 });
        var mixed = CompositionSound.Mix(t, new Dictionary<int, PcmAudio> { [0] = voice }, null);
        Assert.True(mixed[100] != 0);                                     // the voice is heard from the very start
    }

    [Fact]
    public void Typing_alone_makes_a_sound_track()
    {
        var c = new VideoComposition
        {
            Voice = { ClickSounds = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Title = "Typing", Seconds = 3, TypingSound = true,
                    Overlays = { new Overlay { Type = OverlayType.Typing, X = 10, Y = 10, Width = 300, Height = 40, Text = "hello world", Start = 0.2, End = 2 } },
                },
            },
        };
        using var wav = new MemoryStream();
        new VideoWriter().WriteComposition(wav, c, null, new Dictionary<int, string>(), soundOnly: true, null, CancellationToken.None);
        var sound = PcmAudio.FromWav(wav.ToArray());
        Assert.Contains(sound.Samples, s => Math.Abs((int)s) > 500);
    }

    [Fact]
    public void Music_changes_chord_without_a_step_in_the_sound()
    {
        var music = MusicBed.Generate("calm", 10, 48_000).Samples;
        int Steepest(double from, double to)
        {
            int most = 0;
            for (int k = (int)(from * 48_000); k < (int)(to * 48_000); k++) most = Math.Max(most, Math.Abs(music[k + 1] - music[k]));
            return most;
        }
        int middle = Math.Max(Steepest(1.2, 1.8), Steepest(4.2, 4.8));
        foreach (var change in new[] { 3.0, 6.0, 9.0 })
            Assert.True(Steepest(change - 0.01, change + 0.01) <= middle * 1.2, $"at {change} s: {Steepest(change - 0.01, change + 0.01)} against {middle} mid-chord");
    }

    private static byte[] Wav(int channels, int rate, int dataSize, int realBytes)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + realBytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate);
        w.Write(rate * 2 * Math.Max(1, channels)); w.Write((short)(2 * Math.Max(1, channels))); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataSize);
        w.Write(new byte[realBytes]);
        return ms.ToArray();
    }

    [Fact]
    public void A_wav_file_with_a_broken_header_is_read_as_far_as_it_goes_or_refused_plainly()
    {
        Assert.Equal(500, PcmAudio.FromWav(Wav(1, 16_000, 0x7FFFFFF0, 1000)).Samples.Length);   // a size far past the end
        Assert.Throws<InvalidDataException>(() => PcmAudio.FromWav(Wav(0, 16_000, 1000, 1000)));
        Assert.Throws<InvalidDataException>(() => PcmAudio.FromWav(Wav(1, 0, 1000, 1000)));
    }

    // ------------------------------------------------------------------ captions

    [Fact]
    public void A_very_long_word_is_a_caption_of_its_own_and_never_an_empty_one()
    {
        string url = "https://example.com/" + string.Join("/", Enumerable.Repeat("a-long-part", 9)) + ".";
        var pieces = CompositionTimeline.CaptionPieces(url + " Then click Save.");
        Assert.DoesNotContain(pieces, p => p.Length == 0);
        Assert.Equal(url, pieces[0]);

        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 1, Narration = url + " Then click Save." } } };
        var voiced = new Dictionary<int, IReadOnlyList<(double Start, double End)>> { [0] = new List<(double, double)> { (0.1, 1.5), (2, 3) } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 3.2 }, null, voiced);
        Assert.Contains("Then click Save.", t.Subtitles(t.NarrationSeconds));
    }

    [Fact]
    public void Words_split_by_tabs_or_unbreakable_spaces_keep_captions_in_step_with_the_voice()
    {
        var c = new VideoComposition
        {
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 1, NarrationStart = 0.5, Narration = "Click\tthe\u00A0brush tool. Then draw." } },
        };
        var voiced = new Dictionary<int, IReadOnlyList<(double Start, double End)>> { [0] = new List<(double, double)> { (0.1, 1.3), (1.8, 3) } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 3.2 }, null, voiced);
        Assert.Contains("00:00:02,300 --> ", t.Subtitles(t.NarrationSeconds));   // "Then" is said when the voice starts again
    }

    // ------------------------------------------------------------------ the timeline

    [Fact]
    public void The_scene_at_any_time_is_the_first_still_showing()
    {
        var c = new VideoComposition { Canvas = { TransitionSeconds = 0.8 } };
        var random = new Random(5);
        for (int i = 0; i < 60; i++)
            c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "S" + i, Seconds = 0.5 + random.NextDouble() * 4, Transition = i % 3 == 0 ? TransitionKind.Slide : TransitionKind.Fade });
        var t = new CompositionTimeline(c);
        for (double time = -1; time < t.Duration + 1; time += 0.037)
        {
            double clamped = Math.Clamp(time, 0, Math.Max(0, t.Duration - 1e-9));
            int expected = Enumerable.Range(0, t.Starts.Count).FirstOrDefault(i => clamped < t.Starts[i] + t.Lengths[i], -1);
            var (scene, local) = t.At(time);
            if (expected < 0) { Assert.Equal(t.Starts.Count - 1, scene); continue; }
            Assert.Equal(expected, scene);
            Assert.Equal(clamped - t.Starts[expected], local, 6);   // a time that is a frame's own is given as exactly that
        }
    }

    // ------------------------------------------------------------------ encoding

    [Fact]
    public async Task A_frame_that_cannot_be_drawn_fails_the_export_instead_of_cutting_the_video_short()
    {
        var path = Path.Combine(_dir.Path, "broken.mp4");
        await using var file = File.Create(path);
        var ex = await Assert.ThrowsAsync<ExportException>(() => VideoWriter.EncodeMp4Async(file, 160, 120, 15, 30,
            i => i == 5 ? Task.FromException<byte[]>(new InvalidOperationException("no ink")) : Task.FromResult(new byte[160 * 120 * 4]),
            null, null, CancellationToken.None));
        Assert.Contains("no ink", ex.Message);
    }

    [Fact]
    public async Task Repeated_frames_are_encoded_and_the_frame_count_is_checked()
    {
        var path = Path.Combine(_dir.Path, "still.mp4");
        var same = new byte[160 * 120 * 4];
        for (int i = 0; i < same.Length; i += 4) same[i + 2] = 200;
        await using (var file = File.Create(path))
            await VideoWriter.EncodeMp4Async(file, 160, 120, 15, 45, _ => Task.FromResult(same), null, null, CancellationToken.None);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path));
        Assert.InRange(clip.OriginalDuration.TotalSeconds, 2.9, 3.1);
    }
}
