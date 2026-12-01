using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Sound in videos made from the steps: narration read aloud, click sounds, and the sound track on its own.</summary>
public sealed partial class VideoTests
{
    /// <summary>"Speaks" one second of a 440 Hz tone per ten characters, at 22.05 kHz like many voices.</summary>
    private sealed class ToneNarrator : INarrator
    {
        public readonly List<string> Spoken = new();
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Spoken.Add(text);
            int n = 22050 * Math.Max(1, text.Length / 10);
            var s = new short[n];
            for (int i = 0; i < n; i++) s[i] = (short)(4000 * Math.Sin(2 * Math.PI * 440 * i / 22050.0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, s));
        }
    }

    [Fact]
    public void Wav_files_round_trip_and_stereo_is_mixed_down()
    {
        var mono = new PcmAudio(16000, new short[] { 0, 1000, -1000, 32767 });
        var back = PcmAudio.FromWav(mono.ToWav());
        Assert.Equal(16000, back.SampleRate);
        Assert.Equal(mono.Samples, back.Samples);

        // A stereo file: left 1000, right 3000 → 2000.
        var stereo = new MemoryStream();
        var w = new BinaryWriter(stereo);
        w.Write("RIFF"u8); w.Write(36 + 8); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(8000); w.Write(32000); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(8); w.Write((short)1000); w.Write((short)3000); w.Write((short)-1000); w.Write((short)-3000);
        var mixed = PcmAudio.FromWav(stereo.ToArray());
        Assert.Equal(new short[] { 2000, -2000 }, mixed.Samples);

        Assert.Throws<InvalidDataException>(() => PcmAudio.FromWav(new byte[50]));
    }

    [Fact]
    public void Sound_is_resampled_and_levelled()
    {
        var a = new PcmAudio(24000, Enumerable.Range(0, 2400).Select(i => (short)(i % 2 == 0 ? 5000 : -5000)).ToArray());
        var up = a.Resample(48000);
        Assert.Equal(4800, up.Samples.Length);
        Assert.Equal(0.1, up.Seconds, 3);
        Assert.Equal(23000, a.Normalize().Peak);
        var quiet = new PcmAudio(8000, new short[] { 10, -20, 5 });
        Assert.Same(quiet, quiet.Normalize());                     // silence is not blown up into noise
        Assert.Equal(8 * 1000, new PcmAudio(8000, new short[] { 1000 }).Normalize().Peak); // at most 8 times louder
    }

    [Fact]
    public void Narration_reads_the_step_title_with_spoken_shortcut_names()
    {
        Assert.Equal("Click File", VideoText.Narration(_session.Steps[0]));
        Assert.Equal("The expected option is missing.", VideoText.Narration(_session.Steps[1]));
        Assert.Equal("Press Control S", VideoText.Narration(_session.Steps[2]));
        Assert.Equal("Control Shift Escape", VideoText.SpokenKeys("Ctrl+Shift+Esc"));
        var commented = new RecordedStep { Number = 9, Action = ActionKind.LeftClick, TargetName = "OK", Comment = "Then wait.\nSecond line" };
        Assert.Equal("Click OK. Then wait.", VideoText.Narration(commented));
    }

    [Fact]
    public void Steps_last_until_their_narration_ends_and_sounds_are_placed_on_cue()
    {
        var narrations = new Dictionary<int, PcmAudio> { [1] = new PcmAudio(48000, Enumerable.Repeat((short)3000, 48000 * 4).ToArray()) };
        var plan = VideoPlan.Build(_session, Small, s => s.HasScreenshot ? (400, 300) : null,
            s => SoundTrack.MinimumSeconds(narrations.GetValueOrDefault(s.Number)));
        Assert.Equal(0.35 + 4 + 0.6, plan.Segments[0].Duration, 3);   // longer than the usual 2 seconds
        Assert.Equal(2, plan.Segments[1].Duration, 3);

        var track = SoundTrack.Mix(plan, narrations, clicks: true);
        Assert.True(track.Length >= plan.Duration * SoundTrack.SampleRate);
        int startOfSpeech = (int)(0.35 * SoundTrack.SampleRate);
        Assert.Equal(0, track[startOfSpeech - 10]);                     // silent until the narration starts
        Assert.NotEqual(0, track[startOfSpeech + 10]);
        // Step 1 has a click: its sound plays where the ripple starts, over the narration (louder than the narration alone).
        int click = (int)((plan.Segments[0].Start + plan.Segments[0].Duration * 0.35) * SoundTrack.SampleRate);
        Assert.Contains(track.Skip(click).Take(400), v => Math.Abs((int)v) > 23_500);
        // Without clicks or narration nothing is heard.
        Assert.All(SoundTrack.Mix(plan, new Dictionary<int, PcmAudio>(), clicks: false), v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task A_narrated_mp4_has_a_sound_track_and_waits_for_each_narration()
    {
        var narrator = new ToneNarrator();
        var exporter = new RecordingExporter(_store, new VideoWriter(narrator));
        var options = Small with { Narrate = true, ClickSounds = true };
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Narrated.mp4"), ExportFormat.Mp4, false, options));
        Assert.Equal(3, narrator.Spoken.Count);
        Keep(result.OutputPath);

        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(result.OutputPath);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        Assert.Single(clip.EmbeddedAudioTracks);
        // Step 2's comment (31 characters → 3 seconds of speech) makes its step last about 4 seconds instead of 2.
        Assert.InRange(clip.OriginalDuration.TotalSeconds, 2 + 3.9 + 2 - 0.3, 2 + 3.95 + 2.6 + 0.6);
        // Chapters beside the video follow the longer steps.
        var chapters = File.ReadAllText(Path.Combine(_dir.Path, "Narrated.chapters.vtt"));
        Assert.Contains("00:00:02.000 --> 00:00:05.950", chapters);
    }

    [Fact]
    public async Task The_sound_track_can_be_saved_on_its_own()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter(new ToneNarrator()));
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Narration.wav"), ExportFormat.Wav, false,
            Small with { Narrate = true }));
        var audio = PcmAudio.FromWav(File.ReadAllBytes(result.OutputPath));
        Assert.Equal(SoundTrack.SampleRate, audio.SampleRate);
        Assert.InRange(audio.Seconds, 7.5, 8.5);
        Assert.Equal(ExportFormat.Wav, ExportFormats.ForPath("x.wav"));

        // Nothing to hear: a clear message instead of a silent file.
        var silent = await Assert.ThrowsAsync<ExportException>(() => exporter.ExportAsync(
            new ExportRequest(_session, Path.Combine(_dir.Path, "Silent.wav"), ExportFormat.Wav, false, Small)));
        Assert.Contains("empty", silent.Message);
        // No voice on this computer: said plainly.
        var noVoice = new RecordingExporter(_store, new VideoWriter());
        var ex = await Assert.ThrowsAsync<ExportException>(() => noVoice.ExportAsync(
            new ExportRequest(_session, Path.Combine(_dir.Path, "NoVoice.mp4"), ExportFormat.Mp4, false, Small with { Narrate = true })));
        Assert.Contains("no voice", ex.Message);
    }

    [Fact]
    public async Task The_computer_voice_reads_text_when_one_is_installed()
    {
        var narrator = new SystemNarrator();
        if (!narrator.IsAvailable) return; // machines without voices: nothing to check
        var speech = await narrator.SpeakAsync("Click Save", null);
        Assert.NotNull(speech);
        Assert.InRange(speech!.Seconds, 0.3, 5);
        Assert.True(speech.Peak > 1000);
        Assert.Null(await narrator.SpeakAsync("  ", null));
    }
}
