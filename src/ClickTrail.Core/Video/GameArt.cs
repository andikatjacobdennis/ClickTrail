namespace ClickTrail.Core.Video;

/// <summary>A small picture made of pixels, each 0xAARRGGBB (0 is clear): sprite sheets, tile sets and background layers.</summary>
public sealed class PixelArt
{
    public PixelArt(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new uint[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public uint[] Pixels { get; }

    public uint this[int x, int y]
    {
        get => x >= 0 && y >= 0 && x < Width && y < Height ? Pixels[y * Width + x] : 0;
        set { if (x >= 0 && y >= 0 && x < Width && y < Height) Pixels[y * Width + x] = value; }
    }

    public void Fill(int x, int y, int w, int h, uint c)
    {
        for (int j = y; j < y + h; j++)
            for (int i = x; i < x + w; i++) this[i, j] = c;
    }

    /// <summary>Fills the pixels whose middles are inside the ellipse, within the box (ox, oy, w, h).</summary>
    public void Ellipse(int ox, int oy, int w, int h, double cx, double cy, double rx, double ry, uint c, Func<int, int, bool>? where = null)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double dx = (x + 0.5 - cx) / rx, dy = (y + 0.5 - cy) / ry;
                if (dx * dx + dy * dy <= 1 && (where?.Invoke(x, y) ?? true)) this[ox + x, oy + y] = c;
            }
    }

    /// <summary>Fills the pixels whose middles are inside the polygon (corners in order, in the picture's pixels).</summary>
    public void Polygon(uint c, params (double X, double Y)[] corners)
    {
        int x0 = (int)Math.Floor(corners.Min(p => p.X)), x1 = (int)Math.Ceiling(corners.Max(p => p.X));
        int y0 = (int)Math.Floor(corners.Min(p => p.Y)), y1 = (int)Math.Ceiling(corners.Max(p => p.Y));
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                bool inside = false;
                for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i++)
                {
                    var (ax, ay) = corners[i];
                    var (bx, by) = corners[j];
                    if ((ay > py) != (by > py) && px < (bx - ax) * (py - ay) / (by - ay) + ax) inside = !inside;
                }
                if (inside) this[x, y] = c;
            }
    }

    /// <summary>Rings everything drawn in the box (ox, oy, w, h) with a one-pixel line, on the clear pixels next to it.</summary>
    public void Outline(int ox, int oy, int w, int h, uint c)
    {
        var ring = new List<(int, int)>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (this[ox + x, oy + y] != 0) continue;
                bool next = (x > 0 && this[ox + x - 1, oy + y] != 0) || (x < w - 1 && this[ox + x + 1, oy + y] != 0)
                         || (y > 0 && this[ox + x, oy + y - 1] != 0) || (y < h - 1 && this[ox + x, oy + y + 1] != 0);
                if (next) ring.Add((ox + x, oy + y));
            }
        foreach (var (x, y) in ring) this[x, y] = c;
    }

    /// <summary>Draws rows of letters into the box at (ox, oy): each letter a colour from <paramref name="colours"/>, others clear.</summary>
    public void Rows(int ox, int oy, IReadOnlyList<string> rows, IReadOnlyDictionary<char, uint> colours)
    {
        for (int y = 0; y < rows.Count; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (colours.TryGetValue(rows[y][x], out var c)) this[ox + x, oy + y] = c;
    }

    /// <summary>Whether any pixel in the box is not clear.</summary>
    public bool AnyIn(int ox, int oy, int w, int h)
    {
        for (int y = oy; y < oy + h; y++)
            for (int x = ox; x < ox + w; x++)
                if (this[x, y] >> 24 != 0) return true;
        return false;
    }
}

/// <summary>
/// ClickTrail's own sample art, drawn here by code so it needs no files and has no licence to follow: a round runner,
/// a jelly blob, a spinning gem and a heart; a tile set (ground, earth, stone, brick, planks, a bush, a flower and a
/// crate); and background layers (hills, mountains and clouds). Written as "sample:runner" and so on.
/// </summary>
public static partial class GameSamples
{
    public const int Size = 16;
    public static readonly string[] Sheets = { "runner", "blob", "gem", "heart", "walker", "house" };
    public static readonly string[] Layers = { "hills", "mountains", "clouds" };
    /// <summary>Tiles of the sample set that sprites pass through (the bush and the flower).</summary>
    public static readonly int[] Passed = { 6, 7 };
    /// <summary>The number of tiles in the sample set.</summary>
    public const int TileCount = 8;

