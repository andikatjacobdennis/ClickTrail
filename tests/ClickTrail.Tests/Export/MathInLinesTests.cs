using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Formulae laid out in lines of words: the room they take, the line they stand on, and the scenes that hold them.</summary>
public class MathInLinesTests
{
    private static void Sta(Action work)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
    }

    private static readonly Typeface Plain = new("Segoe UI");

    [Fact]
    public void A_formula_takes_its_own_room_in_the_line() => Sta(() =>
    {
        double Wide(string text) => CompositionRenderer.Lettered(text, 40, Plain, Brushes.Black).WidthIncludingTrailingWhitespace;
        double formula = MathLayout.Build(MathNotation.Parse("x^2 + 1"), 40, inLine: true).Width;
        Assert.InRange(Wide("So $x^2 + 1$ is"), Wide("So ") + formula + Wide(" is") - 1.5, Wide("So ") + formula + Wide(" is") + 1.5);
        // Money and names are words.
        Assert.Equal(new FormattedText("$5 and $6", System.Globalization.CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, Plain, 40, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace, Wide("$5 and $6"), 3);
        // A line that is only a formula is as high as a line of words, and stands where it would.
        var words = CompositionRenderer.Lettered("Hxg", 40, Plain, Brushes.Black);
        var only = CompositionRenderer.Lettered("$x^2$", 40, Plain, Brushes.Black);
        Assert.Equal(words.Baseline, only.Baseline, 1);
        Assert.Equal(words.Height, only.Height, 1);
        // It is never broken: too long for the room, it is set smaller.
        var narrow = CompositionRenderer.Within(CompositionRenderer.Lettered("$a + b + c + d + e + f + g$", 40, Plain, Brushes.Black), 150, 3);
        Assert.InRange(narrow.Width, 100, 151);
        Assert.Equal(words.Height, narrow.Height, 1);
    });

    [Fact]
    public void Only_comments_of_code_hold_formulae()
    {
        var words = new HashSet<string> { "return" };
        string comment = CompositionRenderer.WithMathsInComment("return x * x;   // $x^2$, not $5", words);
        Assert.True(MathInText.Holds(comment));
        Assert.StartsWith("return x * x;   // ", comment);
        Assert.EndsWith(", not $5", comment);
        Assert.Equal("return x * x;   // $x^2$, not $5".Length, comment.Length);
        Assert.False(MathInText.Holds(CompositionRenderer.WithMathsInComment("var text = \"$x^2$\";", words)));
        Assert.False(MathInText.Holds(CompositionRenderer.WithMathsInComment("return $\"{a}+{b}$\";", words)));
    }

    /// <summary>One small video with a formula wherever words are.</summary>
    private const string Everywhere = """
        { "canvas": { "resolution": "VGA", "fps": 15, "captions": true }, "scenes": [
          { "kind": "card", "title": "On $x^2$", "subtitle": "and $\\frac{1}{2}$", "points": [ { "text": "It is $x \\cdot x$" }, { "text": "It costs $5 or $6" } ], "narration": "So $a^2 + b^2$ is $c^2$.", "seconds": 4 },
          { "kind": "diagram", "title": "How $E = mc^2$ is used", "nodes": [ { "id": "a", "title": "Mass $m$", "lines": ["$m > 0$"] }, { "id": "b", "title": "Energy" } ], "edges": [ { "from": "a", "to": "b", "label": "times $c^2$" } ], "seconds": 4 },
          { "kind": "code", "title": "A.cs", "language": "csharp", "code": "// $\\pi r^2$\nvar a = 3.14 * r * r;", "seconds": 4 },
          { "kind": "card", "title": "More", "elements": [ { "type": "text", "text": "Half: $\\frac{x}{2}$", "x": 0.5, "y": 0.8, "enter": { "kind": "type" } }, { "type": "bubble", "text": "$\\sqrt{2}$?", "x": 0.75, "y": 0.3 } ], "seconds": 4 },
          { "kind": "chart", "title": "$2^n$", "chart": { "type": "column", "labels": ["$2^1$", "$2^2$"], "series": [ { "values": [2, 4] } ] }, "seconds": 4 },
          { "kind": "automaton", "title": "$a^n b$", "write": "chalk", "board": "chalkboard", "automaton": { "moves": [ "$q_0$ -a-> $q_0$", "$q_0$ -b-> $q_1$" ], "start": "$q_0$", "accept": ["$q_1$"], "input": "aab" }, "seconds": 8 },
          { "kind": "logic", "title": "$p \\land q$", "logic": { "expression": "p and q" }, "seconds": 8 }
        ] }
        """;

    [Fact]
    public async Task Frames_with_formulae_are_known_before_they_are_painted()
    {
        var c = VideoComposition.FromJson(Everywhere);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var bare = VideoComposition.FromJson(System.Text.RegularExpressions.Regex.Replace(Everywhere, @"\$([^$""\n]*?[\\^_][^$""\n]*?)\$", ""));
        using var without = new CompositionRenderer(new CompositionTimeline(bare, Pacing.EstimatedNarration(c)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (double at in new[] { 0.7, 1.6, 3.0 })
            {
                int frame = (int)Math.Round((t.Starts[i] + at) * 15);
                var (described, drawn) = await r.BothAsync(frame);
                Assert.True(described is not null && drawn is not null, $"scene {i + 1} at {at} s is not known");
                Assert.True(described.AsSpan().SequenceEqual(drawn), $"scene {i + 1} at {at} s: described and painted differ");
            }
        // They are drawn: the same card without them looks different.
        var with = await r.RenderAsync(38);
        var bareOne = await without.RenderAsync(38);
        Assert.False(with.AsSpan().SequenceEqual(bareOne));
    }
}
