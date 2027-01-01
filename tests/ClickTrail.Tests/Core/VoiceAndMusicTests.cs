using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Marks in the narration, code read aloud, words to listen to, key sounds, room tone, the beat and the sides.</summary>
public class VoiceAndMusicTests
{
    private const int Rate = 48_000;

    // ------------------------------------------------------------------ marks in the narration

    [Theory]
    [InlineData("Press *Save* now.", "Press Save now.")]
    [InlineData("[slow]Read this[/slow] again.", "Read this again.")]
    [InlineData("Run `i++` twice.", "Run i++ twice.")]
    [InlineData("2 * 3 is six.", "2 * 3 is six.")]
    [InlineData("A lone *star stays.", "A lone *star stays.")]
    [InlineData("No marks at all.", "No marks at all.")]
    public void Marks_are_never_part_of_the_words(string narration, string words) =>
        Assert.Equal(words, VoiceMarks.Words(narration));

    [Fact]
    public void A_pause_mark_is_a_space_with_or_without_its_seconds()
    {
        Assert.Equal(new[] { "One", "two", "three" }, VoiceMarks.WordList("One [pause] two[pause 1.5]three").Select(w => w.Text));
        Assert.DoesNotContain("pause", VoiceMarks.Words("One [pause 2] two"));
    }

    [Fact]
    public void Each_mark_says_which_words_it_covers()
    {
        var (text, marks) = VoiceMarks.Read("Now *press* it. [slow]Then wait a moment[/slow] and `x = 1` [soft]quietly[/soft].", codePace: 0.9);
        Assert.Equal("Now press it. Then wait a moment and `x = 1` quietly.", text);
        Assert.Equal(new[] { (1, 1), (3, 4), (8, 3), (11, 1) }, marks.Select(m => (m.First, m.Words)));
        Assert.True(marks[0].Decibels > 1 && marks[0].Pace < 1);      // stressed: louder and a little slower
        Assert.True(marks[1].Pace < 0.9 && marks[1].Decibels == 0);
        Assert.Equal(0.9, marks[2].Pace);
        Assert.True(marks[3].Decibels < -3);
    }

    [Fact]
    public void A_mark_that_is_not_closed_is_a_problem_with_its_name()
    {
        Assert.Contains(VoiceMarks.Problems("[slow]Read this."), p => p.Contains("[slow]") && p.Contains("[/slow]"));
        Assert.Contains(VoiceMarks.Problems("Read this.[/soft]"), p => p.Contains("[/soft]"));
        Assert.Contains(VoiceMarks.Problems("Wait [pause 60] here."), p => p.Contains("20 seconds"));
        Assert.Empty(VoiceMarks.Problems("[fast]Quick[/fast] and [pause 2] done."));
    }

    [Fact]
    public void A_pause_with_seconds_lasts_that_long()
    {
        var thoughts = SpeechPhrasing.Thoughts("First. [pause 1.5] Second. [pause] Third.");
        Assert.Equal(1.5, thoughts[0].PauseAfter, 6);
        Assert.Equal(SpeechPhrasing.BeatPause, thoughts[1].PauseAfter, 6);
    }

    [Fact]
    public void Captions_and_word_times_have_no_marks()
    {
        var words = SpeechTiming.Words("Press *Save* and [slow]wait[/slow] for `ok`.", 4);
        Assert.Equal(new[] { "Press", "Save", "and", "wait", "for", "ok." }, words.Select(w => w.Text));
        Assert.True(words.Zip(words.Skip(1)).All(p => p.First.End <= p.Second.Start + 1e-9));
    }

    // ------------------------------------------------------------------ the voice reshaped

    private static PcmAudio Tone(double hertz, double seconds, double level = 8000)
    {
        var s = new short[(int)(seconds * Rate)];
        for (int k = 0; k < s.Length; k++) s[k] = (short)(level * Math.Sin(2 * Math.PI * hertz * k / Rate));
        return new PcmAudio(Rate, s);
    }

