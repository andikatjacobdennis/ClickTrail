using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Tests.Presentation;

/// <summary>Gives a window in a test the look that it has in the program.</summary>
internal static class Dressed
{
    /// <param name="light">Of a contrast theme: dark writing on a light ground, instead of light on dark.</param>
    public static void Dress(FrameworkElement host, ThemeVariant variant, bool light = false)
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var looks = host.Resources.MergedDictionaries;
        if (variant is ThemeVariant.ModernDark or ThemeVariant.ModernLight) looks.Add(From("PresentationFramework.Fluent;component/Themes/" + (variant == ThemeVariant.ModernDark ? "Fluent.Dark.xaml" : "Fluent.Light.xaml")));
        if (variant == ThemeVariant.Contrast)
        {
            // What a program gets while a contrast theme is on: the oldest controls of all, in the few colours of the theme.
            looks.Add(From("PresentationFramework.Classic;component/themes/classic.xaml"));
            looks.Add(light ? ContrastColours("#FFFAEF", "#3D3D3D", "#1C5E75", "#676767", "#903909", "#FFF5E3", "#202020") : ContrastColours("#202020", "#FFFFFF", "#75E9FC", "#A6A6A6", "#8EE3F0", "#263B50", "#FFFFFF"));
        }
        var (metrics, palette) = ThemeService.DictionariesFor(variant);
        looks.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        looks.Add(new ResourceDictionary { Source = metrics });
        looks.Add(new ResourceDictionary { Source = palette });
    }

    /// <summary>
    /// While a contrast theme is on, every control begins with the oldest look (WPF then takes its "classic" theme), also one with a style of its own. A
    /// test cannot change what they begin with, so here such styles are laid on top of the old ones. For a window that is laid out.
    /// </summary>
    public static void Settle(FrameworkElement host, ThemeVariant variant)
    {
        if (variant != ThemeVariant.Contrast) return;
        var plain = host.Resources.MergedDictionaries.First(d => d.Source?.OriginalString.Contains("PresentationFramework.Classic", StringComparison.Ordinal) == true);
        var known = plain.Values.OfType<Style>().ToHashSet();
        var made = new Dictionary<(Style? Own, Style Under), Style>();
        var done = new HashSet<Style>();
        for (int round = 0; round < 12; round++)
        {
            bool changed = false;
            foreach (var c in All(host).OfType<Control>().Where(c => !c.OverridesDefaultStyle).ToList())
            {
                if (Chain(c.Style).Any(known.Contains) || done.Contains(c.Style!) || Under(c.GetType()) is not { } under) continue;
                if (!made.TryGetValue((c.Style, under), out var style)) done.Add(made[(c.Style, under)] = style = c.Style is { } own ? On(own, under) : under);
                c.Style = style;
                changed = true;
            }
            if (!changed) return;
            host.UpdateLayout();
        }

        // (The button of the old look is written for all buttons, and a style can only be laid on one that is for as much or more.)
        Style? Under(Type? type) { for (; type is not null && type != typeof(Control); type = type.BaseType) if (plain[type] is Style s) return s; return null; }
        static IEnumerable<Style> Chain(Style? s) { for (; s is not null; s = s.BasedOn) yield return s; }
        static Style On(Style own, Style under)
        {
            var basis = under;
            while (basis is not null && !basis.TargetType.IsAssignableFrom(own.TargetType)) basis = basis.BasedOn;
            var style = new Style(own.TargetType, own.BasedOn is { } more ? On(more, under) : basis);
            foreach (var s in own.Setters) style.Setters.Add(s is Setter x ? new Setter(x.Property, x.Value, x.TargetName) : s);
            foreach (var t in own.Triggers) style.Triggers.Add(t);
            foreach (var key in own.Resources.Keys) style.Resources[key] = own.Resources[key];
            return style;
        }
        static IEnumerable<DependencyObject> All(DependencyObject o)
        {
            yield return o;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var x in All(VisualTreeHelper.GetChild(o, i))) yield return x;
        }
    }

    private static ResourceDictionary From(string place) => new() { Source = new Uri("pack://application:,,,/" + place) };

    private static ResourceDictionary ContrastColours(string ground, string text, string link, string off, string chosen, string onChosen, string button)
    {
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        var made = new ResourceDictionary();
        void Set(string hex, params (ResourceKey Colour, ResourceKey Brush)[] keys)
        {
            foreach (var (colour, brush) in keys)
            {
                made[colour] = C(hex);
                var b = new SolidColorBrush(C(hex));
                b.Freeze();
                made[brush] = b;
            }
        }
        Set(ground, (SystemColors.ControlColorKey, SystemColors.ControlBrushKey), (SystemColors.WindowColorKey, SystemColors.WindowBrushKey), (SystemColors.InfoColorKey, SystemColors.InfoBrushKey),
            (SystemColors.MenuColorKey, SystemColors.MenuBrushKey), (SystemColors.MenuBarColorKey, SystemColors.MenuBarBrushKey), (SystemColors.ScrollBarColorKey, SystemColors.ScrollBarBrushKey),
            (SystemColors.AppWorkspaceColorKey, SystemColors.AppWorkspaceBrushKey), (SystemColors.DesktopColorKey, SystemColors.DesktopBrushKey));
        Set(text, (SystemColors.WindowTextColorKey, SystemColors.WindowTextBrushKey), (SystemColors.InfoTextColorKey, SystemColors.InfoTextBrushKey), (SystemColors.MenuTextColorKey, SystemColors.MenuTextBrushKey),
            (SystemColors.WindowFrameColorKey, SystemColors.WindowFrameBrushKey), (SystemColors.ActiveBorderColorKey, SystemColors.ActiveBorderBrushKey), (SystemColors.InactiveBorderColorKey, SystemColors.InactiveBorderBrushKey),
            (SystemColors.ControlDarkColorKey, SystemColors.ControlDarkBrushKey), (SystemColors.ControlDarkDarkColorKey, SystemColors.ControlDarkDarkBrushKey),
            (SystemColors.ControlLightColorKey, SystemColors.ControlLightBrushKey), (SystemColors.ControlLightLightColorKey, SystemColors.ControlLightLightBrushKey));
        Set(button, (SystemColors.ControlTextColorKey, SystemColors.ControlTextBrushKey));
        Set(link, (SystemColors.HotTrackColorKey, SystemColors.HotTrackBrushKey));
        Set(off, (SystemColors.GrayTextColorKey, SystemColors.GrayTextBrushKey));
        Set(chosen, (SystemColors.HighlightColorKey, SystemColors.HighlightBrushKey), (SystemColors.MenuHighlightColorKey, SystemColors.MenuHighlightBrushKey));
        Set(onChosen, (SystemColors.HighlightTextColorKey, SystemColors.HighlightTextBrushKey));
        made[SystemColors.InactiveSelectionHighlightBrushKey] = made[SystemColors.HighlightBrushKey];
        made[SystemColors.InactiveSelectionHighlightTextBrushKey] = made[SystemColors.HighlightTextBrushKey];
        return made;
    }
}
