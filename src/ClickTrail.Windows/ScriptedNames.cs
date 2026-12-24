using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Text;

namespace ClickTrail.Windows;

/// <summary>What a business program told about a point of its window.</summary>
/// <param name="Info">The control there; null when the program does not name it.</param>
/// <param name="Transaction">The transaction that runs in the window, with its program and screen in brackets: "ZOR1 (ZORDERS 0100)".</param>
/// <param name="Note">Why nothing is known, when somebody can do something about it.</param>
internal sealed record ScriptedAnswer(UiElementInfo? Info = null, string? Transaction = null, string? Note = null);

/// <summary>
/// The names of controls in the desktop clients of business programs. Such a client draws its screens itself and tells other programs little about
/// them, but it answers scripts: what stands at a point, which label belongs to a field, and which transaction runs. It is asked only when the user
/// turned that on, because it may show a notice when a script begins. What stands in a field is never asked for.
/// </summary>
/// <remarks>
/// A client that waits for its server answers nobody until the server has. It is therefore asked on a thread of its own, and a step waits for it no
/// longer than <see cref="_patience"/>.
/// </remarks>
internal sealed partial class ScriptedNames : IDisposable
{
    public const string OffNote = "this business program does not answer scripts: scripting must be allowed in its own settings and by its server";

    /// <summary>The programs, and the names under which they wait for scripts.</summary>
    private static readonly HashSet<string> Clients = new(StringComparer.OrdinalIgnoreCase) { "saplogon", "saplgpad", "sapgui", "sapguiserver" };
    private static readonly string[] Entries = { "SAPGUI", "SAPGUISERVER" };

    private const BindingFlags Member = BindingFlags.Public | BindingFlags.Instance | BindingFlags.InvokeMethod | BindingFlags.GetProperty;
    private static readonly CultureInfo Script = CultureInfo.GetCultureInfo("en-US");
    /// <summary>A client that refused is asked again only after a while: it may show its notice each time.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMinutes(1);

    private readonly Func<object?> _find;
    private readonly int _patience;
    private readonly BlockingCollection<Action> _questions = new();
    private Thread? _thread;
    private int _asking;

    // Used by the thread alone.
    private readonly List<object> _held = new();
    private object? _engine;
    private bool _gone;
    private long _refused;

    /// <param name="find">Gives the client's entry for scripts; the running client's when not given.</param>
    internal ScriptedNames(Func<object?>? find = null, int patience = 700)
    {
        _find = find ?? (() => Entries.Select(Running).FirstOrDefault(e => e is not null));
        _patience = patience;
    }