    private static double Pitch(short[] s, int from, int to)
    {
        int crossings = 0;
        for (int k = from + 1; k < to; k++) if (s[k - 1] < 0 && s[k] >= 0) crossings++;
        return crossings / ((to - from) / (double)Rate);
    }

    private static double Level(short[] s, int from, int to)
    {
        double sum = 0;
        for (int k = from; k < to; k++) sum += (double)s[k] * s[k];
        return Math.Sqrt(sum / (to - from));
    }

    [Theory]
    [InlineData(0.84)]
    [InlineData(1.14)]
    public void A_slower_or_faster_stretch_keeps_its_pitch(double pace)
    {
        var made = VoiceShaping.Apply(Tone(180, 3), new[] { (0.0, 3.0, pace, 0.0) });
        Assert.InRange(made.Seconds, 3 / pace - 0.12, 3 / pace + 0.12);
        Assert.InRange(Pitch(made.Samples, Rate / 2, Rate * 2), 177, 183);
        Assert.InRange(Level(made.Samples, Rate / 2, Rate * 2), 0.9 * 8000 / Math.Sqrt(2), 1.1 * 8000 / Math.Sqrt(2));
    }

    [Fact]
    public void Speech_outside_a_mark_is_the_very_same_sound()
    {
        var speech = Tone(150, 4);
        var made = VoiceShaping.Apply(speech, new[] { (2.0, 2.6, 0.85, 0.0) });
        Assert.Equal(speech.Samples.Take((int)(1.8 * Rate)), made.Samples.Take((int)(1.8 * Rate)));
        Assert.True(made.Samples.Length > speech.Samples.Length + Rate / 20);
        Assert.Same(speech, VoiceShaping.Apply(speech, Array.Empty<(double, double, double, double)>()));
    }

    [Fact]
    public void A_soft_stretch_is_quieter_and_the_rest_is_not()
    {
        var made = VoiceShaping.Apply(Tone(200, 3), new[] { (1.0, 2.0, 1.0, -6.0) });
        double rest = Level(made.Samples, Rate / 4, Rate * 3 / 4), soft = Level(made.Samples, Rate * 5 / 4, Rate * 7 / 4);
        Assert.InRange(20 * Math.Log10(soft / rest), -6.3, -5.7);
        Assert.Equal(3 * Rate, made.Samples.Length);
    }

    // ------------------------------------------------------------------ code read aloud

    [Theory]
    [InlineData("x = x + 1", null, "x equals x plus 1")]
    [InlineData("i < 10", null, "i less than 10")]
    [InlineData("i++", null, "i plus plus")]
    [InlineData("a == b", null, "a is equal to b")]
    [InlineData("a != null", null, "a is not equal to null")]
    [InlineData("List<int>", null, "List of int")]
    [InlineData("Dictionary<string, int>", null, "Dictionary of string and int")]
    [InlineData("Console.WriteLine(name)", null, "Console dot Write Line of name")]
    [InlineData("customer.Save()", null, "customer dot Save")]
    [InlineData("items[0]", null, "items at 0")]
    [InlineData("int[]", null, "int array")]
    [InlineData("a && !b", null, "a and not b")]
    [InlineData("x => x * 2", null, "x goes to x times 2")]
    [InlineData("x => x * 2", "javascript", "x arrow x times 2")]
    [InlineData("a === b", "javascript", "a is strictly equal to b")]
    [InlineData("name[1:3]", "python", "name from 1 to 3")]
    [InlineData("x ** 2", "python", "x to the power of 2")]
    [InlineData("*args", "python", "star args")]
    [InlineData("SELECT * FROM Orders", "sql", "SELECT star FROM Orders")]
    [InlineData("COUNT(*)", "sql", "COUNT of star")]
    [InlineData("git log --oneline | head -5", "bash", "git log dash dash oneline pipe head dash 5")]
    [InlineData("<div class=\"card\">", "html", "div tag, class equals card")]
    [InlineData("</div>", "html", "closing div tag")]
    [InlineData("_count", null, "underscore count")]
    [InlineData("firstName", null, "first Name")]
    [InlineData("C#", null, "C sharp")]
    [InlineData("0.1m", null, "0.1")]
    [InlineData("-5", null, "minus 5")]
    [InlineData("save", null, "save")]
    public void Code_is_said_the_way_people_say_it(string code, string? language, string said) =>
        Assert.Equal(said, SpokenCode.Say(code, language));

