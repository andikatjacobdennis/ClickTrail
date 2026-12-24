using System.Diagnostics;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Recording;

/// <summary>
/// What was on the screen when a picture of it was taken: the windows, and the fields that are being looked for in them.
/// Made by <see cref="ScreenHiding"/>.
/// </summary>
public sealed class ScreenNotes
{
    internal ScreenNotes() { }

    internal IReadOnlyList<VisibleWindow> Before { get; set; } = Array.Empty<VisibleWindow>();
    internal IReadOnlyList<VisibleWindow> Now { get; set; } = Array.Empty<VisibleWindow>();
    internal FieldSearch? Search { get; set; }
    internal Task? Running { get; set; }
    /// <summary>What was found in a window a moment before the picture, when that is known.</summary>
    internal IReadOnlyDictionary<long, KnownWindow> Lately { get; set; } = new Dictionary<long, KnownWindow>();
}

/// <summary>What was found in a window, where it was then, and until when that counts.</summary>
internal sealed record KnownWindow(PixelRect Bounds, long Until, IReadOnlyList<FoundField> Fields);

/// <summary>What was blacked out on a picture: how many places, and what they were.</summary>
/// <param name="Note">Something to know about it; null when all went well.</param>
public sealed record HiddenOnPicture(int Places, IReadOnlyList<string> Kinds, string? Note = null)
{
    public static HiddenOnPicture None { get; } = new(0, Array.Empty<string>());
}

/// <summary>
/// Blacks out on pictures of the screen what Settings hides: the windows of chosen programs, password fields, and fields
/// chosen by name. The windows are listed right before and right after a picture is taken, and looking for the fields starts
/// at once, since a click may make them go away. For fields chosen by name there is more care: while steps are recorded
/// they are looked for again and again, so that one which went away is still known, and a window that could not be looked
/// into in time is blacked out as a whole.
/// </summary>
public sealed class ScreenHiding(IWindowInfoService windows, ISettingsService settings, IFieldFinder? finder = null)
{
    public static readonly string ProgramKind = N("window of a blacked-out program"), FieldKind = N("field from your list"), UncheckedKind = N("window that could not be checked");
    internal static readonly string PasswordKind = SensitiveText.Describe(SensitiveKind.PasswordField);

    private readonly object _gate = new();
    private Dictionary<long, KnownWindow> _lately = new();

    /// <summary>How long a picture waits for the fields chosen by name to be found.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long it waits when only password fields are looked for: they show dots.</summary>
    public TimeSpan PasswordLimit { get; init; } = TimeSpan.FromMilliseconds(700);

    private RecordingOptions Recording => settings.Current.Recording ?? RecordingOptions.Defaults;
    private PrivacyOptions Privacy => settings.Current.Privacy ?? PrivacyOptions.Defaults;

    /// <summary>There are fields chosen by name, which are looked for while steps are recorded.</summary>
    public bool Watches => finder is not null && settings.Current.EnableScreenCapture && Privacy.Fields.Count > 0;

    /// <summary>To be called right before pictures of the screen are taken: a window that goes away meanwhile is known then.</summary>
    public ScreenNotes Begin()
    {
        var notes = new ScreenNotes();
        if (Recording.MaskedApps.Count > 0) notes.Before = WindowsNow();
        return notes;
    }

    /// <summary>To be called right after the pictures were taken. Looking for fields starts, and goes on beside everything else.</summary>
    /// <param name="area">The part of the screen that is on the pictures; null for all of it.</param>
    /// <param name="first">The window that was clicked or typed in: it is looked into first.</param>
    public void Taken(ScreenNotes notes, PixelRect? area = null, long first = 0)
    {
        var privacy = Privacy;
        bool looks = finder is not null && (privacy.HidePasswordFields || privacy.Fields.Count > 0);
        if (Recording.MaskedApps.Count == 0 && !looks) return;
        var now = notes.Now = WindowsNow();
        if (!looks) return;
        lock (_gate)
        {
            long time = Environment.TickCount64;
            notes.Lately = _lately.Where(k => k.Value.Until >= time).ToDictionary(k => k.Key, k => k.Value);
        }
        notes.Search = Search(now, privacy, privacy.HidePasswordFields, area, first);
        notes.Running = Start(notes.Search);
    }

