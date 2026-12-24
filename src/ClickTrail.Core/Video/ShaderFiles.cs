using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>What a shader file of the author's own is used for.</summary>
public enum ShaderUse { Surface, Effect, Change }

/// <summary>
/// A shader file of your own (HLSL): the colours of a shape's surface, an effect on the picture, or a change of scene. The name
/// of the file is enough when its values stay as they are: "waves.hlsl".
/// </summary>
[JsonConverter(typeof(OwnShaderConverter))]
public sealed class OwnShader
{
    /// <summary>The file (.hlsl).</summary>
    public string? File { get; set; }
    /// <summary>Its values by their names in the file: { "Speed": 2, "Second": "#FFAA00", "Way": [1, 0] }.</summary>
    public Dictionary<string, SolidPlace>? Values { get; set; }
    /// <summary>Up to three pictures (PNG or JPEG) that it reads with Image1(at), Image2(at) and Image3(at).</summary>
    public List<string>? Pictures { get; set; }
}

public sealed class OwnShaderConverter : WordOrSettingsConverter<OwnShader>
{
    protected override string Called => "shader";
    protected override OwnShader Of(string word) => new() { File = word };
    protected override string? Word(OwnShader v) => v.File is not null && v.Values is not { Count: > 0 } && v.Pictures is not { Count: > 0 } ? v.File : null;
}

/// <summary>A value of a shader file that can be set from outside it.</summary>
/// <param name="Name">Its name in the file.</param>
/// <param name="Kind">float, int or bool.</param>
/// <param name="Usual">What it is when nothing is said: one to four numbers.</param>
/// <param name="Low">The least it may be.</param>
/// <param name="High">The most it may be.</param>
/// <param name="Says">What the file says about it.</param>
/// <param name="Colour">Its numbers are a colour, as on the screen (0 to 1).</param>
/// <param name="Line">Its line in the file.</param>
public sealed record ShaderValue(string Name, string Kind, IReadOnlyList<double> Usual, double? Low, double? High, string? Says, bool Colour, int Line);

/// <summary>What a value is at one moment: numbers, or a colour on its way from one name to another.</summary>
public readonly record struct ShaderNow(IReadOnlyList<double> Numbers, string? From = null, string? To = null, double Share = 1)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{string.Join(",", Numbers.Select(n => n.ToString("R", CultureInfo.InvariantCulture)))}{(To is null ? "" : $" {From}>{To}@{Share:R}")}");
}

/// <summary>
/// A shader file as it was read: its values, what it can be used for, and its text made ready to be built. Every loop in it
/// that could go on for ever counts its rounds and stops, so that no file can hang the program.
/// </summary>
public sealed partial class ShaderFile
{
    /// <summary>So many rounds all loops may take together for one point of the picture.</summary>
    public const int MostRounds = 20_000;
    public const int MostValues = 24, MostPictures = 3;
    private const int MostText = 100_000;

    private ShaderFile() { }

    /// <summary>A whole file that works, with all three functions: the one of the guide and of the sheet of effects.</summary>
    public const string Sample = """
        float Speed = 1;                       // 0 to 5: how fast it moves
        float3 Second = float3(1, 0.6, 0.1);   // colour that is mixed in

        // A 3D shape: bands of light run up over it.
        float4 Surface(float2 at)
        {
            float band = smoothstep(0.7, 1, sin((Place.z * 2 - Time * Speed) * 3.1416));
            Glow = Second * band;
            return float4(lerp(Color, Second, band), 1);
        }

        // The whole picture: as if seen through water.
        float4 Effect(float2 at)
        {
            float2 p = at * Size / Size.y * 6;
            float2 way = float2(Noise(p + Time * Speed * 0.4), Noise(p + 40 - Time * Speed * 0.4)) - 0.5;
            return Picture(at + way * 0.025);
        }

        // From one scene to the next: it burns away in patches.
        float4 Change(float2 at)
        {
            float n = Noise(at * Size / Size.y * 7), edge = Share * 1.1 - 0.05;
            float4 c = n < edge ? After(at) : Before(at);
            float hot = smoothstep(0.05, 0, abs(n - edge)) * sin(Share * 3.1416);
            return float4(lerp(c.rgb, Second, hot), 1);
        }

        """;

