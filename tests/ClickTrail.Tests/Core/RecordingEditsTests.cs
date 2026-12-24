using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Edits of your own recordings: words' times, cuts, pauses, filler sounds and noise.</summary>
public sealed class RecordingEditsTests
{
    private const int Rate = 24_000;

    /// <summary>A sound like a voice: a tone rich in overtones whose pitch and colour change (speech) or are held ("um").</summary>
    private static void Say(float[] into, double at, double seconds, bool held, double pitch = 125, double level = 6000)
    {
        double phase = 0;
        for (int k = 0; k < (int)(seconds * Rate); k++)
        {
            double t = k / (double)Rate, part = t / seconds;
            double f = held ? pitch * (1 + 0.004 * Math.Sin(t * 30)) : pitch * (1.15 - 0.35 * part + 0.08 * Math.Sin(t * 21));
            double bright = held ? 0.25 : 0.25 + 0.5 * Math.Abs(Math.Sin(t * 11));
            phase += 2 * Math.PI * f / Rate;
            double v = 0;
            for (int h = 1; h <= 8; h++) v += Math.Sin(phase * h) * Math.Pow(bright, h - 1);
            double edge = Math.Min(1, Math.Min(t, seconds - t) / 0.03);
            into[(int)(at * Rate) + k] += (float)(v * level * 0.5 * edge);
        }
    }

    private static PcmAudio Audio(double seconds, Action<float[]> make, double noise = 0, int seed = 3)
    {
        var x = new float[(int)(seconds * Rate)];
        make(x);
        var random = new Random(seed);
        return new PcmAudio(Rate, x.Select(v => (short)Math.Clamp(v + noise * (random.NextDouble() * 2 - 1), short.MinValue, short.MaxValue)).ToArray());
    }

    private static double Level(PcmAudio a, double from, double to) =>
        Math.Sqrt(a.Samples.Skip((int)(from * a.SampleRate)).Take((int)((to - from) * a.SampleRate)).Average(s => (double)s * s));

    // ------------------------------------------------------------------ when words are said

    private static IReadOnlyList<TimedWord> Timed(params WordTime[] set) => SpeechTiming.Words("One two, three two.", 2, null, set);

    [Fact]
    public void A_word_set_by_hand_takes_the_words_around_it_along()
    {
        var (before, made) = (Timed(), Timed(new WordTime { Word = "three", At = 1.4 }));
        Assert.InRange(before[2].Start, 0.8, 1.1);
        Assert.Equal(1.4, made[2].Start, 6);
        Assert.Equal(before[1].Start * 1.4 / before[2].Start, made[1].Start, 6);                                        // the ones before are stretched
        Assert.Equal(1.4 + (before[3].Start - before[2].Start) * 0.6 / (2 - before[2].Start), made[3].Start, 6);        // the ones after move closer
        Assert.Equal(2, made[3].End, 6);                                                                                // the end stays
        Assert.Equal(1.7, Timed(new WordTime { Word = "Two", Occurrence = 2, At = 1.7 })[3].Start, 6);
        Assert.Equal(0.2, Timed(new WordTime { Word = "one", At = 0.2 })[0].Start, 6);
        Assert.Equal(1.4, Timed(new WordTime { Word = "three two", At = 1.4 })[2].Start, 6);                             // several words: where the first of them is
    }

    [Fact]
    public void A_time_that_cannot_be_changes_nothing()
    {
        Assert.Equal(Timed(), Timed(new WordTime { Word = "four", At = 1 }));
        Assert.Equal(Timed(), Timed(new WordTime { Word = "three", At = 9 }));
        Assert.Equal(Timed(), Timed(new WordTime { Word = "two", Occurrence = 3, At = 1 }));
        // Two that would change places: the first one counts.
        var made = Timed(new WordTime { Word = "two", At = 1.5 }, new WordTime { Word = "three", At = 1.3 });
        Assert.Equal(1.5, made[1].Start, 6);
        Assert.True(made[2].Start > 1.5);
    }

