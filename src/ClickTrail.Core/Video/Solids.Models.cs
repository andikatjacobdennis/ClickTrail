using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Why a model file cannot be shown, said so that its author can do something about it.</summary>
public sealed class SolidModelException : Exception
{
    public SolidModelException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>A picture that lies on a shape: a file, or bytes inside a model's file. The same key is always the same picture.</summary>
public sealed class SolidPicture
{
    private readonly Func<byte[]> _bytes;

    public SolidPicture(string key, string name, Func<byte[]> bytes) => (Key, Name, _bytes) = (key, name, bytes);

    /// <summary>A fingerprint of what is in it.</summary>
    public string Key { get; }
    /// <summary>What it is called, for messages.</summary>
    public string Name { get; }
    /// <summary>The picture as it is kept: a PNG or a JPEG.</summary>
    public byte[] Bytes() => _bytes();

    public override bool Equals(object? obj) => obj is SolidPicture other && other.Key == Key;
    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    /// <summary>A picture file; null when it is not there.</summary>
    public static SolidPicture? FromFile(string? path) =>
        path is { Length: > 0 } && SolidFiles.Stamp(path) is { } stamp ? new SolidPicture("picture " + stamp, Path.GetFileName(path), () => File.ReadAllBytes(path)) : null;

    /// <summary>What kind of picture its first bytes say it is; null when it is none that is read here.</summary>
    public static string? KindOf(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G' ? "PNG"
        : bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? "JPEG"
        : bytes.Length > 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M' ? "BMP"
        : bytes.Length > 4 && bytes[0] == (byte)'#' && bytes[1] == (byte)'?' ? "HDR" : null;
}

/// <summary>Fingerprints of the files a 3D scene uses: worked out once, and again only when a file has changed.</summary>
internal static class SolidFiles
{
    private static readonly Dictionary<string, (long Size, long Time, string Stamp)> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The fingerprint of what is in a file; null when it cannot be read.</summary>
    public static string? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            string whole = file.FullName;
            lock (Known) if (Known.TryGetValue(whole, out var k) && k.Size == file.Length && k.Time == file.LastWriteTimeUtc.Ticks) return k.Stamp;
            using var stream = new FileStream(whole, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
            string made = Convert.ToHexString(SHA256.HashData(stream))[..20];
            lock (Known) { if (Known.Count > 2000) Known.Clear(); Known[whole] = (file.Length, file.LastWriteTimeUtc.Ticks, made); }
            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}

/// <summary>What a piece of a model is made of, as its file says.</summary>
public sealed record SolidModelMaterial(string Name)
{
    public string Color { get; init; } = "#C8CCD2";
    public double Opacity { get; init; } = 1;
    public double Rough { get; init; } = 0.6;
    public double Metal { get; init; }
    /// <summary>A clear, shiny skin over it (0 to 1).</summary>
    public double Coat { get; init; }
    /// <summary>Light goes through it, bent.</summary>
    public bool Glass { get; init; }
    /// <summary>It shows its colours as they are, without light and shade.</summary>
    public bool Even { get; init; }
    public SolidPicture? Picture { get; init; }
    /// <summary>A picture of the ways its surface faces.</summary>
    public SolidPicture? Normal { get; init; }
    /// <summary>A picture of how high its surface is: light is high.</summary>
    public SolidPicture? Bump { get; init; }
    /// <summary>How strong either of the two is.</summary>
    public double Strength { get; init; } = 1;
    /// <summary>A picture with how rough it is (green) and how much of a metal (blue).</summary>
    public SolidPicture? RoughMetal { get; init; }
    /// <summary>The light it gives itself, as a colour ("#000000": none), how strong, and a picture of where.</summary>
    public string Glow { get; init; } = "#000000";
    public double GlowStrength { get; init; } = 1;
    public SolidPicture? GlowPicture { get; init; }
    /// <summary>Where its picture is clearer than this, there is a hole (0: none).</summary>
    public double Holes { get; init; }

