using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.Studio;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

/// <summary>Many guides in many forms: what to save, where, and the list of what is being made.</summary>
public partial class SaveSeveralView : UserControl
{
    public SaveSeveralView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SaveSeveralViewModel old) PropertyChangedEventManager.RemoveHandler(old.Files, Paused, nameof(RenderRows.Paused));
            if (e.NewValue is SaveSeveralViewModel vm) PropertyChangedEventManager.AddHandler(vm.Files, Paused, nameof(RenderRows.Paused));
            Paused(null, null);
        };
    }

    private SaveSeveralViewModel Vm => (SaveSeveralViewModel)DataContext;
    private static RenderRow Row(object sender) => (RenderRow)((FrameworkElement)sender).DataContext;

    private void Paused(object? sender, PropertyChangedEventArgs? e) => PauseButton.Content = (DataContext as SaveSeveralViewModel)?.Files.Paused == true ? T("Go on") : T("Pause");

    private void Open_Click(object sender, RoutedEventArgs e) => Vm.Files.Open(Row(sender));
    private void Show_Click(object sender, RoutedEventArgs e) => Vm.Files.Show(Row(sender));
    private void Anyway_Click(object sender, RoutedEventArgs e) => Vm.Files.SaveAnyway(Row(sender));
    private void Again_Click(object sender, RoutedEventArgs e) => Vm.Files.Again(Row(sender));
    private void Sooner_Click(object sender, RoutedEventArgs e) => Vm.Files.Sooner(Row(sender));
    private void Stop_Click(object sender, RoutedEventArgs e) => Vm.Files.Stop(Row(sender));
    private void Pause_Click(object sender, RoutedEventArgs e) => Vm.Files.PauseOrGoOn();
    private void Clear_Click(object sender, RoutedEventArgs e) => Vm.Files.Clear();
    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();

    private void Files_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Files_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Vm.Add(paths);
        e.Handled = true;
    }
}
