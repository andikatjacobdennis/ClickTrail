using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Text;

namespace ClickTrail.Windows;

/// <summary>
/// UI Automation lookups on one dedicated MTA thread. Requests are bounded: when UIA is slow or a target is
/// hung, new requests return a fallback immediately instead of piling up. Only Name, ControlType, bounds,
/// IsPassword and ProcessId are read; values of editable controls are never requested.
/// </summary>
public sealed class UiAutomationInspectionService : IUiElementInspectionService, IDisposable
{
    private const int MaxQueued = 4;
    private readonly BlockingCollection<(PixelPoint Point, TaskCompletionSource<UiElementInfo>? Result)> _queue = new();
    private readonly Thread _thread;
    private readonly int _ownProcessId = Environment.ProcessId;
    private CacheRequest? _cache;
    private readonly JavaNames _java = new();
    private readonly ScriptedNames _business = new();
    private volatile bool _readAddresses, _fullAddresses, _askBusiness;

    /// <summary>Programs whose address bar holds the page address (process names, lower case, without ".exe").</summary>
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "chromium", "iexplore", "arc", "librewolf", "waterfox", "thorium",
    };

    public void ConfigureAddresses(bool read, bool full)
    {
        _readAddresses = read;
        _fullAddresses = full;
        // A recording begins.
        try { if (!_queue.IsAddingCompleted && _queue.Count == 0) _queue.Add((default, null)); }
        catch (InvalidOperationException) { }
    }

    public void AskBusinessPrograms(bool ask)
    {
        _askBusiness = ask;
        if (ask) _business.GetReady(); else _business.End();
    }

    public UiAutomationInspectionService()
    {
        _thread = new Thread(Worker) { IsBackground = true, Name = "ClickTrail UI Automation" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public Task<UiElementInfo> InspectAtAsync(PixelPoint point, CancellationToken cancellationToken = default)
    {
        if (_queue.IsAddingCompleted)
            return Task.FromResult(UiElementInfo.Unavailable("UI Automation is not available"));
        if (_queue.Count >= MaxQueued)
            return Task.FromResult(UiElementInfo.Unavailable("UI Automation was busy"));
        var tcs = new TaskCompletionSource<UiElementInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add((point, tcs), cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            return Task.FromResult(UiElementInfo.Unavailable("UI Automation is not available"));
        }
        return tcs.Task;
    }

    private void Worker()
    {
        foreach (var (point, tcs) in _queue.GetConsumingEnumerable())
        {
            if (tcs is null) { _java.GetReady(); continue; }
            tcs.TrySetResult(Safely(Inspect, point));
        }
    }

    private static UiElementInfo Safely(Func<PixelPoint, UiElementInfo> look, PixelPoint point)
    {
        try { return look(point); }
        catch (ElementNotAvailableException) { return UiElementInfo.Unavailable("the element disappeared before it could be inspected"); }
        catch (COMException ex) { return UiElementInfo.Unavailable($"the element could not be inspected (0x{ex.HResult:X8})"); }
        catch (UnauthorizedAccessException) { return UiElementInfo.Unavailable("the application runs with higher privileges"); }
        catch (Exception ex) { return UiElementInfo.Unavailable("the element could not be inspected (" + ex.GetType().Name + ")"); }
    }

    private UiElementInfo Inspect(PixelPoint point)
    {
        // Business programs that draw their screens themselves tell more to a script than to anybody else.
        if (_askBusiness && ScriptedNames.WindowAt(point) is var client && client != IntPtr.Zero)
        {
            var answer = _business.At(client, point);
            var info = answer.Info ?? Safely(Look, point);
            return info with { Transaction = answer.Transaction, Note = info.Name is null && answer.Note is not null ? answer.Note : info.Note };
        }
        // Programs that draw their controls with Java tell nothing here, only to Java's own bridge.
        if (JavaNames.WindowAt(point) is var java && java != IntPtr.Zero)
        {
            var (told, note) = _java.At(java, point);
            if (told is not null) return told;
            if (note is not null) return Look(point) is { Name: null } nothing ? nothing with { Note = note } : Look(point);
        }
        return Look(point);
    }

    private UiElementInfo Look(PixelPoint point)
    {
        _cache ??= CreateCacheRequest();
        AutomationElement element;
        using (_cache.Activate())
        {
            element = AutomationElement.FromPoint(new System.Windows.Point(point.X, point.Y));
        }
        if (element is null) return UiElementInfo.Unavailable("no accessible element at this point");

        var cached = element.Cached;
        if (cached.ProcessId == _ownProcessId) return UiElementInfo.Unavailable("recorder window");

        var controlType = cached.ControlType;
        string? typeName = controlType?.LocalizedControlType;
        var kind = cached.IsPassword ? TargetKind.Password
            : controlType == ControlType.Edit || controlType == ControlType.Document ? TargetKind.Editable
            : TargetKind.Other;

        // For text fields only a separate label element is trusted; the field's own name is never read into the
        // recording because some applications expose typed content there. Values are never requested.
        string? label = null;
        if (kind != TargetKind.Other)
        {
            try
            {
                if (element.GetCachedPropertyValue(AutomationElement.LabeledByProperty) is AutomationElement labelElement)
                    label = labelElement.Current.Name;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
            {
                label = null;
            }
        }
        var (name, note) = TargetNamePolicy.Choose(kind == TargetKind.Other ? cached.Name : null, kind, label);

        PixelRect? bounds = null;
        var r = cached.BoundingRectangle;
        if (!r.IsEmpty && !double.IsInfinity(r.Width) && !double.IsInfinity(r.Height) && r.Width > 0 && r.Height > 0)
            bounds = new PixelRect((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height));

        string? path = null, state = null;
        if (kind == TargetKind.Other && name is not null)
        {
            try { (path, state) = Context(element, controlType, name); }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
        }
        // Older programs whose controls have no accessible name: a button's or label's own window text.
        if (name is null && kind == TargetKind.Other && Win32Name(point) is { } legacy)
        {
            name = legacy.Name;
            typeName ??= legacy.Type;
            note = "name from the control's window text";
        }

        string? address = null;
        if (_readAddresses)
        {
            try { address = BrowserAddress(element, cached.ProcessId); }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
        }
        TableCell? cell = null;
        try { cell = CellOf(element); }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException) { }
        return new UiElementInfo(name, typeName, bounds, note, kind == TargetKind.Password, path, state, address, cached.AutomationId, cached.ClassName, cell);
    }

    /// <summary>The row and column of a cell, when the element or what it stands in is one of a table that can be asked.</summary>
    private static TableCell? CellOf(AutomationElement element)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = element;
        for (int depth = 0; current is not null && depth < 3; depth++, current = walker.GetParent(current))
        {
            if (current.TryGetCurrentPattern(TableItemPattern.Pattern, out var inTable) && inTable is TableItemPattern table)
            {
                var place = table.Current;
                string? heading = null;
                try { heading = place.GetColumnHeaderItems().Select(h => h.Current.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)); }
                catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
                return new TableCell(place.Row + 1, place.Column + 1, heading);
            }
            if (current.TryGetCurrentPattern(GridItemPattern.Pattern, out var inGrid) && inGrid is GridItemPattern grid)
                return new TableCell(grid.Current.Row + 1, grid.Current.Column + 1, null);
        }
        return null;
    }

    /// <summary>The page address shown in a browser's address bar (the first edit box of the browser window).</summary>
    private string? BrowserAddress(AutomationElement element, int processId)
    {
        if (ProcessNames.Of(processId) is not { } process || !Browsers.Contains(process)) return null;
        var walker = TreeWalker.ControlViewWalker;
        AutomationElement? window = element;
        for (int i = 0; i < 40 && window is not null; i++)
        {
            var parent = walker.GetParent(window);
            if (parent is null || parent == AutomationElement.RootElement) break;
            window = parent;
        }
        if (window is null) return null;
        var edit = window.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsValuePatternAvailableProperty, true)));
        if (edit is null || !edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) || pattern is not ValuePattern value) return null;
        return ScreenText.CleanAddress(value.Current.Value, _fullAddresses);
    }

    /// <summary>
    /// The window text of a button-like or label control under the point (classic Windows controls). Text boxes are never
    /// read: their window text is what the user typed.
    /// </summary>
    private static (string Name, string Type)? Win32Name(PixelPoint point)
    {
        var hwnd = WindowFromPoint(new POINT { X = point.X, Y = point.Y });
        if (hwnd == IntPtr.Zero) return null;
        var cls = new System.Text.StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) == 0) return null;
        string? type = cls.ToString().ToLowerInvariant() switch
        {
            "button" => "button",
            "static" => "label",
            "syslink" => "link",
            "thunderrt6commandbutton" or "thunderrt6checkbox" or "thunderrt6optionbutton" => "button",
            "thunderrt6label" or "thunderrt6frame" => "label",
            _ => null,
        };
        if (type is null) return null;
        var text = new System.Text.StringBuilder(256);
        if (InternalGetWindowText(hwnd, text, text.Capacity) == 0) return null;
        var name = TargetNamePolicy.CleanCaption(text.ToString());
        return name is { Length: > 0 } ? (name, type) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);

    /// <summary>
    /// Where the element is and what state it was in: the chain of menu items or tree items above it
    /// ("File › Export › PDF"), otherwise the named list, tab or group it is in, and a check box's state.
    /// </summary>
    private static (string? Path, string? State) Context(AutomationElement element, ControlType? type, string name)
    {
        string? state = null;
        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle) && toggle is TogglePattern t)
            state = t.Current.ToggleState switch { ToggleState.On => "checked", ToggleState.Off => "not checked", _ => "partly checked" };
        else if (type == ControlType.RadioButton && element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sel) && sel is SelectionItemPattern s)
            state = s.Current.IsSelected ? "selected" : "not selected";

        var walker = TreeWalker.ControlViewWalker;
        var chain = new List<string>();
        string? container = null;
        var current = walker.GetParent(element);
        for (int depth = 0; current is not null && depth < 8; depth++, current = walker.GetParent(current))
        {
            var ct = current.Current.ControlType;
            var n = current.Current.Name;
            if ((type == ControlType.MenuItem && ct == ControlType.MenuItem) || (type == ControlType.TreeItem && ct == ControlType.TreeItem))
            {
                if (!string.IsNullOrWhiteSpace(n)) chain.Insert(0, n.Trim());
                continue;
            }
            if (type is not null && (type == ControlType.MenuItem || type == ControlType.TreeItem) && (ct == ControlType.Menu || ct == ControlType.MenuBar))
                continue;
            if (container is null && !string.IsNullOrWhiteSpace(n) && n.Trim() != name.Trim()
                && (ct == ControlType.List || ct == ControlType.Tree || ct == ControlType.DataGrid || ct == ControlType.Tab
                    || ct == ControlType.TabItem || ct == ControlType.Group || ct == ControlType.ToolBar || ct == ControlType.Table))
                container = n.Trim();
            if (ct == ControlType.Window || ct == ControlType.Pane && depth > 2) break;
        }
        if (chain.Count > 0)
        {
            chain.Add(name.Trim());
            return (string.Join(" › ", chain), state);
        }
        return (container is null ? null : "in “" + container + "”", state);
    }

    private static CacheRequest CreateCacheRequest()
    {
        // Full mode so the LabeledBy element (for text fields) can be queried for its name.
        var c = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
        c.Add(AutomationElement.LabeledByProperty);
        c.Add(AutomationElement.NameProperty);
        c.Add(AutomationElement.ControlTypeProperty);
        c.Add(AutomationElement.BoundingRectangleProperty);
        c.Add(AutomationElement.ProcessIdProperty);
        c.Add(AutomationElement.IsPasswordProperty);
        c.Add(AutomationElement.AutomationIdProperty);
        c.Add(AutomationElement.ClassNameProperty);
        return c;
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
        _java.Dispose();
        _business.Dispose();
    }
}
