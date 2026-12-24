namespace ClickTrail.Core.Video;

/// <summary>
/// What lies over what in a drawn diagram: boxes on each other, a label on a box or on another label, and a line that runs
/// through a box that is not one of its ends.
/// </summary>
public static class Overlaps
{
    private readonly record struct Area(double Left, double Top, double Right, double Bottom)
    {
        public double Size => Math.Max(0, Right - Left) * Math.Max(0, Bottom - Top);

        /// <summary>How far two areas lie over each other, across and down; null when they do not.</summary>
        public (double W, double H)? With(Area o)
        {
            double w = Math.Min(Right, o.Right) - Math.Max(Left, o.Left), h = Math.Min(Bottom, o.Bottom) - Math.Max(Top, o.Top);
            return w > 0 && h > 0 ? (w, h) : null;
        }

        /// <summary>Whether a stretch of a line goes through it.</summary>
        public bool Crossed((double X, double Y) a, (double X, double Y) b)
        {
            double from = 0, to = 1;
            foreach (var (start, change, low, high) in new[] { (a.X, b.X - a.X, Left, Right), (a.Y, b.Y - a.Y, Top, Bottom) })
            {
                if (Math.Abs(change) < 1e-9) { if (start <= low || start >= high) return false; continue; }
                double one = (low - start) / change, two = (high - start) / change;
                from = Math.Max(from, Math.Min(one, two));
                to = Math.Min(to, Math.Max(one, two));
            }
            return to - from > 1e-6;
        }
    }

    /// <summary>What a viewer would trip over, each said once.</summary>
    /// <param name="drawn">The diagram as it is drawn.</param>
    /// <param name="placed">The boxes the author gave a place ("x" and "y"): what to change depends on it.</param>
    /// <param name="slack">How much may touch, in the drawing's units.</param>
    public static IReadOnlyList<string> Of(DiagramRecord drawn, IReadOnlyCollection<string>? placed = null, double slack = 3)
    {
        var notes = new List<string>();
        static string Short(string text)
        {
            text = MathInText.Shown(text.Replace('\n', ' ').Trim());
            return "\"" + (text.Length <= 40 ? text : text[..38].TrimEnd() + "…") + "\"";
        }
        var names = drawn.Shapes.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Title is { Length: > 0 } title ? Short(title) : Short(g.Key));
        var boxes = drawn.Shapes.Select(s => (s.Id, s.Outline, In: new Area(s.X, s.Y, s.X + s.W, s.Y + s.H))).ToList();
        string Cure(params string[] ids) => placed is not null && ids.Any(placed.Contains)
            ? "give one of them another \"x\" or \"y\", or leave them out and it is placed for you" : "show fewer boxes at once, or make two diagrams of it";
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
                if (boxes[i].In.With(boxes[j].In) is { } over && over.W > slack && over.H > slack)
                    notes.Add($"{names[boxes[i].Id]} and {names[boxes[j].Id]} lie over each other: {Cure(boxes[i].Id, boxes[j].Id)}.");

        var labels = drawn.Labels.Where(l => l.Edge >= 0 && l.Text.Trim().Length > 0).Select(l => (l.Text, l.Role, In: new Area(l.X, l.Y, l.X + l.W, l.Y + l.H))).ToList();
        for (int i = 0; i < labels.Count; i++)
        {
            var one = labels[i];
            bool Much(Area other) => one.In.With(other) is { } over && over.W > slack && over.H > slack && over.W * over.H > Math.Min(one.In.Size, other.Size) * 0.12;
            for (int j = i + 1; j < labels.Count; j++)
                if (Much(labels[j].In)) notes.Add($"The labels {Short(one.Text)} and {Short(labels[j].Text)} lie over each other: make them shorter, or leave one out.");
            foreach (var box in boxes)
                if (Much(box.In)) notes.Add($"The label {Short(one.Text)} lies over {names[box.Id]}: make it shorter, or leave it out.");
        }

        foreach (var line in drawn.Lines)
            foreach (var box in boxes)
            {
                if (box.Id == line.From || box.Id == line.To) continue;
                // The corners of a slanted or round shape are empty.
                double inX = Math.Max(slack, box.Outline is ShapeOutline.Rectangle or ShapeOutline.Table or ShapeOutline.Folder or ShapeOutline.Note ? 0 : (box.In.Right - box.In.Left) * 0.2);
                double inY = Math.Max(slack, box.Outline is ShapeOutline.Rectangle or ShapeOutline.Table or ShapeOutline.Folder or ShapeOutline.Note ? 0 : (box.In.Bottom - box.In.Top) * 0.2);
                var core = new Area(box.In.Left + inX, box.In.Top + inY, box.In.Right - inX, box.In.Bottom - inY);
                if (core.Size <= 0 || !Enumerable.Range(1, Math.Max(0, line.Points.Count - 1)).Any(k => core.Crossed(line.Points[k - 1], line.Points[k]))) continue;
                notes.Add($"The line from {names.GetValueOrDefault(line.From, Short(line.From))} to {names.GetValueOrDefault(line.To, Short(line.To))} runs through {names[box.Id]}: {Cure(line.From, line.To, box.Id)}.");
            }
        return notes.Distinct().ToList();
    }
}
