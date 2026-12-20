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
        int tile = plan.Tile, px = PixelScale(plan);
        dc.DrawRectangle(new SolidColorBrush(ColourOf(game.Sky, Color.FromRgb(0x7E, 0xC8, 0xF2))), null, new Rect(0, 0, _width, _height));

        // The view: on the followed sprite, kept inside the map; a map narrower than the frame is in the middle, one
        // lower than it sits on the frame's bottom. Whole pixels of the art, so nothing shimmers as it scrolls.
        int seenW = (int)Math.Ceiling(_width / (double)px), seenH = (int)Math.Ceiling(_height / (double)px);
        int mapW = plan.Columns * tile, mapH = plan.Rows * tile;
        var (cx, cy) = plan.CameraAt(t);
        int camX = mapW <= seenW ? -(seenW - mapW) / 2 : (int)Math.Round(Math.Clamp(cx * tile - seenW / 2.0, 0, mapW - seenW));
        int camY = mapH <= seenH ? mapH - seenH : (int)Math.Round(Math.Clamp(cy * tile - seenH / 2.0, 0, mapH - seenH));
        Rect At(int ax, int ay, int w, int h) => new((ax - camX) * px, (ay - camY) * px, w * px, h * px);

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
                    dc.DrawImage(bmp, At(c * tile, r * tile, tile, tile));
                }
        }

        // The sprites: pickups behind, then the rest, each frame cut from its sheet and turned the way it faces.
        for (int b = 0; b < plan.Bodies.Count; b++)
        {
            var body = plan.Bodies[b];
            var pose = plan.Pose(b, t);
            if (!pose.Visible || pose.Opacity <= 0) continue;
            int fw = body.FrameWidth, fh = body.FrameHeight;
            int wide = Math.Abs(pose.Squeeze - 1) < 1e-6 ? 0 : Math.Max(1, (int)Math.Round(fw * Math.Abs(pose.Squeeze)));
            int drawn = wide > 0 ? wide : fw;
            if (Piece(body.Source, pose.Column * fw, pose.Row * fh, fw, fh, px, pose.Left ^ pose.Squeeze < 0, wide) is not { } bmp) continue;
            int ax = (int)Math.Round(pose.X * tile - drawn / 2.0), ay = (int)Math.Round((pose.Y - pose.Lift) * tile) - fh;
            if (pose.Opacity < 1) dc.PushOpacity(pose.Opacity);
            dc.DrawImage(bmp, At(ax, ay, drawn, fh));
            if (pose.Opacity < 1) dc.Pop();
        }

        // Points rising from each pickup taken.
        foreach (var (at, which, points) in plan.Taken)
        {
            double k = (t - at) / 0.8;
            if (k < 0 || k >= 1 || _poster) continue;
            var pose = plan.Pose(which, at);
            var words = Text("+" + points, 26 * U, Brushes.White, Bold, 400 * U, 1);
            var spot = new Point((pose.X * tile - camX) * px - words.Width / 2, ((pose.Y - plan.Bodies[which].FrameHeight / (double)tile - 0.3 - 0.9 * k) * tile - camY) * px - words.Height);
            dc.PushOpacity(Math.Min(1, (1 - k) * 2.5));
            HudText(dc, words, spot);
            dc.Pop();
        }

        // The score and the hearts.
        double margin = 30 * U;
        if (game.Score) HudText(dc, Text("Score " + plan.ScoreAt(t), 34 * U, Brushes.White, Bold, 800 * U, 1), new Point(margin + 12 * U, margin));
        if (game.Health is int most && GameSamples.SheetNamed("heart") is { } heart)
        {
            int scale = Math.Max(3, (int)Math.Round(4 * U)), left = plan.HeartsAt(t);
            double lostAt = plan.Hearts.LastOrDefault(h => h.At <= t).At;
            for (int i = 0; i < most; i++)
            {
                bool full = i < left || i == left && t - lostAt < 0.6 && plan.Hearts.Count > 0 && (int)Math.Floor((t - lostAt) * 10) % 2 == 0;
                if (Piece("sample:heart", (full ? 0 : 1) * heart.FrameWidth, 0, heart.FrameWidth, heart.FrameHeight, scale, false) is not { } bmp) continue;
                double x = _width - margin - (most - i) * (heart.FrameWidth + 2) * scale;
                dc.DrawImage(bmp, new Rect(x, margin, heart.FrameWidth * scale, heart.FrameHeight * scale));
            }
        }

        // The scene's title over the level for its first moments.
        if (s.Title is { Length: > 0 } title && !_poster)
        {
            double a = Math.Clamp(t / 0.3, 0, 1) * Math.Clamp((3.2 - t) / 0.4, 0, 1);
            if (a > 0)
            {
                var words = Text(TitleMarks.Plain(title), 46 * U, Brushes.White, Bold, _width * 0.7, 2);
                dc.PushOpacity(a);
                HudText(dc, words, new Point((_width - words.Width) / 2, margin + 70 * U));
                dc.Pop();
            }
        }
    }

    private static readonly Brush HudPlate = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x18, 0x28)));

    /// <summary>Text over a game on a dark rounded plate, so it reads on any sky or tile.</summary>
    private void HudText(DrawingContext dc, FormattedText words, Point at)
    {
        double pad = words.Height * 0.35;
        dc.DrawRoundedRectangle(HudPlate, null, new Rect(at.X - pad, at.Y - pad * 0.7, words.Width + 2 * pad, words.Height + 1.4 * pad), pad, pad);
        dc.DrawText(words, at);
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
