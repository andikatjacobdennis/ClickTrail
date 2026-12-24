using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Settings;
using ClickTrail.Presentation.Services;
using Xunit;

namespace ClickTrail.Tests.Presentation;

public class ThemeServiceTests
{
    [Theory]
    [InlineData(UiStyle.Classic, ThemePreference.Dark, true, ThemeVariant.Classic)]
    [InlineData(UiStyle.Classic, ThemePreference.System, true, ThemeVariant.Classic)]
    [InlineData(UiStyle.Modern, ThemePreference.Light, true, ThemeVariant.ModernLight)]
    [InlineData(UiStyle.Modern, ThemePreference.Dark, false, ThemeVariant.ModernDark)]
    [InlineData(UiStyle.Modern, ThemePreference.System, true, ThemeVariant.ModernDark)]
    [InlineData(UiStyle.Modern, ThemePreference.System, false, ThemeVariant.ModernLight)]
    public void Resolve_picks_the_expected_variant(UiStyle style, ThemePreference pref, bool systemDark, ThemeVariant expected)
        => Assert.Equal(expected, ThemeService.Resolve(style, pref, systemDark));

    private static ResourceDictionary Load(Uri uri)
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        return new ResourceDictionary { Source = uri };
    }

    private static HashSet<string> Keys(ResourceDictionary d) => d.Keys.OfType<string>().ToHashSet();

    [Fact]
    public void Every_palette_defines_the_same_brushes()
    {
        StaTest.Run(() =>
        {
            var classic = Keys(Load(ThemeService.DictionariesFor(ThemeVariant.Classic).Palette));
            foreach (var v in new[] { ThemeVariant.ModernLight, ThemeVariant.ModernDark, ThemeVariant.Contrast })
            {
                var other = Keys(Load(ThemeService.DictionariesFor(v).Palette));
                Assert.True(classic.SetEquals(other), $"{v} palette keys differ: " +
                    string.Join(", ", classic.Except(other).Concat(other.Except(classic))));
            }
        });
    }

    [Fact]
    public void Modern_metrics_define_every_classic_key()
    {
        // Modern may define more: it also tightens the built-in control sizes of the modern look (compact theme).
        StaTest.Run(() =>
        {
            var classic = Keys(Load(ThemeService.DictionariesFor(ThemeVariant.Classic).Metrics));
            var modern = Keys(Load(ThemeService.DictionariesFor(ThemeVariant.ModernLight).Metrics));
            Assert.True(classic.IsSubsetOf(modern), "missing from modern: " + string.Join(", ", classic.Except(modern)));
        });
    }

    [Fact]
    public void Dark_palette_keeps_text_readable_on_its_backgrounds()
    {
        StaTest.Run(() =>
        {
            var dark = Load(ThemeService.DictionariesFor(ThemeVariant.ModernDark).Palette);
            // WCAG 2 relative luminance (linearised sRGB).
            static double Lin(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            static double Lum(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
            double Contrast(string fg, string bg)
            {
                double a = Lum(((SolidColorBrush)dark[fg]).Color), b = Lum(((SolidColorBrush)dark[bg]).Color);
                return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            }
            Assert.True(Contrast("ReviewTextBrush", "ReviewBackgroundBrush") > 7);
            Assert.True(Contrast("ToolbarTextBrush", "ToolbarBackgroundBrush") > 7);
            Assert.True(Contrast("ReviewLinkBrush", "ReviewBackgroundBrush") > 4.5);
            Assert.True(Contrast("ReviewMutedTextBrush", "ReviewBackgroundBrush") > 4.5);
        });
    }
}
