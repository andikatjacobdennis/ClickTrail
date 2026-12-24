using System.Collections.ObjectModel;
using System.IO;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using Prism.Commands;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The guide that is open for review, as another window can take it along.</summary>
public interface IOpenGuide
{
    /// <summary>What the guide is called; null when none is open.</summary>
    string? OpenGuideName { get; }
    /// <summary>Its private places were looked at.</summary>
    bool OpenGuideLooked { get; }
    /// <summary>Saves the guide as it is now as a project; false when that did not work (the person was told).</summary>
    Task<bool> CopyOpenGuideAsync(string path);
}

/// <summary>A guide to be saved: a file, or the one that is open (without a file).</summary>
public sealed record GuideToSave(string Name, string? Path)
{
    public bool IsOpen => Path is null;
    public string Where => Path is null ? T("The guide that is open now") : System.IO.Path.GetDirectoryName(Path) ?? "";
    /// <summary>What a screen reader says.</summary>
    public override string ToString() => $"{Name}, {Where}";
}

/// <summary>A kind of file guides can be saved as, with its tick.</summary>
public sealed class FormToSave : BindableBase
{
    private bool _isChosen;
    public FormToSave(ExportFormat format, bool isAllowed) => (Format, IsAllowed) = (format, isAllowed);
    public ExportFormat Format { get; }
    public string Label => ExportFormats.Label(Format);
    public bool IsAllowed { get; }
    public string Tip => IsAllowed ? T($"Ends with {ExportFormats.Extension(Format)}.") : T("Your organisation does not allow this kind of file.");
    public bool IsChosen { get => _isChosen; set => SetProperty(ref _isChosen, value && IsAllowed); }
}

/// <summary>
/// Saves many guides in many forms, one file after another, while the person works on. What is on the list stays there
/// when the window closes, and when ClickTrail does.
/// </summary>
public sealed class SaveSeveralViewModel : BindableBase, IDisposable
{
    /// <summary>In the order they are shown: documents, web and text, sound and video.</summary>
    private static readonly ExportFormat[] Order =
    {
        ExportFormat.Docx, ExportFormat.Pdf, ExportFormat.Html, ExportFormat.HtmlZip, ExportFormat.MhtmlZip, ExportFormat.Markdown, ExportFormat.MarkdownZip, ExportFormat.Wiki,
        ExportFormat.Text, ExportFormat.Json, ExportFormat.Automation, ExportFormat.Project, ExportFormat.Mp4, ExportFormat.Gif, ExportFormat.M4a, ExportFormat.Wav,
    };

    private readonly BackgroundWork _work;
    private readonly IFileDialogService _files;
    private readonly IMessageService _messages;
    private readonly UiState? _state;
    private readonly IOpenGuide? _open;
    private string _folder = "", _problem = "";
    private GuideToSave? _selected;
    private bool _busy;

