using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>
/// Our own writer of lossless WebP pictures, read back by the system's reader. Where the system has none (it is a part that can be removed), only the
/// size that the file tells is looked at.
/// </summary>
public sealed class WebPWriterTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>The pixels of a WebP picture as the system reads them; null when it has no reader for them.</summary>
    internal static (uint[] Pixels, int Width, int Height)? Read(byte[] file)
    {
        BitmapSource picture;
        try { picture = BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
        catch (NotSupportedException ex) when (ex.InnerException is System.Runtime.InteropServices.COMException { HResult: unchecked((int)0x88982F50) }) { return null; }
        if (picture.Format != PixelFormats.Bgra32) picture = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var pixels = new uint[picture.PixelWidth * picture.PixelHeight];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return (pixels, picture.PixelWidth, picture.PixelHeight);
    }

    private static byte[] ComesBack(string what, uint[] pixels, int width, int height)
    {
        var file = WebPWriter.Write(pixels, width, height);
        Assert.Equal((width, height), ClickTrail.Export.ExportImages.Size(file));
        Assert.Equal(file.Length, BitConverter.ToInt32(file, 4) + 8);
        if (Read(file) is not { } back) return file;
        Assert.True((back.Width, back.Height) == (width, height), $"{what} {width} × {height} came back as {back.Width} × {back.Height}");
        for (int i = 0; i < pixels.Length; i++)
            // The colour of a pixel that cannot be seen is of no matter.
            if (back.Pixels[i] != pixels[i] && (pixels[i] | back.Pixels[i]) >> 24 != 0)
                Assert.Fail($"{what} {width} × {height}: the pixel at {i % width}, {i / width} is {back.Pixels[i]:X8} and was {pixels[i]:X8}");
        return file;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 9)]
    [InlineData(3, 5)]
    [InlineData(7, 7)]
    [InlineData(17, 16)]
    [InlineData(333, 211)]
    [InlineData(5000, 1)]
    [InlineData(1, 5000)]
    [InlineData(4100, 3)]
    public void Every_pixel_comes_back(int width, int height)
    {
        var random = new Random(width * 31 + height);
        int all = width * height;
        foreach (int colours in new[] { 1, 2, 3, 4, 5, 16, 17, 256, 257, 1000 })
        {
            var set = Enumerable.Range(0, colours).Select(_ => 0xFF000000 | (uint)random.Next(1 << 24)).ToArray();
            ComesBack($"dots of {colours} colours", Enumerable.Range(0, all).Select(_ => set[random.Next(colours)]).ToArray(), width, height);
            ComesBack($"boxes of {colours} colours", Boxes(random, set, width, height), width, height);
        }
        ComesBack("a soft passage", Enumerable.Range(0, all).Select(i => 0xFF000000 | (uint)(i % width * 255 / width) << 16 | (uint)(i / width * 255 / height) << 8 | (uint)(i % width + i / width & 255)).ToArray(), width, height);
        ComesBack("anything", Enumerable.Range(0, all).Select(_ => (uint)random.NextInt64(1L << 32)).ToArray(), width, height);
        ComesBack("nothing", new uint[all], width, height);
        ComesBack("half seen", Enumerable.Range(0, all).Select(i => (uint)(i * 37 % 256) << 24 | 0x00336699).ToArray(), width, height);
    }

    private static uint[] Boxes(Random random, uint[] colours, int width, int height)
    {
        var pixels = new uint[width * height];
        Array.Fill(pixels, colours[0]);
        for (int k = 0; k < 40; k++)
        {
            int x0 = random.Next(width), y0 = random.Next(height), x1 = random.Next(x0, width) + 1, y1 = random.Next(y0, height) + 1;
            uint colour = colours[random.Next(colours.Length)];
            for (int y = y0; y < y1; y++) pixels.AsSpan(y * width + x0, x1 - x0).Fill(colour);
        }
        return pixels;
    }

    /// <summary>A picture like a program's window: panels, soft letters, a photo.</summary>
    internal static (uint[] Pixels, int Width, int Height, byte[] Png) Window(int width = 1280, int height = 800)
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3)), null, new(0, 0, width, 60));
            for (int row = 0; row < 24; row++)
            {
                if (row % 2 == 1) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF7, 0xFA, 0xFD)), null, new(20, 80 + row * 28, width - 320, 28));
                dc.DrawText(new FormattedText($"Order {4711 + row * 13}   Customer {row * 7919 % 1000:000}   {row * 104729 % 90000 / 100.0:0.00}   sent on day {row * 31 % 28 + 1}",
                    System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Black, 1), new(30, 84 + row * 28));
            }
            dc.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.Orange, 35), null, new(width - 280, 80, 260, 200));
        }
        var made = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        made.Render(drawing);
        var plain = new FormatConvertedBitmap(made, PixelFormats.Bgra32, null, 0);
        var pixels = new uint[width * height];
        plain.CopyPixels(pixels, width * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(plain));
        using var file = new MemoryStream();
        encoder.Save(file);
        return (pixels, width, height, file.ToArray());
    }

    [Fact]
    public void Pictures_of_windows_need_half_the_room_of_png() => StaTest.Run(() =>
    {
        var (pixels, width, height, png) = Window();
        var clock = Stopwatch.StartNew();
        var file = ComesBack("a window", pixels, width, height);
        output.WriteLine($"PNG {png.Length:N0}, WebP {file.Length:N0} bytes, {clock.ElapsedMilliseconds} ms with reading it again");
        Assert.True(file.Length * 2 < png.Length, $"{file.Length:N0} of {png.Length:N0} bytes");
    });

    [Fact]
    public void Wrong_sizes_are_refused_and_the_work_can_be_stopped()
    {
        Assert.Throws<ArgumentException>(() => WebPWriter.Write(new uint[5], 2, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => WebPWriter.Write(new uint[WebPWriter.MostSide + 1], WebPWriter.MostSide + 1, 1));
        Assert.ThrowsAny<OperationCanceledException>(() => WebPWriter.Write(new uint[100_000], 1000, 100, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Codes_stay_within_the_longest_that_is_allowed()
    {
        // Counts that grow like this make one code longer for every symbol, far beyond the 15 bits of the format.
        var counts = new int[40];
        for (int i = 0, a = 1, b = 1; i < counts.Length; i++) { counts[i] = a; (a, b) = (b, a + b); }
        var pixels = new List<uint>();
        for (int s = 0; s < 24; s++) pixels.AddRange(Enumerable.Repeat(0xFF000000 | (uint)(s * 0x070B0D), counts[s]));
        var random = new Random(3);
        var mixed = pixels.OrderBy(_ => random.Next()).ToArray();
        ComesBack("colours from rare to common", mixed[..(mixed.Length / 300 * 300)], 300, mixed.Length / 300);
    }
}
