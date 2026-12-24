using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Tests;

/// <summary>Model and picture files that are made by code: nothing is downloaded, and every number in them is known.</summary>
internal static class ModelSamples
{
    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    private static string In(string folder, string name) { Directory.CreateDirectory(folder); return Path.Combine(folder, name); }

    // ------------------------------------------------------------------ pictures

    /// <summary>A picture whose colours come from a rule: across and down from 0 to 1.</summary>
    public static string Picture(string folder, string name, int w, int h, Func<double, double, (double R, double G, double B)> colour)
    {
        var points = new byte[w * h * 3];
        for (int y = 0, k = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = colour((x + 0.5) / w, (y + 0.5) / h);
                foreach (double v in new[] { r, g, b }) points[k++] = (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
            }
        BitmapEncoder how = name.EndsWith(".png", StringComparison.Ordinal) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
        how.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, points, w * 3)));
        string path = In(folder, name);
        using var file = File.Create(path);
        how.Save(file);
        return path;
    }

    /// <summary>A wall of bricks: its colours, and how it stands out.</summary>
    public static (string Colours, string Heights) Bricks(string folder)
    {
        static (bool Joint, int Row, int One, double Edge) At(double x, double y)
        {
            double v = y * 6, u = x * 4 + ((int)v % 2) * 0.5;
            double du = Math.Min(u - Math.Floor(u), Math.Ceiling(u) - u) / 0.05, dv = Math.Min(v - Math.Floor(v), Math.Ceiling(v) - v) / 0.09, edge = Math.Min(du, dv);
            return (edge < 1, (int)v, (int)Math.Floor(u) % 4, edge);
        }
        string colours = Picture(folder, "bricks.png", 512, 384, (x, y) => { var (joint, row, one, _) = At(x, y); double shade = 0.86 + 0.14 * (row * 7 % 5 + one * 3 % 4) / 7.0; return joint ? (0.80, 0.77, 0.72) : (0.70 * shade, 0.34 * shade, 0.26 * shade); });
        string heights = Picture(folder, "bricks-height.png", 512, 384, (x, y) => { double h = Math.Clamp(At(x, y).Edge - 0.6, 0, 1); return (h, h, h); });
        return (colours, heights);
    }

    /// <summary>Round bumps as a normal map: green up.</summary>
    public static string Bumps(string folder) => Picture(folder, "bumps.png", 256, 256, (x, y) =>
    {
        double u = x * 4 % 1 * 2 - 1, v = y * 4 % 1 * 2 - 1, r = Math.Sqrt(u * u + v * v) / 0.8, slope = r < 1 ? Math.Sin(r * Math.PI) * 0.9 : 0, l = Math.Sqrt(u * u + v * v) + 1e-9;
        double nx = u / l * slope, ny = -v / l * slope, nz = 1 / Math.Sqrt(1 + nx * nx + ny * ny);
        return (nx * nz * 0.5 + 0.5, ny * nz * 0.5 + 0.5, nz * 0.5 + 0.5);
    });

    /// <summary>A room as light: bright windows on one side, a warm floor, a grey ceiling. An .hdr file, packed line by line or not.</summary>
    public static string Room(string folder, string name = "room.hdr", bool packed = true, int w = 256, int h = 128)
    {
        using var file = File.Create(In(folder, name));
        file.Write(Encoding.ASCII.GetBytes($"#?RADIANCE\n# made by code\nFORMAT=32-bit_rle_rgbe\n\n-Y {h} +X {w}\n"));
        for (int y = 0; y < h; y++)
        {
            var line = new byte[w * 4];
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = RoomAt((x + 0.5) / w, (y + 0.5) / h);
                double most = Math.Max(r, Math.Max(g, b));
                int e = most < 1e-9 ? 0 : (int)Math.Floor(Math.Log2(most)) + 1;
                double k = Math.Pow(2, -e) * 256;
                (line[x * 4], line[x * 4 + 1], line[x * 4 + 2], line[x * 4 + 3]) = ((byte)(r * k), (byte)(g * k), (byte)(b * k), (byte)(most < 1e-9 ? 0 : e + 128));
            }
            if (!packed) { file.Write(line); continue; }
            file.Write(new byte[] { 2, 2, (byte)(w >> 8), (byte)(w & 255) });
            for (int c = 0; c < 4; c++)
                for (int x = 0; x < w;)
                {
                    int run = 1;
                    while (x + run < w && run < 127 && line[(x + run) * 4 + c] == line[x * 4 + c]) run++;
                    if (run > 3) { file.WriteByte((byte)(128 + run)); file.WriteByte(line[x * 4 + c]); x += run; continue; }
                    int one = 1;
                    while (x + one < w && one < 100 && !(x + one + 3 < w && line[(x + one) * 4 + c] == line[(x + one + 1) * 4 + c] && line[(x + one) * 4 + c] == line[(x + one + 2) * 4 + c] && line[(x + one) * 4 + c] == line[(x + one + 3) * 4 + c])) one++;
                    file.WriteByte((byte)one);
                    for (int k = 0; k < one; k++) file.WriteByte(line[(x + k) * 4 + c]);
                    x += one;
                }
        }
        return file.Name;
    }

    /// <summary>The light of that room: two windows to the left, u about 0.2.</summary>
    public static (double R, double G, double B) RoomAt(double u, double v)
    {
        bool pane = v is > 0.24 and < 0.44 && (u is > 0.13 and < 0.19 || u is > 0.21 and < 0.27);
        if (pane) return (14, 15, 17);
        if (v > 0.62) return (0.34, 0.25, 0.18);
        if (v < 0.16) return (0.6, 0.6, 0.6);
        return (0.45, 0.44, 0.42);
    }

    // ------------------------------------------------------------------ OBJ: a gear wheel

    public const int Teeth = 12;

    /// <summary>A gear wheel of steel with a hub of brass: OBJ with its MTL file. It stands upright, as things in such files do (y is up).</summary>
    public static string Gear(string folder)
    {
        File.WriteAllText(In(folder, "gear.mtl"), "# two metals\nnewmtl steel\nKd 0.62 0.65 0.70\nKs 0.9 0.9 0.9\nNs 220\nPm 1\nPr 0.35\n\nnewmtl brass\nKd 0.79 0.58 0.24\nPm 1.0\nPr 0.28\n");
        var o = new StringBuilder("# a gear wheel, made by code\nmtllib gear.mtl\n");
        int points = 0;
        void V(double x, double y, double z) { o.Append("v ").Append(F(x)).Append(' ').Append(F(y)).Append(' ').Append(F(z)).Append('\n'); points++; }
        void Ring(string part, string material, IReadOnlyList<(double R, double A)> outer, double hole, double half)
        {
            int n = outer.Count, first = points + 1;
            foreach (double z in new[] { half, -half })
            {
                foreach (var (r, a) in outer) V(r * Math.Cos(a), r * Math.Sin(a), z);
                foreach (var (_, a) in outer) V(hole * Math.Cos(a), hole * Math.Sin(a), z);
            }
            o.Append("g ").Append(part).Append("\nusemtl ").Append(material).Append("\ns off\n");
            for (int k = 0; k < n; k++)
            {
                int j = (k + 1) % n, a = first + k, b = first + j, c = first + n + j, d = first + n + k, back = 2 * n;
                o.Append($"f {a} {b} {c} {d}\n");                                    // front
                o.Append($"f {d + back} {c + back} {b + back} {a + back}\n");        // back
                o.Append($"f {a + back} {b + back} {b} {a}\n");                      // outside
                o.Append($"f {d} {c} {c + back} {d + back}\n");                      // the hole
            }
        }
        var teeth = new List<(double, double)>();
        for (int t = 0; t < Teeth; t++)
            foreach (var (r, s) in new[] { (0.80, 0.0), (0.80, 0.24), (1.0, 0.36), (1.0, 0.64), (0.80, 0.76) }) teeth.Add((r, (t + s) * 2 * Math.PI / Teeth));
        Ring("wheel", "steel", teeth, 0.24, 0.16);
        Ring("hub", "brass", Enumerable.Range(0, 48).Select(k => (0.24, k * 2 * Math.PI / 48)).ToList(), 0.12, 0.26);
        string path = In(folder, "gear.obj");
        File.WriteAllText(path, o.ToString());
        return path;
    }

    // ------------------------------------------------------------------ STL: a chess piece, turned from a curve

    /// <summary>The curve of a pawn: how far from its middle, how high.</summary>
    public static readonly IReadOnlyList<(double R, double Z)> Pawn = PawnCurve();

    private static List<(double, double)> PawnCurve()
    {
        var p = new List<(double, double)> { (0, 0), (0.62, 0), (0.66, 0.05), (0.66, 0.16), (0.60, 0.22), (0.52, 0.26), (0.50, 0.32) };
        for (int k = 1; k <= 10; k++) { double t = k / 10.0; p.Add((0.50 - 0.30 * Math.Pow(t, 0.6), 0.32 + 0.70 * t)); }
        p.AddRange(new[] { (0.36, 1.06), (0.37, 1.11), (0.22, 1.16) });
        for (int k = 1; k <= 14; k++) { double a = -0.93 + (Math.PI / 2 + 0.93) * k / 14; p.Add((k == 14 ? 0 : 0.30 * Math.Cos(a), 1.40 + 0.30 * Math.Sin(a))); }
        return p;
    }

    /// <summary>The triangles of a curve that is turned round the z axis, the outside to the outside.</summary>
    public static IEnumerable<(V3 A, V3 B, V3 C)> Turned(IReadOnlyList<(double R, double Z)> curve, int round)
    {
        V3 At(int k, int a) => new(curve[k].R * Math.Cos(a * 2 * Math.PI / round), curve[k].R * Math.Sin(a * 2 * Math.PI / round), curve[k].Z);
        for (int k = 1; k < curve.Count; k++)
            for (int a = 0; a < round; a++)
            {
                V3 p = At(k - 1, a), q = At(k - 1, a + 1), r = At(k, a + 1), s = At(k, a);
                if (curve[k - 1].R > 0) yield return (p, q, r);
                if (curve[k].R > 0) yield return (p, r, s);
            }
    }

    /// <summary>A pawn as an STL file, in letters or in bytes.</summary>
    public static string Chess(string folder, bool text = false, int round = 48)
    {
        var all = Turned(Pawn, round).ToList();
        string path = In(folder, text ? "pawn-text.stl" : "pawn.stl");
        if (text)
        {
            var o = new StringBuilder("solid pawn\n");
            foreach (var (a, b, c) in all)
            {
                V3 n = (b - a).Cross(c - a).Unit;
                o.Append($"  facet normal {F(n.X)} {F(n.Y)} {F(n.Z)}\n    outer loop\n");
                foreach (var p in new[] { a, b, c }) o.Append($"      vertex {F(p.X)} {F(p.Y)} {F(p.Z)}\n");
                o.Append("    endloop\n  endfacet\n");
            }
            File.WriteAllText(path, o.Append("endsolid pawn\n").ToString());
            return path;
        }
        using var file = File.Create(path);
        using var w = new BinaryWriter(file);
        // Many such files begin with "solid" although they are in bytes.
        w.Write(Encoding.ASCII.GetBytes("solid made by code".PadRight(80)));
        w.Write(all.Count);
        foreach (var (a, b, c) in all)
        {
            V3 n = (b - a).Cross(c - a).Unit;
            foreach (var p in new[] { n, a, b, c }) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
            w.Write((short)0);
        }
        return path;
    }

    // ------------------------------------------------------------------ PLY: a cup with colours

    /// <summary>A cup with a blue band and a handle: PLY with a colour at each point, in letters or in bytes.</summary>
    public static string Cup(string folder, string how = "binary_little_endian")
    {
        var points = new List<(V3 P, byte R, byte G, byte B)>();
        var faces = new List<int[]>();
        var curve = new (double R, double Z)[] { (0, 0), (0.42, 0), (0.46, 0.03), (0.50, 0.30), (0.52, 0.42), (0.55, 0.72), (0.56, 0.86), (0.57, 1.0), (0.555, 1.02), (0.53, 1.0), (0.50, 0.72), (0.46, 0.30), (0.40, 0.08), (0, 0.06) };
        const int round = 48;
        for (int k = 0; k < curve.Length; k++)
            for (int a = 0; a < round; a++)
            {
                double w = a * 2 * Math.PI / round;
                bool band = k is 4 or 5;
                points.Add((new(curve[k].R * Math.Cos(w), curve[k].R * Math.Sin(w), curve[k].Z), band ? (byte)37 : (byte)242, band ? (byte)99 : (byte)240, band ? (byte)200 : (byte)234));
            }
        for (int k = 1; k < curve.Length; k++) for (int a = 0; a < round; a++) faces.Add(new[] { (k - 1) * round + a, (k - 1) * round + (a + 1) % round, k * round + (a + 1) % round, k * round + a });
        int first = points.Count;
        const int along = 20, across = 12;
        for (int k = 0; k <= along; k++)
            for (int c = 0; c < across; c++)
            {
                double s = -0.42 * Math.PI + 0.84 * Math.PI * k / along, w = c * 2 * Math.PI / across, r = 0.28 + 0.06 * Math.Cos(w);
                points.Add((new(0.46 + r * Math.Cos(s) * 1.05, 0.055 * Math.Sin(w), 0.52 + r * Math.Sin(s)), 242, 240, 234));
            }
        for (int k = 0; k < along; k++) for (int c = 0; c < across; c++) faces.Add(new[] { first + k * across + c, first + k * across + (c + 1) % across, first + (k + 1) * across + (c + 1) % across, first + (k + 1) * across + c }.Reverse().ToArray());
        string path = In(folder, $"cup{(how == "ascii" ? "-text" : how == "binary_big_endian" ? "-big" : "")}.ply");
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes($"ply\nformat {how} 1.0\ncomment made by code\nelement vertex {points.Count}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nelement face {faces.Count}\nproperty list uchar int vertex_indices\nend_header\n"));
        if (how == "ascii")
        {
            foreach (var (p, r, g, b) in points) file.Write(Encoding.ASCII.GetBytes($"{F(p.X)} {F(p.Y)} {F(p.Z)} {r} {g} {b}\n"));
            foreach (var f in faces) file.Write(Encoding.ASCII.GetBytes($"{f.Length} {string.Join(' ', f)}\n"));
            return path;
        }
        Span<byte> four = stackalloc byte[4];
        void Float(Span<byte> to, double v) { if (how == "binary_big_endian") BinaryPrimitives.WriteSingleBigEndian(to, (float)v); else BinaryPrimitives.WriteSingleLittleEndian(to, (float)v); }
        foreach (var (p, r, g, b) in points)
        {
            foreach (double v in new[] { p.X, p.Y, p.Z }) { Float(four, v); file.Write(four); }
            file.WriteByte(r); file.WriteByte(g); file.WriteByte(b);
        }
        foreach (var f in faces)
        {
            file.WriteByte((byte)f.Length);
            foreach (int v in f) { if (how == "binary_big_endian") BinaryPrimitives.WriteInt32BigEndian(four, v); else BinaryPrimitives.WriteInt32LittleEndian(four, v); file.Write(four); }
        }
        return path;
    }

    /// <summary>A ball with hills, of about so many triangles: to measure with.</summary>
    public static string Hills(string folder, int triangles)
    {
        int up = (int)Math.Round(Math.Sqrt(triangles / 4.0)), round = up * 2;
        string path = In(folder, $"hills-{triangles}.ply");
        using var file = new BufferedStream(File.Create(path), 1 << 20);
        file.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_little_endian 1.0\nelement vertex {(up + 1) * round}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nelement face {up * round}\nproperty list uchar int vertex_indices\nend_header\n"));
        Span<byte> four = stackalloc byte[4];
        for (int k = 0; k <= up; k++)
            for (int a = 0; a < round; a++)
            {
                double v = Math.PI * k / up, w = a * 2 * Math.PI / round, hill = 0.5 + 0.5 * Math.Sin(7 * w) * Math.Sin(5 * v) * Math.Sin(v), r = 1 + 0.16 * hill + 0.012 * Math.Sin(60 * w) * Math.Sin(48 * v) * Math.Sin(v);
                foreach (double x in new[] { r * Math.Sin(v) * Math.Cos(w), r * Math.Sin(v) * Math.Sin(w), -r * Math.Cos(v) }) { BinaryPrimitives.WriteSingleLittleEndian(four, (float)x); file.Write(four); }
                file.WriteByte((byte)(60 + 130 * hill)); file.WriteByte((byte)(120 + 60 * hill)); file.WriteByte((byte)(170 - 90 * hill));
            }
        for (int k = 0; k < up; k++)
            for (int a = 0; a < round; a++)
            {
                file.WriteByte(4);
                foreach (int v in new[] { k * round + a, k * round + (a + 1) % round, (k + 1) * round + (a + 1) % round, (k + 1) * round + a }) { BinaryPrimitives.WriteInt32LittleEndian(four, v); file.Write(four); }
            }
        return path;
    }

    // ------------------------------------------------------------------ glTF

    /// <summary>Puts a glTF file together: lists of numbers, meshes, nodes.</summary>
    private sealed class GltfMaker
    {
        private readonly List<byte> _data = new();
        private readonly JsonArray _views = new(), _lists = new(), _meshes = new(), _nodes = new(), _materials = new(), _textures = new(), _images = new();
        public JsonObject Root { get; } = new() { ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "made by code" } };

        private int View(byte[] bytes)
        {
            while (_data.Count % 4 != 0) _data.Add(0);
            _views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = _data.Count, ["byteLength"] = bytes.Length });
            _data.AddRange(bytes);
            return _views.Count - 1;
        }

        public int Floats(string type, IReadOnlyList<double> v)
        {
            int wide = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 16 };
            var bytes = new byte[v.Count * 4];
            for (int k = 0; k < v.Count; k++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(k * 4), (float)v[k]);
            _lists.Add(new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = 5126, ["count"] = v.Count / wide, ["type"] = type });
            return _lists.Count - 1;
        }

        public int Shorts(string type, IReadOnlyList<int> v)
        {
            var bytes = new byte[v.Count * 2];
            for (int k = 0; k < v.Count; k++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(k * 2), (ushort)v[k]);
            _lists.Add(new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = 5123, ["count"] = v.Count / (type == "SCALAR" ? 1 : 4), ["type"] = type });
            return _lists.Count - 1;
        }

        public int Texture(string path, bool inside)
        {
            _images.Add(inside ? new JsonObject { ["bufferView"] = View(File.ReadAllBytes(path)), ["mimeType"] = "image/png", ["name"] = Path.GetFileNameWithoutExtension(path) } : new JsonObject { ["uri"] = Path.GetFileName(path) });
            _textures.Add(new JsonObject { ["source"] = _images.Count - 1 });
            return _textures.Count - 1;
        }

        public int Material(JsonObject m) { _materials.Add(m); return _materials.Count - 1; }

        public int Mesh(string name, JsonObject attributes, int faces, int material)
        {
            _meshes.Add(new JsonObject { ["name"] = name, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = faces, ["material"] = material }) });
            return _meshes.Count - 1;
        }

        /// <summary>A mesh of flat faces, each with its own corners, and a picture that covers so much of each.</summary>
        public int Flat(string name, IEnumerable<V3[]> faces, int material, double large = 1)
        {
            List<double> places = new(), ways = new(), on = new();
            var corners = new List<int>();
            foreach (var f in faces)
            {
                V3 n = (f[1] - f[0]).Cross(f[2] - f[0]).Unit, x = (f[1] - f[0]).Unit, y = n.Cross(x);
                int first = places.Count / 3;
                foreach (var p in f) { places.AddRange(new[] { p.X, p.Y, p.Z }); ways.AddRange(new[] { n.X, n.Y, n.Z }); on.AddRange(new[] { (p - f[0]).Dot(x) / large, 1 - (p - f[0]).Dot(y) / large }); }
                for (int k = 2; k < f.Length; k++) corners.AddRange(new[] { first, first + k - 1, first + k });
            }
            return Mesh(name, new JsonObject { ["POSITION"] = Floats("VEC3", places), ["NORMAL"] = Floats("VEC3", ways), ["TEXCOORD_0"] = Floats("VEC2", on) }, Shorts("SCALAR", corners), material);
        }

        public int Node(JsonObject n) { _nodes.Add(n); return _nodes.Count - 1; }

        public string Save(string path, int root)
        {
            Root["scene"] = 0;
            Root["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(root) });
            foreach (var (name, list) in new[] { ("nodes", _nodes), ("meshes", _meshes), ("materials", _materials), ("textures", _textures), ("images", _images), ("accessors", _lists), ("bufferViews", _views) }) if (list.Count > 0) Root[name] = list;
            while (_data.Count % 4 != 0) _data.Add(0);
            if (path.EndsWith(".gltf", StringComparison.Ordinal))
            {
                string beside = Path.GetFileNameWithoutExtension(path) + ".bin";
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, beside), _data.ToArray());
                Root["buffers"] = new JsonArray(new JsonObject { ["uri"] = beside, ["byteLength"] = _data.Count });
                File.WriteAllText(path, Root.ToJsonString());
                return path;
            }
            Root["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = _data.Count });
            var json = Encoding.UTF8.GetBytes(Root.ToJsonString()).ToList();
            while (json.Count % 4 != 0) json.Add(32);
            using var w = new BinaryWriter(File.Create(path));
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + json.Count + 8 + _data.Count));
            w.Write((uint)json.Count); w.Write(0x4E4F534Au); w.Write(json.ToArray());
            w.Write((uint)_data.Count); w.Write(0x004E4942u); w.Write(_data.ToArray());
            return path;
        }
    }

    private static IEnumerable<V3[]> Box(V3 low, V3 high, bool open = false)
    {
        V3 P(int k) => new((k & 1) == 0 ? low.X : high.X, (k & 2) == 0 ? low.Y : high.Y, (k & 4) == 0 ? low.Z : high.Z);
        // Seen from outside against the clock: front (+z), back, right, left, top, bottom; y is up.
        foreach (var f in new[] { new[] { 4, 5, 7, 6 }, new[] { 1, 0, 2, 3 }, new[] { 5, 1, 3, 7 }, new[] { 0, 4, 6, 2 }, new[] { 6, 7, 3, 2 }, new[] { 0, 1, 5, 4 } }.Take(open ? 4 : 6)) yield return f.Select(P).ToArray();
    }

    private static JsonObject Stuff(string name, double r, double g, double b, double rough = 0.8, double metal = 0, int picture = -1, JsonObject? more = null)
    {
        var p = new JsonObject { ["baseColorFactor"] = new JsonArray(r, g, b, 1), ["metallicFactor"] = metal, ["roughnessFactor"] = rough };
        if (picture >= 0) p["baseColorTexture"] = new JsonObject { ["index"] = picture };
        var m = new JsonObject { ["name"] = name, ["pbrMetallicRoughness"] = p };
        foreach (var (key, value) in more ?? new()) m[key] = value?.DeepClone();
        return m;
    }

    public static readonly string[] HouseParts = { "walls", "roof", "door", "chimney", "window_left", "window_right" };

    /// <summary>A small house of six parts with names, walls of bricks from a picture, and windows that glow. As a .gltf with files beside it, or all in one .glb.</summary>
    public static string House(string folder, bool inside = false)
    {
        var (bricks, _) = Bricks(folder);
        var g = new GltfMaker();
        int wall = g.Material(Stuff("brick", 1, 1, 1, 0.9, 0, g.Texture(bricks, inside))), roof = g.Material(Stuff("tiles", 0.10, 0.13, 0.20, 0.7)), door = g.Material(Stuff("wood", 0.05, 0.22, 0.16, 0.5)),
            stack = g.Material(Stuff("stone", 0.36, 0.33, 0.30, 0.95)), glow = g.Material(Stuff("glow", 0.9, 0.7, 0.3, 0.4, 0, -1, new JsonObject { ["emissiveFactor"] = new JsonArray(1, 0.62, 0.22) }));
        const double w = 1.2, d = 0.9, h = 1.3, top = 2.2;
        // The walls with both gables.
        var walls = new List<V3[]>
        {
            new V3[] { new(-w, 0, d), new(w, 0, d), new(w, h, d), new(-w, h, d) }, new V3[] { new(w, 0, -d), new(-w, 0, -d), new(-w, h, -d), new(w, h, -d) },
            new V3[] { new(w, 0, d), new(w, 0, -d), new(w, h, -d), new(w, top, 0), new(w, h, d) }, new V3[] { new(-w, 0, -d), new(-w, 0, d), new(-w, h, d), new(-w, top, 0), new(-w, h, -d) },
            new V3[] { new(-w, 0, -d), new(w, 0, -d), new(w, 0, d), new(-w, 0, d) },
        };
        const double o = 0.16, lift = 0.02, thick = 0.09;
        double slope = (top - h) / d, ey = h - o * slope + lift, ez = d + o;
        var tiles = new List<V3[]>();
        foreach (double s in new[] { 1.0, -1.0 })
        {
            V3 a = new(-w - o, ey, s * ez), b = new(w + o, ey, s * ez), c = new(w + o, top + lift, 0), e = new(-w - o, top + lift, 0), up = new(0, thick * 1.35, 0);
            var side = new[] { new[] { a + up, b + up, c + up, e + up }, new[] { b, a, e, c }, new[] { a, b, b + up, a + up }, new[] { b, c, c + up, b + up }, new[] { e, a, a + up, e + up } };
            tiles.AddRange(s > 0 ? side : side.Select(f => f.Reverse().ToArray()));
        }
        int Part(string name, IEnumerable<V3[]> faces, int material, double large = 1, V3 at = default) =>
            g.Node(new JsonObject { ["name"] = name, ["mesh"] = g.Flat(name, faces, material, large), ["translation"] = new JsonArray(at.X, at.Y, at.Z) });
        var parts = new[]
        {
            Part("walls", walls, wall, 1.1), Part("roof", tiles, roof), Part("door", Box(new(-0.24, 0, 0), new(0.24, 0.86, 0.06)), door, 1, new(0, 0, d)),
            Part("chimney", Box(new(-0.15, 0, -0.15), new(0.15, 0.85, 0.15)), stack, 1, new(0.7, 1.75, -0.35)),
            Part("window_left", Box(new(-0.2, -0.2, 0), new(0.2, 0.2, 0.04)), glow, 1, new(-0.72, 0.75, d)), Part("window_right", Box(new(-0.2, -0.2, 0), new(0.2, 0.2, 0.04)), glow, 1, new(0.72, 0.75, d)),
        };
        int whole = g.Node(new JsonObject { ["name"] = "house", ["children"] = new JsonArray(parts.Select(k => (JsonNode)k!).ToArray()) });
        return g.Save(In(folder, inside ? "house.glb" : "house.gltf"), whole);
    }

    /// <summary>An arm of two halves, two high, that hangs on a shoulder and an elbow, with three movements: "bend" (the elbow a quarter turn in a second), "steps" and "curve".</summary>
    public static string Arm(string folder)
    {
        var g = new GltfMaker();
        List<double> places = new(), ways = new(), shares = new();
        List<int> joints = new(), faces = new();
        const int rings = 17, round = 16;
        for (int k = 0; k < rings; k++)
        {
            double y = k * 2.0 / (rings - 1), elbow = Math.Clamp((y - 0.75) / 0.5, 0, 1);
            for (int a = 0; a < round; a++)
            {
                double w = a * 2 * Math.PI / round;
                places.AddRange(new[] { 0.2 * Math.Cos(w), y, -0.2 * Math.Sin(w) });
                ways.AddRange(new[] { Math.Cos(w), 0, -Math.Sin(w) });
                joints.AddRange(new[] { 0, 1, 0, 0 });
                shares.AddRange(new[] { 1 - elbow, elbow, 0, 0 });
            }
        }
        for (int k = 1; k < rings; k++) for (int a = 0; a < round; a++) { int p = (k - 1) * round + a, q = (k - 1) * round + (a + 1) % round; faces.AddRange(new[] { p, q, q + round, p, q + round, p + round }); }
        int mesh = g.Mesh("arm", new JsonObject { ["POSITION"] = g.Floats("VEC3", places), ["NORMAL"] = g.Floats("VEC3", ways), ["JOINTS_0"] = g.Shorts("VEC4", joints), ["WEIGHTS_0"] = g.Floats("VEC4", shares) }, g.Shorts("SCALAR", faces), g.Material(Stuff("skin", 0.8, 0.5, 0.35)));
        int elbowNode = g.Node(new JsonObject { ["name"] = "elbow", ["translation"] = new JsonArray(0, 1, 0) }), shoulder = g.Node(new JsonObject { ["name"] = "shoulder", ["children"] = new JsonArray(elbowNode) });
        int body = g.Node(new JsonObject { ["name"] = "arm", ["mesh"] = mesh, ["skin"] = 0 }), whole = g.Node(new JsonObject { ["name"] = "figure", ["children"] = new JsonArray(shoulder, body) });
        static double[] Moved(double y) => new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, y, 0, 1 };
        g.Root["skins"] = new JsonArray(new JsonObject { ["joints"] = new JsonArray(shoulder, elbowNode), ["skeleton"] = shoulder, ["inverseBindMatrices"] = g.Floats("MAT4", Moved(0).Concat(Moved(-1)).ToArray()) });
        double r = Math.Sqrt(0.5);
        JsonObject Motion(string name, string way, double[] values, string path = "rotation", string type = "VEC4") => new()
        {
            ["name"] = name, ["samplers"] = new JsonArray(new JsonObject { ["input"] = g.Floats("SCALAR", new double[] { 0, 1 }), ["output"] = g.Floats(type, values), ["interpolation"] = way }),
            ["channels"] = new JsonArray(new JsonObject { ["sampler"] = 0, ["target"] = new JsonObject { ["node"] = elbowNode, ["path"] = path } }),
        };
        g.Root["animations"] = new JsonArray(Motion("bend", "LINEAR", new[] { 0, 0, 0, 1, 0, 0, r, r }), Motion("steps", "STEP", new[] { 0, 0, 0, 1, 0, 0, r, r }), Motion("curve", "CUBICSPLINE", new double[] { 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0 }, "translation", "VEC3"));
        return g.Save(In(folder, "arm.glb"), whole);
    }

}

/// <summary>Writes the sample files into the folder that CT_MODELS names, so that they can be looked at and measured with.</summary>
public class ModelSampleFiles
{
    [Xunit.Fact]
    public void Written_when_asked_for()
    {
        if (Environment.GetEnvironmentVariable("CT_MODELS") is not { Length: > 0 } folder) return;
        ModelSamples.Gear(folder); ModelSamples.Chess(folder); ModelSamples.Cup(folder); ModelSamples.House(folder); ModelSamples.House(folder, inside: true); ModelSamples.Arm(folder);
        ModelSamples.Bumps(folder); ModelSamples.Room(folder); ModelSamples.Hills(folder, 50_000); ModelSamples.Hills(folder, 500_000);
    }
}
