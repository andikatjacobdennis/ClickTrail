using System.Formats.Tar;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using ICSharpCode.SharpZipLib.BZip2;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The natural voices: listing, levelling, unpacking safely, and real speech when the model is present.</summary>
public sealed class NaturalVoiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Without_the_model_there_are_no_natural_voices_and_the_computer_voices_take_over()
    {
        var natural = new NaturalVoices(Path.Combine(_dir.Path, "none"));
        Assert.False(natural.IsInstalled);
        Assert.Empty(natural.Voices);
        Assert.EndsWith("MB", natural.SizeText);
        var all = new ComputerVoices(natural, new SystemNarrator());
        Assert.Equal(new SystemNarrator().Voices, all.Voices);
        Assert.Equal("Heart (natural, American, female)", NaturalVoices.All.Single(v => v.Name == "Heart").Display);
        Assert.Equal("George", NaturalVoices.Find("george (natural, british, male)")?.Name);
    }

    [Fact]
    public void Narration_is_spoken_in_phrases_with_natural_pauses()
    {
        var phrases = SpeechPhrasing.Phrases("Why should we learn this? In real projects, objects come in families. One more thing: this is common. Version 2.5 works — mostly; see here.");
        Assert.Equal(new[] { "Why should we learn this?", "In real projects, objects come in families.", "One more thing:", "this is common.", "Version 2.5 works", "mostly;", "see here." },
            phrases.Select(p => p.Text).ToArray());
        Assert.Equal(SpeechPhrasing.ColonPause, phrases[4].PauseAfter);   // the dash

        // Pauses add up: two markers give twice the thinking time.
        var quiz = SpeechPhrasing.Phrases("Pause the video, and think about it. [pause] [pause] [pause] The answer is: none.");
        Assert.Equal(3 * SpeechPhrasing.MarkedPause, quiz[0].PauseAfter, 6);
        Assert.Equal(SpeechPhrasing.MarkedPause, SpeechPhrasing.Phrases("One. [pause] Two.")[0].PauseAfter, 6);
        Assert.Equal(SpeechPhrasing.QuestionPause, phrases[0].PauseAfter);
        Assert.Equal(SpeechPhrasing.SentencePause, phrases[1].PauseAfter);
        Assert.Equal(SpeechPhrasing.ColonPause, phrases[2].PauseAfter);

        // Silence at the edges is trimmed (a few milliseconds kept), the sound in the middle is kept.
        var samples = new float[2400 + 480 + 2400];
        for (int i = 2400; i < 2880; i++) samples[i] = 0.5f;
        var trimmed = SpeechPhrasing.Trim(samples, 24_000);
        Assert.InRange(trimmed.Length, 480, 480 + 2 * 720 + 2);
        Assert.Empty(SpeechPhrasing.Trim(new float[100], 24_000));
    }

    [Fact]
    public void The_voice_is_given_whole_stretches_with_a_beat_only_where_the_narration_asks()
    {
        // No markers: one stretch, so the voice keeps its own breaks between sentences.
        var plain = SpeechPhrasing.Paragraphs("Look at the dark branch. The button is dark, but the text box is light.");
        Assert.Equal(new[] { "Look at the dark branch. The button is dark, but the text box is light." }, plain.Select(p => p.Text).ToArray());

        // A [pause] ends a stretch with a deliberate beat; further markers add more thinking time.
        var beat = SpeechPhrasing.Paragraphs("Why does that compile? [pause] Both text boxes implement the same interface. C# checks the type.");
        Assert.Equal(new[] { "Why does that compile?", "Both text boxes implement the same interface. C# checks the type." }, beat.Select(p => p.Text).ToArray());
        Assert.Equal(SpeechPhrasing.MarkedPause, beat[0].PauseAfter, 6);
        Assert.Equal(3 * SpeechPhrasing.MarkedPause, SpeechPhrasing.Paragraphs("Think about it. [pause] [pause] [pause] None.")[0].PauseAfter, 6);

        // A very long stretch is split between sentences, never inside one, with a short join.
        string sentence = "This sentence is here to make the stretch long enough to need splitting. ";
        var parts = SpeechPhrasing.Paragraphs(string.Concat(Enumerable.Repeat(sentence, 20)));
        Assert.True(parts.Count > 1);
        Assert.All(parts, p => Assert.True(p.Text.Length <= SpeechPhrasing.MaxPartLength && p.Text.EndsWith('.')));
        Assert.Equal(SpeechPhrasing.JoinPause, parts[0].PauseAfter);
        Assert.Equal(20, parts.Sum(p => p.Text.Split("This sentence").Length - 1));
    }

    [Fact]
    public void Speech_is_brought_to_an_even_level_without_clipping()
    {
        var quiet = Enumerable.Range(0, 1000).Select(i => (float)(0.02 * Math.Sin(i / 5.0))).ToArray();
        var levelled = NaturalVoices.Level(quiet);
        Assert.InRange(levelled.Max(s => Math.Abs((int)s)), 4000, 32767 * 0.9);
        var loud = Enumerable.Repeat(3f, 10).ToArray();
        Assert.All(NaturalVoices.Level(loud), s => Assert.True(s <= short.MaxValue));
    }

    [Fact]
    public void Unpacking_drops_the_top_folder_and_never_writes_outside()
    {
        var archive = Path.Combine(_dir.Path, "model.tar.bz2");
        using (var fs = File.Create(archive))
        using (var bz = new BZip2OutputStream(fs))
        using (var tar = new TarWriter(bz, TarEntryFormat.Pax))
        {
            void Add(string name, string text)
            {
                var e = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) };
                tar.WriteEntry(e);
            }
            Add("model-v1/tokens.txt", "a 1");
            Add("model-v1/data/x.txt", "x");
            Add("model-v1/../../escape.txt", "no");
        }
        var folder = Path.Combine(_dir.Path, "out");
        double last = 0;
        NaturalVoices.Unpack(archive, folder, p => last = p, CancellationToken.None);
        Assert.Equal(1, last);
        Assert.Equal("a 1", File.ReadAllText(Path.Combine(folder, "tokens.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "data", "x.txt")));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "escape.txt")));
    }

    /// <summary>Runs where the model has been downloaded (ClickTrail's own folder, or CT_NATURAL_VOICES pointing at a copy).</summary>
    [Fact]
    public async Task A_natural_voice_speaks_when_the_model_is_present()
    {
        var folder = Environment.GetEnvironmentVariable("CT_NATURAL_VOICES");
        var natural = new NaturalVoices(string.IsNullOrEmpty(folder) ? null : folder);
        if (!natural.IsAvailable) return;
        using (natural)
        {
            var speech = await natural.SpeakAsync("Click Save to keep your changes.", "Heart (natural, American, female)");
            Assert.NotNull(speech);
            Assert.InRange(speech!.Seconds, 1, 6);
            Assert.True(speech.Peak > 5000);
            var british = await natural.SpeakAsync("Open the File menu.", "George (natural, British, male)");
            Assert.NotNull(british);
            var indian = await natural.SpeakAsync("Hello friends! Today we will learn generics in C sharp.", "Omega (natural, Indian, male)");
            Assert.NotNull(indian);
            Assert.InRange(indian!.Seconds, 1.5, 10);
            if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
            {
                File.WriteAllBytes(Path.Combine(dir, "natural-voice.wav"), speech.ToWav());
                File.WriteAllBytes(Path.Combine(dir, "natural-voice-indian.wav"), indian.ToWav());
            }
        }
    }
}
