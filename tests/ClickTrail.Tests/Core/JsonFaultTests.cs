using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What is said about a video file that somebody wrote by hand and that has a mistake in it.</summary>
public sealed class JsonFaultTests
{
    private const string Quotes = "Line 2: names and texts stand in double quotes (\"), not in single ones.";
    private const string Folders = "Line 2: a backslash in a text stands for a special sign. Write folders with / (\"C:/pictures/a.png\"), or every backslash twice.";
    private const string Comments = "Line 2: a comment is written // up to the end of its line, or between /* and */.";
    private const string Start = "Line 2: a number begins with a digit or with a minus sign: 0.5, -3.";
    private const string Number = "Line 2: this number is not written right: 1.5, 0.25 and -3 are, without a unit behind them.";

    private static string Said(string json) => Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson(json)).Message;

    [Theory]
    [InlineData("{\n  'title': 'A' }", Quotes)]
    [InlineData("{\n  \"title\": 'A' }", Quotes)]
    [InlineData("{\n  title: \"A\" }", "Line 2: the name title must stand in double quotes.")]
    [InlineData("{\n  \"title\": Lesson }", "Line 2: Lesson is not written right: a text stands in double quotes; true, false and null do not.")]
    [InlineData("{\n  \"check\": True }", "Line 2: True is not written right: a text stands in double quotes; true, false and null do not.")]
    [InlineData("{\n  \"check\": tru }", "Line 2: tru is not written right: a text stands in double quotes; true, false and null do not.")]
    [InlineData("{\n  \"image\": \"C:\\pictures\\a.png\" }", Folders)]
    [InlineData("{\n  \"image\": \"C:\\users\\a.png\" }", Folders)]
    [InlineData("{\n  \"title\": \"A\nlesson\" }", "Line 2: a text must end on the line it begins on: a double quote is missing, or a new line in it has to be written as \\n.")]
    [InlineData("{\n  \"title\": \"A\tlesson\" }", "Line 2: write a tab inside a text as \\t.")]
    [InlineData("{\n  # the title\n  \"title\": \"A\" }", Comments)]
    [InlineData("{\n  / the title\n  \"title\": \"A\" }", Comments)]
    [InlineData("{\n  /* the title\n  \"title\": \"A\" }", Comments)]
    [InlineData("{\n  \"seconds\": 1,5 }", "Line 2: a number is written with a point, not with a comma: 1.5.")]
    [InlineData("{\n  \"seconds\": 5s }", Number)]
    [InlineData("{\n  \"seconds\": 05 }", Number)]
    [InlineData("{\n  \"seconds\": .5 }", Start)]
    [InlineData("{\n  \"seconds\": +5 }", Start)]
    [InlineData(" \n ", "The file is empty.")]
    [InlineData("Make a video about lists", "Line 1: the file must begin with { and end with }, with the settings in between.")]
    public void A_value_that_is_not_written_right_is_told_with_how_it_is_written(string json, string says) =>
        Assert.Equal("The video composition is not valid JSON. " + says, Said(json));

    [Theory]
    [InlineData("{\n  \"title\": \"A lesson\"\n  \"scenes\": []\n}", "Line 2: a comma is missing after \"A lesson\", at the end of the line.")]
    [InlineData("{\n  \"scenes\": [ { \"kind\": \"card\" \"title\": \"B\" } ]\n}", "Line 2: a comma is missing after \"card\".")]
    [InlineData("{\n  \"seconds\": 4\n  \"title\": \"B\"\n}", "Line 2: a comma is missing after 4, at the end of the line.")]
    [InlineData("{\n  \"tags\": [\n    \"a\"\n  ]\n\n  \"title\": \"B\"\n}", "Line 4: a comma is missing after the ], at the end of the line.")]
    [InlineData("{\n  \"title\": \"A \"small\" lesson\"\n}", "Line 2: the text \"A \" ends too early. Write a quote inside a text as \\\".")]
    [InlineData("{\n  \"title\": \"A\",, \"tags\": [] }", "Line 2: there is a comma too many.")]
    [InlineData("{\n  \"tags\": [ \"a\",, \"b\" ] }", "Line 2: there is a comma too many.")]
    [InlineData("{\n  \"title\" \"A\" }", "Line 2: a colon is missing after \"title\".")]
    [InlineData("{\n  \"title\" = \"A\" }", "Line 2: a colon is missing after \"title\".")]
    [InlineData("{\n  \"title\": ,\n  \"scenes\": [] }", "Line 2: the value of \"title\" is missing.")]
    [InlineData("{\n  \"title\": }", "Line 2: the value of \"title\" is missing.")]
    [InlineData("{\n  \"tags\": [],\n  \"title\": \"A", "Line 3: the text that begins here never ends: a double quote is missing.")]
    [InlineData("{\n  \"scenes\": [\n    { \"kind\": \"card\" }\n", "Line 2: this [ is never closed: a ] is missing before the end of the file.")]
    [InlineData("{\n  \"scenes\": [\n    { \"kind\": \"card\"\n", "Line 3: this { is never closed: a } is missing before the end of the file.")]
    [InlineData("{\n  \"scenes\": [\n    { \"kind\": \"card\" }\n  }\n}", "Line 4: this } does not fit: the [ of line 2 must be closed with ] first.")]
    [InlineData("{\n  \"scenes\": [ ]\n}\n}", "Line 4: there is something after the end: everything belongs inside the first { }.")]
    [InlineData("{\n  \"encoding\": {\n    \"codec\": \"hevc\",\n    \"codec\": \"h264\"\n  }\n}", "Line 4: \"codec\" is there twice (first on line 3). Keep one of them.")]
    [InlineData("{\n  \"title\": \"A\", \"title\": \"B\" }", "Line 2: \"title\" is there twice. Keep one of them.")]
    public void What_is_missing_or_too_much_is_told_with_its_line(string json, string says) =>
        Assert.Equal("The video composition is not valid JSON. " + says, Said(json));

    [Theory]
    [InlineData("{\n  \"scenes\": [\n    { \"kind\": \"card\" },\n    { \"kind\": \"card\", \"seconds\": \"four\" } ] }", "Line 4: \"seconds\" (scene 2) must be a number, not \"four\".")]
    [InlineData("{\n  \"scenes\": [ { \"kind\": \"card\", \"seconds\": \"4\" } ] }", "Line 2: \"seconds\" (scene 1) must be a number without quotes, not \"4\".")]
    [InlineData("{\n  \"scenes\": { \"kind\": \"card\" } }", "Line 2: \"scenes\" must be a list in [ ], not settings in { }.")]
    [InlineData("{\n  \"scenes\": [ { \"kind\": \"card\",\n \"points\": \"a\" } ] }", "Line 3: \"points\" (scene 1) must be a list in [ ], not \"a\".")]
    [InlineData("{\n  \"scenes\": [ ],\n  \"canvas\": { \"fps\": \"30\" } }", "Line 3: \"fps\" (in \"canvas\") must be a whole number without quotes, not \"30\".")]
    [InlineData("{\n  \"scenes\": [ ],\n  \"canvas\": \"HD\" }", "Line 3: \"canvas\" must be settings in { }, not \"HD\".")]
    [InlineData("{\n  \"scenes\": [ { \"elements\": [ { \"text\": \"a\" },\n { \"text\": \"a\", \"x\": \"left\" } ] } ] }", "Line 3: \"x\" (scene 1, \"elements\" 2) must be a number, not \"left\".")]
    [InlineData("{\n  \"title\": 3, \"scenes\": [ ] }", "Line 2: \"title\" must be a text in double quotes, not 3.")]
    [InlineData("{\n  \"tags\": [ \"a\", 3 ], \"scenes\": [ ] }", "Line 2: \"tags\" 2 must be a text in double quotes, not 3.")]
    [InlineData("{\n  \"voice\": { \"pronounce\": { \"C#\": 3 } }, \"scenes\": [ ] }", "Line 2: \"C#\" (in \"voice\", in \"pronounce\") must be a text in double quotes, not 3.")]
    [InlineData("[ 1, 2 ]", "Line 1: it must be settings in { }, not a list.")]
    // A part with a reader of its own that reads a list inside it: the place is still the whole one.
    [InlineData("{\n  \"scenes\": [ { \"elements\": [ { \"type\": \"drawing\",\n  \"drawing\": { \"frames\": [ { \"hold\": 1 },\n { \"hold\": \"two\" } ] } } ] } ] }", "Line 4: \"hold\" (scene 1, \"elements\" 1, in \"drawing\", \"frames\" 2) must be a whole number, not \"two\".")]
    [InlineData("{\n  \"template\": \"midnight\", \"scenes\": [ { \"elements\": [ { \"type\": \"drawing\",\n  \"drawing\": { \"frames\": [ { \"hold\": 1 },\n { \"hold\": \"two\" } ] } } ] } ] }", "Line 4: \"hold\" (scene 1, \"elements\" 1, in \"drawing\", \"frames\" 2) must be a whole number, not \"two\".")]
    // The template is put in before the settings are read: the line is still the one in the file.
    [InlineData("{\n  \"template\": \"midnight\",\n  \"scenes\": [\n    { \"kind\": \"card\" },\n    { \"kind\": \"card\",\n      \"seconds\": \"four\" } ] }", "Line 6: \"seconds\" (scene 2) must be a number, not \"four\".")]
    public void A_value_of_the_wrong_kind_is_told_with_what_it_must_be(string json, string says) =>
        Assert.Equal("The video composition cannot be used as it is. " + says, Said(json));

    [Fact]
    public void A_word_that_is_not_among_the_choices_is_told_with_the_choices_and_the_nearest_one()
    {
        var said = Said("{\n  \"scenes\": [\n    { \"kind\": \"crad\" } ] }");
        Assert.StartsWith("The video composition cannot be used as it is. Line 3: \"kind\" (scene 1) must be one of these: step, card, image, code, ", said);
        Assert.EndsWith(", not \"crad\". Did you mean \"card\"?", said);
        Assert.DoesNotContain("ClickTrail.Core", said);
        // A setting with a reader of its own says it in its own words, with its place before them.
        said = Said("{\n  \"scenes\": [\n    { \"kind\": \"card\", \"title\": \"A\",\n      \"titleFill\": 3 } ] }");
        Assert.StartsWith("The video composition cannot be used as it is. Line 4: \"titleFill\" (scene 1): What letters are filled with is ", said);
    }

    [Fact]
    public void A_playlist_names_the_video_and_the_line_in_its_own_file()
    {
        static string Told(string json) => Assert.Throws<InvalidDataException>(() => VideoPlaylist.FromJson(json)).Message;
        const string start = "{\n  \"schema\": \"clicktrail.playlist.v1\",\n  \"defaults\": { \"canvas\": { \"fps\": 30 } },\n  \"videos\": [\n    { \"title\": \"A\", \"scenes\": [] },\n";
        Assert.Equal("Video 2 of the playlist cannot be used as it is. Line 7: \"seconds\" (scene 1) must be a number, not \"four\".",
            Told(start + "    { \"title\": \"B\",\n      \"scenes\": [ { \"kind\": \"card\", \"seconds\": \"four\" } ] } ] }"));
        Assert.Equal("The playlist is not valid JSON. Line 5: a comma is missing after the }, at the end of the line.",
            Told(start.Replace("[] },", "[] }", StringComparison.Ordinal) + "    { \"title\": \"B\" } ] }"));
        // What the playlist gives to all of its videos is told by its name alone: it stands in none of them.
        Assert.Equal("Video 1 of the playlist cannot be used as it is. \"fps\" (in \"canvas\") must be a whole number.",
            Told(start.Replace("30", "\"many\"", StringComparison.Ordinal) + "    { \"title\": \"B\" } ] }"));
        Assert.Equal("The playlist's \"course\" cannot be used as it is. Line 7: \"of\" must be a whole number, not \"many\".",
            Told(start + "  ],\n  \"course\": { \"first\": 1, \"of\": \"many\" } }"));
    }

    [Fact]
    public void Comments_and_a_comma_at_the_end_do_no_harm() =>
        Assert.Equal("A", VideoComposition.FromJson("{\n  // the name\n  \"title\": \"A\", /* and\n nothing else */\n  \"scenes\": [ { \"kind\": \"card\", }, ],\n}").Title);
}
