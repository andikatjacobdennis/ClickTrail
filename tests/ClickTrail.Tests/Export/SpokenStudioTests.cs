using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What is said in recordings is written down: into videos made from them, into scenes that are there, and as files of its own. The voice is made of tones, a pitch
/// for each word, so every word is checked against the sound that is really played.
/// </summary>
[Collection("Made screen")]
public sealed class SpokenStudioTests : IDisposable
{
    private const string Talk = "Open the reports and make a new one. Give it a name that says what it is. Now create it and wait. Then read down the list.";
    private readonly string _made;
    private readonly TempDir _dir = new();
    private readonly MadeSpeech _speech = new();
    public SpokenStudioTests(MadeFiles made) => _made = made.Folder;
    public void Dispose() => _dir.Dispose();

    private string At(string name) => Path.Combine(_dir.Path, name);
    private static string Told(IEnumerable<TimedWord> words) => string.Join(' ', words.Select(w => w.Text));
    private static string Told(VideoComposition c) => string.Join(' ', c.Scenes.Select(s => s.Narration).OfType<string>());

    private ToneListener Ears() => new(_speech);
    private static VideoWriter Writer(ISpeechReader? listener) => new(new ToneNarrator(), listener) { CacheFolder = null };
    private VideoTools Tools(ISpeechReader? listener) => new(() => new VideoStudio(Writer(listener))) { TextReader = new MadeReader(), Recordings = At("rec") };
    private static string Done((string Text, int Code) said) { Assert.True(said.Code == 0, said.Text); return said.Text; }
    private static string Refused((string Text, int Code) said, int code) { Assert.True(said.Code == code, $"{said.Code}: {said.Text}"); return said.Text; }
    private static (string Text, int Code) Run(VideoTools tools, string command, params string[] args) { var said = tools.Run(command, args); return (said.Text, said.Code); }

    private static List<TimedWord> Speak(string text, double start = 0.5) => MadeSpeech.Timed(text, start, word: 0.2, gap: 0.05, pause: 0.9);

    /// <summary>The made recording with a voice that says something; it was switched on a little later than the screen.</summary>
    /// <param name="wait">How much longer it waits before the last sentence.</param>
    /// <returns>What is said, in seconds of the screen's video.</returns>
    private (RecordingSession Session, string Folder, List<TimedWord> Said) Recorded(string text = Talk, string root = "rec", double began = 0.4, double wait = 0)
    {
        var (session, folder, _) = MadeSession.Make(At(root), _made, computer: false, more: s => s.Tracks[^1] = s.Tracks[^1] with { Start = began });
        var said = Speak(text);
        for (int k = said.FindLastIndex(said.Count - 2, w => w.Text.EndsWith('.')) + 1; k < said.Count; k++) said[k] = said[k] with { Start = said[k].Start + wait, End = said[k].End + wait };
        _speech.Save(Path.Combine(folder, "voice.wav"), MadeScreen.Seconds, said, 48_000);
        return (session, folder, said.Select(w => w with { Start = w.Start + began, End = w.End + began }).ToList());
    }