    [Fact]
    public void Only_code_between_backticks_is_read_as_code_and_it_can_be_turned_off()
    {
        var voice = new VoiceLayer();
        Assert.Equal("Here i less than 10 is true.", voice.Spoken("Here `i < 10` is true."));
        Assert.Equal("Is 3 < 4?", voice.Spoken("Is 3 < 4?"));
        voice.ReadCode = false;
        Assert.Equal("Here `i < 10` is true.", voice.Spoken("Here `i < 10` is true."));
    }

    [Fact]
    public void Words_a_voice_may_say_wrong_are_listed_once_with_what_to_write()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "voice": { "pronounce": { "WPF": "W P F" } }, "scenes": [
              { "kind": "card", "title": "One", "narration": "Open app_config.json with the SQL tool and WPF." },
              { "kind": "card", "title": "Two", "narration": "SQL again, and the HttpClient, on a PC. `x_y = 1` is code." } ] }
            """);
        var found = VoiceWords.Find(c);
        Assert.Equal(new[] { "app_config.json", "SQL", "HttpClient" }, found.Select(f => f.Word));
        Assert.Equal(new[] { 0, 1 }, found[1].Scenes);
        Assert.Equal("sequel", found[1].Say);
        Assert.Contains("\"SQL\": \"sequel\"", VoiceWords.Notes(c)[1].Text);
    }

    // ------------------------------------------------------------------ keys, room tone and the sides

    [Fact]
    public void Space_and_enter_have_their_own_sounds_in_what_is_typed()
    {
        var t = new CompositionTimeline(VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "scenes": [
              { "kind": "terminal", "typingSound": true, "seconds": 8, "steps": [ { "command": "dotnet run now", "output": [ "Hello" ] } ] },
              { "kind": "code", "code": "int a = 1;\nint b = 2;", "reveal": true, "typingSound": true, "seconds": 8 } ] }
            """));
        var typed = t.KeyHits(0);
        Assert.Equal(2, typed.Count(k => k.Kind == KeyKind.Space));
        Assert.Equal(KeyKind.Enter, typed[^1].Kind);
        Assert.Equal(typed.OrderBy(k => k.At), typed);
        var code = t.KeyHits(1);
        Assert.Equal(1, code.Count(k => k.Kind == KeyKind.Enter));
        Assert.True(code.Count(k => k.Kind == KeyKind.Space) >= 4);
        // The letters are where they were.
        Assert.Equal(t.KeyTimes(1).Count, code.Count(k => k.Kind == KeyKind.Letter));
        Assert.NotEqual(SoundExtras.Key(0, KeyKind.Space).Length, SoundExtras.Key(0, KeyKind.Letter).Length);
        Assert.True(SoundExtras.Key(0, KeyKind.Enter).Length > SoundExtras.Key(0, KeyKind.Space).Length);
    }

    [Fact]
    public void Room_tone_is_there_but_never_heard_as_noise_and_joins_itself()
    {
        var room = SoundExtras.RoomTone(Rate);
        double rms = Math.Sqrt(room.Sum(v => (double)v * v) / room.Length) / 32768;
        Assert.InRange(20 * Math.Log10(rms), SoundExtras.RoomToneLevel - 0.5, SoundExtras.RoomToneLevel + 0.5);
        Assert.True(Math.Abs(room[^1] - room[0]) < room.Max(Math.Abs));
        var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "voice": { "roomTone": true, "loudness": false }, "scenes": [ { "kind": "card", "title": "A", "seconds": 4 } ] }""");
        var quiet = CompositionSound.MixAll(new CompositionTimeline(c), new Dictionary<int, PcmAudio> { [0] = new(Rate, new short[Rate]) }, null).Mix;
        Assert.Contains(quiet, v => v != 0);
        Assert.True(quiet.Max(v => Math.Abs((int)v)) < 120);
    }

    [Fact]
    public void Wide_music_goes_to_the_sides_and_one_speaker_loses_none_of_it()
    {
        var json = """{ "schema": "clicktrail.video.v1", "music": { "style": "calm", "wide": true }, "voice": { "loudness": false }, "scenes": [ { "kind": "card", "title": "A", "seconds": 12 } ] }""";
        var c = VideoComposition.FromJson(json);
        Assert.Equal(2, CompositionSound.ChannelsFor(c));
        var wide = CompositionSound.MixAll(new CompositionTimeline(c), new Dictionary<int, PcmAudio> { [0] = Tone(170, 4) }, null);
        Assert.NotNull(wide.Stereo);
        Assert.True(wide.Stereo!.Fine, wide.Stereo.Text);
        // After the voice only the music is left, and the two sides are not the same.
        double apart = 0, together = 0;
        for (int k = 8 * Rate; k < 11 * Rate; k++)
        {
            double l = wide.Mix[2 * k], r = wide.Mix[2 * k + 1];
            apart += (l - r) * (l - r);
            together += (l + r) * (l + r);
        }
        Assert.InRange(Math.Sqrt(apart / together), 0.25, 1.4);
        // Both sides together are the music of the one-channel mix, a little lower.
        c.Music!.Wide = false;
        var one = CompositionSound.MixAll(new CompositionTimeline(c), new Dictionary<int, PcmAudio> { [0] = Tone(170, 4) }, null);
        Assert.Equal(1, one.Channels);
        for (int k = 8 * Rate; k < 8 * Rate + 2000; k += 97) Assert.InRange((wide.Mix[2 * k] + wide.Mix[2 * k + 1]) / 2.0, one.Mix[k] * 0.8 - 2, one.Mix[k] * 0.8 + 2 + (one.Mix[k] < 0 ? -one.Mix[k] * 0.001 : 0));
    }

    // ------------------------------------------------------------------ music by chapter

    [Fact]
    public void Music_follows_the_chapter_and_a_scenes_own_choice_wins()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "music": { "style": "calm", "byChapter": true, "chapters": { "The end": "none" } }, "scenes": [
              { "kind": "card", "title": "A", "chapter": "What it is" }, { "kind": "card", "title": "B" },
              { "kind": "card", "title": "C", "chapter": "Practice" }, { "kind": "card", "title": "D", "music": "focused" },
              { "kind": "card", "title": "E", "chapter": "The end" } ] }
            """);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { null, null, "bright", "focused", "none" }, ChapterMusic.Choices(c));
        c.Music!.Chapters!["Nowhere"] = "loud";
        var problems = c.Validate().ToList();
        Assert.Contains(problems, p => p.Contains("no chapter \"Nowhere\""));
        Assert.Contains(problems, p => p.Contains("not \"loud\""));
    }

    // ------------------------------------------------------------------ the beat

    /// <summary>A low drum at each beat (some left out), a bass line and hiss: music made with a known beat.</summary>
    private static PcmAudio Drums(double origin, double beat, double seconds, double missing = 0.15, double jitter = 0.004, int seed = 5)
    {
        var random = new Random(seed);
        var s = new double[(int)(seconds * Rate)];
        for (int k = 0; k < s.Length; k++) s[k] = 900 * Math.Sin(2 * Math.PI * 196 * k / Rate) + random.NextDouble() * 500;
        for (int b = 0; origin + b * beat < seconds - 0.3; b++)
        {
            if (random.NextDouble() < missing) continue;
            int at = (int)((origin + b * beat + (random.NextDouble() * 2 - 1) * jitter) * Rate);
            for (int k = 0; k < Rate / 5 && at + k < s.Length; k++)
            {
                double t = k / (double)Rate;
                if (at + k >= 0) s[at + k] += 13000 * Math.Exp(-t * 22) * Math.Sin(2 * Math.PI * (52 * t + 3 * (1 - Math.Exp(-t * 30))));
            }
        }
        return new PcmAudio(Rate, s.Select(v => (short)Math.Clamp(v, short.MinValue, short.MaxValue)).ToArray());
    }

    [Theory]
    [InlineData(0.23, 0.625)]    // 96 a minute
    [InlineData(0.05, 0.5)]      // 120
    [InlineData(0.41, 0.6976744)] // 86
    public void The_beat_of_a_low_drum_is_found_exactly(double origin, double beat)
    {
        var found = DrumBeat.Find(Drums(origin, beat, 45));
        Assert.NotNull(found);
        Assert.True(found!.Good, found.ToString());
        Assert.InRange(found.Seconds, beat - 0.0006, beat + 0.0006);
        // The last beats are where they should be too, not only the first.
        double last = found.Origin + Math.Round((40 - found.Origin) / found.Seconds) * found.Seconds, truth = origin + Math.Round((40 - origin) / beat) * beat;
        Assert.InRange(last - truth, -0.02, 0.02);
        Assert.Equal(found.Seconds, Beats.Find(Drums(origin, beat, 45))!.Value.Seconds, 6);
    }

    [Fact]
    public void Sounds_with_no_beat_are_not_taken_for_one()
    {
        var random = new Random(9);
        var s = new double[40 * Rate];
        for (double at = 0.3; at < 39; at += 0.25 + random.NextDouble() * 1.4)
            for (int k = 0; k < Rate / 5 && (int)(at * Rate) + k < s.Length; k++) s[(int)(at * Rate) + k] += 12000 * Math.Exp(-k / (double)Rate * 22) * Math.Sin(2 * Math.PI * 55 * k / Rate);
        var found = DrumBeat.Find(new PcmAudio(Rate, s.Select(v => (short)v).ToArray()));
        Assert.True(found is null || !found.Good, found?.ToString());
        Assert.Null(DrumBeat.Find(Tone(220, 20)));
    }

    [Fact]
    public void The_finished_sound_is_checked_against_the_cuts()
    {
        var music = Drums(0.2, 0.6, 30, missing: 0);
        var on = DrumBeat.Check(music.Samples, Rate, 1, new[] { 5.0, 11.0, 17.0 });
        var off = DrumBeat.Check(music.Samples, Rate, 1, new[] { 5.3, 11.3, 17.3 });
        Assert.Equal(3, on!.Value.On);
        Assert.True(on.Value.Off < 0.03);
        Assert.Equal(0, off!.Value.On);
    }

    [Fact]
    public void Music_levels_go_from_quiet_to_one()
    {
        var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "music": { "style": "upbeat" }, "scenes": [ { "kind": "card", "title": "A", "seconds": 10 } ] }""");
        var t = new CompositionTimeline(c);
        var levels = CompositionSound.MusicLevels(t, null, c.Canvas.Fps, t.FrameCount);
        Assert.NotNull(levels);
        Assert.Equal(t.FrameCount + 1, levels!.Length);
        Assert.InRange(levels.Max(), 0.95f, 1f);
        Assert.True(levels.Min() >= 0 && levels.Skip(30).Min() < 0.7f);
        c.Music = null;
        Assert.Null(CompositionSound.MusicLevels(new CompositionTimeline(c), null, 30, 100));
    }
}
