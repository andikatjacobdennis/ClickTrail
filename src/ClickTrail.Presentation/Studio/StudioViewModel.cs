using System.Text.Json.Nodes;
using System.Windows.Input;
using Prism.Commands;
using Prism.Mvvm;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Studio;

/// <summary>The pages at the left of the editor.</summary>
public enum StudioTab { Scenes, Words, Checks, Gallery, History, Renders }

/// <summary>The pages at the right of the editor.</summary>
public enum StudioSide { Scene, Settings, Text }

/// <summary>What dragging on the timeline does.</summary>
public enum TrimTool { Select, Ripple, Roll, Slip, Slide }

/// <summary>A video opened lately, or a draft that was not saved, on the start page.</summary>
public sealed record StartEntry(string Name, string Where, string When, string? Path, Draft? Draft = null);

/// <summary>
/// The video editor: one composition open, its preview, and everything that can be done to it. Every change goes through
/// the document, so each can be undone and the file keeps its comments; the window only shows and asks.
/// </summary>
public sealed partial class StudioViewModel : BindableBase, IDisposable
{
    internal static string VideoFilter => FileKinds.Of(T("Video composition"), "*.json");

    private readonly StudioServices _s;
    private readonly ISoundPlayer _sound;
    private readonly Previewer _previewer;
    private readonly Dictionary<string, DelegateCommand> _actions = new(StringComparer.Ordinal);
    private CompositionDocument? _doc;
    private string _status = "";
    private bool _statusBad, _outside, _over;
    private DateTime _changedAt, _keptAt;
    private Task<bool>? _keeping;

    public StudioViewModel(StudioServices services)
    {
        _s = services;
        _sound = services.NewSound();
        _previewer = new Previewer(services.Composer);
        Wire();
        foreach (var a in StudioActions.All) if (!_actions.ContainsKey(a.Id)) throw new InvalidOperationException("No command for " + a.Id);
        _renders = new RenderRows(services.Work, services.Shell);
        _renders.Changed += (_, _) => ShowQueue();
        _s.Recent.Changed += OnRecentChanged;
        _s.Editors.Add(this);
        Keys = new KeyMap(KeyMap.Editor, StudioActions.All, _s.Settings?.Current.Keys);
        if (_s.Settings is { } settings) settings.Changed += OnSettingsChanged;
        ReadStart();
    }

    /// <summary>The keys of every action, as the user has them: {Binding Keys[save]}.</summary>
    public KeyMap Keys { get; private set; }

    /// <summary>The page with the editor's keys, where they can be changed.</summary>
    internal ViewModels.KeysViewModel KeysPage() => new(_s.Settings ?? new Core.Settings.InMemorySettingsService(), KeyMap.Editor, columns: 3);

    private void OnSettingsChanged(object? sender, Core.Settings.RecorderSettings e)
    {
        Keys = new KeyMap(KeyMap.Editor, StudioActions.All, e.Keys);
        RaisePropertyChanged(nameof(Keys));
    }

    /// <summary>Every action by its name in <see cref="StudioActions"/>, for buttons and menus: {Binding Actions[save]}.</summary>
    public IReadOnlyDictionary<string, DelegateCommand> Actions => _actions;

    public IReadOnlyList<PaletteEntry> PaletteEntries() =>
        StudioActions.All.Where(a => a.Id != "palette").Select(a => new PaletteEntry(a.Group, a.Title, Keys[a.Id], _actions[a.Id])).ToList();

    /// <summary>Does what the keys mean. False when they mean nothing here, so that the window goes on with them.</summary>
    public bool Press(Key key, ModifierKeys held, bool typing)
    {
        if (typing && StudioActions.BelongsToText(key, held)) return false;
        if (Keys.For(key, held) is not { } action || !_actions[action.Id].CanExecute()) return false;
        _actions[action.Id].Execute();
        return true;
    }

    private void Do(string id, Action run, Func<bool>? can = null) => _actions[id] = new DelegateCommand(run, () => !_over && (can is null || can()));
    private void DoAsync(string id, Func<Task> run, Func<bool>? can = null) => Do(id, () => _ = Safely(run), can);

