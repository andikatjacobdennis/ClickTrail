using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// The size of text that is chosen in the settings of Windows (Accessibility, Text size: 100 to 225 %). A window grows as a whole, with
/// its words, buttons, signs and the room between them, so nothing overlaps and no word is cut off. It never gets larger than the
/// screen: what has no room then scrolls.
/// </summary>
public static class TextSize
{
    /// <summary>The resource with the size. The outermost part of every window has it as its LayoutTransform.</summary>
    public const string ScaleKey = "TextScale";
    /// <summary>The resource with the way letters are drawn: fitted to the dots of the screen, or as they are when they are made larger.</summary>
    public const string ModeKey = "TextMode";

    private static double _factor = 1;
    [ThreadStatic] private static double? _tried;
    [ThreadStatic] private static Size? _triedRoom;

    /// <summary>1 for the usual size, up to 2.25.</summary>
    public static double Factor => _tried ?? _factor;

    internal static double Of(object? percent) => percent is int p ? Math.Clamp(p / 100.0, 1, 2.25) : 1;

    /// <summary>What is chosen in the settings of the system.</summary>
    internal static double Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return Of(key?.GetValue("TextScaleFactor"));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return 1; }
    }

    /// <summary>Follows the setting: when it has changed, all windows that are open change with it.</summary>
    internal static void Follow(Application app)
    {
        double factor = Read(), before = _factor;
        if (factor == before && app.Resources.Contains(ScaleKey)) return;
        _factor = factor;
        Put(app.Resources, factor);
        if (factor == before) return;
        foreach (Window window in app.Windows) if (window.IsLoaded && window.WindowState == WindowState.Normal && window.SizeToContent == SizeToContent.Manual) Fit(window, factor / before, SystemParameters.WorkArea.Size);
    }

    internal static void Put(ResourceDictionary resources, double factor)
    {
        var scale = new ScaleTransform(factor, factor);
        scale.Freeze();
        resources[ScaleKey] = scale;
        resources[ModeKey] = factor == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal;
    }

    /// <summary>Lets the outermost part of a window follow the size.</summary>
    internal static T Grows<T>(this T part) where T : FrameworkElement
    {
        part.SetResourceReference(FrameworkElement.LayoutTransformProperty, ScaleKey);
        part.SetResourceReference(TextOptions.TextFormattingModeProperty, ModeKey);
        // The system makes the letters of its own menus larger by itself; these have those of the window, so that they do not grow twice.
        if (part is ContextMenu)
        {
            part.SetResourceReference(Control.FontSizeProperty, "UiFontSize");
            part.SetResourceReference(Control.FontFamilyProperty, "UiFontFamily");
        }
        return part;
    }

    /// <summary>Lets a window that is made in code follow the size. Its content and its measures are set before.</summary>
    internal static void Grow(this Window window)
    {
        if (window.Content is FrameworkElement content) content.Grows();
        window.Fit();
    }

    /// <summary>Makes a window that is not shown yet larger by the same amount, as far as the screen has room for it.</summary>
    internal static void Fit(this Window window) => Fit(window, Factor, Screen);

    internal static void Fit(Window window, double times, Size room)
    {
        static double Part(double measure, double times, double most) => measure is > 0 and < double.PositiveInfinity ? Math.Min(measure * times, most) : measure;
        (window.MinWidth, window.MinHeight) = (Part(window.MinWidth, times, room.Width), Part(window.MinHeight, times, room.Height));
        (window.Width, window.Height) = (Part(window.Width, times, room.Width), Part(window.Height, times, room.Height));
        // One that is as large as its content stops at the edges of the screen too; its content scrolls then.
        if (window.SizeToContent != SizeToContent.Manual) (window.MaxWidth, window.MaxHeight) = (room.Width, room.Height);
    }

    /// <summary>The screen without the bar of the system.</summary>
    internal static Size Screen => _triedRoom ?? SystemParameters.WorkArea.Size;

    /// <summary>The room that the largest window has inside its frame and below its title, in the measures its content is made in.</summary>
    internal static Size Room => new(Math.Max(200, (Screen.Width - Frame) / Factor), Math.Max(150, (Screen.Height - Frame - SystemParameters.WindowCaptionHeight) / Factor));

    /// <summary>Both sides of a window's frame.</summary>
    private const double Frame = 16;

    /// <summary>For tests: another size of text and another screen, for this thread. Give nothing to have the real ones again.</summary>
    internal static void Try(double? factor = null, Size? screen = null) => (_tried, _triedRoom) = (factor, screen);
}
