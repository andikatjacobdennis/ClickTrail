namespace ClickTrail.Core.Video;

/// <summary>A piece of sound as a device gives it.</summary>
/// <param name="Samples">16-bit samples, the channels taking turns.</param>
/// <param name="Count">How many of them are used; 0: nothing was heard until this moment.</param>
/// <param name="At">When the first one was heard, on the computer's steady clock.</param>
/// <param name="Fresh">Something between this piece and the one before is missing.</param>
public readonly record struct SoundBlock(short[] Samples, int Count, long At, bool Fresh = false);

/// <summary>Something that can be listened to: a microphone, what the computer plays, one program. Fakes stand in for it in tests.</summary>
public interface ISoundSource : IDisposable
{
    int Rate { get; }
    int Channels { get; }
    /// <summary>What it is, in words: a microphone's name, a program's.</summary>
    string Name { get; }
    /// <summary>It is there and can be heard; false while a program is waited for.</summary>
    bool Ready => true;

    /// <summary>Starts listening. Blocks come one after another on a thread of its own, and are used before the call returns.</summary>
    /// <param name="failed">Called once when it cannot go on (the microphone was unplugged).</param>
    /// <exception cref="IOException">It cannot be opened; the message says why.</exception>
    void Start(Action<SoundBlock> heard, Action<Exception> failed);
    /// <summary>Stops, after what was heard until now has been handed over.</summary>
    void Stop();
}

/// <summary>The sound devices of this computer. Nothing is opened before a source is started.</summary>
public interface ISoundDevices
{
    /// <summary>The names of the microphones, as the system shows them.</summary>
    IReadOnlyList<string> Microphones { get; }
    /// <param name="name">Null, or one that is not there: the one the system uses.</param>
    ISoundSource Microphone(string? name);
    /// <summary>All that the computer plays.</summary>
    ISoundSource Computer();
    /// <summary>What one program plays, by its name; it may be started later.</summary>
    ISoundSource Program(string name);
}

/// <summary>Records a camera into a video file without sound.</summary>
public interface ICameraRecorder
{
    /// <summary>The names of the cameras, as the system shows them. None is opened for this.</summary>
    Task<IReadOnlyList<string>> CamerasAsync();

    /// <summary>Opens the camera and records into <paramref name="path"/> as long as the clock runs.</summary>
    /// <param name="name">Null, or one that is not there: the first one.</param>
    /// <param name="size">One of <see cref="VideoSources.CameraSizes"/>.</param>
    /// <param name="failed">Called once when it cannot go on (the camera was unplugged).</param>
    /// <returns>The camera's name.</returns>
    /// <exception cref="IOException">It cannot be opened; the message says why.</exception>
    Task<string> StartAsync(string path, string? name, VideoResolution size, TrackClock clock, Action<Exception> failed);

    /// <summary>
    /// Stops and finishes the file. Returns where in the screen video it begins and how long it is; null when no picture came. It
    /// always ends, also when the camera does not answer. One that is still being opened is closed as soon as it is open.
    /// </summary>
    Task<(double Start, double Seconds)?> StopAsync(double seconds);

    /// <summary>Where in the screen video its first picture is, in seconds; null until there is one.</summary>
    double? Begins => null;
}

/// <summary>
/// A sound that is looked for and followed: the device the system uses at the moment (another one when headphones are plugged
/// in), a microphone that was unplugged and comes back, a program that is started later or anew. Between two of them nothing is
/// heard, and the recording goes on.
/// </summary>
public sealed class FollowedSound : ISoundSource
{
    /// <summary>So often in a row may one that is there refuse to be opened.</summary>
    private const int Tries = 5;
    private readonly Func<string?> _find;
    private readonly Func<string, ISoundSource> _open;
    private readonly string? _missing;
    private readonly TimeSpan _look;
    private readonly ManualResetEventSlim _over = new(false);
    private Thread? _thread;
    private ISoundSource? _source;
    private string? _now;
    private volatile bool _ready;

    /// <param name="find">Which one to listen to right now (a device, a process), or null while there is none.</param>
    /// <param name="open">That one; all of them have the same rate and channels.</param>
    /// <param name="missing">What to say when there is none at the start; null when it may be waited for.</param>
    public FollowedSound(string name, int rate, int channels, Func<string?> find, Func<string, ISoundSource> open, string? missing = null, TimeSpan? look = null) =>
        (Name, Rate, Channels, _find, _open, _missing, _look) = (name, rate, channels, find, open, missing, look ?? TimeSpan.FromSeconds(1));

    public string Name { get; }
    public int Rate { get; }
    public int Channels { get; }
    public bool Ready => _ready;

    public void Start(Action<SoundBlock> heard, Action<Exception> failed)
    {
        // What is there now is opened at once, so that a problem is told right away.
        _now = _find();
        if (_now is not null) Listen(heard);
        else if (_missing is not null) throw new IOException(_missing);
        _thread = new Thread(() => Follow(heard, failed)) { IsBackground = true, Name = "ClickTrail sound source" };
        _thread.Start();
    }

    private void Listen(Action<SoundBlock> heard)
    {
        var source = _open(_now!);
        bool first = true;
        try
        {
            source.Start(block =>
            {
                // What another one heard does not follow on what was heard before.
                heard(first && block.Count > 0 ? block with { Fresh = true } : block);
                if (block.Count > 0) first = false;
            }, _ => _ready = false);   // gone: it is looked for again
        }
        catch { source.Dispose(); throw; }
        (_source, _ready) = (source, true);
    }

    private void Follow(Action<SoundBlock> heard, Action<Exception> failed)
    {
        int refused = 0;
        try
        {
            while (!_over.Wait(_look))
            {
                var found = _find();
                if (_ready && found == _now) { refused = 0; continue; }
                Leave();
                _now = found;
                if (found is null) { heard(new(Array.Empty<short>(), 0, TrackClock.Now)); continue; }
                try { Listen(heard); }
                catch (IOException) when (++refused < Tries) { /* just plugged in, or still held by another program: once more */ }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException) { failed(ex); }
        finally { Leave(); }
    }

    private void Leave()
    {
        _ready = false;
        var source = Interlocked.Exchange(ref _source, null);
        if (source is null) return;
        source.Stop();
        source.Dispose();
    }

    public void Stop()
    {
        _over.Set();
        _thread?.Join(5000);
        _thread = null;
    }

    public void Dispose() { Stop(); Leave(); _over.Dispose(); }
}
