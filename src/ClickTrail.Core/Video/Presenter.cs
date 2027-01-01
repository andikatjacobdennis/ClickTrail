namespace ClickTrail.Core.Video;

/// <summary>How the presenter feels: forty expressions, each a setting of its face and energy.</summary>
public enum Emotion
{
    Neutral, Happy, Excited, Curious, Thinking, Confused, Surprised, Proud, Confident, Calm,
    Focused, Determined, Playful, Amused, Laughing, Shy, Sad, Worried, Nervous, Relieved,
    Grateful, Encouraging, Impressed, Sleepy, Bored, Frustrated, Annoyed, Skeptical, Mischievous, Loving,
    Hopeful, Embarrassed, Shocked, Cheerful, Serious, Inspired, Winking, Satisfied, Apologetic, Attentive,
}

/// <summary>What the presenter does: thirty actions (gestures, moves and reactions).</summary>
public enum PresenterAction
{
    Idle, Talk, Wave, PointLeft, PointRight, PointUp, ThumbsUp, Clap, Jump, Spin,
    Walk, Nod, ShakeHead, Shrug, Think, Celebrate, Bow, Dance, Peek, LeanIn,
    Facepalm, ScratchHead, Write, Stretch, Cheer, LookAround, TapFoot, Hop, Salute, Present,
}

