using System.Windows;
using System.Windows.Media;

namespace StepsRecorder.Presentation.Controls;

/// <summary>Attached properties used by the toolbar button template.</summary>
public static class ToolbarAssist
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(ImageSource), typeof(ToolbarAssist), new PropertyMetadata(null));

    public static ImageSource? GetIcon(DependencyObject o) => (ImageSource?)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, ImageSource? value) => o.SetValue(IconProperty, value);

    public static readonly DependencyProperty LabelMarginProperty = DependencyProperty.RegisterAttached(
        "LabelMargin", typeof(Thickness), typeof(ToolbarAssist), new PropertyMetadata(new Thickness(6, 0, 0, 0)));

    public static Thickness GetLabelMargin(DependencyObject o) => (Thickness)o.GetValue(LabelMarginProperty);
    public static void SetLabelMargin(DependencyObject o, Thickness value) => o.SetValue(LabelMarginProperty, value);

    public static readonly DependencyProperty ShowDropDownArrowProperty = DependencyProperty.RegisterAttached(
        "ShowDropDownArrow", typeof(bool), typeof(ToolbarAssist), new PropertyMetadata(false));

    public static bool GetShowDropDownArrow(DependencyObject o) => (bool)o.GetValue(ShowDropDownArrowProperty);
    public static void SetShowDropDownArrow(DependencyObject o, bool value) => o.SetValue(ShowDropDownArrowProperty, value);

    public static readonly DependencyProperty IsMenuOpenProperty = DependencyProperty.RegisterAttached(
        "IsMenuOpen", typeof(bool), typeof(ToolbarAssist), new PropertyMetadata(false));

    public static bool GetIsMenuOpen(DependencyObject o) => (bool)o.GetValue(IsMenuOpenProperty);
    public static void SetIsMenuOpen(DependencyObject o, bool value) => o.SetValue(IsMenuOpenProperty, value);
}
