using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// Looks into windows for password fields and for fields with given names, on a thread of its own, so that a slow program
/// never delays naming what was clicked. Only names, kinds and places are read, never what stands in a field.
/// </summary>
public sealed class FieldFinder : IFieldFinder, IDisposable
{
    private const int MaxWaiting = 3, MaxControls = 20_000;

    /// <summary>After this long no further window is looked into, in milliseconds: with only password fields to find, and with fields by name.</summary>
    private const int PasswordTime = 600, NameTime = 1800;

    /// <summary>A window that took longer than this and had no password field is left alone for a while, unless it shows something else.</summary>
    private const int Slow = 150, Rest = 15_000;

    private readonly BlockingCollection<(FieldSearch Search, TaskCompletionSource Done)> _queue = new();
    private readonly Thread _thread;
    private readonly Dictionary<long, (string Title, long Until)> _slow = new();
    private readonly CacheRequest _look = Request();

    private static readonly Condition IsPassword = new PropertyCondition(AutomationElement.IsPasswordProperty, true);
    private static readonly Condition OnScreen = new PropertyCondition(AutomationElement.IsOffscreenProperty, false);

    public FieldFinder()
    {
        _thread = new Thread(Work) { IsBackground = true, Name = "ClickTrail fields" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public Task FindAsync(FieldSearch search)
    {
        // Too much to do already: nothing is reported, which says that the windows were not looked into.
        if (_queue.IsAddingCompleted || _queue.Count >= MaxWaiting) return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try { _queue.Add((search, done)); }
        catch (InvalidOperationException) { return Task.CompletedTask; }
        return done.Task;
    }

    private void Work()
    {
        foreach (var (search, done) in _queue.GetConsumingEnumerable())
        {
            try { Look(search); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* what was not reported was not looked into */ }
            done.TrySetResult();
        }
    }

    private void Look(FieldSearch search)
    {
        var watch = Stopwatch.StartNew();
        foreach (var window in search.Windows)
        {
            var names = search.NamesIn(window);
            if (names.Count == 0 && !search.Passwords) continue;
            if (watch.ElapsedMilliseconds > (names.Count > 0 ? NameTime : PasswordTime)) continue;
            var handle = new IntPtr(window.Handle);
            if (IsHungAppWindow(handle)) continue;
            // A program with more rights than ClickTrail shows nothing of its inside, and does not say so.
            if (names.Count > 0 && !MayLookInto(handle)) continue;
            string title = names.Count > 0 ? "" : TitleOf(handle);
            if (names.Count == 0 && _slow.TryGetValue(window.Handle, out var slow) && slow.Title == title && slow.Until > Environment.TickCount64) continue;
            long before = watch.ElapsedMilliseconds;
            try
            {
                var found = In(window, names, search.Passwords);
                search.Report(window, found);
                if (names.Count > 0) continue;
                if (_slow.Count > 200) _slow.Clear();
                if (found.Count == 0 && watch.ElapsedMilliseconds - before > Slow) _slow[window.Handle] = (title, Environment.TickCount64 + Rest);
                else _slow.Remove(window.Handle);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or UnauthorizedAccessException
                                           or ArgumentException or TimeoutException) { }
        }
    }

    private List<FoundField> In(VisibleWindow window, IReadOnlyList<HiddenControl> names, bool passwords)
    {
        // The window itself has to be asked, so a way to it is kept.
        if (AutomationElement.FromHandle(new IntPtr(window.Handle)) is not { } root) return new();
        AutomationElementCollection all;
        using (_look.Activate())
            all = root.FindAll(TreeScope.Subtree, names.Count == 0 ? IsPassword : passwords ? new OrCondition(OnScreen, IsPassword) : OnScreen);
        var found = new List<FoundField>();
        var controls = new List<ScreenControl>(Math.Min(all.Count, MaxControls));
        foreach (AutomationElement element in all)
        {
            var seen = element.Cached;
            var r = seen.BoundingRectangle;
            if (r.IsEmpty || double.IsInfinity(r.Width) || double.IsInfinity(r.Height) || r.Width < 1 || r.Height < 1) continue;
            int left = (int)Math.Floor(r.X), top = (int)Math.Floor(r.Y);
            var place = new PixelRect(left, top, (int)Math.Ceiling(r.Right) - left, (int)Math.Ceiling(r.Bottom) - top);
            if (seen.IsPassword)
            {
                if (passwords && !seen.IsOffscreen && place.Intersect(window.Bounds) is { IsEmpty: false } on) found.Add(new FoundField(on, true, window.Handle));
                if (seen.IsOffscreen) continue;
            }
            if (names.Count == 0 || controls.Count >= MaxControls) continue;
            controls.Add(new ScreenControl(place, RoleOf(seen.ControlType), seen.Name, seen.AutomationId, seen.IsPassword));
        }
        if (names.Count > 0) found.AddRange(FieldPlaces.Find(controls, names, window.Bounds).Select(p => new FoundField(p, false, window.Handle)));
        return found;
    }

    private static ControlRole RoleOf(ControlType? kind) =>
        kind == ControlType.Text ? ControlRole.Label
        : kind == ControlType.Edit || kind == ControlType.Document || kind == ControlType.ComboBox || kind == ControlType.Spinner || kind == ControlType.List || kind == ControlType.DataGrid
          || kind == ControlType.Table || kind == ControlType.Tree || kind == ControlType.Image || kind == ControlType.Slider ? ControlRole.Field
        : ControlRole.Other;

    private static CacheRequest Request()
    {
        // Nothing is asked of the elements afterwards, so no way back to them is kept: that makes it quicker.
        var c = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element };
        c.Add(AutomationElement.NameProperty);
        c.Add(AutomationElement.AutomationIdProperty);
        c.Add(AutomationElement.ControlTypeProperty);
        c.Add(AutomationElement.BoundingRectangleProperty);
        c.Add(AutomationElement.IsPasswordProperty);
        c.Add(AutomationElement.IsOffscreenProperty);
        return c;
    }

    private static string TitleOf(IntPtr window)
    {
        var text = new StringBuilder(256);
        return InternalGetWindowText(window, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    /// <summary>Whether a window's program lets ClickTrail see inside: one with more rights shows nothing, and does not say so.</summary>
    internal static bool MayLookInto(IntPtr window)
    {
        const uint QueryLimited = 0x1000, QueryToken = 8;
        if (GetWindowThreadProcessId(window, out int id) == 0) return false;
        var process = OpenProcess(QueryLimited, false, id);
        if (process == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(process, QueryToken, out var token)) return Marshal.GetLastWin32Error() != 5;
            CloseHandle(token);
            return true;
        }
        finally { CloseHandle(process); }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    [DllImport("user32.dll")] internal static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
}