    /// <summary>The window at a point when it belongs to such a client, otherwise zero.</summary>
    internal static IntPtr WindowAt(PixelPoint point)
    {
        var window = GetAncestor(WindowFromPoint(new POINT { X = point.X, Y = point.Y }), 2);
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out int process) != 0 && IsClient(ProcessNames.Of(process)) ? window : IntPtr.Zero;
    }

    internal static bool IsClient(string? program) => program is not null && Clients.Contains(program);

    /// <summary>A recording begins: a client that is open is spoken to now, so that its notice does not come in the middle of the steps.</summary>
    internal void GetReady() => Ask<object?>(() => { Engine(); return null; });

    /// <summary>The recording has ended: nothing of the client is kept.</summary>
    internal void End()
    {
        if (_thread is null) return;
        try { _questions.Add(Drop); }
        catch (InvalidOperationException) { }
    }

    internal ScriptedAnswer At(IntPtr window, PixelPoint point)
    {
        try { return Ask(() => Look(window, point)) is { } answer && answer.Wait(_patience) ? answer.Result : new(); }
        catch (AggregateException) { return new(); }
    }

    private Task<T>? Ask<T>(Func<T> question)
    {
        // The question before is still open: the client waits for its server or shows its notice.
        if (Interlocked.CompareExchange(ref _asking, 1, 0) != 0) return null;
        if (_thread is null)
        {
            _thread = new Thread(() => { foreach (var next in _questions.GetConsumingEnumerable()) next(); }) { IsBackground = true, Name = "ClickTrail business programs" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _questions.Add(() =>
            {
                T told = default!;
                Exception? failed = null;
                try { told = question(); }
                catch (Exception ex) { failed = ex; }
                Volatile.Write(ref _asking, 0);
                if (failed is null) answer.TrySetResult(told); else answer.TrySetException(failed);
            });
        }
        catch (InvalidOperationException) { return null; }
        return answer.Task;
    }

    public void Dispose()
    {
        End();
        _questions.CompleteAdding();
        _thread?.Join(200);
    }

    // ------------------------------------------------------------------ on the thread of its own

    private object? Engine()
    {
        if (_engine is not null) return _engine;
        if (_refused != 0 && Environment.TickCount64 - _refused < Rest.TotalMilliseconds) return null;
        var entry = _find();
        if (entry is null) return null;
        _engine = Tell(entry, "GetScriptingEngine");
        if (_engine is not null) _held.Remove(_engine);
        _refused = _engine is null ? Environment.TickCount64 : 0;
        if (Marshal.IsComObject(entry)) Marshal.ReleaseComObject(entry);
        return _engine;
    }

    private void Drop()
    {
        if (_engine is not null && Marshal.IsComObject(_engine)) Marshal.ReleaseComObject(_engine);
        _engine = null;
        _gone = false;
        _refused = 0;
    }

    private ScriptedAnswer Look(IntPtr window, PixelPoint point)
    {
        try
        {
            var answer = LookOnce(window, point);
            if (!_gone) return answer;
            // The client was closed since the last question; perhaps there is a new one.
            Drop();
            return LookOnce(window, point);
        }
        finally
        {
            foreach (var one in _held) Marshal.ReleaseComObject(one);
            _held.Clear();
        }
    }

    private ScriptedAnswer LookOnce(IntPtr window, PixelPoint point)
    {
        if (Engine() is not { } engine) return new(Note: OffNote);
        bool shut = false, open = false;
        string? running = null;
        foreach (var connection in Each(Tell(engine, "Children"), 40))
        {
            if (Yes(Tell(connection, "DisabledByServer"))) { shut = true; continue; }
            foreach (var session in Each(Tell(connection, "Children"), 16))
            {
                open = true;
                // It would answer only when its server has, and then perhaps about another screen.
                if (Yes(Tell(session, "Busy"))) continue;
                if (Each(Tell(session, "Children"), 20).Any(w => Number(Tell(w, "Handle")) == unchecked((int)window.ToInt64())))
                {
                    string before = Moment(session);
                    string? transaction = Transaction(session);
                    var found = Read(session, window, point);
                    // The click has brought another screen meanwhile, where another control may have the same id.
                    return new(before == Moment(session) ? found : null, transaction);
                }
                // A menu or a list to choose from is a window of its own, which the client does not tell about.
                if (Yes(Tell(session, "IsActive"))) running = Transaction(session);
            }
        }
        return new(null, running, shut && !open ? OffNote : null);
    }

    /// <summary>What is different as soon as the client has spoken with its server.</summary>
    private string Moment(object session)
    {
        var info = Tell(session, "Info");
        return string.Join('|', new[] { "Transaction", "Program", "ScreenNumber", "RoundTrips", "Flushes", "ResponseTime", "InterpretationTime" }.Select(m => Tell(info, m)));
    }

    private string? Transaction(object session)
    {
        var info = Tell(session, "Info");
        if (Words(info, "Transaction") is not { } code) return null;
        if (Words(info, "Program") is not { } program) return code;
        return code + " (" + program + (Number(Tell(info, "ScreenNumber")) is { } screen ? " " + screen.ToString("0000", CultureInfo.InvariantCulture) : "") + ")";
    }

    private UiElementInfo? Read(object session, IntPtr window, PixelPoint point)
    {
        var scale = Measure(window);
        var at = scale.ToIts(point);
        // It gives the id of the control first, and after it what it knows of its inside.
        var first = Tell(Tell(session, "FindByPosition", at.X, at.Y, false), "ElementAt", 0);
        if ((first is string way ? Tell(session, "FindById", way, false) : first) is not { } thing) return null;

        var type = Tell(thing, "Type") as string;
        if (type == "GuiShell") type = Tell(thing, "SubType") as string;
        var (role, kind) = type switch
        {
            "GuiButton" or "GuiStatusBarLink" => ("button", TargetKind.Other),
            "GuiCheckBox" => ("check box", TargetKind.Other),
            "GuiRadioButton" => ("radio button", TargetKind.Other),
            "GuiTab" => ("tab item", TargetKind.Other),
            "GuiMenu" => ("menu item", TargetKind.Other),
            "GuiLabel" => ("text", TargetKind.Other),
            "GuiComboBox" => ("combo box", TargetKind.Other),
            "GuiTextField" or "GuiCTextField" or "GuiOkCodeField" => ("edit", TargetKind.Editable),
            "GuiPasswordField" => ("edit", TargetKind.Password),
            "TextEdit" or "AbapEditor" => ("document", TargetKind.Editable),
            "GridView" or "GuiTableControl" => ("table", TargetKind.Other),
            // The rest are the window and its areas: what stands there is found in the usual way.
            _ => ((string?)null, TargetKind.Other),
        };
        if (role is null) return null;
        var bounds = scale.ToReal(Number(Tell(thing, "ScreenLeft")), Number(Tell(thing, "ScreenTop")), Number(Tell(thing, "Width")), Number(Tell(thing, "Height")));
        if (bounds is { } b && !b.Contains(point)) return null;

        string id = Tell(thing, "Id") as string ?? "";
        var above = Tell(thing, "Parent");
        TableCell? cell = null;
        if (Tell(above, "Type") as string == "GuiTableControl" && CellSign().Match(id) is { Success: true } place)
        {
            int column = int.Parse(place.Groups[1].Value, CultureInfo.InvariantCulture), row = int.Parse(place.Groups[2].Value, CultureInfo.InvariantCulture);
            cell = new TableCell(row + 1 + (Number(Tell(Tell(above, "VerticalScrollbar"), "Position")) ?? 0), column + 1,
                Words(Tell(Tell(above, "Columns"), "ElementAt", column), "Title"));
        }

        // A field and a list to choose from have as their text what was chosen or typed: only their label is asked for.
        bool words = kind == TargetKind.Other && role is not ("table" or "combo box");
        string? name = words ? Words(thing, "Text") : null;
        if (name is null && role != "table")
            name = Words(Tell(thing, "LeftLabel"), "Text") ?? Words(Tell(Tell(thing, "AccLabelCollection"), "ElementAt", 0), "Text") ?? Words(Tell(thing, "RightLabel"), "Text")
                ?? cell?.Heading ?? (role == "document" ? Words(thing, "AccDescription") : null)
                ?? (words ? Words(thing, "Tooltip") : null) ?? Words(thing, "DefaultTooltip") ?? Words(thing, "Tooltip") ?? Words(thing, "AccTooltip");
        var (told, note) = TargetNamePolicy.Choose(kind == TargetKind.Other ? name : null, kind, name);

        string? state = role switch
        {
            "check box" => Yes(Tell(thing, "Selected")) ? "checked" : "not checked",
            "radio button" => Yes(Tell(thing, "Selected")) ? "selected" : "not selected",
            _ => null,
        };
        return new UiElementInfo(told, role, bounds, role == "table" ? null : note, kind == TargetKind.Password, Page(above, told), state,
            Id: OwnId().Match(id) is { Success: true } own ? own.Groups[1].Value : null, Kind: type, Cell: cell);
    }

    /// <summary>The tab page a control is on, as the place where it is found.</summary>
    private string? Page(object? above, string? name)
    {
        for (int up = 0; above is not null && up < 14; up++, above = Tell(above, "Parent"))
            switch (Tell(above, "Type") as string)
            {
                case null or "GuiMainWindow" or "GuiModalWindow": return null;
                case "GuiTab" when Words(above, "Text") is { } page && page != name: return "in “" + page + "”";
            }
        return null;
    }

    // ------------------------------------------------------------------ asking by name

    /// <summary>What a member of the client's object gives; null when there is none, it has no value, or the client refuses.</summary>
    private object? Tell(object? of, string member, params object[] with)
    {
        if (of is null || _gone) return null;
        try
        {
            var told = of.GetType().InvokeMember(member, Member, null, of, with, Script);
            if (told is not null && Marshal.IsComObject(told)) _held.Add(told);
            return told is DBNull ? null : told;
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or MissingMemberException or AmbiguousMatchException or TargetParameterCountException
                                       or ArgumentException or InvalidCastException or UnauthorizedAccessException or InvalidComObjectException or SEHException or NotSupportedException)
        {
            // The client is closed: disconnected, its server is not there, the call was cut off, not connected.
            if ((ex.InnerException ?? ex).HResult is unchecked((int)0x80010108) or unchecked((int)0x800706BA) or unchecked((int)0x800706BE) or unchecked((int)0x80010007) or unchecked((int)0x800401FD))
                _gone = true;
            return null;
        }
    }

    private IEnumerable<object> Each(object? list, int most)
    {
        int count = Math.Min(Number(Tell(list, "Count")) ?? 0, most);
        for (int i = 0; i < count; i++)
            if (Tell(list, "ElementAt", i) is { } one) yield return one;
    }

    private string? Words(object? of, string member) => Caption(Tell(of, member) as string);

    /// <summary>A caption without the signs for icons in it ("@0V@ Save"); one that is only an icon is called as the icon is explained.</summary>
    internal static string? Caption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var bare = IconSign().Replace(text, " ").Trim();
        if (bare.Length > 0) return bare;
        return IconSign().Matches(text).Select(m => m.Groups[1].Value.Trim()).FirstOrDefault(t => t.Length > 0);
    }

    private static int? Number(object? told)
    {
        try { return told is IConvertible and not string ? Convert.ToInt32(told, CultureInfo.InvariantCulture) : null; }
        catch (Exception ex) when (ex is OverflowException or FormatException or InvalidCastException) { return null; }
    }

    private static bool Yes(object? told) => Number(told) is not (null or 0);

    [GeneratedRegex(@"@[0-9A-Z]{2}(?:\\Q([^@]*))?@")] private static partial Regex IconSign();
    [GeneratedRegex(@"\[(\d{1,4}),(\d{1,6})\]$")] private static partial Regex CellSign();
    [GeneratedRegex(@"/ses\[\d+\]/(.+)$")] private static partial Regex OwnId();

    /// <summary>An object that a running program offers to others under a name.</summary>
    internal static object? Running(string entry)
    {
        IRunningObjectTable? table = null;
        IEnumMoniker? each = null;
        IBindCtx? context = null;
        try
        {
            if (GetRunningObjectTable(0, out table) != 0 || table is null || CreateBindCtx(0, out context) != 0 || context is null) return null;
            table.EnumRunning(out each);
            var one = new IMoniker[1];
            while (each.Next(1, one, IntPtr.Zero) == 0)
            {
                try
                {
                    one[0].GetDisplayName(context, null, out var name);
                    if (string.Equals(name?.TrimStart('!'), entry, StringComparison.OrdinalIgnoreCase) && table.GetObject(one[0], out var found) == 0) return found;
                }
                catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or NotImplementedException) { }
                finally { Marshal.ReleaseComObject(one[0]); }
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { }
        finally
        {
            foreach (var used in new object?[] { each, context, table })
                if (used is not null) Marshal.ReleaseComObject(used);
        }
        return null;
    }

    // ------------------------------------------------------------------ where things are

    /// <summary>A window as its program sees it and as it really is on the screen: they differ when the program leaves the scaling to the system.</summary>
    internal readonly record struct Scaling(RECT Its, RECT Real)
    {
        private bool Same => Its.Equals(Real) || Its.Right <= Its.Left || Its.Bottom <= Its.Top || Real.Right <= Real.Left || Real.Bottom <= Real.Top;

        public PixelPoint ToIts(PixelPoint p) => Same ? p : new(
            Its.Left + (int)Math.Floor((p.X - Real.Left) * (double)(Its.Right - Its.Left) / (Real.Right - Real.Left)),
            Its.Top + (int)Math.Floor((p.Y - Real.Top) * (double)(Its.Bottom - Its.Top) / (Real.Bottom - Real.Top)));

        public PixelRect? ToReal(int? left, int? top, int? width, int? height)
        {
            if (left is not { } x || top is not { } y || width is not > 0 || height is not > 0) return null;
            int right = x + width.Value, bottom = y + height.Value;
            if (Same) return new PixelRect(x, y, right - x, bottom - y);
            double sx = (double)(Real.Right - Real.Left) / (Its.Right - Its.Left), sy = (double)(Real.Bottom - Real.Top) / (Its.Bottom - Its.Top);
            int l = Real.Left + (int)Math.Floor((x - Its.Left) * sx), t = Real.Top + (int)Math.Floor((y - Its.Top) * sy);
            return new PixelRect(l, t, Real.Left + (int)Math.Ceiling((right - Its.Left) * sx) - l, Real.Top + (int)Math.Ceiling((bottom - Its.Top) * sy) - t);
        }
    }

    private static Scaling Measure(IntPtr window)
    {
        GetWindowRect(window, out var real);
        var own = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(window));
        GetWindowRect(window, out var its);
        if (own != IntPtr.Zero) SetThreadDpiAwarenessContext(own);
        return new Scaling(its, real);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal record struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("ole32.dll")] private static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable? table);
    [DllImport("ole32.dll")] private static extern int CreateBindCtx(uint reserved, out IBindCtx? context);
}
