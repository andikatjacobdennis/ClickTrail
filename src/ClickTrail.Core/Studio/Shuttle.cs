namespace ClickTrail.Core.Studio;

/// <summary>
/// Plays a video back and forth as an editor's keys do: J backwards, K still, L forwards, each press faster; slowly with
/// Shift; frame by frame; between an in and an out mark, once or over and over.
/// </summary>
public sealed class Shuttle
{
    private static readonly double[] Speeds = { 1, 2, 4, 8 };

    private double _duration, _fps = 30;

    public double Duration { get => _duration; set { _duration = Math.Max(0, value); (In, Out) = (Kept(In), Kept(Out)); At = Math.Clamp(At, 0, Last); } }
    public double Fps { get => _fps; set => _fps = value > 0 ? value : 30; }

    /// <summary>The time shown, in seconds.</summary>
    public double At { get; private set; }
    /// <summary>0 still, 1 as fast as it is, below 0 backwards.</summary>
    public double Speed { get; private set; }
    public bool Playing => Speed != 0;
    public double? In { get; private set; }
    public double? Out { get; private set; }
    public bool Loop { get; set; }
    /// <summary>Plays on past the marks, and once only: while a scene is played for something else, such as being filmed to it.</summary>
    public bool Whole { get; set; }

    /// <summary>The start of the last frame.</summary>
    private double Last => Math.Max(0, Math.Ceiling(Duration * Fps - 1e-6) - 1) / Fps;
    private double? Kept(double? mark) => mark is { } m && m <= Duration ? m : null;

    /// <summary>The space bar: plays, or stops where it is. At the end it starts again.</summary>
    public void Toggle()
    {
        if (Playing) { Stop(); return; }
        if (!Whole && At >= (Out ?? Duration) - 1.5 / Fps) At = In ?? 0;
        Speed = 1;
    }

    public void Stop() { Speed = 0; At = Frame(At); }

    /// <summary>L: plays, each press faster. J: the same backwards.</summary>
    public void Forward() => Faster(1);
    public void Backward() => Faster(-1);

    private void Faster(int way)
    {
        if (way > 0 && At >= Last) At = Loop ? In ?? 0 : At;
        int now = Math.Sign(Speed) == way ? Array.IndexOf(Speeds, Math.Abs(Speed)) : -1;
        Speed = way * Speeds[Math.Min(now + 1, Speeds.Length - 1)];
    }

    /// <summary>With Shift: a quarter as fast, either way.</summary>
    public void Slowly(int way) => Speed = Math.Sign(way) * 0.25;

    /// <summary>Steps frame by frame, and stops.</summary>
    public void Step(int frames) { Speed = 0; At = Math.Clamp(Frame(At) + frames / Fps, 0, Last); At = Frame(At); }

    /// <summary>
    /// Goes to the picture nearest to a time, among those from one time until another. The limits matter where a scene
    /// starts between two pictures: the picture before still shows the scene before.
    /// </summary>
    public void JumpTo(double time, double from = 0, double until = double.PositiveInfinity)
    {
        double first = Math.Ceiling(from * Fps - 1e-6), last = Math.Max(first, Math.Ceiling(until * Fps - 1e-6) - 1);
        At = Math.Clamp(Math.Clamp(Math.Round(time * Fps), first, last) / Fps, 0, Last);
    }

    private double Frame(double time) => Math.Round(time * Fps) / Fps;

    /// <summary>I and O: marks where the part starts and where it ends.</summary>
    public void MarkIn() { In = Frame(At); if (Out <= In) Out = null; }
    public void MarkOut() { Out = Math.Min(Duration, Frame(At) + 1 / Fps); if (In >= Out) In = null; }
    public void ClearMarks() => (In, Out) = (null, null);

    /// <summary>The part between the marks; the whole video without them.</summary>
    public (double From, double To) Marked => (In ?? 0, Out ?? Duration);
    public bool HasMarks => In is not null || Out is not null;

    /// <summary>Goes on by so many seconds of the clock. False when it has just come to its end and stopped.</summary>
    public bool Tick(double seconds)
    {
        if (!Playing) return true;
        double from = !Whole && In is { } i && At >= i - 1 / Fps ? i : 0, to = !Whole && Out is { } o && At <= o + 1 / Fps ? o : Duration;
        At += seconds * Speed;
        if (Speed > 0 && At >= to - 1e-9)
        {
            if (Loop && !Whole) { At = from; return true; }
            At = Math.Min(Last, Math.Max(from, to - 1 / Fps));
            Speed = 0;
            return false;
        }
        if (Speed < 0 && At <= from)
        {
            if (Loop && !Whole) { At = Math.Max(from, to - 1 / Fps); return true; }
            (At, Speed) = (from, 0);
            return false;
        }
        return true;
    }
}