    public IEnumerable<SolidPicture> Pictures => new[] { Picture, Normal, Bump, RoughMetal, GlowPicture }.OfType<SolidPicture>();
}

/// <summary>A piece of a part: triangles of one material. Its mesh stands where it belongs in the whole model.</summary>
public sealed record SolidModelPiece(SolidMesh Mesh, SolidModelMaterial Material);

/// <summary>A part of a model, by the name its file gives it.</summary>
public sealed record SolidModelPart(string Name, IReadOnlyList<SolidModelPiece> Pieces)
{
    public int Triangles => Pieces.Sum(p => p.Mesh.Faces.Length / 3);
    public V3 Low => Pieces.Select(p => p.Mesh.Low).Aggregate((a, b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)));
    public V3 High => Pieces.Select(p => p.Mesh.High).Aggregate((a, b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));
}

/// <summary>A model out of a file: its parts round its own middle, z up, in the file's own measures.</summary>
public sealed class SolidModel
{
    /// <summary>OBJ, STL, PLY or glTF.</summary>
    public required string Kind { get; init; }
    public required IReadOnlyList<SolidModelPart> Parts { get; init; }
    /// <summary>A name for several parts: what they hang on in the file.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> Groups { get; init; } = new Dictionary<string, IReadOnlyList<int>>();
    public required V3 Low { get; init; }
    public required V3 High { get; init; }
    /// <summary>Which way was up in the file: "y" or "z".</summary>
    public required string Up { get; init; }
    /// <summary>The joints it hangs on, when it has some.</summary>
    public SolidSkeleton? Skeleton { get; init; }
    /// <summary>The movements that come with it.</summary>
    public IReadOnlyList<SolidMotion> Motions { get; init; } = Array.Empty<SolidMotion>();
    /// <summary>What the file has that is not shown, in plain words.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>The files it brings along (its materials and pictures), as whole paths.</summary>
    public IReadOnlyList<string> Beside { get; init; } = Array.Empty<string>();

    public int Triangles => Parts.Sum(p => p.Triangles);
    public V3 Size => High - Low;
    /// <summary>Its longest side.</summary>
    public double Longest => Math.Max(Size.X, Math.Max(Size.Y, Size.Z));
    public IEnumerable<SolidPicture> Pictures => Parts.SelectMany(p => p.Pieces).SelectMany(p => p.Material.Pictures).Distinct();
}

/// <summary>Opens model files: OBJ, STL, PLY and glTF. The last few are kept.</summary>
public static class SolidModels
{
    /// <summary>The most triangles that are shown, and the largest file that is opened.</summary>
    public const int MostTriangles = 1_500_000;
    public const long MostBytes = 600L * 1024 * 1024;
    /// <summary>More parts than this are not told apart: the largest keep their names, the others are one part.</summary>
    public const int MostParts = 200;

    public static readonly IReadOnlyList<string> Endings = new[] { ".obj", ".stl", ".ply", ".gltf", ".glb" };

    private static readonly Dictionary<string, Lazy<(SolidModel? Model, string? Wrong)>> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> Order = new();

    /// <summary>The model of a file; null (and why) when it cannot be shown.</summary>
    /// <param name="path">The file.</param>
    /// <param name="up">"y" or "z": which way is up in it; null: as is usual for its kind (y for OBJ and glTF, z for STL and PLY).</param>
    /// <param name="wrong">What is wrong with it, in plain words.</param>
    public static SolidModel? Open(string path, string? up, out string? wrong)
    {
        string ending = Path.GetExtension(path).ToLowerInvariant();
        if (!Endings.Contains(ending)) { wrong = $"\"{Path.GetFileName(path)}\" is no model file that is read here: use OBJ, STL, PLY, GLTF or GLB."; return null; }
        if (SolidFiles.Stamp(path) is not { } stamp) { wrong = $"the model file was not found: {path}"; return null; }
        string way = up?.Trim().ToLowerInvariant() is "y" or "z" ? up.Trim().ToLowerInvariant() : ending is ".stl" or ".ply" ? "z" : "y", key = $"{Path.GetFullPath(path)}|{stamp}|{way}";
        Lazy<(SolidModel?, string?)> one;
        lock (Known)
        {
            if (!Known.TryGetValue(key, out one!))
            {
                Known[key] = one = new(() => Read(path, stamp, way, ending));
                Order.AddLast(key);
                if (Order.Count > 8) { Known.Remove(Order.First!.Value); Order.RemoveFirst(); }
            }
        }
        (var model, wrong) = one.Value;
        return model;
    }

