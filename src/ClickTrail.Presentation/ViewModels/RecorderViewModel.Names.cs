using System.IO;
using ClickTrail.Core.State;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Names for the shortcuts and controls of programs: the window, and the names in the open guide.</summary>
public sealed partial class RecorderViewModel
{
    private readonly NamingProfiles _names;
    private readonly INamesUi? _namesUi;

    /// <summary>Opens the names for programs.</summary>
    public DelegateCommand NamesCommand { get; private set; } = null!;

    private void MakeNamesCommand() =>
        NamesCommand = new DelegateCommand(() => Post(() => EditNames()), () => _namesUi is not null && !_busy && State is RecorderState.Idle or RecorderState.Review);

    /// <summary>Shows the names for programs and gives them to the open guide when that is asked for. True when the names were kept.</summary>
    public bool EditNames()
    {
        if (_namesUi is null) return false;
        var session = CanEdit ? _recording.Session : null;
        var names = new NamesViewModel(_names, _files, session is { Steps.Count: > 0 } ? session : null);
        if (!_namesUi.Show(names)) return false;
        if (session is null || !names.HasGuide || !names.UseInGuide || !ReferenceEquals(session, _recording.Session) || !CanEdit) return true;
        try
        {
            int changed = _review.NameSteps(session, new StepNaming(_names.All(out _)), _settings.Current.Recording?.NameShortcuts != false);
            if (changed > 0) AfterEdit(session, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _messages.ShowError(T("The names are kept, but the open guide could not be changed.\n\n") + ex.Message); }
        return true;
    }
}