    /// <summary>The name of the file, for messages.</summary>
    public required string Name { get; init; }
    /// <summary>The same contents have the same key.</summary>
    public required string Key { get; init; }
    /// <summary>Its text, with the values taken out and the loops counted; every line is where it was.</summary>
    public required string Text { get; init; }
    public required IReadOnlyList<ShaderValue> Values { get; init; }
    /// <summary>What it is written for, with how many numbers its function gives back (3 or 4).</summary>
    public required IReadOnlyDictionary<ShaderUse, int> Uses { get; init; }
    /// <summary>It asks for the time: the picture is another one in every frame.</summary>
    public required bool Moves { get; init; }
    /// <summary>What cannot be in it, each with its line.</summary>
    public required IReadOnlyList<string> Wrong { get; init; }

    /// <summary>Tries a file out: it is built and drawn small. Says what is wrong with it in plain words, or null. Set by the part of the program that can.</summary>
    public static Func<ShaderFile, ShaderUse, string?>? Trial { get; set; }

    /// <summary>How long one full HD picture takes with it, in seconds, once it was tried out; 0 when that is not known.</summary>
    public static Func<ShaderFile, ShaderUse, double>? Takes { get; set; }

    private static readonly Dictionary<string, ShaderFile> Known = new();

    /// <summary>A file as it is now; null (and why) when it cannot be read.</summary>
    public static ShaderFile? Open(string path, out string? wrong)
    {
        wrong = null;
        string name = Path.GetFileName(path);
        if (SolidFiles.Stamp(path) is not { } stamp) { wrong = $"the shader file was not found: {path}"; return null; }
        lock (Known) if (Known.TryGetValue(stamp + name, out var kept)) return kept;
        string text;
        try
        {
            if (new FileInfo(path).Length > MostText) { wrong = $"\"{name}\" is longer than a shader is ({MostText / 1000} KB are the most)."; return null; }
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { wrong = $"\"{name}\" cannot be opened: {ex.Message}"; return null; }
        var made = Of(text, name, stamp);
        lock (Known) { if (Known.Count > 60) Known.Clear(); Known[stamp + name] = made; }
        return made;
    }

    /// <summary>A shader from its text.</summary>
    public static ShaderFile Of(string text, string name, string? key = null)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimStart('\uFEFF');
        key ??= Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
        var clean = Clean(text);
        var wrong = new List<string>();
        int LineOf(int at) { int n = 1; for (int k = 0; k < at && k < text.Length; k++) if (text[k] == '\n') n++; return n; }
        void No(int at, string why) => wrong.Add($"\"{name}\", line {LineOf(at)}: {why}");

        // ---------------------------------------------------------------- what is not taken
        foreach (Match m in Regex.Matches(clean, @"#\s*include\b")) No(m.Index, "it takes in another file (#include), and that is not done here: put everything into this file.");
        foreach (Match m in Regex.Matches(clean, @"##")) No(m.Index, "words cannot be glued together with ## here.");
        foreach (Match m in Regex.Matches(clean, @"#\s*(line|pragma)\b")) No(m.Index, $"#{m.Groups[1].Value} is not taken here: leave it out.");
        foreach (Match m in Regex.Matches(clean, @"\b(cbuffer|tbuffer|Texture\w*|sampler\w*|Sampler\w*|RW\w+|StructuredBuffer|ByteAddressBuffer|register|technique\w*)\b"))
            No(m.Index, m.Value is "cbuffer" or "tbuffer" or "register" ? $"\"{m.Value}\" is not needed: write values as \"float Speed = 1;\", and they can be set from the composition." : $"\"{m.Value}\" is not needed: name pictures in \"pictures\" and read them with Image1(at); the picture itself comes with Picture(at).");

        // ---------------------------------------------------------------- its values: declarations outside of every function
        var cut = new List<(int At, int Length, string Now)>();
        var values = new List<ShaderValue>();
        var depth = new int[clean.Length + 1];
        for (int k = 0; k < clean.Length; k++) depth[k + 1] = depth[k] + (clean[k] is '{' or '(' ? 1 : clean[k] is '}' or ')' ? -1 : 0);
        foreach (Match m in Declared().Matches(clean))
        {
            if (depth[m.Groups["type"].Index] != 0) continue;
            string type = m.Groups["type"].Value, called = m.Groups["name"].Value, first = m.Groups["first"].Value;
            string kind = type.TrimEnd('1', '2', '3', '4') switch { "half" => "float", "uint" => "int", var other => other };
            int count = char.IsDigit(type[^1]) ? type[^1] - '0' : 1;
            // Several in one line would be hard to say anything about.
            if (first.Length == 0 && m.Groups["more"].Success || Outer(first).Contains(',') ) { No(m.Index, "write one value on each line: \"float Speed = 1;\"."); continue; }
            if (m.Groups["list"].Success) { No(m.Index, $"\"{called}\" is a list; the values that can be set are single ones (float, float2, float3, float4, int, bool). Write \"static const\" before a list that stays as it is."); continue; }
            var numbers = first.Trim() is "true" ? new List<double> { 1 } : first.Trim() is "false" or "" ? new List<double> { 0 }
                : Regex.Matches(Regex.Replace(first, @"\b(float|int|half|uint|bool)[1-4]?\b", " "), @"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?").Select(x => double.Parse(x.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();
            if (first.Length > 0 && Regex.IsMatch(Regex.Replace(first, @"\b(float|int|half|uint|bool)[1-4]?\b|\b(true|false)\b|[0-9][fF]\b|\b[eE](?=[-+]?\d)|[0-9][eE](?=[-+]?\d)", " "), @"[A-Za-z_*/]")) { No(m.Index, $"what \"{called}\" is at first has to be plain numbers, such as {(count == 1 ? "0.5" : $"float{count}({string.Join(", ", Enumerable.Repeat("0.5", count))})")}; write \"static const\" before what is worked out."); continue; }
            if (numbers.Count == 1 && count > 1) numbers = Enumerable.Repeat(numbers[0], count).ToList();
            if (numbers.Count != count) { No(m.Index, $"\"{called}\" has {count} number{(count == 1 ? "" : "s")}, and {numbers.Count} are given."); continue; }
            // What stands behind it on the line says what it is, and from where to where it goes: "// 0 to 5: how fast".
            int stop = text.IndexOf('\n', m.Index + m.Length), slash = text.IndexOf("//", m.Index + m.Length, StringComparison.Ordinal);
            if (stop < 0) stop = text.Length;
            string says = slash >= 0 && slash < stop ? text[(slash + 2)..stop].Trim() : "";
            double? low = null, high = null;
            bool colour = false;
            if (Regex.Match(says, @"^(-?\d+\.?\d*|-?\.\d+)\s*(?:to|\.\.|…|–)\s*(-?\d+\.?\d*|-?\.\d+)\s*[:,.]?\s*(.*)$") is { Success: true } range)
                (low, high, says) = (double.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture), range.Groups[3].Value);
            else if (count >= 3 && Regex.Match(says, @"^colou?r\b\s*[:,.]?\s*(.*)$", RegexOptions.IgnoreCase) is { Success: true } tint) (colour, says) = (true, tint.Groups[1].Value);
            if (values.Any(v => v.Name.Equals(called, StringComparison.OrdinalIgnoreCase))) { No(m.Index, $"there are two values called \"{called}\"."); continue; }
            if (Given.Contains(called)) { No(m.Index, $"\"{called}\" is given to every shader already: call the value something else."); continue; }
            values.Add(new ShaderValue(called, kind, numbers, low, high, says.Length > 0 ? says : null, colour, LineOf(m.Groups["type"].Index)));
            cut.Add((m.Index, m.Length, new string(m.Value.Select(c => c == '\n' ? '\n' : ' ').ToArray())));
        }
        if (depth[clean.Length] != 0 && wrong.Count == 0) wrong.Add($"\"{name}\": its brackets do not fit together: one {{ or ( is not closed, or there is one }} or ) too many.");
        if (values.Count > MostValues) wrong.Add($"\"{name}\" has {values.Count} values to set; {MostValues} are the most.");

        // ---------------------------------------------------------------- what it is for
        var uses = new Dictionary<ShaderUse, int>();
        foreach (Match m in Regex.Matches(clean, @"\b(?<back>float3|float4|half3|half4)\s+(?<name>Surface|Effect|Change)\s*\(\s*(?:in\s+)?(?:float2|half2)\s+\w+\s*\)\s*\{"))
            if (depth[m.Index] == 0) uses[Enum.Parse<ShaderUse>(m.Groups["name"].Value)] = m.Groups["back"].Value[^1] - '0';
        if (uses.Count == 0) wrong.Add($"\"{name}\" has none of the functions that are asked for: float4 Surface(float2 at) for a shape in 3D, float4 Effect(float2 at) for the picture, or float4 Change(float2 at) for a change of scene.");

        // ---------------------------------------------------------------- its loops
        // Names that stand for other text, and values that a function changes, could hide a loop that never ends: then every loop is counted.
        bool open = !Regex.IsMatch(clean, @"#\s*define\b|\b(inout|out)\b");
        var loops = new List<(int From, int To, long Rounds, int Head, int HeadEnd, string? Now)>();
        foreach (Match m in Regex.Matches(clean, @"\b(for|while)\b"))
        {
            int from = m.Index + m.Length;
            while (from < clean.Length && char.IsWhiteSpace(clean[from])) from++;
            if (from >= clean.Length || clean[from] != '(') continue;
            int end = Closing(clean, from);
            if (end < 0) { No(m.Index, $"the ( after \"{m.Value}\" has no )."); continue; }
            string inside = text[(from + 1)..end], see = clean[(from + 1)..end];
            int line = LineOf(m.Index);
            if (m.Value == "while") { loops.Add((m.Index, end, -1, from, end, $"(({(inside.Trim().Length == 0 ? "true" : inside)}) && Going_({line}))")); continue; }
            var parts = Split(see, ';');
            if (parts.Count != 3) { No(m.Index, "a \"for\" has three parts: for (int i = 0; i < 8; i++)."); continue; }
            int a = from + 1, b = a + parts[0].Length + 1, c = b + parts[1].Length + 1;
            long rounds = -1;
            int body = end + 1, last = end;
            while (body < clean.Length && char.IsWhiteSpace(clean[body])) body++;
            last = body < clean.Length && clean[body] == '{' ? Closing(clean, body) : clean.IndexOf(';', Math.Min(body, clean.Length - 1));
            if (last < 0) last = clean.Length - 1;
            if (open && Regex.Match(parts[0], @"^\s*(?:int|uint)\s+(\w+)\s*=\s*(-?\d+)\s*$") is { Success: true } start && Regex.Match(parts[1], @"^\s*(\w+)\s*(<=|>=|<|>)\s*(-?\d+)\s*$") is { Success: true } until && until.Groups[1].Value == start.Groups[1].Value
                && Regex.Match(parts[2], @"^\s*(?:(\w+)\s*(\+\+|--)|(\+\+|--)\s*(\w+)|(\w+)\s*(\+=|-=)\s*(\d+))\s*$") is { Success: true } step)
            {
                string i = start.Groups[1].Value, by = step.Groups[1].Success ? step.Groups[1].Value : step.Groups[4].Success ? step.Groups[4].Value : step.Groups[5].Value;
                long s = step.Groups[7].Success && long.TryParse(step.Groups[7].Value, out long n) ? n : 1;
                bool down = (step.Groups[2].Value + step.Groups[3].Value + step.Groups[6].Value).StartsWith('-'), less = until.Groups[2].Value[0] == '<';
                bool changed = Regex.IsMatch(clean[Math.Min(body, clean.Length)..Math.Min(last + 1, clean.Length)], $@"\b{i}\s*(=(?!=)|\+\+|--|[-+*/%&|^]=)|(\+\+|--)\s*{i}\b");
                if (by == i && !changed && down != less && s > 0 && long.TryParse(start.Groups[2].Value, out long x) && long.TryParse(until.Groups[3].Value, out long y)) rounds = Math.Max(0, (Math.Abs(y - x) + s) / s);
            }
            string? now = $"({text[a..(b - 1)]};({(parts[1].Trim().Length == 0 ? "true" : text[b..(c - 1)])}) && Going_({line});{text[c..end]})";
            loops.Add((m.Index, last, rounds, from, end, now));
        }
        // A short loop with plain numbers surely ends, and is left as it is; also when it stands in others of that kind.
        foreach (var l in loops)
        {
            long all = l.Rounds;
            foreach (var o in loops) if (all >= 0 && o.From < l.From && o.To >= l.To) all = o.Rounds < 0 ? -1 : all * Math.Max(1, o.Rounds);
            if (all is < 0 or > 65_536 || l.Rounds > 1024) cut.Add((l.Head, l.HeadEnd + 1 - l.Head, l.Now!));
        }

        return new ShaderFile
        {
            Name = name, Key = key, Text = Changed(text, cut), Values = values, Uses = uses, Wrong = wrong,
            Moves = Regex.IsMatch(clean, @"\bTime\b"),
        };
    }

    /// <summary>Words that are given to every shader: no value may be called so.</summary>
    public static readonly IReadOnlySet<string> Given = new HashSet<string>(StringComparer.Ordinal)
    {
        "Time", "Size", "Unit", "Share", "Paper", "Ink", "Accent", "Color", "Place", "Normal", "Glow", "Rough", "Metal", "Height", "Picture", "Before", "After", "Image1", "Image2", "Image3", "Noise", "Chance", "Turned", "Surface", "Effect", "Change",
    };

    [GeneratedRegex(@"(?<=^|[;}\n])[ \t]*(?:uniform\s+)?(?<type>(?:float|half|int|uint|bool)[1-4]?)\s+(?<name>[A-Za-z_]\w*)\s*(?<list>\[[^\]]*\]\s*)?(?:=\s*(?<first>[^;{}]*|\{[^{}]*\}))?\s*(?<more>,[^;()]*)?;")]
    private static partial Regex Declared();

    /// <summary>The text with every comment and every quoted word blanked out: each other sign stays where it is.</summary>
    public static string Clean(string text)
    {
        var made = text.ToCharArray();
        for (int k = 0; k < made.Length; k++)
        {
            if (made[k] == '/' && k + 1 < made.Length && made[k + 1] == '/') while (k < made.Length && made[k] != '\n') made[k++] = ' ';
            else if (made[k] == '/' && k + 1 < made.Length && made[k + 1] == '*')
            {
                int end = text.IndexOf("*/", k + 2, StringComparison.Ordinal);
                end = end < 0 ? made.Length : end + 2;
                for (; k < end; k++) if (made[k] != '\n') made[k] = ' ';
                k--;
            }
            else if (made[k] == '"') { made[k++] = ' '; while (k < made.Length && made[k] != '"' && made[k] != '\n') made[k++] = ' '; if (k < made.Length && made[k] == '"') made[k] = ' '; }
        }
        return new string(made);
    }

    private static int Closing(string text, int open)
    {
        char a = text[open], b = a == '(' ? ')' : '}';
        int deep = 0;
        for (int k = open; k < text.Length; k++) { if (text[k] == a) deep++; else if (text[k] == b && --deep == 0) return k; }
        return -1;
    }

    private static List<string> Split(string text, char at)
    {
        var made = new List<string>();
        int deep = 0, from = 0;
        for (int k = 0; k < text.Length; k++)
        {
            if (text[k] is '(' or '[' or '{') deep++;
            else if (text[k] is ')' or ']' or '}') deep--;
            else if (text[k] == at && deep == 0) { made.Add(text[from..k]); from = k + 1; }
        }
        made.Add(text[from..]);
        return made;
    }

    /// <summary>What is not inside of any bracket.</summary>
    private static string Outer(string text)
    {
        var made = new StringBuilder();
        int deep = 0;
        foreach (char c in text) { if (c is '(' or '{') deep++; else if (c is ')' or '}') deep--; else if (deep == 0) made.Append(c); }
        return made.ToString();
    }

    /// <summary>The text with some of its pieces changed; a loop inside another's head does not occur.</summary>
    private static string Changed(string text, List<(int At, int Length, string Now)> cut)
    {
        var made = new StringBuilder();
        int from = 0;
        foreach (var (at, length, now) in cut.OrderBy(c => c.At))
        {
            if (at < from) continue;
            made.Append(text, from, at - from).Append(now);
            from = at + length;
        }
        return made.Append(text, from, text.Length - from).ToString();
    }

    // ------------------------------------------------------------------ values from the composition

    /// <summary>
    /// Shader files that take longer for one picture than the video shows it: they work, but the preview stutters and
    /// the render takes longer. Each says how much.
    /// </summary>
    public static IReadOnlyList<ContentNote> Slow(VideoComposition c)
    {
        var made = new List<ContentNote>();
        double size = c.Size.Width * (double)c.Size.Height / (1920.0 * 1080), frame = 1.0 / Math.Max(1, c.Canvas.Fps);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            var used = (s.Solid?.Shapes ?? new()).Select(x => (x.Shader, Use: ShaderUse.Surface))
                .Concat((s.Elements ?? new()).Select(e => (e.Shader, Use: ShaderUse.Effect))).Append((Shader: s.TransitionShader, Use: ShaderUse.Change));
            foreach (var (own, use) in used)
            {
                if (own?.File is not { Length: > 0 } path || Open(path, out _) is not { } file || Trial?.Invoke(file, use) is not null) continue;
                double takes = (Takes?.Invoke(file, use) ?? 0) * size;
                if (takes <= frame) continue;
                string note = string.Create(CultureInfo.InvariantCulture, $"Scene {i + 1}: the shader \"{file.Name}\" takes about {(takes < 1 ? $"{takes * 1000:0} ms" : $"{takes:0.0} s")} for one picture{(use == ShaderUse.Surface ? " where its shape is large" : "")} on this computer, and a picture is shown for {frame * 1000:0} ms: the preview stutters, and each second of it takes about {takes * c.Canvas.Fps:0.#} s to render. Fewer rounds in its loops make it quicker.");
                if (!made.Any(n => n.Text == note)) made.Add(new ContentNote(i, "shader", note));
            }
        }
        return made;
    }

