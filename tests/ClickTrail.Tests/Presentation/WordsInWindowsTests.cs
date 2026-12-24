using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>What the windows need for other languages: rows that wrap, names of keys, letters for Alt, and the choice of the language.</summary>
public sealed class WordsInWindowsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose()
    {
        AppWords.Try((string?)null);
        MadeUpWords.UseChosen();
        _dir.Dispose();
    }

    // ------------------------------------------------------------------ rows

    [Fact]
    public void What_has_no_room_in_a_row_goes_into_the_next_one() => StaTest.Run(() =>
    {
        static Border Thing(double width, double height = 20, double left = 0) => new() { Width = width, Height = height, Margin = new Thickness(left, 0, 0, 0) };
        static string Places(InRows rows, double width)
        {
            rows.Measure(new Size(width, double.PositiveInfinity));
            rows.Arrange(new Rect(0, 0, width, rows.DesiredSize.Height));
            return string.Join(" ", rows.Children.Cast<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).Select(c => c.TranslatePoint(new Point(0, 0), rows)).Select(p => $"{p.X:0},{p.Y:0}")) + $" | {rows.DesiredSize.Width:0}x{rows.DesiredSize.Height:0}";
        }
        var rows = new InRows { Children = { Thing(100), Thing(50, 30, 8), Thing(60, 20, 8) } };
        // All in one row, each in its middle.
        Assert.Equal("0,5 108,0 166,5 | 226x30", Places(rows, 300));
        // The last one has no room: it begins the next row without the space that parted it from its neighbour.
        Assert.Equal("0,5 108,0 0,36 | 158x56", Places(rows, 200));
        Assert.Equal("0,0 0,26 58,31 | 118x56", Places(rows, 120));
        // What is hidden takes no room.
        rows.Children[1].Visibility = Visibility.Collapsed;
        Assert.Equal("0,0 108,0 | 168x20", Places(rows, 300));
        // Words that are wider than everything wrap.
        var words = new InRows { Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Words that are far too long for so little room" } } };
        words.Measure(new Size(90, double.PositiveInfinity));
        Assert.True(words.DesiredSize.Width <= 90 && words.DesiredSize.Height > 30, words.DesiredSize.ToString());
        // The last thing can take what is left of its row.
        var box = new Border { MinWidth = 60, Height = 20 };
        var form = new InRows { LastFills = true, Children = { Thing(100), box } };
        Places(form, 300);
        Assert.Equal(200, box.ActualWidth);
        Places(form, 150);
        Assert.Equal(150, box.ActualWidth);
    });

    // ------------------------------------------------------------------ keys

    [Fact]
    public void Keys_are_shown_with_what_stands_on_the_keyboard_and_kept_as_they_always_were()
    {
        Assert.Equal("Ctrl+Shift+Delete", KeyText.Shown("Ctrl+Shift+Delete"));
        AppWords.Try(t => t.StartsWith("Ctrl, Alt, ", StringComparison.Ordinal)
            ? "Strg, Alt, Umschalt, Win, Eingabe, Esc, Tab, Leertaste, Rücktaste, Entf, Einfg, Pos1, Ende, Bild auf, Bild ab, Links, Rechts, Oben, Unten, Menü, Num" : t == " or " ? " oder " : null);
        Assert.Equal("Strg+Umschalt+Entf", KeyText.Shown("Ctrl+Shift+Delete"));
        Assert.Equal("Strg+Y oder Strg+Umschalt+Z", KeyText.Shown("Ctrl+Y or Ctrl+Shift+Z"));
        Assert.Equal(new[] { "Strg++", "Bild auf", "Alt+Links", "Num *", "F5", "S", "Rücktaste" }, new[] { "Ctrl+Plus", "PageUp", "Alt+Left", "Multiply", "F5", "S", "Back" }.Select(k => KeyText.Shown(k)));
        // What is kept in the settings is the same in every language.
        Assert.Equal("Ctrl+Shift+Delete", KeyText.Of(System.Windows.Input.Key.Delete, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift));
        // Tips take keys however they are written: as they are kept, or as they are shown already.
        StaTest.Run(() =>
        {
            AppWords.Try(t => t.StartsWith("Ctrl, Alt, ", StringComparison.Ordinal) ? t.Replace("Ctrl", "Strg", StringComparison.Ordinal).Replace("Space", "Leertaste", StringComparison.Ordinal) : null);
            var button = new Button();
            string? Tipped(string keys) { Tip.SetShortcut(button, keys); return Tip.GetShortcut(button); }
            Assert.Equal(new[] { "Strg+Z", "Strg+Z", "Leertaste", "+", "Strg++", "Strg++", "" }, new[] { "Ctrl+Z", "Strg+Z", "Space", "Plus", "Ctrl+Plus", "Strg++", "" }.Select(Tipped));
        });
        // A list that lost a name would name every key wrongly: then the English names stay.
        AppWords.Try(t => t.StartsWith("Ctrl, Alt, ", StringComparison.Ordinal) ? "Strg, Alt" : null);
        Assert.Equal("Ctrl+Delete", KeyText.Shown("Ctrl+Delete"));
    }

    [Fact]
    public void The_letters_of_a_language_are_looked_at_in_every_window()
    {
        var marked = WordFile.Texts.Where(t => WordFile.Marks(t) == 1 && !t.Contains('{')).Take(3).ToList();
        string numbered = WordFile.Texts.First(t => WordFile.Marks(t) == 1 && t.Contains("{0}", StringComparison.Ordinal));
        WordFile Made(params string[] said) => new("nl", "Nederlands", marked.Append(numbered).Zip(said).ToDictionary(p => p.First, p => new WordForms(p.Second), StringComparer.Ordinal));
        var shown = marked.Append(numbered.Replace("{0}", "12", StringComparison.Ordinal)).ToList();
        Assert.Empty(AltLetters.Wrong(shown, [Made("_Aan", "_Bij", "_Cent", "_Dag {0}")]));
        Assert.Contains("Alt+B belongs to more than one thing", Assert.Single(AltLetters.Wrong(shown, [Made("_Aan", "_Bij", "_Cent", "_Boven {0}")])), StringComparison.Ordinal);
        // What is not translated keeps its English letter.
        char english = char.ToUpperInvariant(marked[0][WordFile.Mark(marked[0]) + 1]);
        Assert.Contains($"Alt+{english} ", Assert.Single(AltLetters.Wrong(shown.Take(2), [Made("", "_" + english)])), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the choice

    [Fact]
    public void The_language_is_chosen_in_the_settings_and_kept()
    {
        var settings = new InMemorySettingsService();
        var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.Null(page.SelectedLanguage);
        Assert.StartsWith("As the system (", page.Languages[0].Label, StringComparison.Ordinal);
        Assert.Equal(("en", "English"), (page.Languages[1].Value, page.Languages[1].Label));
        Assert.Equal(WordFile.Shipped.Order(StringComparer.Ordinal), page.Languages.Skip(2).Select(l => l.Value!).Where(WordFile.Shipped.Contains).Order(StringComparer.Ordinal));
        Assert.Contains(page.Languages, l => l.Label == "Português (Brasil)");

        page.SelectedLanguage = "de";
        Assert.Equal("From the next start of ClickTrail.", page.LanguageNote);
        page.OkCommand.Execute();
        Assert.Equal("de", settings.Current.Language);
        // It is there again, and English is a choice of its own: on a German computer it is not the same as "as the system".
        page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.Equal("de", page.SelectedLanguage);
        page.SelectedLanguage = "en";
        page.OkCommand.Execute();
        Assert.Equal("en", settings.Current.Language);

        // A preset is for others too: it brings no language, and leaves the one that is chosen.
        page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages(), presets: new PresetStore(_dir.Path));
        page.SelectedLanguage = "fr";
        page.SelectedGuideLanguage = "hi";
        page.SelectedPreset = page.Presets.First(p => p.Name == "Privacy first");
        page.ApplyPresetCommand.Execute();
        Assert.Equal(("fr", "hi"), (page.SelectedLanguage, page.SelectedGuideLanguage));
    }

    [Fact]
    public void New_guides_can_have_another_language_than_the_windows()
    {
        var settings = new InMemorySettingsService();
        var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.Null(page.SelectedGuideLanguage);
        Assert.Equal(new[] { "As the windows", "English" }, page.GuideLanguages.Take(2).Select(l => l.Label));
        Assert.Equal(WordFile.Shipped.Order(StringComparer.Ordinal), page.GuideLanguages.Skip(2).Select(l => l.Value!).Where(WordFile.Shipped.Contains).Order(StringComparer.Ordinal));
        page.SelectedGuideLanguage = "es";
        page.OkCommand.Execute();
        Assert.Equal((null, "es", "es"), (settings.Current.Language, settings.Current.GuideLanguage, settings.Current.LanguageOfGuides));
        Assert.Equal("es", new SettingsViewModel(settings, new FakeFiles(), new FakeMessages()).SelectedGuideLanguage);
    }

    [Fact]
    public void A_language_whose_file_is_gone_is_as_the_system()
    {
        var settings = new InMemorySettingsService();
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Language = "xx" }));
        Assert.Null(new SettingsViewModel(settings, new FakeFiles(), new FakeMessages()).SelectedLanguage);
    }

    [Fact]
    public void Settings_are_found_with_the_words_of_the_language()
    {
        AppWords.Try("de");
        var page = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), new FakeMessages()) { FindText = "kennwort" };
        Assert.Equal(3, page.SelectedPage);
        page.FindText = "language";
        Assert.Equal(0, page.SelectedPage);
    }
}
