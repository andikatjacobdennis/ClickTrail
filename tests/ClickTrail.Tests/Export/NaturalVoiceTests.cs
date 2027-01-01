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
    public void The_voice_is_given_whole_thoughts_with_pauses_chosen_by_what_is_said()
    {
        // A sentence is never split at its colon; "And…" finishes the thought before it, so the two go together.
        var story = SpeechPhrasing.Thoughts("Two developers look at a huge switch statement. One of them says: let's use a strategy here. "
            + "And the other one knows exactly what to do. [pause] Hi, I'm Dennis, and this is the channel. That one word is what patterns are about.");
        Assert.Equal(new[]
        {
            "Two developers look at a huge switch statement.",
            "One of them says: let's use a strategy here. And the other one knows exactly what to do.",
            "Hi, I'm Dennis, and this is the channel.",
            "That one word is what patterns are about.",
        }, story.Select(p => p.Text).ToArray());
        Assert.Equal(new[] { SpeechPhrasing.ThoughtPause, SpeechPhrasing.BeatPause, SpeechPhrasing.ThoughtPause, 0 }, story.Select(p => p.PauseAfter).ToArray());

        // A question lands before its answer; a new point gets more room; a very short sentence leads straight on.
        var talk = SpeechPhrasing.Thoughts("Why should you care? Three reasons. First, vocabulary. It's a shape. So what does it cost?");
        Assert.Equal(new[] { "Why should you care?", "Three reasons.", "First, vocabulary. It's a shape.", "So what does it cost?" }, talk.Select(p => p.Text).ToArray());
        Assert.Equal(new[] { SpeechPhrasing.AskedPause, SpeechPhrasing.TopicPause, SpeechPhrasing.TopicPause, 0 }, talk.Select(p => p.PauseAfter).ToArray());

        // Each further [pause] adds thinking time.
        Assert.Equal(SpeechPhrasing.BeatPause + 2 * SpeechPhrasing.ExtraBeat, SpeechPhrasing.Thoughts("Think about it. [pause] [pause] [pause] None.")[0].PauseAfter, 6);

        // However much carries on, one go stays short enough to say well, and splits only between sentences.
        string sentence = "And this sentence carries on the thought before it, again and again. ";
        var parts = SpeechPhrasing.Thoughts("It starts here. " + string.Concat(Enumerable.Repeat(sentence, 20)));
        Assert.True(parts.Count > 1);
        Assert.All(parts, p => Assert.True(p.Text.Length <= SpeechPhrasing.MaxThoughtLength && p.Text.EndsWith('.')));
        Assert.Equal(20, parts.Sum(p => p.Text.Split("And this sentence").Length - 1));
    }

    [Theory]
    // A command, a name or a sign begins a sentence as well as a capital letter does.
    [InlineData("Then we build it all. |dotnet build reads the file. |It is done.")]
    [InlineData("First, go to drive C. |mkdir makes a folder. |%1 is its name, and that's all. |/k keeps the window. |--list-runtimes shows the rest.")]
    [InlineData("Stage this hunk? |y means yes. |n means no! |q means quit.")]
    [InlineData("It was \"Hi\". |string b equals a. |b plus plus. |\"Hi\" stays (for now). |'x' too.")]
    [InlineData("It is in README.md. |a slash means the old version. |We have 3. |2 of them are new.")]
    [InlineData("He said no. |“Why?” she asked. |Wait... |Then we go on.")]
    // Here it goes on: a shortened word, three dots, and marks that are part of what is said.
    [InlineData("It takes approx. five minutes, or approx. 5 hours. |At 5 p.m. we stop, e. g. here. |We use lists, sets, etc. and more.")]
    [InlineData("We write for vs. foreach, and in the U.S. we do the same.")]
    [InlineData("This repeats in select, move, resize... everywhere. |Or… nowhere.")]
    [InlineData("cd .. goes up. |cd ..\\.. is the answer. |git add . stages it all. |Press ? for help, or type dir /? and read it.")]
    // What says nothing of its own stays with the sentence before.
    [InlineData("It works. |→ Now we go on. :-)")]
    // Other languages.
    [InlineData("Mira p. ej. este archivo. |ren cambia el nombre. |¿Qué hace Ud. ahora? |nada.")]
    [InlineData("Prenons p. ex. ce fichier, ou ad es. questo. |ren change son nom.")]
    [InlineData("यह फ़ाइल है। |अब हम देखते हैं। |क्या यह काम करता है? |हाँ।")]
    [InlineData("  One.   |two.  ")]
    [InlineData("?")]
    [InlineData("")]
    public void A_sentence_may_begin_with_a_small_letter_or_a_sign(string marked) =>
        Assert.Equal(marked.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), SpeechPhrasing.Sentences(marked.Replace("|", "", StringComparison.Ordinal)));

    [Fact]
    public void A_sentence_with_a_small_letter_has_its_pause_too()
    {
        // The voice makes no pause before a small letter: as a thought of its own the sentence gets one, and with the one before it is said with a capital letter.
        var thoughts = SpeechPhrasing.Thoughts("To build everything, we need only one command. dotnet build reads the project file. Practice one. git log shows the last commits of this branch. "
            + "No. goto jumps, and it never comes back to us. [pause] first runs twice, and and is the last word of it. so what does it cost?");
        Assert.Equal(new[]
        {
            ("To build everything, we need only one command.", SpeechPhrasing.ThoughtPause),
            ("dotnet build reads the project file.", SpeechPhrasing.ThoughtPause),
            ("Practice one. Git log shows the last commits of this branch.", SpeechPhrasing.ThoughtPause),
            ("No. Goto jumps, and it never comes back to us.", SpeechPhrasing.BeatPause),
            // These are names and no words that turn to something new.
            ("first runs twice, and and is the last word of it.", SpeechPhrasing.ThoughtPause),
            ("so what does it cost?", 0),
        }, thoughts);
        // Signs stay as they are, and there the voice makes its pause by itself.
        Assert.Equal("Two lines. %1 is the first value.", Assert.Single(SpeechPhrasing.Thoughts("Two lines. %1 is the first value.")).Text);
    }

    [Fact]
    public void A_sound_track_ends_soon_after_its_last_sound_with_a_clean_fade()
    {
        // One second of sound, then three seconds of quiet: 0.4 s of the quiet is kept, the very end faded to nothing.
        var sound = new short[4 * 1000];
        for (int i = 0; i < 1000; i++) sound[i] = 8000;
        for (int i = 1000; i < sound.Length; i++) sound[i] = 50;
        var ended = VideoWriter.CleanEnd(sound, 1000);
        Assert.Equal(1000 + 400, ended.Length);
        Assert.Equal(0, ended[^1]);
        Assert.Equal(8000, ended[999]);

        // Sound right to the end, or nothing but quiet: left as it is.
        var full = Enumerable.Repeat((short)8000, 500).ToArray();
        Assert.Equal(Enumerable.Repeat((short)8000, 500), VideoWriter.CleanEnd(full, 1000));
        var quiet = new short[500];
        Assert.Equal(500, VideoWriter.CleanEnd(quiet, 1000).Length);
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
        ModelFiles.Unpack(archive, folder, p => last = p, CancellationToken.None);
        Assert.Equal(1, last);
        Assert.Equal("a 1", File.ReadAllText(Path.Combine(folder, "tokens.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "data", "x.txt")));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "escape.txt")));
    }

    /// <summary>
    /// A speech engine may leave out words that are not in its list, with only a line in its log. Words that lessons
    /// use and the list does not have must be heard, so an engine that skips them is not taken into use.
    /// </summary>
    [Fact]
    public async Task Words_that_are_not_in_the_word_list_are_spoken_too()
    {
        var folder = Environment.GetEnvironmentVariable("CT_NATURAL_VOICES");
        var natural = new NaturalVoices(string.IsNullOrEmpty(folder) ? null : folder);
        if (!natural.IsAvailable) return;
        using (natural)
            foreach (var word in new[] { "references", "examples", "ReferenceEquals" })
            {
                var once = await natural.SpeakAsync($"The {word} here.", "Heart (natural, American, female)");
                var often = await natural.SpeakAsync($"The {word} {word} {word} here.", "Heart (natural, American, female)");
                Assert.NotNull(once);
                Assert.NotNull(often);
                Assert.True(often!.Seconds > once!.Seconds + 0.6, $"\"{word}\" is left out: once {once.Seconds:0.00} s, three times {often.Seconds:0.00} s");
            }
    }

    [Fact]
    public void The_systems_finder_of_faces_does_not_bring_the_wrong_library_for_the_voice()
    {
        // Windows has an older copy of a library that the voice needs. The first one loaded serves the whole program, and with the older one the voice ends it.
        FaceTracker.Find(new float[320 * 240], 320, 240);
        Assert.True(VoiceLibrary.Load());
        Assert.NotNull(VoiceLibrary.Own);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var copies = me.Modules.Cast<System.Diagnostics.ProcessModule>().Where(m => string.Equals(m.ModuleName, "onnxruntime.dll", StringComparison.OrdinalIgnoreCase)).Select(m => m.FileName).ToList();
        Assert.Contains(VoiceLibrary.Own, copies, StringComparer.OrdinalIgnoreCase);

        // The older one is seen as such, so the voice says what to do instead of ending the program.
        Assert.False(VoiceLibrary.IsOwn(Path.Combine(Environment.SystemDirectory, "onnxruntime.dll"), VoiceLibrary.Own!));
        Assert.False(VoiceLibrary.IsOwn(null, VoiceLibrary.Own!));
        Assert.True(VoiceLibrary.IsOwn(@"\\?\" + VoiceLibrary.Own!.ToUpperInvariant(), VoiceLibrary.Own!));
    }

    /// <summary>Captions, commands and marks go by the words, so these come when the voice says them, also after numbers, addresses and signs.</summary>
    [Fact]
    public async Task With_a_natural_voice_every_thought_comes_when_it_is_heard()
    {
        var folder = Environment.GetEnvironmentVariable("CT_NATURAL_VOICES");
        var natural = new NaturalVoices(string.IsNullOrEmpty(folder) ? null : folder);
        if (!natural.IsAvailable) return;
        const string narration = "With `2>&1` the errors go there too. Port 5001 is open on 0.0.0.0:5001, for everyone. Its address is 10.20.56.38 today. Here is the last one.";
        using (natural)
        {
            var voice = new VoiceLayer();
            var made = await natural.SpeakAsync(voice.ForSpeech(narration, null, null), "Heart (natural, American, female)");
            var speech = voice.WithReading(made, narration, null, null)!;
            // Between two thoughts there is nothing at all for a while, as there never is inside one.
            var heard = new List<double>();
            for (int k = 0, quiet = 0; k < speech.Samples.Length; k++)
            {
                if (speech.Samples[k] == 0) { quiet++; continue; }
                if (quiet > 0.3 * speech.SampleRate) heard.Add(k / (double)speech.SampleRate);
                quiet = 0;
            }
            var words = SpeechTiming.Words(narration, speech.Seconds, SpeechTiming.Voiced(speech));
            Assert.Equal(3, heard.Count);
            foreach (var (first, at) in new[] { "Port", "Its", "Here" }.Zip(heard)) Assert.InRange(words.Single(w => w.Text == first).Start, at - 0.1, at + 0.1);
        }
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
