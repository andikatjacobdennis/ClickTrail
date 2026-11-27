using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using StepsRecorder.Core.Model;
using StepsRecorder.Export;

namespace StepsRecorder.Presentation.Services;

public enum PromptResult { Yes, No, Cancel }

/// <summary>Native message boxes (MessageBox renders with the system's own dialog chrome).</summary>
public interface IMessageService
{
    void ShowError(string message);
    void ShowInformation(string message);
    PromptResult AskYesNoCancel(string message);
    bool AskYesNo(string message);
}

public sealed class MessageBoxService : IMessageService
{
    public const string Caption = "Steps Recorder";

    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                                    ?? Application.Current?.MainWindow;

    public void ShowError(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Error);
    public void ShowInformation(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);

    public PromptResult AskYesNoCancel(string message) =>
        Show(message, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning) switch
        {
            MessageBoxResult.Yes => PromptResult.Yes,
            MessageBoxResult.No => PromptResult.No,
            _ => PromptResult.Cancel,
        };

    public bool AskYesNo(string message) => Show(message, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static MessageBoxResult Show(string text, MessageBoxButton buttons, MessageBoxImage icon)
    {
        var owner = Owner;
        return owner is null
            ? MessageBox.Show(text, Caption, buttons, icon)
            : MessageBox.Show(owner, text, Caption, buttons, icon);
    }
}

public sealed record SaveChoice(string Path, ExportFormat Format, bool OverwriteConfirmed);

public interface IFileDialogService
{
    /// <summary>Shows the Save dialog. Returns null when cancelled.</summary>
    SaveChoice? ShowSaveDialog(string defaultFileName, string? initialPath);
    /// <summary>Browse for the Settings output location.</summary>
    string? BrowseOutputLocation(string? current);
}

public sealed class Win32FileDialogService : IFileDialogService
{
    /// <summary>
    /// The reference Save dialog offers "ZIP File". Markdown export is added as additional file types,
    /// which is the only functional addition to the reference.
    /// </summary>
    public const string SaveFilter = "ZIP File (*.zip)|*.zip|Markdown with screenshots folder (*.md)|*.md|Markdown in ZIP File (*.zip)|*.zip";

    public SaveChoice? ShowSaveDialog(string defaultFileName, string? initialPath)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save As",
            Filter = SaveFilter,
            FilterIndex = 1,
            FileName = defaultFileName,
            AddExtension = true,
            OverwritePrompt = true,
            ValidateNames = true,
        };
        if (!string.IsNullOrEmpty(initialPath))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(initialPath);
            dialog.FileName = Path.GetFileNameWithoutExtension(initialPath);
            dialog.FilterIndex = initialPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }
        var owner = Application.Current?.MainWindow;
        if (dialog.ShowDialog(owner) != true) return null;

        var path = dialog.FileName;
        var format = FormatFor(path, dialog.FilterIndex);
        // OverwritePrompt has already asked the user when the chosen file exists.
        bool overwrite = format != ExportFormat.Markdown && File.Exists(path);
        return new SaveChoice(path, format, overwrite);
    }

    /// <summary>The typed extension wins over the selected filter, so "Notes.md" is always Markdown.</summary>
    internal static ExportFormat FormatFor(string path, int filterIndex)
    {
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return ExportFormat.Markdown;
        return filterIndex == 3 ? ExportFormat.MarkdownZip : ExportFormat.MhtmlZip;
    }

    public string? BrowseOutputLocation(string? current)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Output Location",
            Filter = SaveFilter,
            OverwritePrompt = false,
            FileName = string.IsNullOrEmpty(current) ? "Recording" : Path.GetFileNameWithoutExtension(current),
        };
        if (!string.IsNullOrEmpty(current)) dialog.InitialDirectory = Path.GetDirectoryName(current);
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }
}

public interface IShellService
{
    void OpenHelp();
}

public sealed class ShellService : IShellService
{
    /// <summary>Opens the local help page shipped with the application (no network access).</summary>
    public void OpenHelp()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Help", "StepsRecorderHelp.html");
        if (!File.Exists(path)) return;
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}

/// <summary>Result of the Add Comment interaction.</summary>
/// <param name="Anchor">Physical point used to choose the screenshot monitor when no region was highlighted.</param>
public sealed record CommentOutcome(string Text, PixelRect? Region, PixelPoint Anchor);

public interface ICommentUi
{
    /// <summary>Shows the highlight overlay and comment box. Returns null when cancelled.</summary>
    Task<CommentOutcome?> RunAsync();
}
