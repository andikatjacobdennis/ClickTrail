using System.IO;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Services.Dialogs;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Writing a guide's texts anew: as instructions, with an introduction, or in another language.</summary>
public sealed partial class RecorderViewModel
{
    private readonly IGuideTextUi? _guideTexts;
    private readonly TextHelpers? _helpers;

    public DelegateCommand RewriteStepsCommand { get; private set; } = null!;
    public DelegateCommand WriteIntroductionCommand { get; private set; } = null!;
    public DelegateCommand TranslateGuideCommand { get; private set; } = null!;

    /// <summary>False when the organisation has turned the text helper off.</summary>
    public bool TextHelperAllowed => _helpers is { Allowed: true };

    private void MakeGuideTextCommands()
    {
        RewriteStepsCommand = new DelegateCommand(() => Post(() => _ = WriteTextsAsync(GuideTextTask.Steps)), () => CanEdit && _guideTexts is not null && TextHelperAllowed);
        WriteIntroductionCommand = new DelegateCommand(() => Post(() => _ = WriteTextsAsync(GuideTextTask.Introduction)), () => CanEdit && _guideTexts is not null && TextHelperAllowed);
        TranslateGuideCommand = new DelegateCommand(() => Post(() => _ = WriteTextsAsync(GuideTextTask.Language)), () => CanEdit && _guideTexts is not null);
    }

    private void RaiseGuideTextCommands()
    {
        foreach (var c in new[] { RewriteStepsCommand, WriteIntroductionCommand, TranslateGuideCommand }) c?.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Opens the window where the texts are written, and puts in what the person chose there as one edit that Undo takes
    /// back. A guide in another language can also become a project of its own. True when something was used.
    /// </summary>
    public async Task<bool> WriteTextsAsync(GuideTextTask task)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null || _guideTexts is null) return false;
        if (task != GuideTextTask.Language && !HelperIsOn()) return false;
        // The window works on a copy: the guide itself changes only here, at the end.
        var copy = session.Copy();
        using var texts = task switch
        {
            GuideTextTask.Steps => GuideTextViewModel.ForSteps(copy, _helpers!),
            GuideTextTask.Introduction => GuideTextViewModel.ForIntroduction(copy, _helpers!),
            _ => GuideTextViewModel.ForLanguage(session.Language, (to, before) => GuideTexts.Collect(copy, to, before), _helpers, _files, T("_Put into this guide"), T("Save as a _guide of its own...")),
        };
        var use = _guideTexts.Show(texts);
        if (use == GuideTextUse.None || !ReferenceEquals(session, _recording.Session) || !CanEdit) return false;
        switch (task)
        {
            case GuideTextTask.Steps:
                if (_review.RewriteSteps(session, texts.Steps) == 0) return false;
                AfterEdit(session, texts.Steps[0].Number);
                return true;
            case GuideTextTask.Introduction:
                if (!_review.EditDetails(session, texts.NewTitle ?? session.Title, session.Author, texts.NewIntroduction ?? session.Summary)) return false;
                AfterEdit(session, null);
                return true;
        }
        var made = GuideTexts.Translate(session, texts.Words!);
        if (use == GuideTextUse.Copy) return await SaveTranslatedAsync(made, texts.Words!.To);
        if (!_review.PutIntoLanguage(session, made.Session)) return false;
        AfterEdit(session, null);
        return true;
    }

    /// <summary>Whether the text helper is on; when it is not, offers to turn it on.</summary>
    private bool HelperIsOn()
    {
        if (_helpers is { On: true }) return true;
        if (_helpers is not { Allowed: true }) return false;
        if (!_messages.AskYesNo(T("The text helper is off. It is a language model that you choose: one on this computer, or one at an address you have a key for.\n\nOpen Settings to turn it on?"))) return false;
        ShowSettings(SettingsViewModel.TextHelperPage);
        return _helpers.On;
    }

    private static string ProjectFilter => FileKinds.Of(T("ClickTrail project"), "*.ctrail");

    private async Task<bool> SaveTranslatedAsync(TranslatedGuide made, string language)
    {
        string name = string.Concat(made.Session.DisplayTitle.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        if (_files.ShowSaveFileDialog(ProjectFilter, $"{(name.Length is 0 or > 80 ? T("Guide") : name)}.{language}{ProjectFile.Extension}") is not { } path) return false;
        SetBusy(true);
        try
        {
            var result = await _exporter.ExportAsync(new ExportRequest(made.Session, path, ExportFormat.Project, OverwriteConfirmed: true));
            _recent?.Add(result.OutputPath);
            _messages.ShowInformation(T($"The guide in {LanguageCodes.NativeName(language)} is saved as {Path.GetFileName(result.OutputPath)}. Open it to look through it and to save it in any format.")
                + (made.Left.Count == 0 ? "" : T(made.Left.Count, $"\n\n{made.Left.Count} text is not translated and stayed as before.", $"\n\n{made.Left.Count} texts are not translated and stayed as before.")));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExportException or ArgumentException)
        {
            _messages.ShowError(T("The guide could not be saved.\n\n") + ex.Message);
            return false;
        }
        finally { SetBusy(false); }
    }

    private void ShowSettings(int page) => _dialogs.ShowDialog(DialogNames.Settings, new DialogParameters { { "page", page } }, _ => { });
}
