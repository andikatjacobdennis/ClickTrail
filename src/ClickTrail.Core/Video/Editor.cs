using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>An editor scene: code in a window that is stepped through, typed, changed and tested, with what goes with it beside it.</summary>
    public Editor? Editor { get; set; }
}

public sealed class Editor
{
    /// <summary>The files, each a tab. For one file its name, code and language can stand on the editor itself.</summary>
    public List<EditorFile> Files { get; set; } = new();
    public string? Name { get; set; }
    /// <summary>The code: text with line breaks, or a list of lines.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Code { get; set; }
    public string? Language { get; set; }
    /// <summary>A debugger: an arrow in the margin stands on the line that runs.</summary>
    public bool Debug { get; set; }
    public List<EditorStep> Steps { get; set; } = new();
    /// <summary>What stands beside the code (see <see cref="Editors.PanelNames"/>); worked out from what the steps use without it.</summary>
    public List<string>? Panels { get; set; }
    /// <summary>Lines folded away from the start ("12-30"): the first stays, with "… 18 lines" behind it.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Folded { get; set; }
    public List<EditorTest> Tests { get; set; } = new();
    /// <summary>The runs of the tests are marked as test first is taught: failing, passing, tidied up.</summary>
    public bool TestFirst { get; set; }
    /// <summary>The lines the tests ran ("1-4,7").</summary>
    [JsonConverter(typeof(TextConverter))] public string? Covered { get; set; }
    /// <summary>Who last changed which lines, and when.</summary>
    public List<EditorAuthor> Authors { get; set; } = new();
    /// <summary>The classes beside the code, written as a diagram scene's lines are; read from the code without it.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Classes { get; set; }
    /// <summary>What a file of infrastructure makes; read from the file without it.</summary>
    public List<EditorResource> Resources { get; set; } = new();
    /// <summary>One call with two classes behind it, side by side, instead of files and steps.</summary>
    public EditorSame? Same { get; set; }
}

