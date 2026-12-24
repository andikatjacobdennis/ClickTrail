namespace ClickTrail.Core.Video;

/// <summary>A stretch of a recording in which nothing is done, or only text is typed.</summary>
public enum QuietKind { Idle, Typing }

/// <summary>A stretch of a recording that can be cut or played faster, in its own seconds.</summary>
public sealed record QuietStretch(double From, double To, QuietKind Kind)
{
    public double Seconds => To - From;
}

/// <summary>What changed in a clip's picture up to a moment since the look before: where, in shares of the picture (0 to 1). What changed at once in places apart from each other is a change each.</summary>
/// <param name="At">When it was seen, in seconds of the clip.</param>
/// <param name="Share">How much of the picture changed, 0 to 1.</param>
/// <param name="Where">The box round what changed.</param>
public readonly record struct PictureChange(double At, double Share, ViewRect Where)
{
    /// <summary>How much of the picture changed at each moment, all places together.</summary>
    public static IReadOnlyList<(double At, double Share)> Together(IEnumerable<PictureChange>? changes) =>
        (changes ?? Array.Empty<PictureChange>()).GroupBy(c => c.At).Select(g => (g.Key, g.Sum(c => c.Share))).ToList();
}

/// <summary>What is done with a quiet stretch: it stays, plays faster, or is cut out.</summary>
public enum QuietWay { Keep, Faster, Cut }

/// <summary>How quiet stretches are found and what is done with them.</summary>
public sealed record QuietRules
{
    /// <summary>What is done with stretches in which nothing happens.</summary>
    public QuietWay Idle { get; init; } = QuietWay.Cut;
    /// <summary>What is done with stretches in which text is typed.</summary>
    public QuietWay Typing { get; init; } = QuietWay.Faster;
    /// <summary>A stretch in which nothing happens counts from this many seconds.</summary>
    public double LeastIdle { get; init; } = 2.5;
    /// <summary>A stretch of typing counts from this many seconds.</summary>
    public double LeastTyping { get; init; } = 3;
    /// <summary>What is left of a quiet stretch before it and after it, in seconds, so that the viewer can follow.</summary>
    public double Room { get; init; } = 0.5;
    /// <summary>About how long a stretch lasts when it is played faster.</summary>
    public double Lasts { get; init; } = 3;
    /// <summary>The fastest it plays.</summary>
    public double Fastest { get; init; } = 8;
}

/// <summary>
/// Finds the stretches of a recording in which nothing is done: the pointer rests, no key and no button is pressed, no step is
/// recorded, no one speaks and the picture stays as it is (a blinking text mark and a ticking clock do not count). Finds typing the same way: the
/// picture changes only a letter at a time, along a line.
/// </summary>
public static class QuietFinder
{
    private const double Step = 0.1;

    /// <param name="seconds">How long the recording is.</param>
    /// <param name="track">The pointer, its presses and its keys; null when it was not recorded apart.</param>
    /// <param name="changes">When and where the picture changed; null when it was not looked at (then nothing counts as quiet that is not known to be typing).</param>
    /// <param name="voiced">Where someone speaks.</param>
    /// <param name="steps">When steps were recorded.</param>
    /// <param name="typed">Stretches known to be typing.</param>
    public static IReadOnlyList<QuietStretch> Find(double seconds, PointerTrack? track, IReadOnlyList<PictureChange>? changes, IReadOnlyList<(double Start, double End)>? voiced,
        IEnumerable<double>? steps = null, IReadOnlyList<double[]>? typed = null, QuietRules? rules = null)
    {
        var r = rules ?? new QuietRules();
        int n = Math.Max(1, (int)Math.Ceiling(seconds / Step));
        var busy = new bool[n];
        var letters = new bool[n];
        var said = new bool[n];
        void Mark(bool[] at, double from, double to) { for (int i = Math.Max(0, (int)(from / Step)); i <= Math.Min(n - 1, (int)(to / Step)); i++) at[i] = true; }
        foreach (var (from, to) in voiced ?? Array.Empty<(double, double)>()) Mark(said, from - 0.15, to + 0.15);
        var acts = new bool[n];
        if (track is not null)
        {
            double far = 3 * Math.Max(1, track.Height / 1080.0);
            for (int i = 1; i < n; i++)
                if (track.At(i * Step) is { } b && track.At((i - 1) * Step) is { } a && Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > far) Mark(acts, (i - 1) * Step, i * Step);
            foreach (var p in track.Presses) Mark(acts, p.At - 0.1, (p.Until ?? p.At) + 0.2);
            foreach (var k in track.Keys) Mark(acts, k.At - 0.1, k.At + 0.3);
        }
        foreach (var at in steps ?? Array.Empty<double>()) Mark(acts, at - 0.1, at + 0.2);
        foreach (var (at, kind) in Kinds(changes ?? Array.Empty<PictureChange>()))
        {
            if (kind == Change.Nothing) continue;
            int i = Math.Clamp((int)(at / Step), 0, n - 1);
            if (kind == Change.Letter && !acts[i]) letters[i] = true;
            else busy[i] = true;
        }
        if (changes is null) Array.Fill(busy, true);
        for (int i = 0; i < n; i++) busy[i] |= acts[i];

        // Typing: letters coming one after another with no long break, and nothing else happening.
        var typing = new bool[n];
        foreach (var t in typed ?? Array.Empty<double[]>()) if (t is { Length: 2 }) Mark(typing, t[0], t[1]);
        for (int i = 0; i < n; i++)
        {
            if (!letters[i]) continue;
            int last = i, count = 1, j = i + 1;
            for (; j < n && j - last <= (int)(1.0 / Step) && !busy[j]; j++) if (letters[j]) { last = j; count++; }
            if (count >= 5 && (last - i) * Step >= 1) Mark(typing, i * Step, last * Step);
            i = last;
        }
        var found = new List<QuietStretch>();
        void Runs(Func<int, bool> quiet, double least, QuietKind kind)
        {
            for (int i = 0; i < n; i++)
            {
                if (!quiet(i)) continue;
                int j = i;
                while (j + 1 < n && quiet(j + 1)) j++;
                double from = i * Step, to = Math.Min(seconds, (j + 1) * Step);
                if (to - from >= least) found.Add(new QuietStretch(Math.Round(from, 2), Math.Round(to, 2), kind));
                i = j;
            }
        }
        Runs(i => !busy[i] && !letters[i] && !typing[i] && !said[i], r.LeastIdle, QuietKind.Idle);
        Runs(i => typing[i] && !said[i], r.LeastTyping, QuietKind.Typing);
        return found.OrderBy(q => q.From).ToList();
    }

