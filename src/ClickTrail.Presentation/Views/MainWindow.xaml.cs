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
    private readonly ClickTrail.Windows.DesktopWatch _screens = new();
    private PillWindow? _pill;
    private readonly ClickTrail.Presentation.Services.TakenKeys? _taken;

    public MainWindow(RecorderViewModel viewModel, ClickTrail.Presentation.Services.TakenKeys? taken = null)
    {
        InitializeComponent();
        _taken = taken;
        MaxWidth = TextSize.Screen.Width;                                      // the toolbar takes a second row then
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        RestoreToolbarPosition();
        SourceInitialized += (_, _) => StartDesktopIntegration();
        IsVisibleChanged += (_, _) => { if (IsVisible) viewModel.WindowIsShown(); };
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
        viewModel.FindRequested += (_, _) => { SearchBox.Focus(); SearchBox.SelectAll(); };
        viewModel.TourRequested += (_, _) => ShowTour();
        viewModel.WhatsNewRequested += (_, _) => ShowWhatsNew();
        viewModel.ExitRequested += (_, _) => Close();
        if (viewModel.VideoEditors is { } editors)
        {
            editors.AllClosed += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!_endsWithEditors || IsVisible || editors.IsOpen || _vm.State != ClickTrail.Core.State.RecorderState.Idle) return;
                // Videos are still being made: the toolbar comes back and asks, and stays when they are to be finished.
                if (_vm.IsWorking) Show(); else _closeApproved = true;
                Close();
            });
            IsVisibleChanged += (_, _) => { if (IsVisible) _endsWithEditors = false; };
        }
        viewModel.ReportRequested += (_, r) => new ReportWindow(r.Title, r.Text) { Owner = this }.ShowDialog();
        viewModel.WindowVisibilityRequested += (_, show) =>
        {
            if (show) { Show(); Activate(); }
            else Hide(); // the tray icon shows the recording; clicking it brings the window back
        };
    }

    private bool _endsWithEditors;

    /// <summary>
    /// The toolbar stays away while only the video editor is used, and ClickTrail ends with the editor's last window.
    /// Starting ClickTrail again, or a recording by its global keys, brings the toolbar back.
    /// </summary>
    public void StayAway()
    {
        _endsWithEditors = true;
        if (IsVisible) Hide();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecorderViewModel.State) && _endsWithEditors && _vm.State != ClickTrail.Core.State.RecorderState.Idle) Show();
        if (e.PropertyName == nameof(RecorderViewModel.IsReviewMode)) ApplyLayout(_vm.IsReviewMode);
        if (e.PropertyName is nameof(RecorderViewModel.StatusLine) or nameof(RecorderViewModel.IsRecordingOrPaused))
        {
            _screens.IsOn = _vm.IsRecordingOrPaused;
            UpdateTray();
        }
        // The pill stays while a comment is written (Comment on the pill); it gives way to the full window once the
        // recording has stopped or failed.
        if (e.PropertyName == nameof(RecorderViewModel.State) && _pill is not null && !KeepsPill(_vm.State)) RestoreFromPill();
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
        _screens.Changed += (_, shows) => _ = _vm.OnScreenChangedAsync(shows);
        _desktop.TrayClicked += (_, _) => RestoreFromPill();
        _desktop.TrayMenuRequested += (_, _) => ShowTrayMenu();
        RegisterHotkeys();
    }

    private void RegisterHotkeys()
    {
        if (_desktop is null) return;
        if (_vm.GlobalHotkeysEnabled) _desktop.RegisterHotkeys(ClickTrail.Windows.DesktopIntegration.FromSettings(_vm.GlobalShortcuts));
        else _desktop.UnregisterHotkeys();
        _taken?.Set(_desktop.FailedHotkeys);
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

    private void ShowTrayMenu() => TrayMenu().IsOpen = true;

    internal System.Windows.Controls.ContextMenu TrayMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint }.Grows();
        void Add(string header, System.Windows.Input.ICommand command, string? shortcut)
        {
            if (command.CanExecute(null)) menu.Items.Add(new System.Windows.Controls.MenuItem { Header = header, Command = command, InputGestureText = ClickTrail.Presentation.Services.KeyText.Shown(shortcut) });
        }
        // The user's own global keys, as far as they work now.
        var keys = _vm.WorkingShortcuts;
        Add(T("_Resume"), _vm.ResumeCommand, keys?.StartOrResume);
        Add(T("_Pause"), _vm.PauseCommand, keys?.Pause);
        Add(T("Add a _comment"), _vm.AddCommentCommand, keys?.Comment);
        Add(T("_Screenshot now"), _vm.CaptureNowCommand, keys?.CaptureNow);
        Add(T("S_top and review"), _vm.StopCommand, keys?.Stop);
        menu.Items.Add(new System.Windows.Controls.Separator());
        var show = new System.Windows.Controls.MenuItem { Header = T("S_how ClickTrail") };
        show.Click += (_, _) => RestoreFromPill();
        menu.Items.Add(show);
        return menu;
    }

    private void CopyForAiButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }.Grows();
        foreach (var pack in ClickTrail.Export.Ai.PromptPacks.All)
        {
            menu.Items.Add(MenuItemWithTip(pack.Title.Replace("_", "__"), _vm.CopyForAiCommand, pack.Title,
                pack.Prompt.Length == 0
                    ? T("Copies the steps as text and as structured data, with no request. Private details found by the privacy check are hidden; screenshots are not included.")
                    : T($"Copies the steps with this request, ready to paste into an assistant: \u201C{pack.Prompt}\u201D"), pack));
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void PrivacyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        ToolsMenu(button).IsOpen = true;
        e.Handled = true;
    }

    internal System.Windows.Controls.ContextMenu ToolsMenu(UIElement? button)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }.Grows();
        menu.Items.Add(MenuItemWithTip(T("Guide _statistics"), _vm.StatisticsCommand, T("Guide statistics"),
            T("How many steps and notes the guide has, how long it took, the slowest step and how many screenshots it holds.")));
        menu.Items.Add(MenuItemWithTip(T("C_ompare with another recording..."), _vm.CompareCommand, T("Compare with another recording"),
            T("Choose another recording of the same task to see which steps were added, removed or changed.")));
        menu.Items.Add(MenuItemWithTip(T("Put in steps from the step _library..."), _vm.StepLibraryCommand, T("Step library"),
            T("Steps that come back in many guides, such as signing in, are kept once and put into each of them. Keep steps with More\u2026 under a step.")));
        menu.Items.Add(MenuItemWithTip(T("_Names for programs..."), _vm.NamesCommand, T("Names for programs"),
            T("Say what the shortcuts of a program do and what its controls are called. Recordings use the names from then on, and so can this guide.")));
        menu.Items.Add(MenuItemWithTip(T("Save several _guides..."), _vm.SaveSeveralCommand, T("Save several guides"),
            T("Save many guides at once, each as several kinds of file. They are made in the background while you go on working.")));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(MenuItemWithTip(T("_Check for private information..."), _vm.CheckPrivacyCommand, T("Check for private information"),
            T("Looks for e-mail addresses, numbers, names and similar details in the step texts and, on this computer, in the text of every screenshot. You choose what to hide.")));
        menu.Items.Add(MenuItemWithTip(T("_Replace my user name, computer name and user folder in the texts"), _vm.RemoveIdentityCommand,
            T("Replace my names in the texts"),
            T("Changes your user name to [user], the computer name to [computer] and your user folder to %USERPROFILE% in every step text. Undo (Ctrl+Z) puts them back.")));
        menu.Items.Add(new System.Windows.Controls.Separator());
        string off = _vm.TextHelperAllowed ? "" : T(" Your organisation has turned this off.");
        menu.Items.Add(MenuItemWithTip(T("Write the steps as _instructions..."), _vm.RewriteStepsCommand, T("Write the steps as instructions"),
            T("A language model that you choose in Settings writes each step as one clear sentence. You see both texts and tick the ones to use.") + off));
        menu.Items.Add(MenuItemWithTip(T("Write a title and an intro_duction..."), _vm.WriteIntroductionCommand, T("Write a title and an introduction"),
            T("The same model writes what the guide is for, from what its steps do. You read it first.") + off));
        menu.Items.Add(MenuItemWithTip(T("Put the guide into ano_ther language..."), _vm.TranslateGuideCommand, T("Another language"),
            T("Every text of the guide in one list, to write in another language by hand, in a file for a translator, or with the text helper. It can become a guide of its own.")));
        menu.Items.Add(new System.Windows.Controls.Separator());
        var videos = MenuItemWithTip(T("_Video editor"), _vm.VideoEditorCommand, T("Video editor"),
            T("Make a lesson or a how-to video from scenes, words and pictures. It opens in a window of its own; this guide stays as it is."));
        videos.InputGestureText = _vm.Keys["videos"];
        menu.Items.Add(videos);
        return menu;
    }

    /// <summary>A menu item with a titled tooltip that opens to the right, so it never covers the next item.</summary>
    private static System.Windows.Controls.MenuItem MenuItemWithTip(string header, System.Windows.Input.ICommand command, string title, string tip, object? parameter = null)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header, Command = command, CommandParameter = parameter, ToolTip = tip };
        ClickTrail.Presentation.Controls.Tip.SetTitle(item, title);
        System.Windows.Controls.ToolTipService.SetPlacement(item, System.Windows.Controls.Primitives.PlacementMode.Right);
        return item;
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

    /// <summary>The states in which the small pill can stand in for the window.</summary>
    internal static bool KeepsPill(ClickTrail.Core.State.RecorderState state) =>
        state is ClickTrail.Core.State.RecorderState.Recording or ClickTrail.Core.State.RecorderState.Paused
            or ClickTrail.Core.State.RecorderState.Commenting;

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
            MaxWidth = double.PositiveInfinity;
            MinWidth = (double)FindResource("ReviewWindowMinWidth");
            MinHeight = (double)FindResource("ReviewWindowMinHeight");
            Width = (double)FindResource("ReviewWindowWidth");
            Height = (double)FindResource("ReviewWindowHeight");
            this.Fit();
            KeepOnScreen();
            Review.ScrollToTop();
        }
        else
        {
            MinWidth = 0;
            MinHeight = 0;
            ResizeMode = ResizeMode.CanMinimize;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            MaxWidth = TextSize.Screen.Width;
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

    /// <summary>
    /// The window's keys. A text box gets a key before this does, so its own Ctrl+Z and Ctrl+Y change the text, and only what it has no use
    /// for changes the recording.
    /// </summary>
    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var key = e.Key switch { System.Windows.Input.Key.System => e.SystemKey, System.Windows.Input.Key.ImeProcessed => e.ImeProcessedKey, var k => k };
        if (_vm.Press(key, System.Windows.Input.Keyboard.Modifiers)) e.Handled = true;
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
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }.Grows();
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
        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = T("Open a _project..."), Command = _vm.OpenProjectCommand, InputGestureText = _vm.Keys["open"] });
        menu.IsOpen = true;
    }

    private void ShowTour() => new TourWindow(Tour.With(_vm.Keys).ToArray()) { Owner = IsVisible ? this : null }.ShowDialog();

    private void ShowWhatsNew() => new TourWindow(new Tour.Page(T($"What's new in ClickTrail {WhatsNew.Version}"),
        string.Join("\n", WhatsNew.Items.Select(i => "• " + i)))) { Owner = IsVisible ? this : null, Title = T("What's new - ClickTrail") }.ShowDialog();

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
            _screens.Dispose();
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
        if (ok && _vm.VideoEditors is { IsOpen: true })
        {
            // A video is still being edited: only the toolbar goes.
            _vm.LeaveReview();
            _ = Dispatcher.BeginInvoke(new Action(StayAway));
        }
        else if (ok)
        {
            // RequestCloseAsync often completes synchronously (nothing to save), i.e. while this Closing event is
            // still running; WPF forbids calling Close() then, so close on the next dispatcher turn.
            _closeApproved = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }
}
