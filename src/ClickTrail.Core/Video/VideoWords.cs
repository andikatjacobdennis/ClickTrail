using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A text of a video with what it is in the other language.</summary>
public sealed class WordsEntry
{
    public string Text { get; set; } = "";
    /// <summary>What it is in the other language; "" leaves the text as it is.</summary>
    public string Translation { get; set; } = "";
    /// <summary>Where it stands ("scene 3: narration"): the same text is listed once, for all its places.</summary>
    public List<string>? Where { get; set; }
    /// <summary>What to know to translate it.</summary>
    public string? Note { get; set; }
}

/// <summary>A word of the narration something waits for ("at": "copied").</summary>
public sealed class TimedEntry
{
    public string Text { get; set; } = "";
    /// <summary>The word or words the translated narration says there; "" takes the word at the same place in the sentence.</summary>
    public string Translation { get; set; } = "";
    /// <summary>The scene whose narration says it, counted from 1.</summary>
    public int Scene { get; set; }
    /// <summary>In a playlist, the video, counted from 1.</summary>
    public int? Video { get; set; }
}

/// <summary>
/// Every word of a video that viewers read or hear, to be put into another language (schema <see cref="SchemaId"/>). It is
/// matched to the video by its texts, so scenes may move and other settings change in between.
/// </summary>
public sealed class WordsFile
{
    public const string SchemaId = "clicktrail.words.v1";

