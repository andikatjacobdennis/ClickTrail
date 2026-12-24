using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>How the steps of a document are laid out.</summary>
public enum DocumentLayout
{
    /// <summary>The words, then the picture under them, over the whole width.</summary>
    Steps,
    /// <summary>The words on the left and the picture beside them, so that more steps fit on a page.</summary>
    Side,
    /// <summary>A box to tick before each step, with a smaller picture: for work done with the paper in hand.</summary>
    Checklist,
}

/// <summary>The letters of a document.</summary>
public enum DocumentLetters { Sans, Serif }

/// <summary>
/// How saved documents look (DOCX, PDF and web pages): the brand's colours, the letters, a cover, a header and a footer,
/// and what each step shows. It can be kept as a file and given to others.
/// </summary>
public sealed record DocumentLook
{
    public const string SchemaId = "clicktrail.look.v1", FileEnding = ".look.json";
    public const int MostLineLength = 160;

    /// <summary>Its name in the list of templates.</summary>
    public string Name { get; init; } = N("Plain");
    /// <summary>Its name in the language of the windows. A template of the user's own has the name they gave it.</summary>
    [JsonIgnore] public string Title => BuiltIn.Any(l => ReferenceEquals(l, this)) ? T(Name) : Name;
    /// <summary>The brand's colour, for the title, the numbers and the bars beside notes ("#0B6E4F"); null for the usual blue.</summary>
    public string? Accent { get; init; }
    /// <summary>The colour of the steps' headings; null for nearly black.</summary>
    public string? Headings { get; init; }
    public DocumentLetters Letters { get; init; }
    public DocumentLayout Layout { get; init; }
    /// <summary>A page of its own at the front, with the logo, the title, the author and the introduction.</summary>
    public bool Cover { get; init; }
    /// <summary>A list of the steps before the first one, with links (web pages always have it).</summary>
    public bool Contents { get; init; }
    /// <summary>When it was recorded, how long it took, and on which system.</summary>
    public bool Facts { get; init; } = true;
    /// <summary>The additional details under each step: the time, the window, the element.</summary>
    public bool Details { get; init; } = true;
    /// <summary>A thin line around each picture.</summary>
    public bool Frame { get; init; } = true;
    /// <summary>
    /// A line at the top of each page. {title}, {author}, {date}, {page} and {pages} are filled in, and "|" parts what
    /// stands on the left, in the middle and on the right.
    /// </summary>
    public string? Header { get; init; }
    /// <summary>A line at the bottom of each page, written the same way; null for the page number alone.</summary>
    public string? Footer { get; init; }

    public static DocumentLook Plain { get; } = new();

    /// <summary>The templates that come with ClickTrail. None of them brings colours, so that a brand's own stay.</summary>
    public static IReadOnlyList<DocumentLook> BuiltIn { get; } = new[]
    {
        Plain,
        new DocumentLook { Name = N("Work instruction"), Cover = true, Contents = true, Details = false, Header = "{title}", Footer = "{author} | {date} | {page} / {pages}" },
        new DocumentLook { Name = N("Handout"), Layout = DocumentLayout.Side, Facts = false, Details = false, Footer = "{title} | {page} / {pages}" },
        new DocumentLook { Name = N("Checklist"), Layout = DocumentLayout.Checklist, Facts = false, Details = false, Footer = "{title} | {page} / {pages}" },
        new DocumentLook { Name = N("Report"), Letters = DocumentLetters.Serif, Cover = true, Contents = true, Footer = "{title} | {page} / {pages}" },
    };

