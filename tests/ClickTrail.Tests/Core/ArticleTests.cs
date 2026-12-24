using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Formulas and pictures in words, the article and the slides made from a video.</summary>
public class ArticleTests
{
    // ------------------------------------------------------------------------------------------------ formulas

    [Theory]
    [InlineData("a^2 + b^2 = c^2", "a squared plus b squared equals c squared", "a² + b² = c²")]
    [InlineData(@"\frac{1}{2}", "one half", "1/2")]
    [InlineData(@"\frac{3}{4}", "three quarters", "3/4")]
    [InlineData(@"\sqrt{x + 1}", "the square root of x plus 1", "√(x + 1)")]
    [InlineData("x_1", "x sub 1", "x₁")]
    [InlineData("O(n^2)", "O of n squared", "O(n²)")]
    [InlineData("O(n \\log n)", "O of n log n", "O(n log n)")]
    [InlineData("f(x + 1)", "f of the quantity x plus 1", "f(x + 1)")]
    [InlineData("\\sin x", "sine of x", "sin x")]
    [InlineData("2^{n+1}", "2 to the power n plus 1", "2ⁿ⁺¹")]
    [InlineData(@"a \le b", "a is less than or equal to b", "a ≤ b")]
    [InlineData(@"\sum_{i=1}^{n} i", "the sum from i equals 1 to n of i", null)]
    public void A_formula_is_said_in_words_and_shown_on_one_line(string tex, string said, string? shown)
    {
        Assert.Equal(said, SpokenMath.Say(tex));
        if (shown is not null) Assert.Equal(shown, SpokenMath.Shown(tex));
    }

    [Theory]
    [InlineData("a² + b²", "a squared plus b squared")]
    [InlineData("√(x + 1)", "the square root of x plus 1")]
    [InlineData("1/2", "one half")]
    [InlineData("a ≤ b", "a is less than or equal to b")]
    [InlineData("2 × π × r", "2 times pi times r")]
    public void A_formula_in_a_caption_is_said_the_same(string shown, string said) => Assert.Equal(said, SpokenMath.SayShown(shown));

