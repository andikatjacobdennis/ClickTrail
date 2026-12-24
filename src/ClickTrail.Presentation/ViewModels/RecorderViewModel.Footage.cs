using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>
/// What the review does with a recording's screen video: it becomes a video that can be edited, or it is saved with the pointer, the sounds and the camera that were
/// recorded apart from it. Both can take a while: the button then shows how far it is, and stops it.
/// </summary>
public sealed partial class RecorderViewModel
{
    private ICompositionWriter? _composer;
    private CancellationTokenSource? _filming;
    private bool _filmEdits;
    private int _filmed;

    /// <summary>Makes a video of the recording and opens it in the video editor. Chosen again while it is being made, it stops.</summary>
    public DelegateCommand EditScreenVideoCommand { get; private set; } = null!;

    /// <summary>What the buttons say: how far it is while one of them works.</summary>
    public string EditScreenVideoText => _filming is not null && _filmEdits ? T($"Stop ({_filmed}%)") : T("Edit video");
    public string SaveScreenVideoText => _filming is not null && !_filmEdits ? T($"Stop ({_filmed}%)") : T("Save video");

    private void MakeFootageCommands(ICompositionWriter? composer)
    {
        _composer = composer;
        EditScreenVideoCommand = new DelegateCommand(() => { if (_filming is { } going) going.Cancel(); else _ = EditScreenVideoAsync(); },
            () => _filming is not null ? _filmEdits : CanEdit && HasScreenVideo && _composer is not null && VideoEditors is not null);
        SaveScreenVideoCommand = new DelegateCommand(() => { if (_filming is { } going) going.Cancel(); else _ = SaveScreenVideoAsync(); },
            () => _filming is not null ? !_filmEdits : CanEdit && HasScreenVideo);
    }

    private void RaiseFootage()
    {
        EditScreenVideoCommand?.RaiseCanExecuteChanged();
        SaveScreenVideoCommand?.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(EditScreenVideoText));
        RaisePropertyChanged(nameof(SaveScreenVideoText));
        RaisePropertyChanged(nameof(Title));
    }

    /// <summary>Runs something long with a recording's video, away from the window's thread; the title and the button say how far it is. False when it was stopped.</summary>
    private async Task<bool> FilmAsync(bool edits, string doing, Func<IProgress<int>, CancellationToken, Task> run)
    {
        using var stop = new CancellationTokenSource();
        (_filming, _filmEdits, _filmed) = (stop, edits, 0);
        SetBusy(true);
        void Say(int percent)
        {
            if (_filming != stop) return;
            (_filmed, _busyNote) = (Math.Clamp(percent, 0, 100), $"{doing} ({Math.Clamp(percent, 0, 100)}%)");
            RaiseFootage();
        }
        Say(0);
        var progress = new Progress<int>(Say);
        try
        {
            await Task.Run(() => run(progress, stop.Token));
            return true;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return false; }
        finally
        {
            (_filming, _busyNote) = (null, null);
            SetBusy(false);
            RaiseFootage();
        }
    }

    /// <summary>Whether ClickTrail may close: a video that is still being made of the recording is stopped first, when the user says so.</summary>
    private async Task<bool> LeavesFilmAsync()
    {
        if (_filming is null) return true;
        if (!_messages.AskYesNo(T("A video of this recording is still being made.\n\nStop it and close?"))) return false;
        _filming?.Cancel();
        while (_filming is not null) await Task.Delay(30);
        return true;
    }

    /// <summary>The recording's screen video as a video with a scene for each step, saved where the user says and opened in the video editor.</summary>
    public async Task<bool> EditScreenVideoAsync()
    {
        if (_recording.Session is not { } session || !HasScreenVideo || _composer is not { } composer || _store.FolderOf(session.Id) is not { } folder) return false;
        if (!_policy.AllowsFormat("mp4"))
        {
            _messages.ShowError(T("Your organisation does not allow saving videos."));
            return false;
        }
        var target = _files.ShowSaveFileDialog(FileKinds.Of(T("Video for the editor"), "*.json"), ExportNaming.DefaultRecordingName(session.StartedAt) + ".video.json");
        if (target is null) return false;
        var notes = new List<string>();
        try
        {
            // The review waits while the video is looked through, so the recording does not change meanwhile.
            bool done = await FilmAsync(true, T("Looking through the screen video"), async (progress, stop) =>
            {
                var made = await new FootageStudio(composer) { Reader = _ocr, Privacy = _settings.Current.Privacy }.FromRecordingAsync(session, folder, new RecordingVideoOptions(), hide: true, null, progress, stop).ConfigureAwait(false);
                notes.Add(FootageStudio.Save(made.Video, target, overwrite: true, stop));
                notes.AddRange(made.Notes);
            });
            if (!done) return false;
        }
        catch (Exception ex) when (Expected(ex))
        {
            _messages.ShowError(T("The video could not be made.\n\n") + ex.Message);
            return false;
        }
        VideoEditors?.Show(target);
        _messages.ShowInformation(string.Join("\n\n", notes));
        return true;
    }

    private static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or ExportException
        or System.Runtime.InteropServices.COMException;

    /// <summary>Writes the screen video with all that was recorded apart from it. False when it was stopped.</summary>
    private Task<bool> DrawScreenVideoAsync(RecordingSession session, string folder, string target) => FilmAsync(false, T("Saving the screen video"), (progress, stop) =>
    {
        var video = RecordingVideo.Plain(session, folder);
        ResilientIO.WriteAtomic(target, to => _composer!.WriteComposition(to, video, null, new Dictionary<int, string>(), soundOnly: false, progress, stop));
        return Task.CompletedTask;
    });
}
