using System.IO;
using System.Windows.Media;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The settings of how saved documents look: a template, and what was changed in it.</summary>
public sealed partial class SettingsViewModel
{
    public static string LookFilter => FileKinds.Of(T("Document template"), "*.look.json");

    /// <summary>Where the user's own templates are kept, beside those for videos.</summary>
    internal string LookFolder { get; init; } = VideoTemplates.DefaultFolder;

    private DocumentLook _look = DocumentLook.Plain;
    private IReadOnlyList<DocumentLook>? _looks;
    private string _lookAccent = "", _lookHeadings = "", _lookHeader = "", _lookFooter = "", _lookNote = "";
    private WikiMarkup _wiki;

    public IReadOnlyList<DocumentLook> Looks => _looks ??= DocumentLook.BuiltIn.Concat(DocumentLook.Own(LookFolder)).ToList();

    /// <summary>The template the choices began with. Choosing one brings its choices; a brand's colours stay.</summary>
    public DocumentLook? SelectedLook
    {
        get => Looks.FirstOrDefault(l => string.Equals(l.Name, _look.Name, StringComparison.CurrentCultureIgnoreCase));
        set { if (value is not null) LoadLook(value.WithColoursOf(BuildLook())); }
    }

    public sealed record LayoutOption(DocumentLayout Value, string Label);
    public static IReadOnlyList<LayoutOption> LayoutOptions => new[]
    {
        new LayoutOption(DocumentLayout.Steps, T("Picture under the words")),
        new LayoutOption(DocumentLayout.Side, T("Picture beside the words")),
        new LayoutOption(DocumentLayout.Checklist, T("Boxes to tick, small pictures")),
    };

    public sealed record LettersOption(DocumentLetters Value, string Label);
    public static IReadOnlyList<LettersOption> LettersOptions => new[] { new LettersOption(DocumentLetters.Sans, T("Plain")), new LettersOption(DocumentLetters.Serif, T("With serifs, as in books")) };

    public sealed record WikiOption(WikiMarkup Value, string Label);
    public static IReadOnlyList<WikiOption> WikiOptions => new[] { new WikiOption(WikiMarkup.Equals, T("== Heading ==")), new WikiOption(WikiMarkup.Numbered, T("h2. Heading")) };

    /// <summary>Dark enough for words on white paper as they are.</summary>
    public static IReadOnlyList<string> LookColours { get; } = new[] { "#003E92", "#0B6E4F", "#8A1538", "#5B2A86", "#A84300", "#1F2933" };

    public DocumentLayout LookLayout { get => _look.Layout; set => Change(_look with { Layout = value }); }
    public DocumentLetters LookLetters { get => _look.Letters; set => Change(_look with { Letters = value }); }
    public bool LookCover { get => _look.Cover; set => Change(_look with { Cover = value }); }
    public bool LookContents { get => _look.Contents; set => Change(_look with { Contents = value }); }
    public bool LookFacts { get => _look.Facts; set => Change(_look with { Facts = value }); }
    public bool LookDetails { get => _look.Details; set => Change(_look with { Details = value }); }
    public bool LookFrame { get => _look.Frame; set => Change(_look with { Frame = value }); }
    public string LookAccent { get => _lookAccent; set { if (SetProperty(ref _lookAccent, value ?? "")) { RaisePropertyChanged(nameof(LookAccentBrush)); Told(); } } }
    public string LookHeadings { get => _lookHeadings; set { if (SetProperty(ref _lookHeadings, value ?? "")) { RaisePropertyChanged(nameof(LookHeadingsBrush)); Told(); } } }
    public string LookHeader { get => _lookHeader; set { if (SetProperty(ref _lookHeader, value ?? "")) Told(); } }
    public string LookFooter { get => _lookFooter; set { if (SetProperty(ref _lookFooter, value ?? "")) Told(); } }
    public WikiMarkup WikiText { get => _wiki; set => SetProperty(ref _wiki, value); }

    public Brush LookAccentBrush => BrushOf(_lookAccent, "#003E92");
    public Brush LookHeadingsBrush => BrushOf(_lookHeadings, "#1A1A1A");

    /// <summary>Says when the choices are no longer those of the template, and what came of saving or adding one.</summary>
    public string LookNote { get => _lookNote; private set => SetProperty(ref _lookNote, value); }