    [Fact]
    public void A_narration_may_hold_formulas_between_dollar_signs()
    {
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "narration": "So $a^2 + b^2$ is $c^2$, for $5 or $10.", "seconds": 5 } ] }""");
        Assert.Equal("So `a² + b²` is `c²`, for $5 or $10.", c.Scenes[0].Narration);
        Assert.Equal("So a² + b² is c², for $5 or $10.", VoiceMarks.Words(c.Scenes[0].Narration));
        Assert.Contains("a squared plus b squared", SpokenCode.Say("a² + b²"));
        var wrong = VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "narration": "Here $\\begin{matrix} a & b \\\\ c = d \\end{matrix}$ is.", "seconds": 5 } ] }""");
        Assert.Contains(wrong.Validate(), p => p.Contains("needs more than one line"));
    }

    // ------------------------------------------------------------------------------------------------ pictures in words

    private static Scene One(string json) => VideoComposition.FromJson("{ \"scenes\": [ " + json + " ] }").Scenes[0];

    [Fact]
    public void A_drawing_is_described_from_what_it_holds()
    {
        Assert.Equal("A diagram about Shapes with Shape, Circle and Square. Circle is a kind of Shape; Square is a kind of Shape.", SceneWords.For(One("""
            { "kind": "diagram", "title": "Shapes", "seconds": 5, "nodes": [ { "id": "s", "title": "Shape" }, { "id": "c", "title": "Circle" }, { "id": "q", "title": "Square" } ], "edges": [ { "from": "c", "to": "s", "style": "inherits" }, { "from": "q", "to": "s", "style": "inherits" } ] }
            """)));
        Assert.Equal("A column chart about Sales. Jan £10; Feb".Replace(";", ",") + " £25.", SceneWords.For(One("""
            { "kind": "chart", "title": "Sales", "seconds": 5, "chart": { "type": "column", "labels": ["Jan", "Feb"], "prefix": "£", "series": [ { "values": [10, 25] } ] } }
            """)));
        Assert.Equal("In a terminal, dir prints one.txt, two.txt.", SceneWords.For(One("""{ "kind": "terminal", "seconds": 5, "steps": [ { "command": "dir", "output": ["one.txt", "two.txt"] } ] }""")));
        Assert.Equal("Working on the board: x squared equals 4; x equals 2.", SceneWords.For(One("""{ "kind": "math", "seconds": 5, "math": [ { "tex": "x^2 = 4" }, { "tex": "x = 2" } ] }""")));
        Assert.Contains("n is 5", SceneWords.For(One("""{ "kind": "memory", "seconds": 5, "steps": [ { "stack": [ { "name": "Main", "variables": [ { "name": "n", "value": "5" }, { "name": "o", "ref": "b" } ] } ], "heap": [ { "id": "b", "type": "Box", "value": "5" } ] } ] }""")));
        Assert.Contains("o points to the Box", SceneWords.For(One("""{ "kind": "memory", "seconds": 5, "steps": [ { "stack": [ { "name": "Main", "variables": [ { "name": "o", "ref": "b" } ] } ], "heap": [ { "id": "b", "type": "Box", "value": "5" } ] } ] }""")));
        Assert.Contains("The answer is B.", SceneWords.For(One("""{ "kind": "card", "title": "Which?", "seconds": 5, "choices": ["One", "Two"], "answer": 2 }""")));
        Assert.Equal("My own words.", SceneWords.For(One("""{ "kind": "diagram", "description": "My own words.", "seconds": 5, "nodes": [ { "id": "s", "title": "Shape" } ] }""")));
    }

    [Fact]
    public void The_voice_can_describe_every_drawing_without_changing_the_composition()
    {
        var c = VideoComposition.FromJson("""
            { "voice": { "describe": true }, "scenes": [
              { "kind": "card", "title": "Words", "seconds": 3, "narration": "Only words." },
              { "kind": "diagram", "title": "Two", "seconds": 5, "nodes": [ { "id": "a", "title": "A" }, { "id": "b", "title": "B" } ], "edges": [ { "from": "a", "to": "b" } ] },
              { "kind": "diagram", "title": "Three", "description": "Mine.", "seconds": 5, "nodes": [ { "id": "a", "title": "A" } ] } ] }
            """);
        var made = Restructure.Apply(c);
        Assert.Null(made.Scenes[0].Description);
        Assert.Equal("A diagram about Two with A and B. A points to B.", made.Scenes[1].Description);
        Assert.Equal("Mine.", made.Scenes[2].Description);
        Assert.Null(c.Scenes[1].Description);
        Assert.Empty(made.Validate());
    }

    [Fact]
    public void A_long_description_ends_with_a_whole_sentence()
    {
        var nodes = string.Join(",", Enumerable.Range(1, 12).Select(n => $$"""{ "id": "n{{n}}", "title": "A box with a long name {{n}}" }"""));
        var edges = string.Join(",", Enumerable.Range(1, 11).Select(n => $$"""{ "from": "n{{n}}", "to": "n{{n + 1}}" }"""));
        string words = SceneWords.For(One($$"""{ "kind": "diagram", "seconds": 5, "nodes": [ {{nodes}} ], "edges": [ {{edges}} ] }"""))!;
        Assert.InRange(words.Length, 100, SceneWords.Longest);
        Assert.True(words[^1] is '.' or '…');
    }

    // ------------------------------------------------------------------------------------------------ the article

    private static readonly string Lesson = """
        {
          "title": "Loops", "url": "https://videos.example/loops", "description": "How a loop works.\n\nWith one mistake to avoid.", "tools": ["An editor"],
          "goals": { "items": ["Write a loop"] }, "terms": [ { "term": "Loop", "meaning": "Work done again and again." } ],
          "scenes": [
            { "kind": "card", "role": "intro", "title": "Loops", "narration": "Welcome.", "seconds": 3 },
            { "kind": "code", "chapter": "Counting", "title": "Program.cs", "language": "csharp", "code": "for (;;)", "narration": "Start with *for*.", "seconds": 8 },
            { "kind": "code", "title": "Program.cs", "language": "csharp", "code": "for (;;)\n    Print(1 < 2);", "narration": "Then print `1 < 2`. [pause] It prints.", "seconds": 8 },
            { "kind": "terminal", "prompt": "> ", "steps": [ { "command": "run", "output": ["True"] } ], "narration": "Run it.", "seconds": 6 },
            { "kind": "code", "chapter": "A mistake", "language": "csharp", "code": "i < n", "wrong": "i <= n", "narration": "One step too many.", "seconds": 8 },
            { "kind": "diagram", "title": "Round and round", "nodes": [ { "id": "a", "title": "Test" }, { "id": "b", "title": "Work" } ], "edges": [ { "from": "a", "to": "b" } ], "narration": "It goes round.", "seconds": 8 },
            { "kind": "card", "title": "How many times?", "choices": ["n", "n + 1"], "answer": 2, "answerNote": "The last test counts.", "countdown": 3, "seconds": 5 },
            { "kind": "card", "role": "outro", "title": "Thanks", "narration": "Goodbye.", "seconds": 3 }
          ]
        }
        """;

    private static (VideoComposition C, CompositionTimeline T) Laid()
    {
        var c = VideoComposition.FromJson(Lesson);
        Assert.Empty(c.Validate());
        var made = Restructure.Apply(c);
        return (c, new CompositionTimeline(made, Pacing.EstimatedNarration(made)));
    }

    [Fact]
    public void An_article_has_the_chapters_words_code_and_pictures()
    {
        var (c, t) = Laid();
        var blocks = Article.Of(c, t);
        Assert.Equal(new[] { "Loops", "Counting", "A mistake", "Key terms" }, blocks.Where(b => b.Part == ArticlePart.Heading).Select(b => b.Text));
        Assert.DoesNotContain(blocks, b => b.Text.Contains("Welcome") || b.Text.Contains("Goodbye"));
        // Code that grows is shown once, whole, after the words of both scenes.
        var code = blocks.Where(b => b.Part == ArticlePart.Code).ToList();
        Assert.Equal(new[] { "for (;;)\n    Print(1 < 2);", "> run\nTrue", "i <= n", "i < n" }, code.Select(b => b.Text));
        Assert.Equal(new[] { "Avoid this", "Do this" }, code.Skip(2).Select(b => b.Note));
        Assert.Contains(blocks, b => b.Part == ArticlePart.Words && b.Text == "Start with *for*. Then print `1 < 2`. It prints.");
        var picture = Assert.Single(blocks, b => b.Part == ArticlePart.Picture);
        Assert.Equal("pictures/01-round-and-round.png", picture.File);
        Assert.Equal("A diagram about Round and round with Test and Work. Test points to Work.", picture.Text);
        int drawn = t.Composition.Scenes.FindIndex(s => s.Kind == SceneKind.Diagram);
        Assert.InRange(picture.At!.Value, t.Starts[drawn] + 3, t.Starts[drawn + 1]);
        var asked = Assert.Single(blocks, b => b.Part == ArticlePart.Question);
        Assert.Equal("B) n + 1. The last test counts.", asked.Note);
    }

    [Fact]
    public void The_article_is_right_as_markdown_and_as_a_page()
    {
        var (c, t) = Laid();
        var blocks = Article.Of(c, t);
        string md = Article.Markdown(blocks, c.Url);
        Assert.StartsWith("# Loops\n\n[Watch the video](https://videos.example/loops)\n\nHow a loop works.\n\nWith one mistake to avoid.\n", md);
        Assert.Contains("**Program.cs**\n\n```csharp\nfor (;;)\n    Print(1 < 2);\n```\n", md);
        double start = t.Starts[t.Composition.Scenes.FindIndex(s => s.Chapter == "Counting")];
        Assert.Contains($"[In the video at {PublishSheet.Clock(start)}](https://videos.example/loops?t={(int)start}s)", md);
        Assert.Contains("![A diagram about Round and round with Test and Work. Test points to Work.](pictures/01-round-and-round.png)", md);
        Assert.Contains("- A) n\n- B) n + 1\n\n<details>\n<summary>Answer</summary>\n\nB) n + 1.", md);
        Assert.Contains("| Loop | Work done again and again. |", md);
        Assert.DoesNotContain("[pause]", md);

        string page = Article.Html(blocks, c.Url, "#0F766E");
        Assert.StartsWith("<!DOCTYPE html>", page);
        Assert.Contains("<h2 id=\"counting\">Counting</h2>", page);
        Assert.Contains("Start with <em>for</em>. Then print <code>1 &lt; 2</code>.", page);
        Assert.Contains("<img src=\"pictures/01-round-and-round.png\" alt=\"A diagram about", page);
        Assert.Contains("--accent: #0F766E", page);
        Assert.DoesNotContain("1 < 2", page);
    }

    [Fact]
    public void Formulae_in_an_article_are_written_with_signs_on_a_page_and_as_maths_in_markdown()
    {
        var c = new VideoComposition
        {
            Title = "Circles",
            Scenes =
            {
                new() { Kind = SceneKind.Card, Title = "Remember", Points = { new() { Text = "The area is $\\pi r^2$, *not* $2 \\pi r$" }, new() { Text = "It costs $5, and `$x$` is code" } } },
                new() { Kind = SceneKind.Card, Title = "Which is it?", Choices = new() { "$a^2 < b$", "$b_1$ \\say{no}" }, Answer = 1, AnswerNote = "As $a^2 \\say{a times itself} < 4$.", Narration = "Think of $x^2$ first." },
            },
        };
        var made = Restructure.Apply(c);
        var blocks = Article.Of(c, new CompositionTimeline(made, Pacing.EstimatedNarration(made)));
        string page = Article.Html(blocks);
        Assert.Contains("&lt; b</li>", page);
        string shown = System.Net.WebUtility.HtmlDecode(page).Replace("π r", "πr", StringComparison.Ordinal).Replace("2 π", "2π", StringComparison.Ordinal);
        Assert.Contains("<li>The area is πr², <em>not</em> 2πr</li>", shown);
        Assert.Contains("<li>It costs $5, and <code>$x$</code> is code</li>", shown);
        Assert.Contains("<li>a² < b</li>", shown);
        Assert.Contains("Think of x² first.", shown);
        Assert.DoesNotContain("$a", page);
        Assert.DoesNotContain("times itself", page);
        string md = Article.Markdown(blocks);
        Assert.Contains("- The area is $\\pi r^2$, *not* $2 \\pi r$\n- It costs $5, and `$x$` is code\n", md);
        Assert.Contains("- A) $a^2 \\lt b$\n", md);
        Assert.DoesNotContain("times itself", md);
        Assert.DoesNotContain("&lt;", md);
    }

    [Fact]
    public void Slides_show_each_scene_finished_and_a_question_before_its_answer()
    {
        var (_, t) = Laid();
        var slides = SlideSet.Of(t);
        // The intro, the goals, whole code, output, the mistake, the picture, the question and its answer, the goals again; no outro, no half code.
        Assert.Equal(new[] { 0, 1, 3, 4, 5, 6, 7, 7, 8 }, slides.Select(s => s.Scene));
        Assert.Equal("The answer.", slides[7].Words);
        Assert.True(slides[6].At < t.Starts[7] + t.RevealAt(7)!.Value && slides[7].At > t.Starts[7] + t.RevealAt(7)!.Value);
        Assert.All(slides, s => Assert.InRange(s.At, t.Starts[s.Scene], t.Starts[s.Scene] + t.Lengths[s.Scene]));
        Assert.Equal("Then print 1 < 2. It prints.", slides[2].Words);
    }
}
