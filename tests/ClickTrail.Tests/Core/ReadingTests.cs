using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What is said for each written word of a narration, how long that takes, and which word each thought begins with.</summary>
public sealed class ReadingTests
{
    private static readonly VoiceLayer Voice = new() { Pronounce = new() { ["SQL"] = "sequel", ["C#"] = "C sharp", ["Visual Desk"] = "vizh wul desk", ["2>&1"] = "two and one", ["corp.example.com"] = "corp dot example dot com" } };

    private static Reading Of(string narration)
    {
        string Say(string part) => Voice.ForSpeech(part, null, null);
        return Reading.Of(narration, Say, SpeechPhrasing.Thoughts(Say(VoiceMarks.Read(narration, 1).Text)).Select((t, k) => new SpokenThought(t.Text, k)).ToList());
    }

    /// <summary>Each written word with what is said for it when that is something else, and "|" before the word that a thought begins with.</summary>
    private static string Shown(string narration)
    {
        var r = Of(narration);
        var words = VoiceMarks.WordList(narration);
        Assert.Equal(words.Count, r.Said.Select(s => s.Written).Distinct().Count());
        Assert.Equal(r.Said.Select(s => s.Written), r.Said.Select(s => s.Written).Order());
        // A thought begins with all that is said for a word, not in the middle of it.
        Assert.All(r.Begins, b => Assert.Equal(b, r.First(r.Said[b].Written)));
        return string.Join(' ', words.Select((w, i) =>
        {
            var said = string.Join(' ', r.Said.Where(s => s.Written == i).Select(s => s.Text));
            return (r.Begins.Any(b => b > 0 && r.Said[b].Written == i) ? "| " : "") + w.Text + (said == w.Text ? "" : "{" + said + "}");
        }));
    }

    [Theory]
    [InlineData("The mark `2>&1` sends the errors there too. Port 5001 is open on 0.0.0.0:5001 for all of us.",
        "The mark 2>&1{two and one} sends the errors there too. | Port 5001 is open on 0.0.0.0:5001 for all of us.")]
    [InlineData("We write C# with SQL in Visual Desk now. The page is https://corp.example.com:8443/status here.",
        "We write C#{C sharp} with SQL{sequel} in Visual{vizh wul} Desk{desk} now. | The page is https://corp.example.com:8443/status{https://corp dot example dot com:8443/status} here.")]
    // Code is said with the names of its signs.
    [InlineData("The *fast* way to count is `i++` here. [slow]We use `ping -n 4` for the test.[/slow]", "The fast way to count is i++{i plus plus} here. | We use ping -n{minus n} 4 for the test.")]
    // Pauses are marked, and short sentences are said in one go.
    [InlineData("Look at line 4. [pause] It says 0% loss. That is good. [pause 2] We go on with the next one.", "Look at line 4. | It says 0% loss. That is good. | We go on with the next one.")]
    [InlineData("We wait here [pause 1] and then we go on.", "We wait here | and then we go on.")]
    // A sentence with a small letter begins a thought, or is said with a capital letter.
    [InlineData("All of it is built with one command. dotnet build reads the file. Practice one. ren gives a file a new name.",
        "All of it is built with one command. | dotnet build reads the file. | Practice one. ren{Ren} gives a file a new name.")]
    [InlineData("We do it now. `git` shows it. %1 is the name.", "We do it now. git{Git} shows it. %1 is the name.")]
    // Pictures between the words are not said. After the end of a sentence they come with the next thought, before it with this one.
    [InlineData("That is very good 👍 work. 🎉 Now we open the next file. It is the last one 😀.", "That is very good 👍{} work. | 🎉{} Now we open the next file. | It is the last one{one.} 😀.{}")]
    [InlineData("🎉 Now we open it.", "🎉{} Now we open it.")]
    [InlineData("Word", "Word")]
    public void Each_written_word_has_what_is_said_for_it(string narration, string shown) => Assert.Equal(shown, Shown(narration));

