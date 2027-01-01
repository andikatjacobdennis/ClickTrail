using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Presentation;

/// <summary>Filming one's face in the video editor: the character follows at once, and the film goes into the video.</summary>
public sealed class FilmingEditorTests(ITestOutputHelper output)
{
    /// <summary>A card, a stage with two characters where 0.9 seconds are said, and another card.</summary>
    private const string Talk = """
        {
          "schema": "clicktrail.video.v1",
          "title": "Talk",
          "canvas": { "width": 480, "height": 270, "fps": 30, "captions": false, "progressBar": false },
          "scenes": [
            { "kind": "card", "title": "Talk", "seconds": 1.5 },
            { "kind": "stage", "narration": "Hello out there.", "seconds": 2, "stage": { "characters": { "maya": { "rig": "sample:grown", "x": 0.3, "size": 0.9 }, "leo": { "rig": "sample:kid", "x": 0.75, "size": 0.7 } }, "steps": [ { "at": 0.4, "who": "maya", "do": "nod" } ] } },
            { "kind": "card", "title": "End", "seconds": 1.5 }
          ]
        }
        """;

    /// <summary>The same with the 3D presenter on every card.</summary>
    private static readonly string Presented = Talk.Replace("\"scenes\": [", "\"presenter\": { \"style\": \"mascot\", \"onCards\": true, \"size\": 0.6 },\n  \"scenes\": [", StringComparison.Ordinal);

    private static void Run(Func<StudioDesk, Task> test) => StudioDesk.Run(test);

    private static FaceMove Turned(double turn) => new(1, 0, 0, 0, 0, turn, 0, 1, 1, 0, 0, 0);

    /// <summary>Opens the video at a scene, and the layer for filming in it.</summary>
    private static async Task<FilmingViewModel> OpenAsync(StudioDesk d, string json = Talk, int scene = 2)
    {
        await d.OpenAsync(json);
        d.Vm.SelectScene(scene);
        d.Do("filmFace");
        await d.UntilAsync(() => d.Vm.Filming!.State != FilmingState.Opening, "the camera");
        return d.Vm.Filming!;
    }

    /// <summary>The camera sees somebody, and it is known.</summary>
    private static async Task KnownAsync(StudioDesk d)
    {
        var filming = d.Vm.Filming!;
        d.Face.See(LiveFaceState.Learning);
        d.Face.See(LiveFaceState.Following);
        await d.UntilAsync(() => filming.Actions["film"].CanExecute(), "a face that is known; " + filming.StateText);
    }

    /// <summary>Films until it ends by itself: the window's clock goes on in small steps, and the face does something at each.</summary>
    private static async Task FilmAsync(StudioDesk d, Func<int, FaceMove>? does = null, double step = 0.05)
    {
        var filming = d.Vm.Filming!;
        filming.Actions["film"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Filming, "the film");
        for (int i = 0; filming.State == FilmingState.Filming; i++)
        {
            Assert.True(i < 2000, "It does not end.");
            d.Face.See(LiveFaceState.Following, does?.Invoke(i));
            d.Vm.Tick(step);
            if (i % 4 == 0) await Task.Delay(1);
        }
        Assert.False(d.Vm.IsPlaying);
        await d.UntilAsync(() => filming.State is FilmingState.Filmed or FilmingState.Ready or FilmingState.Failed, "the end of the film");
    }

    /// <summary>Films until it ends by itself, with the time itself as the window's clock: then the times in the video are the real ones.</summary>
    /// <param name="does">What the face does so many seconds after the scene has begun.</param>
    /// <param name="begins">Told when the scene begins.</param>
    /// <returns>When the scene began.</returns>
    private static async Task<long> FilmInTimeAsync(StudioDesk d, Func<double, FaceMove>? does = null, Action<long>? begins = null)
    {
        var filming = d.Vm.Filming!;
        if (filming.State != FilmingState.Filming) filming.Actions["film"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Filming, "the film");
        long began = TrackClock.Now;
        begins?.Invoke(began);
        for (double last = 0; filming.State == FilmingState.Filming;)
        {
            await Task.Delay(8);
            d.Face.See(LiveFaceState.Following, at => does?.Invoke(TrackClock.Seconds(at - began)));
            double now = TrackClock.Seconds(TrackClock.Now - began);
            Assert.True(now < 60, "It does not end.");
            d.Vm.Tick(now - last);
            last = now;
        }
        await d.UntilAsync(() => filming.State == FilmingState.Filmed, "the end of the film");
        return began;
    }

    private static JsonObject Json(StudioDesk d) => (JsonObject)SceneEdits.Read(d.Vm.Document!.Text);
    private static JsonNode? FaceOf(StudioDesk d, string name = "maya") => Json(d)["scenes"]![1]!["stage"]!["characters"]![name]!["face"];
    private static string[] Left(string? film) => film is null ? Array.Empty<string>() : Directory.GetFiles(Path.GetDirectoryName(film)!, Path.GetFileName(film));

    [Fact]
    public void What_is_filmed_goes_into_the_scene_and_can_be_undone() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        var vm = d.Vm;
        Assert.True(vm.IsFilmingFace && vm.IsCovered);
        Assert.False(vm.Actions["filmFace"].CanExecute() || vm.Actions["draw"].CanExecute());
        Assert.Equal(new[] { "open the first" }, d.Face.Asked);
        Assert.Equal((FilmingState.Ready, "Front camera", "maya"), (filming.State, filming.Camera, filming.Follower.Told));
        Assert.Contains("Scene 2 of 3", filming.Where, StringComparison.Ordinal);
        Assert.Equal("Hello out there.", filming.Words);
        // First the face has to be known.
        Assert.Equal("Looking for your face...", filming.StateText);
        Assert.False(filming.Actions["film"].CanExecute());
        d.Face.See(LiveFaceState.Learning);
        await d.UntilAsync(() => filming.StateText.StartsWith("Look into the camera", StringComparison.Ordinal), "what to do");
        await KnownAsync(d);
        await d.SettleAsync();
        await d.UntilAsync(() => filming.StateText == "maya follows you. Press R to film.", filming.StateText);

