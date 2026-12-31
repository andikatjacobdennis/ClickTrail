using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>One edit of a video's file: what was done, when, and what the file says after it.</summary>
public sealed record DocumentEdit(string Name, DateTime When, string Text);

/// <summary>What happened to the file outside the editor since it was read or saved.</summary>
public enum OutsideChange
{
    None,
    /// <summary>It was changed, and as nothing was changed here it was read again.</summary>
    Taken,
    /// <summary>It was changed there and here: one of the two has to be chosen.</summary>
    Conflict,
    /// <summary>It is not there any more.</summary>
    Gone,
}

/// <summary>
/// A video's file open for editing. Every edit is a change of its text (comments and layout stay), with a name in the
/// history, and can be undone. The composition is the last text that could be read, so a half-typed line stops nothing.
/// </summary>
public sealed class CompositionDocument
{
    /// <summary>The most edits kept; the oldest go first.</summary>
    public const int Most = 300;
    /// <summary>Edits of the same thing closer together than this count as one (a slider dragged, a word typed).</summary>
    public static readonly TimeSpan Together = TimeSpan.FromSeconds(1.5);

    private readonly List<DocumentEdit> _edits = new();
    private readonly Func<DateTime> _now;
    /// <summary>Tells this document from every other, also while it has no file.</summary>
    internal string Id { get; } = Guid.NewGuid().ToString("N");
    private string _saved;
    private string? _joining;
    /// <summary>What the video names beside itself, now or in an edit before: found again when it is saved elsewhere.</summary>
    private readonly HashSet<string> _beside = new(StringComparer.Ordinal);

    public CompositionDocument(string text, string? path = null, Func<DateTime>? now = null)
    {
        _now = now ?? (() => DateTime.UtcNow);
        _saved = text;
        Path = path is null ? null : System.IO.Path.GetFullPath(path);
        _edits.Add(new DocumentEdit(path is null ? T("New video") : T("Opened"), _now(), text));
        Read();
    }

    /// <summary>Opens a composition's file.</summary>
    public static CompositionDocument Open(string path, Func<DateTime>? now = null) => new(File.ReadAllText(path), path, now);

    /// <summary>A new video with an opening card.</summary>
    public static CompositionDocument New(string title = "My video", Func<DateTime>? now = null) =>
        new(JsonPatch.Written(new JsonObject
        {
            ["schema"] = VideoComposition.SchemaId,
            ["title"] = title,
            ["canvas"] = new JsonObject { ["resolution"] = "Full HD", ["fps"] = 30, ["captions"] = true },
            ["scenes"] = new JsonArray(new JsonObject { ["kind"] = "card", ["title"] = title, ["narration"] = "Welcome.", ["seconds"] = 4 }),
        }, "", true) + "\n", null, now);

    /// <summary>What the file says now.</summary>
    public string Text => _edits[At].Text;
    public string? Path { get; private set; }
    /// <summary>The name to show: the file's, or that of a new video.</summary>
    public string Name => Path is null ? T("New video") : System.IO.Path.GetFileName(Path);

    /// <summary>The last text that could be read, as a composition; null when none could.</summary>
    public VideoComposition? Composition { get; private set; }
    /// <summary>Why the text cannot be read as it is now; null when it can.</summary>
    public string? Problem { get; private set; }

    public bool IsChanged => Text != _saved;

    /// <summary>What was done, the oldest first; <see cref="At"/> is where the video stands in it.</summary>
    public IReadOnlyList<DocumentEdit> Edits => _edits;
    public int At { get; private set; }

    public bool CanUndo => At > 0;
    public bool CanRedo => At < _edits.Count - 1;
    /// <summary>The name of the edit that Undo takes back, and of the one Redo makes again.</summary>
    public string? UndoName => CanUndo ? _edits[At].Name : null;
    public string? RedoName => CanRedo ? _edits[At + 1].Name : null;

