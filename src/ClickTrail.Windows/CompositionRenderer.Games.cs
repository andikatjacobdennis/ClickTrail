using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Game scenes: a level of tiles seen side-on, scrolling as the view follows a sprite, with background layers that
/// move more slowly the further back they are; sprites cut from their sheets, drawn facing the way they go; and a
/// score and hearts on top. Pixel art is grown by whole steps with no blur and placed on whole pixels of the art, so it
/// stays sharp.
/// </summary>
public sealed partial class CompositionRenderer
{
    private readonly Dictionary<string, PixelArt?> _pixelArt = new();
    private readonly Dictionary<(string Source, int X, int Y, int W, int H, int Scale, bool Flip, int Wide), BitmapSource?> _pixelPieces = new();

    /// <summary>A sample's art, or a picture file read as pixels (once); null when it cannot be read.</summary>
    private PixelArt? ArtOf(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        if (_pixelArt.TryGetValue(source, out var known)) return known;
        var art = GameSamples.Art(source) ?? LoadPixelArt(source);
        _pixelArt[source] = art;
        return art;
    }

    private static PixelArt? LoadPixelArt(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.UriSource = new Uri(Path.GetFullPath(path));
            b.EndInit();
            b.Freeze();
            // Sprite sheets and tile sets are small; a huge picture is not one.
            if ((long)b.PixelWidth * b.PixelHeight > 16_000_000) return null;
            var bgra = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            var art = new PixelArt(bgra.PixelWidth, bgra.PixelHeight);
            bgra.CopyPixels(art.Pixels, art.Width * 4, 0);
            return art;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>
    /// A piece of a picture (a frame, a tile, a layer) grown <paramref name="scale"/> times by whole pixels, turned to face
    /// left when <paramref name="flip"/>, and squeezed to <paramref name="wide"/> pixels across when that is given.
    /// </summary>
    private BitmapSource? Piece(string source, int x, int y, int w, int h, int scale, bool flip, int wide = 0)
    {
        var key = (source, x, y, w, h, scale, flip, wide);
        if (_pixelPieces.TryGetValue(key, out var made)) return made;
        BitmapSource? bmp = null;
        if (ArtOf(source) is { } art && w > 0 && h > 0 && scale > 0)
        {
            int across = wide > 0 ? wide : w, width = across * scale, height = h * scale;
            var pixels = new uint[width * height];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < across; i++)
                {
                    int from = wide > 0 ? (int)((i + 0.5) * w / across) : i;
                    uint c = art[x + (flip ? w - 1 - from : from), y + j];
                    if (c >> 24 == 0) continue;
                    for (int dy = 0; dy < scale; dy++)
                        Array.Fill(pixels, c, (j * scale + dy) * width + i * scale, scale);
                }
            bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            bmp.Freeze();
        }
        if (_pixelPieces.Count > 4000) _pixelPieces.Clear();
        _pixelPieces[key] = bmp;
        return bmp;
    }

    /// <summary>How many pixels of the video each pixel of the art takes: as big as fits the map's height, a whole number.</summary>
    private int PixelScale(GamePlan plan) => plan.Game.Pixel ?? Math.Max(1, (int)Math.Floor(_height / (double)(plan.Rows * plan.Tile)));

    private void DrawGame(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Game is not { } game || _timeline.Lesson(index)?.Game is not { } plan) return;
        double t = _poster ? Math.Max(local, plan.Last) : local;
        var spot = game.View == GameView.Above ? DrawLand(dc, plan, t) : DrawLevel(dc, plan, t);

        // Points rising from each pickup taken.
        foreach (var (at, which, points) in plan.Taken)
        {
            double k = (t - at) / 0.8;
            if (k < 0 || k >= 1 || _poster) continue;
            var pose = plan.Pose(which, at);
            var words = Text("+" + points, 26 * U, Brushes.White, Bold, 400 * U, 1);
            var p = spot(pose.X, pose.Y, plan.Bodies[which].FrameHeight / (double)plan.Tile + 0.3 + 0.9 * k);
            dc.PushOpacity(Math.Min(1, (1 - k) * 2.5));
            HudText(dc, words, new Point(p.X - words.Width / 2, p.Y - words.Height));
            dc.Pop();
        }