    private static FieldSearch Search(IReadOnlyList<VisibleWindow> now, PrivacyOptions privacy, bool everywhere, PixelRect? area, long first)
    {
        var wanted = new List<VisibleWindow>();
        for (int i = 0; i < now.Count; i++)
        {
            var w = now[i];
            if (!everywhere && !privacy.Fields.Any(f => f.IsIn(w.ProcessName))) continue;
            if (RecordingScope.Seen(area is { } a ? w.Bounds.Intersect(a) : w.Bounds, i, now).Count == 0) continue;
            if (w.Handle == first && first != 0) wanted.Insert(0, w); else wanted.Add(w);
        }
        return new FieldSearch { Windows = wanted, Passwords = privacy.HidePasswordFields, Names = privacy.Fields };
    }

    private Task Start(FieldSearch search)
    {
        if (search.Windows.Count == 0) return Task.CompletedTask;
        try { return finder!.FindAsync(search); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Task.CompletedTask; }
    }

    private IReadOnlyList<VisibleWindow> WindowsNow()
    {
        try { return windows.VisibleWindows(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Array.Empty<VisibleWindow>(); }
    }

    /// <summary>Blacks out the windows of programs chosen in Settings. Returns how many windows.</summary>
    public int HidePrograms(CapturedFrame frame, ScreenNotes notes)
    {
        var options = Recording;
        return options.MaskedApps.Count == 0 ? 0 : Math.Max(RecordingScope.Mask(frame, options, notes.Before), RecordingScope.Mask(frame, options, notes.Now));
    }

    /// <summary>Everything that is to be hidden, on a picture taken apart from a recording's steps.</summary>
    public async Task<HiddenOnPicture> HideAsync(CapturedFrame frame, ScreenNotes notes)
    {
        int programs = HidePrograms(frame, notes);
        var fields = await HideFieldsAsync(frame, notes).ConfigureAwait(false);
        return programs == 0 ? fields : new(programs + fields.Places, fields.Kinds.Prepend(ProgramKind).ToList(), fields.Note);
    }

    /// <summary>Blacks out password fields and the fields chosen by name.</summary>
    /// <param name="clicked">What is known about the element that was clicked: it needs no search.</param>
    /// <param name="program">The program it is in.</param>
    public async Task<HiddenOnPicture> HideFieldsAsync(CapturedFrame frame, ScreenNotes? notes, UiElementInfo? clicked = null, string? program = null)
    {
        var privacy = Privacy;
        var names = privacy.Fields;
        if (!privacy.HidePasswordFields && names.Count == 0) return HiddenOnPicture.None;
        // Each place with the parts of it that can be seen.
        var places = new List<(PixelRect Place, IReadOnlyList<PixelRect> Parts, string Kind)>();
        void Add(PixelRect place, IReadOnlyList<PixelRect> parts, string kind)
        {
            if (parts.Count > 0 && !places.Any(p => p.Place.Intersect(place) == place && p.Parts.Count == 1)) places.Add((place, parts, kind));
        }
        if (clicked is { Bounds: { IsEmpty: false } box })
        {
            if (clicked.IsPassword && privacy.HidePasswordFields) Add(box, new[] { box }, PasswordKind);
            else if (names.Any(n => n.IsIn(program) && n.Fits(clicked.Name, clicked.Id))) Add(box, new[] { box }, FieldKind);
        }
        string? note = null;
        if (notes?.Search is { } search)
        {
            if (notes.Running is { IsCompleted: false } running)
                await Task.WhenAny(running, Task.Delay(names.Count > 0 ? Limit : PasswordLimit)).ConfigureAwait(false);
            var (found, seen) = search.Known();
            var at = new Dictionary<long, int>();
            for (int i = 0; i < notes.Now.Count; i++) at.TryAdd(notes.Now[i].Handle, i);
            void AddField(FoundField f, PixelRect place) =>
                Add(place, at.TryGetValue(f.Window, out int w) ? RecordingScope.Seen(place, w, notes.Now) : new[] { place }, f.IsPassword ? PasswordKind : FieldKind);
            foreach (var f in found) if (f.IsPassword ? privacy.HidePasswordFields : names.Count > 0) AddField(f, f.Place);
            foreach (var (window, lately) in notes.Lately)
            {
                // Fields that were there a moment before and are not now: the picture may still show them.
                if (seen.Contains(window) && found.Count(f => f.Window == window) >= lately.Fields.Count) continue;
                if (!at.TryGetValue(window, out int w) || notes.Now[w].Bounds is var now && (now.Width != lately.Bounds.Width || now.Height != lately.Bounds.Height)) continue;
                foreach (var f in lately.Fields) AddField(f, f.Place with { X = f.Place.X + now.X - lately.Bounds.X, Y = f.Place.Y + now.Y - lately.Bounds.Y });
            }
            foreach (var w in search.Windows)
            {
                if (seen.Contains(w.Handle) || search.NamesIn(w).Count == 0 || notes.Lately.ContainsKey(w.Handle)) continue;
                Add(w.Bounds, RecordingScope.Seen(w.Bounds.Intersect(frame.Bounds), at[w.Handle], notes.Now), UncheckedKind);
                note = "a window could not be looked into in time for the fields to black out, so all of it is black";
            }
        }
        int count = 0;
        var kinds = new List<string>();
        foreach (var (_, parts, kind) in places)
        {
            if (RecordingScope.Black(frame, parts) == 0) continue;
            count++;
            if (!kinds.Contains(kind)) kinds.Add(kind);
        }
        return count == 0 ? HiddenOnPicture.None : new(count, kinds, kinds.Contains(UncheckedKind) ? note : null);
    }

    /// <summary>
    /// What is known about an element that was clicked, without what a star in the list stands for: "Account *" gives
    /// "Account …", not the number of the account.
    /// </summary>
    public UiElementInfo Told(UiElementInfo info, string? program)
    {
        if (info.Name is null || Privacy.Fields.FirstOrDefault(n => n.IsOpen && n.IsIn(program) && n.Fits(info.Name)) is not { } field) return info;
        string? path = info.Path is { } way && way.EndsWith(info.Name, StringComparison.Ordinal) ? way[..^info.Name.Length] + field.Shown : info.Path;
        return info with { Name = field.Shown, Path = path };
    }

    /// <summary>Whether fields of this program are to be blacked out by their names, so that its text is not simply taken from it.</summary>
    internal bool NamesFieldsIn(string? program) => Privacy.Fields.Any(n => n.IsIn(program));

    /// <summary>Whether the user's list says that this field is not to be seen.</summary>
    internal bool Lists(FieldReading field, string? program) => Privacy.Fields.Any(n => n.IsIn(program) && n.Fits(field.Name, field.Id));

    /// <summary>Looks for the fields chosen by name until it is cancelled, without using much of the computer.</summary>
    public async Task WatchAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var watch = Stopwatch.StartNew();
                var rest = TimeSpan.FromSeconds(1);
                if (Watches)
                {
                    var search = Search(WindowsNow(), Privacy, everywhere: false, null, 0);
                    await Start(search).WaitAsync(ct).ConfigureAwait(false);
                    var (found, seen) = search.Known();
                    // At most a tenth of the time is spent on it.
                    rest = TimeSpan.FromMilliseconds(Math.Clamp(watch.ElapsedMilliseconds * 10, 1000, 5000));
                    long until = Environment.TickCount64 + (long)rest.TotalMilliseconds + 2 * watch.ElapsedMilliseconds + 500;
                    lock (_gate)
                    {
                        _lately = search.Windows.Where(w => seen.Contains(w.Handle)).DistinctBy(w => w.Handle)
                            .ToDictionary(w => w.Handle, w => new KnownWindow(w.Bounds, until, found.Where(f => f.Window == w.Handle).ToList()));
                    }
                }
                await Task.Delay(rest, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally { lock (_gate) _lately = new(); }
    }
}
