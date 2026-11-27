using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;

namespace ClickTrail.Windows;

/// <summary>
/// Draws click annotations onto captured frames with WPF (anti-aliased shapes and text). WPF rendering needs an
/// STA thread, so work runs on one dedicated STA thread; only the small area around the markers is rendered and
/// alpha-blended into the frame, never the whole screenshot.
/// </summary>
public sealed class WpfClickAnnotationRenderer : IClickAnnotationRenderer, IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;

    public WpfClickAnnotationRenderer()
    {
        _thread = new Thread(() =>
        {
            foreach (var a in _work.GetConsumingEnumerable()) a();
        })
        { IsBackground = true, Name = "ClickTrail annotation renderer" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public void Render(CapturedFrame frame, AnnotationPlan plan)
    {
        var area = plan.Bounds(frame.Width, frame.Height);
        if (area.IsEmpty) return;
        // A completion source (not a disposable wait handle) so a render that finishes after the timeout has nothing
        // disposed to signal. The first render on a cold, busy machine includes WPF start-up, hence the generous limit.
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try { result.TrySetResult(RenderArea(plan, area)); }
            catch (Exception ex) { result.TrySetException(ex); }
        });
        bool finished;
        try { finished = result.Task.Wait(RenderTimeout); }
        catch (AggregateException) { finished = true; } // rethrown unwrapped by GetResult below
        if (!finished) throw new TimeoutException("Annotation rendering timed out.");
        Blend(frame, area, result.Task.GetAwaiter().GetResult());
    }

    internal static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Renders the plan, translated so <paramref name="area"/> starts at (0,0). Returns premultiplied BGRA.</summary>
    internal static byte[] RenderArea(AnnotationPlan plan, PixelRect area)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-area.X, -area.Y));
            ClickMarkerDrawing.Draw(dc, plan);
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(area.Width, area.Height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var px = new byte[area.Width * area.Height * 4];
        rtb.CopyPixels(px, area.Width * 4, 0);
        return px;
    }

    /// <summary>Source-over blend of premultiplied BGRA <paramref name="src"/> into the opaque frame.</summary>
    internal static void Blend(CapturedFrame frame, PixelRect area, byte[] src)
    {
        var dst = frame.Pixels;
        for (int y = 0; y < area.Height; y++)
        {
            int s = y * area.Width * 4;
            int d = (area.Y + y) * frame.Stride + area.X * 4;
            for (int x = 0; x < area.Width; x++, s += 4, d += 4)
            {
                int a = src[s + 3];
                if (a == 0) continue;
                int inv = 255 - a;
                dst[d] = (byte)(src[s] + dst[d] * inv / 255);
                dst[d + 1] = (byte)(src[s + 1] + dst[d + 1] * inv / 255);
                dst[d + 2] = (byte)(src[s + 2] + dst[d + 2] * inv / 255);
                dst[d + 3] = 255;
            }
        }
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
