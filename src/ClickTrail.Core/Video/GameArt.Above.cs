namespace ClickTrail.Core.Video;

/// <summary>
/// Sample art for maps seen from above at an angle: a villager that walks in eight directions, a house that rises,
/// and ground tiles drawn as diamonds (grass, path, water, sand, a field, a tree, a rock and flowers).
/// </summary>
public static partial class GameSamples
{
    /// <summary>The ground tiles units cannot cross: water, the tree and the rock.</summary>
    public static readonly int[] Blocked = { 3, 6, 7 };

    /// <summary>The order of the eight directions on a sheet, as seen on the screen: east first, then clockwise.</summary>
    public static readonly string[] Directions = { "east", "south-east", "south", "south-west", "west", "north-west", "north", "north-east" };

    /// <summary>The sample ground tiles: diamonds 32 across in pictures 32 by 32, numbered from 1.</summary>
    public static PixelArt Ground() => Once("ground", MakeGround);

    /// <summary>Copies the drawn pixels of <paramref name="from"/> onto <paramref name="to"/> at (ox, oy).</summary>
    private static void Stamp(PixelArt to, PixelArt from, int ox, int oy)
    {
        for (int y = 0; y < from.Height; y++)
            for (int x = 0; x < from.Width; x++)
                if (from[x, y] != 0) to[ox + x, oy + y] = from[x, y];
    }

    // ---- The villager: a round body in a cap, eight directions, standing and walking. ----

