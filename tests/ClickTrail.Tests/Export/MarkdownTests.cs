using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Export;
using Xunit;

namespace ClickTrail.Tests.Export;

internal static class SampleSessions
{
    public static readonly DateTimeOffset Start = new(2026, 1, 15, 10, 30, 0, TimeSpan.FromHours(5.5));

    public static RecordingSession ThreeSteps()
    {
        var s = new RecordingSession
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            StartedAt = Start,
            EndedAt = Start.AddSeconds(102),
            OperatingSystem = "Windows 10.0.26200",
        };
        s.Steps.Add(new RecordedStep
        {
            Number = 1, Action = ActionKind.LeftClick, Timestamp = Start.AddSeconds(4), Elapsed = TimeSpan.FromSeconds(4),
            ApplicationName = "Example Editor", WindowTitle = "Example Editor", TargetName = "File", TargetControlType = "menu item",
            Description = "User left-clicked “File” in Example Editor", ScreenshotFile = "img/0001.png", ScreenshotStatus = ScreenshotStatus.Captured,
        });
        s.Steps.Add(new RecordedStep
        {
            Number = 2, Action = ActionKind.Comment, Timestamp = Start.AddSeconds(12), Elapsed = TimeSpan.FromSeconds(12),
            Description = "User comment", Comment = "The expected option is missing.", ScreenshotFile = "img/0002.png",
            ScreenshotStatus = ScreenshotStatus.Captured,
        });
        s.Steps.Add(new RecordedStep
        {
            Number = 3, Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", Timestamp = Start.AddSeconds(20), Elapsed = TimeSpan.FromSeconds(20),
            ApplicationName = "Example Editor", WindowTitle = "Untitled - Example Editor", Description = "User pressed Ctrl+S in Example Editor",
            ScreenshotStatus = ScreenshotStatus.Expired,
        });
        return s;
    }
}

public class MarkdownDocumentTests
{
    [Fact]
    public void Produces_the_expected_document()
    {
        var md = MarkdownDocumentWriter.Write(SampleSessions.ThreeSteps(), new HashSet<int> { 1, 2 });
        var expected = string.Join("\n", new[]
        {
            "# Recorded Steps",
            "",
            "- Started: 2026-01-15T10:30:00+05:30",
            "- Duration: 00:01:42",
            "- Operating system: Windows 10.0.26200",
            "- Steps: 3",
            "- Steps without a screenshot: 1",
            "",
            "## Step 1 — Click “File”",
            "",
            "**Action:** User left-clicked “File” in Example Editor.",
            "",
            "[![Screenshot for step 1](screenshots/step-0001.png)](screenshots/step-0001.png)",
            "",
            "[Open screenshot](screenshots/step-0001.png)",
            "",
            "**Additional details**",
            "",
            "- Time: 10:30:04",
            "- Application: Example Editor",
            "- UI element: “File” (menu item)",
            "",
            "## Step 2 — Add comment",
            "",
            "**Comment:** The expected option is missing.",
            "",
            "[![Screenshot for step 2](screenshots/step-0002.png)](screenshots/step-0002.png)",
            "",
            "[Open screenshot](screenshots/step-0002.png)",
            "",
            "**Additional details**",
            "",
            "- Time: 10:30:12",
            "",
            "## Step 3 — Press Ctrl+S",
            "",
            "**Action:** User pressed Ctrl+S in Example Editor.",
            "",
            "*No screenshot is available for this step.* This screenshot was not kept because only the most recent screenshots are stored (see Settings).",
            "",
            "**Additional details**",
            "",
            "- Time: 10:30:20",
            "- Application: Example Editor",
            "- Window: Untitled - Example Editor",
            "- Keys: Ctrl+S",
            "",
        });
        Assert.Equal(expected, md);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        var a = MarkdownDocumentWriter.Write(SampleSessions.ThreeSteps(), new HashSet<int> { 1, 2 });
        var b = MarkdownDocumentWriter.Write(SampleSessions.ThreeSteps(), new HashSet<int> { 2, 1 });
        Assert.Equal(a, b);
        Assert.DoesNotContain("\r", a);
    }

    [Fact]
    public void Missing_screenshots_never_produce_links()
    {
        var md = MarkdownDocumentWriter.Write(SampleSessions.ThreeSteps(), new HashSet<int>());
        Assert.DoesNotContain("](screenshots/", md);
        Assert.Equal(3, Regex.Matches(md, @"\*No screenshot is available for this step\.\*").Count);
    }