    public string Schema { get; set; } = SchemaId;
    public string? Title { get; set; }
    /// <summary>The language the words are in ("en"), and the one they are to be put into ("fr").</summary>
    public string From { get; set; } = "en";
    public string To { get; set; } = "";
    /// <summary>Only what another language of the same video needs: what is said, the title, the description and the chapters.</summary>
    public bool Track { get; set; }
    public List<WordsEntry> Texts { get; set; } = new();
    public List<TimedEntry>? Timed { get; set; }
    /// <summary>Texts the video no longer has, with their translations: kept in case they come back.</summary>
    public List<WordsEntry>? Earlier { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static WordsFile FromJson(string json)
    {
        WordsFile? w;
        try { w = JsonSerializer.Deserialize<WordsFile>(json, Json); }
        catch (JsonException ex) { throw JsonFault.Of("The words file", ex, json); }
        if (w is null || w.Schema != SchemaId) throw new InvalidDataException($"This is not a words file (\"schema\": \"{SchemaId}\"): make one with \"video words\".");
        w.From ??= "en";
        w.To ??= "";
        w.Texts ??= new();
        foreach (var list in new[] { w.Texts, w.Earlier ?? new() })
        {
            list.RemoveAll(e => e is null || string.IsNullOrEmpty(e.Text));
            foreach (var e in list) e.Translation ??= "";
        }
        w.Timed?.RemoveAll(e => e is null || string.IsNullOrWhiteSpace(e.Text));
        foreach (var e in w.Timed ?? new()) e.Translation ??= "";
        if (LanguageCodes.Culture(w.To) is null) throw new InvalidDataException($"The words file's \"to\" must be a language code such as \"fr\" (it is \"{w.To}\").");
        return w;
    }

    public static WordsFile FromFile(string path) => FromJson(File.ReadAllText(path));

    /// <summary>How many of its texts have a translation.</summary>
    [JsonIgnore] public int Done => Texts.Count(t => t.Translation.Trim().Length > 0);
}

/// <summary>What came of putting translated words into a video.</summary>
/// <param name="Json">The video's new JSON.</param>
/// <param name="Put">How many texts were changed.</param>
/// <param name="Left">Places whose text has no translation yet, so it stays as it was.</param>
/// <param name="Placed">Moments that now follow the word at the same place of the translated sentence.</param>
/// <param name="Notes">What else to know.</param>
public sealed record TranslatedVideo(string Json, int Put, IReadOnlyList<string> Left, IReadOnlyList<string> Placed, IReadOnlyList<string> Notes)
{
    /// <summary>What was done and what is left to do, in words.</summary>
    /// <param name="to">The language, by its code.</param>
    /// <param name="problems">What must be put right before the video can be made.</param>
    /// <param name="most">How many of each are listed.</param>
    public string Told(string to, IEnumerable<string>? problems = null, int most = 20)
    {
        var said = new System.Text.StringBuilder(Put == 1 ? "1 text is" : $"{Put} texts are").Append(" now in ").Append(LanguageCodes.NativeName(to)).Append('.');
        void List(string title, IReadOnlyList<string> items)
        {
            if (items.Count == 0) return;
            said.Append('\n').Append(title).Append("\n• ").Append(string.Join("\n• ", items.Take(most)));
            if (items.Count > most) said.Append($"\n… and {items.Count - most} more");
        }
        List("Not translated yet, so as before:", Left);
        List("What waited for a word now waits for the one at the same place of the translated sentence (write another where it matters):", Placed);
        List("To know:", Notes);
        List("To put right before it is made:", problems?.ToList() ?? new());
        return said.ToString();
    }
}

/// <summary>
/// Gathers the words of a composition or a playlist (titles, what is said, labels, questions, key terms; never code, file
/// names or settings) and puts their translations in, as a video of its own or as one more language of the same video.
/// </summary>
public static partial class VideoWords
{
    /// <summary>What viewers read or hear, for each part of a composition. Kinds of scenes kept in one place say theirs themselves.</summary>
    private static readonly IReadOnlyDictionary<Type, string[]> Shown = new Dictionary<Type, string[]>
    {
        [typeof(VideoPlaylist)] = new[] { nameof(VideoPlaylist.Title), nameof(VideoPlaylist.Description), nameof(VideoPlaylist.Tags) },
        [typeof(VideoComposition)] = new[] { nameof(VideoComposition.Title), nameof(VideoComposition.Description), nameof(VideoComposition.Tags), nameof(VideoComposition.Needs), nameof(VideoComposition.Question) },
        [typeof(Scene)] = new[] { nameof(Scene.Narration), nameof(Scene.Title), nameof(Scene.Subtitle), nameof(Scene.Caption), nameof(Scene.Chapter), nameof(Scene.Description), nameof(Scene.Choices),
            nameof(Scene.AnswerNote), nameof(Scene.CountdownLabel), nameof(Scene.Mistake), nameof(Scene.Rule), nameof(Scene.Code), nameof(Scene.Before) },
        [typeof(CardPoint)] = new[] { nameof(CardPoint.Text) },
        [typeof(Overlay)] = new[] { nameof(Overlay.Text) },
        [typeof(SceneStep)] = new[] { nameof(SceneStep.Note) },
        [typeof(FreezeFrame)] = new[] { nameof(FreezeFrame.Text) },
        [typeof(DiagramNode)] = new[] { nameof(DiagramNode.Title), nameof(DiagramNode.Lines), nameof(DiagramNode.Lane), nameof(DiagramNode.Zone) },
        [typeof(DiagramEdge)] = new[] { nameof(DiagramEdge.Label) },
        [typeof(DiagramZone)] = new[] { nameof(DiagramZone.Name) },
        [typeof(DiagramOptions)] = new[] { nameof(DiagramOptions.System), nameof(DiagramOptions.Text) },
        [typeof(NodeHighlight)] = new[] { nameof(NodeHighlight.Text) },
        [typeof(Element)] = new[] { nameof(Element.Text), nameof(Element.Items), nameof(Element.Title), nameof(Element.Labels), nameof(Element.Prefix), nameof(Element.Suffix) },
        [typeof(TextPhrase)] = new[] { nameof(TextPhrase.Text) },
        [typeof(BodySettings)] = new[] { nameof(BodySettings.Text) },
        [typeof(Shot)] = new[] { nameof(Shot.Title), nameof(Shot.Subtitle), nameof(Shot.Items), nameof(Shot.Items2), nameof(Shot.Labels), nameof(Shot.Prefix), nameof(Shot.Suffix) },
        [typeof(Chart)] = new[] { nameof(Chart.Labels), nameof(Chart.XTitle), nameof(Chart.YTitle), nameof(Chart.ZTitle), nameof(Chart.Prefix), nameof(Chart.Suffix) },
        [typeof(ChartSeries)] = new[] { nameof(ChartSeries.Name) },
        [typeof(ChartCallout)] = new[] { nameof(ChartCallout.Label), nameof(ChartCallout.Series), nameof(ChartCallout.Text) },
        [typeof(Plot)] = new[] { nameof(Plot.XTitle), nameof(Plot.YTitle) },
        [typeof(PlotStep)] = new[] { nameof(PlotStep.Label), nameof(PlotStep.Note) },
        [typeof(MathLine)] = new[] { nameof(MathLine.Note), nameof(MathLine.Say) },
        [typeof(StructureStep)] = new[] { nameof(StructureStep.Note) },
        [typeof(StructureSet)] = new[] { nameof(StructureSet.Name) },
        [typeof(StackLayer)] = new[] { nameof(StackLayer.Name), nameof(StackLayer.Note) },
        [typeof(LayerRequest)] = new[] { nameof(LayerRequest.Text), nameof(LayerRequest.Answer), nameof(LayerRequest.To) },
        [typeof(Flow)] = new[] { nameof(Flow.Unit) },
        [typeof(FlowStation)] = new[] { nameof(FlowStation.Name) },
        [typeof(FlowChange)] = new[] { nameof(FlowChange.Station) },
        [typeof(KeyTerm)] = new[] { nameof(KeyTerm.Term), nameof(KeyTerm.Meaning) },
        [typeof(GoalsCard)] = new[] { nameof(GoalsCard.Title), nameof(GoalsCard.Items) },
        [typeof(RecapCard)] = new[] { nameof(RecapCard.Title), nameof(RecapCard.ChapterTitle) },
        [typeof(CoursePlace)] = new[] { nameof(CoursePlace.Course), nameof(CoursePlace.Title), nameof(CoursePlace.Known) },
        [typeof(RecalledTerm)] = new[] { nameof(RecalledTerm.Term), nameof(RecalledTerm.Meaning), nameof(RecalledTerm.From), nameof(RecalledTerm.Others) },
        [typeof(Exercise)] = new[] { nameof(Exercise.Title), nameof(Exercise.Task), nameof(Exercise.Hint), nameof(Exercise.Steps) },
        [typeof(ColdOpen)] = new[] { nameof(ColdOpen.Label) },
        [typeof(ShortCut)] = new[] { nameof(ShortCut.Chapter), nameof(ShortCut.Title), nameof(ShortCut.Closing) },
        [typeof(ThumbnailSpec)] = new[] { nameof(ThumbnailSpec.Text), nameof(ThumbnailSpec.Subtitle) },
        [typeof(VideoLink)] = new[] { nameof(VideoLink.Text) },
        [typeof(Hotspot)] = new[] { nameof(Hotspot.Text) },
        [typeof(CardCue)] = new[] { nameof(CardCue.Text) },
    };

