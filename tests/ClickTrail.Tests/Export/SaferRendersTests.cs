using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Renders that go on past a broken file, stop before the disk is full, and look at what they made.</summary>
public sealed class SaferRendersTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    public SaferRendersTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    private string At(string name) => Path.Combine(_dir.Path, name);

    private static VideoComposition Small(params Scene[] scenes)
    {
        var c = new VideoComposition { Title = "Small", Canvas = new CanvasLayer { Width = 480, Height = 270, Fps = 15, TransitionSeconds = 0.3 } };
        c.Voice.ClickSounds = false;
        c.Scenes.AddRange(scenes);
        return c;
    }

    [Fact]
    public async Task A_broken_picture_gets_a_placeholder_and_a_broken_sound_is_left_out_each_with_a_note()
    {
        File.WriteAllText(At("broken.png"), "not a picture");
        File.WriteAllText(At("broken.wav"), "not a sound");
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Start", Seconds = 1 },
            new Scene { Kind = SceneKind.Image, Image = At("missing.png"), Seconds = 1, Sounds = { new SceneSound { At = 0.2, File = At("broken.wav") } } },
            new Scene { Kind = SceneKind.Image, Image = At("broken.png"), Seconds = 1 },
            new Scene { Kind = SceneKind.Image, Image = At("missing.png"), Seconds = 1 });
        c.Brand.Logo = At("no-logo.png");
        c.Music = new MusicLayer { File = At("no-music.wav") };
        var result = await new VideoStudio(new VideoWriter()).RenderVideoAsync(c, At("out.mp4"), overwrite: false);
        _output.WriteLine(result.Note);
        Assert.True(new FileInfo(result.OutputPath).Length > 1000);
        Assert.Contains("Scene 2 (also in scene 4): the picture \"missing.png\" was not found, so a placeholder stands in for it.", result.Note);
        Assert.Contains("Scene 3: the picture \"broken.png\" could not be read, so a placeholder stands in for it.", result.Note);
        Assert.Contains("The video: the logo \"no-logo.png\" was not found, so it is left out.", result.Note);
        Assert.Contains("Scene 2: the sound \"broken.wav\" could not be read", result.Note);
        Assert.Contains("The music \"no-music.wav\" was not found, so the video has none.", result.Note);
        // The check says the same before any time is spent.
        var check = new VideoStudio(new VideoWriter()).Check(c, measure: false);
        Assert.Contains("Scene 2: the picture was not found: " + At("missing.png"), check);
    }

    [Fact]
    public async Task The_placeholder_is_drawn_where_the_picture_would_be()
    {
        var c = Small(new Scene { Kind = SceneKind.Image, Image = At("missing.png"), Seconds = 1 });
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true };
        var pixels = await r.RenderAsync(5);
        int red = 0;
        for (int i = 0; i < pixels.Length; i += 4) if (pixels[i + 2] > 200 && pixels[i + 1] < 150 && pixels[i] < 150) red++;
        Assert.True(red > 20, $"the line crossing the picture out is red ({red} pixels)");
    }

    [Fact]
    public async Task A_full_disk_stops_a_render_before_it_starts_and_cleanly_while_it_runs()
    {
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Start", Seconds = 40 });   // several pieces
        var none = new VideoWriter { FreeSpace = _ => 10L << 20 };
        var stopped = await Assert.ThrowsAsync<ExportException>(() => new VideoStudio(none).RenderVideoAsync(c, At("a.mp4"), overwrite: false));
        Assert.Equal(ExportError.DiskFull, stopped.Error);
        Assert.Contains("10 MB is free", stopped.Message);

        // Room at the start, and gone when the second piece begins: what was made is kept, and used the next time.
        int asked = 0;
        var filling = new VideoWriter { CacheFolder = At("cache"), Drawers = 1, FreeSpace = _ => ++asked > 4 ? 10L << 20 : 90L << 30 };
        stopped = await Assert.ThrowsAsync<ExportException>(() => new VideoStudio(filling).RenderVideoAsync(c, At("b.mp4"), overwrite: false));
        Assert.Contains("almost full", stopped.Message);
        Assert.Contains("carry on from there", stopped.Message);
        Assert.Empty(Directory.EnumerateFiles(_dir.Path, "*b*.mp4"));
        Assert.NotEmpty(Directory.EnumerateFiles(At("cache"), "*.mp4"));
        var again = await new VideoStudio(new VideoWriter { CacheFolder = At("cache"), Drawers = 1 }).RenderVideoAsync(c, At("b.mp4"), overwrite: false);
        Assert.Contains("used again", again.Note);
    }

    [Fact]
    public async Task A_contact_sheet_a_review_copy_and_what_changed_are_saved_beside_the_video()
    {
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Start", Seconds = 1 }, new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = "var x = 1;", Seconds = 1 });
        (c.ContactSheet, c.ReviewCopy) = (true, true);
        var studio = new VideoStudio(new VideoWriter());
        var result = await studio.RenderVideoAsync(c, At("v.mp4"), overwrite: false);
        Assert.Contains(At("v.contact.png"), result.Files!);
        Assert.Contains(At("v.review.mp4"), result.Files!);
        Assert.DoesNotContain(At("v.changes.txt"), result.Files!);
        using (var fs = File.OpenRead(At("v.contact.png")))
        {
            var sheet = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            Assert.InRange(sheet.PixelWidth, 400, 900);
        }
        // Made again with a change and without the extras: what changed is written, and the old extras go.
        c = VideoComposition.FromJson(c.ToJson());
        (c.ContactSheet, c.ReviewCopy) = (false, false);
        c.Scenes[0].Title = "Welcome";
        result = await studio.RenderVideoAsync(c, At("v.mp4"), overwrite: true);
        Assert.Contains("Scene 1 changed: card “Welcome”", File.ReadAllText(At("v.changes.txt")));
        Assert.False(File.Exists(At("v.contact.png")) || File.Exists(At("v.review.mp4")));
    }

    [Fact]
    public async Task The_finished_file_is_compared_with_the_frames_as_drawn()
    {
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "One", Chapter = "One", Seconds = 7 },
            new Scene { Kind = SceneKind.Code, Title = "a.cs", Chapter = "Two", Language = "csharp", Code = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"var number{i} = {i};")), Seconds = 7 });
        await new VideoStudio(new VideoWriter()).RenderVideoAsync(c, At("a.mp4"), overwrite: false);
        var timeline = new CompositionTimeline(c);
        using var drawn = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        Assert.Null(VideoFrames.Problem(At("a.mp4"), timeline, f => drawn.RenderAsync(f).GetAwaiter().GetResult(), CancellationToken.None));
        // The same file against another video's frames: each chapter is named.
        var other = Small(new Scene { Kind = SceneKind.Card, Title = "One", Chapter = "One", Seconds = 7 }, new Scene { Kind = SceneKind.Card, Title = "Another", Chapter = "Two", Seconds = 7 });
        other.Canvas.Background = other.Canvas.Background2 = "#FFFFFF";
        var bright = new CompositionTimeline(other);
        using var wrong = new CompositionRenderer(bright, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var problem = VideoFrames.Problem(At("a.mp4"), bright, f => wrong.RenderAsync(f).GetAwaiter().GetResult(), CancellationToken.None);
        _output.WriteLine(problem);
        Assert.Contains("(One)", problem);
        Assert.Contains("(Two)", problem);
    }

    [Fact]
    public async Task Frames_are_saved_as_numbered_pictures_and_are_clear_where_nothing_is_drawn()
    {
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Hello", Seconds = 2 });
        c.Canvas.Transparent = true;
        c.Canvas.ProgressBar = false;
        var notes = new List<string>();
        int saved = await new VideoStudio(new VideoWriter()).FramesAsync(c, At("frames"), 1, 1.4, 3, notes);
        Assert.Equal(3, saved);
        Assert.Equal(new[] { "frame-000015.png", "frame-000018.png", "frame-000021.png" }, Directory.EnumerateFiles(At("frames")).Select(Path.GetFileName).Order());
        using var fs = File.OpenRead(At("frames/frame-000021.png"));
        var frame = new FormatConvertedBitmap(BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var px = new byte[480 * 270 * 4];
        frame.CopyPixels(px, 480 * 4, 0);
        Assert.Equal(0, px[3]);                                                   // the corner is clear
        Assert.Contains(Enumerable.Range(0, 480 * 270), i => px[i * 4 + 3] == 255);   // the words are not
    }
}