    [Fact]
    public void Links_are_relative_with_forward_slashes_and_no_embedded_data()
    {
        var md = MarkdownDocumentWriter.Write(SampleSessions.ThreeSteps(), new HashSet<int> { 1, 2 });
        foreach (Match m in Regex.Matches(md, @"\]\(([^)]*)\)"))
        {
            var target = m.Groups[1].Value;
            Assert.Matches(@"^screenshots/step-\d{4}\.png$", target);
        }
        Assert.DoesNotContain("data:", md);
        Assert.DoesNotContain("base64", md);
        Assert.DoesNotContain(":\\", md);
        Assert.DoesNotContain("<", md.Replace("\\<", ""));
    }

    [Fact]
    public void Multiline_comments_become_block_quotes()
    {
        var s = SampleSessions.ThreeSteps();
        s.Steps[1].Comment = "First line\n\n- not a list\n1. not ordered";
        var md = MarkdownDocumentWriter.Write(s, new HashSet<int>());
        Assert.Contains("**Comment:**\n\n> First line\n>\n> \\- not a list\n> 1\\. not ordered\n", md);
    }

    [Fact]
    public void Steps_after_midnight_include_the_date()
    {
        var s = SampleSessions.ThreeSteps();
        s.StartedAt = new DateTimeOffset(2026, 1, 15, 23, 59, 50, TimeSpan.FromHours(5.5));
        s.Steps[0].Timestamp = s.StartedAt.AddSeconds(20);
        var md = MarkdownDocumentWriter.Write(s, new HashSet<int>());
        Assert.Contains("- Time: 2026-01-16 00:00:10", md);
        Assert.Contains("- Started: 2026-01-15T23:59:50+05:30", md);
    }
}

public class MarkdownEscapingTests
{
    [Theory]
    [InlineData("*bold* _it_", @"\*bold\* \_it\_")]
    [InlineData("[link](http://x)", @"\[link\](http://x)")]
    [InlineData("<script>alert(1)</script>", @"\<script\>alert(1)\</script\>")]
    [InlineData("a|b", @"a\|b")]
    [InlineData("~~strike~~", @"\~\~strike\~\~")]
    [InlineData("`code`", @"\`code\`")]
    [InlineData("&copy;", @"\&copy;")]
    [InlineData("$x$", @"\$x\$")]
    [InlineData("# not heading", @"\# not heading")]
    [InlineData(@"back\slash", @"back\\slash")]
    [InlineData("![img](x.png)", @"\!\[img\](x.png)")]
    public void Escapes_inline_markup(string input, string expected) => Assert.Equal(expected, MarkdownText.Inline(input));

    [Fact]
    public void Newlines_and_controls_in_single_line_fields_are_flattened()
    {
        Assert.Equal("Title line two", MarkdownText.Inline("Title\r\nline\ttwo"));
    }

    [Fact]
    public void Unicode_is_preserved()
    {
        Assert.Equal("Ελληνικά 日本語 😀 “quotes”", MarkdownText.Inline("Ελληνικά 日本語 😀 “quotes”"));
    }

    [Theory]
    [InlineData("- item", @"\- item")]
    [InlineData("+ item", @"\+ item")]
    [InlineData("1. item", @"1\. item")]
    [InlineData("12) item", @"12\) item")]
    [InlineData("> quote", @"\> quote")]
    [InlineData("===", @"\===")]
    [InlineData("    code", "code")]
    [InlineData("a - b", "a - b")]
    public void Escapes_block_markers_at_line_start(string input, string expected) =>
        Assert.Equal(expected, Assert.Single(MarkdownText.Lines(input)));
}

public class ExportNamingTests
{
    [Theory]
    [InlineData("Recording", "Recording")]
    [InlineData("My Recording 2026", "My Recording 2026")]
    [InlineData("CON", "_CON")]
    [InlineData("lpt1.txt", "_lpt1.txt")]
    [InlineData("..", "Recording")]
    [InlineData("...name...", "name")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j")]
    [InlineData("", "Recording")]
    [InlineData("  trailing. ", "trailing")]
    [InlineData("Ünïcödé 録画", "Ünïcödé 録画")]
    [InlineData("«\u00A0Menu\u00A0»\u202F: ouvrir", "« Menu » _ ouvrir")]
    public void Produces_safe_names(string input, string expected) => Assert.Equal(expected, ExportNaming.SafeName(input));

    [Fact]
    public void Screenshot_paths_are_deterministic() =>
        Assert.Equal("screenshots/step-0042.png", ExportNaming.ScreenshotRelativePath(42));

    [Fact]
    public void Path_traversal_is_refused()
    {
        var root = Path.Combine(Path.GetTempPath(), "export-root");
        Assert.Throws<InvalidOperationException>(() => ExportNaming.EnsureInside(root, Path.Combine(root, "..", "evil.md")));
        Assert.EndsWith("ok.md", ExportNaming.EnsureInside(root, Path.Combine(root, "ok.md")));
    }

    [Fact]
    public void Default_name_uses_session_start() =>
        Assert.Equal("Recording_20260115_1030", ExportNaming.DefaultRecordingName(SampleSessions.Start));
}
