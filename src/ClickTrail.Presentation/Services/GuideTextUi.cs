using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;

namespace ClickTrail.Presentation.Services;

/// <summary>Shows the window where texts are written anew, and says what the person decided.</summary>
public interface IGuideTextUi
{
    GuideTextUse Show(GuideTextViewModel texts);
}

public sealed class GuideTextUi : IGuideTextUi
{
    public GuideTextUse Show(GuideTextViewModel texts)
    {
        var window = new Window
        {
            Title = texts.Title, Width = 820, Height = 620, MinWidth = 560, MinHeight = 380, ShowInTaskbar = false,
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? (Application.Current?.MainWindow is { IsVisible: true } m ? m : null),
            Content = new GuideTextView { DataContext = texts },
        };
        window.WindowStartupLocation = window.Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        window.Dress();
        window.Grow();
        texts.Decided += (_, _) => window.DialogResult = true;
        window.ShowDialog();
        texts.StopCommand.Execute();
        return texts.Decision;
    }
}
