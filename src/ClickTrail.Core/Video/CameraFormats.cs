namespace ClickTrail.Core.Video;

/// <summary>A form a camera can give its pictures in.</summary>
public readonly record struct CameraFormat(int Width, int Height, double Fps, string Kind);

/// <summary>Chooses what to ask a camera for.</summary>
public static class CameraFormats
{
    /// <summary>
    /// The one nearest to the wanted size: of the wanted shape first, then the one that is not smaller, then with about 30 pictures a
    /// second, then one that needs no unpacking. Returns its number in the list, or -1 for an empty list.
    /// </summary>
    public static int Choose(IReadOnlyList<CameraFormat> all, int width, int height)
    {
        int best = -1;
        (double, double, double, double) least = default;
        for (int k = 0; k < all.Count; k++)
        {
            var f = all[k];
            if (f.Width < 2 || f.Height < 2 || f.Fps <= 0) continue;
            double shape = Math.Abs(f.Width / (double)f.Height - width / (double)height) < 0.02 ? 0 : 1;
            double size = Math.Abs(Math.Log(f.Width * (double)f.Height / (width * (double)height))) * (f.Width * (long)f.Height < width * (long)height ? 2 : 1);
            double pace = Math.Abs(Math.Min(f.Fps, 60) - 30) < 1 ? 0 : f.Fps > 30 ? 0.5 : (30 - f.Fps) / 10;
            // Ten pictures a second in the right size are worse than thirty in the next one.
            var rank = (Math.Round(size + (f.Fps < 14 ? 1.5 : 0), 2) + shape * 0.7, pace, f.Kind.ToUpperInvariant() switch { "NV12" => 0.0, "YUY2" => 1, "MJPG" => 2, _ => 3 }, (double)-f.Width);
            if (best < 0 || rank.CompareTo(least) < 0) (best, least) = (k, rank);
        }
        return best;
    }
}