/// <summary>
/// The face for an emotion: eyebrow height (−1 low … 1 raised) and tilt (−1 angry … 1 worried), eye openness
/// (0 closed … 1.4 wide), pupil size, mouth curve (−1 frown … 1 big smile), a round open mouth (0 … 1), blush and
/// sweat (0 … 1), a wink, and energy (how lively it moves).
/// </summary>
public readonly record struct Face(double BrowY, double BrowTilt, double EyeOpen, double Pupil, double Smile, double MouthO,
    double Blush, double Sweat, bool Wink, double Energy)
{
    public static Face For(Emotion e) => e switch
    {
        Emotion.Neutral => new(0, 0, 1, 1, 0.3, 0, 0, 0, false, 0.5),
        Emotion.Happy => new(0.3, 0, 1, 1, 0.8, 0, 0.2, 0, false, 0.7),
        Emotion.Excited => new(0.8, 0, 1.3, 1.1, 1, 0.4, 0.4, 0, false, 1),
        Emotion.Curious => new(0.6, 0.3, 1.15, 1.1, 0.2, 0.2, 0, 0, false, 0.6),
        Emotion.Thinking => new(0.3, -0.2, 0.85, 0.9, -0.1, 0, 0, 0, false, 0.3),
        Emotion.Confused => new(0.2, 0.6, 1, 0.9, -0.3, 0.1, 0, 0.2, false, 0.4),
        Emotion.Surprised => new(1, 0, 1.4, 0.8, 0, 0.8, 0, 0, false, 0.9),
        Emotion.Proud => new(0.4, -0.1, 0.8, 1, 0.9, 0, 0.2, 0, false, 0.6),
        Emotion.Confident => new(0.2, -0.2, 0.95, 1, 0.7, 0, 0, 0, false, 0.6),
        Emotion.Calm => new(0, 0, 0.8, 1, 0.5, 0, 0, 0, false, 0.3),
        Emotion.Focused => new(-0.2, -0.3, 0.85, 1.1, 0.1, 0, 0, 0, false, 0.4),
        Emotion.Determined => new(-0.4, -0.6, 0.9, 1.1, 0.3, 0, 0, 0, false, 0.8),
        Emotion.Playful => new(0.5, 0.2, 1.05, 1.1, 0.9, 0, 0.3, 0, false, 0.9),
        Emotion.Amused => new(0.3, 0.1, 0.8, 1, 0.9, 0.2, 0.3, 0, false, 0.7),
        Emotion.Laughing => new(0.6, 0.2, 0.3, 1, 1, 0.9, 0.5, 0, false, 1),
        Emotion.Shy => new(0.1, 0.5, 0.8, 1.1, 0.4, 0, 0.9, 0, false, 0.3),
        Emotion.Sad => new(-0.1, 0.9, 0.75, 1.1, -0.8, 0, 0, 0, false, 0.2),
        Emotion.Worried => new(0.4, 0.9, 1.1, 0.9, -0.5, 0.1, 0, 0.6, false, 0.5),
        Emotion.Nervous => new(0.3, 0.7, 1.2, 0.8, -0.2, 0, 0.2, 0.8, false, 0.7),
        Emotion.Relieved => new(0.2, 0.4, 0.6, 1, 0.7, 0.1, 0.1, 0.3, false, 0.4),
        Emotion.Grateful => new(0.4, 0.4, 0.7, 1.1, 0.9, 0, 0.5, 0, false, 0.5),
        Emotion.Encouraging => new(0.5, 0.1, 1.05, 1.1, 0.9, 0.1, 0.2, 0, false, 0.8),
        Emotion.Impressed => new(0.9, 0, 1.25, 1, 0.5, 0.5, 0.2, 0, false, 0.7),
        Emotion.Sleepy => new(-0.2, 0.2, 0.25, 1, 0.1, 0.3, 0, 0, false, 0.1),
        Emotion.Bored => new(-0.3, 0, 0.55, 0.9, -0.2, 0, 0, 0, false, 0.15),
        Emotion.Frustrated => new(-0.6, -0.9, 0.9, 0.9, -0.6, 0.2, 0.3, 0.4, false, 0.8),
        Emotion.Annoyed => new(-0.4, -0.7, 0.7, 0.9, -0.4, 0, 0.2, 0, false, 0.5),
        Emotion.Skeptical => new(0.3, -0.5, 0.75, 1, -0.1, 0, 0, 0, false, 0.4),
        Emotion.Mischievous => new(-0.1, -0.5, 0.8, 1, 0.8, 0, 0.2, 0, false, 0.8),
        Emotion.Loving => new(0.4, 0.3, 0.8, 1.2, 0.9, 0, 0.8, 0, false, 0.5),
        Emotion.Hopeful => new(0.6, 0.5, 1.15, 1.2, 0.5, 0, 0.1, 0, false, 0.5),
        Emotion.Embarrassed => new(0.2, 0.6, 0.85, 0.9, 0.2, 0, 1, 0.5, false, 0.4),
        Emotion.Shocked => new(1, 0.2, 1.4, 0.6, -0.3, 1, 0, 0.5, false, 1),
        Emotion.Cheerful => new(0.5, 0, 1.05, 1.1, 1, 0.2, 0.3, 0, false, 0.9),
        Emotion.Serious => new(-0.2, -0.2, 0.9, 1, -0.1, 0, 0, 0, false, 0.4),
        Emotion.Inspired => new(0.8, 0.2, 1.25, 1.2, 0.8, 0.2, 0.2, 0, false, 0.8),
        Emotion.Winking => new(0.4, 0, 1, 1, 0.9, 0, 0.2, 0, true, 0.7),
        Emotion.Satisfied => new(0.2, 0, 0.65, 1, 0.8, 0, 0.2, 0, false, 0.4),
        Emotion.Apologetic => new(0.3, 0.8, 0.85, 1.1, -0.2, 0, 0.4, 0.3, false, 0.4),
        Emotion.Attentive => new(0.4, 0, 1.15, 1.1, 0.3, 0, 0, 0, false, 0.6),
        _ => new(0, 0, 1, 1, 0.3, 0, 0, 0, false, 0.5),
    };
}

/// <summary>From <see cref="Start"/> seconds into the scene, the presenter does <see cref="Action"/> feeling <see cref="Emotion"/>; with <see cref="X"/>, it walks there first.</summary>
public sealed class PresenterCue
{
    public double Start { get; set; }
    public PresenterAction? Action { get; set; }
    public Emotion? Emotion { get; set; }
    /// <summary>Where to walk to, as a share of the frame's width (0.1 = near the left edge).</summary>
    public double? X { get; set; }
}

/// <summary>What the presenter is doing at a moment: where it stands, which way it faces, its action and its face.</summary>
/// <param name="Mirrored">Its gestures are turned round, as in a mirror: it stands at the right, and what it shows is at its other side.</param>
public readonly record struct PresenterPose(double X, bool Walking, double WalkPhase, int Facing, PresenterAction Action, double ActionTime,
    Emotion Emotion, Face Face, bool Mirrored = false);

