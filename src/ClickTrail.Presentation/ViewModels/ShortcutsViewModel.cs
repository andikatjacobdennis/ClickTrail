using ClickTrail.Core.Settings;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Services.Dialogs;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One keyboard shortcut as the user guide lists it.</summary>
public sealed record ShortcutInfo(string Area, string Action, string Keys);

/// <summary>Every keyboard shortcut ClickTrail understands, as it is until the user changes it. The user guide has the same list.</summary>
public static class ShortcutCatalog
{
    /// <summary>Keys of the windows with a screenshot, and of the box for finding steps: they stay as they are.</summary>
    internal static IReadOnlyList<ShortcutInfo> Others => new[]
    {
        new ShortcutInfo(T("Screenshot viewer"), T("Previous / next step"), T("Left / Right")),
        new ShortcutInfo(T("Image editor"), T("Apply the changes"), KeyText.Shown("Ctrl+Enter")),
        new ShortcutInfo(T("Image editor"), T("Remove the last mark"), KeyText.Shown("Ctrl+Z")),
        new ShortcutInfo(T("Image editor"), T("Leave without changes"), KeyText.Shown("Escape")),
        new ShortcutInfo(T("Review"), T("Clear the search (in the Find box)"), KeyText.Shown("Escape")),
    };

    public static IReadOnlyList<ShortcutInfo> All => MainActions.All.Where(a => a.Keys.Length > 0).Select(a => new ShortcutInfo(a.Group, a.Title.TrimEnd('.'), KeyText.Shown(a.Keys, here: false)))
        .Concat(new[]
        {
            new ShortcutInfo(T("From any program"), T("Start or resume"), KeyText.Shown(GlobalShortcuts.Defaults.StartOrResume)),
            new ShortcutInfo(T("From any program"), T("Pause"), KeyText.Shown(GlobalShortcuts.Defaults.Pause)),
            new ShortcutInfo(T("From any program"), T("Stop and review"), KeyText.Shown(GlobalShortcuts.Defaults.Stop)),
            new ShortcutInfo(T("From any program"), T("Add a comment"), KeyText.Shown(GlobalShortcuts.Defaults.Comment)),
            new ShortcutInfo(T("From any program"), T("Add a step with a screenshot"), KeyText.Shown(GlobalShortcuts.Defaults.CaptureNow)),
        })
        .Concat(Others).ToList();
}

/// <summary>The Keyboard shortcuts page, opened from the toolbar, the Help menu, Settings or its own keys.</summary>
public sealed class ShortcutsViewModel : BindableBase, IDialogAware
{
    public ShortcutsViewModel(ISettingsService settings, TakenKeys? taken = null)
    {
        Keys = new KeysViewModel(settings, KeyMap.Main, columns: 2, taken);
        CloseCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.OK)));
    }

    public string Title => T("Keyboard shortcuts");
    public event Action<IDialogResult>? RequestClose;
    public DelegateCommand CloseCommand { get; }
    public KeysViewModel Keys { get; }

    public bool CanCloseDialog() => true;
    public void OnDialogClosed() => Keys.Dispose();
    public void OnDialogOpened(IDialogParameters parameters) { }
}