    private static Sheet Walker()
    {
        const int w = 16, h = 24;
        var art = new PixelArt(4 * w, 16 * h);
        for (int dir = 0; dir < 8; dir++)
        {
            DrawWalker(art, 0, dir * h, dir, -1);
            for (int phase = 0; phase < 4; phase++) DrawWalker(art, phase * w, (8 + dir) * h, dir, phase);
        }
        return new Sheet(art, w, h, new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["stand"] = new() { Row = 0, Frames = new() { 0 }, Loop = false },
            ["walk"] = new() { Row = 8, Count = 4, Fps = 8 },
        }, Foot: 2);
    }

    private static void DrawWalker(PixelArt a, int ox, int oy, int dir, int phase)
    {
        uint ink = C("2B1B12"), body = C("F4A261"), shade = C("D9823B"), light = C("FFD3A8"), cap = C("2A9D8F"), brim = C("21867A"), feet = C("5C3A21");
        double angle = dir * Math.PI / 4, cos = Math.Cos(angle), sin = Math.Sin(angle);
        int step = phase switch { 1 => 1, 3 => -1, _ => 0 }, bob = phase is 1 or 3 ? -1 : 0;
        var piece = new PixelArt(16, 24);
        // The feet move along the way it walks, one forward as the other goes back.
        int fx = (int)Math.Round(cos * step * 1.5), fy = (int)Math.Round(sin * step * 0.75);
        piece.Fill(5 + fx, 21 + fy, 2, 2, feet);
        piece.Fill(9 - fx, 21 - fy, 2, 2, feet);
        double cy = 15 + bob;
        piece.Ellipse(0, 0, 16, 24, 8, cy, 5.3, 6.2, body);
        piece.Ellipse(0, 0, 16, 24, 8, cy, 5.3, 6.2, shade, (x, y) => y + 0.5 - cy > 2.5);
        piece.Ellipse(0, 0, 16, 24, 5.8, cy - 2.5, 1.4, 1.1, light);
        bool away = sin < -0.3;
        if (!away)
        {
            double ex = 8 + cos * 2.4;
            foreach (int x in new[] { (int)Math.Floor(ex - 1.5), (int)Math.Floor(ex + 1.5) })
                if (x is > 2 and < 14) piece.Fill(x, (int)cy - 2, 1, 2, ink);
        }
        else piece.Fill(6, (int)cy - 4, 5, 1, shade);
        piece.Ellipse(0, 0, 16, 24, 8, cy - 5.5, 4.8, 2.6, cap);
        if (!away) piece.Ellipse(0, 0, 16, 24, 8 + cos * 3.5, cy - 4.6 + sin * 1.2, 2.6, 1.1, brim);
        piece.Outline(0, 0, 16, 24, ink);
        Stamp(a, piece, ox, oy);
    }

    // ---- A house: two walls, a door and a window, under a roof. ----

    private static Sheet House()
    {
        var art = new PixelArt(32, 40);
        uint ink = C("2B1B12");
        // The walls stand on a diamond whose middle is the house's foot (16, 32).
        art.Polygon(C("E9D8B4"), (2, 32), (16, 39), (16, 25), (2, 18));
        art.Polygon(C("F7EBD0"), (16, 39), (30, 32), (30, 18), (16, 25));
        art.Polygon(C("8FD3FF"), (5, 28), (10, 30.5), (10, 26.5), (5, 24));
        art.Polygon(C("8B5A2B"), (20, 36.5), (25, 34), (25, 27), (20, 29.5));
        // The roof, wider than the walls.
        art.Polygon(C("C8553D"), (0, 19), (16, 27), (16, 6));
        art.Polygon(C("E07A5F"), (16, 27), (32, 19), (16, 6));
        art.Outline(0, 0, 32, 40, ink);
        return new Sheet(art, 32, 40, new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase)
        {
            ["stand"] = new() { Row = 0, Frames = new() { 0 }, Loop = false },
        }, Foot: 8);
    }

    // ---- Ground tiles: 1 grass, 2 path, 3 water, 4 sand, 5 field, 6 tree, 7 rock, 8 flowers. ----

    private static PixelArt MakeGround()
    {
        const int cell = 32;
        var art = new PixelArt(8 * cell, cell);
        var random = new Random(11);
        uint earth = C("8B5A2B"), earthDark = C("6E4521");
        static bool OnTop(int x, int y) => Math.Abs(x + 0.5 - 16) / 16 + Math.Abs(y + 0.5 - 20) / 8 <= 0.8;
        void Diamond(int ox, uint top, uint left, uint right)
        {
            art.Polygon(left, (ox, 20), (ox + 16, 28), (ox + 16, 32), (ox, 24));
            art.Polygon(right, (ox + 16, 28), (ox + 32, 20), (ox + 32, 24), (ox + 16, 32));
            art.Polygon(top, (ox, 20), (ox + 16, 12), (ox + 32, 20), (ox + 16, 28));
        }
        void Dots(int ox, uint c, int n)
        {
            for (int k = 0; k < n; k++)
            {
                int x = random.Next(cell), y = 12 + random.Next(16);
                if (OnTop(x, y)) art[ox + x, y] = c;
            }
        }
        void Grass(int ox)
        {
            Diamond(ox, C("6CC24A"), earth, earthDark);
            Dots(ox, C("58A83C"), 26);
            Dots(ox, C("8EDB6A"), 14);
        }
        Grass(0);
        // 2: a path of flat stones.
        Diamond(cell, C("C9C2B0"), earth, earthDark);
        foreach (var (x, y) in new[] { (9.0, 18.0), (18.5, 15.5), (22.5, 20.5), (13.5, 23.0) })
        {
            art.Ellipse(cell, 0, cell, cell, x, y, 4.2, 2.3, C("B0A897"), (px, py) => OnTop(px, py));
            art.Ellipse(cell, 0, cell, cell, x - 0.6, y - 0.5, 3, 1.4, C("D8D2C2"), (px, py) => OnTop(px, py));
        }
        // 3: water, with ripples.
        Diamond(2 * cell, C("3FA9F5"), C("2B7BB8"), C("23689E"));
        foreach (var (x, y) in new[] { (8, 19), (17, 16), (20, 22), (12, 23) }) art.Fill(2 * cell + x, y, 3, 1, C("8FD3FF"));
        // 4: sand.
        Diamond(3 * cell, C("EED9A0"), C("C9A86A"), C("B08F52"));
        Dots(3 * cell, C("D9C07F"), 22);
        // 5: a field in rows.
        Diamond(4 * cell, C("9C6B3A"), earth, earthDark);
        for (int y = 12; y < 28; y++)
            for (int x = 0; x < cell; x++)
                if (OnTop(x, y) && (x - 2 * y) % 6 == 0) art[4 * cell + x, y] = C("6CC24A");
        // 6: a tree.
        Grass(5 * cell);
        var tree = new PixelArt(cell, cell);
        tree.Fill(15, 13, 3, 9, C("7A4A24"));
        tree.Ellipse(0, 0, cell, cell, 16.5, 8.5, 8, 7.5, C("3E9A36"));
        tree.Ellipse(0, 0, cell, cell, 13.5, 5.5, 3, 2.4, C("5DBB4A"));
        tree.Outline(0, 0, cell, cell, C("1F4D1A"));
        Stamp(art, tree, 5 * cell, 0);
        // 7: a rock.
        Grass(6 * cell);
        var rock = new PixelArt(cell, cell);
        rock.Ellipse(0, 0, cell, cell, 16, 18, 8, 6, C("9AA3B0"));
        rock.Ellipse(0, 0, cell, cell, 16, 18, 8, 6, C("7A8392"), (x, y) => y > 19);
        rock.Ellipse(0, 0, cell, cell, 13, 15.5, 2.5, 1.4, C("C4CBD6"));
        rock.Outline(0, 0, cell, cell, C("3A404A"));
        Stamp(art, rock, 6 * cell, 0);
        // 8: flowers in the grass.
        Grass(7 * cell);
        foreach (var (x, y, c) in new[] { (9, 18, "E63946"), (14, 22, "FFD166"), (20, 17, "FFFFFF"), (23, 21, "E63946"), (16, 15, "FFD166") })
        {
            art[7 * cell + x, y] = C(c);
            art[7 * cell + x + 1, y] = C(c);
            art[7 * cell + x, y + 1] = C("3E9A36");
        }
        return art;
    }
}
