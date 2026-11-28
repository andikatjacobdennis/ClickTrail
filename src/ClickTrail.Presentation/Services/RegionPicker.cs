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
        var overlays = monitors.Select(m => new CommentOverlayWindow(m)).ToList();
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
            overlay.Show();
        }
        overlays[0].Activate();
        return tcs.Task;
    }
}
