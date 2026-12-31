using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

public sealed partial class StudioViewModel
{
    private int _scene = 1;
    private StudioItem? _selected;
    private StudioTab _tab;
    private TrimTool _tool;
    private bool _movement, _byItself;
    private StudioSide _side;

    public StudioTab Tab { get => _tab; set { if (SetProperty(ref _tab, value)) RaisePropertyChanged(nameof(TabIndex)); } }
    public int TabIndex { get => (int)_tab; set => Tab = (StudioTab)Math.Max(0, value); }
    public TrimTool Tool { get => _tool; set { if (SetProperty(ref _tool, value)) Say(StudioActions.Of(value == TrimTool.Select ? "select" : value.ToString().ToLowerInvariant() + "Tool").About); } }
    public bool ShowMovement { get => _movement; set => SetProperty(ref _movement, value); }

    /// <summary>What the page at the right shows: the scene's own fields, every setting, or the scene as text.</summary>
    public StudioSide Side
    {
        get => _side;
        set
        {
            _byItself = false;
            Turn(value);
        }
    }

    private void Turn(StudioSide side)
    {
        if (!SetProperty(ref _side, side, nameof(Side))) return;
        RaisePropertyChanged(nameof(AsText));
        RaisePropertyChanged(nameof(SceneText));
    }

    /// <summary>The scene is shown as it is written in the file.</summary>
    public bool AsText { get => _side == StudioSide.Text; set => Side = value ? StudioSide.Text : StudioSide.Scene; }

    // ------------------------------------------------------------------ what is selected

    /// <summary>The number of the selected scene, from 1.</summary>
    public int Scene_ => _scene;
    public int SceneCount => (Root?["scenes"] as JsonArray)?.Count ?? 0;
    internal JsonObject? SelectedNode => Root?["scenes"] is JsonArray scenes && _scene >= 1 && _scene <= scenes.Count ? scenes[_scene - 1] as JsonObject : null;

    /// <summary>What is selected on the timeline; null for nothing but the scene.</summary>
    public StudioItem? Selected => _selected;
    public bool HasSelected => _selected is not null;
    /// <summary>What is selected, in words: what it is, when it is and what it waits for.</summary>
    public string SelectedText => _selected is not { } x ? "" : x.Text + " - " + Clock(x.Start, true) + (x.End > x.Start + 0.05 ? T($" to {Clock(x.End, true)}") : "") + (x.Follows is { } f ? " - " + f : "");

    /// <summary>Selects a scene; with <paramref name="jump"/> the playhead goes to its start.</summary>
    public void SelectScene(int number, bool jump = true)
    {
        if (number < 1 || number > SceneCount) return;
        _scene = number;
        Select(null);
        if (jump && Laid is { } t && Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(i => t.NumberOf(i) == number, -1) is >= 0 and var place) JumpInScene(place);
        ShowScene();
        Refresh();
    }

    public void Select(StudioItem? item)
    {
        if (item is { Track: StudioTrack.Scenes }) { if (item.Scene > 0) SelectScene(item.Scene, false); return; }
        _selected = item;
        // What is selected shows its own settings; when it is left, the scene's fields are back.
        if (item is { Path: not null, Word: null } && _side == StudioSide.Scene) { Turn(StudioSide.Settings); _byItself = true; }
        else if (item is null && _byItself) { _byItself = false; if (_side == StudioSide.Settings) Turn(StudioSide.Scene); }
        if (item is { Scene: > 0 } && item.Scene != _scene) { _scene = item.Scene; ShowScene(); }
        foreach (var name in new[] { nameof(Selected), nameof(SelectedText), nameof(HasSelected), nameof(HasDrawing) }) RaisePropertyChanged(name);
        ReadSettings();
        Refresh();
    }

    /// <summary>
    /// Goes through the things of the video one after another, as a click on each would: steps, elements, overlays, sounds,
    /// music and markers.
    /// </summary>
    private void StepThing(int way)
    {
        if (Tracks is not { } tracks) return;
        var things = tracks.Items.Where(x => x.Track is not (StudioTrack.Scenes or StudioTrack.Words)).OrderBy(x => x.Start).ThenBy(x => x.Track).ThenBy(x => x.Row).ToList();
        if (things.Count == 0) return;
        int now = _selected is { } s ? things.IndexOf(s) : -1;
        int next = now >= 0 ? now + way : way > 0 ? things.FindIndex(x => x.Start >= _shuttle.At - 0.001) : things.FindLastIndex(x => x.Start <= _shuttle.At + 0.001);
        if (next < 0 || next >= things.Count) return;
        Select(things[next]);
        _shuttle.Stop();
        Sound();
        JumpInto(things[next].Start);
    }

