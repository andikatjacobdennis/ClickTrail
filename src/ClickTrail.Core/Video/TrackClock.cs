using System.Diagnostics;

namespace ClickTrail.Core.Video;

/// <summary>A part of a block of sound that belongs in the video.</summary>
/// <param name="Skip">Samples (of each channel) before it that do not.</param>
/// <param name="At">Where its first sample belongs, in seconds of the video.</param>
/// <param name="Stretch">Which stretch between two pauses it is in: the first after a pause is put exactly in its place.</param>
public readonly record struct TrackPart(int Skip, int Take, double At, int Stretch);

/// <summary>
/// Where a moment of the computer's steady clock (<see cref="Stopwatch"/>) is in the screen video. Everything recorded beside the
/// video is put in its place with this, so that all of it stays together however long the recording is. At every start and
/// every resume it is told where the video is, so small differences never add up. Safe to ask from any thread.
/// </summary>
public sealed class TrackClock
{
    private readonly record struct Stretch(long From, long To, double At);
    private readonly List<Stretch> _stretches = new();
    private readonly object _gate = new();

    public static long Now => Stopwatch.GetTimestamp();
    public static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;

    public bool Runs { get { lock (_gate) return Open; } }
    private bool Open => _stretches.Count > 0 && _stretches[^1].To == long.MaxValue;

    /// <summary>The video runs from this moment on, and is at <paramref name="at"/> seconds.</summary>
    public void Go(long ticks, double at)
    {
        lock (_gate)
        {
            if (Open) _stretches[^1] = _stretches[^1] with { To = Math.Max(_stretches[^1].From, ticks) };
            _stretches.Add(new(ticks, long.MaxValue, at));
        }
    }

    /// <summary>The video stands still from this moment on.</summary>
    public void Hold(long ticks)
    {
        lock (_gate) if (Open) _stretches[^1] = _stretches[^1] with { To = Math.Max(_stretches[^1].From, ticks) };
    }

    /// <summary>Where the video is at a moment; in a pause, where it stopped.</summary>
    public double At(long ticks)
    {
        lock (_gate)
        {
            double at = _stretches.Count > 0 ? _stretches[0].At : 0;
            foreach (var s in _stretches)
            {
                if (ticks < s.From) break;
                at = s.At + Seconds(Math.Min(ticks, s.To) - s.From);
            }
            return at;
        }
    }

    /// <summary>Where the video is at a moment; null when it stood still then, or had not begun.</summary>
    public double? During(long ticks)
    {
        lock (_gate)
            foreach (var s in _stretches)
                if (ticks >= s.From && ticks < s.To) return s.At + Seconds(ticks - s.From);
        return null;
    }

    /// <summary>The parts of a block of sound that are in the video: all of it, none in a pause, or what is on one side of its edge.</summary>
    /// <param name="ticks">When its first sample was heard.</param>
    /// <param name="samples">How many it has (of each channel).</param>
    public IReadOnlyList<TrackPart> Parts(long ticks, int samples, int rate)
    {
        double each = Stopwatch.Frequency / (double)rate;
        double end = ticks + samples * each;
        var parts = new List<TrackPart>(1);
        lock (_gate)
            for (int k = 0; k < _stretches.Count; k++)
            {
                var s = _stretches[k];
                if (end <= s.From || ticks >= s.To) continue;
                int skip = s.From > ticks ? (int)Math.Ceiling((s.From - ticks) / each) : 0;
                int until = s.To < end ? (int)Math.Floor((s.To - ticks) / each) : samples;
                if (until > skip) parts.Add(new(skip, until - skip, s.At + (ticks + skip * each - s.From) / Stopwatch.Frequency, k));
            }
        return parts;
    }
}
