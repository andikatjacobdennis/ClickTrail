using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Recording;

/// <summary>The place where letters are written, at one moment.</summary>
/// <param name="Key">The same for the same field, as long as it is there.</param>
/// <param name="Text">What stands in it; null when it cannot be read, and always for a password field.</param>
public sealed record FieldReading(string Key, string? Text)
{
    public string? Name { get; init; }
    public string? Id { get; init; }
    public string? ControlType { get; init; }
    public PixelRect? Place { get; init; }
    public bool IsPassword { get; init; }
    /// <summary>It can hold many lines: only what was typed into it is kept, not all that stands in it.</summary>
    public bool IsLong { get; init; }
    /// <summary>It is a page to write on, where Enter and Tab are part of the text.</summary>
    public bool IsDocument { get; init; }
    /// <summary>The text is only the part around the place where letters are written, because the whole would be too much.</summary>
    public bool IsPart { get; init; }
    /// <summary>Letters are written there. On a button or a list they are commands.</summary>
    public bool TakesText { get; init; } = true;
}

/// <summary>What a window shows: its text when the program tells it, and where on the screen that is.</summary>
public sealed record ShownScreen(string? Text, PixelRect? Place);

/// <summary>Reads text out of other programs' windows; used only for what the user turned on.</summary>
public interface IShownTextReader
{
    /// <summary>
    /// The place in this window that has the keyboard; null when the keyboard is somewhere else, or when the program does
    /// not say. A password field is told without asking for its text.
    /// </summary>
    Task<FieldReading?> ReadFieldAsync(long window);

    /// <summary>A field that was read before, wherever the keyboard is now; null when it is gone.</summary>
    Task<FieldReading?> ReadAgainAsync(string key);

    /// <summary>What can be seen in a terminal or code editor.</summary>
    /// <param name="text">Whether the text is wanted, or only its place.</param>
    Task<ShownScreen?> ReadShownAsync(long window, bool text);
}

/// <summary>What came of typing: the field, and the text when it may and can be kept.</summary>
/// <param name="Note">Why there is no text.</param>
public sealed record TypedField(string? Name, string? Id, string? ControlType, PixelRect? Place, string? Text, string? Note = null);

/// <summary>
/// Follows typing by looking at the field that has the keyboard, for as long as keys are pressed and once more afterwards.
/// The keys themselves are never put together: what is kept is what stands in the field in the end, with every correction.
/// </summary>
/// <param name="now">The clock's time, in its own units.</param>
/// <param name="perMs">How many of these units a millisecond has.</param>
/// <param name="isSecret">Whether the user said that what stands in this field is not to be seen.</param>
internal sealed class TypingNotes(IShownTextReader reader, Func<long> now, double perMs, Func<FieldReading, WindowTarget, bool>? isSecret = null)
{
    internal const string SecretNote = TargetNamePolicy.SecretNote;
    internal const string UnreadNote = "what was typed could not be read";

    // All in milliseconds. A reading is made soon after a key, and it counts as the finished text when it began this long
    // after the last key: a program needs a moment to put a letter into its field.
    private const int Soon = 45, Sure = 40, Settled = 15;
    private const int AfterKeys = 260, AfterAction = 500, FirstAfterAction = 70, ShortRest = 60, LongRest = 1500;

    /// <summary>Fewer keys than this in a place that cannot be read are taken as commands.</summary>
    private const int FewKeys = 3;

    private static readonly HashSet<string> Inside = new(StringComparer.Ordinal)
    {
        "Left", "Right", "Home", "End", "Delete", "Shift+Left", "Shift+Right", "Shift+Home", "Shift+End", "Ctrl+Left", "Ctrl+Right",
        "Ctrl+Shift+Left", "Ctrl+Shift+Right", "Ctrl+Backspace", "Ctrl+Delete",
    };

    private readonly object _gate = new();
    private Typing? _typing;
    private readonly List<(FieldReading Field, long Done)> _calm = new();   // how the field stood before anything was typed
    private long _calmFrom, _window;
    private long _latest, _due, _wanted, _until;   // when the latest reading began, when the next one is due, one that nothing came after, and until when
    private bool _looking;

    private sealed class Typing(long start, WindowTarget target)
    {
        public readonly long Start = start;
        public readonly WindowTarget Target = target;
        public long LastKey = start, End = long.MaxValue;
        public int Keys;
        /// <summary>How many letters should stand there; null when that cannot be said.</summary>
        public int? Letters = 0;
        public readonly List<Entry> Fields = new();
    }