    private void StepScene(int way)
    {
        if (Laid is not { } t) return;
        int place = t.At(_shuttle.At).Scene;
        // Back goes to the start of this scene first, as players do.
        if (way < 0 && _shuttle.At > t.Starts[place] + 0.5) way = 0;
        place = Math.Clamp(place + way, 0, t.Composition.Scenes.Count - 1);
        _shuttle.Stop();
        Sound();
        JumpInScene(place);
    }

    // ------------------------------------------------------------------ scenes

    /// <summary>Puts a scene after the selected one, and selects it.</summary>
    internal bool AddScene(JsonObject scene, string name)
    {
        int place = Math.Min(_scene + 1, SceneCount + 1);
        if (!Edit(T($"Add \"{name}\""), c => SceneEdits.Insert(c, (JsonObject)scene.DeepClone(), place))) return false;
        SelectScene(place, false);
        return true;
    }

    public bool AddScene(GalleryScene scene) => AddScene(scene.Scene(), scene.Name);

    private void CopyScene()
    {
        int n = _scene;
        if (Edit(T($"Copy scene {n}"), c => SceneEdits.Copy(c, n))) SelectScene(n + 1, false);
    }

    private void JoinNext()
    {
        int n = _scene;
        if (IsLaid && Laid is { } t) Edit(T($"Join scenes {n} and {n + 1}"), c => StudioEdits.JoinNext(c, n, t));
    }

    /// <summary>Puts a scene at another place in the file (both numbers from 1).</summary>
    public bool MoveScene(int from, int to)
    {
        to = Math.Clamp(to, 1, SceneCount);
        if (from == to || from < 1 || from > SceneCount || !Edit(T($"Move scene {from} to {to}"), c => SceneEdits.Move(c, from, to))) return false;
        SelectScene(to, false);
        return true;
    }

    private void SplitHere()
    {
        if (!IsLaid || Laid is not { } t) return;
        double at = 0;
        int number = t.NumberOf(t.At(_shuttle.At).Scene) ?? _scene;
        if (!Edit(T($"Split scene {number}"), c => at = StudioEdits.SplitAt(c, _shuttle.At, t, _preview?.Recordings))) return;
        Say(Math.Abs(at - _shuttle.At) > 0.1 ? T($"Split at {Clock(at, true)}, where a sentence ends.") : T($"Scene {number} is two scenes now."));
        SelectScene(number + 1, false);
    }

    // ------------------------------------------------------------------ things on the timeline

    /// <summary>Puts a thing at another time; a scene at another place.</summary>
    public bool MoveItem(StudioItem item, double to)
    {
        if (!IsLaid || Laid is not { } t) return false;
        if (item.Track == StudioTrack.Scenes)
        {
            // Dropped over another scene, before or after its middle.
            int place = t.At(Math.Clamp(to, 0, Math.Max(0, t.Duration - 0.001))).Scene;
            if (t.NumberOf(place) is not { } number) return false;
            bool after = to > t.Starts[place] + t.Lengths[place] / 2;
            return MoveScene(item.Scene, number > item.Scene ? after ? number : number - 1 : number < item.Scene ? after ? number + 1 : number : number);
        }
        return Edit(T($"Move \"{item.Text}\""), c => StudioEdits.Move(c, item, to, t), "move:" + item.Path + item.Word);
    }

    /// <summary>Makes a thing end at another time.</summary>
    public bool StretchItem(StudioItem item, double to) =>
        IsLaid && Laid is { } t && Edit(item.Track == StudioTrack.Scenes ? T($"Length of scene {item.Scene}") : T($"Length of \"{item.Text}\""), c => StudioEdits.Stretch(c, item, to, t), "stretch:" + item.Path);