    /// <summary>The known word that is most like a wrong one; null when none is.</summary>
    public static string? Nearest(string word, IEnumerable<string> known) => UnknownNames.Nearest(word, known);

    public ShaderValue? Value(string name) => Values.FirstOrDefault(v => v.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What is wrong with a value that is given, or null.</summary>
    public string? Problem(string name, SolidPlace given)
    {
        var (whole, letter) = Letter(name.Trim());
        if (letter >= 0 && Value(name) is null && Value(whole) is { } of) return letter >= of.Usual.Count ? $"\"{of.Name}\" has {of.Usual.Count} number{(of.Usual.Count == 1 ? "" : "s")}, so it has no \"{name}\"." : null;
        if (Value(name) is not { } v)
            return $"\"{Name}\" has no value \"{name}\"{(UnknownNames.Nearest(name, Values.Select(x => x.Name)) is { } near ? $" (did you mean \"{near}\"?)" : Values.Count > 0 ? $": it has {string.Join(", ", Values.Select(x => x.Name))}" : "; write \"float " + name + " = 1;\" at its top to give it one")}.";
        if (given.Words is { } words)
            return v.Usual.Count < 3 ? $"\"{v.Name}\" is {(v.Usual.Count == 1 ? "a number" : "two numbers")}, not \"{words}\"." : FigureInks.Has(words) ? null : $"\"{words}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\".";
        var n = given.Numbers ?? new();
        if (n.Count != 1 && n.Count != v.Usual.Count) return $"\"{v.Name}\" has {v.Usual.Count} number{(v.Usual.Count == 1 ? "" : "s")}; {n.Count} are given.";
        if (n.Any(x => !double.IsFinite(x) || Math.Abs(x) > 1e6)) return $"\"{v.Name}\" has to be a number.";
        if (v.Low is { } low && v.High is { } high && n.FirstOrDefault(x => x < low || x > high, double.NaN) is var off && !double.IsNaN(off)) return $"\"{v.Name}\" goes from {Solids.Number(low)} to {Solids.Number(high)}; {Solids.Number(off)} is outside.";
        return null;
    }

