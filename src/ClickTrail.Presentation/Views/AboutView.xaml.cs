using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ClickTrail.Presentation.Views;

public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        AppIcon.Source = LargestIcon();
    }

    /// <summary>
    /// The icon file holds sizes from 16 to 256 pixels. Take the largest, which scales down sharply, rather than leave the
    /// choice of size to the image decoder.
    /// </summary>
    internal static BitmapSource? LargestIcon()
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/ClickTrail.Presentation;component/Assets/ClickTrail.ico"),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or InvalidOperationException)
        {
            return null; // the name and version still say what this is
        }
    }
}