    internal static bool Has(Type type, string property) => Shown.TryGetValue(type, out var names) && names.Contains(property);

    /// <summary>Texts that are always words; the others are only listed when they read like words, not like code.</summary>
    private static readonly HashSet<(Type, string)> AlwaysWords = new()
    {
        (typeof(VideoPlaylist), nameof(VideoPlaylist.Title)), (typeof(VideoPlaylist), nameof(VideoPlaylist.Description)), (typeof(VideoComposition), nameof(VideoComposition.Title)),
        (typeof(VideoComposition), nameof(VideoComposition.Description)), (typeof(VideoComposition), nameof(VideoComposition.Question)), (typeof(Scene), nameof(Scene.Narration)),
        (typeof(Scene), nameof(Scene.Description)), (typeof(Scene), nameof(Scene.Chapter)), (typeof(KeyTerm), nameof(KeyTerm.Meaning)),
    };

    /// <summary>What another language of the same video needs.</summary>
    private static readonly HashSet<(Type, string)> ForTrack = new()
    {
        (typeof(VideoPlaylist), nameof(VideoPlaylist.Title)), (typeof(VideoPlaylist), nameof(VideoPlaylist.Description)), (typeof(VideoComposition), nameof(VideoComposition.Title)),
        (typeof(VideoComposition), nameof(VideoComposition.Description)), (typeof(Scene), nameof(Scene.Narration)), (typeof(Scene), nameof(Scene.Chapter)),
    };

    /// <summary>ClickTrail's own words a description may use.</summary>
    private static readonly string[] DescriptionPhrases = { "Chapters", "Links", "To read", "Credits", "What you need" };

    private enum LeafKind { Words, Zone, Comment, Moment }

    /// <summary>A text of the file that viewers read or hear, or a moment that waits for a word.</summary>
    /// <param name="Node">A moment as it is written, or the code a comment stands in.</param>
    /// <param name="Start">Where a comment starts in its code.</param>
    private sealed record Leaf(string Path, string Text, LeafKind Kind, Type Owner, string Property, int? Video, int? Scene, JsonNode? Node = null, int Start = 0);

