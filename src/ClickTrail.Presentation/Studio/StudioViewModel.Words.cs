using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using Prism.Mvvm;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;

namespace ClickTrail.Presentation.Studio;

/// <summary>A stretch of words that are selected: of one scene, from its word <paramref name="First"/> (from 0).</summary>
public sealed record WordRange(int Scene, int First, int Count);

/// <summary>One word of the transcript, and the scene it belongs to.</summary>
public sealed class TranscriptWord(string text, int scene, int word, double start, double end, bool filler) : BindableBase
{
    private bool _said, _chosen;
    public string Text => text;
    /// <summary>The scene's number, from 1.</summary>
    public int Scene => scene;
    /// <summary>Which of the scene's words, from 0.</summary>
    public int Word => word;
    /// <summary>When it is said, in seconds of the video.</summary>
    public double Start => start;
    public double End => end;
    /// <summary>It says nothing, as "um" does.</summary>
    public bool IsFiller => filler;
    public bool IsSaid { get => _said; set => SetProperty(ref _said, value); }
    public bool IsChosen { get => _chosen; set => SetProperty(ref _chosen, value); }
}

/// <summary>A scene of the transcript with its words.</summary>
public sealed record TranscriptScene(int Number, string Heading, string Time, IReadOnlyList<TranscriptWord> Words, bool Recorded)
{
    public bool IsSilent => Words.Count == 0;
}

/// <summary>Something the check found, that a click goes to.</summary>
public sealed record StudioFinding(string Text, string Where, double? At, int? Scene)
{
    public bool HasPlace => At is not null;
    /// <summary>What a screen reader says.</summary>
    public string Told => Where.Length == 0 ? Text : $"{Text} {Where}";
}

/// <summary>A group of findings: its name, and what is said when nothing was found.</summary>
public sealed record FindingGroup(string Name, IReadOnlyList<StudioFinding> Found, string None)
{
    public bool IsGood => Found.Count == 0;
    public string Count => Found.Count == 0 ? "✓" : Found.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>Something to tidy in the narration, ticked when it is to be taken out.</summary>
public sealed class TidyRow(TidyFinding finding, string text, string where) : BindableBase
{
    private bool _take = finding.Kind != "filler";
    internal TidyFinding Finding => finding;
    public string Text => text;
    public string Where => where;
    public int Scene => finding.Scene;
    public bool Take { get => _take; set => SetProperty(ref _take, value); }
}

public sealed partial class StudioViewModel
{
    // ------------------------------------------------------------------ the transcript

    private WordRange? _words;

    public IReadOnlyList<TranscriptScene> Transcript { get; private set; } = Array.Empty<TranscriptScene>();
    /// <summary>The words that are selected, which Delete takes out.</summary>
    public WordRange? SelectedWords => _words;
    public string SelectedWordsText
    {
        get
        {
            if (_words is not { } w || Transcript.FirstOrDefault(s => s.Number == w.Scene)?.Words is not { } all || w.First >= all.Count) return "";
            string first = all[w.First].Text, last = all[Math.Min(all.Count, w.First + w.Count) - 1].Text;
            return T(w.Count, $"\u201C{first}\u201D is selected. Delete takes it out of the text and of the voice.", $"{w.Count} words are selected, from \u201C{first}\u201D to \u201C{last}\u201D. Delete takes them out of the text and of the voice.");
        }
    }

    private void ReadTranscript()
    {
        var made = new List<TranscriptScene>();
        if (Laid is { } t && Tracks is { } tracks)
        {
            var words = tracks.Items.Where(x => x.Track == StudioTrack.Words && x.Word is not null).ToLookup(x => x.Place);
            var fillers = RecordingEdits.FillersOf(t.Composition.Language);
            for (int i = 0; i < t.Composition.Scenes.Count; i++)
                if (t.NumberOf(i) is { } number)
                    made.Add(new TranscriptScene(number, $"{number}. {StudioTimeline.NameOf(t.Composition.Scenes[i])}", Clock(t.Starts[i], false),
                        words[i].OrderBy(x => x.Word).Select(x => new TranscriptWord(x.Text, number, x.Word!.Value, x.Start, x.End, RecordingEdits.IsFiller(x.Text, fillers))).ToList(), _preview?.Recordings.ContainsKey(i) == true));
        }
        Transcript = made;
        _said = null;
        _words = null;
        RaisePropertyChanged(nameof(Transcript));
        RaiseWords();
        MarkSaid();
    }

    private TranscriptWord? _said;