/// <summary>
/// Directs the presenter through a video: where it walks, what it does and how it feels. Scenes may list their own
/// cues; otherwise it follows the scene (waves at the welcome, looks worried at the problem, points at code and
/// diagrams, thinks during a quiz, celebrates the output, waves goodbye) and the narration (a question looks
/// curious, an exclamation excited, a "mistake" worried), sentence by sentence. In a corner at the right all of it is
/// the other way round, so that it still points to what it talks about.
/// </summary>
public sealed class PresenterDirector
{
    /// <summary>How far its usual place is from its side of the frame, as a share of the width.</summary>
    public const double Home = 0.08;
    public const double WalkSpeed = 0.22; // frame widths per second
    private const double Opening = 0.1, Gesture = 1.6; // when a scene's first gesture begins, and how long one of a sentence lasts

    private readonly CompositionTimeline _timeline;
    private readonly List<(double At, PresenterCue Cue)> _cues = new();
    private readonly bool _right;

    /// <param name="corner">The corner the presenter stands in, when the picture is drawn in another shape than the video's (with a signer beside it).</param>
    public PresenterDirector(CompositionTimeline timeline, Corner? corner = null)
    {
        _timeline = timeline;
        var c = timeline.Composition;
        _right = (corner ?? c.Presenter?.StandsIn(VideoShapes.Of(c.Size.Width, c.Size.Height) == VideoShape.Vertical)) is Corner.TopRight or Corner.BottomRight;
        bool calm = c.Presenter?.Appears == PresenterAppearance.KeyMoments;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var scene = c.Scenes[i];
            double until = i + 1 < c.Scenes.Count ? timeline.Starts[i + 1] - timeline.Starts[i] + Opens(c.Scenes[i + 1]) : double.PositiveInfinity;
            var cues = scene.PresenterCues is { Count: > 0 } own ? own : Auto(scene, i, timeline.NarrationWords(i), calm, until, _right);
            foreach (var cue in cues.OrderBy(q => q.Start)) _cues.Add((timeline.Starts[i] + cue.Start, cue));
        }
        _cues.Sort((a, b) => a.At.CompareTo(b.At));