    /// <summary>Runs something that takes a while; what goes wrong is told, and stops nothing else.</summary>
    private async Task Safely(Func<Task> run)
    {
        try { await run(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
    }

    /// <summary>Problems with files, sound and what was typed, which are told to the person; anything else is a fault of the program.</summary>
    internal static bool Usual(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException
        or System.Text.Json.JsonException or ClickTrail.Export.ExportException or System.Runtime.InteropServices.COMException;

    private void Wire()
    {
        bool Open() => IsOpen;
        bool Scene() => IsOpen && SelectedNode is not null;
        Do("new", () => New());
        Do("open", () => OpenFile());
        Do("save", () => Save(), Open);
        Do("saveAs", () => SaveAs(), Open);
        Do("script", () => FromScript());
        Do("template", () => SaveTemplate(), () => _doc?.Composition is not null);
        Do("translate", () => Translate(), () => _doc?.Composition is not null && _s.Texts is not null);
        Do("folder", () => _s.Shell.ShowInFolder(_doc!.Path!), () => _doc?.Path is not null);
        Do("start", () => CloseVideo(), Open);
        Do("undo", () => { var name = _doc!.UndoName; _doc.Undo(); Say(T("Undone: ") + name); }, () => _doc?.CanUndo == true);
        Do("redo", () => { var name = _doc!.RedoName; _doc.Redo(); Say(T("Done again: ") + name); }, () => _doc?.CanRedo == true);
        Do("delete", () => DeleteSelected(), Open);
        Do("ripple", () => DeleteMarked(), () => _shuttle.HasMarks && Laid is not null);
        Do("addScene", () => AddScene(new JsonObject { ["kind"] = "card", ["title"] = T("New scene") }, T("New scene")), Open);
        Do("copyScene", () => CopyScene(), Scene);
        Do("split", () => SplitHere(), () => Scene() && Laid is not null);
        Do("join", () => JoinNext(), () => Scene() && Scene_ < SceneCount);
        Do("up", () => MoveScene(Scene_, Scene_ - 1), () => Scene() && Scene_ > 1);
        Do("down", () => MoveScene(Scene_, Scene_ + 1), () => Scene() && Scene_ < SceneCount);
        Do("earlier", () => Nudge(-1), () => Selected?.CanMove == true);
        Do("later", () => Nudge(1), () => Selected?.CanMove == true);
        Do("marker", () => AddMarker(), () => Laid is not null);
        Do("symbol", () => SymbolsRequested?.Invoke(this, EventArgs.Empty), Scene);
        DoAsync("tidy", TidyAsync, Open);
        DoAsync("report", ReportAsync, Open);
        Do("play", () => Transport(s => s.Toggle()), Ready);
        Do("back", () => Transport(s => s.Backward()), Ready);
        Do("stop", () => Transport(s => s.Stop()), Ready);
        Do("forward", () => Transport(s => s.Forward()), Ready);
        Do("slowBack", () => Transport(s => s.Slowly(-1)), Ready);
        Do("slow", () => Transport(s => s.Slowly(1)), Ready);
        Do("frameBack", () => Transport(s => s.Step(-1)), Ready);
        Do("frame", () => Transport(s => s.Step(1)), Ready);
        Do("secondBack", () => Transport(s => { s.Stop(); s.JumpTo(s.At - 1); }), Ready);
        Do("second", () => Transport(s => { s.Stop(); s.JumpTo(s.At + 1); }), Ready);
        Do("previous", () => StepScene(-1), Ready);
        Do("next", () => StepScene(1), Ready);
        Do("previousThing", () => StepThing(-1), Ready);
        Do("nextThing", () => StepThing(1), Ready);
        Do("first", () => Transport(s => s.JumpTo(0)), Ready);
        Do("last", () => Transport(s => s.JumpTo(double.MaxValue)), Ready);
        Do("in", () => Transport(s => s.MarkIn()), Ready);
        Do("out", () => Transport(s => s.MarkOut()), Ready);
        Do("clearMarks", () => Transport(s => s.ClearMarks()), () => _shuttle.HasMarks);
        Do("loop", () => Loop = !Loop);
        Do("select", () => Tool = TrimTool.Select);
        Do("rippleTool", () => Tool = TrimTool.Ripple);
        Do("rollTool", () => Tool = TrimTool.Roll);
        Do("slipTool", () => Tool = TrimTool.Slip);
        Do("slideTool", () => Tool = TrimTool.Slide);
        Do("snap", () => Snaps = !Snaps);
        Do("zoomIn", () => ZoomRequested?.Invoke(this, 1), Open);
        Do("zoomOut", () => ZoomRequested?.Invoke(this, -1), Open);
        Do("zoomAll", () => ZoomRequested?.Invoke(this, 0), Open);
        foreach (var tab in Enum.GetValues<StudioTab>()) Do(tab.ToString().ToLowerInvariant(), () => Tab = tab, Open);
        Do("movement", () => ShowMovement = !ShowMovement, Open);
        Do("asText", () => AsText = !AsText, Open);
        Do("settings", () => Side = Side == StudioSide.Settings ? StudioSide.Scene : StudioSide.Settings, Open);
        Do("voice", () => Voice = !Voice, Open);
        Do("sharper", () => Quality = (Quality + 1) % Qualities.Count, Open);
        Do("record", () => RecordOrStop(), () => IsRecordingTake || Scene() && SceneWords.Trim().Length > 0);
        Do("cancelTake", () => StopTake(false), () => IsRecordingTake);
        Do("nextTake", () => NextTake(), () => Takes.Count > 1);
        Do("moveRecord", () => RecordMove(), () => IsRecordingMove || Laid is not null && KeyRows.Count > 0);
        DoAsync("check", CheckAsync, () => _doc?.Composition is not null && !IsChecking);
        Do("make", () => MakeVideo(), () => _doc?.Composition is not null);
        Do("pauseRenders", () => _renders.PauseOrGoOn());
        WireFootage();
        WireDrawing();
        WireFilming();
        Do("palette", () => PaletteRequested?.Invoke(this, EventArgs.Empty));
        Do("shortcuts", () => ShortcutsRequested?.Invoke(this, EventArgs.Empty));
        Do("help", () => _s.Shell.OpenHelp());
        bool Ready() => Laid is not null;
    }

    /// <summary>Asks the window for something only it can show.</summary>
    public event EventHandler? PaletteRequested, ShortcutsRequested, SymbolsRequested;
    /// <summary>Zooms the timeline: 1 in, −1 out, 0 all of it.</summary>
    public event EventHandler<int>? ZoomRequested;

    // ------------------------------------------------------------------ the video that is open

    public CompositionDocument? Document => _doc;
    public bool IsOpen => _doc is not null;
    public bool IsStart => _doc is null;
    public string Title => _doc is null ? T("Videos - ClickTrail") : (_doc.IsChanged ? "• " : "") + _doc.Name + " - ClickTrail";

    /// <summary>The line at the bottom: what was just done, or what went wrong.</summary>
    public string Status => _status;
    public bool StatusIsBad => _statusBad;

    /// <summary>The file was changed by another program while it was changed here too: one of the two has to be chosen.</summary>
    public bool ChangedOutside { get => _outside; private set => SetProperty(ref _outside, value); }

    /// <summary>What is wrong with the video as it is, so that it could not be made; null when nothing is.</summary>
    public string? Problem { get; private set; }

    internal void Say(string text, bool bad = false)
    {
        (_status, _statusBad) = (text, bad);
        RaisePropertyChanged(nameof(Status));
        RaisePropertyChanged(nameof(StatusIsBad));
    }

    private void Take(CompositionDocument? doc)
    {
        if (_doc is not null) _doc.Changed -= OnDocumentChanged;
        StopTake(false);
        if (Drawing is not null) CloseBoard();
        CloseFilming();
        _doc = doc;
        if (doc is not null) doc.Changed += OnDocumentChanged;
        (_scene, _selected, _changedAt, _keptAt, _part) = (1, null, default, default, "scenes[0]");
        ChangedOutside = false;
        _shuttle.Stop();
        _shuttle.ClearMarks();
        _shuttle.JumpTo(0);
        ClearFindings();
        DropPreview();
        OnDocumentChanged(this, EventArgs.Empty);
        ReadVersions();
        ReadTakes();
    }

    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        _changedAt = _s.Now();
        _root = null;
        if (_doc is not null) _scene = Math.Clamp(_scene, 1, Math.Max(1, SceneCount));
        Problem = _doc is null ? null : _doc.Problem is { } broken ? T("The text cannot be read: ") + broken : Found(_doc.Composition!);
        foreach (var name in new[] { nameof(IsOpen), nameof(IsStart), nameof(Title), nameof(Problem), nameof(Document) }) RaisePropertyChanged(name);
        ReadEdits();
        ShowScene();
        Refresh();
        Remake();
    }

    private static string? Found(VideoComposition c)
    {
        var problems = c.Validate(null).ToList();
        return problems.Count == 0 ? null : problems[0] + (problems.Count > 1 ? T($" (and {problems.Count - 1} more)") : "");
    }

    /// <summary>Asks every button again whether it can be pressed.</summary>
    private void Refresh() { foreach (var a in _actions.Values) a.RaiseCanExecuteChanged(); }

    private JsonObject? _root;
    /// <summary>The file's content, read once for each text it has.</summary>
    private JsonObject? Root
    {
        get
        {
            if (_root is not null || _doc is null) return _root;
            try { return _root = SceneEdits.Read(_doc.Text); }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or ArgumentException) { return null; }
        }
    }

    /// <summary>
    /// Changes the video; false when nothing changed, or when it could not be done (which is told). Scenes keep their own
    /// recordings when their numbers change.
    /// </summary>
    internal bool Edit(string name, Action<JsonObject> change, string? join = null)
    {
        if (_doc is null) return false;
        try
        {
            if (!_doc.Edit(name, c => RecordingNumbers.Keep(c, RecordingNumbers.Of(c, _doc.Path), change, _doc.Path), join)) return false;
            Say(name);
            return true;
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); return false; }
    }

