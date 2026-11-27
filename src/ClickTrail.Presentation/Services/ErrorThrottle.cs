namespace ClickTrail.Presentation.Services;

/// <summary>
/// Decides how to react to unexpected errors so a fault that repeats (for example every frame) cannot bury the user
/// in modal dialogs or make the app unusable: the first error is shown, repeats within <see cref="QuietPeriod"/> are
/// only logged, and a burst of <see cref="StormCount"/> errors within <see cref="StormWindow"/> is reported as a storm
/// so the app can move to a safe state (stop recording and keep the steps).
/// </summary>
public sealed class ErrorThrottle
{
    public static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan StormWindow = TimeSpan.FromSeconds(10);
    public const int StormCount = 20;

    private readonly Queue<DateTime> _recent = new();
    private DateTime _lastShown = DateTime.MinValue;
    private bool _stormReported;

    public enum Reaction
    {
        /// <summary>Tell the user.</summary>
        Show,
        /// <summary>Log only (a dialog was shown recently).</summary>
        LogOnly,
        /// <summary>Errors are arriving continuously: log, tell the user once, and move to a safe state.</summary>
        Storm,
    }

    public Reaction Register(DateTime now)
    {
        lock (_recent)
        {
            _recent.Enqueue(now);
            while (_recent.Count > 0 && now - _recent.Peek() > StormWindow) _recent.Dequeue();
            if (_recent.Count >= StormCount)
            {
                if (_stormReported) return Reaction.LogOnly;
                _stormReported = true;
                _lastShown = now;
                return Reaction.Storm;
            }
            if (_recent.Count <= 1) _stormReported = false; // calm again
            if (now - _lastShown < QuietPeriod) return Reaction.LogOnly;
            _lastShown = now;
            return Reaction.Show;
        }
    }
}
