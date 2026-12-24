using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Looks through the program's own files for windows that somebody forgot to make right for everybody.</summary>
public sealed class WindowSourcesTests
{
    private static string Presentation
    {
        get
        {
            for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
                if (Path.Combine(at.FullName, "src", "ClickTrail.Presentation") is var folder && Directory.Exists(folder)) return folder;
            throw new DirectoryNotFoundException("The program's own files were not found.");
        }
    }

    private static IEnumerable<(string Name, string Text)> Files(string kind) =>
        Directory.EnumerateFiles(Presentation, kind, SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && !f.Contains(@"\bin\", StringComparison.Ordinal))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    [Fact]
    public void Every_window_follows_the_size_of_text_of_the_system()
    {
        // (What marks a click on the screen has no words.)
        var windows = Files("*.cs").Where(f => Regex.IsMatch(f.Text, @"new Window\b|: Window\b") && f.Name != "ClickOverlayWindow.cs").ToList();
        Assert.True(windows.Count > 12, "Too few windows were found.");
        Assert.All(windows, w => Assert.True(Regex.IsMatch(w.Text, @"\bGrow\(|\bFit\(|\.Grows\(|TextSize\.ScaleKey"), w.Name + " makes a window that does not follow the size of text: use TextSize."));
        // The pages of the dialogs, and the windows that are written as XAML.
        var pages = Files("*.xaml").Where(f => f.Text.Contains("prism:Dialog.WindowStyle", StringComparison.Ordinal) || f.Text.StartsWith("<Window ", StringComparison.Ordinal)).ToList();
        Assert.True(pages.Count >= 6, "Too few pages were found.");
        Assert.All(pages, p => Assert.True(p.Text.Contains("{DynamicResource TextScale}", StringComparison.Ordinal), p.Name + " does not follow the size of text."));
    }

    [Fact]
    public void Every_text_of_the_windows_can_be_translated()
    {
        foreach (var (name, text) in Files("*.xaml"))
        {
            // What stands in the windows is given to be translated: {ctl:T '...'}. The program's name and the way a colour is written are the same everywhere.
            Assert.All(Regex.Matches(text, @"\b(?:Content|Text|Header|ToolTip|Title|Watermark|AutomationProperties\.Name|AutomationProperties\.HelpText|Tip\.Title)=""([^""{][^""]*)""").Select(m => m.Groups[1].Value)
                .Where(v => Regex.IsMatch(v, @"\p{L}{2,}") && v is not ("ClickTrail" or "#RRGGBB")), v => Assert.Fail($"{name}: \"{v}\" cannot be translated. Write {{ctl:T '{v}'}}."));
            Assert.All(Regex.Matches(text, @"<(\w+)[^<>]*>([^<>{}]*\p{L}{3,}[^<>{}]*)</").Where(m => m.Groups[1].Value is not ("FontFamily" or "TextFormattingMode")), m => Assert.Fail($"{name}: \"{m.Groups[2].Value.Trim()}\" cannot be translated."));
        }
    }

    [Fact]
    public void No_words_have_a_size_or_a_colour_that_only_some_can_read()
    {
        // Letters are sharp at every size only when the way they are drawn follows the size of text.
        Assert.All(Files("*.xaml"), f => Assert.DoesNotContain("TextFormattingMode=\"Display\"", f.Text, StringComparison.Ordinal));
        // Colours come from the looks, so that a contrast theme can change all of them. (In the video editor a video lies on black in every look.)
        foreach (var (name, text) in Files("*.xaml").Where(f => f.Name is not ("Colors.xaml" or "ModernLight.xaml" or "ModernDark.xaml" or "Contrast.xaml" or "StudioView.xaml")))
            Assert.All(Regex.Matches(text, "(?:Foreground|Background)=\"(#[0-9A-Fa-f]+|[A-Z][a-z]+)\"").Select(m => m.Groups[1].Value).Where(v => v is not "Transparent"),
                v => Assert.Fail($"{name} has the colour {v} of its own."));
    }
}
