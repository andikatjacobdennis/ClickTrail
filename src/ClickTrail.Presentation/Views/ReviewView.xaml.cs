using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

/// <summary>Review document. Code-behind only handles in-document navigation (scrolling to items).</summary>
public partial class ReviewView : UserControl
{
    public ReviewView()
    {
        InitializeComponent();
    }

    private RecorderViewModel? Vm => DataContext as RecorderViewModel;

    public void ScrollToTop() => FindScroller()?.ScrollToTop();

    /// <summary>Brings a step into view after an edit (moving, inserting, editing).</summary>
    public void ScrollToStep(int number) => ScrollToItem(Vm?.ReviewSteps.FirstOrDefault(s => s.Number == number));

    private ScrollViewer? FindScroller() =>
        Document.Template.FindName("PART_Scroller", Document) as ScrollViewer;

    private void ScrollToItem(object? item)
    {
        if (item is null || Vm is null) return;
        int index = Vm.ReviewItems.IndexOf(item);
        if (index < 0) return;
        var panel = FindPanel(Document);
        panel?.BringIndexIntoViewPublic(index);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (Document.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
                container.BringIntoView(new Rect(0, 0, container.ActualWidth, Math.Min(container.ActualHeight, 1)));
        });
    }

    private static VirtualizingStackPanel? FindPanel(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is VirtualizingStackPanel p) return p;
            var found = FindPanel(child);
            if (found is not null) return found;
        }
        return null;
    }

    private static StepViewModel? StepOf(object sender) => (sender as FrameworkContentElement)?.DataContext as StepViewModel;

    private void GoToSteps_Click(object sender, RoutedEventArgs e) =>
        ScrollToItem(Vm?.ReviewItems.OfType<StepViewModel>().FirstOrDefault());


    private void SlideShow_Click(object sender, RoutedEventArgs e)
    {
        var first = Vm?.ReviewSteps.FirstOrDefault(s => s.HasScreenshot) ?? Vm?.ReviewSteps.FirstOrDefault();
        if (first is not null && Vm is not null)
        {
            if (Window.GetWindow(this) is MainWindow main) main.ShowScreenshot(first);
        }
    }

    /// <summary>The less common step actions, in a menu under the step's "More..." link.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } step || Vm is not { } vm) return;
        var menu = MoreMenu(vm, step);
        // With the keyboard the pointer can be anywhere: the menu then opens at the link.
        if (sender is System.Windows.Documents.Hyperlink { IsKeyboardFocused: true, Parent: FrameworkElement link } && System.Windows.Input.InputManager.Current.MostRecentInputDevice is System.Windows.Input.KeyboardDevice)
            (menu.PlacementTarget, menu.Placement) = (link, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        menu.IsOpen = true;
        e.Handled = true;
    }

    internal static ContextMenu MoreMenu(RecorderViewModel vm, StepViewModel step)
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint }.Grows();
        void Add(string header, System.Windows.Input.ICommand command, string? tip = null) =>
            menu.Items.Add(new MenuItem { Header = header, Command = command, CommandParameter = step, ToolTip = tip });
        Add(T("Move _up"), vm.MoveUpCommand);
        Add(T("Move _down"), vm.MoveDownCommand);
        Add(T("Add a _note after this step..."), vm.AddNoteCommand, T("A text-only tip, warning or explanation"));
        menu.Items.Add(new Separator());
        Add(T("Put in steps from the _library..."), vm.StepLibraryCommand, T("Steps that were kept once for many guides, or steps of another guide"));
        Add(T("_Keep in the step library..."), vm.KeepStepsCommand, T("Keep this step, or several, to put them into other guides"));
        menu.Items.Add(new Separator());
        Add(T("_Merge with the next step"), vm.MergeWithNextCommand, T("One step with both texts and the first screenshot"));
        Add(T("_Split into two steps"), vm.SplitStepCommand, T("Two copies of this step, to edit separately"));
        menu.Items.Add(new Separator());
        Add(T("_Open the screenshot in another program"), vm.EditOutsideCommand, T("Change it in your image editor. When you save it there, it comes back here."));
        Add(T("Replace screenshot with a pi_cture..."), vm.ReplaceScreenshotCommand, T("Use a picture file as this step's screenshot. You can keep the marks you have made on the old one."));
        Add(T("_Paste screenshot from the clipboard"), vm.PasteScreenshotCommand, T("Use a copied picture or screen clip"));
        Add(T("Re_take the screenshot (3-second countdown)"), vm.RetakeScreenshotCommand, T("ClickTrail hides, counts down, and captures the screen the pointer is on"));
        Add(T("_Revert image"), vm.RevertImageCommand, T("Put back the screenshot as it was before the last change"));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = T("_Include in the export"),
            IsCheckable = false,
            IsChecked = step.IsIncluded,
            Command = vm.ToggleIncludeCommand,
            CommandParameter = step,
        });
        return menu;
    }

    // ------------------------------------------------------------------ thumbnails

    private Point? _dragStart;

    private void Thumbnails_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Thumbnails.SelectedItem is not { } item) return;
        if (item is ReviewHeaderViewModel) ScrollToTop();
        else ScrollToItem(item);
    }

    private void Thumbnails_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        _dragStart = e.GetPosition(Thumbnails);

    private void Thumbnails_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var now = e.GetPosition(Thumbnails);
        if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        if (ItemAt(start) is not StepViewModel step || Vm?.CanEdit != true) return;
        DragDrop.DoDragDrop(Thumbnails, new DataObject(typeof(StepViewModel), step), DragDropEffects.Move);
    }

    private void Thumbnails_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(StepViewModel)) && ItemAt(e.GetPosition(Thumbnails)) is StepViewModel
            ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Thumbnails_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(StepViewModel)) is not StepViewModel moved || Vm is null) return;
        if (ItemAt(e.GetPosition(Thumbnails)) is StepViewModel target && !ReferenceEquals(target, moved))
            Vm.MoveStepTo(moved, target.Number);
        e.Handled = true;
    }

    private object? ItemAt(Point point)
    {
        var hit = Thumbnails.InputHitTest(point) as DependencyObject;
        while (hit is not null and not ListBoxItem) hit = VisualTreeHelper.GetParent(hit);
        return (hit as ListBoxItem)?.DataContext;
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Navigate(StepOf(sender), -1);
    private void Next_Click(object sender, RoutedEventArgs e) => Navigate(StepOf(sender), +1);

    private void Navigate(StepViewModel? step, int delta)
    {
        if (step is null || Vm is null) return;
        var steps = Vm.ReviewSteps;
        int i = steps.ToList().FindIndex(s => ReferenceEquals(s, step));
        int target = i + delta;
        if (target >= 0 && target < steps.Count) ScrollToItem(steps[target]);
    }
}
