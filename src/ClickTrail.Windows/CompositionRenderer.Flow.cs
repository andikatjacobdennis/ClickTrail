using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Flow scenes: a small factory seen from above at an angle. Items come out of the first station, ride belts whose
/// rollers turn, wait in a line in front of a busy machine (piling up when the line fills its belt), go in, come out
/// the other side, and are stacked on a pallet at the end. Each machine shows a light for each worker that fills as
/// it works; a tag over it gives its name and how many it gets through. The bottleneck is marked once its queue
/// gives it away, and a card counts what is done and how fast.
/// </summary>
public sealed partial class CompositionRenderer
{
    private const double FlowTurn = 28 * Math.PI / 180, FlowTilt = 40 * Math.PI / 180;
    private const double FlowBelt = 1.4, FlowMachine = 1.0, FlowHeight = 0.8, FlowCube = 0.24, FlowSpacing = 0.3, FlowBeltTop = 0.1;
    private static readonly Color FlowRed = Color.FromRgb(0xD6, 0x45, 0x45);
    /// <summary>The bottleneck pill's fill: deeper than <see cref="FlowRed"/>, so white words on it read on any background (5.4 : 1).</summary>
    private static readonly Color FlowRedDeep = Color.FromRgb(0xBC, 0x3C, 0x3C);

    private readonly record struct FloorView(double Cx, double Cy, double S)
    {
        public Point P(double x, double y, double z) =>
            new(Cx + S * (x * Math.Cos(FlowTurn) - z * Math.Sin(FlowTurn)),
                Cy + S * ((x * Math.Sin(FlowTurn) + z * Math.Cos(FlowTurn)) * Math.Sin(FlowTilt) - y * Math.Cos(FlowTilt)));
        /// <summary>How far back a point is: things further back are drawn first.</summary>
        public static double Depth(double x, double y, double z) => x * Math.Sin(FlowTurn) + z * Math.Cos(FlowTurn) + y * 0.01;
    }

    /// <summary>A box seen from above at an angle: its top and the two sides that face the viewer, lit from the left.</summary>
    private void FlowBox(DrawingContext dc, FloorView v, double x0, double x1, double z0, double z1, double y0, double y1, Color c, double edge = 1)
    {
        var pen = FrozenPen(new Pen(Frozen(new SolidColorBrush(Mix(c, Colors.Black, 0.45))), edge * U) { LineJoin = PenLineJoin.Round });
        void Face(Color fill, params Point[] p)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(p[0], true, true);
                ctx.PolyLineTo(p.Skip(1).ToList(), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(Frozen(new SolidColorBrush(fill)), pen, g);
        }
        Face(Mix(c, Colors.Black, 0.12), v.P(x0, y0, z1), v.P(x1, y0, z1), v.P(x1, y1, z1), v.P(x0, y1, z1));
        Face(Mix(c, Colors.Black, 0.3), v.P(x1, y0, z1), v.P(x1, y0, z0), v.P(x1, y1, z0), v.P(x1, y1, z1));
        Face(Mix(c, Colors.White, 0.12), v.P(x0, y1, z0), v.P(x1, y1, z0), v.P(x1, y1, z1), v.P(x0, y1, z1));
    }

    private static double FlowX(int k) => k * (FlowMachine + FlowBelt);

    private string FlowRate(FlowPlan plan, double value, Flow f)
    {
        string number = value >= 10 ? value.ToString("0", CultureInfo.InvariantCulture) : value.ToString("0.#", CultureInfo.InvariantCulture);
        return f.Unit is { Length: > 0 } unit ? $"{number} {unit} {plan.Per.Name}" : $"{number} {plan.Per.Name}";
    }