    /// <summary>The numbers of a value as given: one number stands for all of them.</summary>
    public static IReadOnlyList<double> Numbers(ShaderValue v, SolidPlace? given)
    {
        if (given?.Words is { } words) return words.StartsWith('#') ? ColourOf(words, v.Usual.Count) : v.Usual;
        if (given?.Numbers is not { Count: > 0 } n) return v.Usual;
        return n.Count == 1 && v.Usual.Count > 1 ? Enumerable.Repeat(n[0], v.Usual.Count).ToList() : n;
    }

    private static IReadOnlyList<double> ColourOf(string hex, int count)
    {
        var (r, g, b) = FigureInks.Parts(hex);
        return count == 4 ? new[] { r / 255.0, g / 255.0, b / 255.0, 1 } : new[] { r / 255.0, g / 255.0, b / 255.0 };
    }

    /// <summary>Settings of an effect as values: a number each; one of several numbers is named with its letter ("Second.r", "Way.x").</summary>
    internal static IEnumerable<(string, SolidPlace)> Given2(IReadOnlyDictionary<string, double>? settings) => (settings ?? new Dictionary<string, double>()).Select(s => (s.Key, new SolidPlace { Numbers = new() { s.Value } }));

    /// <summary>"Second.g" is the second number of "Second"; a name alone is all of them.</summary>
    public static (string Name, int Number) Letter(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 && dot == name.Length - 2 && "xyzwrgba".IndexOf(char.ToLowerInvariant(name[^1])) is >= 0 and var k ? (name[..dot], k % 4) : (name, -1);
    }

