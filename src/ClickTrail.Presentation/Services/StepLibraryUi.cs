using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;

namespace ClickTrail.Presentation.Services;

/// <summary>Shows the step library; true when the person chose to put steps into the open guide.</summary>
public interface IStepLibraryUi
{
    bool Show(StepLibraryViewModel library);
}

public sealed class StepLibraryUi : IStepLibraryUi
{
    public bool Show(StepLibraryViewModel library)
    {
        var window = new Window
        {
            Title = T("Step library - ClickTrail"), Width = 860, Height = 600, MinWidth = 620, MinHeight = 400, ShowInTaskbar = false,
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? (Application.Current?.MainWindow is { IsVisible: true } m ? m : null),
            Content = new StepLibraryView { DataContext = library },
        };
        window.WindowStartupLocation = window.Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        window.Dress();
        window.Grow();
        library.DecidedNow += (_, _) => window.DialogResult = true;
        window.ShowDialog();
        return library.Decided;
    }
}