    private void DrawFlow(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Flow is not { } f || _timeline.Lesson(index)?.Flow is not { } plan) return;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var title = Text(TitleMarks.Plain(heading), 40 * U, CardText, Bold, area.Width, 1);
            dc.DrawText(title, new Point(area.X + (area.Width - title.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + title.Height + 20 * U, area.Width, Math.Max(40 * U, area.Height - title.Height - 20 * U));
        }
        double t = _poster ? plan.End * 0.6 : local;
        int n = plan.Stations;
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        bool light = Luminance(back) > 0.5;
        var itemColour = ColourOf(f.Colour, Color.FromRgb(0xF2, 0xA9, 0x3B));
        Color StationColour(int k) => ColourOf(f.Stations[k].Colour, ColourOf(Flows.Colours[k % Flows.Colours.Length], Colors.SteelBlue));

        // The room: the factory on the left, the card on the right.
        double cardW = Math.Min(400 * U, area.Width * 0.26);
        var room = new Rect(area.X, area.Y, area.Width - cardW - 30 * U, area.Height);
        double palletX = FlowX(n - 1) + FlowMachine / 2 + FlowBelt + 0.6;
        double floorX0 = -FlowMachine / 2 - 0.5, floorX1 = palletX + 0.9;
        var unit = new FloorView(0, 0, 1);
        var spots = new List<Point>();
        foreach (var x in new[] { floorX0, floorX1 })
            foreach (var z in new[] { -1.1, 1.1 })
                foreach (var y in new[] { -0.1, FlowHeight + 0.9 })
                    spots.Add(unit.P(x, y, z));
        double minX = spots.Min(p => p.X), maxX = spots.Max(p => p.X), minY = spots.Min(p => p.Y), maxY = spots.Max(p => p.Y);
        double scale = Math.Min(room.Width / (maxX - minX), room.Height / (maxY - minY));
        var view = new FloorView(room.X + (room.Width - scale * (maxX - minX)) / 2 - scale * minX, room.Y + (room.Height - scale * (maxY - minY)) / 2 - scale * minY, scale);

        // The floor, with a faint grid.
        var floor = light ? Mix(back, Colors.White, 0.55) : Mix(back, Colors.White, 0.1);
        FlowBox(dc, view, floorX0, floorX1, -1.1, 1.1, -0.1, 0, floor, 0.8);
        var grid = FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(28, 0, 0, 0))), 0.8 * U));
        for (double gx = Math.Ceiling(floorX0); gx < floorX1; gx += 1) dc.DrawLine(grid, view.P(gx, 0, -1.1), view.P(gx, 0, 1.1));
        for (double gz = -1; gz <= 1; gz += 1) dc.DrawLine(grid, view.P(floorX0, 0, gz), view.P(floorX1, 0, gz));

        // The belts, with rollers that turn.
        var beltColour = Color.FromRgb(0x3A, 0x40, 0x4A);
        var roller = FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x5C, 0x64, 0x70))), 1.2 * U));
        for (int k = 0; k < n; k++)
        {
            double b0 = FlowX(k) + FlowMachine / 2, b1 = k + 1 < n ? FlowX(k + 1) - FlowMachine / 2 : palletX - 0.6;
            FlowBox(dc, view, b0, b1, -0.18, 0.18, 0, FlowBeltTop, beltColour, 0.8);
            double shift = _poster ? 0 : (t * 0.6) % 0.2;
            for (double rx = b0 + 0.05 + shift; rx < b1 - 0.02; rx += 0.2) dc.DrawLine(roller, view.P(rx, FlowBeltTop, -0.17), view.P(rx, FlowBeltTop, 0.17));
        }

        // Everything that stands: machines, items and the pallet's stack, the furthest back first.
        var standing = new List<(double Depth, Action Draw)>();
        for (int k = 0; k < n; k++)
        {
            int station = k;
            double x = FlowX(k);
            standing.Add((FloorView.Depth(x, 0, 0), () => DrawFlowMachine(dc, view, plan, f, station, x, t, StationColour(station))));
        }
        standing.Add((FloorView.Depth(palletX, 0, 0) - 0.5, () => FlowBox(dc, view, palletX - 0.6, palletX + 0.6, -0.6, 0.6, 0, 0.12, Color.FromRgb(0xC8, 0xA2, 0x6B))));

        var doneOrder = plan.Items.Select((it, i) => (it.Done, i)).OrderBy(x => x.Done).ThenBy(x => x.i).Select((x, rank) => (x.i, rank)).ToDictionary(x => x.i, x => x.rank);
        var bottleneck = _poster ? (-1, 0.0) : plan.BottleneckAt(t);
        for (int i = 0; i < plan.Items.Count; i++)
        {
            if (FlowItemPlace(plan, i, t, palletX, doneOrder[i]) is not { } place) continue;
            var (px, py, pz, size) = place;
            bool queued = bottleneck.Item1 > 0 && plan.Items[i].Arrive[bottleneck.Item1] <= t && t < plan.Items[i].Start[bottleneck.Item1];
            var colour = queued ? Mix(itemColour, FlowRed, 0.45 * bottleneck.Item2) : itemColour;
            double h = FlowCube * size / 2;
            standing.Add((FloorView.Depth(px, py, pz), () => FlowBox(dc, view, px - h, px + h, pz - h, pz + h, py, py + FlowCube * size, colour, 0.9)));
        }
        foreach (var (_, draw) in standing.OrderBy(x => x.Depth)) draw();

        // Tags over the machines, and the bottleneck's mark.
        for (int k = 0; k < n; k++) DrawFlowTag(dc, view, plan, f, k, t, StationColour(k), bottleneck, light);
        DrawFlowCard(dc, plan, f, t, new Rect(area.Right - cardW, area.Y, cardW, area.Height), light, bottleneck);
    }

    /// <summary>
    /// Where an item is at a moment, and how big (it shrinks as it goes into a machine): riding a belt, waiting in the
    /// line in front of the next machine (rows piled up when the line fills the belt), or stacked on the pallet.
    /// </summary>
    private static (double X, double Y, double Z, double Size)? FlowItemPlace(FlowPlan plan, int i, double t, double palletX, int rank)
    {
        var it = plan.Items[i];
        int n = plan.Stations;
        if (t < it.Made) return null;
        if (t >= it.Done)
        {
            int layer = rank / 9, cell = rank % 9;
            return (palletX - 0.34 + cell % 3 * 0.34, 0.12 + layer * (FlowCube + 0.02), -0.34 + cell / 3 * 0.34, 1);
        }
        // Inside a machine: shown only as it goes in and comes out.
        for (int k = 1; k < n; k++)
        {
            if (t >= it.Start[k] && t < it.Finish[k])
            {
                double into = Math.Clamp((t - it.Start[k]) / 0.3, 0, 1);
                if (into >= 1) return null;
                double x0 = FlowX(k) - FlowMachine / 2 - FlowCube * 0.7 - 0.12;
                return (x0 + (FlowCube * 0.9 + 0.12) * VideoPlan.Ease(into), FlowBeltTop, 0, 1 - into);
            }
        }
        // Between station k and the next (or the pallet): which belt it is on.
        int on = 0;
        for (int k = 1; k < n; k++) if (t >= it.Finish[k]) on = k;
        double from = it.Finish[on];
        double out0 = FlowX(on) + FlowMachine / 2 + FlowCube * 0.7;
        if (on == n - 1)
        {
            // The last belt, then a hop onto the pallet.
            double end = palletX - 0.6 - FlowCube * 0.6;
            double p = Math.Clamp((t - from) / FlowPlan.Travel, 0, 1);
            return (out0 + (end - out0) * p, FlowBeltTop, 0, Math.Min(1, 0.4 + p * 3));
        }
        int next = on + 1;
        double head = FlowX(next) - FlowMachine / 2 - FlowCube * 0.7 - 0.12;
        double moving = out0 + (head - out0) * Math.Clamp((t - from) / FlowPlan.Travel, 0, 1);
        // Its place in the line: the items ahead of it at the next machine that have not gone in yet, each leaving
        // the line smoothly as it goes in.
        double ahead = 0;
        for (int j = 0; j < plan.Items.Count; j++)
        {
            if (j == i) continue;
            var o = plan.Items[j];
            bool before = o.Arrive[next] < it.Arrive[next] - 1e-9 || Math.Abs(o.Arrive[next] - it.Arrive[next]) < 1e-9 && j < i;
            if (!before) continue;
            ahead += 1 - VideoPlan.Ease(Math.Clamp((t - o.Start[next]) / 0.35, 0, 1));
        }
        int perRow = Math.Max(1, (int)((FlowBelt - 0.35) / FlowSpacing));
        int row = (int)(ahead / perRow);
        double inRow = ahead - row * perRow;
        double x = Math.Min(moving, head - inRow * FlowSpacing);
        // Coming out of the first station: it grows as it leaves the doorway.
        double size = on == 0 ? Math.Min(1, 0.3 + (t - from) * 3) : 1;
        return (x, FlowBeltTop + row * (FlowCube + 0.02), 0, size);
    }

    private void DrawFlowMachine(DrawingContext dc, FloorView v, FlowPlan plan, Flow f, int k, double x, double t, Color colour)
    {
        double h = FlowMachine / 2;
        var body = Color.FromRgb(0xD8, 0xDE, 0xE6);
        if (k == 0)
        {
            // Where items come from: a low dock with a dark doorway on the side they come out of.
            FlowBox(dc, v, x - h, x + h, -h, h, 0, FlowHeight * 0.7, body);
            FlowBox(dc, v, x - h + 0.08, x + h - 0.08, -h + 0.08, h - 0.08, FlowHeight * 0.7, FlowHeight * 0.7 + 0.06, colour);
            var door = new StreamGeometry();
            using (var ctx = door.Open())
            {
                ctx.BeginFigure(v.P(x + h, 0.02, 0.22), true, true);
                ctx.PolyLineTo(new[] { v.P(x + h, 0.02, -0.22), v.P(x + h, 0.42, -0.22), v.P(x + h, 0.42, 0.22) }, true, true);
            }
            door.Freeze();
            dc.DrawGeometry(Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x38))), null, door);
            return;
        }
        FlowBox(dc, v, x - h, x + h, -h, h, 0, FlowHeight, body);
        // A plate of its colour on top, and a light for each worker on its front that fills while it works.
        FlowBox(dc, v, x - h + 0.08, x + h - 0.08, -h + 0.08, h - 0.08, FlowHeight, FlowHeight + 0.06, colour);
        var (workers, _) = plan.SettingAt(k, t);
        double slot = 0.8 / workers;
        for (int w = 0; w < workers; w++)
        {
            double u0 = x - 0.4 + w * slot + slot * 0.15, u1 = x - 0.4 + (w + 1) * slot - slot * 0.15;
            double y0 = FlowHeight * 0.38, y1 = FlowHeight * 0.62;
            Point Q(double u, double y) => v.P(u, y, h + 0.001);
            var panel = new StreamGeometry();
            using (var ctx = panel.Open())
            {
                ctx.BeginFigure(Q(u0, y0), true, true);
                ctx.PolyLineTo(new[] { Q(u1, y0), Q(u1, y1), Q(u0, y1) }, true, true);
            }
            panel.Freeze();
            dc.DrawGeometry(Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x38))), null, panel);
            var item = plan.Items.FirstOrDefault(it => it.Worker[k] == w && it.Start[k] <= t && t < it.Finish[k]);
            if (item is null) continue;
            double done = Math.Clamp((t - item.Start[k]) / Math.Max(0.01, item.Finish[k] - item.Start[k]), 0, 1);
            var fill = new StreamGeometry();
            using (var ctx = fill.Open())
            {
                double ue = u0 + (u1 - u0) * done;
                ctx.BeginFigure(Q(u0, y0), true, true);
                ctx.PolyLineTo(new[] { Q(ue, y0), Q(ue, y1), Q(u0, y1) }, true, true);
            }
            fill.Freeze();
            dc.DrawGeometry(Frozen(new SolidColorBrush(Mix(colour, Colors.White, 0.25))), null, fill);
        }
    }

    /// <summary>The tag over a machine: its name, how many it gets through, and the bottleneck's red mark over the slowest.</summary>
    private void DrawFlowTag(DrawingContext dc, FloorView v, FlowPlan plan, Flow f, int k, double t, Color colour, (int Station, double Amount) bottleneck, bool light)
    {
        var tagBack = light ? Colors.White : Color.FromRgb(0x24, 0x2F, 0x41);
        var ink = ContrastOn(tagBack);
        var inkColour = ink is SolidColorBrush b ? b.Color : Colors.Black;
        var name = Text(f.Stations[k].Name ?? "", 27 * U, ink, Bold, 400 * U, 1);
        var rate = Text(FlowRate(plan, plan.Capacity(k, t), f), 22 * U, Frozen(new SolidColorBrush(Mix(inkColour, tagBack, 0.3))), Regular, 400 * U, 1);
        double pad = 10 * U, w = Math.Max(name.Width, rate.Width) + pad * 2 + 12 * U, hgt = name.Height + rate.Height + pad * 1.6;
        double top = (k == 0 ? FlowHeight * 0.7 : FlowHeight) + 0.08;
        // Its stem stands on the back of the machine's top, so the tag sits clear of the machine.
        var foot = v.P(FlowX(k), top, -FlowMachine / 2 + 0.1);
        var box = new Rect(foot.X - w / 2, foot.Y - 26 * U - hgt, w, hgt);
        bool slow = bottleneck.Station == k && bottleneck.Amount > 0;
        var stem = FrozenPen(new Pen(Frozen(new SolidColorBrush(Mix(inkColour, tagBack, 0.5))), 1.5 * U));
        dc.DrawLine(stem, new Point(foot.X, box.Bottom), foot);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(tagBack)),
            slow ? FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(255 * bottleneck.Amount), FlowRed.R, FlowRed.G, FlowRed.B))), 3 * U)) : FrozenPen(new Pen(Frozen(new SolidColorBrush(Mix(tagBack, Colors.Black, 0.15))), 1 * U)),
            box, 9 * U, 9 * U);
        dc.DrawRectangle(Frozen(new SolidColorBrush(colour)), null, new Rect(box.X + 6 * U, box.Y + 8 * U, 5 * U, box.Height - 16 * U));
        dc.DrawText(name, new Point(box.X + pad + 8 * U, box.Y + pad * 0.7));
        dc.DrawText(rate, new Point(box.X + pad + 8 * U, box.Y + pad * 0.7 + name.Height));
        if (!slow) return;

        // The bottleneck's mark: a red pill over the tag, which pops in, saying how many wait.
        int waiting = plan.Waiting(k, t);
        var words = Text(waiting > 0 ? $"Bottleneck · {waiting} waiting" : "Bottleneck", 22 * U, Brushes.White, Bold, 500 * U, 1);
        double grow = 0.7 + 0.3 * BackOut(bottleneck.Amount);
        double pw = (words.Width + 26 * U) * grow, ph = (words.Height + 10 * U) * grow;
        var pill = new Rect(foot.X - pw / 2, box.Y - ph - 8 * U, pw, ph);
        dc.PushOpacity(bottleneck.Amount);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(FlowRedDeep)), null, pill, ph / 2, ph / 2);
        dc.PushTransform(new ScaleTransform(grow, grow, pill.X + pill.Width / 2, pill.Y + pill.Height / 2));
        dc.DrawText(words, new Point(pill.X + (pill.Width - words.Width) / 2, pill.Y + (pill.Height - words.Height) / 2));
        dc.Pop();
        dc.Pop();
    }

    /// <summary>The card beside the factory: how many are done, how fast they come off the line now, and the slowest step.</summary>
    private void DrawFlowCard(DrawingContext dc, FlowPlan plan, Flow f, double t, Rect room, bool light, (int Station, double Amount) bottleneck)
    {
        var cardBack = light ? Colors.White : Color.FromRgb(0x24, 0x2F, 0x41);
        var ink = ContrastOn(cardBack);
        var inkColour = ink is SolidColorBrush b ? b.Color : Colors.Black;
        var muted = Frozen(new SolidColorBrush(Mix(inkColour, cardBack, 0.3)));
        double pad = 26 * U;
        var label = Text(f.Unit is { Length: > 0 } u ? char.ToUpperInvariant(u[0]) + u[1..] + " done" : "Done", 26 * U, muted, SemiBold, room.Width - pad * 2, 1);
        var count = Text(plan.Done(t).ToString("N0", CultureInfo.InvariantCulture), 76 * U, ink, Bold, room.Width - pad * 2, 1);
        var rate = plan.Rate(t) is { } r ? Text(FlowRate(plan, r, f) + " now", 27 * U, ink, SemiBold, room.Width - pad * 2, 1) : null;
        string? note = bottleneck.Station > 0
            ? $"Slowest step: {f.Stations[bottleneck.Station].Name} ({FlowRate(plan, plan.Capacity(bottleneck.Station, t), f)})"
            : plan.Bottlenecks.Count == 0 && plan.Done(t) >= 4 ? "No queue: every step keeps up" : null;
        var noteText = note is null ? null : Text(note, 24 * U, bottleneck.Station > 0 ? Frozen(new SolidColorBrush(light ? Mix(FlowRed, Colors.Black, 0.15) : Mix(FlowRed, Colors.White, 0.3))) : muted, SemiBold, room.Width - pad * 2, 3);
        double h = pad * 2 + label.Height + count.Height + (rate?.Height ?? 0) + (noteText is null ? 0 : noteText.Height + 14 * U);
        var card = new Rect(room.X, room.Y + (room.Height - h) / 2, room.Width, h);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb(30, 0, 0, 0))), null, new Rect(card.X + 3 * U, card.Y + 6 * U, card.Width, card.Height), 16 * U, 16 * U);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(cardBack)), FrozenPen(new Pen(Frozen(new SolidColorBrush(Mix(cardBack, Colors.Black, 0.12))), 1 * U)), card, 16 * U, 16 * U);
        double y = card.Y + pad;
        dc.DrawText(label, new Point(card.X + pad, y)); y += label.Height;
        dc.DrawText(count, new Point(card.X + pad, y)); y += count.Height;
        if (rate is not null) { dc.DrawText(rate, new Point(card.X + pad, y)); y += rate.Height; }
        if (noteText is not null)
        {
            y += 14 * U;
            if (bottleneck.Station > 0) dc.PushOpacity(Math.Max(0.001, bottleneck.Amount));
            dc.DrawText(noteText, new Point(card.X + pad, y));
            if (bottleneck.Station > 0) dc.Pop();
        }
    }
}
