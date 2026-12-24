using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>A column of a table that says nothing about itself: what it is called and how wide it is on the screen.</summary>
public sealed record TableColumn(string Name, int Width);

/// <summary>
/// A click in a table is named by its place, "row 3, column Amount", and not by what stands in the cell. Tables that say
/// nothing about themselves are measured: from the numbers here, or from the words on the screen when they are left out.
/// </summary>
public sealed record TableNaming
{
    /// <summary>The height of the line with the headings, in screen pixels; 0 to find it.</summary>
    public int Headings { get; init; }
    /// <summary>The height of a row, in screen pixels; 0 to find it.</summary>
    public int Rows { get; init; }
    /// <summary>The columns from the left; empty to read their headings from the screen.</summary>
    public IReadOnlyList<TableColumn> Columns { get; init; } = Array.Empty<TableColumn>();
    /// <summary>The ids or kinds of controls that are tables, when their kind does not say so by itself.</summary>
    public IReadOnlyList<string> Controls { get; init; } = Array.Empty<string>();

    /// <summary>Whether a control that has no cells to ask for is a table all the same.</summary>
    public bool Covers(string? id, string? kind, string? name)
    {
        if (Controls.Any(c => Same(c, id) || Same(c, kind) || Same(c, name))) return true;
        return kind is not null && new[] { "grid", "table", "spread" }.Any(word => kind.Contains(word, StringComparison.OrdinalIgnoreCase));

        static bool Same(string one, string? other) => string.Equals(one.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase) && one.Trim().Length > 0;
    }

    /// <summary>All measures are known: nothing has to be read from the screen.</summary>
    public bool Measured => Headings > 0 && Rows > 0 && Columns.Count > 0;
}

/// <summary>
/// The names of things in one program, or in several that work the same way: what its shortcuts do, what its controls are
/// called, and whether the cells of its tables are named by their place.
/// </summary>
public sealed record NamingProfile
{
    public const string SchemaId = "clicktrail.names.v1", FileEnding = ".names.json";
    public const int MostNames = 500, LongestName = 80, MostPrograms = 50, MostColumns = 100;

    /// <summary>Its name in the list, for example what the program is called.</summary>
    public string Name { get; init; } = "";
    /// <summary>The programs it is for, as the task manager shows them ("orders", with or without ".exe").</summary>
    public IReadOnlyList<string> Programs { get; init; } = Array.Empty<string>();
    /// <summary>What shortcuts do, in words that follow "to": "Ctrl+K, Ctrl+B": "book the order".</summary>
    public IReadOnlyDictionary<string, string> Shortcuts { get; init; } = new Dictionary<string, string>();
    /// <summary>What controls are called: the name that is recorded now, or the control's id, and the name to use.</summary>
    public IReadOnlyDictionary<string, string> Controls { get; init; } = new Dictionary<string, string>();
    /// <summary>Write each control's id into the step's details, to find out what to put into the list of controls.</summary>
    public bool NoteIds { get; init; }
    /// <summary>Name the cells of tables by their place; null to name them by what stands in them.</summary>
    public TableNaming? Tables { get; init; }

    public bool IsFor(string? program) => ProgramNames.Contains(Programs, program);