    /// <summary>The text changed (an edit, undo, redo, or the file was read again).</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Puts a new text in the place of the one there is. Edits with the same <paramref name="join"/> made in one go are
    /// one step of the history. False when nothing changes.
    /// </summary>
    public bool Put(string name, string text, string? join = null)
    {
        if (text == Text) return false;
        bool joined = join is not null && join == _joining && At == _edits.Count - 1 && At > 0 && _now() - _edits[At].When < Together;
        _edits.RemoveRange(At + 1, _edits.Count - At - 1);
        if (joined) _edits[At] = new DocumentEdit(name, _now(), text);
        else
        {
            _edits.Add(new DocumentEdit(name, _now(), text));
            if (_edits.Count > Most) _edits.RemoveAt(0);
            At = _edits.Count - 1;
        }
        _joining = join;
        Read();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Changes the composition by its nodes; only what is different is written into the file. Throws
    /// <see cref="InvalidDataException"/> while the text cannot be read.
    /// </summary>
    public bool Edit(string name, Action<JsonObject> change, string? join = null)
    {
        var nodes = SceneEdits.Read(Text);
        change(nodes);
        return Put(name, JsonPatch.Toward(Text, nodes), join);
    }

    public void Undo() { if (CanUndo) Go(At - 1); }
    public void Redo() { if (CanRedo) Go(At + 1); }

    /// <summary>Goes to a place in the history: what came after it can still be made again, until something else is changed.</summary>
    public void Go(int edit)
    {
        edit = Math.Clamp(edit, 0, _edits.Count - 1);
        if (edit == At) return;
        At = edit;
        _joining = null;
        Read();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves the file (first beside it, then in its place, so a failure never leaves half a file).</summary>
    public void Save(string? path = null)
    {
        path = path is null ? Path ?? throw new InvalidOperationException(T("The video has no file yet.")) : System.IO.Path.GetFullPath(path);
        // In another folder its pictures and sounds are still the ones beside the old one, also after an Undo.
        string to = System.IO.Path.GetDirectoryName(path)!;
        var there = _beside.Count == 0 || string.Equals(Folder, to, StringComparison.OrdinalIgnoreCase) ? null
            : _edits.Select(e => e with { Text = CompositionFiles.Moved(e.Text, Folder, to, _beside) }).ToList();
        Storage.ResilientIO.WriteText(path, there is null ? Text : there[At].Text);
        bool moved = !string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
        if (there is not null)
        {
            _edits.Clear();
            _edits.AddRange(there);
            _beside.Clear();
        }
        (Path, _saved, _joining) = (path, Text, null);
        if (moved) Read();
    }

    /// <summary>Where names that are not whole paths start.</summary>
    /// <summary>The folder its files are looked for in.</summary>
    public string Folder => Path is null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : System.IO.Path.GetDirectoryName(Path)!;


    /// <summary>
    /// Looks whether the file was changed by something else. When nothing was changed here it is read again (as an edit
    /// that can be undone); otherwise nothing is touched, and <see cref="TakeOutside"/> or <see cref="KeepMine"/> decides.
    /// </summary>
    public OutsideChange Look()
    {
        if (Path is null) return OutsideChange.None;
        if (!File.Exists(Path)) return OutsideChange.Gone;
        string there;
        try { there = File.ReadAllText(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return OutsideChange.None; }   // being written: asked again later
        if (there == _saved) return OutsideChange.None;
        if (IsChanged && there != Text) return OutsideChange.Conflict;
        Take(there);
        return OutsideChange.Taken;
    }

    /// <summary>Reads the file as it is now; what was changed here can be brought back with Undo.</summary>
    public void TakeOutside() { if (Path is not null && File.Exists(Path)) Take(File.ReadAllText(Path)); }

    /// <summary>Keeps what is here: saving writes over the change made outside.</summary>
    public void KeepMine() { if (Path is not null && File.Exists(Path)) _saved = File.ReadAllText(Path); }

    private void Take(string there)
    {
        _saved = there;
        _joining = null;
        Put(T("Changed outside"), there);
    }

    private void Read()
    {
        try
        {
            var c = VideoComposition.FromJson(Text);
            _beside.UnionWith(CompositionFiles.Beside(c));
            c.ResolvePaths(Folder);
            (Composition, Problem) = (c, null);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { Problem = ex.Message; }
    }
}

/// <summary>Changes that were not saved, kept in case ClickTrail or the computer stops.</summary>
/// <param name="Path">The video's file; null for a new video that has none.</param>
/// <param name="File">The draft's own file.</param>
public sealed record Draft(string? Path, DateTime When, string Text, string File);

/// <summary>Keeps what is being written every few seconds, apart from the video's own file, until it is saved.</summary>
public sealed class DraftStore(string folder)
{
    public static string DefaultFolder => Path.Combine(ClickTrail.Core.Storage.AppPaths.Root, "Drafts");

    private string Place(string path) => Path.Combine(folder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..24].ToLowerInvariant() + ".draft");

    /// <summary>The file that the draft of a document is kept in. Each new video has one of its own, so two of them never share it.</summary>
    public string FileOf(CompositionDocument document) => document.Path is { } path ? Place(path) : Path.Combine(folder, "new-" + document.Id + ".draft");

    private readonly object _gate = new();
    /// <summary>The draft that is written on the side. Whoever looks for one or lets one go waits for it first.</summary>
    private Task<bool> _writing = Task.FromResult(true);

    /// <summary>Keeps the document as it is now; a saved one needs no draft. A full disk is no reason to stop the writer.</summary>
    public bool Keep(CompositionDocument document, DateTime? now = null) => KeepAsync(document, now).GetAwaiter().GetResult();

    /// <summary>The same on the side: a draft has to be on the disk to be worth something, and nobody who writes should wait for a busy one.</summary>
    public Task<bool> KeepAsync(CompositionDocument document, DateTime? now = null)
    {
        if (!document.IsChanged) { Forget(document); return Task.FromResult(false); }
        string file = FileOf(document), text = new JsonObject
        {
            ["path"] = document.Path, ["when"] = (now ?? DateTime.UtcNow).ToString("O", System.Globalization.CultureInfo.InvariantCulture), ["text"] = document.Text,
        }.ToJsonString();
        lock (_gate) return _writing = _writing.ContinueWith(_ => Write(file, text), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private bool Write(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Storage.ResilientIO.WriteText(file, text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Settle()
    {
        Task writing;
        lock (_gate) writing = _writing;
        Task.WaitAny(writing);
    }

    /// <summary>Lets the draft of a video go: it was saved, or its changes are not wanted.</summary>
    public void Forget(CompositionDocument document) => Delete(FileOf(document));
    public void Forget(string path) => Delete(Place(path));
    public void Forget(Draft draft) => Delete(draft.File);
    /// <summary>The same by the draft's own file, for a video that got another name since.</summary>
    public void Drop(string file) => Delete(file);

    private void Delete(string file)
    {
        Settle();
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The draft of a video, when it says something else than its file.</summary>
    public Draft? Of(string path)
    {
        Settle();
        return Read(Place(path)) is { } d && Differs(d) ? d : null;
    }

    /// <summary>Every draft left behind, the newest first: what was not saved when ClickTrail stopped.</summary>
    public IReadOnlyList<Draft> All()
    {
        Settle();
        try
        {
            if (!Directory.Exists(folder)) return Array.Empty<Draft>();
            return Directory.EnumerateFiles(folder, "*.draft").Select(Read).OfType<Draft>().Where(Differs).OrderByDescending(d => d.When).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<Draft>(); }
    }

    private static bool Differs(Draft d)
    {
        try { return d.Path is null || !File.Exists(d.Path) || File.ReadAllText(d.Path) != d.Text; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static Draft? Read(string file)
    {
        try
        {
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o || (string?)o["text"] is not { } text) return null;
            return new Draft((string?)o["path"], DateTime.Parse((string?)o["when"] ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind), text, file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException) { return null; }
    }
}
