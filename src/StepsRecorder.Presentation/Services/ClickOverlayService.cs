using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Settings;
using StepsRecorder.Presentation.Views;
using StepsRecorder.Windows;

namespace StepsRecorder.Presentation.Services;

/// <summary>Live click indicators and the optional cursor halo. All members must be called on the UI thread.</summary>
public interface ILiveClickOverlay : IDisposable
{
    /// <summary>False when Windows cannot exclude the overlay from screen capture; live effects are then not shown,
    /// so they can never appear in recorded screenshots.</summary>
    bool IsCaptureExclusionSupported { get; }
    bool IsActive { get; }
    /// <summary>Shows the overlays (recording started or resumed).</summary>
    void Activate(ClickVisualizationSettings settings);
    /// <summary>Hides the overlays and removes every effect (paused, stopped, commenting, closing).</summary>
    void Deactivate();
    void Show(LiveClick click);
}

public sealed class ClickOverlayService : ILiveClickOverlay
{
    private readonly List<ClickOverlayWindow> _windows = new();
    private ClickVisualizationSettings _settings = ClickVisualizationSettings.Defaults;
    private bool _haloRunning;
    private PixelPoint? _lastCursor;
    private bool _displayHandlerAttached;

    public bool IsCaptureExclusionSupported { get; private set; } = true;
    public bool IsActive { get; private set; }
    internal IReadOnlyList<ClickOverlayWindow> Windows => _windows;

    public void Activate(ClickVisualizationSettings settings)
    {
        _settings = settings;
        if (!settings.ShowLiveIndicators && !settings.ShowCursorHalo)
        {
            Deactivate();
            return;
        }
        if (!_displayHandlerAttached)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _displayHandlerAttached = true;
        }
        EnsureWindows();
        if (!IsCaptureExclusionSupported)
        {
            CloseWindows();
            IsActive = false;
            return;
        }
        foreach (var w in _windows)
        {
            w.Clear();
            if (!w.IsVisible) w.Show(); // ShowActivated = false + WS_EX_NOACTIVATE: never takes focus
        }
        IsActive = true;
        SetHaloTracking(settings.ShowCursorHalo);
    }

    public void Deactivate()
    {
        IsActive = false;
        SetHaloTracking(false);
        foreach (var w in _windows)
        {
            w.Clear();
            if (w.IsVisible) w.Hide();
        }
    }

    public void Show(LiveClick click)
    {
        if (!IsActive || !_settings.ShowLiveIndicators) return;
        foreach (var w in _windows)
        {
            bool here = w.Monitor.Bounds.Contains(click.Point) || (click.From is { } f && w.Monitor.Bounds.Contains(f));
            if (here) w.Play(click, _settings);
        }
    }

    private void EnsureWindows()
    {
        if (_windows.Count > 0) return;
        bool excluded = true;
        foreach (var m in DisplayInfo.GetMonitors())
        {
            var w = new ClickOverlayWindow(m);
            w.Prepare();
            excluded &= w.CaptureExcluded;
            _windows.Add(w);
        }
        IsCaptureExclusionSupported = excluded;
    }

    private void CloseWindows()
    {
        SetHaloTracking(false);
        foreach (var w in _windows)
        {
            w.Clear();
            w.Close();
        }
        _windows.Clear();
    }

    private void SetHaloTracking(bool on)
    {
        if (on == _haloRunning) return;
        _haloRunning = on;
        if (on)
        {
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
            _lastCursor = null;
        }
    }

    // Polls the cursor once per frame while the halo is on; this needs no mouse-move hook.
    private void OnRendering(object? sender, EventArgs e)
    {
        var p = DisplayInfo.GetCursorPosition();
        if (_lastCursor == p) return;
        _lastCursor = p;
        foreach (var w in _windows) w.SetHalo(p, _settings);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Raised on a system thread; rebuild overlays for the new monitor layout on the UI thread.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            bool wasActive = IsActive;
            CloseWindows();
            IsActive = false;
            if (wasActive) Activate(_settings);
        });
    }

    public void Dispose()
    {
        if (_displayHandlerAttached) SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _displayHandlerAttached = false;
        CloseWindows();
        IsActive = false;
    }
}
