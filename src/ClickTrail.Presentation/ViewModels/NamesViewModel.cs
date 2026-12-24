using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The names of one program, as they are typed in the window.</summary>
public sealed class NamesRow : BindableBase
{
    private string _name = "", _programs = "", _shortcuts = "", _controls = "", _headings = "", _rows = "", _columns = "", _tables = "";
    private bool _noteIds, _cells;

    public NamesRow(NamingProfile from)
    {
        (_name, _programs, _noteIds, _cells) = (from.Name, string.Join(", ", from.Programs), from.NoteIds, from.Tables is not null);
        (_shortcuts, _controls) = (NamingProfile.Lines(from.Shortcuts), NamingProfile.Lines(from.Controls));
        if (from.Tables is { } t)
            (_headings, _rows, _columns, _tables) = (Pixels(t.Headings), Pixels(t.Rows), NamingProfile.Line(t.Columns), string.Join(", ", t.Controls));
    }

    private static string Pixels(int value) => value == 0 ? "" : value.ToString(CultureInfo.CurrentCulture);

    public string Name { get => _name; set { if (SetProperty(ref _name, value ?? "")) RaisePropertyChanged(nameof(Title)); } }
    /// <summary>What stands in the list.</summary>
    public string Title => Name.Trim().Length == 0 ? T("(no title)") : Name.Trim();
    public override string ToString() => Programs.Trim().Length == 0 ? Title : $"{Title}: {Programs.Trim()}";
    public string Programs { get => _programs; set => SetProperty(ref _programs, value ?? ""); }
    public string Shortcuts { get => _shortcuts; set => SetProperty(ref _shortcuts, value ?? ""); }
    public string Controls { get => _controls; set => SetProperty(ref _controls, value ?? ""); }
    public bool NoteIds { get => _noteIds; set => SetProperty(ref _noteIds, value); }
    public bool CellsByPlace { get => _cells; set => SetProperty(ref _cells, value); }
    public string Headings { get => _headings; set => SetProperty(ref _headings, value ?? ""); }
    public string RowHeight { get => _rows; set => SetProperty(ref _rows, value ?? ""); }
    public string Columns { get => _columns; set => SetProperty(ref _columns, value ?? ""); }
    public string Tables { get => _tables; set => SetProperty(ref _tables, value ?? ""); }

    /// <summary>The names as they are kept; null with what is wrong.</summary>
    public NamingProfile? Read(out string? problem)
    {
        var shortcuts = NamingProfile.FromLines(Shortcuts, out problem);
        if (problem is not null) return null;
        var controls = NamingProfile.FromLines(Controls, out problem);
        if (problem is not null) return null;
        TableNaming? tables = null;
        if (CellsByPlace)
        {
            var columns = NamingProfile.ColumnsFrom(Columns, out problem);
            if (problem is not null) return null;
            if (!Whole(Headings, out int headings) || !Whole(RowHeight, out int rows))
            {
                problem = T("Write the heights in a table as whole numbers of pixels, or leave them empty.");
                return null;
            }
            tables = new TableNaming { Headings = headings, Rows = rows, Columns = columns, Controls = Tables.Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) };
        }
        var made = new NamingProfile { Name = Name.Trim(), Programs = ProgramNames.ParseList(Programs), Shortcuts = shortcuts, Controls = controls, NoteIds = NoteIds, Tables = tables };
        problem = made.Validate().FirstOrDefault();
        return problem is null ? made : null;

        static bool Whole(string text, out int value) => int.TryParse(string.IsNullOrWhiteSpace(text) ? "0" : text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out value);
    }
}

/// <summary>
/// The window with the names of programs: what their shortcuts do, what their controls are called, and whether the cells
/// of their tables are named by their place.
/// </summary>
public sealed class NamesViewModel : BindableBase
{
    public static string FileFilter => FileKinds.Of((T("Names for programs"), "*.names.json"), (T("All files"), "*.*"));

    private readonly NamingProfiles _kept;
    private readonly IFileDialogService _files;
    private readonly RecordingSession? _guide;
    private NamesRow? _chosen;
    private string _status = "";
    private bool _useInGuide = true;