        static double Opens(Scene scene) => scene.PresenterCues is { Count: > 0 } own ? own.Where(q => q.Action is not null).Select(q => q.Start).DefaultIfEmpty(double.PositiveInfinity).Min() : Opening;
    }

    /// <summary>All cues in video time (for tests and the guide).</summary>
    public IReadOnlyList<(double At, PresenterCue Cue)> Cues => _cues;

    /// <summary>A place counted from the presenter's side of the frame, as a share of the width from the left.</summary>
    private static double Side(double fromEdge, bool right) => right ? 1 - fromEdge : fromEdge;

    public PresenterPose At(double time)
    {
        double x = Side(Home, _right), from = x, walkStart = -1, walkEnd = -1;
        var action = PresenterAction.Idle;
        var emotion = Emotion.Happy;
        double actionStart = 0;
        foreach (var (at, cue) in _cues)
        {
            if (at > time) break;
            if (cue.X is { } target)
            {
                from = x;
                double distance = Math.Abs(target - from);
                walkStart = at;
                walkEnd = at + distance / WalkSpeed;
                x = target;
            }
            if (cue.Action is { } a) { action = a; actionStart = cue.X is not null ? walkEnd : at; }
            if (cue.Emotion is { } e) emotion = e;
        }
        bool walking = time >= walkStart && time < walkEnd;
        double position = x, phase = 0;
        int facing = 0;
        if (walking)
        {
            double k = (time - walkStart) / Math.Max(1e-6, walkEnd - walkStart);
            position = from + (x - from) * VideoPlan.Ease(k);
            phase = (time - walkStart) * 6;
            facing = x > from ? 1 : -1;
        }
        // Where a scene sends it to the left half, what it shows is at its right again.
        return new PresenterPose(position, walking, phase, facing, walking ? PresenterAction.Walk : action, Math.Max(0, time - actionStart), emotion, Face.For(emotion),
            Mirrored: _right && position > 0.5);
    }

    /// <summary>
    /// Whether the presenter is in this scene: the scene's own choice first; then not on title cards unless allowed;
    /// then, at key moments only, just the welcome, the problem, reviews and summaries, a quiz and the goodbye.
    /// </summary>
    public static bool Shows(VideoComposition c, Scene scene)
    {
        if (c.Presenter is not { } p) return false;
        if (scene.ShowPresenter is { } own) return own;
        if (scene.Kind == SceneKind.Card && !p.OnCards) return false;
        if (p.Appears == PresenterAppearance.Always) return true;
        if (scene.Role is "intro" or "outro") return true;
        string what = ((scene.Chapter ?? "") + " " + (scene.Title ?? "")).ToLowerInvariant();
        return KeyMoments.Any(what.Contains);
    }

    private static readonly string[] KeyMoments = { "welcome", "problem", "review", "summary", "quiz", "goodbye", "thank you" };

    /// <summary>
    /// Cues chosen from the scene and its narration, when the scene has none of its own. Calm (key moments only): it
    /// stays in its corner and reacts only to words that matter, not to every other sentence.
    /// </summary>
    /// <param name="words">When each word of its narration is heard, in seconds into the scene (<see cref="CompositionTimeline.NarrationWords"/>); none when it says nothing.</param>
    /// <param name="until">When the gestures of the next scene begin, in seconds into this one.</param>
    /// <param name="right">It stands at the right: it walks from there, and points to the left.</param>
    public static List<PresenterCue> Auto(Scene scene, int index, IReadOnlyList<TimedWord> words, bool calm = false, double until = double.PositiveInfinity, bool right = false)
    {
        var cues = new List<PresenterCue>();
        var point = right ? PresenterAction.PointLeft : PresenterAction.PointRight; // to what the scene shows
        string what = ((scene.Chapter ?? "") + " " + (scene.Title ?? "") + " " + (scene.Role ?? "")).ToLowerInvariant();
        (PresenterAction Action, Emotion Emotion) opening = scene.Role switch
        {
            "intro" => (PresenterAction.Wave, Emotion.Excited),
            "outro" => (PresenterAction.Wave, Emotion.Grateful),
            _ when what.Contains("quiz") => (PresenterAction.Think, Emotion.Curious),
            _ when what.Contains("review") || what.Contains("summary") => (PresenterAction.ThumbsUp, Emotion.Encouraging),
            _ when what.Contains("problem") => (PresenterAction.ScratchHead, Emotion.Worried),
            _ when what.Contains("objective") || what.Contains("learn") => (PresenterAction.PointUp, Emotion.Confident),
            _ when what.Contains("definition") || what.Contains("what is") => (PresenterAction.Present, Emotion.Inspired),
            _ when what.Contains("where") => (PresenterAction.LookAround, Emotion.Curious),
            _ when what.Contains("practice") || what.Contains("exercise") => (PresenterAction.PointUp, Emotion.Encouraging),
            _ when what.Contains("output") || what.Contains("terminal") => (PresenterAction.Celebrate, Emotion.Excited),
            _ when what.Contains("prerequisite") || what.Contains("before we start") => (PresenterAction.Nod, Emotion.Calm),
            _ when what.Contains("real-life") || what.Contains("example") => (PresenterAction.Present, Emotion.Playful),
            _ => scene.Kind switch
            {
                SceneKind.Code => (scene.Reveal ? PresenterAction.Write : point, scene.Reveal ? Emotion.Focused : Emotion.Attentive),
                SceneKind.Diagram or SceneKind.Math or SceneKind.Chart or SceneKind.Structure or SceneKind.Plot or SceneKind.Layers or SceneKind.Flow => (point, Emotion.Focused),
                SceneKind.Game => (point, Emotion.Playful),
                SceneKind.Stage => (PresenterAction.Idle, Emotion.Happy),
                SceneKind.Step or SceneKind.Image or SceneKind.Footage => (point, Emotion.Attentive),
                _ when SceneFamilies.Of(scene.Kind) is not null => (point, Emotion.Focused),
                _ => (PresenterAction.Talk, Emotion.Happy),
            },
        };
        // Walk to where it stands for this scene, so the picture keeps moving: out towards the middle on title cards
        // (their lower part is free), back to its corner on code, diagrams and screens so it never covers them.
        double stand = scene.Kind == SceneKind.Card && !calm ? (index % 2 == 0 ? 0.24 : 0.2) : Home;
        cues.Add(new PresenterCue { Start = 0, X = Side(stand, right), Emotion = opening.Emotion });
        cues.Add(new PresenterCue { Start = Opening, Action = opening.Action, Emotion = opening.Emotion });
        if (scene.Role == "outro") cues.Add(new PresenterCue { Start = 3.5, Action = PresenterAction.Bow, Emotion = Emotion.Grateful });

        // Sentence by sentence, at the moment each is heard.
        int talkAfter = 0;
        var said = new List<double>();
        foreach (var (text, when) in Parts(words))
        {
            if (when < 2.0) continue; // let the opening gesture play
            string lower = text.ToLowerInvariant();
            var cue = new PresenterCue { Start = when };
            if (lower.Contains("mistake") || lower.Contains("break") || lower.Contains("wrong") || lower.Contains("broken")) (cue.Action, cue.Emotion) = (PresenterAction.Facepalm, Emotion.Worried);
            else if (lower.Contains("answer") || lower.Contains("it works") || lower.Contains("that's it")) (cue.Action, cue.Emotion) = (PresenterAction.Jump, Emotion.Proud);
            else if (lower.Contains("remember") || lower.Contains("rule") || lower.Contains("secret")) (cue.Action, cue.Emotion) = (PresenterAction.PointUp, Emotion.Serious);
            else if (lower.Contains("think") || lower.Contains("pause the video")) (cue.Action, cue.Emotion) = (PresenterAction.Think, Emotion.Thinking);
            else if (lower.Contains("great") || lower.Contains("perfect") || lower.Contains("got it")) (cue.Action, cue.Emotion) = (PresenterAction.ThumbsUp, Emotion.Happy);
            else if (lower.Contains("subscribe") || lower.Contains("thank")) (cue.Action, cue.Emotion) = (PresenterAction.Salute, Emotion.Grateful);
            else if (calm) continue;
            else if (lower.Contains("one:") || lower.Contains("first")) (cue.Action, cue.Emotion) = (PresenterAction.PointUp, Emotion.Confident);
            else if (text.EndsWith('?')) (cue.Action, cue.Emotion) = (++talkAfter % 2 == 0 ? PresenterAction.Shrug : PresenterAction.LeanIn, Emotion.Curious);
            else if (text.EndsWith('!')) (cue.Action, cue.Emotion) = (++talkAfter % 2 == 0 ? PresenterAction.Cheer : PresenterAction.Hop, Emotion.Excited);
            else if (++talkAfter % 3 == 0) (cue.Action, cue.Emotion) = (talkAfter % 2 == 0 ? PresenterAction.Nod : PresenterAction.Present, opening.Emotion);
            else continue;
            cues.Add(cue);
            said.Add(when);
        }
        // Back to talking (and the scene's mood) a little later, unless another gesture has begun by then: this would end that one.
        var begins = cues.Where(c => c.Action is not null).Select(c => c.Start).Append(until).ToList();
        foreach (double start in said)
            if (!begins.Any(next => next > start && next <= start + Gesture))
                cues.Add(new PresenterCue { Start = start + Gesture, Action = PresenterAction.Talk, Emotion = opening.Emotion });
        return cues;
    }

    /// <summary>The narration cut after . ! ? : ; and at a dash between two words: what is said, and when that begins.</summary>
    private static IEnumerable<(string Text, double Start)> Parts(IReadOnlyList<TimedWord> words)
    {
        for (int i = 0, from = 0; i < words.Count; i++)
        {
            bool dash = words[i].Text is "—" or "–";
            if (!dash && i + 1 < words.Count && !".!?:;।".Contains(words[i].Text[^1], StringComparison.Ordinal)) continue;
            int to = dash ? i : i + 1;
            if (to > from) yield return (string.Join(' ', words.Take(from..to).Select(w => w.Text)), words[from].Start);
            from = i + 1;
        }
    }
}
