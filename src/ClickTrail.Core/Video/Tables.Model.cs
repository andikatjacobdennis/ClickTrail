using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A table scene: rows and columns as they change, a query and its result, joins, an index, a plan, data opened and cleaned.</summary>
    public TableScene? Table { get; set; }
}

public enum DatumKind { Missing, Text, Number, Truth }

/// <summary>What a cell of a table holds: text, a number, true or false, or nothing (NULL), which is not the same as an empty text or a zero.</summary>
[JsonConverter(typeof(DatumConverter))]
public readonly struct Datum : IEquatable<Datum>
{
    private readonly string? _text;
    private readonly decimal _number;

    private Datum(DatumKind kind, string? text, decimal number) => (Kind, _text, _number) = (kind, text, number);

    public DatumKind Kind { get; }
    /// <summary>Nothing is known: not an empty text, and not zero.</summary>
    public static readonly Datum Null;
    public static Datum Of(string text) => new(DatumKind.Text, text, 0);
    public static Datum Of(decimal number) => new(DatumKind.Number, null, number);
    public static Datum Of(bool truth) => new(DatumKind.Truth, null, truth ? 1 : 0);
    /// <summary>True, false, or missing when it is not known which.</summary>
    internal static Datum Of(bool? truth) => truth is { } t ? Of(t) : Null;

    public bool IsNull => Kind == DatumKind.Missing;
    public string Text => _text ?? "";
    public decimal Number => _number;
    public bool Truth => _number != 0;

    /// <summary>1.0 and 1 are the same number.</summary>
    public bool Equals(Datum other) => Kind == other.Kind && _number == other._number && string.Equals(_text, other._text, StringComparison.Ordinal);
    public override bool Equals(object? obj) => obj is Datum d && Equals(d);
    public override int GetHashCode() => HashCode.Combine(Kind, _number, _text);

    /// <summary>As it is shown: a number with the places it was written with; one that goes on and on (an average) with two.</summary>
    public override string ToString() => Kind switch
    {
        DatumKind.Missing => "NULL",
        DatumKind.Text => Text,
        DatumKind.Truth => Truth ? "true" : "false",
        _ => (_number.Scale > 4 ? Math.Round(_number, 2, MidpointRounding.AwayFromZero) / 1.0000000000000000000000000000m : _number).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>For a message: "the number 5", "the text 'Pune'".</summary>
    internal string Said => Kind switch { DatumKind.Missing => "NULL", DatumKind.Text => $"the text '{Text}'", DatumKind.Number => $"the number {this}", _ => ToString() };

    /// <summary>Which of two of the same kind comes first: numbers by size, texts by their letters (capitals apart only when nothing else is).</summary>
    internal static int Order(Datum a, Datum b)
    {
        if (a.Kind == DatumKind.Text && b.Kind == DatumKind.Text) return string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase) is not 0 and var way ? way : string.CompareOrdinal(a.Text, b.Text);
        return a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a._number.CompareTo(b._number);
    }
}

public sealed class DatumConverter : JsonConverter<Datum>
{
    public override bool HandleNull => true;

    public override Datum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => Datum.Null,
        JsonTokenType.String => Datum.Of(reader.GetString()!),
        JsonTokenType.True => Datum.Of(true),
        JsonTokenType.False => Datum.Of(false),
        JsonTokenType.Number => reader.TryGetDecimal(out var n) ? Datum.Of(n) : throw new JsonException("A number in a cell has up to 28 digits."),
        _ => throw new JsonException("A cell holds a text, a number, true, false or null."),
    };

    public override void Write(Utf8JsonWriter writer, Datum value, JsonSerializerOptions options)
    {
        switch (value.Kind)
        {
            case DatumKind.Missing: writer.WriteNullValue(); break;
            case DatumKind.Text: writer.WriteStringValue(value.Text); break;
            case DatumKind.Truth: writer.WriteBooleanValue(value.Truth); break;
            default: writer.WriteNumberValue(value.Number); break;
        }
    }
}

/// <summary>A column: "id: int key", "city", "customer_id: int -> customers.id", or the same as an object.</summary>
[JsonConverter(typeof(DataColumnConverter))]
public sealed class DataColumn
{
    public string Name { get; set; } = "";
    /// <summary>Its type as it is shown under its name ("int", "text"); none is shown without it.</summary>
    public string? Type { get; set; }
    /// <summary>It is the key, or a part of it.</summary>
    public bool Key { get; set; }
    /// <summary>The column of another table it points at: "customers.id".</summary>
    public string? Links { get; set; }

