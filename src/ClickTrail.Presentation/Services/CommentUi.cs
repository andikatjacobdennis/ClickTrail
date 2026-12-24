using System.Windows;
using System.Windows.Interop;
using ClickTrail.Core.Model;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Add Comment interaction: a translucent overlay on every monitor where the user can drag a highlight
/// rectangle, plus the comment box on the monitor that holds the recorder window. Escape, Cancel or closing
/// the box cancels. Recorder windows are never recorded as user actions (input observation is paused).
/// </summary>
public sealed class CommentUi : ICommentUi
{
    public Task<CommentOutcome?> RunAsync()
    {
        var tcs = new TaskCompletionSource<CommentOutcome?>();
        var monitors = DisplayInfo.GetMonitors();
        if (monitors.Count == 0)
        {
            tcs.SetResult(null);
            return tcs.Task;
        }

        var main = Application.Current.MainWindow;
        var mainBounds = main is null ? null : DisplayInfo.GetWindowBounds(new WindowInteropHelper(main).Handle);
        var mainCenter = mainBounds is { } b ? new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2) : DisplayInfo.GetCursorPosition();

        var overlays = monitors.Select(m => new CommentOverlayWindow(m)).ToList();
        var home = overlays.FirstOrDefault(o => o.Monitor.Bounds.Contains(mainCenter))
                   ?? overlays.FirstOrDefault(o => o.Monitor.IsPrimary)
                   ?? overlays[0];
        PixelRect? region = null;
        CommentDialogWindow? dialog = null;
        bool done = false;

        void Finish(CommentOutcome? outcome)
        {
            if (done) return;
            done = true;
            if (dialog is not null)
            {
                dialog.Hide();
                dialog.Close();
            }
            foreach (var o in overlays) o.Close();
            tcs.TrySetResult(outcome);
        }

        foreach (var overlay in overlays)
        {
            overlay.SelectionStarted += (s, _) =>
            {
                region = null;
                foreach (var other in overlays)
                {
                    if (!ReferenceEquals(other, s)) other.ClearSelection();
                }
            };
            overlay.SelectionCompleted += (_, r) =>
            {
                region = r;
                dialog?.Activate();
            };
            overlay.CancelRequested += (_, _) => Finish(null);
            overlay.NextRequested += (s, _) => GoOn(overlays.IndexOf((CommentOverlayWindow)s!));
            overlay.Show();
        }

        // With the keyboard: from the comment to the screens, one after the other, and back to the comment.
        void GoOn(int from)
        {
            if (from + 1 < overlays.Count) overlays[from + 1].TakeKeys();
            else dialog?.Activate();
        }

        // The keyboard begins on the screen where the comment is.
        overlays = overlays.OrderByDescending(o => ReferenceEquals(o, home)).ToList();
        dialog = new CommentDialogWindow { Owner = home };
        dialog.HighlightRequested += (_, _) => GoOn(-1);
        dialog.Confirmed += (_, text) =>
        {
            var hwnd = new WindowInteropHelper(dialog).Handle;
            var bounds = DisplayInfo.GetWindowBounds(hwnd);
            var anchor = bounds is { } db ? new PixelPoint(db.X + db.Width / 2, db.Y + db.Height / 2) : mainCenter;
            Finish(new CommentOutcome(text, region, anchor));
        };
        dialog.Cancelled += (_, _) => Finish(null);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) Finish(null);
        };
        dialog.Show();
        dialog.Activate();
        return tcs.Task;
    }
}
