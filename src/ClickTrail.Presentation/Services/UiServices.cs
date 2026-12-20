using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using ClickTrail.Core.Model;
using ClickTrail.Export;

namespace ClickTrail.Presentation.Services;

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
    public const string Caption = "ClickTrail";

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
    /// <summary>Asks for a file to open (projects). Null when cancelled.</summary>
    string? ShowOpenDialog(string filter) => null;
    /// <summary>Asks where to save a file of one type (presets). Null when cancelled.</summary>
    string? ShowSaveFileDialog(string filter, string defaultFileName) => null;
    /// <summary>Browse for the Settings output location.</summary>
    string? BrowseOutputLocation(string? current);
}

public sealed class Win32FileDialogService : IFileDialogService
{
    /// <summary>Save types, in dialog order (FilterIndex is 1-based).</summary>
    public const string SaveFilter =
        "ZIP File with web archive (*.zip)|*.zip|" +
        "Markdown with screenshots folder (*.md)|*.md|" +
        "Markdown in ZIP File (*.zip)|*.zip|" +
        "DOCX document (*.docx)|*.docx|" +
        "PDF document (*.pdf)|*.pdf|" +
        "Web page, single file (*.html)|*.html|" +
        "Web page with screenshots folder in ZIP File (*.zip)|*.zip|" +
        "Plain text (*.txt)|*.txt|" +
        "ClickTrail project, to edit later (*.ctrail)|*.ctrail|" +
        "Steps as JSON for AI tools and scripts (*.json)|*.json|" +
        "Video made from the steps (*.mp4)|*.mp4|" +
        "Animated GIF made from the steps (*.gif)|*.gif|" +
        "Narration sound track (*.wav)|*.wav";

    /// <summary>Filter for opening saved projects.</summary>
    public const string OpenFilter = "ClickTrail project or older recording (*.ctrail;*.zip;*.mht)|*.ctrail;*.zip;*.mht|" +
        "ClickTrail project (*.ctrail)|*.ctrail|Recording from the old step recorder (*.zip;*.mht)|*.zip;*.mht";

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
            dialog.FilterIndex = FilterIndexFor(initialPath);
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
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".md" => ExportFormat.Markdown,
            ".docx" => ExportFormat.Docx,
            ".pdf" => ExportFormat.Pdf,
            ".html" or ".htm" => ExportFormat.Html,
            ".txt" => ExportFormat.Text,
            ".ctrail" => ExportFormat.Project,
            ".json" => ExportFormat.Json,
            ".mp4" => ExportFormat.Mp4,
            ".gif" => ExportFormat.Gif,
            ".wav" => ExportFormat.Wav,
            _ => filterIndex switch
            {
                3 => ExportFormat.MarkdownZip,
                7 => ExportFormat.HtmlZip,
                _ => ExportFormat.MhtmlZip,
            },
        };
    }

    internal static int FilterIndexFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" => 2,
        ".docx" => 4,
        ".pdf" => 5,
        ".html" or ".htm" => 6,
        ".txt" => 8,
        ".ctrail" => 9,
        ".json" => 10,
        ".mp4" => 11,
        ".gif" => 12,
        ".wav" => 13,
        _ => 1,
    };

    public string? ShowSaveFileDialog(string filter, string defaultFileName)
    {
        var dialog = new SaveFileDialog { Title = "Save As", Filter = filter, FileName = defaultFileName, AddExtension = true, OverwritePrompt = true };
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileName : null;
    }

    public string? ShowOpenDialog(string filter)
    {
        var dialog = new OpenFileDialog { Title = "Open", Filter = filter, CheckFileExists = true, Multiselect = false };
        var owner = Application.Current?.MainWindow;
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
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
    /// <summary>Opens the user guide. False when it could not be opened (missing, or no program opens web pages).</summary>
    bool OpenHelp();
    /// <summary>Opens a file with its default app.</summary>
    void OpenFile(string path) { }
    /// <summary>Opens a secure (https) web page in the browser. False when it could not be opened.</summary>
    bool OpenWebPage(string url) => false;
    /// <summary>Shows a file selected in the file manager.</summary>
    void ShowInFolder(string path) { }
    /// <summary>
    /// Opens a new message in the mail program with the file attached. Ends when the message is sent or closed; false when
    /// there is no mail program. Never blocks the window while the message is open.
    /// </summary>
    Task<bool> ComposeMailAsync(string subject, string body, string attachment) => Task.FromResult(false);
    /// <summary>Runs a program (after-save actions). False when it could not be started.</summary>
    bool Run(string program, string arguments) => false;
}

public sealed class ShellService : IShellService
{
    /// <summary>Opens the local help page shipped with the application (no network access).</summary>
    public bool OpenHelp()
    {
        var path = HelpPath;
        if (!File.Exists(path)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // no program opens web pages
        }
    }

    /// <summary>The user guide shipped next to the program.</summary>
    public static string HelpPath => Path.Combine(AppContext.BaseDirectory, "Help", "ClickTrailHelp.html");

    public bool OpenWebPage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // no web browser
        }
    }

    public void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { /* no app is associated with this file type */ }
    }

    public async Task<bool> ComposeMailAsync(string subject, string body, string attachment)
    {
        var result = await ClickTrail.Windows.MailHandoff.ComposeAsync(subject, body, attachment);
        if (result != ClickTrail.Windows.MailHandoff.Result.NoMailProgram) return true;
        // No mail program answers the simple mail interface: open a new message without the attachment and show the file.
        try
        {
            Process.Start(new ProcessStartInfo("mailto:?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body))
            { UseShellExecute = true })?.Dispose();
            ShowInFolder(attachment);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public bool Run(string program, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    public void ShowInFolder(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add("/select," + path);
        try { Process.Start(psi)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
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
