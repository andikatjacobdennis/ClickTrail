using System.Windows.Input;
using ClickTrail.Core.Settings;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using Prism.Commands;
using Prism.Mvvm;
using ClickTrail.Core.Text;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>A command and its keys on the page where they are chosen.</summary>
public sealed class KeyRow : BindableBase
{
    private string _keys = "";
    private bool _own, _listening, _taken;

    internal KeyRow(string id, string title, string about, bool stays, bool anywhere)
    {
        (Id, Title, About, IsFixed, FromAnyProgram) = (id, title.TrimEnd('.'), about.Length > 0 ? about : null, stays, anywhere);
        (ChangeCommand, UsualCommand) = (new DelegateCommand(() => { }), new DelegateCommand(() => { }));
    }

    internal string Id { get; }
    public string Title { get; }
    public string? About { get; }
    /// <summary>Its keys cannot be changed: they mean the same in every program.</summary>
    public bool IsFixed { get; }
    public bool CanChange => !IsFixed;
    /// <summary>It works while another program is in front.</summary>
    internal bool FromAnyProgram { get; }

    /// <summary>The keys as they are shown; empty for none.</summary>
    public string Keys { get => _keys; internal set { if (SetProperty(ref _keys, value)) Told(); } }
    public bool IsOwn { get => _own; internal set => SetProperty(ref _own, value); }
    public bool IsListening { get => _listening; internal set { if (SetProperty(ref _listening, value)) Told(); } }
    /// <summary>Another program has these keys, so they do nothing here.</summary>
    public bool IsTaken { get => _taken; internal set { if (SetProperty(ref _taken, value)) Told(); } }
    /// <summary>The usual keys, for the link that puts them back.</summary>
    public string UsualTip { get; internal set; } = "";

    public string Shown => _listening ? T("Press the keys…") : _keys.Length > 0 ? _keys : T("none");
    public bool IsEmpty => !_listening && _keys.Length == 0;
    /// <summary>What a screen reader says for the link.</summary>
    public string UsualSpoken => T($"{Title}: put the usual keys back");
    /// <summary>What a screen reader says for the button.</summary>
    public string Spoken => _listening ? T($"{Title}: press the new keys")
        : _taken ? T($"{Title}: {_keys}. Another program uses these keys. Change") : T($"{Title}: {(_keys.Length > 0 ? _keys : T("no keys"))}. Change");

    public DelegateCommand ChangeCommand { get; internal set; }
    public DelegateCommand UsualCommand { get; internal set; }

    private void Told()
    {
        RaisePropertyChanged(nameof(Shown));
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(Spoken));
    }
}

/// <summary>Commands that belong together, under one heading.</summary>
public sealed record KeyGroup(string Name, IReadOnlyList<KeyRow> Rows);

/// <summary>
/// The keys of a window, and changing them: select a command's keys, then press the new ones. The main window's page also has the keys that
/// work from any program, and those of the picture windows, which stay as they are.
/// </summary>
public sealed class KeysViewModel : BindableBase, IDisposable
{
    private static string Anywhere => T("From any program");
    private static string Hint => T("Select a command's keys to change them.");
    private static (string Id, string Title)[] Global => [
        ("startOrResume", T("Start or resume recording")), ("pause", T("Pause")), ("stop", T("Stop and review")), ("comment", T("Add a comment")), ("captureNow", T("Add a step with a screenshot now")),
    ];

    private readonly ISettingsService _settings;
    private readonly string _window;
    private readonly int _columns;
    private readonly TakenKeys? _taken;
    private readonly List<(string Group, KeyRow Row)> _rows = new();
    private KeyMap _map = null!;
    private KeyRow? _row;
    private string? _asked;
    private string _find = "", _said = Hint;
    private bool _all;

