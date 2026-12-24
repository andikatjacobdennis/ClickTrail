using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// Looks through a window as people meet it who have it read out, who work without a mouse, or who see little: does everything that can
/// be used have a name, can the keyboard reach it and does one see where the keyboard is, is it large enough to hit, and does all text
/// stand out from what is behind it? It runs over every picture of a window that the tests draw, in every look, so a new window is looked
/// through as soon as it has a picture. The numbers are those of WCAG 2.2, level AA.
/// </summary>
internal static class AccessAudit
{
    /// <summary>Text, large text (from 24 high, or 18.6 when bold), and signs without words.</summary>
    public const double ForText = 4.5, ForLargeText = 3, ForSigns = 3;
    /// <summary>What one clicks is this large, or has that much room of its own.</summary>
    public const double Target = 24;

    /// <summary>Fails when something in the window is hard to use.</summary>
    public static void Look(FrameworkElement root, string where)
    {
        var found = Problems(root).Distinct(StringComparer.Ordinal).ToList();
        // In the made-up language, words without its marks were never given to be translated.
        if (MadeUpWords.Chosen == "made-up" && Environment.GetEnvironmentVariable("CT_WORDS_LIST") is { Length: > 0 } list)
            lock (Gate) File.AppendAllLines(list, AllWords(root).Where(w => w.Any(char.IsLetter) && !w.Contains(MadeUpWords.Opens)).Distinct(StringComparer.Ordinal).Select(w => where.Split('/', '\\')[^1] + "\t" + w.ReplaceLineEndings(" ")));
        if (Environment.GetEnvironmentVariable("CT_AUDIT") is { Length: > 0 } file)
        {
            lock (Gate) File.AppendAllLines(file, found.Select(f => where + ": " + f));
            return;
        }
        Assert.True(found.Count == 0, $"{where}:\n  " + string.Join("\n  ", found));
    }

    private static readonly Lock Gate = new();

    /// <summary>All words that one sees, hears or gets as a tip.</summary>
    private static IEnumerable<string> AllWords(FrameworkElement root)
    {
        foreach (var e in Seen(root))
        {
            if (e is TextBlock t && Words(t) is { Length: > 0 } words) yield return words;
            if (e is not FrameworkElement f) continue;
            if (f.ToolTip is string tip) yield return "tip: " + tip;
            if (AutomationProperties.GetName(f) is { Length: > 0 } name) yield return "name: " + name;
            if (AutomationProperties.GetHelpText(f) is { Length: > 0 } help) yield return "help: " + help;
            foreach (var title in new[] { ClickTrail.Presentation.Controls.Tip.GetTitle(f) }.OfType<string>()) yield return "title: " + title;
        }
    }