    /// <summary>Marks the word that is heard now.</summary>
    private void MarkSaid()
    {
        double at = _shuttle.At;
        if (_said is { } now && at >= now.Start && at < now.End) return;
        var said = Transcript.SelectMany(s => s.Words).LastOrDefault(w => w.Start <= at + 0.001);
        if (said is not null && at > said.End + 0.4) said = null;
        if (said == _said) return;
        if (_said is not null) _said.IsSaid = false;
        _said = said;
        if (said is not null) said.IsSaid = true;
    }

    /// <summary>Selects words from one to another (of the same scene; of two, up to the end of the first's), and goes to the first.</summary>
    public void SelectWords(TranscriptWord from, TranscriptWord to)
    {
        if (to.Scene < from.Scene || to.Scene == from.Scene && to.Word < from.Word) (from, to) = (to, from);
        var scene = Transcript.FirstOrDefault(s => s.Number == from.Scene);
        if (scene is null) return;
        int last = to.Scene == from.Scene ? to.Word : scene.Words.Count - 1;
        foreach (var w in Transcript.SelectMany(s => s.Words)) w.IsChosen = w.Scene == from.Scene && w.Word >= from.Word && w.Word <= last;
        _words = new WordRange(from.Scene, from.Word, last - from.Word + 1);
        RaiseWords();
        JumpInto(from.Start);
    }

    /// <summary>Of the words that are selected with keys, the one that the keys move, and the one that stays. From 0.</summary>
    private (int Moves, int Stays)? _wordKeys;

    /// <summary>
    /// The words with keys: Left and Right to the word before and after, Up and Down to the scene before and after, Home and End to the
    /// first and last word of the scene. With Shift the selection grows from where it was.
    /// </summary>
    public bool PressWord(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys held)
    {
        bool more = held == System.Windows.Input.ModifierKeys.Shift;
        if (held != System.Windows.Input.ModifierKeys.None && !more) return false;
        if (key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or System.Windows.Input.Key.Up or System.Windows.Input.Key.Down or System.Windows.Input.Key.Home or System.Windows.Input.Key.End)) return false;
        if (_words is not { } now) { StartWords(); return true; }
        var spoken = Transcript.Where(s => !s.IsSilent).ToList();
        int scene = spoken.FindIndex(s => s.Number == now.Scene);
        if (scene < 0) return true;
        var words = spoken[scene].Words;
        // After the mouse, the keys go on from the end of what it selected.
        var (moves, stays) = _wordKeys is { } k && Math.Min(k.Moves, k.Stays) == now.First && Math.Abs(k.Moves - k.Stays) == now.Count - 1 ? k : (now.First + now.Count - 1, now.First);
        int to = key switch
        {
            System.Windows.Input.Key.Left => moves - 1,
            System.Windows.Input.Key.Right => moves + 1,
            System.Windows.Input.Key.Home => 0,
            System.Windows.Input.Key.End => words.Count - 1,
            _ => moves,
        };
        if (more)
        {
            // A selection stays in its scene, as a recording does.
            if (key is System.Windows.Input.Key.Up) to = 0; else if (key is System.Windows.Input.Key.Down) to = words.Count - 1;
            to = Math.Clamp(to, 0, words.Count - 1);
        }
        else if (key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down || to < 0 || to >= words.Count)
        {
            int other = scene + (key is System.Windows.Input.Key.Up || to < 0 ? -1 : 1);
            if (other < 0 || other >= spoken.Count) return true;
            words = spoken[other].Words;
            to = to < 0 ? words.Count - 1 : 0;
        }
        if (!more) stays = to;
        SelectWords(words[Math.Min(to, stays)], words[Math.Max(to, stays)]);
        _wordKeys = (to, stays);
        return true;
    }

    /// <summary>Begins with the word that is heard at this moment, or the next one that is said.</summary>
    public void StartWords()
    {
        if (_words is not null) return;
        var all = Transcript.SelectMany(s => s.Words).ToList();
        if ((_said ?? all.FirstOrDefault(w => w.End > _shuttle.At) ?? all.LastOrDefault()) is not { } word) return;
        SelectWords(word, word);
        _wordKeys = (word.Word, word.Word);
    }

    /// <summary>The word the keys stand on, for the list to be moved to it.</summary>
    public TranscriptScene? WordScene => _words is { } w ? Transcript.FirstOrDefault(s => s.Number == w.Scene) : null;

    public void ClearWords()
    {
        foreach (var w in Transcript.SelectMany(s => s.Words)) w.IsChosen = false;
        _words = null;
        RaiseWords();
    }

    private void RaiseWords()
    {
        RaisePropertyChanged(nameof(SelectedWords));
        RaisePropertyChanged(nameof(SelectedWordsText));
    }

