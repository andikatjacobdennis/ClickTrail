using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Views;

/// <summary>A plain text report (statistics, comparison) with Copy and Close.</summary>
public sealed class ReportWindow : Window
{
    public ReportWindow(string title, string text)
    {
        Title = title + " - ClickTrail";
        Width = 640;
        Height = 480;
        MinWidth = 360;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "DialogBackgroundBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily");
        SetResourceReference(FontSizeProperty, "UiFontSize");
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas, Segoe UI"),
        };
        box.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, title);
        var copy = new Button { Content = "_Copy", MinWidth = 84, Margin = new Thickness(0, 0, 6, 0) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException) { }
        };
        var close = new Button { Content = "Close", MinWidth = 84, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var root = new DockPanel { Margin = new Thickness(14) };
        root.Children.Add(buttons);
        root.Children.Add(box);
        Content = root;
    }
}
