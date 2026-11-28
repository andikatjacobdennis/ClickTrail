using Prism.Commands;
using Prism.Mvvm;
using Prism.Services.Dialogs;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One keyboard shortcut as shown on the Keyboard shortcuts page.</summary>
public sealed record ShortcutInfo(string Area, string Action, string Keys);

/// <summary>Every keyboard shortcut ClickTrail understands, in one place (the page and the tooltips agree).</summary>
public static class ShortcutCatalog
{
    public static IReadOnlyList<ShortcutInfo> All { get; } = new[]
    {
        new ShortcutInfo("Recording", "Start recording", "Alt+A"),
        new ShortcutInfo("Recording", "Pause recording", "Alt+U"),
        new ShortcutInfo("Recording", "Resume recording", "Alt+S"),
        new ShortcutInfo("Recording", "Stop recording and review", "Alt+O"),
        new ShortcutInfo("Recording", "Highlight an area and add a comment", "Alt+C"),
        new ShortcutInfo("From any program", "Start or resume (global; keys can be changed in Settings)", "Ctrl+Alt+F9"),
        new ShortcutInfo("From any program", "Pause (global)", "Ctrl+Alt+F10"),
        new ShortcutInfo("From any program", "Stop and review (global)", "Ctrl+Alt+F11"),
        new ShortcutInfo("From any program", "Add a comment (global)", "Ctrl+Alt+F12"),
        new ShortcutInfo("From any program", "Add a step with a screenshot now (global)", "Ctrl+Alt+F8"),
        new ShortcutInfo("Review", "Save", "Ctrl+S"),
        new ShortcutInfo("Review", "Copy the whole guide", "Ctrl+Shift+C"),
        new ShortcutInfo("Anywhere", "Open a project or a recent file", "Ctrl+O"),
        new ShortcutInfo("Review", "Undo the last edit", "Ctrl+Z"),
        new ShortcutInfo("Review", "Redo", "Ctrl+Y or Ctrl+Shift+Z"),
        new ShortcutInfo("Review", "Find steps", "Ctrl+F"),
        new ShortcutInfo("Review", "Clear the search", "Esc (in the Find box)"),
        new ShortcutInfo("Screenshot viewer", "Previous / next step", "Left / Right"),
        new ShortcutInfo("Image editor", "Apply the changes", "Ctrl+Enter"),
        new ShortcutInfo("Image editor", "Remove the last mark", "Ctrl+Z"),
        new ShortcutInfo("Image editor", "Leave without changes", "Esc"),
        new ShortcutInfo("Anywhere", "Find any command by name", "Ctrl+K"),
        new ShortcutInfo("Anywhere", "Settings", "Ctrl+,"),
        new ShortcutInfo("Anywhere", "Keyboard shortcuts (this page)", "Ctrl+/"),
        new ShortcutInfo("Anywhere", "Help", "F1"),
    };
}

/// <summary>The Keyboard shortcuts page, opened from the toolbar, the Help menu, Settings or Ctrl+/.</summary>
public sealed class ShortcutsViewModel : BindableBase, IDialogAware
{
    public ShortcutsViewModel()
    {
        CloseCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.OK)));
    }

    public string Title => "Keyboard shortcuts";
    public event Action<IDialogResult>? RequestClose;
    public DelegateCommand CloseCommand { get; }

    /// <summary>Grouped for display: area heading, then its shortcuts.</summary>
    public IReadOnlyList<IGrouping<string, ShortcutInfo>> Groups { get; } =
        ShortcutCatalog.All.GroupBy(s => s.Area).ToList();

    public bool CanCloseDialog() => true;
    public void OnDialogClosed() { }
    public void OnDialogOpened(IDialogParameters parameters) { }
}
