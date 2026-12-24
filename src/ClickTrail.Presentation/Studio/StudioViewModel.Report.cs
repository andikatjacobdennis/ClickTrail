using System.IO;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

/// <summary>A file to send to whoever helps with a video that does not come out right.</summary>
public sealed partial class StudioViewModel
{
    /// <summary>Saves the problem report of the video as it is now, also when it cannot be read, and shows where it is.</summary>
    private async Task ReportAsync()
    {
        if (_doc is not { } doc || _s.Files.ShowSaveFileDialog(FileKinds.Of(T("ZIP File"), "*.zip"), "ClickTrail problem report.zip") is not { } path) return;
        Say(T("Making the report. Every text of the video is changed into made-up words first..."));
        try
        {
            var (text, folder, facts) = (doc.Text, doc.Folder, _s.Facts());
            var said = await Task.Run(() => ProblemReport.Write(path, text, folder, _s.Studio, facts, _closing.Token));
            Say(T($"The problem report is saved as {Path.GetFileName(path)}."));
            _s.Messages.ShowInformation(said);
            _s.Shell.ShowInFolder(path);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (Usual(ex))
        {
            Say(ex.Message, true);
            _s.Messages.ShowError(T("The problem report could not be saved.\n\n") + ex.Message);
        }
    }
}
