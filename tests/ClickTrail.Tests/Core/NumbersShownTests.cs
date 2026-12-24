using ClickTrail.Core.Video;
using ClickTrail.Tests.Export;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Numbers and units written the viewer's way, and the check that says when a video writes them in two ways.</summary>
public class NumbersShownTests
{
    private const string Thin = "\u202F";

    [Theory]
    [InlineData(null, "1,234,567.5")]
    [InlineData("en", "1,234,567.5")]
    [InlineData("en-IN", "12,34,567.5")]
    [InlineData("hi-IN", "12,34,567.5")]
    [InlineData("de", "1.234.567,5")]
    [InlineData("es", "1.234.567,5")]
    [InlineData("fr", "1\u00A0234\u00A0567,5")]
    [InlineData("pl", "1\u00A0234\u00A0567,5")]
    [InlineData("not a language", "1,234,567.5")]
    public void Numbers_follow_the_video_s_language(string? language, string shown) =>
        Assert.Equal(shown, new VideoComposition { Language = language }.NumbersShown().Write(1234567.5, 1));

    [Fact]
    public void What_the_canvas_says_comes_before_the_language()
    {
        var c = new VideoComposition { Language = "de" };
        c.Canvas.Numbers = "comma";
        Assert.Equal("1,234.5", c.NumbersShown().Write(1234.5, 1));
        c.Canvas.Numbers = "indian";
        Assert.Equal("1,00,000", c.NumbersShown().Write(100000, 0));
    }

    [Theory]
    [InlineData("a chart's 1,234.5 and 12.5K", "dot", "a chart's 1.234,5 and 12,5K")]
    [InlineData("1,234,567 rows", "indian", "12,34,567 rows")]
    [InlineData("1.25 s", "space", "1,25 s")]
    [InlineData("−0.5", "dot", "−0,5")]
    [InlineData("in 2026", "dot", "in 2026")]
    [InlineData("version 2.0.2", "dot", "version 2.0.2")]
    [InlineData("at 10.0.0.1", "dot", "at 10.0.0.1")]
    [InlineData("1,234.5", "comma", "1,234.5")]
    [InlineData("12,345.75", "none", "12345.75")]
    public void A_text_of_its_own_is_written_the_viewer_s_way(string plain, string style, string shown) =>
        Assert.Equal(shown, NumberStyle.Read(style)!.Restyled(plain));

    [Theory]
    [InlineData("10 ms", "10" + Thin + "ms")]
    [InlineData("from 3.5 km to 20 km/h", "from 3.5" + Thin + "km to 20" + Thin + "km/h")]
    [InlineData("25 °C and 40 %", "25" + Thin + "°C and 40" + Thin + "%")]
    [InlineData("2 GB of 16 GB", "2" + Thin + "GB of 16" + Thin + "GB")]
    [InlineData("5 metres, 3 modes, 2 more", "5 metres, 3 modes, 2 more")]
    [InlineData("Step 2 is next", "Step 2 is next")]
    [InlineData("no digits here", "no digits here")]
    [InlineData("10ms", "10ms")]
    public void The_space_before_a_unit_is_narrow_and_keeps_them_together(string text, string set)
    {
        Assert.Equal(set, Units.Spaced(text));
        Assert.Equal(text.Length, Units.Spaced(text).Length);
    }

    [Theory]
    [InlineData("3.14", "dot", "3,14")]
    [InlineData("3.14", "comma", "3.14")]
    [InlineData(@"\sqrt{1234.5}", "space", "√(1234,5)")]
    [InlineData("x_{10000}", "dot", "x_(10.000)")]
    [InlineData("12500 + 9999", "dot", "12.500 + 9999")]
    [InlineData("150000", "indian", "1,50,000")]
    [InlineData("[0.5, 1]", "dot", "[0,5, 1]")]
    public void Formulae_have_their_numbers_the_viewer_s_way(string tex, string style, string shown) =>
        Assert.Equal(shown.Replace(" ", "", StringComparison.Ordinal), MathNotation.Plain(NumbersWritten.In(MathNotation.Parse(tex), NumberStyle.Read(style)!)).Replace(" ", "", StringComparison.Ordinal));

    // ------------------------------------------------------------------ two ways in one video

    private static IReadOnlyList<ContentNote> Notes(string scenes, string canvas = "{ }", string more = "") =>
        NumbersWritten.Mixed(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", {{more}} "canvas": {{canvas}}, "scenes": [ {{scenes}} ] }"""));
    private static string Card(string text) => $$"""{ "kind": "card", "title": "One", "points": [ { "text": "{{text}}" } ], "seconds": 3 }""";

    [Theory]
    [InlineData("1,234.5 metres", "1.234,5 metres", "\"1,234.5\" (scene 1) and \"1.234,5\" (scene 2)")]
    [InlineData("12,34,567 people", "1,234,567 people", "\"12,34,567\" (scene 1) and \"1,234,567\" (scene 2)")]
    [InlineData("It costs 3.5 more", "It weighs 2,5 kg", "\"3.5\" (scene 1) and \"2,5\" (scene 2)")]
    [InlineData("1 234 567,5 in all", "1,234,567.5 in all", "\"1 234 567,5\" (scene 1) and \"1,234,567.5\" (scene 2)")]
    public void Two_ways_of_writing_numbers_are_told(string one, string other, string says)
    {
        var note = Assert.Single(Notes(Card(one) + "," + Card(other)));
        Assert.Contains(says, note.Text);
        Assert.Equal((1, "numbers"), (note.Scene, note.Kind));
    }

    [Theory]
    [InlineData("1,234.5 metres", "3.5 metres and 1,234")]
    [InlineData("12,34,567 and 3.5", "2,000 people")]
    [InlineData("Version 2.0.2 on 10.0.0.1", "See lines 3,5 and (1,2)")]
    [InlineData("The code `1.234,5` is a text", "1,234.5 metres")]
    [InlineData("In 2026", "Page 1,2,3")]
    [InlineData("100 200 300", "1,234.5")]
    [InlineData("1.234 is about 1.2", "1,234")]
    public void What_may_be_one_way_is_left_alone(string one, string other) => Assert.Empty(Notes(Card(one) + "," + Card(other)));

    [Fact]
    public void A_chart_that_writes_numbers_another_way_than_the_words_is_told_with_what_to_write()
    {
        const string chart = """{ "kind": "chart", "title": "Sales", "seconds": 4, "chart": { "type": "column", "labels": ["A", "B"], "series": [ { "values": [1200, 3400.5] } ] } }""";
        var note = Assert.Single(Notes(Card("1.234,5 metres") + "," + chart));
        Assert.Contains("\"canvas\": { \"numbers\": \"dot\" }", note.Text);
        Assert.Contains("1,234.5", note.Text);
        Assert.Empty(Notes(Card("1.234,5 metres") + "," + chart, """{ "numbers": "dot" }"""));
        Assert.Empty(Notes(Card("1.234,5 metres") + "," + chart, more: "\"language\": \"de\","));
        Assert.Empty(Notes(Card("1.234,5 metres")));   // nothing ClickTrail writes
    }

    [Fact]
    public void Units_with_and_without_a_space_are_told_once()
    {
        var note = Assert.Single(Notes(Card("It takes 10 ms") + "," + Card("Then 25ms and 30ms")));
        Assert.Contains("\"10 ms\" (scene 1) and \"25ms\" (scene 2)", note.Text);
        Assert.Empty(Notes(Card("It takes 10 ms") + "," + Card("Then 2 GB")));
        Assert.Empty(Notes(Card("20% of it, then 10 ms")));
    }
}