    /// <summary>Takes words out of the narration, and out of your own recording of it, or of the recorded screen in which they are said.</summary>
    public bool DeleteWords(int scene, int first, int count)
    {
        if (!IsLaid || Laid is not { } t || !Enumerable.Range(0, t.Composition.Scenes.Count).Any(i => t.NumberOf(i) == scene)) return false;
        return Edit(T(count, $"Delete a word of scene {scene}", $"Delete {count} words of scene {scene}"), c => StudioEdits.DeleteWords(c, scene, first, count, t, _preview?.Recordings));
    }

    // ------------------------------------------------------------------ filler words and long pauses

    public IReadOnlyList<TidyRow> TidyRows { get; private set; } = Array.Empty<TidyRow>();
    public bool HasTidyRows => TidyRows.Count > 0;
    /// <summary>What was looked for and not found.</summary>
    public string? TidyText { get; private set; }
    private const double LongPause = 0.8;
    private IReadOnlyDictionary<int, PcmAudio>? _timed;   // the recordings whose words have times, while something can be taken out of them

    private async Task TidyAsync()
    {
        if (_doc?.Composition is not { } c) return;
        Tab = StudioTab.Words;
        TidyText = T("Listening...");
        RaiseTidy();
        try
        {
            (var found, bool recordings, _timed) = await Task.Run(() => _s.Studio.Tidy(c, LongPause, _closing.Token));
            TidyRows = found.Select(f => new TidyRow(f, f.Kind switch
            {
                "pause" => T($"A pause of {f.To - f.From + LongPause:0.0} s, made {LongPause:0.0} s"),
                "filler" => T($"A sound of {f.To - f.From:0.0} s that may be an \"um\""),
                _ => $"\"{f.Text}\"",
            }, T($"Scene {f.Scene}") + (f.To > f.From ? T($", {f.From:0.0} s into the recording") : ""))).ToList();
            TidyText = found.Count == 0 ? RecordingTidy.Report(found, LongPause, recordings) : null;
        }
        catch (Exception ex) when (Usual(ex)) { TidyText = ex.Message; }
        RaiseTidy();
    }

    private void RaiseTidy() { foreach (var name in new[] { nameof(TidyRows), nameof(HasTidyRows), nameof(TidyText) }) RaisePropertyChanged(name); }

