namespace ClickTrail.Windows;

/// <summary>Pictures seen in perspective: a flat picture pulled onto any four corners, and a slanted one pulled square.</summary>
internal static class PerspectiveWarp
{
    /// <summary>
    /// The picture placed on four corners (its top left, top right, bottom right and bottom left, in pixels of the target),
    /// on a clear ground. Premultiplied BGRA.
    /// </summary>
    public static byte[] Into(byte[] from, int fw, int fh, (double X, double Y)[] corners, int w, int h)
    {
        // From the target back to the picture.
        var back = Inverse(SquareTo(corners));
        var to = new byte[w * h * 4];
        if (back is null) return to;
        // u and v run over the picture's pixels: 0 to fw and 0 to fh.
        var m = back.Value;
        m = new Projection(m.A * fw, m.B * fw, m.C * fw, m.D * fh, m.E * fh, m.F * fh, m.G, m.H, m.I);
        // Only the rows and columns the corners span.
        int y0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.Y))), y1 = Math.Min(h, (int)Math.Ceiling(corners.Max(c => c.Y)));
        int x0 = Math.Max(0, (int)Math.Floor(corners.Min(c => c.X))), x1 = Math.Min(w, (int)Math.Ceiling(corners.Max(c => c.X)));
        Warp(from, fw, fh, m, to, w, x0, x1, y0, y1);
        return to;
    }

    /// <summary>The part of a picture inside four corners (in the picture's pixels), pulled square to the size given.</summary>
    public static byte[] Square(byte[] from, int fw, int fh, (double X, double Y)[] corners, int w, int h)
    {
        var to = new byte[w * h * 4];
        var m = SquareTo(corners);
        // The unit square to the target's pixels.
        m = new Projection(m.A / w, m.B / h, m.C, m.D / w, m.E / h, m.F, m.G / w, m.H / h, m.I);
        Warp(from, fw, fh, m, to, w, 0, w, 0, h);
        return to;
    }

    private readonly record struct Projection(double A, double B, double C, double D, double E, double F, double G, double H, double I);

    private static void Warp(byte[] from, int fw, int fh, Projection m, byte[] to, int w, int x0, int x1, int y0, int y1)
    {
        Parallel.For(y0, y1, y =>
        {
            for (int x = x0; x < x1; x++)
            {
                double px = x + 0.5, py = y + 0.5, d = m.G * px + m.H * py + m.I;
                if (d <= 1e-9) continue;
                double u = (m.A * px + m.B * py + m.C) / d, v = (m.D * px + m.E * py + m.F) / d;
                if (u < -1 || v < -1 || u > fw + 1 || v > fh + 1) continue;
                // How many of the picture's pixels one of the target's covers, across and down: that many are averaged.
                double ux = (m.A - u * m.G) / d, uy = (m.B - u * m.H) / d, vx = (m.D - v * m.G) / d, vy = (m.E - v * m.H) / d;
                int nx = Math.Clamp((int)Math.Ceiling(Math.Sqrt(ux * ux + vx * vx) - 0.15), 1, 6), ny = Math.Clamp((int)Math.Ceiling(Math.Sqrt(uy * uy + vy * vy) - 0.15), 1, 6);
                double b = 0, g = 0, r = 0, a = 0;
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        double ox = (i + 0.5) / nx - 0.5, oy = (j + 0.5) / ny - 0.5;
                        Add(u + ux * ox + uy * oy - 0.5, v + vx * ox + vy * oy - 0.5);
                    }
                double k = 1.0 / (nx * ny);
                int o = (y * w + x) * 4;
                to[o] = (byte)(b * k + 0.5); to[o + 1] = (byte)(g * k + 0.5); to[o + 2] = (byte)(r * k + 0.5); to[o + 3] = (byte)(a * k + 0.5);

                void Add(double su, double sv)
                {
                    int iu = (int)Math.Floor(su), iv = (int)Math.Floor(sv);
                    double fu = su - iu, fv = sv - iv;
                    One(iu, iv, (1 - fu) * (1 - fv)); One(iu + 1, iv, fu * (1 - fv)); One(iu, iv + 1, (1 - fu) * fv); One(iu + 1, iv + 1, fu * fv);
                }
                void One(int iu, int iv, double share)
                {
                    if (iu < 0 || iv < 0 || iu >= fw || iv >= fh || share <= 0) return;
                    int q = (iv * fw + iu) * 4;
                    b += from[q] * share; g += from[q + 1] * share; r += from[q + 2] * share; a += from[q + 3] * share;
                }
            }
        });
    }

    /// <summary>The projection that takes the unit square onto four corners (in order round it, from its top left).</summary>
    private static Projection SquareTo((double X, double Y)[] c)
    {
        double dx1 = c[1].X - c[2].X, dx2 = c[3].X - c[2].X, sx = c[0].X - c[1].X + c[2].X - c[3].X;
        double dy1 = c[1].Y - c[2].Y, dy2 = c[3].Y - c[2].Y, sy = c[0].Y - c[1].Y + c[2].Y - c[3].Y;
        double g = 0, h = 0, det = dx1 * dy2 - dx2 * dy1;
        if ((Math.Abs(sx) > 1e-9 || Math.Abs(sy) > 1e-9) && Math.Abs(det) > 1e-12)
        {
            g = (sx * dy2 - dx2 * sy) / det;
            h = (dx1 * sy - sx * dy1) / det;
        }
        return new Projection(c[1].X - c[0].X + g * c[1].X, c[3].X - c[0].X + h * c[3].X, c[0].X,
            c[1].Y - c[0].Y + g * c[1].Y, c[3].Y - c[0].Y + h * c[3].Y, c[0].Y, g, h, 1);
    }

    private static Projection? Inverse(Projection m)
    {
        double a = m.E * m.I - m.F * m.H, b = m.C * m.H - m.B * m.I, c = m.B * m.F - m.C * m.E;
        double d = m.F * m.G - m.D * m.I, e = m.A * m.I - m.C * m.G, f = m.C * m.D - m.A * m.F;
        double g = m.D * m.H - m.E * m.G, h = m.B * m.G - m.A * m.H, i = m.A * m.E - m.B * m.D;
        double det = m.A * a + m.B * d + m.C * g;
        if (Math.Abs(det) < 1e-12) return null;
        // Divided by the determinant, so what lies in front of the camera has a bottom line above 0.
        return new Projection(a / det, b / det, c / det, d / det, e / det, f / det, g / det, h / det, i / det);
    }
}
