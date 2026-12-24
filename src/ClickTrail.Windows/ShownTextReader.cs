using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Text;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// Reads the field that has the keyboard, and what terminals and code editors show, through UI Automation. It is only asked
/// when the user turned that on. A password field is never asked for its text.
/// </summary>
public sealed class ShownTextReader : IShownTextReader, IDisposable
{
    /// <summary>A longer text is not read whole, only the part of it that can be seen.</summary>
    private const int LongestText = 20_000;

    /// <summary>A field higher than this has room for a second line, in pixels at the usual size.</summary>
    private const double OneLine = 46;

    // Typing has to be followed quickly, and a whole window can take its time: each has a thread of its own.
    private readonly Worker _fields = new("ClickTrail typed text"), _screens = new("ClickTrail shown text");
    private readonly CacheRequest _look = Request();
    private readonly Dictionary<string, (AutomationElement Element, double Scale)> _known = new();
    private readonly Dictionary<IntPtr, AutomationElement> _screenOf = new();

    /// <summary>On these, letters are commands or look for an entry.</summary>
    private static readonly HashSet<ControlType> Commands = new()
    {
        ControlType.Button, ControlType.CheckBox, ControlType.RadioButton, ControlType.Hyperlink, ControlType.MenuItem, ControlType.Menu, ControlType.MenuBar,
        ControlType.TabItem, ControlType.Tab, ControlType.List, ControlType.ListItem, ControlType.Tree, ControlType.TreeItem, ControlType.DataGrid, ControlType.DataItem,
        ControlType.Header, ControlType.HeaderItem, ControlType.ScrollBar, ControlType.Slider, ControlType.ToolBar, ControlType.SplitButton, ControlType.ProgressBar,
        ControlType.TitleBar, ControlType.ToolTip, ControlType.Thumb, ControlType.Separator, ControlType.Calendar, ControlType.StatusBar, ControlType.ComboBox,
    };

    public Task<FieldReading?> ReadFieldAsync(long window) => _fields.Ask(() => Focused(new IntPtr(window)));
    public Task<FieldReading?> ReadAgainAsync(string key) => _fields.Ask(() => _known.TryGetValue(key, out var field) ? Read(field.Element, field.Scale) : null);
    public Task<ShownScreen?> ReadShownAsync(long window, bool text) => _screens.Ask(() => Shown(new IntPtr(window), text));

    // ------------------------------------------------------------------ the field that has the keyboard

    private FieldReading? Focused(IntPtr window)
    {
        if (GetForegroundWindow() != window || FieldFinder.IsHungAppWindow(window) || !FieldFinder.MayLookInto(window)) return null;
        if (AutomationElement.FocusedElement is not { } element) return null;
        var reading = Read(element, Math.Max(1, GetDpiForWindow(window) / 96.0));
        // Another window may have come to the front meanwhile, and the field may be one of its fields.
        return GetForegroundWindow() == window ? reading : null;
    }

    internal FieldReading Read(AutomationElement element, double scale = 1)
    {
        var seen = element.GetUpdatedCache(_look);
        var kind = seen.Cached.ControlType;
        var made = new FieldReading(Remember(element, seen, scale), null)
        {
            Name = LabelOf(seen), Id = seen.Cached.AutomationId is { Length: > 0 } id ? id : null, ControlType = kind?.LocalizedControlType,
            Place = PlaceOf(seen.Cached.BoundingRectangle), IsPassword = seen.Cached.IsPassword, IsDocument = kind == ControlType.Document,
        };
        // Some programs show what was typed as the name of a field, so a password field is known by its label only.
        if (made.IsPassword) return made;
        made = made with { Name = made.Name ?? UntrustedText.SingleLine(seen.Cached.Name, 100) };

        bool hasValue = Is(seen, AutomationElement.IsValuePatternAvailableProperty), hasText = Is(seen, AutomationElement.IsTextPatternAvailableProperty);
        bool fixedValue = hasValue && Is(seen, ValuePattern.IsReadOnlyProperty);
        if (fixedValue || !seen.Cached.IsEnabled || !hasValue && !hasText && kind is not null && Commands.Contains(kind)) return made with { TakesText = false };

        // What a page of a browser has as its value is its address, so a page is asked for its text.
        if (hasText && (kind == ControlType.Document || !hasValue))
        {
            var pattern = (TextPattern)seen.GetCurrentPattern(TextPattern.Pattern);
            var whole = pattern.DocumentRange;
            if (whole.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true) return made with { TakesText = false };
            var text = whole.GetText(LongestText + 1);
            bool part = text.Length > LongestText;
            return made with { Text = Tidy(part ? Visible(pattern) : text), IsLong = true, IsPart = part };
        }
        if (!hasValue) return made;
        var value = ((ValuePattern)seen.GetCurrentPattern(ValuePattern.Pattern)).Current.Value ?? "";
        return value.Length > LongestText * 5 ? made with { IsLong = true } : made with { Text = Tidy(value), IsLong = HasLines(seen, value, made.Place, scale) };
    }