    // ------------------------------------------------------------------------------------------------ finding them

    internal static JsonObject Parse(string json) =>
        JsonFault.Nodes(json, "The file") as JsonObject ?? throw new InvalidDataException("The file is not a composition or a playlist.");

    internal static JsonNode? Get(JsonObject o, string name) => o.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    internal static string? TextOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static bool IsPlaylist(JsonObject root) => Get(root, "videos") is JsonArray;

    /// <summary>Each video of the file with the way to it: "" for a composition, "videos[2]." in a playlist.</summary>
    internal static List<(string Way, JsonObject Video, int? Number)> Videos(JsonObject root)
    {
        if (!IsPlaylist(root)) return new() { ("", root, null) };
        string name = root.First(p => p.Key.Equals("videos", StringComparison.OrdinalIgnoreCase)).Key;
        return ((JsonArray)root[name]!).Select((v, i) => (Way: $"{name}[{i}].", Video: v as JsonObject, Number: (int?)i)).Where(x => x.Video is not null).Select(x => (x.Way, x.Video!, x.Number)).ToList();
    }

    /// <summary>
    /// The secrets whose values the file holds: a words file goes to other people, so in it each value stands as its name
    /// in braces, and comes back when the translation goes in.
    /// </summary>
    private static List<(string Value, string Veil)> SecretsIn(JsonNode root)
    {
        var found = new List<(string Value, string Veil)>();
        Look(root);
        return found.DistinctBy(s => s.Value).OrderByDescending(s => s.Value.Length).ToList();

        void Look(JsonNode? node)
        {
            if (node is JsonArray list) foreach (var item in list) Look(item);
            if (node is not JsonObject o) return;
            foreach (var (name, child) in o)
            {
                if (!name.Equals("secrets", StringComparison.OrdinalIgnoreCase)) { Look(child); continue; }
                try
                {
                    foreach (var s in child?.Deserialize<SecretsHolder>(VideoComposition.Json)?.All ?? new())
                        if (s.Value?.Trim() is { Length: >= 4 } value) found.Add((value, "{" + (string.IsNullOrWhiteSpace(s.Name) ? "SECRET" : s.Name.Trim()) + "}"));
                }
                catch (JsonException) { } // the check of the video says what is wrong with it
            }
        }
    }

    [JsonConverter(typeof(SecretsHolderConverter))]
    private sealed record SecretsHolder(List<Secret> All);
    private sealed class SecretsHolderConverter : JsonConverter<SecretsHolder>
    {
        private static readonly SecretListConverter List = new();
        public override SecretsHolder? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => List.Read(ref reader, typeof(List<Secret>), options) is { } all ? new(all) : null;
        public override void Write(Utf8JsonWriter writer, SecretsHolder value, JsonSerializerOptions options) => List.Write(writer, value.All, options);
    }

    private static string Veiled(string text, List<(string Value, string Veil)> secrets) => secrets.Aggregate(text, (t, s) => t.Replace(s.Value, s.Veil, StringComparison.Ordinal));
    private static string Unveiled(string text, List<(string Value, string Veil)> secrets) => secrets.Aggregate(text, (t, s) => t.Replace(s.Veil, s.Value, StringComparison.Ordinal));

    private static List<Leaf> Leaves(JsonObject root, List<(string Value, string Veil)> secrets)
    {
        var found = new List<Leaf>();
        Walk(root, IsPlaylist(root) ? typeof(VideoPlaylist) : typeof(VideoComposition), "", null, null);
        return secrets.Count == 0 ? found : found.Select(l => l with { Text = Veiled(l.Text, secrets) }).ToList();

        void Walk(JsonNode? node, Type type, string at, int? video, int? scene)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (node is null) return;
            if (UnknownNames.ItemOf(type) is { } item && node is JsonArray list)
            {
                for (int i = 0; i < list.Count; i++)
                    Walk(list[i], item, $"{at}[{i}]", item == typeof(VideoComposition) ? i : video, item == typeof(Scene) ? i : scene);
                return;
            }
            if (UnknownNames.ValueOf(type) is { } value && node is JsonObject map)
            {
                foreach (var (key, child) in map) Walk(child, value, at.Length == 0 ? key : at + "." + key, video, scene);
                return;
            }
            if (node is not JsonObject obj || type == typeof(string) || type == typeof(object)) return;
            var known = UnknownNames.NamesOf(type);
            // A kind of scene kept in one place says which of its texts are words: those are found by what they say.
            HashSet<string>? own = type == typeof(Scene) ? FamilyWords(obj) : null;
            foreach (var (name, child) in obj)
            {
                if (child is null || !known.TryGetValue(name, out var property)) continue;
                string way = at.Length == 0 ? name : at + "." + name;
                var held = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (held == typeof(Moment) || UnknownNames.ItemOf(held) == typeof(Moment)) { Moments(child, way, type, property.Name, video, scene); continue; }
                if (own is not null && SceneFamilies.All.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    Family(child, way, own, held, video, scene);
                    continue;
                }
                if (Shown.TryGetValue(type, out var names) && names.Contains(property.Name))
                    Texts(child, way, type, property.Name, video, scene, obj);
                else if (property.GetCustomAttribute<JsonConverterAttribute>() is null && held.GetCustomAttribute<JsonConverterAttribute>() is null)
                    Walk(child, held, way, video, scene);
            }
        }

