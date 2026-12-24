using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;

namespace ClickTrail.Presentation.Services;

/// <summary>The window that saves many guides at once.</summary>
public interface ISaveSeveralUi
{
    /// <summary>Opens the window, or brings the open one to the front.</summary>
    void Show(Func<SaveSeveralViewModel> make);
}

/// <summary>One window of its own, beside the review: the person works on while files are made.</summary>
public sealed class SaveSeveralUi : ISaveSeveralUi
{
    private Window? _window;

    public void Show(Func<SaveSeveralViewModel> make)
    {
        if (_window is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var vm = make();
        var window = _window = new Window
        {
            Title = T("Save several guides - ClickTrail"), Width = 880, Height = 680, MinWidth = 640, MinHeight = 520,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = new SaveSeveralView { DataContext = vm },
        };
        window.Dress();
        window.Grow();
        window.Activated += (_, _) => vm.Look();
        window.Closed += (_, _) => { _window = null; vm.Dispose(); };
        window.Show();
    }
}