    /// <summary>What is wrong with it, in words for its author; nothing when it can be used.</summary>
    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60) yield return T("A document template needs a name of at most 60 letters.");
        if (Accent is { } accent && Colour.Parse(accent) is null) yield return T($"\"{accent}\" is not a colour for documents: write it as #0B6E4F.");
        if (Headings is { } headings && Colour.Parse(headings) is null) yield return T($"\"{headings}\" is not a colour for headings: write it as #1A1A1A.");
        if (!Enum.IsDefined(Letters)) yield return T("The letters of documents must be sans or serif.");
        if (!Enum.IsDefined(Layout)) yield return T("Choose how the steps of documents are laid out.");
        foreach (var (line, top) in new[] { (Header, true), (Footer, false) })
        {
            if (line is null) continue;
            if (line.Length > MostLineLength) yield return top ? T($"The line at the top of each page can have at most {MostLineLength} letters.") : T($"The line at the bottom of each page can have at most {MostLineLength} letters.");
            if (line.Count(c => c == '|') > 2) yield return top ? T("The line at the top of each page can have three parts: left | middle | right.") : T("The line at the bottom of each page can have three parts: left | middle | right.");
        }
    }

    // ------------------------------------------------------------------ colours

    /// <summary>The brand's colour for words on a paper: made darker or lighter until they can be read (4.5 to 1); null when none was chosen.</summary>
    public string? AccentOn(string paper) => Accent is null ? null : Readable(Accent, paper);

    /// <summary>The headings' colour for words on a paper; null when none was chosen.</summary>
    public string? HeadingsOn(string paper) => Headings is null ? null : Readable(Headings, paper);

    private static string Readable(string colour, string paper)
    {
        string towards = FigureInks.Contrast(paper, "#FFFFFF") < FigureInks.Contrast(paper, "#000000") ? "#000000" : "#FFFFFF", plain = FigureInks.Mix(colour, colour, 0);
        for (int step = 0; step <= 20; step++)
            if (FigureInks.Mix(plain, towards, step / 20.0) is var mixed && FigureInks.Contrast(mixed, paper) >= 4.5) return mixed;
        return towards;
    }

    // ------------------------------------------------------------------ the lines of each page

    /// <summary>What stands on the left, in the middle and on the right of a header or footer, before its words are filled in.</summary>
    public static (string Left, string Middle, string Right) Sides(string? line)
    {
        var parts = (line ?? "").Split('|', 3, StringSplitOptions.TrimEntries);
        return parts.Length switch { 1 => (parts[0], "", ""), 2 => (parts[0], "", parts[1]), _ => (parts[0], parts[1], parts[2]) };
    }

    /// <summary>A part of a header or footer with its words filled in. {page} and {pages} stay when they are not given.</summary>
    public static string Fill(string part, string title, string? author, DateTimeOffset date, int? page = null, int? pages = null)
    {
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        // The numbers first: a title may itself have "{page}" in it.
        if (page is { } p) part = part.Replace("{page}", p.ToString(CultureInfo.InvariantCulture), any);
        if (pages is { } n) part = part.Replace("{pages}", n.ToString(CultureInfo.InvariantCulture), any);
        return part.Replace("{date}", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), any).Replace("{author}", author ?? "", any).Replace("{title}", title, any).Trim();
    }

    // ------------------------------------------------------------------ as a file

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Kept(string Schema, DocumentLook Look);

    public string ToJson() => JsonSerializer.Serialize(new Kept(SchemaId, this), Json);

    /// <exception cref="InvalidDataException">The text is not a template, or something in it cannot be used.</exception>
    public static DocumentLook FromJson(string json)
    {
        Kept? kept;
        try { kept = JsonSerializer.Deserialize<Kept>(json, Json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new InvalidDataException(T("This file is not a document template: ") + ex.Message, ex); }
        if (kept?.Look is null || kept.Schema != SchemaId) throw new InvalidDataException(T($"This file is not a document template: its \"schema\" has to be \"{SchemaId}\"."));
        var wrong = kept.Look.Validate().ToList();
        return wrong.Count == 0 ? kept.Look : throw new InvalidDataException(string.Join("\n", wrong));
    }

    public static DocumentLook Load(string path) => FromJson(File.ReadAllText(path));

    public void Save(string path) => ResilientIO.WriteAtomic(path, s => s.Write(System.Text.Encoding.UTF8.GetBytes(ToJson())));

    /// <summary>The user's own templates in a folder, by name; files that are not templates are passed over.</summary>
    public static IReadOnlyList<DocumentLook> Own(string folder)
    {
        var found = new List<DocumentLook>();
        try
        {
            if (Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "*" + FileEnding).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(100))
                    try { found.Add(Load(file)); }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>A template by its name (built in, or in the folder) or by its file.</summary>
    /// <exception cref="InvalidDataException">There is none of that name, or the file is not a template.</exception>
    public static DocumentLook Find(string nameOrFile, string folder)
    {
        if (nameOrFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            try { return Load(nameOrFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new InvalidDataException(T($"The document template \"{nameOrFile}\" could not be read: {ex.Message}"), ex); }
        }
        var all = Own(folder).Concat(BuiltIn).ToList();
        return all.FirstOrDefault(l => string.Equals(l.Name, nameOrFile.Trim(), StringComparison.CurrentCultureIgnoreCase))
            ?? throw new InvalidDataException(T($"There is no document template \"{nameOrFile}\". There are: {string.Join(", ", all.Select(l => l.Name).Distinct(StringComparer.CurrentCultureIgnoreCase))}."));
    }

    /// <summary>This template with the colours already in use where it brings none.</summary>
    public DocumentLook WithColoursOf(DocumentLook now) => this with { Accent = Accent ?? now.Accent, Headings = Headings ?? now.Headings };
}
