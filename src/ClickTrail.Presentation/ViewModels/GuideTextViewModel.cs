using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>What the texts are written for.</summary>
public enum GuideTextTask { Steps, Introduction, Language }

/// <summary>What the person decided: nothing, to use the texts where they are, or to make a copy with them.</summary>
public enum GuideTextUse { None, Here, Copy }

/// <summary>A language to choose: its code, and its name in English and in itself.</summary>
public sealed record LanguageChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One text, before and after. What stands after it can be changed by hand before it is used.</summary>
public sealed class GuideTextRow : BindableBase
{
    private string _after = "";
    private bool _use;

    public required string Where { get; init; }
    public required string Before { get; init; }
    /// <summary>What to know about it, for the one who writes it.</summary>
    public string? Note { get; init; }
    public bool HasTick { get; init; } = true;
    internal int Step { get; init; }
    internal WordsEntry? Entry { get; init; }

    public string After
    {
        get => _after;
        set
        {
            if (!SetProperty(ref _after, value ?? "")) return;
            if (Entry is not null) Entry.Translation = _after;
            Use = _after.Trim().Length > 0;
        }
    }

    /// <summary>Whether it is used; an empty text never is.</summary>
    public bool Use { get => _use; set => SetProperty(ref _use, value && _after.Trim().Length > 0); }
}

/// <summary>
/// The window where texts are written anew: a guide's steps, its introduction, or everything a guide or a video says in
/// another language. The text helper writes when it is asked, the person too, and nothing is used before it was seen.
/// </summary>
public sealed class GuideTextViewModel : BindableBase, IDisposable
{
    private readonly TextHelpers? _helpers;
    private readonly IFileDialogService? _files;
    private readonly RecordingSession? _session;
    private readonly Func<string, WordsFile?, WordsFile>? _collect;
    private readonly Dictionary<string, WordsFile> _byLanguage = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _asking;
    private string _status = "";
    private bool _alsoMine, _failed;
    private LanguageChoice? _language;

    private GuideTextViewModel(GuideTextTask task, TextHelpers? helpers)
    {
        (Task, _helpers) = (task, helpers);
        AskCommand = new DelegateCommand(() => _ = AskAsync(), () => CanAsk && !IsAsking && (Task != GuideTextTask.Language || Open > 0));
        StopCommand = new DelegateCommand(() => _asking?.Cancel(), () => IsAsking);
        UseHereCommand = new DelegateCommand(() => Decide(GuideTextUse.Here), () => !IsAsking && Rows.Any(r => r.Use));
        UseCopyCommand = new DelegateCommand(() => Decide(GuideTextUse.Copy), () => !IsAsking && Rows.Any(r => r.Use));
        SaveWordsCommand = new DelegateCommand(SaveWords, () => !IsAsking && Words is not null);
        ReadWordsCommand = new DelegateCommand(ReadWords, () => !IsAsking && _collect is not null);
    }

    /// <summary>For the steps of a guide, as instructions. The session is only read.</summary>
    public static GuideTextViewModel ForSteps(RecordingSession session, TextHelpers helpers) => new(GuideTextTask.Steps, helpers) { Session = session };

    /// <summary>For a title and an introduction.</summary>
    public static GuideTextViewModel ForIntroduction(RecordingSession session, TextHelpers helpers) => new(GuideTextTask.Introduction, helpers) { Session = session };

    /// <summary>For everything a guide or a video says, in another language.</summary>
    /// <param name="own">The language it is in; not offered.</param>
    /// <param name="collect">Gathers the words for a language; translations of an earlier file are kept.</param>
    /// <param name="here">The button that puts them into the open one; null when only a copy can be made.</param>
    /// <param name="copy">The button that makes a second one with them.</param>
    /// <param name="hereTip">More about the first button.</param>
    /// <param name="copyTip">More about the second one.</param>
    public static GuideTextViewModel ForLanguage(string? own, Func<string, WordsFile?, WordsFile> collect, TextHelpers? helpers, IFileDialogService files, string? here, string copy, string? hereTip = null, string? copyTip = null)
    {
        var made = new GuideTextViewModel(GuideTextTask.Language, helpers) { Collect = collect, Files = files, Languages = Choices(own ?? "en"), UseHereText = here, UseCopyText = copy };
        (made.UseHereTip, made.UseCopyTip) = (hereTip ?? made.UseHereTip, copyTip ?? made.UseCopyTip);
        return made;
    }