    private sealed class Entry(FieldReading? before)
    {
        public readonly FieldReading? Before = before;
        /// <summary>The latest readings, oldest first, with the times when each began and was done.</summary>
        public readonly List<(FieldReading Field, long At, long Done)> Seen = new();
        public string Key => Seen[0].Field.Key;
    }

    private long Ms(int ms) => (long)(ms * perMs);

    /// <summary>Whether something is being typed in this window.</summary>
    public bool IsIn(WindowTarget target) { lock (_gate) return _typing?.Target.Handle == target.Handle; }

    /// <summary>
    /// Whether these keys belong to the text that is being typed: they move in it, delete in it or begin a new line. What came
    /// of them can be read in the field, so they are no step of their own.
    /// </summary>
    /// <param name="terminal">Enter runs a command there.</param>
    public bool Takes(string? keys, WindowTarget? target, bool terminal)
    {
        if (keys is null || target is null) return false;
        lock (_gate)
        {
            if (_typing is not { } typing || typing.Target.Handle != target.Handle) return false;
            if (Inside.Contains(keys)) return true;
            if (terminal || typing.Fields.LastOrDefault()?.Seen[^1].Field is not { } field) return false;
            return (field.IsLong && keys == "Shift+Enter") || (field.IsDocument && keys is "Enter" or "Tab" or "Shift+Tab");
        }
    }

    /// <summary>A key that writes, deletes or moves in a text was pressed in this window.</summary>
    /// <param name="letters">How many letters more there are after it: 1, or -1 for one that is deleted; null when that cannot be said.</param>
    public void Key(long at, WindowTarget target, int? letters = 1)
    {
        lock (_gate)
        {
            _typing ??= new Typing(at, target);
            _typing.LastKey = Math.Max(_typing.LastKey, at);
            _typing.Keys++;
            _typing.Letters += letters;
            Look(target.Handle, at, Soon, AfterKeys);
        }
    }

    /// <summary>Something else was done: what the field with the keyboard shows afterwards is where typing would begin.</summary>
    public void Calm(WindowTarget target)
    {
        lock (_gate)
        {
            _calm.Clear();
            _calmFrom = now();
            _due = 0;
            Look(target.Handle, _calmFrom, FirstAfterAction, AfterAction);
        }
    }

    /// <summary>
    /// Typing is over, because something else was done at this time. Gives the window, when typing began, and what came of
    /// it: null when nothing was typed, or when it changed nothing.
    /// </summary>
    public (WindowTarget Target, long Start, Task<TypedField?> Field)? End(long at)
    {
        Typing typing;
        lock (_gate)
        {
            if (_typing is null) return null;
            (typing, _typing) = (_typing, null);
            // The first letters went where the keyboard was before. That field may not have been read since: it handed the
            // keyboard on, or all was typed at once, as a scanner for barcodes does.
            if (_calm.LastOrDefault(c => c.Done <= typing.Start) is { Field: not null } calm && typing.Fields.All(e => e.Key != calm.Field.Key))
            {
                var entry = new Entry(calm.Field);
                entry.Seen.Add((calm.Field, calm.Done, calm.Done));
                typing.Fields.Insert(0, entry);
            }
            _calm.Clear();
            _calmFrom = Math.Max(_calmFrom, at);
            typing.End = at;
        }
        return (typing.Target, typing.Start, FinishAsync(typing));
    }

    /// <summary>Has the field read after a moment and again until some time later. Called inside the lock.</summary>
    private void Look(long window, long from, int first, int most)
    {
        _window = window;
        _wanted = from + Ms(first);
        // A reading that is due is not put off by further keys: a small field may have handed the keyboard on by then.
        _due = _due > _latest ? Math.Min(_due, _wanted) : _wanted;
        _until = from + Ms(most);
        if (_looking) return;
        _looking = true;
        _ = Task.Run(LookAsync);
    }

