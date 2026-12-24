using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>How a video's text will read, checked on drawn frames before rendering.</summary>
public sealed class LookCheckTests
{
    private readonly ITestOutputHelper _output;
    public LookCheckTests(ITestOutputHelper output) => _output = output;

    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Look",
        Canvas = { Resolution = "Full HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes = scenes.ToList(),
    };

    private List<LookCheck.Problem> Check(VideoComposition c)
    {
        var found = Sta(() =>
        {
            var t = new CompositionTimeline(c, c.Scenes.Select((_, i) => i).ToDictionary(i => i, _ => 4.0));
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return LookCheck.Find(t, r);
        });
        foreach (var p in found) _output.WriteLine($"{p.Scene + 1} {p.Time:0.0} {p.Kind}: {p.Text}");
        return found;
    }

    private static Scene Code(string code, string title = "Program.cs") =>
        new() { Kind = SceneKind.Code, Title = title, Language = "csharp", Code = code, Seconds = 4 };

    private const string Bill = "decimal bill = 400;\ndecimal tip = bill * 10 / 100;\nConsole.WriteLine(bill + tip);";

    [Fact]
    public void A_clean_lesson_has_nothing_to_change()
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Tips and totals", Subtitle = "Lesson 3", Seconds = 3 },
            Code(Bill),
            new Scene { Kind = SceneKind.Terminal, Title = "Terminal", Seconds = 4, Steps = { new SceneStep { Command = "dotnet run", Output = new() { "440" } } } });
        c.Terms = new() { new KeyTerm { Term = "decimal", Meaning = "a number type for money" } };
        c.Scenes[1].Narration = "A decimal keeps money exact.";
        var corner = Code(Bill);
        corner.Title = "Quiz.cs";
        corner.Overlays.Add(new Overlay { Type = OverlayType.Countdown, Seconds = 3, Place = TextPlace.TopRight, Text = "What does it print?" });
        corner.Seconds = 5;
        c.Scenes.Add(corner);
        Assert.Empty(Check(c));
    }

    [Fact]
    public void Marked_code_lines_read_for_everyone()
    {
        // Keywords, comments, numbers, strings and line numbers on a highlighted line, on a line marked beside the
        // memory, and on terminal lines in focus: each one 4.5 : 1 or better against the tint it sits on.
        // Long enough that the text is drawn at an everyday size (large text needs only 3 : 1).
        var code = Code("using System;\n\nclass Program\n{\n    // the total of 1 to 10\n    static int Total(int last)\n    {\n        int total = 0; // starts at zero\n        for (int i = 1; i <= last; i++) total += i;\n        return total;\n    }\n\n    static void Main() => Console.WriteLine($\"{Total(10)} in all\");\n"
            + string.Concat(Enumerable.Range(1, 12).Select(i => $"    static int Twice{i}(int x) => x * 2; // doubles\n")) + "}");
        code.HighlightLines = new() { 5, 6, 8, 9, 10, 13, 20 };
        var memoryCode = "int a = 1; // a number\nvar p = new Person(\"Ann\");\nobject o = p;\n" + string.Concat(Enumerable.Range(1, 14).Select(i => $"int b{i} = a * {i}; // more\n"));
        var memory = new Scene
        {
            Kind = SceneKind.Memory, Title = "Memory", Language = "csharp", Seconds = 4,
            Code = memoryCode,
            Steps =
            {
                new SceneStep { CodeLine = 1, Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "a", Type = "int", Value = "1" } } } } },
                new SceneStep
                {
                    CodeLine = 2,
                    Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "a", Type = "int", Value = "1" }, new MemoryCell { Name = "p", Type = "Person", Ref = "p1" } } } },
                    Heap = new() { new HeapObject { Id = "p1", Type = "Person", Fields = { new MemoryCell { Name = "Age", Type = "int", Value = "30" } } } },
                },
            },
        };
        var terminal = new Scene
        {
            Kind = SceneKind.Terminal, Title = "Terminal", Seconds = 4,
            Steps = { new SceneStep { Command = "dotnet run", Output = Enumerable.Range(1, 24).Select(i => $"line {i}: 55 in all").ToList() } },
        };
        terminal.Focus.Add(new LineFocus { Step = 1, Lines = "20-21" });
        var found = Check(Video(code, memory, terminal));
        Assert.DoesNotContain(found, p => p.Kind == "contrast");
    }

    [Fact]
    public void Text_too_small_for_a_phone_is_named_with_its_size()
    {
        var found = Check(Video(Code(string.Join("\n", Enumerable.Range(1, 70).Select(i => $"int value{i} = {i} * 2;")))));
        var tiny = Assert.Single(found, p => p.Kind == "small" && p.Text.Contains("cannot be read on a phone"));
        Assert.Matches("^\"int value\\d+ = \\d+ \\* 2;\" is 1[0-5] pixels high", tiny.Text);
        Assert.Contains(found, p => p.Kind == "small" && p.Text.StartsWith("Most of the text is 1", StringComparison.Ordinal));
    }

    [Fact]
    public void One_long_line_that_makes_the_code_small_is_found_with_where_to_break_it()
    {
        var found = Check(Video(Code("var total = Prices.Where(p => p.InStock && p.Category == \"Books\").Select(p => p.Amount * (1 + taxRate)).Sum();\nConsole.WriteLine(total);")));
        var line = Assert.Single(found, p => p.Kind == "long line");
        Assert.Matches("^Line 1 has 110 characters, so the code is \\d+ pixels high; broken in two after \".\" near its middle, it could be \\d+\\.$", line.Text);
        // Broken, the code is drawn much larger.
        Assert.Contains(found, p => p.Kind == "long line" && int.Parse(line.Text[(line.Text.LastIndexOf(' ') + 1)..^1]) > 36);
        Assert.DoesNotContain(Check(Video(Code(Bill))), p => p.Kind == "long line");
    }

    [Fact]
    public void A_countdown_over_the_code_is_said_to_cover_it()
    {
        var quiz = Code(Bill);
        quiz.Overlays.Add(new Overlay { Type = OverlayType.Countdown, Seconds = 3, Place = TextPlace.Center, Text = "What does it print?" });
        quiz.Seconds = 5;
        var found = Check(Video(quiz));
        Assert.Contains(found, p => p.Kind == "covered" && p.Text == "\"decimal bill = 400;\" is covered by a countdown drawn over it.");
        Assert.All(found.Where(p => p.Kind == "covered"), p => Assert.InRange(p.Time, 5.0, 9.0));
    }

    [Fact]
    public void Faint_text_is_found()
    {
        var (found, texts) = Sta(() =>
        {
            const int w = 1920, h = 1080;
            var group = new System.Windows.Media.DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brush("#1E293B"), null, new System.Windows.Rect(0, 0, w, h));
                Words(dc, "Faint words on the dark", "#334155", 40, 200);
                Words(dc, "Clear words on the dark", "#F8FAFC", 40, 320);
                Words(dc, "Words under a label", "#F8FAFC", 40, 440);
                dc.DrawRectangle(Brush("#F59E0B"), null, new System.Windows.Rect(150, 430, 300, 70));
                Words(dc, "Label", "#0F172A", 30, 445, x: 170);
                Words(dc, "Tiny words", "#F8FAFC", 11, 600);
            }
            var visual = new System.Windows.Media.DrawingVisual();
            using (var v = visual.RenderOpen()) v.DrawDrawing(group);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            return LookCheck.Read(group, pixels, w, h);
        });
        foreach (var f in found) _output.WriteLine(f.Kind + ": " + f.Words);
        var faint = Assert.Single(found, f => f.Kind == "contrast");
        Assert.Equal("Faint words on the dark", faint.Text);
        Assert.Matches("has a contrast of 1\\.[0-9] : 1 with what is behind it \\(at least 3\\.0 : 1", faint.Words);
        var covered = Assert.Single(found, f => f.Kind == "covered");
        Assert.Equal("\"Words under a label\" is covered by the label \"Label\" drawn over it.", covered.Words);
        Assert.Contains(texts, t => t.Text == "Tiny words" && t.Em is > 10 and < 12);
    }

    [Fact]
    public void Turned_words_are_covered_only_where_a_shape_lies_over_their_letters()
    {
        // Words turned on a slant, with a slanted band beside them: their boxes overlap a lot, the band and the letters
        // do not. Then the same band over the letters.
        List<(string Kind, string Text, string Words)> Found(double bandY) => Sta(() =>
        {
            const int w = 1280, h = 720;
            var group = new System.Windows.Media.DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brush("#F8FAFC"), null, new System.Windows.Rect(0, 0, w, h));
                dc.PushTransform(new System.Windows.Media.RotateTransform(-35, 400, 400));
                Words(dc, "Turned words here", "#0F172A", 40, 380, x: 300);
                dc.DrawRectangle(Brush("#E0605E"), null, new System.Windows.Rect(300, bandY, 340, 34));
                dc.Pop();
            }
            var visual = new System.Windows.Media.DrawingVisual();
            using (var v = visual.RenderOpen()) v.DrawDrawing(group);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            return LookCheck.Read(group, pixels, w, h).Found;
        });
        Assert.DoesNotContain(Found(bandY: 450), f => f.Kind == "covered");
        Assert.Contains(Found(bandY: 388), f => f.Kind == "covered" && f.Text == "Turned words here");
    }

    [Fact]
    public void A_word_on_its_own_coloured_pill_is_judged_on_the_pill()
    {
        // A dark word on a light pill inside a dark box: what sits right behind its letters is the pill, not the box
        // round it. The same dark word with no pill under it cannot be read, and is still found.
        var (found, _) = Sta(() =>
        {
            const int w = 1920, h = 1080;
            var group = new System.Windows.Media.DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brush("#1E293B"), null, new System.Windows.Rect(0, 0, w, h));
                dc.DrawRoundedRectangle(Brush("#C8101318"), null, new System.Windows.Rect(150, 180, 900, 220), 14, 14);
                // As tight as a caption's pill: 6 pixels each side of the word.
                var word = new System.Windows.Media.FormattedText("Profile,", System.Globalization.CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), 42, Brush("#0B0D12"), 1.0);
                dc.DrawRoundedRectangle(Brush("#A99BFF"), null, new System.Windows.Rect(194, 202 + word.Height * 0.06, word.Width + 12, word.Height * 0.92), 10, 10);
                Words(dc, "Profile,", "#0B0D12", 42, 202);
                Words(dc, "Hidden", "#0B0D12", 42, 300);
            }
            var visual = new System.Windows.Media.DrawingVisual();
            using (var v = visual.RenderOpen()) v.DrawDrawing(group);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            return LookCheck.Read(group, pixels, w, h);
        });
        foreach (var f in found) _output.WriteLine(f.Kind + ": " + f.Words);
        var faint = Assert.Single(found, f => f.Kind == "contrast");
        Assert.Equal("Hidden", faint.Text);
    }

    [Theory]
    [InlineData(CaptionPreset.Box)]
    [InlineData(CaptionPreset.Highlight)]
    public void Captions_lit_a_word_at_a_time_read_on_what_is_behind_each_word(CaptionPreset preset)
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Answer it once", Seconds = 4,
            Narration = "Press record, do the task, then press stop and share the guide." });
        c.Brand = new BrandLayer { Accent = "#7C6CFF" };
        c.Canvas.Captions = true;
        c.Canvas.CaptionWords = true;
        c.Canvas.CaptionLook = new CaptionLook { Preset = preset };
        Assert.DoesNotContain(Check(c), p => p.Kind == "contrast");
    }

    private static System.Windows.Media.SolidColorBrush Brush(string hex) =>
        new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));

    private static void Words(System.Windows.Media.DrawingContext dc, string text, string hex, double size, double y, double x = 200) =>
        dc.DrawText(new System.Windows.Media.FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface("Segoe UI"), size, Brush(hex), 1.0), new System.Windows.Point(x, y));


    [Fact]
    public void A_game_score_sits_under_the_chapter_sign()
    {
        var map = Enumerable.Range(0, 8).Select(_ => new string(' ', 40)).Append(new string('#', 40)).Append(new string('#', 40)).ToList();
        map[6] = "        o o o".PadRight(40);
        var game = new Game
        {
            Map = map, Key = new() { ["o"] = "gem" }, Score = true,
            Sprites = { ["hero"] = new GameSprite { Sheet = "sample:runner", At = new() { 2, 7 } }, ["gem"] = new GameSprite { Sheet = "sample:gem" } },
            Steps = { new GameStep { Do = "walk", To = 14 } },
        };
        var c = Video(new Scene { Kind = SceneKind.Game, Title = "A little run", Seconds = 4, Chapter = "Games and characters", Game = game });
        c.Canvas.Signpost = true;
        Assert.DoesNotContain(Check(c), p => p.Kind == "covered" && p.Text.Contains("Score"));
    }

    [Fact]
    public void An_end_screen_subtitle_in_a_dark_accent_still_reads()
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Layout = CardLayout.EndScreen, Role = "outro", Seconds = 4,
            Title = "Make your own", Subtitle = "Write one file. The rest is drawn for you." });
        c.Brand = new BrandLayer { Accent = "#7C6CFF" };
        Assert.DoesNotContain(Check(c), p => p.Kind == "contrast" && p.Text.Contains("Write one file"));
    }

    [Fact]
    public void Nothing_should_be_where_a_site_puts_its_links_over_the_end_screen()
    {
        Scene End(double? x = null, double? y = null) => new()
        {
            Kind = SceneKind.Card, Layout = CardLayout.EndScreen, Role = "outro", Seconds = 8, Title = "Thanks for watching", Subtitle = "Next: queues",
            Elements = x is null ? null : new() { new Element { Type = ElementType.Text, Text = "Tell me what to make next", X = x.Value, Y = y!.Value, Enter = new Entrance { Kind = "none" } } },
        };
        Assert.DoesNotContain(Check(Video(End())), p => p.Kind == "end screen");
        var found = Check(Video(End(0.2, 0.58)));
        Assert.Contains(found, p => p.Kind == "end screen" && p.Text.Contains("Tell me what to make next") && p.Text.Contains("puts its links"));
        // The same words above the links are fine, and so are they on another card.
        Assert.DoesNotContain(Check(Video(End(0.5, 0.93))), p => p.Kind == "end screen");
        var other = End(0.2, 0.58);
        other.Layout = null;
        Assert.DoesNotContain(Check(Video(other)), p => p.Kind == "end screen");
    }

    [Fact]
    public void A_subtitle_in_the_accent_colour_stays_readable_on_a_light_background()
    {
        var light = Video(new Scene { Kind = SceneKind.Card, Title = "Saving your work", Subtitle = "A first lesson", Seconds = 4 });
        light.Canvas.Background = "#F1F5F9";
        light.Canvas.Background2 = null;
        Assert.Empty(Check(light));
        Assert.Equal(1.0, LookCheck.Contrast(System.Windows.Media.Colors.White, System.Windows.Media.Colors.White), 6);
        Assert.Equal(21.0, LookCheck.Contrast(System.Windows.Media.Colors.White, System.Windows.Media.Colors.Black), 3);
    }

    [Fact]
    public void The_system_spelling_checker_finds_slips_in_the_words_but_not_names_from_the_code()
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Your frist program", Seconds = 3, Narration = "We recieve the bill and add the the tip." },
            Code("decimal tipPercent = 10;\nConsole.WriteLine(tipPercent);", "TipCalculator.cs"));
        c.Scenes[1].Narration = "The tipPercent value goes to Console dot WriteLine. Run it with dotnet.";
        c.Scenes[1].Steps.Clear();
        c.Scenes.Add(new Scene { Kind = SceneKind.Terminal, Title = "Terminal", Seconds = 3, Steps = { new SceneStep { Command = "dotnet run" } } });
        // Made and used on one thread, as a check does.
        var notes = Sta(() => SystemSpelling.For("en-IN") is { } check ? ContentChecks.Misspellings(c, check) : null);
        if (notes is null) return;   // no spelling checker for English on this computer
        foreach (var n in notes) _output.WriteLine(n.Text);
        Assert.Contains(notes, n => n.Text == "\"frist\" (scene 1): did you mean \"first\"?");
        Assert.Contains(notes, n => n.Text.StartsWith("\"recieve\" (scene 1): did you mean \"receive\"", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.Text == "\"the the\" (scene 1): a word is written twice.");
        Assert.DoesNotContain(notes, n => n.Text.Contains("tipPercent", StringComparison.Ordinal) || n.Text.Contains("dotnet", StringComparison.Ordinal)
                                        || n.Text.Contains("WriteLine", StringComparison.Ordinal));
        Assert.Equal(3, notes.Count);
    }

    [Fact]
    public void Commands_links_plurals_of_code_names_and_words_said_twice_on_purpose_are_not_slips()
    {
        var c = Video(new Scene
        {
            Kind = SceneKind.Card, Title = "Roots and leaks", Seconds = 3,
            Description = "Every lesson, by ID: https://example.com/tree/main/HEAP/HEAP-080",
            Narration = "Two ints and a struct's fields. The command D D shows memory. b plus plus adds one. Run !gcroot and !dumpheap -stat.",
        }, Code("struct Point { int X; int Y; }", "Point.cs"));
        var notes = Sta(() => SystemSpelling.For("en-IN") is { } check ? ContentChecks.Misspellings(c, check) : null);
        if (notes is null) return;   // no spelling checker for English on this computer
        foreach (var n in notes) _output.WriteLine(n.Text);
        Assert.Empty(notes);
        Assert.Empty(ContentChecks.Spellings(c));   // HEAP in the link is not another way of writing "heap"
    }
}