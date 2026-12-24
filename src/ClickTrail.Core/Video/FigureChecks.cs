namespace ClickTrail.Core.Video;

/// <summary>
/// Looks over a laid-out sheet for what a viewer would trip over: words that have to be drawn too small to read, words that
/// run off the sheet, and words that lie over other words or under a box. Sizes are worked out from the usual width of
/// letters, without a drawing.
/// </summary>
public static class FigureChecks
{
    /// <summary>The smallest words that are read with ease on a small screen, in pixels at full HD.</summary>
    public const double SmallestWords = 17;
    /// <summary>About the room a scene has under its title, in pixels at full HD: in a wide frame, and in an upright one.</summary>
    private static readonly (double W, double H) Wide = (1700, 820), Upright = (950, 1130);

    /// <summary>How many full-HD pixels one unit of the sheet takes.</summary>
    public static double Scale(FigureSheet sheet, bool tall = false)
    {
        var (w, h) = tall ? Upright : Wide;
        return Math.Min(w / sheet.Width, h / sheet.Height);
    }

    /// <summary>The words' own place in a figure at a moment, and the size they are drawn in (in the sheet's units); null when it has none.</summary>
    internal static (double Left, double Top, double Right, double Bottom, double Size)? WordsOf(Figure f, FigureNow n)
    {
        string text = n.Text.Share >= 0.5 ? n.Text.To : n.Text.From;
        if (f.Kind is not (FigureKind.Box or FigureKind.Path) || text.Length == 0 || f.IconAt == "only" || n.Typed <= 0) return null;
        double pad = Math.Min(f.Pad, n.H * 0.12), w = Math.Max(1, n.W - f.Pad * 2), h = Math.Max(1, n.H - pad * 2);
        bool code = f.Language is not null || f.Font == "code";
        double letter = code ? FigureKit.CodeLetter : 0.5;
        string plain = f.Marks ? new string(text.Where(c => c is not ('*' or '`' or '~' or '^')).ToArray()) : text;
        double size = f.TextSize, wide = 0, high = 0, side = 0;
        bool beside = f.Icon is not null && f.IconAt == "left", over = f.Icon is not null && f.IconAt == "top";
        for (; ; size *= 0.94)
        {
            side = f.Icon is null ? 0 : (f.IconSize > 0 ? f.IconSize : over ? size * 1.9 : size * 1.25) + size * 0.4;
            double room = Math.Max(1, w - (beside ? side : 0)), tall = Math.Max(1, h - (over ? side : 0));
            int lines = 0;
            wide = 0;
            foreach (var paragraph in plain.Split('\n'))
            {
                lines++;
                if (f.Language is not null) { wide = Math.Max(wide, paragraph.Length * letter * size); continue; }
                double x = 0;
                foreach (var word in paragraph.Split(' '))
                {
                    double one = word.Length * letter * size, space = 0.28 * size;
                    if (x > 0 && x + space + one > room) { lines++; x = one; }
                    else x += (x > 0 ? space : 0) + one;
                    wide = Math.Max(wide, x);
                }
            }
            high = lines * size * (f.Language is not null ? 1.45 : 1.36);
            if (wide <= room * 1.04 && high <= tall * 1.04 && (f.Language is not null || lines <= f.Lines) || size * 0.94 < Math.Max(9, f.TextSize * 0.42)) break;
        }
        if (beside) wide += side;
        if (over) high += side;
        double k = n.Scale, left = f.Align switch { "left" => n.X + (-n.W / 2 + f.Pad) * k, "right" => n.X + (n.W / 2 - f.Pad - wide) * k, _ => n.X - wide * k / 2 };
        double top = f.Rise switch { "top" => n.Y + (-n.H / 2 + pad) * k, "bottom" => n.Y + (n.H / 2 - pad - high) * k, _ => n.Y - high * k / 2 };
        return (left, top, left + wide * k, top + high * k, size * k);
    }

    /// <summary>The moments at rest: just before each stretch of changes, and the end.</summary>
    public static IReadOnlyList<double> Rests(FigurePlan plan)
    {
        var busy = plan.Sheet.Busy;
        var made = new List<double>();
        for (int k = 0; k < busy.Count; k++) if (busy[k].From > 0.05 && (k == 0 || busy[k].From - busy[k - 1].To > 0.02)) made.Add(busy[k].From - 0.01);
        made.Add(Math.Max(plan.End, plan.Sheet.Last) + 0.01);
        return made;
    }

