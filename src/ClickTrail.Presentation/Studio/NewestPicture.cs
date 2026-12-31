using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// A picture that changes many times a second, always the newest one: as large as it fits, in the middle. Without a height of its
/// own it is as high as its pictures want.
/// </summary>
public sealed class NewestPicture : FrameworkElement
{
    private static readonly Pen Dark = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4)), Whole = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x5B, 0xD6, 0x8A)), 2)),
        Broken = Frozen(new Pen(Brushes.White, 2) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) });
    private static Pen Frozen(Pen pen) { pen.Freeze(); return pen; }

    private readonly DrawingVisual _ring = new();
    private WriteableBitmap? _picture;
    private (double X, double Y, double Width, double Height)? _part;
    private bool _sure;

    public NewestPicture()
    {
        AddVisualChild(_ring);
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _ring;

    internal bool HasPicture => _picture is not null;

    /// <summary>Shows a picture in colour (premultiplied, 4 bytes each dot).</summary>
    internal void Show(byte[] pixels, int width, int height) => Show(pixels, width, height, PixelFormats.Pbgra32, 4);

    /// <summary>Shows a picture without colours (one byte each dot).</summary>
    /// <param name="part">What is marked in it, by its middle and its size as shares of the picture; null for nothing.</param>
    /// <param name="sure">Whether that is a line without gaps: it is certain.</param>
    internal void ShowGrey(byte[] light, int width, int height, (double X, double Y, double Width, double Height)? part, bool sure)
    {
        Show(light, width, height, PixelFormats.Gray8, 1);
        (_part, _sure) = (part, sure);
        DrawRing();
    }

    internal void Clear()
    {
        (_picture, _part) = (null, null);
        InvalidateVisual();
        DrawRing();
    }

    private void Show(byte[] pixels, int width, int height, PixelFormat format, int each)
    {
        if (_picture is null || _picture.PixelWidth != width || _picture.PixelHeight != height || _picture.Format != format)
        {
            _picture = new WriteableBitmap(width, height, 96, 96, format, null);
            InvalidateMeasure();
            InvalidateVisual();
        }
        _picture.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * each, 0);
    }

    private Rect Frame
    {
        get
        {
            if (_picture is null || ActualWidth < 1 || ActualHeight < 1) return Rect.Empty;
            double scale = Math.Min(ActualWidth / _picture.PixelWidth, ActualHeight / _picture.PixelHeight), w = _picture.PixelWidth * scale, h = _picture.PixelHeight * scale;
            return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double shape = _picture is { } p ? p.PixelWidth / (double)p.PixelHeight : 16.0 / 9;
        double wide = Math.Min(double.IsInfinity(available.Width) ? 320 : available.Width, available.Height * shape);
        return new Size(wide, wide / shape);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_picture is not null && !Frame.IsEmpty) dc.DrawImage(_picture, Frame);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); DrawRing(); }

    private void DrawRing()
    {
        using var dc = _ring.RenderOpen();
        if (_part is not { } p || Frame is not { IsEmpty: false } f) return;
        var middle = new Point(f.X + p.X * f.Width, f.Y + p.Y * f.Height);
        dc.PushClip(new RectangleGeometry(f));
        dc.DrawEllipse(null, Dark, middle, p.Width * f.Width / 2, p.Height * f.Height / 2);
        dc.DrawEllipse(null, _sure ? Whole : Broken, middle, p.Width * f.Width / 2, p.Height * f.Height / 2);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(NewestPicture picture) : FrameworkElementAutomationPeer(picture)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(NewestPicture);
        protected override string GetNameCore() => AutomationProperties.GetName(picture);
    }
}