        // The score and the hearts. The score goes under the chapter's name when that shows at the top left, and beside a presenter there; the hearts go under a presenter at the top right.
        double margin = 30 * U;
        bool signpost = C.Canvas.ShowsSign && !OpeningOrClosing(index) && _timeline.ChapterAt(_timeline.Starts[index] + local) is not null;
        double scoreTop = signpost ? TopMargin(90 * U) : margin;
        if (game.Score)
        {
            var score = Text("Score " + plan.ScoreAt(t), 34 * U, Brushes.White, Bold, 800 * U, 1);
            HudText(dc, score, new Point(margin + 12 * U, scoreTop) + BesidePresenter(index, new Rect(margin, scoreTop, score.Width + 24 * U, 1)));
        }
        if (game.Health is int most && GameSamples.SheetNamed("heart") is { } heart)
        {
            int scale = Math.Max(3, (int)Math.Round(4 * U)), left = plan.HeartsAt(t);
            double y = TopRightFrom(index, _width - margin - most * (heart.FrameWidth + 2) * scale, margin);
            double lostAt = plan.Hearts.LastOrDefault(h => h.At <= t).At;
            for (int i = 0; i < most; i++)
            {
                bool full = i < left || i == left && t - lostAt < 0.6 && plan.Hearts.Count > 0 && (int)Math.Floor((t - lostAt) * 10) % 2 == 0;
                if (Piece("sample:heart", (full ? 0 : 1) * heart.FrameWidth, 0, heart.FrameWidth, heart.FrameHeight, scale, false) is not { } bmp) continue;
                double x = _width - margin - (most - i) * (heart.FrameWidth + 2) * scale;
                dc.DrawImage(bmp, new Rect(x, y, heart.FrameWidth * scale, heart.FrameHeight * scale));
            }
        }

