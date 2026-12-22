using System.Diagnostics;
using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>
/// Progress that knows the steps of a video render (the voice, then the frames). A video writer that is given one
/// calls <see cref="Begin"/> at the start of each step and <see cref="IProgress{T}.Report"/> with how many items of
/// that step are done. Plain <see cref="IProgress{T}"/> users keep getting frame numbers only.
/// </summary>
public interface IRenderProgress : IProgress<int>
{
    /// <summary>A new step starts: its name ("voice", "frames"), what it counts ("scenes", "frames") and how many there are.</summary>
    void Begin(string step, string unit, int total);

    /// <summary>Something worth knowing about the render, in a sentence (where to watch it so far, what was used again).</summary>
    void Note(string text) { }
}

/// <summary>
/// Writes render progress as lines of text: the step, how many items are done, the percentage and about how long is
/// left, worked out from how fast the step has gone so far. A line is written at each new whole percent, or every
/// 30 seconds when the percentage has not moved. Safe to call from several threads.
/// </summary>
public sealed class RenderProgressWriter : IRenderProgress
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(30);
    private readonly Action<string> _write;
    private readonly Func<TimeSpan> _clock;
    private readonly object _gate = new();
    private string _step = "frames", _unit = "frames";
    private int _total, _lastPercent = -1, _done;
    private TimeSpan _started, _lastWritten;

    public RenderProgressWriter(Action<string> write, Func<TimeSpan>? clock = null)
    {
        _write = write;
        if (clock is null) { var sw = Stopwatch.StartNew(); clock = () => sw.Elapsed; }
        _clock = clock;
    }

    public void Begin(string step, string unit, int total)
    {
        lock (_gate)
        {
            (_step, _unit, _total, _done, _lastPercent) = (step, unit, total, 0, -1);
            _started = _clock();
            if (total > 0) Write(0);
        }
    }

    public void Note(string text)
    {
        lock (_gate) _write(text);
    }

    public void Report(int value)
    {
        lock (_gate)
        {
            if (_total <= 0 || value <= _done) return; // frames can finish out of order: only ever count forward
            _done = Math.Min(value, _total);
            int percent = (int)(100L * _done / _total);
            if (percent == _lastPercent && _clock() - _lastWritten < Quiet && _done < _total) return;
            Write(percent);
        }
    }

    private void Write(int percent)
    {
        _lastPercent = percent;
        _lastWritten = _clock();
        _write(Line(_step, _unit, _done, _total, _lastWritten - _started));
    }

    /// <summary>One progress line, for example "Frames: 12,345 of 200,000 (6%), about 2 h 10 min left".</summary>
    public static string Line(string step, string unit, int done, int total, TimeSpan elapsed)
    {
        var name = step.Length == 0 ? step : char.ToUpperInvariant(step[0]) + step[1..];
        int percent = total > 0 ? (int)(100L * done / total) : 0;
        var text = string.Create(CultureInfo.InvariantCulture, $"{name}: {done:N0} of {total:N0} {unit} ({percent}%)");
        return text + ", " + TimeLeft(done, total, elapsed);
    }

    /// <summary>"about 2 h 10 min left", from the speed so far; too early to tell in the first moments of a step.</summary>
    public static string TimeLeft(int done, int total, TimeSpan elapsed)
    {
        if (done >= total) return "done";
        if (done <= 0 || elapsed < TimeSpan.FromSeconds(10)) return "working out the time left";
        var left = TimeSpan.FromSeconds(elapsed.TotalSeconds * (total - done) / done);
        if (left < TimeSpan.FromMinutes(1)) return "less than a minute left";
        int minutes = (int)Math.Round(left.TotalMinutes);
        return minutes < 60
            ? $"about {minutes} min left"
            : string.Create(CultureInfo.InvariantCulture, $"about {minutes / 60} h {minutes % 60} min left");
    }
}

/// <summary>
/// Render progress as one short text kept up to date, for a window: "video frame 1,240 of 5,400, 23%, about 2 min left".
/// It changes at most four times a second, so a fast render does not keep the window busy. Safe to call from several threads.
/// </summary>
public sealed class RenderProgressText : IRenderProgress
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(0.25);
    private readonly Action<string> _show;
    private readonly Func<TimeSpan> _clock;
    private readonly object _gate = new();
    private string _step = "frames", _unit = "frames";
    private int _total, _done;
    private TimeSpan _started, _shown;

    public RenderProgressText(Action<string> show, Func<TimeSpan>? clock = null)
    {
        _show = show;
        if (clock is null) { var sw = Stopwatch.StartNew(); clock = () => sw.Elapsed; }
        _clock = clock;
    }

    public void Begin(string step, string unit, int total)
    {
        lock (_gate)
        {
            (_step, _unit, _total, _done) = (step, unit, total, 0);
            _started = _clock();
            Show();
        }
    }

    public void Report(int value)
    {
        lock (_gate)
        {
            if (value <= _done) return; // frames can finish out of order: only ever count forward
            _done = _total > 0 ? Math.Min(value, _total) : value;
            if (_done < _total && _clock() - _shown < Between) return;
            Show();
        }
    }

    private void Show()
    {
        _shown = _clock();
        _show(Text(_step, _unit, _done, _total, _shown - _started));
    }

    /// <summary>"video frame 1,240 of 5,400, 23%, about 2 min left"; for the voice, "voice: 3 of 12 scenes, 25%, about 1 min left".</summary>
    public static string Text(string step, string unit, int done, int total, TimeSpan elapsed)
    {
        bool frames = unit == "frames";
        if (total <= 0) return string.Create(CultureInfo.InvariantCulture, $"{(frames ? "video frame" : step + ":")} {done:N0}");
        var count = string.Create(CultureInfo.InvariantCulture, $"{done:N0} of {total:N0}");
        int percent = (int)(100L * done / total);
        return (frames ? $"video frame {count}" : $"{step}: {count} {unit}") + $", {percent}%, "
            + (done >= total ? "finishing" : RenderProgressWriter.TimeLeft(done, total, elapsed));
    }
}
