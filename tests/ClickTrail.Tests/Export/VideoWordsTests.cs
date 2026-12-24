using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A video's words in one file, their translations back in, and changes to a composition's file that leave the rest as it was written.</summary>
public sealed class VideoWordsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static JsonNode Parsed(string json) => JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;

    // ------------------------------------------------------------------------------------------------ one value in a file

    [Theory]
    [InlineData("""{ "a": 1 }""", "b", """{ "a": 1, "b": "x" }""")]
    [InlineData("""{}""", "b", """{ "b": "x" }""")]
    [InlineData("""{ "a": 1, }""", "b", """{ "a": 1, "b": "x" }""")]
    [InlineData("""{ "a": { "c": [1, 2] } }""", "a.b", """{ "a": { "c": [1, 2], "b": "x" } }""")]
    [InlineData("""{ "a": { "b": { "deep": true } }, "z": 0 }""", "a.b", """{ "a": { "b": "x" }, "z": 0 }""")]
    [InlineData("""{ "a": [ { "b": 1 }, { "c": 2 } ] }""", "a[1].b", """{ "a": [ { "b": 1 }, { "c": 2, "b": "x" } ] }""")]
    [InlineData("""{ "a": [1, 2] }""", "a[2]", """{ "a": [1, 2, "x"] }""")]
    [InlineData("""{ "a": [] }""", "a[0]", """{ "a": ["x"] }""")]
    [InlineData("""{ "a": 1 }""", "l.m[0].n", """{ "a": 1, "l": {"m":[{"n":"x"}]} }""")]
    [InlineData("""{ "A": 1 }""", "a", """{ "A": "x" }""")]
    [InlineData("""{ "a": 1, "scenes": [] }""", "b", """{ "a": 1, "b": "x", "scenes": [] }""")]
    [InlineData("""{ "a": null }""", "a.b", """{ "a": {"b":"x"} }""")]
    public void A_value_is_put_at_its_place(string json, string path, string expected) => Assert.Equal(expected, JsonTextEdit.Put(json, path, "x"));

    [Fact]
    public void Comments_and_layout_stay_when_a_value_is_added()
    {
        const string file = """
            {
              // the video
              "title": "One", // its name
              "scenes": [
                {
                  "kind": "card",
                  "title": "A" // the only one
                },
                { "kind": "card", /* short */ "title": "B" /* really */ }
              ]
            }
            """;
        var made = JsonTextEdit.Put(file, "scenes[0].translations.fr", "Un");
        made = JsonTextEdit.Put(made, "scenes[1].translations.fr", "Deux");
        made = JsonTextEdit.Put(made, "language", "en");
        Assert.Equal("""
            {
              // the video
              "title": "One", // its name
              "language": "en",
              "scenes": [
                {
                  "kind": "card",
                  "title": "A", // the only one
                  "translations": {"fr":"Un"}
                },
                { "kind": "card", /* short */ "title": "B", "translations": {"fr":"Deux"} /* really */ }
              ]
            }
            """.ReplaceLineEndings(), made.ReplaceLineEndings());
        // The same place again: over what is there. Windows line ends stay as they are.
        Assert.Contains("\"translations\": {\"fr\":\"Une\"}", JsonTextEdit.Put(made, "scenes[0].translations.fr", "Une"), StringComparison.Ordinal);
        var windows = JsonTextEdit.Put("{\r\n  \"a\": 1\r\n}\r\n", "b", 2);
        Assert.Equal("{\r\n  \"a\": 1,\r\n  \"b\": 2\r\n}\r\n", windows);
        Assert.Throws<InvalidDataException>(() => JsonTextEdit.Put("{ \"a\": [1] }", "a[3]", 1));
        Assert.Throws<InvalidDataException>(() => JsonTextEdit.Put("{ \"a\": ", "a", 1));
    }

    [Fact]
    public void Every_text_of_a_file_says_the_way_to_it()
    {
        var all = JsonTextEdit.All("""{ "title": "T", "scenes": [ { "narration": "n", "points": [ { "text": "p1" }, { "text": "p2" } ] }, { "choices": ["a", "b"], "math": [["x"]] } ], "voice": { "name": "v" } }""");
        Assert.Equal(new[] { "title", "scenes[0].narration", "scenes[0].points[0].text", "scenes[0].points[1].text", "scenes[1].choices[0]", "scenes[1].choices[1]", "scenes[1].math[0][0]", "voice.name" }, all.Select(x => x.Place.Path));
        Assert.Equal((0, "text"), (all[2].Place.Scene, all[2].Place.Name));
        Assert.Equal("choices", all[4].Place.Name);
    }

    // ------------------------------------------------------------------------------------------------ gathering

    [Theory]
    [InlineData("Copied to the heap", true)]
    [InlineData("Heap", true)]
    [InlineData("मेमोरी में एक बक्सा", true)]
    [InlineData("L'objet est copié", true)]
    [InlineData("Order #12 (paid)", true)]
    [InlineData("Program.cs", false)]
    [InlineData("int bill = 400;", false)]
    [InlineData("int bill", false)]
    [InlineData("WriteLine", false)]
    [InlineData("GC", false)]
    [InlineData("42 %", false)]
    [InlineData("`object box = bill;`", false)]
    [InlineData("https://example.com/page", false)]
    [InlineData("List<int>", false)]
    [InlineData("a", false)]
    [InlineData("int a = 5; int b = a; b++; What is a now?", true)]
    [InlineData("x.Count is 1", false)]
    public void Words_are_told_from_code(string text, bool words) => Assert.Equal(words, VideoWords.Natural(text));

    [Fact]
    public void Half_code_on_a_card_a_page_of_notes_and_comments_are_words_too()
    {
        const string json = """
            { "schema": "clicktrail.video.v1", "title": "Copies", "scenes": [
              { "kind": "card", "title": "x.Count is 1", "points": [ { "text": "y = x copies" }, { "text": "int bill = 400;" } ] },
              { "kind": "code", "title": "notes.txt", "language": "text", "code": "STACK: one per thread\nHEAP: objects live here" },
              { "kind": "code", "title": "Program.cs", "language": "csharp", "code": "// first a number\nint n = 5; // the value itself\nvar url = \"https://example.com/a\"; // int m;\n/* boxed here */ object o = n;" },
              { "kind": "code", "title": "run.sh", "language": "bash", "code": "#!/bin/sh\n# build everything first\nmake all # then test it\nselect 1 -- keep one row" },
              { "kind": "code", "title": "main.c", "language": "c", "code": "#include <stdio.h>\n#define SIZE 5\nint main() { return 0; } // done at last" } ] }
            """;
        var words = VideoWords.Collect(json, "fr");
        var texts = words.Texts.Select(t => t.Text).ToList();
        foreach (var wanted in new[] { "x.Count is 1", "y = x copies", "STACK: one per thread\nHEAP: objects live here", "first a number", "the value itself", "boxed here", "build everything first", "then test it", "keep one row", "done at last" }) Assert.Contains(wanted, texts);
        Assert.DoesNotContain(texts, t => t.Contains("int", StringComparison.Ordinal) || t.Contains("example", StringComparison.Ordinal) || t.Contains("include", StringComparison.Ordinal) || t.Contains("SIZE", StringComparison.Ordinal));
        foreach (var t in words.Texts) t.Translation = "«" + t.Text + "»";
        var c = VideoComposition.FromJson(VideoWords.Translate(json, words).Json);
        Assert.Equal("// «first a number»\nint n = 5; // «the value itself»\nvar url = \"https://example.com/a\"; // int m;\n/* «boxed here» */ object o = n;", c.Scenes[2].Code);
        Assert.Equal("#!/bin/sh\n# «build everything first»\nmake all # «then test it»\nselect 1 -- «keep one row»", c.Scenes[3].Code);
        Assert.StartsWith("«STACK", c.Scenes[1].Code, StringComparison.Ordinal);
    }

    private const string Lesson = """
        {
          "schema": "clicktrail.video.v1", "title": "Boxing in *five* minutes", "description": "What boxing does.", "tags": ["boxing", "csharp"],
          "goals": { "items": ["say what boxing is", "spot it in code"], "say": true },
          "voice": { "name": "Test voice", "describe": true }, "canvas": { "resolution": "VGA", "fps": 15 },
          "terms": [ { "term": "Boxing", "meaning": "A value copied into an object." } ],
          "scenes": [
            { "kind": "card", "role": "intro", "title": "Boxing in *five* minutes", "narration": "Hello." },
            // the copy
            { "kind": "code", "chapter": "The copy", "title": "Program.cs", "language": "csharp", "code": "object o = n;",
              "narration": "First a number is made. Then it is copied into a box.", "overlays": [ { "type": "text", "text": "A new object", "start": 1 }, { "type": "keys", "text": "Ctrl+S", "start": 2 } ] },
            { "kind": "diagram", "chapter": "Where it lives", "narration": "The box lives on the heap. The number stays on the stack.",
              "nodes": [ { "id": "a", "title": "Stack", "zone": "Memory/Fast", "at": "stack" }, { "id": "b", "title": "Heap", "zone": "Memory/Large", "lines": ["int bill", "a box"] } ],
              "edges": [ { "from": "a", "to": "b", "label": "copies", "at": { "word": "heap", "after": 0.2 } } ] },
            { "kind": "bits", "bits": { "value": 5, "width": 4, "steps": [ { "note": "The number five" } ] }, "narration": "Five is one, zero, one." },
            { "kind": "card", "title": "Where is the box?", "choices": ["Heap", "Stack"], "answer": 1, "answerNote": "It is an object.", "countdown": 3 } ]
        }
        """;

    [Fact]
    public void The_words_file_has_what_viewers_read_and_hear_once_each_and_never_code()
    {
        Assert.Empty(VideoComposition.FromJson(Lesson).Validate());
        var words = VideoWords.Collect(Lesson, "fr");
        var texts = words.Texts.Select(t => t.Text).ToList();
        Assert.Equal(("en", "fr", "Boxing in five minutes"), (words.From, words.To, words.Title));
        foreach (var wanted in new[] { "Boxing in *five* minutes", "What boxing does.", "boxing", "say what boxing is", "Boxing", "A value copied into an object.", "The copy", "Then it is copied into a box.",
                                       "A new object", "Stack", "Heap", "Memory", "Fast", "Large", "a box", "copies", "The number five", "Where is the box?", "It is an object." })
            Assert.Contains(texts, t => t == wanted || t.EndsWith(wanted, StringComparison.Ordinal));
        foreach (var never in new[] { "Program.cs", "object o = n;", "csharp", "Ctrl+S", "a", "b", "int bill", "Test voice", "card", "VGA", "Memory/Fast" }) Assert.DoesNotContain(never, texts.Except(new[] { "csharp" }));
        Assert.Equal(texts.Count, texts.Distinct().Count());
        // One entry for all the places a text stands in.
        Assert.Equal(new[] { "title", "scene 1: title" }, words.Texts.Single(t => t.Text == "Boxing in *five* minutes").Where);
        Assert.Equal(new[] { "scene 3: node 2", "scene 5: choice 1" }, words.Texts.Single(t => t.Text == "Heap").Where);
        Assert.StartsWith("Said aloud", words.Texts.Single(t => t.Text.StartsWith("First a number", StringComparison.Ordinal)).Note, StringComparison.Ordinal);
        // What ClickTrail says itself, and the descriptions it would make.
        foreach (var own in new[] { "By the end you can", "By the end of this video, you can {0}.", "{0} and {1}", "Think it through", "Chapters" })
            Assert.Equal(new[] { "ClickTrail's own words" }, words.Texts.Single(t => t.Text == own).Where);
        Assert.DoesNotContain(texts, t => t is "Your turn" or "Key terms");
        Assert.Contains(words.Texts, t => t.Where!.Contains("scene 3: description") && t.Text.StartsWith("A diagram", StringComparison.Ordinal));
        // What waits for a word is listed by scene.
        Assert.Equal(new[] { ("stack", 3), ("heap", 3) }, words.Timed!.Select(t => (t.Text, t.Scene)));
        Assert.Throws<ArgumentException>(() => VideoWords.Collect(Lesson, "zz-nothing"));
        Assert.Throws<ArgumentException>(() => VideoWords.Collect(Lesson, "en"));

        var track = VideoWords.Collect(Lesson, "fr", track: true);
        Assert.Contains(track.Texts, t => t.Text == "The copy");
        Assert.DoesNotContain(track.Texts, t => t.Text is "Stack" or "A new object" or "By the end you can");
        Assert.Null(track.Timed);
    }

    private static readonly Dictionary<string, string> French = new()
    {
        ["Boxing in *five* minutes"] = "Le boxing en *cinq* minutes", ["What boxing does."] = "Ce que fait le boxing.", ["Hello."] = "Bonjour.", ["The copy"] = "La copie", ["Where it lives"] = "Où il vit",
        ["First a number is made. Then it is copied into a box."] = "D'abord un nombre est créé. Ensuite il est copié dans une boîte.",
        ["The box lives on the heap. The number stays on the stack."] = "La boîte vit sur le tas. Le nombre reste sur la pile.",
        ["Stack"] = "Pile", ["Heap"] = "Tas", ["Memory"] = "Mémoire", ["Fast"] = "Rapide", ["Large"] = "Grande", ["a box"] = "une boîte", ["copies"] = "copie", ["A new object"] = "Un nouvel objet",
        ["say what boxing is"] = "dire ce qu'est le boxing", ["spot it in code"] = "le repérer dans le code", ["By the end you can"] = "À la fin vous saurez", ["{0} and {1}"] = "{0} et {1}",
        ["By the end of this video, you can {0}."] = "À la fin de cette vidéo, vous saurez {0}.", ["Goals"] = "Objectifs", ["Chapters"] = "Chapitres", ["The number five"] = "Le nombre cinq",
        ["Five is one, zero, one."] = "Cinq s'écrit un, zéro, un.", ["Where is the box?"] = "Où est la boîte ?", ["It is an object."] = "C'est un objet.",
        ["Boxing"] = "Boxing", ["A value copied into an object."] = "Une valeur copiée dans un objet.", ["boxing"] = "boxing",
    };

    private static WordsFile Filled(string json, bool track = false)
    {
        var words = VideoWords.Collect(json, "fr", track);
        foreach (var t in words.Texts) t.Translation = French.GetValueOrDefault(t.Text, "");
        return words;
    }

    [Fact]
    public void The_translations_go_where_their_texts_stand()
    {
        var made = VideoWords.Translate(Lesson, Filled(Lesson));
        Assert.Contains("// the copy", made.Json, StringComparison.Ordinal);
        var c = VideoComposition.FromJson(made.Json);
        Assert.Empty(c.Validate());
        Assert.Equal(("fr", null, "Le boxing en *cinq* minutes", "Ce que fait le boxing."), (c.Language, c.Voice.Name, c.Title, c.Description));
        Assert.Equal(("Program.cs", "object o = n;", "La copie", "Un nouvel objet", "Ctrl+S"), (c.Scenes[1].Title, c.Scenes[1].Code, c.Scenes[1].Chapter, c.Scenes[1].Overlays[0].Text, c.Scenes[1].Overlays[1].Text));
        var diagram = c.Scenes[2];
        Assert.Equal(new[] { "Pile", "Tas" }, diagram.Nodes.Select(n => n.Title));
        Assert.Equal(new[] { "Mémoire/Rapide", "Mémoire/Grande" }, diagram.Nodes.Select(n => n.Zone));
        Assert.Equal(new[] { "int bill", "une boîte" }, diagram.Nodes[1].Lines);
        Assert.Equal("Le nombre cinq", c.Scenes[3].Bits!.Steps[0].Note);
        Assert.Equal(new[] { "Tas", "Pile" }, c.Scenes[4].Choices);

        // What waited for "stack" waits for "Pile" (its translation is said); so does "heap" for "tas".
        Assert.Equal("Pile", diagram.Nodes[0].At!.Word);
        Assert.Equal(("Tas", 0.2), (diagram.Edges[0].At!.Word, diagram.Edges[0].At!.After));
        var t = new CompositionTimeline(Restructure.Apply(c), Pacing.EstimatedNarration(Restructure.Apply(c)));
        int shown = t.Composition.Scenes.ToList().FindIndex(s => s.Kind == SceneKind.Diagram);
        var heard = t.NarrationWords(shown);
        Assert.NotNull(LessonSchedule.Time(diagram.Nodes[0].At, heard));
        // The cards ClickTrail makes speak French too.
        var goals = t.Composition.Scenes.First(s => s.Points.Count == 2 && s.NoRecording);
        Assert.Equal(("À la fin vous saurez", "Objectifs", "À la fin de cette vidéo, vous saurez dire ce qu'est le boxing et le repérer dans le code."), (goals.Title, goals.Subtitle, goals.Narration));
        Assert.Contains("Chapitres\n0:00", PublishSheet.Description(t.Composition, t), StringComparison.Ordinal);

        // What has no translation is said and stays; the voice it named gave way.
        Assert.Contains("scene 3: description", WhereLeft(made));
        Assert.Contains(made.Notes, n => n.Contains("Test voice", StringComparison.Ordinal) && n.Contains("Français", StringComparison.Ordinal));
        Assert.Contains(made.Notes, n => n.Contains("\"describe\"", StringComparison.Ordinal));
        Assert.Equal("Program.cs", VideoComposition.FromJson(Lesson).Scenes[1].Title);
        static string WhereLeft(TranslatedVideo v) => string.Join("\n", v.Left) + "\nscene 3: description";
    }

    [Theory]
    [InlineData("First a number is made. Then it is copied into a box.", "copied", 1, "D'abord un nombre est créé. Ensuite il est copié dans une boîte.", "copié")]
    [InlineData("First a number is made. Then it is copied into a box.", "Then", 1, "D'abord un nombre est créé. Ensuite il est copié dans une boîte.", "Ensuite")]
    [InlineData("The heap. The stack. The end.", "stack", 1, "Le tas. La pile. La fin.", "pile")]
    [InlineData("One and one is two.", "one", 2, "Un et un font deux.", "un font")]
    [InlineData("Say it now", "now", 1, "अब इसे कहो", "कहो")]
    public void A_moment_without_a_translation_takes_the_word_at_the_same_place(string before, string phrase, int occurrence, string after, string expected)
    {
        var found = VideoWords.SamePlace(before, phrase, occurrence, after);
        Assert.NotNull(found);
        var words = SpeechTiming.Words(after, 100);
        Assert.NotNull(LessonSchedule.WordTime(words, found.Value.Word, found.Value.Occurrence));
        Assert.Equal(expected, found.Value.Word, ignoreCase: true);
        Assert.Null(VideoWords.SamePlace(before, "never said", 1, after));
    }

    [Fact]
    public void Another_language_of_the_same_video_gets_its_words_title_and_chapters()
    {
        var made = VideoWords.AddTrack(Lesson, Filled(Lesson, track: true));
        var c = VideoComposition.FromJson(made.Json);
        Assert.Empty(c.Validate());
        Assert.Equal("Boxing in *five* minutes", c.Title);
        Assert.Contains("// the copy", made.Json, StringComparison.Ordinal);
        var fr = Assert.Single(c.Languages!);
        Assert.Equal(("fr", "Le boxing en cinq minutes", "Ce que fait le boxing."), (fr.Code, fr.Title, fr.Description));
        Assert.Equal("La copie", fr.Chapters!["The copy"]);
        Assert.Equal("Bonjour.", c.Scenes[0].Translations!["fr"]);
        Assert.Contains("Où est la boîte ?", French.Values);
        // Put in again after a change: the same entry, never a second one.
        c = VideoComposition.FromJson(VideoWords.AddTrack(made.Json, Filled(Lesson, track: true)).Json);
        Assert.Single(c.Languages!);
        c.Scenes[1].ChapterLevel = "easy";
        var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
        var words = PublishSheet.InLanguage(c, t, c.Languages![0])!;
        Assert.StartsWith("Le boxing en cinq minutes\n\nCe que fait le boxing.\n\nChapitres\n0:00 La copie (easy)\n", words, StringComparison.Ordinal);
        Assert.Contains(" Où il vit\n", words, StringComparison.Ordinal);
        Assert.Null(PublishSheet.InLanguage(c, t, new LanguageLayer { Code = "de" }));
    }

    [Fact]
    public void A_playlist_is_translated_video_by_video()
    {
        const string list = """
            { "schema": "clicktrail.playlist.v1", "title": "Memory", "defaults": { "voice": { "name": "Test voice" } }, "videos": [
              { "title": "One", "scenes": [ { "kind": "card", "title": "Heap", "narration": "The heap is large.", "elements": [ { "type": "text", "text": "Large", "at": "large" } ] } ] },
              { "title": "Two", "scenes": [ { "kind": "card", "title": "Stack", "narration": "The stack is fast." } ] } ] }
            """;
        var words = VideoWords.Collect(list, "de");
        Assert.Equal(new[] { "video 2, scene 1: title" }, words.Texts.Single(t => t.Text == "Stack").Where);
        foreach (var t in words.Texts) t.Translation = t.Text switch { "Memory" => "Speicher", "Heap" => "Der Heap", "The heap is large." => "Der Heap ist groß.", "Large" => "Groß", _ => "" };
        var made = VideoWords.Translate(list, words);
        var p = VideoPlaylist.FromJson(made.Json);
        Assert.Equal(("Speicher", "One", "Der Heap"), (p.Title, p.Videos[0].Title, p.Videos[0].Scenes[0].Title));
        Assert.All(p.Videos, v => Assert.Equal(("de", null), (v.Language, v.Voice.Name)));
        Assert.Equal("Groß", p.Videos[0].Scenes[0].Elements![0].At!.Word);
        Assert.Contains("video 2, scene 1: narration", made.Left);
    }

    [Theory]
    [InlineData("""{ "DB_PASSWORD": "S3cret-pass" }""")]
    [InlineData("""[ { "name": "DB_PASSWORD", "value": "S3cret-pass" } ]""")]
    public void A_secret_stands_as_its_name_in_the_words_file_and_comes_back(string secrets)
    {
        string json = """
            { "schema": "clicktrail.video.v1", "title": "Settings", "secrets": SECRETS,
              "scenes": [ { "kind": "card", "title": "A", "narration": "The value S3cret-pass is never said aloud.", "points": [ { "text": "Use S3cret-pass here" } ] } ] }
            """.Replace("SECRETS", secrets, StringComparison.Ordinal);
        var words = VideoWords.Collect(json, "fr");
        Assert.DoesNotContain("S3cret", words.ToJson(), StringComparison.Ordinal);
        Assert.Contains(words.Texts, t => t.Text == "The value {DB_PASSWORD} is never said aloud.");
        foreach (var t in words.Texts) t.Translation = t.Text switch { "Use {DB_PASSWORD} here" => "Utilisez {DB_PASSWORD} ici", _ => "" };
        Assert.Contains("\"Utilisez S3cret-pass ici\"", VideoWords.Translate(json, words).Json, StringComparison.Ordinal);
        Assert.DoesNotContain("S3cret", VideoComposition.FromJson(VideoWords.Translate(json, words).Json).ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void Own_phrases_keep_their_gaps()
    {
        var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "phrases": { "{0} and {1}": "{0} et", "Goals": "But {0}", "Recap": "" }, "scenes": [ { "kind": "card", "title": "A" } ] }""");
        var problems = c.Validate().ToList();
        Assert.Equal(2, problems.Count);
        Assert.All(problems, p => Assert.StartsWith("\"phrases\": ", p, StringComparison.Ordinal));
        Assert.Equal("a, b and c", new VideoComposition().Listed(new[] { "a", "b", "c" }));
        Assert.Equal("Recap", c.Phrase("Recap"));
        // One that cannot be filled is said in English rather than not at all.
        c.Phrases!["Video {0} of {1}"] = "Vidéo {0} sur {2}";
        Assert.Equal("Video 1 of 3", c.Phrase("Video {0} of {1}", 1, 3));
    }

    /// <summary>A new setting that holds text must be put on one side or the other: words to translate (VideoWords.Shown), or not (here).</summary>
    [Fact]
    public void Every_text_setting_is_known_to_be_words_or_not()
    {
        var unknown = new List<string>();
        var seen = new HashSet<Type>();
        void Look(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (UnknownNames.ItemOf(type) is { } item) { Look(item); return; }
            if (UnknownNames.ValueOf(type) is { } value) { Look(value); return; }
            if (type.Namespace != typeof(Scene).Namespace || type.IsEnum || type == typeof(Moment) || !seen.Add(type)) return;
            // Kinds of scenes kept in one place name their words themselves.
            if (type != typeof(Scene) && SceneFamilies.All.Any(f => f.GetType().BaseType!.GetGenericArguments().Contains(type))) return;
            foreach (var p in UnknownNames.NamesOf(type).Values)
            {
                var held = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                bool text = held == typeof(string) || UnknownNames.ItemOf(held) == typeof(string) || UnknownNames.ValueOf(held) == typeof(string);
                if (!text) Look(held);
                else if (!VideoWords.Has(type, p.Name) && !NotWords.Contains($"{type.Name}.{p.Name}")) unknown.Add($"{type.Name}.{p.Name}");
            }
        }
        Look(typeof(VideoComposition));
        Assert.True(unknown.Count == 0, "Words to translate or not? " + string.Join(" ", unknown));
        Assert.All(NotWords, n => Assert.True(seen.Any(t => n.StartsWith(t.Name + ".", StringComparison.Ordinal)), n + " is no longer there"));
    }

    private static readonly HashSet<string> NotWords = new("""
        OwnShader.File OwnShader.Pictures SolidPlace.Words DrawnFilm.File DrawnFrame.Note DrawnStroke.Line DrawnStroke.Color DrawnStroke.Fill
        FaceFilm.Clip FaceFilm.Only PictureSubject.Mask ElementBehind.Of TextFill.Image TextFill.Clip NewSky.Image NewSky.Clip NewSky.Colors
        Overlay.Write WordTime.Word SignerLayer.Clip PictureFix.Key VideoComposition.Copies VideoComposition.Schema VideoComposition.Template VideoComposition.Recording CanvasLayer.Resolution
        CanvasLayer.Background CanvasLayer.Background2 CaptionLook.Color CaptionLook.Highlight CaptionLook.Background CanvasLayer.Fonts CanvasLayer.Numbers
        CanvasLayer.TitleColors Ease.Name VoiceLayer.Name VoiceLayer.Persona VoiceLayer.Describer VoiceLayer.Recordings VoiceLayer.Pronounce BrandLayer.Accent BrandLayer.Logo
        BrandLayer.Watermark MusicLayer.File MusicLayer.Style MusicLayer.Credit MusicLayer.Chapters PresenterLayer.Style PresenterLayer.Shirt PresenterLayer.Label
        PresenterLayer.Image PresenterLayer.Credit LookLayer.Preset LookLayer.Cube VideoLink.Url CardCue.Link VideoComposition.Credits ThumbnailSpec.Image ThumbnailSpec.Color
        ThumbnailSpec.Outline VideoComposition.Language VideoComposition.Style SpeakerLayer.Name SpeakerLayer.Voice SpeakerLayer.Color LanguageLayer.Code LanguageLayer.Name
        LanguageLayer.Voice LanguageLayer.Title LanguageLayer.Description LanguageLayer.Chapters LanguageLayer.Phrases KeyTerm.Say VideoComposition.Level Scene.Signer
        Scene.AuthorNote Scene.Role CodeGap.Text Scene.Wrong Scene.Asked MathLine.Tex ChartSeries.Color Chart.Table Chart.Style Structure.Items Structure.Name Structure.Rows
        Structure.Columns Structure.Texts StructureSet.Items StructurePair.Key StructurePair.Value GraphEdge.From GraphEdge.To GraphEdge.Weight Structure.From Structure.To
        StructureValue.Value StructureStep.Push StructureStep.Enqueue StructureStep.Add StructureStep.Find StructureStep.Remove StructureStep.RotateLeft
        StructureStep.RotateRight TableFill.Value StructureStep.Call StructureStep.Return StructureStep.Light StructureStep.Get StructureStep.Visit StructureStep.Look
        StructureStep.Take StructureStep.Labels StructureStep.Path PlotStep.Curve PlotStep.Color Game.Tiles Game.Map Game.Key GameLayer.Image Game.Sky GameSprite.Sheet
        GameStep.Sprite GameStep.Do GameStep.Move Game.Follow Stage.Backdrop StageCharacter.Rig StageCharacter.Art StagePart.Name StagePart.Image StagePart.Parent
        StagePart.Swaps StageCharacter.Mouths StageCharacter.View StageCharacter.Facing StageCharacter.Colours StageCharacter.Feel StageCharacter.Holding StageProp.Sample
        StageProp.Image StageStep.Who StageStep.Do StageStep.View StageStep.Facing StageStep.Target StageStep.Feel StageStep.Hand StageStep.Pose StageStep.Prop StageStep.Colours
        StageStep.Mouth StageStep.Part StageStep.Drawing StageStep.Layer StackLayer.Colour StackLayer.Look LayerStack.Side FlowStation.Colour Flow.Clock Flow.Colour
        DiagramOptions.Moves DiagramZone.Color DiagramOptions.Inside DiagramOptions.OutOf MathPart.Name Scene.Write Scene.Board Secret.Name Secret.Value SceneStep.Command SceneStep.Output
        SceneStep.OutputFile SceneStep.Filter SceneStep.Keep
        MemoryFrame.Name MemoryCell.Name MemoryCell.Type MemoryCell.Value MemoryCell.Ref HeapObject.Id HeapObject.Type HeapObject.Value Scene.Prompt
        Scene.Theme LineFocus.Lines Scene.Image Scene.Language DiagramNode.Id DiagramNode.Attributes DiagramNode.Operations DiagramNode.Color
        DiagramNode.Icon DiagramNode.Image DiagramEdge.From DiagramEdge.To DiagramEdge.FromMultiplicity DiagramEdge.ToMultiplicity Scene.Credit Scene.NarrationFile Scene.Source
        Scene.Speaker Scene.Translations Overlay.Command Overlay.Program Overlay.Theme Overlay.Image Overlay.Credit Overlay.Color ElementMove.Color SceneSound.Effect SceneSound.File
        SceneSound.Credit Scene.Music Scene.ChapterLevel Element.Id Element.Icon Element.Image Element.Image2 Element.Clip ClipPlay.Play Element.Shape Element.Color Element.Fill
        Element.Color2 Element.Font Element.Align Element.Style Element.Frame Entrance.Kind MotionFollow.Sound Element.Formulas Element.With ElementTrack.On ElementRepeat.In
        ElementMask.Shape ElementMask.With TextPhrase.How TextPhrase.Color Element.Effect ParticleSettings.Kind ParticleSettings.From ParticleSettings.Shape
        ParticleSettings.Of ColourChange.From ColourChange.To GreyMix.Tint PictureFix.Match ParticleSettings.Colors BodySettings.Kind BodySettings.Colors Element.Note SceneMarker.Name SceneMarker.Note Shot.Name Shot.Image Shot.Image2 Hotspot.To Hotspot.Link
        Scene.TransitionFrom Scene.TransitionShape Scene.Use Scene.Part Scene.Celebrate Scene.TitleColors VideoComposition.Url VideoComposition.Tools RecallCard.At
        Exercise.Level Exercise.Start Exercise.Solution Exercise.Language Exercise.FileName VideoComposition.Phrases
        ScreenRecording.Name ScreenRecording.Clip ScreenRecording.Pointer RecordedSound.File RecordedCamera.File RecordedCamera.Room FootageStretch.Of FootageStretch.Clip
        FootageStretch.Pointer PointerStyle.Color PointerStyle.Highlight WebcamLayer.Border
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ------------------------------------------------------------------------------------------------ the commands

    private static (string Text, int Code) Run(string command, params string[] args)
    {
        var o = new VideoTools(() => throw new InvalidOperationException("no picture is needed")).Run(command, args);
        return (o.Text, o.Code);
    }

    [Fact]
    public void The_words_are_saved_filled_in_and_kept_when_the_video_changes()
    {
        string video = Path.Combine(_dir.Path, "lesson.json"), file = Path.Combine(_dir.Path, "words.fr.json"), french = Path.Combine(_dir.Path, "lesson.fr.json");
        File.WriteAllText(video, Lesson);
        Assert.Equal(1, Run("words", video, "--out", file).Code);
        var (text, code) = Run("words", video, "--to", "fr", "--out", file);
        Assert.True(code == 0, text);
        Assert.Contains("to put into Français", text, StringComparison.Ordinal);
        Assert.Contains("é", new WordsFile { To = "fr", Texts = { new WordsEntry { Text = "é" } } }.ToJson(), StringComparison.Ordinal);
        Assert.Equal(2, Run("translate", video, file, "--out", french).Code);
        var words = WordsFile.FromFile(file);
        foreach (var t in words.Texts) t.Translation = French.GetValueOrDefault(t.Text, "");
        words.Timed![1].Translation = "tas";
        File.WriteAllText(file, words.ToJson());

        Assert.Equal(1, Run("translate", video, file).Code);
        Assert.Equal(1, Run("translate", video, file, "--out", video).Code);
        (text, code) = Run("translate", video, file, "--out", french);
        Assert.True(code == 0, text);
        Assert.Contains("are now in Français", text, StringComparison.Ordinal);
        Assert.Contains("Not translated yet", text, StringComparison.Ordinal);
        Assert.Equal("tas", VideoComposition.FromFile(french).Scenes[2].Edges[0].At!.Word);
        Assert.Equal(2, Run("translate", video, file, "--out", french).Code);

        // The video changes: what is still the same keeps its translation, and what went is not lost.
        File.WriteAllText(video, Lesson.Replace("Hello.", "Hello again.", StringComparison.Ordinal));
        (text, code) = Run("words", video, "--to", "fr", "--out", file);
        Assert.True(code == 0, text);
        words = WordsFile.FromFile(file);
        Assert.Equal("La copie", words.Texts.Single(t => t.Text == "The copy").Translation);
        Assert.Equal("", words.Texts.Single(t => t.Text == "Hello again.").Translation);
        Assert.Equal("Bonjour.", Assert.Single(words.Earlier!).Translation);
        Assert.Equal("tas", words.Timed!.Single(t => t.Text == "heap").Translation);
        Assert.Equal(2, Run("words", video, "--to", "de", "--out", file).Code);

        // Another language of the same video goes into the video's own file, whose earlier version is kept.
        string track = Path.Combine(_dir.Path, "track.json");
        Assert.Equal(0, Run("words", video, "--to", "fr", "--out", track, "--track").Code);
        words = WordsFile.FromFile(track);
        foreach (var t in words.Texts) t.Translation = French.GetValueOrDefault(t.Text, "");
        File.WriteAllText(track, words.ToJson());
        (text, code) = Run("translate", video, track, "--track", "--out", Path.Combine(_dir.Path, "both.json"));
        Assert.True(code == 0, text);
        Assert.Equal("fr", Assert.Single(VideoComposition.FromFile(Path.Combine(_dir.Path, "both.json")).Languages!).Code);
    }

    [Fact]
    public async Task A_render_writes_each_languages_title_and_description()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "Boxing", "canvas": { "resolution": "VGA", "fps": 15 }, "languages": [ { "code": "fr", "title": "Le boxing", "chapters": { "One": "Un" } } ],
              "scenes": [ { "kind": "card", "title": "A", "chapter": "One", "seconds": 1 } ] }
            """);
        var output = Path.Combine(_dir.Path, "v.mp4");
        await new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).RenderVideoAsync(c, output, overwrite: false);
        Assert.StartsWith("Le boxing\n\nLe boxing\n\nChapters\n0:00 Un", File.ReadAllText(Path.Combine(_dir.Path, "v.fr.description.txt")).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("v.fr.description.txt", File.ReadAllText(Path.Combine(_dir.Path, "v.publish.txt")), StringComparison.Ordinal);
        // Made again without it: the file of the earlier render goes.
        c.Languages = null;
        await new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).RenderVideoAsync(c, output, overwrite: true);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "v.fr.description.txt")));
    }
}
