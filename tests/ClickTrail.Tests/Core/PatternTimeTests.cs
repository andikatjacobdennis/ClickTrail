using System.Diagnostics;
using System.Text.RegularExpressions;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Texts that cannot be looked through in time: on a very busy computer, and with patterns that take for ever.</summary>
public sealed class PatternTimeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void A_search_whose_time_was_over_is_done_once_more()
    {
        int asked = 0;
        Assert.Equal("found", PatternTime.Twice(() => ++asked == 1 ? throw new RegexMatchTimeoutException() : "found", () => "all of it"));
        Assert.Equal("all of it", PatternTime.Twice<string>(() => { asked++; throw new RegexMatchTimeoutException(); }, () => "all of it"));
        Assert.Equal(4, asked);
        Assert.Throws<InvalidOperationException>(() => PatternTime.Twice<string>(() => throw new InvalidOperationException(), () => ""));
    }

    [Fact]
    public void A_text_that_cannot_be_looked_through_counts_as_private_as_a_whole()
    {
        // This pattern looks back, so only the slow way of looking can do it, and on these letters it would take years.
        string slow = "/(?<!x)(a+)+b/", letters = new('a', 60);
        var all = Assert.Single(SensitiveText.Find(letters, new[] { slow }));
        Assert.Equal((SensitiveKind.CustomTerm, 0, 60), (all.Kind, all.Start, all.Length));
        Assert.Equal("aaab", Of("so aaab it is", slow));
        Assert.Empty(SensitiveText.Find("nothing here", new[] { slow }));
    }

    [Fact]
    public void A_pattern_of_your_own_never_holds_the_program_up()
    {
        var clock = Stopwatch.StartNew();
        string own = @"/(\w+\s?)+:/";
        Assert.Empty(SensitiveText.Find("this is an ordinary sentence of a dozen words that does not have any colon at all in it", new[] { own }));
        Assert.Equal("The order of Contoso:", Of("The order of Contoso: 12 boxes", own));
        Assert.Equal("CASE-0042", Of("See CASE-0042.", @"/case-\d{4}/"));
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 5);
    }

    private static string Of(string text, string own) => Assert.Single(SensitiveText.Find(text, new[] { own })) is var f ? text.Substring(f.Start, f.Length) : "";

    [Theory]
    [InlineData(".")]      // a line of dots, as in a table of contents
    [InlineData("a-")]
    [InlineData("a ")]
    [InlineData("1 ")]
    [InlineData("A1")]     // a file written as letters
    [InlineData("अ")]
    [InlineData("अ. ")]
    [InlineData("\"a\":")]
    [InlineData("a@")]
    [InlineData(" ")]
    public void A_long_text_is_looked_through_quickly_whatever_is_in_it(string piece)
    {
        string text = string.Concat(Enumerable.Repeat(piece, 100_000 / piece.Length));
        SensitiveText.Find(text[..3_000]);
        var clock = Stopwatch.StartNew();
        var found = SensitiveText.Find(text);
        output.WriteLine($"{clock.ElapsedMilliseconds} ms, {found.Count} found");
        // Ten times as much as it takes on a quiet computer, and still far from the limit.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 8);
        Assert.DoesNotContain(found, f => f.Length == text.Length);
    }

    [Fact]
    public void Moves_of_a_state_diagram_with_very_many_blanks_are_read_quickly()
    {
        var clock = Stopwatch.StartNew();
        string blanks = new(' ', 20_000);
        var read = new AutomatonWork(new Automaton { Moves = { "even" + blanks + "-1->" + blanks + "odd", "odd" + blanks + "even", "a - " + blanks + "b" } });
        Assert.Equal(new[] { "even", "odd" }, read.States);
        Assert.Equal(2, read.Problems.Count);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 5);
    }

    [Fact]
    public void A_very_long_text_is_looked_through_to_its_end()
    {
        // One address in the first part, one across the place where the parts meet, one in what they share and one at the very end.
        var text = new string('.', 450_000).ToCharArray();
        void Put(int at) => " kim.lee@example.com ".CopyTo(0, text, at, 21);
        foreach (int at in new[] { 1_000, 199_990, 198_500, 449_970 }) Put(at);
        var found = SensitiveText.Find(new string(text));
        Assert.Equal(new[] { 1_001, 198_501, 199_991, 449_971 }, found.Select(f => f.Start));
        Assert.All(found, f => Assert.Equal((SensitiveKind.Email, 19), (f.Kind, f.Length)));
    }

    [Fact]
    public void The_names_of_this_computer_are_taken_out_of_a_text() =>
        Assert.Equal("[user] on [computer]: %USERPROFILE%\\Pictures, not Adam", PrivacyScanner.StripIdentity("Ada on DESK-7: C:\\Users\\Ada\\Pictures, not Adam", "Ada", "DESK-7", "C:\\Users\\Ada\\"));
}
