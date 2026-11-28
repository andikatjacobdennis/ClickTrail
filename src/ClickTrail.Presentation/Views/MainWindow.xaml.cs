using System.ComponentModel;
using System.Windows;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

/// <summary>
/// The recorder window. Code-behind is limited to view concerns: switching between the compact toolbar and the
/// resizable review layout, opening the help drop-down, and deferring window closing to the view model.
/// </summary>
public partial class MainWindow : Window
{
    private readonly RecorderViewModel _vm;
    private bool _closeApproved;
    private bool _closeInProgress;
    private Rect? _toolbarPosition;

    public MainWindow(RecorderViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.ScreenshotRequested += (_, request) => ShowScreenshot(request.Step, request.Redact, request.Tool);
        viewModel.StepFocusRequested += (_, number) => Review.ScrollToStep(number);
        viewModel.ReviewRebuilt += (_, _) =>
        {
            // Step numbers changed: close viewers that show the old list.
            foreach (var w in OwnedWindows.OfType<ScreenshotViewerWindow>().ToList()) w.Close();
        };
        // Offer recordings left behind by an unexpected exit once the toolbar is visible.
        ContentRendered += async (_, _) => await viewModel.OfferRecoveryAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecorderViewModel.IsReviewMode)) ApplyLayout(_vm.IsReviewMode);
    }

    private void ApplyLayout(bool review)
    {
        if (review)
        {
            _toolbarPosition = new Rect(Left, Top, ActualWidth, ActualHeight);
            SizeToContent = SizeToContent.Manual;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = (double)FindResource("ReviewWindowMinWidth");
            MinHeight = (double)FindResource("ReviewWindowMinHeight");
            Width = (double)FindResource("ReviewWindowWidth");
            Height = (double)FindResource("ReviewWindowHeight");
            KeepOnScreen();
            Review.ScrollToTop();
        }
        else
        {
            MinWidth = 0;
            MinHeight = 0;
            ResizeMode = ResizeMode.CanMinimize;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            SizeToContent = SizeToContent.WidthAndHeight;
            if (_toolbarPosition is { } p)
            {
                Left = p.Left;
                Top = p.Top;
            }
        }
    }

    private void KeepOnScreen()
    {
        var area = SystemParameters.WorkArea;
        if (Left + Width > area.Right) Left = Math.Max(area.Left, area.Right - Width);
        if (Top + Height > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (_vm.IsReviewMode && e.Key == System.Windows.Input.Key.F
            && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }

    /// <summary>Open: a menu of recent files plus "Open a project…" (or straight to the dialog when there are none).</summary>
    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        e.Handled = true;
        if (!_vm.OpenProjectCommand.CanExecute()) return;
        if (!_vm.HasRecentFiles)
        {
            if (_vm.OpenProjectCommand.CanExecute()) _vm.OpenProjectCommand.Execute();
            return;
        }
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var path in _vm.RecentFiles)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = System.IO.Path.GetFileName(path).Replace("_", "__"),
                ToolTip = path,
                Command = _vm.OpenRecentCommand,
                CommandParameter = path,
            });
        }
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "Open a _project...", Command = _vm.OpenProjectCommand, InputGestureText = "Ctrl+O" });
        menu.IsOpen = true;
    }

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = HelpButton.ContextMenu;
        menu.PlacementTarget = HelpButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void HelpMenu_Opened(object sender, RoutedEventArgs e) => ToolbarAssist.SetIsMenuOpen(HelpButton, true);
    private void HelpMenu_Closed(object sender, RoutedEventArgs e) => ToolbarAssist.SetIsMenuOpen(HelpButton, false);

    internal void ShowScreenshot(StepViewModel step, bool redact = false, EditTool? tool = null)
    {
        var editor = new ScreenshotViewerViewModel(_vm.ReviewSteps, step, _vm.RedactAsync, redact, _vm.EditImageAsync, tool,
            _vm.RevertImageAsync, _vm.CanRevertImage);
        var viewer = new ScreenshotViewerWindow(editor) { Owner = this };
        viewer.Show();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closeApproved)
        {
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        if (_closeInProgress) return;
        _closeInProgress = true;
        bool ok;
        try
        {
            ok = await _vm.RequestCloseAsync();
        }
        finally
        {
            _closeInProgress = false;
        }
        if (ok)
        {
            // RequestCloseAsync often completes synchronously (nothing to save), i.e. while this Closing event is
            // still running; WPF forbids calling Close() then, so close on the next dispatcher turn.
            _closeApproved = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }
}