    public static DataColumn Read(string text)
    {
        var made = new DataColumn();
        int arrow = text.LastIndexOf("->", StringComparison.Ordinal);
        if (arrow < 0) arrow = text.LastIndexOf('→');
        if (arrow >= 0) { made.Links = text[(text[arrow] == '→' ? arrow + 1 : arrow + 2)..].Trim(); text = text[..arrow]; }
        text = text.Trim();
        if (text.EndsWith(" key", StringComparison.OrdinalIgnoreCase)) { made.Key = true; text = text[..^4].TrimEnd(); }
        else if (text.EndsWith(": key", StringComparison.OrdinalIgnoreCase)) { made.Key = true; text = text[..^5].TrimEnd(); }
        if (text.EndsWith(':')) text = text[..^1].TrimEnd();
        int colon = text.IndexOf(':');
        if (colon > 0) (made.Type, text) = (text[(colon + 1)..].Trim() is { Length: > 0 } type ? type : null, text[..colon].TrimEnd());
        made.Name = text;
        return made;
    }

    /// <summary>As one text, when it is read back the same from it.</summary>
    internal string? Written
    {
        get
        {
            string text = Name + (Type is { Length: > 0 } ? ": " + Type : "") + (Key ? " key" : "") + (Links is { Length: > 0 } ? " -> " + Links : "");
            var back = Read(text);
            return back.Name == Name && back.Type == Type && back.Key == Key && back.Links == Links ? text : null;
        }
    }
}

public sealed class DataColumnConverter : JsonConverter<DataColumn>
{
    public override DataColumn? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return DataColumn.Read(reader.GetString()!);
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("A column is a text (\"id: int key\") or { \"name\": \"id\", \"type\": \"int\", \"key\": true }.");
        var made = new DataColumn();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!.ToLowerInvariant();
            reader.Read();
            switch (name)
            {
                case "name" when reader.TokenType == JsonTokenType.String: made.Name = reader.GetString()!; break;
                case "type" when reader.TokenType is JsonTokenType.String or JsonTokenType.Null: made.Type = reader.GetString(); break;
                case "links" when reader.TokenType is JsonTokenType.String or JsonTokenType.Null: made.Links = reader.GetString(); break;
                case "key" when reader.TokenType is JsonTokenType.True or JsonTokenType.False: made.Key = reader.GetBoolean(); break;
                default: throw new JsonException($"A column has \"name\", \"type\", \"key\" (true) and \"links\" (\"customers.id\"), and \"{name}\" does not fit.");
            }
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, DataColumn value, JsonSerializerOptions options)
    {
        if (value.Written is { } text) { writer.WriteStringValue(text); return; }
        writer.WriteStartObject();
        writer.WriteString("name", value.Name);
        if (value.Type is not null) writer.WriteString("type", value.Type);
        if (value.Key) writer.WriteBoolean("key", true);
        if (value.Links is not null) writer.WriteString("links", value.Links);
        writer.WriteEndObject();
    }
}

/// <summary>A table: its name, its columns and its rows.</summary>
public sealed class DataTable
{
    public string Name { get; set; } = "";
    public List<DataColumn> Columns { get; set; } = new();
    public List<List<Datum>> Rows { get; set; } = new();

    internal int Find(string name) => Columns.FindIndex(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    internal Datum At(int row, int column) => column < Rows[row].Count ? Rows[row][column] : Datum.Null;
    /// <summary>The columns of its key.</summary>
    internal IReadOnlyList<int> Key => Enumerable.Range(0, Columns.Count).Where(c => Columns[c].Key).ToList();
    /// <summary>A column of numbers stands to the right.</summary>
    internal bool Numbers(int column) => Rows.Select((_, r) => At(r, column)).Where(v => !v.IsNull).ToList() is { Count: > 0 } all && all.All(v => v.Kind == DatumKind.Number);
}

/// <summary>How the rows come in: all together, one after another, or one with each sentence.</summary>
public enum TableArrival { Together, OneByOne, Sentences }
/// <summary>How a query is shown: its result, clause by clause as it is worked out, or its plan.</summary>
public enum QueryView { Result, Clauses, Plan }
public enum JoinKind { Inner, Left, Right, Full, Cross }

/// <summary>Data as a table, and what is done with it. Which of its parts is given says what is shown.</summary>
public sealed partial class TableScene
{
    /// <summary>One table: its name, columns and rows. With more than one: <see cref="Tables"/>.</summary>
    public string? Name { get; set; }
    public List<DataColumn> Columns { get; set; } = new();
    public List<List<Datum>> Rows { get; set; } = new();
    public List<DataTable> Tables { get; set; } = new();
    public TableArrival Arrive { get; set; }
    /// <summary>What is done one after another; in a scene that works its steps out itself (a query): when each comes, and its words.</summary>
    public List<TableStep> Steps { get; set; } = new();