    private async Task LookAsync()
    {
        long rest = 0;
        while (true)
        {
            Typing? typing;
            long window, at, wait;
            lock (_gate)
            {
                at = now();
                if (at > _until && _latest >= _wanted) { _looking = false; return; }
                (typing, window) = (_typing, _window);
                wait = Math.Max(rest, _due) - at;
                if (wait <= 0)
                {
                    _latest = at;
                    if (_wanted > at) _due = _wanted;   // keys were pressed since then: once more after the last of them
                }
            }
            if (wait > 0) { await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait / perMs))).ConfigureAwait(false); continue; }
            var field = await TakeAsync(() => reader.ReadFieldAsync(window)).ConfigureAwait(false);
            lock (_gate)
            {
                long done = now();
                // At most a fifth of the time is spent on it, however slow the program is with its answers.
                rest = done + Math.Clamp((done - at) * 4, Ms(ShortRest), Ms(LongRest));
                if (field is not null) Note(typing, field, at, done);
            }
        }
    }

    private static async Task<FieldReading?> TakeAsync(Func<Task<FieldReading?>> read)
    {
        try { return await read().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    /// <summary>Called inside the lock.</summary>
    private void Note(Typing? typing, FieldReading field, long at, long done)
    {
        if (typing is null)
        {
            // A letter may be in it already when typing began while the field was being read.
            if (_typing is not null || at < _calmFrom) return;
            _calm.Add((field, done));
            if (_calm.Count > 6) _calm.RemoveAt(0);
            return;
        }
        if (done > typing.End) return;
        if (typing.Fields.LastOrDefault(e => e.Key == field.Key) is not { } entry)
        {
            entry = new Entry(_calm.LastOrDefault(c => c.Field.Key == field.Key && c.Done <= typing.Start).Field);
            typing.Fields.Add(entry);
        }
        entry.Seen.Add((field, at, done));
        if (entry.Seen.Count > 12) entry.Seen.RemoveAt(0);
    }

    private async Task<TypedField?> FinishAsync(Typing typing)
    {
        List<Entry> ask;
        lock (_gate)
        {
            // The key that ended it was pressed a little before it was handled here: later readings may show what it did.
            foreach (var e in typing.Fields) e.Seen.RemoveAll(s => s.Done > typing.End);
            typing.Fields.RemoveAll(e => e.Seen.Count == 0);
            ask = typing.Fields.Where(e => e.Seen[^1].Field is { TakesText: true, IsPassword: false }
                && (!ReferenceEquals(e, typing.Fields[^1]) || !e.Seen.Any(s => s.At >= typing.LastKey + Ms(Sure) && s.Field.Text is not null))).ToList();
        }
        var again = new Dictionary<Entry, FieldReading?>();
        foreach (var e in ask) again[e] = await TakeAsync(() => reader.ReadAgainAsync(e.Key)).ConfigureAwait(false);
        return Result(typing, again);
    }

    private static string? Latest(Entry entry, long from) => entry.Seen.LastOrDefault(s => s.At >= from && s.Field.Text is { Length: > 0 }).Field?.Text;

    private TypedField? Result(Typing typing, IReadOnlyDictionary<Entry, FieldReading?> again)
    {
        if (typing.Fields.Count == 0) return typing.Keys < FewKeys ? null : new TypedField(null, null, null, null, null, UnreadNote);
        var parts = new List<TypedField>();
        foreach (var e in typing.Fields)
            if (Of(typing, e, again.GetValueOrDefault(e), ReferenceEquals(e, typing.Fields[^1])) is { } part) parts.Add(part);
        // Nothing changed in any of them: letters were commands there, or everything was taken back.
        if (parts.Count == 0) return null;
        if (parts.Count == 1) return parts[0];
        // Boxes that hand the keyboard on by themselves (day, month, year) are one text. One of them may have been filled
        // before anything was seen of it: then letters are missing, and a text without them would be wrong.
        var note = parts.Select(p => p.Note).FirstOrDefault(n => n is not null) ?? (parts.Sum(p => p.Text!.Length) < typing.Letters ? UnreadNote : null);
        return parts[0] with
        {
            Text = note is null ? string.Join(' ', parts.Select(p => p.Text)) : null, Note = note,
            Place = parts.Select(p => p.Place).Aggregate((a, b) => a is { } x && b is { } y ? x.Union(y) : a ?? b),
        };
    }

    /// <summary>What was typed into one field; null when it is as it was.</summary>
    /// <param name="again">What it showed when it was asked once more at the end.</param>
    /// <param name="last">It had the keyboard until the end. The others gave it away by themselves, with their last letter.</param>
    private TypedField? Of(Typing typing, Entry entry, FieldReading? again, bool last)
    {
        var field = again ?? entry.Seen[^1].Field;
        if (!field.TakesText) return null;
        var all = entry.Seen.Select(s => s.Field).Append(field).ToList();
        if (entry.Before is not null) all.Add(entry.Before);

        string? text = last ? Latest(entry, typing.LastKey + Ms(Sure)) : null;
        if (text is null && again?.Text is { Length: > 0 } asked) text = asked;
        if (text is null && last) text = Latest(entry, typing.LastKey + Ms(Settled));

        var made = new TypedField(NameOf(all), field.Id, field.ControlType, field.Place, null);
        if (all.Any(f => f.IsPassword)) return made with { Note = TargetNamePolicy.PasswordNote };
        if (all.Any(f => SecretNames.Says(f.Name, f.Id) || isSecret?.Invoke(f, typing.Target) == true)) return made with { Note = SecretNote };
        string? before = entry.Before?.Text;
        var unread = typing.Keys < FewKeys && all.All(f => f.Text is null) ? null : made with { Note = UnreadNote };
        // It was empty when the typing was over, or never anything but what it had been.
        if (text is null) return last && again is null && entry.Seen[^1].Field.Text is "" || all.All(f => f.Text is { } t && (t.Length == 0 || t == before)) ? null : unread;
        if (text == before) return null;
        if (!field.IsLong) return text.Trim().Length == 0 ? null : made with { Text = text };

        if (before is null) return field.IsPart || text.Length > KeptText.ShortLength || text.Contains('\n') ? unread : text.Trim().Length == 0 ? null : made with { Text = text };
        var written = !field.IsPart && !entry.Before!.IsPart ? Written(before, text) : Aligned(before, text) is var (was, now) ? Written(was, now) : null;
        // Far more than the keys can have made: the page changed by itself.
        if (written is null || written.Length > 200 + typing.Keys * 12) return unread;
        return written.Trim().Length == 0 ? null : made with { Text = written };
    }

    /// <summary>The field's name, unless the program puts the text into it.</summary>
    private static string? NameOf(IReadOnlyList<FieldReading> readings)
    {
        var name = readings[^1].Name;
        if (string.IsNullOrWhiteSpace(name) || readings.Any(f => f.Name != name)) return null;
        // A name that stays while the text changes has nothing to do with it.
        var texts = readings.Select(f => f.Text?.Trim()).OfType<string>().Distinct().ToList();
        return texts.Count == 1 && texts[0] is var text && (string.Equals(text, name.Trim(), StringComparison.OrdinalIgnoreCase)
            || text.Length >= 4 && name.Contains(text, StringComparison.OrdinalIgnoreCase)) ? null : name;
    }

    /// <summary>What is in a text that was not there before: all between the first and the last change.</summary>
    internal static string Written(string before, string after)
    {
        int most = Math.Min(before.Length, after.Length), start = 0;
        while (start < most && before[start] == after[start]) start++;
        int tail = 0;
        while (tail < most - start && before[^(tail + 1)] == after[^(tail + 1)]) tail++;
        int end = after.Length - tail;
        if (start + tail == before.Length && end > start)
        {
            // Something was put in and nothing taken away. When it begins like what follows it, several places would do:
            // the beginning of a line is taken before the beginning of a word, and that before any other.
            int rank = -1, at = start;
            for (int from = start, to = end; ; from--, to--)
            {
                int r = from == 0 || after[from - 1] == '\n' ? 2 : char.IsWhiteSpace(after[from - 1]) && !char.IsWhiteSpace(after[from]) ? 1 : 0;
                if (r > rank) (rank, at) = (r, from);
                if (from == 0 || rank == 2 || after[from - 1] != after[to - 1]) break;
            }
            (start, end) = (at, at + end - start);
        }
        return after[start..end].Trim('\r', '\n').TrimEnd();
    }

    /// <summary>Two parts of a long text that do not begin and end at the same places, cut to what both of them show; null when they have too little in common.</summary>
    internal static (string Before, string After)? Aligned(string before, string after)
    {
        const int mark = 80;
        if (before.Length < mark * 2 || after.Length < mark * 2) return null;
        if (before.IndexOf(after[..mark], StringComparison.Ordinal) is >= 0 and var a) before = before[a..];
        else if (after.IndexOf(before[..mark], StringComparison.Ordinal) is >= 0 and var b) after = after[b..];
        else return null;
        if (before.LastIndexOf(after[^mark..], StringComparison.Ordinal) is >= 0 and var c) before = before[..(c + mark)];
        else if (after.LastIndexOf(before[^mark..], StringComparison.Ordinal) is >= 0 and var d) after = after[..(d + mark)];
        else return null;
        return (before, after);
    }
}
