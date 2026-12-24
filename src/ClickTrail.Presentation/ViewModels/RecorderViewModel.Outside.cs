using System.Globalization;
using System.IO;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>A step's screenshot in another program: it is opened there, and what is saved there comes back.</summary>
public sealed partial class RecorderViewModel
{
    private readonly OutsideImages _outside = new();
    /// <summary>Screenshots saved outside while the review was busy.</summary>
    private readonly HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);

    public DelegateCommand<object> EditOutsideCommand { get; private set; } = null!;
    /// <summary>No longer takes over what another program saves.</summary>
    public DelegateCommand<object> EndOutsideCommand { get; private set; } = null!;

    /// <summary>Screenshots that are open in another program (tests look at it).</summary>
    internal OutsideImages Outside => _outside;

    private void MakeOutsideCommands()
    {
        EditOutsideCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) Post(() => EditOutside(s)); }, p => CanEdit && p is not StepViewModel { HasScreenshot: false });
        EndOutsideCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) EndOutside(s); });
        _outside.Saved += (recording, screenshot) => Post(() => TakeBack(recording, screenshot));
    }

    /// <summary>Opens the step's screenshot in the image editor of the settings, or the one of the system.</summary>
    public bool EditOutside(StepViewModel step)
    {
        if (!CanEdit || SessionOf(step) is not { } session || step.Step.ScreenshotFile is not { } screenshot || step.ScreenshotPath is not { } source) return false;
        var program = _settings.Current.ImageEditor;
        try
        {
            var path = _outside.Begin(session.Id, screenshot, source, _store.FolderOf(session.Id), T($"Step {step.Number.ToString(CultureInfo.InvariantCulture)}"));
            if (!_shell.EditPicture(path, program))
            {
                _outside.End(session.Id, screenshot);
                _messages.ShowError(program is null
                    ? T("No program on this computer edits pictures of this kind.\n\nChoose one under Settings > General > Image editor.")
                    : T($"“{Path.GetFileName(program)}” could not be started.\n\nChoose another one under Settings > General > Image editor."));
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError(T("The screenshot could not be opened in another program.\n\n") + ex.Message);
            return false;
        }
        step.OutsideNote = T("Open in another program. What you save there comes back here.");
        return true;
    }

    public void EndOutside(StepViewModel step)
    {
        if (step.Step.ScreenshotFile is { } screenshot) _outside.End(step.SessionId, screenshot);
        step.OutsideNote = null;
    }

    /// <summary>Puts a picture that another program has saved into the review.</summary>
    private void TakeBack(Guid recording, string screenshot)
    {
        if (_recording.Session is not { } session || session.Id != recording || !_outside.IsOpen(recording, screenshot)) return;
        if (!CanEdit)
        {
            _waiting.Add(screenshot); // while saving: afterwards
            return;
        }
        if (session.Steps.Find(s => string.Equals(s.ScreenshotFile, screenshot, StringComparison.OrdinalIgnoreCase)) is not { } step) return;
        var shown = _stepItems.Find(s => ReferenceEquals(s.Step, step));
        try
        {
            using CapturedFrame frame = ImageImport.FromFile(_outside.PathOf(recording, screenshot)!);
            if (!_editor.TakeBack(session, step.Number, frame)) return;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            if (shown is not null) shown.OutsideNote = T("What the other program saved could not be used: ") + ex.Message;
            return;
        }
        ThumbnailCache.Shared.Clear();
        if (shown is null) return;
        shown.OutsideNote = T($"Changed in another program at {_clock.Now.ToString("t", CultureInfo.CurrentCulture)}. What you save there comes back here.");
        AfterImageChange(shown);
    }

    /// <summary>What was saved outside while the review was busy.</summary>
    private void TakeWaiting()
    {
        if (_waiting.Count == 0 || !CanEdit || _recording.Session is not { } session) return;
        var all = _waiting.ToList();
        _waiting.Clear();
        foreach (var screenshot in all) TakeBack(session.Id, screenshot);
    }

    /// <summary>
    /// Something was hidden on a screenshot: the copy in another program still shows it, so what is saved there must not
    /// come back.
    /// </summary>
    private void ForgetOutside(StepViewModel step)
    {
        if (step.Step.ScreenshotFile is not { } screenshot || !_outside.IsOpen(step.SessionId, screenshot)) return;
        _outside.End(step.SessionId, screenshot);
        step.OutsideNote = T("Something was hidden here, so what the other program saves from now on is not used.");
    }
}
