using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClickTrail.Core.Model;
using ClickTrail.Presentation.Controls;

namespace ClickTrail.Presentation.Services;

/// <param name="Text">What was typed or shown, as it is now; null when the form did not show it.</param>
public sealed record StepEdit(string Description, string? Note, string? Text = null);
public sealed record RecordingDetails(string? Title, string? Author, string? Summary);
/// <summary>Steps to keep in the step library: their name there, and which ("3", "2-5" or "1, 4-6").</summary>
public sealed record StepsToKeep(string Name, string Steps);

/// <summary>Small forms used by review editing. Returns null when the user cancels.</summary>
public interface IStepEditUi
{
    /// <param name="kept">The text that stands under the step, when it has one.</param>
    StepEdit? EditStep(int stepNumber, string description, string? note, KeptText? kept = null);
    /// <summary>Edits the text of a note step.</summary>
    string? EditNote(int stepNumber, string text);
    /// <summary>Asks for the text of a new note.</summary>
    string? AskNote(string heading);
    RecordingDetails? EditDetails(RecordingDetails current);
    /// <summary>Asks which steps to keep in the step library, and under which name.</summary>
    StepsToKeep? AskStepsToKeep(StepsToKeep current, int count) => null;
}

/// <summary>Used when no form UI is available (tests that do not edit); every form is "cancelled".</summary>
public sealed class NullStepEditUi : IStepEditUi
{
    public static NullStepEditUi Instance { get; } = new();
    public StepEdit? EditStep(int stepNumber, string description, string? note, KeptText? kept = null) => null;
    public string? EditNote(int stepNumber, string text) => null;
    public string? AskNote(string heading) => null;
    public RecordingDetails? EditDetails(RecordingDetails current) => null;
}

/// <summary>WPF implementation: one simple form window, themed by the active palette and the Fluent theme.</summary>
public sealed class StepEditUi : IStepEditUi
{
    public StepEdit? EditStep(int stepNumber, string description, string? note, KeptText? kept = null)
    {
        var (form, read) = StepForm(stepNumber, description, note, kept);
        return form.ShowForm() ? read() : null;
    }

    /// <summary>The window of <see cref="EditStep"/>, not shown yet, and what is written in it.</summary>
    private static (FormWindow Form, Func<StepEdit> Read) StepForm(int stepNumber, string description, string? note, KeptText? kept)
    {
        var form = new FormWindow(T($"Edit step {stepNumber}"));
        var desc = form.AddField(T("_Description:"), description, multiline: false);
        var text = kept is null ? null : form.AddCode(kept.Kind switch
        {
            KeptTextKind.Code => T("_Code on the screen (empty to leave it out):"),
            KeptTextKind.Terminal => T("_Text in the terminal (empty to leave it out):"),
            _ => T("_Typed text (empty to leave it out):"),
        }, kept.Text);
        var n = form.AddField(T("_Note shown under the step (optional):"), note ?? "", multiline: true);
        return (form, () => new StepEdit(desc.Text, n.Text, text?.Text));
    }

    /// <summary>The same windows for a picture of them.</summary>
    internal static Window WindowOfStep(int stepNumber, string description, string? note, KeptText? kept) => StepForm(stepNumber, description, note, kept).Form;
    internal static Window WindowOfDetails(RecordingDetails current) => DetailsForm(current).Form;
    internal static Window WindowOfKeeping(StepsToKeep current, int count) => KeepForm(current, count).Form;

    public string? EditNote(int stepNumber, string text)
    {
        var form = new FormWindow(T($"Edit note (step {stepNumber})"));
        var box = form.AddField(T("_Text of the note:"), text, multiline: true);
        return form.ShowForm() && !string.IsNullOrWhiteSpace(box.Text) ? box.Text : null;
    }

    public string? AskNote(string heading)
    {
        var form = new FormWindow(heading);
        var text = form.AddField(T("_Text of the note (tip, warning or explanation):"), "", multiline: true);
        return form.ShowForm() && !string.IsNullOrWhiteSpace(text.Text) ? text.Text : null;
    }

    public RecordingDetails? EditDetails(RecordingDetails current)
    {
        var (form, read) = DetailsForm(current);
        return form.ShowForm() ? read() : null;
    }

    private static (FormWindow Form, Func<RecordingDetails> Read) DetailsForm(RecordingDetails current)
    {
        var form = new FormWindow(T("Title and details"));
        var title = form.AddField(T("_Title:"), current.Title ?? "", multiline: false);
        var author = form.AddField(T("_Author (optional):"), current.Author ?? "", multiline: false);
        var summary = form.AddField(T("_Introduction (optional):"), current.Summary ?? "", multiline: true);
        return (form, () => new RecordingDetails(title.Text, author.Text, summary.Text));
    }

    public StepsToKeep? AskStepsToKeep(StepsToKeep current, int count)
    {
        var (form, read) = KeepForm(current, count);
        return form.ShowForm() ? read() : null;
    }

    private static (FormWindow Form, Func<StepsToKeep> Read) KeepForm(StepsToKeep current, int count)
    {
        var form = new FormWindow(T("Keep in the step library"));
        form.AddWords(T("The steps are kept with their screenshots as they are now, to be put into other guides. Hide private details in them first."));
        var name = form.AddField(T("_Name:"), current.Name, multiline: false);
        var steps = form.AddField(T(count, "_Step:", $"_Steps, such as 3, 2-5 or 1, 4-6 (the guide has {count}):"), current.Steps, multiline: false);
        return (form, () => new StepsToKeep(name.Text, steps.Text));
    }

    /// <summary>Label + text box rows with OK/Cancel; Enter in a single-line box confirms, Esc cancels.</summary>
    private sealed class FormWindow : Window
    {
        private readonly StackPanel _fields = new();
        private TextBox? _first;

        public FormWindow(string title)
        {
            Title = title;
            SizeToContent = SizeToContent.Height;
            Width = 520;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            this.Dress();

            var ok = new Button { Content = T("OK"), IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
            ok.Click += (_, _) => DialogResult = true;
            var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 96 };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            // On a low screen the fields scroll, and the buttons stay in sight.
            var root = new Grid { RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
            root.SetResourceReference(MarginProperty, "DialogPadding");
            var page = new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            LongPage.SetName(page, T("Fields"));
            LongPage.SetKeepsClear(page, true);
            root.Children.Add(page);
            Grid.SetRow(buttons, 1);
            root.Children.Add(buttons);
            Content = root;
            this.Grow();
            Loaded += (_, _) => { _first?.Focus(); _first?.SelectAll(); };
        }

        public void AddWords(string text) => _fields.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });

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

        /// <summary>A text whose lines and columns stay as they are.</summary>
        public TextBox AddCode(string label, string value)
        {
            var box = AddField(label, value, multiline: true);
            box.TextWrapping = TextWrapping.NoWrap;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New");
            box.Height = 190;
            box.MaxLength = KeptText.MaxLength;
            return box;
        }

        public bool ShowForm()
        {
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
            WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            return ShowDialog() == true;
        }
    }
}
