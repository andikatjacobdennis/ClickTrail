using System.Globalization;
using System.IO;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using Xunit;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Tests.Core;

/// <summary>The words of the windows in other languages: how a text is found, its numbers and names, and the files that hold translations.</summary>
[Collection("Own languages")]
public sealed class AppWordsTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly List<string> _files = [];

    public void Dispose()
    {
        AppWords.Try((string?)null);
        CultureInfo.CurrentCulture = _culture;
        foreach (var f in _files) File.Delete(f);
    }

    /// <summary>A language as a person adds one: a file in the folder of the languages (for tests that is a folder of their own).</summary>
    private void Own(string code, string words)
    {
        Directory.CreateDirectory(WordFile.Folder);
        _files.Add(Path.Combine(WordFile.Folder, code + ".json"));
        File.WriteAllText(_files[^1], $$"""{ "schema": "clicktrail.words.v1", "language": "{{code}}", "words": { {{words}} } }""");
    }

    // ------------------------------------------------------------------ texts

    [Fact]
    public void A_text_is_looked_up_with_its_places_and_a_translation_can_put_them_in_another_order()
    {
        var asked = new List<string>();
        AppWords.Try(t => { asked.Add(t); return t switch { "Open" => "Öffnen", "{0} of {1} steps" => "Von {1} Schritten {0}", _ => null }; });
        Assert.Equal("Öffnen", T("Open"));
        // Without a translation the English text stands there.
        Assert.Equal("Close", T("Close"));
        Assert.Equal("Von 5 Schritten 3", T($"{3} of {5} steps"));
        Assert.Equal(new[] { "Open", "Close", "{0} of {1} steps" }, asked);
    }

    [Fact]
    public void Braces_stay_and_what_is_put_in_is_not_looked_through()
    {
        string marker = "here", odd = "{1}", other = "{0}";
        Assert.Equal("\"at\": { \"marker\": \"here\" }.", T($"\"at\": {{ \"marker\": \"{marker}\" }}."));
        Assert.Equal("{1} and {0}", T($"{odd} and {other}"));
        // A place that nothing belongs to stays as it is, and one that was lost is just not there.
        Assert.Equal("{7} a {x} }", AppWords.Fill("{7} {0} {x} }", ["a"]));
        Assert.Equal("nothing", AppWords.Fill("nothing", ["a"]));
    }

    [Fact]
    public void Numbers_are_written_as_the_computer_writes_them_or_as_they_are_asked_for()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        double size = 1234.5;
        Assert.Equal("1234,50 MB", T($"{size:0.00} MB"));
        Assert.Equal("1234.5 s", T(CultureInfo.InvariantCulture, $"{size} s"));
        Assert.Equal("|  ab|cd  |", T($"|{"ab",4}|{marker(),-4}|"));
        static string marker() => "cd";
    }

    [Fact]
    public void One_thing_has_a_text_of_its_own_and_more_have_the_forms_of_the_language()
    {
        static string Steps(int n) => T(n, "1 step", $"{n} steps");
        Assert.Equal(new[] { "0 steps", "1 step", "2 steps" }, new[] { Steps(0), Steps(1), Steps(2) });
        Own("pl", """ "1 step": "1 krok", "{0} steps": { "one": "{0} krok", "few": "{0} kroki", "many": "{0} kroków" } """);
        AppWords.Try("pl");
        Assert.Equal("1 krok, 2 kroki, 5 kroków, 12 kroków, 22 kroki", string.Join(", ", new[] { 1, 2, 5, 12, 22 }.Select(Steps)));
        // The number that counts need not be the first in the text, nor in it at all.
        static string In(string name, int n) => T(n, $"{name}: one file", $"{name}: {n} files");
        Own("cs", """ "{0}: {1} files": { "few": "{0}: {1} soubory", "other": "{0}: {1} souborů" }, "a mark": "značka", "marks": { "few": "značky", "other": "značek" } """);
        AppWords.Try("cs");
        Assert.Equal(new[] { "A: one file", "A: 3 soubory", "A: 9 souborů" }, new[] { In("A", 1), In("A", 3), In("A", 9) });
        Assert.Equal(new[] { "značka", "značky", "značek" }, new[] { T(1, "a mark", "marks"), T(3, "a mark", "marks"), T(8, "a mark", "marks") });
    }

    [Theory]
    [InlineData("en", "1:one 0:other 2:other 11:other 21:other")]
    [InlineData("de", "1:one 0:other 2:other")]
    [InlineData("fr", "0:one 1:one 2:other")]
    [InlineData("pt-BR", "0:one 1:one 2:other")]
    [InlineData("hi", "0:one 1:one 2:other")]
    [InlineData("ja", "0:other 1:other 2:other")]
    [InlineData("ru", "1:one 21:one 11:many 2:few 24:few 12:many 5:many 0:many")]
    [InlineData("uk", "1:one 3:few 13:many 100:many")]
    [InlineData("hr", "1:one 21:one 2:few 5:other 11:other")]
    [InlineData("pl", "1:one 2:few 22:few 12:many 21:many 5:many 0:many")]
    [InlineData("cs", "1:one 2:few 4:few 5:other 0:other")]
    [InlineData("sl", "1:one 101:one 2:two 3:few 4:few 5:other 0:other")]
    [InlineData("lt", "1:one 21:one 2:few 9:few 10:other 11:other 0:other")]
    [InlineData("lv", "0:zero 10:zero 11:zero 1:one 21:one 2:other")]
    [InlineData("ro", "1:one 0:few 2:few 19:few 101:few 20:other 100:other")]
    [InlineData("ar", "0:zero 1:one 2:two 3:few 110:few 11:many 99:many 100:other 102:other")]
    [InlineData("he", "1:one 2:two 3:other 10:other 0:other")]
    public void Each_language_has_its_own_forms_for_numbers(string language, string expected) =>
        Assert.Equal(expected, string.Join(" ", expected.Split(' ').Select(e => int.Parse(e.Split(':')[0], CultureInfo.InvariantCulture)).Select(n => $"{n}:{WordForms.Names[WordForms.FormOf(language, n)]}")));

    // ------------------------------------------------------------------ languages

    [Fact]
    public void A_language_is_found_by_its_code_or_by_the_nearest_one_in_the_same_letters()
    {
        Own("pl", """ "Open": "Otwórz" """);
        Own("zh-Hant", """ "Open": "開啟" """);
        string Of(string code) { AppWords.Try(code); return AppWords.Language + " " + T("Open"); }
        Assert.Equal("pl Otwórz", Of("pl"));
        Assert.Equal("pl Otwórz", Of("pl-PL"));
        Assert.Equal("zh-Hant 開啟", Of("zh-Hant-HK"));
        Assert.Equal("zh-Hant 開啟", Of("zh-TW"));
        // The same language in other letters is no help, and what nobody translated is English.
        Assert.Equal("en Open", Of("zh-CN"));
        Assert.Equal("en Open", Of("ja"));
        Assert.Equal("en Open", Of("en-GB"));
        Assert.Equal("en Open", Of("no such language"));
        Assert.Contains(("pl", "Polski"), AppWords.Languages());
        Assert.Equal(("en", "English"), AppWords.Languages()[0]);
    }

    [Fact]
    public void Two_threads_can_use_two_languages_in_a_test()
    {
        AppWords.Try(t => "A " + t);
        string? there = null;
        var thread = new Thread(() => { AppWords.Try(t => "B " + t); there = T("x"); });
        thread.Start();
        thread.Join();
        Assert.Equal(("A x", "B x"), (T("x"), there));
    }

    [Fact]
    public void A_file_that_cannot_be_read_leaves_the_program_in_English()
    {
        Own("nl", """ "Open": """);
        AppWords.Try("nl");
        Assert.Equal("Open", T("Open"));
        Assert.DoesNotContain(AppWords.Languages(), l => l.Code == "nl");
    }

    // ------------------------------------------------------------------ files

    private static string With(string words, string language = "nl") => $$"""{ "language": "{{language}}", "words": { {{words}} } }""";

    [Fact]
    public void A_file_of_words_is_read_with_its_notes_and_written_with_every_text()
    {
        string first = WordFile.Texts.First(), numbered = WordFile.Texts.First(t => t.StartsWith("{0} ", StringComparison.Ordinal) && t.IndexOf('{', 3) < 0);
        var read = WordFile.Parse($$"""
            {
              "schema": "clicktrail.words.v1", "language": "nl", "name": "Nederlands",
              "words": {
                // a note
                {{System.Text.Json.JsonSerializer.Serialize(first)}}: "Eerste",
                {{System.Text.Json.JsonSerializer.Serialize(numbered)}}: { "one": "{0} ding", "other": "{0} dingen" },
                "no text of the program": "iets",
              }
            }
            """);
        Assert.Equal(("nl", "Nederlands", 2), (read.Language, read.Name, read.Count));
        var written = read.Write();
        var again = WordFile.Parse(written);
        Assert.Equal(WordFile.Texts.Count, again.Words.Count);
        Assert.Equal(2, again.Count);
        Assert.Equal("Eerste", again.Words[first].For("nl", null));
        Assert.Equal(("{0} ding", "{0} dingen"), (again.Words[numbered].For("nl", 1), again.Words[numbered].For("nl", 2)));
        Assert.Equal(written, again.Write());
        // Every place has a line of its own, for whoever translates.
        Assert.All(WordFile.Places, p => Assert.Contains("// " + p.Place, written, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("[]", "no \"words\"")]
    [InlineData("{ \"words\": {} }", "\"language\"")]
    [InlineData("{ \"schema\": \"another\", \"language\": \"nl\", \"words\": {} }", "schema")]
    [InlineData("{ \"language\": \"nl\", \"words\": { \"Open\": 3 } }", "\"Open\" is not a text")]
    [InlineData("{ \"language\": \"nl\", \"words\": { \"Open\": { \"several\": \"x\" } } }", "no form for numbers")]
    [InlineData("{ \"language\": \"nl\", ", "cannot be read")]
    public void What_is_no_file_of_words_is_refused_with_a_reason(string text, string says) =>
        Assert.Contains(says, Assert.Throws<InvalidDataException>(() => WordFile.Parse(text)).Message, StringComparison.Ordinal);

    [Fact]
    public void What_a_translation_does_wrong_is_told()
    {
        static string Problem(string text, string translation, string language = "nl") =>
            string.Join(" | ", WordFile.Parse(With($"{System.Text.Json.JsonSerializer.Serialize(text)}: {translation}", language)).Problems());
        static string Find(Func<string, bool> of) => WordFile.Texts.First(of);

        string two = Find(t => t.Contains("{0}", StringComparison.Ordinal) && t.Contains("{1}", StringComparison.Ordinal) && !t.Contains('\n') && WordFile.Marks(t) == 0 && !t.StartsWith(' ') && !t.EndsWith("...", StringComparison.Ordinal));
        string letter = Find(t => WordFile.Marks(t) == 1 && !t.Contains('{') && !t.EndsWith("...", StringComparison.Ordinal)), dots = Find(t => WordFile.Marks(t) == 1 && t.EndsWith("...", StringComparison.Ordinal));
        string before = Find(t => t.EndsWith("\n\n", StringComparison.Ordinal) && !t.Contains('{')), keys = Find(t => t.StartsWith("Ctrl, Alt, ", StringComparison.Ordinal));
        string one = Find(t => t.StartsWith("{0} ", StringComparison.Ordinal) && t.IndexOf('{', 3) < 0 && WordFile.Marks(t) == 0);

        Assert.Equal("", Problem(two, "\"{1} en {0}\""));
        Assert.Contains("has lost {1}", Problem(two, "\"{0}\""), StringComparison.Ordinal);
        Assert.Contains("has {2}, which the English text does not have", Problem(two, "\"{0} {1} {2}\""), StringComparison.Ordinal);
        Assert.Contains("needs one letter with _", Problem(letter, "\"Woord\""), StringComparison.Ordinal);
        Assert.Equal("", Problem(letter, "\"_Woord\""));
        // Letters that are not on every keyboard: the English letter in brackets.
        Assert.Equal("", Problem(letter, "\"फ़ाइल (_F)\"", "hi"));
        Assert.Contains("has a _", Problem(two, "\"_{0} {1} _x\""), StringComparison.Ordinal);
        Assert.Contains("three dots", Problem(dots, "\"_Woord\""), StringComparison.Ordinal);
        Assert.Contains("same spaces and line breaks", Problem(before, "\"Dat ging niet.\""), StringComparison.Ordinal);
        Assert.Equal("", Problem(before, "\"Dat ging niet.\\n\\n\""));
        Assert.Contains("as many names", Problem(keys, "\"Ctrl, Alt\""), StringComparison.Ordinal);
        Assert.Contains("is not a text of this ClickTrail", Problem("Surely nobody writes this", "\"x\""), StringComparison.Ordinal);
        // Forms: those of the language, and all of them. One thing may do without its number.
        Assert.Equal("", Problem(one, """{ "one": "een ding", "other": "{0} dingen" }"""));
        Assert.Contains("no form \"few\"", Problem(one, """{ "one": "{0} a", "few": "{0} b", "other": "{0} c" }"""), StringComparison.Ordinal);
        Assert.Contains("a text for \"many\" too", Problem(one, """{ "one": "{0} a", "few": "{0} b" }""", "pl"), StringComparison.Ordinal);
        // What waits for its translation is no mistake.
        Assert.Equal("", Problem(two, "\"\""));
    }

    // ------------------------------------------------------------------ the languages of the program

    public static TheoryData<string> Shipped() => new(WordFile.Shipped);

    [Theory]
    [MemberData(nameof(Shipped))]
    public void A_language_that_comes_with_the_program_is_whole_and_has_nothing_wrong(string language)
    {
        var words = WordFile.Of(language)!;
        Assert.Equal((language, WordFile.NameOf(language)), (words.Language, words.Name));
        Assert.Empty(words.Problems());
        var open = WordFile.Texts.Where(t => !words.Words.TryGetValue(t, out var w) || w.IsEmpty).ToList();
        Assert.True(open.Count == 0, $"{open.Count} texts have no translation in \"{language}\" yet: {string.Join(" | ", open.Take(10))}");
        AppWords.Try(language);
        Assert.NotEqual("The step could not be removed.\n\n", T("The step could not be removed.\n\n"));
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Signs_are_found_by_what_people_call_them(string language)
    {
        AppWords.Try(language);
        string[] english = SymbolList.English.Split(", "), own = T(SymbolList.English).Split(',', StringSplitOptions.TrimEntries);
        Assert.Equal(SymbolList.Signs.Length, own.Length);
        // In the language, and in English all the same: a formula is written with the English names.
        var lost = own.Concat(english).Select((name, i) => (Name: name, Sign: SymbolList.Signs[i % own.Length].ToString())).Where(n => SymbolList.Find(n.Name).All(s => s.Text != n.Sign));
        Assert.Equal("", string.Join(", ", lost.Select(n => $"{n.Name} ({n.Sign})")));
        Assert.Contains(SymbolList.Find("alpha"), s => s.Text == "α");
    }

    /// <summary>A kind of scene, overlay or element that is new and has no name in PartNames would be shown with the word of the file's format.</summary>
    [Fact]
    public void Every_part_of_a_video_has_a_name_of_its_own_in_the_editor()
    {
        AppWords.Try(t => "<" + t);
        var names = Enum.GetValues<SceneKind>().Select(k => (Part: $"scene {k}", Name: PartNames.Of(k)))
            .Concat(Enum.GetValues<OverlayType>().Select(k => (Part: $"overlay {k}", Name: PartNames.Of(k))))
            .Concat(Enum.GetValues<ElementType>().Select(k => (Part: $"element {k}", Name: PartNames.Of(k)))).ToList();
        Assert.InRange(names.Count, 60, 200);
        Assert.Equal("", string.Join(", ", names.Where(n => !n.Name.StartsWith('<')).Select(n => n.Part)));
    }

    [Theory]
    [InlineData("Étape suivante", "etape", true)]
    [InlineData("Étape suivante", "SUIV", true)]
    [InlineData("Gravação de tela", "gravacao", true)]
    [InlineData("Größte Breite", "grösste", true)]
    [InlineData("Straße ändern", "andern", true)]
    [InlineData("सेटिंग खोजें", "सेटिंग", true)]
    [InlineData("Next step", "text", false)]
    [InlineData(null, "a", false)]
    public void A_search_does_not_mind_capitals_and_accents(string? text, string typed, bool found) => Assert.Equal(found, WordSearch.Has(text, typed));

    [Fact]
    public void Every_word_of_a_search_must_be_there_and_nothing_typed_finds_all()
    {
        var words = WordSearch.Words("  pagina  color ");
        Assert.Equal(new[] { "pagina", "color" }, words);
        Assert.True(WordSearch.Has(words, "Color de cada página"));
        Assert.True(WordSearch.Has(words, "Página", null, "Colores"));
        Assert.False(WordSearch.Has(words, "Página"));
        Assert.True(WordSearch.Has(WordSearch.Words(null), "x"));
    }

    [Fact]
    public void What_a_render_is_doing_is_told_in_the_language()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        AppWords.Try("de");
        string At(string step, string unit, int done, int total, int seconds) => RenderProgressText.Text(step, unit, done, total, TimeSpan.FromSeconds(seconds));
        Assert.Equal("Videobild 1.240 von 5.400, 22 %, noch etwa 3 min", At("frames", "frames", 1240, 5400, 60).Replace('\u00A0', ' '));
        Assert.Equal("Stimme: 3 von 12 Szenen, 25 %, noch etwa 3 min", At("voice", "scenes", 3, 12, 60).Replace('\u00A0', ' '));
        Assert.StartsWith("Videobild 5.400 von 5.400, 100 %, wird abgeschlossen", At("frames", "frames", 5400, 5400, 90).Replace('\u00A0', ' '), StringComparison.Ordinal);
        Assert.StartsWith("Ton: 1 von 40 Minuten, 2 %, Restzeit wird berechnet", At("sound", "minutes", 1, 40, 1).Replace('\u00A0', ' '), StringComparison.Ordinal);
    }

    [Fact]
    public void Portuguese_of_Brazil_serves_all_who_speak_it()
    {
        foreach (var code in new[] { "pt-BR", "pt", "pt-PT" }) { AppWords.Try(code); Assert.Equal("pt-BR", AppWords.Language); }
        AppWords.Try("de-AT");
        Assert.Equal("de", AppWords.Language);
    }
}

[CollectionDefinition("Own languages", DisableParallelization = true)]
public sealed class OwnLanguages;