    /// <summary>The names one number goes by: "Second.x" is also "Second.r", and is changed with all of "Second".</summary>
    public static IEnumerable<string> Called(string name)
    {
        yield return name;
        var (of, k) = Letter(name);
        if (k < 0) yield break;
        yield return $"{of}.{"xyzw"[k]}";
        yield return $"{of}.{"rgba"[k]}";
        yield return of;
    }

    /// <summary>A setting before any move changes it: as given with the effect, else as in "values", else as the file has it.</summary>
    public static double Usual(OwnShader own, IReadOnlyDictionary<string, double>? settings, string name)
    {
        double? Given(string n) => settings is null ? null : settings.Where(s => s.Key.Trim().Equals(n, StringComparison.OrdinalIgnoreCase)).Select(s => (double?)s.Value).FirstOrDefault();
        var (of, k) = Letter(name);
        foreach (var called in Called(name)) if (Given(called) is { } own_) return own_;
        if (own.File is null || Open(own.File, out _)?.Value(of) is not { } v) return 0;
        var n = Numbers(v, own.Values?.FirstOrDefault(g => g.Key.Trim().Equals(v.Name, StringComparison.OrdinalIgnoreCase)).Value);
        return n[Math.Clamp(k, 0, n.Count - 1)];
    }

    /// <summary>What is wrong with the way a shader is named and used, each with what to write instead.</summary>
    /// <param name="use">What it is to do.</param>
    /// <param name="own">The setting.</param>
    /// <param name="more">Values that are set elsewhere: in a step, in the settings of an effect.</param>
    public static IEnumerable<string> Problems(ShaderUse use, OwnShader own, IEnumerable<(string Name, SolidPlace Value)>? more = null)
    {
        if (string.IsNullOrWhiteSpace(own.File)) { yield return "\"shader\" needs its \"file\" (.hlsl)."; yield break; }
        if (Open(own.File, out var why) is not { } file) { yield return why!; yield break; }
        foreach (var w in file.Wrong) yield return w;
        if (file.Wrong.Count > 0) yield break;
        if (!file.Uses.ContainsKey(use))
        {
            string wanted = use switch { ShaderUse.Surface => "a shape needs float4 Surface(float2 at)", ShaderUse.Effect => "an effect needs float4 Effect(float2 at)", _ => "a change of scene needs float4 Change(float2 at)" };
            yield return $"\"{file.Name}\" has {string.Join(" and ", file.Uses.Keys.Select(u => u.ToString()))}, but {wanted}.";
            yield break;
        }
        foreach (var (name, value) in (own.Values ?? new()).Select(v => (v.Key, v.Value)).Concat(more ?? Array.Empty<(string, SolidPlace)>())) if (file.Problem(name, value) is { } off) yield return off;
        if (own.Pictures is { Count: > MostPictures } many) yield return $"a shader takes up to {MostPictures} \"pictures\"; {many.Count} are given.";
        foreach (var p in own.Pictures ?? new()) if (SolidPicture.FromFile(p) is null) yield return $"a picture for the shader was not found: {p}";
        if (Trial?.Invoke(file, use) is { } failed) yield return failed;
    }
}
