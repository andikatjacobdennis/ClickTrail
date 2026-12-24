using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Formulae between dollar signs in ordinary words: which are formulae, and how files show them.</summary>
public class MathInTextTests
{
    [Theory]
    [InlineData(@"The area is $\pi r^2$.", @"\pi r^2")]
    [InlineData("For any $x$ and $2n$, $f(x)$ is $n!$", "x|2n|f(x)|n!")]
    [InlineData("It costs $5 and $6", "")]
    [InlineData("From $5-$10, or $20", "")]
    [InlineData("$HOME/bin and $PATH", "")]
    [InlineData("Write `$x^2$` in code", "")]
    [InlineData("Between $a < b$ and $5", "a < b")]
    [InlineData("$END$ and $selected$", "")]
    [InlineData("An open $x^2", "")]
    [InlineData("$ x^2 $ has spaces", "")]
    [InlineData("$x$'s power", "x")]
    public void Formulae_are_told_from_money_and_names(string text, string found) => Assert.Equal(found, string.Join("|", MathInText.Find(text).Select(f => f.Tex)));

    [Theory]
    [InlineData(@"The area is $\pi r^2$.", "The area is πr².", "The area is pi r squared.")]
    [InlineData(@"Take $\sqrt{x + 1}$ of $x$", "Take √(x + 1) of x", "Take the square root of x plus 1 of x")]
    [InlineData("$5 and $6", "$5 and $6", "$5 and $6")]
    [InlineData(@"$x^2 \say{x by x}$", "x²", "x by x")]
    [InlineData("no formula", "no formula", "no formula")]
    public void Files_show_signs_and_the_voice_says_words(string text, string shown, string said)
    {
        Assert.Equal(shown, MathInText.Shown(text)!.Replace("π r", "πr", StringComparison.Ordinal));
        Assert.Equal(said, MathInText.Said(text));
    }

    [Fact]
    public void Its_place_is_as_long_as_what_was_written_and_has_no_space()
    {
        const string text = "Take $a + b$ and $c^2$ now";
        string held = MathInText.Held(text)!;
        Assert.Equal(text.Length, held.Length);
        Assert.Equal(new[] { "Take", "and", "now" }, held.Split(' ').Where(w => !MathInText.Holds(w)));
        Assert.Equal(("a + b", 7, 7), MathInText.At(held, 5));
        Assert.Equal(("c^2", 5, 5), MathInText.At(held, 17));
        Assert.Equal(("c^2", 3, 5), MathInText.At(held[..20], 17));   // as far as it is typed
        Assert.Null(MathInText.At(held, 6));
        // Letter by letter, the whole formula comes with its first sign.
        Assert.Equal((5, 7), MathInText.Whole(held, 5, 1));
        Assert.Equal(0, MathInText.Whole(held, 6, 1).Length);
        Assert.Equal((0, 4), MathInText.Whole(held, 0, 4));
        Assert.Equal((5, 7), MathInText.Whole(held, 5, 7));
        Assert.DoesNotContain('$', MathInText.Blanked(held));
    }

    [Fact]
    public void Titles_in_files_have_no_dollar_signs()
    {
        Assert.Equal("Why a² + b² = c²", TitleMarks.Plain("Why $a^2 + b^2 = c^2$"));
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "On $x^2$", "points": [ { "text": "It is $x \\cdot x$" } ], "seconds": 5 } ] }""");
        // What a viewer who cannot see it hears, or reads aloud, is in words.
        Assert.Equal("On x squared. It is x times x.", SceneWords.For(c.Scenes[0]));
    }

    [Theory]
    [InlineData("""{ "kind": "card", "title": "On $\\fraq{1}{2}$", "seconds": 5 }""", "Scene 1: in the title, the formula $\\fraq{1}{2}$ cannot be read")]
    [InlineData("""{ "kind": "card", "title": "On", "points": [ { "text": "So $x^{2$ is" } ], "seconds": 5 }""", "in a point, the formula $x^{2$ cannot be read")]
    [InlineData("""{ "kind": "diagram", "title": "On", "nodes": [ { "id": "a", "title": "A" }, { "id": "b", "title": "B" } ], "edges": [ { "from": "a", "to": "b", "label": "$\\nosign x$" } ], "seconds": 5 }""", "in an arrow's label, the formula")]
    public void One_that_cannot_be_read_is_told(string scene, string says)
    {
        var problems = VideoComposition.FromJson("{ \"scenes\": [ " + scene + " ] }").Validate().ToList();
        Assert.Contains(problems, p => p.Contains(says, StringComparison.Ordinal));
        Assert.Empty(VideoComposition.FromJson("{ \"scenes\": [ { \"kind\": \"card\", \"title\": \"From $5 to $6\", \"seconds\": 5 } ] }").Validate());
    }
}
