using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Studio;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Core;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Recorded screens in the video editor and in the review.</summary>
[Collection("Made screen")]
public class FootageEditorTests
{
    private readonly string _made;
    public FootageEditorTests(MadeFiles made) => _made = made.Folder;

    private string Video(bool camera = false) => $$"""
        {
          "schema": "clicktrail.video.v1", "title": "Papers", "canvas": { "resolution": "VGA", "fps": 15, "captions": false },
          // my own remark
          "screenRecordings": [{ "clip": "{{Path("screen.mp4")}}", "pointer": "{{Path("pointer.json")}}", "microphone": { "file": "{{Path("voice.wav")}}" }, "computer": { "file": "{{Path("computer.wav")}}" }
            {{(camera ? $$""", "camera": { "file": "{{Path("camera.mp4")}}" }""" : "")}} }],
          {{(camera ? "\"webcam\": { \"layout\": \"bubble\" }," : "")}}
          "scenes": [
            { "kind": "card", "title": "Papers", "seconds": 2 },
            { "kind": "footage", "transition": "cut", "footage": { "from": 1, "to": 15 },
              "zooms": [ { "start": 2, "end": 9, "x": 400, "y": 200, "width": 480, "height": 270 } ],
              "speedUps": [ { "start": 4, "end": 7, "rate": 2, "ramp": 0 } ],
              "overlays": [
                { "type": "cover", "x": 124, "y": 305, "width": 213, "height": 31, "start": 0, "points": [ [124, 305, 0], [124, 305, 11.7], [124, 186, 13.6] ] },
                { "type": "box", "x": 742, "y": 396, "width": 96, "height": 36, "start": 7.5, "end": 9 }
              ] {{(camera ? ", \"webcam\": { \"moves\": [ { \"at\": 3, \"layout\": \"side\" }, { \"at\": 10, \"layout\": \"bubble\" } ] }" : "")}} }
          ]
        }
        """;

    private string Path(string file) => System.IO.Path.Combine(_made, file).Replace('\\', '/');

