namespace ClickTrail.Core.Video;

/// <summary>
/// How a video's scenes meet its frames: every scene begins with a frame of its own, so a scene looks exactly the same
/// wherever it stands; how far the video is; and where its picture is best cut into pieces that are made on their own.
/// </summary>
public sealed partial class CompositionTimeline
{
    private int Fps => Math.Max(1, Composition.Canvas.Fps);

    /// <summary>The first moment, from <paramref name="seconds"/> on, at which a frame begins.</summary>
    private static double NextFrame(double seconds, int fps) => Math.Ceiling(seconds * fps - 1e-6) / fps;

    /// <summary>
    /// A time that is a whole number of frames, as exactly that number of frames. Two scenes that look alike are then
    /// drawn from exactly the same numbers, though one begins at 3 seconds and the other at 303.
    /// </summary>
    private static double Exact(double seconds, int fps)
    {
        double frames = seconds * fps, near = Math.Round(frames);
        return Math.Abs(frames - near) < 1e-6 ? near / fps : seconds;
    }

    /// <summary>Whether a scene opens the video: a card with the role "intro".</summary>
    public bool Opens(int scene) => string.Equals(Composition.Scenes[scene].Role, "intro", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a scene closes the video: a card with the role "outro", or an end screen.</summary>
    public bool Closes(int scene) =>
        string.Equals(Composition.Scenes[scene].Role, "outro", StringComparison.OrdinalIgnoreCase)
        || Composition.Scenes[scene] is { Kind: SceneKind.Card, Layout: CardLayout.EndScreen };

    private (double From, double To)? _told;

    /// <summary>
    /// The part of the video that its progress is measured over: from the end of its opening to the start of its closing.
    /// The opening and the closing then look the same in every video that shares them, however long each video is.
    /// </summary>
    public (double From, double To) Told
    {
        get
        {
            if (_told is { } known) return known;
            int first = 0, last = Starts.Count;
            while (first < Starts.Count && Opens(first)) first++;
            while (last > first && Closes(last - 1)) last--;
            // A video that is nothing but its opening and its closing is measured whole.
            var told = first < last ? (Starts[first], last < Starts.Count ? Starts[last] : Duration) : (0, Duration);
            _told = told;
            return told;
        }
    }

    /// <summary>How far the video is at <paramref name="time"/> (0 to 1): 0 while it opens, 1 while it closes.</summary>
    public double Progress(double time)
    {
        var (from, to) = Told;
        return to <= from ? 0 : Math.Clamp((time - from) / (to - from), 0, 1);
    }

    /// <summary>
    /// The frames at which the picture is best cut into pieces made on their own: where a scene has come in full (the
    /// change from the scene before it is over), so that the rest of it is the same wherever the scene stands; and where
    /// the opening ends, before the change into the scene after it.
    /// </summary>
    public IReadOnlyList<int> PieceCuts()
    {
        var cuts = new List<int>();
        int At(double seconds) => (int)Math.Ceiling(seconds * Fps - 1e-6);
        for (int i = 1; i < Starts.Count; i++)
        {
            if (i == 1 || Opens(i - 1)) cuts.Add(At(Starts[i]));
            double change = Composition.TransitionInto(i) == TransitionKind.Cut ? 0 : Math.Max(0.05, TransitionLength(i));
            cuts.Add(At(Starts[i] + Math.Min(change, Lengths[i])));
        }
        return cuts.Distinct().OrderBy(c => c).ToList();
    }
}