        double most = 0;
        vm.Moved += (_, _) => most = Math.Max(most, vm.Shuttle.At);
        await FilmAsync(d);
        var (start, length) = (vm.Laid!.Starts[1], vm.Laid.Lengths[1]);
        Assert.Equal(FilmingState.Filmed, filming.State);
        // Until the end of the scene, and no picture of the next one.
        Assert.InRange(most, start + length - 0.1, start + length - 1e-6);
        Assert.Equal(2, vm.Scene_);
        await d.UntilAsync(() => filming.StateText.StartsWith("This is how it will be", StringComparison.Ordinal), "the film to be read");
        string waiting = d.Face.Path!;
        Assert.True(File.Exists(waiting));
        Assert.Null(FaceOf(d));

        filming.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        await vm.FilmingEnds;
        Assert.False(vm.IsCovered);
        Assert.Equal(new[] { "open the first", "film", "end" }, d.Face.Asked.Take(3));
        Assert.Equal("close", d.Face.Asked[^1]);
        Assert.True(d.Face.IsDisposed);
        Assert.False(File.Exists(waiting));
        Assert.True(File.Exists(d.At("lesson faces/face-1.mp4")));
        var face = FaceOf(d)!;
        Assert.Equal("lesson faces/face-1.mp4", (string?)(face as JsonValue ?? face["clip"])!);
        Assert.Contains("maya follows your face", vm.Status, StringComparison.Ordinal);
        Assert.Contains("lesson faces", vm.Status, StringComparison.Ordinal);
        Assert.Null(vm.Live);
        Assert.Null(FaceOf(d, "leo"));
        Assert.Null(vm.Problem);

        // One step back, and the film stays: a step forward needs it.
        d.Do("undo");
        Assert.Null(FaceOf(d));
        Assert.True(File.Exists(d.At("lesson faces/face-1.mp4")));
        d.Do("redo");
        Assert.NotNull(FaceOf(d));

        // Filmed again: a new film, and the one before is still there for a step back.
        d.Do("filmFace");
        await d.UntilAsync(() => vm.Filming!.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        await FilmAsync(d);
        vm.Filming!.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        Assert.Contains("face-2.mp4", FaceOf(d)!.ToJsonString(), StringComparison.Ordinal);
        d.Do("undo");
        Assert.Contains("face-1.mp4", FaceOf(d)!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(2, Directory.GetFiles(d.At("lesson faces")).Length);
    });

    [Fact]
    public void The_character_does_at_once_what_the_face_does_and_later_what_it_did() => Run(async d =>
    {
        byte[]? last = null;
        d.Vm.Drawn += (px, _, _) => last = px;
        var filming = await OpenAsync(d);
        var vm = d.Vm;
        await KnownAsync(d);
        await d.SettleAsync();
        // She is seen: neither in the change from the scene before nor after the end.
        Assert.InRange(vm.Shuttle.At, vm.Laid!.Starts[1] + 0.3, vm.Laid.Starts[1] + vm.Laid.Lengths[1]);
        // The time stands still, and she looks to one side and to the other.
        async Task<byte[]> ShownAsync(FaceMove move)
        {
            // Twice: the first picture can be one that was still being drawn when she moved.
            for (int k = 0; k < 2; k++)
            {
                last = null;
                d.Face.See(LiveFaceState.Following, move);
                await d.UntilAsync(() => last is not null, "a picture");
            }
            return last!;
        }
        var (one, other) = (await ShownAsync(Turned(24)), await ShownAsync(Turned(-24)));
        Assert.True(Apart(one, other) > 60, $"{Apart(one, other)} pixels are not the same");
        Assert.Equal(0, Apart(one, await ShownAsync(Turned(24))));
        Assert.Equal((1, "maya"), (vm.Live!.Scene, vm.Live.Name));

        // First she looked to one side, then to the other; until the film is read, what was seen live is shown.
        var read = new TaskCompletionSource();
        d.Face.Reading = read.Task;
        d.Face.InFilm = t => Turned(t < 1 ? 11 : -11);
        double Middle() => vm.Laid!.Starts[1] + vm.Laid.Lengths[1] / 2;
        await FilmAsync(d, _ => Turned(vm.Shuttle.At < Middle() ? 20 : -20));
        Assert.Equal(FilmingState.Filmed, filming.State);
        Assert.Contains("still being read", filming.StateText, StringComparison.Ordinal);
        // The window's clock ran quicker here than the time did, so only the order can be told: one side, then the other.
        d.Face.See(LiveFaceState.Following, Turned(3));
        await Task.Delay(30);
        Assert.DoesNotContain(Enumerable.Range(0, 20).Select(i => vm.Live!.Now(i * 0.1).Turn), t => Math.Abs(t - 3) < 0.01);
        filming.Actions["watch"].Execute();
        Assert.True(vm.IsPlaying && filming.IsWatching);
        Assert.Equal("Stop", filming.WatchText);
        Assert.Equal(vm.Laid.Starts[1], vm.Shuttle.At, 0.04);
        for (int i = 0; vm.IsPlaying; i++) { Assert.True(i < 500); vm.Tick(0.05); }
        Assert.Equal((FilmingState.Filmed, "Watch it", 2), (filming.State, filming.WatchText, vm.Scene_));
        // As the video will show it.
        read.SetResult();
        await d.UntilAsync(() => filming.StateText.StartsWith("This is how it will be", StringComparison.Ordinal), "the film to be read");
        Assert.Equal((11, -11), (vm.Live!.Now(0.4).Turn, vm.Live.Now(1.4).Turn));
    });

    private static int Apart(byte[] a, byte[] b) { int n = 0; for (int o = 0; o < a.Length; o += 4) if (Math.Abs(a[o] - b[o]) + Math.Abs(a[o + 1] - b[o + 1]) + Math.Abs(a[o + 2] - b[o + 2]) > 24) n++; return n; }