    /// <summary>What is wrong with it, in words for its author; nothing when it can be used.</summary>
    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60) yield return T("The names need a title of at most 60 letters, for example what the program is called.");
        if (Programs is not { Count: > 0 } || Programs.All(string.IsNullOrWhiteSpace)) yield return T("Say which program the names are for, as the task manager shows it (for example orders).");
        else if (Programs.Count > MostPrograms) yield return T($"The names can be for at most {MostPrograms} programs.");
        if (Shortcuts.Count > MostNames || Controls.Count > MostNames) yield return T($"There can be at most {MostNames} shortcuts and {MostNames} controls.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (keys, does) in Shortcuts)
        {
            if (KeyStrokes.Problem(keys) is not null || !ShortcutNames.CanBePressed(keys)) yield return T($"\"{keys}\" is not a shortcut: write the keys as Ctrl+S, or as Ctrl+K, Ctrl+C when they are pressed one after the other.");
            else if (!seen.Add(ShortcutNames.Same(keys))) yield return T($"{keys} is there twice.");
            if (string.IsNullOrWhiteSpace(does) || does.Length > LongestName) yield return T($"Say what {keys} does, in at most {LongestName} letters.");
        }
        foreach (var (now, name) in Controls)
        {
            if (string.IsNullOrWhiteSpace(now) || now.Length > 200) yield return T("A control needs the name it has now, or its id.");
            if (string.IsNullOrWhiteSpace(name) || name.Length > LongestName) yield return T($"Say what \"{now}\" is called, in at most {LongestName} letters.");
        }
        if (Tables is not { } t) yield break;
        if (t.Headings is < 0 or > 500 || t.Rows is < 0 or > 500) yield return T("The heights in a table are between 0 and 500 pixels.");
        if (t.Columns.Count > MostColumns || t.Controls.Count > MostColumns) yield return T($"A table can have at most {MostColumns} columns here.");
        foreach (var column in t.Columns)
            if (string.IsNullOrWhiteSpace(column.Name) || column.Name.Length > LongestName || column.Width is < 1 or > 10_000) yield return T("Each column needs a name and its width in pixels, for example Customer 120.");
    }

    // ------------------------------------------------------------------ as lines, for people

    /// <summary>"Ctrl+K, Ctrl+B = book the order", one in each line.</summary>
    public static string Lines(IReadOnlyDictionary<string, string> names) => string.Join(Environment.NewLine, names.Select(n => n.Key + " = " + n.Value));

    /// <summary>Lines as they are typed. "Ctrl+= = make it larger" is understood too: the last equals sign with a space on both sides parts them.</summary>
    public static IReadOnlyDictionary<string, string> FromLines(string? text, out string? problem)
    {
        problem = null;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in (text ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int at = line.LastIndexOf(" = ", StringComparison.Ordinal), wide = 3;
            if (at < 0) { at = line.IndexOf('='); wide = 1; }
            var (left, right) = at < 0 ? (line, "") : (line[..at].Trim(), line[(at + wide)..].Trim());
            if (left.Length == 0 || right.Length == 0) problem ??= T($"This line needs an equals sign with something on both sides: {line}");
            else if (!names.TryAdd(left, right)) problem ??= T($"{left} is there twice.");
        }
        return names;
    }

    /// <summary>"Customer 120, Date 80": the columns of a table as they are typed.</summary>
    public static string Line(IReadOnlyList<TableColumn> columns) => string.Join(", ", columns.Select(c => c.Name + " " + c.Width.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public static IReadOnlyList<TableColumn> ColumnsFrom(string? text, out string? problem)
    {
        problem = null;
        var columns = new List<TableColumn>();
        foreach (var part in (text ?? "").Split(new[] { ',', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int at = part.LastIndexOf(' ');
            if (at > 0 && int.TryParse(part.AsSpan(at + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int width) && width > 0)
                columns.Add(new TableColumn(part[..at].Trim(), width));
            else problem ??= T($"Write each column with its width, for example Customer 120. This one has none: {part}");
        }
        return columns;
    }

    // ------------------------------------------------------------------ as a file

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Kept(string Schema, NamingProfile Names);

    public string ToJson() => JsonSerializer.Serialize(new Kept(SchemaId, this), Json);

    /// <exception cref="InvalidDataException">The text holds no names, or something in it cannot be used.</exception>
    public static NamingProfile FromJson(string json)
    {
        Kept? kept;
        try { kept = JsonSerializer.Deserialize<Kept>(json, Json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new InvalidDataException(T("This file holds no names for programs: ") + ex.Message, ex); }
        if (kept?.Names is not { } n || kept.Schema != SchemaId) throw new InvalidDataException(T($"This file holds no names for programs: its \"schema\" has to be \"{SchemaId}\"."));
        // What is written as null in the file is the same as left out.
        n = n with
        {
            Name = UntrustedText.SingleLine(n.Name, 60) ?? "", Programs = n.Programs?.Select(ProgramNames.Normalize).Where(p => p.Length > 0).Distinct().ToList() ?? new List<string>(),
            Shortcuts = Clean(n.Shortcuts), Controls = Clean(n.Controls),             Tables = n.Tables is { } t
                ? t with { Columns = t.Columns?.Where(c => c is not null).ToList() ?? new List<TableColumn>(), Controls = t.Controls?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? new List<string>() }
                : null,
        };
        var wrong = n.Validate().ToList();
        return wrong.Count == 0 ? n : throw new InvalidDataException(string.Join("\n", wrong.Take(10)));
    }

    private static IReadOnlyDictionary<string, string> Clean(IReadOnlyDictionary<string, string>? names) =>
        names?.ToDictionary(n => n.Key.Trim(), n => UntrustedText.SingleLine(n.Value, LongestName + 1) ?? "") ?? new Dictionary<string, string>();
}

/// <summary>The user's own names for programs: one file for each, in a folder.</summary>
public sealed class NamingProfiles
{
    private readonly string _folder;

    public NamingProfiles(string? folder = null) => _folder = folder ?? AppPaths.ProgramNames;

    public string Folder => _folder;

    /// <summary>All of them by title. Files that cannot be read are passed over and counted.</summary>
    public IReadOnlyList<NamingProfile> All(out int unread)
    {
        var all = new List<NamingProfile>();
        unread = 0;
        if (!Directory.Exists(_folder)) return all;
        try
        {
            foreach (var file in Directory.EnumerateFiles(_folder, "*" + NamingProfile.FileEnding).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(200))
            {
                try { all.Add(Read(file)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { unread++; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unread++; }
        return all.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <exception cref="InvalidDataException">The file holds no names, or something in it cannot be used.</exception>
    public static NamingProfile Read(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException(T("This file is too large to hold names for programs."));
        return NamingProfile.FromJson(File.ReadAllText(path));
    }

    public static void Write(NamingProfile profile, string path) => ResilientIO.WriteAtomic(path, s => s.Write(System.Text.Encoding.UTF8.GetBytes(profile.ToJson())));

    /// <summary>Makes the folder hold exactly these. Files that are not names for programs are left alone.</summary>
    public void Replace(IReadOnlyList<NamingProfile> profiles)
    {
        Directory.CreateDirectory(_folder);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            string name = FileName(profile.Name), path = Path.Combine(_folder, name + NamingProfile.FileEnding);
            for (int n = 2; !written.Add(path); n++) path = Path.Combine(_folder, name + " " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + NamingProfile.FileEnding);
            Write(profile, path);
        }
        foreach (var file in Directory.EnumerateFiles(_folder, "*" + NamingProfile.FileEnding).Where(f => !written.Contains(f)).ToList())
        {
            // One that cannot be read may be somebody's work with a mistake in it: it stays.
            try { Read(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
            File.Delete(file);
        }
    }

    private static string FileName(string name)
    {
        var clean = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return clean.Length == 0 ? "names" : clean;
    }
}
