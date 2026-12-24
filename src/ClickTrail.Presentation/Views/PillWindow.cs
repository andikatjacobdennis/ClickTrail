using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Views;

/// <summary>
/// The recorder made small: a floating pill with the status and Pause / Resume, Comment, Stop and Expand. It stays on
/// top, can be dragged anywhere, and is left out of screenshots.
/// </summary>
public sealed class PillWindow : Window
{
    public event EventHandler? ExpandRequested;

    public PillWindow(RecorderViewModel vm)
    {
        DataContext = vm;
        Title = "ClickTrail";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;

        var dot = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetBinding(Shape.FillProperty, new Binding(nameof(RecorderViewModel.State))
        {
            Converter = new StateBrushConverter(),
        });
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Foreground = Brushes.White, FontSize = 13 };
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(RecorderViewModel.StatusLine)));

        // It takes a second row when the screen is not wide enough.
        var panel = new WrapPanel { Margin = new Thickness(8, 4, 6, 4) };
        panel.Children.Add(dot);
        panel.Children.Add(status);
        // What is recorded beside the steps, with how loud a sound is.
        var lights = new TrackLightsView { Foreground = Brushes.White, Margin = new Thickness(0, 0, 8, 0) };
        lights.SetBinding(VisibilityProperty, new Binding(nameof(RecorderViewModel.HasTrackLights)) { Converter = new BooleanToVisibilityConverter() });
        panel.Children.Add(lights);
        // The keys shown are the user's own global shortcuts (the Keyboard shortcuts page), as far as they work now.
        var keys = vm.WorkingShortcuts;
        panel.Children.Add(PillButton(T("Pause"), vm.PauseCommand, T("Pause recording"), keys?.Pause,
            T("Stop adding steps for a moment, for example while you type a password.")));
        panel.Children.Add(PillButton(T("Resume"), vm.ResumeCommand, T("Resume recording"), keys?.StartOrResume,
            T("Carry on adding steps to the same recording.")));
        panel.Children.Add(PillButton(T("Comment"), vm.AddCommentCommand, T("Add a comment"), keys?.Comment,
            T("Drag over part of the screen to highlight it, then type a note. The pill stays.")));
        panel.Children.Add(PillButton(T("Shot"), vm.CaptureNowCommand, T("Take a screenshot step"), keys?.CaptureNow,
            T("Add a step with a screenshot of the screen as it is now, without clicking anything.")));
        panel.Children.Add(PillButton(T("Stop"), vm.StopCommand, T("Stop recording"), keys?.Stop,
            T("Finish the recording and review the steps.")));
        var expand = PillButton(T("Expand"), null, T("Show the toolbar"), null, T("Swap the pill for the full ClickTrail toolbar."));
        expand.Click += (_, _) => ExpandRequested?.Invoke(this, EventArgs.Empty);
        panel.Children.Add(expand);

        var note = new TextBlock { Foreground = Brushes.White, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(14, 0, 14, 6), HorizontalAlignment = HorizontalAlignment.Left };
        note.SetBinding(TextBlock.TextProperty, new Binding(nameof(RecorderViewModel.VideoNote)));
        note.Style = new Style(typeof(TextBlock)) { Triggers = { new DataTrigger { Binding = new Binding(nameof(RecorderViewModel.VideoNote)), Value = null, Setters = { new Setter(VisibilityProperty, Visibility.Collapsed) } } } };

        Content = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x20, 0x20, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { panel, note } },
        };
        ClickTrail.Presentation.Controls.TextSize.Grow(this);
        MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not ButtonBase) DragMove(); };
        SourceInitialized += (_, _) => OverlayInterop.ExcludeFromCapture(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + 12;
        };
    }

    private static Button PillButton(string text, System.Windows.Input.ICommand? command, string title, string? keys, string tip)
    {
        var b = new Button
        {
            Content = text, Command = command, ToolTip = tip, Margin = new Thickness(2, 0, 2, 0), Padding = new Thickness(8, 2, 8, 2),
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderBrush = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, FontSize = 12,
        };
        // Commands that do not apply right now (Pause while paused...) are hidden rather than greyed, to stay small.
        if (command is not null)
            b.SetBinding(VisibilityProperty, new Binding(nameof(IsEnabled)) { Source = b, Converter = new BooleanToVisibilityConverter() });
        ClickTrail.Presentation.Controls.Tip.SetTitle(b, title);
        ClickTrail.Presentation.Controls.Tip.SetShortcut(b, keys);
        return b;
    }

    private sealed class StateBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is ClickTrail.Core.State.RecorderState.Paused ? Brushes.Orange : Brushes.Red;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            Binding.DoNothing;
    }
}
