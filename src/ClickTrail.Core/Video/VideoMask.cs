using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A video's file with every text in it changed, for a problem report.</summary>
/// <param name="Json">As long as the real one, scene for scene and letter for letter, but it says nothing.</param>
/// <param name="Texts">How many texts were changed.</param>
/// <param name="LeftOut">How many settings are not in it, because ClickTrail does not know their names.</param>
/// <param name="Files">The name each file has in it, and the file itself (its path as the video writes it).</param>
/// <param name="Broken">What is wrong with the changed file but not with the real one: where a text had to stay as it was.</param>
public sealed record MaskedVideo(string Json, int Texts, int LeftOut, IReadOnlyList<(string Name, NamedFile File)> Files, IReadOnlyList<string> Broken);

/// <summary>
/// Changes every text of a composition or a playlist into made-up words, so its file can be sent with a problem report.
/// A word becomes the same made-up word everywhere, of the same length and in the same letter case, so what waits for a
/// word, points to a box by its name or lights a line of code still does. Settings (kinds, colours, times, sizes, the
/// names of effects) and the words of programming languages stay. The made-up words are drawn by chance and kept nowhere,
/// so they cannot be turned back.
/// </summary>
public static partial class VideoMask
{
    /// <exception cref="InvalidDataException">The file is not JSON, or neither a composition nor a playlist.</exception>
    public static MaskedVideo Of(string json)
    {
        var root = VideoWords.Parse(json);
        bool playlist = VideoWords.IsPlaylist(root);
        var files = new List<(string Name, NamedFile File)>();
        var before = new List<VideoComposition?>();
        foreach (var (_, video, _) in VideoWords.Videos(root))
        {
            var c = Read(video);
            before.Add(c);
            if (c is null) continue;
            foreach (var f in CompositionFiles.Of(c).Where(f => files.All(x => x.File.Path != f.Path)))
                files.Add((f.Kind is NamedFileKind.Folder or NamedFileKind.Repository ? $"folder-{files.Count + 1:00}" : $"file-{files.Count + 1:00}" + Path.GetExtension(f.Path).ToLowerInvariant(), f));
        }
        var names = files.ToDictionary(f => f.File.Path, f => f.Name, StringComparer.Ordinal);
        var stay = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (best, work) = Try();
        for (int tries = 0; best.Broken.Count > 0 && tries < 12; tries++)
        {
            // A problem names in quotes what it does not find. When that is a word ClickTrail itself knows ("answer 2",
            // or a variable called "total"), it stays in every text.
            var named = best.Broken.SelectMany(b => Quoted().Matches(b)).SelectMany(q => Letters().Matches(q.Value)).Select(w => w.Value)
                .Concat(best.Broken.SelectMany(b => Letters().Matches(b)).Select(w => w.Value).Where(w => work.Real(w) != w)).Select(work.Real)
                .Where(w => KnownWords.Value.Contains(w) && !stay.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (named.Count == 0) break;
            stay.UnionWith(named);
            var (next, now) = Try();
            if (Score(next) > Score(best)) break;
            (best, work) = (next, now);
        }
        return best;

        // A video that cannot be read says only the first thing it stumbles on.
        static int Score(MaskedVideo m) => m.Broken.Sum(b => b.Contains(Unread, StringComparison.Ordinal) ? 1000 : 1);

        (MaskedVideo, Work) Try()
        {
            var w = new Work(root, names, stay);
            var made = (JsonObject)w.Walk(root, playlist ? typeof(VideoPlaylist) : typeof(VideoComposition), "", null, false)!;
            return (new MaskedVideo(made.ToJsonString(Indented), w.Texts, w.LeftOut, files, Broken(before, made, playlist)), w);
        }
    }

    [GeneratedRegex("\"[^\"\r\n]+\"", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[\p{L}\p{M}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Letters();

    private const string Unread = "it cannot be read any more: ";

    /// <summary>The problems a changed file has that the real one has not.</summary>
    private static List<string> Broken(List<VideoComposition?> before, JsonObject made, bool playlist)
    {
        var broken = new List<string>();
        var after = VideoWords.Videos(made).Select(v => Read(v.Video)).ToList();
        for (int i = 0; i < after.Count && i < before.Count; i++)
        {
            if (before[i] is not { } was) continue;
            if (after[i] is not { } now) { broken.Add((playlist ? $"Video {i + 1}: " : "") + Unread + Why(VideoWords.Videos(made)[i].Video)); continue; }
            var known = was.Validate().GroupBy(Place).ToDictionary(g => g.Key, g => g.Count());
            foreach (var place in now.Validate().GroupBy(Place))
                broken.AddRange(place.Skip(known.GetValueOrDefault(place.Key)).Select(p => (playlist ? $"Video {i + 1}, " : "") + p));
        }
        return broken;
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>"Scene 4" of a problem that is about a scene.</summary>
    private static string Place(string problem) => problem.StartsWith("Scene ", StringComparison.Ordinal) && problem.IndexOf(':') is > 0 and var colon ? problem[..colon] : "";

    private static VideoComposition? Read(JsonObject video)
    {
        try { return VideoComposition.FromText(video.ToJsonString()); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or ArgumentException) { return null; }
    }

    private static string Why(JsonObject video)
    {
        try { VideoComposition.FromText(video.ToJsonString()); return ""; }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or ArgumentException) { return ex.Message; }
    }

    // ------------------------------------------------------------------------------------------------ what stays

    /// <summary>
    /// Every name ClickTrail itself knows: the choices of its settings, and the short texts written in its own code (names
    /// of effects, icons, looks, pieces of a laboratory, words of a step). They are the same for everybody.
    /// </summary>
    private static readonly Lazy<HashSet<string>> Known = new(() =>
    {
        var assembly = typeof(VideoComposition).Assembly;
        var known = new HashSet<string>(Literals(assembly.ManifestModule).Where(t => t.Length is > 0 and <= 40 && !t.Contains('\n', StringComparison.Ordinal)).Select(t => t.Trim()), StringComparer.Ordinal);
        foreach (var type in assembly.GetTypes().Where(t => t.IsEnum && t.Namespace == typeof(VideoComposition).Namespace))
            foreach (var name in Enum.GetNames(type)) known.Add(JsonNamingPolicy.KebabCaseLower.ConvertName(name));
        return known;
    });

    /// <summary>The words of those names, each alone ("conical" of "conical flask").</summary>
    private static readonly Lazy<HashSet<string>> KnownWords = new(() => Known.Value.SelectMany(t => Letters().Matches(t)).Select(m => m.Value).Where(w => w.Length > 1).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>The texts written in the code of a program, one after the other as it keeps them.</summary>
    private static List<string> Literals(Module module)
    {
        const int texts = 0x70000000;
        var found = new List<string>();
        for (int at = 1; at < 0x00FFFFFF;)
        {
            string text;
            try { text = module.ResolveString(texts | at); }
            catch (ArgumentException) { break; } // after the last one
            found.Add(text);
            // Each is kept as its length in bytes (one, two or four bytes long), its letters of two bytes, and one byte more.
            int bytes = text.Length * 2 + 1;
            at += bytes + (bytes < 0x80 ? 1 : bytes < 0x4000 ? 2 : 4);
        }
        return found;
    }

    /// <summary>The name of every setting of anything a video is made of.</summary>
    private static readonly Lazy<HashSet<string>> Settings = new(() => typeof(VideoComposition).Assembly.GetTypes()
        .Where(t => t.Namespace == typeof(VideoComposition).Namespace && !t.IsEnum && !t.ContainsGenericParameters)
        .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>Languages code is written in, and the fonts that come with the system: a font of one's own could name its owner.</summary>
    private static readonly HashSet<string> CodeLanguages = new("""
        csharp cs c# java javascript js typescript ts python py sql html css xml json yaml yml bash sh shell powershell ps1 pwsh cpp c++ c go rust php ruby kotlin swift text txt plain
        plaintext markdown md razor cshtml xaml dockerfile http ini toml diff terraform tf hcl bicep r scala dart lua perl vb fsharp console cmd graphql proto kql tsx jsx
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Fonts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Segoe UI", "Segoe UI Semibold", "Segoe UI Light", "Segoe Print", "Segoe Script", "Segoe UI Symbol", "Consolas", "Cascadia Code", "Cascadia Mono", "Arial", "Calibri", "Cambria",
        "Cambria Math", "Verdana", "Georgia", "Tahoma", "Trebuchet MS", "Times New Roman", "Courier New", "Comic Sans MS", "Ink Free", "Bahnschrift", "Nirmala UI", "Lucida Console", "Impact",
        "title", "text", "body", "code", "math", "note", "captions",
    };

    /// <summary>
    /// Words that stay wherever they are: those of programming, query and command languages. They keep code looking and
    /// parsing like code, and say nothing about anybody ("return", "select", "commit", "if").
    /// </summary>
    private static readonly HashSet<string> Always = new("""
        abstract and as async await base bool boolean break byte case catch char checked class const constexpr continue debugger decimal default def del delegate delete dim do double echo elif
        else elseif end enum eval event explicit export extends extern false final finally fixed float fn for foreach from function func get global go goto if implements implicit import in init
        instanceof int interface internal is lambda let lock long loop mut namespace new nil none not null nullptr object of operator or out override package params pass private protected public raise
        range readonly record ref repeat required return sbyte sealed self set short sizeof stackalloc static str string struct super switch template then this throw throws trait true try type
        typedef typename typeof uint ulong unchecked union unsafe until use ushort using val var virtual void volatile when where while with yield
        select insert update into values join inner outer left right full cross on group by having order asc desc distinct top limit offset fetch next rows only count sum avg min max
        create table view index alter drop primary foreign key references constraint unique check begin commit rollback transaction exists between like all any over partition
        varchar nvarchar bit date datetime time timestamp numeric real text integer bigint smallint serial identity
        git clone add branch checkout merge rebase push pull tag stash reset revert restore cherry pick log status diff show remote origin main master head feature hotfix release squash amend hard soft
        mixed force no ff only continue abort apply drop pop list verify
        az aws gcloud docker kubectl npm npx dotnet pip python node java mvn gradle terraform curl wget ssh sudo cd ls dir cat rm cp mv mkdir touch grep find sed awk run build test install start stop
        exec ps images logs inspect compose up down init plan destroy stages stage jobs job steps step script task pool trigger triggers needs uses with env name runs vmimage steps condition
        succeeded failed always canceled skipped deployment environment strategy runonce deploy matrix parallel dependson pr push schedules cron branches include exclude paths artifact artifacts publish
        download cache restore pack nuget
        sin cos tan sec csc cot asin acos atan sinh cosh tanh log ln lg exp sqrt cbrt abs floor ceil round sign mod gcd lcm lim inf sup det dim deg arg max min
        get post put patch head options delete http https tcp udp dns tls ssl icmp ip arp dhcp get
        first last least best read write work sleep wait unlock
        am dd mm yy yyyy hh ss
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Keys = new("""
        ctrl control shift alt cmd command option mod win windows meta fn enter return esc escape tab space backspace delete del insert ins home end pageup pagedown pgup pgdn up down left right
        plus minus prtsc printscreen capslock numlock scrolllock pause break menu apps
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>Kinds of scenes whose settings are formulae: what does not read like words is left as it is there.</summary>
    private static readonly HashSet<string> OfFormulae = new(StringComparer.OrdinalIgnoreCase) { "math", "plot", "chemistry", "bits", "logic", "geometry", "automaton", "solid", "structure" };

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "bmp", "webp", "svg", "wav", "mp3", "m4a", "wma", "ogg", "flac", "mp4", "mov", "avi", "webm", "cube", "csv", "tsv", "txt", "md", "json", "html", "css", "js", "ts", "tsx",
        "jsx", "xml", "yml", "yaml", "cs", "csproj", "sln", "slnx", "props", "config", "java", "py", "go", "rs", "cpp", "h", "sql", "ps1", "sh", "tf", "bicep", "dockerfile", "ttf", "otf", "zip", "pdf", "docx", "xlsx", "ctrail", "log",
        "vtt", "srt", "razor", "cshtml", "xaml", "ini", "toml", "lock",
    };

    // ------------------------------------------------------------------------------------------------ the parts of a text

    [GeneratedRegex(@"^[+-]?\d{1,6}(?:[.,:]\d{1,6}){0,2}\s?(?:%|s|ms|min|h|px|x|KB|MB|GB|TB)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"^\s*\d{1,4}(?:\s*-\s*\d{1,4})?(?:\s*,\s*\d{1,4}(?:\s*-\s*\d{1,4})?)*\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex LineNumbers();

    [GeneratedRegex("""
        (?<stays>\[/?(?:slow|fast|soft|stress|pause)\b[^\]\r\n]*\]|https?://|www\.|mailto:|(?<=\.)(?<ext>[A-Za-z0-9]{1,10})(?=$|[\s"'<>),;:\]]))
        |(?<date>(?<!\d)(?:19|20)\d\d-[01]\d-[0-3]\d(?!\d)|(?<![\d/.])[0-3]?\d([/.\-])[0-3]?\d\1(?:19|20)\d\d(?![\d/]))
        |(?<=(?:^|[\s"'])--?)(?<option>[A-Za-z][A-Za-z\-]*)
        |(?<address>(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?![\d.]))
        |(?<digits>(?<![\p{L}\p{M}_\d])\d{2,}(?:[ \-./()]{1,2}\d{2,})*(?![\p{L}\p{M}_\d]))
        |(?<token>[\p{L}\p{M}\p{Nd}_]+)
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Part();

    private sealed class Work
    {
        private readonly IReadOnlyDictionary<string, string> _files;
        private readonly IReadOnlySet<string> _stay;
        private readonly Dictionary<string, string> _made = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _real = new(StringComparer.Ordinal);
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        /// <summary>The file's own letters by their part of Unicode: letters of other scripts become others of the same script.</summary>
        private readonly Dictionary<int, char[]> _letters;
        /// <summary>All days move by as many, so what came first still does.</summary>
        private readonly int _days = Random.Shared.Next(40, 700);

        public int Texts { get; private set; }
        public int LeftOut { get; private set; }

        /// <param name="stay">Words that stay in every text.</param>
        public Work(JsonNode root, IReadOnlyDictionary<string, string> files, IReadOnlySet<string> stay)
        {
            _files = files;
            _stay = stay;
            _letters = root.ToJsonString(Indented).Where(c => c > 0x7F && char.IsLetter(c)).Distinct().GroupBy(Block).ToDictionary(g => g.Key, g => g.ToArray());
        }

        private static int Block(char c) => c is >= '\u4E00' and <= '\u9FFF' ? 0x4E00 : c is >= '\uAC00' and <= '\uD7A3' ? 0xAC00 : c >> 7;

        /// <summary>The word a made-up one stands for; any other word is itself.</summary>
        public string Real(string made) => _real.GetValueOrDefault(made.ToLowerInvariant(), made);

        public JsonNode? Walk(JsonNode? node, Type? type, string name, JsonObject? holder, bool formulae)
        {
            type = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
            switch (node)
            {
                case null: return null;
                case JsonArray list:
                    var item = type is null ? null : UnknownNames.ItemOf(type);
                    return new JsonArray(list.Select(x => Walk(x, item, name, holder, formulae)).ToArray());
                case JsonObject o:
                    var made = new JsonObject();
                    if (type is not null && UnknownNames.ValueOf(type) is { } value)
                    {
                        foreach (var (key, child) in o) made[Text(key, null, name, null, formulae)] = Walk(child, value, name, o, formulae);
                        return made;
                    }
                    var known = type is null || type == typeof(object) || type == typeof(string) || type.GetCustomAttribute<JsonConverterAttribute>() is not null || type.Namespace != typeof(VideoComposition).Namespace ? null : UnknownNames.NamesOf(type);
                    if (type == typeof(Scene) && VideoWords.TextOf(VideoWords.Get(o, "kind")) is { } kind) formulae = OfFormulae.Contains(kind);
                    foreach (var (key, child) in o)
                    {
                        if (known is null) made[Settings.Value.Contains(key) ? key : Text(key, null, name, null, formulae)] = Walk(child, null, key, o, formulae);
                        // A setting with a reader of its own takes other shapes too: in it, names are told by what they are.
                        else if (known.TryGetValue(key, out var property)) made[key] = Walk(child, property.GetCustomAttribute<JsonConverterAttribute>() is null ? property.PropertyType : null, key, o, formulae);
                        else LeftOut++;
                    }
                    return made;
                default:
                    if (VideoWords.TextOf(node) is not { } text) return node.DeepClone();
                    var changed = Text(text, type, name, holder, formulae);
                    if (changed != text) Texts++;
                    return JsonValue.Create(changed);
            }
        }

        private string Text(string text, Type? type, string name, JsonObject? holder, bool formulae)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            if (_files.TryGetValue(text, out var file)) return file;
            if (Stays(text, type, name, holder)) return text;
            // A line drawn by hand can be writing: as many points in the same place, going to and fro.
            if (name.Equals("line", StringComparison.OrdinalIgnoreCase) && DrawnLines.Read(text, true, false, out _) is not null) return DrawnLines.Made(text);
            bool formula = formulae && (!VideoWords.Natural(text) || Letters().Matches(text).All(w => w.Length <= 3));
            return Part().Replace(text, m =>
            {
                if (m.Groups["ext"].Success) return Extensions.Contains(m.Value) ? m.Value : Token(m.Value, formula, false);
                if (m.Groups["stays"].Success || m.Groups["option"].Success) return m.Value;
                if (m.Groups["date"].Success) return Date(m.Value);
                if (m.Groups["address"].Success) return Address(m.Value);
                if (m.Groups["digits"].Success) return formula ? m.Value : Digits(m.Value);
                return Token(m.Value, formula, m.Index > 0 && text[m.Index - 1] == '\\');
            });
        }

        private static bool Stays(string text, Type? type, string name, JsonObject? holder)
        {
            if (Known.Value.Contains(text) || Number().IsMatch(text) || text[0] == '#' && Colour.Parse(text) is not null) return true;
            if (type is { IsEnum: true } && Enum.GetNames(type).Any(n => n.Equals(text.Replace("-", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase))) return true;
            if (text.StartsWith("sample:", StringComparison.OrdinalIgnoreCase)) return Known.Value.Contains(text[7..]);
            return name.ToLowerInvariant() switch
            {
                "schema" or "$schema" => text.StartsWith("clicktrail.", StringComparison.Ordinal),
                "resolution" or "style" or "preset" or "effect" or "template" or "persona" or "level" => Known.Value.Any(k => k.Equals(text, StringComparison.OrdinalIgnoreCase)),
                "language" or "languages" or "translations" or "lang" => CodeLanguages.Contains(text) || LanguageCodes.Culture(text) is not null,
                "code" => holder is not null && !holder.Any(p => p.Key.Equals("kind", StringComparison.OrdinalIgnoreCase)) && text.Length <= 7 && LanguageCodes.Culture(text) is not null,
                "font" or "fonts" => Fonts.Contains(text),
                "lines" or "highlightlines" or "rows" or "keep" => LineNumbers().IsMatch(text),
                "text" => holder is not null && VideoWords.TextOf(VideoWords.Get(holder, "type")) is "keys" && Shortcut(text),
                "keys" => Shortcut(text),
                // The rows of a game's map are signs, not words.
                "map" => holder is not null && VideoWords.Get(holder, "key") is JsonObject,
                _ => false,
            };
        }

        /// <summary>Whether a text is only keys ("Ctrl+K, Ctrl+C"), not a sentence.</summary>
        private static bool Shortcut(string text) => text.Split(new[] { '+', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(k => k.Length == 1 || Keys.Contains(k) || k.Length <= 3 && k[0] is 'F' or 'f' && k.Skip(1).All(char.IsAsciiDigit));

        // ---------------------------------------------------------------------------------------- made-up parts

        private string Token(string token, bool formula, bool afterSlash)
        {
            if (token.All(c => char.IsLetter(c) || !char.IsAsciiLetterOrDigit(c) && c != '_')) return formula && (afterSlash || token.Length <= 3 || token.Skip(1).Any(char.IsUpper)) ? token : Word(token);
            if (token.All(char.IsDigit)) return token.Length > 4 && !formula ? Digits(token) : token;
            if (formula) return token;
            int digits = token.Count(char.IsDigit);
            // Numbers and letters mixed at length are keys, ids and hashes: each sign becomes another of its kind.
            if (token.Length >= 6 && digits >= 2 && token.All(Uri.IsHexDigit)) return Once(token, () => string.Concat(token.Select(c => char.IsDigit(c) ? Digit() : (char)((char.IsUpper(c) ? 'A' : 'a') + Random.Shared.Next(6)))));
            if (token.Length >= 8 && digits >= 3 && !token.Contains('_', StringComparison.Ordinal)) return Once(token, () => string.Concat(token.Select(c => char.IsDigit(c) ? Digit() : char.IsUpper(c) ? char.ToUpperInvariant(Letter(c, 0)) : Letter(c, 0))));
            var made = new StringBuilder(token.Length);
            for (int i = 0; i < token.Length;)
            {
                int to = i;
                bool letters = char.IsLetter(token[i]);
                while (to < token.Length && char.IsLetter(token[to]) == letters) to++;
                var part = token[i..to];
                made.Append(letters ? Word(part) : part.All(char.IsDigit) && part.Length > 4 ? Digits(part) : part);
                i = to;
            }
            return made.ToString();
        }

        private static char Digit() => (char)('0' + Random.Shared.Next(1, 10));

        private string Once(string was, Func<string> make)
        {
            if (_made.TryGetValue("=" + was, out var made)) return made;
            return _made["=" + was] = make();
        }

        /// <summary>A made-up word: the same one for the same word, whatever its letter case.</summary>
        private string Word(string word)
        {
            if (word.Length == 1 && word[0] < 0x80 || Always.Contains(word) || _stay.Contains(word)) return word;
            string key = word.ToLowerInvariant();
            if (key.Length != word.Length) key = word;
            if (!_made.TryGetValue(key, out var made))
            {
                // Of a few made-up words, the one nearly as wide as the real one: lines break and shrink where they do in the real video.
                double wide = Width(key);
                for (int tries = 0; ; tries++)
                {
                    var next = Enumerable.Range(0, tries == 0 ? 8 : 1).Select(_ => Fresh(key)).MinBy(w => Math.Abs(Width(w) - wide))!;
                    if (tries < 400 && (_used.Contains(next) || Always.Contains(next) || Known.Value.Contains(next) || next == key)) continue;
                    made = next;
                    break;
                }
                _used.Add(made);
                _made[key] = made;
                _real[made] = key;
            }
            return string.Create(word.Length, (word, made), static (to, x) =>
            {
                for (int i = 0; i < to.Length; i++) to[i] = char.IsUpper(x.word[i]) ? char.ToUpperInvariant(x.made[i]) : x.made[i];
            });
        }

        private string Fresh(string word)
        {
            int start = Random.Shared.Next(2);
            return string.Create(word.Length, (this, word, start), static (to, x) =>
            {
                for (int i = 0; i < to.Length; i++) to[i] = x.Item1.Letter(x.word[i], x.start + i);
            });
        }

        private const string Vowels = "aeiou", Consonants = "bdfgklmnprstvz";
        /// <summary>Characters every font for the script has, in no order.</summary>
        private const string Ideographs = "的一是在不了有和人这中大为上个国我以要他时来用们生到作地于出就分对成会可主发年动同工也能下过子说产种面而方后多定行学法所民得经";

        /// <summary>A letter of the same script, or the sign itself when it is none (a mark over a letter).</summary>
        private char Letter(char was, int turn)
        {
            if (!char.IsLetter(was)) return was;
            if (was < 0x80) return turn % 2 == 0 ? Consonants[Random.Shared.Next(Consonants.Length)] : Vowels[Random.Shared.Next(Vowels.Length)];
            int block = Block(was);
            if (block == 0x4E00) return Ideographs[Random.Shared.Next(Ideographs.Length)];
            if (block == 0xAC00) return (char)(0xAC00 + Random.Shared.Next(0xD7A3 - 0xAC00 + 1));
            return _letters.TryGetValue(block, out var own) ? char.ToLowerInvariant(own[Random.Shared.Next(own.Length)]) : was;
        }

        private static double Width(string word) => word.Sum(c => c switch { 'i' or 'j' or 'l' => 0.5, 'f' or 'r' or 't' => 0.7, 'm' or 'w' => 1.6, _ => 1.0 });

        /// <summary>Long numbers (of a telephone, an account, an order) become others of the same shape; short ones, and round ones, stay.</summary>
        private string Digits(string number)
        {
            int digits = number.Count(char.IsDigit);
            bool whole = digits == number.Length;
            if (digits <= 4 || !whole && digits < 7 || whole && number.EndsWith("000", StringComparison.Ordinal)) return number;
            return Once(number, () => string.Concat(number.Select(c => char.IsDigit(c) ? Digit() : c)));
        }

        /// <summary>Another day: written year first, as many days before it as all others; written another way, the same day of an earlier year with as many days.</summary>
        private string Date(string day) => DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.AddDays(-_days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : day[^4] is '1' or '2' && int.TryParse(day.AsSpan(day.Length - 4), NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? day[..^4] + (year - 4 * (1 + _days % 5)).ToString("0000", CultureInfo.InvariantCulture) : day;

        /// <summary>An address of the internet becomes one kept for examples; those of private networks are everybody's.</summary>
        private string Address(string address)
        {
            var p = address.Split('.').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            if (p[0] is 0 or 10 or 127 or 255 || p[0] == 192 && p[1] == 168 || p[0] == 172 && p[1] is >= 16 and <= 31 || p[0] == 169 && p[1] == 254 || p[0] == 203 && p[1] == 0 && p[2] == 113 || p[0] == 198 && p[1] == 51 || p[0] == 192 && p[1] == 0
                || p.Any(x => x > 255)) return address;
            return Once(address, () => $"203.0.113.{Random.Shared.Next(1, 255)}");
        }
    }
}