    public KeysViewModel(ISettingsService settings, string window, int columns, TakenKeys? taken = null)
    {
        (_settings, _window, _columns, _taken) = (settings, window, columns, taken);
        foreach (var a in Actions) Add(a.Group, new KeyRow(a.Id, a.Title, a.About, a.Stays, anywhere: false));
        if (window == KeyMap.Main)
        {
            int at = _rows.FindIndex(r => r.Group == T("Review"));
            foreach (var (id, title) in Global.Reverse()) Add(Anywhere, new KeyRow(id, title, T("It works while another program is in front."), false, anywhere: true), at);
            foreach (var other in ShortcutCatalog.Others) Add(other.Area, new KeyRow("", other.Action, "", true, anywhere: false) { Keys = other.Keys });
        }
        AllUsualCommand = new DelegateCommand(AllUsual);
        Read();
        Arrange();
        _settings.Changed += OnSettings;
        if (_taken is not null) _taken.Changed += OnTaken;
    }

    private IReadOnlyList<WindowAction> Actions => _window == KeyMap.Editor ? StudioActions.All : MainActions.All;

    private void Add(string group, KeyRow row, int at = -1)
    {
        row.ChangeCommand = new DelegateCommand(() => Listen(row));
        row.UsualCommand = new DelegateCommand(() => Usual(row));
        if (at < 0) _rows.Add((group, row)); else _rows.Insert(at, (group, row));
    }

    /// <summary>The groups in columns of about the same height.</summary>
    public IReadOnlyList<IReadOnlyList<KeyGroup>> Columns { get; private set; } = Array.Empty<IReadOnlyList<KeyGroup>>();

    /// <summary>Part of a command's name or keys. While something is written, commands without keys are shown too.</summary>
    public string Find { get => _find; set { if (SetProperty(ref _find, value ?? "")) { StopListening(Hint); Arrange(); } } }

    /// <summary>Whether commands without keys are listed, to give them some.</summary>
    public bool ShowsAll { get => _all; set { if (SetProperty(ref _all, value)) { StopListening(Hint); Arrange(); } } }

    /// <summary>What the last change did, or why keys cannot be used.</summary>
    public string Said { get => _said; private set => SetProperty(ref _said, value); }

    public bool IsListening => _row is not null;
    public bool HasFound => Columns.Any(c => c.Count > 0);
    public bool HasOwn => _rows.Any(r => r.Row.IsOwn);
    public DelegateCommand AllUsualCommand { get; }

    /// <summary>Every row, whether it is shown or not.</summary>
    internal IEnumerable<KeyRow> Rows => _rows.Select(r => r.Row);

    private void OnSettings(object? sender, RecorderSettings e) => Read();
    private void OnTaken(object? sender, EventArgs e) => Read();

    public void Dispose()
    {
        _settings.Changed -= OnSettings;
        if (_taken is not null) _taken.Changed -= OnTaken;
    }

    private void Read()
    {
        var now = _settings.Current;
        _map = new KeyMap(_window, Actions, now.Keys);
        var (global, usual) = (Of(now), GlobalShortcuts.Defaults);
        bool added = false;
        foreach (var (_, row) in _rows)
        {
            if (row.Id.Length == 0) continue;
            bool had = row.IsOwn || row.Keys.Length > 0;
            if (row.FromAnyProgram)
            {
                row.Keys = KeyText.Shown(Get(global, row.Id));
                row.IsOwn = Get(global, row.Id) != Get(usual, row.Id);
                row.IsTaken = _taken?.Has(Get(global, row.Id)) == true;
                row.UsualTip = T($"Back to {KeyText.Shown(Get(usual, row.Id))}.");
            }
            else
            {
                row.Keys = _map[row.Id];
                row.IsOwn = _map.IsOwn(row.Id);
                row.UsualTip = Actions.First(a => a.Id == row.Id).Keys is { Length: > 0 } keys ? T($"Back to {KeyText.Shown(keys)}.") : T("Back to no keys.");
            }
            added |= !had && (row.IsOwn || row.Keys.Length > 0);
        }
        if (added && Columns.Count > 0) Arrange();
        RaisePropertyChanged(nameof(HasOwn));
    }