    [Fact]
    public void Between_two_known_words_the_others_are_where_somebody_speaks()
    {
        // A cough at the start, and a pause where the text has no comma: only the words between two known ones are moved by them.
        var voiced = new (double, double)[] { (0, 0.12), (1, 1.5), (2.5, 3.5), (5, 6) };
        const string text = "One two three four. Five six seven.";
        var guess = SpeechTiming.Words(text, 6, voiced);
        Assert.Equal(0, guess[0].Start, 6);
        var known = SpeechTiming.Words(text, 6, voiced, new[] { new WordTime { Word = "one", At = 1 }, new WordTime { Word = "five", At = 5 } });
        Assert.Equal((1, 5), (known[0].Start, known[4].Start));
        Assert.InRange(known[1].Start, 1.2, 2.6);
        Assert.InRange(known[2].Start, 2.5, 3);
        Assert.InRange(known[3].Start, 2.9, 3.4);
        Assert.Equal(3.5, known[3].End, 6);       // the pause before "five" is no part of "four"
        Assert.Equal((5.0, 6.0), (known[4].Start, known[^1].End));
        // Where nobody speaks they share the time evenly.
        var quiet = SpeechTiming.Words(text, 8, voiced, new[] { new WordTime { Word = "five", At = 6.5 } });
        Assert.Equal(8, quiet[^1].End, 6);
        Assert.InRange(quiet[5].Start, 6.6, 7.4);
    }