    /// <param name="Foot">Seen from above: how many pixels above the bottom of a frame it stands.</param>
    public sealed record Sheet(PixelArt Art, int FrameWidth, int FrameHeight, IReadOnlyDictionary<string, SpriteMove> Moves, int Foot = 4);

    private static readonly Dictionary<string, object?> Made = new();
    private static readonly object Gate = new();

    /// <summary>The sample's name when <paramref name="value"/> is "sample:name" (or "sample" for the tile set), else null.</summary>
    public static string? NameOf(string? value)
    {
        if (value is null) return null;
        var v = value.Trim();
        if (v.Equals("sample", StringComparison.OrdinalIgnoreCase)) return "tiles";
        return v.StartsWith("sample:", StringComparison.OrdinalIgnoreCase) ? v[7..].Trim().ToLowerInvariant() : null;
    }

    private static T Once<T>(string key, Func<T> make) where T : class
    {
        lock (Gate)
        {
            if (Made.TryGetValue(key, out var o)) return (T)o!;
            var made = make();
            Made[key] = made;
            return made;
        }
    }

    /// <summary>A sample sprite sheet by name ("runner", "blob", "gem", "heart"), or null.</summary>
    public static Sheet? SheetNamed(string name) => name switch
    {
        "runner" => Once("runner", Runner),
        "blob" => Once("blob", Blob),
        "gem" => Once("gem", Gem),
        "heart" => Once("heart", Heart),
        "walker" => Once("walker", Walker),
        "house" => Once("house", House),
        _ => null,
    };

    /// <summary>The sample tile set: <see cref="TileCount"/> tiles of 16 by 16 in a row, numbered from 1.</summary>
    public static PixelArt Tiles() => Once("tiles", MakeTiles);

    /// <summary>A sample background layer by name ("hills", "mountains", "clouds"), or null.</summary>
    public static PixelArt? Layer(string name) => name switch
    {
        "hills" => Once("hills", Hills),
        "mountains" => Once("mountains", Mountains),
        "clouds" => Once("clouds", Clouds),
        _ => null,
    };

    /// <summary>Any sample picture by the name written in a composition ("sample:runner", "sample", "sample:hills"), or null.</summary>
    public static PixelArt? Art(string? value) => NameOf(value) switch
    {
        null => null,
        "tiles" => Tiles(),
        "ground" => Ground(),
        var n => SheetNamed(n)?.Art ?? Layer(n),
    };

    /// <summary>How high a sample layer's top sits, in rows from the top of the map, when it is not given (null: its bottom on the map's bottom).</summary>
    public static double? LayerTop(string name) => name == "clouds" ? 0.5 : null;

    private static uint C(string hex) => 0xFF000000 | Convert.ToUInt32(hex.TrimStart('#'), 16);

    // ---- The runner: a round body on two feet, eyes to the right. ----

    private sealed record Pose(double Rx = 5.6, double Ry = 5, int Bob = 0, int Lean = 0, int Lx = 0, int Ly = 0, int Rx2 = 0, int Ry2 = 0,
        string Eyes = "open", bool Sparkle = false);