    /// <summary>What a viewer would trip over, each said once; nothing when all is well.</summary>
    public static IReadOnlyList<string> Of(FigurePlan plan, bool tall = false)
    {
        var notes = new List<string>();
        var said = new HashSet<string>();
        double unit = Scale(plan.Sheet, tall);
        void Say(string note) { if (said.Add(note) && notes.Count < 6) notes.Add(note); }
        static string Short(string text) { text = text.Replace('\n', ' '); return text.Length <= 40 ? text : text[..38].TrimEnd() + "…"; }
        static bool Family(Figure a, Figure b)
        {
            for (Figure? p = a; p is not null; p = p.Parent) if (p == b) return true;
            for (Figure? p = b; p is not null; p = p.Parent) if (p == a) return true;
            return false;
        }
        foreach (double t in Rests(plan))
        {
            var seen = new List<(Figure F, FigureNow N, (double Left, double Top, double Right, double Bottom, double Size) Words)>();
            var bodies = new List<(Figure F, FigureNow N)>();
            foreach (var f in plan.Sheet.Figures)
            {
                var n = f.At(t);
                if (n.Opacity < 0.3 || n.Scale < 0.3 || f.Kind == FigureKind.Link) continue;
                bool filled = f.Kind == FigureKind.Box && f.Shape is not ("none" or "snug") && (n.Fill.Share >= 0.5 ? n.Fill.To : n.Fill.From) != "none" && n.Opacity > 0.6;
                if (filled) bodies.Add((f, n));
                if (WordsOf(f, n) is { } words) seen.Add((f, n, words));
            }
            // A window that cuts off what is on it hides words that have scrolled away.
            bool Hidden(Figure f, (double Left, double Top, double Right, double Bottom, double Size) w)
            {
                for (var p = f.Parent; p is not null; p = p.Parent)
                    if (p.Clips) { var n = p.At(t); if (w.Top < n.Y - n.H / 2 - 4 || w.Bottom > n.Y + n.H / 2 + 4 || Math.Abs((w.Left + w.Right) / 2 - n.X) > n.W / 2) return true; }
                return false;
            }
            seen.RemoveAll(x => Hidden(x.F, x.Words));
            // What is seen of a box: the part of it inside the windows it is in.
            (double Left, double Top, double Right, double Bottom) Body(Figure b, FigureNow n)
            {
                var (left, top, right, bottom) = (n.X - n.W * n.Scale / 2, n.Y - n.H * n.Scale / 2, n.X + n.W * n.Scale / 2, n.Y + n.H * n.Scale / 2);
                for (var p = b.Parent; p is not null; p = p.Parent)
                    if (p.Clips && p.At(t) is var c) (left, top, right, bottom) = (Math.Max(left, c.X - c.W / 2), Math.Max(top, c.Y - c.H / 2), Math.Min(right, c.X + c.W / 2), Math.Min(bottom, c.Y + c.H / 2));
                return (left, top, right, bottom);
            }
            foreach (var (f, n, w) in seen)
            {
                string text = Short(n.Text.To);
                if (w.Size * unit < SmallestWords - 0.5) Say($"\"{text}\" has to be drawn very small ({w.Size * unit:0} px at full HD): shorten it, or show less at once.");
                if (w.Left < -6 || w.Right > plan.Sheet.Width + 6 || w.Top < -8 || w.Bottom > plan.Sheet.Height + 8) Say($"\"{text}\" runs off the picture.");
            }
            for (int i = 0; i < seen.Count; i++)
            {
                var (a, an, x) = seen[i];
                for (int j = i + 1; j < seen.Count; j++)
                {
                    var (b, bn, y) = seen[j];
                    double w = Math.Min(x.Right, y.Right) - Math.Max(x.Left, y.Left), h = Math.Min(x.Bottom, y.Bottom) - Math.Max(x.Top, y.Top);
                    double less = Math.Min((x.Right - x.Left) * (x.Bottom - x.Top), (y.Right - y.Left) * (y.Bottom - y.Top));
                    if (w > 3 && h > Math.Min(x.Size, y.Size) * 0.45 && w * h > less * 0.12) Say($"\"{Short(an.Text.To)}\" and \"{Short(bn.Text.To)}\" lie over each other.");
                }
                foreach (var (b, bn) in bodies)
                {
                    if (b == a || Family(a, b) || b.Layer < a.Layer || b.Layer == a.Layer && b.Id < a.Id) continue;
                    var body = Body(b, bn);
                    double w = Math.Min(x.Right, body.Right) - Math.Max(x.Left, body.Left), h = Math.Min(x.Bottom, body.Bottom) - Math.Max(x.Top, body.Top);
                    if (w > 3 && h > x.Size * 0.4 && w * h > (x.Right - x.Left) * (x.Bottom - x.Top) * 0.15) Say($"\"{Short(an.Text.To)}\" is partly behind another box.");
                }
            }
            if (notes.Count >= 6) break;
        }
        return notes;
    }
}