    /// <summary>Trims as the tool says: the cut after a scene, a clip or a scene between its neighbours, by so many seconds.</summary>
    public bool Trim(TrimTool tool, StudioItem item, double by)
    {
        if (!IsLaid || Laid is not { } t || Math.Abs(by) < 0.001) return false;
        double done = by;
        bool made = tool switch
        {
            TrimTool.Ripple => Edit(T($"Length of scene {item.Scene}"), c => Trims.Ripple(c, item.Scene, t.Lengths[item.Place] + by, t)),
            TrimTool.Roll => Edit(T($"Move the cut after scene {item.Scene}"), c => done = Trims.Roll(c, item.Scene, by, t)),
            TrimTool.Slide => Edit(T($"Slide scene {item.Scene}"), c => done = Trims.Slide(c, item.Scene, by, t)),
            TrimTool.Slip => item.Path is { } path && Edit(T($"Slip \"{item.Text}\""), c => done = Trims.Slip(c, path, by, ClipLength(path))),
            _ => false,
        };
        if (made && Math.Abs(done - by) > 0.01) Say(T($"As far as it could go: {done.ToString("+0.00;-0.00", System.Globalization.CultureInfo.CurrentCulture)} s."));
        return made;
    }

    private double? ClipLength(string path)
    {
        if (Root is not { } root || (string?)(StudioEdits.Find(root, path) as JsonObject)?["clip"] is not { } clip || _doc?.Path is not { } file) return null;
        try { return _s.Composer.ClipSeconds(Path.Combine(Path.GetDirectoryName(file)!, clip)); }
        catch (Exception ex) when (Usual(ex)) { return null; }
    }

    private void Nudge(int frames)
    {
        if (_selected is { } item && Laid is { } t) MoveItem(item, Math.Max(0, item.Start + frames / (double)t.Composition.Canvas.Fps));
    }

    private void AddMarker()
    {
        if (!IsLaid || Laid is not { } t) return;
        string? name = null;
        double at = _shuttle.At;
        if (Edit(T("Add a marker"), c => name = StudioEdits.AddMarker(c, at, t))) Say(T($"Marked as \"{name}\". Things can wait for it: \"at\": {{ \"marker\": \"{name}\" }}."));
    }

    private void DeleteSelected()
    {
        if (_words is { } w && _tab == StudioTab.Words) { DeleteWords(w.Scene, w.First, w.Count); return; }
        if (_selected is { } item)
        {
            if (!IsLaid) return;
            if (item.Word is { } word) { DeleteWords(item.Scene, word, 1); return; }
            if (Edit(T($"Delete \"{item.Text}\""), c => StudioEdits.Remove(c, item, Laid))) Select(null);
            return;
        }
        if (SceneCount <= 1) { Say(T("A video needs at least one scene."), true); return; }
        int n = _scene;
        Edit(T($"Delete scene {n}"), c => SceneEdits.Remove(c, n));
    }

    private void DeleteMarked()
    {
        if (!IsLaid || Laid is not { } t) return;
        var (from, to) = _shuttle.Marked;
        string? done = null;
        if (!Edit(T("Delete the marked part"), c => done = StudioEdits.DeleteRange(c, from, to, t, _preview?.Recordings))) return;
        _shuttle.ClearMarks();
        _shuttle.JumpTo(from);
        Say(done!);
    }

    // ------------------------------------------------------------------ the scene's own fields

    private string Field(string name) => SelectedNode?[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";

    private void SetField(string name, string value, string told)
    {
        int n = _scene;
        if (Field(name) == value) return;
        Edit(T($"{told} of scene {n}"), c =>
        {
            var s = (JsonObject)((JsonArray)c["scenes"]!)[n - 1]!;
            if (name == "narration") TranscriptEdit.Retell(s, value);
            else if (value.Trim().Length == 0) s.Remove(name);
            else s[name] = value;
        }, $"{name}:{n}");
    }

    public string SceneHeading => SelectedNode is null ? "" : T($"Scene {_scene} of {SceneCount}{(Kind is { } k ? " - " + k : "")}");
    /// <summary>What kind of scene it is; null while the text cannot be read.</summary>
    public SceneKind? SceneKind => _doc?.Composition is { } c && c.SceneInFile(_scene) is >= 0 and var i ? c.Scenes[i].Kind : null;
    private string? Kind => SceneKind is { } kind ? StudioTimeline.KindOf(kind) : null;
    public string SceneTitle { get => Field("title"); set => SetField("title", value, T("Title")); }
    public string SceneWords { get => Field("narration"); set => SetField("narration", value, T("Words")); }
    public string SceneChapter { get => Field("chapter"); set => SetField("chapter", value, T("Chapter")); }
    public string SceneNote { get => Field("authorNote"); set => SetField("authorNote", value, T("Note for yourself")); }

    public string SceneSeconds
    {
        get => SelectedNode?["seconds"] is JsonValue v && v.TryGetValue<double>(out double s) ? s.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture) : "";
        set
        {
            int n = _scene;
            var typed = value.Trim();
            double seconds = 0;
            if (typed.Length > 0 && !double.TryParse(typed, System.Globalization.CultureInfo.CurrentCulture, out seconds) && !double.TryParse(typed, System.Globalization.CultureInfo.InvariantCulture, out seconds)) { Say(T("The length must be a number of seconds."), true); return; }
            Edit(T($"Length of scene {n}"), c => { var s = (JsonObject)((JsonArray)c["scenes"]!)[n - 1]!; if (typed.Length == 0) s.Remove("seconds"); else s["seconds"] = seconds; }, "seconds:" + n);
        }
    }

