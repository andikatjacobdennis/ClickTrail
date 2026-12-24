using ClickTrail.Windows;

namespace ClickTrail.Tests.Export;

/// <summary>Clips drawn by the tests themselves, picture by picture, so that it is known what is where in each.</summary>
internal static class DrawnFilms
{
    /// <summary>Saves a clip. Each picture is blue, green, red and 255, a byte each.</summary>
    public static async Task<string> SaveAsync(string path, int w, int h, int fps, int frames, Func<int, byte[]> picture)
    {
        File.Delete(path);
        using var fs = File.Create(path);
        await VideoWriter.EncodeMp4Async(fs, w, h, fps, frames, i => Task.Run(() => picture(i)), null, null, CancellationToken.None);
        return path;
    }

    /// <summary>A sea under an evening sky, its waves moving with time.</summary>
    public static byte[] Sea(int w, int h, double seconds)
    {
        var px = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            double v = (y + 0.5) / h, horizon = 0.56;
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w, r, g, b;
                double sun = Math.Sqrt((u - 0.62) * (u - 0.62) * w * w / (h * (double)h) + (v - 0.4) * (v - 0.4));
                if (v < horizon)
                {
                    double k = v / horizon, cloud = DrawnPictures.Rough(u * 7 + seconds * 0.12, v * 22, 3);
                    (r, g, b) = (50 + 205 * k, 28 + 120 * k * k, 92 - 24 * k);
                    double light = Math.Clamp((cloud - 0.55) * 3, 0, 1) * 0.55;
                    (r, g, b) = (r + (255 - r) * light, g + (170 - g) * light, b + (150 - b) * light);
                    double disc = Math.Clamp((0.1 - sun) * h * 0.5, 0, 1), glow = Math.Exp(-sun * 6) * 0.6;
                    (r, g, b) = (r + (255 - r) * Math.Max(disc, glow), g + (225 - g) * Math.Max(disc, glow * 0.8), b + (140 - b) * Math.Max(disc, glow * 0.4));
                }
                else
                {
                    double deep = (v - horizon) / (1 - horizon), size = 0.02 + deep * 0.16;
                    double wave = Math.Sin((v - horizon) / size * 6 + Math.Sin(u * 14 + seconds * 1.7) * 1.4 + seconds * 2.6) * 0.5 + DrawnPictures.Rough(u * 18 - seconds * 0.8, v * 46 + seconds * 0.9, 9) - 0.5;
                    double glitter = Math.Clamp(wave * 1.6 - 0.35, 0, 1) * Math.Exp(-Math.Abs(u - 0.62) * 5.5) * 1.2;
                    (r, g, b) = (18 + 40 * wave + 30 * (1 - deep), 74 + 60 * wave + 20 * (1 - deep), 110 + 60 * wave);
                    (r, g, b) = (r + 230 * glitter, g + 150 * glitter, b + 60 * glitter);
                }
                int o = (y * w + x) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(r, 0, 255), 255);
            }
        });
        return px;
    }
}
