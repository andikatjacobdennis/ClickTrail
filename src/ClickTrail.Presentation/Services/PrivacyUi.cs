using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ClickTrail.Core.Privacy;

namespace ClickTrail.Presentation.Services;

/// <summary>What the user chose in the privacy review.</summary>
public enum PrivacyAction { Cancel, HideSelected, Continue }

public sealed record PrivacyDecision(PrivacyAction Action, IReadOnlyList<PrivacyFinding> Selected);

/// <summary>Shows what the privacy check found and lets the user choose what to hide.</summary>
public interface IPrivacyUi
{
    /// <param name="beforeSave">True when the check runs as part of Save (then "Save without hiding" is offered).</param>
    /// <param name="screenshotsRead">False when text in screenshots could not be read on this computer.</param>
    PrivacyDecision Review(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, bool screenshotsRead);
}

/// <summary>A list with a tick per finding (all ticked), the kind, where it is and a masked hint of what was found.</summary>
public sealed class PrivacyUi : IPrivacyUi
{
    public sealed class Row
    {
        public required PrivacyFinding Finding { get; init; }
        public bool Selected { get; set; } = true;
        public string Step => Finding.StepText;
        public string What => Finding.KindText;
        public string Where => Finding.PlaceText;
        public string Hint => Finding.Preview;
    }

    public PrivacyDecision Review(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, bool screenshotsRead)
    {
        var rows = new ObservableCollection<Row>(findings.Select(f => new Row { Finding = f }));
        var result = new PrivacyDecision(PrivacyAction.Cancel, Array.Empty<PrivacyFinding>());
        var window = new Window
        {
            Title = "Check for private information - ClickTrail",
            Width = 680, Height = 480, MinWidth = 480, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current?.MainWindow is { IsVisible: true } m ? m : null,
            ShowInTaskbar = false,
        };
        window.SetResourceReference(Window.BackgroundProperty, "DialogBackgroundBrush");
        window.SetResourceReference(Control.FontFamilyProperty, "UiFontFamily");
        window.SetResourceReference(Control.FontSizeProperty, "UiFontSize");

        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = $"ClickTrail found {findings.Count} {(findings.Count == 1 ? "thing" : "things")} that may be private. " +
                   "Ticked items are hidden: in screenshots with a black box, which cannot be undone, and in text by \"[hidden]\"." +
                   (screenshotsRead ? "" : "\n\nText inside screenshots could not be read on this computer, so only the step texts were checked. " +
                                           "Look through the screenshots yourself before sharing."),
        };
        DockPanel.SetDock(intro, Dock.Top);

        var grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            GridLinesVisibility = DataGridGridLinesVisibility.None,
        };
        grid.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Private information found");
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Hide", Binding = new Binding(nameof(Row.Selected)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
        grid.Columns.Add(new DataGridTextColumn { Header = "Where", Binding = new Binding(nameof(Row.Step)), IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = "What", Binding = new Binding(nameof(Row.What)), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "In", Binding = new Binding(nameof(Row.Where)), IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = "Looks like", Binding = new Binding(nameof(Row.Hint)), IsReadOnly = true });

        Button Make(string text, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 3, 12, 3) };
            b.SetResourceReference(FrameworkElement.MinHeightProperty, "DialogButtonHeight");
            return b;
        }
        var selectAll = Make("Tick all");
        selectAll.Click += (_, _) => { foreach (var r in rows) r.Selected = true; grid.Items.Refresh(); };
        var selectNone = Make("Untick all");
        selectNone.Click += (_, _) => { foreach (var r in rows) r.Selected = false; grid.Items.Refresh(); };
        var hide = Make(beforeSave ? "Hide ticked and save" : "Hide ticked", isDefault: true);
        hide.Click += (_, _) =>
        {
            result = new PrivacyDecision(PrivacyAction.HideSelected, rows.Where(r => r.Selected).Select(r => r.Finding).ToList());
            window.DialogResult = true;
        };
        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(buttons, Dock.Bottom);
        selectAll.Margin = new Thickness(0);
        buttons.Children.Add(selectAll);
        buttons.Children.Add(selectNone);
        var cancel = Make(beforeSave ? "Cancel saving" : "Close", isCancel: true);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(cancel);
        if (beforeSave)
        {
            var skip = Make("Save without hiding");
            skip.Click += (_, _) =>
            {
                result = new PrivacyDecision(PrivacyAction.Continue, Array.Empty<PrivacyFinding>());
                window.DialogResult = true;
            };
            DockPanel.SetDock(skip, Dock.Right);
            buttons.Children.Add(skip);
        }
        DockPanel.SetDock(hide, Dock.Right);
        buttons.Children.Add(hide);

        var root = new DockPanel { Margin = new Thickness(16, 12, 16, 14) };
        root.Children.Add(intro);
        root.Children.Add(buttons);
        root.Children.Add(grid);
        window.Content = root;
        window.ShowDialog();
        return result;
    }
}
