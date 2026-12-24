using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Captions and languages: caption looks and places, emoji in colour, sound cues, speakers, the reading-speed check,
/// the caption files (SubRip, WebVTT, TTML, transcript), and the narration in other languages and as audio
/// description, each as a sound track of its own.
/// </summary>
public sealed class CaptionsAndLanguagesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    public CaptionsAndLanguagesTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    /// <summary>
    /// "Speaks" a tone, a second per ten characters, at a pitch of its own for each voice; English voices and one French
    /// voice; remembers what it was asked to say.
    /// </summary>
    private sealed class TestVoices : INarrator
    {
        public readonly List<(string Text, string? Voice, double Pace)> Said = new();
        public bool IsAvailable => true;
        IReadOnlyList<string> INarrator.Voices => new[] { "Test voice", "Second voice", "Voix test" };
        public IReadOnlyList<string> VoicesFor(string language) =>
            LanguageCodes.Same(language, "fr") ? new[] { "Voix test" } : LanguageCodes.Same(language, "en") ? new[] { "Test voice", "Second voice" } : Array.Empty<string>();
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
        {
            lock (Said) Said.Add((text, voice, pace));
            double pitch = voice switch { "Voix test" => 660, "Second voice" => 550, _ => 440 };
            var s = new short[22050 * Math.Max(1, text.Length / 10)];
            for (int i = 0; i < s.Length; i++) s[i] = (short)(4000 * Math.Sin(2 * Math.PI * pitch * i / 22050.0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, s));
        }
    }

    private static VideoComposition Talk(params string[] narration) => new()
    {
        Title = "Saving your work",
        Canvas = { Resolution = "VGA", Fps = 15, ProgressBar = false, Captions = true },
        Scenes = narration.Select(n => new Scene { Kind = SceneKind.Card, Title = "Part", Seconds = 1, Narration = n }).ToList(),
    };

    // ------------------------------------------------------------------ caption files

    [Fact]
    public void Caption_files_follow_the_narration_as_subrip_webvtt_ttml_and_a_transcript()
    {
        var c = Talk("Open the File menu. Then choose Save & close <now>.", "Your work is saved --> done.");
        c.Scenes[0].Chapter = "Saving";
        c.Scenes[1].Description = "The window closes.";
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4, [1] = 2 });
        var cues = CaptionFiles.Cues(t);
        Assert.Equal(3, cues.Count);
        Assert.Equal(t.Subtitles(t.NarrationSeconds), CaptionFiles.Srt(cues));
        Assert.Contains("00:00:00,350 --> ", CaptionFiles.Srt(cues));
        Assert.DoesNotContain("-->  done", CaptionFiles.Srt(cues));

        var vtt = CaptionFiles.WebVtt(cues, c);
        Assert.StartsWith("WEBVTT\nKind: captions\nLanguage: en\n\nSTYLE\n::cue {", vtt);
        Assert.Contains("00:00:00.350 --> ", vtt);
        Assert.Contains("Save &amp; close &lt;now&gt;.", vtt);
        Assert.Contains("background-color: rgba(20, 23, 31, 0.85)", vtt);

        var ttml = XDocument.Parse(CaptionFiles.Ttml(cues, c));
        XNamespace tt = "http://www.w3.org/ns/ttml";
        var paragraphs = ttml.Descendants(tt + "p").ToList();
        Assert.Equal(3, paragraphs.Count);
        Assert.Equal("00:00:00.350", paragraphs[0].Attribute("begin")!.Value);
        Assert.Equal("Then choose Save & close <now>.", paragraphs[1].Value);
        Assert.All(paragraphs, p => Assert.Equal("bottom", p.Attribute("region")!.Value));
        Assert.Contains("encoding=\"utf-8\"", CaptionFiles.Ttml(cues, c));

        var transcript = CaptionFiles.Transcript(t);
        Assert.StartsWith("Saving your work\n\n0:00 Saving\nOpen the File menu. Then choose Save & close <now>. Your work is saved --> done.\n[On screen: The window closes.]\n", transcript);
    }

    [Fact]
    public void Speakers_are_named_where_each_starts_and_coloured_and_a_single_voice_is_not_named()
    {
        var c = Talk("Hello, I am Asha.", "And I am Ben.", "Ben again here.", "Back to Asha.");
        c.Speakers = new() { new SpeakerLayer { Name = "Asha", Voice = "Test voice" }, new SpeakerLayer { Name = "Ben", Voice = "Second voice", Pace = 1.1 } };
        foreach (var (s, who) in c.Scenes.Zip(new[] { "Asha", "Ben", "Ben", "Asha" })) s.Speaker = who;
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2, [1] = 2, [2] = 2, [3] = 2 });
        var srt = CaptionFiles.Srt(CaptionFiles.Cues(t));
        Assert.Contains("Asha: Hello, I am Asha.", srt);
        Assert.Contains("Ben: And I am Ben.", srt);
        Assert.Contains("\nBen again here.", srt);                         // the same speaker carries on: not named again
        Assert.Contains("Asha: Back to Asha.", srt);
        var vtt = CaptionFiles.WebVtt(CaptionFiles.Cues(t), c);
        Assert.Contains("<v Ben>And I am Ben.</v>", vtt);
        Assert.Contains("::cue(v[voice=\"Ben\"]) {\n  color: #7DD3FC;", vtt);   // the second speaker's own colour
        Assert.Contains("::cue(v[voice=\"Asha\"]) {\n  color: #F5C23D;", vtt);  // the first speaker takes the accent colour
        XNamespace ttm = "http://www.w3.org/ns/ttml#metadata";
        Assert.Equal(4, XDocument.Parse(CaptionFiles.Ttml(CaptionFiles.Cues(t), c)).Descendants().Count(e => e.Attribute(ttm + "agent") is not null));
        Assert.Contains("Asha: Hello, I am Asha. ", CaptionFiles.Transcript(t).Replace("\n", " "));

        // Each speaker's scenes are read in their own voice and pace.
        var voices = new TestVoices();
        new VideoWriter(voices).NarrationSeconds(c, CancellationToken.None);
        Assert.Contains(voices.Said, x => x.Text == "And I am Ben." && x.Voice == "Second voice" && x.Pace == 1.1);
        Assert.Contains(voices.Said, x => x.Text == "Back to Asha." && x.Voice == "Test voice" && x.Pace == 1);

        foreach (var s in c.Scenes) s.Speaker = "Asha";
        Assert.DoesNotContain("Asha:", CaptionFiles.Srt(CaptionFiles.Cues(new CompositionTimeline(c, t.NarrationSeconds))));
    }

    [Fact]
    public void Sound_cues_caption_the_music_typing_effects_countdown_and_clicks_heard_alone_only_when_asked()
    {
        var c = Talk("First we listen.");
        c.Music = new MusicLayer { Style = "calm" };
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Click", Seconds = 3, Overlays = { new Overlay { Type = OverlayType.Ripple, Start = 0.5, X = 10, Y = 10 } } });
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Swoosh", Seconds = 3, Sounds = { new SceneSound { Effect = "whoosh", At = 1 } } });
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Think", Seconds = 1, Countdown = 3 });
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Quiet", Seconds = 2, Music = "none", Narration = "Now it is quiet.",
            Overlays = { new Overlay { Type = OverlayType.Ripple, Start = 0.8, X = 10, Y = 10 } } });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2, [4] = 2 });
        Assert.DoesNotContain(CaptionFiles.Cues(t), q => q.Text.Contains('['));
        var cues = CaptionFiles.Cues(t, soundCues: true);
        string all = string.Join("\n", cues.Select(q => q.Text));
        foreach (var label in new[] { "[calm music]", "[click]", "[whoosh]", "[clock ticking]", "[chime]", "[music stops]" }) Assert.Contains(label, all);
        // The click under the narration in the last scene is not captioned: the words say what happens.
        Assert.Single(cues, q => q.Text.Contains("[click]"));
        // A sound at the start of a caption goes on a line above it.
        Assert.Contains(cues, q => q.Text == "[calm music]\nFirst we listen.");
        Assert.Contains("<i>[whoosh]</i>", CaptionFiles.WebVtt(cues, c));
        c.Canvas.SoundCues = true;
        Assert.Contains("[whoosh]", t.Subtitles(t.NarrationSeconds));
    }

    [Fact]
    public void Captions_that_go_by_too_fast_are_flagged_in_the_notes_and_the_publishing_checks()
    {
        var cues = new[]
        {
            new CaptionCue(0, 3, "This one has plenty of time to be read."),
            new CaptionCue(3, 4, "This one has forty characters in one second!"),
            new CaptionCue(4, 4.5, "Quick."),
            new CaptionCue(5, 5.4, "[click]", Sound: true),
        };
        var fast = CaptionFiles.TooFast(cues);
        Assert.Equal(2, fast.Count);
        Assert.Contains("characters a second", fast[0].Problem);
        Assert.Equal("shows for only 0.5 s", fast[1].Problem);
        Assert.StartsWith("2 captions may go by too fast to read", CaptionFiles.ReadingNote(cues));
        Assert.Null(CaptionFiles.ReadingNote(cues.Take(1)));

        var c = Talk("Here is far too much to say in the short time that this scene is given to say it all.");
        var rushed = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 });
        Assert.Contains(PublishSheet.Checks(c, rushed, "A video."), x => !x.Ok && x.Text.Contains("may go by too fast"));
        var calm = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 8 });
        Assert.Contains(PublishSheet.Checks(c, calm, "A video."), x => x.Ok && x.Text.StartsWith("Every caption can be read in time"));
    }

    // ------------------------------------------------------------------ emoji

    [Fact]
    public void Emoji_are_shown_in_captions_but_never_said()
    {
        Assert.Equal("Save it now. Done!", VideoText.ForSpeech("Save it 💾 now. Done ✅!"));
        Assert.Equal("Fini.", VideoText.ForSpeech("Fini 🎉.", "fr"));
        Assert.Equal("File → Save © 2026", EmojiText.Strip("File → Save © 2026"));    // arrows and signs are text
        Assert.True(EmojiText.HasEmoji("Well done 👍🏽"));
        Assert.True(EmojiText.IsEmojiWord("🎉!"));
        Assert.False(EmojiText.IsEmojiWord("done!"));
        Assert.Equal("", EmojiText.Strip("🎉 👨‍💻"));
        // An emoji takes almost none of the speaking time.
        var words = SpeechTiming.Words("Save 💾 it", 3);
        Assert.True(words[1].End - words[1].Start < 0.15, $"the emoji took {words[1].End - words[1].Start:0.00} s");
        Assert.True(words[0].End - words[0].Start > 1);
        // Narration that is only emoji says nothing, and does not stop the video.
        var voices = new TestVoices();
        new VideoWriter(voices).NarrationSeconds(Talk("🎉🎉"), CancellationToken.None);
        Assert.DoesNotContain(voices.Said, x => x.Text.Length > 0);
    }

    private static async Task<byte[]> Frame(VideoComposition c, IReadOnlyDictionary<int, double> spoken, double at)
    {
        using var r = new CompositionRenderer(new CompositionTimeline(c, spoken), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        return await r.RenderAsync((int)(at * c.Canvas.Fps));
    }

    private static int Count(byte[] bgra, int width, int fromY, Func<byte, byte, byte, bool> test)
    {
        int n = 0;
        for (int i = fromY * width * 4; i + 3 < bgra.Length; i += 4) if (test(bgra[i + 2], bgra[i + 1], bgra[i])) n++;
        return n;
    }

    [Fact]
    public async Task Emoji_in_captions_are_drawn_in_their_own_colours()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"))) return;   // no colour emoji font here
        var watch = Stopwatch.StartNew();
        Assert.NotNull(ColourEmoji.Font);
        _output.WriteLine($"emoji colours read in {watch.ElapsedMilliseconds} ms");
        var c = Talk("All done ✅ well done");
        c.Canvas.Resolution = "Full HD";
        var spoken = new Dictionary<int, double> { [0] = 2 };
        bool Green(byte r, byte g, byte b) => g > 150 && r < 110 && b < 140;
        int with = Count(await Frame(c, spoken, 1), 1920, 800, Green);
        c.Scenes[0].Narration = "All done well done";
        int without = Count(await Frame(c, spoken, 1), 1920, 800, Green);
        _output.WriteLine($"green pixels: {with} with the emoji, {without} without");
        Assert.True(with > 300, $"only {with} green pixels: the emoji is not in colour");
        Assert.Equal(0, without);
    }

    // ------------------------------------------------------------------ looks and places

    [Fact]
    public async Task Caption_looks_change_the_picture_and_the_box_look_is_the_one_there_was()
    {
        var c = Talk("Press the big yellow button to start.");
        c.Canvas.Resolution = "Full HD";
        var spoken = new Dictionary<int, double> { [0] = 2 };
        var plain = await Frame(c, spoken, 1);
        c.Canvas.CaptionLook = new CaptionLook();
        Assert.Equal(plain, await Frame(c, spoken, 1));
        var frames = new Dictionary<CaptionPreset, byte[]>();
        foreach (var preset in Enum.GetValues<CaptionPreset>())
        {
            c.Canvas.CaptionLook = new CaptionLook { Preset = preset };
            frames[preset] = await Frame(c, spoken, 1);
        }
        foreach (var a in frames) foreach (var b in frames) if (a.Key < b.Key) Assert.False(a.Value.AsSpan().SequenceEqual(b.Value), $"{a.Key} looks like {b.Key}");
        bool Yellow(byte r, byte g, byte b) => r > 220 && g > 170 && b < 110;
        Assert.True(Count(frames[CaptionPreset.Highlight], 1920, 800, Yellow) > 5000, "the highlighter's band is in the accent colour");
        Assert.Equal(0, Count(frames[CaptionPreset.Box], 1920, 800, Yellow));
        // A colour of its own for the band.
        c.Canvas.CaptionLook = new CaptionLook { Preset = CaptionPreset.Highlight, Highlight = "#00FF00" };
        Assert.True(Count(await Frame(c, spoken, 1), 1920, 800, (r, g, b) => g > 230 && r < 40 && b < 40) > 5000);
        // Word by word, in every look.
        c.Canvas.CaptionWords = true;
        foreach (var preset in Enum.GetValues<CaptionPreset>())
        {
            c.Canvas.CaptionLook = new CaptionLook { Preset = preset, Capitals = true };
            Assert.Equal(1920 * 1080 * 4, (await Frame(c, spoken, 1)).Length);
        }
    }

    private string Screen()
    {
        var png = Path.Combine(_dir.Path, "screen.png");
        if (File.Exists(png)) return png;
        int w = 1600, h = 900;
        var px = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = y < 60 ? unchecked((int)0xFF2B579A) : y / 30 % 3 == 0 && x % 400 < 300 ? unchecked((int)0xFFD0D4DC) : unchecked((int)0xFFFFFFFF);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        using var fs = File.Create(png);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
        return png;
    }

    [Fact]
    public void Auto_captions_go_to_the_top_where_the_bottom_shows_what_the_scene_points_at()
    {
        var screen = Screen();
        Scene Shot(double boxY, CaptionPlace? place = null) => new()
        {
            Kind = SceneKind.Image, Image = screen, Seconds = 4, Narration = "Look here.", CaptionPlace = place,
            Overlays = { new Overlay { Type = OverlayType.Box, Start = 0.5, End = 3.5, X = 600, Y = boxY, Width = 400, Height = 60 } },
        };
        var c = new VideoComposition
        {
            Canvas = { Width = 1080, Height = 1920, Fps = 15, Captions = true, CaptionPlace = CaptionPlace.Auto },
            Scenes = { Shot(820), Shot(10), Shot(820, CaptionPlace.Bottom), Shot(400, CaptionPlace.Top) },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, Enumerable.Range(0, 4).ToDictionary(i => i, _ => 1.0));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        Assert.True(r.CaptionOnTop(0), "the box is at the bottom: the captions go to the top");
        Assert.False(r.CaptionOnTop(1), "the box is at the top: the captions stay at the bottom");
        Assert.False(r.CaptionOnTop(2), "a scene's own place wins");
        Assert.True(r.CaptionOnTop(3));
        Assert.False(r.CaptionOnTop(9));
        // The caption files put them where the picture shows them.
        var cues = CaptionFiles.Cues(t, top: r.CaptionOnTop);
        Assert.Equal(new[] { true, false, false, true }, cues.Select(q => q.Top));
        Assert.Contains(" line:5% position:50% align:center", CaptionFiles.WebVtt(cues, c));
        Assert.Contains("region=\"top\"", CaptionFiles.Ttml(cues, c));
    }

    [Fact]
    public async Task Captions_at_the_top_of_every_scene_take_their_room_there()
    {
        var c = new VideoComposition
        {
            Canvas = { Resolution = "Full HD", Fps = 15, Captions = true, ProgressBar = false },
            Scenes = { new Scene { Kind = SceneKind.Image, Image = Screen(), Seconds = 3, Narration = "At the top." } },
        };
        var spoken = new Dictionary<int, double> { [0] = 1.5 };
        // Where the screen's white starts and ends, down the middle of the frame.
        static (int Top, int Bottom) White(byte[] f)
        {
            int top = -1, bottom = -1;
            for (int y = 0; y < 1080; y++)
            {
                int i = (y * 1920 + 300) * 4;
                if (f[i] > 240 && f[i + 1] > 240 && f[i + 2] > 240) { if (top < 0) top = y; bottom = y; }
            }
            return (top, bottom);
        }
        var below = White(await Frame(c, spoken, 1));
        c.Canvas.CaptionPlace = CaptionPlace.Top;
        var above = White(await Frame(c, spoken, 1));
        _output.WriteLine($"screen at {below} with captions below, {above} with captions above");
        Assert.True(above.Top > below.Top + 50, "the screen moves down to leave room above");
        Assert.True(above.Bottom > below.Bottom + 50, "and uses the room below");
    }

    // ------------------------------------------------------------------ checks

    [Fact]
    public void Problems_with_looks_speakers_languages_and_descriptions_are_found_before_rendering()
    {
        var c = Talk("Hello.", "Again.");
        c.Canvas.CaptionLook = new CaptionLook { Size = 3, Color = "not a colour" };
        c.Speakers = new() { new SpeakerLayer { Name = "Asha", Pace = 5 }, new SpeakerLayer { Name = "asha" }, new SpeakerLayer() };
        c.Scenes[0].Speaker = "Zed";
        c.Language = "en";
        c.Languages = new() { new LanguageLayer { Code = "fr" }, new LanguageLayer { Code = "fr-FR" }, new LanguageLayer { Code = "en-GB" }, new LanguageLayer { Code = "zz-qq-not" } };
        c.Scenes[1].Translations = new() { ["de"] = "Nochmal." };
        c.Scenes[1].Description = new string('x', 700);
        var problems = string.Join("\n", c.Validate());
        _output.WriteLine(problems);
        foreach (var expected in new[]
        {
            "\"canvas.captionLook.size\" must be 0.7 to 1.6.", "\"canvas.captionLook.color\" must be a colour",
            "Speaker \"Asha\": \"pace\" must be between 0.5 and 2.", "Two speakers are called \"Asha\".", "Every speaker needs a \"name\".",
            "Scene 1: the speaker \"Zed\" is not one of the video's \"speakers\".", "The language \"fr-FR\" is listed twice.",
            "\"languages\": \"en-GB\" is the narration's own language.", "\"languages\": \"zz-qq-not\" is not a language code",
            "Scene 2: the translation \"de\" is not one of the video's \"languages\".", "Scene 2: the \"description\" is too long",
        })
            Assert.Contains(expected, problems);
        // The schema keeps up with the composition.
        var schema = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "schema", "clicktrail.video.v1.json"));
        foreach (var name in new[] { "captionLook", "captionPlace", "soundCues", "speakers", "speaker", "languages", "translations", "description", "describer" })
            Assert.Contains($"\"{name}\"", schema);
    }

    [Fact]
    public void Language_codes_and_voices_for_each_language()
    {
        Assert.Equal("fra", LanguageCodes.ThreeLetters("fr"));
        Assert.Equal("por", LanguageCodes.ThreeLetters("pt-BR"));
        Assert.Equal("hin", LanguageCodes.ThreeLetters("hi"));
        Assert.Equal("und", LanguageCodes.ThreeLetters("zz-qq-not"));
        Assert.Equal("und", LanguageCodes.ThreeLetters(null));
        Assert.Equal("Français", LanguageCodes.NativeName("fr"));
        Assert.Equal("Español", new LanguageLayer { Code = "es" }.DisplayName);
        Assert.Equal("Mine", new LanguageLayer { Code = "es", Name = "Mine" }.DisplayName);
        Assert.True(LanguageCodes.Same("fr", "fr-CA"));
        Assert.False(LanguageCodes.Same("fr", "es"));
        // The natural voices for other languages are listed apart from the English ones, each name once.
        var all = NaturalVoices.All.Select(v => v.Display).Concat(NaturalVoices.OtherLanguages.Select(v => v.Display)).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("Siwis (natural, French, female)", NaturalVoices.OtherLanguages.Single(v => v.Speaker == 30).Display);
        // Not downloaded: no voice for any language.
        using var missing = new NaturalVoices(Path.Combine(_dir.Path, "no-voices"));
        Assert.Empty(missing.VoicesFor("fr"));
        Assert.Empty(missing.VoicesFor("en"));
    }

    [Fact]
    public async Task A_natural_voice_speaks_french_when_the_voices_are_downloaded()
    {
        using var natural = new NaturalVoices();
        if (!natural.IsAvailable) return;            // the voices are a separate download
        var french = natural.VoicesFor("fr");
        Assert.Equal(new[] { "Siwis (natural, French, female)" }, french);
        Assert.Contains("Dora (natural, Spanish, female)", natural.VoicesFor("es-MX"));
        Assert.StartsWith("Alice (natural, British", natural.VoicesFor("en-GB")[0]);
        var watch = Stopwatch.StartNew();
        var speech = await natural.SpeakAsync("Cliquez sur le bouton vert pour enregistrer.", french[0], 1, CancellationToken.None);
        _output.WriteLine($"French: {speech?.Seconds:0.00} s of speech in {watch.ElapsedMilliseconds} ms");
        Assert.NotNull(speech);
        Assert.InRange(speech!.Seconds, 1.5, 8);
        // English afterwards is unchanged by the other language's engine.
        var english = await natural.SpeakAsync("Click the green button.", null, 1, CancellationToken.None);
        Assert.InRange(english!.Seconds, 0.8, 5);
    }

    // ------------------------------------------------------------------ other languages and audio description

    private static VideoComposition Multilingual()
    {
        var c = Talk("Click the green button.", "It is saved.");
        c.Language = "en";
        c.Languages = new() { new LanguageLayer { Code = "fr" }, new LanguageLayer { Code = "de" } };
        c.Scenes[0].Translations = new() { ["fr"] = "Cliquez sur le bouton vert pour continuer maintenant.", ["de"] = "Klicken." };
        c.Scenes[1].Translations = new() { ["fr"] = "C'est fait." };
        c.Scenes[0].Description = "A window with a green button.";
        return c;
    }

    [Fact]
    public void Other_languages_and_descriptions_are_spoken_scenes_wait_for_them_and_each_becomes_a_sound_track()
    {
        var c = Multilingual();
        Assert.Empty(c.Validate());
        var voices = new TestVoices();
        var writer = new VideoWriter(voices) { CacheFolder = null };
        using var mp4 = new MemoryStream();
        using var made = writer.WriteComposition(mp4, c, null, new Dictionary<int, string>(), soundOnly: false, null, CancellationToken.None);
        var t = made.Timeline;
        // The French words take five seconds, the English two: the scene lasts for the French.
        Assert.True(t.Lengths[0] >= c.Scenes[0].NarrationStart + 5 + c.Voice.Pause - 0.01, $"scene 1 lasts {t.Lengths[0]:0.00} s");
        // The description is said after the narration, and the scene waits for it too.
        Assert.Equal(c.Scenes[0].NarrationStart + 2 + 0.4, t.DescriptionStart(0), 3);
        Assert.True(t.Lengths[0] >= t.DescriptionStart(0) + 2 + c.Voice.Pause - 0.01);
        Assert.Contains(voices.Said, x => x.Text == "Cliquez sur le bouton vert pour continuer maintenant." && x.Voice == "Voix test");
        Assert.Contains(voices.Said, x => x.Text == "A window with a green button." && x.Voice is null);
        // No voice here speaks German: noted, and no track.
        Assert.Contains("No voice on this computer speaks Deutsch (de)", made.Note);
        Assert.NotNull(made.Extras);
        Assert.Equal(new[] { ("fr", ExtraSoundKind.Language), ("en", ExtraSoundKind.Description) }, made.Extras!.Select(x => (x.Code, x.Kind)));
        Assert.All(made.Extras!, x => Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(x.File), 4, 4)));
        var french = made.Extras![0].Cues!;
        Assert.Equal("Cliquez sur le bouton vert pour continuer maintenant.", french[0].Text);
        Assert.Equal(t.Starts[1] + c.Scenes[1].NarrationStart, french[1].Start, 3);
        Assert.Equal("Français", made.Extras![0].Name);
        // Its files go with it.
        var files = made.Extras!.Select(x => x.File).ToList();
        made.Dispose();
        Assert.All(files, f => Assert.False(File.Exists(f), f));
    }

    [Fact]
    public async Task The_exported_video_holds_every_language_and_the_description_and_writes_their_files()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now, Title = "Lesson" };
        store.Create(session);
        var c = Multilingual();
        c.Canvas.SoundCues = true;
        var watch = Stopwatch.StartNew();
        var result = await new RecordingExporter(store, new VideoWriter(new TestVoices()) { CacheFolder = null })
            .ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Lesson.mp4"), ExportFormat.Mp4, false,
                new VideoOptions { Resolution = "VGA", FramesPerSecond = 15 }, Composition: c));
        _output.WriteLine($"exported in {watch.Elapsed.TotalSeconds:0.0} s; note: {result.Note}");
        var tracks = Mp4Pieces.Read(result.OutputPath);
        var sounds = tracks.Where(x => x.Handler == "soun").ToList();
        Assert.Equal(3, sounds.Count);
        Assert.Equal(Mp4Captions.Language("fra"), sounds[1].Language);
        Assert.Equal(Mp4Captions.Language("eng"), sounds[2].Language);
        double video = tracks.Single(x => x.Handler == "vide").Seconds;
        Assert.All(sounds, s => Assert.InRange(s.Seconds, video - 0.3, video + 0.3));
        Assert.Equal(2, tracks.Count(x => x.Handler == "sbtl"));
        Assert.Contains("No voice on this computer speaks Deutsch", result.Note);

        var stem = Path.Combine(_dir.Path, "Lesson");
        foreach (var file in new[] { ".srt", ".vtt", ".ttml", ".transcript.txt", ".fr.m4a", ".fr.srt", ".fr.vtt", ".described.m4a" })
            Assert.True(File.Exists(stem + file), file);
        Assert.False(File.Exists(stem + ".de.m4a"));
        Assert.Contains("Cliquez sur le bouton vert", File.ReadAllText(stem + ".fr.srt"));
        Assert.Contains("Language: fr", File.ReadAllText(stem + ".fr.vtt"));
        Assert.Contains("[On screen: A window with a green button.]", File.ReadAllText(stem + ".transcript.txt"));
        // The details and the check still read the finished file.
        Assert.Equal(c.Title, Mp4Details.Read(result.OutputPath).Title);
        var frames = (int)Math.Round(video * 15);
        Assert.Null(Mp4Pieces.SyncProblem(result.OutputPath, frames, 15, null));
    }

    [Fact]
    public async Task A_sound_track_added_in_place_to_a_large_file_keeps_the_movie_whole()
    {
        var c = Talk("One short line.");
        var writer = new VideoWriter(new TestVoices()) { CacheFolder = null };
        var path = Path.Combine(_dir.Path, "movie.mp4");
        using (var fs = File.Create(path)) writer.WriteComposition(fs, c, null, new Dictionary<int, string>(), false, null, CancellationToken.None);
        var m4a = Path.Combine(_dir.Path, "sound.m4a");
        using (var fs = File.Create(path + ".wav")) writer.WriteComposition(fs, c, null, new Dictionary<int, string>(), true, null, CancellationToken.None);
        var before = Mp4Pieces.Read(path);
        var pcm = PcmAudio.FromWav(File.ReadAllBytes(path + ".wav"));
        using (var fs = File.Create(m4a)) await VideoWriter.EncodeSoundAsync(fs, pcm.Samples, 1, CancellationToken.None);
        var rewriteUpTo = Mp4Captions.RewriteUpTo;
        try
        {
            foreach (bool inPlace in new[] { false, true })
            {
                var copy = Path.Combine(_dir.Path, $"copy-{inPlace}.mp4");
                File.Copy(path, copy);
                Mp4Captions.RewriteUpTo = inPlace ? 0 : rewriteUpTo;
                Mp4Pieces.AddSound(copy, m4a, "spa", "Español");
                var after = Mp4Pieces.Read(copy);
                Assert.Equal(before.Count + 1, after.Count);
                // The picture's samples are where they were (in place) or moved with the header, and read the same.
                var pictureBefore = before.Single(x => x.Handler == "vide");
                var pictureAfter = after.Single(x => x.Handler == "vide");
                Assert.Equal(pictureBefore.Sizes, pictureAfter.Sizes);
                using var a = File.OpenRead(path);
                using var b = File.OpenRead(copy);
                for (int s = 0; s < pictureBefore.Count; s += Math.Max(1, pictureBefore.Count / 5))
                {
                    var x = new byte[pictureBefore.Sizes[s]];
                    var y = new byte[pictureAfter.Sizes[s]];
                    a.Position = pictureBefore.Offsets[s]; a.ReadExactly(x);
                    b.Position = pictureAfter.Offsets[s]; b.ReadExactly(y);
                    Assert.Equal(x, y);
                }
                var added = after.Last(x => x.Handler == "soun");
                Assert.Equal(Mp4Captions.Language("spa"), added.Language);
                Assert.Equal(pcm.Seconds, added.Seconds, 1);
            }
        }
        finally { Mp4Captions.RewriteUpTo = rewriteUpTo; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_video_that_another_program_reads_for_a_moment_still_gets_its_captions_and_details(bool inPlace)
    {
        var path = Path.Combine(_dir.Path, "held.mp4");
        using (var fs = File.Create(path))
            await VideoWriter.EncodeMp4Async(fs, 160, 120, 15, 15, _ => Task.FromResult(new byte[160 * 120 * 4]), null, null, CancellationToken.None);
        long was = Mp4Captions.RewriteUpTo;
        try
        {
            Mp4Captions.RewriteUpTo = inPlace ? 0 : was;
            foreach (var change in new Action[]
            {
                () => Mp4Captions.Embed(path, Mp4Captions.ParseSrt("1\n00:00:00,000 --> 00:00:00,800\nHello\n"), showByDefault: true),
                () => Mp4Details.Write(path, new Mp4Info { Title = "Held" }),
            })
            {
                var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var letGo = Task.Run(async () => { await Task.Delay(600); await held.DisposeAsync(); });
                change();
                await letGo;
            }
        }
        finally { Mp4Captions.RewriteUpTo = was; }
        Assert.Contains(Mp4Pieces.Read(path), t => t.Handler == "sbtl");
        Assert.Equal("Held", Mp4Details.Read(path).Title);
        Assert.Single(Directory.EnumerateFiles(_dir.Path, "*held*"));
    }

    // ------------------------------------------------------------------ speed and reliability

    [Fact]
    public async Task Emoji_and_caption_looks_add_little_to_drawing_a_frame()
    {
        // Every frame of a still scene with a caption, in each look, drawn in turn so all see the same load.
        var looks = new Dictionary<string, (string Text, CaptionPreset Preset)>
        {
            ["plain box"] = ("Save your work then press and celebrate today.", CaptionPreset.Box),
            ["box with emoji"] = ("Save your work 💾 then press ✅ and celebrate 🎉 today.", CaptionPreset.Box),
            ["outline with emoji"] = ("Save your work 💾 then press ✅ and celebrate 🎉 today.", CaptionPreset.Outline),
            ["shadow with emoji"] = ("Save your work 💾 then press ✅ and celebrate 🎉 today.", CaptionPreset.Shadow),
            ["bold"] = ("Save your work then press and celebrate today.", CaptionPreset.Bold),
        };
        var renderers = looks.ToDictionary(x => x.Key, x =>
        {
            var c = Talk(x.Value.Text);
            c.Canvas.Resolution = "Full HD";
            c.Canvas.CaptionLook = new CaptionLook { Preset = x.Value.Preset };
            return new CompositionRenderer(new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6 }), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        });
        try
        {
            foreach (var r in renderers.Values) await r.RenderAsync(10);
            var ticks = looks.Keys.ToDictionary(k => k, _ => 0L);
            for (int f = 12; f < 72; f++)
                foreach (var (name, r) in renderers)
                {
                    var w = Stopwatch.StartNew();
                    await r.RenderAsync(f);
                    ticks[name] += w.ElapsedTicks;
                }
            double Ms(string name) => ticks[name] * 1000.0 / Stopwatch.Frequency / 60;
            foreach (var name in looks.Keys) _output.WriteLine($"{name}: {Ms(name):0.00} ms a frame, {renderers[name].Reused} of 61 frames reused");
            // A caption stays the same from frame to frame: it is drawn once and the frames after it are copies.
            Assert.All(renderers.Values, r => Assert.True(r.Reused >= 58, $"only {r.Reused} frames reused"));
            foreach (var name in looks.Keys.Skip(1))
                Assert.True(Ms(name) < Ms("plain box") * 3 + 3, $"{name}: {Ms(name):0.00} ms against {Ms("plain box"):0.00} ms");
        }
        finally
        {
            foreach (var r in renderers.Values) r.Dispose();
        }
    }

    [Fact]
    public void A_kept_drawing_gives_a_frame_the_same_key_as_drawing_it_afresh()
    {
        static DrawingGroup Make(double width)
        {
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                dc.DrawRectangle(Brushes.Red, new Pen(Brushes.Blue, 2), new Rect(1, 2, width, 40));
                dc.DrawText(new FormattedText("Hi 👋", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Verdana"), 20, Brushes.Black, 1), new Point(5, 5));
            }
            return g;
        }
        static DrawingGroup Frame(Drawing inside) => new() { Children = { new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 9, 9))), inside } };
        var kept = Make(30);
        kept.Freeze();
        var fresh = DrawingKey.Of(Frame(Make(30)));
        Assert.NotNull(fresh);
        Assert.Equal(fresh, DrawingKey.Of(Frame(kept)));
        Assert.Equal(fresh, DrawingKey.Of(Frame(kept)));               // the second time from what was remembered
        var wider = Make(31);
        wider.Freeze();
        Assert.NotEqual(fresh, DrawingKey.Of(Frame(wider)));
        // The same fingerprint across runs, whichever way it was written.
        long seen = 0;
        Assert.Equal(fresh!.Fingerprint(ref seen), DrawingKey.Of(Frame(kept))!.Fingerprint(ref seen));
    }

    [Fact]
    public void Caption_files_for_a_long_video_are_made_quickly()
    {
        var c = Talk(Enumerable.Range(0, 600).Select(i => $"Step {i}: click the button, then check the result and carry on with the next part.").ToArray());
        c.Canvas.SoundCues = true;
        c.Music = new MusicLayer { Style = "bright" };
        var t = new CompositionTimeline(c, Enumerable.Range(0, 600).ToDictionary(i => i, _ => 5.0));
        var watch = Stopwatch.StartNew();
        var cues = CaptionFiles.Cues(t);
        var srt = CaptionFiles.Srt(cues);
        var vtt = CaptionFiles.WebVtt(cues, c);
        var ttml = CaptionFiles.Ttml(cues, c);
        var transcript = CaptionFiles.Transcript(t);
        var fast = CaptionFiles.TooFast(cues);
        _output.WriteLine($"{cues.Count} cues as four files in {watch.ElapsedMilliseconds} ms");
        Assert.True(cues.Count >= 600);
        Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
        Assert.True(srt.Length > 0 && vtt.Length > 0 && ttml.Length > 0 && transcript.Length > 0 && fast.Count == 0);
    }
}