    private enum Change { Nothing, Letter, More }

    /// <summary>
    /// What each change of the picture is: nothing (a text mark that blinks, or something small that changes again and again in one place, as a clock does), a letter (small, and a little further on than the one before), or more.
    /// </summary>
    private static IEnumerable<(double At, Change Kind)> Kinds(IReadOnlyList<PictureChange> changes)
    {
        for (int i = 0; i < changes.Count; i++)
        {
            var c = changes[i];
            var w = c.Where;
            bool small = w.Width <= 0.13 && w.Height <= 0.075;
            if (!small) { yield return (c.At, Change.More); continue; }
            // The very same small place as a moment ago, or again a moment later: it blinks. About the same place before and after: it ticks.
            bool Same(PictureChange o, double by) => Math.Abs(o.Where.X - w.X) < by && Math.Abs(o.Where.Y - w.Y) < 0.006 && Math.Abs(o.Where.Width - w.Width) < by * 1.1;
            bool again = false, before = false, after = false;
            for (int k = i - 1; k >= 0 && c.At - changes[k].At <= 2.2 && !again; k--) { again = Same(changes[k], 0.0016); before |= Same(changes[k], 0.004); }
            for (int k = i + 1; k < changes.Count && changes[k].At - c.At <= 2.2 && !again; k++) { again = Same(changes[k], 0.0016); after |= Same(changes[k], 0.004); }
            if (again || before && after) { yield return (c.At, Change.Nothing); continue; }
            // Letters follow each other along a line; a pointer in the picture goes anywhere, and is seldom so level for long.
            bool Beside(PictureChange o) => Math.Abs(o.Where.Y + o.Where.Height / 2 - (w.Y + w.Height / 2)) <= 0.01 && Math.Abs(o.Where.X + o.Where.Width - (w.X + w.Width)) <= 0.2;
            int beside = 0;
            for (int k = i - 1; k >= 0 && c.At - changes[k].At <= 1.1 && beside < 2; k--) if (changes[k].At < c.At && Beside(changes[k])) beside++;
            for (int k = i + 1; k < changes.Count && changes[k].At - c.At <= 1.1 && beside < 2; k++) if (changes[k].At > c.At && Beside(changes[k])) beside++;
            yield return (c.At, beside >= 2 ? Change.Letter : Change.More);
        }
    }

    /// <summary>
    /// The cuts and speed-ups that make the quiet stretches of a scene shorter, on the clock of its action. A little of each stretch is left on both sides; one at the scene's start or end is cut up to there.
    /// </summary>
    public static (List<StretchCut> Cuts, List<SpeedUp> SpeedUps) Shorten(IEnumerable<QuietStretch> quiet, double from, double to, QuietRules? rules = null)
    {
        var r = rules ?? new QuietRules();
        var (cuts, ups) = (new List<StretchCut>(), new List<SpeedUp>());
        foreach (var q in quiet)
        {
            double a = Math.Max(q.From, from), b = Math.Min(q.To, to);
            // At the very start and end nothing comes before or after that the viewer has to follow.
            double start = a <= from + 0.05 ? a : a + r.Room, end = b >= to - 0.05 ? b : b - (q.Kind == QuietKind.Idle && a <= from + 0.05 ? Math.Min(r.Room, 0.4) : r.Room);
            if (b >= to - 0.05 && q.Kind == QuietKind.Idle) start = Math.Min(a + Math.Max(r.Room, 0.8), b);
            if (end - start < 0.8) continue;
            var way = q.Kind == QuietKind.Idle ? r.Idle : r.Typing;
            if (way == QuietWay.Cut) cuts.Add(new StretchCut { Start = Math.Round(start - from, 2), End = Math.Round(end - from, 2) });
            else if (way == QuietWay.Faster && Math.Min(r.Fastest, (end - start) / r.Lasts) is var rate && rate >= 1.4)
                ups.Add(new SpeedUp { Start = Math.Round(start - from, 2), End = Math.Round(end - from, 2), Rate = Math.Round(rate * 2) / 2, Ramp = Math.Round(Math.Min(0.5, (end - start) / 6), 2) });
        }
        return (cuts, ups);
    }
}