        void Texts(JsonNode node, string way, Type owner, string property, int? video, int? scene, JsonObject holder)
        {
            if (node is JsonArray list) { for (int i = 0; i < list.Count; i++) if (list[i] is { } item) Texts(item, $"{way}[{i}]", owner, property, video, scene, holder); return; }
            if (TextOf(node) is not { } text || string.IsNullOrWhiteSpace(text)) return;
            if (owner == typeof(Overlay) && TextOf(Get(holder, "type"))?.ToLowerInvariant() is not ("text" or "callout" or null)) return;
            if (owner == typeof(Scene) && property is nameof(Scene.Code) or nameof(Scene.Before))
            {
                // A page of notes in a code window is read like any other text; of code, only its comments are.
                if (TextOf(Get(holder, "language"))?.ToLowerInvariant() is "text" or "txt" or "plain" or "plaintext" or "markdown" or "md") { if (Natural(text)) found.Add(new Leaf(way, text, LeafKind.Words, owner, property, video, scene)); }
                else foreach (Match m in Comment().Matches(text))
                    if (m.Groups["words"] is { } said && Natural(said.Value)) found.Add(new Leaf(way, said.Value, LeafKind.Comment, owner, property, video, scene, node, said.Index));
                return;
            }
            // On a card a title or a point is there to be read, also when half of it is code ("x.Count is 1").
            bool card = owner == typeof(CardPoint) || owner == typeof(Scene) && property is nameof(Scene.Title) or nameof(Scene.Subtitle) && TextOf(Get(holder, "kind"))?.ToLowerInvariant() == "card";
            // A zone's name is the way to it ("Cloud/Region"): each part is a name of its own.
            bool zone = owner == typeof(DiagramNode) && property == nameof(DiagramNode.Zone) || owner == typeof(DiagramZone);
            if (AlwaysWords.Contains((owner, property)) || (zone ? text.Split('/').Any(p => Natural(p)) : Natural(text, some: card)))
                found.Add(new Leaf(way, text, zone ? LeafKind.Zone : LeafKind.Words, owner, property, video, scene));
        }

