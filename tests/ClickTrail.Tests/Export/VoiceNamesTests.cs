using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Voices named short, voices that are not there, and pauses in the voices that know no pause marks.</summary>
public sealed class VoiceNamesTests
{
    private static readonly string[] Listed =
    {
        "Heart (natural, American, female)", "George (natural, British, male)", "Alpha (natural, Indian, female)",
        "Dora (natural, Spanish, female)", "Dora (natural, Brazilian Portuguese, female)", "Acme Anna", "Acme David",
    };

    /// <summary>Notes the voice it is asked to speak with, and says one second of a tone.</summary>
    private sealed class Listener : INarrator
    {
        public List<string?> Asked { get; } = new();
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => Listed;
        public IReadOnlyList<string> VoicesFor(string language) => language switch
        {
            "pt-BR" => new[] { Listed[4] },
            "es" => new[] { Listed[3] },
            _ => Array.Empty<string>(),
        };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            lock (Asked) Asked.Add(voice);
            return Task.FromResult<PcmAudio?>(Tone(1));
        }
    }

    private static PcmAudio Tone(double seconds, int rate = 16_000)
    {
        var s = new short[(int)(seconds * rate)];
        for (int k = 0; k < s.Length; k++) s[k] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * k / rate));
        return new PcmAudio(rate, s);
    }

    private static Scene Card(string narration, string? speaker = null) => new() { Kind = SceneKind.Card, Title = "One", Narration = narration, Speaker = speaker };

    private static VideoComposition Video(string? voice, params Scene[] scenes) => new()
    {
        Title = "Voices", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false },
        Voice = new VoiceLayer { Name = voice, Effects = false }, Scenes = scenes.ToList(),
    };

    // ------------------------------------------------------------------ names

    [Theory]
    [InlineData("Heart (natural, American, female)", "Heart (natural, American, female)")]
    [InlineData("Heart", "Heart (natural, American, female)")]
    [InlineData(" george ", "George (natural, British, male)")]
    [InlineData("David", "Acme David")]
    [InlineData("Dora", "Dora (natural, Spanish, female)")]
    [InlineData("Dora Portuguese", "Dora (natural, Brazilian Portuguese, female)")]
    [InlineData("Acme", null)]
    [InlineData("natural", null)]
    [InlineData("Hear", null)]
    [InlineData("Nobody", null)]
    [InlineData("()", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_short_name_finds_the_one_voice_it_can_mean(string? name, string? found) => Assert.Equal(found, VoiceNames.Find(name, Listed));

    [Fact]
    public void Of_two_voices_with_one_name_the_one_that_speaks_the_language_is_taken() =>
        Assert.Equal(Listed[4], VoiceNames.Find("Dora", Listed, new[] { Listed[4] }));

    [Fact]
    public void Every_natural_voice_is_found_by_its_first_name()
    {
        var all = NaturalVoices.All.Select(v => v.Display).Concat(NaturalVoices.OtherLanguages.Select(v => v.Display)).ToList();
        foreach (var v in NaturalVoices.All) Assert.Equal(v.Display, VoiceNames.Find(v.Name, all));
        foreach (var v in NaturalVoices.OtherLanguages) Assert.Equal(v.Display, VoiceNames.Find(v.Name, all, new[] { v.Display }));
    }

    // ------------------------------------------------------------------ in a video

    private static async Task<(List<string?> Asked, string Note)> SoundOf(VideoComposition c)
    {
        using var dir = new TempDir();
        var ear = new Listener();
        var made = await new VideoStudio(new VideoWriter(ear) { CacheFolder = null }).RenderVideoAsync(c, Path.Combine(dir.Path, "voices.wav"), overwrite: true);
        return (ear.Asked, made.Note ?? "");
    }

    [Fact]
    public async Task Each_speaker_is_read_by_the_voice_named_short()
    {
        var c = Video("Heart", Card("The story."), Card("Ho, ho, ho!", "santa"));
        c.Speakers = new() { new SpeakerLayer { Name = "santa", Voice = "George" } };
        var (asked, note) = await SoundOf(c);
        Assert.Equal(new[] { Listed[0], Listed[1] }, asked);
        Assert.DoesNotContain("not on this computer", note);
    }

    [Fact]
    public async Task A_voice_that_is_not_there_is_told_when_the_video_is_made()
    {
        var c = Video("Nobody", Card("The story."), Card("Ho, ho, ho!", "santa"));
        c.Speakers = new() { new SpeakerLayer { Name = "santa", Voice = "Someone Else" } };
        var (asked, note) = await SoundOf(c);
        Assert.Equal(new string?[] { null, null }, asked);
        Assert.Contains("\"Nobody\"", note);
        Assert.Contains("\"Someone Else\"", note);
    }

    [Fact]
    public async Task Another_language_takes_its_own_voice_of_that_name()
    {
        var scene = Card("The story.");
        scene.Translations = new() { ["pt-BR"] = "A história." };
        var c = Video("Heart", scene);
        c.Languages = new() { new LanguageLayer { Code = "pt-BR", Voice = "Dora" } };
        using var dir = new TempDir();
        var ear = new Listener();
        await new VideoStudio(new VideoWriter(ear) { CacheFolder = null }).RenderVideoAsync(c, Path.Combine(dir.Path, "voices.mp4"), overwrite: true);
        Assert.Contains(Listed[4], ear.Asked);
        Assert.DoesNotContain(Listed[3], ear.Asked);
    }

    [Fact]
    public void The_check_names_each_voice_that_is_not_there_and_the_scene()
    {
        var c = Video("Nobody", Card("The story."), Card("Ho, ho, ho!", "santa"));
        c.Speakers = new() { new SpeakerLayer { Name = "santa", Voice = "Someone Else" }, new SpeakerLayer { Name = "never heard", Voice = "Nor This" } };
        c.Voice.Describer = "Not Needed";
        var found = new VideoStudio(new VideoWriter(new Listener()) { CacheFolder = null }).Checked(c, measure: false).Sections.Single(s => s.Name == "Voices").Found;
        Assert.Equal(2, found.Count);
        Assert.Contains("\"Nobody\"", found[0].Text);
        Assert.Contains("\"Someone Else\"", found[1].Text);
        Assert.Equal(1, found[1].Scene);
    }

    [Fact]
    public void The_check_is_quiet_about_voices_that_are_there_or_not_heard()
    {
        Assert.Empty(VoiceNames.Unknown(Video("Heart", Card("The story.")), Listed));
        Assert.Empty(VoiceNames.Unknown(Video(null, Card("The story.")), Listed));
        Assert.Empty(VoiceNames.Unknown(Video("Nobody", new Scene { Kind = SceneKind.Card, Title = "Silent" }), Listed));
        Assert.Empty(VoiceNames.Unknown(Video("Nobody", Card("The story.")), Array.Empty<string>()));
    }

    // ------------------------------------------------------------------ pauses

    [Fact]
    public void Narration_is_cut_only_at_its_pause_marks()
    {
        Assert.Equal(new[] { ("One. Two!", 1.5), ("Three?", SpeechPhrasing.BeatPause), ("Four.", 0.0) }, SpeechPhrasing.Stretches("One. Two! [pause 1.5] Three? [pause] Four."));
        Assert.Equal(new[] { ("One. Two!", 0.0) }, SpeechPhrasing.Stretches("One. Two!"));
        Assert.Equal(3, SpeechPhrasing.Stretches("One. [pause 1] [pause 2] Two.")[0].PauseAfter, 6);
        Assert.Empty(SpeechPhrasing.Stretches("[pause 2]"));
    }

    [Fact]
    public void A_pause_between_stretches_lasts_as_long_as_it_says()
    {
        // Each stretch has half a second of the voice's own silence at both ends.
        var quiet = new short[8_000];
        var spoken = new PcmAudio(16_000, quiet.Concat(Tone(1).Samples).Concat(quiet).ToArray());
        var made = SystemNarrator.Joined(new[] { (spoken, 1.75), (spoken, 0.0) })!;
        Assert.InRange(made.Seconds, 3.75, 3.90);
        Assert.InRange(LongestQuiet(made), 1.74, 1.88);
        Assert.Same(spoken, SystemNarrator.Joined(new[] { (spoken, 0.0) }));
        Assert.Null(SystemNarrator.Joined(Array.Empty<(PcmAudio, double)>()));
    }

    [Fact]
    public async Task A_voice_of_the_system_keeps_a_marked_pause()
    {
        var voices = new SystemNarrator();
        if (!voices.IsAvailable) return;   // a computer without any voice
        var plain = await voices.SpeakAsync("The box opens. A dog jumps out.", null);
        var paused = await voices.SpeakAsync("The box opens. [pause 3] A dog jumps out.", null);
        if (plain is null || paused is null) return;
        Assert.InRange(LongestQuiet(paused), 2.9, 3.3);
        Assert.True(LongestQuiet(plain) < 1.5);
    }

    private static double LongestQuiet(PcmAudio a)
    {
        int most = 0, now = 0;
        foreach (var s in a.Samples)
        {
            now = Math.Abs((int)s) < 160 ? now + 1 : 0;
            most = Math.Max(most, now);
        }
        return most / (double)a.SampleRate;
    }
}