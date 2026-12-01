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
    private ClickTrail.Windows.DesktopIntegration? _desktop;
    private PillWindow? _pill;

    public MainWindow(RecorderViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        RestoreToolbarPosition();
        SourceInitialized += (_, _) => StartDesktopIntegration();
        viewModel.ScreenshotRequested += (_, request) => ShowScreenshot(request.Step, request.Redact, request.Tool);
        viewModel.StepFocusRequested += (_, number) => Review.ScrollToStep(number);
        viewModel.ReviewRebuilt += (_, _) =>
        {
            // Step numbers changed: close viewers that show the old list.
            foreach (var w in OwnedWindows.OfType<ScreenshotViewerWindow>().ToList()) w.Close();
        };
        // Offer recordings left behind by an unexpected exit once the toolbar is visible.
        ContentRendered += async (_, _) =>
        {
            await viewModel.OfferRecoveryAsync();
            if (viewModel.UiState is { Current.TourSeen: false } ui)
            {
                ui.Update(s => s with { TourSeen = true, WhatsNewSeen = WhatsNew.Version });
                ShowTour();
            }
            else if (viewModel.UiState is { } seen && seen.Current.WhatsNewSeen != WhatsNew.Version)
            {
                seen.Update(s => s with { WhatsNewSeen = WhatsNew.Version });
                ShowWhatsNew();
            }
        };
        viewModel.PaletteRequested += (_, _) => new CommandPaletteWindow(_vm.PaletteEntries()) { Owner = this }.ShowDialog();
        viewModel.TourRequested += (_, _) => ShowTour();
        viewModel.WhatsNewRequested += (_, _) => ShowWhatsNew();
        viewModel.ExitRequested += (_, _) => Close();
        viewModel.ReportRequested += (_, r) => new ReportWindow(r.Title, r.Text) { Owner = this }.ShowDialog();
        viewModel.WindowVisibilityRequested += (_, show) =>
        {
            if (show) { Show(); Activate(); }
            else Hide(); // the tray icon shows the recording; clicking it brings the window back
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecorderViewModel.IsReviewMode)) ApplyLayout(_vm.IsReviewMode);
        if (e.PropertyName is nameof(RecorderViewModel.StatusLine) or nameof(RecorderViewModel.IsRecordingOrPaused)) UpdateTray();
        if (e.PropertyName == nameof(RecorderViewModel.IsRecordingOrPaused) && !_vm.IsRecordingOrPaused && _pill is not null) RestoreFromPill();
        if (e.PropertyName == nameof(RecorderViewModel.GlobalHotkeysEnabled)) RegisterHotkeys();
        if (e.PropertyName == nameof(RecorderViewModel.IsRecordingVideo))
        {
            // The recorder itself stays out of the screen video.
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                if (_vm.IsRecordingVideo) ClickTrail.Windows.OverlayInterop.ExcludeFromCapture(hwnd);
                else ClickTrail.Windows.OverlayInterop.IncludeInCapture(hwnd);
            }
        }
    }

    // ------------------------------------------------------------------ tray, global shortcuts, lock, pill

    private void StartDesktopIntegration()
    {
        try
        {
            _desktop = new ClickTrail.Windows.DesktopIntegration();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return; // the recorder works without these extras
        }
        _desktop.HotkeyPressed += (_, action) => _ = _vm.HandleHotkeyAsync(action);
        _desktop.Locked += (_, _) => _ = _vm.OnSessionLockedAsync();
        _desktop.TrayClicked += (_, _) => RestoreFromPill();
        _desktop.TrayMenuRequested += (_, _) => ShowTrayMenu();
        RegisterHotkeys();
    }

    private void RegisterHotkeys()
    {
        if (_desktop is null) return;
        if (_vm.GlobalHotkeysEnabled) _desktop.RegisterHotkeys(ClickTrail.Windows.DesktopIntegration.FromSettings(_vm.GlobalShortcuts));
        else _desktop.UnregisterHotkeys();
    }

    /// <summary>The notification-area icon is the recording indicator: red while recording, amber while paused.</summary>
    private void UpdateTray()
    {
        if (_desktop is null) return;
        if (!_vm.IsRecordingOrPaused)
        {
            _desktop.HideTray();
            return;
        }
        var colour = _vm.State == ClickTrail.Core.State.RecorderState.Paused
            ? System.Windows.Media.Color.FromRgb(0xF5, 0xA6, 0x23)
            : System.Windows.Media.Color.FromRgb(0xE8, 0x11, 0x23);
        _desktop.ShowTray("ClickTrail - " + _vm.StatusLine, colour);
    }

    private void ShowTrayMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Add(string header, System.Windows.Input.ICommand command, string keys)
        {
            if (command.CanExecute(null)) menu.Items.Add(new System.Windows.Controls.MenuItem { Header = header, Command = command, InputGestureText = keys });
        }
        Add("_Resume", _vm.ResumeCommand, "Ctrl+Alt+F9");
        Add("_Pause", _vm.PauseCommand, "Ctrl+Alt+F10");
        Add("Add a _comment", _vm.AddCommentCommand, "Ctrl+Alt+F12");
        Add("_Screenshot now", _vm.CaptureNowCommand, "Ctrl+Alt+F8");
        Add("S_top and review", _vm.StopCommand, "Ctrl+Alt+F11");
        menu.Items.Add(new System.Windows.Controls.Separator());
        var show = new System.Windows.Controls.MenuItem { Header = "Show _ClickTrail" };
        show.Click += (_, _) => RestoreFromPill();
        menu.Items.Add(show);
        menu.IsOpen = true;
    }

    private void CopyForAiButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var pack in ClickTrail.Export.Ai.PromptPacks.All)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = pack.Name.Replace("_", "__"),
                Command = _vm.CopyForAiCommand,
                CommandParameter = pack,
                ToolTip = pack.Prompt.Length == 0 ? "The steps as text and JSON, with no instructions" : pack.Prompt,
            });
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void PrivacyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "Guide _statistics", Command = _vm.StatisticsCommand });
        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "C_ompare with another recording...", Command = _vm.CompareCommand });
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(new System.Windows.Controls.MenuItem
        {
            Header = "_Check for private information...", Command = _vm.CheckPrivacyCommand,
            ToolTip = "Looks in the step texts and, on this computer, in the text of every screenshot",
        });
        menu.Items.Add(new System.Windows.Controls.MenuItem
        {
            Header = "_Replace my user name, computer name and user folder in the texts", Command = _vm.RemoveIdentityCommand,
        });
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void PillButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pill is not null || !_vm.IsRecordingOrPaused) return;
        _pill = new PillWindow(_vm);
        _pill.ExpandRequested += (_, _) => RestoreFromPill();
        _pill.Closed += (_, _) => _pill = null;
        Hide();
        _pill.Show();
    }

    private void RestoreFromPill()
    {
        var pill = _pill;
        _pill = null;
        pill?.Close();
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Puts the toolbar back where it was last time, if that place is still on a screen.</summary>
    private void RestoreToolbarPosition()
    {
        if (_vm.UiState?.Current is not { ToolbarLeft: { } left, ToolbarTop: { } top }) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.Contains(new Point(left + 40, top + 10))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
    }

    private void RememberToolbarPosition()
    {
        var p = _vm.IsReviewMode ? _toolbarPosition?.TopLeft : new Point(Left, Top);
        if (p is { } pos && double.IsFinite(pos.X) && double.IsFinite(pos.Y))
            _vm.UiState?.Update(s => s with { ToolbarLeft = pos.X, ToolbarTop = pos.Y });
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

    private void ShowTour() => new TourWindow { Owner = IsVisible ? this : null }.ShowDialog();

    private void ShowWhatsNew() => new TourWindow(new Tour.Page("What's new in ClickTrail " + WhatsNew.Version,
        string.Join("\n", WhatsNew.Items.Select(i => "• " + i)))) { Owner = IsVisible ? this : null, Title = "What's new - ClickTrail" }.ShowDialog();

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
            RememberToolbarPosition();
            _pill?.Close();
            _desktop?.Dispose();
            _desktop = null;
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