    public SaveSeveralViewModel(BackgroundWork work, IFileDialogService files, IMessageService messages, IShellService shell, OrganizationPolicy? policy = null, UiState? state = null, IOpenGuide? open = null)
    {
        (_work, _files, _messages, _state, _open) = (work, files, messages, state, open);
        policy ??= OrganizationPolicy.None;
        var ticked = (state?.Current.SeveralForms ?? "docx").Split(',');
        Forms = Order.Select(f => new FormToSave(f, policy.AllowsFormat(ExportFormats.Name(f))) { IsChosen = ticked.Contains(ExportFormats.Name(f), StringComparer.OrdinalIgnoreCase) }).ToList();
        foreach (var form in Forms) form.PropertyChanged += (_, _) => Count();
        _folder = policy.SaveFolder ?? state?.Current.SeveralFolder ?? Path.GetDirectoryName(state?.Current.LastSavePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Files = new RenderRows(work, shell);
        Guides.CollectionChanged += (_, _) => Count();
        AddCommand = new DelegateCommand(() => Add(_files.ShowOpenSeveral(Win32FileDialogService.OpenFilter)));
        AddOpenCommand = new DelegateCommand(AddOpen, () => _open?.OpenGuideName is not null && !Guides.Any(g => g.IsOpen));
        RemoveCommand = new DelegateCommand(() => { if (Selected is { } s) Guides.Remove(s); }, () => Selected is not null);
        BrowseCommand = new DelegateCommand(() => Folder = _files.ShowFolderDialog(T("Save the files in this folder"), Directory.Exists(Folder) ? Folder : null) ?? Folder);
        SaveCommand = new DelegateCommand(() => _ = SaveAsync(), () => !_busy);
        Count();
        _work.Start(); // what is left from the last time
    }

    public void Dispose() => Files.Dispose();

    public ObservableCollection<GuideToSave> Guides { get; } = new();
    public IReadOnlyList<FormToSave> Forms { get; }
    /// <summary>What is being saved, with everything else that is made in the background.</summary>
    public RenderRows Files { get; }

    public DelegateCommand AddCommand { get; }
    public DelegateCommand AddOpenCommand { get; }
    public DelegateCommand RemoveCommand { get; }
    public DelegateCommand BrowseCommand { get; }
    public DelegateCommand SaveCommand { get; }

    public GuideToSave? Selected { get => _selected; set { if (SetProperty(ref _selected, value)) RemoveCommand.RaiseCanExecuteChanged(); } }
    public string Folder { get => _folder; set => SetProperty(ref _folder, value ?? ""); }
    /// <summary>Why nothing was saved, in a sentence; empty when all is well.</summary>
    public string Problem { get => _problem; private set => SetProperty(ref _problem, value); }
    public string SaveText { get; private set; } = "";
    public bool HasNoGuides => Guides.Count == 0;

    private void Count()
    {
        int forms = Forms.Count(f => f.IsChosen), files = Guides.Count * forms;
        SaveText = files switch { 0 => T("_Save"), 1 => T("_Save 1 file"), _ => T($"_Save {files} files") };
        Problem = "";
        foreach (var name in new[] { nameof(SaveText), nameof(HasNoGuides) }) RaisePropertyChanged(name);
        AddOpenCommand?.RaiseCanExecuteChanged();
    }

    /// <summary>The window came to the front: another guide may be open now.</summary>
    public void Look() => AddOpenCommand.RaiseCanExecuteChanged();

    private void AddOpen() { if (_open?.OpenGuideName is { } name) Guides.Add(new GuideToSave(name, null)); }

    /// <summary>Adds guides by their files; a folder adds the guides that lie in it.</summary>
    public void Add(IEnumerable<string> paths)
    {
        var not = new List<string>();
        foreach (var path in paths)
        {
            var files = Directory.Exists(path) ? Directory.EnumerateFiles(path, "*.ctrail").Order(StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string> { path };
            if (files.Count == 0) not.Add(Path.GetFileName(path));
            foreach (var file in files.Select(Path.GetFullPath))
            {
                if (!GuideSaver.IsGuide(file) || !File.Exists(file)) not.Add(Path.GetFileName(file));
                else if (!Guides.Any(g => string.Equals(g.Path, file, StringComparison.OrdinalIgnoreCase))) Guides.Add(new GuideToSave(Path.GetFileNameWithoutExtension(file), file));
            }
        }
        if (not.Count > 0) Problem = T(not.Count, $"Not added, because it is no guide: {string.Join(", ", not.Take(5))}{(not.Count > 5 ? "…" : "")}.", $"Not added, because they are no guide: {string.Join(", ", not.Take(5))}{(not.Count > 5 ? "…" : "")}.");
    }

    /// <summary>Puts every guide in every ticked form on the list. False when nothing was put there.</summary>
    public async Task<bool> SaveAsync()
    {
        var forms = Forms.Where(f => f.IsChosen).Select(f => f.Format).ToList();
        var folder = Folder.Trim().Trim('"');
        Problem = Guides.Count == 0 ? T("Add a guide first.") : forms.Count == 0 ? T("Tick at least one kind of file.") : !Path.IsPathFullyQualified(folder) ? T("Choose the folder for the files.") : "";
        if (Problem.Length > 0) return false;
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { Problem = T("The folder cannot be used: ") + ex.Message; return false; }

        // Named by its place, so that the orders can be put back to their guides.
        var guides = Guides.ToList();
        var named = guides.Select((g, i) => (i.ToString(System.Globalization.CultureInfo.InvariantCulture), g.Name)).ToList();
        var listed = _work.Queue.Jobs.Where(j => !j.IsOver).Select(j => j.Output).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orders = GuideSaver.Plan(named, forms, folder);
        var there = orders.Where(o => !RecordingExporter.MakesFolder(o.Format) && File.Exists(o.Output)).Select(o => Path.GetFileName(o.Output)).ToList();
        bool replace = true;
        if (there.Count > 0)
        {
            string names = string.Join(", ", there.Take(4)) + (there.Count > 4 ? T($" and {there.Count - 4} more") : "");
            var answer = _messages.AskYesNoCancel(T(there.Count, $"The folder has a file with the same name already: {names}.\n\nDo you want to replace it? With No, the new file gets another name.", $"The folder has files with the same name already: {names}.\n\nDo you want to replace them? With No, the new files get other names."));
            if (answer == PromptResult.Cancel) return false;
            replace = answer == PromptResult.Yes;
        }
        if (!replace || orders.Any(o => listed.Contains(o.Output))) orders = GuideSaver.Plan(named, forms, folder, path => listed.Contains(path) || !replace && File.Exists(path));

        (_busy, string? copy) = (true, null);
        SaveCommand.RaiseCanExecuteChanged();
        try
        {
            bool looked = _open?.OpenGuideLooked == true;
            if (guides.Any(g => g.IsOpen))
            {
                // As it is now: what is changed in the review afterwards is for the next time.
                copy = _work.NewCopy(".ctrail");
                if (_open is null || !await _open.CopyOpenGuideAsync(copy)) return false;
            }
            foreach (var order in orders)
            {
                var guide = guides[int.Parse(order.Guide, System.Globalization.CultureInfo.InvariantCulture)];
                _work.Queue.Add(guide.Path ?? Path.Combine(folder, ExportNaming.SafeName(guide.Name) + ".ctrail"), order.Output, null, guide.IsOpen ? copy : null, ExportFormats.Name(order.Format), guide.IsOpen && looked);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Problem = ex.Message; return false; }
        finally { _busy = false; SaveCommand.RaiseCanExecuteChanged(); }

        _state?.Update(s => s with { SeveralForms = string.Join(',', forms.Select(ExportFormats.Name)), SeveralFolder = folder });
        Guides.Clear();
        _work.Start();
        return true;
    }
}