    /// <summary>The scene as it is written in the file, comments and all.</summary>
    public string SceneText
    {
        get => AsText && _doc is not null && SelectedNode is not null ? JsonPatch.TextAt(_doc.Text, $"scenes[{_scene - 1}]") ?? "" : "";
        set
        {
            if (_doc is null || value == SceneText) return;
            try { if (_doc.Put(T($"Text of scene {_scene}"), JsonPatch.PutText(_doc.Text, $"scenes[{_scene - 1}]", value))) Say(T($"Text of scene {_scene}")); }
            catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
        }
    }

    /// <summary>Puts a sign at a place of the scene's words, or in the formula of a maths scene. The place is counted in the text as it is shown.</summary>
    public void PutSymbol(PickedSymbol symbol, int at) => SceneWords = InsertSymbol(SceneWords, at, symbol, false);

    private void ShowScene()
    {
        foreach (var card in Cards) card.IsChosen = card.Number > 0 && card.Number == _scene;
        foreach (var name in new[] { nameof(Scene_), nameof(SceneCount), nameof(SceneHeading), nameof(SceneTitle), nameof(SceneWords), nameof(SceneChapter), nameof(SceneNote), nameof(SceneSeconds), nameof(SceneText) }) RaisePropertyChanged(name);
        ReadSettings();
        ReadMovement();
        ReadTakes();
    }

    /// <summary>Puts a sign into the scene's words or formula where the cursor was.</summary>
    public static string InsertSymbol(string text, int at, PickedSymbol symbol, bool formula)
    {
        at = Math.Clamp(at, 0, text.Length);
        string sign = formula ? symbol.Tex : symbol.Text;
        // A sign written as a word needs a space before a letter that follows.
        if (formula && at < text.Length && char.IsLetter(text[at])) sign += " ";
        return text[..at] + sign + text[at..];
    }

    // ------------------------------------------------------------------ every other setting

    private string _part = "scenes[0]";
    private string _filter = "";

    /// <summary>The parts whose settings can be shown: the scene, what is selected, and what is set for the whole video.</summary>
    public IReadOnlyList<SettingsPart> Parts { get; private set; } = Array.Empty<SettingsPart>();
    public SettingsPart? Part
    {
        get => Parts.FirstOrDefault(p => p.Path == _part) ?? Parts.FirstOrDefault();
        set { if (value is null || value.Path == _part) return; _part = value.Path; ReadSettings(true); }
    }

    public IReadOnlyList<SettingRow> Settings { get; private set; } = Array.Empty<SettingRow>();
    /// <summary>Shows only settings with these words in their name or explanation.</summary>
    public string SettingsFilter { get => _filter; set { if (SetProperty(ref _filter, value)) ReadSettings(true); } }