    private static (SolidModel?, string?) Read(string path, string stamp, string up, string ending)
    {
        string name = Path.GetFileName(path);
        try
        {
            long size = new FileInfo(path).Length;
            if (size == 0) throw new SolidModelException("it is empty.");
            if (size > MostBytes) throw new SolidModelException($"it is {size / 1048576:N0} MB large; up to {MostBytes / 1048576:N0} MB are opened. Save it with fewer triangles.");
            var bytes = File.ReadAllBytes(path);
            var m = new ModelMaker(path, stamp, up);
            switch (ending)
            {
                case ".obj": ObjFile.Read(bytes, m); break;
                case ".stl": StlFile.Read(bytes, m); break;
                case ".ply": PlyFile.Read(bytes, m); break;
                default: GltfFile.Read(bytes, m); break;
            }
            return (m.Done(), null);
        }
        catch (SolidModelException ex) { return (null, $"\"{name}\" cannot be shown: {ex.Message}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, $"\"{name}\" cannot be opened: {ex.Message}"); }
        catch (Exception ex) when (ex is OutOfMemoryException or OverflowException or ArgumentException or IndexOutOfRangeException or InvalidOperationException or FormatException or System.Text.Json.JsonException or NotSupportedException)
        {
            return (null, $"\"{name}\" cannot be shown: it is damaged, or not what its ending says ({ex.Message.TrimEnd('.')}).");
        }
    }
}

/// <summary>Three numbers that belong to a corner of a triangle: its place, its place on the picture and where it faces (−1: not given).</summary>
internal readonly record struct ModelCorner(int P, int T, int N);

/// <summary>Collects what a file says and makes a model of it.</summary>
internal sealed class ModelMaker
{
    private sealed class Piece
    {
        public required string Part;
        public required SolidModelMaterial Material;
        public List<ModelCorner> Corners = new();
        public float[]? Points;
        public int[]? Faces;
        public SolidSkin? Skin;
    }

    private readonly string _path, _stamp;
    private readonly List<Piece> _pieces = new();
    private readonly Dictionary<(string, string), Piece> _by = new();
    private Piece? _now;
    private int _triangles;

    public ModelMaker(string path, string stamp, string up) => (_path, _stamp, Up) = (path, stamp, up);