    /// <summary>A query (SELECT …), typed and worked out on the tables.</summary>
    public string? Query { get; set; }
    public QueryView Explain { get; set; }
    /// <summary>Where a sort puts what is missing when the query does not say: "first" or "last" (databases differ).</summary>
    public string? Nulls { get; set; }
    /// <summary>Whether 'pune' and 'Pune' are the same (databases differ); it only has to be said when it matters.</summary>
    public bool? IgnoreCase { get; set; }
    /// <summary>For a plan: the columns that have an index ("orders.customer_id").</summary>
    public List<string>? Indexes { get; set; }

    /// <summary>The kinds of join compared on the first two tables: what has to match ("customers.id = orders.customer_id").</summary>
    public string? Join { get; set; }
    public List<JoinKind>? Kinds { get; set; }
    /// <summary>What is shown of the joined rows ("customers.name, orders.total"); every column without it.</summary>
    public string? Show { get; set; }

    public TableIndex? Index { get; set; }
    /// <summary>A plan given by its numbers, its last step first.</summary>
    public PlanStep? Plan { get; set; }
    public TableSplit? Split { get; set; }
    /// <summary>Documents (a list of objects), or data kept by key (one object), as nested boxes beside the same data as tables.</summary>
    public DataNode? Documents { get; set; }
    public DataFile? File { get; set; }
    public List<CleanStep>? Clean { get; set; }
    public CostTable? Costs { get; set; }

    /// <summary>Every table of the scene.</summary>
    internal IReadOnlyList<DataTable> All => Columns.Count > 0 || Rows.Count > 0 ? Tables.Prepend(new DataTable { Name = Name ?? "", Columns = Columns, Rows = Rows }).ToList() : Tables;
    internal SqlHabits Habits => new(IgnoreCase, Nulls switch { "first" => true, "last" => false, _ => null });
}

/// <summary>One change of a table, or the moment and the words of a step that is worked out.</summary>
public sealed class TableStep
{
    public Moment? At { get; set; }
    /// <summary>The table it is about; the first one without it.</summary>
    public string? Table { get; set; }
    /// <summary>A row that is added at the end.</summary>
    public List<Datum>? Add { get; set; }
    /// <summary>The row that changes, by its key (by its number, 1 the first, in a table without one), with <see cref="Set"/>.</summary>
    public Datum? Change { get; set; }
    public Dictionary<string, Datum>? Set { get; set; }
    /// <summary>The row that is taken out, by its key or its number.</summary>
    public Datum? Delete { get; set; }
    /// <summary>The rows go to their places: "price desc", or by several columns ("city, price desc").</summary>
    public string? Sort { get; set; }
    /// <summary>What is marked until the next step: "price" (a column), "#3" (a row by its key), "#3.price" (a cell), "missing", "empty" or "zero".</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string>? Mark { get; set; }
    /// <summary>A statement that is typed and does its work: INSERT, UPDATE or DELETE.</summary>
    public string? Run { get; set; }
    /// <summary>A table of costs: how many steps each cost is for this many things.</summary>
    public double? N { get; set; }
    /// <summary>Words under the tables.</summary>
    public string? Note { get; set; }
}

/// <summary>An index of a column as a tree, and a lookup in it.</summary>
public sealed class TableIndex
{
    public string Column { get; set; } = "";
    public Datum? Find { get; set; }
    /// <summary>With it everything from <see cref="Find"/> up to this is looked up.</summary>
    public Datum? To { get; set; }
    /// <summary>The most keys a node holds.</summary>
    public int Keys { get; set; } = 3;
    /// <summary>The same in a table of a real size.</summary>
    public IndexScale? Scale { get; set; }
}

/// <summary>A large table: how many rows it has, and how many keys a node of its index holds.</summary>
public sealed class IndexScale
{
    public double Rows { get; set; }
    public double Keys { get; set; } = 200;
}

/// <summary>A step of a plan with its own numbers, and the steps it takes its rows from.</summary>
public sealed class PlanStep
{
    public string Step { get; set; } = "";
    public string? Detail { get; set; }
    public double Rows { get; set; }
    public double Cost { get; set; }
    public List<PlanStep> From { get; set; } = new();
}

/// <summary>A wide table split until every fact is kept once.</summary>
public sealed class TableSplit
{
    /// <summary>What decides what: "customer_id -> customer, city".</summary>
    public List<string> Depends { get; set; } = new();
    /// <summary>What the new tables are called, by what decides them: { "customer_id": "customers" }.</summary>
    public Dictionary<string, string> Names { get; set; } = new();
}

public enum DataFormat { Csv, Json }

/// <summary>A data file opened as a table: its lines here, or the file they are in.</summary>
public sealed class DataFile
{
    public string? Name { get; set; }
    [JsonConverter(typeof(LinesConverter))] public List<string>? Text { get; set; }
    public string? Path { get; set; }
    /// <summary>csv or json; seen from its name or its first letter without it.</summary>
    public DataFormat? Format { get; set; }
    /// <summary>What stands between two values: "," (the usual), ";", or "\t".</summary>
    public string? Separator { get; set; }