    private string Remember(AutomationElement element, AutomationElement seen, double scale)
    {
        string key;
        try { key = string.Join('.', element.GetRuntimeId()); }
        catch (InvalidOperationException) { key = $"{seen.Cached.NativeWindowHandle}/{seen.Cached.AutomationId}/{seen.Cached.ControlType?.Id}"; }
        if (_known.Count > 30 && !_known.ContainsKey(key)) _known.Clear();
        _known[key] = (element, scale);
        return key;
    }

    /// <summary>Whether a field can hold several lines: a classic text box says so, any other is known by its text or its height.</summary>
    private static bool HasLines(AutomationElement seen, string value, PixelRect? place, double scale)
    {
        const int Style = -16, MultiLine = 4;
        if (seen.Cached.NativeWindowHandle is not 0 and var handle && seen.Cached.ClassName.Contains("edit", StringComparison.OrdinalIgnoreCase))
            return (GetWindowLongPtr(new IntPtr(handle), Style).ToInt64() & MultiLine) != 0;
        return value.AsSpan().ContainsAny('\n', '\r') || place is { } p && p.Height > OneLine * scale;
    }

    /// <summary>The name of the label in front of a field, when the program says which one that is.</summary>
    private static string? LabelOf(AutomationElement seen)
    {
        try { return seen.GetCachedPropertyValue(AutomationElement.LabeledByProperty) is AutomationElement label ? UntrustedText.SingleLine(label.Current.Name, 100) : null; }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { return null; }
    }

    private static bool Is(AutomationElement seen, AutomationProperty property) => seen.GetCachedPropertyValue(property) is true;

    private static string Tidy(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\uFFFC", "", StringComparison.Ordinal);

    private static PixelRect? PlaceOf(System.Windows.Rect r) =>
        r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height) || r.Width < 1 || r.Height < 1 ? null
        : new PixelRect((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height));

    private static CacheRequest Request()
    {
        var c = new CacheRequest { TreeScope = TreeScope.Element };
        foreach (var property in new[]
        {
            AutomationElement.NameProperty, AutomationElement.AutomationIdProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty,
            AutomationElement.IsPasswordProperty, AutomationElement.IsEnabledProperty, AutomationElement.LabeledByProperty, AutomationElement.NativeWindowHandleProperty,
            AutomationElement.ClassNameProperty, AutomationElement.IsValuePatternAvailableProperty, AutomationElement.IsTextPatternAvailableProperty, ValuePattern.IsReadOnlyProperty,
        })
            c.Add(property);
        return c;
    }

    // ------------------------------------------------------------------ what a window shows

