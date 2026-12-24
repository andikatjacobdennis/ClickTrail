using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Controls;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// Makes a button or a menu entry do one of the <see cref="StudioActions"/>: <c>st:Does.Action="save"</c> gives it the
/// command, its keys, its explanation and its name for a screen reader, all from the one list.
/// </summary>
public static class Does
{
    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached("Action", typeof(string), typeof(Does), new PropertyMetadata(null, OnAction));

    public static string? GetAction(DependencyObject o) => (string?)o.GetValue(ActionProperty);
    public static void SetAction(DependencyObject o, string? value) => o.SetValue(ActionProperty, value);

    private static void OnAction(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not string id || o is not FrameworkElement b) return;
        var a = StudioActions.Of(id);
        string title = a.Title.TrimEnd('.');
        // The keys can be changed while the editor is open, so what shows them follows.
        var keys = new Binding($"Keys[{id}]") { Mode = BindingMode.OneWay };
        if (o is ButtonBase) BindingOperations.SetBinding(o, ButtonBase.CommandProperty, new Binding($"Actions[{id}]"));
        else if (o is MenuItem) { BindingOperations.SetBinding(o, MenuItem.CommandProperty, new Binding($"Actions[{id}]")); BindingOperations.SetBinding(o, MenuItem.InputGestureTextProperty, keys); }
        if (AutomationProperties.GetName(b).Length == 0) AutomationProperties.SetName(b, title);
        Tip.SetTitle(b, a.About.Length > 0 ? title : null);
        BindingOperations.SetBinding(b, Tip.ShortcutProperty, keys);
        b.ToolTip = a.About.Length > 0 ? a.About : title;
        if (o is MenuItem) ToolTipService.SetPlacement(o, PlacementMode.Right);
        ToolTipService.SetShowOnDisabled(b, true);
    }
}

/// <summary>Shown when a value has the name given as the parameter ("Words"); several are separated by "|".</summary>
public sealed class ShowWhen : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not null && parameter is string names && names.Split('|').Contains(value.ToString(), StringComparer.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Shown while there is no text: what belongs in an empty box.</summary>
public sealed class ShowWhenEmpty : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The colour of the text on a template's background, for its small picture on the start page.</summary>
public sealed class TemplateInk : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is VideoTemplate { Canvas.Background: { } paper } && Colour.Parse(paper) is { } c && 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 140 ? Brushes.Black : Brushes.White;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Turns yes into no, for the second of two buttons.</summary>
public sealed class Not : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? false : Binding.DoNothing;
}

/// <summary>The name of a value that moves ("x", "opacity"), as it is written in the file.</summary>
public sealed class MoveName : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is MotionValue which ? Motion.Name(which) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A colour as it is written in the file ("#FF8800", "teal"), as a brush to show; nothing when it is no colour.</summary>
public sealed class ColourBrush : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string text || Colour.Parse(text) is not { } c) return null;
        var brush = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Where a scene that is dragged over the storyboard would go.</summary>
internal static class Storyboards
{
    /// <summary>
    /// Where something dropped at a point goes in a grid of cards: the place in the list it would have (0 = before all),
    /// and the line to draw there.
    /// </summary>
    internal static (int Place, Rect Line) Drop(IReadOnlyList<Rect> cards, Point at)
    {
        if (cards.Count == 0) return (0, Rect.Empty);
        // The card of the same row that is nearest; a point under all rows belongs to the last.
        int best = 0;
        double near = double.MaxValue;
        for (int i = 0; i < cards.Count; i++)
        {
            var r = cards[i];
            double dy = at.Y < r.Top ? r.Top - at.Y : at.Y > r.Bottom ? at.Y - r.Bottom : 0, dx = at.X < r.Left ? r.Left - at.X : at.X > r.Right ? at.X - r.Right : 0;
            double far = dy * 1000 + dx;
            if (far < near) (near, best) = (far, i);
        }
        var card = cards[best];
        bool after = at.X > card.Left + card.Width / 2;
        return (after ? best + 1 : best, new Rect((after ? card.Right : card.Left) - 1.5, card.Top, 3, card.Height));
    }
}
