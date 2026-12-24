using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Faults found by reading the code again, each checked: timing over silent scenes, clips that stop where they are cut,
/// scenes that keep their numbers when moved, hidden areas in thumbnails, files left from an earlier render, and more.
/// </summary>
public sealed class ReviewFixesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    public ReviewFixesTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    private static VideoComposition Small(params Scene[] scenes) => new()
    {
        Title = "Fixes",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false },
        Scenes = scenes.ToList(),
    };

    private static Scene Card(string title, double seconds = 1, string? narration = null, string? chapter = null) =>
        new() { Kind = SceneKind.Card, Title = title, Seconds = seconds, Narration = narration, Chapter = chapter };

    private static PcmAudio Tone(double seconds)
    {
        int rate = 22050, n = (int)(rate * seconds);
        var s = new short[n];
        for (int i = 0; i < n; i++) s[i] = (short)(6000 * Math.Sin(2 * Math.PI * 330 * i / rate));
        return new PcmAudio(rate, s);
    }

    private static double Loudness(SoundSamples samples, int channels, double from, double to)
    {
        int rate = SoundTrack.SampleRate;
        int a = (int)(from * rate) * channels, b = Math.Min(samples.Length, (int)(to * rate) * channels);
        double sum = 0;
        for (int k = a; k < b; k++) sum += (double)samples[k] * samples[k];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    private sealed class ToneNarrator : INarrator
    {
        public bool IsAvailable => true;
        IReadOnlyList<string> INarrator.Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct) => Task.FromResult<PcmAudio?>(Tone(1));
    }

    // ------------------------------------------------------------------ timing

    [Fact]
    public void A_voice_carried_over_a_silent_scene_still_finishes_before_the_next_voice()
    {
        var c = Small(Card("One", narration: "The first words go on a while."), Card("Two"), Card("Three", narration: "Then these."));
        c.Scenes[0].VoiceCarry = 3;
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6, [2] = 2 });
        double firstEnds = t.Starts[0] + t.VoiceStart(0) + 6 + c.Voice.Pause;
        Assert.Equal(firstEnds, t.Starts[2] + t.VoiceStart(2), 6);   // not sooner (over the first) and no pause added twice
    }

    [Fact]
    public void A_voice_that_starts_early_after_a_silent_scene_is_not_heard_before_the_video_starts()
    {
        var c = Small(Card("Quiet"), Card("Talk", narration: "Hello there."));
        c.Scenes[1].VoiceEarly = 2;
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2 });
        Assert.Equal(-2, t.VoiceStart(1), 6);
        Assert.True(t.Lengths[0] >= 2);                                // the quiet scene waits for it
        Assert.True(t.Starts[1] + t.VoiceStart(1) >= 0);
    }

    [Fact]
    public void A_hook_with_its_words_stops_them_at_its_cut_and_leaves_out_its_later_sounds()
    {
        var c = Small(Card("Intro", 2), Card("Main", 1, "These words take six seconds to say in full."));
        c.Voice.Effects = false;
        c.Scenes[1].Sounds.Add(new SceneSound { Effect = "ding", At = 4.5 });
        c.ColdOpen = new ColdOpen { Scene = 2, Seconds = 3, Narration = true };
        var made = Restructure.Apply(c);
        Assert.Equal(3, made.Scenes.Count);
        var t = new CompositionTimeline(made, new Dictionary<int, double> { [0] = 6, [2] = 6 });
        Assert.Equal(3, t.Lengths[0], 6);
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio> { [0] = Tone(6), [2] = Tone(6) }, null, stems: true);
        double during = Loudness(mix.Voice!, 1, 1, 2.5), after = Loudness(mix.Voice!, 1, 3.3, 4.9);
        _output.WriteLine($"voice: {during:0} in the hook, {after:0} in the intro after it");
        Assert.True(during > 1000);
        Assert.True(after < 20);                                       // the hook's words do not run on into the intro
        // The ding 4.5 s into the scene belongs to the scene, not to its 3-second clip (it would land in the intro).
        double hookDing = Loudness(mix.Effects!, mix.Channels, 4.4, 4.9);
        double sceneDing = Loudness(mix.Effects!, mix.Channels, t.Starts[2] + 4.4, t.Starts[2] + 4.9);
        _output.WriteLine($"ding: {hookDing:0} where the hook's would be, {sceneDing:0} in the scene");
        Assert.True(sceneDing > 100);
        Assert.True(hookDing < sceneDing / 10);
    }

    [Fact]
    public void A_blur_hides_its_area_from_the_first_frame_to_the_last()
    {
        var blur = new Overlay { Type = OverlayType.Blur, X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 };
        var text = new Overlay { Type = OverlayType.Text, Text = "Hi" };
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Secret", Seconds = 3, Overlays = { blur, text } });
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        Assert.Equal(1, t.OverlayOpacity(0, blur, 0));
        Assert.Equal(1, t.OverlayOpacity(0, blur, t.Lengths[0]));
        Assert.Equal(0, t.OverlayOpacity(0, text, 0));                 // other overlays still fade in
    }

    [Fact]
    public async Task A_text_stands_where_it_is_put_on_a_screenshot_and_on_any_other_scene()
    {
        string shot = Path.Combine(_dir.Path, "shot.png");
        using (var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new PixelRect(0, 0, 1600, 900)))
        using (var file = File.Create(shot))
            new WicPngEncoder().EncodePng(frame, file);
        var onScreen = new Overlay { Type = OverlayType.Text, Text = "Here", X = 400, Y = 675 };
        var c = Small(
            new Scene { Kind = SceneKind.Image, Image = shot, Seconds = 3, Overlays = { onScreen } },
            new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3, Overlays = { new Overlay { Type = OverlayType.Text, Text = "Here", X = 0.75, Y = 0.8 } } },
            new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3, Overlays = { new Overlay { Type = OverlayType.Text, Text = "Here", X = 1, Y = 1 } } },
            new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3, Overlays = { new Overlay { Type = OverlayType.Text, Text = "Here", X = 1500, Y = 700 } } },
            new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3, Overlays = { new Overlay { Type = OverlayType.Text, Text = "Here", Place = TextPlace.Center } } });
        c.Canvas.Padding = 0;
        c.Canvas.TransitionSeconds = 0.1;
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        using var renderer = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true };
        async Task<Point> Middle(int scene)
        {
            await renderer.RenderAsync((int)((t.Starts[scene] + 1.5) * c.Canvas.Fps));
            var words = SafeAreaCheck.Texts(renderer.LastDrawing!).Single(x => x.Text == "Here").Box;
            return new Point(words.X + words.Width / 2, words.Y + words.Height / 2);
        }
        // A quarter of the way across the screenshot and three quarters down it; the screen fills the frame here.
        Assert.InRange((await Middle(0)).X, 300, 340);
        Assert.InRange((await Middle(0)).Y, 520, 560);
        Assert.InRange((await Middle(1)).X, 940, 980);
        Assert.InRange((await Middle(1)).Y, 560, 592);
        // In the corner it stays whole.
        var corner = await Middle(2);
        Assert.InRange(corner.X, 1150, 1250);
        Assert.InRange(corner.Y, 660, 700);
        // Pixels mean nothing without a screenshot: it stays at the top, as before, and the check says so.
        Assert.InRange((await Middle(3)).Y, 30, 110);
        Assert.InRange((await Middle(3)).X, 620, 660);
        Assert.InRange((await Middle(4)).Y, 330, 390);
        var note = Assert.Single(ContentChecks.Overlays(c));
        Assert.Equal(3, note.Scene);
        Assert.Contains("shares of the frame", note.Text);

        // A mark for a screenshot in a scene that has none never shows: it is said.
        c.Scenes[1].Overlays.Add(new Overlay { Type = OverlayType.Box, X = 10, Y = 10, Width = 50, Height = 50 });
        c.Scenes[0].Overlays.Add(new Overlay { Type = OverlayType.Box, X = 10, Y = 10, Width = 50, Height = 50 });
        Assert.Contains(ContentChecks.Overlays(c), n => n.Scene == 1 && n.Text.Contains("a box overlay marks a place on a screenshot"));
        Assert.DoesNotContain(ContentChecks.Overlays(c), n => n.Scene == 0);
    }

    [Fact]
    public void Words_that_something_waits_for_and_nobody_says_are_named()
    {
        static Overlay Waits(string word, int which = 1, double? seconds = null) =>
            new() { Type = OverlayType.Text, Text = "Now", At = new Moment { Word = word, Occurrence = which, Seconds = seconds } };
        var c = Small(
            new Scene
            {
                Kind = SceneKind.Card, Title = "Saving", Narration = "Save your work. Then save it again.",
                Overlays = { Waits("save", 2), Waits("your work"), Waits("save", 3), Waits("safe"), Waits("safe"), Waits("stop", seconds: 1) },
                WordTimes = new() { new() { Word = "work", At = 0.6 }, new() { Word = "works", At = 0.9 }, new() { Word = "then", Occurrence = 2, At = 1.4 } },
            },
            new Scene { Kind = SceneKind.Card, Title = "Quiet", Seconds = 3, Overlays = { Waits("save") } },
            new Scene { Kind = SceneKind.Card, Title = "Plain", Seconds = 3, Narration = "Nothing waits here." });
        var notes = ContentChecks.Unsaid(new CompositionTimeline(c, Pacing.EstimatedNarration(c)));
        Assert.Equal(5, notes.Count);
        Assert.Equal(new int?[] { 0, 0, 0, 0, 1 }, notes.Select(n => n.Scene));
        Assert.Contains(notes, n => n.Text.StartsWith("Scene 1: something waits for \"save\" number 3, but the narration says it only 2 times:", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.Text.StartsWith("Scene 1: something waits for \"safe\", but the narration does not say it:", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.Text.StartsWith("Scene 1: \"wordTimes\" has a time for \"works\", but the narration does not say it:", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.Text.StartsWith("Scene 1: \"wordTimes\" has a time for \"then\" number 2, but the narration says it only once:", StringComparison.Ordinal));
        Assert.StartsWith("Scene 2: something waits for \"save\", but the scene has no narration:", notes[4].Text);
    }

    // ------------------------------------------------------------------ moved and copied scenes

    [Fact]
    public void Scenes_moved_by_a_hook_keep_their_numbers_through_a_copy_and_the_card_times_follow_them()
    {
        var c = Small(Card("Intro", 2), Card("Main", 4));
        c.ColdOpen = new ColdOpen { Scene = 2, Seconds = 3 };
        c.Cards = new List<CardCue> { new() { Scene = 2, At = 1, Text = "Part 2" } };
        var made = Restructure.Apply(c);
        var copy = DeliveryPresets.Copy(made);
        for (int i = 0; i < made.Scenes.Count; i++)
        {
            Assert.Equal(made.Scenes[i].Number, copy.Scenes[i].Number);
            Assert.Equal(made.Scenes[i].CutAt, copy.Scenes[i].CutAt);
            Assert.Equal(made.Scenes[i].ActionFrom, copy.Scenes[i].ActionFrom);
            Assert.Equal(made.Scenes[i].NoRecording, copy.Scenes[i].NoRecording);
            Assert.Equal(made.Scenes[i].Label, copy.Scenes[i].Label);
        }
        var t = new CompositionTimeline(made, new Dictionary<int, double>());
        int main = made.Scenes.FindIndex(s => s.Number == 2 && s.CutAt is null);
        Assert.Equal(2, main);
        var card = Assert.Single(PublishSheet.CardTimes(c, t));
        Assert.Equal(t.Starts[main] + 1, card.At, 6);                  // the scene, not the hook's clip of it
    }

    [Fact]
    public void Cards_made_by_code_never_take_a_recording_and_clips_have_no_split_voices()
    {
        var c = Small(Card("Start", 2, "Welcome.", "Start"), Card("Middle", 2, "The middle part.", "Middle"), Card("End", 2, "The end.", "End"));
        c.Scenes[1].VoiceEarly = 1;
        c.Scenes[1].VoiceCarry = 1;
        c.Recap = new RecapCard();
        var made = Restructure.Apply(c);
        Assert.Contains(made.Scenes, s => s.Title == "What you learned" && s.NoRecording);

        var teaser = Teaser.Cut(c);
        Assert.True(teaser.Scenes[0].NoRecording);
        Assert.True(teaser.Scenes[^1].NoRecording);
        Assert.All(teaser.Scenes, s => { Assert.Null(s.VoiceEarly); Assert.Null(s.VoiceCarry); });
        Assert.Empty(teaser.Validate());
    }

    [Fact]
    public void A_short_keeps_each_scenes_number_and_its_closing_card_takes_no_recording()
    {
        var c = Small(Card("One", 2, "One."), Card("Two", 2, "Two."), Card("Three", 2, "Three."));
        c.Scenes[1].VoiceEarly = 1;
        var s = Shorts.Cut(c, new ShortCut { FirstScene = 2, LastScene = 3 }, out _);
        Assert.Equal(new int?[] { 2, 3 }, s.Scenes.Where(x => !x.NoRecording).Select(x => x.Number).ToArray());
        Assert.True(s.Scenes[^1].NoRecording);                         // the closing card
        Assert.Null(s.Scenes[0].VoiceEarly);                           // nothing before it to start over
        Assert.Empty(s.Validate());
    }

    [Fact]
    public void A_short_cut_by_time_uses_the_times_the_viewer_sees_after_a_hook()
    {
        var c = Small(Card("One", 4), Card("Two", 4), Card("Three", 4));
        c.ColdOpen = new ColdOpen { Scene = 3, Seconds = 3 };
        var made = Restructure.Apply(c);
        var t = new CompositionTimeline(made, new Dictionary<int, double>());
        int two = made.Scenes.FindIndex(s => s.Number == 2 && s.CutAt is null);
        double mid = t.Starts[two] + t.Lengths[two] / 2;
        // Without the hook, this time falls in another scene: the old way would cut the wrong one.
        var plain = new CompositionTimeline(c, new Dictionary<int, double>());
        Assert.NotEqual(1, Enumerable.Range(0, 3).Last(i => plain.Starts[i] <= mid));
        var s = Shorts.Cut(c, new ShortCut { From = mid - 1, To = mid + 1 }, out _);
        Assert.Equal(new int?[] { 2 }, s.Scenes.Where(x => !x.NoRecording).Select(x => x.Number).ToArray());
    }

    [Fact]
    public void Empty_entries_in_the_videos_lists_are_dropped_rather_than_failing_the_checks()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "T", "tags": [null, "a"], "credits": [null],
              "links": [null, { "text": null, "url": null }], "cards": [null], "thumbnails": [null],
              "speakers": [null, { "name": null }], "languages": [null, { "code": null }],
              "scenes": [ { "kind": "card", "title": "One" } ] }
            """);
        var problems = c.Validate().ToList();
        _output.WriteLine(string.Join("\n", problems));
        Assert.Equal(new[] { "a" }, c.Tags);
        Assert.Empty(c.Credits!);
        Assert.Single(c.Links!);
        Assert.Empty(c.Cards!);
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        Assert.NotNull(PublishSheet.Description(c, t));
    }

    // ------------------------------------------------------------------ drawing

    [Fact]
    public void A_thumbnail_hides_what_the_video_blurs()
    {
        const int w = 280, h = 140;
        var stripes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte v = (byte)(x % 2 == 0 ? 0 : 255);
                int i = (y * w + x) * 4;
                stripes[i] = stripes[i + 1] = stripes[i + 2] = v;
                stripes[i + 3] = 255;
            }
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, stripes, w * 4);
        picture.Freeze();
        var hidden = ThumbnailMaker.Hidden(picture, new[] { new Rect(0, 0, w / 2, h) });
        var px = new byte[w * h * 4];
        new FormatConvertedBitmap(hidden, PixelFormats.Bgra32, null, 0).CopyPixels(px, w * 4, 0);
        int Edges(int x0, int x1)
        {
            int n = 0;
            for (int y = 0; y < h; y++)
                for (int x = x0 + 1; x < x1; x++)
                    if (Math.Abs(px[(y * w + x) * 4] - px[(y * w + x - 1) * 4]) > 128) n++;
            return n;
        }
        int blurred = Edges(0, w / 2), open = Edges(w / 2, w);
        _output.WriteLine($"sharp edges: {blurred} in the hidden half, {open} in the other");
        Assert.True(open > 10000);
        Assert.True(blurred < open / 8);
    }

    [Fact]
    public void Lines_between_small_boxes_meet_them_without_failing()
    {
        var box = new Rect(10, 20, 40, 10);                             // shorter than the 8-pixel margins on each edge
        Assert.Equal(25, CompositionRenderer.EdgeInside(0, box));
        Assert.Equal(25, CompositionRenderer.EdgeInside(99, box));
        var tall = new Rect(10, 20, 40, 100);
        Assert.Equal(28, CompositionRenderer.EdgeInside(0, tall));
        Assert.Equal(60, CompositionRenderer.EdgeInside(60, tall));
        Assert.Equal(112, CompositionRenderer.EdgeInside(500, tall));
    }

    [Fact]
    public void A_caption_stays_on_the_frame_when_a_presenter_leaves_room_on_neither_side()
    {
        var c = Small(Card("One"));
        c.Canvas.Captions = true;
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var (left, right) = r.CaptionAcross((200, 1080), top: false);  // across most of a 1280-wide frame
        _output.WriteLine($"caption room {left:0}–{right:0}");
        Assert.True(left >= 0 && right <= 1280 && right - left > 1280 * 0.5);
        var (l2, r2) = r.CaptionAcross((900, 1100), top: false);       // on the right: the caption goes left of it
        Assert.True(r2 <= 900 && l2 >= 0);
        Assert.Equal(1280 - 300, r.Fit(1200, 300));
        Assert.Equal(0, r.Fit(-40, 300));
        Assert.Equal(0, r.Fit(10, 2000));
    }

    [Fact]
    public void Enlarged_screenshots_keep_to_a_memory_budget()
    {
        var c = Small(Card("One"));
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        r.EnlargedBudget = 4L * 1024 * 1024;                            // 4 MB: a 200 × 150 picture (120 KB) at most 5 times as big
        BitmapSource Picture()
        {
            var b = BitmapSource.Create(200, 150, 96, 96, PixelFormats.Bgra32, null, new byte[200 * 150 * 4], 800);
            b.Freeze();
            return b;
        }
        var big = r.Enlarged(Picture(), 9);
        Assert.Equal(1000, big.PixelWidth);
        for (int i = 0; i < 6; i++) r.Enlarged(Picture(), 5);
        var (count, bytes) = r.EnlargedKept;
        _output.WriteLine($"{count} copies kept, {bytes / 1024} KB");
        Assert.True(count <= 3);
        Assert.True(bytes <= 2 * r.EnlargedBudget);
        var plain = Picture();
        Assert.Same(plain, r.Enlarged(plain, 1));                       // no enlarging asked: the picture itself
    }

    // ------------------------------------------------------------------ rendering and files

    private static VideoComposition Tiny(bool terms) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "title": "Files",
          "canvas": { "resolution": "VGA", "fps": 15 },
          {{(terms ? "\"terms\": [ { \"term\": \"class\", \"meaning\": \"a kind of object\" } ]," : "")}}
          "scenes": [ { "kind": "card", "title": "One", "narration": "A class is a plan.", "seconds": 1 } ] }
        """);

    [Fact]
    public async Task Files_left_by_an_earlier_render_are_replaced_only_with_leave_and_those_not_made_again_go()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()));
        var output = Path.Combine(_dir.Path, "Lesson.mp4");
        var first = await studio.RenderVideoAsync(Tiny(terms: true), output, overwrite: false);
        var glossary = Path.Combine(_dir.Path, "Lesson.glossary.txt");
        Assert.True(File.Exists(glossary));
        Assert.Contains(first.Files!, f => f.EndsWith("Lesson.glossary.txt", StringComparison.OrdinalIgnoreCase));

        // The video is gone but its captions are not: they are not written over without leave.
        File.Delete(output);
        var refused = await Assert.ThrowsAsync<ExportException>(() => studio.RenderVideoAsync(Tiny(terms: false), output, overwrite: false));
        Assert.Equal(ExportError.DestinationExists, refused.Error);
        Assert.False(File.Exists(output));

        // With leave: made again without key terms, the old glossary goes, and the answer lists only what was made.
        var second = await studio.RenderVideoAsync(Tiny(terms: false), output, overwrite: true);
        Assert.False(File.Exists(glossary));
        Assert.DoesNotContain(second.Files!, f => f.EndsWith(".glossary.txt", StringComparison.OrdinalIgnoreCase));
        Assert.All(second.Files!, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task The_composition_a_video_is_made_from_is_never_written_over()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()));
        var source = Path.Combine(_dir.Path, "Lesson.video.json");
        var mine = Tiny(terms: false).ToJson().Replace("\"Files\"", "\"Files\"   ");   // the user's own spacing
        File.WriteAllText(source, mine);
        var result = await studio.RenderVideoAsync(VideoComposition.FromJson(mine), Path.Combine(_dir.Path, "Lesson.mp4"), overwrite: false, source: source);
        Assert.Equal(mine, File.ReadAllText(source));
        Assert.DoesNotContain(result.Files!, f => f.EndsWith(".video.json", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Lesson.srt")));
    }

    [Fact]
    public async Task A_render_stops_soon_after_it_is_cancelled()
    {
        var studio = new VideoStudio(new VideoWriter());
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "Long",
              "canvas": { "resolution": "HD", "fps": 30 },
              "scenes": [ { "kind": "card", "title": "One", "seconds": 60 }, { "kind": "card", "title": "Two", "seconds": 60 } ] }
            """);
        using var stop = new CancellationTokenSource();
        var watch = new Stopwatch();
        var progress = new Progress<int>(p => { if (p >= 2 && !stop.IsCancellationRequested) { watch.Start(); stop.Cancel(); } });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            studio.RenderVideoAsync(c, Path.Combine(_dir.Path, "Long.mp4"), overwrite: false, progress, stop.Token));
        _output.WriteLine($"stopped {watch.ElapsedMilliseconds} ms after the cancel");
        Assert.True(stop.IsCancellationRequested);
        Assert.True(watch.ElapsedMilliseconds < 5000);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Long.mp4")));
    }

    // ------------------------------------------------------------------ words

    [Fact]
    public void The_closing_cards_of_the_templates_say_plainly_what_to_do_next()
    {
        Assert.Equal("Now try it yourself", VideoTemplates.BuiltIn.Single(t => t.Id == "classroom").Outro?.Title);
        Assert.Equal("You are ready", VideoTemplates.BuiltIn.Single(t => t.Id == "studio-light").Outro?.Title);
        Assert.DoesNotContain(VideoTemplates.BuiltIn, t => t.Outro?.Title is "Practice makes perfect" or "You're all set");
    }
}