    /// <param name="guide">The open guide, which can be given the names too; only read here.</param>
    public NamesViewModel(NamingProfiles kept, IFileDialogService files, RecordingSession? guide = null)
    {
        (_kept, _files, _guide) = (kept, files, guide);
        var all = kept.All(out int unread);
        foreach (var profile in all) Rows.Add(new NamesRow(profile));
        if (unread > 0) _status = T(unread, "One file with names could not be read. It stays as it is.", $"{unread} files with names could not be read. They stay as they are.");
        AddCommand = new DelegateCommand(Add);
        RemoveCommand = new DelegateCommand(Remove, () => Chosen is not null);
        TakeCommand = new DelegateCommand(Take);
        GiveCommand = new DelegateCommand(Give, () => Chosen is not null);
        SaveCommand = new DelegateCommand(Save);
        Chosen = Rows.FirstOrDefault(r => InGuide(r)) ?? Rows.FirstOrDefault();
    }

    public ObservableCollection<NamesRow> Rows { get; } = new();

    public NamesRow? Chosen
    {
        get => _chosen;
        set
        {
            if (!SetProperty(ref _chosen, value)) return;
            RaisePropertyChanged(nameof(HasChosen));
            RemoveCommand.RaiseCanExecuteChanged();
            GiveCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasChosen => Chosen is not null;
    public bool IsEmpty => Rows.Count == 0;
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public bool HasGuide => _guide is not null;
    /// <summary>Give the steps of the open guide the names as well.</summary>
    public bool UseInGuide { get => _useInGuide; set => SetProperty(ref _useInGuide, value); }

    public DelegateCommand AddCommand { get; }
    public DelegateCommand RemoveCommand { get; }
    public DelegateCommand TakeCommand { get; }
    public DelegateCommand GiveCommand { get; }
    public DelegateCommand SaveCommand { get; }

    /// <summary>True once everything is kept.</summary>
    public bool Decided { get; private set; }
    public event EventHandler? DecidedNow;

    private bool InGuide(NamesRow row) => _guide?.Steps.Any(s => ProgramNames.Contains(ProgramNames.ParseList(row.Programs), s.ProcessName)) == true;

    private void Show(NamesRow row)
    {
        Rows.Add(row);
        RaisePropertyChanged(nameof(IsEmpty));
        Chosen = row;
    }

    /// <summary>New names, for the program that the open guide shows most and that has none yet.</summary>
    private void Add()
    {
        var most = _guide?.Steps.Where(s => !string.IsNullOrWhiteSpace(s.ProcessName) && !Rows.Any(r => ProgramNames.Contains(ProgramNames.ParseList(r.Programs), s.ProcessName)))
            .GroupBy(s => ProgramNames.Normalize(s.ProcessName)).OrderByDescending(g => g.Count()).FirstOrDefault();
        Show(new NamesRow(new NamingProfile { Name = most?.Select(s => s.ApplicationName).FirstOrDefault(n => n is { Length: <= 60 }) ?? "", Programs = most is null ? Array.Empty<string>() : new[] { most.Key } }));
        Status = "";
    }

    private void Remove()
    {
        if (Chosen is not { } row) return;
        int at = Rows.IndexOf(row);
        Rows.Remove(row);
        Chosen = Rows.Count == 0 ? null : Rows[Math.Min(at, Rows.Count - 1)];
        RaisePropertyChanged(nameof(IsEmpty));
        Status = T($"“{row.Title}” goes when you select OK. Cancel keeps it.");
    }

    private void Take()
    {
        if (_files.ShowOpenDialog(FileFilter) is not { } path) return;
        try
        {
            Show(new NamesRow(NamingProfiles.Read(path)));
            Status = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Status = ex.Message; }
    }

    private void Give()
    {
        if (Chosen is not { } row) return;
        if (row.Read(out var problem) is not { } profile)
        {
            Status = problem ?? "";
            return;
        }
        if (_files.ShowSaveFileDialog(FileFilter, Export.ExportNaming.SafeName(profile.Name) + NamingProfile.FileEnding) is not { } path) return;
        try
        {
            NamingProfiles.Write(profile, path);
            Status = T($"“{profile.Name}” is in {Path.GetFileName(path)}. Others can take it from there with the button “From a file”.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = T("The names could not be written. ") + ex.Message; }
    }

    private void Save()
    {
        var all = new List<NamingProfile>();
        foreach (var row in Rows)
        {
            if (row.Read(out var problem) is { } profile) { all.Add(profile); continue; }
            Chosen = row;
            Status = problem ?? "";
            return;
        }
        try { _kept.Replace(all); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = T("The names could not be kept. ") + ex.Message;
            return;
        }
        Decided = true;
        DecidedNow?.Invoke(this, EventArgs.Empty);
    }
}
