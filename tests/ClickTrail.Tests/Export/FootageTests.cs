using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What is drawn and heard of a recorded screen: the right picture at each moment, the pointer on its place, the ring on its frame, the sound in step.</summary>
[Collection("Made screen")]
public class FootageTests
{
    private readonly string _made;
    public FootageTests(MadeFiles made) => _made = made.Folder;

    private string P(string file) => Path.Combine(_made, file);

    private ScreenRecording Recording(bool pointer = true, bool sounds = false, bool camera = false) => new()
    {
        Clip = P("screen.mp4"), Pointer = pointer ? P("pointer.json") : null, Typing = new() { new[] { MadeScreen.TypeFrom, MadeScreen.TypeTo } },
        Microphone = sounds ? new RecordedSound { File = P("voice.wav") } : null, Computer = sounds ? new RecordedSound { File = P("computer.wav") } : null,
        Camera = camera ? new RecordedCamera { File = P("camera.mp4"), RoomAt = new[] { 0.0, 1.2 } } : null,
    };

    /// <summary>A video whose frame is the recorded screen and nothing else, pixel for pixel.</summary>
    internal static VideoComposition Bare(ScreenRecording recording, params Scene[] scenes)
    {
        var c = new VideoComposition { ScreenRecordings = new() { recording }, Scenes = scenes.ToList() };
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.Padding, c.Canvas.CornerRadius, c.Canvas.Shadow, c.Canvas.ProgressBar) = (MadeScreen.Width, MadeScreen.Height, 0, 0, false, false);
        c.Canvas.Captions = false;
        return c;
    }

    internal static Scene Shot(double from, double to, Action<Scene>? more = null)
    {
        var s = new Scene { Kind = SceneKind.Footage, Transition = TransitionKind.Cut, Footage = new FootageStretch { From = from, To = to } };
        more?.Invoke(s);
        return s;
    }

    internal static CompositionRenderer Drawer(VideoComposition c, bool keep = false)
    {
        Assert.Empty(c.Validate());
        return new CompositionRenderer(new CompositionTimeline(c, null, null), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = keep };
    }

    private static double Apart(byte[] a, byte[] b, int x, int y, int w, int h)
    {
        long sum = 0;
        for (int row = y; row < y + h; row++)
            for (int i = (row * MadeScreen.Width + x) * 4, end = i + w * 4; i < end; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)(w * h * 4);
    }

    [Fact]
    public async Task Every_moment_shows_its_own_picture_also_when_drawers_take_runs_of_frames_in_turn()
    {
        // Text is typed from 4.4 s on: another letter every four frames.
        var c = Bare(Recording(pointer: false), Shot(4.2, 7.2));
        var drawers = new[] { Drawer(c), Drawer(c), Drawer(c) };
        try
        {
            int n = 0;
            foreach (int run in new[] { 0, 1, 2, 5, 4, 3, 9, 7 })
                for (int k = 0; k < 8; k += 3, n++)
                {
                    int frame = run * 9 + k;
                    var drawn = await drawers[run % 3].RenderAsync(frame);
                    double t = 4.2 + frame / 30.0;
                    double Off(double at) => Apart(drawn, MadeScreen.Pixels(MadeScreen.Width, MadeScreen.Height, dc => MadeScreen.Draw(dc, at)), 450, 300, 380, 38);
                    double own = Off(Math.Floor(t * 30 + 1e-6) / 30 + 1e-4);
                    Assert.True(own < 4, $"frame {frame}: {own:0.00} from the picture of its moment");
                    if (t is > 4.7 and < 7.1) Assert.True(own < Off(t - 0.2) && own < Off(t + 0.2), $"frame {frame} shows another moment");
                }
            Assert.True(n > 20);
        }
        finally { foreach (var d in drawers) d.Dispose(); }
    }

    [Fact]
    public async Task Described_frames_are_the_drawn_ones_with_everything_on()
    {
        var c = new VideoComposition { ScreenRecordings = new() { Recording(camera: true) }, Pointer = new PointerStyle { Highlight = "accent", HideTyping = true } };
        c.Canvas.Resolution = "VGA";
        c.Webcam = new WebcamLayer { Layout = WebcamLayout.Bubble, Background = WebcamBackground.Blur };
        c.Scenes.Add(Shot(1, 6, s =>
        {
            s.Zooms.Add(new Zoom { Start = 1, End = 3, X = 300, Y = 200, Width = 640, Height = 360 });
            s.Overlays.Add(new Overlay { Type = OverlayType.Cover, X = 120, Y = 300, Width = 220, Height = 34, Start = 0 });
            s.Overlays.Add(new Overlay { Type = OverlayType.Blur, X = 90, Y = 470, Width = 210, Height = 34, Start = 0 });
            s.Overlays.Add(new Overlay { Type = OverlayType.Magnifier, Start = 2.5, End = 4, Width = 160 });
            s.SpeedUps.Add(new SpeedUp { Start = 3.5, End = 4.5, Rate = 3, Ramp = 0.2 });
            s.Freezes.Add(new FreezeFrame { At = 2, Seconds = 0.5 });
        }));
        c.Scenes.Add(Shot(6, 9, s => { s.Transition = TransitionKind.Fade; s.Webcam = new WebcamLayer { Layout = WebcamLayout.Side, Background = WebcamBackground.Remove }; }));
        using var a = Drawer(c, keep: true);
        using var b = Drawer(c, keep: true);
        var t = new CompositionTimeline(c, null, null);
        var said = new Dictionary<int, byte[]>();
        for (int frame = 0; frame < 210; frame += 7)
        {
            var (described, drawn) = await a.BothAsync(frame);
            said[frame] = described!;
            // While one scene fades into the next, the two are mixed pixel by pixel: only what they are made from is described.
            if (t.At(frame / 30.0) is (> 0, var local) && local < 0.8) continue;
            Assert.True(described is not null && described.AsSpan().SequenceEqual(drawn), $"frame {frame} is not what was described");
        }
        // Another drawer, going backwards, says the same of each.
        foreach (int frame in said.Keys.OrderDescending())
        {
            var again = (await b.BothAsync(frame)).Described;
            Assert.True(said[frame].AsSpan().SequenceEqual(again), $"frame {frame} is described in another way");
        }
        // Frames that differ say so.
        Assert.NotEqual(await a.DescribeAsync(30), await a.DescribeAsync(33));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void The_smoothed_pointer_is_exactly_on_the_place_at_each_press_and_never_lags(double smooth)
    {
        var track = MadeScreen.Pointer();
        var path = new PointerPath(track, smooth);
        foreach (var press in track.Presses)
        {
            var at = path.At(press.At)!.Value;
            Assert.True(Math.Abs(at.X - press.X) < 1e-6 && Math.Abs(at.Y - press.Y) < 1e-6, $"{press.Name}: {at}");
            // It has arrived a moment before and stays a moment after.
            Assert.True(path.At(press.At - 0.03)!.Value is var near && Math.Abs(near.X - press.X) + Math.Abs(near.Y - press.Y) < 3);
        }
        double reach = smooth * PointerPath.MostReach;
        for (double t = 0; t < MadeScreen.Seconds; t += 1 / 60.0)
        {
            // Never outside of where the hand was within the set time: it neither lags nor runs ahead by more.
            var (x, y) = path.At(t)!.Value;
            double left = 1e9, right = -1e9, top = 1e9, bottom = -1e9;
            for (double s = t - reach - 0.02; s <= t + reach + 0.02; s += 1 / 120.0)
                if (track.At(Math.Clamp(s, 0, MadeScreen.Seconds)) is { } raw) { left = Math.Min(left, raw.X); right = Math.Max(right, raw.X); top = Math.Min(top, raw.Y); bottom = Math.Max(bottom, raw.Y); }
            Assert.True(x > left - 3 && x < right + 3 && y > top - 3 && y < bottom + 3, $"{t:0.00} s: {x:0.0}, {y:0.0} is outside {left:0}-{right:0}, {top:0}-{bottom:0}");
        }
    }

    [Fact]
    public void Tremble_is_taken_out_and_quick_corners_at_presses_stay()
    {
        var track = MadeScreen.Pointer();
        var path = new PointerPath(track, 0.5);
        // From 4 to 8.5 s the hand rests on the field, with a pixel of tremble.
        Assert.True(Enumerable.Range(0, 200).Select(i => track.At(4.1 + i * 0.02)!.Value.X).Distinct().Count() > 1);
        Assert.Single(Enumerable.Range(0, 200).Select(i => path.At(4.1 + i * 0.02)!.Value).Distinct());
        // A sharp corner with a press in it: the pointer still gets there.
        var corner = new PointerTrack { Width = 800, Height = 600 };
        for (int i = 0; i <= 120; i++) corner.Add(i / 60.0, i <= 60 ? 100 + i * 5 : 400, i <= 60 ? 100 : 100 + (i - 60) * 5);
        corner.Presses.Add(new PointerPress { At = 1, X = 400, Y = 100 });
        Assert.Equal((400.0, 100.0), new PointerPath(corner, 1).At(1)!.Value);
        corner.Presses.Clear();
        Assert.NotEqual((400.0, 100.0), new PointerPath(corner, 1).At(1)!.Value);   // without a press there the corner is rounded
    }

    [Fact]
    public async Task The_tip_and_the_ring_are_on_the_press_and_the_ring_comes_on_its_frame()
    {
        foreach (var (press, name) in new[] { (MadeScreen.PressNew, "New"), (MadeScreen.PressCreate, "Create") })
        {
            double from = press - 1.37;   // not on a whole frame
            VideoComposition With(PointerStyle style) { var c = Bare(Recording(), Shot(from, from + 2.5)); c.Pointer = style; return c; }
            using var none = Drawer(With(new PointerStyle { Hidden = true, Rings = false }));
            using var still = Drawer(With(new PointerStyle { Size = 1, Look = PointerSkin.Arrow, Rings = false }));
            using var ringed = Drawer(With(new PointerStyle { Size = 1, Look = PointerSkin.Arrow }));
            int first = -1;
            for (int f = 30; f < 60 && first < 0; f++) { var (a, b) = (await still.DescribeAsync(f), await ringed.DescribeAsync(f)); if (!a.AsSpan().SequenceEqual(b)) first = f; }
            Assert.Equal((int)Math.Ceiling(1.37 * 30 - 1e-6), first);   // the first frame at or after the press

            var target = MadeScreen.Pointer().Presses.Single(p => p.Name == name);
            var plain = await none.RenderAsync(first);
            var tip = Box(plain, await still.RenderAsync(first));
            Assert.True(Math.Abs(tip.Left - target.X) <= 2 && Math.Abs(tip.Top - target.Y) <= 2, $"{name}: the tip is at {tip.Left}, {tip.Top}, the press at {target.X}, {target.Y}");
            var ring = Box(await still.RenderAsync(first + 5), await ringed.RenderAsync(first + 5));
            Assert.True(Math.Abs((ring.Left + ring.Right + 1) / 2.0 - target.X) <= 1.6 && Math.Abs((ring.Top + ring.Bottom + 1) / 2.0 - target.Y) <= 1.6, $"{name}: ring {ring}, press {target.X}, {target.Y}");
        }
    }

    /// <summary>The box round what is clearly different in two frames.</summary>
    private static (int Left, int Top, int Right, int Bottom) Box(byte[] a, byte[] b)
    {
        int l = 9999, t = 9999, r = -1, d = -1;
        for (int y = 0; y < MadeScreen.Height; y++)
            for (int x = 0; x < MadeScreen.Width; x++)
            {
                int i = (y * MadeScreen.Width + x) * 4;
                if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) < 60) continue;
                (l, t, r, d) = (Math.Min(l, x), Math.Min(t, y), Math.Max(r, x), Math.Max(d, y));
            }
        return (l, t, r, d);
    }

    [Fact]
    public async Task The_tip_is_on_the_press_in_a_video_with_black_bars_and_held_right_and_double_presses_look_different()
    {
        using var dir = new TempDir();
        // The screen, three quarters as large, in the middle of a video that is higher.
        string clip = Path.Combine(dir.Path, "bars.mp4");
        await MadeScreen.Video(clip, 960, 720, 4, (dc, t) =>
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.Black, null, new System.Windows.Rect(0, 0, 960, 720));
            dc.PushTransform(new System.Windows.Media.MatrixTransform(0.75, 0, 0, 0.75, 0, 90));
            MadeScreen.Draw(dc, t);
            dc.Pop();
        });
        async Task<(byte[] Bare, byte[] Tip, byte[] Ringed, byte[] Later)> Shown(Func<PointerPress, PointerPress>? change, string file)
        {
            var track = MadeScreen.Pointer();
            if (change is not null) track.Presses[0] = change(track.Presses[0]);
            track.Save(Path.Combine(dir.Path, file));
            var recording = new ScreenRecording { Clip = clip, Pointer = Path.Combine(dir.Path, file) };
            VideoComposition With(PointerStyle style) { var c = Bare(recording, Shot(0, 4)); c.Pointer = style; return c; }
            using var none = Drawer(With(new PointerStyle { Hidden = true, Rings = false }));
            using var still = Drawer(With(new PointerStyle { Size = 1, Look = PointerSkin.Arrow, Rings = false }));
            using var ringed = Drawer(With(new PointerStyle { Size = 1, Look = PointerSkin.Arrow }));
            byte[] Copy(byte[] f) => (byte[])f.Clone();
            return (Copy(await none.RenderAsync(75)), Copy(await still.RenderAsync(75)), Copy(await ringed.RenderAsync(82)), Copy(await ringed.RenderAsync(100)));
        }
        var plain = await Shown(null, "plain.json");
        // 960 x 720 stands in the middle of the frame, 160 from the left; the press at 94, 82 of the screen.
        var tip = Box(plain.Bare, plain.Tip);
        Assert.True(Math.Abs(tip.Left - (160 + 94 * 0.75)) <= 2 && Math.Abs(tip.Top - (90 + 82 * 0.75)) <= 2, $"the tip is at {tip.Left}, {tip.Top}");
        // The three other kinds of presses are told from a plain one, and a held one is shown for as long as it is held.
        var right = await Shown(p => p with { Button = "right" }, "right.json");
        var twice = await Shown(p => p with { Times = 2 }, "twice.json");
        var held = await Shown(p => p with { Until = 3.6 }, "held.json");
        Assert.True(Apart(plain.Ringed, right.Ringed, 190, 120, 90, 70) > 0.5, "a right press looks like a left one");
        Assert.True(Apart(plain.Ringed, twice.Ringed, 190, 120, 90, 70) > 0.5, "a double press looks like a single one");
        Assert.True(Apart(plain.Later, held.Later, 190, 120, 90, 70) > 0.5, "nothing shows that the button is held");
    }

    [Fact]
    public async Task The_pointer_hides_while_it_rests_and_while_text_is_typed_and_has_other_looks()
    {
        FootagePlan Plan(PointerStyle style) => new CompositionTimeline(new VideoComposition { ScreenRecordings = new() { Recording() }, Pointer = style, Scenes = { Shot(0, 16) } }, null).Footage(0)!;
        var plain = Plan(new PointerStyle());
        Assert.All(new[] { 1.0, 5.5, 8.2, 11.0 }, t => Assert.Equal(1, plain.ShownAt(t)));
        var resting = Plan(new PointerStyle { HideAfter = 1 });
        Assert.Equal(1, resting.ShownAt(2.5));
        Assert.Equal(0, resting.ShownAt(6.5));    // it has rested since the press at 4 s
        Assert.Equal(1, resting.ShownAt(9.3));    // it moves again
        var typing = Plan(new PointerStyle { HideTyping = true });
        Assert.Equal(1, typing.ShownAt(4.0));
        Assert.Equal(0, typing.ShownAt(6.0));
        Assert.Equal(1, typing.ShownAt(9.3));
        Assert.Equal(0, Plan(new PointerStyle { Hidden = true }).ShownAt(2.5));

        // Each look is another picture, and as recorded it is what the program showed: a beam over the field.
        var seen = new Dictionary<string, PointerSkin>();
        foreach (var look in Enum.GetValues<PointerSkin>())
        {
            var c = Bare(Recording(), Shot(5, 6));
            c.Pointer = new PointerStyle { Look = look, Color = look == PointerSkin.Pen ? "#DC2626" : null };
            using var r = Drawer(c);
            string key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(await r.RenderAsync(3)));
            if (look == PointerSkin.Beam) Assert.Equal(PointerSkin.Recorded, seen[key]); else Assert.True(seen.TryAdd(key, look), look.ToString());
        }
    }

    [Fact]
    public void Wrong_settings_are_said()
    {
        string[] Problems(Action<VideoComposition> change) { var c = Bare(Recording(), Shot(1, 5)); change(c); return c.Validate().ToArray(); }
        void Says(string part, Action<VideoComposition> change) => Assert.Contains(Problems(change), p => p.Contains(part, StringComparison.Ordinal));
        Assert.Empty(Problems(_ => { }));
        Says("\"to\" must come after \"from\"", c => c.Scenes[0].Footage!.To = 0.5);
        Says("no recording in \"screenRecordings\" is called \"other\"", c => c.Scenes[0].Footage!.Of = "other");
        Says("needs \"footage\"", c => c.Scenes[0].Footage = null);
        Says("\"size\"", c => c.Pointer = new PointerStyle { Size = 20 });
        Says("\"highlight\"", c => c.Pointer = new PointerStyle { Highlight = "blue-ish" });
        Says("lie over each other", c => { c.Scenes[0].Cuts = new() { new() { Start = 1, End = 2 }, new() { Start = 1.5, End = 3 } }; });
        Says("cannot be cut out and played faster at once", c => { c.Scenes[0].Cuts = new() { new() { Start = 1, End = 2 } }; c.Scenes[0].SpeedUps.Add(new SpeedUp { Start = 1.5, End = 3 }); });
        Says("a magnifier needs both \"x\" and \"y\"", c => c.Scenes[0].Overlays.Add(new Overlay { Type = OverlayType.Magnifier, X = 5 }));
        Says("must not go backwards", c => c.Scenes[0].Overlays.Add(new Overlay { Type = OverlayType.Cover, X = 5, Y = 5, Width = 50, Height = 20, Points = new() { new[] { 5.0, 5, 2 }, new[] { 5.0, 9, 1 } } }));
        Says("belongs to footage scenes", c => c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "x", Footage = new FootageStretch() }));
        Says("needs a \"name\"", c => c.ScreenRecordings!.Add(new ScreenRecording { Clip = "b.mp4" }));
        Says("\"roomAt\"", c => c.ScreenRecordings![0].Camera = new RecordedCamera { File = "c.mp4", RoomAt = new[] { 3.0, 1 } });
    }

    // ------------------------------------------------------------------ sound

    /// <summary>When a tone begins, each time it does: its strength is looked at every 2.5 ms.</summary>
    internal static List<double> Begins(PcmAudio a, double hertz, double least)
    {
        var found = new List<double>();
        int n = a.SampleRate / 100, hop = n / 4;
        double quietSince = -1;
        for (int i = 0; i + n < a.Samples.Length; i += hop)
        {
            double t = (i + n / 2) / (double)a.SampleRate;
            if (Strength(a, hertz, i, n) < least) { if (quietSince < 0) quietSince = t; continue; }
            if (quietSince >= 0 && t - quietSince > 0.05 || found.Count == 0 && t < 0.01) found.Add(t);
            quietSince = -1;
        }
        return found;
    }

    internal static double Strength(PcmAudio a, double hertz, int from, int n)
    {
        double k = 2 * Math.Cos(2 * Math.PI * hertz / a.SampleRate), s1 = 0, s2 = 0;
        for (int i = from; i < from + n; i++) (s1, s2) = (a.Samples[i] / 32768.0 + k * s1 - s2, s1);
        return Math.Sqrt(Math.Max(0, s1 * s1 + s2 * s2 - k * s1 * s2)) * 2 / n;
    }

    internal static PcmAudio Heard(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        c.Voice.Loudness = false;
        using var file = new MemoryStream();
        new VideoWriter().WriteComposition(file, c, null, new Dictionary<int, string>(), soundOnly: true, null, default);
        return PcmAudio.FromWav(file.ToArray());
    }

    internal static void Near(double[] expected, List<double> found, double by, string what)
    {
        Assert.True(expected.Length == found.Count, $"{what}: expected at {string.Join(", ", expected.Select(x => x.ToString("0.00", CultureInfo.InvariantCulture)))}, found at {string.Join(", ", found.Select(x => x.ToString("0.000", CultureInfo.InvariantCulture)))}");
        for (int i = 0; i < expected.Length; i++) Assert.True(Math.Abs(expected[i] - found[i]) <= by, $"{what}: {expected[i]:0.000} s was heard at {found[i]:0.000} s");
    }

    [Fact]
    public void The_sound_stays_in_step_over_cuts_faster_parts_and_freezes()
    {
        // As it is: the computer's beeps at the presses.
        var plain = Heard(Bare(Recording(sounds: true), Shot(0, 12)));
        Near(new[] { 2.5, 4.0, 9.5 }, Begins(plain, 1000, 0.02), 0.015, "beeps");
        Near(new[] { 0.4, 2.7, 9.7 }, Begins(plain, 210, 0.05), 0.03, "voice");

        // Two scenes with a stretch between them left out, a cut of 0.8 s, and two seconds at three times the speed.
        var c = Bare(Recording(sounds: true),
            Shot(2, 5, s => s.Cuts = new() { new() { Start = 0.8, End = 1.6 } }),                          // 2.0–2.8, 3.6–5.0
            Shot(5.5, 12, s => s.SpeedUps.Add(new SpeedUp { Start = 0.5, End = 3.5, Rate = 3, Ramp = 0 })));   // 6–9 s takes one second
        var t = new CompositionTimeline(c, null);
        Assert.Equal(2.2, t.Lengths[0], 2);
        Assert.Equal(6.5 - 3 + 1, t.Lengths[1], 2);
        double second = t.Starts[1];
        var cut = Heard(c);
        Near(new[] { 0.5, 4.0 - 2 - 0.8, second + (9.5 - 5.5) - 2 }, Begins(cut, 1000, 0.02), 0.02, "beeps");
        Near(new[] { second + (9.7 - 5.5) - 2 }, Begins(cut, 200, 0.05).Where(x => x > second).ToList(), 0.03, "voice after the faster part");

        // A freeze: what is said after it comes later, and nothing is heard while the picture stands still.
        var held = Heard(Bare(Recording(sounds: true), Shot(9, 12, s => s.Freezes.Add(new FreezeFrame { At = 0.2, Seconds = 1 }))));
        Near(new[] { 1.5 }, Begins(held, 1000, 0.02), 0.02, "beep after a freeze");
        Assert.True(Strength(held, 200, (int)(0.7 * held.SampleRate), 4800) < 0.003);
    }

    [Fact]
    public void Scenes_that_go_on_from_each_other_are_heard_without_a_break_and_the_computer_is_lowered_under_the_voice()
    {
        // The voice speaks from 9.7 to 11.2 s; the cut between two scenes lies in the middle of it.
        var whole = Heard(Bare(Recording(sounds: true), Shot(9, 12)));
        var two = Heard(Bare(Recording(sounds: true), Shot(9, 10.4), Shot(10.4, 12)));
        for (double t = 1.2; t < 1.6; t += 0.01)
        {
            double a = Strength(whole, 200, (int)(t * whole.SampleRate), 480), b = Strength(two, 200, (int)(t * two.SampleRate), 480);
            Assert.True(Math.Abs(a - b) < 0.12 * a, $"{t:0.00} s: {b:0.000} instead of {a:0.000}");
        }

        // The tune of the computer, moved so that it plays while the voice speaks.
        ScreenRecording Moved() { var r = Recording(sounds: true); r.Computer!.Start = -3.5; return r; }
        var under = Heard(Bare(Moved(), Shot(9, 12)));
        var alone = Heard(Bare(Moved(), Shot(9, 12, s => s.Footage!.Voice = false)));
        double low = Strength(under, 600, (int)(1.4 * under.SampleRate), 9600), full = Strength(alone, 600, (int)(1.4 * alone.SampleRate), 9600);
        Assert.InRange(low / full, FootageSound.Under * 0.8, FootageSound.Under * 1.25);
        // Its own loudness, and a scene's.
        var quiet = Moved();
        quiet.Computer!.Volume = 0.5;
        var half = Heard(Bare(quiet, Shot(9, 12, s => (s.Footage!.Voice, s.Footage.Volume) = (false, 0.5))));
        Assert.InRange(Strength(half, 600, (int)(1.4 * half.SampleRate), 9600) / full, 0.22, 0.28);
    }

    // ------------------------------------------------------------------ the camera

    [Fact]
    public async Task The_camera_moves_out_of_the_way_before_a_press_and_says_so_when_it_may_not()
    {
        // Presses in the corner where the bubble usually sits.
        using var temp = new TempDir();
        var track = new PointerTrack { Width = 1280, Height = 720 };
        for (int i = 0; i <= 600; i++) { double t = i / 60.0, share = VideoPlan.Ease(Math.Clamp((t - 3) / 1.2, 0, 1)) - VideoPlan.Ease(Math.Clamp((t - 6.5) / 1.2, 0, 1)); track.Add(t, 300 + 860 * share, 200 + 420 * share); }
        track.Presses.Add(new PointerPress { At = 5, X = 1160, Y = 620, Bounds = new double[] { 1110, 600, 100, 40 } });
        track.Save(Path.Combine(temp.Path, "p.json"));
        var recording = Recording(camera: true);
        recording.Pointer = Path.Combine(temp.Path, "p.json");
        var c = new VideoComposition { ScreenRecordings = new() { recording }, Webcam = new WebcamLayer { Layout = WebcamLayout.Bubble }, Scenes = { Shot(0, 10) } };
        c.Canvas.Resolution = "HD";
        using (var free = Drawer(c)) { await free.DescribeAsync(0); Assert.Empty(free.WebcamCovers(0)); Assert.DoesNotContain(VideoWriter.FootageNotes(new CompositionTimeline(c, null), free), n => n.Kind == "webcam"); }
        c.Webcam.Fixed = true;
        using var stuck = Drawer(c);
        await stuck.DescribeAsync(0);
        var covered = stuck.WebcamCovers(0);
        Assert.True(covered.Count > 5 && covered.Any(t => Math.Abs(t - 5) < 0.15), string.Join(" ", covered));
        Assert.Contains(VideoWriter.FootageNotes(new CompositionTimeline(c, null), stuck), n => n.Kind == "webcam" && n.Text.Contains("covers the pointer"));
    }

    [Fact]
    public async Task The_cameras_picture_and_the_presenter_stand_in_different_corners()
    {
        async Task<bool> AtTheRight(Corner? presenter, Corner? camera, bool picture = false)
        {
            var c = Bare(Recording(pointer: false, camera: true), Shot(1, 4));
            c.Presenter = new PresenterLayer { Style = picture ? null : "mascot", Image = picture ? "me.png" : "", Corner = presenter, Size = 0.2 };
            async Task<byte[]> Drawn(WebcamLayer? webcam) { c.Webcam = webcam; using var r = Drawer(c); return await r.RenderAsync(45); }
            var (without, with) = (await Drawn(null), await Drawn(new WebcamLayer { Layout = WebcamLayout.Bubble, Corner = camera }));
            int w = MadeScreen.Width / 3, h = MadeScreen.Height / 2;
            double left = Apart(with, without, 0, h, w, h), right = Apart(with, without, MadeScreen.Width - w, h, w, h);
            Assert.True(Math.Max(left, right) > 1 && Math.Min(left, right) < 0.5, $"the camera's picture is in one corner: {left:0.0} at the left, {right:0.0} at the right");
            return right > left;
        }
        // Where it always was, with the presenter at the left...
        Assert.True(await AtTheRight(null, null));
        Assert.True(await AtTheRight(Corner.BottomLeft, null));
        // ...in the other corner when the presenter has that one, and where the file says when it does.
        Assert.False(await AtTheRight(Corner.BottomRight, null));
        Assert.True(await AtTheRight(Corner.BottomRight, Corner.BottomRight));
        // A presenter who is a picture has that corner when its file names none.
        Assert.False(await AtTheRight(null, null, picture: true));
        Assert.False(await AtTheRight(Corner.BottomRight, null, picture: true));
        Assert.True(await AtTheRight(Corner.BottomLeft, null, picture: true));
        Assert.True(await AtTheRight(null, Corner.BottomRight, picture: true));
    }

    [Theory]
    [InlineData(null, WebcamLayout.Bubble)]   // where it is when its file names no corner, which is where a name is too
    [InlineData(Corner.BottomLeft, WebcamLayout.Card)]
    [InlineData(Corner.TopRight, WebcamLayout.Bubble)]
    [InlineData(Corner.TopLeft, WebcamLayout.Card)]
    public async Task The_cameras_picture_keeps_clear_of_a_name_and_a_logo_in_its_corner(Corner? named, WebcamLayout layout)
    {
        var corner = named ?? Corner.BottomRight;
        using var dir = new TempDir();
        string logo = Path.Combine(dir.Path, "logo.png");
        using (var file = File.Create(logo))
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 255, 0, 255, 255, 255, 0, 255, 255 }, 8)));
            png.Save(file);
        }
        var c = Bare(Recording(pointer: false, camera: true), Shot(1, 4));
        // On a dark card: the recorded screen is as white as the name.
        var dark = Bare(Recording(pointer: false), new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3 });
        async Task<byte[]> Drawn(bool camera, BrandLayer brand, VideoComposition? of = null)
        {
            (c.Brand, c.Webcam, dark.Brand) = (brand, camera ? new WebcamLayer { Layout = layout, Corner = named } : null, brand);
            using var r = Drawer(of ?? c);
            return await r.RenderAsync(45);
        }
        Rect Changed(byte[] a, byte[] b)
        {
            var box = Rect.Empty;
            for (int i = 0; i < a.Length; i += 4)
                if (Enumerable.Range(i, 3).Any(k => Math.Abs(a[k] - b[k]) > 24)) box.Union(new Rect(i / 4 % MadeScreen.Width, i / 4 / MadeScreen.Width, 1, 1));
            return box;
        }
        var usual = Changed(await Drawn(true, new BrandLayer()), await Drawn(false, new BrandLayer()));
        var card = await Drawn(false, new BrandLayer(), dark);
        foreach (var brand in new[] { new BrandLayer { Watermark = "Programming lessons", WatermarkCorner = corner }, new BrandLayer { Logo = logo, LogoCorner = corner } })
        {
            var (place, now) = (Changed(await Drawn(false, brand, dark), card), Changed(await Drawn(true, brand), await Drawn(false, brand)));
            string told = $"the camera's picture {now}, usually {usual}, the name or the logo {place}";
            Assert.False(now.IsEmpty || usual.IsEmpty || place.IsEmpty, told);
            Assert.True(usual.IntersectsWith(place), told);
            Assert.True(corner is Corner.TopLeft or Corner.TopRight ? now.Top >= place.Bottom : now.Bottom <= place.Top, told);
            Assert.True(Math.Abs(now.Left - usual.Left) <= 2 && Math.Abs(now.Width - usual.Width) <= 2 && Math.Abs(now.Height - usual.Height) <= 2, told);
        }
    }

    [Fact]
    public void The_person_is_told_from_the_empty_room_with_noise_and_a_little_change_of_light()
    {
        const int w = MadeScreen.CameraWidth, h = MadeScreen.CameraHeight;
        var chance = new Random(5);
        byte[] Noisy(byte[] p) => Array.ConvertAll(p, v => (byte)Math.Clamp(v + chance.Next(-6, 7), 0, 255));
        byte[] Shot(double t, bool someone, double light = 1) => Noisy(MadeScreen.Pixels(w, h, dc => MadeScreen.Room(dc, t, someone, light)));
        var matte = new WebcamMatte(WebcamMatte.Mean(Enumerable.Range(0, 8).Select(i => Shot(i, false)).ToList()), w, h);
        float[]? before = null;
        foreach (double t in new[] { 2.0, 2.033, 2.067 })
        {
            var now = Shot(t, true, 1.05);
            var person = matte.Person(now, new[] { (Shot(t - 0.033, true, 1.05), 0.6), (Shot(t + 0.033, true, 1.05), 0.6) });
            // Where somebody really is: what differs between the clean pictures with and without them.
            var (with, empty) = (MadeScreen.Pixels(w, h, dc => MadeScreen.Room(dc, t, true)), MadeScreen.Pixels(w, h, dc => MadeScreen.Room(dc, t, false)));
            int both = 0, either = 0;
            double restless = 0;
            for (int i = 0; i < w * h; i++)
            {
                bool there = Math.Abs(with[i * 4] - empty[i * 4]) + Math.Abs(with[i * 4 + 1] - empty[i * 4 + 1]) + Math.Abs(with[i * 4 + 2] - empty[i * 4 + 2]) > 6, found = person[i] > 0.5f;
                if (there && found) both++;
                if (there || found) either++;
                if (before is not null) restless += Math.Abs(person[i] - before[i]);
            }
            Assert.True(both / (double)either > 0.95, $"{t:0.000} s: {both / (double)either:0.000} of the person");
            if (before is not null) Assert.True(restless / (w * h) < 0.01, $"the edge moves by {restless / (w * h):0.0000} between two pictures");
            before = person;
        }
        // An empty room stays empty.
        Assert.True(matte.Person(Shot(9, false, 1.03), Array.Empty<(byte[], double)>()).Count(v => v > 0.5f) < w * h * 0.002);
    }

    [Fact]
    public async Task An_upright_picture_follows_the_pointer_calmly_and_keeps_presses_in_view()
    {
        var c = Bare(Recording(), Shot(0, 12));
        (c.Canvas.Width, c.Canvas.Height) = (720, 1280);
        var t = new CompositionTimeline(c, null, _ => (MadeScreen.Width, MadeScreen.Height));
        double shape = 0.6, lastX = double.NaN, fastest = 0, moved = 0;
        for (int f = 0; f < 360; f++)
        {
            var view = t.Camera(0, f / 30.0, MadeScreen.Width, MadeScreen.Height, null, shape);
            Assert.True(view.X >= -0.01 && view.X + view.Width <= MadeScreen.Width + 0.01 && view.Width < MadeScreen.Width * 0.5);
            if (!double.IsNaN(lastX)) { fastest = Math.Max(fastest, Math.Abs(view.X - lastX) * 30); if (Math.Abs(view.X - lastX) > 0.05) moved++; }
            lastX = view.X;
        }
        foreach (var press in MadeScreen.Pointer().Presses)
        {
            var view = t.Camera(0, press.At, MadeScreen.Width, MadeScreen.Height, null, shape);
            Assert.True(press.X > view.X + 20 && press.X < view.X + view.Width - 20, $"{press.Name} at {press.X} is not in {view.X:0}-{view.X + view.Width:0}");
        }
        Assert.True(fastest < MadeScreen.Width * 1.2, $"{fastest:0} pixels a second");
        Assert.True(moved < 360 * 0.4, $"it moves in {moved} of 360 frames");
        // It can be told to stay.
        c.Scenes[0].Footage!.Follow = false;
        var still = new CompositionTimeline(c, null, _ => (MadeScreen.Width, MadeScreen.Height));
        Assert.Single(Enumerable.Range(0, 24).Select(i => still.Camera(0, i / 2.0, MadeScreen.Width, MadeScreen.Height, null, shape).X).Distinct());
        using var drawer = Drawer(c);
        Assert.NotNull(await drawer.RenderAsync(40));
    }
}
