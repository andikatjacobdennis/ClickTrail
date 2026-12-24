using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The soft light round words: their own shape, made soft and laid behind them.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The outlines of a drawing's letters: all of them, or only its accent words (the slanted ones). Null when there are none.</summary>
    private static GeometryGroup? LettersOf(Drawing drawing, bool accent)
    {
        var found = new GeometryGroup { FillRule = FillRule.Nonzero };
        void Walk(Drawing d, Transform? at)
        {
            if (d is DrawingGroup group)
            {
                var own = group.Transform is { } t && !t.Value.IsIdentity ? at is null ? t : new MatrixTransform(t.Value * at.Value) : at;
                foreach (var child in group.Children) Walk(child, own);
            }
            else if (d is GlyphRunDrawing { GlyphRun: { } run } && (!accent || run.GlyphTypeface.Style != FontStyles.Normal || (run.GlyphTypeface.StyleSimulations & StyleSimulations.ItalicSimulation) != 0))
            {
                var shape = run.BuildGeometry();
                if (shape.IsEmpty()) return;
                if (at is not null) { shape = shape.Clone(); shape.Transform = at; }
                found.Children.Add(shape);
            }
        }
        Walk(drawing, null);
        if (found.Children.Count == 0) return null;
        found.Freeze();
        return found;
    }

    /// <summary>A light round letters of a size, <paramref name="k"/> (0 to 1) of it. Drawn before the letters, so they stay as they are.</summary>
    private void DrawLight(DrawingContext dc, Geometry letters, Color colour, double size, double k, string slot)
    {
        if (k <= 0.004) return;
        var drawing = new DrawingGroup();
        using (var d = drawing.Open()) d.DrawGeometry(Frozen(new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B))), null, letters);
        // A little of it close by, and more far out, both at half size: soft things need no fine pixels.
        double near = Math.Round(size * 0.07, 2), wide = Math.Round(size * 0.24, 2);
        if (OwnPicture(drawing, "light " + slot, FormattableString.Invariant($"light|{near:R}|{wide:R}"), wide * 5.2, 0.5, (px, w, h) => Both(PixelBlur.Blur(px, w, h, near), PixelBlur.Blur(px, w, h, wide))) is not { } light) return;
        if (k < 0.998) dc.PushOpacity(k);
        dc.DrawImage(light.Picture, light.At);
        if (k < 0.998) dc.Pop();

        static byte[] Both(byte[] close, byte[] far)
        {
            for (int i = 0; i < close.Length; i++) close[i] = (byte)Math.Min(255, (close[i] * 90 + far[i] * 330) >> 8);
            return close;
        }
    }

    /// <summary>The light round a title's accent words, <paramref name="t"/> seconds after they are all in.</summary>
    private void DrawTitleLight(DrawingContext dc, Scene s, FormattedText title, Point at, double t)
    {
        _titleDrawn = (title, at);
        double much = Math.Clamp(s.AccentGlow ?? C.Canvas.AccentGlow, 0, 1) * (_poster ? 1 : VideoPlan.Ease(Math.Clamp(t / 0.6, 0, 1)));
        if (much <= 0) return;
        var group = new DrawingGroup();
        using (var d = group.Open()) d.DrawText(title, at);
        if (LettersOf(group, accent: true) is { } letters) DrawLight(dc, letters, Accent, title.Baseline, much, "title");
    }
}
