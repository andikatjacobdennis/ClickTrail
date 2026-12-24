using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Recording;

/// <summary>
/// A field to black out in screenshots, as written in the settings: "Card number", "orders: Card number" for one
/// program only, "Account *" where the star stands for anything.
/// </summary>
public sealed class HiddenControl
{
    public const int MaxLength = 200;

    private HiddenControl(string? program, string name) => (Program, Name) = (program, name);

    /// <summary>The program it is in, as in the other lists of programs; null for every program.</summary>
    public string? Program { get; }

    /// <summary>The name of the field, of its label, or its id inside the program.</summary>
    public string Name { get; }

    /// <summary>It has a star, so what it finds may show more than what is written here.</summary>
    public bool IsOpen => Name.Contains('*');

    /// <summary>The name as it may be shown: what the star stands for is not told.</summary>
    public string Shown => Name.Replace("*", "…", StringComparison.Ordinal);

    /// <summary>
    /// Reads one line. A program is what stands before a colon, when it is one word or ends in ".exe"; "*:" is any
    /// program, for a name that has a colon of its own. Null when the line names nothing.
    /// </summary>
    public static HiddenControl? Parse(string? line)
    {
        if (UntrustedText.SingleLine(line, MaxLength) is not { Length: > 0 } text) return null;
        string? program = null;
        int colon = text.IndexOf(':');
        if (colon > 0 && text[(colon + 1)..].Trim() is { Length: > 0 } rest)
        {
            var before = text[..colon].Trim();
            if (before == "*") text = rest;
            else if (!before.Contains(' ') || before.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) (program, text) = (ProgramNames.Normalize(before), rest);
        }
        var name = Tidy(text).Trim(' ');
        return name.Trim('*', ' ').Length == 0 ? null : new HiddenControl(program, name);
    }

    public static IReadOnlyList<HiddenControl> ParseAll(IEnumerable<string>? lines) =>
        (lines ?? Array.Empty<string>()).Select(Parse).OfType<HiddenControl>().ToList();

    public bool IsIn(string? program) => Program is null || Program == ProgramNames.Normalize(program);

    /// <summary>Whether a control with this name or id is meant. "Account *" also means one that is called "Account" alone.</summary>
    public bool Fits(string? name, string? id = null)
    {
        var plain = Tidy(name).Trim(' ', '*');
        return Like(plain) || plain.Length > 0 && Name.EndsWith(" *", StringComparison.Ordinal) && Like(plain + " ") || Like((id ?? "").Trim());
    }

