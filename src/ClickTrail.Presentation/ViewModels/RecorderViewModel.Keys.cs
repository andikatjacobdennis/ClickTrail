using System.IO;
using System.Windows.Input;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The main window's commands by name, their keys as the user has them, and the palette that lists them.</summary>
public sealed partial class RecorderViewModel
{
    private IReadOnlyDictionary<string, ICommand> _actions = new Dictionary<string, ICommand>();
    private IReadOnlyDictionary<string, string>? _keysRead;

    /// <summary>The keys of the commands, for tooltips and menus: {Binding Keys[save]}.</summary>
    public KeyMap Keys { get; private set; } = new(KeyMap.Main, MainActions.All);

    /// <summary>Raised to put the cursor into the box that finds steps.</summary>
    public event EventHandler? FindRequested;
    public DelegateCommand FindStepsCommand { get; private set; } = null!;

    private void MakeActions()
    {
        FindStepsCommand = new DelegateCommand(() => FindRequested?.Invoke(this, EventArgs.Empty), () => State == Core.State.RecorderState.Review);
        _actions = new Dictionary<string, ICommand>(StringComparer.Ordinal)
        {
            ["start"] = StartCommand, ["pause"] = PauseCommand, ["resume"] = ResumeCommand, ["stop"] = StopCommand, ["comment"] = AddCommentCommand, ["shot"] = CaptureNowCommand,
            ["save"] = SaveCommand, ["copy"] = CopyGuideCommand, ["undo"] = UndoCommand, ["redo"] = RedoCommand, ["find"] = FindStepsCommand,
            ["saveVideo"] = SaveScreenVideoCommand, ["editVideo"] = EditScreenVideoCommand, ["saveTracks"] = SaveTracksCommand,
            ["statistics"] = StatisticsCommand, ["compare"] = CompareCommand, ["email"] = EmailCommand, ["privacy"] = CheckPrivacyCommand, ["identity"] = RemoveIdentityCommand,
            ["rewrite"] = RewriteStepsCommand, ["introduction"] = WriteIntroductionCommand, ["translate"] = TranslateGuideCommand, ["details"] = EditDetailsCommand, ["note"] = AddNoteCommand,
            ["insertSteps"] = StepLibraryCommand, ["keepSteps"] = KeepStepsCommand, ["openSaved"] = OpenSavedCommand, ["showSaved"] = ShowSavedInFolderCommand, ["newRecording"] = NewRecordingCommand,
            ["open"] = OpenProjectCommand, ["videos"] = VideoEditorCommand, ["several"] = SaveSeveralCommand, ["palette"] = PaletteCommand, ["settings"] = SettingsCommand, ["names"] = NamesCommand,
            ["shortcuts"] = ShortcutsCommand, ["help"] = HelpCommand, ["tour"] = TourCommand, ["about"] = AboutCommand, ["whatsNew"] = WhatsNewCommand, ["updates"] = CheckForUpdateCommand, ["diagnostics"] = DiagnosticsCommand,
        };
        foreach (var a in MainActions.All) if (!_actions.ContainsKey(a.Id)) throw new InvalidOperationException("No command for " + a.Id);
        ReadKeys();
        _settings.Changed += (_, _) => Post(ReadKeys);
    }

    private void ReadKeys()
    {
        var chosen = _settings.Current.Keys;
        if (_keysRead is not null && KeyMap.Same(_keysRead, chosen)) return;
        _keysRead = chosen;
        Keys = new KeyMap(KeyMap.Main, MainActions.All, chosen);
        RaisePropertyChanged(nameof(Keys));
        RaisePropertyChanged(nameof(PrimaryShortcut));
        RefreshTip();
    }

    /// <summary>Does what the keys mean. False when they mean nothing now, so that the window goes on with them.</summary>
    public bool Press(Key key, ModifierKeys held)
    {
        if (Keys.For(key, held) is not { } action || !_actions[action.Id].CanExecute(null)) return false;
        _actions[action.Id].Execute(null);
        return true;
    }

    /// <summary>Every command for the palette, which shows only those that can run now.</summary>
    public IReadOnlyList<PaletteEntry> PaletteEntries()
    {
        var list = MainActions.All.Where(a => a.Id != "palette").Select(a => new PaletteEntry(a.Group, a.Title,
            a.Id == "shot" && Keys[a.Id].Length == 0 && WorkingShortcuts is { } keys ? KeyText.Shown(keys.CaptureNow) : Keys[a.Id], _actions[a.Id])).ToList();
        foreach (var pack in ClickTrail.Export.Ai.PromptPacks.All)
            list.Add(new(T("Copy for AI"), pack.Title, "", CopyForAiCommand, pack));
        foreach (var path in RecentFiles)
            list.Add(new(T("Open recent"), Path.GetFileName(path), "", OpenRecentCommand, path));
        return list;
    }
}