    [Fact]
    public void What_waits_for_the_word_and_the_captions_follow()
    {
        const string json = """
            { "schema": "clicktrail.video.v1", "title": "T", "canvas": { "resolution": "VGA" }, "voice": { "pause": 0.5 }, "scenes": [
              { "kind": "card", "title": "Hello", "narration": "Here the bell rings and the lesson starts for all of us.",
                "elements": [ { "type": "text", "text": "Ring", "x": 0.5, "y": 0.5, "at": { "word": "bell" } } ] WORDS } ] }
            """;
        CompositionTimeline Timeline(string words)
        {
            var c = VideoComposition.FromJson(json.Replace("WORDS", words, StringComparison.Ordinal));
            Assert.Empty(c.Validate(null));
            return new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6 });
        }
        var (plain, moved) = (Timeline(""), Timeline(""", "wordTimes": [ { "word": "bell", "at": 2.5 } ]"""));
        double voice = moved.VoiceStart(0);
        Assert.Equal(voice + 2.5, moved.NarrationWords(0)[2].Start, 3);
        Assert.Equal(moved.NarrationWords(0)[2].Start, moved.Elements(0)!.Items[0].Start, 3);
        Assert.NotEqual(plain.Elements(0)!.Items[0].Start, moved.Elements(0)!.Items[0].Start, 1);
        Assert.Equal("bell", moved.CaptionWordsAt(voice + 2.6)!.Value.Words[moved.CaptionWordsAt(voice + 2.6)!.Value.Spoken].Text);
    }

    [Theory]
    [InlineData("\"wordTimes\": [ { \"word\": \"\", \"at\": 1 } ]", "wordTimes")]
    [InlineData("\"wordTimes\": [ { \"word\": \"bell\", \"at\": -1 } ]", "wordTimes")]
    [InlineData("\"voiceCuts\": [ [3, 2] ]", "voiceCuts")]
    [InlineData("\"voiceCuts\": [ [3] ]", "voiceCuts")]
    public void Wrong_values_are_told(string part, string names)
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A", "narration": "The bell.", {{part}} } ] }""");
        Assert.Contains(names, Assert.Single(c.Validate(null)), StringComparison.Ordinal);
        c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "title": "T", "voice": { "longestPause": 0.1, "denoise": 2 }, "scenes": [ { "kind": "card", "title": "A" } ] }""");
        Assert.Equal(2, c.Validate(null).Count());
    }

    // ------------------------------------------------------------------ cuts and pauses

    [Fact]
    public void A_cut_takes_its_part_out_and_every_moment_can_be_found_again()
    {
        var a = Audio(6, x => { Say(x, 0.5, 1, false); Say(x, 2.5, 1, false); Say(x, 4.5, 1, false); });
        var (sound, map) = RecordingEdits.Cut(a, new[] { new[] { 4.0, 4.2 }, new[] { 2.4, 3.6 }, new[] { 3.5, 3.7 } });
        Assert.Equal(6 - 1.3 - 0.2, sound.Seconds, 3);
        Assert.Equal(1, map.ToRecording(1), 6);
        Assert.Equal(3.7, map.ToRecording(2.4), 6);
        Assert.Equal(4.2 + 0.5, map.ToRecording(2.4 + 0.3 + 0.5), 6);
        Assert.Equal(2.4, map.ToKept(3), 6);          // cut out: where the cut is
        Assert.Equal(3.2, map.ToKept(4.7), 6);
        Assert.Equal(sound.Seconds, map.Seconds, 3);
        // Nothing jumps where the parts meet.
        int at = (int)(2.4 * Rate), most = Enumerable.Range(at - 400, 800).Max(k => Math.Abs(sound.Samples[k] - sound.Samples[k - 1]));
        Assert.True(most < 3000, most.ToString());
        Assert.Same(a, RecordingEdits.Cut(a, null).Sound);
    }

    [Fact]
    public void Long_pauses_are_shortened_and_short_ones_stay()
    {
        var a = Audio(8, x => { Say(x, 0.5, 1, false); Say(x, 1.9, 1, false); Say(x, 5, 1, false); });
        var (sound, map) = RecordingEdits.Shorten(a, 0.6);
        var before = SpeechTiming.Voiced(a);
        var after = SpeechTiming.Voiced(sound);
        Assert.Equal(3, after.Count);
        Assert.Equal(before[1].Start - before[0].End, after[1].Start - after[0].End, 2);
        Assert.InRange(after[2].Start - after[1].End, 0.55, 0.65);
        Assert.Equal(before[2].Start, map.ToRecording(after[2].Start), 2);
        // A cut and then a shorter pause: still found in the file as it was made.
        var (both, whole) = RecordingEdits.Apply(a, new Scene { VoiceCuts = new() { new[] { 1.7, 3.0 } } }, new VoiceLayer { LongestPause = 0.5 });
        Assert.Equal(before[2].Start, whole.ToRecording(SpeechTiming.Voiced(both)[^1].Start), 2);
    }

    [Fact]
    public void A_held_sound_between_pauses_is_found_and_speech_is_not()
    {
        var a = Audio(9, x =>
        {
            Say(x, 0.4, 1.3, false); Say(x, 2.2, 0.45, true); Say(x, 3.2, 1.1, false, 140); Say(x, 4.8, 0.5, false, 118);
            Say(x, 5.8, 0.3, true, 105); Say(x, 6.6, 1.5, false);
        }, noise: 40);
        var found = RecordingEdits.Find(a, 5).ToList();
        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.Equal("filler", f.Kind));
        Assert.InRange(found[0].From, 2.1, 2.25);
        Assert.InRange(found[0].To, 2.6, 2.75);
        Assert.InRange(found[1].From, 5.7, 5.85);
        Assert.Contains(RecordingEdits.Find(a, 0.4), f => f.Kind == "pause");
    }

    [Theory]
    [InlineData(null, "Um, so we uh... open the file. Er, then we save.", "Um, uh... Er,")]
    [InlineData("en", "The ER diagram is an umbrella, it is ten.", "")]
    [InlineData("de", "Ähm, er geht um den Tisch, äh, herum. Eh da!", "Ähm, äh,")]
    [InlineData("fr", "Euh, on ouvre le fichier, hum, puis on enregistre.", "Euh, hum,")]
    [InlineData("es", "Eh... abrimos el archivo, em, y lo guardamos.", "Eh... em,")]
    [InlineData("pt-BR", "Hum, abrimos o arquivo, ahn, e salvamos.", "Hum, ahn,")]
    [InlineData("hi", "हम्म, हम फ़ाइल खोलते हैं।", "हम्म,")]
    [InlineData("nl", "Uhm, er is een bestand.", "Uhm,")]
    public void Each_language_has_its_own_filler_words(string? language, string said, string found)
    {
        var fillers = RecordingEdits.FillersOf(language);
        Assert.Equal(found, string.Join(' ', said.Split(' ').Where(w => RecordingEdits.IsFiller(w, fillers))));
        var composition = new VideoComposition { Title = "T", Language = language, Scenes = { new Scene { Kind = SceneKind.Card, Title = "T", Narration = said } } };
        Assert.Equal(found.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, RecordingTidy.Look(composition, new Dictionary<int, PcmAudio>()).Count);
    }

    // ------------------------------------------------------------------ noise

    [Fact]
    public void The_transform_comes_back_as_it_was()
    {
        var random = new Random(1);
        var x = Enumerable.Range(0, 256).Select(_ => random.NextDouble()).ToArray();
        var (re, im) = ((double[])x.Clone(), new double[256]);
        NoiseReduction.Transform(re, im, false);
        Assert.Equal(x.Sum(), re[0], 6);
        NoiseReduction.Transform(re, im, true);
        Assert.All(Enumerable.Range(0, 256), k => Assert.Equal(x[k], re[k], 6));
    }

    [Fact]
    public void A_steady_noise_goes_from_the_pauses_and_from_under_the_voice()
    {
        void Speak(float[] x) { Say(x, 1, 1.2, false); Say(x, 2.8, 1.4, false, 150); Say(x, 5, 1.2, false, 110); }
        var (clean, noisy) = (Audio(7, Speak), Audio(7, Speak, noise: 900));
        var made = NoiseReduction.Apply(noisy, 0.8);
        Assert.Equal(noisy.Samples.Length, made.Samples.Length);
        Assert.True(Level(made, 0.2, 0.8) < Level(noisy, 0.2, 0.8) * 0.2, $"{Level(made, 0.2, 0.8):0} of {Level(noisy, 0.2, 0.8):0}");
        double Off(PcmAudio a, double from, double to) => Math.Sqrt(Enumerable.Range((int)(from * Rate), (int)((to - from) * Rate)).Average(k => Math.Pow(a.Samples[k] - clean.Samples[k], 2)));
        foreach (var (from, to) in new[] { (1.1, 2.1), (2.9, 4.1), (5.1, 6.1) })
        {
            // Closer to the clean voice than it was, and as loud.
            Assert.True(Off(made, from, to) < Off(noisy, from, to) * 0.65, $"{Off(made, from, to):0} of {Off(noisy, from, to):0}");
            Assert.InRange(Level(made, from, to) / Level(clean, from, to), 0.9, 1.08);
        }
        // Without a noise there is nothing to take: the voice stays as it is.
        var same = NoiseReduction.Apply(clean, 0.8);
        Assert.InRange(Level(same, 1.1, 2.1) / Level(clean, 1.1, 2.1), 0.98, 1.02);
    }

    // ------------------------------------------------------------------ all of it on a composition

    [Fact]
    public void What_was_found_is_taken_out_and_comments_stay()
    {
        const string json = """
            { "schema": "clicktrail.video.v1", "title": "T",
              "scenes": [
                { "kind": "card", "title": "A", "narration": "Um, hello there." }, // said by the computer
                { "kind": "card", "title": "B", "narration": "First we open, uh, the file here." }
              ] }
            """;
        var c = VideoComposition.FromJson(json);
        var recording = Audio(9, x => { Say(x, 0.3, 1.2, false); Say(x, 2.0, 0.4, true); Say(x, 2.8, 1.4, false); Say(x, 7, 1, false); });
        var found = RecordingTidy.Look(c, new Dictionary<int, PcmAudio> { [1] = recording }, 1);
        Assert.Equal(new[] { (1, "word"), (2, "filler"), (2, "pause"), (2, "word") }, found.Select(f => (f.Scene, f.Kind)).OrderBy(x => x).ToArray());
        string report = RecordingTidy.Report(found, 1, true);
        Assert.Contains("Scene 2", report, StringComparison.Ordinal);
        Assert.Contains("the word \"Um,\"", report, StringComparison.Ordinal);
        string made = RecordingTidy.Take(json, found, 1);
        Assert.Contains("// said by the computer", made, StringComparison.Ordinal);
        var after = VideoComposition.FromJson(made);
        Assert.Empty(after.Validate(null));
        Assert.Equal("Hello there.", after.Scenes[0].Narration);
        Assert.Equal("First we open, the file here.", after.Scenes[1].Narration);
        Assert.Equal(1, after.Voice.LongestPause);
        Assert.Equal(2, after.Scenes[1].VoiceCuts!.Count);
        // Looked at again, nothing is left but what the ear is to judge.
        Assert.DoesNotContain(RecordingTidy.Look(after, new Dictionary<int, PcmAudio> { [1] = recording }, 5), f => f.Kind != "filler");
    }
}

/// <summary>Words deleted from the transcript are no longer said.</summary>
public sealed class TranscriptEditTests
{
    [Theory]
    [InlineData("One two three four.", 1, 1, "One three four.")]
    [InlineData("One two three four.", 3, 1, "One two three.")]
    [InlineData("One two three four.", 0, 1, "Two three four.")]
    [InlineData("One two, three four? Five six.", 2, 2, "One two? Five six.")]
    [InlineData("One two. Three four.", 2, 1, "One two. Four.")]
    [InlineData("One two. Three four.", 0, 2, "Three four.")]
    [InlineData("One two. Three four.", 2, 2, "One two.")]
    [InlineData("The *big* red box [pause 1] opens.", 1, 1, "The red box [pause 1] opens.")]
    [InlineData("Then `x += 1` adds one.", 1, 3, "Then adds one.")]
    [InlineData("Then `save` it.", 2, 1, "Then `save`.")]
    [InlineData("Only", 0, 1, "")]
    [InlineData("One two.", 5, 1, "One two.")]
    public void Without_some_words_it_still_reads_as_a_sentence(string narration, int first, int count, string left) =>
        Assert.Equal(left, TranscriptEdit.Without(narration, first, count));

    [Fact]
    public void Places_are_those_of_the_text_as_written()
    {
        const string text = "The *big* `x += 1`, [slow] then [/slow]\n[pause] go 5 * 3.";
        var places = VoiceMarks.Places(text);
        Assert.Equal(VoiceMarks.WordList(text), places.Select(p => (p.Text, p.Code)));
        Assert.Equal("big", text[places[1].From..places[1].To]);
        Assert.Equal("then", text[places[5].From..places[5].To]);
        Assert.Equal("*", text[places[8].From..places[8].To]);
    }

    private static JsonObject Json(string scene) => (JsonObject)JsonNode.Parse("{ \"scenes\": [ " + scene + " ] }")!;

    [Fact]
    public void The_same_words_are_cut_from_a_recording()
    {
        var words = new TimedWord[] { new("We", 0.2, 0.5), new("open", 0.5, 1), new("the", 1.3, 1.5), new("file.", 1.5, 2) };
        var map = new RecordingMap(new[] { (0.0, 0.0, 1.0), (1.0, 3.0, 4.0) });   // two seconds were cut out before
        var c = Json("""{ "narration": "We open the file.", "wordTimes": [ { "word": "open", "at": 0.5 }, { "word": "file", "at": 1.5 } ] }""");
        TranscriptEdit.Delete(c, 1, 1, 1, (words, map));
        var s = (JsonObject)c["scenes"]![0]!;
        Assert.Equal("We the file.", (string)s["narration"]!);
        Assert.Equal("[[0.5,3.3]]", s["voiceCuts"]!.ToJsonString());            // to where "the" starts in the recording
        Assert.Equal("""[{"word":"file","at":0.7}]""", s["wordTimes"]!.ToJsonString());
        // The last word goes with the pause before it.
        Assert.Equal(new[] { 3.5, 4 }, TranscriptEdit.Cut(words, 3, 1, map).Select(t => Math.Round(t, 2)));
    }

    [Fact]
    public void A_word_said_twice_keeps_its_place_among_the_others()
    {
        var c = Json("""{ "narration": "Go left, go right, go back.", "wordTimes": [ { "word": "go", "occurrence": 3, "at": 2 } ] }""");
        TranscriptEdit.Delete(c, 1, 0, 2);
        Assert.Equal("""{"narration":"Go right, go back.","wordTimes":[{"word":"go","occurrence":2,"at":2}]}""", c["scenes"]![0]!.ToJsonString());
        TranscriptEdit.SetTime(c, 1, 2, null);
        TranscriptEdit.SetTime(c, 1, 3, 1.23456);
        Assert.Equal("""{"narration":"Go right, go back.","wordTimes":[{"word":"back","at":1.235}]}""", c["scenes"]![0]!.ToJsonString());
        TranscriptEdit.SetTime(c, 1, 3, null);
        Assert.False(((JsonObject)c["scenes"]![0]!).ContainsKey("wordTimes"));
        Assert.Throws<ArgumentException>(() => TranscriptEdit.Delete(c, 2, 0, 1));
        Assert.Throws<ArgumentException>(() => TranscriptEdit.Delete(c, 1, 3, 5));
    }

    [Theory]
    // A word that is put right keeps its time, also when two become one or one becomes two.
    [InlineData("Open the reports of Bluebirt now.", "Open the reports of Bluebird now.", "open=0.4 bluebirt=1.6 now=2", "open=0.4 Bluebird=1.6 now=2")]
    [InlineData("Helo.", "Hello.", "helo=0.2", "Hello=0.2")]
    [InlineData("Then set up the thing.", "Then setup the thing.", "set=0.5 up=0.7 the=1.2", "setup=0.5 the=1.2")]
    [InlineData("Then setup the thing.", "Then set up the thing.", "setup=0.5 the=1.2", "set=0.5 the=1.2")]
    // One that is gone loses it, and those that are said more than once are counted anew.
    [InlineData("Go left, go right, go back.", "Go right, go back.", "left=0.3 go:3=2", "go:2=2")]
    [InlineData("Go right, go back.", "Go left, go right, go back.", "go:2=2", "go:3=2")]
    [InlineData("Open the reports. Read the reports.", "Read the reports.", "the_reports:2=2", "the_reports=2")]
    [InlineData("Open the reports. Read the reports.", "Open the reports. Read the summaries.", "the_reports:2=2", "the:2=2")]
    // Another text, and none.
    [InlineData("Open the reports and make a new one.", "Quite another story is told here, and nobody ever said the like of it aloud.", "open=0.4 new=2", "")]
    [InlineData("Open it.", "", "open=0.4", "")]
    // What was not said before either stays as it is.
    [InlineData("Open it.", "Open them.", "close=1", "close=1")]
    public void A_text_that_is_put_right_keeps_the_times_of_its_words(string before, string after, string set, string left)
    {
        var times = set.Split(' ').Select(w => w.Split('=')).Select(w => (Name: w[0].Replace('_', ' ').Split(':'), At: double.Parse(w[1], System.Globalization.CultureInfo.InvariantCulture)))
            .Select(w => w.Name.Length > 1 ? new JsonObject { ["word"] = w.Name[0], ["occurrence"] = int.Parse(w.Name[1], System.Globalization.CultureInfo.InvariantCulture), ["at"] = w.At } : new JsonObject { ["word"] = w.Name[0], ["at"] = w.At });
        var scene = new JsonObject { ["narration"] = before, ["wordTimes"] = new JsonArray(times.ToArray<JsonNode?>()) };
        TranscriptEdit.Retell(scene, after);
        Assert.Equal(after, (string?)scene["narration"] ?? "");
        Assert.Equal(left, string.Join(' ', ((JsonArray?)scene["wordTimes"] ?? new()).Select(w => $"{(string)w!["word"]!}{(w["occurrence"] is { } n ? ":" + n : "")}={((double)w["at"]!).ToString(System.Globalization.CultureInfo.InvariantCulture)}".Replace(' ', '_'))));
        Assert.Equal(left.Length > 0, scene.ContainsKey("wordTimes"));
    }

    [Fact]
    public void Words_that_are_replaced_in_a_file_keep_their_times()
    {
        const string json = """
            { "schema": "clicktrail.video.v1", "title": "T", // mine
              "scenes": [
                { "kind": "card", "title": "A", "narration": "Bluebird opens. Then Bluebirt saves.", "wordTimes": [ { "word": "Bluebirt", "at": 2.5 } ] },
                { "kind": "card", "title": "B", "narration": "The end.", "wordTimes": [ { "word": "end", "at": 0.6 } ] }
              ] }
            """;
        string made = TranscriptEdit.Carry(json, JsonTextEdit.FindAndReplace(json, "Bluebirt", "Bluebird", wholeWords: false, matchCase: true).Json);
        Assert.Contains("// mine", made, StringComparison.Ordinal);
        var c = VideoComposition.FromJson(made);
        Assert.Equal("Bluebird opens. Then Bluebird saves.", c.Scenes[0].Narration);
        Assert.Equal(new[] { ("Bluebird", 2, 2.5), ("end", 1, 0.6) }, c.Scenes.Select(s => Assert.Single(s.WordTimes!)).Select(w => (w.Word, w.Occurrence, w.At)));
        Assert.Equal(json, TranscriptEdit.Carry(json, json));
    }
}