    private void Arrange()
    {
        var words = WordSearch.Words(_find);
        bool all = _all || words.Count > 0;
        var groups = _rows.Where(r => (all || r.Row.IsOwn || r.Row.Keys.Length > 0) && WordSearch.Has(words, r.Row.Title, r.Row.Keys, r.Group))
            .GroupBy(r => r.Group).Select(g => new KeyGroup(g.Key, g.Select(r => r.Row).ToList())).ToList();
        var columns = Enumerable.Range(0, _columns).Select(_ => new List<KeyGroup>()).ToList();
        // The longest ones first, so that the columns end at about the same height; then they stand as they are listed.
        foreach (var group in groups.OrderByDescending(g => g.Rows.Count)) columns.MinBy(c => c.Sum(g => g.Rows.Count + 2))!.Add(group);
        Columns = columns.Select(c => (IReadOnlyList<KeyGroup>)c.OrderBy(groups.IndexOf).ToList()).OrderBy(c => c.Count > 0 ? groups.IndexOf(c[0]) : groups.Count).ToList();
        RaisePropertyChanged(nameof(Columns));
        RaisePropertyChanged(nameof(HasFound));
    }

    private void Listen(KeyRow row)
    {
        if (row.IsFixed) return;
        if (_row == row) { StopListening(T("Nothing was changed.")); return; }
        StopListening(Hint);
        (_row, _asked) = (row, null);
        row.IsListening = true;
        Said = row.FromAnyProgram ? T($"{row.Title}: press the new keys. Esc leaves them as they are.") : T($"{row.Title}: press the new keys. Esc leaves them as they are; Backspace takes them away.");
        RaisePropertyChanged(nameof(IsListening));
    }

    /// <summary>Waits for no more keys, for example because the focus went somewhere else.</summary>
    public void StopListening(string? said = null)
    {
        if (_row is null) return;
        _row.IsListening = false;
        (_row, _asked) = (null, null);
        Said = said ?? Hint;
        RaisePropertyChanged(nameof(IsListening));
    }

    /// <summary>Takes a key while a command waits for one. False when none does, so that the window goes on with it.</summary>
    public bool Press(Key key, ModifierKeys held)
    {
        if (_row is not { } row) return false;
        if (key == Key.Escape && held == ModifierKeys.None) { StopListening(T("Nothing was changed.")); return true; }
        if (row.FromAnyProgram) { PressGlobal(row, key, held); return true; }
        if (key == Key.Back && held == ModifierKeys.None) { Keep(row, _map.With(row.Id, ""), T($"{row.Title} has no keys now.")); return true; }
        if (KeyText.Of(key, held) is not { } keys) return true;     // Ctrl, Alt or Shift is held; the key itself comes next
        string shown = KeyText.Shown(keys);
        if (KeyText.Problem(keys, _map.HasLetters) is { } problem) { (_asked, Said) = (null, problem); return true; }
        var other = _map.UsedBy(keys);
        if (other?.Id == row.Id && KeyText.Ways(_map.Of(row.Id)).Count() == 1) { StopListening(T($"{row.Title} has {shown} already.")); return true; }
        if (other is { Stays: true }) { (_asked, Said) = (null, T($"{shown} always means “{other.Title.TrimEnd('.')}”. Choose other keys.")); return true; }
        if (other is not null && other.Id != row.Id && _asked != keys)
        {
            (_asked, Said) = (keys, T($"{shown} is used for “{other.Title.TrimEnd('.')}”. Press it once more to use it for “{row.Title}” instead."));
            return true;
        }
        string left = other is null || other.Id == row.Id ? "" : KeyText.Ways(_map.Of(other.Id)).Count() > 1 ? T($" “{other.Title.TrimEnd('.')}” keeps its other keys.") : T($" “{other.Title.TrimEnd('.')}” has no keys now.");
        Keep(row, _map.With(row.Id, keys), $"{row.Title}: {shown}.{left}");
        return true;
    }

