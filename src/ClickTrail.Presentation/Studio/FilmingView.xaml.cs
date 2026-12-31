using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>Filming one's face, over the whole of the video editor. Everything it does is in <see cref="FilmingViewModel"/>.</summary>
public sealed partial class FilmingView : UserControl
{
    private FilmingViewModel? _vm;

    public FilmingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Take(DataContext as FilmingViewModel);
        // After a click the keys belong to the scene again: Space plays, and does not press the same button once more.
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => { if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice) Rest(); }), true);
    }

    /// <summary>Lets the keys go to no button: R films, Space plays.</summary>
    internal void Rest() => Scene.Focus();

    private void Take(FilmingViewModel? vm)
    {
        if (_vm is not null) { _vm.Pictured -= OnPictured; _vm.Drawn -= Scene.Show; _vm.PropertyChanged -= OnChanged; }
        _vm = vm;
        Own.Clear();
        Scene.Clear();
        if (vm is null) return;
        vm.Pictured += OnPictured;
        vm.Drawn += Scene.Show;
        vm.PropertyChanged += OnChanged;
    }

    private void OnPictured(FaceSight sight) => Own.ShowGrey(sight.Picture.Pixels, sight.Picture.Width, sight.Picture.Height, sight.Head, sight.State == LiveFaceState.Following);

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilmingViewModel.Words)) Said.ScrollToTop();
        // Long words go along while the scene plays, so that nobody loses the place.
        else if (e.PropertyName == nameof(FilmingViewModel.TimeText) && _vm is { } plays && (plays.State == FilmingState.Filming || plays.IsWatching)) Said.ScrollToVerticalOffset(plays.Played * Said.ScrollableHeight);
        // A camera that is off shows nothing: its last picture would look as if it were on.
        else if (e.PropertyName == nameof(FilmingViewModel.State) && _vm is { } vm && (vm.IsFailed || vm.State == FilmingState.Opening)) Own.Clear();
    }

    private void Cameras_Opened(object sender, EventArgs e) { if (_vm is not null) _ = _vm.ReadCamerasAsync(); }

    /// <summary>What a key does here. True when it was used.</summary>
    internal bool Press(Key key, ModifierKeys held, object? focused) => _vm is not null && key != Key.Tab && !DrawingView.Keeps(focused, key, held) && _vm.Press(key, held);
}

/// <summary>Gives a button of this layer what it does, its key and its name: st:Films.Action="film".</summary>
public static class Films
{
    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached("Action", typeof(string), typeof(Films), new PropertyMetadata(null, (o, e) => Draws.Bind(o, e.NewValue as string, FilmingViewModel.KeysOf)));
    public static string? GetAction(DependencyObject o) => (string?)o.GetValue(ActionProperty);
    public static void SetAction(DependencyObject o, string? value) => o.SetValue(ActionProperty, value);
}