    public DelegateCommand SaveLookCommand => _saveLook ??= new DelegateCommand(SaveLook);
    private DelegateCommand? _saveLook;
    public DelegateCommand AddLookCommand => _addLook ??= new DelegateCommand(AddLook);
    private DelegateCommand? _addLook;

    private static SolidColorBrush BrushOf(string colour, string usual) =>
        (Colour.Parse(string.IsNullOrWhiteSpace(colour) ? usual : colour) ?? Colour.Parse(usual)) is var (_, r, g, b) ? new SolidColorBrush(Color.FromRgb(r, g, b)) : Brushes.Black;

    private void Change(DocumentLook look)
    {
        _look = look;
        RaiseLook();
    }

    private void LoadLook(DocumentLook look)
    {
        _look = look;
        (_lookAccent, _lookHeadings, _lookHeader, _lookFooter) = (look.Accent ?? "", look.Headings ?? "", look.Header ?? "", look.Footer ?? "");
        RaiseLook();
    }

    private void RaiseLook()
    {
        foreach (var name in new[] { nameof(SelectedLook), nameof(LookLayout), nameof(LookLetters), nameof(LookCover), nameof(LookContents), nameof(LookFacts), nameof(LookDetails), nameof(LookFrame),
                     nameof(LookAccent), nameof(LookHeadings), nameof(LookHeader), nameof(LookFooter), nameof(LookAccentBrush), nameof(LookHeadingsBrush) })
            RaisePropertyChanged(name);
        Told();
    }

    private void Told() => LookNote = SelectedLook is { } from && BuildLook() != from.WithColoursOf(BuildLook())
        ? T($"Changed from \"{from.Title}\". Save it as a template of your own to use it again later.") : "";

    /// <summary>The choices on the page as they stand.</summary>
    private DocumentLook BuildLook() => _look with { Accent = Said(_lookAccent), Headings = Said(_lookHeadings), Header = Said(_lookHeader), Footer = Said(_lookFooter) };

    private static string? Said(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void SaveLook()
    {
        var look = BuildLook();
        if (look.Validate().FirstOrDefault() is { } wrong) { _messages.ShowError(wrong); return; }
        try
        {
            Directory.CreateDirectory(LookFolder);
            // A name of its own is suggested, so that a built-in template is not hidden by accident.
            var name = DocumentLook.BuiltIn.FirstOrDefault(l => l.Name == look.Name) is not { } ours ? look.Name
                : ours.Title == ours.Name ? T($"My {ours.Name.ToLowerInvariant()}") : T($"My {ours.Title}");
            var path = _files.ShowSaveFileDialog(LookFilter, Path.Combine(LookFolder, ExportNaming.SafeName(name) + DocumentLook.FileEnding));
            if (path is null) return;
            var file = Path.GetFileName(path);
            name = file.EndsWith(DocumentLook.FileEnding, StringComparison.OrdinalIgnoreCase) ? file[..^DocumentLook.FileEnding.Length] : Path.GetFileNameWithoutExtension(file);
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += DocumentLook.FileEnding;
            var kept = look with { Name = name.Length > 60 ? name[..60] : name };
            kept.Save(path);
            _looks = null;
            RaisePropertyChanged(nameof(Looks));
            LoadLook(kept);
            LookNote = T($"Saved the template \"{kept.Name}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _messages.ShowError(T("The template could not be saved.\n\n") + ex.Message);
        }
    }

    private void AddLook()
    {
        if (_files.ShowOpenDialog(LookFilter) is not { } path) return;
        try
        {
            var look = DocumentLook.Load(path);
            Directory.CreateDirectory(LookFolder);
            var target = Path.Combine(LookFolder, ExportNaming.SafeName(look.Name) + DocumentLook.FileEnding);
            if (File.Exists(target) && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)
                && !_messages.AskYesNo(T($"There is a template \"{look.Name}\" already. Do you want to replace it?"))) return;
            look.Save(target);
            _looks = null;
            RaisePropertyChanged(nameof(Looks));
            LoadLook(look.WithColoursOf(BuildLook()));
            LookNote = T($"Added the template \"{look.Name}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _messages.ShowError(T("The template could not be added.\n\n") + ex.Message);
        }
    }
}
