using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// Rich tooltips. A control's ToolTip text explains what it does; <c>Tip.Title</c> adds a bold first line and
/// <c>Tip.Shortcut</c> the keys that do the same. The balloon itself is the ToolTip style in Themes/Controls.xaml.
/// </summary>
public static class Tip
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
        "Title", typeof(string), typeof(Tip), new PropertyMetadata(null));

    public static string? GetTitle(DependencyObject o) => (string?)o.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject o, string? value) => o.SetValue(TitleProperty, value);

    /// <summary>The keys, however they are written: the tip shows what stands on this keyboard.</summary>
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.RegisterAttached(
        "Shortcut", typeof(string), typeof(Tip), new PropertyMetadata(null, null, (_, keys) => keys is string k ? Services.KeyText.Shown(Services.KeyText.Normal(k) ?? k) : keys));

    public static string? GetShortcut(DependencyObject o) => (string?)o.GetValue(ShortcutProperty);
    public static void SetShortcut(DependencyObject o, string? value) => o.SetValue(ShortcutProperty, value);

    /// <summary>How long a tooltip stays: long enough to read two sentences.</summary>
    public const int ShowMilliseconds = 20000;

    /// <summary>The pause before a tooltip appears.</summary>
    public const int DelayMilliseconds = 500;

    private static bool _configured;

    /// <summary>
    /// Tooltips wait half a second, stay until the pointer leaves (up to 20 seconds) and also show on a greyed-out
    /// control, where they say what it needs before it can be used. Call once, before the first window opens.
    /// </summary>
    public static void ConfigureDefaults()
    {
        if (_configured) return;
        _configured = true;
        // Links in the review are content elements, not framework elements: both get the same defaults.
        foreach (var type in new[] { typeof(FrameworkElement), typeof(FrameworkContentElement) })
        {
            Override(ToolTipService.ShowOnDisabledProperty, type, true);
            Override(ToolTipService.InitialShowDelayProperty, type, DelayMilliseconds);
            // Only ever longer: a platform default that already keeps tooltips open is left alone.
            if (ToolTipService.ShowDurationProperty.GetMetadata(type).DefaultValue is int current && current < ShowMilliseconds)
                Override(ToolTipService.ShowDurationProperty, type, ShowMilliseconds);
        }
    }

    private static void Override(DependencyProperty property, Type type, object value)
    {
        try
        {
            property.OverrideMetadata(type, new FrameworkPropertyMetadata(value));
        }
        catch (ArgumentException)
        {
            // Already overridden for this type (by the platform or an earlier call): keep that value.
        }
    }
}