    private static readonly Condition ShowsText = new AndCondition(new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true),
        new PropertyCondition(AutomationElement.IsOffscreenProperty, false), new PropertyCondition(AutomationElement.IsPasswordProperty, false));

    internal ShownScreen? Shown(IntPtr window, bool wanted)
    {
        if (!IsWindow(window)) return null;
        var area = ScreenOf(window);
        if (!wanted || FieldFinder.IsHungAppWindow(window) || !FieldFinder.MayLookInto(window)) return new ShownScreen(null, area);
        try
        {
            if (TextIn(window, area) is not { } element) return new ShownScreen(null, area);
            return new ShownScreen(Tidy(Visible((TextPattern)element.GetCurrentPattern(TextPattern.Pattern))), PlaceOf(element.Current.BoundingRectangle) ?? area);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or UnauthorizedAccessException or ArgumentException)
        {
            _screenOf.Remove(window);
            return new ShownScreen(null, area);
        }
    }

    /// <summary>The largest part of a window that shows text and can be asked for it; the part with the keyboard when that is large.</summary>
    private AutomationElement? TextIn(IntPtr window, PixelRect? area)
    {
        long enough = area is { } a ? (long)a.Width * a.Height / 6 : 0;
        long SizeOf(AutomationElement e) => PlaceOf(e.Current.BoundingRectangle) is { } p ? (long)p.Width * p.Height : 0;
        if (GetForegroundWindow() == window && AutomationElement.FocusedElement is { } focused && focused.TryGetCurrentPattern(TextPattern.Pattern, out _)
            && !focused.Current.IsPassword && SizeOf(focused) >= enough) return _screenOf[window] = focused;
        if (_screenOf.TryGetValue(window, out var known))
        {
            try { if (!known.Current.IsOffscreen && SizeOf(known) >= enough) return known; }
            catch (ElementNotAvailableException) { }
            _screenOf.Remove(window);
        }
        AutomationElement? best = null;
        long most = 0;
        foreach (AutomationElement e in AutomationElement.FromHandle(window).FindAll(TreeScope.Subtree, ShowsText))
        {
            long size;
            try { size = SizeOf(e); }
            catch (ElementNotAvailableException) { continue; }
            if (size > most) (best, most) = (e, size);
        }
        if (_screenOf.Count > 20) _screenOf.Clear();
        if (best is not null) _screenOf[window] = best;
        return best;
    }

    /// <summary>The text of a document that can be seen now.</summary>
    private static string Visible(TextPattern pattern)
    {
        var ranges = pattern.GetVisibleRanges();
        if (ranges.Length == 0) return "";
        var all = ranges[0].Clone();
        if (ranges.Length > 1) all.MoveEndpointByRange(TextPatternRangeEndpoint.End, ranges[^1], TextPatternRangeEndpoint.End);
        return all.GetText(KeptText.MaxLength);
    }

    /// <summary>
    /// Where a terminal shows its text when it does not say so: the window without its title and menu, or the part inside it
    /// that fills most of it, without the bars around that part.
    /// </summary>
    internal static PixelRect? ScreenOf(IntPtr window)
    {
        var corner = new POINT();
        if (!GetClientRect(window, out var client) || !ClientToScreen(window, ref corner)) return null;
        var best = new PixelRect(corner.X, corner.Y, client.Right - client.Left, client.Bottom - client.Top);
        if (best.IsEmpty) return null;
        long half = (long)best.Width * best.Height / 2;
        EnumChildWindows(window, (child, _) =>
        {
            if (!IsWindowVisible(child) || !GetWindowRect(child, out var r)) return true;
            var inside = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top).Intersect(best);
            if (!inside.IsEmpty && (long)inside.Width * inside.Height >= half) best = inside;
            return true;
        }, IntPtr.Zero);
        return best;
    }

    // ------------------------------------------------------------------ threads

    /// <summary>Does one thing after the other on a thread of its own. When too much is waiting, a question is not taken on.</summary>
    private sealed class Worker : IDisposable
    {
        private const int MaxWaiting = 3;
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;

        public Worker(string name)
        {
            _thread = new Thread(() => { foreach (var work in _queue.GetConsumingEnumerable()) work(); }) { IsBackground = true, Name = name };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public Task<T?> Ask<T>(Func<T?> question) where T : class
        {
            if (_queue.IsAddingCompleted || _queue.Count >= MaxWaiting) return Task.FromResult<T?>(null);
            var answer = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                _queue.Add(() =>
                {
                    T? made = null;
                    // A program that closed, froze or refused gives no answer; that is no reason to stop recording.
                    try { made = question(); }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { }
                    answer.TrySetResult(made);
                });
            }
            catch (InvalidOperationException) { return Task.FromResult<T?>(null); }
            return answer.Task;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    public void Dispose()
    {
        _fields.Dispose();
        _screens.Dispose();
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref POINT point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
}
