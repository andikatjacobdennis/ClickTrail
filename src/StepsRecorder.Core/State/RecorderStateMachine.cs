namespace StepsRecorder.Core.State;

public enum RecorderState
{
    Idle,
    Recording,
    Paused,
    /// <summary>Comment region selection and comment entry (one continuous interaction, as in the reference).</summary>
    Commenting,
    /// <summary>Recording has stopped; pending captures are being completed.</summary>
    Finalizing,
    Review,
    Exporting,
    /// <summary>Recoverable failure; the user is informed and the recorder returns to Idle or Review.</summary>
    Faulted,
}

public enum RecorderTrigger
{
    Start,
    Pause,
    Resume,
    BeginComment,
    EndComment,
    Stop,
    Finalized,
    BeginExport,
    EndExport,
    /// <summary>Leave Review (New Recording or discard) and return to Idle.</summary>
    Reset,
    /// <summary>Open a recording recovered after an unexpected exit (Idle → Review).</summary>
    OpenRecovered,
    Fail,
    /// <summary>Leave Faulted: to Review when a session with steps exists, else Idle.</summary>
    RecoverToReview,
    RecoverToIdle,
}

/// <summary>
/// Explicit, table-driven recorder state machine. Not thread-safe by design: it is owned by the UI thread.
/// The transition table is public so documentation and tests can enumerate it.
/// </summary>
public sealed class RecorderStateMachine
{
    private static readonly Dictionary<(RecorderState, RecorderTrigger), RecorderState> Table = new()
    {
        [(RecorderState.Idle, RecorderTrigger.Start)] = RecorderState.Recording,
        [(RecorderState.Recording, RecorderTrigger.Pause)] = RecorderState.Paused,
        [(RecorderState.Paused, RecorderTrigger.Resume)] = RecorderState.Recording,
        [(RecorderState.Recording, RecorderTrigger.BeginComment)] = RecorderState.Commenting,
        [(RecorderState.Paused, RecorderTrigger.BeginComment)] = RecorderState.Commenting,
        // EndComment target is dynamic (the state before commenting); see Fire.
        [(RecorderState.Commenting, RecorderTrigger.EndComment)] = RecorderState.Recording,
        [(RecorderState.Recording, RecorderTrigger.Stop)] = RecorderState.Finalizing,
        [(RecorderState.Paused, RecorderTrigger.Stop)] = RecorderState.Finalizing,
        [(RecorderState.Finalizing, RecorderTrigger.Finalized)] = RecorderState.Review,
        [(RecorderState.Review, RecorderTrigger.BeginExport)] = RecorderState.Exporting,
        [(RecorderState.Exporting, RecorderTrigger.EndExport)] = RecorderState.Review,
        [(RecorderState.Review, RecorderTrigger.Reset)] = RecorderState.Idle,
        [(RecorderState.Idle, RecorderTrigger.OpenRecovered)] = RecorderState.Review,
        [(RecorderState.Recording, RecorderTrigger.Fail)] = RecorderState.Faulted,
        [(RecorderState.Paused, RecorderTrigger.Fail)] = RecorderState.Faulted,
        [(RecorderState.Commenting, RecorderTrigger.Fail)] = RecorderState.Faulted,
        [(RecorderState.Finalizing, RecorderTrigger.Fail)] = RecorderState.Faulted,
        [(RecorderState.Idle, RecorderTrigger.Fail)] = RecorderState.Faulted,
        [(RecorderState.Faulted, RecorderTrigger.RecoverToReview)] = RecorderState.Review,
        [(RecorderState.Faulted, RecorderTrigger.RecoverToIdle)] = RecorderState.Idle,
    };

    private RecorderState _stateBeforeComment = RecorderState.Recording;

    public RecorderState State { get; private set; } = RecorderState.Idle;

    public event EventHandler<RecorderState>? StateChanged;

    public static IReadOnlyDictionary<(RecorderState From, RecorderTrigger Trigger), RecorderState> Transitions => Table;

    public bool CanFire(RecorderTrigger trigger) => Table.ContainsKey((State, trigger));

    /// <summary>Applies the trigger or throws <see cref="InvalidOperationException"/> when it is not valid in the current state.</summary>
    public RecorderState Fire(RecorderTrigger trigger)
    {
        if (!TryFire(trigger))
            throw new InvalidOperationException($"Trigger {trigger} is not valid in state {State}.");
        return State;
    }

    /// <summary>Applies the trigger when valid. Returns false (and changes nothing) otherwise; used to absorb rapid repeated commands.</summary>
    public bool TryFire(RecorderTrigger trigger)
    {
        if (!Table.TryGetValue((State, trigger), out var next)) return false;
        if (trigger == RecorderTrigger.BeginComment) _stateBeforeComment = State;
        if (trigger == RecorderTrigger.EndComment) next = _stateBeforeComment;
        State = next;
        StateChanged?.Invoke(this, next);
        return true;
    }

    /// <summary>The state commenting will return to.</summary>
    public RecorderState StateBeforeComment => _stateBeforeComment;
}
