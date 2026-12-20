namespace ClickTrail.Core.Video;

public static partial class Characters
{
    public const double WalkStep = 0.42, RunStep = 0.27, TurnStep = 0.12;

    private static string ChannelOf(string act) => act switch
    {
        "walk" or "run" or "turn" or "jump" => "legs",
        "look" or "nod" or "shake-head" => "head",
        "feel" or "blink" or "wink" or "brows" => "face",
        "say" or "mouth" => "mouth",
        "colours" or "swap" or "wait" => "",
        _ => "arms",
    };

    /// <summary>The turn of a view: front 0, three-quarter 45, side 90 (to the right; less than 0 to the left), back 180.</summary>
    public static double ThetaOf(string view, int facing) => view.ToLowerInvariant() switch
    {
        "three-quarter" => 45 * facing,
        "side" => 90 * facing,
        "back" => 180,
        _ => 0,
    };

    /// <summary>The view drawn at a turn, and which way it faces.</summary>
    public static (string View, int Facing) ViewOf(double theta)
    {
        double a = ((theta % 360) + 540) % 360 - 180;
        int facing = a < 0 ? -1 : 1;
        double m = Math.Abs(a);
        return m < 22.5 ? ("front", 1) : m < 67.5 ? ("three-quarter", facing) : m < 157.5 ? ("side", facing) : ("back", 1);
    }

    /// <summary>A face mixed from emotions by amount ({ happy: 0.6, surprised: 0.4 }).</summary>
    public static Face MixFaces(IEnumerable<(Emotion Emotion, double Amount)> parts)
    {
        var list = parts.Where(p => p.Amount > 0).ToList();
        double sum = list.Sum(p => p.Amount);
        if (sum <= 0) return Face.For(Emotion.Neutral);
        double W(Func<Face, double> f) => list.Sum(p => f(Face.For(p.Emotion)) * p.Amount) / sum;
        bool wink = list.Where(p => Face.For(p.Emotion).Wink).Sum(p => p.Amount) / sum > 0.5;
        return new Face(W(f => f.BrowY), W(f => f.BrowTilt), W(f => f.EyeOpen), W(f => f.Pupil), W(f => f.Smile), W(f => f.MouthO),
            W(f => f.Blush), W(f => f.Sweat), wink, W(f => f.Energy));
    }

    public static Face Blend(Face a, Face b, double w) => new(
        a.BrowY + (b.BrowY - a.BrowY) * w, a.BrowTilt + (b.BrowTilt - a.BrowTilt) * w, a.EyeOpen + (b.EyeOpen - a.EyeOpen) * w,
        a.Pupil + (b.Pupil - a.Pupil) * w, a.Smile + (b.Smile - a.Smile) * w, a.MouthO + (b.MouthO - a.MouthO) * w,
        a.Blush + (b.Blush - a.Blush) * w, a.Sweat + (b.Sweat - a.Sweat) * w, w > 0.5 ? b.Wink : a.Wink, a.Energy + (b.Energy - a.Energy) * w);

