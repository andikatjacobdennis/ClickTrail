using System.ComponentModel;
using System.Windows;

namespace StepsRecorder.Presentation.Views;

/// <summary>The comment entry box shown on top of the highlight overlay.</summary>
public partial class CommentDialogWindow : Window
{
    private bool _completed;

    public CommentDialogWindow()
    {
        InitializeComponent();
    }

    public event EventHandler<string>? Confirmed;
    public event EventHandler? Cancelled;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_completed) return;
        _completed = true;
        Confirmed?.Invoke(this, CommentBox.Text);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();

    private void Cancel()
    {
        if (_completed) return;
        _completed = true;
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        Cancel(); // closing with the caption button cancels
    }
}
