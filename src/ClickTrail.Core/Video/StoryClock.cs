namespace ClickTrail.Core.Video;

/// <summary>
/// The clock of something that is worked out (a pipeline, a request) against the scene's: it goes on in stretches, and
/// stands while the voice talks.
/// </summary>
internal sealed class StoryClock
{
    private readonly List<(double At, double Seconds, double From, double To)> _parts = new();

    /// <summary>From <paramref name="at"/>, for <paramref name="seconds"/> of the scene, the clock goes from one of its moments to another.</summary>
    public void Add(double at, double seconds, double from, double to) => _parts.Add((at, seconds, from, to));

    /// <summary>The second of the scene at which something starts that starts then on the clock; null when the scene does not get so far.</summary>
    public double? Starts(double c)
    {
        foreach (var (at, seconds, from, to) in _parts) if (c >= from - 1e-9 && c < to - 1e-9) return at + (c - from) / (to - from) * seconds;
        return null;
    }

    /// <summary>The second of the scene at which something is done that is done then on the clock.</summary>
    public double? Ends(double c)
    {
        foreach (var (at, seconds, from, to) in _parts) if (c > from + 1e-9 && c <= to + 1e-9) return at + (c - from) / (to - from) * seconds;
        return null;
    }

    /// <summary>What the clock shows.</summary>
    public double At(double t)
    {
        double c = 0;
        foreach (var (at, seconds, from, to) in _parts) if (t >= at) c = seconds <= 0 ? to : from + (to - from) * Math.Clamp((t - at) / seconds, 0, 1);
        return c;
    }

    /// <summary>The stretches in which the clock passes between two of its moments: when, how long, and the part of the way each ends at.</summary>
    public IEnumerable<(double At, double Seconds, double To)> Between(double start, double end)
    {
        foreach (var (at, seconds, from, to) in _parts)
        {
            double a = Math.Max(start, from), b = Math.Min(end, to);
            if (b - a < 1e-9) continue;
            yield return (at + (a - from) / (to - from) * seconds, (b - a) / (to - from) * seconds, (b - start) / (end - start));
        }
    }
}
