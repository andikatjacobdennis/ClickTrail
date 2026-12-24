using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>Gives a window that is made in code the colours and the type of the chosen look, also when that changes while it is open.</summary>
public static class WindowDress
{
    public static void Dress(this Window window)
    {
        window.SetResourceReference(Control.BackgroundProperty, "DialogBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "ReviewTextBrush");
        window.SetResourceReference(Control.FontFamilyProperty, "UiFontFamily");
        window.SetResourceReference(Control.FontSizeProperty, "UiFontSize");
        window.SetResourceReference(System.Windows.Media.TextOptions.TextFormattingModeProperty, TextSize.ModeKey);
    }
}