    /// <summary>A name as it is compared: without the mark of its key, a label's colon, and doubled spaces.</summary>
    private static string Tidy(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var text = new System.Text.StringBuilder(name.Length);
        for (int i = 0; i < name.Length && text.Length < MaxLength; i++)
        {
            char c = name[i];
            bool last = i + 1 >= name.Length || char.IsWhiteSpace(name[i + 1]);
            if (c == '&' && !last) { if (name[i + 1] == '&') { text.Append('&'); i++; } continue; }
            if (c == ':' && last || c == '：') c = ' ';
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { if (text.Length > 0 && text[^1] != ' ') text.Append(' '); continue; }
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>Compares ignoring case; a star stands for any letters, also for none.</summary>
    private bool Like(string text)
    {
        if (text.Length == 0) return false;
        int p = 0, t = 0, star = -1, from = 0;
        while (t < text.Length)
        {
            if (p < Name.Length && Name[p] == '*') (star, from) = (p++, t);
            else if (p < Name.Length && char.ToUpperInvariant(Name[p]) == char.ToUpperInvariant(text[t])) { p++; t++; }
            else if (star >= 0) (p, t) = (star + 1, ++from);
            else return false;
        }
        while (p < Name.Length && Name[p] == '*') p++;
        return p == Name.Length;
    }
}

/// <summary>What a control is, as far as finding the field of a label needs it.</summary>
public enum ControlRole
{
    Other,
    /// <summary>Text on its own.</summary>
    Label,
    /// <summary>Something that shows a value: a text box, a list, a table, a picture.</summary>
    Field,
}

/// <summary>A control that can be seen in a window.</summary>
/// <param name="Place">Where it is, in screen pixels.</param>
public readonly record struct ScreenControl(PixelRect Place, ControlRole Role, string? Name, string? Id = null, bool IsPassword = false);

/// <summary>A place to black out, in a window.</summary>
public readonly record struct FoundField(PixelRect Place, bool IsPassword, long Window);

/// <summary>
/// One look at the windows for fields to black out. The finder reports window by window, so that what was found in
/// time counts, and it is known which windows could not be looked into.
/// </summary>
public sealed class FieldSearch
{
    private readonly object _gate = new();
    private readonly List<FoundField> _found = new();
    private readonly HashSet<long> _seen = new();

    /// <summary>The windows to look into, in the order they are looked into.</summary>
    public required IReadOnlyList<VisibleWindow> Windows { get; init; }

    /// <summary>Password fields are looked for.</summary>
    public bool Passwords { get; init; }

    /// <summary>The fields looked for by name.</summary>
    public IReadOnlyList<HiddenControl> Names { get; init; } = Array.Empty<HiddenControl>();

    /// <summary>The names that count in this window.</summary>
    public IReadOnlyList<HiddenControl> NamesIn(VisibleWindow window) => Names.Where(n => n.IsIn(window.ProcessName)).ToList();

    /// <summary>A window was looked into.</summary>
    public void Report(VisibleWindow window, IEnumerable<FoundField> fields)
    {
        lock (_gate)
        {
            _found.AddRange(fields);
            _seen.Add(window.Handle);
        }
    }

    /// <summary>What is known so far: the fields, and the windows that were looked into.</summary>
    public (IReadOnlyList<FoundField> Fields, IReadOnlySet<long> Seen) Known()
    {
        lock (_gate) return (_found.ToList(), new HashSet<long>(_seen));
    }
}

/// <summary>Looks into windows for fields to black out.</summary>
public interface IFieldFinder
{
    /// <summary>Looks into the windows of <paramref name="search"/> and reports to it. Ends when it is done or gives up; never throws.</summary>
    Task FindAsync(FieldSearch search);
}

/// <summary>Finds the fields to black out among the controls of a window. Pure rules, so they are tested without a screen.</summary>
public static class FieldPlaces
{
    /// <summary>The places to black out: password fields, and the fields with one of the names.</summary>
    /// <param name="window">The window's own place: nothing outside it is one of its fields.</param>
    public static List<PixelRect> Find(IReadOnlyList<ScreenControl> controls, IReadOnlyList<HiddenControl> names, PixelRect window)
    {
        var places = new List<PixelRect>();
        void Add(PixelRect place)
        {
            place = place.Intersect(window);
            if (place.IsEmpty || places.Any(p => Holds(p, place))) return;
            places.RemoveAll(p => Holds(place, p));
            places.Add(place);
        }
        if (names.Count == 0) return places;
        foreach (var c in controls)
        {
            if (c.Place.IsEmpty || names.FirstOrDefault(n => n.Fits(c.Name, c.Id)) is not { } name) continue;
            if (c.Role != ControlRole.Label) { Add(c.Place); continue; }
            // A label: what it stands for is meant. The label itself shows no more than what is written in the settings,
            // unless a star stands for a part of it, or nothing was found that it could stand for.
            var fields = FieldsOf(c.Place, controls);
            foreach (var field in fields) Add(field);
            if (fields.Count == 0 || name.IsOpen) Add(c.Place);
        }
        return places;
    }

    /// <summary>
    /// The fields a label stands for: the nearest one after it on its line, with no other label between, and the one
    /// right under it that begins where it begins. When there is no field, a value written as text is taken.
    /// </summary>
    internal static List<PixelRect> FieldsOf(PixelRect label, IReadOnlyList<ScreenControl> controls)
    {
        var fields = Of(ControlRole.Field);
        return fields.Count > 0 ? fields : Of(ControlRole.Label);

        List<PixelRect> Of(ControlRole role)
        {
            (PixelRect Place, int Gap)? beside = null, under = null;
            foreach (var c in controls)
            {
                var p = c.Place;
                if (c.Role != role || p.IsEmpty || p == label || Holds(p, label) || role == ControlRole.Label && (c.Name ?? "").TrimEnd().EndsWith(':')) continue;
                int middle = label.Y + label.Height / 2;
                bool onLine = p.Y <= middle && p.Bottom >= middle;
                // After it: to the right, or to the left where writing runs from right to left.
                int after = p.X >= label.Right - 4 ? p.X - label.Right : p.Right <= label.X + 4 ? label.X - p.Right : -1;
                bool isLeft = p.Right <= label.X + 4;
                if (onLine && after >= -4 && (p.X >= label.Right - 4 || isLeft))
                {
                    // Something on the left belongs to a label on the right only when nothing is on the right.
                    int gap = Math.Max(0, after) + (isLeft ? 100_000 : 0);
                    if (beside is null || gap < beside.Value.Gap) beside = (p, gap);
                }
                int below = p.Y - label.Bottom;
                bool begins = Math.Abs(p.X - label.X) <= 16 || Math.Abs(p.Right - label.Right) <= 16;
                if (below >= -4 && below <= label.Height * 3 / 2 && begins && (under is null || below < under.Value.Gap)) under = (p, below);
            }
            // Another label stands between: the field is that one's.
            if (beside is { } b && role == ControlRole.Field && controls.Any(c => c.Role == ControlRole.Label && !c.Place.IsEmpty && c.Place != label && Between(label, c.Place, b.Place))) beside = null;
            var found = new List<PixelRect>();
            // With a field right beside it, one under it is the next line's. A field of its own on the left counts only alone.
            if (beside is { } near && (near.Gap <= 40 || under is null)) found.Add(near.Place);
            else
            {
                if (beside is { Gap: < 100_000 } far) found.Add(far.Place);
                if (under is { } down) found.Add(down.Place);
            }
            return found;
        }
    }

    private static bool Between(PixelRect label, PixelRect other, PixelRect field)
    {
        int middle = label.Y + label.Height / 2;
        if (other.Y > middle || other.Bottom < middle) return false;
        int centre = other.X + other.Width / 2;
        return field.X >= label.Right - 4 ? centre > label.Right && centre < field.X : centre < label.X && centre > field.Right;
    }

    private static bool Holds(PixelRect outer, PixelRect inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
}
