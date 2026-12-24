using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

/// <summary>The page on which a window's keys are listed and changed.</summary>
public partial class KeysView : UserControl
{
    public KeysView() => InitializeComponent();


    private KeysViewModel? Vm => DataContext as KeysViewModel;

    /// <summary>While a command waits for its keys, every key goes to it: also Tab, Enter, Esc, and the ones that would close the window.</summary>
    private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Press(e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, var k => k }, Keyboard.Modifiers, e.IsRepeat)) e.Handled = true;
    }

    /// <param name="again">The key is still held down: from selecting the command, for example. That is not an answer yet.</param>
    internal bool Press(Key key, ModifierKeys held, bool again) => Vm is { IsListening: true } vm && (again || vm.Press(key, held));

    /// <summary>A click anywhere else ends the waiting.</summary>
    private void Page_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is Button { DataContext: KeyRow { IsListening: true } }) return;
        Vm?.StopListening();
    }

    private void Page_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not Button { DataContext: KeyRow { IsListening: true } }) Vm?.StopListening();
    }
}
