using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace ClickTrail.Core.Video;

/// <summary>
/// glTF files (2.0), as text with files beside it (.gltf) or all in one (.glb): meshes on their nodes, materials with
/// pictures, skeletons and movements. Files whose shapes are packed by an extension are not read, and say so.
/// </summary>
internal sealed class GltfFile
{
    private readonly JsonElement _root;
    private readonly ModelMaker _m;
    private readonly byte[]? _own;
    private readonly byte[]?[] _buffers;
    private readonly Dictionary<int, SolidModelMaterial> _materials = new();
    private readonly Dictionary<int, SolidPicture?> _pictures = new();

    private GltfFile(JsonElement root, byte[]? own, ModelMaker m) => (_root, _own, _m, _buffers) = (root, own, m, new byte[Count(root, "buffers")][]);

    public static void Read(byte[] bytes, ModelMaker m)
    {
        m.Kind = "glTF";
        ReadOnlyMemory<byte> json = bytes;
        byte[]? own = null;
        if (bytes.AsSpan().StartsWith("glTF"u8))
        {
            if (bytes.Length < 20) throw new SolidModelException("it is too short: it is not complete.");
            uint version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)), whole = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8));
            if (version != 2) throw new SolidModelException($"it is glTF {version}; version 2 is read. Save it as glTF 2.0.");
            if (whole > bytes.Length) throw new SolidModelException($"it should have {whole:N0} bytes and has {bytes.Length:N0}: it is not complete.");
            json = default;
            for (long at = 12; at + 8 <= bytes.Length;)
            {
                long size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at));
                uint kind = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at + 4));
                if (at + 8 + size > bytes.Length) throw new SolidModelException("a part of it is cut off: it is not complete.");
                if (kind == 0x4E4F534A) json = bytes.AsMemory((int)at + 8, (int)size);
                else if (kind == 0x004E4942 && own is null) own = bytes.AsSpan((int)at + 8, (int)size).ToArray();
                at += 8 + size;
            }
            if (json.Length == 0) throw new SolidModelException("it has no description inside: it is damaged.");
        }
        if (json.Span.StartsWith("\uFEFF"u8)) json = json[3..];
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new SolidModelException($"its description cannot be read (line {(ex.LineNumber ?? 0) + 1}): it is damaged, or no glTF file.", ex); }
        using (doc) new GltfFile(doc.RootElement, own, m).Go();
    }

    // ------------------------------------------------------------------ small helps for its description

    private static int Count(JsonElement e, string list) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(list, out var l) && l.ValueKind == JsonValueKind.Array ? l.GetArrayLength() : 0;
    private static int Whole(JsonElement e, string name, int usual = -1) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.TryGetInt32(out int n) ? n : (int)v.GetDouble() : usual;
    private static double Number(JsonElement e, string name, double usual) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : usual;
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double[]? Numbers(JsonElement e, string name, int most) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == most ? v.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null;
    private static JsonElement? In(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private JsonElement At(string list, int index) => index >= 0 && index < Count(_root, list) ? _root.GetProperty(list)[index] : throw new SolidModelException($"it names number {index} of its \"{list}\", but has only {Count(_root, list)}.");

    private byte[] Buffer(int index)
    {
        if (index >= 0 && index < _buffers.Length && _buffers[index] is { } known) return known;
        var b = At("buffers", index);
        byte[] made;
        if (Text(b, "uri") is not { } uri) made = index == 0 && _own is not null ? _own : throw new SolidModelException("its numbers are missing: a .gltf file needs its .bin file, or use one .glb file.");
        else if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) made = Data(uri);
        else
        {
            int notes = _m.Notes.Count;
            if (_m.Find(Uri.UnescapeDataString(uri), "its file of numbers") is not { } path) { string why = _m.Notes.Count > notes ? _m.Notes[^1] : ""; throw new SolidModelException($"{(why.Length > 0 ? why : "its file of numbers is not beside it.")} It has to lie in the same folder as the model."); }
            if (new FileInfo(path).Length > SolidModels.MostBytes) throw new SolidModelException("its file of numbers is too large to be opened.");
            made = File.ReadAllBytes(path);
        }
        if (Whole(b, "byteLength", 0) > made.Length) throw new SolidModelException($"its numbers should have {Whole(b, "byteLength", 0):N0} bytes and have {made.Length:N0}: they are not complete.");
        return _buffers[index] = made;
    }

    private static byte[] Data(string uri)
    {
        int comma = uri.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0) throw new SolidModelException("a file that is written into it is damaged.");
        try { return uri[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(uri[(comma + 1)..]) : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(uri[(comma + 1)..])); }
        catch (FormatException ex) { throw new SolidModelException("a file that is written into it is damaged.", ex); }
    }

    private ReadOnlySpan<byte> View(int index, out int stride)
    {
        var v = At("bufferViews", index);
        var all = Buffer(Whole(v, "buffer"));
        long from = Whole(v, "byteOffset", 0), size = Whole(v, "byteLength", 0);
        stride = Whole(v, "byteStride", 0);
        if (from < 0 || size < 0 || from + size > all.Length) throw new SolidModelException("a list of numbers reaches beyond the end of its file: it is damaged.");
        return all.AsSpan((int)from, (int)size);
    }

    private static int Wide(string? type) => type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" or "MAT2" => 4, "MAT3" => 9, "MAT4" => 16, _ => throw new SolidModelException($"a list of numbers is of an unknown kind (\"{type}\").") };
    private static int Bytes(int kind) => kind switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => throw new SolidModelException($"a list of numbers is of an unknown kind ({kind}).") };

    private static double One(ReadOnlySpan<byte> b, int kind, bool share) => kind switch
    {
        5120 => share ? Math.Max(-1, (sbyte)b[0] / 127.0) : (sbyte)b[0],
        5121 => share ? b[0] / 255.0 : b[0],
        5122 => BinaryPrimitives.ReadInt16LittleEndian(b) is var s && share ? Math.Max(-1, s / 32767.0) : BinaryPrimitives.ReadInt16LittleEndian(b),
        5123 => BinaryPrimitives.ReadUInt16LittleEndian(b) is var u && share ? u / 65535.0 : BinaryPrimitives.ReadUInt16LittleEndian(b),
        5125 => BinaryPrimitives.ReadUInt32LittleEndian(b),
        _ => BinaryPrimitives.ReadSingleLittleEndian(b),
    };

    /// <summary>A list of numbers as it is meant: how many there are, and how many belong together.</summary>
    private double[] List(int index, out int wide, string what)
    {
        var a = At("accessors", index);
        int count = Whole(a, "count", 0), kind = Whole(a, "componentType"), size = Bytes(kind);
        wide = Wide(Text(a, "type"));
        bool share = a.TryGetProperty("normalized", out var n) && n.ValueKind == JsonValueKind.True;
        if (count < 0 || count > SolidModels.MostTriangles * 3L) throw new SolidModelException($"it has {count.ToString("N0", CultureInfo.InvariantCulture)} {what}, which is more than can be drawn well. Save it with fewer triangles.");
        double[] made;
        if (Whole(a, "bufferView") is >= 0 and var view)
        {
            var from = View(view, out int stride);
            int offset = Whole(a, "byteOffset", 0), each = stride > 0 ? stride : size * wide;
            if (count > 0 && (offset < 0 || offset + (long)(count - 1) * each + size * wide > from.Length)) throw new SolidModelException($"its {what} reach beyond the end of their list: it is damaged.");
            // Only now that they are known to be there is room made for them.
            made = new double[(long)count * wide];
            for (int k = 0, at = 0; k < count; k++) for (int c = 0; c < wide; c++) made[at++] = One(from[(offset + k * each + c * size)..], kind, share);
        }
        else made = new double[(long)count * wide];
        if (In(a, "sparse") is { } few && In(few, "indices") is { } where && In(few, "values") is { } values)
        {
            int some = Whole(few, "count", 0), ik = Whole(where, "componentType"), isize = Bytes(ik), io = Whole(where, "byteOffset", 0), vo = Whole(values, "byteOffset", 0);
            var ids = View(Whole(where, "bufferView"), out _);
            var given = View(Whole(values, "bufferView"), out _);
            if (some < 0 || io + (long)some * isize > ids.Length || vo + (long)some * size * wide > given.Length) throw new SolidModelException($"its {what} reach beyond the end of their list: it is damaged.");
            for (int k = 0; k < some; k++)
            {
                int at = (int)One(ids[(io + k * isize)..], ik, false);
                if (at < 0 || at >= count) throw new SolidModelException($"its {what} are damaged.");
                for (int c = 0; c < wide; c++) made[at * wide + c] = One(given[(vo + (k * wide + c) * size)..], kind, share);
            }
        }
        return made;
    }

    // ------------------------------------------------------------------ materials

    private SolidPicture? Picture(JsonElement? use, string what)
    {
        if (use is not { } t || Whole(t, "index") is < 0) return null;
        var texture = At("textures", Whole(t, "index"));
        int source = Whole(texture, "source");
        if (source < 0) { _m.Notes.Add($"{what} is of a kind that is not read here: only PNG and JPEG are."); return null; }
        if (_pictures.TryGetValue(source, out var known)) return known;
        var image = At("images", source);
        byte[] bytes;
        string name = Text(image, "name") ?? $"picture {source + 1}";
        if (Text(image, "uri") is { } uri && !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return _pictures[source] = _m.Picture(Uri.UnescapeDataString(uri), what);
        if (Text(image, "uri") is { } data) bytes = Data(data);
        else bytes = View(Whole(image, "bufferView"), out _).ToArray();
        if (SolidPicture.KindOf(bytes) is not ("PNG" or "JPEG" or "BMP")) { _m.Notes.Add($"{what} is no PNG or JPEG, so it is left out."); return _pictures[source] = null; }
        return _pictures[source] = new SolidPicture("picture " + Convert.ToHexString(SHA256.HashData(bytes))[..20], name, () => bytes);
    }

    private SolidModelMaterial Material(int index)
    {
        if (index < 0) return new SolidModelMaterial("");
        if (_materials.TryGetValue(index, out var known)) return known;
        var e = At("materials", index);
        string name = Text(e, "name") is { Length: > 0 } given ? given : $"material {index + 1}";
        var pbr = In(e, "pbrMetallicRoughness");
        var color = (pbr is { } p ? Numbers(p, "baseColorFactor", 4) : null) ?? new[] { 1.0, 1, 1, 1 };
        var glow = Numbers(e, "emissiveFactor", 3) ?? new double[3];
        var more = In(e, "extensions");
        JsonElement? Also(string key) => more is { } m ? In(m, key) : null;
        string mode = Text(e, "alphaMode") ?? "OPAQUE";
        var made = new SolidModelMaterial(name)
        {
            Color = ModelMaker.Hex(color[0], color[1], color[2]), Opacity = mode == "BLEND" ? Math.Clamp(color[3], 0, 1) : 1,
            Rough = Math.Clamp(pbr is { } r ? Number(r, "roughnessFactor", 1) : 1, 0.03, 1), Metal = Math.Clamp(pbr is { } q ? Number(q, "metallicFactor", 1) : 1, 0, 1),
            Picture = Picture(pbr is { } s ? In(s, "baseColorTexture") : null, $"the picture of \"{name}\""), RoughMetal = Picture(pbr is { } u ? In(u, "metallicRoughnessTexture") : null, $"the roughness picture of \"{name}\""),
            Normal = Picture(In(e, "normalTexture"), $"the normal picture of \"{name}\""), Strength = In(e, "normalTexture") is { } n ? Number(n, "scale", 1) : 1,
            Glow = ModelMaker.Hex(glow[0], glow[1], glow[2]), GlowPicture = Picture(In(e, "emissiveTexture"), $"the glow picture of \"{name}\""), GlowStrength = Also("KHR_materials_emissive_strength") is { } strong ? Number(strong, "emissiveStrength", 1) : 1,
            Holes = mode == "MASK" ? Math.Clamp(Number(e, "alphaCutoff", 0.5), 0.01, 1) : mode == "BLEND" && pbr is { } w && In(w, "baseColorTexture") is not null ? -1 : 0,
            Even = Also("KHR_materials_unlit") is not null, Glass = Also("KHR_materials_transmission") is { } through && Number(through, "transmissionFactor", 0) > 0.3,
            Coat = Also("KHR_materials_clearcoat") is { } coat ? Math.Clamp(Number(coat, "clearcoatFactor", 0), 0, 1) : 0,
        };
        return _materials[index] = made;
    }

    /// <summary>How the picture of a material is moved, sized and turned on the shape.</summary>
    private Func<double, double, (double U, double V)>? Laid(int material)
    {
        if (material < 0 || In(At("materials", material), "pbrMetallicRoughness") is not { } p || In(p, "baseColorTexture") is not { } t || In(t, "extensions") is not { } x || In(x, "KHR_texture_transform") is not { } how) return null;
        var move = Numbers(how, "offset", 2) ?? new double[2];
        var size = Numbers(how, "scale", 2) ?? new[] { 1.0, 1 };
        double a = Number(how, "rotation", 0), cos = Math.Cos(a), sin = Math.Sin(a);
        return (u, v) => (cos * size[0] * u + sin * size[1] * v + move[0], -sin * size[0] * u + cos * size[1] * v + move[1]);
    }

    // ------------------------------------------------------------------ the whole of it

    private static Placing Matrix(ReadOnlySpan<double> m) => new(new(m[0], m[1], m[2]), new(m[4], m[5], m[6]), new(m[8], m[9], m[10]), new(m[12], m[13], m[14]));

    private void Go()
    {
        if (In(_root, "asset") is { } asset && Text(asset, "version") is { } version && !version.StartsWith("2", StringComparison.Ordinal)) throw new SolidModelException($"it is glTF {version}; version 2 is read. Save it as glTF 2.0.");
        foreach (var x in In(_root, "extensionsRequired") is { ValueKind: JsonValueKind.Array } needs ? needs.EnumerateArray().Select(e => e.GetString() ?? "").ToList() : new List<string>())
        {
            if (x.Contains("compression", StringComparison.OrdinalIgnoreCase)) throw new SolidModelException($"its shapes are packed with \"{x}\", which is not read here. Save it again without compression.");
            if (x is "KHR_texture_basisu" or "EXT_texture_webp") _m.Notes.Add($"its pictures are kept as \"{x}\", which is not read here: only PNG and JPEG are.");
            else if (x is not ("KHR_mesh_quantization" or "KHR_texture_transform" or "KHR_lights_punctual") && !x.StartsWith("KHR_materials_", StringComparison.Ordinal)) _m.Notes.Add($"it asks for \"{x}\", which is not known here: it may look different.");
        }
        int nodes = Count(_root, "nodes");
        if (nodes == 0 || Count(_root, "meshes") == 0) throw new SolidModelException("it has no meshes, so there is nothing to show.");
        if (nodes > 100_000) throw new SolidModelException($"it has {nodes:N0} nodes: that is more than can be read.");

        // The nodes as joints, each after the one it hangs on.
        var parent = new int[nodes];
        Array.Fill(parent, -1);
        for (int k = 0; k < nodes; k++)
            foreach (int c in Children(k))
            {
                if (parent[c] >= 0 || c == k) throw new SolidModelException("a node hangs on two others: it is damaged.");
                parent[c] = k;
            }
        var order = new List<int>();
        var number = new int[nodes];
        Array.Fill(number, -1);
        for (int root = 0; root < nodes; root++)
        {
            if (parent[root] >= 0) continue;
            var next = new Stack<int>(new[] { root });
            while (next.TryPop(out int k)) { number[k] = order.Count; order.Add(k); foreach (int c in Children(k).Reverse()) next.Push(c); }
        }
        if (order.Count < nodes) throw new SolidModelException("its nodes hang on each other in a ring: it is damaged.");
        var joints = order.Select(k =>
        {
            var e = At("nodes", k);
            var move = Numbers(e, "translation", 3);
            var turn = Numbers(e, "rotation", 4);
            var size = Numbers(e, "scale", 3);
            string name = Text(e, "name") is { Length: > 0 } given ? given : Whole(e, "mesh") is >= 0 and var mesh && Text(At("meshes", mesh), "name") is { Length: > 0 } its ? its : "";
            return new SolidJoint(name, parent[k] < 0 ? -1 : number[parent[k]], move is null ? V3.Zero : new(move[0], move[1], move[2]), turn is null ? SolidTurn.None : new SolidTurn(turn[0], turn[1], turn[2], turn[3]).Unit, size is null ? new(1, 1, 1) : new(size[0], size[1], size[2]))
                { Fixed = Numbers(e, "matrix", 16) is { } whole ? Matrix(whole) : null };
        }).ToList();
        var bones = new SolidSkeleton(joints);
        var rest = bones.Pose();

        // What is seen is what hangs on the nodes of its scene.
        var seen = new bool[nodes];
        var scene = Count(_root, "scenes") > 0 ? In(At("scenes", Math.Max(0, Whole(_root, "scene", 0))), "nodes") : null;
        var begin = scene is { ValueKind: JsonValueKind.Array } some ? some.EnumerateArray().Select(x => x.GetInt32()).ToList() : Enumerable.Range(0, nodes).Where(k => parent[k] < 0).ToList();
        var stack = new Stack<int>(begin.Where(k => k >= 0 && k < nodes));
        while (stack.TryPop(out int k)) if (!seen[k]) { seen[k] = true; foreach (int c in Children(k)) stack.Push(c); }

        bool morphs = false, loose = false, any = false, moves = Count(_root, "skins") > 0 || Count(_root, "animations") > 0;
        var called = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int j = 0; j < order.Count; j++)
        {
            int k = order[j];
            var node = At("nodes", k);
            int mesh = Whole(node, "mesh"), skin = Whole(node, "skin");
            if (!seen[k] || mesh < 0) continue;
            string shown = joints[j].Name.Trim() is { Length: > 0 } own ? own : $"part {called.Count + 1}", part = shown;
            for (int n = 2; !called.Add(part); n++) part = $"{shown} {n}";
            for (int up = joints[j].Parent; up >= 0; up = joints[up].Parent)
                if (joints[up].Name.Trim() is { Length: > 0 } group) { if (!_m.Groups.TryGetValue(group, out var list)) _m.Groups[group] = list = new(); list.Add(part); }
            var m = At("meshes", mesh);
            if (In(m, "primitives") is not { ValueKind: JsonValueKind.Array } pieces) continue;
            foreach (var piece in pieces.EnumerateArray())
            {
                int mode = Whole(piece, "mode", 4);
                if (mode is < 4 or > 6) { loose = true; continue; }
                morphs |= Count(piece, "targets") > 0;
                any |= Piece(piece, mode, part, rest[j], skin, number, rest, moves ? j : -1, m, node);
            }
        }
        if (loose) _m.Notes.Add("its loose lines and points are left out: only faces are shown.");
        if (morphs) _m.Notes.Add(ShapesLeft);
        if (!any) throw new SolidModelException("its scene has no triangles, so there is nothing to show.");
        if (Count(_root, "skins") > 0 || Count(_root, "animations") > 0) { _m.Skeleton = bones; Motions(number); }
    }

    private IEnumerable<int> Children(int node)
    {
        if (In(At("nodes", node), "children") is not { ValueKind: JsonValueKind.Array } c) yield break;
        int all = Count(_root, "nodes");
        foreach (var e in c.EnumerateArray()) yield return e.GetInt32() is var k && k >= 0 && k < all ? k : throw new SolidModelException($"a node names node {e.GetInt32()}, but there are only {all}.");
    }

    /// <summary>Said of a model that is only shown; a character uses them.</summary>
    internal const string ShapesLeft = "its shape changes (morph targets) are left out: it is shown as it is at first.";

    /// <summary>What the shapes of a mesh are called, and how much of each is there at first.</summary>
    private static (List<string> Names, List<double> Usual) Shapes(JsonElement mesh, JsonElement node, int count)
    {
        var names = In(mesh, "extras") is { } more && In(more, "targetNames") is { ValueKind: JsonValueKind.Array } l ? l.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "").ToList() : new();
        var usual = Numbers(node, "weights", count) ?? Numbers(mesh, "weights", count) ?? new double[count];
        return (Enumerable.Range(0, count).Select(k => k < names.Count && names[k].Trim().Length > 0 ? names[k].Trim() : $"shape {k + 1}").ToList(), usual.ToList());
    }

    /// <summary>The shapes a piece can be mixed with: how far each of its points goes. What is there of them at first is put into the points.</summary>
    private List<SolidTarget> Targets(JsonElement piece, JsonElement mesh, JsonElement node, int[] from, float[] points)
    {
        var made = new List<SolidTarget>();
        int count = Count(piece, "targets");
        if (count is 0 or > 400) return made;
        var (names, usual) = Shapes(mesh, node, count);
        int number = -1;
        foreach (var target in piece.GetProperty("targets").EnumerateArray())
        {
            number++;
            double[]? Of(string name) => Whole(target, name) is >= 0 and var id && List(id, out int wide, "points of a shape") is var list && wide == 3 ? list : null;
            var go = Of("POSITION");
            var turn = Of("NORMAL");
            if (go is null || go.Length / 3 <= from.Max()) continue;
            var which = new List<int>();
            var by = new List<float>();
            for (int k = 0; k < from.Length; k++)
            {
                int p = from[k] * 3;
                double Turn(int c) => turn is not null && p + c < turn.Length ? turn[p + c] : 0;
                if (Math.Abs(go[p]) + Math.Abs(go[p + 1]) + Math.Abs(go[p + 2]) + Math.Abs(Turn(0)) + Math.Abs(Turn(1)) + Math.Abs(Turn(2)) < 1e-9) continue;
                which.Add(k);
                for (int c = 0; c < 6; c++) by.Add((float)(c < 3 ? go[p + c] : Turn(c - 3)));
                if (usual[number] != 0) for (int c = 0; c < 6; c++) points[k * SolidMesh.Stride + c] += (float)(by[^(6 - c)] * usual[number]);
            }
            if (which.Count > 0) made.Add(new SolidTarget(names[number], which.ToArray(), by.ToArray()));
        }
        return made;
    }

    private bool Piece(JsonElement piece, int mode, string part, Placing at, int skin, int[] number, Placing[] rest, int joint, JsonElement mesh, JsonElement node)
    {
        if (In(piece, "attributes") is not { } a || Whole(a, "POSITION") < 0) return false;
        var places = List(Whole(a, "POSITION"), out int three, "points");
        int n = places.Length / three;
        if (n == 0 || three != 3) return false;
        double[]? Also(string name, int least, out int wide)
        {
            wide = 0;
            if (Whole(a, name) is not (>= 0 and var id)) return null;
            var list = List(id, out wide, "numbers for its points");
            if (list.Length / wide != n || wide < least) throw new SolidModelException($"\"{name}\" has {list.Length / wide:N0} entries for {n:N0} points: it is damaged.");
            return list;
        }
        var ways = Also("NORMAL", 3, out _);
        var on = Also("TEXCOORD_0", 2, out _);
        var colours = Also("COLOR_0", 3, out int cw);
        var follows = Also("JOINTS_0", 4, out _);
        var shares = Also("WEIGHTS_0", 4, out _);
        int material = Whole(piece, "material");
        var stuff = Material(material);
        var laid = Laid(material);
        int[] faces;
        if (Whole(piece, "indices") is >= 0 and var ids) faces = Array.ConvertAll(List(ids, out _, "corners"), v => (int)v); else { faces = new int[n]; for (int k = 0; k < n; k++) faces[k] = k; }
        foreach (int f in faces) if (f < 0 || f >= n) throw new SolidModelException($"a face names point {f:N0}, but there are only {n:N0}: it is damaged.");
        if (mode != 4)
        {
            var some = new List<int>();
            for (int k = 2; k < faces.Length; k++) some.AddRange(mode == 6 ? new[] { faces[0], faces[k - 1], faces[k] } : k % 2 == 0 ? new[] { faces[k - 2], faces[k - 1], faces[k] } : new[] { faces[k - 1], faces[k - 2], faces[k] });
            faces = some.ToArray();
        }
        faces = faces[..(faces.Length / 3 * 3)];
        if (faces.Length == 0) return false;
        // Without directions every face is flat, with corners of its own.
        int[] from;
        if (ways is not null) { from = new int[n]; for (int k = 0; k < n; k++) from[k] = k; }
        else { from = faces; faces = new int[from.Length]; for (int k = 0; k < faces.Length; k++) faces[k] = k; }
        var points = new float[from.Length * SolidMesh.Stride];
        V3 P(int k) => new(places[k * 3], places[k * 3 + 1], places[k * 3 + 2]);
        double cr = 1, cg = 1, cb = 1;
        if (colours is not null) { var (r, g, b) = FigureInks.Parts(stuff.Color); (cr, cg, cb) = (ModelMaker.Light(r / 255.0), ModelMaker.Light(g / 255.0), ModelMaker.Light(b / 255.0)); }
        for (int k = 0, o = 0; k < from.Length; k++, o += SolidMesh.Stride)
        {
            int p = from[k];
            V3 place = P(p), way = ways is not null ? new(ways[p * 3], ways[p * 3 + 1], ways[p * 3 + 2]) : V3.Zero;
            if (ways is null) { int t = k / 3 * 3; way = (P(from[t + 1]) - P(from[t])).Cross(P(from[t + 2]) - P(from[t])).Unit; }
            if (!double.IsFinite(place.X + place.Y + place.Z)) throw new SolidModelException("a place in it is not a number.");
            (points[o], points[o + 1], points[o + 2]) = ((float)place.X, (float)place.Y, (float)place.Z);
            (points[o + 3], points[o + 4], points[o + 5]) = ((float)way.X, (float)way.Y, (float)way.Z);
            if (on is not null) { var (u, v) = laid?.Invoke(on[p * 2], on[p * 2 + 1]) ?? (on[p * 2], on[p * 2 + 1]); (points[o + 6], points[o + 7]) = ((float)u, (float)(1 - v)); }
            if (colours is not null) (points[o + 8], points[o + 9], points[o + 10], points[o + 11]) = ((float)(colours[p * cw] * cr), (float)(colours[p * cw + 1] * cg), (float)(colours[p * cw + 2] * cb), 1);
        }
        SolidSkin? hangs = null;
        var shapes = Targets(piece, mesh, node, from, points);
        if (skin >= 0 && follows is not null && shares is not null)
        {
            var s = At("skins", skin);
            var its = In(s, "joints") is { ValueKind: JsonValueKind.Array } l ? l.EnumerateArray().Select(x => x.GetInt32()).ToList() : new();
            if (its.Count == 0 || its.Any(x => x < 0 || x >= number.Length)) throw new SolidModelException("its skeleton names joints that are not there: it is damaged.");
            var back = new Placing[its.Count];
            Array.Fill(back, Placing.Same);
            if (Whole(s, "inverseBindMatrices") is >= 0 and var binds)
            {
                var m = List(binds, out int sixteen, "joints");
                if (sixteen != 16 || m.Length / 16 < its.Count) throw new SolidModelException("its skeleton has too few numbers for its joints: it is damaged.");
                for (int k = 0; k < back.Length; k++) back[k] = Matrix(m.AsSpan(k * 16, 16));
            }
            var to = new int[from.Length * 4];
            var much = new float[from.Length * 4];
            for (int k = 0; k < from.Length; k++)
            {
                double sum = 0;
                for (int c = 0; c < 4; c++) sum += shares[from[k] * 4 + c];
                for (int c = 0; c < 4; c++)
                {
                    to[k * 4 + c] = (int)follows[from[k] * 4 + c];
                    if (to[k * 4 + c] < 0 || to[k * 4 + c] >= its.Count) { if (shares[from[k] * 4 + c] > 0) throw new SolidModelException($"a point follows joint {to[k * 4 + c]}, but there are only {its.Count}: it is damaged."); to[k * 4 + c] = 0; }
                    much[k * 4 + c] = sum > 1e-9 ? (float)(shares[from[k] * 4 + c] / sum) : c == 0 ? 1 : 0;
                }
            }
            hangs = new SolidSkin { Points = points, Follows = to, Shares = much, Bones = its.Select(x => number[x]).ToList(), Back = back, Shapes = shapes };
            points = hangs.Bent(rest);
        }
        else
        {
            bool turned = at.A.Dot(at.B.Cross(at.C)) < 0;
            // What has no skin of its own goes along with its node: hair on a head, a hat, a cup.
            if (joint >= 0)
            {
                var own = (float[])points.Clone();
                if (turned) for (int o = 0; o < own.Length; o += SolidMesh.Stride) (own[o + 3], own[o + 4], own[o + 5]) = (-own[o + 3], -own[o + 4], -own[o + 5]);
                var one = new float[from.Length * 4];
                for (int k = 0; k < one.Length; k += 4) one[k] = 1;
                hangs = new SolidSkin { Points = own, Follows = new int[from.Length * 4], Shares = one, Bones = new[] { joint }, Back = new[] { Placing.Same }, Shapes = shapes };
            }
            if (at != Placing.Same) for (int o = 0; o < points.Length; o += SolidMesh.Stride)
            {
                V3 p = at.Of(new(points[o], points[o + 1], points[o + 2])), w = at.Facing(new(points[o + 3], points[o + 4], points[o + 5])) * (turned ? -1 : 1);
                (points[o], points[o + 1], points[o + 2], points[o + 3], points[o + 4], points[o + 5]) = ((float)p.X, (float)p.Y, (float)p.Z, (float)w.X, (float)w.Y, (float)w.Z);
            }
            if (turned) for (int k = 0; k < faces.Length; k += 3) (faces[k + 1], faces[k + 2]) = (faces[k + 2], faces[k + 1]);
        }
        _m.Ready(part, stuff, points, faces, hangs);
        return true;
    }

    private void Motions(int[] number)
    {
        for (int k = 0; k < Count(_root, "animations"); k++)
        {
            var e = At("animations", k);
            if (In(e, "channels") is not { ValueKind: JsonValueKind.Array } channels || In(e, "samplers") is not { ValueKind: JsonValueKind.Array } samplers) continue;
            var tracks = new List<SolidMotionTrack>();
            var faces = new List<SolidShapeTrack>();
            foreach (var c in channels.EnumerateArray())
            {
                if (In(c, "target") is not { } target || Whole(target, "node") is not (>= 0 and var node) || node >= number.Length) continue;
                if (Text(target, "path") == "weights") { if (ShapeTrack(c, samplers, node) is { } face) faces.Add(face); continue; }
                SolidTrackKind? kind = Text(target, "path") switch { "translation" => SolidTrackKind.Move, "rotation" => SolidTrackKind.Turn, "scale" => SolidTrackKind.Size, _ => null };
                int s = Whole(c, "sampler");
                if (kind is null || s < 0 || s >= samplers.GetArrayLength()) continue;
                var times = List(Whole(samplers[s], "input"), out _, "moments");
                var values = List(Whole(samplers[s], "output"), out _, "values of a movement");
                var way = Text(samplers[s], "interpolation") switch { "STEP" => SolidTrackWay.Step, "CUBICSPLINE" => SolidTrackWay.Curve, _ => SolidTrackWay.Line };
                if (times.Length == 0 || values.Length < times.Length * (kind == SolidTrackKind.Turn ? 4 : 3) * (way == SolidTrackWay.Curve ? 3 : 1)) throw new SolidModelException("a movement has fewer values than moments: it is damaged.");
                tracks.Add(new SolidMotionTrack { Joint = number[node], Kind = kind.Value, Way = way, Times = Array.ConvertAll(times, v => (float)v), Values = Array.ConvertAll(values, v => (float)v) });
            }
            if (tracks.Count + faces.Count > 0) _m.Motions.Add(new SolidMotion(Text(e, "name") is { Length: > 0 } name ? name : $"motion {k + 1}", tracks.Select(t => t.Times[^1]).Concat(faces.Select(f => f.Times[^1])).Max(), tracks) { Shapes = faces });
        }
    }

    private SolidShapeTrack? ShapeTrack(JsonElement channel, JsonElement samplers, int node)
    {
        int s = Whole(channel, "sampler"), mesh = Whole(At("nodes", node), "mesh");
        if (s < 0 || s >= samplers.GetArrayLength() || mesh < 0 || In(At("meshes", mesh), "primitives") is not { ValueKind: JsonValueKind.Array } pieces) return null;
        int count = pieces.EnumerateArray().Max(p => Count(p, "targets"));
        var times = List(Whole(samplers[s], "input"), out _, "moments");
        var values = List(Whole(samplers[s], "output"), out _, "shares of its shapes");
        bool curve = Text(samplers[s], "interpolation") == "CUBICSPLINE";
        if (count == 0 || times.Length == 0 || values.Length < times.Length * count * (curve ? 3 : 1)) return null;
        // Of a curve the values are taken without their slopes: a share goes straight from one to the next.
        if (curve) values = Enumerable.Range(0, times.Length).SelectMany(k => values.Skip((k * 3 + 1) * count).Take(count)).ToArray();
        var (names, usual) = Shapes(At("meshes", mesh), At("nodes", node), count);
        return new SolidShapeTrack(names, usual, Array.ConvertAll(times, v => (float)v), Array.ConvertAll(values, v => (float)v), Text(samplers[s], "interpolation") == "STEP");
    }
}
