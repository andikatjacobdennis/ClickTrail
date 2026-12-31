using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Presentation.Controls;

namespace ClickTrail.Presentation.Studio;

/// <summary>The drawing board, over the whole of the video editor. Everything it does is in <see cref="DrawingViewModel"/>.</summary>
public sealed partial class DrawingView : UserControl
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DrawingViewModel? _vm;
    private bool _running;

    public DrawingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Take(DataContext as DrawingViewModel);
        Unloaded += (_, _) => Run(false);
        // After a click the keys belong to the paper again: Space plays, and does not press the same button once more.
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => { if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice) Paper.Focus(); }), true);
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, e) => { if (e.OriginalSource is ComboBox { IsDropDownOpen: true } && InputManager.Current.MostRecentInputDevice is not KeyboardDevice) Dispatcher.BeginInvoke(() => Paper.Focus()); }), true);
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => Paper.Focus()), true);
    }

    public static readonly DependencyProperty ThumbWidthProperty = DependencyProperty.Register(nameof(ThumbWidth), typeof(double), typeof(DrawingView), new PropertyMetadata(96.0));
    /// <summary>How wide the small pictures are: of the paper's shape.</summary>
    public double ThumbWidth { get => (double)GetValue(ThumbWidthProperty); set => SetValue(ThumbWidthProperty, value); }

    internal DrawingPaper Sheet => Paper;

    private void Take(DrawingViewModel? vm)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnChanged;
        Paper.Vm = _vm = vm;
        if (vm is null) { Run(false); return; }
        vm.PropertyChanged += OnChanged;
        ThumbWidth = Math.Clamp(54 * vm.Board.Width / vm.Board.Height, 26, 150);
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DrawingViewModel.IsPlaying)) Run(_vm!.IsPlaying);
    }

    /// <summary>Pictures are asked for only while the film plays.</summary>
    private void Run(bool run)
    {
        if (run == _running) return;
        _running = run;
        if (run) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => _vm?.Tick(_clock.Elapsed.TotalSeconds);

    /// <summary>What a key does at the board. True when it was used.</summary>
    internal bool Press(Key key, ModifierKeys held, object? focused)
    {
        if (_vm is null || key == Key.Tab) return false;
        if (focused == Own && key == Key.Enter && held == ModifierKeys.None) { Own.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); Own.SelectAll(); return true; }
        if (focused == Own && key == Key.Escape && held == ModifierKeys.None) { Own.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget(); Paper.Focus(); return true; }
        return !Keeps(focused, key, held) && _vm.Press(key, held, focused is TextBox);
    }

    /// <summary>Keys that a control in a layer over the editor uses itself: the arrows in a list, Space on a button.</summary>
    internal static bool Keeps(object? focused, Key key, ModifierKeys held)
    {
        bool plain = (held & (ModifierKeys.Control | ModifierKeys.Alt)) == 0;
        return focused switch
        {
            ComboBoxItem => plain,
            ComboBox { IsDropDownOpen: true } => plain,
            ComboBox => plain && key is Key.Up or Key.Down or Key.Space or Key.Enter or Key.F4,
            Slider => plain && key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown,
            RadioButton => held == ModifierKeys.None && key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Space,
            ButtonBase => held == ModifierKeys.None && key is Key.Space or Key.Enter,
            _ => false,
        };
    }

    private void Ink_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: InkRow ink }) _vm?.Take(ink); }

    private void Strip_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (Strip.SelectedItem is { } row) Strip.ScrollIntoView(row); }
}

/// <summary>Gives a button of the drawing board what it does, its key and its name: st:Draws.Action="add".</summary>
public static class Draws
{
    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached("Action", typeof(string), typeof(Draws), new PropertyMetadata(null, OnAction));
    public static string? GetAction(DependencyObject o) => (string?)o.GetValue(ActionProperty);
    public static void SetAction(DependencyObject o, string? value) => o.SetValue(ActionProperty, value);

    private static void OnAction(DependencyObject o, DependencyPropertyChangedEventArgs e) => Bind(o, e.NewValue as string, DrawingViewModel.KeysOf);

    /// <summary>For every layer over the editor: the button does what the layer's Actions say under this name.</summary>
    internal static void Bind(DependencyObject o, string? id, Func<string, string> keys)
    {
        if (id is null || o is not ButtonBase b) return;
        b.SetBinding(ButtonBase.CommandProperty, new Binding($"Actions[{id}]"));
        Tip.SetShortcut(b, keys(id));
        ToolTipService.SetShowOnDisabled(b, true);
        // Its title is written after this in the page: a screen reader says it too.
        b.SetBinding(AutomationProperties.NameProperty, new Binding { Path = new PropertyPath(Tip.TitleProperty), RelativeSource = RelativeSource.Self });
    }
}

/// <summary>Whether two things are the same one.</summary>
public sealed class SameThing : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.Length == 2 && Equals(values[0], values[1]);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A colour as a brush.</summary>
public sealed class PlainBrush : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { var b = new SolidColorBrush(value is Color c ? c : Colors.Transparent); b.Freeze(); return b; }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