public sealed class EditorFile
{
    public string Name { get; set; } = "";
    [JsonConverter(typeof(LinesConverter))] public List<string> Code { get; set; } = new();
    public string? Language { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Folded { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Covered { get; set; }
    public List<EditorAuthor> Authors { get; set; } = new();
}

/// <summary>One step of the lesson. Lines are counted as the viewer sees them at that moment.</summary>
public sealed class EditorStep
{
    public Moment? At { get; set; }
    public string? Note { get; set; }
    /// <summary>The file whose tab comes to the front.</summary>
    public string? File { get; set; }
    /// <summary>The line that runs (the debugger's arrow goes there), or the one that is lit.</summary>
    public int? Line { get; set; }
    /// <summary>Lines that are lit ("4-6", "2,5"), or "all".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Lines { get; set; }
    /// <summary>A breakpoint is set on this line, or taken away again.</summary>
    public int? Stop { get; set; }
    /// <summary>The variables after the line has run.</summary>
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Values { get; set; }
    /// <summary>What the line prints.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Print { get; set; }
    public EditorTyping? Type { get; set; }
    public EditorReplace? Replace { get; set; }
    public EditorError? Error { get; set; }
    /// <summary>Typed over the word that is wrong; true when the change before has put it right.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Fix { get; set; }
    public EditorSuggest? Suggest { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Fold { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Open { get; set; }
    /// <summary>The method that is called: "Order.Total", or its line ("12", "Order.cs:12").</summary>
    [JsonConverter(typeof(TextConverter))] public string? Call { get; set; }
    /// <summary>Back to the call; the value that comes back, or true.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Return { get; set; }
    /// <summary>An error is raised here and goes up the calls until a handler takes it.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Throw { get; set; }
    public EditorComment? Comment { get; set; }
    /// <summary>An answer to the first comment that has none.</summary>
    public EditorAnswer? Answer { get; set; }
    /// <summary>The tests run.</summary>
    public bool Run { get; set; }
    /// <summary>Arrows from where a class is used to the class: a class's name, or true for all.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Uses { get; set; }
}

public sealed class EditorTyping
{
    /// <summary>The number the first new line gets; after the line that is lit, or at the end, without it.</summary>
    public int? Line { get; set; }
    [JsonConverter(typeof(LinesConverter))] public List<string> Text { get; set; } = new();
    /// <summary>A planned slip that is put right: true, or the word as it is typed wrongly first.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Slip { get; set; }
}

public sealed class EditorReplace
{
    [JsonConverter(typeof(TextConverter))] public string Lines { get; set; } = "";
    /// <summary>What stands there afterwards; lines that stay the same stay where they are.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> With { get; set; } = new();
}

public sealed class EditorError
{
    public int? Line { get; set; }
    /// <summary>The words with the wavy line under them; the whole line without it.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Text { get; set; }
    public string Message { get; set; } = "";
}

public sealed class EditorSuggest
{
    [JsonConverter(typeof(TextListConverter))] public List<string> Items { get; set; } = new();
    [JsonConverter(typeof(TextConverter))] public string Pick { get; set; } = "";
    /// <summary>Typed after it ("();").</summary>
    [JsonConverter(typeof(TextConverter))] public string? Then { get; set; }
}

public sealed class EditorComment
{
    public int? Line { get; set; }
    public string? By { get; set; }
    public string Text { get; set; } = "";
}

public sealed class EditorAnswer
{
    public string? By { get; set; }
    public string Text { get; set; } = "";
}

public sealed class EditorTest
{
    public string Name { get; set; } = "";
    /// <summary>pass, fail or skip; or one for each run (["fail", "pass"]), the last of them for later runs.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string> Result { get; set; } = new() { "pass" };
    public double? Seconds { get; set; }

    internal string In(int run) => (Result.Count == 0 ? "pass" : Result[Math.Clamp(run - 1, 0, Result.Count - 1)]).Trim().ToLowerInvariant();
}

public sealed class EditorAuthor
{
    [JsonConverter(typeof(TextConverter))] public string Lines { get; set; } = "";
    public string By { get; set; } = "";
    [JsonConverter(typeof(TextConverter))] public string? Date { get; set; }
}

public sealed class EditorResource
{
    public string Name { get; set; } = "";
    public string? Kind { get; set; }
    public string? Icon { get; set; }
    [JsonConverter(typeof(TextConverter))] public string Lines { get; set; } = "";
    public List<string> Needs { get; set; } = new();
}

/// <summary>The same call with another class behind it.</summary>
public sealed class EditorSame
{
    [JsonConverter(typeof(TextConverter))] public string Call { get; set; } = "";
    public List<EditorSide> Two { get; set; } = new();
}

public sealed class EditorSide
{
    public string Name { get; set; } = "";
    [JsonConverter(typeof(LinesConverter))] public List<string> Code { get; set; } = new();
    public string? Language { get; set; }
    /// <summary>What the call gives; worked out when the method is one sum or one text.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Result { get; set; }
}

/// <summary>One word, or a list of them.</summary>
public sealed class OneOrMoreConverter : JsonConverter<List<string>>
{
    private static readonly TextListConverter Many = new();
    private static readonly TextConverter One = new();

    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType is JsonTokenType.Null ? null : reader.TokenType == JsonTokenType.StartArray ? Many.Read(ref reader, typeToConvert, options) : new List<string> { One.Read(ref reader, typeof(string), options) ?? "" };

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        if (value.Count == 1) writer.WriteStringValue(value[0]);
        else Many.Write(writer, value, options);
    }
}

/// <summary>Editor scenes: code that is written, run, tested and changed before the viewer's eyes.</summary>
public sealed class EditorFamily : SceneFamily<Editor>
{
    public override SceneKind Kind => SceneKind.Editor;
    public override string Summary => N("code in an editor: a debugger's steps, values, calls and output, typing, changes, tests, review, and its classes beside it");
    public override string Example => """{ "name": "Total.cs", "code": "int total = 0;\ntotal += 5;", "debug": true, "steps": [{ "line": 1, "values": { "total": 0 } }, { "line": 2, "values": { "total": 5 } }] }""";
    public override string Guide => """
        editor { name, code, language, or files [{ name, code, language }] (each a tab), debug (true: a debugger's arrow stands on the line that runs),
        steps, and what goes with them below }. Step N comes with sentence N + 1. Lines are counted as the viewer sees them at that
        moment; long files scroll by themselves and get a small map. A step has a note, and what happens in it, any of:
        - file (its tab comes to the front), line (runs, or is lit), lines ("4-6", "2,5", "all"), stop (a breakpoint; the same again takes it away)
        - values { "total": 5 } (after the line has run: at its end and in the watch panel, what changed flashing), print (lines of output)
        - call "Order.Total" (or its line, "Order.cs:12"): an arrow jumps to it and it goes on the call stack; values with it are what it is given;
          return (true, or the value that comes back); throw "StockException: none left" (or true when its line has the words): it goes up the
          calls to the handler that takes it, worked out from the code
        - type { line, text, slip } (new lines, typed in; slip true: one planned mistake, put right), replace { lines, with } (changed line by line),
          suggest { items, pick, then } (a list opens as it is typed and puts one in)
        - error { line, text, message } (a wavy line and a tip), fix (typed over it; true when a change has put it right), fold "3-9", open "3-9"
        - comment { line, by, text } and answer { by, text } (a review, one at a time), run: true (the tests), uses "Order" or true (arrows
          from where a class is used to the class, thicker the more often)
        Beside the code: tests [{ name, result ("pass", "fail", "skip", or one for each run: ["fail", "pass"]), seconds }] with testFirst (true:
        failing, passing, tidied up), covered "1-4,7" (the lines the tests ran), authors [{ lines, by, date }], folded "12-30" (from the start),
        classes (lines as a diagram scene has them, or panels ["classes"] to read them from the code; each is lit while its code is, and
        changes with it), and for files of infrastructure the resources each block makes (read from the file, or resources [{ name, kind, lines,
        needs }]). panels lists what is shown (watch, output, stack, tests, map, blame, coverage, classes, resources) when not all of it should be.
        A name in the code is underlined when the narration says it (everyday words only between backticks). Values, returns and output that
        simple lines give are worked out and compared with what the steps say.
        One call, two classes: editor { same: { call: "discount.Apply(1000)", two: [{ name, code }, { name, code }] } }: each result is worked out
        when the method is one sum; else give each its result.
        """;

    protected override Editor? In(Scene s) => s.Editor;

    protected override IEnumerable<string?> Words(Editor e) =>
        e.Steps.SelectMany(s => new[] { s.Note, s.Error?.Message, s.Comment?.Text, s.Answer?.Text }).Concat(e.Tests.Select(t => t.Name));

    protected override IEnumerable<string> Problems(Editor e, Scene s) => e.Same is { } same ? EditorVersus.Problems(same) : Editors.Problems(e);

    protected override ScenePlan Plan(Editor e, Scene s, PlanInput input) => e.Same is { } same ? EditorVersus.Plan(same, input) : new EditorDrawing(e, s, input).Plan();

    protected override string? Describe(Editor e, Scene s) => e.Same is { } same ? EditorVersus.Describe(same) : Editors.Describe(e);
}
