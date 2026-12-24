using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One of the kept steps, to be ticked.</summary>
public sealed class KeptStepRow : BindableBase
{
    private readonly Func<int, byte[]?> _picture;
    private readonly Action _changed;
    private bool _use = true, _read;
    private ImageSource? _small;

    internal KeptStepRow(RecordedStep step, Func<int, byte[]?> picture, Action changed)
    {
        (Step, _picture, _changed) = (step, picture, changed);
        Text = step.IsNote ? T($"Note: {step.Description}") : step.Description;
        Note = step.IsNote || string.IsNullOrWhiteSpace(step.Comment) ? null : step.Comment;
    }

    internal RecordedStep Step { get; }
    public int Number => Step.Number;
    public string Text { get; }
    public string? Note { get; }
    public bool HasNote => Note is not null;
    public bool HasPicture => Step.HasScreenshot;

    public bool Use
    {
        get => _use;
        set { if (SetProperty(ref _use, value)) _changed(); }
    }

    /// <summary>A small picture of the step, read when it is first shown.</summary>
    public ImageSource? Small
    {
        get
        {
            if (_read) return _small;
            _read = true;
            if (HasPicture && _picture(Number) is { } png) _small = Shrink(png);
            return _small;
        }
    }

    private static ImageSource? Shrink(byte[] png)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = 280;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException or OverflowException or ArgumentException) { return null; }
    }
}