    [Fact]
    public void The_film_begins_where_the_scene_does_though_it_was_counted_first() => Run(async d =>
    {
        d.Services.Count = TimeSpan.FromMilliseconds(120);
        d.Face.Begins = 0.05;
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        var counted = new List<string>();
        filming.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(filming.CountText) && filming.State == FilmingState.Counting) counted.Add(filming.CountText); };
        filming.Actions["film"].Execute();
        while (filming.State == FilmingState.Counting) { Assert.Equal("Get ready...", filming.StateText); await Task.Delay(5); }
        Assert.Equal(new[] { "3", "2", "1" }, counted.Distinct());
        Assert.Equal("", filming.CountText);
        double scene = d.Face.OnFilm(await FilmInTimeAsync(d, t => Turned(10 * t)));
        // What was seen live is shown at the moment at which it was done.
        d.Face.Reading = new TaskCompletionSource().Task;
        filming.Follower = filming.Followers[1];
        filming.Follower = filming.Followers[0];
        foreach (double t in new[] { 0.3, 0.8, 1.5 }) Assert.InRange(d.Vm.Live!.Now(t).Turn, 10 * t - 0.8, 10 * t + 1.6);
        d.Face.Reading = Task.CompletedTask;
        filming.Follower = filming.Followers[1];
        filming.Follower = filming.Followers[0];
        await d.UntilAsync(() => filming.StateText.StartsWith("This is how it will be", StringComparison.Ordinal), "the film to be read");
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        // Three times 0.12 seconds were counted before the scene began, and the film began 0.05 seconds after the first number.
        Assert.True(scene > 0.33, $"Only {scene:0.00} seconds were counted.");
        Assert.Equal(scene - 0.05, (double)FaceOf(d)!["from"]!, 0.03);
        Assert.Null(FaceOf(d)!["start"]);
    });

    [Fact]
    public void A_camera_that_is_slower_than_the_scene_is_followed_from_its_first_picture_on() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        await FilmInTimeAsync(d, begins: scene => d.Face.Begins = d.Face.OnFilm(scene) + 0.3);
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.Null(FaceOf(d)!["from"]);
        Assert.Equal(0.3, (double)FaceOf(d)!["start"]!, 0.03);
    });

    [Fact]
    public void It_can_be_stopped_thrown_away_and_filmed_again() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        var vm = d.Vm;
        await KnownAsync(d);
        void Go(double seconds) { for (double t = 0; t < seconds - 1e-9; t += 0.05) vm.Tick(0.05); }

        // Thrown away on the way.
        Assert.Equal("Film", filming.FilmText);
        filming.Press(Key.R, ModifierKeys.None);
        Assert.Equal((FilmingState.Filming, "Stop", false, true), (filming.State, filming.FilmText, filming.CanChoose, filming.IsFilming));
        Go(0.6);
        string first = d.Face.Path!;
        Assert.True(File.Exists(first));
        filming.Press(Key.Escape, ModifierKeys.None);
        Assert.Equal((FilmingState.Ready, false), (filming.State, vm.IsPlaying));
        await d.UntilAsync(() => !File.Exists(first), "the film to go");
        Assert.Equal("drop", d.Face.Asked[^1]);
        Assert.NotNull(vm.Filming);

        // Stopped at once: too short to be of use.
        filming.Press(Key.R, ModifierKeys.None);
        filming.Press(Key.R, ModifierKeys.None);
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the end");
        Assert.Contains("too short", filming.StateText, StringComparison.Ordinal);
        Assert.Empty(Left(d.Face.Path));

        // Stopped before the scene ends: that much is kept.
        filming.Press(Key.R, ModifierKeys.None);
        Go(1);
        await Task.Delay(700);
        Go(0.1);
        filming.Press(Key.R, ModifierKeys.None);
        await d.UntilAsync(() => filming.State == FilmingState.Filmed, "the end; " + filming.StateText);
        Assert.Equal("Film again", filming.FilmText);
        string second = d.Face.Path!;
        // The next one takes its place.
        await FilmAsync(d);
        Assert.Equal(FilmingState.Filmed, filming.State);
        Assert.NotEqual(second, d.Face.Path);
        await d.UntilAsync(() => !File.Exists(second), "the film before to go");
        Assert.True(File.Exists(d.Face.Path));

        // Leaving with a film asks first.
        d.Messages.YesNoAnswer = false;
        filming.Press(Key.Escape, ModifierKeys.None);
        Assert.NotNull(vm.Filming);
        Assert.Contains("Leave without what you filmed?", d.Messages.Questions[^1], StringComparison.Ordinal);
        d.Messages.YesNoAnswer = true;
        filming.Press(Key.Escape, ModifierKeys.None);
        Assert.Null(vm.Filming);
        await vm.FilmingEnds;
        Assert.Empty(Left(d.Face.Path));
        Assert.False(Directory.Exists(d.At("lesson faces")));
        Assert.Equal((false, "The video is as it was."), (vm.Document!.IsChanged, vm.Status));
        Assert.True(d.Face.IsDisposed);
        // Without a film nothing is asked.
        int asked = d.Messages.Prompts;
        d.Do("filmFace");
        vm.Filming!.Press(Key.Escape, ModifierKeys.None);
        Assert.Equal((null, asked), (vm.Filming, d.Messages.Prompts));
    });

    [Fact]
    public void The_presenter_is_filmed_from_this_scene_until_the_video_ends() => Run(async d =>
    {
        var filming = await OpenAsync(d, Presented, 1);
        var vm = d.Vm;
        Assert.True(filming.IsPresenter);
        Assert.Equal("The presenter", Assert.Single(filming.Followers).Told);
        Assert.False(filming.HasSeveral);
        await KnownAsync(d);
        await d.SettleAsync();
        Assert.Equal((null, null), (vm.Live!.Scene, vm.Live.Name));
        double most = 0;
        vm.Moved += (_, _) => most = Math.Max(most, vm.Shuttle.At);
        var words = new List<string>();
        filming.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(filming.Words)) words.Add(filming.Words); };
        await FilmAsync(d);
        Assert.InRange(most, vm.Laid!.Duration - 0.1, vm.Laid.Duration);
        // What is said is what is said in the scene that plays; afterwards it is this scene's again.
        Assert.Contains("Hello out there.", words);
        Assert.Equal((1, ""), (vm.Scene_, filming.Words));
        await d.UntilAsync(() => d.Face.Asked[^1].StartsWith("read", StringComparison.Ordinal), "the reading");
        Assert.StartsWith(FormattableString.Invariant($"read {vm.Laid.Duration:0.0} s from "), d.Face.Asked[^1], StringComparison.Ordinal);
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        Assert.Contains("faces/face-1.mp4", Json(d)["presenter"]!["face"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("The presenter follows your face", vm.Status, StringComparison.Ordinal);

        // From a later scene on, the film begins there in the video.
        await d.SettleAsync();
        vm.SelectScene(3);
        d.Do("filmFace");
        await d.UntilAsync(() => vm.Filming!.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        await d.SettleAsync();
        await FilmInTimeAsync(d);
        double begins = vm.Laid.Starts[2];
        Assert.Equal(FormattableString.Invariant($"read {vm.Laid.Duration:0.0} s from {begins:0.0}"), d.Face.Asked[^1]);
        vm.Filming!.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        Assert.Equal(begins, (double)Json(d)["presenter"]!["face"]!["start"]!, 0.002);
        // There is one film for the presenter: this one took the place of the one before.
        Assert.Contains("faces/face-2.mp4", Json(d)["presenter"]!["face"]!.ToJsonString(), StringComparison.Ordinal);
    });

    [Fact]
    public void Who_follows_and_what_of_it_can_be_chosen() => Run(async d =>
    {
        string json = Talk.Replace("\"rig\": \"sample:kid\"", "\"face\": { \"clip\": \"old.mp4\", \"strength\": 1.4, \"only\": [\"head\", \"mouth\"] }, \"rig\": \"sample:kid\"", StringComparison.Ordinal);
        File.WriteAllBytes(d.At("old.mp4"), new byte[] { 1 });
        var filming = await OpenAsync(d, json);
        var vm = d.Vm;
        Assert.Equal(new[] { "maya", "leo" }, filming.Followers.Select(f => f.Told));
        Assert.True(filming.HasSeveral);
        await KnownAsync(d);
        filming.Follower = filming.Followers[1];
        Assert.Equal((1, "leo", 1.4), (vm.Live!.Scene, vm.Live.Name, vm.Live.Film.Strength));
        Assert.Equal(new[] { "head", "mouth" }, vm.Live.Film.Only);
        filming.Mouth = false;
        Assert.Equal(new[] { "head" }, vm.Live!.Film.Only);
        filming.Follower = filming.Followers[0];
        Assert.Equal(new[] { "head", "eyes", "brows" }, vm.Live!.Film.Only);
        // The voice belongs to the times of the scene: chosen before, and not after a film was made.
        Assert.True(filming.CanChooseVoice && filming.WithVoice);
        filming.WithVoice = false;
        Assert.False(vm.Voice);
        await d.SettleAsync();
        await FilmAsync(d);
        Assert.True(filming.CanChoose && !filming.CanChooseVoice);
        filming.WithVoice = true;
        Assert.False(vm.Voice);
        // Somebody else gets it after all.
        filming.Follower = filming.Followers[1];
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        Assert.Null(FaceOf(d));
        var face = FaceOf(d, "leo")!;
        Assert.Equal((1.4, "[\"head\"]"), ((double)face["strength"]!, face["only"]!.ToJsonString()));
        // The choice of the last time is kept.
        d.Do("filmFace");
        Assert.False(vm.Filming!.Mouth);
    });

    [Fact]
    public void Another_camera_can_be_chosen_and_a_face_be_learnt_again() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        Assert.Equal(d.Face.All, filming.Cameras);
        Assert.False(filming.Actions["again"].CanExecute());
        await KnownAsync(d);
        filming.Press(Key.L, ModifierKeys.None);
        Assert.Equal("again", d.Face.Asked[^1]);
        d.Face.See(LiveFaceState.Looking);
        await d.UntilAsync(() => !filming.Actions["film"].CanExecute(), "the face to be forgotten");
        filming.Camera = "Desk camera";
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the other camera");
        Assert.Equal(new[] { "close", "open Desk camera" }, d.Face.Asked.TakeLast(2));
        Assert.Equal(("Desk camera", "Looking for your face..."), (filming.Camera, filming.StateText));
        // One that is plugged in is in the list when it is opened.
        d.Face.All.Add("New camera");
        await filming.ReadCamerasAsync();
        Assert.Equal(3, filming.Cameras.Count);
        // It is remembered for the next time.
        filming.Press(Key.Escape, ModifierKeys.None);
        d.Do("filmFace");
        await d.UntilAsync(() => d.Vm.Filming!.State == FilmingState.Ready, "the camera");
        Assert.Equal("open Desk camera", d.Face.Asked[^1]);
    });

    [Fact]
    public void Without_a_camera_it_says_why_and_can_be_tried_again() => Run(async d =>
    {
        d.Face.OpensNot = "This computer has no camera, or it is turned off.";
        var filming = await OpenAsync(d);
        Assert.Equal((FilmingState.Failed, d.Face.OpensNot), (filming.State, filming.StateText));
        Assert.True(filming.IsFailed && filming.CanChoose);
        Assert.False(filming.Actions["film"].CanExecute());
        d.Face.OpensNot = null;
        filming.Actions["retry"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        Assert.False(filming.Actions["retry"].CanExecute());

        // Unplugged while it films.
        await KnownAsync(d);
        filming.Actions["film"].Execute();
        d.Vm.Tick(0.3);
        d.Face.Fail("The camera was unplugged or turned off.");
        await d.UntilAsync(() => filming.State == FilmingState.Failed, "the end");
        Assert.Equal((false, "The camera was unplugged or turned off."), (d.Vm.IsPlaying, filming.StateText));
        await d.UntilAsync(() => Left(d.Face.Path).Length == 0, "the film to go");

        // It cannot film, it cannot end the film, and it films nothing.
        filming.Actions["retry"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        d.Face.FilmsNot = "The disk is full.";
        filming.Actions["film"].Execute();
        Assert.Equal((FilmingState.Failed, "The disk is full."), (filming.State, filming.StateText));
        d.Face.FilmsNot = null;
        filming.Actions["retry"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        d.Face.EndsNot = "The video encoder did not answer any more.";
        await FilmAsync(d);
        Assert.Equal((FilmingState.Ready, d.Face.EndsNot), (filming.State, filming.StateText));
        (d.Face.EndsNot, d.Face.Begins) = (null, null);
        await FilmAsync(d);
        Assert.Equal(FilmingState.Ready, filming.State);
        Assert.Contains("No picture came from the camera", filming.StateText, StringComparison.Ordinal);
        Assert.Empty(Left(d.Face.Path));
        // It can go on from there.
        d.Face.Begins = 0;
        await FilmAsync(d);
        Assert.Equal(FilmingState.Filmed, filming.State);
    });

    [Fact]
    public void What_was_filmed_stays_though_the_camera_goes() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        await FilmAsync(d);
        await d.UntilAsync(() => filming.StateText.StartsWith("This is how it will be", StringComparison.Ordinal), "the film to be read");
        string film = d.Face.Path!;
        // Another camera is chosen: the film is there until a new one is begun.
        filming.Camera = "Desk camera";
        await d.UntilAsync(() => d.Face.Asked[^1] == "open Desk camera" && filming.Camera == "Desk camera", "the other camera");
        Assert.Equal(FilmingState.Filmed, filming.State);
        Assert.False(filming.Actions["film"].CanExecute());
        await KnownAsync(d);
        // It is unplugged.
        d.Face.Fail("The camera was unplugged or turned off.");
        await d.UntilAsync(() => filming.IsFailed, "the end of the camera");
        Assert.Equal((FilmingState.Filmed, "The camera was unplugged or turned off. What you filmed is still here."), (filming.State, filming.StateText));
        Assert.False(filming.Actions["film"].CanExecute());
        Assert.True(filming.Actions["retry"].CanExecute() && filming.Actions["watch"].CanExecute() && filming.Actions["done"].CanExecute());
        d.Face.OpensNot = "The camera is used by another program.";
        filming.Actions["retry"].Execute();
        await d.UntilAsync(() => filming.StateText.StartsWith("The camera is used", StringComparison.Ordinal), "the answer");
        Assert.True(File.Exists(film));
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.NotNull(FaceOf(d));
        Assert.Single(Directory.GetFiles(d.At("lesson faces")));
    });

    [Fact]
    public void A_film_in_which_the_face_cannot_be_followed_is_not_put_in() => Run(async d =>
    {
        d.Face.Trouble = "no face was found in it";
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        await FilmAsync(d);
        await d.UntilAsync(() => filming.StateText.StartsWith("Your face cannot be followed", StringComparison.Ordinal), "what was found");
        Assert.False(filming.Actions["done"].CanExecute());
        // It is of no use, so nothing is asked about it.
        int asked = d.Messages.Prompts;
        filming.Press(Key.Escape, ModifierKeys.None);
        Assert.Equal((null, asked), (d.Vm.Filming, d.Messages.Prompts));
        await d.Vm.FilmingEnds;
        Assert.Empty(Left(d.Face.Path));
    });

    [Fact]
    public void It_is_put_in_once_it_is_read_and_the_waiting_can_be_ended() => Run(async d =>
    {
        var read = new TaskCompletionSource();
        d.Face.Reading = read.Task;
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        await FilmAsync(d);
        filming.Press(Key.Enter, ModifierKeys.Control);
        Assert.Equal(FilmingState.Saving, filming.State);
        await Task.Delay(30);
        Assert.Null(FaceOf(d));
        filming.Press(Key.Escape, ModifierKeys.None);
        Assert.Equal(FilmingState.Filmed, filming.State);
        filming.Press(Key.Enter, ModifierKeys.Control);
        read.SetResult();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.NotNull(FaceOf(d));
        Assert.Single(Directory.GetFiles(d.At("lesson faces")));
    });

    [Fact]
    public void What_cannot_be_kept_is_told_and_the_film_stays() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        await FilmAsync(d);
        // A file stands where the folder should be.
        File.WriteAllText(d.At("lesson faces"), "");
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => d.Messages.Errors.Count > 0, "what went wrong");
        await d.UntilAsync(() => filming.State == FilmingState.Filmed, "the film to be there again");
        Assert.StartsWith("The film could not be put into the video.", d.Messages.Errors[0], StringComparison.Ordinal);
        Assert.True(File.Exists(d.Face.Path));
        Assert.Null(FaceOf(d));
        File.Delete(d.At("lesson faces"));
        filming.Actions["done"].Execute();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.NotNull(FaceOf(d));
    });

    [Fact]
    public void Where_it_cannot_be_done_it_is_said_why() => Run(async d =>
    {
        // Nobody on a card.
        await d.OpenAsync(Talk);
        d.Vm.SelectScene(1);
        d.Do("filmFace");
        Assert.Null(d.Vm.Filming);
        Assert.StartsWith("Nobody in this scene can follow your face.", Assert.Single(d.Messages.Told), StringComparison.Ordinal);
        Assert.Empty(d.Face.Asked);
        // Turned off by the organisation.
        d.Vm.SelectScene(2);
        d.Services.NewFaceCamera = null;
        d.Do("filmFace");
        Assert.Null(d.Vm.Filming);
        Assert.Equal("Your organisation has turned off recording a camera.", d.Messages.Told[^1]);
    });

    [Fact]
    public void A_video_without_a_file_is_saved_first() => Run(async d =>
    {
        Assert.True(d.Vm.NewFrom(d.Vm.Templates[0]));
        Assert.True(d.Vm.Edit("A talk", c =>
        {
            foreach (string name in c.Select(x => x.Key).ToList()) c.Remove(name);
            foreach (var (name, value) in SceneEdits.Read(Talk)) c[name] = value?.DeepClone();
        }), d.Vm.Status);
        await d.SettleAsync();
        d.Vm.SelectScene(2);
        d.Files.SaveFilePath = null;
        d.Do("filmFace");
        Assert.Null(d.Vm.Filming);
        d.Files.SaveFilePath = d.At("new.video.json");
        d.Do("filmFace");
        await d.UntilAsync(() => d.Vm.Filming?.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        await FilmAsync(d);
        d.Vm.Filming!.Actions["done"].Execute();
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.True(File.Exists(d.At("new faces/face-1.mp4")));
    });

    [Fact]
    public void The_camera_goes_off_with_the_video_and_the_window() => Run(async d =>
    {
        var filming = await OpenAsync(d);
        await KnownAsync(d);
        filming.Actions["film"].Execute();
        d.Vm.Tick(0.4);
        // Another video is opened: this one is left, with nothing to be asked, as the film was not finished.
        Assert.True(d.Vm.OpenFile(d.Saved("other.video.json", Talk)));
        Assert.Null(d.Vm.Filming);
        await d.Vm.FilmingEnds;
        Assert.True(d.Face is { IsOpen: false, IsDisposed: true });
        await d.UntilAsync(() => Left(d.Face.Path).Length == 0, "the film to go");
        Assert.False(d.Vm.IsPlaying);

        // While the camera is still being opened.
        await d.SettleAsync();
        d.Vm.SelectScene(2);
        var opens = new TaskCompletionSource();
        d.Face.Opening = opens.Task;
        d.Do("filmFace");
        await Task.Delay(20);
        Assert.Equal(FilmingState.Opening, d.Vm.Filming!.State);
        d.Vm.Dispose();
        opens.SetResult();
        await d.Vm.FilmingEnds;
        Assert.Null(d.Vm.Live);
    });

    [Fact]
    public void Marks_and_playing_over_and_over_belong_to_the_editor() => Run(async d =>
    {
        await d.OpenAsync(Talk);
        var vm = d.Vm;
        double start = vm.Laid!.Starts[1], end = start + vm.Laid.Lengths[1];
        vm.JumpTo(start + 0.5);
        d.Do("in");
        vm.JumpTo(start + 1);
        d.Do("out");
        vm.Loop = true;
        d.Do("filmFace");
        await KnownAsync(d);
        double most = 0;
        vm.Moved += (_, _) => most = Math.Max(most, vm.Shuttle.At);
        await FilmAsync(d);
        Assert.Equal(FilmingState.Filmed, vm.Filming!.State);
        Assert.InRange(most, end - 0.1, end);
        vm.Filming.Press(Key.Escape, ModifierKeys.None);
        // They are there as before.
        Assert.Equal((false, true), (vm.Shuttle.Whole, vm.Loop));
        Assert.Equal(start + 0.5, vm.Shuttle.In!.Value, 0.04);
        Assert.Equal(start + 1, vm.Shuttle.Out!.Value, 0.04);
    });

    // ------------------------------------------------------------------ from the camera to the video

    /// <summary>A camera with a drawn person before it, in real time: 20 pictures a second, filmed into real files.</summary>
    private sealed class DrawnCamera : ILiveCamera, IDisposable
    {
        private const int W = 640, H = 480, Rate = 20;
        private const double Still = 1.7;
        /// <summary>The picture to which it goes back once all were shown.</summary>
        private const int Back = 3 * Rate;
        private readonly byte[][] _pictures;
        private volatile CameraFile? _file;
        private volatile TrackClock _clock = new();
        private volatile bool _on;
        private Thread? _gives;
        private long _begun;

        public DrawnCamera(double seconds)
        {
            var room = DrawnHead.Room(W, H);
            _pictures = new byte[(int)(seconds * Rate)][];
            Parallel.For(0, _pictures.Length, i =>
            {
                var px = DrawnHead.Picture(room, W, H, DrawnPerson.All[0], Does(i / (double)Rate), 2, i + 1);
                var made = new byte[W * H * 3 / 2];
                for (int p = 0, o = 0; p < W * H; p++, o += 4) made[p] = (byte)(px[o] * 0.114 + px[o + 1] * 0.587 + px[o + 2] * 0.299 + 0.5);
                made.AsSpan(W * H).Fill(128);
                _pictures[i] = made;
            });
        }

        private static DrawnFace Does(double t) => t < Still ? DrawnHead.Speaking(t * 0.5, W, H, 74, 0.12) with { EyeL = 1, EyeR = 1, BrowL = 0, BrowR = 0, Mouth = 0 } : DrawnHead.Speaking(t - Still, W, H, 74, Math.Clamp((t - Still) / 0.6, 0.12, 1));

        /// <summary>A moment of the time itself, in seconds since the first picture.</summary>
        public double Since(long ticks) => TrackClock.Seconds(ticks - _begun);

        /// <summary>When the first picture was taken that is in the film.</summary>
        public double Filmed { get; private set; } = double.NaN;

        /// <summary>What the person did at a moment of the time itself.</summary>
        public DrawnFace At(long ticks) => Does(Shown(Since(ticks) * Rate) / Rate);

        /// <summary>
        /// Which picture is seen when so many have gone by. A busy computer may take long until the film begins, and the person goes
        /// on moving all that time: once all pictures were shown, they are shown backwards, then forwards again, and so on.
        /// </summary>
        private double Shown(double gone)
        {
            double last = _pictures.Length - 1, way = last - Back, over = (gone - last) % (2 * way);
            return gone <= last ? gone : over < way ? last - over : Back + over - way;
        }

        public Task<IReadOnlyList<string>> CamerasAsync() => Task.FromResult<IReadOnlyList<string>>(new[] { "Drawn" });

        public Task<string> OpenAsync(string? name, VideoResolution size, Action<CameraPicture> seen, Action<Exception> failed)
        {
            _on = true;
            _begun = TrackClock.Now;
            _gives = new Thread(() =>
            {
                for (int i = 0; _on; i++)
                {
                    while (_on && TrackClock.Seconds(TrackClock.Now - _begun) < i / (double)Rate) Thread.Sleep(1);
                    var picture = _pictures[(int)Shown(i)];
                    long at = _begun + (long)(i / (double)Rate * System.Diagnostics.Stopwatch.Frequency);
                    if (_file is { } file && _clock.During(at) is { } moment)
                    {
                        if (double.IsNaN(Filmed)) Filmed = i / (double)Rate;
                        file.Add(picture, moment);
                    }
                    seen(new CameraPicture(picture, W, H, at));
                }
            }) { IsBackground = true };
            _gives.Start();
            return Task.FromResult("Drawn");
        }

        public void Film(string path, TrackClock clock) => (_clock, _file) = (clock, new CameraFile(path, W, H, Rate, 4_000_000));
        public Task<(double Start, double Seconds)?> CutAsync(double seconds) => Interlocked.Exchange(ref _file, null) is { } file ? file.FinishAsync(seconds) : Task.FromResult<(double Start, double Seconds)?>(null);
        public Task CloseAsync() { _on = false; _gives?.Join(); return Task.CompletedTask; }
        public void Dispose() => _on = false;
    }

    [Fact]
    public void The_character_does_in_the_video_what_was_done_at_that_moment()
    {
        // It films for real while time goes by. On a very busy computer such a film has gaps; then it is made once more, and a mistake comes again.
        for (int k = 1; ; k++)
        {
            try { Run(DoesWhatWasDoneAsync); return; }
            catch (Xunit.Sdk.XunitException ex) when (k < 3) { output.WriteLine($"film {k}: {ex.Message}"); }
        }
    }

    private static async Task DoesWhatWasDoneAsync(StudioDesk d)
    {
        var drawn = new DrawnCamera(8);
        d.Services.NewFaceCamera = () => new FaceCamera(drawn);
        d.Services.Count = TimeSpan.FromMilliseconds(100);
        var vm = d.Vm;
        await d.OpenAsync(Talk);
        vm.SelectScene(2);
        await d.SettleAsync();
        d.Do("filmFace");
        var filming = vm.Filming!;
        await d.UntilAsync(() => filming.Actions["film"].CanExecute(), "the face to be learnt");
        filming.Actions["film"].Execute();
        await d.UntilAsync(() => filming.State == FilmingState.Filming, "the film");
        // The window's clock, and at each of its pictures: which moment of the scene is seen, and which moment it is.
        double start = vm.Laid!.Starts[1];
        var seen = new List<(double Scene, long Before, long Now)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (double last = 0; filming.State == FilmingState.Filming;)
        {
            await Task.Delay(8);
            long before = TrackClock.Now;
            double now = clock.Elapsed.TotalSeconds;
            vm.Tick(now - last);
            last = now;
            if (vm.IsPlaying) seen.Add((vm.Shuttle.At - start, before, TrackClock.Now));
        }
        await d.UntilAsync(() => filming.State == FilmingState.Filmed, "the end; " + filming.StateText);
        await d.UntilAsync(() => filming.StateText.StartsWith("This is how it will be", StringComparison.Ordinal) || filming.StateText.StartsWith("Your face", StringComparison.Ordinal), "the film to be read");
        Assert.StartsWith("This is how it will be", filming.StateText, StringComparison.Ordinal);

        // What the character does at a moment of the scene is what the person did when that moment was seen: not a tenth of a second sooner or later.
        var some = seen.Where(s => s.Scene is > 0.3 and < 2.4).ToList();
        Assert.True(some.Count > 15, $"The window drew itself {some.Count} times.");
        Assert.True(some.Max(s => drawn.At(s.Now).Turn) - some.Min(s => drawn.At(s.Now).Turn) > 4, "There is nothing to compare: the person did not move.");
        var does = some.Select(s => vm.Live!.Now(s.Scene).Turn).ToArray();
        // How far it is off when the person had done it so much later, with how wide the movement is left out: that says when, and nothing else.
        double Off(double late)
        {
            var did = some.Select(s => drawn.At(s.Now + (long)(late * System.Diagnostics.Stopwatch.Frequency)).Turn).ToArray();
            double ma = did.Average(), mb = does.Average(), wide = did.Zip(does, (a, b) => (a - ma) * (b - mb)).Sum() / did.Sum(a => (a - ma) * (a - ma));
            return did.Zip(does, (a, b) => Math.Abs(wide * (a - ma) - (b - mb))).Average();
        }
        double late = Enumerable.Range(-10, 21).Select(i => i * 0.02).MinBy(Off);
        Assert.InRange(late, -0.09, 0.09);
        Assert.True(Off(late) < 1, $"{Off(late):0.0} degrees off");

        filming.Actions["done"].Execute();
        await d.UntilAsync(() => vm.Filming is null, "the way back");
        await vm.FilmingEnds;
        // In the file: the film, and where it begins. The preview draws it as any other film, and the check has nothing against it.
        var face = FaceOf(d)!;
        double Begun(Func<(double Scene, long Before, long Now), long> when) => seen.Select(s => drawn.Since(when(s)) - s.Scene).Order().ElementAt(seen.Count / 2) - drawn.Filmed;
        Assert.InRange((double)face["from"]!, Begun(s => s.Before) - 0.02, Begun(s => s.Now) + 0.02);
        byte[]? shown = null;
        vm.Drawn += (px, _, _) => shown = px;
        await d.SettleAsync();
        Assert.Null(vm.PreviewNote);
        async Task<byte[]> ShownAsync(double local) { shown = null; vm.JumpTo(vm.Laid!.Starts[1] + local); await d.UntilAsync(() => shown is not null, "a picture"); await Task.Delay(50); return shown!; }
        var with = await ShownAsync(1.4);
        d.Do("undo");
        await d.SettleAsync();
        Assert.True(Apart(with, await ShownAsync(1.4)) > 60);
        Assert.Empty(d.Messages.Errors);
    }

    // ------------------------------------------------------------------ the window

    private static IEnumerable<DependencyObject> Below(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var child = VisualTreeHelper.GetChild(o, i);
            yield return child;
            foreach (var d in Below(child)) yield return d;
        }
    }

    private static IEnumerable<Control> Controls(FilmingView layer) => Below(layer).OfType<Control>().Where(c => c is ButtonBase or ComboBox && c.IsVisible && c.TemplatedParent is null);

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void The_layer_draws_itself_in_every_theme(ThemeVariant variant) => Run(async d =>
    {
        await d.OpenAsync(Presented.Replace("\"onCards\": true", "\"onCards\": true, \"corner\": \"bottom-right\"", StringComparison.Ordinal));
        using var w = StudioViewTests.Show(d, variant);
        d.Vm.SelectScene(2);
        d.Do("filmFace");
        var (filming, layer) = (d.Vm.Filming!, w.Named<FilmingView>("FilmLayer"));
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        d.Face.See(LiveFaceState.Learning);
        await d.SettleAsync();
        await Task.Delay(60);
        w.Snapshot("film-learning", variant);
        await KnownAsync(d);
        d.Face.See(LiveFaceState.Following, Turned(20) with { Tilt = 8, Mouth = 0.7, BrowL = 0.8, BrowR = 0.8 });
        await d.UntilAsync(() => ((NewestPicture)layer.FindName("Own")).HasPicture && ((NewestPicture)layer.FindName("Scene")).HasPicture, "the two pictures");
        await Task.Delay(150);
        w.Snapshot("film-ready", variant);
        // Everything that can be pressed has a name and a tip.
        foreach (var c in Controls(layer))
        {
            string name = AutomationProperties.GetName(c);
            Assert.True(name.Length > 0, $"a {c.GetType().Name} ({c.Name}) has no name");
            Assert.True(c.ToolTip is string { Length: > 0 }, $"\"{name}\" does not say what it does");
        }

        d.Services.Count = TimeSpan.FromSeconds(30);
        filming.Press(Key.Escape, ModifierKeys.None);
        await d.Vm.FilmingEnds;
        d.Do("filmFace");
        filming = d.Vm.Filming!;
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        filming.Actions["film"].Execute();
        Assert.Equal((FilmingState.Counting, "3"), (filming.State, filming.CountText));
        await Task.Delay(100);
        w.Snapshot("film-count", variant);
        // She is still seen, and does what the face does.
        Assert.InRange(d.Vm.Shuttle.At, d.Vm.Laid!.Starts[1] + 0.3, d.Vm.Laid.Starts[1] + d.Vm.Laid.Lengths[1]);
        d.Face.Fail("The camera was unplugged or turned off.");
        await d.UntilAsync(() => filming.State == FilmingState.Failed, "the end");
        w.Snapshot("film-failed", variant);
        Assert.False(((NewestPicture)layer.FindName("Own")).HasPicture);
        filming.Press(Key.Escape, ModifierKeys.None);
        await d.Vm.FilmingEnds;

        d.Services.Count = TimeSpan.Zero;
        d.Do("filmFace");
        filming = d.Vm.Filming!;
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        await FilmAsync(d, i => Turned(20 * Math.Sin(i * 0.4)));
        await d.UntilAsync(() => filming.IsRead, "the film to be read");
        await Task.Delay(60);
        w.Snapshot("film-filmed", variant);
    });

    [Fact]
    public void In_the_smallest_window_everything_is_still_there() => Run(async d =>
    {
        // Two to choose from, and a long text.
        await d.OpenAsync(Presented.Replace("Hello out there.", string.Join(" ", Enumerable.Repeat("Hello out there, this is a longer text.", 9)), StringComparison.Ordinal));
        using var w = StudioViewTests.Show(d, ThemeVariant.ModernLight, 980, 600);
        d.Vm.SelectScene(2);
        d.Do("filmFace");
        var (filming, layer) = (d.Vm.Filming!, w.Named<FilmingView>("FilmLayer"));
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        await KnownAsync(d);
        await d.SettleAsync();
        filming.Actions["film"].Execute();
        d.Vm.Tick(0.5);
        await Task.Delay(60);
        w.Snapshot("film-small", ThemeVariant.ModernLight);
        var scene = (NewestPicture)layer.FindName("Scene");
        Assert.True(scene.ActualHeight > 200, $"The scene is {scene.ActualHeight:0} high.");
        foreach (var c in Controls(layer))
        {
            var at = c.TransformToAncestor(layer).TransformBounds(new Rect(c.RenderSize));
            Assert.True(at.Left >= 0 && at.Right <= 980.5, $"{AutomationProperties.GetName(c)} ends at {at.Right:0}");
        }
        // The words go along with the scene.
        var said = (ScrollViewer)layer.FindName("Said");
        Assert.True(said.ScrollableHeight > 20);
        for (double t = 0; t < d.Vm.Laid!.Lengths[1] / 2; t += 0.25) d.Vm.Tick(0.25);
        w.Lay();
        Assert.InRange(said.VerticalOffset / said.ScrollableHeight, 0.4, 0.65);
    });

    [Fact]
    public void The_keys_belong_to_the_layer_while_it_is_open() => Run(async d =>
    {
        await d.OpenAsync(Talk);
        using var w = StudioViewTests.Show(d);
        d.Vm.SelectScene(2);
        d.Do("filmFace");
        var (filming, layer) = (d.Vm.Filming!, w.Named<FilmingView>("FilmLayer"));
        await d.UntilAsync(() => filming.State == FilmingState.Ready, "the camera");
        Assert.Equal(Visibility.Visible, layer.Visibility);
        await KnownAsync(d);
        await d.SettleAsync();
        string text = d.Vm.Document!.Text;
        // A list, a tick box and a button keep the keys they need; R films wherever the focus is.
        var box = (ComboBox)layer.FindName("WhoBox");
        Assert.False(w.View.Press(Key.Down, ModifierKeys.None, box));
        Assert.False(w.View.Press(Key.Space, ModifierKeys.None, layer.FindName("Film")));
        Assert.False(w.View.Press(Key.Tab, ModifierKeys.None, box));
        Assert.True(w.View.Press(Key.R, ModifierKeys.None, box));
        Assert.True(filming.IsFilming);
        // Nothing of the editor under it: S would split the scene there, Delete would take something out.
        Assert.False(w.View.Press(Key.S, ModifierKeys.None, null));
        Assert.False(w.View.Press(Key.Delete, ModifierKeys.None, null));
        Assert.Equal(text, d.Vm.Document.Text);
        Assert.True(w.View.Press(Key.Escape, ModifierKeys.None, box));
        Assert.Equal(FilmingState.Ready, filming.State);
        // Space means something once there is a film.
        Assert.True(w.View.Press(Key.Space, ModifierKeys.None, null));
        Assert.False(d.Vm.IsPlaying);
        await FilmAsync(d);
        Assert.True(w.View.Press(Key.Space, ModifierKeys.None, null));
        Assert.True(d.Vm.IsPlaying);
        Assert.True(w.View.Press(Key.Escape, ModifierKeys.None, null));
        Assert.False(d.Vm.IsPlaying);
        Assert.NotNull(d.Vm.Filming);
        Assert.True(w.View.Press(Key.Enter, ModifierKeys.Control, null));
        await d.UntilAsync(() => d.Vm.Filming is null, "the way back");
        Assert.NotEqual(Visibility.Visible, layer.Visibility);
        Assert.False(((NewestPicture)layer.FindName("Own")).HasPicture);
        // The tips say the keys that do the same.
        Assert.Equal(("R", "Space", "Ctrl+Enter"), (FilmingViewModel.KeysOf("film"), FilmingViewModel.KeysOf("watch"), FilmingViewModel.KeysOf("done")));
    });

    [Fact]
    public void It_is_offered_where_the_characters_settings_are() => Run(async d =>
    {
        await d.OpenAsync(Presented);
        var vm = d.Vm;
        vm.SelectScene(1);
        Assert.False(vm.OffersFilming);
        vm.Part = vm.Parts.First(p => p.Path == "presenter");
        Assert.True(vm.OffersFilming);
        vm.SelectScene(2);
        vm.Part = vm.Parts[0];
        Assert.True(vm.OffersFilming);
        vm.Part = vm.Parts.First(p => p.Path == "");
        Assert.False(vm.OffersFilming);
        // From the presenter's settings it is the presenter that is meant.
        vm.SelectScene(1);
        vm.Side = StudioSide.Settings;
        vm.Part = vm.Parts.First(p => p.Path == "presenter");
        d.Do("filmFace");
        Assert.True(vm.Filming!.IsPresenter);
    });
}
