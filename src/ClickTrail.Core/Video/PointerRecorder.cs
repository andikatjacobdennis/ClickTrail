using System.Diagnostics;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Video;

/// <summary>The pointer at one moment: its place on the screen, how it looks, and which buttons are held.</summary>
public readonly record struct PointerReading(PixelPoint At, PointerShape Shape, bool Left = false, bool Right = false, bool Middle = false);

/// <summary>Asks the system where the pointer is.</summary>
public interface IPointerReader
{
    /// <summary>Null when the system does not say (a locked screen).</summary>
    PointerReading? Read();

    /// <summary>Waits for a moment of the computer's steady clock.</summary>
    void WaitUntil(long ticks)
    {
        double left = TrackClock.Seconds(ticks - TrackClock.Now) * 1000;
        if (left >= 1) Thread.Sleep((int)Math.Min(left, 1000));
    }
}

/// <summary>Where a place of the screen is in the recorded area, in pixels from its top left corner.</summary>
/// <param name="Seen">The recorded area shows what is there; false where another window lies over the recorded one.</param>
public readonly record struct AreaPlace(double X, double Y, bool Seen = true);

/// <summary>
/// Makes the <see cref="PointerTrack"/> of a screen video while it is recorded: looks where the pointer is about 60 times a second,
/// and takes what was pressed from the recorded steps. A press or a key that makes no step (in a program that is never recorded,
/// outside the recorded area, in ClickTrail itself) is not kept, and typed letters never are, as no step names them as keys.
/// </summary>
public sealed class PointerRecorder : IDisposable
{
    public const int TimesASecond = 60;
    /// <summary>In seconds: how far a step's time may be from the press that was seen, from when on a button counts as held, and how far apart the presses of a double click may be.</summary>
    private const double Near = 0.3, Held = 0.35, Twice = 1.2;

    private sealed class Press(string button, double at, AreaPlace place)
    {
        public string Button { get; } = button;
        public double At { get; } = at;
        public AreaPlace Place { get; } = place;
        public double? Until { get; set; }
        public bool Used { get; set; }
    }

    private readonly IPointerReader _reader;
    private readonly TrackClock _clock;
    private readonly Func<PixelPoint, AreaPlace?> _place;
    private readonly string _path;
    private readonly PointerTrack _track;
    private readonly List<Press> _seen = new();
    private readonly Press?[] _down = new Press?[3];
    private readonly object _gate = new();
    private readonly object _saving = new();
    private Thread? _thread;
    private volatile bool _over;

    /// <param name="area">The size of the recorded area in pixels.</param>
    /// <param name="place">Where a place of the screen is in that area; null when that is not known.</param>
    public PointerRecorder(IPointerReader reader, TrackClock clock, string path, (int Width, int Height) area, Func<PixelPoint, AreaPlace?> place)
    {
        (_reader, _clock, _path, _place) = (reader, clock, path, place);
        _track = new PointerTrack { Width = area.Width, Height = area.Height };
    }

    /// <summary>How often it is saved, for a crash: seldom enough that a long recording is not busy with it.</summary>
    internal TimeSpan SaveEvery { get; init; } = TimeSpan.FromSeconds(30);