    /// <summary>Takes out what is ticked.</summary>
    public bool TakeTidied()
    {
        if (_doc is null) return false;
        var taken = TidyRows.Where(r => r.Take).Select(r => r.Finding).ToList();
        if (taken.Count == 0) return false;
        try
        {
            bool done = _doc.Put(T(taken.Count, "Tidy one thing in the narration", $"Tidy {taken.Count} things in the narration"), RecordingTidy.Take(_doc.Text, taken, LongPause, _timed, _doc.Composition?.Voice));
            ForgetTidied();
            return done;
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); return false; }
    }

    public void ForgetTidied() { (TidyRows, TidyText, _timed) = (Array.Empty<TidyRow>(), null, null); RaiseTidy(); }

    // ------------------------------------------------------------------ the check

    public IReadOnlyList<FindingGroup> Findings { get; private set; } = Array.Empty<FindingGroup>();
    public bool IsChecking { get; private set; }
    public bool HasFindings => Findings.Count > 0;
    /// <summary>How many things there are to look at, and whether the video was changed since.</summary>
    public string CheckText { get; private set; } = T("Checks the pace, the time there is to read, colours, spelling, private details and more, before the video is made.");
    private string? _checkedText;

    private async Task CheckAsync()
    {
        if (_doc?.Composition is not { } c) return;
        Tab = StudioTab.Checks;
        IsChecking = true;
        var text = _doc.Text;
        CheckText = T("Checking...");
        RaiseFindings();
        try
        {
            // With the voice, times are exact; what is read is kept, so this costs little when the preview has read it.
            var found = await Task.Run(() => _s.Studio.Checked(c, _voice && _preview?.Spoken == true, _closing.Token));
            if (_doc is null || _over) return;
            var groups = new List<FindingGroup>();
            if (found.Problems.Count > 0) groups.Add(new FindingGroup(T("To put right first"), found.Problems.Select(p => new StudioFinding(p, "", null, null)).ToList(), ""));
            foreach (var s in found.Sections)
                groups.Add(new FindingGroup(s.Name, s.Found.Select(n =>
                {
                    if (found.Timeline is not { } t || n.Scene is null && n.At is null) return new StudioFinding(n.Text, "", null, null);
                    var (time, place) = CheckPage.When(n, t);
                    return new StudioFinding(n.Text, t.NumberOf(place) is { } number ? T($"Scene {number}, {Clock(time, false)}") : Clock(time, false), time, t.NumberOf(place));
                }).ToList(), s.None));
            Findings = groups.OrderBy(g => g.IsGood).ToList();
            _checkedText = text;
            int many = groups.Sum(g => g.Found.Count);
            string length = found.Length;
            CheckText = (length.Length == 0 ? many == 0 ? T("Nothing to change.") : T(many, "One thing to look at.", $"{many} things to look at.")
                : many == 0 ? T($"Nothing to change in {length}.") : T(many, $"One thing to look at in {length}.", $"{many} things to look at in {length}.")) + (found.Notes.Count > 0 ? " " + string.Join(" ", found.Notes) : "");
        }
        catch (Exception ex) when (Usual(ex)) { CheckText = ex.Message; }
        finally { IsChecking = false; RaiseFindings(); Refresh(); }
    }

    /// <summary>True when the video is not as it was when it was checked.</summary>
    public bool IsCheckOld => _checkedText is not null && _doc?.Text != _checkedText;

    private void RaiseFindings() { foreach (var name in new[] { nameof(Findings), nameof(HasFindings), nameof(CheckText), nameof(IsChecking), nameof(IsCheckOld) }) RaisePropertyChanged(name); }

    private void ClearFindings()
    {
        (Findings, _checkedText) = (Array.Empty<FindingGroup>(), null);
        CheckText = T("Checks the pace, the time there is to read, colours, spelling, private details and more, before the video is made.");
        RaiseFindings();
        ForgetTidied();
    }

    /// <summary>Goes to what was found.</summary>
    public void GoTo(StudioFinding finding)
    {
        if (finding.At is not { } at) return;
        _shuttle.Stop();
        Sound();
        if (finding.Scene is { } scene) SelectScene(scene, false);
        if (finding.Scene is not null && ScenePlace is >= 0 and var place) JumpInScene(place, at - Laid!.Starts[place]); else JumpTo(at);
    }

    // ------------------------------------------------------------------ ready-made scenes

    private string _gallery = "";
    public string GalleryFilter { get => _gallery; set { if (SetProperty(ref _gallery, value)) RaisePropertyChanged(nameof(Gallery)); } }
    public IReadOnlyList<GalleryScene> Gallery
    {
        get
        {
            var words = WordSearch.Words(_gallery);
            return SceneGallery.All.Select(g => g.InWords()).Where(g => WordSearch.Has(words, g.Name, g.About, g.Group)).ToList();
        }
    }

    // ------------------------------------------------------------------ the history

    public IReadOnlyList<HistoryRow> Edits { get; private set; } = Array.Empty<HistoryRow>();
    public IReadOnlyList<VersionRow> Kept { get; private set; } = Array.Empty<VersionRow>();
    public bool HasKept => Kept.Count > 0;
    public string UndoTip => _doc?.UndoName is { } name ? T("Undo: ") + name : T("Undo");
    public string RedoTip => _doc?.RedoName is { } name ? T("Redo: ") + name : T("Redo");

    private void ReadEdits()
    {
        // The newest first, as it is the one looked for.
        Edits = _doc is null ? Array.Empty<HistoryRow>() : _doc.Edits.Select((e, k) => new HistoryRow(k, e.Name, e.When.ToLocalTime().ToString("T", System.Globalization.CultureInfo.CurrentCulture), k == _doc.At, k > _doc.At)).Reverse().ToList();
        foreach (var name in new[] { nameof(Edits), nameof(UndoTip), nameof(RedoTip), nameof(IsCheckOld) }) RaisePropertyChanged(name);
    }

    private void ReadVersions()
    {
        Kept = _doc?.Path is not { } path ? Array.Empty<VersionRow>()
            : _s.Versions.Of(path).Reverse().Select(v => new VersionRow(v.Number, v.When.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), v.File)).ToList();
        RaisePropertyChanged(nameof(Kept));
        RaisePropertyChanged(nameof(HasKept));
    }

    /// <summary>Goes back (or on) to how the video was after an edit.</summary>
    public void GoToEdit(HistoryRow row) => _doc?.Go(row.Index);

    /// <summary>Brings a version back that was saved before; it is an edit like any other, so it can be undone.</summary>
    public bool BringBack(VersionRow version)
    {
        if (_doc is null) return false;
        try { return _doc.Put(T($"Back to version {version.Number}"), File.ReadAllText(version.File)); }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); return false; }
    }
}

/// <summary>One edit in the history.</summary>
public sealed record HistoryRow(int Index, string Name, string When, bool IsNow, bool IsUndone)
{
    /// <summary>What a screen reader says: also what is only seen by how the row is written.</summary>
    public string Told => $"{Name}, {When}" + (IsNow ? T(", the video as it is now") : IsUndone ? T(", undone") : "");
    public override string ToString() => Told;
}

/// <summary>A version that was saved before.</summary>
public sealed record VersionRow(int Number, string When, string File)
{
    public string Told => T($"Version {Number}, {When}");
    public override string ToString() => Told;
}