/// <summary>A place in the open guide where the steps can go.</summary>
/// <param name="After">The step they follow; 0 for the start.</param>
public sealed record StepPlace(int After, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The window of the step library: what is kept, the steps of the chosen one with a tick each, and where they go in the
/// open guide. Steps can also come from any other guide.
/// </summary>
public sealed class StepLibraryViewModel : BindableBase, IDisposable
{
    private readonly IFileDialogService _files;
    private readonly IShellService _shell;
    private readonly Func<string?, string?>? _move;
    private readonly List<KeptSteps> _others = new();
    private StepLibrary _library;
    private ProjectDocument? _open;
    private KeptSteps? _chosen;
    private StepPlace _place;
    private string _search = "", _status = "";
    private bool _filling;

    /// <param name="library">What is kept.</param>
    /// <param name="guide">The open guide; only read.</param>
    /// <param name="after">The step the kept ones follow at first; null for the end.</param>
    /// <param name="move">
    /// Uses another folder from now on (null: the usual one) and gives what went wrong, or null; null where the folder
    /// cannot be chosen.
    /// </param>
    public StepLibraryViewModel(StepLibrary library, RecordingSession guide, int? after, IFileDialogService files, IShellService shell, Func<string?, string?>? move = null)
    {
        (_library, _files, _shell, _move) = (library, files, shell, move);
        var places = new List<StepPlace> { new(0, guide.Steps.Count == 0 ? T("In the empty guide") : T("At the start")) };
        places.AddRange(guide.Steps.Select(s => new StepPlace(s.Number, T($"After step {s.Number}: {Short(s.IsNote ? T($"Note: {s.Description}") : s.Description)}"))));
        Places = places;
        _place = places[Math.Clamp(after ?? guide.Steps.Count, 0, guide.Steps.Count)];
        InsertCommand = new DelegateCommand(() => { Decided = true; DecidedNow?.Invoke(this, EventArgs.Empty); }, () => Ticked.Count > 0);
        OtherGuideCommand = new DelegateCommand(TakeFromGuide);
        ShowFolderCommand = new DelegateCommand(() => ShowFolder(), () => Chosen is not null || Directory.Exists(_library.Folder));
        OtherFolderCommand = new DelegateCommand(UseOtherFolder, () => _move is not null);
        UsualFolderCommand = new DelegateCommand(() => Move(null), () => _move is not null && !IsUsualFolder);
        Fill(null);
    }

    public IReadOnlyList<StepPlace> Places { get; }

    /// <summary>Where the steps go.</summary>
    public StepPlace Place { get => _place; set { if (value is not null) SetProperty(ref _place, value); } }

    public ObservableCollection<KeptSteps> Kept { get; } = new();
    public ObservableCollection<KeptStepRow> Steps { get; } = new();

    public string Folder => _library.Folder;
    public bool IsUsualFolder => string.Equals(Path.TrimEndingDirectorySeparator(Folder), Core.Storage.AppPaths.StepLibrary, StringComparison.OrdinalIgnoreCase);
    public bool CanChooseFolder => _move is not null;

    /// <summary>Shows only what has these words in its name or in its steps.</summary>
    public string Search
    {
        get => _search;
        set { if (SetProperty(ref _search, value ?? "")) Fill(Chosen?.File); }
    }

    /// <summary>The kept steps that are shown.</summary>
    public KeptSteps? Chosen
    {
        get => _chosen;
        set
        {
            if (_filling || !SetProperty(ref _chosen, value)) return;
            ShowChosen();
        }
    }

    public bool HasChosen => Chosen is not null;
    public bool IsEmpty => Kept.Count == 0;

    /// <summary>What to do when there is nothing to choose.</summary>
    public string EmptyText => Search.Trim().Length > 0 ? T("Nothing here has these words.")
        : T("Nothing is kept yet.\n\nIn a guide, choose More… and then “Keep in the step library” under a step. Or take steps from another guide with the button below.");

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Every step is ticked, none (false), or some (null).</summary>
    public bool? All
    {
        get => Steps.Count > 0 && Steps.All(s => s.Use) ? true : Steps.Any(s => s.Use) ? null : false;
        set { foreach (var s in Steps) s.Use = value == true; }
    }

    public DelegateCommand InsertCommand { get; }
    public DelegateCommand OtherGuideCommand { get; }
    public DelegateCommand ShowFolderCommand { get; }
    public DelegateCommand OtherFolderCommand { get; }
    public DelegateCommand UsualFolderCommand { get; }

    /// <summary>The words on the button: they say how many steps go in.</summary>
    public string InsertText => Ticked.Count switch { 0 => T("_Put in"), 1 => T("_Put in 1 step"), var n => T($"_Put in {n} steps") };

    /// <summary>True once the person chose to put the ticked steps in.</summary>
    public bool Decided { get; private set; }
    public event EventHandler? DecidedNow;

    /// <summary>The ticked steps, with the numbers they have where they are kept.</summary>
    public IReadOnlyList<RecordedStep> Ticked => Steps.Where(s => s.Use).Select(s => s.Step).ToList();

    /// <summary>The picture of one of them.</summary>
    public byte[]? Picture(int number)
    {
        try { return _open?.ReadScreenshot(number); }
        // Asked for in the background, while another one was chosen: no picture then.
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException) { return null; }
    }

    private void Fill(string? choose)
    {
        var kept = _library.List(out int unread);
        string words = Search.Trim();
        bool Has(KeptSteps k) => words.Length == 0 || WordSearch.Has(k.Name, words) || k.Texts.Any(t => WordSearch.Has(t, words));
        _filling = true;
        Kept.Clear();
        foreach (var k in _others.Concat(kept).Where(Has)) Kept.Add(k);
        _filling = false;
        var chosen = Kept.FirstOrDefault(k => k.File.Equals(choose, StringComparison.OrdinalIgnoreCase)) ?? Kept.FirstOrDefault();
        // The same steps stay as they are ticked.
        bool same = chosen is not null && _chosen is not null && chosen.File.Equals(_chosen.File, StringComparison.OrdinalIgnoreCase);
        _chosen = chosen;
        RaisePropertyChanged(nameof(Chosen));
        if (!same) ShowChosen();
        Status = unread == 0 ? "" : T(unread, "1 file in this folder could not be read and is not shown.", $"{unread} files in this folder could not be read and are not shown.");
        foreach (var name in new[] { nameof(IsEmpty), nameof(EmptyText), nameof(Folder), nameof(IsUsualFolder) }) RaisePropertyChanged(name);
        ShowFolderCommand.RaiseCanExecuteChanged();
        UsualFolderCommand.RaiseCanExecuteChanged();
    }

    private void ShowChosen()
    {
        _open?.Dispose();
        _open = null;
        Steps.Clear();
        if (_chosen is { } k)
        {
            try
            {
                _open = ProjectFile.Open(k.File);
                foreach (var s in _open.Session.Steps) Steps.Add(new KeptStepRow(s, Picture, TicksChanged));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Status = T($"“{k.Name}” cannot be read. {ex.Message}"); }
        }
        RaisePropertyChanged(nameof(HasChosen));
        TicksChanged();
    }

    private void TicksChanged()
    {
        RaisePropertyChanged(nameof(InsertText));
        RaisePropertyChanged(nameof(All));
        InsertCommand?.RaiseCanExecuteChanged();
    }

    private void TakeFromGuide()
    {
        if (_files.ShowOpenDialog(FileKinds.Of(T("ClickTrail project"), "*.ctrail")) is not { } path) return;
        if (StepLibrary.TryRead(path) is not { } k)
        {
            Status = T($"“{Path.GetFileName(path)}” cannot be read, or it has no steps.");
            return;
        }
        if (_library.List().All(x => !x.File.Equals(k.File, StringComparison.OrdinalIgnoreCase)) && _others.All(x => !x.File.Equals(k.File, StringComparison.OrdinalIgnoreCase))) _others.Insert(0, k);
        _search = "";
        RaisePropertyChanged(nameof(Search));
        Fill(k.File);
    }

    private void ShowFolder()
    {
        _shell.ShowInFolder(Chosen?.File ?? _library.Folder);
    }

    private void UseOtherFolder()
    {
        if (_files.ShowFolderDialog(T("Folder of the step library"), Directory.Exists(Folder) ? Folder : null) is { } folder) Move(folder);
    }

    private void Move(string? folder)
    {
        if (_move?.Invoke(folder) is { } problem)
        {
            Status = problem;
            return;
        }
        _library = new StepLibrary(folder);
        Fill(null);
    }

    private static string Short(string text)
    {
        var line = UntrustedText.SingleLine(text) ?? "";
        return line.Length <= 70 ? line : line[..69].TrimEnd() + "…";
    }

    public void Dispose()
    {
        _open?.Dispose();
        _open = null;
    }
}
