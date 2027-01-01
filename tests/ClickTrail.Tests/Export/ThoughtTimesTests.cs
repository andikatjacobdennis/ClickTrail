using System.Globalization;
using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A natural voice speaks thought by thought, and when each thought begins is kept with the sound. Captions, typed commands and marks then come when the voice
/// says them, also where a narration has numbers, addresses and signs that are said much longer than they are written.
/// </summary>
[Collection("Kept speech")]   // tests that choose where speech is kept run one after the other
public sealed class ThoughtTimesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>
    /// A voice of tones that speaks thought by thought as the natural voices do. A number is said as long as a person needs for it, and in the middle of a
    /// thought the voice breathes as long as between two thoughts, so that the pauses alone do not tell where one begins.
    /// </summary>
    private sealed class Reader(MadeSpeech tones) : INarrator
    {
        private const int Rate = 24_000;
        public readonly List<string> Said = new();
        /// <summary>How speech is found again that was kept without its thoughts.</summary>
        public Func<PcmAudio, string, PcmAudio?> Before = NaturalVoices.WithThoughts;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public PcmAudio? WithThoughts(PcmAudio kept, string text, string? voice) => Before(kept, text);

        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
        {
            Said.Add(text);
            return Task.FromResult<PcmAudio?>(Speak(text, pace));
        }

        /// <summary>The same, without noting that it was asked for.</summary>
        public PcmAudio Speak(string text, double pace = 1) => NaturalVoices.Joined(SpeechPhrasing.Thoughts(text).Select(t => (t.Text, Thought(t.Text, pace), t.PauseAfter)), Rate)!;

        private float[] Thought(string text, double pace)
        {
            // Quiet at both ends, as a voice engine gives it.
            double at = 0.2;
            var words = new List<TimedWord>();
            foreach (var w in text.Split(' '))
            {
                double takes = Takes(w) / pace;
                words.Add(new TimedWord(w, at, at + takes));
                at += takes + (words.Count % 7 == 4 ? 0.45 : 0.06);
            }
            // Never quite nothing, as in every voice: only what is put between two thoughts is.
            return tones.Sound(at + 0.15, words, Rate).Samples.Select(s => s / 32768f + 0.0003f).ToArray();
        }

        /// <summary>As the natural voice needs for them: "10.20.56.38" is "ten point twenty point fifty-six point thirty-eight".</summary>
        private static double Takes(string word) => word.TrimEnd('.', ',', '?', '!', ')', ';') switch
        {
            "10.20.56.38" => 2.5, "0.0.0.0:5001" => 2.7, "255.255.254.0" => 4.3, "192.168.178.24" => 3.9, "https://corp.example.com:8443/status" => 4.6, "8443" => 1.6, "1,024" => 1.2,
            var w when w.Any(char.IsDigit) => 0.4 + 0.12 * w.Length,
            var w => 0.12 + 0.045 * w.Length,
        };
    }

    /// <summary>The narration without the "|" that stand before each new thought, and the written word that each thought begins with.</summary>
    private static (string Narration, List<int> First) Parted(string text) =>
        (text.Replace("|", "", StringComparison.Ordinal), text.Split('|').SkipLast(1).Select((_, k) => VoiceMarks.WordList(string.Concat(text.Split('|').Take(k + 1))).Count).Prepend(0).ToList());

    /// <summary>When each thought is heard, from nothing but the sound itself: every word has a tone of its own.</summary>
    private static List<double> Heard(PcmAudio sound, MadeSpeech tones, string spoken)
    {
        var words = new ToneListener(tones).Read(sound, default);
        var thoughts = SpeechPhrasing.Thoughts(spoken).Select(t => t.Text.Split(' ')).ToList();
        Assert.Equal(thoughts.SelectMany(t => t), words.Select(w => w.Text));
        var starts = new List<double>();
        int at = 0;
        foreach (var t in thoughts) { starts.Add(words[at].Start); at += t.Length; }
        return starts;
    }

    private static readonly IReadOnlyDictionary<int, string> NoPictures = new Dictionary<int, string>();

    private static CompositionTimeline Timed(VideoComposition c, INarrator narrator) => new VideoWriter(narrator).Timed(c, null, NoPictures, new List<string>(), default)!;

    public static TheoryData<string> WithNumbersAndSigns => new()
    {
        "Port 5001 is open on 0.0.0.0:5001 and on port 8443 as well, so every computer can reach it. |Its address is 10.20.56.38, and the mask is 255.255.254.0 as we saw. " +
            "|Now `2>&1` sends the errors to the same file. |That was 50% of 1,024 lines.",
        "Is the page at https://corp.example.com:8443/status still there? |The first line of the answer is HTTP/1.1 200 OK. Then the server closes the line. |We see 3 of 4 answers.",
        "Type `ping -n 4 10.20.56.38` and press Enter. [pause] |Each line says time=14ms and TTL=57 for the same address. [pause 2] |We sent 4, got 4 and lost 0 (0% loss). |Now 192.168.178.24 is next, " +
            "with a much longer way to go. |Its answers take 3.5 times as long.",
        "The mark `>` makes a new file, `>>` adds to it, and `|` gives it to the next program. |That is a + b = c in 1 line, or 12 with the comments & notes. |Here's C:\\Users\\sam\\notes.txt on my computer.",
        // Sentences that begin with a command in small letters or with a sign.
        "To see if 10.20.56.38 answers, we need only one command. |ping 10.20.56.38 asks that computer 4 times and waits for it. |`dotnet build` makes the program for port 8443 again. |%1 is the first value that you type after it.",
    };

    [Theory]
    [MemberData(nameof(WithNumbersAndSigns))]
    public void Every_thought_comes_on_the_screen_when_it_is_heard(string marked)
    {
        // "|" as code is a sign of the narration itself.
        var (narration, first) = Parted(marked.Replace("`|`", "`¦`", StringComparison.Ordinal));
        narration = narration.Replace('¦', '|');
        var words = VoiceMarks.WordList(narration);
        // A command, a shape and a marker with the first words of each thought, and a command that comes with its sentence.
        string Phrase(int k) => string.Join(' ', words.Skip(first[k]).Take(3).Select(w => w.Text));
        var c = new VideoComposition
        {
            Canvas = { Resolution = "HD", Fps = 15, Captions = true },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Terminal, Title = "Console", Narration = narration,
                    Steps = first.Select((_, k) => new SceneStep { Command = "dir", At = new Moment { Word = Phrase(k) } }).ToList(),
                    Overlays = first.Select((_, k) => new Overlay { Type = OverlayType.Keys, Text = "Enter", At = new Moment { Word = Phrase(k) } }).ToList(),
                },
                new Scene { Kind = SceneKind.Terminal, Title = "Again", Narration = narration, Steps = Enumerable.Range(0, SpokenSentences(words)).Select(_ => new SceneStep { Command = "a" }).ToList() },
            },
        };
        Assert.Empty(c.Validate());
        var tones = new MadeSpeech();
        var narrator = new Reader(tones);
        var t = Timed(c, narrator);

        var spoken = narrator.Said[0];
        var heard = Heard(narrator.Speak(spoken), tones, spoken);
        Assert.Equal(first.Count, heard.Count);
        Assert.True(heard.Count >= 3);
        for (int scene = 0; scene < 2; scene++)
        {
            double voice = t.VoiceStart(scene);
            var said = t.NarrationWords(scene);
            Assert.Equal(words.Select(w => w.Text), said.Select(w => w.Text));
            Assert.All(said.Zip(said.Skip(1)), p => Assert.True(p.First.Start <= p.Second.Start && p.First.Start <= p.First.End, $"\"{p.First.Text}\" and \"{p.Second.Text}\" are out of order"));
            var captions = t.CaptionTimes(scene);
            for (int k = 0; k < heard.Count; k++)
            {
                double at = heard[k] + voice;
                void Near(double when, string what) => Assert.True(Math.Abs(when - at) <= 0.1, $"{what} of \"{Phrase(k)}\" comes at {when:0.00} s, the voice at {at:0.00} s");
                Near(said[first[k]].Start, "the first word");
                // The captions change to it: no piece begins with the end of the thought before.
                Near(captions.Select(p => p.Start).MinBy(s => Math.Abs(s - at)), "a caption");
                Assert.Contains(captions, p => Math.Abs(p.Start - at) <= 0.1 && p.Text.StartsWith(words[first[k]].Text, StringComparison.Ordinal));
                if (scene > 0) continue;
                Near(t.Composition.Scenes[0].Overlays[k].Start, "the key sign");
                // The one before has to be typed first.
                double typed = t.Lesson(0)!.Steps[k];
                Near(typed, "the command");
            }
        }
        // Without an "at" each command comes with its sentence.
        var sentences = LessonSchedule.SentenceStarts(t.NarrationWords(1));
        foreach (var h in heard) Assert.Contains(sentences, s => Math.Abs(s - h - t.VoiceStart(1)) <= 0.1);
        Assert.Equal(sentences.Take(3), t.Lesson(1)!.Steps.Take(3));
    }

    /// <summary>
    /// Several short sentences are said in one go. These are the stretches of a natural voice for some of them, and when it says the word after each "|":
    /// that was found by letting it say what stands before alone.
    /// </summary>
    [Theory]
    [InlineData("One line is new. |The API needs a few seconds to start, and the browser would be too early.", "0.03-0.78 1.01-1.45 1.74-4.25 4.43-5.55 5.67-6.32", 1.74)]
    [InlineData("The d means drive. |It changes the drive and the folder together.", "0.02-0.92 1.09-1.57 1.85-3.32 3.45-3.65 3.77-4.67", 1.85)]
    // Also with a small letter at the beginning of one.
    [InlineData("timeout waits 5 seconds. |On a slow computer, write a bigger number.", "0.04-0.95 1.15-1.91 2.23-4.81", 2.23)]
    [InlineData("Only the two files. |copy takes the files in a folder, but not the folders inside it.", "0.03-0.9 1.08-1.57 1.85-2.81 2.94-3.6 3.75-4.68 4.85-6.17", 1.85)]
    [InlineData("No. |goto jumps, and it never comes back.", "0.04-0.58 0.87-3.28", 0.87)]
    public void A_sentence_inside_a_thought_comes_when_it_is_heard(string marked, string stretches, double heard)
    {
        var (narration, first) = Parted(marked);
        var words = InOneGo(narration, stretches.Split(' ').Select(s => s.Split('-').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray()).Select(s => (s[0], s[1])).ToList());
        var second = words[first[1]];
        Assert.True(Math.Abs(second.Start - heard) <= 0.02, $"\"{second.Text}\" comes at {second.Start:0.00} s, the voice says it at {heard:0.00} s");
    }

    /// <summary>The words of a narration that is said as one thought, by a voice that is heard in these stretches.</summary>
    private static IReadOnlyList<TimedWord> InOneGo(string narration, List<(double Start, double End)> voice)
    {
        const int rate = 8000;
        var samples = new short[(int)((voice[^1].End + 0.1) * rate)];
        foreach (var (start, end) in voice) for (int i = (int)(start * rate); i < end * rate; i++) samples[i] = (short)(8000 * Math.Sin(i * 0.4));
        var layer = new VoiceLayer();
        string thought = Assert.Single(SpeechPhrasing.Thoughts(layer.ForSpeech(narration, null, null))).Text;
        var speech = layer.WithReading(new PcmAudio(rate, samples) { Thoughts = new[] { new SpokenThought(thought, 0) } }, narration, null, null)!;
        return SpeechTiming.Words(narration, speech.Seconds, SpeechTiming.Voiced(speech));
    }

    [Fact]
    public void A_list_of_hundreds_of_things_in_one_sentence_does_not_take_long()
    {
        const int things = 600;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var words = InOneGo(string.Join(", ", Enumerable.Repeat("apple", things)) + ".", Enumerable.Range(0, things).Select(i => (i * 0.6, i * 0.6 + 0.4)).ToList());
        // It took most of a minute when every comma was compared with every pause, and everything between them.
        Assert.True(clock.Elapsed.TotalSeconds < 10, $"{clock.Elapsed.TotalSeconds:0.0} s");
        Assert.All(words.Select((w, i) => (w.Start, At: i * 0.6)), w => Assert.InRange(w.Start, w.At - 0.02, w.At + 0.02));
    }

    [Fact]
    public void The_presenter_moves_with_the_sentence_that_is_heard()
    {
        var (narration, first) = Parted("Port 5001 is open on 0.0.0.0:5001, its address is 10.20.56.38, and the mask is 255.255.254.0 here. |Remember this rule for all of your networks at home. " +
            "|ping 192.168.178.24 is a mistake that many people make. |Is the page at https://corp.example.com:8443/status still there for us?");
        var tones = new MadeSpeech();
        var narrator = new Reader(tones);
        var c = new VideoComposition { Presenter = new PresenterLayer { Style = "mascot" }, Scenes = { new Scene { Kind = SceneKind.Code, Title = "x", Code = "a", Narration = narration } } };
        var t = Timed(c, narrator);
        var heard = Heard(narrator.Speak(narrator.Said[0]), tones, narrator.Said[0]);
        var moves = new PresenterDirector(t).Cues.Where(q => q.At >= 2 && q.Cue.Action is { } a && a != PresenterAction.Talk).ToList();
        Assert.Equal(new PresenterAction?[] { PresenterAction.PointUp, PresenterAction.Facepalm, PresenterAction.LeanIn }, moves.Select(q => q.Cue.Action));
        for (int k = 0; k < 3; k++) Assert.InRange(moves[k].At, heard[k + 1] + t.VoiceStart(0) - 0.1, heard[k + 1] + t.VoiceStart(0) + 0.1);
        Assert.Equal(4, first.Count);
        // By the length of the text, as it was, the rule came more than a second too early.
        double even = t.VoiceStart(0) + t.NarrationSeconds[0] * (narration.IndexOf("Remember", StringComparison.Ordinal) / (double)narration.Length);
        Assert.True(even < moves[0].At - 1, $"{even:0.00} s and {moves[0].At:0.00} s");
    }

    private static int SpokenSentences(IReadOnlyList<(string Text, bool Code)> words) => words.Count(w => SpokenWords.EndsSentence(w.Text));

    [Fact]
    public void Times_that_a_scene_sets_by_hand_win()
    {
        var (narration, first) = Parted("Its address is 10.20.56.38, and the mask is 255.255.254.0 here. |Port 5001 is open on 0.0.0.0:5001 for all of them. |The third one is 8443, for the pages.");
        var tones = new MadeSpeech();
        var narrator = new Reader(tones);
        CompositionTimeline With(params WordTime[] times) => Timed(new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Narration = narration, WordTimes = times.ToList() } } }, narrator);
        var plain = With();
        var heard = Heard(narrator.Speak(narrator.Said[0]), tones, narrator.Said[0]);
        double voice = plain.VoiceStart(0), length = plain.NarrationSeconds[0];
        double Start(CompositionTimeline t, int word) => t.NarrationWords(0)[word].Start - voice;

        // The word that a thought begins with, and one in the middle of another.
        var set = With(new WordTime { Word = "Port", At = heard[1] + 0.4 }, new WordTime { Word = "pages", At = length - 0.3 });
        Assert.Equal(heard[1] + 0.4, Start(set, first[1]), 6);
        Assert.Equal(length - 0.3, Start(set, set.NarrationWords(0).Count - 1), 6);
        Assert.InRange(Start(set, first[2]), heard[2] - 0.1, heard[2] + 0.1);
        // What comes before a time that is set and is known to be heard after it, or the other way round: only what is set counts.
        var early = With(new WordTime { Word = "third", At = heard[1] - 0.5 });
        Assert.Equal(heard[1] - 0.5, Start(early, first[2] + 1), 6);
        Assert.True(Start(early, first[1]) < heard[1] - 0.5);
        var late = With(new WordTime { Word = "address", At = heard[1] + 1 });
        Assert.Equal(heard[1] + 1, Start(late, 1), 6);
        Assert.InRange(Start(late, first[2]), heard[2] - 0.1, heard[2] + 0.1);
        Assert.All(new[] { set, early, late }, t => Assert.All(t.NarrationWords(0).Zip(t.NarrationWords(0).Skip(1)), p => Assert.True(p.First.Start <= p.Second.Start)));
    }

    [Fact]
    public void Slow_and_stressed_words_move_what_is_said_after_them()
    {
        var (narration, first) = Parted("[slow]The address is 10.20.56.38[/slow] on *this* computer. |[fast]Port 5001 is open on 0.0.0.0:5001 for all of them.[/fast] |The third one is 8443, for the pages.");
        var tones = new MadeSpeech();
        var narrator = new Reader(tones);
        var t = Timed(new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Narration = narration } } }, narrator);
        var speech = (PcmAudio)typeof(VideoWriter).GetMethod("SpeakScene", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object?[] { t.Composition, t.Composition.Scenes[0], null, narrator, CancellationToken.None, 1.0 })!;
        var evenly = narrator.Speak(narrator.Said[0]);
        // Slower by more than the fast part gives back.
        Assert.Equal(speech.Seconds, t.NarrationSeconds[0], 6);
        Assert.NotEqual(evenly.Seconds, speech.Seconds, 1);
        var heard = Heard(speech, tones, narrator.Said[0]);
        for (int k = 0; k < first.Count; k++) Assert.InRange(t.NarrationWords(0)[first[k]].Start - t.VoiceStart(0), heard[k] - 0.1, heard[k] + 0.1);
        Assert.True(Math.Abs(speech.Thoughts![1].Start - evenly.Thoughts![1].Start) > 0.2);
    }

    [Fact]
    public void A_voice_that_does_not_know_its_thoughts_is_timed_from_its_sound_as_before()
    {
        const string text = "Open the file menu. Then choose save, and wait for the message.";
        var speech = new Reader(new MadeSpeech()).Speak(text);
        var plain = new PcmAudio(speech.SampleRate, speech.Samples);
        Assert.Null(plain.Thoughts);
        Assert.Same(plain, new VoiceLayer().WithReading(plain, text, null, null));
        var voiced = SpeechTiming.Voiced(plain);
        Assert.Equal(typeof(List<(double, double)>), voiced.GetType());
        // The same stretches with what is known of them; for another text they are only stretches.
        var known = SpeechTiming.Voiced(new VoiceLayer().WithReading(speech, text, null, null)!);
        Assert.Equal(voiced, known);
        const string other = "Open the file menu. Then choose save, and wait for a message.";
        Assert.Equal(SpeechTiming.Words(other, plain.Seconds, voiced), SpeechTiming.Words(other, plain.Seconds, known));
    }

    // ------------------------------------------------------------------------------------------------ speech that is kept

    private void WithSpeechKept(Action test)
    {
        var (folder, any) = (SpeechCache.Folder, SpeechCache.AnyNarrator);
        (SpeechCache.Folder, SpeechCache.AnyNarrator) = (Path.Combine(_dir.Path, "speech"), true);
        try { test(); }
        finally { (SpeechCache.Folder, SpeechCache.AnyNarrator) = (folder, any); }
    }

    private const string Numbers = "Port 5001 is open on 0.0.0.0:5001 for all of them. Its address is 10.20.56.38, and the mask is 255.255.254.0 here. The third one is 8443, for the pages.";

    [Fact]
    public void A_kept_clip_still_knows_when_each_thought_begins() => WithSpeechKept(() =>
    {
        var narrator = new Reader(new MadeSpeech());
        var first = SpeechCache.Speak(narrator, Numbers, null, 1, default)!;
        var again = SpeechCache.Speak(narrator, Numbers, null, 1, default)!;
        Assert.Single(narrator.Said);
        Assert.Equal(3, first.Thoughts!.Count);
        Assert.Equal(first.Samples, again.Samples);
        Assert.Equal(first.Thoughts, again.Thoughts);
        Assert.Equal(first.Thoughts, SpeechCache.Kept(narrator, Numbers, null, 1)!.Thoughts);
        // They are the marks of an ordinary sound file, which every program can play.
        var file = File.ReadAllBytes(Assert.Single(Directory.GetFiles(SpeechCache.Folder!, "*.wav")));
        Assert.Equal(first.Samples, PcmAudio.FromWav(file).Samples);
        Assert.Equal(first.Thoughts.Select(t => (t.Start, t.Text)), PcmAudio.MarksOf(file));
    });

    [Fact]
    public void A_clip_that_was_kept_before_gets_the_thoughts_from_its_pauses() => WithSpeechKept(() =>
    {
        var narrator = new Reader(new MadeSpeech());
        const string text = Numbers + " [pause] Is it 50% of 1,024? Now look. [pause 0.3] We go on with the next address on the list.";
        var speech = narrator.Speak(text);
        var file = Path.Combine(SpeechCache.Folder!, SpeechCache.Key(narrator, text, null, 1) + ".wav");
        Directory.CreateDirectory(SpeechCache.Folder!);
        File.WriteAllBytes(file, speech.ToWav());
        narrator.Said.Clear();
        var kept = SpeechCache.Speak(narrator, text, null, 1, default)!;
        Assert.Empty(narrator.Said);
        Assert.Equal(speech.Samples, kept.Samples);
        Assert.Equal(speech.Thoughts!.Select(t => t.Text), kept.Thoughts!.Select(t => t.Text));
        Assert.All(speech.Thoughts!.Zip(kept.Thoughts!), p => Assert.InRange(p.Second.Start, p.First.Start, p.First.Start + 0.01));
    });

    [Theory]
    [InlineData("[pause 0.1]", 0)]   // a pause as short as the voice's own
    [InlineData("[pause]", 0.5)]     // a silence that no pause explains
    public void A_clip_whose_thoughts_cannot_be_told_is_spoken_again(string pause, double silence) => WithSpeechKept(() =>
    {
        var narrator = new Reader(new MadeSpeech());
        string text = $"Port 5001 is open for all of them. {pause} The third one is 8443, for the pages.";
        var speech = narrator.Speak(text);
        var samples = speech.Samples.ToArray();
        Array.Clear(samples, samples.Length / 5, (int)(silence * speech.SampleRate));
        var file = Path.Combine(SpeechCache.Folder!, SpeechCache.Key(narrator, text, null, 1) + ".wav");
        Directory.CreateDirectory(SpeechCache.Folder!);
        File.WriteAllBytes(file, new PcmAudio(speech.SampleRate, samples).ToWav());
        narrator.Said.Clear();
        Assert.Null(SpeechCache.Kept(narrator, text, null, 1));
        Assert.Equal(speech.Thoughts, SpeechCache.Speak(narrator, text, null, 1, default)!.Thoughts);
        Assert.Equal(speech.Thoughts, SpeechCache.Speak(narrator, text, null, 1, default)!.Thoughts);
        Assert.Single(narrator.Said);
        Assert.Equal(speech.Samples, PcmAudio.FromWav(File.ReadAllBytes(file)).Samples);
    });

    [Fact]
    public void A_clip_of_a_voice_that_has_no_thoughts_is_used_as_it_is() => WithSpeechKept(() =>
    {
        var narrator = new Reader(new MadeSpeech()) { Before = (kept, _) => kept };
        var file = Path.Combine(SpeechCache.Folder!, SpeechCache.Key(narrator, Numbers, null, 1) + ".wav");
        Directory.CreateDirectory(SpeechCache.Folder!);
        File.WriteAllBytes(file, new PcmAudio(16_000, Enumerable.Range(0, 32_000).Select(i => (short)(i * 7 % 3000 - 1500)).ToArray()).ToWav());
        Assert.Null(SpeechCache.Speak(narrator, Numbers, null, 1, default)!.Thoughts);
        Assert.Empty(narrator.Said);
    });

    [Fact]
    public void Thoughts_stay_with_a_sound_that_rests_on_the_disk_or_changes_its_rate()
    {
        var narrator = new Reader(new MadeSpeech());
        var speech = new VoiceLayer().WithReading(narrator.Speak(Numbers), Numbers, null, null)!;
        using var room = new SoundRoom(1);
        foreach (var same in new[] { room.Rest(speech), speech.Resample(48_000), speech with { Samples = speech.Samples.Select(s => (short)(s / 2)).ToArray() } })
        {
            Assert.NotSame(speech, same);
            Assert.Equal(speech.Thoughts, same.Thoughts);
            var words = SpeechTiming.Words(Numbers, same.Seconds, SpeechTiming.Voiced(same));
            Assert.All(speech.Thoughts!.Skip(1), t => Assert.Contains(words, w => Math.Abs(w.Start - t.Start) < 0.001));
        }
    }

    [Fact]
    public void A_video_is_made_again_when_its_thoughts_begin_at_other_times()
    {
        var speech = new Reader(new MadeSpeech()).Speak(Numbers);
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Narration = Numbers } } };
        string Of(PcmAudio audio) => RenderFingerprint.Of(c, NoPictures, new Dictionary<int, PcmAudio> { [0] = audio }, 100);
        Assert.Equal(Of(speech), Of(speech with { Thoughts = speech.Thoughts!.ToList() }));
        // The same sound from a ClickTrail that did not know them: its pictures have the words at other times.
        Assert.NotEqual(Of(speech), Of(speech with { Thoughts = null }));
        Assert.NotEqual(Of(speech), Of(speech with { Thoughts = speech.Thoughts!.Select(t => t with { Start = t.Start + 0.1 }).ToList() }));
    }
}