    /// <summary>Asks about changes that are not saved. False when the person wants to stay.</summary>
    public bool Leave()
    {
        if (!LeaveBoard() || !LeaveFilming()) return false;
        if (_doc is not { IsChanged: true } doc) return true;
        switch (_s.Messages.AskYesNoCancel(T($"Save the changes to \"{doc.Name}\"?")))
        {
            case PromptResult.Yes: return Save();
            case PromptResult.No: _s.Drafts.Forget(doc); return true;
            default: return false;
        }
    }

    public bool New(string? json = null, string? name = null)
    {
        if (!Leave()) return false;
        Take(json is null ? CompositionDocument.New(now: _s.Now) : new CompositionDocument(json, null, _s.Now));
        Say(name is null ? T("A new video: give it a title and write what is said.") : name);
        return true;
    }

    public bool OpenFile(string? path = null)
    {
        path ??= _s.Files.ShowOpenDialog(VideoFilter);
        if (path is null || _s.IsOpenElsewhere?.Invoke(this, path) == true || !Leave()) return false;
        try
        {
            var doc = CompositionDocument.Open(path, _s.Now);
            Take(doc);
            _s.Recent.Add(doc.Path!);
            Say(T($"Opened {doc.Name}"));
            if (_s.Drafts.Of(doc.Path!) is { } draft && _s.Messages.AskYesNo(T($"ClickTrail ended last time before \"{doc.Name}\" was saved. Bring back the changes from {draft.When.ToLocalTime():g}?"))) doc.Put(T("Changes brought back"), draft.Text);
            else _s.Drafts.Forget(doc);
            return true;
        }
        catch (Exception ex) when (Usual(ex))
        {
            Say(ex.Message, true);
            _s.Messages.ShowError(T($"\"{Path.GetFileName(path)}\" could not be opened.\n\n{ex.Message}"));
            if (!File.Exists(path)) _s.Recent.Remove(path);
            return false;
        }
    }

