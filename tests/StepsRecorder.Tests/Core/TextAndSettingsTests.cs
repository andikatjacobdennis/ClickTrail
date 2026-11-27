using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.Text;
using Xunit;

namespace StepsRecorder.Tests.Core;

public class StepTextTests
{
    private static RecordedStep Step(ActionKind kind, string? target = "Save", string? app = "Example Editor") => new()
    {
        Number = 1, Action = kind, TargetName = target, ApplicationName = app, WindowTitle = "Untitled - Example Editor",
    };

    [Fact]
    public void Describes_clicks_like_the_spec_examples()
    {
        Assert.Equal("User left-clicked “Save” in Example Editor", StepText.Describe(Step(ActionKind.LeftClick)));
        Assert.Equal("User right-clicked in File Explorer", StepText.Describe(Step(ActionKind.RightClick, null, "File Explorer")));
        Assert.Equal("User double-clicked “Save” in Example Editor", StepText.Describe(Step(ActionKind.DoubleClick)));
    }

    [Fact]
    public void Describes_shortcuts_and_repeats()
    {
        var s = Step(ActionKind.KeyPress, null);
        s.KeyChord = "Ctrl+S";
        Assert.Equal("User pressed Ctrl+S in Example Editor", StepText.Describe(s));
        s.KeyChord = "Down";
        s.RepeatCount = 3;
        Assert.Equal("User pressed Down 3 times in Example Editor", StepText.Describe(s));
    }

    [Fact]
    public void Falls_back_to_window_title_then_process()
    {
        var s = Step(ActionKind.LeftClick, null, null);
        Assert.Equal("User left-clicked in Untitled - Example Editor", StepText.Describe(s));
        s.WindowTitle = null;
        s.ProcessName = "editor.exe";
        Assert.Equal("User left-clicked in editor.exe", StepText.Describe(s));
        s.ProcessName = null;
        Assert.Equal("User left-clicked", StepText.Describe(s));
    }

    [Fact]
    public void Headings()
    {
        Assert.Equal("Click “File”", StepText.Heading(Step(ActionKind.LeftClick, "File")));
        Assert.Equal("Right-click in Example Editor", StepText.Heading(Step(ActionKind.RightClick, null)));
        Assert.Equal("Add comment", StepText.Heading(Step(ActionKind.Comment, null)));
        var k = Step(ActionKind.KeyPress, null);
        k.KeyChord = "Ctrl+S";
        Assert.Equal("Press Ctrl+S", StepText.Heading(k));
    }

    [Theory]
    [InlineData(ScreenshotStatus.Disabled, "turned off")]
    [InlineData(ScreenshotStatus.Expired, "most recent")]
    [InlineData(ScreenshotStatus.Dropped, "busy")]
    [InlineData(ScreenshotStatus.Failed, "could not be captured")]
    public void Explains_missing_screenshots(ScreenshotStatus status, string fragment)
    {
        var s = Step(ActionKind.LeftClick);
        s.ScreenshotStatus = status;
        Assert.Contains(fragment, StepText.ScreenshotUnavailableReason(s));
    }
}

public class UntrustedTextTests
{
    [Fact]
    public void Removes_bidi_overrides_zero_width_and_control_characters()
    {
        string evil = "Invoice" + (char)0x202E + "fdp.exe" + (char)0x200B + "\u0007";
        Assert.Equal("Invoicefdp.exe", UntrustedText.SingleLine(evil));
    }

    [Fact]
    public void Collapses_whitespace_and_newlines_in_single_line_values()
    {
        Assert.Equal("a b c", UntrustedText.SingleLine("  a\r\n\tb   c  "));
        Assert.Null(UntrustedText.SingleLine(" \t\n "));
    }

    [Fact]
    public void Truncates_without_splitting_surrogate_pairs()
    {
        var s = string.Concat(Enumerable.Repeat("😀", 50));
        var r = UntrustedText.SingleLine(s, 21)!;
        Assert.EndsWith("…", r);
        Assert.True(r.Length <= 21);
        Assert.False(char.IsHighSurrogate(r[^2]));
    }

    [Fact]
    public void Multiline_keeps_line_breaks_and_normalises_them()
    {
        Assert.Equal("one\ntwo\n\nthree", UntrustedText.Multiline("one\r\ntwo\r\rthree\n\n"));
    }
}

public class ScreenshotRetentionTests
{
    private static List<RecordedStep> Steps(int n) => Enumerable.Range(1, n).Select(i => new RecordedStep
    {
        Number = i, ScreenshotFile = $"img/{i:D4}.png", ScreenshotStatus = ScreenshotStatus.Captured, Description = "d" + i,
    }).ToList();

    [Fact]
    public void Keeps_only_the_most_recent_screenshots_and_preserves_descriptions()
    {
        var steps = Steps(5);
        var released = ScreenshotRetention.Apply(steps, 3);
        Assert.Equal(new[] { "img/0001.png", "img/0002.png" }, released);
        Assert.Equal(new[] { ScreenshotStatus.Expired, ScreenshotStatus.Expired, ScreenshotStatus.Captured, ScreenshotStatus.Captured, ScreenshotStatus.Captured },
            steps.Select(s => s.ScreenshotStatus));
        Assert.All(steps, s => Assert.StartsWith("d", s.Description));
        Assert.Null(steps[0].ScreenshotFile);
    }

    [Fact]
    public void Steps_without_screenshots_do_not_count()
    {
        var steps = Steps(3);
        steps.Insert(1, new RecordedStep { Number = 9, ScreenshotStatus = ScreenshotStatus.Disabled });
        Assert.Empty(ScreenshotRetention.Apply(steps, 3));
    }

    [Fact]
    public void Nothing_released_when_under_the_limit() => Assert.Empty(ScreenshotRetention.Apply(Steps(2), 25));
}

public class SettingsTests
{
    [Fact]
    public void Defaults_match_the_reference()
    {
        var s = new RecorderSettings();
        Assert.True(s.EnableScreenCapture);
        Assert.Equal(25, s.RecentScreenCaptureCount);
        Assert.Null(s.OutputLocation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(-5)]
    public void Rejects_out_of_range_capture_counts(int count)
    {
        var svc = new InMemorySettingsService();
        Assert.NotEmpty(svc.TryUpdate(new RecorderSettings { RecentScreenCaptureCount = count }));
        Assert.Equal(25, svc.Current.RecentScreenCaptureCount);
    }

    [Theory]
    [InlineData("relative\\file.zip")]
    [InlineData("C:\\definitely-missing-folder-7f3a\\x.zip")]
    [InlineData("C:\\Windows\\x.txt")]
    public void Rejects_invalid_output_locations(string path)
    {
        Assert.NotEmpty(SettingsValidator.Validate(new RecorderSettings { OutputLocation = path }));
    }

    [Fact]
    public void Accepts_valid_settings_and_raises_change()
    {
        var svc = new InMemorySettingsService();
        RecorderSettings? changed = null;
        svc.Changed += (_, s) => changed = s;
        var path = Path.Combine(Path.GetTempPath(), "Recording.md");
        Assert.Empty(svc.TryUpdate(new RecorderSettings { OutputLocation = path, EnableScreenCapture = false, RecentScreenCaptureCount = 1 }));
        Assert.NotNull(changed);
        Assert.False(svc.Current.EnableScreenCapture);
        Assert.Equal(Path.GetFullPath(path), svc.Current.OutputLocation);
    }
}
