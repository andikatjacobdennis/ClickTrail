namespace ClickTrail.Core.Video;

/// <summary>The blocks of a system: servers, racks, disks, clouds and buildings, plain enough to stand small in a picture.</summary>
internal static class SolidBlocks
{
    private const string Dark = "#0B1220", Pane = "#8FC1F0", On = "#36D399", Busy = "#FBBF24";

    public static bool Is(SolidForm form) => form is SolidForm.Server or SolidForm.Rack or SolidForm.Disk or SolidForm.Cloud or SolidForm.Building;

    /// <summary>What they look like when they are only measured: the box or the round around them.</summary>
    public static SolidMesh Room(SolidForm form, double[] m) => form switch
    {
        SolidForm.Disk => SolidShapes.Cylinder(m[0], m[1], 0),
        SolidForm.Cloud => Cloud(m[0]),
        _ => SolidShapes.Box(m[0], m[1], m[2], 0),
    };

    public static SolidMesh Of(SolidForm form, double[] m, bool soft) => form switch
    {
        SolidForm.Server => Server(m[0], m[1], m[2], soft),
        SolidForm.Rack => Rack(m[0], m[1], m[2], soft),
        SolidForm.Disk => Disk(m[0], m[1]),
        SolidForm.Cloud => Cloud(m[0]),
        _ => Building(m[0], m[1], m[2], soft),
    };

    /// <summary>A flat piece just before the front of something, facing the viewer.</summary>
    private static void Panel(MeshMaker m, double x0, double x1, double z0, double z1, double y, bool edge = true)
    {
        V3[] way = { new(x0, y, z0), new(x1, y, z0), new(x1, y, z1), new(x0, y, z1) };
        m.Face(way, -V3.Away);
        if (edge) m.Edge(way, closed: true, guide: true);
    }

    /// <summary>One slim machine: a dark front with slots for its disks and two lights.</summary>
    private static void Front(MeshMaker m, double w, double h, double z, double y, int number)
    {
        double x = w / 2, z0 = z - h / 2, z1 = z + h / 2;
        m.Paint(Dark, 0.62);
        Panel(m, -x * 0.94, x * 0.94, z0 + h * 0.12, z1 - h * 0.12, y);
        m.Paint("#FFFFFF", 0.22);
        int slots = Math.Clamp((int)Math.Round(w / h * 1.5), 3, 8);
        double from = -x * 0.86, to = x * 0.52, each = (to - from) / slots;
        for (int k = 0; k < slots; k++) Panel(m, from + each * (k + 0.12), from + each * (k + 0.88), z0 + h * 0.27, z1 - h * 0.27, y - 0.004, false);
        double size = Math.Min(h * 0.13, w * 0.03);
        for (int k = 0; k < 2; k++)
        {
            m.Paint(k == 0 || number % 3 == 1 ? On : Busy, 1);
            double at = x * (0.66 + 0.15 * k);
            m.Face(Enumerable.Range(0, 20).Select(c => new V3(at + size * Math.Cos(c * Math.PI / 10), y - 0.005, z + size * Math.Sin(c * Math.PI / 10))).ToList(), -V3.Away);
        }
        m.Paint(null);
    }

    private static SolidMesh Server(double w, double d, double h, bool soft) => SolidShapes.Kept(SolidShapes.Key("server", w, d, h, soft ? 1 : 0), key =>
    {
        var m = new MeshMaker();
        m.Add(SolidShapes.Box(w, d, h, soft ? h * 0.05 : 0), Placing.Same);
        Front(m, w, h, 0, -d / 2 - 0.004, 0);
        return m.Done(key);
    });

    private static SolidMesh Rack(double w, double d, double h, bool soft) => SolidShapes.Kept(SolidShapes.Key("rack", w, d, h, soft ? 1 : 0), key =>
    {
        var m = new MeshMaker();
        m.Add(SolidShapes.Box(w, d, h, soft ? w * 0.02 : 0), Placing.Same);
        m.Paint(Dark, 0.75);
        Panel(m, -w * 0.45, w * 0.45, -h * 0.47, h * 0.47, -d / 2 - 0.003);
        m.Paint(null);
        int all = Math.Clamp((int)Math.Round(h / w * 4), 3, 14);
        double each = h * 0.92 / all, deep = d * 0.03;
        for (int k = 0; k < all; k++)
        {
            double z = -h * 0.46 + each * (k + 0.5);
            m.Add(SolidShapes.Box(w * 0.84, deep, each * 0.82, 0), Placing.Moved(new(0, -d / 2 - deep / 2, z)), guide: true);
            Front(m, w * 0.84, each * 0.82, z, -d / 2 - deep - 0.004, k);
        }
        return m.Done(key);
    });