    public string Kind { get; set; } = "";
    public string Up { get; }
    public string Folder => Path.GetDirectoryName(Path.GetFullPath(_path)) ?? "";
    public string Stem => Path.GetFileNameWithoutExtension(_path);
    public List<string> Notes { get; } = new();
    public HashSet<string> Beside { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SolidSkeleton? Skeleton { get; set; }
    public List<SolidMotion> Motions { get; } = new();

    // What the corners name: places (from the first one on, so that far-away models stay exact), places on pictures, directions and colours.
    public List<float> P { get; } = new();
    public List<float> T { get; } = new();
    public List<float> N { get; } = new();
    public List<float> C { get; } = new();
    private V3 _first;
    private bool _began;
    /// <summary>The angle up to which two faces run into each other smoothly, when the file does not say where they face.</summary>
    public double Crease { get; set; } = 38;

    public V3 First => _first;

    public int Place(double x, double y, double z)
    {
        if (!double.IsFinite(x + y + z)) throw new SolidModelException("a place in it is not a number.");
        if (!_began) (_first, _began) = (new(x, y, z), true);
        P.Add((float)(x - _first.X)); P.Add((float)(y - _first.Y)); P.Add((float)(z - _first.Z));
        return P.Count / 3 - 1;
    }

    /// <summary>From now on the triangles belong to this part and are of this material.</summary>
    public void Now(string part, SolidModelMaterial material)
    {
        if (!_by.TryGetValue((part, material.Name), out var piece)) { _by[(part, material.Name)] = piece = new Piece { Part = part, Material = material }; _pieces.Add(piece); }
        _now = piece;
    }

    private void Count(int more)
    {
        _triangles += more;
        if (_triangles > SolidModels.MostTriangles) throw new SolidModelException($"it has more than {SolidModels.MostTriangles.ToString("N0", CultureInfo.InvariantCulture)} triangles, which is more than can be drawn well. Save it with fewer in the program it comes from.");
    }

    public void Triangle(ModelCorner a, ModelCorner b, ModelCorner c)
    {
        Count(1);
        _now!.Corners.Add(a); _now.Corners.Add(b); _now.Corners.Add(c);
    }

    /// <summary>A flat face with any number of corners.</summary>
    public void Face(IReadOnlyList<ModelCorner> f)
    {
        if (f.Count < 3) return;
        if (f.Count == 3) { Triangle(f[0], f[1], f[2]); return; }
        V3 At(int k) => new(P[f[k].P * 3], P[f[k].P * 3 + 1], P[f[k].P * 3 + 2]);
        var n = V3.Zero;
        for (int k = 0; k < f.Count; k++) n += At(k).Cross(At((k + 1) % f.Count));
        n = n.Unit;
        if (n == V3.Zero || f.Count > 400) { for (int k = 2; k < f.Count; k++) Triangle(f[0], f[k - 1], f[k]); return; }
        V3 x = n.Aside, y = n.Cross(x);
        var flat = Enumerable.Range(0, f.Count).Select(k => (X: At(k).Dot(x), Y: At(k).Dot(y))).ToArray();
        double Turn(int a, int b, int c) => (flat[b].X - flat[a].X) * (flat[c].Y - flat[a].Y) - (flat[b].Y - flat[a].Y) * (flat[c].X - flat[a].X);
        var left = Enumerable.Range(0, f.Count).ToList();
        // A corner that points outwards and has no other one inside its triangle is cut off, again and again.
        for (int guard = 0; left.Count > 3 && guard < f.Count * 2; guard++)
        {
            int cut = -1;
            for (int k = 0; k < left.Count && cut < 0; k++)
            {
                int a = left[(k + left.Count - 1) % left.Count], b = left[k], c = left[(k + 1) % left.Count];
                if (Turn(a, b, c) <= 0) continue;
                bool free = true;
                foreach (int o in left) if (o != a && o != b && o != c && Turn(a, b, o) > 0 && Turn(b, c, o) > 0 && Turn(c, a, o) > 0) { free = false; break; }
                if (free) cut = k;
            }
            if (cut < 0) cut = 0;
            Triangle(f[left[(cut + left.Count - 1) % left.Count]], f[left[cut]], f[left[(cut + 1) % left.Count]]);
            left.RemoveAt(cut);
        }
        Triangle(f[left[0]], f[left[1]], f[left[2]]);
    }

    /// <summary>A piece whose points are ready made (twelve numbers each, in the file's own directions).</summary>
    public void Ready(string part, SolidModelMaterial material, float[] points, int[] faces, SolidSkin? skin = null)
    {
        Count(faces.Length / 3);
        _pieces.Add(new Piece { Part = part, Material = material, Points = points, Faces = faces, Skin = skin });
    }

    /// <summary>A file named in the model: where it is, or null (with a note) when it is not beside it.</summary>
    public string? Find(string name, string what)
    {
        name = name.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
        if (name.Contains("://", StringComparison.Ordinal) || name.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || name.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
        {
            Notes.Add($"{what} is asked for from the internet, which is not done here: save it beside the model.");
            return null;
        }
        string bare = Path.GetFileName(name);
        // As it is written, when that is beside the model; else its name alone: many files still name a folder of the computer they were made on.
        foreach (var way in new[] { Path.IsPathRooted(name) ? null : name, bare, Path.Combine("textures", bare), Path.Combine("maps", bare) })
        {
            if (way is not { Length: > 0 }) continue;
            string whole;
            try { whole = Path.GetFullPath(Path.Combine(Folder, way)); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!whole.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(whole)) continue;
            Beside.Add(whole);
            return whole;
        }
        Notes.Add($"{what} is not beside the model: {bare}.");
        return null;
    }

    public SolidPicture? Picture(string name, string what)
    {
        if (Find(name, what) is not { } path) return null;
        var picture = SolidPicture.FromFile(path);
        var first = new byte[12];
        try { using var file = File.OpenRead(path); _ = file.Read(first); } catch (IOException) { return null; }
        if (SolidPicture.KindOf(first) is "PNG" or "JPEG" or "BMP") return picture;
        Notes.Add($"{what} is no PNG or JPEG, so it is left out: {Path.GetFileName(path)}.");
        return null;
    }

    // ------------------------------------------------------------------ the model

    /// <summary>From the file's directions to the scene's: x right, y away, z up.</summary>
    public static Placing Turned(string up) => up == "y" ? new Placing(new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, -1, 0), V3.Zero) : Placing.Same;

    public SolidModel Done()
    {
        var pieces = _pieces.Where(p => p.Points is { Length: > 0 } && p.Faces is { Length: > 0 } || p.Corners.Count > 0).ToList();
        if (pieces.Count == 0) throw new SolidModelException(P.Count > 0 ? "it has points but no faces, so there is no surface to show. Save it as a mesh with faces." : "it has no triangles.");
        foreach (var p in pieces.Where(p => p.Points is null)) (p.Points, p.Faces) = Welded(p.Corners);
        var turn = Turned(Up);
        V3 low = new(double.MaxValue, double.MaxValue, double.MaxValue), high = -low;
        foreach (var p in pieces)
            for (int k = 0; k < p.Points!.Length; k += SolidMesh.Stride)
            {
                V3 at = turn.Of(new(p.Points[k], p.Points[k + 1], p.Points[k + 2])), way = turn.Along(new(p.Points[k + 3], p.Points[k + 4], p.Points[k + 5]));
                (p.Points[k], p.Points[k + 1], p.Points[k + 2]) = ((float)at.X, (float)at.Y, (float)at.Z);
                (p.Points[k + 3], p.Points[k + 4], p.Points[k + 5]) = ((float)way.X, (float)way.Y, (float)way.Z);
                low = new(Math.Min(low.X, at.X), Math.Min(low.Y, at.Y), Math.Min(low.Z, at.Z));
                high = new(Math.Max(high.X, at.X), Math.Max(high.Y, at.Y), Math.Max(high.Z, at.Z));
            }
        if (!((high - low).Length > 1e-12) || !double.IsFinite((high - low).Length)) throw new SolidModelException("all its points are in one place.");
        var middle = (low + high) / 2;
        // The largest parts keep their names; when there are far too many, the others are one.
        var names = pieces.Select(p => p.Part).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count > SolidModels.MostParts)
        {
            var keep = pieces.GroupBy(p => p.Part, StringComparer.Ordinal).OrderByDescending(g => g.Sum(p => p.Faces!.Length)).Take(SolidModels.MostParts - 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
            Notes.Add($"it has {names.Count:N0} parts: the {SolidModels.MostParts - 1} largest keep their names, the others are one part, \"rest\".");
            pieces = pieces.Where(p => keep.Contains(p.Part)).Select(p => p).Concat(Merged(pieces.Where(p => !keep.Contains(p.Part)).ToList(), "rest")).ToList();
            names = pieces.Select(p => p.Part).Distinct(StringComparer.Ordinal).ToList();
        }
        bool edges = pieces.Sum(p => p.Faces!.Length / 3) <= 60_000;
        // How large the figure is in the measure of its skins.
        double whole = 0;
        foreach (var skin in pieces.Select(p => p.Skin).OfType<SolidSkin>().Where(s => s.Bones.Count > 1))
            for (int c = 0; c < 3; c++) { float least = float.MaxValue, most = float.MinValue; for (int k = c; k < skin.Points.Length; k += SolidMesh.Stride) (least, most) = (Math.Min(least, skin.Points[k]), Math.Max(most, skin.Points[k])); whole = Math.Max(whole, most - least); }
        var parts = new List<SolidModelPart>();
        var called = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var number = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            string shown = name.Trim() is { Length: > 0 } given ? given : $"part {parts.Count + 1}", one = shown;
            for (int k = 2; called.ContainsKey(one); k++) one = $"{shown} {k}";
            called[one] = number[name] = parts.Count;
            var made = new List<SolidModelPiece>();
            foreach (var p in pieces.Where(p => p.Part == name))
            {
                var points = p.Points!;
                for (int k = 0; k < points.Length; k += SolidMesh.Stride) { points[k] -= (float)middle.X; points[k + 1] -= (float)middle.Y; points[k + 2] -= (float)middle.Z; }
                var (chains, bent) = edges ? Lines(points, p.Faces!) : (new List<SolidChain>(), true);
                if (p.Faces!.Length > 3 * 8000)
                {
                    // A finely made shape has small bends everywhere: only long ones are edges that should be drawn.
                    double wide = Enumerable.Range(0, 3).Max(i => { float low = float.MaxValue, high = float.MinValue; for (int k = i; k < points.Length; k += SolidMesh.Stride) (low, high) = (Math.Min(low, points[k]), Math.Max(high, points[k])); return (double)high - low; });
                    chains.RemoveAll(c => c.Points.Zip(c.Points.Skip(1), (a, b) => (b - a).Length).Sum() < wide * 0.08);
                }
                made.Add(new(new SolidMesh($"model {_stamp} {Up} {parts.Count}.{made.Count}", points, p.Faces!, chains) { Bent = bent, Skin = p.Skin?.In(whole) }, p.Material));
            }
            parts.Add(new(one, made));
        }
        if (Skeleton is { } bones) bones.Root = Placing.Moved(-middle).After(turn);
        return new SolidModel
        {
            Kind = Kind, Parts = parts, Low = low - middle, High = high - middle, Up = Up, Skeleton = Skeleton, Motions = Motions, Notes = Notes.Distinct().ToList(), Beside = Beside.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            Groups = Groups.Where(g => !called.ContainsKey(g.Key)).ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Value.Where(number.ContainsKey).Select(n => number[n]).Distinct().ToList(), StringComparer.OrdinalIgnoreCase),
        };
    }

