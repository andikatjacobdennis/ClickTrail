using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>For viewers who see, hear or read differently: a signer beside the picture, easy captions, a high-contrast copy and a slower voice.</summary>
public sealed class AccessTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>Speaks half a second for every word, so slower speech can be told from the usual.</summary>
    private sealed class ToneNarrator : INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => Task.FromResult<PcmAudio?>(Tone(text.Split(' ').Length * 0.5));
    }

    private static PcmAudio Tone(double seconds)
    {
        var samples = new short[(int)(22050 * seconds)];
        for (int i = 0; i < samples.Length; i++) samples[i] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / 22050));
        return new PcmAudio(22050, samples);
    }

    private static VideoStudio Studio() => new(new VideoWriter(new ToneNarrator()) { CacheFolder = null });

    private static CompositionRenderer Renderer(VideoComposition c) =>
        new(new CompositionTimeline(c, Pacing.EstimatedNarration(c)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());

    private static VideoComposition Read(string canvas, string scenes, string more = "") => VideoComposition.FromJson(
        $$"""{ "schema": "clicktrail.video.v1", "title": "Boxing", {{more}} "canvas": { {{canvas}} }, "scenes": [ {{scenes}} ] }""");

    // ------------------------------------------------------------------------------------------------ the signer

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 720)]
    [InlineData(640, 480)]
    [InlineData(1080, 1080)]
    [InlineData(1080, 1350)]
    public void The_signer_and_the_picture_never_overlap(int width, int height)
    {
        foreach (var side in new[] { SignerSide.Left, SignerSide.Right })
            foreach (double size in new[] { 0.15, 0.24, 0.35 })
                foreach (double shape in new[] { 16 / 9.0, 4 / 3.0, 1, 9 / 16.0 })
                {
                    var (picture, signer) = new SignerLayer { Side = side, Size = size }.Layout(width, height, shape);
                    Assert.True(picture.Right <= signer.X || signer.Right <= picture.X || picture.Bottom <= signer.Y || signer.Bottom <= picture.Y, $"{picture} and {signer}");
                    foreach (var cell in new[] { picture, signer })
                        Assert.True(cell.X >= 0 && cell.Y >= 0 && cell.Right <= width && cell.Bottom <= height && cell.Width > 0 && cell.Height > 0, cell.ToString());
                    // The picture keeps the video's shape, and is still most of the frame; the hands are never cut away.
                    Assert.InRange(picture.Width / (double)picture.Height, width / (double)height * 0.99, width / (double)height * 1.01);
                    Assert.True(picture.Width >= width * 0.55, picture.ToString());
                    Assert.True(signer.Width >= signer.Height * Math.Min(1, shape) * 0.98, $"{signer} for a clip of {shape:0.00}");
                    Assert.Equal(0, picture.Width % 2 + picture.Height % 2);
                }
    }

    [Fact]
    public void In_a_vertical_video_the_signer_stands_over_the_part_of_the_picture_that_is_kept_empty()
    {
        var (picture, signer) = new SignerLayer().Layout(1080, 1920, 16 / 9.0);
        Assert.True(signer.Y >= 1920 * SafeAreas.VerticalTop, "below what a video site covers at the top");
        Assert.True(signer.Bottom <= picture.Y + picture.Height * SafeAreas.VerticalTop, "above the picture's own text");
        // The picture's words still end where a site's own text begins.
        Assert.InRange(picture.Y + picture.Height * SafeAreas.VerticalBottom, 1920 * SafeAreas.VerticalBottom - 2, 1920 * SafeAreas.VerticalBottom + 2);
        Assert.InRange(signer.X + signer.Width / 2, 538, 542);
    }

    private async Task<string> Clip(string colour, double seconds, string name)
    {
        var path = Path.Combine(_dir.Path, name);
        await Studio().RenderVideoAsync(Read($"\"resolution\": \"VGA\", \"fps\": 15, \"progressBar\": false, \"background\": \"{colour}\", \"background2\": null",
            $$"""{ "kind": "card", "title": "Signing", "seconds": {{seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "animation": "typewriter" }"""), path, overwrite: true);
        return path;
    }

    private static (int R, int G, int B) At(byte[] pixels, int width, int x, int y) => (pixels[(y * width + x) * 4 + 2], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4]);

    [Fact]
    public async Task A_signers_clip_is_drawn_beside_a_smaller_picture()
    {
        var clip = (await Clip("#C01010", 2, "signer.mp4")).Replace("\\", "/");
        var c = Read("\"resolution\": \"VGA\", \"fps\": 15, \"background\": \"#1E293B\", \"background2\": null, \"cornerRadius\": 12, \"progressBar\": false",
            """{ "kind": "card", "title": "A box", "seconds": 4 }""", $$""" "signer": { "clip": "{{clip}}", "start": 0.5 }, """);
        Assert.Empty(c.Validate());
        var (picture, signer) = c.Signer!.Layout(640, 480, 640 / 480.0);
        using var renderer = Renderer(c);
        renderer.KeepDrawing = true;
        var pixels = await renderer.RenderAsync(20);
        Assert.Equal(640 * 480 * 4, pixels.Length);
        Assert.Equal((640, 480), (renderer.Width, renderer.Height));
        var red = At(pixels, 640, signer.X + 8, signer.Y + signer.Height / 2);
        Assert.True(red.R > 150 && red.G < 60, $"the signer's clip is red, not {red}");
        var paper = At(pixels, 640, picture.X + 14, picture.Y + picture.Height / 2);
        Assert.True(paper.B > paper.R && paper.R is > 20 and < 40, $"the picture's own background, not {paper}");
        // Round them the frame is darker, and the picture's corner is rounded off.
        var round = At(pixels, 640, 2, 2);
        Assert.True(round.B < paper.B, $"{round} round the picture");
        Assert.Equal(round, At(pixels, 640, picture.X, picture.Y));
        // The words are measured where they really are, for the checks.
        var words = SafeAreaCheck.Texts(renderer.LastDrawing!).Single(t => t.Text == "A box");
        Assert.InRange(words.Box.X + words.Box.Width / 2, picture.X + picture.Width / 2.0 - 3, picture.X + picture.Width / 2.0 + 3);
        // Before its start, and after its end, its place is empty.
        Assert.Equal(round, At(await renderer.RenderAsync(3), 640, signer.X + 8, signer.Y + signer.Height / 2));
        Assert.Equal(round, At(await renderer.RenderAsync(55), 640, signer.X + 8, signer.Y + signer.Height / 2));
        // A frame has the same name described as drawn; the still picture's frames differ only by the clip's pictures.
        foreach (int f in new[] { 3, 20, 21, 55 })
        {
            var (described, drawn) = await renderer.BothAsync(f);
            Assert.Equal(described, drawn);
        }
        Assert.NotEqual(await renderer.DescribeAsync(20), await renderer.DescribeAsync(23));
        Assert.Equal(await renderer.DescribeAsync(55), await renderer.DescribeAsync(56));
    }

    [Fact]
    public async Task Each_scene_may_have_a_signers_clip_of_its_own()
    {
        string red = (await Clip("#C01010", 2, "one.mp4")).Replace("\\", "/"), green = (await Clip("#10A010", 1, "two.mp4")).Replace("\\", "/");
        var c = Read("\"resolution\": \"VGA\", \"fps\": 15, \"background\": \"#1E293B\"",
            $$"""{ "kind": "card", "title": "One", "seconds": 2, "signer": "{{red}}" }, { "kind": "card", "title": "Two", "seconds": 3, "transition": "cut", "signer": "{{green}}" }, { "kind": "card", "title": "Three", "seconds": 1, "transition": "cut" }""");
        Assert.Empty(c.Validate());
        Assert.Equal(2, CompositionFiles.Of(c).Count(f => f.What == "the signer's clip"));
        var (_, signer) = SignerLayer.Of(c)!.Layout(640, 480, 640 / 480.0);
        using var renderer = Renderer(c);
        var first = At(await renderer.RenderAsync(15), 640, signer.X + 8, signer.Y + 30);
        var second = At(await renderer.RenderAsync(30), 640, signer.X + 8, signer.Y + 30);
        // Its last picture stays until its scene ends.
        var held = At(await renderer.RenderAsync(72), 640, signer.X + 8, signer.Y + 30);
        var none = At(await renderer.RenderAsync(80), 640, signer.X + 8, signer.Y + 30);
        Assert.True(first.R > 150 && first.G < 60, $"{first}");
        Assert.True(second.G > 120 && second.R < 60, $"{second}");
        Assert.Equal(second, held);
        Assert.True(none.R < 40 && none.G < 40, $"{none}");
        // A clip longer than its scene, and one that stops long before the video does, are said.
        c.Scenes[1].Seconds = 0.6;
        c.Scenes[1].Signer = c.Scenes[0].Signer;
        var output = Path.Combine(_dir.Path, "signed.mp4");
        var result = await Studio().RenderVideoAsync(c, output, overwrite: false);
        Assert.Contains("the signer's clip lasts 2.", result.Note);
        Assert.Contains("so its end is not seen", result.Note);
    }

    // ------------------------------------------------------------------------------------------------ captions

    private static IEnumerable<GlyphRunDrawing> Runs(Drawing d) => d switch
    {
        GlyphRunDrawing g => new[] { g },
        DrawingGroup group => group.Children.SelectMany(Runs),
        _ => Array.Empty<GlyphRunDrawing>(),
    };

    [Fact]
    public async Task Easy_captions_are_spaced_out_in_a_clear_font_and_never_in_capitals()
    {
        var c = Read("\"resolution\": \"HD\", \"fps\": 15, \"captions\": true, \"captionWords\": true, \"easyCaptions\": true, \"captionLook\": { \"preset\": \"bold\" }",
            """{ "kind": "card", "title": "A box", "seconds": 5, "narration": "A number can live on the stack or inside a small box that is kept on the heap" }""");
        using var renderer = Renderer(c);
        renderer.KeepDrawing = true;
        await renderer.RenderAsync(15);
        var runs = Runs(renderer.LastDrawing!).Where(g => g.GlyphRun.GlyphTypeface.FamilyNames.Values.Contains("Verdana")).ToList();
        Assert.InRange(runs.Count, 1, 2);
        string text = string.Join(" ", runs.Select(r => new string(r.GlyphRun.Characters.ToArray())));
        Assert.StartsWith("A number can live", text);
        foreach (var run in runs.Select(r => r.GlyphRun))
            for (int i = 0; i < run.GlyphIndices.Count; i++)
                Assert.True(run.AdvanceWidths[i] > run.GlyphTypeface.AdvanceWidths[run.GlyphIndices[i]] * run.FontRenderingEmSize * 1.02, $"letter {i} of \"{text}\" has room after it");
        // Two lines of about the same length, on a box that hides what is behind it.
        if (runs.Count == 2) Assert.InRange(runs[0].GlyphRun.AdvanceWidths.Sum() / runs[1].GlyphRun.AdvanceWidths.Sum(), 0.6, 1.7);

        // Letters that join are not pulled apart: the usual drawing writes them.
        foreach (var words in new[] { "مرحبا بالعالم", "नमस्ते दुनिया", "well done 🎉 all" })
        {
            var other = Read("\"resolution\": \"HD\", \"fps\": 15, \"captions\": true, \"easyCaptions\": true", $$"""{ "kind": "card", "title": "A box", "seconds": 5, "narration": "{{words}}" }""");
            using var second = Renderer(other);
            second.KeepDrawing = true;
            await second.RenderAsync(15);
            Assert.True(Runs(second.LastDrawing!).Count() > 1, words);
        }
    }

    // ------------------------------------------------------------------------------------------------ copies

    [Fact]
    public void A_high_contrast_copy_has_a_plain_background_and_colours_that_stand_out()
    {
        var c = Read("\"fps\": 15, \"backdrop\": \"mesh\", \"captions\": true, \"background\": \"#1E293B\"", """{ "kind": "card", "title": "A box", "look": { "preset": "warm" } }""",
            """ "brand": { "accent": "#7C3AED" }, "look": { "grain": 0.3 }, """);
        var made = DeliveryPresets.Apply(c, DeliveryPresets.Find("high-contrast")!);
        Assert.Equal(("#000000", null, Backdrop.Gradient), (made.Canvas.Background, made.Canvas.Background2, made.Canvas.Backdrop));
        Assert.True(FigureInks.Contrast(made.Brand.Accent, "#000000") >= 7, made.Brand.Accent);
        Assert.True(made.Look!.Contrast > 0.5 && made.Look.Grain == 0);
        Assert.Null(made.Scenes[0].Look);
        Assert.Equal((CaptionPreset.Box, "#FFFFFF", "#000000"), (made.Canvas.CaptionLook!.Preset, made.Canvas.CaptionLook.Color, made.Canvas.CaptionLook.Background));
        Assert.Empty(made.Validate());
        // The size and the original are as they were, and the plain background is still plain when it is saved and read.
        Assert.Equal(c.Size, made.Size);
        Assert.Equal(("#1E293B", "#7C3AED"), (c.Canvas.Background, c.Brand.Accent));
        Assert.Null(VideoComposition.FromJson(made.ToJson()).Canvas.Background2);

        var light = DeliveryPresets.Apply(Read("\"background\": \"#FBF7EE\"", """{ "kind": "card", "title": "A box" }"""), DeliveryPresets.Find("high-contrast")!);
        Assert.Equal("#FFFFFF", light.Canvas.Background);
        Assert.True(FigureInks.Contrast(light.Brand.Accent, "#FFFFFF") >= 7, light.Brand.Accent);
    }

    [Fact]
    public void A_light_background_given_alone_stays_light()
    {
        var light = Read("\"background\": \"#FFFFFF\"", """{ "kind": "card", "title": "A box" }""");
        Assert.True(FigureInks.Contrast(light.Canvas.Background2!, "#000000") > 15, light.Canvas.Background2);
        Assert.Equal("#0F172A", Read("\"background\": \"#101418\"", """{ "kind": "card", "title": "A box" }""").Canvas.Background2);
        Assert.Null(Read("\"background\": \"#FFFFFF\", \"background2\": null", """{ "kind": "card", "title": "A box" }""").Canvas.Background2);
        Assert.Equal("#0F172A", Read("\"fps\": 15", """{ "kind": "card", "title": "A box" }""").Canvas.Background2);
    }

    [Fact]
    public void Several_versions_can_be_asked_for_at_once()
    {
        Assert.Equal(new[] { "square", "high-contrast" }, DeliveryPresets.Several("square + High contrast")!.Select(p => p.Id));
        Assert.Null(DeliveryPresets.Several("square+loud"));
        Assert.Null(DeliveryPresets.Several(""));
        Assert.Equal("square-high-contrast", DeliveryPresets.FileTag("square+high-contrast"));
        var c = Read("\"fps\": 15", """{ "kind": "card", "title": "A box" }""", """ "copies": ["slower", "loud", "square+slower", "Slower voice"], "voice": { "slowTrack": 0.2, "recordingPace": 3 }, "signer": { "size": 0.9 }, """);
        var problems = string.Join("\n", c.Validate());
        Assert.Contains("\"loud\" is not a preset", problems);
        Assert.Contains("listed twice", problems);
        Assert.Contains("\"voice.slowTrack\" must be", problems);
        Assert.Contains("\"voice.recordingPace\" must be", problems);
        Assert.Contains("\"signer.size\" must be", problems);
        Assert.Contains("\"signer\" needs a \"clip\"", problems);
        var both = new VideoStudio(new VideoWriter(new ToneNarrator()) { CacheFolder = null }).ForDelivery(Read("\"fps\": 15", """{ "kind": "card", "title": "A box", "pace": 1.2 }"""), new DeliveryChoice("square+high-contrast+slower"), out _);
        Assert.Equal((1080, 1080), both.Size);
        Assert.Equal("#000000", both.Canvas.Background);
        Assert.Equal(1.02, both.Scenes[0].Pace!.Value, 3);
    }

    [Fact]
    public void Speech_slowed_down_is_longer_and_keeps_its_pitch()
    {
        var said = Tone(2);
        var slow = VoiceShaping.Paced(said, 0.85);
        Assert.InRange(slow.Seconds, 2 / 0.85 - 0.06, 2 / 0.85 + 0.06);
        static double Pitch(PcmAudio a) => a.Samples.Skip(1).Zip(a.Samples, (x, y) => x >= 0 && y < 0 ? 1 : 0).Sum() / a.Seconds;
        Assert.InRange(Pitch(slow), Pitch(said) - 4, Pitch(said) + 4);
        Assert.Same(said, VoiceShaping.Paced(said, 1));
    }

    [Fact]
    public async Task The_copies_and_the_slower_track_are_saved_with_the_video()
    {
        var c = Read("\"resolution\": \"VGA\", \"fps\": 15", """{ "kind": "card", "title": "A box", "seconds": 1, "narration": "A number is copied into a box." }""",
            """ "copies": ["slower", "high-contrast"], "voice": { "slowTrack": 0.85 }, """);
        var output = Path.Combine(_dir.Path, "box.mp4");
        // A copy that is there already is found before any work is done.
        await File.WriteAllTextAsync(Path.Combine(_dir.Path, "box.slower.mp4"), "mine");
        var error = await Assert.ThrowsAsync<ExportException>(() => Studio().RenderVideoAsync(c, output, overwrite: false));
        Assert.Equal(ExportError.DestinationExists, error.Error);
        Assert.False(File.Exists(output));
        File.Delete(Path.Combine(_dir.Path, "box.slower.mp4"));

        var result = await Studio().RenderVideoAsync(c, output, overwrite: false);
        Assert.Contains("Also saved: box.slower.mp4, box.high-contrast.mp4.", result.Note);
        foreach (var name in new[] { "box.mp4", "box.slower.mp4", "box.high-contrast.mp4", "box.slower-voice.m4a", "box.slower-voice.srt", "box.slower.srt" })
            Assert.True(new FileInfo(Path.Combine(_dir.Path, name)).Length > 50, name);
        // The slower track is in the video, named, and the scene lasts long enough for it.
        var bytes = await File.ReadAllBytesAsync(output);
        Assert.Contains("(slower)", System.Text.Encoding.Latin1.GetString(bytes));
        var timed = await Studio().TimedAsync(c, new List<string>());
        Assert.True(timed.Lengths[0] >= 7 * 0.5 / 0.85, $"{timed.Lengths[0]:0.00} s");
        Assert.DoesNotContain("copies", await File.ReadAllTextAsync(Path.Combine(_dir.Path, "box.slower.video.json")));
        // Told again to save, with leave to replace: every file is written again.
        await Studio().RenderVideoAsync(c, output, overwrite: true);
    }

    // ------------------------------------------------------------------------------------------------ titles on two lines

    [Fact]
    public async Task A_title_that_needs_two_lines_has_each_line_in_the_middle()
    {
        var c = Read("\"width\": 1080, \"height\": 1920, \"fps\": 15", """{ "kind": "card", "title": "Boxing in five minutes", "subtitle": "What happens when a number goes on the heap", "seconds": 3 }""");
        using var renderer = Renderer(c);
        renderer.KeepDrawing = true;
        await renderer.RenderAsync(30);
        var lines = Runs(renderer.LastDrawing!).GroupBy(g => Math.Round(g.GlyphRun.BaselineOrigin.Y)).Select(g => g.Aggregate(Rect.Empty, (r, x) => Rect.Union(r, x.Bounds))).Where(b => b.Width > 60).ToList();
        Assert.Equal(4, lines.Count);
        foreach (var line in lines) Assert.InRange(line.X + line.Width / 2, 532, 548);
        // No word is lost, and no line holds only one short word.
        string text = string.Concat(Runs(renderer.LastDrawing!).SelectMany(g => g.GlyphRun.Characters));
        Assert.Contains("heap", text);
        Assert.Contains("minutes", text);
        foreach (var pair in lines.OrderBy(l => l.Y).Chunk(2)) Assert.InRange(pair[0].Width / pair[1].Width, 0.5, 2);
    }
}