    public bool Save()
    {
        if (_doc is null) return false;
        if (_doc.Path is null) return SaveAs();
        return Write(_doc.Path);
    }

    public bool SaveAs()
    {
        if (_doc is null) return false;
        string name = _doc.Path is null ? Named(_doc.Composition?.Title) : _doc.Name;
        return _s.Files.ShowSaveFileDialog(VideoFilter, name) is { } path && Write(path);
    }

    /// <summary>A file name made of a title.</summary>
    private static string Named(string? title)
    {
        var name = string.Concat(TitleMarks.Plain(title ?? "").Trim().Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        return (name.Length == 0 ? T("My video") : name.Length > 60 ? name[..60].Trim() : name) + ".video.json";
    }

    private bool Write(string path)
    {
        try
        {
            string draft = _s.Drafts.FileOf(_doc!);
            _doc!.Save(path);
            _s.Drafts.Drop(draft);
            _s.Drafts.Forget(_doc);
            _s.Versions.Keep(_doc.Path!, _s.Now());
            _s.Recent.Add(_doc.Path!);
            ChangedOutside = false;
            Say(T($"Saved {_doc.Name}"));
            RaisePropertyChanged(nameof(Title));
            ReadVersions();
            ReadTakes();
            Refresh();
            return true;
        }
        catch (Exception ex) when (Usual(ex))
        {
            Say(ex.Message, true);
            _s.Messages.ShowError(T($"The video could not be saved.\n\n{ex.Message}"));
            return false;
        }
    }

    public bool CloseVideo()
    {
        if (!Leave()) return false;
        Take(null);
        ReadStart();
        Say("");
        return true;
    }

    public bool FromScript(string? path = null)
    {
        path ??= _s.Files.ShowOpenDialog(FileKinds.Of(T("Script"), "*.txt;*.md"));
        if (path is null) return false;
        try
        {
            var made = RoughCut.FromScript(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
            return New(made.ToJson(), T($"A first draft from {Path.GetFileName(path)}: {made.Scenes.Count} scenes to work on."));
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); _s.Messages.ShowError(T("The script could not be read.\n\n") + ex.Message); return false; }
    }

    // ------------------------------------------------------------------ templates and the start page

    public IReadOnlyList<VideoTemplate> Templates => VideoTemplates.BuiltIn.Concat(VideoTemplates.Load(_s.Templates)).ToList();
    public IReadOnlyList<StartEntry> Recent { get; private set; } = Array.Empty<StartEntry>();
    /// <summary>Changes that were not saved when the program ended.</summary>
    public IReadOnlyList<StartEntry> Unsaved { get; private set; } = Array.Empty<StartEntry>();
    public bool HasRecent => Recent.Count > 0;
    public bool HasUnsaved => Unsaved.Count > 0;

    private void OnRecentChanged(object? sender, EventArgs e) => ReadStart();

    private void ReadStart()
    {
        string When(DateTime t) => t.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        Recent = _s.Recent.Items.Where(File.Exists).Select(p => new StartEntry(Path.GetFileName(p), Path.GetDirectoryName(p) ?? "", When(File.GetLastWriteTimeUtc(p)), p)).ToList();
        // What another window is working on is not lost.
        var edited = _s.Editors.Select(e => e._doc).OfType<CompositionDocument>().Select(_s.Drafts.FileOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Unsaved = _s.Drafts.All().Where(d => !edited.Contains(d.File)).Select(d => new StartEntry(d.Path is null ? T("New video") : Path.GetFileName(d.Path), d.Path is null ? T("Never saved") : Path.GetDirectoryName(d.Path) ?? "", When(d.When), d.Path, d)).ToList();
        foreach (var name in new[] { nameof(Recent), nameof(Unsaved), nameof(HasRecent), nameof(HasUnsaved), nameof(Templates) }) RaisePropertyChanged(name);
    }

    public void OpenEntry(StartEntry entry)
    {
        if (entry.Draft is not { } draft) { OpenFile(entry.Path); return; }
        if (!Leave()) return;
        try
        {
            var doc = draft.Path is { } path && File.Exists(path) ? CompositionDocument.Open(path, _s.Now) : CompositionDocument.New(now: _s.Now);
            Take(doc);
            doc.Put(T("Changes brought back"), draft.Text);
            // The old copy goes only when there is a new one.
            if (_s.Drafts.Keep(doc, _s.Now()) && !string.Equals(_s.Drafts.FileOf(doc), draft.File, StringComparison.OrdinalIgnoreCase)) _s.Drafts.Forget(draft);
            Say(T("The changes that were not saved are back. Save them to keep them."));
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
    }

    public void ForgetEntry(StartEntry entry)
    {
        if (entry.Draft is { } draft)
        {
            if (!_s.Messages.AskYesNo(T($"Forget the changes to \"{entry.Name}\" from {entry.When}? They cannot be brought back."))) return;
            _s.Drafts.Forget(draft);
        }
        else if (entry.Path is { } path) _s.Recent.Remove(path);
        ReadStart();
    }

    /// <summary>A new video that looks as a template says.</summary>
    public bool NewFrom(VideoTemplate template)
    {
        var c = SceneEdits.Read(CompositionDocument.New().Text);
        VideoTemplates.Apply(c, template);
        return New(SceneEdits.Write(c), T($"A new video with the look of \"{template.Name}\"."));
    }

    public void SaveTemplate()
    {
        if (_doc?.Composition is not { } c) return;
        var path = _s.Files.ShowSaveFileDialog(FileKinds.Of(T("Video template"), "*.json"), Named(c.Title).Replace(".video.json", "", StringComparison.Ordinal) + " look.json");
        if (path is null) return;
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var id = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            var template = VideoTemplates.FromComposition(c, id.Length == 0 ? "my-look" : id, name, T($"Made from {(c.Title ?? _doc.Name)}."));
            // One look for all new videos: its size, colours, cards and voice.
            template.Voice ??= new VoiceLayer { Name = c.Voice.Name, Persona = c.Voice.Persona, Pace = c.Voice.Pace, Pause = c.Voice.Pause };
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            VideoTemplates.Save(template, _s.Templates, true);
            // Saved elsewhere too, it can be given to others.
            if (!string.Equals(folder.TrimEnd('\\'), Path.GetFullPath(_s.Templates).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) Core.Storage.ResilientIO.WriteText(path, VideoTemplates.ToJson(template));
            ReadStart();
            Say(T($"The look is kept as the template \"{name}\"."));
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
    }

    // ------------------------------------------------------------------ once in a while

    /// <summary>
    /// Called about once a second: keeps what is not saved, so that nothing is lost in a crash, and looks whether another
    /// program changed the file.
    /// </summary>
    public void Watch()
    {
        if (_doc is null) return;
        KeepUnfinished();
        var now = _s.Now();
        // The draft is written on the side. When it could not be kept, it is tried again.
        if (_keeping is { IsCompleted: true } done)
        {
            if (!done.IsCompletedSuccessfully || !done.Result) _keptAt = default;
            _keeping = null;
        }
        if (_keeping is null && _doc.IsChanged && _changedAt > _keptAt && now - _changedAt >= TimeSpan.FromSeconds(1.5)) (_keeping, _keptAt) = (_s.Drafts.KeepAsync(_doc, now), now);
        if (_outside) return;
        try
        {
            switch (_doc.Look())
            {
                case OutsideChange.Taken: Say(T($"{_doc.Name} was changed by another program, and read again.")); break;
                case OutsideChange.Conflict: ChangedOutside = true; break;
            }
        }
        catch (Exception ex) when (Usual(ex)) { }        // half written: it is looked at again in a second
    }

    /// <summary>Which of the two is kept when the file was changed here and outside.</summary>
    public void Settle(bool mine)
    {
        if (_doc is null) return;
        if (mine) _doc.KeepMine(); else _doc.TakeOutside();
        ChangedOutside = false;
        Say(mine ? T("Your changes stay; saving writes them over the others.") : T("The changes of the other program were read. Undo brings yours back."));
        RaisePropertyChanged(nameof(Title));
    }

    public void Dispose()
    {
        if (_over) return;
        _over = true;
        _s.Editors.Remove(this);
        StopTake(false);
        CloseFilming();
        _renders.Dispose();
        _s.Recent.Changed -= OnRecentChanged;
        if (_s.Settings is { } settings) settings.Changed -= OnSettingsChanged;
        if (_doc is not null) _doc.Changed -= OnDocumentChanged;
        _closing.Cancel();
        DropPreview();
        _sound.Dispose();
        _previewer.Dispose();
    }
}
