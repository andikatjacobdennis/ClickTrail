using ClickTrail.Core.Recording;
using ClickTrail.Core.State;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Pausing while the screen shows something that belongs to the system: the lock screen, a permission prompt.</summary>
public sealed partial class RecorderViewModel
{
    internal const string PromptStep = "Answered the system's permission prompt";

    private Task _screenWork = Task.CompletedTask;
    private ScreenShows? _pausedFor;

    /// <summary>What the recording waits for, to go on by itself when it is gone; null when it does not wait.</summary>
    public ScreenShows? PausedFor
    {
        get => _pausedFor;
        private set { if (SetProperty(ref _pausedFor, value)) RaisePropertyChanged(nameof(StatusLine)); }
    }

    private string WhyPaused => PausedByLock ? T(" (screen locked)") : PausedFor switch
    {
        ScreenShows.Prompt => T(" (permission prompt)"),
        ScreenShows.Other => T(" (another screen is shown)"),
        _ => "",
    };

    /// <summary>The computer was locked: pause (when that option is on), since nothing on a locked screen can be recorded.</summary>
    public Task OnSessionLockedAsync() => InTurn(async () =>
    {
        if (_settings.Current.Recording?.PauseWhenLocked == false) return;
        if (State == RecorderState.Recording) await PauseAsync();
        else if (PausedFor is null) return;   // paused by hand before
        if (State == RecorderState.Paused) (PausedByLock, PausedFor) = (true, null);
    });

    /// <summary>
    /// The screen shows a permission prompt or something else that cannot be recorded, or it shows the programs again: the
    /// recording waits and goes on by itself. After a prompt, a step says that there was one.
    /// </summary>
    public Task OnScreenChangedAsync(ScreenShows shows) => InTurn(async () =>
    {
        if (shows != ScreenShows.Programs)
        {
            if (State != RecorderState.Recording || _settings.Current.Recording?.PauseWhenLocked == false) return;
            await PauseAsync();
            if (State == RecorderState.Paused) PausedFor = shows;
            return;
        }
        if (PausedFor is not { } shown) return;
        PausedFor = null;
        if (State != RecorderState.Paused) return;
        await ResumeAsync();
        if (shown != ScreenShows.Prompt || State != RecorderState.Recording) return;
        try
        {
            await _recording.AddCommentAsync(new CommentInput("", null, null,
                _settings.Current.EnableScreenCapture ? "a permission prompt cannot be recorded" : null, _clock.Timestamp, PromptStep));
        }
        catch (InvalidOperationException) { }   // the recording stopped meanwhile
    });

    /// <summary>One after the other: a prompt can be gone before the pause for it is finished.</summary>
    private Task InTurn(Func<Task> work)
    {
        return _screenWork = After(_screenWork);
        async Task After(Task before)
        {
            await before;
            await work();
        }
    }
}
