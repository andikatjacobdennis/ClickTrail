using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Drawn characters: parts joined at pivots, limbs that reach, walks with planted feet, mouths, eyes, gestures, props.</summary>
public sealed class CharacterTests
{
    private const double Aspect = 16.0 / 9;

    /// <summary>Words said one after another, each 0.3 s with 0.05 s between, sentences ending as written.</summary>
    private static List<TimedWord> Said(string text, double start = 0.5)
    {
        var list = new List<TimedWord>();
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            list.Add(new TimedWord(w, start, start + 0.3));
            start += w.EndsWith('.') || w.EndsWith('?') || w.EndsWith('!') ? 0.75 : 0.35;
        }
        return list;
    }

    private static Stage Kid(params StageStep[] steps) => new()
    {
        Characters = { ["ana"] = new StageCharacter { Rig = "sample:kid", X = 0.2 } },
        Steps = steps.ToList(),
    };

    [Fact]
    public void The_samples_come_in_four_views_with_the_same_parts()
    {
        foreach (var name in CharacterSamples.Names)
        {
            var front = CharacterSamples.Sample(name, "front")!;
            Assert.Equal(100, front.Height);
            Assert.True(front.Has("hips", "torso", "head", "upperArmL", "forearmL", "handL", "upperArmR", "forearmR", "handR", "thighL", "shinL", "footL", "thighR", "shinR", "footR"));
            foreach (var view in CharacterSamples.Views)
            {
                var rig = CharacterSamples.Sample(name, view)!;
                Assert.Equal(front.Parts.Select(p => p.Name), rig.Parts.Select(p => p.Name));
                // Seen from the side, the far arm is drawn behind the body, a shade darker; from the front neither is.
                var far = rig.Parts[rig["upperArmR"]];
                Assert.Equal(view is "side" or "three-quarter", far.Shapes[0].Fill.EndsWith('-'));
                Assert.Equal(view is "side" or "three-quarter", far.Z < rig.Parts[rig["torso"]].Z);
                Assert.Equal(view == "back" ? 0 : view == "side" ? 1 : 2, rig.Eyes.Count);
            }
            foreach (var hand in CharacterSamples.Hands) Assert.True(front.Parts[front["handR"]].ShapeSwaps.ContainsKey(hand));
        }
        Assert.True(CharacterSamples.Sample("grown", "front")!.Parts.Single(p => p.Name == "tie").Soft);
        Assert.Null(CharacterSamples.Sample("robot", "front"));
        foreach (var prop in CharacterSamples.Props) Assert.NotEmpty(CharacterSamples.Prop(prop)!);
    }

    [Fact]
    public void A_limb_reaches_a_point_bending_to_the_side_asked_or_points_straight_at_one_too_far()
    {
        var (_, _, middle, end) = RigBones.Reach((0, 0), 10, 10, (12, 5), (0, 1));
        Assert.Equal(12, end.X, 6);
        Assert.Equal(5, end.Y, 6);
        Assert.Equal(10, Math.Sqrt(middle.X * middle.X + middle.Y * middle.Y), 6);
        Assert.True(12 * middle.Y - 5 * middle.X > 0, "the joint bends to the side of the hint");
        var (_, _, other, _) = RigBones.Reach((0, 0), 10, 10, (12, 5), (0, -1));
        Assert.True(12 * other.Y - 5 * other.X < 0);
        var (upper, lower, _, far) = RigBones.Reach((0, 0), 10, 10, (40, 0), (0, 1));
        Assert.Equal(20, far.X, 3);
        Assert.Equal(0, upper, 3);
        Assert.Equal(0, lower, 3);

        // Parts turn about their pivots and carry what hangs from them.
        var rig = CharacterSamples.Sample("kid", "front")!;
        var angles = new double[rig.Parts.Count];
        var moved = rig.Place(angles, (3, 4));
        foreach (var (p, i) in rig.Parts.Select((p, i) => (p, i)))
        {
            var at = moved[i].Apply(p.Pivot.X, p.Pivot.Y);
            Assert.Equal(p.Pivot.X + 3, at.X, 9);
            Assert.Equal(p.Pivot.Y + 4, at.Y, 9);
        }
        angles[rig["torso"]] = 0.5;
        var turned = rig.Place(angles, (0, 0));
        var torso = rig.Parts[rig["torso"]].Pivot;
        var head = turned[rig["head"]].Apply(rig.Parts[rig["head"]].Pivot.X, rig.Parts[rig["head"]].Pivot.Y);
        var restHead = rig.Parts[rig["head"]].Pivot;
        Assert.Equal(Math.Sqrt(Math.Pow(restHead.X - torso.X, 2) + Math.Pow(restHead.Y - torso.Y, 2)), Math.Sqrt(Math.Pow(head.X - torso.X, 2) + Math.Pow(head.Y - torso.Y, 2)), 9);
        Assert.True(head.X > 0, "turned forward, the head leans that way");
        Assert.Equal(0.5, rig.WorldTurn(rig["handL"], angles), 9);
    }

    [Fact]
    public void The_caricatures_have_big_egg_heads_and_wave_where_the_hand_is_seen()
    {
        Assert.False(CharacterSamples.Sample("kid", "front")!.Toon);
        foreach (var name in new[] { "pal", "boss" })
        {
            var rig = CharacterSamples.Sample(name, "front")!;
            Assert.True(rig.Toon);
            var outline = rig.Parts[rig["head"]].Shapes[0].Points;
            var xs = outline.Where((_, k) => k % 2 == 0).ToList();
            var ys = outline.Where((_, k) => k % 2 == 1).ToList();
            double tall = ys.Max() - ys.Min(), wide = xs.Max() - xs.Min();
            Assert.InRange(tall / rig.Height, 0.35, 0.45);
            Assert.True(wide > tall, "a little wider than tall");

            // From the front the waving hand is out beside the head; turned, it is held out in front, drawn over the head.
            foreach (var view in new[] { "front", "three-quarter" })
            {
                var stage = new Stage
                {
                    Characters = { ["sam"] = new StageCharacter { Rig = "sample:" + name, X = 0.5, View = view } },
                    Steps = { new StageStep { Do = "wave", Seconds = 2 } },
                };
                var plan = Characters.Plan(stage, Array.Empty<TimedWord>(), Aspect);
                var wave = plan.Actors[0].Arms.Single(a => a.Kind == "wave");
                for (double t = wave.T0 + 0.5; t < wave.T1 - 0.3; t += 0.05)
                {
                    var pose = plan.Pose(0, t);
                    var placed = pose.Rig.Place(pose.Angles, pose.Move);
                    var (hand, at) = new[] { "handL", "handR" }.Select(h =>
                    {
                        int i = pose.Rig[h];
                        var c = pose.Rig.Parts[i].Shapes[0].Points;
                        return (i, placed[i].Apply(c[0], c[1]));
                    }).MinBy(h => h.Item2.Y);
                    int head = pose.Rig["head"];
                    var local = placed[head].Inverse().Apply(at.X, at.Y);
                    bool hidden = Inside(pose.Rig.Parts[head].Shapes[0].Points, local.X, local.Y) && pose.Layers.GetValueOrDefault(hand) <= 0;
                    Assert.False(hidden, $"{name} seen {view}: the waving hand is hidden behind the head at {t:0.00} s");
                }
            }
        }

        // "facing": "left" on a character, said as a turn step says it, faces it left.
        var faced = new Stage { Characters = { ["max"] = new StageCharacter { Rig = "sample:boss", View = "three-quarter", Facing = "left" } } };
        Assert.Equal(-1, Characters.Plan(faced, Array.Empty<TimedWord>(), Aspect).Pose(0, 0).Facing);
    }

    [Fact]
    public void A_speaker_nods_a_little_with_the_words()
    {
        var said = Said("Hello there. I have something to tell you about the plan for today.");
        var plan = Characters.Plan(Kid(), said, Aspect);
        int head = plan.Pose(0, 0).Rig["head"];
        double Range(double from) =>
            Enumerable.Range(0, 30).Select(i => plan.Pose(0, from + i / 30.0).Angles[head]).Max()
            - Enumerable.Range(0, 30).Select(i => plan.Pose(0, from + i / 30.0).Angles[head]).Min();
        Assert.True(Range(said[3].Start) > 2 * Range(said[^1].End + 2), "the head moves more while it speaks");
    }

    private static bool Inside(double[] polygon, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length / 2 - 1; i < polygon.Length / 2; j = i++)
        {
            double xi = polygon[2 * i], yi = polygon[2 * i + 1], xj = polygon[2 * j], yj = polygon[2 * j + 1];
            if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    private static (double X, double Y) FootOnScreen(StagePlan plan, double t, string foot)
    {
        var pose = plan.Pose(0, t);
        int part = pose.Rig[foot];
        var p = pose.Rig.Parts[part].Pivot;
        var at = pose.Rig.Place(pose.Angles, pose.Move)[part].Apply(p.X, p.Y);
        return pose.OnScreen(at.X, at.Y, Aspect, plan.Stage.Floor);
    }

    [Fact]
    public void A_walk_keeps_each_foot_where_it_lands_and_ends_where_it_was_sent()
    {
        var plan = Characters.Plan(Kid(new StageStep { Do = "walk", X = 0.7 }), Array.Empty<TimedWord>(), Aspect);
        Assert.Empty(plan.Notes);
        var travel = plan.Actors[0].Travels.Single();
        Assert.Equal(1, travel.Facing);
        // It turns to walk (front to three-quarter to side), and back after.
        Assert.Equal(new[] { 45.0, 90, 45, 0 }, plan.Actors[0].Turns.Select(x => x.Theta));
        Assert.Equal("side", Characters.ViewOf(plan.ThetaAt(plan.Actors[0], (travel.T0 + travel.T1) / 2).Theta).View);
        Assert.Equal(travel.Swings, plan.Sounds.Count(s => s.Sound == "step"));
        double ground = FootOnScreen(plan, 0.1, "footL").Y;
        foreach (var foot in new[] { "footL", "footR" })
        {
            var last = FootOnScreen(plan, travel.T0, foot);
            int planted = 0;
            for (double t = travel.T0 + 1 / 60.0; t <= travel.T1; t += 1 / 60.0)
            {
                var now = FootOnScreen(plan, t, foot);
                if (Math.Abs(now.Y - ground) < 0.0008 && Math.Abs(last.Y - ground) < 0.0008)
                {
                    Assert.True(Math.Abs(now.X - last.X) < 0.0015, $"{foot} slides at {t:0.00}: {last.X:0.0000} to {now.X:0.0000}");
                    planted++;
                }
                Assert.True(now.Y <= ground + 0.0008, $"{foot} goes into the floor at {t:0.00}");
                last = now;
            }
            Assert.True(planted > 20, $"{foot} is planted for a while");
        }
        Assert.Equal(0.7, plan.Pose(0, travel.T1 + 1).X, 9);
        var feet = (FootOnScreen(plan, travel.T1 + 1, "footL").X + FootOnScreen(plan, travel.T1 + 1, "footR").X) / 2;
        Assert.Equal(0.7, feet, 2);

        // The body leans on as it stops, and settles back.
        double stopped = travel.T1;
        double lean = Enumerable.Range(0, 30).Max(i => Math.Abs(plan.Pose(0, stopped + i / 60.0).Angles[plan.Pose(0, stopped).Rig["torso"]]));
        Assert.True(lean > 0.02, $"leans on by {lean:0.000}");
        Assert.True(Math.Abs(plan.Actors[0].Lean[^1]) < 0.005);

        // On the spot: the feet still step, the body stays.
        plan = Characters.Plan(Kid(new StageStep { Do = "walk", Seconds = 2 }), Array.Empty<TimedWord>(), Aspect);
        var spot = plan.Actors[0].Travels.Single();
        Assert.True(spot.InPlace);
        Assert.Equal(0.2, plan.Pose(0, (spot.T0 + spot.T1) / 2).X, 9);
    }

    [Fact]
    public void A_jump_dips_first_rises_with_a_stretch_and_settles()
    {
        var plan = Characters.Plan(Kid(new StageStep { Do = "jump" }), Array.Empty<TimedWord>(), Aspect);
        var jump = plan.Actors[0].Jumps.Single();
        Assert.True(plan.Pose(0, jump.T0 + 0.18).Move.Y > 5, "it dips before it jumps");
        var top = plan.Pose(0, jump.T0 + 0.28 + jump.Air / 2);
        Assert.True(top.Move.Y < -25, "it is in the air");
        Assert.True(plan.Pose(0, jump.T0 + 0.29).Squash.Y > 1.05, "stretched as it leaves the ground");
        Assert.True(plan.Pose(0, jump.T0 + 0.28 + jump.Air + 0.09).Squash.Y < 0.95, "squashed as it lands");
        Assert.Equal(0, plan.Pose(0, jump.End + 0.5).Move.Y, 6);
        Assert.Contains(plan.Sounds, s => s.Sound == "jump");
        Assert.Contains(plan.Sounds, s => s.Sound == "land");
    }

    [Fact]
    public void Mouth_shapes_follow_the_sounds_of_the_words()
    {
        Assert.Equal(new[] { "mbp", "a", "mbp" }, Characters.Sounds("map").Select(s => s.Shape));
        Assert.Equal(new[] { "mbp", "a", "e" }, Characters.Sounds("make").Select(s => s.Shape));     // the last e is not said
        Assert.Equal(new[] { "l" }, Characters.Sounds("The").Select(s => s.Shape));
        Assert.Equal(new[] { "fv", "u", "l" }, Characters.Sounds("food,").Select(s => s.Shape));
        var words = new List<TimedWord> { new("map", 1.0, 1.3), new("food.", 1.6, 2.0) };
        var shapes = Characters.MouthShapes(words);
        Assert.Equal((1.0, "mbp"), shapes[0]);
        Assert.Contains((1.3, "rest"), shapes);                                         // a gap: the lips rest
        Assert.Equal((2.0, "rest"), shapes[^1]);
        Assert.Equal(1.6, shapes.Single(s => s.Shape == "fv").At, 9);

        // The first character says the narration when no one is given lines; its mouth moves with it.
        var said = Said("Many maps.");
        var plan = Characters.Plan(Kid(), said, Aspect);
        Assert.Equal("mbp", plan.Pose(0, said[0].Start + 0.01).Mouth);
        Assert.True(plan.Pose(0, said[0].Start + 0.01).Talking);
        Assert.Equal("rest", plan.Pose(0, said[^1].End + 0.5).Mouth);
        // A mouth shape by hand wins.
        plan = Characters.Plan(Kid(new StageStep { Do = "mouth", Mouth = "o", At = new Moment { Seconds = 3 }, Seconds = 0.5 }), said, Aspect);
        Assert.Equal("o", plan.Pose(0, 3.2).Mouth);
    }

    [Fact]
    public void The_3D_presenter_takes_the_shape_of_each_sound()
    {
        byte[] Pixels(string? mouth)
        {
            byte[] bytes = Array.Empty<byte>();
            var thread = new Thread(() =>
            {
                var frame = new Mascot3D(Colors.SteelBlue, Colors.Orange).Render(240, 1.0, 0.6, 0, default, mouth);
                bytes = new byte[frame.PixelWidth * frame.PixelHeight * 4];
                frame.CopyPixels(bytes, frame.PixelWidth * 4, 0);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return bytes;
        }
        int Differ(byte[] a, byte[] b) => a.Zip(b).Count(p => Math.Abs(p.First - p.Second) > 40);
        var open = Pixels("a");
        var round = Pixels("o");
        var shut = Pixels("mbp");
        Assert.True(Differ(open, shut) > 100, "an open mouth and closed lips look different");
        Assert.True(Differ(open, round) > 20, "a wide mouth and a round one look different");
        Assert.Equal(0, Differ(shut, Pixels("rest")));                                  // closed either way
    }

    [Fact]
    public void Lines_go_to_their_speakers_who_look_at_each_other_and_the_listener_reacts()
    {
        var said = Said("Hello Ben. How are you? I am fine!");
        var stage = new Stage
        {
            Characters = { ["ana"] = new StageCharacter { X = 0.3 }, ["ben"] = new StageCharacter { Rig = "sample:grown", X = 0.7 } },
            Steps =
            {
                new StageStep { Who = "ana", Do = "say", At = new Moment { Word = "Hello" }, Target = "ben" },
                new StageStep { Who = "ben", Do = "say", At = new Moment { Word = "I" } },
            },
        };
        var plan = Characters.Plan(stage, said, Aspect);
        var ana = plan.Actors[0];
        var ben = plan.Actors[1];
        double benStarts = said.First(w => w.Text == "I").Start;
        Assert.Equal(benStarts - 0.02, ana.Speaking.Single().T1, 6);                    // her line runs until his starts
        Assert.True(plan.Pose(0, said[1].Start + 0.01).Talking);
        Assert.False(plan.Pose(1, said[1].Start + 0.01).Talking);
        Assert.True(plan.Pose(1, benStarts + 0.01).Talking);
        // They look at each other: Ana, on the left, looks right; Ben looks left.
        Assert.True(plan.Pose(0, said[1].Start).Gaze.X > 0.5);
        Assert.True(plan.Pose(1, said[1].Start).Gaze.X < -0.5);
        // Her question makes him curious; his "fine!" surprises her a little.
        var question = said.First(w => w.Text == "you?");
        Assert.True(plan.Pose(1, question.End + 0.2).Face.BrowY > Face.For(Emotion.Neutral).BrowY + 0.1);
        Assert.Contains(ana.Reacts, r => r.Face == Face.For(Emotion.Surprised));
        Assert.Contains(ana.Brows, b => b.T0 < question.Start);                          // her own brows go up at her question
    }

    [Fact]
    public void Hands_beat_on_stressed_words_only_when_they_are_free()
    {
        var said = Said("This is the most important idea of today. Remember it.");
        var plan = Characters.Plan(Kid(), said, Aspect);
        var stressed = Characters.StressedWords(said);
        Assert.Contains(stressed, w => w.Text == "important");
        Assert.DoesNotContain(stressed, w => w.Text is "is" or "the" or "of");
        var beats = plan.Actors[0].Arms.Where(a => a.Kind == "beat").ToList();
        Assert.Equal(stressed.Count, beats.Count);
        foreach (var (beat, word) in beats.Zip(stressed)) Assert.Equal(word.Start, beat.T0 + beat.Apex, 6);   // the beat lands on the word

        // A hand already busy waving gets no beat.
        plan = Characters.Plan(Kid(new StageStep { Do = "wave", At = new Moment { Seconds = 0.3 }, Seconds = 9 }), said, Aspect);
        Assert.DoesNotContain(plan.Actors[0].Arms, a => a.Kind == "beat" && a.T0 < 1.9);
        Assert.Empty(Characters.Plan(new Stage { Gestures = false, Characters = { ["ana"] = new StageCharacter() } }, said, Aspect).Actors[0].Arms);
    }

    [Fact]
    public void Faces_blend_from_one_feeling_to_the_next_and_eyes_blink_wink_and_look()
    {
        var plan = Characters.Plan(Kid(
            new StageStep { Do = "feel", Feel = "happy", At = new Moment { Seconds = 1 } },
            new StageStep { Do = "feel", Mix = new() { ["happy"] = 0.5, ["surprised"] = 0.5 }, At = new Moment { Seconds = 3 } },
            new StageStep { Do = "wink", Hand = "left", At = new Moment { Seconds = 5 }, Seconds = 0.6 },
            new StageStep { Do = "look", Point = new() { 0.9, 0.2 }, At = new Moment { Seconds = 6 } },
            new StageStep { Do = "brows", Brows = new() { 1, -1 }, At = new Moment { Seconds = 7 } }), Array.Empty<TimedWord>(), Aspect);
        var happy = Face.For(Emotion.Happy);
        var neutral = Face.For(Emotion.Neutral);
        Assert.Equal(neutral.Smile, plan.Pose(0, 0.9).Face.Smile, 6);
        double half = plan.Pose(0, 1.175).Face.Smile;
        Assert.InRange(half, neutral.Smile + 0.1, happy.Smile - 0.1);                   // on its way
        Assert.Equal(happy.Smile, plan.Pose(0, 2).Face.Smile, 6);
        var mixed = plan.Pose(0, 4).Face;
        Assert.Equal((happy.MouthO + Face.For(Emotion.Surprised).MouthO) / 2, mixed.MouthO, 6);
        var wink = plan.Pose(0, 5.3);
        Assert.True(wink.EyeL < 0.1 && wink.EyeR > 0.9);
        var look = plan.Pose(0, 6.5);
        Assert.True(look.Gaze.X > 0.5 && look.Gaze.Y < 0, "up and to the right");
        var brows = plan.Pose(0, 7.5);
        Assert.Equal((1.0, -1.0), (brows.BrowL, brows.BrowR));
        // Blinks come now and then, the eyes shut for a moment.
        double blink = plan.Actors[0].Blinks.First();
        Assert.True(plan.Pose(0, blink + 0.08).EyeL < 0.05);
        Assert.Equal(1, plan.Pose(0, blink + 0.3).EyeL, 6);
    }

    [Fact]
    public void Turning_swaps_drawings_through_the_views_between()
    {
        var plan = Characters.Plan(Kid(
            new StageStep { Do = "turn", View = "side", Facing = "left" },
            new StageStep { Do = "turn", View = "back" }), Array.Empty<TimedWord>(), Aspect);
        var turns = plan.Actors[0].Turns.Select(x => x.Theta).ToList();
        Assert.Equal(new[] { -45.0, -90, -135, -180 }, turns);
        var side = plan.Pose(0, plan.StepTimes[0].End + 0.01);
        Assert.Equal(("side", -1), (side.Rig.View, side.Facing));
        Assert.Equal("back", plan.Pose(0, 5).Rig.View);
        Assert.True(plan.Pose(0, plan.Actors[0].Turns[0].At).Squash.X < 0.95, "squashed across as a drawing is swapped");
    }

    [Fact]
    public void Props_are_picked_up_passed_hand_to_hand_and_hands_are_shaken()
    {
        var stage = new Stage
        {
            Characters = { ["ana"] = new StageCharacter { X = 0.42 }, ["ben"] = new StageCharacter { Rig = "sample:grown", X = 0.58, Holding = "cup" } },
            Props = new() { ["cup"] = new StageProp { Sample = "cup" }, ["ball"] = new StageProp { Sample = "ball", At = new() { 0.36, 0.84 } } },
            Steps =
            {
                new StageStep { Who = "ana", Do = "hold", Prop = "ball" },
                new StageStep { Who = "ben", Do = "give", Target = "ana", Prop = "cup" },
                new StageStep { Who = "ana", Do = "shake", Target = "ben" },
            },
        };
        Assert.Empty(Characters.Problems(stage));
        var plan = Characters.Plan(stage, Array.Empty<TimedWord>(), Aspect);
        Assert.Empty(plan.Notes);
        var (hold, give, shake) = (plan.StepTimes[0], plan.StepTimes[1], plan.StepTimes[2]);
        Assert.Equal(-1, plan.PropAt("ball", hold.Start + 0.1).Holder);
        Assert.Equal((0, "L"), plan.PropAt("ball", hold.End));                         // the ball is on her left
        Assert.Equal(1, plan.PropAt("cup", give.Start + 0.3).Holder);
        Assert.Equal(0, plan.PropAt("cup", give.End).Holder);
        // He passes with his near hand (the cup goes to it first), and she takes it in hers.
        Assert.Equal("L", plan.PropAt("cup", give.Start + 0.3).Hand);
        Assert.Equal("R", plan.PropAt("cup", give.End).Hand);
        var pose = plan.Pose(0, give.End);
        Assert.Equal("fist", pose.Drawings[pose.Rig["handR"]]);
        // Shaking hands: both hands meet in the middle and go up and down.
        var a = plan.Pose(0, shake.Start + 0.9);
        var b = plan.Pose(1, shake.Start + 0.9);
        (double X, double Y) Hand(StagePose p, string name)
        {
            int part = p.Rig[name];
            var pivot = p.Rig.Parts[part].Pivot;
            var at = p.Rig.Place(p.Angles, p.Move)[part].Apply(pivot.X, pivot.Y);
            return p.OnScreen(at.X, at.Y, Aspect, stage.Floor);
        }
        var (ha, hb) = (Hand(a, "handR"), Hand(b, "handL"));
        Assert.True(Math.Abs(ha.X - hb.X) < 0.03, $"hands meet: {ha.X:0.000} and {hb.X:0.000}");

        // Too far apart: it is said, not hidden.
        stage.Characters["ben"].X = 0.95;
        plan = Characters.Plan(stage, Array.Empty<TimedWord>(), Aspect);
        Assert.Contains(plan.Notes, n => n.Contains("too far apart to pass something"));
        stage.Props!["ball"].At = new() { 0.05, 0.84 };
        Assert.Contains(Characters.Plan(stage, Array.Empty<TimedWord>(), Aspect).Notes, n => n.Contains("cannot reach the ball"));
    }

    [Fact]
    public void Poses_are_saved_mirrored_and_used_again_and_colours_fade_to_new_ones()
    {
        var stage = Kid(
            new StageStep { Do = "pose", Pose = "cheer", At = new Moment { Seconds = 1 } },
            new StageStep { Do = "pose", Pose = "cheer", Mirror = true, At = new Moment { Seconds = 3 } },
            new StageStep { Do = "colours", Colours = new() { ["shirt"] = "#2E7D32" }, At = new Moment { Seconds = 5 } });
        stage.Characters["ana"].Poses = new() { ["cheer"] = new() { ["upperArmR"] = -150, ["forearmR"] = -20, ["head"] = 8 } };
        Assert.Empty(Characters.Problems(stage));
        var plan = Characters.Plan(stage, Array.Empty<TimedWord>(), Aspect);
        var rig = CharacterSamples.Sample("kid", "front")!;
        var held = plan.Pose(0, 2.5);
        Assert.Equal(-150 * Math.PI / 180, held.Angles[rig["upperArmR"]], 3);
        Assert.Equal(8 * Math.PI / 180, held.Angles[rig["head"]], 1);
        var mirrored = plan.Pose(0, 4.5);
        Assert.Equal(150 * Math.PI / 180, mirrored.Angles[rig["upperArmL"]], 3);
        Assert.Equal(-8 * Math.PI / 180, mirrored.Angles[rig["head"]], 1);
        Assert.Equal(((byte)0xE0, (byte)0x53, (byte)0x3D), plan.Pose(0, 4.9).Colours["shirt"]);
        Assert.Equal(((byte)0x2E, (byte)0x7D, (byte)0x32), plan.Pose(0, 5.5).Colours["shirt"]);
        var between = plan.Pose(0, 5.2).Colours["shirt"];
        Assert.InRange((int)between.G, 0x54, 0x7C);
    }

    [Fact]
    public void Stages_are_checked()
    {
        string[] Problems(Action<Stage> change)
        {
            var stage = Kid(new StageStep { Do = "walk", X = 0.6 });
            stage.Props = new() { ["book"] = new StageProp { Sample = "book", At = new() { 0.5, 0.8 } } };
            change(stage);
            return Characters.Problems(stage).ToArray();
        }
        Assert.Empty(Problems(_ => { }));
        Assert.Contains(Problems(s => s.Characters.Clear()), p => p.Contains("at least one character"));
        Assert.Contains(Problems(s => s.Characters["ana"].Facing = "up"), p => p.Contains("\"facing\" is \"left\" or \"right\""));
        Assert.Contains(Problems(s => s.Characters["ana"].Rig = "sample:robot"), p => p.Contains("\"rig\" is one of \"sample:kid\", \"sample:grown\", \"sample:pal\""));
        Assert.Contains(Problems(s => s.Steps[0].Do = "fly"), p => p.Contains("\"do\" is one of"));
        Assert.Contains(Problems(s => s.Steps[0].X = null), p => p.Contains("say where to walk"));
        Assert.Contains(Problems(s => s.Steps[0].Who = "zed"), p => p.Contains("no character \"zed\""));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "look" })), p => p.Contains("say what to look at"));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "feel", Feel = "hungry" })), p => p.Contains("\"feel\" is an emotion"));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "give", Prop = "book" })), p => p.Contains("give needs \"target\""));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "mouth", Mouth = "x" })), p => p.Contains("\"mouth\" is one of"));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "colours", Colours = new() { ["cape"] = "#FF0000" } })), p => p.Contains("not a slot"));
        Assert.Contains(Problems(s => s.Steps.Add(new StageStep { Do = "pose", Pose = "dab" })), p => p.Contains("\"pose\" is one of"));
        Assert.Contains(Problems(s => s.Props!["book"].Sample = "sword"), p => p.Contains("\"sample\" is one of"));
        Assert.Contains(Problems(s => s.Characters["ana"].Holding = "pen"), p => p.Contains("no prop \"pen\""));
        Assert.Contains(Problems(s => s.Characters["ana"].Parts = new() { new StagePart { Name = "body", Image = "b.png", Pivot = new() { 1, 2 } } }), p => p.Contains("needs \"ground\""));
        Assert.Contains(Problems(s =>
        {
            s.Characters["ana"].Parts = new() { new StagePart { Name = "body", Image = "b.png", Pivot = new() { 1, 2 } } };
            s.Characters["ana"].Ground = 100;
            s.Characters["ana"].Top = 0;
        }), p => p.Contains("needs thighL, shinL, footL"));

        var composition = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Stage, Seconds = 3 }, new Scene { Kind = SceneKind.Card, Title = "y", Stage = Kid() } } };
        var problems = composition.Validate().ToArray();
        Assert.Contains(problems, p => p.Contains("a stage scene needs \"stage\""));
        Assert.Contains(problems, p => p.Contains("\"stage\" belongs to stage scenes"));
    }

    [Fact]
    public void The_authors_own_art_is_joined_at_its_pivots_from_pictures_or_a_layered_file()
    {
        using var dir = new TempDir();
        string ora = Path.Combine(dir.Path, "kid.ora");
        using (var zip = ZipFile.Open(ora, ZipArchiveMode.Create))
        {
            var stack = zip.CreateEntry("stack.xml");
            using var w = new StreamWriter(stack.Open(), Encoding.UTF8);
            w.Write("""<image w="200" h="300"><stack><layer name="head" x="60" y="10" src="data/head.png"/><layer name="torso" x="50" y="90" src="data/torso.png"/><layer name="hips" x="55" y="170" src="data/hips.png"/></stack></image>""");
        }
        Assert.Equal(new[] { "hips", "torso", "head" }, Characters.Layers(ora).Select(l => l.Name));
        Assert.Equal("data/head.png", Characters.LayerSource(ora, "head"));
        var c = new StageCharacter
        {
            Art = ora, Ground = 290, Top = 10,
            Parts = new() { new StagePart { Name = "hips", Pivot = new() { 100, 180 } }, new StagePart { Name = "torso", Pivot = new() { 100, 172 } }, new StagePart { Name = "head", Pivot = new() { 100, 95 }, Soft = true } },
        };
        var rig = Characters.RigOf(c, "front", out var problem)!;
        Assert.Null(problem);
        Assert.Equal(280, rig.Height);
        Assert.Equal(rig["torso"], rig.Parts[rig["head"]].Parent);                    // the head hangs from the torso by its name
        Assert.Equal(rig["hips"], rig.Parts[rig["torso"]].Parent);
        Assert.Equal((60.0, 10.0), rig.Parts[rig["head"]].Offset);                    // where its layer is
        Assert.Equal(ora + "#head", rig.Parts[rig["head"]].Image);
        Assert.Equal(2, rig.Parts[rig["head"]].Z);
        c.Parts[0].Parent = "head";
        Assert.Null(Characters.RigOf(c, "front", out problem));
        Assert.Contains("hangs from itself", problem);
    }

    [Fact]
    public void A_stage_is_written_in_the_composition_and_drawn()
    {
        const string json = """
        { "title": "Stage", "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "captions": false },
          "scenes": [ { "kind": "stage", "seconds": 3, "stage": {
            "backdrop": "sample:park",
            "characters": { "ana": { "rig": "sample:kid", "x": 0.35, "holding": "apple" }, "ben": { "rig": "sample:grown", "x": 0.65, "view": "three-quarter", "left": true, "colours": { "shirt": "#3E6FB0" } } },
            "props": { "apple": { "sample": "apple" } },
            "steps": [ { "who": "ana", "do": "wave" }, { "who": "ben", "do": "nod", "together": true } ] } } ] }
        """;
        var c = VideoComposition.FromJson(json);
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(2, again.Scenes[0].Stage!.Characters.Count);
        Assert.Empty(c.Validate());
        var stage = c.Scenes[0].Stage!;
        Assert.Equal("sample:park", stage.Backdrop);
        Assert.True(stage.Characters["ben"].Left);
        Assert.Equal(2, stage.Steps.Count);
        int images = 0, geometries = 0;
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            Assert.NotNull(t.Lesson(0)?.Stage);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(1.0);
            void Walk(Drawing d)
            {
                if (d is DrawingGroup g) foreach (var child in g.Children) Walk(child);
                else if (d is GeometryDrawing) geometries++;
                else if (d is ImageDrawing) images++;
            }
            Walk(r.LastDrawing!);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(geometries > 60, $"the two characters and the park are drawn ({geometries} shapes)");
    }
}
