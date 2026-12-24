using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// A request to a stack of layers: a small sign with what is asked goes down beside the stack, on the side away from the
/// names. It stops at each layer, which lights up, and a line joins the two. At the layer that answers the words
/// change, and the sign goes back up the same way. In a frame that is higher than wide there is no room for words
/// beside the stack: they stand above it, and only the arrow goes down and comes back.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The words of a request stand above the stack, and only its arrow goes down beside it.</summary>
    private bool RequestAbove(LayerStack stack) => stack.Request is not null && Shape is VideoShape.Vertical or VideoShape.Portrait;

    /// <summary>The room beside the stack for the sign of its request, or for its arrow alone.</summary>
    private double RequestRoom(LayerStack stack, Rect area) => stack.Request is null ? 0 : RequestAbove(stack) ? 96 * U : Math.Min(area.Width * 0.26, 330 * U);

    /// <summary>The space the stack and its names have: under the two lines of its request, where these stand above it.</summary>
    private Rect UnderRequest(LayerStack stack, Rect area)
    {
        if (!RequestAbove(stack)) return area;
        double head = Math.Min(area.Height * 0.4, 190 * U);
        return new Rect(area.X, area.Y + head, area.Width, area.Height - head);
    }

    private void DrawLayerRequest(DrawingContext dc, LayerStack stack, LayerTimes times, double now, Rect area, bool left,
        LayerView apartView, double[] apart, LayerView view, double[] bottoms, double[] thick, double w, double d)
    {
        if (stack.Request is not { } ask || times.Request is not { } way) return;
        // A still picture shows how it ends: the answer back above the layers.
        if (_poster) now = way.Done;
        var (place, shown) = way.At(now);
        if (!_poster) shown *= Math.Clamp(times.Open(now) * 2 - 1, 0, 1);
        if (shown <= 0) return;

        bool above = RequestAbove(stack);
        // The corner of a layer that is nearest to the sign: the same distance across for every layer.
        double cornerX = (left ? w : -w) * 0.49, cornerZ = (left ? -d : d) * 0.49;
        double Row(int k) => apartView.P(cornerX, apart[k] + thick[k] / 2, cornerZ).Y;
        double edge = apartView.P(cornerX, 0, cornerZ).X, gap = 40 * U, pad = 16 * U, disc = (above ? 19 : 15) * U, apartBy = 10 * U;
        // A square frame has little room beside the stack: the arrow stands over the words, which are a little smaller.
        bool square = Shape == VideoShape.Square;
        double beside = Math.Min(left ? area.Right - edge - gap : edge - gap - area.X, 330 * U), arrowRoom = square ? 0 : disc * 2 + apartBy;
        FormattedText Words(string? text) => Text(text?.Trim() ?? "", (square ? 22 : 25) * U, Brushes.White, SemiBold, (above ? area.Width : beside) - pad * 2 - arrowRoom, 5);
        var asks = Words(ask.Text);
        var answers = Words(ask.Answer);
        double wide = Math.Max(Math.Max(asks.Width, answers.Width), disc * 2) + pad * 2 + arrowRoom, lineH = Math.Max(Math.Max(asks.Height, answers.Height), disc * 2);
        double high = lineH + pad * 1.4 + (square ? disc * 2 + 6 * U : 0);

        double turned = Math.Clamp((now - way.Turns) / 0.5, 0, 1);
        var (asking, answering) = (Accent, Right);
        var colour = Mix(asking, answering, turned);
        var plate = Frozen(new SolidColorBrush(Color.FromArgb(0xF2, 0x0F, 0x17, 0x2A)));

        // Above the stack, the question and then the answer under it.
        Rect sign = default;
        double first = Math.Max(area.Y + high / 2, Row(0) - high - 26 * U);
        if (above)
        {
            double top = apartView.P(-w / 2, apart[0] + thick[0], -d / 2).Y, tall = lineH * 2 + pad * 2 + 10 * U;
            sign = new Rect(left ? area.Right - wide : area.X, Math.Max(area.Y, top - tall - 56 * U), wide, tall);
            first = sign.Bottom + disc + 10 * U;
        }

        // Down through the rows of the layers, and back.
        int row = (int)Math.Floor(place);
        double upper = row < 0 ? first : Row(row), lower = row + 1 < stack.Items.Count ? Row(row + 1) : upper;
        double y = upper + (lower - upper) * (place - row);
        if (!above) sign = new Rect(left ? edge + gap : edge - gap - wide, y - high / 2, wide, high);
        var ball = new Point(left ? edge + gap + disc : edge - gap - disc, y);

        dc.PushOpacity(shown);
        var (layer, amount) = way.Lit(now);
        if (layer >= 0 && amount > 0)
        {
            // Joined to the layer it is at, for as long as it stops there.
            var from = new Point(edge + (left ? gap : -gap), y);
            var to = view.P(cornerX, bottoms[layer] + thick[layer] / 2, cornerZ);
            var line = FrozenPen(new Pen(Frozen(new SolidColorBrush(colour)), 3 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var tip = from + (to - from) * amount;
            dc.DrawLine(line, from, tip);
            dc.DrawEllipse(line.Brush, null, tip, 5.5 * U * amount, 5.5 * U * amount);
        }

        // Which way it goes is told by the arrow's shape as well as by its colour.
        void Arrow(Point middle, Color paint, bool down)
        {
            dc.DrawEllipse(Frozen(new SolidColorBrush(paint)), null, middle, disc, disc);
            var pen = FrozenPen(new Pen(ContrastOn(paint), 3 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            double point = disc * (down ? 0.5 : -0.5);
            var end = new Point(middle.X, middle.Y + point);
            dc.DrawLine(pen, new Point(middle.X, middle.Y - point), end);
            dc.DrawLine(pen, end, new Point(middle.X - disc * 0.37, middle.Y + point * 0.2));
            dc.DrawLine(pen, end, new Point(middle.X + disc * 0.37, middle.Y + point * 0.2));
        }
        void Side(FormattedText text, Color paint, bool down, double at, double share)
        {
            if (share <= 0) return;
            if (share < 1) dc.PushOpacity(share);
            Arrow(square ? new Point(sign.X + wide / 2, sign.Y + pad * 0.7 + disc) : new Point(sign.X + pad + disc, at), paint, down);
            Put(dc, text, square ? new Point(sign.X + (wide - text.Width) / 2, sign.Bottom - pad * 0.7 - (lineH + text.Height) / 2) : new Point(sign.X + pad + arrowRoom, at - text.Height / 2));
            if (share < 1) dc.Pop();
        }
        dc.DrawRoundedRectangle(plate, FrozenPen(new Pen(Frozen(new SolidColorBrush(above ? asking : colour)), 2.4 * U)), sign, 10 * U, 10 * U);
        if (above)
        {
            Side(asks, asking, true, sign.Y + pad + lineH / 2, 1);
            Side(answers, answering, false, sign.Bottom - pad - lineH / 2, Math.Clamp((now - way.Stops[^1].From + 0.2) / 0.35, 0, 1));
            // One arrow turns into the other as the layer finds its answer.
            Arrow(ball, colour, turned < 0.5);
        }
        else
        {
            // One after the other, so that the two are never over each other.
            Side(asks, asking, true, y, Math.Clamp(1 - turned * 2, 0, 1));
            Side(answers, answering, false, y, Math.Clamp(turned * 2 - 1, 0, 1));
        }
        dc.Pop();
    }
}