    private static IEnumerable<Piece> Merged(List<Piece> all, string name)
    {
        foreach (var g in all.GroupBy(p => p.Material))
        {
            var points = new float[g.Sum(p => p.Points!.Length)];
            var faces = new int[g.Sum(p => p.Faces!.Length)];
            int at = 0, on = 0;
            foreach (var p in g)
            {
                p.Points!.CopyTo(points, at);
                for (int k = 0; k < p.Faces!.Length; k++) faces[on + k] = p.Faces[k] + at / SolidMesh.Stride;
                at += p.Points.Length;
                on += p.Faces.Length;
            }
            yield return new Piece { Part = name, Material = g.Key, Points = points, Faces = faces };
        }
    }

    /// <summary>One point for each corner that is different; where no direction is given, it is worked out from the faces that run into each other there.</summary>
    private (float[], int[]) Welded(List<ModelCorner> corners)
    {
        int n = corners.Count;
        var way = new V3[n / 3];
        V3 At(int p) => new(P[p * 3], P[p * 3 + 1], P[p * 3 + 2]);
        for (int f = 0; f < way.Length; f++) { V3 a = At(corners[f * 3].P); way[f] = (At(corners[f * 3 + 1].P) - a).Cross(At(corners[f * 3 + 2].P) - a); }
        // Which faces meet at each place.
        int[]? first = null, next = null;
        var alike = new Dictionary<(float, float, float), int>();
        int[] place = Array.Empty<int>();
        if (corners.Any(c => c.N < 0))
        {
            place = new int[n];
            var one = new Dictionary<int, int>();
            for (int k = 0; k < n; k++)
            {
                int p = corners[k].P;
                if (!one.TryGetValue(p, out int id))
                {
                    var key = (P[p * 3], P[p * 3 + 1], P[p * 3 + 2]);
                    if (!alike.TryGetValue(key, out id)) alike[key] = id = alike.Count;
                    one[p] = id;
                }
                place[k] = id;
            }
            first = new int[alike.Count];
            Array.Fill(first, -1);
            next = new int[n];
            for (int k = n - 1; k >= 0; k--) { next[k] = first[place[k]]; first[place[k]] = k; }
        }
        double least = Math.Cos(Crease * Math.PI / 180);
        var known = new Dictionary<(int, int, int), int>(n / 2);
        var points = new List<float>(n * 4);
        var faces = new int[n];
        for (int k = 0; k < n; k++)
        {
            var c = corners[k];
            V3 facing;
            if (c.N >= 0) facing = new(N[c.N * 3], N[c.N * 3 + 1], N[c.N * 3 + 2]);
            else
            {
                V3 own = way[k / 3].Unit, sum = V3.Zero;
                for (int o = first![place[k]]; o >= 0; o = next![o]) if (way[o / 3] is var w && w.Dot(own) >= least * w.Length) sum += w;
                facing = sum.Length > 0 ? sum.Unit : own;
            }
            if (facing == V3.Zero) facing = V3.Up;
            facing = facing.Unit;
            static int Step(double v) => (int)Math.Round(v * 500) + 512;
            var key = (c.N >= 0 ? c.P : place[k], c.T, Step(facing.X) << 20 | Step(facing.Y) << 10 | Step(facing.Z));
            if (!known.TryGetValue(key, out int at))
            {
                known[key] = at = points.Count / SolidMesh.Stride;
                points.Add(P[c.P * 3]); points.Add(P[c.P * 3 + 1]); points.Add(P[c.P * 3 + 2]);
                points.Add((float)facing.X); points.Add((float)facing.Y); points.Add((float)facing.Z);
                points.Add(c.T >= 0 ? T[c.T * 2] : 0); points.Add(c.T >= 0 ? T[c.T * 2 + 1] : 0);
                bool own = C.Count >= (c.P + 1) * 3;
                points.Add(own ? C[c.P * 3] : 0); points.Add(own ? C[c.P * 3 + 1] : 0); points.Add(own ? C[c.P * 3 + 2] : 0); points.Add(own ? 1 : 0);
            }
            faces[k] = at;
        }
        return (points.ToArray(), faces);
    }

