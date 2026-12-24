using System.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What viewers keep beside a video: a cheat sheet, practice files, and a glossary for a playlist.</summary>
public sealed class HandoutsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class ToneNarrator : ClickTrail.Core.Video.INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) =>
            Task.FromResult<PcmAudio?>(new PcmAudio(22050, new short[22050]));
    }

    private const string Bill = "decimal bill = 400;\ndecimal tipPercent = 10;\ndecimal tip = bill * tipPercent / 100;\nConsole.WriteLine(bill + tip);";

    private static VideoComposition Lesson() => new()
    {
        Title = "Money in C#",
        Level = "Beginner",
        Goals = new GoalsCard { Items = new() { "Store money exactly", "Add a tip" } },
        Terms = new()
        {
            new KeyTerm { Term = "decimal", Meaning = "keeps every paisa exact" },
            new KeyTerm { Term = "tip", Meaning = "a share added on top" },
        },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Money in C#", Narration = "Let us work with money." },
            new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Chapter = "Store money",
                Code = "decimal price = 199.99m;", Narration = "A decimal keeps it exact." },
            // Built up: the first piece grows into the second, so only the second is on the sheet.
            new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = "decimal price = 199.99m;\nConsole.WriteLine($\"₹{price}\");" },
            new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Chapter = "Add a tip", Countdown = 4, Code = Bill,
                Gap = new CodeGap { Line = 3, Text = "tipPercent / 100" }, Narration = "Now the tip. Fill the gap." },
            new Scene { Kind = SceneKind.Code, Title = "Tip.cs", Language = "csharp", Bug = true,
                Before = "decimal tip = bill * tipPercent;", Code = "decimal tip = bill * tipPercent / 100;" },
            new Scene { Kind = SceneKind.Code, Title = "Total.cs", Language = "csharp", Wrong = "double total = 0.1 + 0.2;", Code = "decimal total = 0.1m + 0.2m;" },
            new Scene { Kind = SceneKind.Card, Title = "Which type keeps money exact?", Choices = new() { "double", "decimal" }, Answer = 2, AnswerNote = "it keeps every paisa" },
            new Scene { Kind = SceneKind.Card, Title = "Add a 5% service charge", Try = true, Seconds = 10, Points = { new CardPoint { Text = "Use decimal" } } },
            new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = "decimal bill = 400;\nConsole.WriteLine(bill * 1.05m);" },
            new Scene { Kind = SceneKind.Terminal, Title = "Terminal", Steps = { new SceneStep { Command = "dotnet run", Output = new() { "420.00" } } } },
        },
    };

    [Fact]
    public void A_cheat_sheet_has_the_goals_terms_code_commands_and_questions()
    {
        var sections = Handouts.CheatSheet(Lesson());
        Assert.Equal(new[] { "By the end you can", "What it covers", "Key terms", "Code", "Commands", "Questions and practice", "Common mistakes" }, sections.Select(s => s.Heading));
        Assert.Equal(new[] { "• Store money exactly", "• Add a tip" }, sections[0].Items.Select(i => i.Text));
        Assert.Equal(new[] { "1. Store money", "2. Add a tip" }, sections[1].Items.Select(i => i.Text));
        Assert.Equal(("decimal", "keeps every paisa exact"), (sections[2].Items[0].Label, sections[2].Items[0].Text));
        var code = sections[3].Items;
        // The piece that only grows into the next is left out; each is named with its chapter.
        Assert.DoesNotContain(code, i => i.Code == "decimal price = 199.99m;");
        Assert.Equal("Program.cs · Store money", code[0].Label);
        Assert.Equal("decimal price = 199.99m;\nConsole.WriteLine($\"₹{price}\");", code[0].Code);
        Assert.Contains(code, i => i.Label == "Program.cs · Add a tip" && i.Code == Bill);
        Assert.Contains(code, i => i.Label == "Total.cs · Add a tip: avoid this" && i.Code == "double total = 0.1 + 0.2;");
        Assert.Contains(code, i => i.Label == "Total.cs · Add a tip: do this" && i.Code == "decimal total = 0.1m + 0.2m;");
        Assert.Equal("> dotnet run", sections[4].Items.Single().Code);
        var question = sections[5].Items[0];
        Assert.Equal("Which type keeps money exact?", question.Label);
        Assert.Equal("A) double   B) decimal\nAnswer: B) decimal — it keeps every paisa", question.Text);
        Assert.Equal("Try it: Add a 5% service charge", sections[5].Items[1].Label);
        Assert.Equal("Cheat sheet · Beginner", Handouts.SheetLine(Lesson()));
    }

    [Fact]
    public void The_cheat_sheet_pdf_keeps_code_as_text_in_a_fixed_width_font()
    {
        var c = Lesson();
        using var plain = new MemoryStream();
        PdfDocumentWriter.WriteSheet(plain, c.Title!, Handouts.SheetLine(c), Handouts.CheatSheet(c));
        var text = Encoding.Latin1.GetString(plain.ToArray());
        Assert.StartsWith("%PDF-1.7", text);
        Assert.Contains("/BaseFont /Courier", text);
        Assert.Contains("/F4 ", text);
        Assert.DoesNotContain("/Type0", text);    // no fonts given: the standard ones, the rupee sign as "?"

        // With the system's fonts, the rupee sign in the code is embedded and prints.
        using var full = new MemoryStream();
        PdfDocumentWriter.WriteSheet(full, c.Title!, Handouts.SheetLine(c), Handouts.CheatSheet(c), new SystemPdfFonts());
        var embedded = Encoding.Latin1.GetString(full.ToArray());
        Assert.Contains("/Type0", embedded);
        Assert.Contains("/ToUnicode", embedded);
    }

    [Fact]
    public void Practice_files_give_a_start_and_a_solution_for_each_task()
    {
        var files = Handouts.Practice(Lesson()).ToDictionary(f => f.Path, f => f.Text);
        Assert.Equal(new[]
        {
            "README.txt",
            "01-fill-the-gap/start/Program.cs", "01-fill-the-gap/solution/Program.cs",
            "02-fix-the-bug/start/Tip.cs", "02-fix-the-bug/solution/Tip.cs",
            "03-add-a-5-service-charge/start/Program.cs", "03-add-a-5-service-charge/solution/Program.cs",
        }, files.Keys);
        Assert.Equal("decimal bill = 400;\ndecimal tipPercent = 10;\ndecimal tip = bill * /* ? */;\nConsole.WriteLine(bill + tip);\n", files["01-fill-the-gap/start/Program.cs"]);
        Assert.Equal(Bill + "\n", files["01-fill-the-gap/solution/Program.cs"]);
        Assert.Equal("decimal tip = bill * tipPercent;\n", files["02-fix-the-bug/start/Tip.cs"]);
        // A task starts from the code last seen in the same file, and its answer is the code shown after it.
        Assert.Equal(Bill + "\n", files["03-add-a-5-service-charge/start/Program.cs"]);
        Assert.Equal("decimal bill = 400;\nConsole.WriteLine(bill * 1.05m);\n", files["03-add-a-5-service-charge/solution/Program.cs"]);
        var readme = files["README.txt"];
        Assert.Contains("1. 01-fill-the-gap\n   Fill the gap on line 3.", readme);
        Assert.Contains("3. 03-add-a-5-service-charge\n   Add a 5% service charge\n      • Use decimal", readme);
        Assert.Contains("1. Which type keeps money exact?\n   A) double\n   B) decimal", readme);
        Assert.EndsWith("Answers\n\n1. B) decimal — it keeps every paisa\n", readme);
        // Nothing to practise: no files at all.
        Assert.Empty(Handouts.Practice(new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "Hi" } } }));
    }

    [Fact]
    public void A_playlist_glossary_names_the_video_and_time_each_term_is_explained()
    {
        var one = new VideoComposition
        {
            Title = "Money",
            Terms = new() { new KeyTerm { Term = "decimal", Meaning = "exact | for money" } },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Narration = "First some words here. Then we meet decimal." } },
        };
        var two = new VideoComposition
        {
            Title = "Loops",
            Terms = new() { new KeyTerm { Term = "loop", Meaning = "runs again" }, new KeyTerm { Term = "Decimal", Meaning = "again" } },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "B", Narration = "A loop runs again. A decimal too." } },
        };
        var entries = Handouts.Glossary(new[] { one, two });
        Assert.Equal(new[] { "decimal", "loop" }, entries.Select(e => e.Term));
        var d = entries[0];
        Assert.Equal((1, "Money"), (d.Video, d.VideoTitle));
        Assert.NotNull(d.At);
        Assert.True(d.At > 1, "said after the first words");
        Assert.Equal(new[] { "Loops" }, d.AlsoIn);
        Assert.Equal("1. Money, 0:0" + (int)d.At!.Value + " (also in Loops)", Handouts.Where(d));
        var md = Handouts.GlossaryMarkdown("C# basics", entries);
        Assert.StartsWith("# C# basics: glossary\n\n| Term | What it means | Explained in |\n|---|---|---|\n", md);
        Assert.Contains("| decimal | exact \\| for money | 1. Money, 0:0", md);
        Assert.Contains("| loop | runs again | 2. Loops, 0:00 |", md);
    }

    [Fact]
    public async Task A_render_writes_the_cheat_sheet_and_practice_files_beside_the_video()
    {
        var c = Lesson();
        c.Canvas.Resolution = "VGA";
        c.Canvas.Fps = 15;
        c.CheatSheet = true;
        c.Practice = true;
        foreach (var s in c.Scenes) { s.Narration = null; s.Seconds = 0.6; s.Countdown = null; }
        c.Scenes[7].Seconds = 1;
        var output = Path.Combine(_dir.Path, "Money.mp4");
        var result = await new VideoStudio(new VideoWriter(new ToneNarrator())).RenderVideoAsync(c, output, overwrite: false);
        Assert.True(File.Exists(output));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(_dir.Path, "Money.cheatsheet.pdf")), 0, 4));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Money.practice", "README.txt")));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Money.practice", "02-fix-the-bug", "solution", "Tip.cs")));
        // A second render without leave to replace finds them already there.
        var sides = RecordingExporter.SideFiles(Path.Combine(_dir.Path, "Money"), c, mp4: true);
        Assert.Contains(Path.Combine(_dir.Path, "Money.cheatsheet.pdf"), sides);
        Assert.Contains(Path.Combine(_dir.Path, "Money.practice", "01-fill-the-gap", "start", "Program.cs"), sides);
        _ = result;
    }
}
