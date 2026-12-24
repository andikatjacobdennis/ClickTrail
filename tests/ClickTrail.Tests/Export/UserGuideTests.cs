using System.Text.RegularExpressions;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The user guide says what the program does: its commands with their options, and links that lead somewhere.</summary>
public sealed partial class UserGuideTests
{
    private static string Guide()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (Path.Combine(at.FullName, "docs", "USER-GUIDE.md") is var file && File.Exists(file)) return File.ReadAllText(file).ReplaceLineEndings("\n");
        throw new FileNotFoundException("docs/USER-GUIDE.md was not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"^ *ClickTrail (guide|video|language) ([a-z-]+)(.*)$", RegexOptions.Multiline)]
    private static partial Regex Line();

    [GeneratedRegex(@"\]\(#([^)]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^#{1,6} (.+)$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [Fact]
    public void Every_command_the_program_tells_about_is_in_the_user_guide_with_its_options()
    {
        var guide = Guide();
        int from = guide.IndexOf("## Command line", StringComparison.Ordinal), to = guide.IndexOf("\n## ", from + 5, StringComparison.Ordinal);
        var written = Line().Matches(guide[from..to]).GroupBy(m => m.Groups[1].Value + " " + m.Groups[2].Value).ToDictionary(g => g.Key, g => string.Join(" ", g.Select(m => m.Groups[3].Value)));
        // "versions … | restore …" on one line of the help is two commands.
        var help = VideoTools.Help.Replace("  |  ", "\nClickTrail video ") + "\n" + GuideTools.Help + "\n" + LanguageTools.Help;
        foreach (var group in Line().Matches(help).GroupBy(m => m.Groups[1].Value + " " + m.Groups[2].Value))
        {
            Assert.True(written.TryGetValue(group.Key, out var there), $"\"{group.Key}\" is not in the user guide's list of commands.");
            foreach (Match option in Regex.Matches(string.Join(" ", group.Select(m => m.Groups[3].Value)), "--[a-z-]+"))
                Assert.True(there!.Contains(option.Value, StringComparison.Ordinal), $"\"{group.Key}\" has {option.Value}, which the user guide does not say.");
        }
    }

    [Fact]
    public void Every_link_within_the_user_guide_leads_to_a_heading()
    {
        var guide = Guide();
        // A heading's address: small letters, without punctuation, with "-" for each space.
        var headings = Heading().Matches(guide).Select(m => Regex.Replace(Regex.Replace(m.Groups[1].Value.Trim().ToLowerInvariant(), @"[^\p{L}\p{N}\s_-]", ""), @"\s", "-")).ToHashSet(StringComparer.Ordinal);
        Assert.All(Link().Matches(guide), m => Assert.Contains(m.Groups[1].Value, headings));
    }
}