    /// <summary>The lines along which a mesh breaks (or ends), and whether the rest of it is bent.</summary>
    internal static (List<SolidChain> Chains, bool Bent) Lines(float[] points, int[] faces, double angle = 32)
    {
        var place = new int[points.Length / SolidMesh.Stride];
        var alike = new Dictionary<(float, float, float), int>();
        var where = new List<V3>();
        for (int k = 0, at = 0; k < place.Length; k++, at += SolidMesh.Stride)
        {
            var key = (points[at], points[at + 1], points[at + 2]);
            if (!alike.TryGetValue(key, out int id)) { alike[key] = id = where.Count; where.Add(new(key.Item1, key.Item2, key.Item3)); }
            place[k] = id;
        }
        double least = Math.Cos(angle * Math.PI / 180), flat = Math.Cos(2 * Math.PI / 180);
        var way = new V3[faces.Length / 3];
        for (int f = 0; f < way.Length; f++) { V3 a = where[place[faces[f * 3]]]; way[f] = (where[place[faces[f * 3 + 1]]] - a).Cross(where[place[faces[f * 3 + 2]]] - a).Unit; }
        var open = new Dictionary<(int, int), int>();
        var sharp = new List<(int A, int B)>();
        bool bent = false;
        for (int f = 0; f < way.Length; f++)
        {
            if (way[f] == V3.Zero) continue;
            for (int k = 0; k < 3; k++)
            {
                int a = place[faces[f * 3 + k]], b = place[faces[f * 3 + (k + 1) % 3]];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                if (!open.Remove(key, out int other)) { open[key] = f; continue; }
                double turn = way[f].Dot(way[other]);
                if (turn < least) sharp.Add(key); else if (turn < flat) bent = true;
            }
        }
        sharp.AddRange(open.Keys);
        if (sharp.Count > 12_000) return (new(), true);
        // Pieces that run on in nearly the same direction are one line: dashes and widths go through.
        var ends = new Dictionary<int, List<int>>();
        for (int k = 0; k < sharp.Count; k++) foreach (int e in new[] { sharp[k].A, sharp[k].B }) { if (!ends.TryGetValue(e, out var l)) ends[e] = l = new(); l.Add(k); }
        var used = new bool[sharp.Count];
        var made = new List<SolidChain>();
        for (int k = 0; k < sharp.Count; k++)
        {
            if (used[k]) continue;
            used[k] = true;
            var line = new LinkedList<int>(new[] { sharp[k].A, sharp[k].B });
            bool closed = false;
            for (int side = 0; side < 2 && !closed; side++)
                for (; ; )
                {
                    int end = side == 0 ? line.Last!.Value : line.First!.Value, before = side == 0 ? line.Last!.Previous!.Value : line.First!.Next!.Value;
                    V3 on = (where[end] - where[before]).Unit;
                    var following = ends[end].Where(x => !used[x]).Select(x => (Line: x, To: sharp[x].A == end ? sharp[x].B : sharp[x].A)).Where(x => (where[x.To] - where[end]).Unit.Dot(on) > 0.8).ToList();
                    if (following.Count != 1) break;
                    used[following[0].Line] = true;
                    int to = following[0].To;
                    if (to == (side == 0 ? line.First!.Value : line.Last!.Value)) { closed = true; break; }
                    if (side == 0) line.AddLast(to); else line.AddFirst(to);
                }
            made.Add(new SolidChain(line.Select(x => where[x]).ToList(), closed));
        }
        return (made, bent);
    }

    /// <summary>The colour of light numbers (0 to 1, added like light) as it is written.</summary>
    internal static string Hex(double r, double g, double b)
    {
        static int One(double c) { c = Math.Clamp(c, 0, 1); return (int)Math.Round((c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) * 255); }
        return $"#{One(r):X2}{One(g):X2}{One(b):X2}";
    }

    internal static float Light(double c) => (float)(c <= 0.04045 ? Math.Max(0, c) / 12.92 : Math.Pow((Math.Min(1, c) + 0.055) / 1.055, 2.4));
}