    private static Sheet Runner()
    {
        var rows = new[]
        {
            new[] { new Pose(), new Pose(Eyes: "shut") },                                                        // stand
            new[] { new Pose(Lx: -1, Rx2: 1), new Pose(Bob: -1, Ly: -1), new Pose(Lx: 1, Rx2: -1), new Pose(Bob: -1, Ry2: -1) },   // walk
            new[] { new Pose(Lean: 1, Lx: -2, Rx2: 2, Ry2: -1), new Pose(Lean: 1, Bob: -1, Lx: -1, Ly: -1, Rx2: 1),
                    new Pose(Lean: 1, Lx: 2, Ly: -1, Rx2: -2), new Pose(Lean: 1, Bob: -1, Lx: 1, Rx2: -1, Ry2: -1) },        // run
            new[] { new Pose(Rx: 5, Ry: 5.6, Bob: -1, Lx: 1, Ly: -2, Rx2: -1, Ry2: -2), new Pose(Rx: 5.9, Ry: 4.8, Lx: -2, Rx2: 2, Eyes: "wide") }, // jump, fall
            new[] { new Pose(Rx: 6.3, Ry: 4.4, Bob: 1, Eyes: "happy"), new Pose(Rx: 5, Ry: 5.8, Bob: -2, Ly: -2, Ry2: -2, Eyes: "happy", Sparkle: true) }, // celebrate
            new[] { new Pose(Lx: -1, Rx2: 1, Eyes: "hurt") },                                                     // hurt
            new[] { new Pose(Ly: -2, Eyes: "up"), new Pose(Ry2: -2, Eyes: "up") },                               // climb
        };
        var art = new PixelArt(4 * Size, rows.Length * Size);
        for (int r = 0; r < rows.Length; r++)
            for (int k = 0; k < rows[r].Length; k++) DrawRunner(art, k * Size, r * Size, rows[r][k]);
        var moves = new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["stand"] = new() { Row = 0, Frames = new() { 0, 1 }, Fps = 4, Holds = new() { 12, 1 } },
            ["walk"] = new() { Row = 1, Count = 4, Fps = 8 },
            ["run"] = new() { Row = 2, Count = 4, Fps = 12 },
            ["jump"] = new() { Row = 3, Frames = new() { 0 }, Loop = false },
            ["fall"] = new() { Row = 3, Frames = new() { 1 }, Loop = false },
            ["celebrate"] = new() { Row = 4, Count = 2, Fps = 5 },
            ["hurt"] = new() { Row = 5, Count = 1, Loop = false },
            ["climb"] = new() { Row = 6, Count = 2, Fps = 6 },
        };
        return new Sheet(art, Size, Size, moves);
    }

    private static void DrawRunner(PixelArt a, int ox, int oy, Pose p)
    {
        uint ink = C("1B2433"), body = C("2EC4B6"), shade = C("1F9A8F"), light = C("A7F3EA"), feet = C("FF9F1C"),
             white = C("FFFFFF"), cheek = C("FF7A9A"), spark = C("FFE66D");
        double cx = 7.5 + p.Lean, cy = 7 + p.Bob;
        // Feet first, so the body sits over their tops.
        // Two small shoes, a toe longer at the front.
        foreach (var (fx, fy) in new[] { (4 + p.Lx, 13 + p.Ly), (9 + p.Rx2, 13 + p.Ry2) })
        {
            a.Fill(ox + fx, oy + fy, 3, 2, feet);
            a[ox + fx + 3, oy + fy + 1] = feet;
        }
        a.Ellipse(ox, oy, Size, Size, cx, cy, p.Rx, p.Ry, body);
        a.Ellipse(ox, oy, Size, Size, cx, cy, p.Rx, p.Ry, shade, (x, y) => y + 0.5 - cy > p.Ry * 0.45);
        a.Ellipse(ox, oy, Size, Size, cx - 2.2, cy - 2.4, 1.6, 1.1, light);
        int ex = (int)Math.Round(cx), ey = (int)Math.Round(cy);
        switch (p.Eyes)
        {
            case "shut":
                a.Fill(ox + ex, oy + ey - 1, 2, 1, ink);
                a.Fill(ox + ex + 3, oy + ey - 1, 2, 1, ink);
                break;
            case "happy":
                foreach (int e in new[] { ex - 1, ex + 2 })
                {
                    a[ox + e, oy + ey - 2] = ink; a[ox + e + 1, oy + ey - 3] = ink; a[ox + e + 2, oy + ey - 2] = ink;
                }
                break;
            case "hurt":
                foreach (int e in new[] { ex - 1, ex + 2 })
                {
                    a[ox + e, oy + ey - 3] = ink; a[ox + e + 2, oy + ey - 3] = ink; a[ox + e + 1, oy + ey - 2] = ink;
                    a[ox + e, oy + ey - 1] = ink; a[ox + e + 2, oy + ey - 1] = ink;
                }
                break;
            default:
                bool wide = p.Eyes == "wide", up = p.Eyes == "up";
                foreach (int e in new[] { ex, ex + 3 })
                {
                    a.Fill(ox + e, oy + ey - 3 - (wide ? 1 : 0), 2, wide ? 4 : 3, white);
                    a.Fill(ox + e + 1, oy + ey - (up ? 3 : 2), 1, 2, ink);
                }
                break;
        }
        a[ox + ex - 1, oy + ey + 1] = cheek;
        a.Outline(ox, oy, Size, Size, ink);
        if (p.Sparkle)
            foreach (var (x, y) in new[] { (1, 1), (2, 0), (2, 2), (3, 1), (13, 2), (14, 1), (14, 3), (15, 2) })
                a[ox + x, oy + y] = spark;
    }

    // ---- The blob: a jelly dome that wobbles. ----

    private static Sheet Blob()
    {
        var art = new PixelArt(3 * Size, Size);
        (double Rx, double Ry)[] shapes = { (6.5, 6), (7.2, 5.2), (6, 6.8) };
        uint ink = C("2A1A40"), body = C("9B5DE5"), shade = C("7B3FC4"), light = C("D4B8FF"), white = C("FFFFFF");
        for (int k = 0; k < shapes.Length; k++)
        {
            int ox = k * Size;
            var (rx, ry) = shapes[k];
            const double cx = 7.5;
            art.Ellipse(ox, 0, Size, Size, cx, 14.2, rx, ry * 1.35, body, (x, y) => y <= 14);
            art.Ellipse(ox, 0, Size, Size, cx, 14.2, rx, ry * 1.35, shade, (x, y) => y >= 12 && y <= 14);
            art.Ellipse(ox, 0, Size, Size, cx - 2.5, 14.2 - ry * 0.95, 1.5, 1, light);
            int top = (int)Math.Round(14.2 - ry * 0.6);
            foreach (int e in new[] { 8, 11 })
            {
                art.Fill(ox + e, top, 1, 2, white);
                art[ox + e + 1, top] = white;
                art[ox + e + 1, top + 1] = ink;
            }
            art.Outline(ox, 0, Size, Size, ink);
        }
        return new Sheet(art, Size, Size, new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["stand"] = new() { Row = 0, Frames = new() { 0, 1 }, Fps = 3 },
            ["walk"] = new() { Row = 0, Frames = new() { 0, 1, 0, 2 }, Fps = 7 },
            ["hurt"] = new() { Row = 0, Frames = new() { 1 }, Loop = false },
        });
    }

    // ---- The gem: turns round and round. ----

    private static Sheet Gem()
    {
        var art = new PixelArt(4 * Size, Size);
        double[] halves = { 6, 4, 1.5, 4 };
        uint ink = C("3A1024"), body = C("FF5D8F"), light = C("FFC2D4"), shade = C("C9306A");
        for (int k = 0; k < halves.Length; k++)
        {
            int ox = k * Size;
            double w = halves[k];
            for (int y = 1; y < 15; y++)
                for (int x = 0; x < Size; x++)
                {
                    double dx = Math.Abs(x + 0.5 - 8), dy = y + 0.5 - 6;
                    // A cut gem: a flat crown above, a point below.
                    bool inside = dy < 0 ? dx <= w - (-dy) * w / 10 && dy > -4.5 : dx <= w * (1 - dy / 8.5);
                    if (!inside) continue;
                    bool left = x + 0.5 < 8;
                    art[ox + x, y] = dy < 0 ? light : (k == 1 ? left : !left) ? shade : body;
                }
            art[ox + 8 - (int)Math.Ceiling(w / 2), 3] = 0xFFFFFFFF;
            art.Outline(ox, 0, Size, Size, ink);
        }
        return new Sheet(art, Size, Size, new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["spin"] = new() { Row = 0, Count = 4, Fps = 8 },
            ["stand"] = new() { Row = 0, Count = 4, Fps = 8 },
        });
    }

    // ---- The heart: full and empty, for a health bar. ----

    private static Sheet Heart()
    {
        var shape = new[]
        {
            ".XX...XX.",
            "XXXX.XXXX",
            "XXXXXXXXX",
            "XXXXXXXXX",
            ".XXXXXXX.",
            "..XXXXX..",
            "...XXX...",
            "....X....",
        };
        var art = new PixelArt(22, 10);
        uint ink = C("3A0F1A");
        art.Rows(1, 1, shape, new Dictionary<char, uint> { ['X'] = C("FF4D6D") });
        art[3, 2] = 0xFFFFFFFF; art[2, 3] = C("FFB3C1");
        art.Outline(0, 0, 11, 10, ink);
        art.Rows(12, 1, shape, new Dictionary<char, uint> { ['X'] = 0x803A0F1A });
        art.Outline(11, 0, 11, 10, ink);
        return new Sheet(art, 11, 10, new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["full"] = new() { Row = 0, Frames = new() { 0 }, Loop = false },
            ["empty"] = new() { Row = 0, Frames = new() { 1 }, Loop = false },
            ["stand"] = new() { Row = 0, Frames = new() { 0 }, Loop = false },
        });
    }

    // ---- Tiles: 1 grass, 2 earth, 3 stone, 4 brick, 5 planks, 6 bush, 7 flower, 8 crate. ----

    private static PixelArt MakeTiles()
    {
        var art = new PixelArt(TileCount * Size, Size);
        var random = new Random(7);
        uint earth = C("A0623A"), dark = C("7D4A2A"), pebble = C("C08050");
        void Earth(int ox, int from)
        {
            art.Fill(ox, from, Size, Size - from, earth);
            for (int k = 0; k < 9; k++) art[ox + random.Next(Size), from + random.Next(Size - from)] = dark;
            for (int k = 0; k < 4; k++) art[ox + random.Next(Size), from + random.Next(Size - from)] = pebble;
        }
        // 1: grass over earth, its lower edge uneven.
        Earth(0, 0);
        uint grass = C("5BBF4A"), tip = C("8EE06A"), deep = C("3E9A36");
        for (int x = 0; x < Size; x++)
        {
            int depth = 4 + (x % 5 == 1 ? 1 : 0) + (x % 7 == 3 ? 1 : 0);
            art.Fill(x, 0, 1, depth, grass);
            art[x, depth - 1] = deep;
            art[x, 0] = tip;
        }
        // 2: earth.
        Earth(Size, 0);
        // 3: stone, with a bevel and a crack.
        int s = 2 * Size;
        art.Fill(s, 0, Size, Size, C("8A94A6"));
        art.Fill(s, 0, Size, 1, C("B8C0CE")); art.Fill(s, 0, 1, Size, C("B8C0CE"));
        art.Fill(s, Size - 1, Size, 1, C("5E6678")); art.Fill(s + Size - 1, 0, 1, Size, C("5E6678"));
        foreach (var (x, y) in new[] { (5, 4), (6, 5), (6, 6), (7, 7), (9, 10), (10, 11) }) art[s + x, y] = C("6B7385");
        // 4: brick, the joints of each course set half a brick apart.
        int b = 3 * Size;
        art.Fill(b, 0, Size, Size, C("C8643C"));
        uint mortar = C("6B3A2A"), top = C("E08A5A");
        for (int course = 0; course < 4; course++)
        {
            int y = course * 4;
            art.Fill(b, y + 3, Size, 1, mortar);
            art.Fill(b, y, Size, 1, top);
            int joint = course % 2 == 0 ? 7 : 15;
            art.Fill(b + joint, y, 1, 3, mortar);
        }
        // 5: planks.
        int p = 4 * Size;
        art.Fill(p, 0, Size, Size, C("C9935A"));
        foreach (int y in new[] { 0, 8 }) art.Fill(p, y, Size, 1, C("E0B07A"));
        foreach (int y in new[] { 7, 15 }) art.Fill(p, y, Size, 1, C("7A5230"));
        foreach (var (x, y) in new[] { (3, 3), (4, 3), (5, 4), (9, 11), (10, 11), (11, 12), (12, 5), (13, 5) }) art[p + x, y] = C("A8743F");
        foreach (var (x, y) in new[] { (1, 2), (14, 2), (1, 10), (14, 10) }) art[p + x, y] = C("4A3420");
        // 6: a bush, to pass through.
        int u = 5 * Size;
        uint leaf = C("4CAF50"), leafLight = C("81D67E"), leafInk = C("1F5A2A");
        art.Ellipse(u, 0, Size, Size, 4.5, 12, 4, 4, leaf);
        art.Ellipse(u, 0, Size, Size, 11, 11.5, 4.5, 4.5, leaf);
        art.Ellipse(u, 0, Size, Size, 7.5, 9, 4, 4, leaf);
        art.Fill(u, 15, Size, 1, 0);
        art.Ellipse(u, 0, Size, Size, 6, 7.5, 1.5, 1, leafLight);
        art.Ellipse(u, 0, Size, Size, 11, 9.5, 1.3, 0.9, leafLight);
        art.Outline(u, 0, Size, Size - 1, leafInk);
        // 7: a flower.
        int f = 6 * Size;
        art.Fill(f + 7, 8, 1, 8, C("3E9A36"));
        art[f + 8, 11] = C("3E9A36"); art[f + 9, 10] = C("3E9A36");
        foreach (var (x, y) in new[] { (7, 3), (5, 5), (9, 5), (7, 7) }) art.Ellipse(f, 0, Size, Size, x + 0.5, y + 0.5, 1.6, 1.6, C("FFD6E0"));
        art[f + 7, 5] = C("FFD166"); art[f + 8, 5] = C("FFD166"); art[f + 7, 6] = C("FFD166"); art[f + 8, 6] = C("FFD166");
        art.Outline(f, 0, Size, 8, C("7A3048"));
        // 8: a crate.
        int k8 = 7 * Size;
        uint wood = C("D09A5B"), edge = C("6E4422"), brace = C("A8743F");
        art.Fill(k8, 0, Size, Size, wood);
        art.Fill(k8, 0, Size, 2, edge); art.Fill(k8, Size - 2, Size, 2, edge);
        art.Fill(k8, 0, 2, Size, edge); art.Fill(k8 + Size - 2, 0, 2, Size, edge);
        for (int i = 2; i < Size - 2; i++) { art[k8 + i, i] = brace; art[k8 + i, Size - 1 - i] = brace; art[k8 + i, Math.Min(Size - 3, i + 1)] = brace; }
        return art;
    }

    // ---- Background layers. ----

    private static PixelArt Hills()
    {
        var art = new PixelArt(160, 56);
        uint back = C("A8DCA0"), front = C("86C97A"), ink = C("6FB565");
        for (int x = 0; x < art.Width; x++)
        {
            double a = 2 * Math.PI * x / art.Width;
            int far = (int)Math.Round(18 + 9 * Math.Sin(a * 2 + 0.6) + 4 * Math.Sin(a * 5));
            int near = (int)Math.Round(32 + 8 * Math.Sin(a * 3 + 2.1) + 3 * Math.Sin(a * 7 + 1));
            art.Fill(x, far, 1, art.Height - far, back);
            art.Fill(x, near, 1, art.Height - near, front);
            art[x, near] = ink;
        }
        return art;
    }

    private static PixelArt Mountains()
    {
        var art = new PixelArt(192, 80);
        uint rock = C("9DB4D6"), shade = C("8199BF"), snow = C("F1F5FB");
        (double X, double H)[] peaks = { (30, 70), (88, 56), (140, 74), (182, 48) };
        for (int x = 0; x < art.Width; x++)
        {
            double top = art.Height;
            double peakX = 0;
            foreach (var (px, h) in peaks)
                foreach (double shift in new[] { -art.Width, 0.0, art.Width })
                {
                    double y = art.Height - h + Math.Abs(x - px - shift) * 1.15;
                    if (y < top) { top = y; peakX = px + shift; }
                }
            int t = (int)Math.Round(top);
            for (int y = Math.Max(0, t); y < art.Height; y++)
                art[x, y] = y < t + 6 && y < art.Height - 30 ? snow : x > peakX ? shade : rock;
        }
        return art;
    }

    private static PixelArt Clouds()
    {
        var art = new PixelArt(224, 40);
        uint white = 0xFFFFFFFF, under = C("DCEBF7");
        foreach (var (cx, cy, w) in new[] { (30.0, 22.0, 1.0), (118.0, 14.0, 1.3), (190.0, 26.0, 0.8) })
        {
            foreach (var (dx, dy, r) in new[] { (-10.0, 3.0, 7.0), (0.0, -2.0, 9.0), (11.0, 2.0, 7.5), (20.0, 5.0, 5.0) })
                art.Ellipse(0, 0, art.Width, art.Height, cx + dx * w, cy + dy * w, r * w, r * w * 0.8, white);
            art.Fill((int)(cx - 16 * w), (int)(cy + 5 * w), (int)(40 * w), 2, under);
        }
        // Only the shading under the clouds: none hanging in clear sky.
        for (int y = 0; y < art.Height; y++)
            for (int x = 0; x < art.Width; x++)
                if (art[x, y] == under && art[x, y - 1] == 0) art[x, y] = 0;
        return art;
    }
}
