using System.IO;
using ClickTrail.Core.State;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Saving many guides in the background, and what that means for recording and for closing.</summary>
public sealed partial class RecorderViewModel : IOpenGuide
{
    private readonly BackgroundWork? _work;
    private readonly ISaveSeveralUi? _several;

    /// <summary>Opens the window that saves many guides, each in many forms.</summary>
    public DelegateCommand SaveSeveralCommand { get; private set; } = null!;

    private void MakeSeveralCommand()
    {
        SaveSeveralCommand = new DelegateCommand(() => _several!.Show(() => new SaveSeveralViewModel(_work!, _files, _messages, _shell, _policy, _uiState, this)),
            () => _several is not null && _work is not null && State is RecorderState.Idle or RecorderState.Review);
        if (_work is null) return;
        // Copying the file, or running a command, belongs to every save; it can show a message, so it is done here.
        _work.Saved = path =>
        {
            var done = new TaskCompletionSource();
            Post(async () => { try { await AfterSaveAsync(path); } finally { done.TrySetResult(); } });
            return done.Task;
        };
    }

    /// <summary>Recording comes first: files that are made in the background rest until it has ended.</summary>
    private void RestWhileRecording() => _work?.Rest(State is RecorderState.Recording or RecorderState.Paused or RecorderState.Commenting or RecorderState.Finalizing);

    public string? OpenGuideName => State == RecorderState.Review && _recording.Session is { } s
        ? UntrustedText.SingleLine(s.Title, 80) is { Length: > 0 } title ? title : ExportNaming.DefaultRecordingName(s.StartedAt) : null;

    public bool OpenGuideLooked => _privacyChecked;

    public async Task<bool> CopyOpenGuideAsync(string path)
    {
        if (!CanEdit || _recording.Session is not { } session) return false;
        SetBusy(true);
        try
        {
            await _exporter.ExportAsync(new ExportRequest(session, path, ExportFormat.Project, OverwriteConfirmed: true));
            return true;
        }
        catch (Exception ex) when (ex is ExportException or IOException or UnauthorizedAccessException)
        {
            _messages.ShowError(T("The open guide could not be put on the list.\n\n") + ex.Message);
            return false;
        }
        finally { SetBusy(false); }
    }

    /// <summary>Files are being made in the background.</summary>
    public bool IsWorking => _work is { Queue.Working: true };

    /// <summary>
    /// Asked before ClickTrail closes while files are still being made: true to close all the same. They stay on the list.
    /// While a video is edited, only the toolbar goes, and the work goes on.
    /// </summary>
    private bool LeavesWork(out bool working)
    {
        working = IsWorking && VideoEditors is not { IsOpen: true };
        if (!working) return true;
        int left = _work!.Queue.Jobs.Count(j => j.State is Core.Studio.RenderState.Waiting or Core.Studio.RenderState.Rendering);
        return _messages.AskYesNo(T(left, $"A file is still being made in the background.\n\nDo you want to close ClickTrail? It stays on the list, and is made when you open \"Save several guides\" or the video editor the next time.", $"{left} files are still being made in the background.\n\nDo you want to close ClickTrail? They stay on the list, and are made when you open \"Save several guides\" or the video editor the next time."));
    }
}
