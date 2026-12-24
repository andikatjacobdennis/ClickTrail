using System.Diagnostics;
using System.Globalization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>
/// Progress that knows the steps of a video render (the voice, then the frames). A video writer that is given one
/// calls <see cref="Begin"/> at the start of each step and <see cref="IProgress{T}.Report"/> with how many items of
/// that step are done. Plain <see cref="IProgress{T}"/> users keep getting frame numbers only.
/// </summary>
public interface IRenderProgress : IProgress<int>
{
    /// <summary>A new step starts: its name ("voice", "sound" for a long video, "frames"), what it counts ("scenes", "minutes", "frames") and how many there are.</summary>
    void Begin(string step, string unit, int total);

    /// <summary>Something worth knowing about the render, in a sentence (where to watch it so far, what was used again).</summary>
    void Note(string text) { }

    /// <summary>A video begins that is one of several made from the same composition (its other versions).</summary>
    /// <param name="number">Which one, from 1.</param>
    /// <param name="of">How many there are.</param>
    /// <param name="limited">Its file must not be larger than asked, so its picture may be coded more than once.</param>
    void Version(int number, int of, bool limited) { }
}

/// <summary>
/// Render progress as one share from 0 to 1, for a bar: it only ever goes up. The voice is the first tenth of a video, and
/// one whose file must stay small keeps half of the bar for being coded once more.
/// </summary>
/// <param name="items">What is counted when no steps are told: the pictures of a document.</param>
/// <param name="limited">Whether the video may have to be made to fit a size.</param>
public sealed class RenderShare(IProgress<double> to, int items = 0, bool limited = false) : IRenderProgress
{
    private readonly object _gate = new();
    private (double From, double To) _part = (0, 1);
    private int _total = items, _number = 1, _of = 1;
    private bool _limited = limited;
    private double _told;

    public void Version(int number, int of, bool limited)
    {
        lock (_gate) (_number, _of, _limited, _part, _total) = (number, Math.Max(1, of), limited, (0, 0), 0);
    }

    public void Begin(string step, string unit, int total)
    {
        const double voice = 0.1, trying = 0.05;
        lock (_gate)
        {
            double once = _limited ? 0.5 : 1;
            _total = total;
            _part = step switch
            {
                RenderProgressText.Trying => (once, once + trying),
                RenderProgressText.Fitting => (once + trying, 1),
                "sound" => (voice, voice),
                _ => unit == "scenes" ? (0, voice) : (voice, once),
            };
        }
    }

    public void Report(int value)
    {
        double share;
        lock (_gate)
        {
            if (_total <= 0) return;
            share = (_number - 1 + _part.From + (_part.To - _part.From) * Math.Clamp(value / (double)_total, 0, 1)) / _of;
            if (share <= _told) return;
            _told = share;
        }
        to.Report(share);
    }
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
        if (done <= 0 || elapsed < TimeSpan.FromSeconds(10)) return T("working out the time left");
        var left = TimeSpan.FromSeconds(elapsed.TotalSeconds * (total - done) / done);
        if (left < TimeSpan.FromMinutes(1)) return T("less than a minute left");
        int minutes = (int)Math.Round(left.TotalMinutes);
        return minutes < 60
            ? T($"about {minutes} min left")
            : T($"about {minutes / 60} h {minutes % 60} min left");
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

    /// <summary>
    /// The steps in which a video whose file must not be larger than asked is made to fit (see <see cref="SizeFit"/>): some of it is tried at other
    /// qualities, then it is drawn and coded once more.
    /// </summary>
    public const string Trying = "trying the file size", Fitting = "fitting the file size";

    /// <summary>"video frame 1,240 of 5,400, 23%, about 2 min left"; for the voice, "voice: 3 of 12 scenes, 25%, about 1 min left".</summary>
    public static string Text(string step, string unit, int done, int total, TimeSpan elapsed)
    {
        if (total <= 0) return unit == "frames" ? T($"video frame {done:N0}") : string.Create(CultureInfo.CurrentCulture, $"{step}: {done:N0}");
        int percent = (int)(100L * done / total);
        string left = done >= total ? T("finishing") : RenderProgressWriter.TimeLeft(done, total, elapsed);
        // The steps that a video has. Another one is shown as it calls itself.
        const string voice = "voice ";
        return (step, unit) switch
        {
            (Trying or Fitting, _) => T($"fitting the file size: frame {done:N0} of {total:N0}, {percent}%, {left}"),
            (_, "frames") => T($"video frame {done:N0} of {total:N0}, {percent}%, {left}"),
            (_, "pictures") => T($"picture {done:N0} of {total:N0}, {percent}%, {left}"),
            ("voice", _) => T($"voice: {done:N0} of {total:N0} scenes, {percent}%, {left}"),
            ("slower voice", _) => T($"slower voice: {done:N0} of {total:N0} scenes, {percent}%, {left}"),
            ("sound", _) => T($"sound: {done:N0} of {total:N0} minutes, {percent}%, {left}"),
            _ when step.StartsWith(voice, StringComparison.Ordinal) => T($"voice ({step[voice.Length..]}): {done:N0} of {total:N0} scenes, {percent}%, {left}"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{step}: {done:N0} of {total:N0} {unit}, {percent}%, {left}"),
        };
    }
}