    private IReadOnlyList<string>? _lines;
    private Func<string, string>? _hide;
    /// <summary>What a secret's value becomes, for lines that are read from a file.</summary>
    internal Func<string, string>? Hide { get => _hide; set => (_hide, _lines) = (value, null); }

    /// <summary>Its lines; empty ones at the end are left out.</summary>
    internal IReadOnlyList<string> Lines()
    {
        if (_lines is { } known) return known;
        var lines = (Text is { } own ? own : Path is { Length: > 0 } p && System.IO.File.Exists(p) ? (Hide ?? (x => x))(System.IO.File.ReadAllText(p)).TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n').ToList() : new List<string>()).ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return _lines = lines;
    }
}

public enum CleanKind
{
    /// <summary>Spaces before and after a text go.</summary>
    Trim,
    /// <summary>Texts get the same letters: "to": upper, lower or title.</summary>
    Case,
    /// <summary>What is missing gets a value ("with").</summary>
    Fill,
    /// <summary>Values become others ("set": { "Bombay": "Mumbai", "n/a": null }).</summary>
    Replace,
    /// <summary>Rows that are there already go.</summary>
    Doubles,
    /// <summary>Rows in which something is missing go.</summary>
    Drop,
    /// <summary>Texts become numbers.</summary>
    Number,
    /// <summary>Texts become dates ("from": "dd/MM/yyyy").</summary>
    Date,
}

/// <summary>One step of cleaning a table.</summary>
public sealed class CleanStep
{
    public Moment? At { get; set; }
    public CleanKind? Do { get; set; }
    /// <summary>The columns it is about; all of them without it.</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string>? Columns { get; set; }
    public string? To { get; set; }
    public Datum? With { get; set; }
    public Dictionary<string, Datum>? Set { get; set; }
    public string? From { get; set; }
    public string? Note { get; set; }
}

/// <summary>What the operations of several structures cost, in Big-O.</summary>
public sealed class CostTable
{
    /// <summary>The operations: "Look up", "Add", "Remove".</summary>
    public List<string> Operations { get; set; } = new();
    /// <summary>For each structure what they cost: { "Array": ["1", "n", "n"] }.</summary>
    public Dictionary<string, List<string>> Of { get; set; } = new();
}

/// <summary>A piece of a document: named fields, a list, or one value.</summary>
[JsonConverter(typeof(DataNodeConverter))]
public sealed class DataNode
{
    /// <summary>Its name in the object it belongs to.</summary>
    public string? Name { get; set; }
    /// <summary>Its text, when it is one.</summary>
    public string? Value { get; set; }
    /// <summary>Its value, when it is a number, true, false or null.</summary>
    public Datum Plain { get; set; }
    public List<DataNode>? Fields { get; set; }
    public List<DataNode>? Items { get; set; }

    internal bool IsValue => Fields is null && Items is null;
    internal Datum Datum => Value is { } text ? Datum.Of(text) : Plain;
    internal DataNode? Field(string name) => Fields?.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed class DataNodeConverter : JsonConverter<DataNode>
{
    private static readonly DatumConverter One = new();

    public override DataNode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null && reader.CurrentDepth == 0) return null;
        var made = new DataNode();
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                made.Fields = new();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string name = reader.GetString()!;
                    reader.Read();
                    var field = Read(ref reader, typeToConvert, options) ?? new DataNode();
                    field.Name = name;
                    made.Fields.Add(field);
                }
                break;
            case JsonTokenType.StartArray:
                made.Items = new();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) made.Items.Add(Read(ref reader, typeToConvert, options) ?? new DataNode());
                break;
            case JsonTokenType.String: made.Value = reader.GetString(); break;
            default: made.Plain = One.Read(ref reader, typeof(Datum), options); break;
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, DataNode value, JsonSerializerOptions options)
    {
        if (value.Fields is { } fields)
        {
            writer.WriteStartObject();
            foreach (var f in fields) { writer.WritePropertyName(f.Name ?? ""); Write(writer, f, options); }
            writer.WriteEndObject();
        }
        else if (value.Items is { } items)
        {
            writer.WriteStartArray();
            foreach (var i in items) Write(writer, i, options);
            writer.WriteEndArray();
        }
        else One.Write(writer, value.Datum, options);
    }
}
