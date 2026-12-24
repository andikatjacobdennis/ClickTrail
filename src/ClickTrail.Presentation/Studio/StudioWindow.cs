using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.Views;

namespace ClickTrail.Presentation.Studio;

/// <summary>The window of the video editor.</summary>
public sealed class StudioWindow : Window
{
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };

    public StudioWindow(StudioServices services)
    {
        Vm = new StudioViewModel(services);
        View = new StudioView(Vm);
        Content = View;
        SetBinding(TitleProperty, new Binding(nameof(StudioViewModel.Title)) { Source = Vm, Mode = BindingMode.OneWay });
        AutomationProperties.SetName(this, T("Video editor"));
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/ClickTrail.Presentation;component/Assets/ClickTrail.ico"));
        SetResourceReference(BackgroundProperty, "ToolbarBackgroundBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily");
        SetResourceReference(FontSizeProperty, "UiFontSize");
        var room = TextSize.Screen;
        double size = SizeOn(room);
        (Width, Height) = (Math.Min(1440 * size, room.Width * 0.94), Math.Min(920 * size, room.Height * 0.94));
        (MinWidth, MinHeight) = (Math.Min(Least.Width * size, room.Width), Math.Min(Least.Height * size, room.Height));
        if (size > 1)
        {
            View.LayoutTransform = new ScaleTransform(size, size);
            TextOptions.SetTextFormattingMode(View, TextFormattingMode.Ideal);
        }
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // The keys work wherever the focus is, so the window looks at them first.
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, var k => k };
            if (View.Press(key, Keyboard.Modifiers, Keyboard.FocusedElement)) e.Handled = true;
        };
        Vm.PaletteRequested += (_, _) => new CommandPaletteWindow(Vm.PaletteEntries()) { Owner = this }.ShowDialog();
        Vm.ShortcutsRequested += (_, _) => new StudioKeysWindow(Vm.KeysPage()) { Owner = this }.ShowDialog();
        _watch.Tick += (_, _) => Vm.Watch();
        Loaded += (_, _) => { _watch.Start(); Vm.StartQueue(); };
        // Coming back from another program: look at once whether the file was changed there.
        Activated += (_, _) => Vm.Watch();
        Closing += (_, e) => { View.Commit(); if (!e.Cancel && !Vm.Leave()) e.Cancel = true; };
        Closed += (_, _) => { _watch.Stop(); Vm.Dispose(); };
    }

    public StudioViewModel Vm { get; }
    public StudioView View { get; }

    /// <summary>The editor needs this much room: the scenes, the picture, the settings and the timeline are seen together.</summary>
    internal static readonly Size Least = new(980, 600);

    /// <summary>Its text is as large as the system's setting says, as far as everything still has its room on the screen.</summary>
    internal static double SizeOn(Size screen) => Math.Max(1, Math.Min(TextSize.Factor, Math.Min(screen.Width / Least.Width, screen.Height / Least.Height)));
}

/// <summary>All keys of the editor on one page, in columns, where they can be changed.</summary>
public sealed class StudioKeysWindow : Window
{
    internal StudioKeysWindow(ViewModels.KeysViewModel page)
    {
        Title = T("Keyboard shortcuts of the video editor - ClickTrail");
        (Width, Height) = (Math.Min(1220, SystemParameters.WorkArea.Width * 0.94), Math.Min(800, SystemParameters.WorkArea.Height * 0.94));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Dress();
        Content = Page(page);
        this.Grow();
        // The page sees the keys first: Esc can also mean that a command keeps the ones it has.
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { Close(); e.Handled = true; } };
        Closed += (_, _) => page.Dispose();
    }

    internal static KeysView Page(ViewModels.KeysViewModel page) => new() { DataContext = page, Margin = new Thickness(24, 18, 12, 18) };
}
