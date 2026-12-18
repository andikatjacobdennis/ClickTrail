namespace ClickTrail.Core.Model;

/// <summary>A point in physical virtual-desktop pixels (may be negative on multi-monitor layouts).</summary>
public readonly record struct PixelPoint(int X, int Y)
{
    public override string ToString() => $"{X},{Y}";
}

/// <summary>A point the pointer passed while a button was held: physical virtual-desktop pixels, milliseconds after the press.</summary>
public readonly record struct PathPoint(int X, int Y, int Ms);

/// <summary>A rectangle in physical virtual-desktop pixels. Never mix with WPF device-independent units.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(PixelPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        int x1 = Math.Max(X, other.X), y1 = Math.Max(Y, other.Y);
        int x2 = Math.Min(Right, other.Right), y2 = Math.Min(Bottom, other.Bottom);
        return x2 > x1 && y2 > y1 ? new PixelRect(x1, y1, x2 - x1, y2 - y1) : default;
    }

    public PixelRect Union(PixelRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        int x1 = Math.Min(X, other.X), y1 = Math.Min(Y, other.Y);
        int x2 = Math.Max(Right, other.Right), y2 = Math.Max(Bottom, other.Bottom);
        return new PixelRect(x1, y1, x2 - x1, y2 - y1);
    }

    /// <summary>Translates this rectangle into the coordinate space of an image whose origin is <paramref name="origin"/>.</summary>
    public PixelRect RelativeTo(PixelRect origin) => new(X - origin.X, Y - origin.Y, Width, Height);

    public static PixelRect FromCorners(PixelPoint a, PixelPoint b)
    {
        int x1 = Math.Min(a.X, b.X), y1 = Math.Min(a.Y, b.Y);
        return new PixelRect(x1, y1, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}