    private RecordingSession Session { init => _session = value; }
    private Func<string, WordsFile?, WordsFile> Collect { init => _collect = value; }
    private IFileDialogService Files { init => _files = value; }

    public GuideTextTask Task { get; }
    public bool IsSteps => Task == GuideTextTask.Steps;
    public bool IsLanguage => Task == GuideTextTask.Language;

    public string Title => Task switch
    {
        GuideTextTask.Steps => T("Write the steps as instructions"),
        GuideTextTask.Introduction => T("Write a title and an introduction"),
        _ => T("In another language"),
    } + " - ClickTrail";

    /// <summary>What this does and where the texts go, before anything is sent.</summary>
    public string About => (Task switch
    {
        GuideTextTask.Steps => T("Each step becomes one clear sentence that says what to do. Your notes and comments stay as they are. Untick what you do not want, or change it here."),
        GuideTextTask.Introduction => T("A short title, and two or three sentences that say what the guide is for. Change them here as you like."),
        _ => T("Choose a language, then write each text in it. A text that you leave empty stays as it is.")
            + (CanAsk ? "" : T(" The text helper can do it for you: turn it on in Settings, under Text helper.")),
    }) + (CanAsk ? " " + _helpers!.Where : "");

    public string AskText => Task switch { GuideTextTask.Language => T("_Fill in the rest"), _ => T("_Write") };
    public string AskTip => Task == GuideTextTask.Language ? T("The text helper writes every text that is still empty. What you wrote stays.") : T("The text helper writes the texts. Nothing in your guide changes before you say so.");

    /// <summary>The words on the button that uses the texts in the open guide or video; null for none.</summary>
    public string? UseHereText { get; private init; } = T("_Use the ticked texts");
    public bool HasUseHere => UseHereText is not null;
    public string UseHereTip { get; private set; } = T("Put them into the open guide. Undo (Ctrl+Z) brings the old texts back.");
    public string? UseCopyText { get; private init; }
    public bool HasUseCopy => UseCopyText is not null;
    public string UseCopyTip { get; private set; } = T("Make a second guide with these texts. The open guide stays as it is.");

    public ObservableCollection<GuideTextRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    /// <summary>Also the steps whose text the person wrote.</summary>
    public bool AlsoMine { get => _alsoMine; set => SetProperty(ref _alsoMine, value); }

    public bool CanAsk => _helpers is { On: true };
    public bool IsAsking => _asking is not null;
    public bool IsIdle => !IsAsking;
    /// <summary>How far it is, or what went wrong.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool HasFailed { get => _failed; private set => SetProperty(ref _failed, value); }

    public DelegateCommand AskCommand { get; }
    public DelegateCommand StopCommand { get; }
    public DelegateCommand UseHereCommand { get; }
    public DelegateCommand UseCopyCommand { get; }
    public DelegateCommand SaveWordsCommand { get; }
    public DelegateCommand ReadWordsCommand { get; }

    public GuideTextUse Decision { get; private set; }
    /// <summary>The window can close: the person decided.</summary>
    public event EventHandler? Decided;

    private void Decide(GuideTextUse use) { Decision = use; Decided?.Invoke(this, EventArgs.Empty); }

    /// <summary>The steps to put in, with the text each had when it was written anew.</summary>
    public IReadOnlyList<(int Number, string Text)> Steps => Rows.Where(r => r is { Use: true, Step: > 0 }).Select(r => (r.Step, r.After.Trim())).ToList();
    public string? NewTitle => Rows.FirstOrDefault(r => r.Use && r.Where == TitleRow)?.After.Trim();
    public string? NewIntroduction => Rows.FirstOrDefault(r => r.Use && r.Where == IntroductionRow)?.After.Trim();
    private static string TitleRow => T("Title");
    private static string IntroductionRow => T("Introduction");

    /// <summary>The words with their translations.</summary>
    public WordsFile? Words => _language is { } l ? _byLanguage.GetValueOrDefault(l.Code) : null;

    // ------------------------------------------------------------------ languages

    public IReadOnlyList<LanguageChoice> Languages { get; private init; } = Array.Empty<LanguageChoice>();