    /// <summary>Each scene with a recorded screen has the words that are heard in it, each where it is heard: once its voice was looked at, and before.</summary>
    private async Task Fits(VideoComposition c, bool all = true)
    {
        int scenes = 0;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (!Footages.Speaks(c, i)) continue;
            var shown = Footages.Of(c, c.Scenes[i])!;
            var voice = shown.Recording.Microphone!;
            var played = FootageSound.Cut(await AudioFiles.ReadAsync(voice.File), voice.Start, shown, SceneClock.For(c.Scenes[i]));
            var heard = Ears().Read(played, default);
            if (all) Assert.Equal(Told(heard), c.Scenes[i].Narration ?? "");
            foreach (var (voiced, near) in new[] { (SpeechTiming.Voiced(played), 0.165), (null, 0.32) })
                foreach (var w in SpeechTiming.Words(c.Scenes[i].Narration ?? "", played.Seconds, voiced, c.Scenes[i].WordTimes))
                    if (heard.Where(h => LessonSchedule.Plain(h.Text) == LessonSchedule.Plain(w.Text)).Select(h => Math.Abs(h.Start - w.Start)).DefaultIfEmpty(all ? 99 : 0).Min() is var off)
                        Assert.True(off <= near, $"scene {i + 1}: \"{w.Text}\" is shown at {w.Start:0.00} s and is heard {off:0.00} s from there ({(voiced is null ? "before the voice was looked at" : "with its pauses")})");
            scenes++;
        }
        Assert.True(scenes > 0);
    }

    private sealed class Steps(List<int> to) : IProgress<int> { public void Report(int value) { lock (to) to.Add(value); } }

    // ------------------------------------------------------------------ from a recording

    [Fact]
    public async Task A_recording_becomes_a_video_whose_text_is_what_was_said()
    {
        var (session, folder, _) = Recorded();
        var (ears, told) = (Ears(), new List<int>());
        var (c, notes) = await new FootageStudio(Writer(ears)).FromRecordingAsync(session, folder, new RecordingVideoOptions(), hide: false, null, new Steps(told), default);
        Assert.Empty(c.Validate());
        Assert.Equal(Talk, Told(c));
        await Fits(c);
        // A scene ends where a sentence ends.
        Assert.All(c.Scenes.Where(s => s.Narration is { Length: > 0 }), s => Assert.EndsWith(".", s.Narration));
        Assert.Contains(SpokenStudio.ReadThrough, notes);
        Assert.Equal(1, ears.Rests);
        Assert.Equal(told.Order(), told);
        Assert.InRange(told[^1], 95, 100);
        // Its file says the same.
        var read = VideoComposition.FromJson(FootageFiles.Written(c));
        Assert.Equal(c.Scenes.Select(s => s.Narration), read.Scenes.Select(s => s.Narration));
        Assert.Equal(c.Scenes.SelectMany(s => s.WordTimes ?? new()).Select(w => (w.Word, w.Occurrence, w.At)), read.Scenes.SelectMany(s => s.WordTimes ?? new()).Select(w => (w.Word, w.Occurrence, w.At)));
    }

    [Fact]
    public async Task What_is_said_is_written_down_only_where_that_can_be_done_and_is_wanted()
    {
        var (session, folder, _) = Recorded();
        Task<(VideoComposition Video, List<string> Notes)> Make(ISpeechReader? ears, bool? wish, RecordingSession? other = null, string? its = null) =>
            new FootageStudio(Writer(ears)).FromRecordingAsync(other ?? session, its ?? folder, new RecordingVideoOptions { WriteDown = wish }, hide: false, null, null, default);
        // It is not wanted.
        var ears = Ears();
        var (c, notes) = await Make(ears, false);
        Assert.Equal(("", 0), (Told(c), ears.Reads));
        Assert.DoesNotContain(notes, n => n.Contains("written down", StringComparison.Ordinal) || n.Contains("write down", StringComparison.Ordinal));
        // The model was not downloaded: the video is made all the same, and it is said what is missing.
        var without = Ears();
        without.IsInstalled = false;
        (c, notes) = await Make(without, null);
        Assert.Equal("", Told(c));
        Assert.Contains(notes, n => n.Contains("needs a speech model (466 MB, downloaded once)", StringComparison.Ordinal));
        Assert.Contains("needs a speech model", (await Assert.ThrowsAsync<ArgumentException>(() => Make(without, true))).Message, StringComparison.Ordinal);
        // A program without anything of the kind says nothing about it, unless it is asked for.
        (_, notes) = await Make(null, null);
        Assert.DoesNotContain(notes, n => n.Contains("write down", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ArgumentException>(() => Make(null, true));
        // A language that is not understood.
        session.Language = "hi";
        var some = Ears();
        some.Knows = l => l != "hi";
        (_, notes) = await Make(some, null);
        Assert.Contains(notes, n => n.StartsWith("Speech to text does not understand this language: ", StringComparison.Ordinal));
        Assert.Equal(0, some.Reads);
        session.Language = null;
        // Somebody hums.
        var hum = Ears();
        hum.Says = _ => "";
        (c, notes) = await Make(hum, null);
        Assert.Contains(SpokenStudio.NothingHeard, notes);
        Assert.Equal("", Told(c));
        // Nobody spoke.
        var (quiet, quietFolder, _) = MadeSession.Make(At("quiet"), _made, voice: false);
        Assert.Contains("no voice of yours", (await Assert.ThrowsAsync<ArgumentException>(() => Make(Ears(), true, quiet, quietFolder))).Message, StringComparison.Ordinal);
        (_, notes) = await Make(Ears(), null, quiet, quietFolder);
        Assert.DoesNotContain(notes, n => n.Contains("written down", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Writing_down_can_be_stopped()
    {
        var (session, folder, _) = Recorded();
        using var stop = new CancellationTokenSource();
        var ears = Ears();
        ears.Before = stop.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FootageStudio(Writer(ears)).FromRecordingAsync(session, folder, new RecordingVideoOptions(), hide: false, null, null, stop.Token));
        Assert.Equal(1, ears.Rests);   // what it kept in memory is let go
    }

    // ------------------------------------------------------------------ from a video that is there

    private const string FilmTalk = "A queue is a fair line. New ones wait at the tail. Nobody jumps ahead of them. This stack holds many plates. You take what lies on top. That last thing leaves first.";

    /// <summary>A film in whose sound somebody speaks.</summary>
    private async Task<string> Film()
    {
        var said = MadeSpeech.Timed(FilmTalk, 0.6, word: 0.24, gap: 0.06, pause: 0.8);
        double seconds = Math.Ceiling(said[^1].End + 1);
        string clip = At("silent.mp4"), voice = At("film.wav"), film = At("film.mp4");
        await MadeScreen.Video(clip, 320, 240, seconds, (dc, at) => dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 320, 240)), fps: 15);
        _speech.Save(voice, seconds, said, 48_000);
        var c = new VideoComposition { Title = "Film", ScreenRecordings = new() { new ScreenRecording { Clip = clip, Microphone = new RecordedSound { File = voice } } } };
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.Fps, c.Voice.Loudness) = (320, 240, 15, false);
        c.Scenes.Add(new Scene { Kind = SceneKind.Footage, Footage = new FootageStretch() });
        await Task.Run(() => { using var file = File.Create(film); Writer(null).WriteComposition(file, c, null, new Dictionary<int, string>(), soundOnly: false, null, default); });
        return film;
    }

    [Fact]
    public async Task A_video_that_is_there_gets_what_is_said_in_it_or_its_text_gets_the_times()
    {
        string film = await Film();
        Task<(VideoComposition Video, List<string> Notes)> Import(RecordingVideo.ImportOptions options, ToneListener? ears = null) => new FootageStudio(Writer(ears ?? Ears())).ImportAsync(film, options, hide: false, null, null, default);
        var (c, notes) = await Import(new RecordingVideo.ImportOptions());
        Assert.Empty(c.Validate());
        Assert.Equal(FilmTalk, Told(c));
        Assert.Contains(SpokenStudio.ReadThrough, notes);
        await Fits(c);
        Assert.All(c.Scenes, s => Assert.EndsWith(".", s.Narration));

        // The author has the text, a little different from what is said: it stays as it is written.
        string text = FilmTalk.Replace("at the tail", "at its tail", StringComparison.Ordinal).Replace(" of them", "", StringComparison.Ordinal);
        (c, notes) = await Import(new RecordingVideo.ImportOptions { Text = "# Queues\n" + text.Replace("This stack", "\n# Stacks\nThis stack", StringComparison.Ordinal) });
        Assert.Equal(text, Told(c));
        Assert.Contains(SpokenStudio.TimesSet, notes);
        // Each chapter begins a scene with its own words.
        Assert.Equal(new[] { "Queues", "Stacks" }, c.Scenes.Select(s => s.Chapter).OfType<string>());
        Assert.StartsWith("This stack", c.Scenes.Single(s => s.Chapter == "Stacks").Narration, StringComparison.Ordinal);
        await Fits(c, all: false);
        var sentences = FilmTalk.Split(". ");
        (c, _) = await Import(new RecordingVideo.ImportOptions { Text = string.Join("\n", sentences.Select((s, k) => $"# Part {k + 1}\n{s.TrimEnd('.')}.")) });
        Assert.Empty(c.Validate());
        Assert.Equal(Enumerable.Range(1, sentences.Length).Select(k => $"Part {k}"), c.Scenes.Select(s => s.Chapter));
        Assert.Equal(sentences.Select(s => s.TrimEnd('.') + "."), c.Scenes.Select(s => s.Narration));
        await Fits(c);

        // It is the text of something else.
        const string other = "Once upon a time there was a town far away. Its people were known for their bread. They sold it in every season of the year.";
        (c, notes) = await Import(new RecordingVideo.ImportOptions { Text = other });
        Assert.Equal(other, Told(c));
        Assert.Contains(notes, n => n.StartsWith("The text you gave is not what is said in the video", StringComparison.Ordinal));

        // Not a voice, or not wanted.
        var ears = Ears();
        (c, notes) = await Import(new RecordingVideo.ImportOptions { Voice = false }, ears);
        Assert.Equal(("", 0), (Told(c), ears.Reads));
        (c, _) = await Import(new RecordingVideo.ImportOptions { WriteDown = false }, ears);
        Assert.Equal(("", 0), (Told(c), ears.Reads));
        Assert.Contains("No speaking was found", (await Assert.ThrowsAsync<ArgumentException>(() => Import(new RecordingVideo.ImportOptions { Voice = false, WriteDown = true }))).Message, StringComparison.Ordinal);

        // The words of the film itself, without a video of it.
        string told = Done(Run(Tools(Ears()), "transcribe", film));
        Assert.Equal(FilmTalk, string.Join(' ', told.Split('\n').Select(l => l[(l.IndexOf("  ", StringComparison.Ordinal) + 2)..])));
    }

    // ------------------------------------------------------------------ a scene recorded again

    [Fact]
    public async Task A_scene_that_is_recorded_again_keeps_its_text_when_the_same_is_said()
    {
        var (_, folder, said) = Recorded();
        string video = At("guide.video.json");
        Done(Run(Tools(Ears()), "from-recording", folder, "--out", video, "--titles", "no", "--hide", "no"));
        var before = VideoComposition.FromFile(video);
        string first = before.Scenes[0].Narration!;
        double end = said[first.Split(' ').Length - 1].End + 0.4;
        string Until(double seconds) => seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        // The same is said again, a little later.
        var (_, again, _) = Recorded(root: "again", began: 0.9);
        string same = At("same.video.json");
        string told = Done(Run(Tools(Ears()), "retake", video, "--scene", "1", "--with", again, "--to", Until(end + 0.5), "--hide", "no", "--out", same));
        Assert.Contains("The text of scene 1 stays: it is what is said in the new recording too.", told, StringComparison.Ordinal);
        var c = VideoComposition.FromFile(same);
        Assert.Equal(first, c.Scenes[0].Narration);
        await Fits(c);

        // Something else is said.
        var (_, other, _) = Recorded("Something quite different comes now, and none of it was there before.", root: "other");
        string changed = At("changed.video.json");
        told = Done(Run(Tools(Ears()), "retake", video, "--scene", "1", "--with", other, "--hide", "no", "--out", changed));
        Assert.Contains("Something else is said now, so the text of scene 1 was written down anew.", told, StringComparison.Ordinal);
        c = VideoComposition.FromFile(changed);
        Assert.Equal("Something quite different comes now, and none of it was there before.", c.Scenes[0].Narration);
        Assert.Equal(before.Scenes.Skip(1).Select(s => s.Narration), c.Scenes.Skip(1).Select(s => s.Narration));
        await Fits(c);

        // Nothing can be written down here: the old text stays, without the times of the old recording, and that is said.
        var without = Ears();
        without.IsInstalled = false;
        string old = At("old.video.json");
        told = Done(Run(Tools(without), "retake", video, "--scene", "1", "--with", other, "--hide", "no", "--out", old));
        Assert.Contains("The text of scene 1 is still that of the old recording", told, StringComparison.Ordinal);
        Assert.Contains("needs a speech model", told, StringComparison.Ordinal);
        c = VideoComposition.FromFile(old);
        Assert.Equal(first, c.Scenes[0].Narration);
        Assert.Null(c.Scenes[0].WordTimes);
    }

    // ------------------------------------------------------------------ the words of a recording as they are

    [Fact]
    public void The_words_of_a_recording_are_shown_or_saved_with_their_times()
    {
        var (_, folder, said) = Recorded();
        var tools = Tools(Ears());
        Assert.Equal("0:00  " + Talk, Done(Run(tools, "transcribe", folder)));
        Assert.Equal("0:00  " + Talk, Done(Run(tools, "transcribe", "last")));

        string srt = At("talk.srt");
        Assert.Contains($"({said.Count} words)", Done(Run(tools, "transcribe", folder, "--out", srt)), StringComparison.Ordinal);
        var cues = Mp4Captions.ParseSrt(File.ReadAllText(srt));
        Assert.Equal(Talk, string.Join(' ', cues.Select(c => c.Text.Replace('\n', ' '))));
        Assert.Equal(said[0].Start, cues[0].Start, 1);
        Assert.InRange(cues[^1].End, said[^1].End - 0.05, said[^1].End + 1.5);
        foreach (var cue in cues) Assert.Contains(said, w => cue.Text.StartsWith(w.Text, StringComparison.Ordinal) && Math.Abs(w.Start - cue.Start) < 0.05);

        Done(Run(tools, "transcribe", folder, "--out", At("talk.vtt")));
        Assert.StartsWith("WEBVTT", File.ReadAllText(At("talk.vtt")), StringComparison.Ordinal);
        Done(Run(tools, "transcribe", folder, "--out", At("talk.txt")));
        Assert.Equal(Talk, File.ReadAllText(At("talk.txt")).Trim());
        Done(Run(tools, "transcribe", folder, "--out", At("talk.json")));
        var words = JsonNode.Parse(File.ReadAllText(At("talk.json")))!.AsArray();
        Assert.Equal(said.Select(w => w.Text), words.Select(w => (string)w!["word"]!));
        for (int i = 0; i < said.Count; i++)
        {
            Assert.InRange((double)words[i]!["start"]!, said[i].Start - 0.02, said[i].Start + 0.02);
            Assert.InRange((double)words[i]!["end"]!, said[i].End - 0.02, said[i].End + 0.02);
        }
        // The sound alone begins with itself.
        Done(Run(tools, "transcribe", Path.Combine(folder, "voice.wav"), "--out", At("sound.json")));
        Assert.Equal(said[0].Start - 0.4, (double)JsonNode.Parse(File.ReadAllText(At("sound.json")))![0]!["start"]!, 1);

        // A file that is there stays, unless it may be replaced.
        string kept = File.ReadAllText(srt);
        Assert.Contains("already exists", Refused(Run(tools, "transcribe", folder, "--out", srt), 2), StringComparison.Ordinal);
        Done(Run(tools, "transcribe", folder, "--out", srt, "--overwrite"));
        Assert.Equal(kept, File.ReadAllText(srt));
    }

    [Fact]
    public async Task What_cannot_be_written_down_is_said()
    {
        var (_, folder, _) = Recorded();
        var tools = Tools(Ears());
        Assert.Contains(".srt, .vtt, .txt, .json", Refused(Run(tools, "transcribe", folder, "--out", At("talk.docx")), 1), StringComparison.Ordinal);
        Assert.False(File.Exists(At("talk.docx")));
        Assert.Contains("Name a recording", Refused(Run(tools, "transcribe"), 1), StringComparison.Ordinal);
        Assert.Contains("There is no recording or video", tools.Run("transcribe", new[] { At("nothing.mp4") }).Text, StringComparison.Ordinal);
        Assert.Contains("does not exist", Refused(Run(tools, "transcribe", At("nothing.json")), 1), StringComparison.Ordinal);
        var (_, quiet, _) = MadeSession.Make(At("quiet"), _made, voice: false);
        Assert.Contains("Your voice was not recorded", Refused(Run(tools, "transcribe", quiet), 2), StringComparison.Ordinal);
        string silent = At("silent.mp4");
        await MadeScreen.Video(silent, 320, 240, 2, (dc, at) => dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 320, 240)), fps: 15);
        Assert.Contains("no sound", Refused(Run(tools, "transcribe", silent), 2), StringComparison.Ordinal);
        File.WriteAllBytes(At("empty.wav"), new PcmAudio(16_000, new short[40_000]).ToWav());
        Assert.Contains("Nothing was heard", Refused(Run(tools, "transcribe", At("empty.wav")), 2), StringComparison.Ordinal);
        File.WriteAllText(At("broken.wav"), "no sound");
        Assert.Contains("broken.wav", Refused(Run(tools, "transcribe", At("broken.wav")), 2), StringComparison.Ordinal);
        var without = Ears();
        without.IsInstalled = false;
        Assert.Contains("needs a speech model (466 MB, downloaded once): Settings > Video > Speech to text", Refused(Run(Tools(without), "transcribe", folder), 2), StringComparison.Ordinal);
        File.WriteAllText(At("cards.json"), """{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "A", "narration": "Read by the computer." } ] }""");
        Assert.Contains("No scene of this video has a recorded voice", Refused(Run(tools, "transcribe", At("cards.json")), 2), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ into the scenes of a video that is there

    /// <summary>A video with scenes from another file in front, two stretches of the recording, and a card with a recording of its own between them.</summary>
    private (string File, List<TimedWord> Said) Video(string first = "", string second = "", string card = "Welcome to this guide.", double wait = 0)
    {
        var (_, folder, said) = Recorded(wait: wait);
        string f = folder.Replace('\\', '/');
        _speech.Save(At("card.wav"), 4, Speak("Welcome to this guide.", 0.8), 48_000);
        File.WriteAllText(At("intro.json"), """{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "One", "seconds": 2 }, { "kind": "card", "title": "Two", "seconds": 2 } ] }""");
        string file = At("lesson.video.json");
        File.WriteAllText(file, $$"""
            { "schema": "clicktrail.video.v1", "title": "Reports", // my remark
              "screenRecordings": [ { "clip": "{{f}}/screen.mp4", "microphone": { "file": "{{f}}/voice.wav", "start": 0.4 } } ],
              "scenes": [
                { "use": "intro.json" },
                { "kind": "footage", "footage": { "from": 0, "to": 6.3 }{{first}} },
                { "kind": "card", "title": "Between", "narration": "{{card}}", "narrationFile": "card.wav" },
                { "kind": "footage", "footage": { "from": 6.3, "to": 16 }{{second}} }
              ] }
            """);
        return (file, said);
    }

    [Fact]
    public async Task Each_scene_with_a_recorded_voice_gets_its_text_or_the_times_of_its_words()
    {
        var (file, said) = Video(second: ", \"narration\": \"Quite another story is told in this place, and nobody ever said it aloud.\"");
        var ears = Ears();
        var tools = Tools(ears);
        string told = Done(Run(tools, "transcribe", file));
        Assert.Contains("Scene 2: \"Open the reports", told, StringComparison.Ordinal);                         // the numbers of the file, not of the opened video
        Assert.Matches("Scene 3: it keeps its text; (1 word has|[2-4] words have) now the time", told);
        Assert.Matches("Scene 4: something else is said than its text \\(only \\d+% of the text was heard\\)\\. With --again it takes what is said: \"", told);
        Assert.Contains(SpokenStudio.ReadThrough, told, StringComparison.Ordinal);
        Assert.Equal(1, ears.Rests);
        string json = File.ReadAllText(file);
        Assert.Contains("// my remark", json, StringComparison.Ordinal);
        var c = VideoComposition.FromFile(file);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { "One", "Two", null, "Between", null }, c.Scenes.Select(s => s.Title));
        int first = said.Count(w => w.End < 6.3);
        Assert.Equal(Told(said.Take(first)), c.Scenes[2].Narration);
        Assert.StartsWith("Quite another story", c.Scenes[4].Narration, StringComparison.Ordinal);
        Assert.Null(c.Scenes[4].WordTimes);

        // The words of the card are where they are said in its own recording.
        var card = SpeechTiming.Words(c.Scenes[3].Narration!, 4, null, c.Scenes[3].WordTimes);
        foreach (var (shown, heard) in card.Zip(Speak("Welcome to this guide.", 0.8))) Assert.InRange(shown.Start, heard.Start - 0.31, heard.Start + 0.31);

        // Only the scene that still has something to take is read again; with --again it takes what is said.
        told = Done(Run(tools, "transcribe", file));
        Assert.DoesNotContain("Scene 2", told, StringComparison.Ordinal);
        Assert.Contains("Scene 4: something else", told, StringComparison.Ordinal);
        Assert.Equal(json, File.ReadAllText(file));
        Assert.Contains("already exists", Refused(Run(tools, "transcribe", file, "--scenes", "4", "--again", "--out", file), 2), StringComparison.Ordinal);
        told = Done(Run(tools, "transcribe", file, "--scenes", "4", "--again"));
        Assert.StartsWith("Scene 4: \"", told, StringComparison.Ordinal);
        c = VideoComposition.FromFile(file);
        Assert.Equal(Talk, c.Scenes[2].Narration + " " + c.Scenes[4].Narration);
        await Fits(c);
        Assert.StartsWith("Every scene with a recorded voice has its text", Done(Run(tools, "transcribe", file)), StringComparison.Ordinal);
        Assert.Contains("None of these scenes has a recorded voice", Refused(Run(tools, "transcribe", file, "--scenes", "1"), 2), StringComparison.Ordinal);
        Assert.Contains("Give --scenes like", Refused(Run(tools, "transcribe", file, "--scenes", "x"), 2), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ in the editor

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_editor_writes_down_what_is_said_in_one_step_and_asks_before_it_replaces_a_text(bool yes)
    {
        var (file, said) = Video(second: ", \"narration\": \"Quite another story is told in this place, and nobody ever said it aloud.\"");
        string before = File.ReadAllText(file);
        int first = said.Count(w => w.End < 6.3);
        StudioDesk.Run(async d =>
        {
            Assert.True(d.Vm.OpenFile(file), string.Join("; ", d.Messages.Errors));
            await d.SettleAsync();
            d.Messages.YesNoAnswer = yes;
            async Task<string> WriteDown()
            {
                d.Messages.Told.Clear();
                d.Messages.Questions.Clear();
                d.Do("writeDown");
                Assert.True(d.Vm.IsLooking);
                await d.UntilAsync(() => !d.Vm.IsLooking, "what is said");
                await d.SettleAsync();
                return Assert.Single(d.Messages.Told);
            }
            string told = await WriteDown();
            Assert.StartsWith($"In scene 4 something else is said than its text:\n\n\"{said[first].Text}", Assert.Single(d.Messages.Questions), StringComparison.Ordinal);
            Assert.StartsWith(SpokenStudio.ReadThrough, told, StringComparison.Ordinal);
            Assert.Contains(SpokenStudio.TimesSet, told, StringComparison.Ordinal);   // the card's own recording
            var c = d.Vm.Document!.Composition!;
            Assert.Equal(Told(said.Take(first)), c.Scenes[2].Narration);
            if (yes) { Assert.Equal(Told(said.Skip(first)), c.Scenes[4].Narration); await Fits(c); }
            else { Assert.StartsWith("Quite another story", c.Scenes[4].Narration, StringComparison.Ordinal); Assert.Null(c.Scenes[4].WordTimes); }
            string after = d.Vm.Document.Text;
            Assert.Contains("// my remark", after, StringComparison.Ordinal);

            // One step back, and one forward.
            d.Do("undo");
            await d.SettleAsync();
            Assert.Equal(before, d.Vm.Document.Text);
            d.Do("redo");
            await d.SettleAsync();
            Assert.Equal(after, d.Vm.Document.Text);

            // Once more: nothing is left to do, or it asks again and leaves the text.
            told = await WriteDown();
            Assert.Equal(yes ? "There is no scene whose recorded voice still has to be written down." : "Nothing was changed.", told);
            Assert.Equal(yes ? 0 : 1, d.Messages.Questions.Count);
            Assert.Equal(after, d.Vm.Document.Text);
            Assert.Empty(d.Messages.Errors);
        }, Ears());
    }

    [Fact]
    public void Writing_down_in_the_editor_stops_when_it_is_chosen_again_and_says_what_is_missing()
    {
        var (file, _) = Video();
        string before = File.ReadAllText(file);
        var ears = Ears();
        using var begun = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        ears.Before = () => { begun.Set(); goOn.Wait(TimeSpan.FromSeconds(20)); };
        StudioDesk.Run(async d =>
        {
            Assert.True(d.Vm.OpenFile(file), string.Join("; ", d.Messages.Errors));
            await d.SettleAsync();
            d.Do("writeDown");
            await d.UntilAsync(() => begun.IsSet, "the beginning");
            Assert.False(d.Vm.Actions["tighten"].CanExecute());   // one thing at a time
            d.Do("writeDown");
            goOn.Set();
            await d.UntilAsync(() => !d.Vm.IsLooking, "the end");
            Assert.Equal((before, "Stopped. Nothing was changed."), (d.Vm.Document!.Text, d.Vm.Status));
            Assert.Empty(d.Messages.Told);

            // Without its model it says where to get it.
            ears.IsInstalled = false;
            d.Do("writeDown");
            await d.UntilAsync(() => d.Messages.Told.Count > 0, "what is missing");
            Assert.Contains("needs a speech model (466 MB, downloaded once): Settings > Video > Speech to text.", Assert.Single(d.Messages.Told), StringComparison.Ordinal);
            Assert.Equal(before, d.Vm.Document.Text);

            // A video without a recorded voice has nothing to write down.
            await d.OpenAsync("""{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A", "narration": "Read this." } ] }""");
            Assert.False(d.Vm.Actions["writeDown"].CanExecute());
        }, ears);
    }

    [Fact]
    public async Task A_scene_that_shows_more_of_its_recording_gets_the_missing_words_and_keeps_what_was_put_right()
    {
        var (file, said) = Video();
        var tools = Tools(Ears());
        Done(Run(tools, "transcribe", file));
        // A word is put right, and the first stretch goes on further.
        string json = File.ReadAllText(file).Replace("make a new one", "make a fresh one", StringComparison.Ordinal);
        Assert.Contains("fresh", json, StringComparison.Ordinal);
        json = json.Replace("\"to\": 6.3", "\"to\": 9.2", StringComparison.Ordinal);
        File.WriteAllText(file, json);
        string told = Done(Run(tools, "transcribe", file, "--scenes", "2"));
        Assert.StartsWith("Scene 2: \"", told, StringComparison.Ordinal);
        var c = VideoComposition.FromFile(file);
        int more = said.Count(w => (w.Start + w.End) / 2 < 9.2);
        Assert.Equal(Told(said.Take(more)).Replace("make a new one", "make a fresh one", StringComparison.Ordinal), c.Scenes[2].Narration);
        await Fits(c, all: false);
        Assert.StartsWith("Every scene", Done(Run(tools, "transcribe", file, "--scenes", "2")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_commands_change_the_same_scenes_and_the_words_stay_in_step()
    {
        var (file, _) = Video(wait: 4);
        var tools = Tools(Ears());
        Done(Run(tools, "transcribe", file));
        string all = Told(VideoComposition.FromFile(file));

        // Pauses are left out: every word stays.
        string tight = At("tight.video.json");
        string told = Done(Run(tools, "tighten", file, "--zooms", "no", "--out", tight));
        Assert.Contains("Scene 4: ", told, StringComparison.Ordinal);
        Assert.DoesNotContain("Scene 5: ", told, StringComparison.Ordinal);
        var c = VideoComposition.FromFile(tight);
        Assert.Empty(c.Validate());
        Assert.NotEmpty(c.Scenes[4].Cuts ?? new());
        Assert.Equal(all, Told(c));
        await Fits(c);

        // A scene is split after a sentence: the picture is parted in the same pause.
        string split = At("split.video.json");
        Assert.Contains("Scene 2 was split after sentence 1.", Done(Run(tools, "scenes", file, "--split", "2", "--after", "1", "--out", split)), StringComparison.Ordinal);
        c = VideoComposition.FromFile(split);
        Assert.Equal(6, c.Scenes.Count);
        Assert.Equal(("Open the reports and make a new one.", "Give it a name that says what it is."), (c.Scenes[2].Narration, c.Scenes[3].Narration));
        Assert.Equal(c.Scenes[2].Footage!.To, c.Scenes[3].Footage!.From);
        await Fits(c);
        // And joined again.
        string joined = At("joined.video.json");
        Done(Run(tools, "scenes", split, "--join", "2", "--out", joined));
        c = VideoComposition.FromFile(joined);
        Assert.Equal(all, Told(c));
        await Fits(c);

        // What should not be seen is covered in the scenes that show it.
        string hidden = At("hidden.video.json");
        Done(Run(tools, "hide", file, "--out", hidden));
        c = VideoComposition.FromFile(hidden);
        Assert.All(new[] { 2, 4 }, i => Assert.NotEmpty(c.Scenes[i].Overlays));
        Assert.All(new[] { 0, 1, 3 }, i => Assert.Empty(c.Scenes[i].Overlays));
    }

    [Fact]
    public async Task A_filler_word_of_a_recorded_screen_goes_with_its_moment()
    {
        var (_, folder, _) = Recorded("Open the um reports now. Then uh wait a little.");
        string file = At("um.video.json");
        var tools = Tools(Ears());
        Done(Run(tools, "from-recording", folder, "--out", file, "--titles", "no", "--hide", "no", "--idle", "keep"));
        Assert.Contains("um", Told(VideoComposition.FromFile(file)), StringComparison.Ordinal);
        string clean = At("clean.video.json");
        string told = Done(Run(tools, "tidy", file, "--take", "--out", clean));
        Assert.Contains("the word \"um\"", told, StringComparison.Ordinal);
        var c = VideoComposition.FromFile(clean);
        Assert.Empty(c.Validate());
        Assert.Equal("Open the reports now. Then wait a little.", Told(c));
        await Fits(c);   // neither is heard any more
    }

    // ------------------------------------------------------------------ for assistants

    [Fact]
    public async Task An_assistant_is_not_told_what_should_stay_private()
    {
        var (_, folder, _) = Recorded("Write to anna.lee@example.com about Bluebird now. Then save it.");
        var server = new McpServer(null, () => Array.Empty<string>(), customTerms: new[] { "Bluebird" }, studio: new VideoStudio(Writer(Ears())));
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "video_files", ["arguments"] = new JsonObject { ["command"] = "transcribe", ["arguments"] = new JsonArray(folder) } },
        };
        string text = (await server.HandleLineAsync(request.ToJsonString()))!["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Equal("0:00  Write to [hidden] about [hidden] now. Then save it.", text);
        Assert.Contains("transcribe", VideoTools.AssistantCommandNames, StringComparison.Ordinal);
    }
}