    /// <summary>The name of a class, or a record with its fields, where words should be.</summary>
    private static readonly System.Text.RegularExpressions.Regex IsCode = new(@"\b(ClickTrail|System)\.\w+\.|^\w+ \{ \w+ = ", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IEnumerable<string> Problems(FrameworkElement root)
    {
        var seen = Seen(root).ToList();
        foreach (var e in seen)
        {
            if (e is FrameworkElement use && IsUsed(use))
                foreach (var p in Used(use)) yield return p;
            if (e is TextBlock text)
                foreach (var p in Read(text, root)) yield return p;
            if (e is Shape { ActualWidth: > 3 } shape && ButtonOf(shape) is { IsEnabled: true } button && Drawn(shape) is { } line && Behind(shape, root) is { } back && Contrast(line, back) is < ForSigns and var c)
                yield return $"the sign of \"{Name(button)}\" stands out only {c:0.0} : 1 from what is behind it ({line} on {back})";
            if (e is Image { ActualWidth: > 48, ActualHeight: > 48 } image && !IsInNamed(image) && Name(image).Length == 0) yield return $"a picture {image.Name} of {Of(image)} has no words for those who do not see it";
            if (e is ScrollViewer { ScrollableHeight: > 0, Focusable: false } scroller && !IsPart(scroller) && !Seen(scroller).Any(x => x != scroller && x is FrameworkElement f && Reached(f)))
                yield return $"the keyboard cannot move the page {scroller.Name} of {Of(scroller)}, which is higher than its place";
        }
        foreach (var p in TooSmall(seen, root)) yield return p;
        foreach (var p in UnderBars(seen, root)) yield return p;
        foreach (var p in seen.OfType<FrameworkElement>().Select(e => CutOff(e, root)).OfType<string>()) yield return p;
        foreach (var same in seen.Select(Letter).Where(l => l.Letter != '\0').DistinctBy(l => (l.Letter, l.Text)).GroupBy(l => l.Letter).Where(g => g.Count() > 1))
            yield return $"Alt+{same.Key} belongs to more than one thing: {string.Join(", ", same.Select(s => $"\"{s.Text}\"").Order(StringComparer.Ordinal))}";
        foreach (var p in AltLetters.Wrong(seen.OfType<AccessText>().Where(t => t.AccessKey != '\0').Select(t => t.Text))) yield return p;
    }

    /// <summary>Everything that is seen, from the outside in.</summary>
    private static IEnumerable<UIElement> Seen(DependencyObject o)
    {
        // The editor below the drawing board: one meets it neither with a screen reader nor with the keyboard.
        if (o is ClickTrail.Presentation.Controls.Underneath { IsCovered: true }) yield break;
        if (o is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: <= 0.01 }) yield break;

        if (o is UIElement e) yield return e;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var part = VisualTreeHelper.GetChild(o, i);
            // A long list lays out only the rows that are in sight. The others are as they were when they were last seen.
            if (o is VirtualizingStackPanel { ScrollOwner: { } list } && part is UIElement row && !row.TransformToAncestor(list).TransformBounds(new Rect(row.RenderSize)).IntersectsWith(new Rect(list.RenderSize))) continue;
            foreach (var s in Seen(part)) yield return s;
        }
    }

    private static string Of(FrameworkElement e) => (e.DataContext?.GetType().Name ?? "the window");

    /// <summary>A thing somebody uses: not a part of another one, such as the arrow of a list or the ends of a scroll bar.</summary>
    private static bool IsUsed(FrameworkElement e) =>
        e is ButtonBase or TextBoxBase or PasswordBox or Selector or Slider or Expander or MenuItem or ListBoxItem or TreeView or DataGridRow && !IsPart(e) &&
        e is not (GridSplitter or DataGridColumnHeader { Column: not { CanUserSort: true } });

    /// <summary>A part of a control is not met by itself; what a view or a template of data holds is.</summary>
    private static bool IsPart(FrameworkElement e)
    {
        for (var by = e.TemplatedParent; by is not null; by = (by as FrameworkElement)?.TemplatedParent)
            if (by is Control and not (UserControl or Window)) return true;
        return false;
    }

    /// <summary>A picture on a button or in a row of a list: that says what it is.</summary>
    private static bool IsInNamed(DependencyObject o)
    {
        for (DependencyObject? at = VisualTreeHelper.GetParent(o); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is ButtonBase or ListBoxItem or DataGridRow && Name((FrameworkElement)at).Length > 0) return true;
        return false;
    }

    private static AutomationPeer? Peer(UIElement e) => UIElementAutomationPeer.FromElement(e) ?? UIElementAutomationPeer.CreatePeerForElement(e);

    private static string Name(FrameworkElement e)
    {
        // A row of a list is read out by the peer that its list makes for it.
        if (e is ListBoxItem or DataGridRow && ItemsControl.ItemsControlFromItemContainer(e) is { } list && list.ItemContainerGenerator.ItemFromContainer(e) is { } item && item != DependencyProperty.UnsetValue && AutomationProperties.GetName(e).Length == 0 && Peer(e)?.GetName() is null or "")
            return item as string ?? item.ToString() ?? "";
        return Peer(e)?.GetName() ?? "";
    }

    private static IEnumerable<string> Used(FrameworkElement e)
    {
        string kind = e.GetType().Name, name = Name(e), told = name.Length > 0 ? $"\"{name}\"" : $"a {kind}{(e.Name.Length > 0 ? " " + e.Name : "")} of {Of(e)}";
        if (name.Trim().Length == 0) yield return $"{told} has no name for a screen reader";
        else if (IsCode.IsMatch(name)) yield return $"a {kind} is read out as {told}";
        else if (name.Contains('_') && e is ButtonBase) yield return $"{told} is read out with its mark for the Alt key";
        // The rows of some lists only hold what is used, menus open with their own keys, and in an empty list there is nothing to reach.
        if (!e.IsEnabled || e is MenuItem or DataGridRow or ListBoxItem { Focusable: false } || e is ListBox or DataGrid && e is Selector { HasItems: false }) yield break;
        // The cell round a box has the keyboard, and gives it the space bar.
        if (e is CheckBox { Focusable: false } && CellOf(e) is { Focusable: true }) yield break;
        if (!Reached(e)) yield return $"the keyboard cannot reach {told} ({kind})";
        else if (!ShowsFocus(e)) yield return $"one does not see when the keyboard is at {told} ({kind})";
    }

    private static DataGridCell? CellOf(DependencyObject? o) { while (o is not null and not DataGridCell) o = VisualTreeHelper.GetParent(o); return o as DataGridCell; }

    private static bool Reached(FrameworkElement e) => e switch
    {
        // Of a list, one row takes the keyboard; or what stands in its rows; or the list itself, where it says so.
        ListBox when e.Focusable && KeyboardNavigation.GetIsTabStop(e) => true,
        TabControl or ListBox or DataGrid when e is Selector { HasItems: true } list => Seen(list).Any(x => x != list && x is FrameworkElement { Focusable: true, IsEnabled: true } f && f is not Selector && (KeyboardNavigation.GetIsTabStop(f) || ByArrows(f))),
        _ => e.Focusable && e.IsEnabled && (KeyboardNavigation.GetIsTabStop(e) || ByArrows(e)),
    };

    /// <summary>The arrow keys go to it from its neighbours.</summary>
    private static bool ByArrows(FrameworkElement e)
    {
        for (DependencyObject? at = VisualTreeHelper.GetParent(e); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is ToolBar or Menu or ItemsControl || KeyboardNavigation.GetDirectionalNavigation(at) is KeyboardNavigationMode.Cycle or KeyboardNavigationMode.Contained) return true;
        return false;
    }

    private static bool ShowsFocus(FrameworkElement e)
    {
        if (e.FocusVisualStyle is not null || e is TextBoxBase or PasswordBox) return true;
        static bool Follows(TriggerBase t) => t switch
        {
            Trigger x => IsFocus(x.Property),
            MultiTrigger x => x.Conditions.Any(c => IsFocus(c.Property)),
            _ => false,
        };
        static bool IsFocus(DependencyProperty? p) => p == UIElement.IsKeyboardFocusedProperty || p == UIElement.IsKeyboardFocusWithinProperty || p == UIElement.IsFocusedProperty || p == Selector.IsSelectionActiveProperty;
        if ((e as Control)?.Template?.Triggers.Any(Follows) == true) return true;
        for (var style = e.Style; style is not null; style = style.BasedOn) if (style.Triggers.Any(Follows)) return true;
        // A list shows where one is on its rows.
        return e is Selector;
    }

    /// <summary>
    /// What is smaller than it should be must have room of its own: a circle of that size round its middle touches nothing else that is
    /// clicked (the rule of WCAG 2.2, 2.5.8).
    /// </summary>
    private static IEnumerable<string> TooSmall(List<UIElement> seen, FrameworkElement root)
    {
        var targets = seen.OfType<FrameworkElement>().Where(e => (IsUsed(e) && e is ButtonBase or TextBoxBase or PasswordBox or ComboBox or Slider or Expander or TabItem || e is ListBoxItem { Focusable: true }) && !IsPart(e) && e.ActualWidth > 0 && e.IsHitTestVisible)
            .Select(e => (e, Seen: Shown(e, root), Place: e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize)))).Where(t => !t.Seen.IsEmpty && t.Seen.Width > 1 && t.Seen.Height > 1).ToList();
        foreach (var (e, shown, place) in targets)
        {
            if (!e.IsEnabled || e is TextBoxBase or PasswordBox || place.Width >= Target - 0.01 && place.Height >= Target - 0.01) continue;
            // Cut off at the edge of a list: it is whole again as soon as the list is moved.
            if (shown.Width < place.Width - 1 || shown.Height < place.Height - 1) continue;
            var middle = new Point(place.X + place.Width / 2, place.Y + place.Height / 2);
            foreach (var (other, _, there) in targets)
            {
                if (other == e || Within(other, e) || Within(e, other)) continue;
                double dx = Math.Max(0, Math.Max(there.Left - middle.X, middle.X - there.Right)), dy = Math.Max(0, Math.Max(there.Top - middle.Y, middle.Y - there.Bottom));
                bool near = Math.Sqrt(dx * dx + dy * dy) < Target / 2 - 0.01;
                if (!near && (there.Width < Target || there.Height < Target))
                    near = (new Point(there.X + there.Width / 2, there.Y + there.Height / 2) - middle).Length < Target - 0.01;
                if (!near) continue;
                yield return $"\"{Name(e)}\" is only {place.Width:0} by {place.Height:0} and close to \"{Name(other)}\"";
                break;
            }
        }
    }

    /// <summary>
    /// Words and fields of a page that its scroll bar is drawn over. In the new look the bar lies on the page; in the old one it has a place
    /// of its own.
    /// </summary>
    private static IEnumerable<string> UnderBars(List<UIElement> seen, FrameworkElement root)
    {
        foreach (var bar in seen.OfType<ScrollBar>())
        {
            if (bar is not { Orientation: Orientation.Vertical, TemplatedParent: ScrollViewer { ScrollableHeight: > 0.5 } page }) continue;
            var line = Shown(bar, root);
            // The bar's line is in the middle of its room: a little at the edge may be used.
            if (line.IsEmpty || line.Width <= 6) continue;
            line.Inflate(-3, 0);
            foreach (var e in Seen(page).OfType<FrameworkElement>())
            {
                if (e == bar || Within(e, bar)) continue;
                var place = e is TextBlock words && Words(words).Trim().Length > 0 ? VisualTreeHelper.GetContentBounds(words)
                    : IsUsed(e) && !IsPart(e) && e is not (ListBoxItem or DataGridRow or MenuItem) ? new Rect(e.RenderSize) : Rect.Empty;
                if (place.IsEmpty || Rect.Intersect(Shown(e, root, place), line) is not { IsEmpty: false, Width: > 0.5, Height: > 0.5 }) continue;
                string what = e is TextBlock t ? Words(t) : Name(e);
                yield return $"\"{(what.Length > 60 ? what[..60] + "..." : what)}\" lies under the bar that moves the page";
            }
        }
    }

    /// <summary>Where it is in the window: only the part that is seen, as lists and pages cut off what does not fit.</summary>
    /// <param name="part">The part of it that is meant; all of it without.</param>
    private static Rect Shown(FrameworkElement e, FrameworkElement root, Rect? part = null)
    {
        var place = part ?? new Rect(e.RenderSize);
        for (Visual at = e; ;)
        {
            if (VisualTreeHelper.GetClip(at) is { } clip) place.Intersect(clip.Bounds);
            if (place.IsEmpty || at == root || VisualTreeHelper.GetParent(at) is not Visual up) return place;
            place = at.TransformToAncestor(up).TransformBounds(place);
            at = up;
        }
    }

    /// <summary>
    /// Words or buttons that are not wholly seen, because the window or a place in it has too little room for them. What can be moved into
    /// sight, as in a list or on a page that scrolls, is not cut off.
    /// </summary>
    private static string? CutOff(FrameworkElement e, FrameworkElement root)
    {
        var text = e as TextBlock;
        if (e.ActualWidth < 1 || e.ActualHeight < 1 || text is null && !(IsUsed(e) && !IsPart(e)) || e is ListBoxItem or DataGridRow or MenuItem) return null;
        string words = text is not null ? Words(text) : Name(e);
        if (text is not null && words.Trim().Length == 0) return null;
        if (words.Length > 60) words = words[..60] + "...";
        // Room for a dot of difference: the ends of letters and lines often lie a little outside.
        const double little = 1.6;
        var place = new Rect(e.RenderSize);
        double wide = 0, high = 0;
        for (Visual at = e; ;)
        {
            // It is on its way: some parts of the new look slide into their place.
            if (at is UIElement { HasAnimatedProperties: true } or UIElement { RenderTransform.HasAnimatedProperties: true } or FrameworkElement { LayoutTransform.HasAnimatedProperties: true }) return null;
            if (VisualTreeHelper.GetClip(at) is { } clip)
            {
                bool moves = false, movesDown = false;
                if (at is ScrollContentPresenter { TemplatedParent: ScrollViewer s }) (moves, movesDown) = (s.ScrollableWidth > 0.5, s.ScrollableHeight > 0.5);
                var left = Rect.Intersect(place, clip.Bounds);
                if (left.IsEmpty || left.Width < 0.5 || left.Height < 0.5) return moves || movesDown || wide > little || high > little ? null : $"\"{words}\" is not seen at all: there is no room for it";
                if (!moves) wide += place.Width - left.Width;
                if (!movesDown) high += place.Height - left.Height;
                place = left;
            }
            if (at == root || VisualTreeHelper.GetParent(at) is not Visual up) break;
            place = at.TransformToAncestor(up).TransformBounds(place);
            at = up;
        }
        var inside = Rect.Intersect(place, new Rect(root.RenderSize));
        if (inside.IsEmpty || inside.Width < 0.5 || inside.Height < 0.5) return $"\"{words}\" is not seen at all: it is outside the window";
        wide += place.Width - inside.Width;
        high += place.Height - inside.Height;
        if (wide > little || high > little) return $"\"{words}\" is cut off: {(wide > little ? $"{wide:0} of its {e.ActualWidth:0} in width" : $"{high:0} of its {e.ActualHeight:0} in height")} have no room";
        // Shortened with three dots: fine where the whole text can be had by resting the pointer on it, or in the row of a list.
        if (text is { TextTrimming: not TextTrimming.None, TextWrapping: TextWrapping.NoWrap } && text.ToolTip is null && !IsInRow(text))
        {
            var whole = new TextBlock { Text = Words(text), FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, FontStyle = text.FontStyle, FontStretch = text.FontStretch };
            TextOptions.SetTextFormattingMode(whole, TextOptions.GetTextFormattingMode(text));
            whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (whole.DesiredSize.Width > text.ActualWidth + little) return $"\"{words}\" is shortened: it needs {whole.DesiredSize.Width:0} and has {text.ActualWidth:0}";
        }
        return null;
    }

    private static string Words(TextBlock t) => t.Inlines.Count > 0 ? string.Concat(t.Inlines.SelectMany(Runs).Select(r => r.Words)) : t.Text;

    private static bool IsInRow(DependencyObject o)
    {
        for (DependencyObject? at = VisualTreeHelper.GetParent(o); at is not null; at = VisualTreeHelper.GetParent(at)) if (at is ListBoxItem or DataGridCell or ComboBoxItem or ComboBox) return true;
        return false;
    }

    private static bool Within(DependencyObject o, DependencyObject outer)
    {
        for (DependencyObject? at = VisualTreeHelper.GetParent(o); at is not null; at = VisualTreeHelper.GetParent(at)) if (at == outer) return true;
        return false;
    }

    /// <summary>The letter that goes to something with Alt. What cannot be used now counts too: a moment later it can.</summary>
    private static (char Letter, string Text) Letter(UIElement e) =>
        e is AccessText { AccessKey: not '\0' } t ? (char.ToUpperInvariant(t.AccessKey), t.Text.Replace("_", "", StringComparison.Ordinal)) : ('\0', "");

    // ------------------------------------------------------------------ colours

    private static IEnumerable<string> Read(TextBlock t, FrameworkElement root)
    {
        if (t.Text.Trim().Length == 0 && t.Inlines.Count == 0 || t.ActualWidth < 1 || !t.IsEnabled || Behind(t, root) is not { } back) yield break;
        double strength = Strength(t, root);
        // A letter of a font of signs is a sign.
        bool large = t.FontSize >= 24 || t.FontSize >= 18.6 && t.FontWeight.ToOpenTypeWeight() >= 700 || t.Text.Length > 0 && t.Text.All(c => c is >= '\uE000' and <= '\uF8FF');
        foreach (var (words, brush, enabled) in t.Inlines.Count > 0 ? t.Inlines.SelectMany(Runs) : new[] { (t.Text, t.Foreground, true) })
        {
            if (words.Trim().Length == 0 || !enabled || brush is not SolidColorBrush ink) continue;
            Looked++;
            var colour = Color.FromArgb((byte)(ink.Color.A * ink.Opacity * strength), ink.Color.R, ink.Color.G, ink.Color.B);
            double c = Contrast(colour, back);
            if (c < (large ? ForLargeText : ForText)) yield return $"\"{(words.Length > 50 ? words[..50] + "..." : words)}\" stands out only {c:0.0#} : 1 from what is behind it ({Over(colour, back)} on {back}, {t.FontSize:0.#} high)";
        }
    }

    /// <summary>How many texts were compared with what is behind them, on this thread: so that a test can tell that it looked at all.</summary>
    [ThreadStatic]
    internal static int Looked;

    private static IEnumerable<(string Words, Brush Ink, bool Enabled)> Runs(Inline i) => i switch
    {
        Run r => new[] { (r.Text, r.Foreground, r.IsEnabled) },
        Span s => s.Inlines.SelectMany(Runs),
        _ => Array.Empty<(string, Brush, bool)>(),
    };

    private static ButtonBase? ButtonOf(DependencyObject? o)
    {
        for (; o is not null; o = VisualTreeHelper.GetParent(o)) if (o is ButtonBase b) return b is CheckBox or RadioButton ? null : b;
        return null;
    }

    private static Color? Drawn(Shape s) => s is System.Windows.Shapes.Path or Polygon or Polyline && s.StrokeDashArray.Count == 0 && (s.Stroke ?? s.Fill) is SolidColorBrush { Color.A: > 0 } b ? Color.FromArgb((byte)(b.Color.A * b.Opacity), b.Color.R, b.Color.G, b.Color.B) : null;

    private static double Strength(DependencyObject o, DependencyObject root)
    {
        double s = 1;
        for (DependencyObject? at = o; at is not null && at != root; at = VisualTreeHelper.GetParent(at)) if (at is UIElement e) s *= e.Opacity;
        return s;
    }

    /// <summary>The colour behind something: that of the nearest thing round it that is painted, and what shows through. Null over a picture.</summary>
    private static Color? Behind(DependencyObject o, FrameworkElement root)
    {
        var through = new List<Color>();
        for (DependencyObject? at = VisualTreeHelper.GetParent(o); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            var brush = at switch { Border b => b.Background, Panel p => p.Background, Microsoft.Windows.Themes.ClassicBorderDecorator d => d.Background, _ => null };
            if (brush is ImageBrush or DrawingBrush or VisualBrush) return null;
            Color? c = brush switch { SolidColorBrush s => Color.FromArgb((byte)(s.Color.A * s.Opacity), s.Color.R, s.Color.G, s.Color.B), GradientBrush { GradientStops.Count: > 0 } g => g.GradientStops[0].Color, _ => null };
            if (c is { A: > 0 } colour) through.Add(colour);
            if (c is { A: 255 } || at == root) break;
        }
        if (through.Count == 0 || through[^1].A < 255) return null;
        var made = through[^1];
        for (int i = through.Count - 2; i >= 0; i--) made = Over(through[i], made);
        return made;
    }

    private static Color Over(Color top, Color under)
    {
        double a = top.A / 255.0;
        return Color.FromRgb((byte)Math.Round(top.R * a + under.R * (1 - a)), (byte)Math.Round(top.G * a + under.G * (1 - a)), (byte)Math.Round(top.B * a + under.B * (1 - a)));
    }

    public static double Contrast(Color ink, Color back)
    {
        static double Light(Color c)
        {
            static double L(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
        }
        double a = Light(Over(ink, back)), b = Light(back);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
