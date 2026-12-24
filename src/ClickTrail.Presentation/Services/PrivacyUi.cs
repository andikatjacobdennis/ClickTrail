using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ClickTrail.Core.Privacy;
using ClickTrail.Presentation.Controls;

namespace ClickTrail.Presentation.Services;

/// <summary>What the user chose in the privacy review.</summary>
public enum PrivacyAction { Cancel, HideSelected, Continue }

public sealed record PrivacyDecision(PrivacyAction Action, IReadOnlyList<PrivacyFinding> Selected);

/// <summary>Shows what the privacy check found and lets the user choose what to hide.</summary>
public interface IPrivacyUi
{
    /// <param name="beforeSave">True when the check runs as part of Save (then "Save without hiding" is offered).</param>
    /// <param name="unseen">What to say about screenshots that could not be looked at (<see cref="PrivacyHiding.Unseen"/>).</param>
    PrivacyDecision Review(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, string? unseen);
}

/// <summary>A list with a tick per finding (all ticked), the kind, where it is and a masked hint of what was found.</summary>
public sealed class PrivacyUi : IPrivacyUi
{
    public sealed class Row : Prism.Mvvm.BindableBase
    {
        private bool _selected = true;
        public required PrivacyFinding Finding { get; init; }
        public bool Selected { get => _selected; set => SetProperty(ref _selected, value); }
        public string Step => Finding.StepText;
        public string What => Finding.KindText;
        public string Where => Finding.PlaceText;
        public string Hint => Finding.Preview;
        /// <summary>What a screen reader says.</summary>
        public override string ToString() => string.Join(", ", new[] { Step, What, Where, Hint }.Where(s => !string.IsNullOrEmpty(s)));
    }

    public PrivacyDecision Review(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, string? unseen)
    {
        var (window, read) = Form(findings, beforeSave, unseen);
        window.Owner = Application.Current?.MainWindow is { IsVisible: true } m ? m : null;
        window.ShowDialog();
        return read();
    }

    /// <summary>The window, not shown yet, and what was chosen in it.</summary>
    internal static (Window Window, Func<PrivacyDecision> Read) Form(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, string? unseen)
    {
        var rows = new ObservableCollection<Row>(findings.Select(f => new Row { Finding = f }));
        var result = new PrivacyDecision(PrivacyAction.Cancel, Array.Empty<PrivacyFinding>());
        var window = new Window
        {
            Title = T("Check for private information - ClickTrail"),
            Width = 680, Height = 480, MinWidth = 480, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        window.Dress();

        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = T(findings.Count, $"ClickTrail found {findings.Count} thing that may be private. ", $"ClickTrail found {findings.Count} things that may be private. ") +
                   T("Ticked items are hidden: in screenshots with a black box, which cannot be undone, and in text by \"[hidden]\".") +
                   (unseen is null ? "" : "\n\n" + unseen),
        };
        DockPanel.SetDock(intro, Dock.Top);

        var grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            // The findings stand in the order of the steps. (Only the mouse could sort them in another way.)
            CanUserSortColumns = false, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            GridLinesVisibility = DataGridGridLinesVisibility.None, MinRowHeight = 24,
        };
        grid.SetValue(AutomationProperties.NameProperty, T("Private information found"));
        // Tab goes on to the buttons instead of through every cell; the arrow keys go through the rows, and the space bar ticks.
        KeyboardNavigation.SetTabNavigation(grid, KeyboardNavigationMode.Once);
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || grid.CurrentItem is not Row at) return;
            at.Selected = !at.Selected;
            Controls.ReadOut.Say(grid, at.Selected ? T("Ticked") : T("Not ticked"));
            e.Handled = true;
        };
        var tick = new FrameworkElementFactory(typeof(CheckBox));
        tick.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(Row.Selected)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        tick.SetBinding(AutomationProperties.NameProperty, new Binding { StringFormat = T("Hide: {0}") });
        tick.SetValue(UIElement.FocusableProperty, false); // the cell has the keyboard
        tick.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.Columns.Add(new DataGridTemplateColumn { Header = T("Hide"), CellTemplate = new DataTemplate { VisualTree = tick } });
        // The words stand beside the middle of the box, with room to the next column.
        var words = new Style(typeof(TextBlock)) { Setters = { new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center), new Setter(FrameworkElement.MarginProperty, new Thickness(4, 0, 8, 0)) } };
        grid.Columns.Add(new DataGridTextColumn { Header = T("Where"), Binding = new Binding(nameof(Row.Step)), IsReadOnly = true, ElementStyle = words });
        grid.Columns.Add(new DataGridTextColumn { Header = T("What"), Binding = new Binding(nameof(Row.What)), IsReadOnly = true, ElementStyle = words, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = T("In"), Binding = new Binding(nameof(Row.Where)), IsReadOnly = true, ElementStyle = words });
        grid.Columns.Add(new DataGridTextColumn { Header = T("Looks like"), Binding = new Binding(nameof(Row.Hint)), IsReadOnly = true, ElementStyle = words });

        Button Make(string text, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 3, 12, 3) };
            b.SetResourceReference(FrameworkElement.MinHeightProperty, "DialogButtonHeight");
            return b;
        }
        var selectAll = Make(T("Tick all"));
        selectAll.Click += (_, _) => { foreach (var r in rows) r.Selected = true; };
        var selectNone = Make(T("Untick all"));
        selectNone.Click += (_, _) => { foreach (var r in rows) r.Selected = false; };
        var hide = Make(beforeSave ? T("Hide ticked and save") : T("Hide ticked"), isDefault: true);
        hide.Click += (_, _) =>
        {
            result = new PrivacyDecision(PrivacyAction.HideSelected, rows.Where(r => r.Selected).Select(r => r.Finding).ToList());
            window.DialogResult = true;
        };
        // Where both groups have no room beside each other, what is done with the ticked things stands below.
        var buttons = new Controls.BesideOrBelow { Margin = new Thickness(0, 10, 0, -6) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        selectAll.Margin = new Thickness(0);
        Controls.InRows ticks = new() { Margin = new Thickness(0, 0, 12, 6) }, ends = new() { Margin = new Thickness(-6, 0, 0, 6) };
        buttons.Children.Add(ticks);
        buttons.Children.Add(ends);
        ticks.Children.Add(selectAll);
        ticks.Children.Add(selectNone);
        ends.Children.Add(hide);
        if (beforeSave)
        {
            var skip = Make(T("Save without hiding"));
            skip.Click += (_, _) =>
            {
                result = new PrivacyDecision(PrivacyAction.Continue, Array.Empty<PrivacyFinding>());
                window.DialogResult = true;
            };
            ends.Children.Add(skip);
        }
        ends.Children.Add(Make(beforeSave ? T("Cancel saving") : T("Close"), isCancel: true));

        var root = new DockPanel { Margin = new Thickness(16, 12, 16, 14) };
        root.Children.Add(intro);
        root.Children.Add(buttons);
        root.Children.Add(grid);
        window.Content = root;
        window.Grow();
        return (window, () => result);
    }
}
