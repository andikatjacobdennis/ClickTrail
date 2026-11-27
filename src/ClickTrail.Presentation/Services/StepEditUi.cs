using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ClickTrail.Presentation.Services;

public sealed record StepEdit(string Description, string? Note);
public sealed record RecordingDetails(string? Title, string? Author, string? Summary);

/// <summary>Small forms used by review editing. Returns null when the user cancels.</summary>
public interface IStepEditUi
{
    StepEdit? EditStep(int stepNumber, string description, string? note);
    /// <summary>Edits the text of a note step.</summary>
    string? EditNote(int stepNumber, string text);
    /// <summary>Asks for the text of a new note.</summary>
    string? AskNote(string heading);
    RecordingDetails? EditDetails(RecordingDetails current);
}

/// <summary>Used when no form UI is available (tests that do not edit); every form is "cancelled".</summary>
public sealed class NullStepEditUi : IStepEditUi
{
    public static NullStepEditUi Instance { get; } = new();
    public StepEdit? EditStep(int stepNumber, string description, string? note) => null;
    public string? EditNote(int stepNumber, string text) => null;
    public string? AskNote(string heading) => null;
    public RecordingDetails? EditDetails(RecordingDetails current) => null;
}

/// <summary>WPF implementation: one simple form window, themed by the active palette and the Fluent theme.</summary>
public sealed class StepEditUi : IStepEditUi
{
    public StepEdit? EditStep(int stepNumber, string description, string? note)
    {
        var form = new FormWindow($"Edit step {stepNumber}");
        var desc = form.AddField("_Description:", description, multiline: false);
        var n = form.AddField("_Note shown under the step (optional):", note ?? "", multiline: true);
        return form.ShowForm() ? new StepEdit(desc.Text, n.Text) : null;
    }

    public string? EditNote(int stepNumber, string text)
    {
        var form = new FormWindow($"Edit note (step {stepNumber})");
        var box = form.AddField("_Text of the note:", text, multiline: true);
        return form.ShowForm() && !string.IsNullOrWhiteSpace(box.Text) ? box.Text : null;
    }

    public string? AskNote(string heading)
    {
        var form = new FormWindow(heading);
        var text = form.AddField("_Text of the note (tip, warning or explanation):", "", multiline: true);
        return form.ShowForm() && !string.IsNullOrWhiteSpace(text.Text) ? text.Text : null;
    }

    public RecordingDetails? EditDetails(RecordingDetails current)
    {
        var form = new FormWindow("Title and details");
        var title = form.AddField("_Title:", current.Title ?? "", multiline: false);
        var author = form.AddField("_Author (optional):", current.Author ?? "", multiline: false);
        var summary = form.AddField("_Introduction (optional):", current.Summary ?? "", multiline: true);
        return form.ShowForm() ? new RecordingDetails(title.Text, author.Text, summary.Text) : null;
    }

    /// <summary>Label + text box rows with OK/Cancel; Enter in a single-line box confirms, Esc cancels.</summary>
    private sealed class FormWindow : Window
    {
        private readonly StackPanel _fields = new();
        private TextBox? _first;

        public FormWindow(string title)
        {
            Title = title;
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
            WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = 520;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "DialogBackgroundBrush");
            SetResourceReference(FontFamilyProperty, "UiFontFamily");
            SetResourceReference(FontSizeProperty, "UiFontSize");

            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
            ok.Click += (_, _) => DialogResult = true;
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 96 };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var root = new StackPanel();
            root.SetResourceReference(MarginProperty, "DialogPadding");
            root.Children.Add(_fields);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (_, _) => { _first?.Focus(); _first?.SelectAll(); };
        }

        public TextBox AddField(string label, string value, bool multiline)
        {
            var box = new TextBox
            {
                Text = value,
                AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                Height = multiline ? 110 : double.NaN,
                Margin = new Thickness(0, 4, 0, 12),
            };
            var caption = new Label { Content = label, Target = box, Padding = new Thickness(0) };
            System.Windows.Automation.AutomationProperties.SetName(box, label.Replace("_", "").TrimEnd(':'));
            _fields.Children.Add(caption);
            _fields.Children.Add(box);
            _first ??= box;
            if (multiline) box.PreviewKeyDown += (_, e) =>
            {
                // Ctrl+Enter confirms from a multi-line box (plain Enter adds a line).
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { DialogResult = true; e.Handled = true; }
            };
            return box;
        }

        public bool ShowForm() => ShowDialog() == true;
    }
}
