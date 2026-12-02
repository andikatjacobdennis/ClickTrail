using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Pictures drawn for a video as SVG: shapes, paths, gradients, transforms, reuse and text.</summary>
public sealed class SvgPictureTests
{
    private static (byte R, byte G, byte B, byte A) Px(BitmapSource b, int x, int y)
    {
        var px = new byte[4];
        b.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), px, 4, 0);
        return (px[2], px[1], px[0], px[3]);
    }

    [Fact]
    public void Shapes_paths_gradients_and_transforms_are_drawn_to_scale()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 200 100" width="400">
              <defs>
                <linearGradient id="g" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient>
                <rect id="dot" width="10" height="10" fill="#00ff00"/>
              </defs>
              <rect x="0" y="0" width="200" height="100" fill="#ffffff"/>
              <rect x="10" y="10" width="80" height="30" rx="6" fill="url(#g)"/>
              <g transform="translate(100 0) scale(2)" style="fill:#123456">
                <circle cx="20" cy="20" r="10"/>
              </g>
              <path d="M10 60h40v30H10z" fill="none" stroke="#000" stroke-width="4"/>
              <path d="M60,60l20-0 .5.5V90a10 10 0 01-10 0z" fill="rgb(255,128,0)"/>
              <use xlink:href="#dot" x="150" y="80"/>
              <polygon points="100,60 120,60 110,80" fill="#ff00ff" opacity="0.5"/>
              <text x="190" y="20" font-size="14" text-anchor="end" fill="#000">Hi</text>
            </svg>
            """;
        var b = SvgPicture.Render(svg, 400);
        Assert.Equal(400, b.PixelWidth);
        Assert.Equal(200, b.PixelHeight);

        var left = Px(b, 2 * 15, 2 * 25);
        var right = Px(b, 2 * 85, 2 * 25);
        Assert.True(left.R > 180 && left.B < 80, $"gradient starts red {left}");
        Assert.True(right.B > 180 && right.R < 80, $"gradient ends blue {right}");
        Assert.Equal((0x12, 0x34, 0x56), (Px(b, 2 * 140, 2 * 40).R, Px(b, 2 * 140, 2 * 40).G, Px(b, 2 * 140, 2 * 40).B)); // circle at (140, 40), radius 20
        Assert.True(Px(b, 2 * 10, 2 * 75).R < 40, "the stroked square's left edge");
        Assert.True(Px(b, 2 * 30, 2 * 75).R > 240, "and its inside is not filled");
        var orange = Px(b, 2 * 70, 2 * 75);
        Assert.True(orange.R > 240 && orange.G is > 100 and < 160 && orange.B < 30, $"relative path with compact numbers and an arc {orange}");
        var green = Px(b, 2 * 155, 2 * 85);
        Assert.True(green.G > 240 && green.R < 30, $"reused shape {green}");
        var pink = Px(b, 2 * 110, 2 * 64);
        Assert.True(pink.R > 240 && pink.G is > 100 and < 160, $"half-transparent polygon over white {pink}");
        int dark = 0;
        for (int y = 2 * 5; y < 2 * 22; y++)
        for (int x = 2 * 170; x < 2 * 192; x++)
            if (Px(b, x, y).R < 100) dark++;
        Assert.True(dark > 20, "the text is drawn, ending at x = 190");
    }

    [Fact]
    public void Path_data_and_transforms_follow_the_svg_rules()
    {
        var g = SvgPicture.PathData("M0 0 L10 0 l0 10 h-10 z m20 0 c0 5 5 10 10 10 s10 -5 10 -10 q5 5 10 0 t10 0 a5 5 0 1 1 10 0");
        Assert.Equal(2, g.Figures.Count);
        Assert.True(g.Figures[0].IsClosed);
        Assert.Equal(new System.Windows.Point(20, 0), g.Figures[1].StartPoint);
        Assert.True(g.Bounds.Right >= 69.9, $"{g.Bounds}");

        var m = SvgPicture.Transform("translate(10, 20) rotate(90) scale(2)");
        var p = m.Transform(new System.Windows.Point(1, 0));   // scale → (2, 0); rotate 90 → (0, 2); translate → (10, 22)
        Assert.Equal(10, p.X, 6);
        Assert.Equal(22, p.Y, 6);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), SvgPicture.ParseColour("#123"));
        Assert.Equal(Color.FromArgb(128, 10, 20, 30), SvgPicture.ParseColour("rgba(10, 20, 30, 0.5)"));
        Assert.Equal(Colors.Teal, SvgPicture.ParseColour("teal"));
        Assert.Null(SvgPicture.ParseColour("none"));
    }

    [Fact]
    public void Outside_files_are_never_read_through_entities()
    {
        const string svg = """
            <?xml version="1.0"?>
            <!DOCTYPE svg [ <!ENTITY e SYSTEM "file:///c:/windows/win.ini"> ]>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><text x="0" y="8">&e;</text></svg>
            """;
        Assert.Throws<System.Xml.XmlException>(() => SvgPicture.Render(svg, 20));
        var plain = SvgPicture.Render("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 5"><rect width="10" height="5"/></svg>""", 20);
        Assert.Equal((20, 10), (plain.PixelWidth, plain.PixelHeight));
    }
}
