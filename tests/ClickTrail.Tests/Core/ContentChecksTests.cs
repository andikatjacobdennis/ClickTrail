using ClickTrail.Core.Privacy;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Checks of what a video says and shows, made before anything is drawn.</summary>
public sealed class ContentChecksTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    public ContentChecksTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Checks",
        Canvas = { Resolution = "Full HD", Fps = 15, Captions = false },
        Scenes = scenes.ToList(),
    };

    private static Scene Code(string code) => new() { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = code, Seconds = 4 };

    [Fact]
    public void Private_details_in_code_and_consoles_are_found_and_masked()
    {
        var c = Video(
            Code("var to = \"priya.sharma@gmail.com\";\nvar key = \"sk-live-4fG7hJ2kL9mN3pQ8rS5tV1wX\";"),
            new Scene
            {
                Kind = SceneKind.Terminal, Title = "Terminal", Seconds = 4,
                Steps = { new SceneStep { Command = "cd C:\\Users\\priya\\source\\Tips", Output = new() { "Pinging 203.0.114.7" } } },
            });
        var found = ContentChecks.PrivateDetails(c, new CompositionTimeline(c));
        foreach (var n in found) _output.WriteLine(n.Text);
        Assert.Equal(4, found.Count);
        Assert.Contains(found, n => n.Scene == 0 && n.Text.StartsWith("Scene 1, code: an e-mail address (priya.…) is shown.", StringComparison.Ordinal));
        Assert.Contains(found, n => n.Scene == 0 && n.Text.StartsWith("Scene 1, code: an API key or secret (sk-liv…) is shown.", StringComparison.Ordinal));
        Assert.Contains(found, n => n.Scene == 1 && n.Text == "Scene 2, command: a home folder (C:\\Users\\p…) shows a person's user name. Use a neutral one, such as \"you\".");
        Assert.Contains(found, n => n.Scene == 1 && n.Text.StartsWith("Scene 2, output: an IP address", StringComparison.Ordinal));
        // The whole value is never repeated in the report.
        Assert.DoesNotContain(found, n => n.Text.Contains("sharma@", StringComparison.Ordinal) || n.Text.Contains("4fG7hJ2k", StringComparison.Ordinal));
    }

    [Fact]
    public void What_lessons_show_on_purpose_is_left_alone()
    {
        var c = Video(Code(
            "var to = \"name@example.com\";\n" +
            "var connection = \"Server=localhost;Password=your-password\";\n" +
            "var card = \"4242 4242 4242 4242\";\n" +
            "var home = @\"C:\\Users\\you\\source\";\n" +
            "var dns = \"8.8.8.8\"; var router = \"192.168.1.1\"; var test = \"192.0.2.10\";\n" +
            "var id = Guid.Empty; // 00000000-0000-0000-0000-000000000000\n" +
            "var total = 1250.75m; var phone = \"98450 12345\";"));
        c.Scenes[0].Narration = "Send it to name@example.com, then check /home/user/notes.";
        Assert.Empty(ContentChecks.PrivateDetails(c));
    }

    [Fact]
    public void A_real_card_number_and_a_spoken_address_are_found()
    {
        // A number that passes the card check but is not one of the numbers published for testing.
        const string card = "4539 1488 0343 6467";
        Assert.True(SensitiveText.Luhn(card.Replace(" ", "")));
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Paying", Seconds = 3, Narration = "Write to ravi.k@outlook.in with your card " + card + "." });
        var found = ContentChecks.PrivateDetails(c);
        foreach (var n in found) _output.WriteLine(n.Text);
        Assert.Equal(2, found.Count);
        Assert.All(found, n => Assert.Contains(" is said.", n.Text));
        Assert.Contains(found, n => n.Text.Contains("a card number (4539 1…) is said. Use a test number, or blur it.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_slow_silent_opening_is_found()
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Tips and totals", Seconds = 7 },
            new Scene { Kind = SceneKind.Card, Title = "The bill", Seconds = 6, Narration = "First, the bill." });
        var notes = ContentChecks.Opening(new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2 }));
        Assert.Equal(2, notes.Count);
        Assert.StartsWith("The first words come at 7.", notes[0].Text);
        Assert.StartsWith("Nothing new shows until 7.", notes[1].Text);

        // Speaking on the opening card, and a point appearing early, is a good start.
        c.Scenes[0].Narration = "Let us work out a tip.";
        c.Scenes[0].Points.Add(new CardPoint { Text = "A bill of 400", Start = 2 });
        var good = ContentChecks.Opening(new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2, [1] = 2 }));
        Assert.Empty(good);
    }

    [Fact]
    public void A_word_written_two_ways_is_found_but_sentence_starts_and_code_are_not()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Card, Title = "Reading UTF-8 text", Seconds = 3, Narration = "Email is how the file arrives. Open the email first." },
            Code("var text = File.ReadAllText(path, Encoding.UTF8);"),
            new Scene { Kind = SceneKind.Card, Title = "Encodings", Seconds = 3, Narration = "UTF8 keeps every letter. Javascript reads it too." });
        c.Scenes[1].Narration = "JavaScript and C# both read UTF-8.";
        var notes = ContentChecks.Spellings(c);
        Assert.Equal(2, notes.Count);
        Assert.Contains(notes, n => n.Text == "\"UTF-8\" (scene 1, scene 2) is also written \"UTF8\" (scene 3): choose one way.");
        Assert.Contains(notes, n => n.Text.StartsWith("\"JavaScript\" (scene 2) is also written \"Javascript\" (scene 3)", StringComparison.Ordinal)
                                   || n.Text.StartsWith("\"Javascript\" (scene 3) is also written \"JavaScript\" (scene 2)", StringComparison.Ordinal));
    }

    [Fact]
    public void Words_in_capitals_for_weight_and_memory_hooks_are_not_second_spellings()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Card, Title = "Type and kind", Seconds = 3, Narration = "The type of a thing and its kind are not the same. Each kind has a place." },
            new Scene { Kind = SceneKind.Card, Title = "Where it lives", Seconds = 3, Narration = "A value kind lives inline. A reference kind lives on the heap." },
            new Scene { Kind = SceneKind.Card, Title = "TYPE decides WHAT, KIND decides WHERE", Seconds = 3, Narration = "Remember it." },
            new Scene { Kind = SceneKind.Card, Title = "B.O.X.: Becomes an Object, eXtra bytes", Seconds = 3, Narration = "Boxing costs extra bytes." });
        Assert.Empty(ContentChecks.Spellings(c));

        // A short word in capitals that is mostly written so is a name: another way of it still counts.
        var names = Video(
            new Scene { Kind = SceneKind.Card, Title = "Reading JSON", Seconds = 3, Narration = "JSON is plain text." },
            new Scene { Kind = SceneKind.Card, Title = "Writing JSON", Seconds = 3, Narration = "Save the json file." });
        Assert.Contains(ContentChecks.Spellings(names), n => n.Text.StartsWith("\"JSON\" (scene 1, scene 2) is also written \"json\" (scene 2)", StringComparison.Ordinal));

        // A capital further into a word is a second spelling, not a memory hook.
        var camel = Video(
            new Scene { Kind = SceneKind.Card, Title = "The database", Seconds = 3, Narration = "Open the database." },
            new Scene { Kind = SceneKind.Card, Title = "Saving", Seconds = 3, Narration = "Save it in the dataBase." });
        Assert.Single(ContentChecks.Spellings(camel));
    }

    [Theory]
    [InlineData("csharp", "if (bill > 0)\n{\n    Console.WriteLine(\"Bill: {bill}\");\n", 2, "a \"{\" is never closed: a \"}\" is missing.")]
    [InlineData("csharp", "var total = (bill + tip;\nConsole.WriteLine(total);", 1, "a \"(\" is never closed: a \")\" is missing.")]
    [InlineData("csharp", "Console.WriteLine(\"Total);\nvar x = 1;", 1, "a string is never closed: a quote is missing.")]
    [InlineData("csharp", "var list = new[] { 1, 2 ];", 1, "a \"]\" closes the \"{\" opened on line 1: a \"}\" is missing.")]
    [InlineData("csharp", "/* a note\nvar x = 1;", 1, "a comment that starts with /* never ends (*/).")]
    [InlineData("python", "def total(bill):\n    return (bill * 1.1\n", 2, "a \"(\" is never closed: a \")\" is missing.")]
    [InlineData("javascript", "const t = `line one\nline two`;\nconsole.log(t));", 3, "a \")\" closes a \"(\" that was never opened.")]
    public void Brackets_and_quotes_that_do_not_pair_up_are_found_with_the_line(string language, string code, int line, string text)
    {
        var c = Video(new Scene { Kind = SceneKind.Code, Title = "Program", Language = language, Code = code, Seconds = 4 });
        var note = Assert.Single(ContentChecks.Brackets(c));
        Assert.Equal($"Scene 1, code, line {line}: {text}", note.Text);
    }

    [Theory]
    [InlineData("csharp", "var path = @\"C:\\work\\(\";\nvar quote = '\"';\nvar brace = '{'; // a { in a comment\nvar s = $\"{bill:0.00} ({tip})\";\nvar raw = \"\"\"\n  he said \"hi\" (\n  \"\"\";")]
    [InlineData("python", "'''A note with ( in it\n'''\nprint('it''s (fine)')  # a ( in a comment")]
    [InlineData("csharp", "decimal bill = 400;\ndecimal tip = bill * 10 / 100;\nConsole.WriteLine($\"Total: {bill + tip}\");")]
    [InlineData("text", "an open ( that is fine in plain text")]
    public void Well_formed_code_and_other_languages_pass(string language, string code)
    {
        var c = Video(new Scene { Kind = SceneKind.Code, Title = "Program", Language = language, Code = code, Seconds = 4 });
        Assert.Empty(ContentChecks.Brackets(c));
    }

    [Fact]
    public void Marks_in_red_and_green_are_found_and_orange_and_blue_pass()
    {
        var step = new Scene { Kind = SceneKind.Image, Title = "Two buttons", Seconds = 4 };
        step.Overlays.Add(new Overlay { Type = OverlayType.Box, Color = "#DC2626", X = 10, Y = 10, Width = 100, Height = 40 });
        step.Overlays.Add(new Overlay { Type = OverlayType.Box, Color = "#16A34A", X = 10, Y = 80, Width = 100, Height = 40 });
        var safe = new Scene { Kind = SceneKind.Image, Title = "Two buttons", Seconds = 4 };
        safe.Overlays.Add(new Overlay { Type = OverlayType.Box, Color = "#F97316", X = 10, Y = 10, Width = 100, Height = 40 });
        safe.Overlays.Add(new Overlay { Type = OverlayType.Arrow, Color = "#2563EB", X = 10, Y = 80, ToX = 100, ToY = 90 });
        safe.Overlays.Add(new Overlay { Type = OverlayType.Highlight, Color = "#F97316", X = 10, Y = 140, Width = 100, Height = 40 });
        var notes = ContentChecks.ColourBlind(Video(step, safe));
        var note = Assert.Single(notes);
        Assert.Equal(0, note.Scene);
        Assert.Equal("Scene 1: marks in #DC2626 and #16A34A look alike to people who cannot tell red from green (the most common kind). " +
                     "Add words or shapes, or use colours that also differ in lightness (orange and blue).", note.Text);
        Assert.True(ContentChecks.DeltaE((1, 0, 0), (0, 0, 1)) > 100);
    }

    [Fact]
    public void A_moment_when_too_much_moves_at_once_is_found()
    {
        var busy = Code("decimal bill = 400;\ndecimal tip = bill * 10 / 100;");
        busy.Reveal = true;
        busy.TypingSeconds = 3;
        busy.Seconds = 6;
        busy.Narration = "A decimal keeps money exact.";
        busy.Zooms.Add(new Zoom { Start = 0.5, End = 4 });
        busy.Overlays.Add(new Overlay { Type = OverlayType.Text, Text = "Money", Start = 0.6 });
        busy.Overlays.Add(new Overlay { Type = OverlayType.Arrow, Start = 0.7, X = 10, Y = 10, ToX = 50, ToY = 50 });
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Start", Seconds = 3 }, busy);
        c.Terms = new() { new KeyTerm { Term = "decimal", Meaning = "a number type for money" } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2 });
        var note = Assert.Single(ContentChecks.Busy(t));
        Assert.Equal(1, note.Scene);
        Assert.Matches("^At 0:0\\d\\.\\d \\(scene 2\\), [4-6] things move at once: .*a zoom.*\\. Let one finish before the next starts\\.$", note.Text);
        Assert.Contains("the code being typed", note.Text);

        // The same scene with the zoom and the label later is calm enough.
        busy.Zooms[0].Start = 4.5;
        busy.Zooms[0].End = null;
        busy.Overlays[0].Start = 4;
        Assert.Empty(ContentChecks.Busy(new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2 })));
    }
}