    private void PressGlobal(KeyRow row, Key key, ModifierKeys held)
    {
        if (KeyText.FromAnyProgram(key, held) is not { } keys) return;
        if (key == Key.Back && held == ModifierKeys.None) { (_asked, Said) = (null, T("To turn off the keys that work from any program, open Settings, Recording.")); return; }
        var now = Of(_settings.Current);
        string shown = KeyText.Shown(keys);
        if (KeyCombo.Parse(keys) is null) { (_asked, Said) = (null, T("Hold Ctrl, Alt or the Windows key with it, or use a function key: other programs need the rest.")); return; }
        if (Global.Where(g => g.Id != row.Id && Get(now, g.Id) == keys).Select(g => g.Title).FirstOrDefault() is { } other) { (_asked, Said) = (null, T($"{shown} is used for “{other}”. Choose other keys.")); return; }
        // Ctrl+C and the like would no longer reach any other program.
        if (keys.StartsWith("Ctrl+", StringComparison.Ordinal) && keys.Length == 6 && _asked != keys)
        {
            (_asked, Said) = (keys, T($"Other programs would no longer get {shown} while ClickTrail runs. Press it once more to use it all the same."));
            return;
        }
        var recording = _settings.Current.Recording ?? RecordingOptions.Defaults;
        Keep(row, _settings.Current with { Recording = recording with { Shortcuts = Set(now, row.Id, keys) } }, $"{row.Title}: {shown}.");
    }

    private void Usual(KeyRow row)
    {
        StopListening(Hint);
        if (row.FromAnyProgram)
        {
            var (now, keys) = (Of(_settings.Current), Get(GlobalShortcuts.Defaults, row.Id));
            if (Global.Where(g => g.Id != row.Id && Get(now, g.Id) == keys).Select(g => g.Title).FirstOrDefault() is { } other) { Said = T($"{KeyText.Shown(keys)} is used for “{other}” now. Change that first."); return; }
            var recording = _settings.Current.Recording ?? RecordingOptions.Defaults;
            Keep(row, _settings.Current with { Recording = recording with { Shortcuts = Set(now, row.Id, keys) } }, $"{row.Title}: {KeyText.Shown(keys)}.");
            return;
        }
        string usual = KeyText.Shown(Actions.First(a => a.Id == row.Id).Keys);
        Keep(row, _map.Usual(row.Id), usual.Length > 0 ? $"{row.Title}: {usual}." : T($"{row.Title} has no keys now."));
    }

    private void AllUsual()
    {
        StopListening(Hint);
        var changed = _settings.Current with { Keys = _map.AllUsual() };
        if (_window == KeyMap.Main) changed = changed with { Recording = (changed.Recording ?? RecordingOptions.Defaults) with { Shortcuts = GlobalShortcuts.Defaults } };
        Keep(null, changed, T("All keys are the usual ones again."));
    }

    private void Keep(KeyRow? row, IReadOnlyDictionary<string, string> keys, string said) => Keep(row, _settings.Current with { Keys = keys }, said);

    private void Keep(KeyRow? row, RecorderSettings settings, string said)
    {
        var errors = _settings.TryUpdate(settings);
        if (row is not null) StopListening();
        Said = errors.Count > 0 ? string.Join(" ", errors) : said;
    }

    private static GlobalShortcuts Of(RecorderSettings s) => s.Recording?.Shortcuts ?? GlobalShortcuts.Defaults;

    private static string Get(GlobalShortcuts s, string id) => id switch { "startOrResume" => s.StartOrResume, "pause" => s.Pause, "stop" => s.Stop, "comment" => s.Comment, _ => s.CaptureNow };

    private static GlobalShortcuts Set(GlobalShortcuts s, string id, string keys) => id switch
    {
        "startOrResume" => s with { StartOrResume = keys },
        "pause" => s with { Pause = keys },
        "stop" => s with { Stop = keys },
        "comment" => s with { Comment = keys },
        _ => s with { CaptureNow = keys },
    };
}