    [Fact]
    public void Words_that_are_only_said_together_are_shared()
    {
        // A name of two words that is said as three, and the end of a thought in the middle of what cannot be laid beside each other.
        string Say(string part) => part switch { "Alpha" => "alpha", "Beta" => "beta", "Alpha Beta." => "one two three.", _ => part };
        var r = Reading.Of("Use Alpha Beta. Then go.", Say, new SpokenThought[] { new("Use one two three.", 0), new("Then go.", 2) });
        Assert.Equal(new[] { ("Use", 0), ("one", 1), ("two", 1), ("three.", 2), ("Then", 3), ("go.", 4) }, r.Said.Select(s => (s.Text, s.Written)));
        Assert.Equal(new[] { 0, 4 }, r.Begins);
        // Nothing is the same: what is written before the end of the sentence was said before the pause.
        r = Reading.Of("Eins zwei drei. Vier fünf.", s => s, new SpokenThought[] { new("One two.", 0), new("Four five six seven.", 2) });
        Assert.Equal(new[] { 0, 1, 2, 3, 3, 4, 4 }, r.Said.Select(s => s.Written));
        Assert.Equal("Four", r.Said[r.Begins[1]].Text);
        // More is said than is written, before the first word and after the last.
        r = Reading.Of("Go on.", s => s, new SpokenThought[] { new("Well, go on.", 0), new("Please.", 1) });
        Assert.Equal(new[] { 0, 0, 1, 1 }, r.Said.Select(s => s.Written));
        Assert.Equal(new[] { 0, 3 }, r.Begins);
    }

    [Fact]
    public void A_pause_is_looked_for_where_the_voice_makes_one()
    {
        // Not at a shortened word, and the end of a thought is an end whatever comes next.
        var r = Of("It takes approx. five minutes, or more... maybe. ping asks \"who?\" and waits.");
        Assert.Equal(new[] { ("approx.", 0.0), ("minutes,", 0.8), ("more...", 1.6), ("maybe.", 1.6), ("\"who?\"", 1.6), ("waits.", 1.6) }, r.Said.Where(s => s.Text.Any(char.IsPunctuation)).Select(s => (s.Text, s.Pause)));
        Assert.Equal(2, r.Begins.Count);
        // The word before a pause is drawn out.
        Assert.Equal(Reading.Syllables("approx.") + 0.3, r.Said[2].Lasts, 6);
        Assert.Equal(Reading.Syllables("maybe.") + 1.8, r.Said.Single(s => s.Text == "maybe.").Lasts, 6);
    }

    [Theory]
    [InlineData("menu", 2)]
    [InlineData("0", 2)]
    [InlineData("17", 3)]
    [InlineData("56", 3)]
    [InlineData("70", 3)]
    [InlineData("254", 6)]              // two hundred fifty-four
    [InlineData("1981", 7)]             // nineteen hundred eighty-one
    [InlineData("5001", 4)]             // five thousand one
    [InlineData("1,024", 6)]            // one thousand twenty-four
    [InlineData("3.5", 3)]              // three point five
    [InlineData("10.20.56.38", 12)]     // ten point twenty point fifty-six point thirty-eight
    [InlineData("192.168.178.24", 19)]  // one hundred ninety-two point one six eight point one seven eight point twenty-four
    [InlineData("007", 6)]
    [InlineData("50%", 4)]              // fifty percent
    [InlineData("x=y*2", 8)]            // ex equals why asterisk two
    [InlineData("a/b", 3)]
    [InlineData("TCP", 3)]
    [InlineData("www", 9)]
    [InlineData("café", 2)]
    [InlineData("-", 0)]
    [InlineData("(", 0)]
    public void Numbers_and_signs_take_as_long_as_they_are_said(string word, double syllables) => Assert.Equal(syllables, Reading.Syllables(word), 6);
}
