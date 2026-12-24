using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Editing;

/// <summary>
/// An edit that was made on a screenshot, with what the picture was before it: its size, and the part of the screen it
/// showed. A step keeps them, so that another picture can get the same marks at the same places.
/// </summary>
public sealed record MadeEdit(ImageEdit Edit, int Width, int Height, PixelRect? Bounds)
{
    public const int Most = 100, MostMarks = 500, LongestText = 200;

    /// <summary>True when two pictures have the same proportions (to a hundredth), so a place in one is a place in the other.</summary>
    public static bool SameShape(int width, int height, int otherWidth, int otherHeight)
    {
        long a = (long)width * otherHeight, b = (long)height * otherWidth;
        return width > 0 && height > 0 && otherWidth > 0 && otherHeight > 0 && Math.Abs(a - b) * 100 <= Math.Max(a, b);
    }

    /// <summary>The same edit for a picture of another size. What is hidden never gets smaller by rounding.</summary>
    public ImageEdit For(int width, int height)
    {
        if (width == Width && height == Height) return Edit;
        double x = width / (double)Width, y = height / (double)Height;
        PixelPoint Point(PixelPoint p) => new((int)Math.Round(p.X * x), (int)Math.Round(p.Y * y));
        PixelRect Outer(PixelRect r)
        {
            const double Nothing = 1e-6; // what counting in fractions adds to a whole number
            int left = (int)Math.Floor(r.X * x + Nothing), top = (int)Math.Floor(r.Y * y + Nothing);
            return new PixelRect(left, top, (int)Math.Ceiling(r.Right * x - Nothing) - left, (int)Math.Ceiling(r.Bottom * y - Nothing) - top);
        }
        ImageMark Mark(ImageMark m)
        {
            if (!m.IsRedaction) return m with { From = Point(m.From), To = Point(m.To) };
            var r = Outer(m.Area);
            return m with { From = new PixelPoint(r.X, r.Y), To = new PixelPoint(r.Right, r.Bottom) };
        }
        return new ImageEdit(Edit.Marks.Select(Mark).ToList(), Edit.Crop is { } c ? Outer(c) : null, Edit.CloseUp is { } u ? new CloseUp(Outer(u.Source), Outer(u.Target)) : null);
    }

    /// <summary>The part of the screen a picture shows after it was cut.</summary>
    internal static PixelRect? Cut(PixelRect? bounds, PixelRect cut, int width, int height)
    {
        if (bounds is not { Width: > 0, Height: > 0 } b) return bounds;
        double x = b.Width / (double)width, y = b.Height / (double)height;
        return new PixelRect(b.X + (int)Math.Round(cut.X * x), b.Y + (int)Math.Round(cut.Y * y), Math.Max(1, (int)Math.Round(cut.Width * x)), Math.Max(1, (int)Math.Round(cut.Height * y)));
    }
}

/// <summary>What of a step's picture can go onto another picture of the same shape.</summary>
/// <param name="From">The first edit that is made again; the picture already is what the edits before it made.</param>
public sealed record KeptEdits(int From, int Marks, int Hidden, bool Cut, bool CloseUp, bool Click)
{
    public int Count => Marks + Hidden + (Cut ? 1 : 0) + (CloseUp ? 1 : 0) + (Click ? 1 : 0);

    /// <summary>In words: "the place of the click, 2 marks and a hidden area".</summary>
    public string Says
    {
        get
        {
            var parts = new List<string>();
            if (Click) parts.Add(T("the place of the click"));
            if (Marks > 0) parts.Add(Marks == 1 ? T("a mark") : T($"{Marks} marks"));
            if (Hidden > 0) parts.Add(Hidden == 1 ? T("a hidden area") : T($"{Hidden} hidden areas"));
            if (Cut) parts.Add(T("the crop"));
            if (CloseUp) parts.Add(T("the close-up"));
            return parts.Count < 2 ? string.Concat(parts) : T($"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}");
        }
    }
}
