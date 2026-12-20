using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The pointer as a teacher's hand moves it: curved reaches at a human pace, clicks that press, drawings that appear
/// under the pen, the way a drag went kept from the recording, and the assistant's own pointer moving the same way.
/// </summary>
public sealed class HandMotionTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    // ------------------------------------------------------------------ the motion

    [Fact]
    public void A_reach_starts_and_ends_exactly_where_it_should_and_bows_gently_on_the_way()
    {
        var r = new Reach(100, 500, 1500, 300, 1920);
        Assert.Equal((100.0, 500.0), r.At(0));
        Assert.Equal((1500.0, 300.0), r.At(r.Seconds));
        Assert.Equal((1500.0, 300.0), r.At(r.Seconds + 5));
        // The largest distance from the straight line between the ends: a gentle arc, not a ruler line or a loop.
        double d = Math.Sqrt(1400 * 1400 + 200 * 200), most = 0;
        for (double t = 0; t <= r.Seconds; t += 0.01)
        {
            var (x, y) = r.At(t);
            most = Math.Max(most, Math.Abs((x - 100) * -200 - (y - 500) * 1400) / d);
        }
        Assert.InRange(most, d * 0.02, d * 0.12);
    }

    [Fact]
    public void A_longer_reach_takes_longer_but_far_less_than_in_proportion()
    {
        double small = HandMotion.ReachSeconds(40, 1920), mid = HandMotion.ReachSeconds(400, 1920), far = HandMotion.ReachSeconds(1600, 1920);
        Assert.True(small < mid && mid < far);
        Assert.InRange(small, 0.3, 0.6);
        Assert.InRange(far, 0.8, 1.3);
        Assert.True(far / small < 3.5, "forty times the distance is not forty times the time");
        // The same share of a larger screen takes the same time.
        Assert.Equal(HandMotion.ReachSeconds(400, 1920), HandMotion.ReachSeconds(800, 3840), 6);
    }

    [Fact]
    public void A_reach_speeds_up_slows_down_and_a_long_one_lands_a_little_past_and_comes_back()
    {
        var r = new Reach(200, 600, 1700, 600, 1920);
        double Speed(double share)
        {
            double t = share * r.Seconds, dt = 0.005;
            var (x0, y0) = r.At(t - dt);
            var (x1, y1) = r.At(t + dt);
            return Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) / (2 * dt);
        }
        Assert.True(Speed(0.04) < Speed(0.35) / 3, "it starts gently");
        Assert.True(Speed(0.75) < Speed(0.35) / 2, "it slows down before the target");
        double furthest = Enumerable.Range(0, 200).Max(i => r.At(i / 200.0 * r.Seconds).X);
        Assert.InRange(furthest - 1700, 3, 0.012 * 1920 + 0.5);
        // The same move always looks the same.
        var again = new Reach(200, 600, 1700, 600, 1920);
        Assert.Equal(r.At(0.3), again.At(0.3));
    }

    [Fact]
    public void A_recorded_stroke_keeps_its_rhythm_and_an_authored_one_goes_calmly_and_slows_at_corners()
    {
        var recorded = new Stroke(new[] { new HandPoint(0, 0, 0), new HandPoint(100, 0, 0.5), new HandPoint(100, 100, 2) }, false, true, null, 1920);
        Assert.Equal(2, recorded.Seconds, 6);
        var (x, y, _) = recorded.At(0.5);
        Assert.Equal((100.0, 0.0), (x, y));

        HandPoint P(double px, double py) => new(px, py, 0);
        var straight = new Stroke(new[] { P(0, 0), P(800, 0) }, false, false, null, 1920);
        var zigzag = new Stroke(new[] { P(0, 0), P(200, 0), P(0, 1), P(200, 1), P(0, 2) }, false, false, null, 1920);
        Assert.InRange(straight.Seconds, 800 / 480.0, 800 / 480.0 + 0.3);
        Assert.True(zigzag.Seconds > straight.Seconds + 0.3, "sharp turns cost time");
        // Eased in: the first tenth of the time covers less than a tenth of the way.
        Assert.True(straight.At(straight.Seconds / 10).X < 80);
        // A chosen length is kept.
        Assert.Equal(3, new Stroke(new[] { P(0, 0), P(800, 0) }, false, false, 3, 1920).Seconds, 6);
    }

    [Fact]
    public void Smooth_turns_a_few_corners_into_a_round_shape_through_them()
    {
        var diamond = new[] { new HandPoint(100, 0, 0), new HandPoint(200, 100, 0), new HandPoint(100, 200, 0), new HandPoint(0, 100, 0), new HandPoint(100, 0, 0) };
        var round = HandMotion.Smooth(diamond);
        Assert.True(round.Count > 40);
        foreach (var corner in diamond) Assert.Contains(round, p => Math.Abs(p.X - corner.X) < 0.01 && Math.Abs(p.Y - corner.Y) < 0.01);
        // Between two corners the curve bulges out past the straight edge, towards a circle.
        var between = round.Where(p => p.X > 140 && p.X < 160 && p.Y < 100).ToList();
        Assert.NotEmpty(between);
        Assert.All(between, p => Assert.True(p.X + (100 - p.Y) > 200 + 1, $"{p.X}, {p.Y} is not outside the edge"));
    }

    // ------------------------------------------------------------------ the hand through a video

    private static Scene Screen(params Overlay[] overlays)
    {
        var s = new Scene { Kind = SceneKind.Image, Image = "x.png", Seconds = 2, Transition = TransitionKind.Cut };
        s.Overlays.AddRange(overlays);
        return s;
    }

    [Fact]
    public void The_pointer_appears_once_then_carries_on_from_scene_to_scene()
    {
        var c = new VideoComposition
        {
            Scenes =
            {
                Screen(new Overlay { Type = OverlayType.Pointer, Start = 0.4, ToX = 300, ToY = 200 }),
                Screen(new Overlay { Type = OverlayType.Pointer, Start = 0.3, ToX = 900, ToY = 700 }),
                Screen(),
                new Scene { Kind = SceneKind.Card, Title = "Break" },
                Screen(new Overlay { Type = OverlayType.Pointer, Start = 0, ToX = 50, ToY = 50 }),
            },
        };
        var t = new CompositionTimeline(c);
        var first = t.Hands[0]!;
        Assert.Null(first.At(0.2));                                    // not there before it is needed
        var appearing = first.At(0.401)!.Value;                         // from a resting place mid-screen, fading in
        Assert.Equal(960, appearing.X, 0);
        Assert.Equal(648, appearing.Y, 0);
        Assert.InRange(appearing.Opacity, 0, 0.1);
        var second = t.Hands[1]!;
        Assert.True(second.Carried);
        Assert.Equal(1, second.At(0)!.Value.Opacity);
        Assert.Equal((300.0, 200.0), (second.At(0)!.Value.X, second.At(0)!.Value.Y));
        Assert.Equal((900.0, 700.0), (second.At(5)!.Value.X, second.At(5)!.Value.Y));
        // A scene with nothing to do keeps the pointer resting where it was.
        Assert.Equal((900.0, 700.0), (t.Hands[2]!.At(1)!.Value.X, t.Hands[2]!.At(1)!.Value.Y));
        // After a card it comes back fresh.
        Assert.False(t.Hands[4]!.Carried);
        // A screen of another size does not carry it on either.
        var sized = new CompositionTimeline(c, null, i => i == 1 ? (800, 600) : (1920, 1080));
        Assert.False(sized.Hands[1]!.Carried);
    }

    [Fact]
    public void A_pointer_given_a_word_clicks_as_the_word_is_said_not_straight_after_the_click_before()
    {
        const string said = "Open your Profile. Click the Email box and type the new address. Then click Save.";
        var s = Screen(
            new Overlay { Type = OverlayType.Pointer, X = 800, Y = 600, ToX = 180, ToY = 112, Click = PointerClick.Left, At = new Moment { Word = "Profile" } },
            new Overlay { Type = OverlayType.Pointer, ToX = 810, ToY = 416, Click = PointerClick.Left, At = new Moment { Word = "Email" } },
            new Overlay { Type = OverlayType.Pointer, ToX = 1110, ToY = 800, Click = PointerClick.Left, At = new Moment { Word = "Save" } });
        s.Narration = said;
        var c = new VideoComposition { Scenes = { s } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6 }, _ => (1600, 900));

        var words = SpeechTiming.Words(said, 6).Select(w => w with { Start = w.Start + s.NarrationStart }).ToList();
        var presses = t.Hands[0]!.Presses;
        Assert.Equal(3, presses.Count);
        foreach (var (word, press) in new[] { "Profile", "Email", "Save" }.Zip(presses))
        {
            double when = LessonSchedule.WordTime(words, word)!.Value;
            // The hand sets off on the word and clicks once it has arrived and settled: within about a second of it.
            Assert.InRange(press, when, when + 1.5);
        }
    }

    [Fact]
    public void A_screen_cut_to_a_square_moves_across_to_show_each_click_with_room_round_it()
    {
        // Three clicks across a 1600 × 900 screen, 930 pixels apart: wider than a square cut of 900 can show at once.
        var s = Screen(
            new Overlay { Type = OverlayType.Pointer, Start = 0.5, X = 800, Y = 600, ToX = 180, ToY = 112, Click = PointerClick.Left },
            new Overlay { Type = OverlayType.Pointer, Start = 2.5, ToX = 810, ToY = 416, Click = PointerClick.Left },
            new Overlay { Type = OverlayType.Pointer, Start = 4.5, ToX = 1110, ToY = 800, Click = PointerClick.Left });
        var t = new CompositionTimeline(new VideoComposition { Scenes = { s } }, null, _ => (1600, 900));
        double margin = 900 * 0.05;
        foreach (var click in t.Hands[0]!.Clicks)
        {
            // When the button goes down, what is clicked is in view, not on the edge (Save, at 1110, was cut in half).
            var view = t.Camera(0, click.At, 1600, 900, null, 1.0);
            Assert.Equal(900, view.Width, 3);
            Assert.InRange(click.X, view.X + margin, view.X + view.Width - margin);
            Assert.InRange(click.Y, view.Y + margin, view.Y + view.Height - margin);
        }
        // The camera glides across: no jump between two frames a thirtieth of a second apart.
        for (double at = 0; at < 7; at += 1 / 30.0)
            Assert.True(Math.Abs(t.Camera(0, at + 1 / 30.0, 1600, 900, null, 1.0).X - t.Camera(0, at, 1600, 900, null, 1.0).X) < 40, $"a jump at {at:0.00} s");

        // Clicks that fit in one cut, with room round them: it stays still, centred on them.
        var near = Screen(
            new Overlay { Type = OverlayType.Pointer, Start = 0.5, ToX = 500, ToY = 300, Click = PointerClick.Left },
            new Overlay { Type = OverlayType.Pointer, Start = 2.5, ToX = 1000, ToY = 500, Click = PointerClick.Left });
        var still = new CompositionTimeline(new VideoComposition { Scenes = { near } }, null, _ => (1600, 900));
        var early = still.Camera(0, 0.1, 1600, 900, null, 1.0);
        Assert.Equal(early, still.Camera(0, 5, 1600, 900, null, 1.0));
        Assert.Equal(300, early.X, 3); // the middle of 500 and 1000, less half of 900
    }

    [Fact]
    public void A_click_comes_after_the_pointer_has_arrived_and_settled_with_a_press_and_a_sound()
    {
        var c = new VideoComposition { Scenes = { Screen(new Overlay { Type = OverlayType.Pointer, Start = 0.5, X = 100, Y = 100, ToX = 1100, ToY = 600, Click = PointerClick.Left }) } };
        var t = new CompositionTimeline(c);
        var hand = t.Hands[0]!;
        double arrive = 0.5 + HandMotion.ReachSeconds(Math.Sqrt(1000 * 1000 + 500 * 500), 1920);
        var click = Assert.Single(hand.Clicks);
        Assert.Equal(arrive + 0.12, click.At, 6);
        Assert.Equal(0, hand.At(arrive + 0.05)!.Value.Press);
        Assert.True(hand.At(click.At + 0.07)!.Value.Press > 0.9);
        Assert.Equal(0, hand.At(click.At + 0.3)!.Value.Press);
        Assert.Contains(click.At, t.ClickTimes(0));

        c.Scenes[0].Overlays[0].Click = PointerClick.Double;
        Assert.Equal(2, new CompositionTimeline(c).Hands[0]!.Presses.Count);
    }

    [Fact]
    public void The_click_sound_is_soft_under_the_voice_and_follows_the_click_volume()
    {
        var c = new VideoComposition { Scenes = { Screen(new Overlay { Type = OverlayType.Pointer, Start = 0.5, X = 100, Y = 100, ToX = 1100, ToY = 600, Click = PointerClick.Left }) } };
        int Loudest(VideoComposition comp) => CompositionSound.Mix(new CompositionTimeline(comp), new Dictionary<int, PcmAudio>(), null).Max(x => Math.Abs((int)x));

        // About as loud as a typed key, far under speech (brought to a 23,000 peak).
        int soft = Loudest(c);
        Assert.InRange(soft, 1500, 3200);
        Assert.InRange(SoundTrack.Key(0).Max(Math.Abs), 1500, 4500);

        c.Voice.ClickVolume = 0.5;
        Assert.InRange(Loudest(c), soft * 0.45, soft * 0.55);
        c.Voice.ClickVolume = 0;
        Assert.Equal(0, Loudest(c));
        c.Voice.ClickVolume = 1.5;
        Assert.Contains(c.Validate(), p => p.Contains("voice.clickVolume"));
    }

    [Fact]
    public void Screens_have_small_rounded_corners_that_do_not_cut_off_a_windows_corner_buttons()
    {
        Assert.Equal(6, new CanvasLayer().CornerRadius);
        foreach (var t in VideoTemplates.BuiltIn) Assert.True(t.Canvas.CornerRadius <= 6, t.Id);
    }

    [Fact]
    public void A_click_that_gives_the_screen_after_it_changes_the_picture_as_the_button_comes_up()
    {
        var pointer = new Overlay { Type = OverlayType.Pointer, Start = 0.5, ToX = 700, ToY = 300, Click = PointerClick.Left, Image = "menu-open.png" };
        var c = new VideoComposition { Scenes = { Screen(pointer), Screen(new Overlay { Type = OverlayType.Pointer, Start = 0.2, ToX = 10, ToY = 10 }) } };
        var hand = new CompositionTimeline(c).Hands[0]!;
        var change = Assert.Single(hand.Changes);
        Assert.Same(pointer, change.Pointer);
        Assert.Equal(hand.Clicks[0].At + 0.1, change.At, 6);
        Assert.Empty(new CompositionTimeline(c).Hands[1]!.Changes);       // only a click with a picture changes the screen

        pointer.Click = PointerClick.Double;
        hand = new CompositionTimeline(c).Hands[0]!;
        Assert.Equal(hand.Presses[^1] + 0.1, Assert.Single(hand.Changes).At, 6); // after the second press

        // Without the hand the screen changes when the pointer gets there.
        c.Canvas.Hand = false;
        pointer.End = 1.5;
        Assert.Equal(1.5, Assert.Single(new CompositionTimeline(c).Hands[0]!.Changes).At, 6);
    }

    [Fact]
    public void A_drawing_waits_for_the_hand_to_reach_its_start_holds_the_button_and_keeps_the_scene_going()
    {
        var draw = new Overlay { Type = OverlayType.Draw, Start = 0.2, Points = new() { new double[] { 1500, 900 }, new double[] { 1700, 900 }, new double[] { 1700, 1000 } } };
        var c = new VideoComposition { Scenes = { Screen(draw) } };
        var t = new CompositionTimeline(c);
        var hand = t.Hands[0]!;
        var stroke = Assert.Single(hand.Strokes);
        Assert.True(stroke.Start > 0.5, "the hand needs time to get from the middle to the stroke's start");
        var down = hand.At(stroke.Start)!.Value;
        Assert.Equal((1500.0, 900.0), (down.X, down.Y));
        Assert.Equal(1, hand.At((stroke.Start + stroke.End) / 2)!.Value.Press);
        Assert.Equal(0, hand.At(stroke.End + 0.5)!.Value.Press);
        Assert.True(t.Lengths[0] >= stroke.End + 1, "the scene lasts until the drawing is done and seen");
        Assert.Contains(stroke.Start, t.ClickTimes(0));

        // Without the hand, the stroke starts on time and no pointer is drawn.
        c.Canvas.Hand = false;
        var plain = new CompositionTimeline(c).Hands[0]!;
        Assert.Equal(0.2, plain.Strokes[0].Start, 6);
        Assert.Null(plain.At(1));
        Assert.Null(new CompositionTimeline(new VideoComposition { Canvas = { Hand = false }, Scenes = { Screen(new Overlay { Type = OverlayType.Pointer, ToX = 5, ToY = 5 }) } }).Hands[0]);
    }

    [Fact]
    public void Drawings_and_pointers_are_checked()
    {
        var c = new VideoComposition { Scenes = { Screen(new Overlay { Type = OverlayType.Draw, Points = new() { new double[] { 1, 2 } } }) } };
        Assert.Contains(c.Validate(), p => p.Contains("2 to 20000"));
        c.Scenes[0].Overlays[0].Points!.Add(new double[] { 5, 6 });
        Assert.DoesNotContain(c.Validate(), p => p.Contains("draw"));
        c.Scenes[0].Overlays[0].Reveal = RevealKind.Stroke;
        Assert.Contains(c.Validate(), p => p.Contains("finished picture"));
        c.Scenes[0].Overlays[0].Step = 4;
        Assert.Contains(c.Validate(n => n != 4), p => p.Contains("step 4 has no screenshot"));
        c.Scenes[0].Overlays[0].Points = new() { new double[] { 1, 2, 0.5 }, new double[] { 5, 6, 0.2 } };
        Assert.Contains(c.Validate(), p => p.Contains("backwards"));
        c.Scenes[0].Overlays[0] = new Overlay { Type = OverlayType.Pointer };
        Assert.Contains(c.Validate(), p => p.Contains("a pointer needs"));
        c.Scenes[0].Overlays[0] = new Overlay { Type = OverlayType.Pointer, ToX = 1, ToY = 2, Step = 4 };
        Assert.Contains(c.Validate(), p => p.Contains("give \"click\" too"));
        c.Scenes[0].Overlays[0].Click = PointerClick.Left;
        Assert.Empty(c.Validate(n => n == 4));
        Assert.Contains(c.Validate(n => n != 4), p => p.Contains("pointer's step 4 has no screenshot"));
        // And it is all plain JSON.
        var json = "{\"schema\":\"clicktrail.video.v1\",\"scenes\":[{\"kind\":\"image\",\"image\":\"x.png\",\"overlays\":[" +
                   "{\"type\":\"pointer\",\"toX\":5,\"toY\":6,\"click\":\"double\",\"cursor\":\"cross\"}," +
                   "{\"type\":\"draw\",\"points\":[[1,2],[3,4,0.5]],\"smooth\":true,\"reveal\":\"stretch\",\"step\":3,\"size\":9}]}]}";
        var read = VideoComposition.FromJson(json).Scenes[0].Overlays;
        Assert.Equal((PointerClick.Double, CursorShape.Cross), (read[0].Click!.Value, read[0].Cursor!.Value));
        Assert.Equal((RevealKind.Stretch, 3, 9.0, true), (read[1].Reveal!.Value, read[1].Step!.Value, read[1].Size!.Value, read[1].Smooth));
        Assert.Equal(new[] { 3, 4, 0.5 }, read[1].Points![1]);
    }

    // ------------------------------------------------------------------ drafts from a recording

    private static RecordedStep Shot(int n, ActionKind action, int x, int y) => new()
    {
        Number = n, Action = action, Pointer = new PixelPoint(x, y), ScreenshotFile = $"img/{n:D4}.png",
        ScreenshotStatus = ScreenshotStatus.Captured, ScreenshotBounds = new PixelRect(0, 0, 400, 300), Description = $"Step {n}",
    };

    [Fact]
    public void A_draft_moves_the_pointer_on_from_step_to_step_and_clicks_when_it_arrives()
    {
        var session = new RecordingSession { Steps = { Shot(1, ActionKind.LeftClick, 50, 60), Shot(2, ActionKind.DoubleClick, 300, 200) } };
        var c = Composer.Draft(session, _ => (400, 300));
        var pointers = c.Scenes.SelectMany(s => s.Overlays).Where(o => o.Type == OverlayType.Pointer).ToList();
        Assert.Equal(2, pointers.Count);
        Assert.All(pointers, p => Assert.Null(p.X));                    // each carries on from where the pointer is
        Assert.Equal(new PointerClick?[] { PointerClick.Left, PointerClick.Double }, pointers.Select(p => p.Click));
        Assert.Equal(new int?[] { 2, null }, pointers.Select(p => p.Step)); // the screen after a click: the next step's screenshot
        Assert.DoesNotContain(c.Scenes.SelectMany(s => s.Overlays), o => o.Type == OverlayType.Ripple);
        var t = new CompositionTimeline(c, null, _ => (400, 300));
        Assert.True(t.Hands[2]!.Carried);
        Assert.Equal((50.0, 60.0), (t.Hands[2]!.At(0)!.Value.X, t.Hands[2]!.At(0)!.Value.Y));
    }

    [Fact]
    public void A_recorded_drag_is_drawn_again_along_its_path_from_the_next_screenshot()
    {
        var drag = Shot(1, ActionKind.Drag, 100, 100);
        drag.DragEndPoint = new PixelPoint(110, 100);
        drag.DragPath = Enumerable.Range(0, 60).Select(i => new PathPoint(100 + (int)(40 * Math.Sin(i / 9.5)), 100 + (int)(40 - 40 * Math.Cos(i / 9.5)), i * 20)).ToList();
        var session = new RecordingSession { Steps = { drag, Shot(2, ActionKind.LeftClick, 350, 250) } };
        var c = Composer.Draft(session, _ => (400, 300));
        var draw = Assert.Single(c.Scenes.SelectMany(s => s.Overlays), o => o.Type == OverlayType.Draw);
        Assert.Equal(2, draw.Step);
        Assert.Equal(RevealKind.Stroke, draw.Reveal);                   // a curved path: a brush stroke
        Assert.All(draw.Points!, p => Assert.Equal(3, p.Length));       // with the times it was drawn at
        Assert.Equal(1.18, draw.Points![^1][2], 2);
        Assert.Empty(c.Validate(n => n is 1 or 2));
        // The next step's pointer starts where the drawing ended.
        var t = new CompositionTimeline(c, null, _ => (400, 300));
        var end = t.Hands[1]!.Exit!.Value;
        Assert.Equal((draw.Points[^1][0], draw.Points[^1][1]), (end.X, end.Y));
        Assert.True(t.Hands[2]!.Carried);

        // A straight drag stretches out (a line or a shape); one without its path only settles in at the end.
        drag.DragPath = Enumerable.Range(0, 20).Select(i => new PathPoint(100 + i * 10, 100 + i * 5, i * 30)).ToList();
        Assert.Equal(RevealKind.Stretch, Composer.Draft(session, _ => (400, 300)).Scenes.SelectMany(s => s.Overlays).Single(o => o.Type == OverlayType.Draw).Reveal);
        drag.DragPath = null;
        Assert.Equal(RevealKind.None, Composer.Draft(session, _ => (400, 300)).Scenes.SelectMany(s => s.Overlays).Single(o => o.Type == OverlayType.Draw).Reveal);
    }

    // ------------------------------------------------------------------ recording the way a drag went

    private static readonly GroupingOptions Ms = new() { TicksPerMillisecond = 1 };

    private static List<GroupedAction> Feed(params (RawInputKind Kind, long T, int X, int Y)[] events)
    {
        var g = new InputGrouper(Ms);
        var emitted = new List<GroupedAction>();
        long id = 0;
        foreach (var e in events)
            emitted.AddRange(g.Process(new RawInputEvent(++id, e.Kind, e.T, e.Kind is RawInputKind.MouseMove ? MouseButton.None : MouseButton.Left, new PixelPoint(e.X, e.Y))).Emitted);
        emitted.AddRange(g.FlushAll());
        return emitted;
    }

    [Fact]
    public void A_drag_keeps_the_way_the_pointer_went_with_its_timing()
    {
        var a = Assert.Single(Feed((RawInputKind.MouseDown, 0, 100, 100), (RawInputKind.MouseMove, 10, 101, 100), (RawInputKind.MouseMove, 20, 150, 120),
            (RawInputKind.MouseMove, 40, 200, 160), (RawInputKind.MouseUp, 70, 210, 170)));
        Assert.Equal(ActionKind.Drag, a.Kind);
        Assert.Equal(new[] { new PathPoint(100, 100, 0), new PathPoint(150, 120, 20), new PathPoint(200, 160, 40), new PathPoint(210, 170, 70) }, a.Path);
    }

    [Fact]
    public void A_circle_drawn_back_to_where_it_began_is_a_drag_and_a_click_has_no_path()
    {
        var circle = Feed(new[] { (RawInputKind.MouseDown, 0L, 100, 100) }
            .Concat(Enumerable.Range(1, 30).Select(i => (RawInputKind.MouseMove, (long)i * 10, 100 + (int)(50 * Math.Sin(i * Math.PI / 15)), 150 - (int)(50 * Math.Cos(i * Math.PI / 15)))))
            .Append((RawInputKind.MouseUp, 320L, 101, 100)).ToArray());
        var drag = Assert.Single(circle);
        Assert.Equal(ActionKind.Drag, drag.Kind);
        Assert.True(drag.Path!.Count > 20);

        var click = Assert.Single(Feed((RawInputKind.MouseDown, 0, 100, 100), (RawInputKind.MouseMove, 10, 101, 101), (RawInputKind.MouseUp, 60, 101, 101)));
        Assert.Equal(ActionKind.LeftClick, click.Kind);
        Assert.Null(click.Path);
        // Moves with no button held are not a step and leave nothing behind.
        Assert.Empty(Feed((RawInputKind.MouseMove, 0, 5, 5), (RawInputKind.MouseMove, 10, 500, 500)));
    }

    // ------------------------------------------------------------------ frames

    private string Png(string name, Action<int[], int, int>? paint = null, int w = 200, int h = 100)
    {
        var px = Enumerable.Repeat(unchecked((int)0xFFF0F0F0), w * h).ToArray();
        paint?.Invoke(px, w, h);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        var path = Path.Combine(_dir.Path, name);
        using var fs = File.Create(path);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
        return path;
    }

    // Frames are full HD and pictures 400 × 200: a picture is drawn 1.25 times its size (500 × 250), centred, so
    // picture pixel (x, y) is frame pixel (710 + 1.25 x, 415 + 1.25 y).
    private static CanvasLayer FullHd(bool hand) => new() { Resolution = "Full HD", Fps = 10, Padding = 0, Hand = hand, ProgressBar = false };

    private static long Dark(byte[] f, int width, int fromX, int toX)
    {
        long sum = 0;
        for (int i = 0; i < f.Length; i += 4)
        {
            int x = i / 4 % width;
            if (x >= fromX && x < toX) sum += 765 - (f[i] + f[i + 1] + f[i + 2]);
        }
        return sum;
    }

    [Fact]
    public async Task A_drawing_appears_under_the_pen_from_the_finished_picture_and_ends_exactly_as_it()
    {
        var before = Png("before.png", w: 400, h: 200);
        // The finished drawing: a thick black line across the middle.
        var after = Png("after.png", (px, w, h) => { for (int y = 92; y < 108; y++) for (int x = 40; x < 360; x++) px[y * w + x] = unchecked((int)0xFF000000); }, 400, 200);
        var c = new VideoComposition
        {
            Canvas = FullHd(hand: false),
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Image, Image = before, Seconds = 4, Transition = TransitionKind.Cut,
                    Overlays = { new Overlay { Type = OverlayType.Draw, Start = 0.5, End = 2.5, Image = after, Size = 24, Points = new() { new double[] { 40, 100 }, new double[] { 360, 100 } } } },
                },
            },
        };
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var start = await r.RenderAsync(3);
        var middle = await r.RenderAsync(15);
        var end = await r.RenderAsync(32);
        var blank = await r.RenderAsync(0);
        long Drawn(byte[] f, int from = 0, int to = 1920) => Dark(f, 1920, from, to) - Dark(blank, 1920, from, to);
        long all = Drawn(end), half = Drawn(middle);
        Assert.True(all > 500_000, "the line is there at the end");
        Assert.Equal(0, Drawn(start));                                  // nothing before the pen goes down
        Assert.InRange(half, all / 4, all * 3 / 4);                     // half way: about half the line
        Assert.True(Drawn(middle, 710, 960) > 4 * Drawn(middle, 960, 1210), "the line grows from where the pen started");
        // Once the button is let go, the screen is the finished picture itself.
        using var finished = new CompositionRenderer(new CompositionTimeline(new VideoComposition
        {
            // The same screen with the finished picture from the start.
            Canvas = c.Canvas, Scenes = { new Scene { Kind = SceneKind.Image, Image = after, Seconds = 4, Transition = TransitionKind.Cut } },
        }), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        Assert.Equal(await finished.RenderAsync(32), end);
    }

    [Fact]
    public async Task Ink_is_laid_down_where_there_is_no_finished_picture_and_the_hand_holds_the_pen()
    {
        var before = Png("plain.png", w: 400, h: 200);
        var c = new VideoComposition
        {
            Canvas = FullHd(hand: true),
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Image, Image = before, Seconds = 3, Transition = TransitionKind.Cut,
                    Overlays = { new Overlay { Type = OverlayType.Draw, Start = 0.2, Color = "#FF0000", Size = 4, Cursor = CursorShape.Pen, Smooth = true,
                                               Points = new() { new double[] { 60, 60 }, new double[] { 200, 140 }, new double[] { 340, 60 } } } },
                },
            },
        };
        var t = new CompositionTimeline(c, null, _ => (400, 200));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var stroke = t.Hands[0]!.Strokes[0];
        static int Red(byte[] f) { int n = 0; for (int i = 0; i < f.Length; i += 4) if (f[i + 2] > 200 && f[i + 1] < 80 && f[i] < 80) n++; return n; }
        int frame(double s) => (int)Math.Round(s * 10);
        Assert.Equal(0, Red(await r.RenderAsync(frame(stroke.Start) - 1)));
        int some = Red(await r.RenderAsync(frame((stroke.Start + stroke.End) / 2)));
        int done = Red(await r.RenderAsync(frame(t.Lengths[0]) - 1));
        Assert.True(some > 0 && some < done, $"the ink grows: {some} then {done}");
        Assert.Equal(CursorShape.Pen, t.Hands[0]!.At(stroke.End)!.Value.Cursor);
    }

    [Fact]
    public async Task The_pointer_stays_on_the_screen_in_a_scene_that_carries_it_on()
    {
        var shot = Png("screen.png", w: 400, h: 200);
        VideoComposition Make(bool hand) => new()
        {
            Canvas = FullHd(hand),
            Scenes =
            {
                new Scene { Kind = SceneKind.Image, Image = shot, Seconds = 2, Transition = TransitionKind.Cut,
                            Overlays = { new Overlay { Type = OverlayType.Pointer, Start = 0.1, End = 1, X = 40, Y = 40, ToX = 200, ToY = 100 } } },
                new Scene { Kind = SceneKind.Image, Image = shot, Seconds = 2, Transition = TransitionKind.Cut },
            },
        };
        using var withHand = new CompositionRenderer(new CompositionTimeline(Make(true)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        using var without = new CompositionRenderer(new CompositionTimeline(Make(false)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var a = await withHand.RenderAsync(25);
        var b = await without.RenderAsync(25);
        // The pointer rests at 200, 100 of the picture: 960, 540 in the frame, its arrow reaching right and down.
        Assert.True(Dark(a, 1920, 955, 1010) > Dark(b, 1920, 955, 1010) + 20_000, "the pointer is drawn where the hand left it");
        Assert.Equal(Dark(a, 1920, 0, 940), Dark(b, 1920, 0, 940));
    }

    [Fact]
    public async Task The_screen_changes_to_the_picture_after_a_click_as_the_button_comes_up()
    {
        var before = Png("tools.png", w: 400, h: 200);
        // After the click: a black bar across the left of the picture (a menu that opened).
        var after = Png("menu.png", (px, w, h) => { for (int y = 20; y < 60; y++) for (int x = 40; x < 220; x++) px[y * w + x] = unchecked((int)0xFF000000); }, 400, 200);
        var c = new VideoComposition
        {
            Canvas = FullHd(hand: true),
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Image, Image = before, Seconds = 2, Transition = TransitionKind.Cut,
                    // The hand stays right of frame x 1000 (picture x 232), away from where the bar appears.
                    Overlays = { new Overlay { Type = OverlayType.Pointer, Start = 0.1, End = 0.6, X = 350, Y = 180, ToX = 300, ToY = 150, Click = PointerClick.Left, Image = after } },
                },
            },
        };
        var t = new CompositionTimeline(c, null, _ => (400, 200));
        double at = Assert.Single(t.Hands[0]!.Changes).At;
        Assert.InRange(at, 0.75, 0.9);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        long Left(byte[] f) => Dark(f, 1920, 710, 1000);
        long blank = Left(await r.RenderAsync(0));
        Assert.Equal(blank, Left(await r.RenderAsync(7)));              // pressed, not yet let go
        Assert.True(Left(await r.RenderAsync(10)) > blank + 1_000_000, "the menu is open once the button is up");
    }

    [Fact]
    public void Changes_are_only_the_pixels_the_drawing_added()
    {
        var before = Png("b.png");
        var after = Png("a.png", (px, w, h) => px[50 * w + 100] = unchecked((int)0xFF000000));
        var c = new VideoComposition { Scenes = { Screen() } };
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var changes = r.Changes(new BitmapImage(new Uri(before)), new BitmapImage(new Uri(after)));
        var px = new int[200 * 100];
        changes.CopyPixels(px, 200 * 4, 0);
        Assert.Equal(9, px.Count(p => p != 0));                          // the pixel and the ring around it, for soft edges
        Assert.Equal(unchecked((int)0xFF000000), px[50 * 200 + 100]);
    }
}
