using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Reads a real window of the test's own, which nobody sees and which never takes the keyboard.</summary>
public sealed class ShownTextReaderTests
{
    [Fact]
    public void Reads_real_fields_and_never_a_password() => StaTest.Run(() =>
    {
        var panel = new StackPanel { Width = 460 };
        T Put<T>(T element, string id, string? name = null) where T : FrameworkElement
        {
            AutomationProperties.SetAutomationId(element, id);
            if (name is not null) AutomationProperties.SetName(element, name);
            element.Margin = new Thickness(4);
            panel.Children.Add(element);
            return element;
        }
        var label = new TextBlock { Text = "Name:" };
        panel.Children.Add(label);
        AutomationProperties.SetLabeledBy(Put(new TextBox { Text = "Contoso", Height = 24 }, "txtName"), label);
        Put(new TextBox { Text = "one\r\ntwo", AcceptsReturn = true, Height = 70 }, "txtNotes", "Notes");
        Put(new TextBox { Text = "fixed", IsReadOnly = true, Height = 24 }, "txtFixed", "Total");
        Put(new PasswordBox { Password = "hunter2", Height = 24 }, "txtSecret", "hunter2");
        Put(new Button { Content = "Save", Height = 24 }, "btnSave");
        var page = Put(new RichTextBox { Height = 150 }, "docText", "Text");
        page.Document.Blocks.Clear();
        page.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("class Orders")));
        page.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("{ }")));

        var window = new Window { Title = "Order Desk", Width = 500, Height = 560, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, Content = panel };
        using var reader = new ShownTextReader();
        try
        {
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;

            FieldReading Read(string id) => Off(() =>
            {
                var root = AutomationElement.FromHandle(handle);
                var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
                Assert.NotNull(element);
                return reader.Read(element);
            });

            var name = Read("txtName");
            Assert.Equal(("Contoso", "Name:", "txtName", "edit"), (name.Text, name.Name, name.Id, name.ControlType));
            Assert.Equal((true, false, false, false), (name.TakesText, name.IsLong, name.IsDocument, name.IsPassword));
            Assert.NotNull(name.Place);
            var notes = Read("txtNotes");
            Assert.Equal(("one\ntwo", "Notes", true), (notes.Text, notes.Name, notes.IsLong));
            Assert.False(Read("txtFixed").TakesText);
            var secret = Read("txtSecret");
            Assert.Equal((null, null, true), (secret.Text, secret.Name, secret.IsPassword));      // not even what the program gives as its name
            Assert.False(Read("btnSave").TakesText);
            var document = Read("docText");
            Assert.Equal((true, true, false), (document.IsDocument, document.IsLong, document.IsPart));
            Assert.Equal("class Orders\n{ }", document.Text!.TrimEnd('\n'));

            // The same field has the same key, and can be asked again by it.
            Assert.Equal(name.Key, Read("txtName").Key);
            Assert.Equal("Contoso", Off(() => reader.ReadAgainAsync(name.Key).GetAwaiter().GetResult())!.Text);
            Assert.Null(Off(() => reader.ReadAgainAsync("nothing").GetAwaiter().GetResult()));
            // The window is not the one in front, so nothing is said about the keyboard.
            Assert.Null(Off(() => reader.ReadFieldAsync(handle.ToInt64()).GetAwaiter().GetResult()));

            // The largest text of the window is what it shows.
            var shown = Off(() => reader.ReadShownAsync(handle.ToInt64(), true).GetAwaiter().GetResult());
            Assert.Equal("class Orders\n{ }", shown!.Text!.TrimEnd('\n'));
            Assert.Equal(document.Place, shown.Place);
            var where = Off(() => reader.ReadShownAsync(handle.ToInt64(), false).GetAwaiter().GetResult());
            Assert.Null(where!.Text);
            Assert.True(where.Place is { Width: > 400, Height: > 400 });
        }
        finally { window.Close(); }

        // The window needs its own thread to answer, so the questions are asked from another one.
        static T Off<T>(Func<T> ask)
        {
            var frame = new DispatcherFrame();
            var task = Task.Run(ask);
            task.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            return task.Result;
        }
    });

    [Fact]
    public void The_text_of_a_terminal_is_looked_for_in_the_part_that_fills_most_of_the_window() => StaTest.Run(() =>
    {
        const int Child = 0x40000000, Visible = 0x10000000, Titled = 0x00CF0000, NeverInFront = 0x08000000;
        using var window = new HwndSource(new HwndSourceParameters("Session A", 640, 480) { WindowStyle = Titled, ExtendedWindowStyle = NeverInFront, PositionX = -20000, PositionY = 0 });
        ShowWindow(window.Handle, 4);
        var bar = CreateWindowEx(0, "STATIC", "bar", Child | Visible, 0, 0, 600, 40, window.Handle, 0, 0, 0);
        Assert.Equal(new PixelPoint(0, 0), Corner(bar, window.Handle));
        var plain = ShownTextReader.ScreenOf(window.Handle)!.Value;     // a bar is no screen: the whole window without its title
        Assert.True(plain is { Width: > 560, Height: > 400 });
        CreateWindowEx(0, "STATIC", "screen", Child | Visible, 0, 40, 600, 380, window.Handle, 0, 0, 0);
        CreateWindowEx(0, "STATIC", "hidden", Child, 0, 60, 600, 360, window.Handle, 0, 0, 0);
        Assert.Equal(new PixelRect(plain.X, plain.Y + 40, 600, 380), ShownTextReader.ScreenOf(window.Handle));
        Assert.Null(ShownTextReader.ScreenOf(IntPtr.Zero));

        // A classic text box says itself whether it has several lines, however high it is.
        using var reader = new ShownTextReader();
        FieldReading Classic(string text, int more)
        {
            var box = CreateWindowEx(0, "EDIT", text, Child | Visible | more, 0, 40, 300, 90, window.Handle, 0, 0, 0);
            var frame = new DispatcherFrame();
            var task = Task.Run(() => reader.Read(AutomationElement.FromHandle(box)));
            task.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            return task.Result;
        }
        var one = Classic("4417", 0);
        Assert.Equal(("4417", false, false), (one.Text, one.IsLong, one.IsPassword));
        Assert.True(Classic("4417", 4).IsLong);
        var secret = Classic("4417", 0x20);
        Assert.Equal((null, true), (secret.Text, secret.IsPassword));

        static PixelPoint Corner(IntPtr child, IntPtr parent)
        {
            var at = new Point2();
            MapWindowPoints(child, parent, ref at, 1);
            return new PixelPoint(at.X, at.Y);
        }
    });

    private struct Point2 { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Point2 point, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int more, string kind, string text, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
}
