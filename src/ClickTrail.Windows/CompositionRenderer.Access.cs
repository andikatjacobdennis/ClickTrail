using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// For viewers who see, hear or read differently: a signer beside the picture, and captions with more space between
/// their letters.
/// </summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ the signer

    /// <summary>The whole frame's size; the picture's own (<see cref="_width"/>) is smaller when a signer stands beside it.</summary>
    private readonly int _frameWidth, _frameHeight;
    private readonly SignerLayer? _signer;
    /// <summary>Where the picture is on the frame.</summary>
    private readonly FrameCell _place;

    /// <summary>A picture of the signer: its clip, which of the clip's pictures, how much of it shows (it fades in and out), and all of this as a name.</summary>
    private readonly record struct SignerNow(string Clip, int Number, int Wide, FrameCell Cell, double Show, string Name);

    private SignerNow? SignerAt(double time)
    {
        if (_signer is not { } signer) return null;
        var (scene, local) = _timeline.At(time);
        const double fade = 0.3;
        string clip;
        double at, show = 1;
        bool own = C.Scenes[scene].Signer is { Length: > 0 };
        if (own)
        {
            (clip, at) = (C.Scenes[scene].Signer!, local);
            // One clip follows another without a blink.
            if (scene == 0 || C.Scenes[scene - 1].Signer is not { Length: > 0 } && signer.Clip is not { Length: > 0 }) show = Math.Clamp(local / fade, 0, 1);
        }
        else if (signer.Clip is { Length: > 0 } whole)
        {
            (clip, at) = (whole, time - signer.Start + signer.From);
            show = Math.Clamp((time - signer.Start) / fade, 0, 1);
        }
        else return null;
        if (at < 0 || time < signer.Start && !own || Clips.Facts(clip) is not { } facts) return null;
        // Past its end a scene's clip holds its last picture; the whole video's fades away.
        if (!own && facts.Seconds > 0) show = Math.Min(show, Math.Clamp((facts.Seconds + fade - at) / fade, 0, 1));
        if (show <= 0) return null;
        show = Math.Round(show, 2);
        double shape = facts.Width / (double)Math.Max(1, facts.Height);
        var cell = signer.Layout(_frameWidth, _frameHeight, shape).Signer;
        int wide = (int)Math.Clamp(Math.Ceiling(Math.Max(cell.Width, cell.Height * shape) / 64) * 64, 64, Math.Max(64, facts.Width));
        int number = (int)Math.Floor(at * facts.Rate + 1e-6);
        return new(clip, number, wide, cell, show, string.Create(CultureInfo.InvariantCulture, $"signer|{FileName(clip)}|{wide}|{number}|{show:0.00}|{cell}|{signer.Fix?.Signature}{RepairName(signer.Repair)}"));
    }

    private (byte[] Picture, string Name, byte[] Frame)? _beside;
    private byte[]? _surround;
    private double[,]? _corner;

    /// <summary>The frame with the picture in its place and the signer beside it.</summary>
    private byte[] Beside(byte[] picture, double time)
    {
        var now = SignerAt(time);
        string name = now?.Name ?? "";
        if (_beside is { } same && ReferenceEquals(same.Picture, picture) && same.Name == name) return same.Frame;
        int stride = _frameWidth * 4;
        _surround ??= Surround();
        var frame = (byte[])_surround.Clone();
        for (int y = 0; y < _height; y++) Buffer.BlockCopy(picture, y * _width * 4, frame, (y + _place.Y) * stride + _place.X * 4, _width * 4);
        RoundOff(frame);
        if (now is { } seen && SignerPixels(seen) is { } figure)
        {
            var c = seen.Cell;
            int show = (int)Math.Round(seen.Show * 256);
            for (int y = 0; y < c.Height; y++)
            {
                int from = y * c.Width * 4, to = (y + c.Y) * stride + c.X * 4;
                for (int x = 0; x < c.Width; x++, from += 4, to += 4)
                {
                    int left = 255 - (figure[from + 3] * show >> 8);
                    if (left == 255) continue;
                    for (int k = 0; k < 4; k++) frame[to + k] = (byte)Math.Min(255, (figure[from + k] * show >> 8) + (frame[to + k] * left + 127) / 255);
                }
            }
        }
        _beside = (picture, name, frame);
        return frame;
    }

    /// <summary>The frame round the picture: the video's background, a little darker, or nothing when the video is see-through.</summary>
    private byte[] Surround()
    {
        var pixels = new byte[_frameWidth * _frameHeight * 4];
        if (C.Canvas.Transparent) return pixels;
        var c = ColourOf(C.Canvas.Background2 ?? C.Canvas.Background, Color.FromRgb(0x0F, 0x17, 0x2A));
        double keep = IsLight(c) ? 0.9 : 0.55;
        uint one = 0xFF000000u | (uint)(c.R * keep) << 16 | (uint)(c.G * keep) << 8 | (uint)(c.B * keep);
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels.AsSpan()).Fill(one);
        return pixels;
    }

    /// <summary>Rounds the picture's corners a little, mixing its edge pixels with the frame round it.</summary>
    private void RoundOff(byte[] frame)
    {
        int r = (int)Math.Round(Math.Min(C.Canvas.CornerRadius, 24) * Math.Min(_frameWidth, _frameHeight) / 1080.0);
        if (r < 2) return;
        if (_corner is null)
        {
            // How much of each corner pixel is inside the curve (measured in quarters across and down).
            _corner = new double[r, r];
            for (int y = 0; y < r; y++)
                for (int x = 0; x < r; x++)
                {
                    int inside = 0;
                    for (int k = 0; k < 16; k++)
                        if (Math.Pow(r - x - (k % 4 + 0.5) / 4, 2) + Math.Pow(r - y - (k / 4 + 0.5) / 4, 2) <= r * r) inside++;
                    _corner[y, x] = inside / 16.0;
                }
        }
        for (int y = 0; y < r; y++)
            for (int x = 0; x < r; x++)
            {
                double share = _corner[y, x];
                if (share >= 1) continue;
                foreach (var (px, py) in new[] { (_place.X + x, _place.Y + y), (_place.Right - 1 - x, _place.Y + y), (_place.X + x, _place.Bottom - 1 - y), (_place.Right - 1 - x, _place.Bottom - 1 - y) })
                {
                    int at = (py * _frameWidth + px) * 4;
                    for (int k = 0; k < 4; k++) frame[at + k] = (byte)Math.Round(frame[at + k] * share + _surround![at + k] * (1 - share));
                }
            }
    }

    private (string Name, byte[] Pixels)? _signerDrawn;

    /// <summary>The signer's picture, filling its cell, with rounded corners.</summary>
    private byte[]? SignerPixels(SignerNow now)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"{now.Clip}|{now.Number}|{now.Cell}");
        if (_signerDrawn is { } same && same.Name == name) return same.Pixels;
        if (Repaired(_signer!.Repair, now.Clip, now.Number, now.Wide) is not { } picture) return null;
        if (_signer!.Fix is { Any: true } fix) picture = Fixed(picture, fix, () => Clips.Facts(now.Clip) is { } facts ? ClipMatch(now.Clip, facts, now.Wide, fix) : null);
        var cell = new Rect(0, 0, now.Cell.Width, now.Cell.Height);
        double r = Math.Min(C.Canvas.CornerRadius, 24) * Math.Min(_frameWidth, _frameHeight) / 1080.0;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(cell, r, r));
            DrawCovering(dc, new Shown(picture, picture.PixelWidth, picture.PixelHeight, Moving: true), cell);
            dc.Pop();
        }
        var target = new RenderTargetBitmap(now.Cell.Width, now.Cell.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[now.Cell.Width * now.Cell.Height * 4];
        target.CopyPixels(pixels, now.Cell.Width * 4, 0);
        _signerDrawn = (name, pixels);
        return pixels;
    }

    /// <summary>The picture's drawing where it is on the frame, for the checks that measure text on the frame.</summary>
    private DrawingGroup OnFrame(DrawingGroup drawing)
    {
        var placed = new DrawingGroup { Transform = new TranslateTransform(_place.X, _place.Y), ClipGeometry = new RectangleGeometry(new Rect(0, 0, _width, _height)) };
        placed.Children.Add(drawing);
        if (placed.CanFreeze) placed.Freeze();
        return placed;
    }

    // ------------------------------------------------------------------ captions that are easy to read

    /// <summary>
    /// The caption in a clear font with more space between its letters, words and lines, on a solid box: at most two
    /// lines of about the same length (three for a very long one). False for writing whose letters join or that the font
    /// does not have (and for emoji): the usual drawing does those, without the extra space.
    /// </summary>
    private bool DrawEasyCaption(DrawingContext dc, string caption, (double Left, double Right)? presenter, bool top, int voice)
    {
        if (!new Typeface(new FontFamily("Verdana"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var font)) return false;
        var words = caption.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words.All(w => w.All(c => c < 0x0590 && !char.IsSurrogate(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && font.CharacterToGlyphMap.ContainsKey(c)))) return false;
        var look = Look;
        // The space between letters is a tenth of a letter's height, and between words more than three times that.
        const double apart = 0.05, gap = 0.5, line = 1.75;
        double padX = 34 * U, padY = 14 * U, size = 32 * U * CaptionScale * look.Scale;
        var (left, right) = CaptionAcross(presenter, top);
        double widest = Math.Max(_width * 0.3, Math.Min(_width * (Shape == VideoShape.Wide ? 0.66 : 0.84), right - left - padX * 2));
        double WordWidth(string w, double s) => w.Sum(c => font.AdvanceWidths[font.CharacterToGlyphMap[c]] * s + apart * s) - apart * s;
        List<(int From, int To, double Width)> Lines(double room, double s)
        {
            var lines = new List<(int, int, double)>();
            int from = 0;
            double width = 0;
            for (int i = 0; i < words.Length; i++)
            {
                double w = WordWidth(words[i], s), with = i == from ? w : width + gap * s + w;
                if (i > from && with > room) { lines.Add((from, i, width)); (from, with) = (i, w); }
                width = with;
            }
            lines.Add((from, words.Length, width));
            return lines;
        }
        int most = 2;
        for (int k = 0; k < 4 && Lines(widest, size).Count > 2; k++)
        {
            if (k == 3) { most = 3; break; }
            size *= 0.92;
        }
        // The narrowest width that still takes no more lines, so the lines are about as long as each other.
        most = Math.Max(1, Math.Min(most, Lines(widest, size).Count));
        double room = widest;
        for (double tried = widest; tried > _width * 0.12; tried -= 10 * U)
        {
            if (Lines(tried, size).Count > most || words.Any(w => WordWidth(w, size) > tried)) break;
            room = tried;
        }
        var laid = Lines(room, size);
        double w = laid.Max(l => l.Width) + padX * 2, h = laid.Count * size * line + padY * 2 - size * (line - 1.3);
        double x = Fit(Math.Max(left, Math.Min((_width - w) / 2, right - w)), w);
        var box = new Rect(x, top ? CaptionTopY : SafeBottom - h - 26 * U, w, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(ColourOf(look.Background, Color.FromRgb(0x10, 0x13, 0x1A))), null, box, 12 * U, 12 * U);
        var ink = new SolidColorBrush(CaptionInk(look));
        for (int k = 0; k < laid.Count; k++)
        {
            var (from, to, width) = laid[k];
            var glyphs = new List<ushort>();
            var steps = new List<double>();
            var letters = new List<char>();
            ushort space = font.CharacterToGlyphMap[' '];
            for (int i = from; i < to; i++)
            {
                if (i > from) { glyphs.Add(space); steps.Add((gap - apart) * size); letters.Add(' '); }
                foreach (char c in words[i])
                {
                    ushort g = font.CharacterToGlyphMap[c];
                    glyphs.Add(g);
                    steps.Add((font.AdvanceWidths[g] + apart) * size);
                    letters.Add(c);
                }
            }
            var origin = new Point(box.X + (box.Width - width) / 2, box.Y + padY + size * (1.0 + line * k));
            dc.DrawGlyphRun(ink, new GlyphRun(font, 0, false, size, 1f, glyphs, origin, steps, null, letters, null, null, null, null));
        }
        DrawSpeaker(dc, voice, box, top);
        return true;
    }
}