    /// <summary>The languages this computer knows by a short code, and the ones that are written in two ways.</summary>
    internal static IReadOnlyList<LanguageChoice> Choices(string own) =>
        CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.Name.Length == 2 && c.Name != "zh" && LanguageCodes.Culture(c.Name) is not null)
            .Concat(new[] { "zh-Hans", "zh-Hant", "pt-BR" }.Select(CultureInfo.GetCultureInfo)).Where(c => !LanguageCodes.Same(c.Name, own))
            .Select(c => (c.Name, c.EnglishName, c.NativeName)).Where(c => c.EnglishName.Length > 0 && !c.EnglishName.StartsWith("Unknown", StringComparison.Ordinal))
            .Select(c => new LanguageChoice(c.Name, c.EnglishName.Equals(c.NativeName, StringComparison.OrdinalIgnoreCase) ? c.EnglishName : $"{c.EnglishName} - {c.NativeName}"))
            .DistinctBy(c => c.Name).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public LanguageChoice? Language
    {
        get => _language;
        set
        {
            if (IsAsking || !SetProperty(ref _language, value)) return;
            (Status, HasFailed) = ("", false);
            if (value is not null && !_byLanguage.ContainsKey(value.Code)) _byLanguage[value.Code] = _collect!(value.Code, null);
            ShowWords();
        }
    }

    private void ShowWords()
    {
        Rows.Clear();
        foreach (var e in Words?.Texts ?? new())
            Rows.Add(Watched(new GuideTextRow { Where = Placed(e), Before = e.Text, Note = e.Note, HasTick = false, Entry = e, After = e.Translation }));
        Told();
        Refresh();
    }

    private static string Placed(WordsEntry e)
    {
        if (e.Where is not { Count: > 0 } where) return "";
        string first = char.ToUpper(where[0][0], CultureInfo.CurrentCulture) + where[0][1..];
        return where.Count == 1 ? first : T($"{first}, and {where.Count - 1} more");
    }

    private int Open => Rows.Count(r => r.After.Trim().Length == 0);

    private void Told() { if (IsLanguage && !IsAsking && !HasFailed) Status = Rows.Count == 0 ? "" : Open == 0 ? T($"All {Rows.Count} texts are written.") : T($"{Rows.Count - Open} of {Rows.Count} texts are written."); }

    private GuideTextRow Watched(GuideTextRow row)
    {
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GuideTextRow.After)) Told();
            if (e.PropertyName is nameof(GuideTextRow.Use) or nameof(GuideTextRow.After)) RaiseCommands();
        };
        return row;
    }

    private static string WordsFilter => FileKinds.Of(T("Words to translate"), "*.json");

    /// <summary>The words in a file of their own, for a translator.</summary>
    private void SaveWords()
    {
        if (Words is not { } words || _files?.ShowSaveFileDialog(WordsFilter, $"words.{words.To}.json") is not { } path) return;
        try
        {
            ResilientIO.WriteAtomic(path, s => s.Write(new System.Text.UTF8Encoding(false).GetBytes(words.ToJson())));
            (Status, HasFailed) = (T($"Saved {Path.GetFileName(path)}. When it is filled in, read it here again."), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { (Status, HasFailed) = (ex.Message, true); }
    }

    private void ReadWords()
    {
        if (_files?.ShowOpenDialog(WordsFilter) is not { } path) return;
        try
        {
            var read = WordsFile.FromFile(path);
            if (Languages.FirstOrDefault(l => l.Code.Equals(read.To, StringComparison.OrdinalIgnoreCase)) is not { } choice && (choice = Languages.FirstOrDefault(l => LanguageCodes.Same(l.Code, read.To))) is null)
                throw new InvalidDataException(T($"The words in this file are in {LanguageCodes.NativeName(read.To)}, which this cannot be put into."));
            // What was written here already stays where the file has nothing.
            var made = _collect!(choice!.Code, read);
            foreach (var e in made.Texts.Where(e => e.Translation.Trim().Length == 0))
                if (_byLanguage.GetValueOrDefault(choice.Code)?.Texts.FirstOrDefault(o => o.Text == e.Text) is { } own) e.Translation = own.Translation;
            _byLanguage[choice.Code] = made;
            HasFailed = false;
            if (!SetProperty(ref _language, choice, nameof(Language))) RaisePropertyChanged(nameof(Language));
            ShowWords();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { (Status, HasFailed) = (ex.Message, true); }
    }

    // ------------------------------------------------------------------ asking

    /// <summary>Has the text helper write. What it wrote before it had to stop is kept.</summary>
    public async Task AskAsync()
    {
        if (!CanAsk || IsAsking) return;
        _asking = new CancellationTokenSource();
        var ct = _asking.Token;
        HasFailed = false;
        Status = T("Asking the model...");
        Refresh();
        var notes = new List<string>();
        try
        {
            bool ofSteps = Task == GuideTextTask.Steps;
            var progress = new Progress<(int Done, int All)>(p => { if (IsAsking) Status = ofSteps ? T($"{p.Done} of {p.All} steps") : T($"{p.Done} of {p.All} texts"); });
            var helpers = _helpers!;
            switch (Task)
            {
                case GuideTextTask.Steps:
                {
                    bool all = AlsoMine;
                    var (steps, said) = await With(h => TextTasks.RewriteAsync(h, _session!, all, progress, ct));
                    notes.AddRange(said);
                    Rows.Clear();
                    foreach (var s in steps) Rows.Add(Watched(new GuideTextRow { Where = T($"Step {s.Number}"), Before = s.Before, Step = s.Number, After = s.After }));
                    Status = steps.Count switch
                    {
                        0 when notes.Count == 0 => all ? T("There are no steps to write.") : T("There is nothing to write: every step has your own words. Tick the box above to have those written too."),
                        0 => T("No step was written anew."), 1 => T("One step is written anew."), _ => T($"{steps.Count} steps are written anew."),
                    };
                    break;
                }
                case GuideTextTask.Introduction:
                {
                    var (title, introduction) = await With(h => TextTasks.IntroductionAsync(h, _session!, ct));
                    Rows.Clear();
                    // A title that the person gave is offered, not ticked.
                    var row = Watched(new GuideTextRow { Where = TitleRow, Before = _session!.DisplayTitle, After = title });
                    if (!string.IsNullOrWhiteSpace(_session.Title)) row.Use = false;
                    if (title != _session.DisplayTitle) Rows.Add(row);
                    Rows.Add(Watched(new GuideTextRow { Where = IntroductionRow, Before = _session.Summary ?? "", After = introduction }));
                    Status = T("Read it through before you use it.");
                    break;
                }
                default:
                {
                    var words = Words!;
                    var (filled, said) = await With(h => TextTasks.FillAsync(h, words, progress, ct));
                    notes.AddRange(said);
                    Status = T(filled, "One text is written. Read it through.", $"{filled} texts are written. Read them through.");
                    break;
                }
            }

            async Task<T> With<T>(Func<ITextHelper, Task<T>> work) => await System.Threading.Tasks.Task.Run(async () =>
            {
                var helper = helpers.Create();
                try { return await work(helper).ConfigureAwait(false); }
                finally { (helper as IDisposable)?.Dispose(); }
            }, ct);
        }
        catch (OperationCanceledException) { Status = T("Stopped."); }
        catch (TextHelperException ex) { (Status, HasFailed) = (ex.Message, true); }
        finally
        {
            _asking.Dispose();
            _asking = null;
            // What came before it had to stop is in the words already.
            if (IsLanguage) foreach (var row in Rows) if (row.Entry is { } e && e.Translation != row.After) row.After = e.Translation;
            if (notes.Count > 0) Status += "\n• " + string.Join("\n• ", notes.Take(12)) + (notes.Count > 12 ? T($"\n… and {notes.Count - 12} more") : "");
            Refresh();
        }
    }

    private void Refresh()
    {
        foreach (var name in new[] { nameof(HasRows), nameof(IsAsking), nameof(IsIdle), nameof(Words) }) RaisePropertyChanged(name);
        RaiseCommands();
    }

    private void RaiseCommands()
    {
        foreach (var c in new[] { AskCommand, StopCommand, UseHereCommand, UseCopyCommand, SaveWordsCommand, ReadWordsCommand }) c.RaiseCanExecuteChanged();
    }

    public void Dispose() => _asking?.Cancel();
}