    private void ReadSettings(bool keep = false)
    {
        if (Root is not { } root) { (Parts, Settings) = (Array.Empty<SettingsPart>(), Array.Empty<SettingRow>()); RaiseSettings(); return; }
        var parts = new List<SettingsPart> { new($"scenes[{_scene - 1}]", T($"Scene {_scene}")) };
        // What the scene is made of ("table", "camera") has a list of its own, then what is selected.
        foreach (var (name, value) in SelectedNode ?? new JsonObject()) if (value is JsonObject) parts.Add(new($"scenes[{_scene - 1}].{name}", T($"Scene {_scene}: {SettingsBook.Spaced(name).ToLowerInvariant()}")));
        if (_selected is { Path: { } path, Word: null } && StudioEdits.Find(root, path) is JsonObject) parts.Add(new(path, _selected.Text));
        parts.Add(new("", T("The whole video")));
        foreach (var name in new[] { "canvas", "voice", "music", "brand", "look", "captionLook", "presenter", "thumbnail", "cards", "encoding" }) if (SettingsBook.Of(root, name).Count > 0) parts.Add(new(name, T("Video: ") + SettingsBook.Spaced(name).ToLowerInvariant()));
        bool same = parts.SequenceEqual(Parts);
        if (!same) Parts = parts;
        if (!keep) _part = _selected is { Path: { } chosen } && parts.Any(p => p.Path == chosen) ? chosen : parts.Any(p => p.Path == _part && !_part.StartsWith("scenes[", StringComparison.Ordinal)) ? _part : parts[0].Path;
        var words = WordSearch.Words(_filter);
        var found = SettingsBook.Of(root, _part).Where(s => WordSearch.Has(words, s.Label, s.About)).ToList();
        // The form stays as it is while it is filled in: each line only takes its new value, so the cursor and the place in the list stay.
        var shown = _part + "\n" + string.Join(",", found.Select(f => f.Name));
        bool stays = shown == _shown;
        if (stays) foreach (var row in Settings) row.Take(found.First(f => f.Name == row.Name));
        else (Settings, _shown) = (found.OrderByDescending(s => s.Given).Select(s => new SettingRow(this, _part, s)).ToList(), shown);
        RaiseSettings(!same, !stays);
    }

    /// <summary>Which settings the form has now.</summary>
    private string? _shown;

    private void RaiseSettings(bool parts = true, bool rows = true)
    {
        if (Settings.Count == 0) _shown = null;
        if (parts) RaisePropertyChanged(nameof(Parts));
        RaisePropertyChanged(nameof(Part));
        RaisePropertyChanged(nameof(OffersFilming));
        if (rows) RaisePropertyChanged(nameof(Settings));
    }

    internal bool Set(string path, Setting setting, string? typed) => Edit(T($"{setting.Label} of {(Parts.FirstOrDefault(p => p.Path == path)?.Name is not { } n ? path : ClickTrail.Core.Text.AppWords.Words.IsEnglish ? char.ToLowerInvariant(n[0]) + n[1..] : n)}"), c => SettingsBook.Set(c, path, setting, typed), $"set:{path}.{setting.Name}");

    internal string? BrowseFor(Setting setting)
    {
        var file = _s.Files.ShowOpenDialog(FileKinds.Of(T("All files"), "*.*"));
        if (file is null) return null;
        // Named from the video's own folder when it is there, so the folder can be moved.
        return _doc?.Path is { } own && Path.GetRelativePath(Path.GetDirectoryName(own)!, file) is { } near && !near.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(near) ? near.Replace('\\', '/') : file;
    }
}

/// <summary>A part of the video whose settings can be shown.</summary>
public sealed record SettingsPart(string Path, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One line of the form of settings.</summary>
public sealed class SettingRow(StudioViewModel owner, string path, Setting setting) : Prism.Mvvm.BindableBase
{
    private Setting _setting = setting;

    public string Name => _setting.Name;
    public string Label => _setting.Label;
    public string? About => _setting.About;
    public SettingKind Kind => _setting.Kind;
    public bool Given => _setting.Given;
    public IReadOnlyList<string> Choices { get; } = setting.Choices.Count == 0 ? setting.Choices : new[] { "" }.Concat(setting.Choices).ToList();
    /// <summary>Shown in an empty field: what it is when nothing is said.</summary>
    public string Usual => _setting.Usual is { Length: < 40 } u ? T($"Usually {u}") : "";
    public bool IsYesNo => _setting.Kind == SettingKind.YesNo;
    public bool IsChoice => _setting.Kind == SettingKind.Choice;
    public bool IsFile => _setting.Kind == SettingKind.File;
    public bool IsPart => _setting.Kind == SettingKind.Part;
    public bool IsLine => !IsYesNo && !IsChoice && !IsPart;
    public override string ToString() => Label;

    public string Value { get => _setting.Value ?? ""; set { if (value != Value) owner.Set(path, _setting, value); } }
    public bool? On { get => _setting.Value is { } v ? v == "true" : _setting.Usual == "true"; set => owner.Set(path, _setting, value == true ? "true" : _setting.Usual == "true" ? "false" : null); }

    public void Browse() { if (owner.BrowseFor(_setting) is { } file) Value = file; }
    public void Clear() => owner.Set(path, _setting, null);

    /// <summary>Takes the value the file has now.</summary>
    internal void Take(Setting now)
    {
        if (now.Value == _setting.Value && now.Kind == _setting.Kind) return;
        _setting = now;
        RaisePropertyChanged(string.Empty);
    }
}