    /// <summary>Three thick discs one upon the other, as data is drawn.</summary>
    private static SolidMesh Disk(double r, double h) => SolidShapes.Kept(SolidShapes.Key("disk", r, h), key =>
    {
        var m = new MeshMaker();
        double gap = h * 0.055, each = (h - 2 * gap) / 3, round = each * 0.12, inner = r * 0.93;
        var pieces = new List<IReadOnlyList<Rim>>();
        for (int k = 0; k < 3; k++)
        {
            double z0 = -h / 2 + k * (each + gap), z1 = z0 + each;
            pieces.Add(new Rim[] { new(k == 0 ? 0 : inner, z0), new(r - round, z0) });
            pieces.Add(Rim.Arc(r - round, z0 + round, round, -90, 0, 6));
            pieces.Add(new Rim[] { new(r, z0 + round), new(r, z1 - round) });
            pieces.Add(Rim.Arc(r - round, z1 - round, round, 0, 90, 6));
            pieces.Add(new Rim[] { new(r - round, z1), new(k == 2 ? 0 : inner, z1) });
            if (k < 2) pieces.Add(new Rim[] { new(inner, z1), new(inner, z1 + gap) });
        }
        m.Lathe(pieces, 96, edges: false);
        foreach (double z in new[] { -h / 2, h / 2 }) m.Edge(Enumerable.Range(0, 96).Select(k => new V3((r - round) * Math.Cos(k * Math.PI / 48), (r - round) * Math.Sin(k * Math.PI / 48), z)).ToList(), closed: true);
        return m.Done(key, bent: true);
    });

    /// <summary>A heap of balls with a flat foot, as one skin, so that no lines are seen where they meet.</summary>
    private static SolidMesh Cloud(double w) => SolidShapes.Kept(SolidShapes.Key("cloud", w), key =>
    {
        // The balls, for a cloud of about 2 wide.
        var balls = new (V3 At, double R)[] { (new(-0.58, 0, -0.06), 0.40), (new(-0.20, 0.02, 0.20), 0.50), (new(0.28, -0.02, 0.12), 0.46), (new(0.66, 0, -0.10), 0.34), (new(0.04, -0.26, -0.08), 0.42), (new(0.04, 0.26, -0.08), 0.42) };
        const double foot = -0.36, soft = 0.055;
        // Along a way from the middle: how far out the skin is. The balls run into one another softly.
        static double Skin(V3 p, (V3 At, double R)[] all)
        {
            double sum = 0;
            foreach (var (at, r) in all) sum += Math.Exp(-((p - at).Length - r) / soft);
            return -soft * Math.Log(sum);
        }
        double Far(V3 way)
        {
            double lo = 0, hi = 2;
            for (int k = 0; k < 40; k++) { double mid = (lo + hi) / 2; if (Skin(way * mid, balls) < 0) lo = mid; else hi = mid; }
            return way.Z < 0 ? Math.Min(lo, foot / way.Z) : lo;
        }
        const int around = 160, down = 90;
        var m = new MeshMaker();
        double k_ = w / 2;
        for (int j = 0; j <= down; j++)
            for (int i = 0; i <= around; i++)
            {
                double a = Math.PI * j / down, b = 2 * Math.PI * i / around;
                V3 way = new(Math.Sin(a) * Math.Cos(b), Math.Sin(a) * Math.Sin(b), Math.Cos(a));
                V3 p = way * Far(way);
                bool flat = p.Z <= foot + 1e-6;
                const double e = 1e-4;
                V3 n = flat ? -V3.Up : new V3(Skin(p + V3.Right * e, balls) - Skin(p - V3.Right * e, balls), Skin(p + V3.Away * e, balls) - Skin(p - V3.Away * e, balls), Skin(p + V3.Up * e, balls) - Skin(p - V3.Up * e, balls)).Unit;
                m.Point(p * k_, n, i / (double)around, j / (double)down);
            }
        for (int j = 0; j < down; j++) for (int i = 0; i < around; i++) { int a = j * (around + 1) + i, b = a + around + 1; m.Triangle(a, b, b + 1); m.Triangle(a, b + 1, a + 1); }
        return m.Done(key, bent: true);
    });

    /// <summary>Walls with rows of windows, a door and a roof.</summary>
    private static SolidMesh Building(double w, double d, double h, bool soft) => SolidShapes.Kept(SolidShapes.Key("building", w, d, h, soft ? 1 : 0), key =>
    {
        var m = new MeshMaker();
        double roof = Math.Min(h * 0.045, 0.14), over = Math.Min(w, d) * 0.03, wall = h - roof;
        m.Add(SolidShapes.Box(w, d, wall, 0), Placing.Moved(new(0, 0, -roof / 2)));
        m.Paint(Dark, 0.35);
        m.Add(SolidShapes.Box(w + 2 * over, d + 2 * over, roof, 0), Placing.Moved(new(0, 0, h / 2 - roof / 2)));
        double pane = Math.Max(0.34, Math.Min(w, h) / 6), low = -h / 2 + Math.Min(wall * 0.24, pane * 1.35);
        int rows = Math.Max(1, (int)Math.Round((h / 2 - roof - low) / (pane * 1.25)));
        double up = (h / 2 - roof - low) / rows;
        for (int side = 0; side < 4; side++)
        {
            m.At(Placing.Turned(V3.Up, 90 * side));
            double wide = side % 2 == 0 ? w : d, y = -(side % 2 == 0 ? d : w) / 2 - 0.004;
            int across = Math.Max(1, (int)Math.Round(wide * 0.9 / (pane * 1.25)));
            double each = wide * 0.9 / across;
            m.Paint(Pane, 0.92);
            for (int r = 0; r < rows; r++) for (int c = 0; c < across; c++) { double x = -wide * 0.45 + each * (c + 0.5), z = low + up * (r + 0.5); Panel(m, x - each * 0.33, x + each * 0.33, z - up * 0.31, z + up * 0.31, y); }
            if (side == 0) { m.Paint(Dark, 0.7); Panel(m, -pane * 0.42, pane * 0.42, -h / 2, -h / 2 + Math.Min(wall * 0.2, pane * 1.15), y); }
        }
        m.At(null);
        return m.Done(key);
    });
}
