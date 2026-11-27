using System.Windows;
using StepsRecorder.Core.Model;
using StepsRecorder.Presentation.ViewModels;
using StepsRecorder.Presentation.Views;
using Xunit;

namespace StepsRecorder.Tests.Presentation;

/// <summary>Every view must load its XAML with the application theme (catches missing resources and bad bindings types).</summary>
public class ViewConstructionTests
{
    private static void WithTheme(Action action) => StaTest.Run(() =>
    {
        var app = Application.Current!;
        if (app.Resources.MergedDictionaries.Count == 0)
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/StepsRecorder.Presentation;component/Themes/Classic.xaml"),
            });
        }
        action();
    });

    [Fact]
    public void Settings_view_loads() => WithTheme(() => _ = new SettingsView());

    [Fact]
    public void About_view_loads() => WithTheme(() => _ = new AboutView());

    [Fact]
    public void Review_view_loads() => WithTheme(() => _ = new ReviewView());

    [Fact]
    public void Comment_dialog_loads() => WithTheme(() => new CommentDialogWindow().Close());

    [Fact]
    public void Screenshot_viewer_loads() => WithTheme(() =>
    {
        var step = new StepViewModel(new RecordedStep { Number = 1, Description = "d" }, () => null);
        new ScreenshotViewerWindow(new ScreenshotViewerViewModel(new[] { step }, step)).Close();
    });
}
