using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StepsRecorder.Presentation.Controls;
using Xunit;

namespace StepsRecorder.Tests.Presentation;

/// <summary>Renders theme resources off-screen to catch missing or invisible icons and broken templates.</summary>
public class ThemeRenderingTests
{
    private static ResourceDictionary LoadTheme()
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        return new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/StepsRecorder.Presentation;component/Themes/Classic.xaml"),
        };
    }

    private static int CountOpaquePixels(BitmapSource bmp)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        int n = 0;
        for (int i = 3; i < px.Length; i += 4) if (px[i] > 0) n++;
        return n;
    }

    private static BitmapSource Render(FrameworkElement e, int w, int h)
    {
        e.Measure(new Size(w, h));
        e.Arrange(new Rect(0, 0, w, h));
        e.UpdateLayout();
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(e);
        return rtb;
    }

    [Theory]
    [InlineData("IconRecord")]
    [InlineData("IconPause")]
    [InlineData("IconStop")]
    [InlineData("IconComment")]
    [InlineData("IconSave")]
    [InlineData("IconHelp")]
    public void Icons_render_visible_pixels(string key)
    {
        StaTest.Run(() =>
        {
            var theme = LoadTheme();
            var icon = (ImageSource)theme[key];
            var image = new Image { Source = icon, Width = 16, Height = 16 };
            Assert.True(CountOpaquePixels(Render(image, 16, 16)) > 20, $"{key} rendered (almost) no pixels");
        });
    }

    [Fact]
    public void Toolbar_button_template_shows_its_icon()
    {
        StaTest.Run(() =>
        {
            var theme = LoadTheme();
            var button = new Button
            {
                Style = (Style)theme["ToolbarButtonStyle"],
                Content = "Stop Record",
                Background = Brushes.White,
            };
            ToolbarAssist.SetIcon(button, (ImageSource)theme["IconStop"]);
            var host = new Border { Background = Brushes.White, Child = button };
            host.Resources.MergedDictionaries.Add(theme);
            var bmp = Render(host, 140, 32);

            // The stop icon is blue; look for strongly blue pixels in the icon area (left 30 px).
            var px = new byte[140 * 32 * 4];
            bmp.CopyPixels(px, 140 * 4, 0);
            int blue = 0;
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 30; x++)
                {
                    int i = (y * 140 + x) * 4;
                    if (px[i] > 120 && px[i + 2] < 120) blue++;
                }
            Assert.True(blue > 20, "The toolbar button template did not render the icon.");
        });
    }
}
