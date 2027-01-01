using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Keyboard shortcuts on the screen: each key's cap on a dark panel, going down and coming back up as it is pressed,
/// "+" between the keys of a group and "then" between the groups of a sequence, with the command's name under them.
/// Shortcuts shown at once in one place stack up, the newest nearest the edge.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Where the pointer was drawn in this frame, if it was: keys placed at the pointer sit beside it.</summary>
    private Point? _pointerTip;

    /// <summary>The most shortcuts shown at once in one place; older ones go.</summary>
    internal const int MostShortcuts = ContentChecks.MostShortcuts;

    private void DrawShortcuts(DrawingContext dc, int index, Scene s, double local)
    {
        var shown = s.Overlays.Where(o => o.Type == OverlayType.Keys)
            .Select(o => (O: o, A: _timeline.OverlayOpacity(index, o, local)))
            .Where(x => x.A > 0).ToList();
        if (shown.Count == 0) return;
        foreach (var place in shown.GroupBy(x => KeysPlace(x.O.Place)))
        {
            double offset = 0;
            var panels = place.OrderByDescending(x => x.O.Start).Take(MostShortcuts).Select(x => (x.O, x.A, Panel: ShortcutPanel(x.O))).ToList();
            double widest = panels.Max(x => x.Panel.Width);
            foreach (var (o, a, panel) in panels)
            {
                // Where the panel goes: its corner or edge, moved along by the shortcuts newer than it.
                double gap = 14 * U, edge = 48 * U;
                double bottom = SafeBottom - (C.Canvas.Captions ? CaptionRoom : 60 * U);
                var (x, y) = place.Key switch
                {
                    // Below and to the right of the pointer's tip, kept inside the frame; with no pointer, at the bottom.
                    TextPlace.Pointer when _pointerTip is { } tip => (
                        Math.Clamp(tip.X + 36 * U, edge, Math.Max(edge, SafeRight - edge - panel.Width)),
                        Math.Clamp(tip.Y + 44 * U + offset, SafeTop + edge, Math.Max(SafeTop + edge, bottom - panel.Height))),
                    TextPlace.Pointer => ((_width - panel.Width) / 2, bottom - panel.Height - offset),
                    TextPlace.BottomRight => (SafeRight - edge - panel.Width, BottomRightTo(index, SafeRight - edge - widest, bottom) - panel.Height - offset),
                    TextPlace.Bottom => ((_width - panel.Width) / 2, bottom - panel.Height - offset),
                    TextPlace.Center => ((_width - panel.Width) / 2, (SafeTop + SafeBottom) / 2 - panel.Height / 2 + offset),
                    _ => (SafeRight - edge - panel.Width, TopRightFrom(index, new Rect(SafeRight - edge - widest, TopMargin(40 * U), widest, panel.Height)) + offset),
                };
                offset += panel.Height + gap;
                dc.PushOpacity(a);
                DrawShortcut(dc, o, panel, new Point(x, y), local);
                dc.Pop();
            }
        }
    }

    /// <summary>Keys go top right unless placed at the bottom (centre or right), the centre or the pointer.</summary>
    private static TextPlace KeysPlace(TextPlace place) =>
        place is TextPlace.Bottom or TextPlace.BottomRight or TextPlace.Center or TextPlace.Pointer ? place : TextPlace.TopRight;

    /// <summary>A shortcut's parts, measured: each cap's words and size, and the panel round them.</summary>
    private sealed record ShortcutLayout(double Width, double Height, double Scale, IReadOnlyList<(FormattedText Text, Rect Cap, int Group, int Key)> Caps,
        IReadOnlyList<(FormattedText Text, Point At, int Group)> Joins, FormattedText? Command, Point CommandAt);

    private ShortcutLayout ShortcutPanel(Overlay o)
    {
        double k = U * (o.Size ?? 1);
        bool dark = o.Theme == "dark";
        var letters = new SolidColorBrush(dark ? Color.FromRgb(0xF9, 0xFA, 0xFB) : Color.FromRgb(0x11, 0x18, 0x27));
        var joinInk = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
        var groups = KeyStrokes.Groups(o.Text);
        double pad = 16 * k, depth = 6 * k;
        double x = pad + 6 * k, top = pad;
        var caps = new List<(FormattedText, Rect, int, int)>();
        var joins = new List<(FormattedText, Point, int)>();
        double capH = 0;
        // All caps one height: the tallest words decide it.
        // The command key's sign comes from a symbol font and draws small beside letters, so it is drawn larger.
        FormattedText CapText(string cap) => Text(cap, (cap == "⌘" ? 44 : 34) * k, letters, Bold, _width * 0.3, 1);
        var texts = groups.Select(g => g.Select(name => CapText(KeyStrokes.Cap(name, C.Canvas.Keyboard))).ToList()).ToList();
        foreach (var t in texts.SelectMany(g => g)) capH = Math.Max(capH, t.Height + 14 * k);
        for (int g = 0; g < texts.Count; g++)
        {
            if (g > 0)
            {
                var then = Text("then", 26 * k, joinInk, Regular, 200 * k, 1);
                joins.Add((then, new Point(x + 12 * k, top + (capH - then.Height) / 2), g));
                x += then.Width + 24 * k;
            }
            for (int i = 0; i < texts[g].Count; i++)
            {
                if (i > 0)
                {
                    var plus = Text("+", 30 * k, joinInk, Bold, 100 * k, 1);
                    joins.Add((plus, new Point(x + 8 * k, top + (capH - plus.Height) / 2), g));
                    x += plus.Width + 16 * k;
                }
                var t = texts[g][i];
                double w = Math.Max(capH, t.Width + 30 * k);
                caps.Add((t, new Rect(x, top, w, capH), g, i));
                x += w;
            }
        }
        double width = x + pad, height = top + capH + depth + pad;
        FormattedText? command = null;
        var commandAt = new Point(pad + 6 * k, height - pad + 4 * k);
        if (ClickTrail.Core.Text.ShortcutNames.Under(o) is { } name)
        {
            command = Text(name, 26 * k, Brushes.White, SemiBold, _width * 0.4, 1);
            width = Math.Max(width, commandAt.X + command.Width + pad);
            height += command.Height + 4 * k;
        }
        return new ShortcutLayout(width, height, k, caps, joins, command, commandAt);
    }

    private void DrawShortcut(DrawingContext dc, Overlay o, ShortcutLayout p, Point at, double local)
    {
        double k = p.Scale;
        bool dark = o.Theme == "dark";
        var box = new Rect(at.X, at.Y, p.Width, p.Height);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, box, 14 * k, 14 * k);
        dc.DrawRectangle(new SolidColorBrush(ColourOf(o.Color, Accent)), null, new Rect(box.X, box.Y + 12 * k, 5 * k, box.Height - 24 * k));
        var plan = KeyStrokes.Plan(o.Text, o.Start);
        // A group of a sequence shows faintly until just before its first key goes down.
        double Shown(int group)
        {
            if (group == 0 || _poster) return 1;
            double first = plan.Where(x => x.Group == group).Select(x => x.Down).DefaultIfEmpty(0).Min();
            return 0.3 + 0.7 * Math.Clamp((local - (first - 0.2)) / 0.15, 0, 1);
        }
        foreach (var (text, place, group) in p.Joins)
        {
            dc.PushOpacity(Shown(group));
            Put(dc, text, new Point(at.X + place.X, at.Y + place.Y));
            dc.Pop();
        }
        var face = dark ? Color.FromRgb(0x1F, 0x29, 0x37) : Color.FromRgb(0xF8, 0xFA, 0xFC);
        var pressedFace = dark ? Color.FromRgb(0x37, 0x41, 0x51) : Color.FromRgb(0xE2, 0xE8, 0xF0);
        var side = dark ? Color.FromRgb(0x03, 0x07, 0x12) : Color.FromRgb(0x94, 0xA3, 0xB8);
        // The caps' rim: the overlay's own colour when it has one.
        var rim = o.Color is { Length: > 0 } ? ColourOf(o.Color, Accent) : dark ? Color.FromRgb(0x4B, 0x55, 0x63) : Color.FromRgb(0xCB, 0xD5, 0xE1);
        double depth = 6 * k;
        int n = 0;
        foreach (var (text, cap, group, _) in p.Caps)
        {
            var key = n < plan.Count ? plan[n] : null;
            n++;
            // Down from the moment it is pressed until its group comes up: in 0.06 s, back up in 0.08 s.
            double down = 0;
            if (key is not null && !_poster && local >= key.Down)
                down = local < key.Up ? Math.Clamp((local - key.Down) / 0.06, 0, 1) : Math.Clamp(1 - (local - key.Up) / 0.08, 0, 1);
            var r = new Rect(at.X + cap.X, at.Y + cap.Y, cap.Width, cap.Height);
            double radius = 9 * k, sink = (depth - 1.5 * k) * down;
            dc.PushOpacity(Shown(group));
            // The key's side, under its face: it shows less as the key goes down.
            dc.DrawRoundedRectangle(new SolidColorBrush(side), null, new Rect(r.X, r.Y + depth, r.Width, r.Height), radius, radius);
            var top = new Rect(r.X, r.Y + sink, r.Width, r.Height);
            var fill = Color.FromRgb((byte)(face.R + (pressedFace.R - face.R) * down), (byte)(face.G + (pressedFace.G - face.G) * down), (byte)(face.B + (pressedFace.B - face.B) * down));
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(rim), 2 * k), top, radius, radius);
            Put(dc, text, new Point(top.X + (top.Width - text.Width) / 2, top.Y + (top.Height - text.Height) / 2));
            dc.Pop();
        }
        if (p.Command is { } command) Put(dc, command, new Point(at.X + p.CommandAt.X, at.Y + p.CommandAt.Y));
    }
}
