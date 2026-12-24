using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;

namespace ClickTrail.Presentation.Services;

/// <summary>Shows the names for programs; true when they were kept.</summary>
public interface INamesUi
{
    bool Show(NamesViewModel names);
}

public sealed class NamesUi : INamesUi
{
    public bool Show(NamesViewModel names)
    {
        var window = new Window
        {
            Title = T("Names for programs - ClickTrail"), Width = 880, Height = 680, MinWidth = 680, MinHeight = 600, ShowInTaskbar = false,
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? (Application.Current?.MainWindow is { IsVisible: true } m ? m : null),
            Content = new NamesView { DataContext = names },
        };
        window.WindowStartupLocation = window.Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        window.Dress();
        window.Grow();
        names.DecidedNow += (_, _) => window.DialogResult = true;
        window.ShowDialog();
        return names.Decided;
    }
}