        // The scene's title over the game for its first moments.
        if (s.Title is { Length: > 0 } title && !_poster)
        {
            double a = Math.Clamp(t / 0.3, 0, 1) * Math.Clamp((3.2 - t) / 0.4, 0, 1);
            if (a > 0)
            {
                var words = Text(TitleWords(title), 46 * U, Brushes.White, Bold, _width * 0.7, 2);
                dc.PushOpacity(a);
                HudText(dc, words, new Point((_width - words.Width) / 2, margin + 70 * U));
                dc.Pop();
            }
        }
    }

    /// <summary>
    /// A level seen side-on: the sky, background layers, the tiles in view and the sprites, the view on the followed
    /// sprite. Gives where a place of the map (and a height above it, in tiles) is on the screen.
    /// </summary>
    private Func<double, double, double, Point> DrawLevel(DrawingContext dc, GamePlan plan, double t)
    {
        int tile = plan.Tile, px = PixelScale(plan);
        dc.DrawRectangle(new SolidColorBrush(ColourOf(plan.Game.Sky, Color.FromRgb(0x7E, 0xC8, 0xF2))), null, new Rect(0, 0, _width, _height));

        // The view: on the followed sprite, kept inside the map; a map narrower than the frame is in the middle, one
        // lower than it sits on the frame's bottom. Whole pixels of the art, so nothing shimmers as it scrolls.
        int seenW = (int)Math.Ceiling(_width / (double)px), seenH = (int)Math.Ceiling(_height / (double)px);
        int mapW = plan.Columns * tile, mapH = plan.Rows * tile;
        var (cx, cy) = plan.CameraAt(t);
        int camX = mapW <= seenW ? -(seenW - mapW) / 2 : (int)Math.Round(Math.Clamp(cx * tile - seenW / 2.0, 0, mapW - seenW));
        int camY = mapH <= seenH ? mapH - seenH : (int)Math.Round(Math.Clamp(cy * tile - seenH / 2.0, 0, mapH - seenH));
        Point S(double ax, double ay) => new((ax - camX) * px, (ay - camY) * px);

        // Background layers, the furthest first: each repeated across, moving with the view by its depth. One that
        // stands on the ground carries on below it in its own colour, so pits show hills, not sky.
        int horizon = Horizon(plan);
        foreach (var layer in plan.Layers)
        {
            if (layer.Image is not { } image || ArtOf(image) is not { } art || Piece(image, 0, 0, art.Width, art.Height, px, false) is not { } bmp) continue;
            double? topRows = layer.Top ?? (GameSamples.NameOf(image) is { } sample ? GameSamples.LayerTop(sample) : null);
            int top = topRows is { } rows ? (int)Math.Round(rows * tile) : horizon * tile + 4 - art.Height;
            int shift = (int)Math.Round(camX * layer.Depth);
            int first = -(((shift % art.Width) + art.Width) % art.Width);
            double y = (top - camY) * px;
            for (int ax = first; ax * px < _width; ax += art.Width) dc.DrawImage(bmp, new Rect(ax * px, y, art.Width * px, art.Height * px));
            if (topRows is null && BottomColour(art) is { } under && y + art.Height * px < _height)
                dc.DrawRectangle(new SolidColorBrush(under), null, new Rect(0, y + art.Height * px, _width, _height - y - art.Height * px));
        }

        // The tiles in view.
        if (ArtOf(plan.TileSource) is { } tiles)
        {
            int across = Math.Max(1, tiles.Width / tile);
            int c0 = Math.Max(0, camX / tile), c1 = Math.Min(plan.Columns - 1, (camX + seenW) / tile);
            int r0 = Math.Max(0, camY / tile), r1 = Math.Min(plan.Rows - 1, (camY + seenH) / tile);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    int n = plan.Cells[c, r] - 1;
                    if (n < 0 || Piece(plan.TileSource, n % across * tile, n / across * tile, tile, tile, px, false) is not { } bmp) continue;
                    dc.DrawImage(bmp, new Rect(S(c * tile, r * tile), new Size(tile * px, tile * px)));
                }
        }

        // The sprites: pickups behind, then the rest, each frame cut from its sheet and turned the way it faces.
        for (int b = 0; b < plan.Bodies.Count; b++)
        {
            var pose = plan.Pose(b, t);
            if (pose.Visible && pose.Opacity > 0)
                DrawSpriteFrame(dc, plan.Bodies[b], pose, px, (int)Math.Round(pose.X * tile), (int)Math.Round((pose.Y - pose.Lift) * tile), S);
        }
        return (x, y, up) => S(x * tile, (y - up) * tile);
    }

    /// <summary>
    /// A map seen from above at an angle: ground tiles as diamonds from the back to the front, then trees, rocks,
    /// buildings, pickups and units in the order they stand, each unit on its shadow; the view on the followed unit.
    /// </summary>
    private Func<double, double, double, Point> DrawLand(DrawingContext dc, GamePlan plan, double t)
    {
        int tile = plan.Tile, columns = plan.Columns, rows = plan.Rows;
        int mapW = (columns + rows) * tile, mapH = (columns + rows) * tile / 2 + 3 * tile;
        int px = plan.Game.Pixel ?? Math.Max(1, Math.Max((int)Math.Floor(_height / (double)mapH), (int)Math.Floor(_height / 360.0)));
        dc.DrawRectangle(new SolidColorBrush(ColourOf(plan.Game.Sky, Color.FromRgb(0x23, 0x38, 0x4A))), null, new Rect(0, 0, _width, _height));
        // A place of the grid on the art: a cell's diamond is twice as wide as it is high.
        (double X, double Y) P(double x, double y) => ((x - y) * tile + rows * tile, (x + y) * tile / 2.0 + 2 * tile);
        int seenW = (int)Math.Ceiling(_width / (double)px), seenH = (int)Math.Ceiling(_height / (double)px);
        var (cx, cy) = plan.CameraAt(t);
        var (fx, fy) = P(cx, cy);
        int camX = mapW <= seenW ? -(seenW - mapW) / 2 : (int)Math.Round(Math.Clamp(fx - seenW / 2.0, 0, mapW - seenW));
        int camY = mapH <= seenH ? -(seenH - mapH) / 2 : (int)Math.Round(Math.Clamp(fy - seenH / 2.0, 0, mapH - seenH));
        Point S(double ax, double ay) => new((ax - camX) * px, (ay - camY) * px);
        var frame = new Rect(0, 0, _width, _height);

        // Tile pictures are 2 tiles wide and 2 high, the diamond at the bottom with a quarter of a tile of side under
        // it. A tile drawn higher than its diamond (a tree) stands among the units, not under them.
        var tiles = ArtOf(plan.TileSource);
        int across = tiles is null ? 1 : Math.Max(1, tiles.Width / (2 * tile));
        var tall = new Dictionary<int, bool>();
        bool Tall(int n) => tall.TryGetValue(n, out var known) ? known
            : tall[n] = tiles is not null && tiles.AnyIn(n % across * 2 * tile, n / across * 2 * tile, 2 * tile, (int)(0.75 * tile));
        // A tall tile is drawn with the ground (so the tiles in front hide its sides), then again among the units,
        // cut along the bottom of its diamond in whole pixels, so its tree covers a unit behind it.
        void DrawTile(int c, int r, bool standingPart)
        {
            int n = plan.Cells[c, r] - 1;
            if (n < 0 || tiles is null) return;
            var (x, y) = P(c + 0.5, r + 0.5);
            int x0 = (int)Math.Round(x) - tile, y0 = (int)Math.Round(y - 1.25 * tile);
            var at = new Rect(S(x0, y0), new Size(2 * tile * px, 2 * tile * px));
            if (!at.IntersectsWith(frame)
                || Piece(plan.TileSource, n % across * 2 * tile, n / across * 2 * tile, 2 * tile, 2 * tile, px, false) is not { } bmp) return;
            if (standingPart) dc.PushClip(AboveDiamond(x0, y0));
            dc.DrawImage(bmp, at);
            if (standingPart) dc.Pop();
        }
        Geometry AboveDiamond(int x0, int y0)
        {
            int middle = (int)Math.Round(1.25 * tile), half = tile / 2;
            var cut = new StreamGeometry();
            using (var g = cut.Open())
            {
                void Box(int left, int top, int right, int bottom)
                {
                    g.BeginFigure(S(x0 + left, y0 + top), true, true);
                    g.PolyLineTo(new[] { S(x0 + right, y0 + top), S(x0 + right, y0 + bottom), S(x0 + left, y0 + bottom) }, false, false);
                }
                Box(0, 0, 2 * tile, middle);
                for (int row = 0; row < half; row++)
                {
                    double w = tile * (1 - (row + 0.5) / half);
                    int first = (int)Math.Ceiling(tile - w - 0.5), last = (int)Math.Floor(tile + w - 0.5);
                    if (last >= first) Box(first, middle + row, last + 1, middle + row + 1);
                }
            }
            cut.Freeze();
            return cut;
        }
        var standing = new List<(double Depth, double X, Action Draw)>();
        for (int k = 0; k < columns + rows - 1; k++)
            for (int c = Math.Max(0, k - rows + 1); c <= Math.Min(columns - 1, k); c++)
            {
                int r = k - c, cc = c;
                DrawTile(c, r, false);
                if (plan.Cells[c, r] > 0 && Tall(plan.Cells[c, r] - 1)) standing.Add((c + r + 1, c, () => DrawTile(cc, r, true)));
            }

        var shadow = new SolidColorBrush(Color.FromArgb(0x55, 0x10, 0x18, 0x10));
        for (int b = 0; b < plan.Bodies.Count; b++)
        {
            var pose = plan.Pose(b, t);
            if (!pose.Visible || pose.Opacity <= 0) continue;
            var body = plan.Bodies[b];
            int which = b;
            standing.Add((pose.X + pose.Y, pose.X, () =>
            {
                var (x, y) = P(pose.X, pose.Y);
                if (!body.Building)
                    dc.DrawEllipse(shadow, null, S(Math.Round(x), Math.Round(y) + 1), tile * 0.34 * px * (1 - 0.3 * Math.Min(1, pose.Lift)), tile * 0.17 * px);
                // A pickup floats a little above the ground, bobbing.
                double hover = body.Pickup ? 3 + Math.Round(Math.Sin(t * 3 + which) * 1.2) : 0;
                DrawSpriteFrame(dc, body, pose, px, (int)Math.Round(x), (int)Math.Round(y + body.Foot - pose.Lift * tile - hover), S);
            }));
        }
        foreach (var (_, _, draw) in standing.OrderBy(s => s.Depth).ThenBy(s => s.X)) draw();
        return (x, y, up) =>
        {
            var (ax, ay) = P(x, y);
            return S(ax, ay - up * tile);
        };
    }

    /// <summary>
    /// A sprite's frame with the middle of its bottom at (footX, bottomY) of the art: squeezed as it turns, faded as it
    /// goes, and rising out of the ground (in a puff of dust) as it is built.
    /// </summary>
    private void DrawSpriteFrame(DrawingContext dc, GameBody body, SpritePose pose, int px, int footX, int bottomY, Func<double, double, Point> screen)
    {
        int fw = body.FrameWidth, fh = body.FrameHeight;
        int wide = Math.Abs(pose.Squeeze - 1) < 1e-6 ? 0 : Math.Max(1, (int)Math.Round(fw * Math.Abs(pose.Squeeze)));
        int drawn = wide > 0 ? wide : fw;
        if (Piece(body.Source, pose.Column * fw, pose.Row * fh, fw, fh, px, pose.Left ^ pose.Squeeze < 0, wide) is not { } bmp) return;
        int ax = footX - drawn / 2, ay = bottomY - fh;
        bool rising = pose.Rise < 1;
        if (rising) dc.PushClip(new RectangleGeometry(new Rect(screen(ax - 2, ay - 2), screen(ax + drawn + 2, bottomY))));
        if (pose.Opacity < 1) dc.PushOpacity(pose.Opacity);
        int sunk = rising ? (int)Math.Round((1 - pose.Rise) * fh) : 0;
        dc.DrawImage(bmp, new Rect(screen(ax, ay + sunk), new Size(drawn * px, fh * px)));
        if (pose.Opacity < 1) dc.Pop();
        if (!rising) return;
        dc.Pop();
        // Dust round the base while it rises.
        if (pose.Rise > 0)
        {
            var dust = new SolidColorBrush(Color.FromArgb((byte)(150 * (1 - pose.Rise)), 0xE8, 0xE2, 0xD6));
            for (int k = 0; k < 6; k++)
            {
                double side = (k - 2.5) / 2.5, spread = 0.5 + 0.5 * pose.Rise;
                var at = screen(footX + side * drawn * 0.55 * spread, bottomY - 2 - Math.Abs(Math.Sin(k * 1.7)) * 3 * pose.Rise);
                dc.DrawEllipse(dust, null, at, (2.5 + 2 * pose.Rise) * px, (2 + 1.5 * pose.Rise) * px);
            }
        }
    }

    private static readonly Brush HudPlate = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x18, 0x28)));

    /// <summary>Text over a game on a dark rounded plate, so it reads on any sky or tile.</summary>
    private void HudText(DrawingContext dc, FormattedText words, Point at)
    {
        double pad = words.Height * 0.35;
        dc.DrawRoundedRectangle(HudPlate, null, new Rect(at.X - pad, at.Y - pad * 0.7, words.Width + 2 * pad, words.Height + 1.4 * pad), pad, pad);
        Put(dc, words, at);
    }

    /// <summary>The row most columns' ground starts on (the top of the land), for layers that stand on it.</summary>
    private static int Horizon(GamePlan plan)
    {
        var tops = new Dictionary<int, int>();
        var passed = Games.Passed(plan.Game);
        for (int c = 0; c < plan.Columns; c++)
            for (int r = 0; r < plan.Rows; r++)
                if (plan.Cells[c, r] > 0 && !passed.Contains(plan.Cells[c, r]))
                {
                    tops[r] = tops.GetValueOrDefault(r) + 1;
                    break;
                }
        return tops.Count == 0 ? plan.Rows : tops.MaxBy(p => (p.Value, p.Key)).Key;
    }

    /// <summary>The colour most of a picture's bottom row is, when it is solid.</summary>
    private static Color? BottomColour(PixelArt art)
    {
        var counts = new Dictionary<uint, int>();
        for (int x = 0; x < art.Width; x++) counts[art[x, art.Height - 1]] = counts.GetValueOrDefault(art[x, art.Height - 1]) + 1;
        var (c, n) = counts.MaxBy(p => p.Value);
        if (c >> 24 < 0xFF || n < art.Width / 2) return null;
        return Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }
}