    /// <summary>
    /// Works a stage out: each step's time (at its moment, or when the step before it is over, or with it when
    /// "together"; never before the same character's same part of the body is free), the walks, turns, jumps, arm
    /// moves, looks and faces, who speaks which words, and how the body and its soft parts settle.
    /// </summary>
    public static StagePlan Plan(Stage stage, IReadOnlyList<TimedWord> words, double aspect = 16.0 / 9)
    {
        var plan = new StagePlan(stage, aspect);
        var notes = new List<string>();
        var sounds = new List<(double At, string Sound)>();
        foreach (var (name, c) in stage.Characters)
        {
            var rigs = new Dictionary<string, Rig>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in CharacterSamples.Views)
                if (RigOf(c, v, out _) is { } r) rigs[v] = r;
            if (rigs.Count == 0) continue;
            var actor = new StagePlan.Actor { Name = name, Spec = c, Rigs = rigs, X0 = c.X, Theta0 = ThetaOf(c.View ?? "front", c.FacesLeft ? -1 : 1) };
            actor.Feels.Add((-1, Face.For(EmotionNamed(c.Feel) ?? Emotion.Neutral)));
            foreach (var (slot, colour) in c.Colours ?? new Dictionary<string, string>())
                if (Hex(colour) is { } rgb) actor.Colours.Add((-1, slot.ToLowerInvariant(), rgb));
            plan.Actors.Add(actor);
        }
        if (plan.Actors.Count == 0) { plan.Last = 1; return plan; }
        int IndexOf(string? name) => name is null ? -1 : plan.Actors.FindIndex(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        foreach (var (prop, p) in stage.Props ?? new Dictionary<string, StageProp>())
        {
            var times = plan.PropTimes[prop] = new List<(double, int, string)>();
            int holder = plan.Actors.FindIndex(a => string.Equals(a.Spec.Holding, prop, StringComparison.OrdinalIgnoreCase));
            times.Add((-1, holder, holder >= 0 ? "R" : ""));
        }

        // What each character is doing until when, and where it is at the end of what it does.
        var free = new Dictionary<(int, string), double>();
        double Free(int who, string channel) => channel.Length == 0 ? 0 : free.GetValueOrDefault((who, channel));
        var x = plan.Actors.Select(a => a.X0).ToArray();
        var theta = plan.Actors.Select(a => a.Theta0).ToArray();
        var times2 = new (double Start, double End)[stage.Steps.Count];
        double prevStart = 0.3, prevEnd = 0.3;
        bool anySay = stage.Steps.Any(s => Act(s) == "say");
        var spokenTo = new List<(int Speaker, int Line, int Listener)>();

        for (int k = 0; k < stage.Steps.Count; k++)
        {
            var step = stage.Steps[k];
            string act = Act(step);
            int who = IndexOf(Who(stage, step));
            if (who < 0 || !Actions.Contains(act)) { times2[k] = (prevEnd, prevEnd); continue; }
            var a = plan.Actors[who];
            var rig = a.Front;
            int other = act is "give" or "shake" ? IndexOf(step.Target) : -1;
            string channel = ChannelOf(act);
            double wanted = LessonSchedule.Time(step.At, words) ?? (k == 0 ? 0.3 : step.Together ? prevStart : prevEnd);
            double start = Math.Max(wanted, Free(who, channel));
            if (other >= 0) start = Math.Max(start, Free(other, "arms"));
            if (step.At is not null && start - wanted > 1) notes.Add($"stage step {k + 1} starts {start - wanted:0.0} seconds after its word, as {a.Name} is still busy.");
            double end = start;
            double H = rig.Height, U = aspect * H / a.Spec.Size;
            int facing = ViewOf(theta[who]).Facing;
            string defaultHand(double? towards) =>
                step.Hand is { } h ? (h == "left" ? "L" : "R")
                : ViewOf(theta[who]).View is "side" or "three-quarter" ? "L"
                : towards is { } tx && tx < x[who] ? "L" : "R";
            (double X, double Y)? TargetPoint(double at)
            {
                if (step.Point is { Count: 2 } pt) return (pt[0], pt[1]);
                if (step.Target is not { } target) return null;
                int t = IndexOf(target);
                if (t >= 0) return (x[t], stage.Floor - plan.Actors[t].Spec.Size * 0.82);
                if (stage.Props?.GetValueOrDefault(target) is { } prop)
                {
                    var (holder, _) = plan.PropAt(target, at);
                    if (holder >= 0) return (x[holder], stage.Floor - plan.Actors[holder].Spec.Size * 0.45);
                    if (prop.At is { Count: 2 } lies) return (lies[0], lies[1]);
                }
                return null;
            }
            double ArmLength(StagePlan.Actor who2) => (who2.Front.Length("upperArmL", "forearmL") + who2.Front.Length("forearmL", "handL")) * 1.1 / who2.Front.Height * who2.Spec.Size;
            (double X, double Y) Shoulder(int i) => (x[i], stage.Floor - plan.Actors[i].Spec.Size * 0.62);
            bool Within(int i, (double X, double Y) p, double extra = 0)
            {
                // Something low is reached by bending the knees, bringing the shoulder down by up to a third of the height.
                var s = Shoulder(i);
                double below = p.Y - s.Y, low = plan.Actors[i].Spec.Size * 0.32;
                below = below > 0 ? Math.Max(0, below - low) : below;
                return Math.Sqrt(Math.Pow((p.X - s.X) * aspect, 2) + below * below) <= ArmLength(plan.Actors[i]) + extra + 0.02;
            }

            switch (act)
            {
                case "walk" or "run":
                {
                    bool run = act == "run";
                    double from = x[who], to = step.X ?? from;
                    double d0 = to - from;
                    int dir = Math.Abs(d0) > 1e-6 ? Math.Sign(d0) : facing;
                    double walkTheta = (step.View is "three-quarter" ? 45 : 90) * dir;
                    double t = TurnTo(a, start, theta[who], walkTheta);
                    double stride = (run ? 0.5 : 0.32) * H / U, T = run ? RunStep : WalkStep;
                    var travel = new StagePlan.Travel
                    {
                        T0 = t, X0 = from, X1 = to, StepTime = T, Run = run, Facing = dir, Lift = (run ? 0.12 : 0.07) * H, Bob = (run ? 0.03 : 0.012) * H,
                    };
                    if (step.X is null)
                    {
                        travel.InPlace = true;
                        travel.Swings = Math.Max(2, (int)Math.Round((step.Seconds ?? 2) / T));
                        travel.Lead = stride;
                    }
                    else
                    {
                        int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(d0) / stride - 0.15));
                        travel.Swings = n + 1;
                        travel.Lead = d0 / n;
                    }
                    travel.T1 = t + travel.Swings * T;
                    if (Math.Abs(d0) > 1e-6 || travel.InPlace)
                    {
                        a.Travels.Add(travel);
                        for (int i = 1; i <= travel.Swings; i++) sounds.Add((t + i * T - 0.02, "step"));
                        end = travel.T1;
                    }
                    else end = t;
                    x[who] = to;
                    // Unless it was asked to walk in a view, it turns back to how it stood.
                    double after = step.View is null && Math.Abs(theta[who]) is < 22.5 or > 157.5 ? theta[who] : walkTheta;
                    end = TurnTo(a, end, walkTheta, after);
                    theta[who] = after;
                    break;
                }
                case "turn":
                {
                    var (view, face) = ViewOf(theta[who]);
                    int f = step.Facing is "left" ? -1 : step.Facing is "right" ? 1 : face;
                    double target = ThetaOf(step.View ?? (view == "front" && step.Facing is not null ? "three-quarter" : view), f);
                    end = TurnTo(a, start, theta[who], target);
                    theta[who] = target;
                    break;
                }
                case "jump":
                {
                    double h = (step.Height ?? 0.3) * H;
                    var j = new StagePlan.Jump { T0 = start, Height = h, X0 = x[who], X1 = step.X ?? x[who], Air = 0.55 * Math.Sqrt(Math.Max(0.05, step.Height ?? 0.3) / 0.3) };
                    a.Jumps.Add(j);
                    sounds.Add((start + 0.26, "jump"));
                    sounds.Add((start + 0.28 + j.Air, "land"));
                    x[who] = j.X1;
                    end = j.End;
                    break;
                }
                case "look":
                    a.Looks.Add((start, double.PositiveInfinity, step.Target, step.Point is { Count: 2 } lp ? (lp[0], lp[1]) : null));
                    end = start + 0.3;
                    break;
                case "nod" or "shake-head":
                    a.Nods.Add((start, act == "shake-head"));
                    end = start + 0.7;
                    break;
                case "feel":
                    a.Feels.Add((start, step.Mix is { Count: > 0 } mix
                        ? MixFaces(mix.Select(p => (EmotionNamed(p.Key) ?? Emotion.Neutral, p.Value)))
                        : Face.For(EmotionNamed(step.Feel) ?? Emotion.Neutral)));
                    end = start + 0.35;
                    break;
                case "blink":
                    a.Blinks.Add(start);
                    end = start + 0.2;
                    break;
                case "wink":
                    end = start + (step.Seconds ?? 0.5);
                    a.Winks.Add((start, end, step.Hand == "left"));
                    break;
                case "brows":
                    end = start + (step.Seconds ?? 1.5);
                    if (step.Brows is { Count: 2 } brows) a.Brows.Add((start, end, brows[0], brows[1]));
                    break;
                case "say":
                {
                    // Without "until", the line runs on until the next line starts (the steps after it wait only for its first sentence).
                    double? until = EndOf(step.Until, words) ?? (step.Seconds is { } sec ? start + sec : null);
                    end = Math.Max(until ?? SentenceEnd(words, start), start + 0.2);
                    a.Speaking.Add((start, until is null ? double.NaN : end));
                    if (step.Target is { } to && IndexOf(to) is var listener && listener >= 0 && listener != who)
                        spokenTo.Add((who, a.Speaking.Count - 1, listener));
                    break;
                }
                case "mouth":
                    end = start + (step.Seconds ?? 0.4);
                    a.MouthBy.Add((start, end, (step.Mouth ?? "rest").ToLowerInvariant()));
                    break;
                case "colours":
                    foreach (var (slot, colour) in step.Colours ?? new Dictionary<string, string>())
                        if (Hex(colour) is { } rgb) a.Colours.Add((start, slot.ToLowerInvariant(), rgb));
                    end = start + 0.4;
                    break;
                case "swap":
                    if (step.Part is { } part) a.Swaps.Add((start, part, step.Drawing, step.Layer));
                    end = start + 0.1;
                    break;
                case "wait":
                    end = start + (step.Seconds ?? 1);
                    break;
                case "pose":
                {
                    string pose = step.Pose ?? "rest";
                    var action = new StagePlan.ArmAction { T0 = start, T1 = start + 0.45, Kind = pose.ToLowerInvariant(), Left = true, Right = true, Hold = pose != "rest" };
                    if (a.Spec.Poses?.FirstOrDefault(p => p.Key.Equals(pose, StringComparison.OrdinalIgnoreCase)).Value is { } own)
                    {
                        action = new StagePlan.ArmAction { T0 = start, T1 = start + 0.45, Kind = "angles", Left = true, Right = true, Hold = true, Angles = new Dictionary<int, double>() };
                        foreach (var (partName, degrees) in own)
                        {
                            string named = step.Mirror ? Mirrored(partName) : partName;
                            if (rig[named] >= 0) action.Angles![rig[named]] = (step.Mirror ? -degrees : degrees) * Math.PI / 180;
                        }
                    }
                    a.Arms.Add(action);
                    end = action.T1;
                    break;
                }
                case "hold":
                {
                    var spot = TargetPoint(start) ?? (stage.Props?.GetValueOrDefault(step.Prop ?? "")?.At is { Count: 2 } lies ? (lies[0], lies[1]) : null);
                    var (holder, _) = plan.PropAt(step.Prop!, start);
                    if (holder == who) { end = start; break; }
                    if (holder >= 0) { notes.Add($"stage step {k + 1}: {plan.Actors[holder].Name} holds the {step.Prop}, so {a.Name} cannot pick it up; use \"give\"."); end = start; break; }
                    if (spot is not { } p) { notes.Add($"stage step {k + 1}: the {step.Prop} lies nowhere (give it \"at\")."); end = start; break; }
                    if (!Within(who, p, 0.04)) notes.Add($"stage step {k + 1}: {a.Name} cannot reach the {step.Prop} from where it stands; walk nearer first (to x {p.X:0.00}).");
                    // Something low, seen from the front or back: it turns part way towards the thing to bend down for it, and back after.
                    double stood = theta[who], reachAt = start;
                    bool low = p.Y > stage.Floor - a.Spec.Size * 0.45 && ViewOf(stood).View is "front" or "back";
                    if (low) reachAt = TurnTo(a, start, stood, ThetaOf("three-quarter", p.X < x[who] ? -1 : 1));
                    string hand = low ? "L" : defaultHand(p.X);
                    a.Arms.Add(new StagePlan.ArmAction { T0 = reachAt, T1 = reachAt + 1.1, Kind = "reach", Left = hand == "L", Right = hand == "R", Point = p, Apex = 0.45 });
                    plan.PropTimes[step.Prop!].Add((reachAt + 0.45, who, hand));
                    sounds.Add((reachAt + 0.45, "pickup"));
                    end = low ? TurnTo(a, reachAt + 1.1, ThetaOf("three-quarter", p.X < x[who] ? -1 : 1), stood) : reachAt + 1.1;
                    break;
                }
                case "give" or "shake":
                {
                    if (other < 0) { end = start; break; }
                    var b = plan.Actors[other];
                    var meet = ((x[who] + x[other]) / 2, stage.Floor - (a.Spec.Size + b.Spec.Size) / 2 * 0.46);
                    if (!Within(who, meet, 0.03) || !Within(other, meet, 0.03))
                        notes.Add($"stage step {k + 1}: {a.Name} and {b.Name} are too far apart to {(act == "give" ? "pass something" : "shake hands")} ({Math.Abs(x[who] - x[other]):0.00} of the frame); walk them closer first.");
                    else
                    {
                        // Big heads (the caricatures) need room: standing nearer than their heads are wide, the heads overlap.
                        double heads = (StagePlan.HeadHalfWidth(a.Front) / a.Front.Height * a.Spec.Size + StagePlan.HeadHalfWidth(b.Front) / b.Front.Height * b.Spec.Size) / aspect;
                        if (Math.Abs(x[who] - x[other]) < heads * 0.95)
                            notes.Add($"stage step {k + 1}: {a.Name} and {b.Name} stand so close that their heads overlap ({Math.Abs(x[who] - x[other]):0.00} of the frame); {heads:0.00} or more apart looks right.");
                    }
                    // The giver passes with the hand that holds the thing; each uses the hand nearer the other.
                    string mine = x[other] < x[who] ? "L" : "R", theirs = x[who] < x[other] ? "L" : "R";
                    if (ViewOf(theta[who]).View is "side" or "three-quarter") mine = "L";
                    if (ViewOf(theta[other]).View is "side" or "three-quarter") theirs = "L";
                    // A thing held in the far hand goes to the near one as the arm comes up.
                    if (act == "give" && step.Prop is { } carried && plan.PropAt(carried, start) is { Holder: var h, Hand: var held } && h == who && held != mine)
                        plan.PropTimes[carried].Add((start + 0.05, who, mine));
                    double length = act == "give" ? 1.4 : 1.9;
                    a.Arms.Add(new StagePlan.ArmAction { T0 = start, T1 = start + length, Kind = act, Left = mine == "L", Right = mine == "R", Point = meet, Other = other });
                    b.Arms.Add(new StagePlan.ArmAction { T0 = start, T1 = start + length, Kind = act, Left = theirs == "L", Right = theirs == "R", Point = meet, Other = who });
                    if (act == "give")
                    {
                        if (step.Prop is { } given && plan.PropTimes.TryGetValue(given, out var passes))
                        {
                            if (plan.PropAt(given, start).Holder != who) notes.Add($"stage step {k + 1}: {a.Name} does not hold the {given} to give it.");
                            passes.Add((start + 0.6, other, theirs));
                            sounds.Add((start + 0.6, "pickup"));
                        }
                    }
                    free[(other, "arms")] = start + length;
                    end = start + length;
                    break;
                }
                default:
                {
                    // Gestures of the arms.
                    var p = TargetPoint(start);
                    string hand = defaultHand(p?.X);
                    double length = act switch
                    {
                        "wave" => 1.6, "point" => (step.Seconds ?? 1.2) + 0.7, "shrug" => 1.1, "open" => 1.2, "beat" => 0.65, "thumbs" => 1.4,
                        "clap" => 1.3, "think" => 0.6, "reach" => (step.Seconds ?? 1.2) + 0.8, _ => 1,
                    };
                    bool both = act is "shrug" or "open" or "clap";
                    if (act == "reach" && p is { } spot && !Within(who, spot)) notes.Add($"stage step {k + 1}: {a.Name} cannot reach that from where it stands; walk nearer first.");
                    a.Arms.Add(new StagePlan.ArmAction
                    {
                        T0 = start, T1 = start + length, Kind = act, Left = both || hand == "L", Right = both || hand == "R", Hold = act == "think",
                        Target = step.Target, Point = p, Apex = act == "beat" ? 0.3 : 0,
                    });
                    if (act == "clap") for (int i = 0; i < 3; i++) sounds.Add((start + 0.32 + i * 0.32, "click"));
                    end = start + length;
                    break;
                }
            }
            if (channel.Length > 0) free[(who, channel)] = end;
            times2[k] = (start, end);
            prevStart = start;
            prevEnd = end;
        }

        // With no "say" step, the first character says all of it. A line with no end runs until the next one starts.
        if (!anySay && words.Count > 0) plan.Actors[0].Speaking.Add((words[0].Start - 0.05, double.NaN));
        var starts = plan.Actors.SelectMany(a => a.Speaking.Select(s => s.T0)).OrderBy(s => s).ToList();
        double wordsEnd = words.Count > 0 ? words[^1].End : 0;
        foreach (var a in plan.Actors)
        {
            for (int i = 0; i < a.Speaking.Count; i++)
                if (double.IsNaN(a.Speaking[i].T1))
                {
                    double t0 = a.Speaking[i].T0;
                    double next = starts.FirstOrDefault(s => s > t0 + 1e-9, double.PositiveInfinity);
                    a.Speaking[i] = (t0, Math.Max(t0 + 0.2, Math.Min(next - 0.02, wordsEnd)));
                }
            foreach (var (t0, t1) in a.Speaking) a.Shapes.AddRange(MouthShapes(words, t0 - 0.05, t1));
        }
        // Talking to someone: the two look at each other for the whole line.
        foreach (var (speaker, line, listener) in spokenTo)
        {
            var (t0, t1) = plan.Actors[speaker].Speaking[line];
            plan.Actors[speaker].Looks.Add((t0, t1, plan.Actors[listener].Name, null));
            plan.Actors[listener].Looks.Add((t0, t1, plan.Actors[speaker].Name, null));
        }

        // Listening, talking and reacting: the others look at whoever speaks, nod at its full stops now and then, and
        // react to its exclamations and questions; the speaker's hands beat on its stressed words.
        for (int i = 0; i < plan.Actors.Count; i++)
        {
            var speaker = plan.Actors[i];
            foreach (var (t0, t1) in speaker.Speaking)
            {
                int sentence = 0;
                foreach (var w in words.Where(w => w.Start >= t0 - 1e-9 && w.Start < t1))
                {
                    string text = w.Text.TrimEnd();
                    if (!(text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?'))) continue;
                    sentence++;
                    for (int j = 0; j < plan.Actors.Count; j++)
                    {
                        if (j == i) continue;
                        var listener = plan.Actors[j];
                        if (text.EndsWith('!')) listener.Reacts.Add((w.End - 0.2, w.End + 0.7, Face.For(Emotion.Surprised), 0.45));
                        else if (text.EndsWith('?')) listener.Reacts.Add((w.End - 0.2, w.End + 0.8, Face.For(Emotion.Curious), 0.5));
                        else if ((sentence + j) % 2 == 1 && listener.Nods.All(n => Math.Abs(n.T0 - w.End) > 0.8)) listener.Nods.Add((w.End - 0.15, false));
                    }
                    if (text.EndsWith('?')) speaker.Brows.Add((w.Start - 0.1, w.End + 0.3, 0.55, 0.55));
                }
                for (int j = 0; j < plan.Actors.Count; j++)
                    if (j != i && !plan.Actors[j].Looks.Any(l => l.At >= t0 - 1e-9 && l.At < t1))
                        plan.Actors[j].Looks.Add((t0, t1, speaker.Name, null));

                if (!stage.Gestures || !speaker.Front.Has("upperArmL", "forearmL", "upperArmR", "forearmR")) continue;
                bool left = false;
                foreach (var w in StressedWords(words, t0, t1))
                {
                    double g0 = w.Start - 0.3, g1 = w.Start + 0.35;
                    bool busy = speaker.Arms.Any(m => m.T0 < g1 + 0.25 && (m.Hold ? !speaker.Arms.Any(n => n.T0 > m.T0 && n.T0 < g0 && !n.Hold) : m.T1 > g0 - 0.25))
                                || speaker.Travels.Any(tr => tr.T0 < g1 && tr.T1 > g0) || speaker.Jumps.Any(jp => jp.T0 < g1 && jp.End > g0);
                    if (busy) continue;
                    speaker.Arms.Add(new StagePlan.ArmAction { T0 = g0, T1 = g1 + 0.05, Kind = "beat", Left = left, Right = !left, Apex = 0.3 });
                    left = !left;
                }
            }
            speaker.Arms.Sort((p, q) => p.T0.CompareTo(q.T0));
        }

        double last = 0.8;
        foreach (var (s, e) in times2) last = Math.Max(last, e);
        foreach (var a in plan.Actors)
        {
            foreach (var (_, e) in a.Speaking) last = Math.Max(last, e);
            foreach (var m in a.Arms.Where(m => !m.Hold)) last = Math.Max(last, m.T1);
        }
        plan.Last = last + 0.6;

        // Blinks now and then, each character on its own clock.
        foreach (var a in plan.Actors)
        {
            var random = new Random(a.Name.Aggregate(17, (h, ch) => h * 31 + ch));
            for (double t = 0.8 + random.NextDouble() * 1.5; t < plan.Last + 3; t += 2.4 + random.NextDouble() * 2.6)
                if (a.Blinks.All(b => Math.Abs(b - t) > 0.6)) a.Blinks.Add(t);
            a.Blinks.Sort();
            a.Turns.Sort((p, q) => p.At.CompareTo(q.At));
            a.Travels.Sort((p, q) => p.T0.CompareTo(q.T0));
            a.Jumps.Sort((p, q) => p.T0.CompareTo(q.T0));
            a.Looks.Sort((p, q) => p.At.CompareTo(q.At));
            a.Feels.Sort((p, q) => p.At.CompareTo(q.At));
            a.Colours.Sort((p, q) => p.At.CompareTo(q.At));
            a.Swaps.Sort((p, q) => p.At.CompareTo(q.At));
            a.Shapes.Sort((p, q) => p.At.CompareTo(q.At));
            Settle(plan, a);
        }
        foreach (var times in plan.PropTimes.Values) times.Sort((p, q) => p.At.CompareTo(q.At));

        plan.StepTimes = times2;
        plan.Notes = notes.Distinct().ToList();
        plan.Sounds = stage.Sounds ? sounds.OrderBy(s => s.At).ToList() : new List<(double, string)>();
        return plan;
    }

    private static string Mirrored(string part) =>
        part.EndsWith('L') ? part[..^1] + "R" : part.EndsWith('R') ? part[..^1] + "L" : part;

    /// <summary>The end of the sentence being said at <paramref name="start"/> (or the last word).</summary>
    private static double SentenceEnd(IReadOnlyList<TimedWord> words, double start)
    {
        foreach (var w in words)
        {
            if (w.End < start) continue;
            string text = w.Text.TrimEnd();
            if (text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?')) return w.End;
        }
        return words.Count > 0 ? Math.Max(start, words[^1].End) : start + 1;
    }

    /// <summary>Turns a character from one view to another, the shortest way round, a drawing at a time; when it is round.</summary>
    private static double TurnTo(StagePlan.Actor a, double t, double from, double to)
    {
        double diff = ((to - from) % 360 + 540) % 360 - 180;
        if (Math.Abs(Math.Abs(diff) - 180) < 1e-6) diff = 180;
        int steps = (int)Math.Round(Math.Abs(diff) / 45);
        if (steps == 0) return t;
        a.Blinks.Add(t + 0.02);
        for (int i = 1; i <= steps; i++) a.Turns.Add((t + 0.06 + TurnStep * (i - 1), from + Math.Sign(diff) * 45 * i));
        return t + TurnStep * steps;
    }

    /// <summary>
    /// How the body and its soft parts settle: springs pushed by the body's speeding up and slowing down, worked out
    /// sixty times a second, so a body that stops leans on and a tail swings after it.
    /// </summary>
    private static void Settle(StagePlan plan, StagePlan.Actor a)
    {
        const double dt = 1 / 60.0;
        int count = (int)Math.Ceiling((plan.Last + 2) / dt) + 1;
        var rig = a.Front;
        double units = plan.Aspect * rig.Height / a.Spec.Size, size = 100 / rig.Height;
        var lean = new float[count];
        var soft = rig.Parts.Where(p => p.Soft).Select(p => p.Name).ToList();
        var swings = soft.ToDictionary(s => s, _ => new float[count], StringComparer.OrdinalIgnoreCase);
        double l = 0, lv = 0;
        var sa = new double[soft.Count];
        var sv = new double[soft.Count];
        double x0 = plan.LegsAt(a, -dt).X * units, x1 = plan.LegsAt(a, 0).X * units, y0 = plan.LegsAt(a, -dt).Bob, y1 = plan.LegsAt(a, 0).Bob;
        for (int i = 0; i < count; i++)
        {
            double t = i * dt;
            var legs = plan.LegsAt(a, t + dt);
            double x2 = legs.X * units, y2 = legs.Bob;
            double ax = (x2 - 2 * x1 + x0) / (dt * dt) * size, ay = (y2 - 2 * y1 + y0) / (dt * dt) * size;
            int facing = legs.Facing;
            double la = -81 * l - 6.3 * lv - 0.026 * ax * facing;
            lv += la * dt;
            l += lv * dt;
            lean[i] = (float)Math.Clamp(l, -0.35, 0.35);
            for (int s = 0; s < soft.Count; s++)
            {
                double w = 7 - s * 0.8;
                double sacc = -w * w * sa[s] - 2 * 0.18 * w * sv[s] + 0.035 * ax * facing + 0.004 * ay;
                sv[s] += sacc * dt;
                sa[s] += sv[s] * dt;
                swings[soft[s]][i] = (float)Math.Clamp(sa[s], -0.9, 0.9);
            }
            (x0, x1, y0, y1) = (x1, x2, y1, y2);
        }
        a.Lean = lean;
        a.Soft = swings;
    }
}
