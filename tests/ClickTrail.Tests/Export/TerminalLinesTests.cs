using System.Text.Json;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A long output that is folded to the lines that matter, and a filter typed over a log.</summary>
public sealed class TerminalLinesTests
{
    /// <summary>Nine lines of a log; three of them have "error" in them (one in capital letters), which was counted by hand.</summary>
    private const string Log = """
        [ "08:00 start", "08:01 order 1 paid", "08:02 ERROR order 2 has no address", "08:03 order 3 paid", "08:04 stock is low",
          "08:05 error order 4 was refused", "08:06 order 5 paid", "08:07 retry after error", "08:08 stop" ]
        """;

    private static VideoComposition Read(string steps, string more = "") => VideoComposition.FromJson($$"""
        { "title": "Lines", "canvas": { "resolution": "HD", "fps": 15, "progressBar": false },
          "scenes": [ { "kind": "terminal", "title": "Terminal", "seconds": 40, {{more}} "steps": [ {{steps}} ] } ] }
        """);

    private static LessonSchedule Plan(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        return new CompositionTimeline(c, new Dictionary<int, double>()).Lesson(0)!;
    }

    /// <summary>The lines that stand on the console at a time (the prompt left waiting is "").</summary>
    private static string[] Standing(LessonSchedule plan, double t) =>
        plan.Rows.Where(r => r.Appear <= t && r.Here(t) is { High: > 0.99, Seen: > 0.99 }).Select(r => r.Text).ToArray();

    // ------------------------------------------------------------------ folding

    [Fact]
    public void A_long_output_folds_to_the_lines_that_matter_with_how_many_are_left_out()
    {
        var c = Read($$"""{ "command": "show shop", "output": {{JsonSerializer.Serialize(Enumerable.Range(1, 60).Select(i => i == 45 ? "    \"state\": \"Running\"," : $"    \"line{i}\": {i},"))}}, "keep": [ 1, "State", "-1" ] }""");
        var plan = Plan(c);
        double printed = plan.Rows.Where(r => r.Line > 0 && r.Stands == 0).Max(r => r.Appear), folds = plan.Rows.First(r => r.Stands > 0).Changes[1].At;
        // All of it comes first, as the program prints it, and stands for a moment.
        Assert.Equal(61, Standing(plan, printed + 0.1).Length);
        Assert.InRange(folds - printed, 0.5, 1.0);
        // Then lines 2 to 44 and 46 to 59 fold: 43 and 14 lines, as far in as the lines were.
        Assert.Equal(new[] { "show shop", "    \"line1\": 1,", "    … 43 lines", "    \"state\": \"Running\",", "    … 14 lines", "    \"line60\": 60,", "" }, Standing(plan, plan.End + 1));
        // In the middle of it nothing has gone at once: the lines take less and less room.
        var middle = plan.Rows[5].Here(folds + LessonSchedule.FoldSeconds * 0.6);
        Assert.InRange(middle.High, 0.05, 0.95);
        Assert.Equal(0, middle.Seen);
        // The next command waits until it is folded.
        Assert.True(plan.Rows[^1].Appear >= folds + LessonSchedule.FoldSeconds);
    }

    [Fact]
    public void One_line_alone_is_not_folded_and_an_output_can_fold_to_nothing_but_their_number()
    {
        Assert.Equal(new[] { "run", "a", "b", "c", "… 2 lines", "" }, Standing(Plan(Read("""{ "command": "run", "output": [ "a", "b", "c", "d", "e" ], "keep": [ "1", "c" ] }""")), 30));
        Assert.Equal(new[] { "run", "… 5 lines", "" }, Standing(Plan(Read("""{ "command": "run", "output": [ "a", "b", "c", "d", "e" ], "keep": [] }""")), 30));
        Assert.Equal(new[] { "run", "… 2 lines", "c", "d", "e", "" }, Standing(Plan(Read("""{ "command": "run", "output": [ "a", "b", "c", "d", "e" ], "keep": "3-5" }""")), 30));
    }

    [Fact]
    public void A_mark_on_folded_output_keeps_the_line_numbers_and_waits_until_it_is_folded()
    {
        var c = Read("""{ "command": "run", "output": [ "a", "b", "c", "d", "e", "f" ], "keep": [ 1, 5 ] }""", "\"focus\": [ { \"step\": 1, \"lines\": \"5\" } ],");
        var plan = Plan(c);
        var focus = Assert.Single(plan.Focus);
        Assert.Equal(("e", "e"), (plan.Rows[focus.From].Text, plan.Rows[focus.To].Text));
        Assert.True(focus.Start >= plan.Rows.First(r => r.Stands > 0).Changes[1].At + LessonSchedule.FoldSeconds);
        c.Scenes[0].Focus[0].Lines = "2-4";
        Assert.Contains("Scene 1: a focus is on lines 2 to 4, which are folded away: add them to \"keep\".", c.Validate());
    }

    // ------------------------------------------------------------------ filtering

