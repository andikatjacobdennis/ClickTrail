using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What is said in a sound: read in pieces, and made into words, sentences, captions and text.</summary>
public class SpokenWordsTests
{
    private static IReadOnlyList<TimedWord> At(params (string Text, double Start, double End)[] words) => words.Select(w => new TimedWord(w.Text, w.Start, w.End)).ToList();
    private static string Told(IEnumerable<TimedWord> words) => string.Join(" ", words.Select(w => w.Text));

    private static void Same(IReadOnlyList<TimedWord> expected, IReadOnlyList<TimedWord> heard, double near = 0.03)
    {
        Assert.Equal(Told(expected), Told(heard));
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.True(Math.Abs(expected[i].Start - heard[i].Start) <= near, $"\"{expected[i].Text}\" is said at {expected[i].Start:0.00} s and was heard at {heard[i].Start:0.00} s");
            Assert.True(Math.Abs(expected[i].End - heard[i].End) <= near, $"\"{expected[i].Text}\" ends at {expected[i].End:0.00} s and was heard to {heard[i].End:0.00} s");
        }
    }

    // ------------------------------------------------------------------ reading a sound

    [Theory]
    [InlineData(16_000)]
    [InlineData(48_000)]
    public void Every_word_of_a_long_recording_is_heard_at_its_time(int rate)
    {
        var speech = new MadeSpeech();
        var said = MadeSpeech.Timed(MadeSpeech.Words(120) + " " + MadeSpeech.Words(60) + ".", start: 1.2);
        // Somebody thinks for a while in the middle.
        for (int i = 100; i < said.Count; i++) said[i] = said[i] with { Start = said[i].Start + 7, End = said[i].End + 7 };
        var listener = new ToneListener(speech);
        var told = new List<double>();
        var heard = SpokenWords.Read(speech.Sound(said[^1].End + 4, said, rate), listener, new Told_(told));
        Same(said, heard);
        Assert.True(listener.Longest <= SpokenWords.Longest + 0.51, $"{listener.Longest:0.00} s were read at once");
        Assert.True(listener.Heard < said[^1].End - 5, "the long pause was read too");
        Assert.InRange(listener.Reads, 3, 6);
        Assert.Equal(1, told[^1], 6);
        Assert.Equal(told.OrderBy(x => x), told);
        Assert.Equal(0, listener.Rests);   // more may follow
    }

    private sealed class Told_(List<double> to) : IProgress<double> { public void Report(double value) => to.Add(value); }

    [Fact]
    public void Only_the_stretches_that_are_asked_for_are_read()
    {
        var speech = new MadeSpeech();
        var said = MadeSpeech.Timed(MadeSpeech.Words(100));
        var sound = speech.Sound(said[^1].End + 1, said);
        var listener = new ToneListener(speech);
        double from = said[20].Start - 0.03, to = said[34].End + 0.03;
        Same(said.GetRange(20, 15), SpokenWords.Read(sound, listener, within: new[] { (from, to) }), 0.035);
        Assert.InRange(listener.Heard, to - from - 0.5, to - from + 1);
        // Two that touch or lie over each other say nothing twice.
        var twice = SpokenWords.Read(sound, new ToneListener(speech), within: new[] { (0.0, said[30].End + 0.03), (said[30].End + 0.03, 60.0), (0.0, said[30].End + 0.03) });
        Same(said, twice, 0.035);
        Assert.Empty(SpokenWords.Read(sound, listener, within: new[] { (said[^1].End + 0.2, 900.0) }));
    }

    [Fact]
    public void Quiet_is_not_read_and_reading_stops_when_told_to()
    {
        var speech = new MadeSpeech();
        var listener = new ToneListener(speech);
        Assert.Empty(SpokenWords.Read(new PcmAudio(16_000, new short[16_000 * 30]), listener));
        Assert.Empty(SpokenWords.Read(new PcmAudio(16_000, Array.Empty<short>()), listener));
        Assert.Equal(0, listener.Reads);
        var said = MadeSpeech.Timed(MadeSpeech.Words(240));
        using var stop = new CancellationTokenSource();
        listener.Before = () => { if (listener.Reads == 1) stop.Cancel(); };
        Assert.ThrowsAny<OperationCanceledException>(() => SpokenWords.Read(speech.Sound(said[^1].End + 1, said), listener, null, stop.Token));
        Assert.Equal(1, listener.Reads);
    }

    [Fact]
    public void A_sound_is_parted_where_the_voice_pauses_longest_and_nothing_of_it_is_left_out()
    {
        var speech = new MadeSpeech();
        // Sentences with short pauses, and a longer one after every seventh.
        var said = MadeSpeech.Timed(MadeSpeech.Words(150), pause: 0.3);
        for (int i = 35; i < said.Count; i++) said[i] = said[i] with { Start = said[i].Start + 0.5 * (i / 35), End = said[i].End + 0.5 * (i / 35) };
        var sound = speech.Sound(said[^1].End + 2, said);
        var parts = SpokenWords.Parts(sound);
        for (int i = 0; i < parts.Count; i++)
        {
            Assert.InRange(parts[i].End - parts[i].Start, 1, SpokenWords.Longest + 0.51);
            if (i > 0) Assert.True(parts[i].Start >= parts[i - 1].End - 1e-9);
        }
        Assert.All(said, w => Assert.Contains(parts, p => p.Start < w.Start && p.End > w.End));
        // Each goes on right after one of the longer pauses.
        foreach (var p in parts.Skip(1)) Assert.Contains(new[] { 35, 70, 105, 140 }, i => Math.Abs(said[i].Start - 0.25 - p.Start) < 0.03);
        // A pause of three seconds is in none of them, however short they are.
        var two = SpokenWords.Parts(speech.Sound(20, At(("one", 2, 2.4), ("two", 6, 6.4))));
        Assert.Equal(2, two.Count);
        Assert.Equal((1.75, 2.65, 5.75, 6.65), (Math.Round(two[0].Start, 2), Math.Round(two[0].End, 2), Math.Round(two[1].Start, 2), Math.Round(two[1].End, 2)));
        Assert.Single(SpokenWords.Parts(speech.Sound(20, At(("one", 2, 2.4), ("two", 5, 5.4)))));
        // At the start and end of a sound there may be no quiet beside the voice.
        Assert.Equal(new[] { (0.0, 1.0) }, SpokenWords.Parts(speech.Sound(1, At(("all", 0, 1)))).Select(p => (Math.Round(p.Start, 2), Math.Round(p.End, 2))));
    }

    [Fact]
    public void A_voice_that_never_pauses_is_parted_where_it_is_quietest()
    {
        // A hum of 70 seconds that is a little softer at 17.5, 40 and 58 seconds.
        var samples = new short[16_000 * 70];
        var soft = new[] { 17.5, 40, 58 };
        for (int k = 0; k < samples.Length; k++)
        {
            double t = k / 16_000.0;
            samples[k] = (short)((soft.Any(s => Math.Abs(t - s) < 0.05) ? 4000 : 8000) * Math.Sin(t * 200 * Math.Tau));
        }
        var parts = SpokenWords.Parts(new PcmAudio(16_000, samples));
        Assert.Equal(4, parts.Count);
        for (int i = 0; i < 3; i++) Assert.InRange(parts[i].End, soft[i] - 0.06, soft[i] + 0.06);
        for (int i = 1; i < 4; i++) Assert.Equal(parts[i - 1].End, parts[i].Start, 6);
        Assert.Equal((0, 70), (Math.Round(parts[0].Start, 2), Math.Round(parts[^1].End, 2)));
    }

    [Fact]
    public void Signs_that_mean_something_in_a_narration_become_plain_ones_and_no_word_lies_over_another()
    {
        var speech = new MadeSpeech();
        var listener = new ToneListener(speech) { Says = w => w switch { "stress" => "*stress*", "code" => "`code`", "mark" => "[mark]", "nothing" => " * ", "two" => "two words", _ => w } };
        var said = At(("stress", 1, 1.2), ("code", 1.3, 1.5), ("mark", 1.6, 1.8), ("nothing", 1.9, 2.1), ("two", 2.2, 2.4));
        Assert.Equal("stress 'code' (mark) twowords", Told(SpokenWords.Read(speech.Sound(3, said), listener)));
        // What an engine times wrongly is put in order.
        var wrong = SpokenWords.Read(speech.Sound(3, At(("a", 1, 2))), new Fixed(new("one", 0.5, 0.9), new("two", 0.3, 5), new("three", 0.6, 0.6), new("four", 99, 100)));
        Assert.Equal("one two three four", Told(wrong));
        for (int i = 0; i < wrong.Count; i++)
        {
            Assert.True(wrong[i].End >= wrong[i].Start);
            if (i > 0) Assert.True(wrong[i].Start >= wrong[i - 1].End && wrong[i].Start >= wrong[i - 1].Start);
        }
        Assert.InRange(wrong[^1].Start, 1.9, 2.26);   // not after the end of what was read
    }

    /// <summary>Always hears the same.</summary>
    private sealed class Fixed(params TimedWord[] words) : ISpeechReader
    {
        public bool IsInstalled => true;
        public bool IsAvailable => true;
        public string SizeText => "";
        public bool Understands(string language) => true;
        public Task DownloadAsync(IProgress<double>? progress, CancellationToken ct) => Task.CompletedTask;
        public void Remove() { }
        public void Rest() { }
        public IReadOnlyList<TimedWord> Read(PcmAudio sound, CancellationToken ct) => words;
    }

    // ------------------------------------------------------------------ pieces of words

    [Fact]
    public void Pieces_become_words_with_their_times()
    {
        string[] pieces = { "▁Open", "▁the", "▁sett", "ings", ",", "▁then", "▁sa", "ve", "." };
        float[] starts = { 0.24f, 0.48f, 0.64f, 0.8f, 0.96f, 1.28f, 1.52f, 1.6f, 1.76f };
        var words = SpokenWords.FromPieces(pieces, starts, null, 3);
        Assert.Equal("Open the settings, then save.", Told(words));
        Assert.Equal(new[] { 0.24, 0.48, 0.64, 1.28, 1.52 }, words.Select(w => Math.Round(w.Start, 2)));
        // A piece lasts 0.16 s when nobody says how long, but never into the next word; a full stop is not heard.
        Assert.Equal(new[] { 0.4, 0.64, 0.96, 1.44, 1.76 }, words.Select(w => Math.Round(w.End, 2)));
        // The same with spaces for the sign, and with how long each lasts.
        var lasts = SpokenWords.FromPieces(pieces.Select(p => p.Replace('▁', ' ')).ToArray(), starts, new[] { 0.1f, 0.3f, 0.08f, 0.24f, 0.4f, 0.08f, 0, 0.32f, 0.08f }, 3);
        Assert.Equal(new[] { 0.34, 0.64, 1.04, 1.36, 1.92 }, lasts.Select(w => Math.Round(w.End, 2)));
        // The first piece begins a word also without a space; what lies after the sound's end is at its end.
        Assert.Equal(new[] { ("Hi", 0.1, 0.26), ("you", 1.0, 1.02) }, SpokenWords.FromPieces(new[] { "Hi", " you" }, new[] { 0.1f, 9 }, null, 1).Select(w => (w.Text, Math.Round(w.Start, 2), Math.Round(w.End, 2))));
        Assert.Empty(SpokenWords.FromPieces(null, null, null, 1));
        Assert.Empty(SpokenWords.FromPieces(new[] { "a", "b" }, new[] { 0f }, null, 1));
        Assert.Empty(SpokenWords.FromPieces(new[] { "▁", " " }, new[] { 0f, 1 }, null, 2));
    }

    [Theory]
    [InlineData("done.", true)]
    [InlineData("really?\"", true)]
    [InlineData("so…", true)]
    [InlineData("है।", true)]
    [InlineData("(yes!)", true)]
    [InlineData("then,", false)]
    [InlineData("then", false)]
    [InlineData("\"", false)]
    [InlineData("", false)]
    public void The_end_of_a_sentence_is_seen(string word, bool ends) => Assert.Equal(ends, SpokenWords.EndsSentence(word));

    // ------------------------------------------------------------------ sentences, captions, text

    [Fact]
    public void Words_become_sentences_and_paragraphs()
    {
        var words = At(("Open", 1, 1.2), ("it.", 1.3, 1.5), ("Now", 1.7, 1.9), ("save", 2, 2.2), ("it", 6, 6.1), ("again.", 6.2, 6.6), ("Done", 6.8, 7));
        var sentences = SpokenWords.Sentences(words);
        Assert.Equal(new[] { ("Open it.", 1, 1.5), ("Now save", 1.7, 2.2), ("it again.", 6, 6.6), ("Done", 6.8, 7) }, sentences.Select(s => (s.Text, s.Start, s.End)));
        Assert.Equal("Open it. Now save\n\nit again. Done", SpokenWords.Text(words));
        Assert.Equal("", SpokenWords.Text(At()));
        // Somebody who never ends a sentence.
        var endless = MadeSpeech.Timed(string.Join(' ', Enumerable.Repeat("and", 150)));
        Assert.All(SpokenWords.Sentences(endless), s => Assert.InRange(s.Text.Split(' ').Length, 1, 61));
        Assert.Equal(150, SpokenWords.Sentences(endless).Sum(s => s.Text.Split(' ').Length));
    }

    [Fact]
    public void Stretches_of_a_voice_are_joined_where_a_sentence_goes_on()
    {
        var words = At(("Open", 1, 1.3), ("the", 2, 2.2), ("file.", 2.3, 2.6), ("Then", 3.5, 3.8), ("wait", 8, 8.3), ("a", 9, 9.1), ("bit.", 9.2, 9.5));
        IReadOnlyList<(double Start, double End)> voiced = new[] { (1.0, 1.3), (2.0, 2.6), (3.5, 3.8), (8.0, 8.3), (9.0, 9.5) };
        Assert.Equal(new[] { (1.0, 2.6), (3.5, 3.8), (8.0, 9.5) }, SpokenWords.BySentence(voiced, words));   // 4.2 s of quiet part them in any case
        Assert.Equal(voiced, SpokenWords.BySentence(voiced, At()));
        // A stretch in which no word was heard (a cough) stands alone.
        Assert.Equal(new[] { (0.2, 0.4), (1.0, 2.6), (3.5, 3.8), (8.0, 9.5) }, SpokenWords.BySentence(voiced.Prepend((0.2, 0.4)).ToList(), words));
    }

    [Fact]
    public void Captions_stand_while_they_are_said()
    {
        var words = MadeSpeech.Timed("Open the settings and choose the page about your voice, then select the button beside it. Now it is downloaded. Wait.", start: 2);
        words[^1] = words[^1] with { Start = words[^1].Start + 4, End = words[^1].End + 4 };
        var cues = SpokenWords.Captions(words);
        Assert.Equal(Told(words), string.Join(" ", cues.Select(c => c.Text)));
        Assert.Equal(2, cues[0].Start);
        Assert.True(cues.Count >= 4);
        for (int i = 1; i < cues.Count; i++) Assert.True(cues[i].Start >= cues[i - 1].End - 1e-9);
        Assert.Equal("Wait.", cues[^1].Text);
        Assert.Equal(words[^1].Start, cues[^1].Start);
        Assert.InRange(cues[^2].End, words[^2].End, words[^2].End + 0.61);   // it does not stand over the long pause
        Assert.All(cues, c => Assert.True(c.End > c.Start));
        Assert.Empty(SpokenWords.Captions(At()));
    }

    // ------------------------------------------------------------------ a text beside what was heard

    [Fact]
    public void A_text_is_laid_beside_what_was_heard()
    {
        string[] text = "Press the Save button, then close its window.".Split(' '), heard = "press save the button um then close its big window".Split(' ');
        var which = SpokenWords.Align(text, heard);
        Assert.Equal(new[] { "press", "button", "then", "close", "its", "window" }, which.Where(k => k >= 0).Select(k => heard[k]).Where(w => w is not ("the" or "save")));
        Assert.Equal(7, which.Count(k => k >= 0));   // of two that changed places, one is found
        Assert.Equal(which.Where(k => k >= 0), which.Where(k => k >= 0).OrderBy(k => k));
        Assert.Equal(9, which[^1]);
        Assert.All(SpokenWords.Align(text, Array.Empty<string>()), k => Assert.Equal(-1, k));
        Assert.Empty(SpokenWords.Align(Array.Empty<string>(), heard));
        Assert.All(SpokenWords.Align(new[] { "one", "two" }, new[] { "three", "four", "five" }), k => Assert.Equal(-1, k));
        // Signs do not matter, and what is only a sign is no word.
        Assert.Equal(new[] { 0, -1, 1 }, SpokenWords.Align(new[] { "\"Now,\"", "–", "go!" }, new[] { "now", "Go." }));
    }

    [Fact]
    public void Long_texts_are_laid_beside_each_other_quickly()
    {
        var random = new Random(5);
        var text = Enumerable.Range(0, 9000).Select(_ => "word" + random.Next(700)).ToList();
        var heard = new List<string>();
        var true_ = new List<int>();
        for (int i = 0; i < text.Count; i++)
        {
            if (i is >= 4000 and < 4350 || random.NextDouble() < 0.03) { true_.Add(-1); continue; }   // a paragraph was not read, and now and then a word
            if (random.NextDouble() < 0.03) heard.Add("uh" + random.Next(50));
            true_.Add(heard.Count);
            heard.Add(random.NextDouble() < 0.04 ? "wrong" + random.Next(50) : text[i]);
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var which = SpokenWords.Align(text, heard);
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:0.0} s");
        int right = Enumerable.Range(0, text.Count).Count(i => true_[i] >= 0 && heard[true_[i]] == text[i] ? which[i] == true_[i] : which[i] != true_[i] || which[i] < 0);
        Assert.True(right > text.Count * 0.985, $"{right} of {text.Count}");
    }

    [Fact]
    public void A_text_that_was_read_aloud_gets_the_times_at_which_it_was_heard()
    {
        var said = MadeSpeech.Timed("Open the settings and choose the page. Then save.");
        const string written = "Open the settings, and choose this page. Then save.";
        var text = SpeechTiming.Words(written, 5);
        foreach (var voiced in new[] { null, SpeechTiming.Voiced(new MadeSpeech().Sound(5, said)) })
        {
            var at = SpokenWords.At(written, 5, voiced, said);
            Assert.Equal(text.Select(w => w.Text), at.Select(w => w.Text));
            for (int i = 0; i < at.Count; i++) Assert.InRange(at[i].Start, said[i].Start - 0.3, said[i].Start + 0.3);
        }
        // Something else was said, or nothing: only the pauses count.
        Assert.Equal(text, SpokenWords.At(written, 5, null, MadeSpeech.Timed("Nobody ever reads this kind of long and winding text aloud.")));
        Assert.Equal(text, SpokenWords.At(written, 5, null, Array.Empty<TimedWord>()));
    }
}