    /// <summary>What frames of a video look like, at moments of it.</summary>
    private static async Task<List<byte[]>> Looks(string text, IEnumerable<double> moments)
    {
        var c = VideoComposition.FromJson(text);
        Assert.Empty(c.Validate());
        using var drawer = new CompositionRenderer(new CompositionTimeline(c, null, null), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var looks = new List<byte[]>();
        foreach (double at in moments) looks.Add((byte[])(await drawer.RenderAsync((int)Math.Round(at * 15))).Clone());
        return looks;
    }

    /// <summary>The same picture; a place written to a hundredth of a pixel may change an edge by a shade or two.</summary>
    private static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 2) return false;
        return true;
    }


    [Theory]
    [InlineData(false, 5.0)]    // in the zoom
    [InlineData(false, 7.2)]    // in the faster part
    [InlineData(false, 9.7)]    // while the picture moves out again
    [InlineData(false, 12.6)]   // while the text and its cover scroll
    [InlineData(true, 11.0)]    // while the camera stands beside the screen
    public void A_split_scene_looks_and_sounds_as_before_and_can_be_joined_again(bool camera, double at) => StudioDesk.Run(async d =>
    {
        await d.OpenAsync(Video(camera));
        var vm = d.Vm;
        string before = vm.Document!.Text;
        double length = vm.Laid!.Duration;
        var moments = Enumerable.Range(0, 26).Select(i => 0.3 + i * (length - 0.6) / 25).ToList();
        var looks = await Looks(before, moments);
        vm.JumpTo(at);
        d.Do("split");
        await d.SettleAsync();
        Assert.Equal(3, vm.SceneCount);
        var (a, b) = (vm.Document.Composition!.Scenes[1].Footage!, vm.Document.Composition.Scenes[2].Footage!);
        Assert.Equal(1, a.From);
        Assert.Equal(a.To, b.From);
        Assert.Equal(15, b.To);
        Assert.InRange(vm.Laid!.Starts[2], at - 0.04, at + 0.04);               // on a whole frame
        Assert.Equal(length, vm.Laid.Duration, 1);
        Assert.Contains("// my own remark", vm.Document.Text);
        var after = await Looks(vm.Document.Text, moments);
        for (int i = 0; i < moments.Count; i++)
        {
            if (Same(looks[i], after[i])) continue;
            if (Environment.GetEnvironmentVariable("CLICKTRAIL_LOOK") is { } folder)
            {
                File.WriteAllText(System.IO.Path.Combine(folder, $"{at:0.0}-before.json"), before);
                File.WriteAllText(System.IO.Path.Combine(folder, $"{at:0.0}-after.json"), vm.Document.Text);
            }
            Assert.Fail($"{moments[i]:0.00} s looks different after the split at {at}");
        }
        string split = vm.Document.Text;
        vm.SelectScene(2);
        d.Do("join");
        await d.SettleAsync();
        Assert.Equal(2, vm.SceneCount);
        var again = await Looks(vm.Document.Text, moments);
        for (int i = 0; i < moments.Count; i++) Assert.True(Same(looks[i], again[i]), $"{moments[i]:0.00} s looks different after joining");
        d.Do("undo");
        Assert.Equal(split, vm.Document.Text);
        d.Do("undo");
        Assert.Equal(before, vm.Document.Text);
    });

    [Fact]
    public void A_marked_part_of_a_recorded_screen_leaves_with_its_sound_and_one_undo_brings_it_back() => StudioDesk.Run(async d =>
    {
        await d.OpenAsync(Video());
        var vm = d.Vm;
        string before = vm.Document!.Text;
        double length = vm.Laid!.Duration;
        // From 9 to 10.5 s of the video: the recording from 9.5 to 11 s (the faster part took 1.5 s less).
        vm.JumpTo(9);
        d.Do("in");
        vm.JumpTo(10.5);
        d.Do("out");
        d.Do("ripple");
        await d.SettleAsync();
        var cut = Assert.Single(vm.Document.Composition!.Scenes[1].Cuts!);
        Assert.InRange(cut.Start, 8.45, 8.6);
        Assert.InRange(cut.End, 10, 10.1);
        double gone = cut.End - cut.Start;
        Assert.InRange(vm.Laid!.Duration, length - gone - 0.04, length - gone + 0.04);
        // The tune that begins at 13 s of the recording is heard 1.5 s earlier than before.
        var sound = FootageTests.Heard(VideoComposition.FromJson(vm.Document.Text));
        FootageTests.Near(new[] { 2 + (13 - 1) - 1.5 - gone }, FootageTests.Begins(sound, 600, 0.02).Where(t => t > 8).ToList(), 0.03, "tune");
        d.Do("undo");
        Assert.Equal(before, vm.Document.Text);
    });

    [Fact]
    public void The_editor_covers_tightens_and_replaces_a_recorded_screen_and_each_is_one_step_back() => StudioDesk.Run(async d =>
    {
        d.Services.TextReader = new MadeReader();
        string plain = $$"""
            { "schema": "clicktrail.video.v1", "title": "Papers", "canvas": { "resolution": "VGA", "fps": 15 },
              "screenRecordings": [{ "clip": "{{Path("screen.mp4")}}", "pointer": "{{Path("pointer.json")}}" }],
              "scenes": [ { "kind": "card", "title": "Papers", "seconds": 2 }, { "kind": "footage", "footage": { "from": 0 } } ] }
            """;
        await d.OpenAsync(plain);
        var vm = d.Vm;
        vm.SelectScene(1);
        Assert.False(vm.Actions["tighten"].CanExecute());                           // a card is no recorded screen
        Assert.False(vm.Actions["retake"].CanExecute());
        Assert.True(vm.Actions["hidePlaces"].CanExecute());
        vm.SelectScene(2);

        d.Do("hidePlaces");
        Assert.True(vm.IsLooking);
        Assert.False(vm.Actions["tighten"].CanExecute());                           // one at a time
        await d.UntilAsync(() => !vm.IsLooking, "the covers", 120);
        Assert.Equal(2, vm.Document!.Composition!.Scenes[1].Overlays.Count(o => o.Type == OverlayType.Cover));
        Assert.Contains("Look through the whole video before you publish it", d.Messages.Told[^1]);
        d.Do("undo");
        Assert.Equal(plain, vm.Document.Text);

        d.Do("tighten");
        await d.UntilAsync(() => !vm.IsLooking, "the zooms", 120);
        Assert.NotEmpty(vm.Document.Composition!.Scenes[1].Zooms);
        d.Do("undo");
        Assert.Equal(plain, vm.Document.Text);

        // Chosen again while it works, it stops, and nothing is changed.
        d.Do("tighten");
        d.Do("tighten");
        await d.UntilAsync(() => !vm.IsLooking, "the stop", 60);
        Assert.Equal("Stopped. Nothing was changed.", vm.Status);
        Assert.Equal(plain, vm.Document.Text);

        // Another recording in its place; its files lie beside the video afterwards.
        using var elsewhere = new TempDir();
        var (_, folder, _) = MadeSession.Make(elsewhere.Path, _made);
        d.Files.OpenPath = System.IO.Path.Combine(folder, "screen.mp4");
        d.Do("retake");
        await d.UntilAsync(() => !vm.IsLooking, "the new recording", 120);
        Assert.Empty(d.Messages.Errors);
        var c = vm.Document.Composition!;
        Assert.Equal(2, c.ScreenRecordings!.Count);
        Assert.Equal("lesson.video files/screen.mp4", VideoComposition.FromJson(vm.Document.Text).ScreenRecordings![1].Clip.Replace('\\', '/'));
        Assert.Equal(d.At("lesson.video files/screen.mp4").Replace('\\', '/'), Footages.RecordingOf(c, c.Scenes[1])!.Clip.Replace('\\', '/'), ignoreCase: true);
        Assert.True(File.Exists(d.At("lesson.video files/screen.mp4")));
        Assert.NotNull(Footages.RecordingOf(c, c.Scenes[1])!.Microphone);           // the recording's own tracks came with it
        Assert.Empty(vm.Document.Composition!.Validate());
        d.Do("undo");
        Assert.Equal(plain, vm.Document.Text);
    });

    [Fact]
    public void A_video_is_brought_into_the_editor_and_what_cannot_be_read_is_said() => StudioDesk.Run(async d =>
    {
        d.Files.OpenPath = System.IO.Path.Combine(_made, "screen.mp4");
        d.Files.SaveFilePath = d.At("brought.video.json");
        Assert.True(d.Vm.Actions["fromVideo"].CanExecute());
        d.Do("fromVideo");
        await d.UntilAsync(() => !d.Vm.IsLooking, "the video", 120);
        await d.SettleAsync();
        Assert.Empty(d.Messages.Errors);
        Assert.Equal("brought.video.json", d.Vm.Document!.Name);
        Assert.All(d.Vm.Document.Composition!.Scenes, s => Assert.Equal(SceneKind.Footage, s.Kind));
        Assert.Contains("It has no sound.", d.Messages.Told[^1]);
        Assert.Equal(16, d.Vm.Laid!.Duration, 0);

        File.WriteAllText(d.At("broken.mp4"), "no video");
        d.Files.OpenPath = d.At("broken.mp4");
        d.Do("fromVideo");
        await d.UntilAsync(() => !d.Vm.IsLooking, "the refusal", 60);
        Assert.Contains("cannot be read as a video", d.Vm.Status);
        Assert.True(d.Vm.StatusIsBad);
        Assert.Equal("brought.video.json", d.Vm.Document.Name);
    });

    // ------------------------------------------------------------------ the review

    private sealed class Ready(RecordingSession made) : IRecordingService
    {
        public RecordingSession? Session { get; private set; }
        public bool IsObserving => false;
#pragma warning disable CS0067
        public event EventHandler<RecordedStep>? StepRecorded;
        public event EventHandler<Exception>? PipelineFaulted;
        public event EventHandler<Exception>? ObservationFailed;
        public event EventHandler<ClickTrail.Core.Imaging.LiveClick>? ClickObserved;
#pragma warning restore CS0067
        public Task StartAsync() { Session = made; return Task.CompletedTask; }
        public Task PauseAsync() => Task.CompletedTask;
        public Task ResumeAsync() => Task.CompletedTask;
        public Task<RecordingSession> StopAsync() => Task.FromResult(made);
        public Task AddCommentAsync(CommentInput comment) => Task.CompletedTask;
        public void OpenForReview(RecordingSession session) => Session = session;
        public void CloseSession(bool deleteData) => Session = null;
        public Task ShutdownAsync() => Task.CompletedTask;
    }

    private sealed class Editors : IStudioUi
    {
        public List<string?> Shown { get; } = new();
        public void Show(string? file = null) => Shown.Add(file);
        public bool IsOpen => Shown.Count > 0;
#pragma warning disable CS0067
        public event EventHandler? AllClosed;
#pragma warning restore CS0067
    }

    private sealed record Review(RecorderViewModel Vm, FakeFiles Files, FakeMessages Messages, Editors Editors, RecordingSession Session, string Folder);

    private static async Task<Review> Reviewed(TempDir dir, string made, bool tracks = true)
    {
        var (session, folder, store) = MadeSession.Make(System.IO.Path.Combine(dir.Path, "recordings"), made, pointer: tracks, voice: tracks, computer: tracks);
        var (files, messages, editors) = (new FakeFiles(), new FakeMessages(), new Editors());
        var vm = new RecorderViewModel(new Ready(session), new InMemorySettingsService(), new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), messages,
            files, new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), textRecognizer: new MadeReader(), videoEditors: editors, composer: new VideoWriter(new ToneNarrator()));
        await vm.StartAsync();
        await vm.StopAsync();
        Assert.Equal(RecorderState.Review, vm.State);
        Assert.True(vm.HasScreenVideo);
        return new Review(vm, files, messages, editors, session, folder);
    }

    [Fact]
    public async Task The_review_makes_a_video_of_the_recording_and_opens_it_in_the_editor()
    {
        using var dir = new TempDir();
        var r = await Reviewed(dir, _made);
        Assert.Equal("Edit video", r.Vm.EditScreenVideoText);
        Assert.True(r.Vm.EditScreenVideoCommand.CanExecute());
        string target = System.IO.Path.Combine(dir.Path, "out", "report.video.json");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        r.Files.SaveFilePath = target;
        Assert.True(await r.Vm.EditScreenVideoAsync());
        Assert.Empty(r.Messages.Errors);
        Assert.Equal(new[] { target }, r.Editors.Shown);
        Assert.Contains("Look through the whole video", r.Messages.Told[^1]);
        // It no longer needs the recording's folder.
        Directory.Delete(r.Folder, recursive: true);
        var c = VideoComposition.FromFile(target);
        Assert.Empty(c.Validate());
        Assert.All(CompositionFiles.Of(c), f => Assert.True(File.Exists(f.Path), f.Path));
        Assert.Contains(c.Scenes, s => s.Overlays.Any(o => o.Type == OverlayType.Cover));
        Assert.Equal("Edit video", r.Vm.EditScreenVideoText);
    }

    [Fact]
    public async Task Closing_while_a_video_is_made_asks_first_and_stops_it()
    {
        using var dir = new TempDir();
        var r = await Reviewed(dir, _made);
        r.Files.SaveFilePath = System.IO.Path.Combine(dir.Path, "Report.mp4");
        var saving = r.Vm.SaveScreenVideoAsync();
        r.Messages.YesNoAnswer = false;
        Assert.False(await r.Vm.RequestCloseAsync());
        Assert.Contains("still being made", Assert.Single(r.Messages.Questions));
        Assert.False(saving.IsCompleted);

        r.Messages.YesNoAnswer = true;
        r.Messages.Answers.Enqueue(ClickTrail.Presentation.Services.PromptResult.No);     // the steps were not saved either
        Assert.True(await r.Vm.RequestCloseAsync());
        Assert.False(await saving);
        Assert.False(File.Exists(r.Files.SaveFilePath));
        Assert.Empty(r.Messages.Errors);
    }

    [Fact]
    public async Task The_screen_video_is_saved_with_its_pointer_and_sounds_or_copied_when_there_is_nothing_to_add()
    {
        using var dir = new TempDir();
        // A small, short one: 4 seconds, half as large as the screen was.
        string small = System.IO.Path.Combine(dir.Path, "small");
        Directory.CreateDirectory(small);
        foreach (var f in new[] { "pointer.json", "voice.wav", "computer.wav" }) File.Copy(System.IO.Path.Combine(_made, f), System.IO.Path.Combine(small, f));
        await MadeScreen.Video(System.IO.Path.Combine(small, "screen.mp4"), 640, 360, 4, (dc, t) => { dc.PushTransform(new System.Windows.Media.ScaleTransform(0.5, 0.5)); MadeScreen.Draw(dc, t); dc.Pop(); });
        var r = await Reviewed(dir, small);
        string target = System.IO.Path.Combine(dir.Path, "Report.mp4"), source = System.IO.Path.Combine(r.Folder, "screen.mp4");
        r.Files.SaveFilePath = target;

        // Stopped half way: nothing is left behind.
        var saving = r.Vm.SaveScreenVideoAsync();
        Assert.StartsWith("Stop (", r.Vm.SaveScreenVideoText);
        Assert.True(r.Vm.SaveScreenVideoCommand.CanExecute());
        Assert.False(r.Vm.EditScreenVideoCommand.CanExecute());
        r.Vm.SaveScreenVideoCommand.Execute();
        Assert.False(await saving);
        Assert.False(File.Exists(target));
        Assert.Empty(r.Messages.Errors);
        Assert.Equal("Save video", r.Vm.SaveScreenVideoText);

        Assert.True(await r.Vm.SaveScreenVideoAsync(), string.Join("; ", r.Messages.Errors));
        var (made, plain) = (Mp4Facts.Of(target)!, Mp4Facts.Of(source)!);
        Assert.Equal((plain.Width, plain.Height, true), (made.Width, made.Height, made.Sound));
        Assert.Equal(plain.Seconds, made.Seconds, 1);
        Assert.True(File.Exists(System.IO.Path.Combine(dir.Path, "Report.chapters.vtt")));
        // The pointer is in it, on the button when that is pressed, and the beep is heard then.
        var (with, without) = (Frame(target, 2.6), Frame(source, 2.6));
        int off = 0;
        for (int y = 36; y < 60; y++) for (int x = 40; x < 66; x++) if (Math.Abs(with[(y * 640 + x) * 4 + 1] - without[(y * 640 + x) * 4 + 1]) > 60) off++;
        Assert.True(off > 40, $"{off} pixels of the pointer and its ring");
        var sound = await AudioFiles.ReadAsync(target);
        FootageTests.Near(new[] { 2.5 }, FootageTests.Begins(sound, 1000, 0.02).Where(t => t < 3.9).ToList(), 0.04, "beep");

        // With nothing recorded apart it is the very same file.
        r.Session.Tracks.Clear();
        Assert.True(await r.Vm.SaveScreenVideoAsync());
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(target));
    }

    /// <summary>A picture of a video near a second of it.</summary>
    private static byte[] Frame(string path, double at)
    {
        using var clip = new ClipReader(path, 100_000);
        for (; ; ) if (clip.Next() is not { } p) throw new InvalidDataException("The video ends before."); else if (p.At >= at - 0.001) return p.Pixels;
    }
}