    [Fact]
    public void A_filter_is_typed_and_only_the_lines_with_its_words_stay()
    {
        var plan = Plan(Read($$"""{ "command": "read shop.log", "output": {{Log}} }, { "filter": "error" }"""));
        var filter = Assert.Single(plan.Filters);
        Assert.Equal(plan.Steps[1], filter.Start);
        Assert.Equal(new[] { "read shop.log", "08:02 ERROR order 2 has no address", "08:05 error order 4 was refused", "08:07 retry after error" }, Standing(plan, 30));
        // The bar comes, the words are typed, what they find is marked, and then the others go.
        Assert.Null(plan.FilterAt(filter.Start - 0.01));
        var typing = plan.FilterAt((filter.TypeStart + filter.TypeEnd) / 2)!;
        Assert.True(typing is { Bar: 1, Typing: true, Lit: 0, Count: "9 lines" } && typing.Typed.Length is 2 or 3);
        var found = plan.FilterAt(filter.Fold - 0.01)!;
        Assert.True(found is { Typed: "error", Typing: false, Lit: 1, Count: "9 lines" });
        Assert.Equal(10, Standing(plan, filter.Fold - 0.01).Length);
        Assert.Equal("3 of 9 lines", plan.FilterAt(filter.Fold + 0.01)!.Count);
        Assert.Equal(new[] { (6, 5) }, filter.Places("08:02 ERROR order 2 has no address"));
        Assert.Equal(new[] { (0, 5), (12, 5) }, filter.Places("error after error"));
    }

    [Fact]
    public void Another_filter_takes_its_place_and_an_empty_one_or_the_next_command_brings_the_lines_back()
    {
        var plan = Plan(Read($$"""{ "command": "read shop.log", "output": {{Log}} }, { "filter": "error" }, { "filter": "paid" }, { "filter": "" }, { "filter": "stock" }, { "command": "clear", "output": [ "error free" ] }"""));
        Assert.Equal(new[] { "error", "paid", "stock" }, plan.Filters.Select(f => f.Text));
        Assert.Equal(new[] { "read shop.log", "08:01 order 1 paid", "08:03 order 3 paid", "08:06 order 5 paid" }, Standing(plan, plan.Steps[3] - 0.01));
        // The bar stays while the words change, and it says what the first filter found until the second has worked.
        var changing = plan.FilterAt(plan.Filters[1].TypeStart + 0.1)!;
        Assert.True(changing is { Bar: 1, Count: "3 of 9 lines", Typing: true });
        Assert.Equal(10, Standing(plan, plan.Steps[4] - 0.01).Length);
        Assert.Null(plan.FilterAt(plan.Steps[4] - 0.01));
        // All the lines are back before the next command is typed; what it prints is not filtered.
        double typed = plan.Rows.First(r => r.Text == "clear").TypeStart;
        Assert.True(typed >= plan.Steps[5] + LessonSchedule.FoldSeconds - 1e-9);
        Assert.Equal(13, Standing(plan, 39).Length);
        Assert.Null(plan.FilterAt(39));
    }

    [Fact]
    public void A_log_goes_on_while_it_is_filtered_and_only_what_fits_is_shown()
    {
        var plan = Plan(Read($$"""{ "command": "follow shop.log", "output": {{Log}} }, { "filter": "error" }, { "output": [ "08:09 order 6 paid", "08:10 error order 7 is lost" ] }"""));
        Assert.Equal("3 of 9 lines", plan.FilterAt(plan.Steps[2] - 0.01)!.Count);
        Assert.Equal("4 of 11 lines", plan.FilterAt(39)!.Count);
        Assert.Equal("08:10 error order 7 is lost", Standing(plan, 39)[^1]);
        // A line without the words is never seen, not even for a moment.
        var other = plan.Rows.First(r => r.Text == "08:09 order 6 paid");
        for (double t = other.Appear; t < other.Appear + 2; t += 0.05) Assert.Equal(0, other.Here(t).High);
    }

