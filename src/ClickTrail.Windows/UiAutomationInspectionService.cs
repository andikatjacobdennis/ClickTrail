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
    private readonly BlockingCollection<(PixelPoint Point, TaskCompletionSource<UiElementInfo> Result)> _queue = new();
    private readonly Thread _thread;
    private readonly int _ownProcessId = Environment.ProcessId;
    private CacheRequest? _cache;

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
            UiElementInfo info;
            try
            {
                info = Inspect(point);
            }
            catch (ElementNotAvailableException)
            {
                info = UiElementInfo.Unavailable("the element disappeared before it could be inspected");
            }
            catch (COMException ex)
            {
                info = UiElementInfo.Unavailable($"the element could not be inspected (0x{ex.HResult:X8})");
            }
            catch (UnauthorizedAccessException)
            {
                info = UiElementInfo.Unavailable("the application runs with higher privileges");
            }
            catch (Exception ex)
            {
                info = UiElementInfo.Unavailable("the element could not be inspected (" + ex.GetType().Name + ")");
            }
            tcs.TrySetResult(info);
        }
    }

    private UiElementInfo Inspect(PixelPoint point)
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
        return new UiElementInfo(name, typeName, bounds, note, kind == TargetKind.Password, path, state);
    }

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
        return c;
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