    public void Start()
    {
        _thread = new Thread(Work) { IsBackground = true, Name = "ClickTrail pointer", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Work()
    {
        long step = Stopwatch.Frequency / TimesASecond, next = TrackClock.Now, save = next + (long)(SaveEvery.TotalSeconds * Stopwatch.Frequency);
        Task? saving = null;
        while (!_over)
        {
            if (_clock.Runs) Look(TrackClock.Now);
            else
            {
                lock (_gate) Array.Clear(_down);   // what is pressed in a pause is not in the video
                Thread.Sleep(30);
            }
            long now = TrackClock.Now;
            next += step;
            if (now > next + 6 * step) next = now;   // a busy computer, or one that slept: on from here, without hurrying after what is gone
            if (now >= save && saving is not { IsCompleted: false })
            {
                save = now + (long)(SaveEvery.TotalSeconds * Stopwatch.Frequency);
                saving = Task.Run(() => { try { Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next time, or at the end */ } });
            }
            _reader.WaitUntil(next);
        }
        saving?.Wait();
    }

    /// <summary>One look at the pointer.</summary>
    internal void Look(long ticks)
    {
        if (_reader.Read() is not { } now) return;
        double at = _clock.At(ticks);
        var place = _place(now.At);
        lock (_gate)
        {
            if (place is { } p) _track.Add(at, p.X, p.Y);
            _track.Look(at, place is { Seen: true } ? now.Shape : PointerShape.Hidden);
            Button(0, "left", now.Left); Button(1, "right", now.Right); Button(2, "middle", now.Middle);
        }
        void Button(int k, string name, bool held)
        {
            if (held && _down[k] is null) _seen.Add(_down[k] = new(name, at, place ?? default));
            else if (!held && _down[k] is { } press) { press.Until = at; _down[k] = null; }
            if (_seen.Count > 400) _seen.RemoveRange(0, 200);
        }
    }

    /// <summary>A step was recorded: its press or its keys belong at this moment of the video.</summary>
    public void Add(RecordedStep step, double at)
    {
        if (step.Action == ActionKind.KeyPress)
        {
            if (!string.IsNullOrWhiteSpace(step.KeyChord)) lock (_gate) _track.Keys.Add(new(Math.Round(at, 3), step.KeyChord));
            return;
        }
        string? button = step.Action switch
        {
            ActionKind.LeftClick or ActionKind.DoubleClick => "left", ActionKind.RightClick => "right", ActionKind.MiddleClick => "middle", ActionKind.Drag => "", _ => null,
        };
        if (button is null || step.Pointer is not { } pressed) return;
        var now = _place(pressed);
        lock (_gate)
        {
            // The press that was seen at that time gives its exact moment and how long it was held.
            var seen = _seen.Where(p => !p.Used && Math.Abs(p.At - at) <= Near && (button.Length == 0 || p.Button == button)).MinBy(p => Math.Abs(p.At - at));
            // A double click may be told with the time of its second press: it begins with the first.
            if (step.Action == ActionKind.DoubleClick && seen is not null) seen = _seen.FirstOrDefault(p => !p.Used && p.Button == seen.Button && p.At < seen.At && seen.At - p.At < Twice) ?? seen;
            if (seen is null && now is null) return;
            var place = now ?? seen!.Place;
            double dx = 0, dy = 0;
            // The recorded window has moved since (it was dragged): the place is the one of then.
            if (seen is not null && now is not null && Math.Abs(seen.Place.X - place.X) + Math.Abs(seen.Place.Y - place.Y) > 40)
                (dx, dy) = (seen.Place.X - place.X, seen.Place.Y - place.Y);
            double? until = null;
            if (seen is not null)
            {
                seen.Used = true;
                var last = seen;
                if (step.Action == ActionKind.DoubleClick && _seen.FirstOrDefault(p => !p.Used && p.Button == seen.Button && p.At > seen.At && p.At - seen.At < Twice) is { } second)
                {
                    second.Used = true;
                    last = second;
                }
                until = last.Until is { } u && (step.Action == ActionKind.Drag || u - last.At >= Held) ? Math.Round(u, 3) : null;
            }
            double[]? bounds = null;
            if (step.TargetBounds is { IsEmpty: false } b && _place(new PixelPoint(b.X, b.Y)) is { } first && _place(new PixelPoint(b.X + b.Width, b.Y + b.Height)) is { } end)
                bounds = new[] { Math.Round(first.X + dx, 1), Math.Round(first.Y + dy, 1), Math.Round(end.X - first.X, 1), Math.Round(end.Y - first.Y, 1) };
            _track.Presses.Add(new PointerPress
            {
                At = Math.Round(seen?.At ?? at, 3), Until = until, Button = seen?.Button ?? (button.Length == 0 ? "left" : button), Times = step.Action == ActionKind.DoubleClick ? 2 : 1,
                X = Math.Round(place.X + dx, 1), Y = Math.Round(place.Y + dy, 1), Bounds = bounds, Name = step.TargetName,
            });
        }
    }

    private void Save()
    {
        lock (_saving)
        {
            string json;
            lock (_gate) json = _track.ToJson();
            Storage.ResilientIO.WriteAtomic(_path, s => s.Write(System.Text.Encoding.UTF8.GetBytes(json)));
        }
    }

    /// <summary>Stops looking and saves the track. What was pressed last may still come (see <see cref="Add"/>) until this is called.</summary>
    public PointerTrack Stop()
    {
        End();
        Save();
        return _track;
    }

    private void End()
    {
        _over = true;
        _thread?.Join(3000);
        _thread = null;
    }

    public void Dispose() => End();
}
