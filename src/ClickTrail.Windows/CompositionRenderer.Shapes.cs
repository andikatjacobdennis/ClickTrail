using System.Windows;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The layout for each frame shape. Wide videos keep the layout made for them. Square, portrait and vertical videos
/// are watched on a phone held upright, so their text is larger. On vertical videos, text, captions and the presenter
/// stay clear of the bands and buttons that video sites put over them, and screens are cut to the frame around what is
/// clicked so they fill it.
/// </summary>
public sealed partial class CompositionRenderer
{
    private VideoShape Shape => VideoShapes.Of(_width, _height);

    /// <summary>
    /// One unit of the layout: a pixel at 1080 lines on the frame's short side, larger on the shapes watched on a
    /// phone held upright.
    /// </summary>
    private double U => Math.Min(_width, _height) / 1080.0 * VideoShapes.TextScale(Shape);

    /// <summary>How much larger the captions are than on a wide video.</summary>
    private double CaptionScale => VideoShapes.CaptionScale(Shape);

    private bool Vertical => Shape == VideoShape.Vertical;

    /// <summary>The top of the room for text: below the band video sites cover at the top of a vertical video.</summary>
    private double SafeTop => Vertical ? _height * SafeAreas.VerticalTop : 0;

    /// <summary>The bottom of the room for captions, text and the presenter: above the band covered at the bottom of a vertical video.</summary>
    private double SafeBottom => Vertical ? _height * SafeAreas.VerticalBottom : _height;

    /// <summary>The right edge for captions: left of the buttons video sites put down the right of a vertical video.</summary>
    private double SafeRight => Vertical ? _width * SafeAreas.VerticalButtons : _width;

    /// <summary>Where the watermark goes: on a vertical video a bottom corner is covered, so it goes to the top right.</summary>
    private Corner WatermarkCorner => Vertical && C.Brand.WatermarkCorner is Corner.BottomLeft or Corner.BottomRight ? Corner.TopRight : C.Brand.WatermarkCorner;

    /// <summary>Where a presenter picture stands: on a vertical video the bottom right is under the site's buttons, so it stands at the bottom left.</summary>
    private Corner PresenterCorner(PresenterLayer p) => Vertical && p.Corner == Corner.BottomRight ? Corner.BottomLeft : p.Corner;

    /// <summary>The presenter's height.</summary>
    private double PresenterHeight(PresenterLayer p) => Math.Min(_width, _height) * VideoShapes.TextScale(Shape) * Math.Clamp(p.Size, 0.05, 0.5);

    /// <summary>The room kept for two lines of captions at the bottom.</summary>
    private double CaptionRoom => 175 * U * CaptionScale;

    /// <summary>Whether screens are cut to the frame's shape (see <see cref="CanvasLayer.Reframe"/>).</summary>
    private bool Reframes => C.Canvas.Reframe ?? Shape != VideoShape.Wide;

    /// <summary>At least this share of a screenshot's width stays in view when it is cut to a narrower frame.</summary>
    internal const double KeepAtLeast = 0.5;

    /// <summary>
    /// The shape a screen is cut to (width over height), or null when it keeps the screenshot's own shape: a screenshot
    /// wider than the room for it is cut to the room's shape, keeping at least <see cref="KeepAtLeast"/> of its width.
    /// </summary>
    private double? CutShape(BitmapSource image, Rect area)
    {
        if (!Reframes || area.Width <= 0 || area.Height <= 0) return null;
        double own = image.PixelWidth / (double)Math.Max(1, image.PixelHeight), room = area.Width / area.Height;
        if (room >= own * 0.97) return null;
        return Math.Max(room, own * KeepAtLeast);
    }

    /// <summary>The widest a scene's caption is: on a vertical video, clear of the buttons down the right.</summary>
    private double CaptionWidest => Math.Min(_width * 0.8, SafeRight - _width * 0.12);

    /// <summary>Where the corner pieces at the top go: below the covered band on a vertical video.</summary>
    private double TopMargin(double margin) => SafeTop + margin;
}