        void Moments(JsonNode node, string way, Type owner, string property, int? video, int? scene)
        {
            if (node is JsonArray list) { for (int i = 0; i < list.Count; i++) if (list[i] is { } item) Moments(item, $"{way}[{i}]", owner, property, video, scene); return; }
            var word = node is JsonObject o ? TextOf(Get(o, "word")) : TextOf(node);
            if (scene is null || string.IsNullOrWhiteSpace(word) || double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return;
            found.Add(new Leaf(way, word, LeafKind.Moment, owner, property, video, scene, node));
        }

        void Family(JsonNode node, string way, HashSet<string> own, Type type, int? video, int? scene)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(Moment)) { Moments(node, way, type, "", video, scene); return; }
            switch (node)
            {
                case JsonArray list:
                    for (int i = 0; i < list.Count; i++) if (list[i] is { } item) Family(item, $"{way}[{i}]", own, UnknownNames.ItemOf(type) ?? typeof(object), video, scene);
                    break;
                case JsonObject obj:
                    var known = type.Namespace == typeof(Moment).Namespace ? UnknownNames.NamesOf(type) : null;
                    foreach (var (name, child) in obj)
                        if (child is not null) Family(child, way + "." + name, own, known?.GetValueOrDefault(name)?.PropertyType ?? UnknownNames.ValueOf(type) ?? typeof(object), video, scene);
                    break;
                default:
                    if (TextOf(node) is { } text && own.Contains(text) && Natural(text)) found.Add(new Leaf(way, text, LeafKind.Words, type, "", video, scene));
                    break;
            }
        }
    }

    private static HashSet<string> FamilyWords(JsonObject scene)
    {
        var own = new HashSet<string>(StringComparer.Ordinal);
        if (SceneOf(scene) is { } s)
            foreach (var family in SceneFamilies.All)
                foreach (var words in family.Words(s))
                    if (words is not null) own.Add(words);
        return own;
    }

    private static Scene? SceneOf(JsonObject scene)
    {
        try
        {
            if (scene.Deserialize<Scene>(VideoComposition.Json) is not { } s) return null;
            SceneFamilies.Clean(s);
            return s;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or InvalidDataException) { return null; }
    }

    [GeneratedRegex(@"`[^`]*`|\b(?:https?://|www\.)\S+|\[/?[a-z]+[^\]]*\]|\{\d+\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotRead();

    /// <summary>A comment in code: after // or --, or after # at the start of a line or after a space, to the end of the line; or between /* and */, or &lt;!-- and --&gt;.</summary>
    [GeneratedRegex(@"(?:(?<![:""'\w/])//+!?|(?<=^|[ \t])\#+(?!\w+\b[ \t]*(?:[<""(]|\w+$))|(?<=^|[ \t])--)[ \t]*(?<words>\S[^\r\n]*?)[ \t]*(?=\r?$)|/\*+[ \t]*(?<words>\S[^\r\n]*?)[ \t]*\*+/|<!--[ \t]*(?<words>\S[^\r\n]*?)[ \t]*-->", RegexOptions.Multiline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"[{}<>;=]|\w\(|\w\.\w|_\w|::|\w/\w")]
    private static partial Regex CodeSign();

    /// <summary>Words of programming languages that are no words of a sentence: "int bill" is a line of code.</summary>
    private static readonly HashSet<string> CodeWords = new(StringComparer.Ordinal)
        { "int", "uint", "bool", "char", "byte", "void", "var", "float", "const", "enum", "struct", "func", "def", "str", "nullptr", "elif", "async", "await", "readonly", "typeof", "sizeof", "printf" };

    /// <summary>Whether a text reads like words ("Copied to the heap"), not like code, a file, a name in capitals or a number.</summary>
    /// <param name="some">One word is enough, where the text is there to be read ("x.Count is 1"); a line that ends like code still is not.</param>
    internal static bool Natural(string text, bool some = false)
    {
        string plain = NotRead().Replace(text, " ").Replace("==", " ", StringComparison.Ordinal);
        int words = 0, other = 0;
        foreach (var piece in plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (CodeSign().IsMatch(piece) || CodeWords.Contains(piece)) { other++; continue; }
            var t = piece.Trim('.', ',', ';', ':', '!', '?', '"', '\'', '(', ')', '“', '”', '‘', '’', '«', '»', '…', '—', '–', '-', '*', '~', '^', '•', '·', '¿', '¡', '|', '/', '&', '+');
            if (t.Length < 2 || !t.Any(char.IsLetter)) continue;
            bool word = t.EnumerateRunes().All(r => Rune.IsLetter(r) || CharUnicodeInfo.GetUnicodeCategory(r.Value) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format || r.Value is '\'' or '’' or '-')
                && !(t.Skip(1).Any(char.IsUpper) && !t.Contains('-', StringComparison.Ordinal));
            if (word) words++; else other++;
        }
        // A question about a line of code is a question ("int b = a; b++; What is a now?").
        return words > other || words >= 2 && text.TrimEnd().EndsWith('?') || some && words >= 1 && text.TrimEnd()[^1] is not (';' or '{' or '}' or ')');
    }

    // ------------------------------------------------------------------------------------------------ the words file

    /// <summary>
    /// The words of a composition or playlist, to be put into <paramref name="to"/>. Translations of an earlier words
    /// file are kept for every text that is still the same.
    /// </summary>
    /// <param name="track">Only what another language of the same video needs (see <see cref="WordsFile.Track"/>).</param>
    public static WordsFile Collect(string json, string to, bool track = false, WordsFile? before = null)
    {
        if (LanguageCodes.Culture(to) is null) throw new ArgumentException($"\"{to}\" is not a language code (such as \"fr\" or \"es\").");
        var root = Parse(json);
        var videos = Videos(root);
        var secrets = SecretsIn(root);
        string from = videos.Select(v => TextOf(Get(v.Video, "language"))).FirstOrDefault(l => l is { Length: > 0 }) ?? before?.From ?? "en";
        if (LanguageCodes.Culture(from) is { } a && LanguageCodes.Culture(to) is { } b && a.Name == b.Name) throw new ArgumentException($"The video is in {LanguageCodes.NativeName(to)} already.");
        var words = new WordsFile { From = from, To = to.Trim(), Title = TextOf(Get(root, "title")) is { } title ? Veiled(TitleMarks.Plain(title), secrets) : null, Track = track };
        var by = new Dictionary<string, WordsEntry>(StringComparer.Ordinal);

        void Add(string text, string where, string? note)
        {
            if (!by.TryGetValue(text, out var entry)) words.Texts.Add(by[text] = entry = new WordsEntry { Text = text, Where = new(), Note = note });
            if (!entry.Where!.Contains(where)) entry.Where.Add(where);
            entry.Note ??= note;
        }

        foreach (var leaf in Leaves(root, secrets))
        {
            if (track && !ForTrack.Contains((leaf.Owner, leaf.Property))) continue;
            if (leaf.Kind == LeafKind.Moment)
            {
                int? video = leaf.Video + 1;
                if ((words.Timed ??= new()).All(t => t.Text != leaf.Text || t.Scene != leaf.Scene + 1 || t.Video != video))
                    words.Timed.Add(new TimedEntry { Text = leaf.Text, Scene = leaf.Scene!.Value + 1, Video = video });
                continue;
            }
            foreach (var text in leaf.Kind == LeafKind.Zone ? leaf.Text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => Natural(p)) : new[] { leaf.Text })
                Add(text, WhereIs(leaf.Path), NoteFor(leaf));
        }
        // What ClickTrail adds itself: the cards it makes, a countdown's words, and (with "describe") what is drawn, said in words.
        foreach (var phrase in track ? DescriptionPhrases : OwnWords(json, root)) Add(phrase, "ClickTrail's own words", phrase.Contains("{0}", StringComparison.Ordinal) ? "Keep {0}" + (phrase.Contains("{1}", StringComparison.Ordinal) ? " and {1}" : "") + ": what they stand for is put there." : null);
        if (!track)
            foreach (var (way, _, _, made) in Described(videos)) Add(made, WhereIs(way), "What is drawn, said for viewers who cannot see it.");

        if (before is not null) Keep(words, before);
        return words;
    }

    private static void Keep(WordsFile now, WordsFile before)
    {
        var known = before.Texts.Concat(before.Earlier ?? new()).Where(e => e.Translation.Trim().Length > 0).GroupBy(e => e.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var e in now.Texts) if (known.TryGetValue(e.Text, out var old)) e.Translation = old.Translation;
        var left = known.Values.Where(e => now.Texts.All(t => t.Text != e.Text)).ToList();
        if (left.Count > 0) now.Earlier = left.Select(e => new WordsEntry { Text = e.Text, Translation = e.Translation }).ToList();
        foreach (var e in now.Timed ?? new())
            if (before.Timed?.FirstOrDefault(t => t.Text == e.Text && t.Translation.Trim().Length > 0 && t.Video == e.Video) is { } old) e.Translation = old.Translation;
    }

    /// <summary>ClickTrail's own phrases this file's videos use.</summary>
    private static IEnumerable<string> OwnWords(string json, JsonObject root)
    {
        List<VideoComposition> made;
        try { made = IsPlaylist(root) ? VideoPlaylist.FromJson(json).Videos : new() { VideoComposition.FromJson(json) }; }
        catch (InvalidDataException) { return Array.Empty<string>(); }
        var asked = new List<string>();
        foreach (var c in made)
        {
            // Asked for in English even when some have words already: every one of them is listed.
            c.Phrases = null;
            try
            {
                asked.AddRange(OwnPhrases.AskedBy(() =>
                {
                    var t = new CompositionTimeline(Restructure.Apply(c), new Dictionary<int, double>());
                    PublishSheet.Description(t.Composition, t);
                    foreach (var s in t.Composition.Scenes)
                    {
                        if (s.Source is { Length: > 0 }) c.Phrase("Source: {0}");
                        if (s.Asked is { } who) c.Phrase(who.Trim().Length > 0 ? "{0} asked" : "A viewer asked");
                        if ((s.Countdown is not null || s.Overlays.Any(o => o.Type == OverlayType.Countdown)) && string.IsNullOrWhiteSpace(s.CountdownLabel))
                            foreach (var words in new[] { "Get ready to think", "Think it through", "Answer next" }) c.Phrase(words);
                    }
                }));
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException) { }
        }
        return asked.Distinct();
    }

    /// <summary>With "describe" on: the description ClickTrail would make for each drawing without one, and the way to where it goes.</summary>
    private static IEnumerable<(string Way, string Video, int Scene, string Made)> Described(List<(string Way, JsonObject Video, int? Number)> videos)
    {
        foreach (var (way, video, _) in videos)
        {
            if (Get(video, "voice") is not JsonObject voice || Get(voice, "describe") is not JsonValue on || !on.TryGetValue<bool>(out bool yes) || !yes) continue;
            if (Get(video, "scenes") is not JsonArray scenes) continue;
            for (int i = 0; i < scenes.Count; i++)
                if (scenes[i] is JsonObject o && SceneOf(o) is { } s && string.IsNullOrWhiteSpace(s.Description) && SceneWords.Drawn(s) && SceneWords.For(s) is { Length: > 0 } made)
                    yield return ($"{way}scenes[{i}].description", way, i, made);
        }
    }

    private static string? NoteFor(Leaf leaf)
    {
        var notes = new List<string>();
        if (leaf.Owner == typeof(Scene) && leaf.Property == nameof(Scene.Narration))
            notes.Add("Said aloud" + (NotRead().IsMatch(leaf.Text) || leaf.Text.Contains('*', StringComparison.Ordinal) ? "; keep the marks ([pause], *stressed*, `code`)" : "") + ".");
        else if (leaf.Owner == typeof(TextPhrase)) notes.Add("Part of the text it stands in: give the same words as in that text's translation.");
        else if (leaf.Owner == typeof(NodeHighlight)) notes.Add("Part of a box's line: give the same words as there.");
        else if (leaf.Owner == typeof(DiagramOptions) && leaf.Property == nameof(DiagramOptions.Text)) notes.Add("Keep the names and arrows; translate what comes after the colon.");
        else if (leaf.Owner == typeof(KeyTerm) && leaf.Property == nameof(KeyTerm.Meaning)) notes.Add("80 characters at most.");
        else if (leaf.Text.Contains('*', StringComparison.Ordinal) || leaf.Text.Contains("==", StringComparison.Ordinal) || leaf.Text.Contains('`', StringComparison.Ordinal)) notes.Add("Keep the marks (*…*, ==…==, `…`) round the same words.");
        return notes.Count > 0 ? string.Join(" ", notes) : null;
    }

    /// <summary>"videos[1].scenes[2].points[0].text" as people say it: "video 2, scene 3: point 1".</summary>
    internal static string WhereIs(string path)
    {
        var front = new List<string>();
        var rest = new List<string>();
        var parts = path.Split('.');
        for (int k = 0; k < parts.Length; k++)
        {
            int open = parts[k].IndexOf('[', StringComparison.Ordinal);
            string name = open < 0 ? parts[k] : parts[k][..open];
            string number = open < 0 ? "" : string.Join(" ", parts[k][open..].Split(new[] { '[', ']' }, StringSplitOptions.RemoveEmptyEntries).Select(n => " " + (int.Parse(n, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture))).Trim();
            string one = Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
            if (open >= 0 && one.EndsWith('s') && one != "series") one = one[..^1];
            // A list's own text needs no name: "point 1", not "point 1 text".
            if (open < 0 && k > 0 && k == parts.Length - 1 && rest.Count > 0 && one is "text" or "title" or "name" or "term" && parts[k - 1].EndsWith(']') && !parts[k - 1].StartsWith("scenes", StringComparison.OrdinalIgnoreCase)) continue;
            (one is "video" or "scene" && open >= 0 ? front : rest).Add(number.Length > 0 ? one + " " + number : one);
        }
        string place = string.Join(", ", front);
        return place.Length == 0 ? string.Join(" ", rest) : rest.Count == 0 ? place : place + ": " + string.Join(" ", rest);
    }
}
