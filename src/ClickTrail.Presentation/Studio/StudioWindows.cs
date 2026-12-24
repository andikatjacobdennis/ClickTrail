using System.Windows;

namespace ClickTrail.Presentation.Studio;

/// <summary>The windows of the video editor, as the rest of ClickTrail opens them.</summary>
public interface IStudioUi
{
    /// <summary>Opens the editor with a composition or a script, or with its start page. A video that is open already comes to the front.</summary>
    void Show(string? file = null);
    bool IsOpen { get; }
    /// <summary>The last window of the editor was closed.</summary>
    event EventHandler? AllClosed;
}

/// <summary>One window for each video. The services are made when the first one opens: most recordings never need them.</summary>
public sealed class StudioWindows : IStudioUi
{
    private readonly Func<StudioServices> _make;
    private readonly List<StudioWindow> _open = new();
    private StudioServices? _services;

    public StudioWindows(Func<StudioServices> services) => _make = services;

    public bool IsOpen => _open.Count > 0;
    public event EventHandler? AllClosed;
    internal IReadOnlyList<StudioWindow> Open => _open;

    public void Show(string? file = null)
    {
        _services ??= Made();
        if (file is not null && ShowOpen(null, file)) return;
        // An editor that still shows its start page takes the file; without one it simply comes to the front.
        var window = _open.FirstOrDefault(w => w.Vm.IsStart) ?? New(_services);
        Front(window);
        if (file is not null) window.View.Open(Path.GetFullPath(file));
    }

    private StudioServices Made()
    {
        var made = _make();
        made.IsOpenElsewhere = ShowOpen;
        return made;
    }

    /// <summary>Brings the window of a video to the front, when another one than <paramref name="but"/> has it open: two windows never write the same file.</summary>
    private bool ShowOpen(StudioViewModel? but, string file)
    {
        string path = Path.GetFullPath(file);
        if (_open.FirstOrDefault(w => w.Vm != but && string.Equals(w.Vm.Document?.Path, path, StringComparison.OrdinalIgnoreCase)) is not { } window) return false;
        Front(window);
        return true;
    }

    private StudioWindow New(StudioServices services)
    {
        var window = new StudioWindow(services);
        // The next window stands a little beside the last one, not on top of it.
        if (_open.LastOrDefault() is { WindowState: WindowState.Normal } last && double.IsFinite(last.Left)) (window.WindowStartupLocation, window.Left, window.Top) = (WindowStartupLocation.Manual, last.Left + 28, last.Top + 28);
        _open.Add(window);
        window.Closed += (_, _) => { _open.Remove(window); if (_open.Count == 0) AllClosed?.Invoke(this, EventArgs.Empty); };
        return window;
    }

    /// <summary>Shows a window in front of the others (tests show nothing).</summary>
    internal Action<Window> Front { get; init; } = window =>
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    };
}
