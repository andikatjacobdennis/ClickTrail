using System.Windows;
using System.Windows.Controls;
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

    private void GoToDetails_Click(object sender, RoutedEventArgs e) =>
        ScrollToItem(Vm?.ReviewItems.OfType<ReviewDetailsViewModel>().FirstOrDefault());

    private void SlideShow_Click(object sender, RoutedEventArgs e)
    {
        var first = Vm?.ReviewSteps.FirstOrDefault(s => s.HasScreenshot) ?? Vm?.ReviewSteps.FirstOrDefault();
        if (first is not null && Vm is not null)
        {
            if (Window.GetWindow(this) is MainWindow main) main.ShowScreenshot(first);
        }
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