    [Fact]
    public void A_filter_looks_into_folded_lines_too_and_they_are_folded_again_after_it()
    {
        var plan = Plan(Read($$"""{ "command": "read shop.log", "output": {{Log}}, "keep": [ 1, -1 ] }, { "filter": "error" }, { "filter": "" }"""));
        Assert.Equal(new[] { "read shop.log", "08:00 start", "… 7 lines", "08:08 stop" }, Standing(plan, plan.Steps[1] - 0.01)[..4]);
        Assert.Equal(3, Standing(plan, plan.Steps[2] - 0.01).Count(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("… 7 lines", Standing(plan, plan.Steps[2] - 0.01));
        Assert.Equal(new[] { "read shop.log", "08:00 start", "… 7 lines", "08:08 stop", "" }, Standing(plan, 39));
    }

    // ------------------------------------------------------------------ problems, words

    [Theory]
    [InlineData("""{ "filter": "error" }""", "step 1: there is nothing to filter yet: a step before it has to print something.")]
    [InlineData("""{ "command": "a" }, { "filter": "error" }""", "step 2: there is nothing to filter yet: a step before it has to print something.")]
    [InlineData("""{ "command": "a", "output": ["b"], "filter": "b" }""", "step 1: \"filter\" is a step of its own: give the command and what it prints in a step before it.")]
    [InlineData("""{ "output": ["b"] }, { "filter": "0123456789012345678901234567890123456789012345678901234567890" }""", "step 2: \"filter\" is too long to be typed there (up to 60 letters).")]
    [InlineData("""{ "command": "a", "keep": [ 1 ] }""", "step 1: \"keep\" says which lines of the \"output\" (or \"outputFile\") stay, and there are none.")]
    [InlineData("""{ "output": ["a", "b"], "keep": [ 3 ] }""", "step 1: \"keep\": \"3\" is not in the output, which has 2 lines. For a number that is in a line, write more of the line.")]
    [InlineData("""{ "output": ["a", "b"], "keep": [ "2-4" ] }""", "step 1: \"keep\": \"2-4\" is not in the output, which has 2 lines.")]
    [InlineData("""{ "output": ["a", "b"], "keep": [ "-3" ] }""", "step 1: \"keep\": \"-3\" is not in the output, which has 2 lines. For a number that is in a line, write more of the line.")]
    [InlineData("""{ "output": ["a", "b"], "keep": [ "stat" ] }""", "step 1: \"keep\": no line of the output has \"stat\" in it.")]
    [InlineData("""{ "output": ["a", "b"], "keep": [ " " ] }""", "step 1: one of \"keep\" is empty: write the number of a line (\"7\"), some lines (\"12-14\"), or words that are in a line.")]
    [InlineData("""{ "at": 2 }""", "step 1 needs a \"command\", \"output\" or \"outputFile\" (or a \"filter\").")]
    public void What_is_wrong_is_told_with_what_to_write(string steps, string says) => Assert.Contains($"Scene 1: {says}", Read(steps).Validate());

    [Fact]
    public void A_focus_is_not_on_a_filter()
    {
        var c = Read($$"""{ "output": {{Log}} }, { "filter": "error" }""", "\"focus\": [ { \"step\": 2 } ],");
        Assert.Contains("Scene 1: a focus is on lines that a program printed: its \"step\" is the one that printed them, not the filter.", c.Validate());
        Assert.Throws<InvalidDataException>(() => Read("""{ "output": ["a"], "keep": [ { "line": 1 } ] }"""));
    }

    [Fact]
    public void The_words_for_those_who_cannot_see_it_and_the_article_tell_what_stays()
    {
        var scene = Read($$"""{ "command": "read shop.log", "output": {{Log}}, "keep": [ 1, "refused" ] }, { "filter": "error" }""").Scenes[0];
        Assert.Equal("In a terminal, read shop.log prints 08:00 start, 08:05 error order 4 was refused; then the filter \"error\" leaves 3 of 9 lines.", SceneWords.For(scene));
        Assert.Equal(new[]
        {
            "> read shop.log", "08:00 start", "… 4 lines", "08:05 error order 4 was refused", "… 3 lines",
            "", "Filter \"error\": 3 of 9 lines", "08:02 ERROR order 2 has no address", "08:05 error order 4 was refused", "08:07 retry after error",
        }, TerminalText.Written(scene));
        // As they are written, they are read again.
        var again = VideoComposition.FromJson(Read($$"""{ "output": {{Log}}, "keep": [ 1, "2-3" ] }, { "filter": "error" }""").ToJson()).Scenes[0];
        Assert.Equal(new[] { "1", "2-3" }, again.Steps[0].Keep);
        Assert.Equal("error", again.Steps[1].Filter);
    }

    // ------------------------------------------------------------------ the picture

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public async Task The_window_shows_the_bar_and_the_marks_and_the_lines_close_up(string theme)
    {
        var c = Read($$"""{ "command": "read shop.log", "output": {{Log}} }, { "filter": "error", "at": 4 }""", $"\"theme\": \"{theme}\",");
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        var filter = Assert.Single(t.Lesson(0)!.Filters);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        // The edge of a mark: amber on dark, brown on light.
        bool Edge(byte rr, byte g, byte b) => theme == "dark" ? rr > 235 && g is > 175 and < 205 && b < 60 : rr is > 165 and < 195 && g is > 115 and < 145 && b < 40;
        int Marks(byte[] frame) => Pixels(frame, 1280, 720, Edge);
        int before = Marks(await r.RenderAsync((int)((filter.Start - 0.2) * 15))), lit = Marks(await r.RenderAsync((int)((filter.Fold - 0.05) * 15))), after = Marks(await r.RenderAsync((int)((filter.Fold + 2) * 15)));
        Assert.True(lit > before + 120, $"{before} before, {lit} with the marks");
        Assert.True(after > before + 120, $"{before} before, {after} at the end");
    }

    private static int Pixels(byte[] frame, int width, int height, Func<byte, byte, byte, bool> what)
    {
        int n = 0;
        for (int i = 0; i + 3 < Math.Min(frame.Length, width * height * 4); i += 4) if (what(frame[i + 2], frame[i + 1], frame[i])) n++;
        return n;
    }
}
