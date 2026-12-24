using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Formulae as a teacher says them, and how the author changes the words.</summary>
public class SpokenFormulaTests
{
    [Theory]
    [InlineData("x^2", "x squared")]
    [InlineData("x^3", "x cubed")]
    [InlineData("x^n", "x to the power n")]
    [InlineData("x^{n+1}", "x to the power n plus 1")]
    [InlineData("x^{-1}", "x to the power minus 1")]
    [InlineData("10^{-3}", "10 to the power minus 3")]
    [InlineData("e^{x}", "e to the power x")]
    [InlineData(@"x^{\frac{1}{2}}", "x to the power one half")]
    [InlineData("(a + b)^2", "the quantity a plus b, squared")]
    [InlineData(@"\frac{x^2}{2}", "x squared over 2")]
    [InlineData(@"\frac{a}{b}", "a over b")]
    [InlineData(@"\frac{1}{2}", "one half")]
    [InlineData(@"\frac{2}{3}", "two thirds")]
    [InlineData(@"\frac{5}{12}", "5 over 12")]
    [InlineData(@"\frac{a + b}{2}", "a plus b, all over 2")]
    [InlineData(@"\frac{1}{x + 1}", "1 over the quantity x plus 1")]
    [InlineData(@"\frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", "minus b plus or minus the square root of b squared minus 4 a c, all over 2 a")]
    [InlineData(@"\frac{dy}{dx}", "d y by d x")]
    [InlineData(@"\frac{\partial f}{\partial x}", "partial f by partial x")]
    [InlineData(@"\sqrt{2}", "the square root of 2")]
    [InlineData(@"\sqrt[3]{8} = 2", "the cube root of 8 equals 2")]
    [InlineData(@"\sqrt[4]{x}", "the 4th root of x")]
    [InlineData("a_1 + a_2", "a sub 1 plus a sub 2")]
    [InlineData("a_{i+1}", "a sub i plus 1")]
    [InlineData("x_1^2", "x sub 1 squared")]
    [InlineData(@"\sum_{i=1}^{n} i^2", "the sum from i equals 1 to n of i squared")]
    [InlineData(@"\prod_{k=1}^{n} k", "the product from k equals 1 to n of k")]
    [InlineData(@"\int_0^1 x^2", "the integral from 0 to 1 of x squared")]
    [InlineData(@"\lim_{n \to \infty} \frac{1}{n}", "the limit as n goes to infinity of 1 over n")]
    [InlineData("f(x) = 2x + 3", "f of x equals 2 x plus 3")]
    [InlineData("f'(x)", "f prime of x")]
    [InlineData("f''(x) = 0", "f double prime of x equals 0")]
    [InlineData("f^{-1}(x)", "f inverse of x")]
    [InlineData("A^T", "A transposed")]
    [InlineData("A^{-1}", "A inverse")]
    [InlineData(@"\log_2 n", "log base 2 n")]
    [InlineData(@"O(n \log n)", "O of n log n")]
    [InlineData("5! = 120", "5 factorial equals 120")]
    [InlineData(@"\binom{n}{k}", "n choose k")]
    [InlineData("|x|", "the absolute value of x")]
    [InlineData(@"\left|x - y\right| < 1", "the absolute value of x minus y is less than 1")]
    [InlineData(@"a \ne b", "a is not equal to b")]
    [InlineData(@"x \ge 5", "x is greater than or equal to 5")]
    [InlineData(@"\pi \approx 3.14", "pi is about 3.14")]
    [InlineData(@"\pi r^2", "pi r squared")]
    [InlineData(@"90^\circ", "90 degrees")]
    [InlineData(@"\vec{v}", "vector v")]
    [InlineData(@"\bar{x}", "x bar")]
    [InlineData(@"\Delta x", "delta x")]
    [InlineData(@"A \cup B", "A union B")]
    [InlineData(@"x \in A", "x is in A")]
    [InlineData(@"p \land \neg q", "p and not q")]
    [InlineData(@"3 \times 4 = 12", "3 times 4 equals 12")]
    [InlineData("a(b + c)", "a times the quantity b plus c")]
    [InlineData(@"\lfloor x \rfloor", "x rounded down")]
    [InlineData(@"50\%", "50 percent")]
    [InlineData(@"\sin 2x", "sine of 2 x")]
    public void A_formula_is_said_as_a_teacher_says_it(string tex, string said) => Assert.Equal(said, SpokenMath.Say(tex));

    // ------------------------------------------------------------------ the author's own words

    private static string Spoken(string narration, string pronounce = "{ }")
    {
        var c = VideoComposition.FromJson($$"""{ "voice": { "pronounce": {{pronounce}} }, "scenes": [ { "kind": "card", "title": "x", "narration": "{{narration}}", "seconds": 5 } ] }""");
        return c.Voice.Spoken(c.Scenes[0].Narration!);
    }

    [Theory]
    [InlineData("""{ "≤": "is at most" }""", "So a is at most b.")]
    [InlineData("""{ "\\le": "is at most" }""", "So a is at most b.")]
    [InlineData("""{ "$\\le$": "is at most" }""", "So a is at most b.")]
    [InlineData("""{ "a ≤ b": "a does not pass b" }""", "So a does not pass b.")]
    [InlineData("""{ "$a \\le b$": "a does not pass b" }""", "So a does not pass b.")]
    [InlineData("""{ "less": "smaller" }""", "So a is smaller than or equal to b.")]
    [InlineData("""{ }""", "So a is less than or equal to b.")]
    public void What_the_voice_is_told_to_say_comes_first(string pronounce, string said) => Assert.Equal(said, Spoken("So $a \\\\le b$.", pronounce));

    [Theory]
    [InlineData("F_2 = F_1 + F_0", "F sub 2 equals F sub 1 plus F sub 0")]
    [InlineData("C_4", "C sub 4")]
    [InlineData("V_1 + V_2 = 5", "V sub 1 plus V sub 2 equals 5")]
    [InlineData("P(A) = 0.5", "P of A equals 0.5")]
    [InlineData("2 K^2", "2 K squared")]
    [InlineData("H_2 O", "H two O")]   // a molecule, however it is written
    public void Maths_with_capital_letters_is_not_taken_for_chemistry(string tex, string said) => Assert.Equal($"So {said}.", Spoken($"So ${tex}$."));

    [Fact]
    public void A_formula_may_bring_its_own_words()
    {
        Assert.Equal("Now x times itself is 9.", Spoken("Now $x^2 \\\\say{x times itself}$ is 9."));
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "narration": "Now $x^2 \\say{x times itself}$ is 9.", "seconds": 5 } ] }""");
        Assert.Equal("Now x² is 9.", VoiceMarks.Words(c.Scenes[0].Narration));   // the captions show the formula
        // It is kept when the video is written down and read again.
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal("Now x times itself is 9.", again.Voice.Spoken(again.Scenes[0].Narration!));
    }

    [Fact]
    public void A_line_on_the_board_may_be_told_in_the_author_s_words()
    {
        string Told(string more) => SceneWords.For(VideoComposition.FromJson($$"""{ "scenes": [ { "kind": "math", "title": "Pythagoras", "math": [ { "tex": "a^2 + b^2 = c^2" {{more}} } ], "seconds": 5 } ] }""").Scenes[0])!;
        Assert.Equal("Working on the board: a squared plus b squared equals c squared.", Told(""));
        Assert.Equal("Working on the board: the two small squares make the large one.", Told(", \"say\": \"the two small squares make the large one\""));
    }
}
