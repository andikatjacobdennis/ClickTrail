using System.IO;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The step library in the review: keeping steps for other guides, and putting kept ones in.</summary>
public sealed partial class RecorderViewModel
{
    private readonly IStepLibraryUi? _stepLibrary;

    /// <summary>Keeps this step, or several, for other guides. The parameter is the step it was asked from.</summary>
    public DelegateCommand<object> KeepStepsCommand { get; private set; } = null!;
    /// <summary>Puts kept steps in: after the step given as the parameter, or at the end.</summary>
    public DelegateCommand<object> StepLibraryCommand { get; private set; } = null!;

    private void MakeLibraryCommands()
    {
        KeepStepsCommand = new DelegateCommand<object>(p => Post(() => KeepSteps(p as StepViewModel)), _ => CanEdit && _recording.Session is { Steps.Count: > 0 });
        StepLibraryCommand = new DelegateCommand<object>(p => Post(() => UseStepLibrary(p as StepViewModel)), _ => CanEdit && _stepLibrary is not null);
    }

    private void RaiseLibraryCommands()
    {
        KeepStepsCommand?.RaiseCanExecuteChanged();
        StepLibraryCommand?.RaiseCanExecuteChanged();
    }

    private StepLibrary Library => new(_settings.Current.StepLibrary);

    /// <summary>Asks for a name and which steps, and keeps them in the library. True when they are kept.</summary>
    public bool KeepSteps(StepViewModel? step)
    {
        var session = _recording.Session;
        if (!CanEdit || session is not { Steps.Count: > 0 }) return false;
        int count = session.Steps.Count;
        var asked = new StepsToKeep(Suggested(step?.Step), step is not null ? step.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : count == 1 ? "1" : "1-" + count);
        while (true)
        {
            asked = _editUi.AskStepsToKeep(asked, count);
            if (asked is null) return false;
            var name = UntrustedText.SingleLine(asked.Name, 80) ?? "";
            if (name.Length == 0)
            {
                _messages.ShowError(T("Give the steps a name, so that you find them again."));
                continue;
            }
            if (!StepNumbers.TryParse(asked.Steps, count, out var numbers, out var problem))
            {
                _messages.ShowError(problem);
                continue;
            }
            var library = Library;
            bool there = File.Exists(library.FileOf(name));
            if (there && !_messages.AskYesNo(T($"The step library already has “{name}”.\n\nReplace it with these steps?"))) continue;
            try
            {
                var kept = library.Keep(session, numbers, name, s => _store.ResolveScreenshot(session.Id, s.ScreenshotFile), overwrite: there);
                _messages.ShowInformation(T($"“{kept.Name}” is in the step library ({kept.Size}).\n\nTo use it in a guide, choose More… under a step there, and then “Put in steps from the library”."));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _messages.ShowError(T("The steps could not be kept.\n\n") + ex.Message);
                return false;
            }
        }
    }

    /// <summary>A name to begin with: what the step works on, or nothing.</summary>
    private static string Suggested(RecordedStep? step) =>
        step is null || step.IsNote ? "" : UntrustedText.SingleLine(step.Heading ?? step.TargetName, 60) ?? "";

    /// <summary>Opens the library and puts the chosen steps into the guide, as one edit that Undo takes back. True when steps were put in.</summary>
    public bool UseStepLibrary(StepViewModel? after)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null || _stepLibrary is null) return false;
        using var library = new StepLibraryViewModel(Library, session, after?.Number, _files, _shell, _policy.StepLibrary is null ? MoveLibrary : null);
        if (!_stepLibrary.Show(library) || library.Ticked.Count == 0 || !ReferenceEquals(session, _recording.Session) || !CanEdit) return false;
        int position = library.Place.After + 1;
        try
        {
            if (_review.InsertSteps(session, position, library.Ticked, library.Picture) == 0) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError(T("The steps could not be put in.\n\n") + ex.Message);
            return false;
        }
        AfterEdit(session, position);
        return true;
    }

    /// <summary>Uses another folder for the library from now on; gives what went wrong, or null.</summary>
    private string? MoveLibrary(string? folder)
    {
        var problems = _settings.TryUpdate(_settings.Current with { StepLibrary = folder });
        return problems.Count == 0 ? null : string.Join(" ", problems);
    }
}
