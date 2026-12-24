using ClickTrail.Core.Model;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Services;

/// <summary>Lets the user drag out an area of the screen (for "record an area only").</summary>
public interface IRegionPicker
{
    /// <summary>The chosen area in physical screen pixels; null when cancelled (Esc).</summary>
    Task<PixelRect?> PickAsync();
}

/// <summary>The same translucent overlay as Add Comment, on every screen; the first finished drag is the answer.</summary>
public sealed class RegionPicker : IRegionPicker
{
    public Task<PixelRect?> PickAsync()
    {
        var tcs = new TaskCompletionSource<PixelRect?>();
        var monitors = DisplayInfo.GetMonitors();
        if (monitors.Count == 0) return Task.FromResult<PixelRect?>(null);
        int first = Math.Max(0, monitors.ToList().FindIndex(m => m.IsPrimary));
        var overlays = monitors.Select((m, i) => new CommentOverlayWindow(m, i == first ? Hint(monitors.Count) : null)).ToList();
        void Finish(PixelRect? r)
        {
            if (!tcs.TrySetResult(r)) return;
            foreach (var o in overlays) o.Close();
        }
        foreach (var overlay in overlays)
        {
            overlay.SelectionStarted += (s, _) =>
            {
                foreach (var other in overlays) if (!ReferenceEquals(other, s)) other.ClearSelection();
            };
            overlay.SelectionCompleted += (_, r) => Finish(r);
            overlay.CancelRequested += (_, _) => Finish(null);
            overlay.NextRequested += (s, _) => overlays[(overlays.IndexOf((CommentOverlayWindow)s!) + 1) % overlays.Count].TakeKeys();
            overlay.Show();
        }
        overlays[first].TakeKeys();
        return tcs.Task;
    }

    internal static string Hint(int screens) =>
        T("Drag over the part of the screen to record. With the keyboard: the arrow keys move the cross (Ctrl: far, Shift: one point), Enter begins and ends the area") +
        (screens > 1 ? T(", Tab goes to the next screen") : "") + T(". Esc cancels.");
}
