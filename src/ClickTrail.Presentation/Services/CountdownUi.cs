using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Services;

/// <summary>The 3-2-1 before recording starts.</summary>
public interface ICountdownUi
{
    /// <summary>Counts down; false when the user cancelled (Esc or a click on the countdown).</summary>
    Task<bool> RunAsync(int seconds);
}

/// <summary>
/// A large number in the middle of the screen the pointer is on. It is left out of screenshots and does not take the
/// focus, so the app being recorded stays in front.
/// </summary>
public sealed class CountdownUi : ICountdownUi
{
    public Task<bool> RunAsync(int seconds)
    {
        if (seconds <= 0) return Task.FromResult(true);
        var done = new TaskCompletionSource<bool>();
        var number = new TextBlock
        {
            FontSize = 96, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Text = seconds.ToString(System.Globalization.CultureInfo.CurrentCulture),
        };
        var hint = new TextBlock
        {
            Text = "Recording starts... Esc to cancel", Foreground = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
            FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12),
        };
        var panel = new DockPanel();
        DockPanel.SetDock(hint, Dock.Bottom);
        panel.Children.Add(hint);
        panel.Children.Add(number);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Width = 260, Height = 220,
            WindowStartupLocation = WindowStartupLocation.Manual, Title = "Countdown",
            Content = new Border
            {
                CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x1F)),
                Child = panel,
            },
        };
        var cursor = DisplayInfo.GetCursorPosition();
        var monitor = DisplayInfo.GetMonitors().FirstOrDefault(m => m.Bounds.Contains(cursor)) ?? DisplayInfo.GetMonitors().FirstOrDefault();
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            OverlayInterop.ExcludeFromCapture(hwnd);
            if (monitor is not null)
            {
                double scale = OverlayInterop.GetScale(hwnd);
                window.Left = (monitor.Bounds.X + monitor.Bounds.Width / 2.0) / scale - window.Width / 2;
                window.Top = (monitor.Bounds.Y + monitor.Bounds.Height / 2.0) / scale - window.Height / 2;
            }
        };
        int left = seconds;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Finish(bool go)
        {
            timer.Stop();
            if (done.TrySetResult(go)) window.Close();
        }
        timer.Tick += (_, _) =>
        {
            left--;
            if (left <= 0) Finish(true);
            else number.Text = left.ToString(System.Globalization.CultureInfo.CurrentCulture);
        };
        window.MouseLeftButtonUp += (_, _) => Finish(false);
        // The countdown does not take the focus, so Esc is caught wherever it is pressed during these seconds.
        InputManager.Current.PreProcessInput += OnKey;
        void OnKey(object sender, PreProcessInputEventArgs e)
        {
            if (e.StagingItem.Input is KeyEventArgs { Key: Key.Escape, IsDown: true }) Finish(false);
        }
        window.Closed += (_, _) =>
        {
            InputManager.Current.PreProcessInput -= OnKey;
            done.TrySetResult(false);
        };
        window.Show();
        timer.Start();
        return done.Task;
    }
}
