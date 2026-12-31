using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Goes through a text file line by line and word by word, straight from its bytes: model files have millions of numbers.</summary>
internal ref struct ModelText
{
    private ReadOnlySpan<byte> _rest, _line;

    public ModelText(ReadOnlySpan<byte> all) { _rest = all; _line = default; Number = 0; }

    public int Number { get; private set; }

    /// <summary>The next line that is not empty; false at the end. A "\" at its end joins the line after it.</summary>
    public bool Next(bool joins = false)
    {
        while (_rest.Length > 0)
        {
            int end = _rest.IndexOf((byte)'\n');
            _line = Trim(end < 0 ? _rest : _rest[..end]);
            _rest = end < 0 ? default : _rest[(end + 1)..];
            Number++;
            if (joins && _line.Length > 0 && _line[^1] == (byte)'\\')
            {
                var whole = new List<byte>();
                while (_line.Length > 0 && _line[^1] == (byte)'\\')
                {
                    whole.AddRange(_line[..^1].ToArray());
                    whole.Add((byte)' ');
                    end = _rest.IndexOf((byte)'\n');
                    _line = Trim(end < 0 ? _rest : _rest[..end]);
                    _rest = end < 0 ? default : _rest[(end + 1)..];
                    Number++;
                }
                whole.AddRange(_line.ToArray());
                _line = whole.ToArray();
            }
            if (_line.Length > 0) return true;
        }
        return false;
    }

    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> l)
    {
        int a = 0, b = l.Length;
        while (a < b && l[a] <= 32) a++;
        while (b > a && l[b - 1] <= 32) b--;
        return l[a..b];
    }

    /// <summary>The next word of this line; empty when there is none.</summary>
    public ReadOnlySpan<byte> Word()
    {
        int end = 0;
        while (end < _line.Length && _line[end] > 32) end++;
        var word = _line[..end];
        _line = Trim(_line[end..]);
        return word;
    }

    public readonly bool More => _line.Length > 0;
    /// <summary>All that is left of this line.</summary>
    public readonly string Rest => Encoding.UTF8.GetString(_line);

    public double Value()
    {
        var word = Word();
        if (Utf8Parser.TryParse(word, out double v, out int used) && used == word.Length) return v;
        string text = Encoding.UTF8.GetString(word);
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
        throw new SolidModelException(text.Length == 0 ? $"line {Number} has too few numbers." : $"line {Number}: \"{(text.Length > 30 ? text[..30] + "…" : text)}\" is not a number.");
    }
}

/// <summary>OBJ files: places, faces with names and materials, and the material file beside them.</summary>
internal static class ObjFile
{
    public static void Read(byte[] bytes, ModelMaker m)
    {
        m.Kind = "OBJ";
        if (bytes.AsSpan(0, Math.Min(bytes.Length, 4096)).IndexOf((byte)0) >= 0) throw new SolidModelException("it is no text, so it is no OBJ file.");
        var materials = new Dictionary<string, SolidModelMaterial>(StringComparer.Ordinal);
        var plain = new SolidModelMaterial("");
        var material = plain;
        string? thing = null, group = null;
        bool things = bytes.AsSpan().IndexOf("\no "u8) >= 0 || bytes.AsSpan().StartsWith("o "u8), fresh = true;
        int lines = 0, curves = 0;
        var face = new List<ModelCorner>();
        var missing = new HashSet<string>();
        var t = new ModelText(bytes);
        while (t.Next(joins: true))
        {
            var word = t.Word();
            if (word[0] == (byte)'#') continue;
            if (word.SequenceEqual("v"u8))
            {
                m.Place(t.Value(), t.Value(), t.Value());
                // Some files write a colour after each place.
                double w = t.More ? t.Value() : 1;
                if (t.More) { double g = t.Value(), b = t.More ? t.Value() : 0; for (int k = m.C.Count / 3; k < m.P.Count / 3 - 1; k++) { m.C.Add(1); m.C.Add(1); m.C.Add(1); } m.C.Add(ModelMaker.Light(w)); m.C.Add(ModelMaker.Light(g)); m.C.Add(ModelMaker.Light(b)); }
            }
            else if (word.SequenceEqual("vt"u8)) { m.T.Add((float)t.Value()); m.T.Add(t.More ? (float)t.Value() : 0); }
            else if (word.SequenceEqual("vn"u8)) { m.N.Add((float)t.Value()); m.N.Add((float)t.Value()); m.N.Add((float)t.Value()); }
            else if (word.SequenceEqual("f"u8))
            {
                if (fresh) { m.Now((things ? thing : group) ?? (things ? group : null) ?? "", material); fresh = false; }
                face.Clear();
                while (t.More) face.Add(Corner(t.Word(), m, t.Number));
                m.Face(face);
            }
            else if (word.SequenceEqual("o"u8)) (thing, fresh) = (t.Rest, true);
            else if (word.SequenceEqual("g"u8)) (group, fresh) = (t.Rest, true);
            else if (word.SequenceEqual("usemtl"u8))
            {
                string name = t.Rest;
                fresh = true;
                if (materials.TryGetValue(name, out var known)) material = known;
                else { material = new SolidModelMaterial(name); if (materials.Count > 0 && missing.Add(name)) m.Notes.Add($"the material \"{name}\" is not in its material file, so it has a plain colour."); }
            }
            else if (word.SequenceEqual("mtllib"u8)) Materials(t.Rest, m, materials);
            else if (word.SequenceEqual("l"u8) || word.SequenceEqual("p"u8)) lines++;
            else if (word.SequenceEqual("curv"u8) || word.SequenceEqual("surf"u8) || word.SequenceEqual("curv2"u8)) curves++;
        }
        if (lines > 0) m.Notes.Add("its loose lines and points are left out: only faces are shown.");
        if (curves > 0) m.Notes.Add("its curved surfaces are left out: only faces are shown. Save it as a mesh to have them.");
    }

    private static ModelCorner Corner(ReadOnlySpan<byte> word, ModelMaker m, int line)
    {
        Span<int> number = stackalloc int[3];
        number.Fill(0);
        for (int k = 0; k < 3 && word.Length > 0; k++)
        {
            int end = word.IndexOf((byte)'/');
            var one = end < 0 ? word : word[..end];
            word = end < 0 ? default : word[(end + 1)..];
            if (one.Length > 0 && (!Utf8Parser.TryParse(one, out number[k], out int used) || used != one.Length)) throw new SolidModelException($"line {line}: the face names \"{Encoding.UTF8.GetString(one)}\", which is no number of a point.");
        }
        // Numbers count from 1; negative ones from the end.
        static int Of(int n, int all, int line, string what)
        {
            if (n == 0) return -1;
            int at = n > 0 ? n - 1 : all + n;
            return at >= 0 && at < all ? at : throw new SolidModelException($"line {line}: the face names {what} {n}, but there are only {all}.");
        }
        if (number[0] == 0) throw new SolidModelException($"line {line}: a face needs the numbers of its points.");
        return new(Of(number[0], m.P.Count / 3, line, "point"), Of(number[1], m.T.Count / 2, line, "picture place"), Of(number[2], m.N.Count / 3, line, "direction"));
    }

    private static void Materials(string names, ModelMaker m, Dictionary<string, SolidModelMaterial> into)
    {
        foreach (var file in names.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase) && names.IndexOf(".mtl", StringComparison.OrdinalIgnoreCase) == names.Length - 4 ? new[] { names } : names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (m.Find(file, "its material file") is not { } path) continue;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { m.Notes.Add($"its material file could not be read: {ex.Message}"); continue; }
            var now = new SolidModelMaterial("");
            double? shine = null, rough = null;
            void Keep() { if (now.Name.Length > 0) into[now.Name] = now with { Rough = Math.Clamp(rough ?? (shine is { } s ? Math.Pow(2 / (s + 2), 0.35) : 0.6), 0.03, 1) }; }
            var t = new ModelText(bytes);
            while (t.Next())
            {
                string word = Encoding.UTF8.GetString(t.Word()).ToLowerInvariant();
                if (word.StartsWith('#')) continue;
                static int Part(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
                static string Three(ref ModelText t) { double r = t.Value(), g = t.More ? t.Value() : r, b = t.More ? t.Value() : r; return $"#{Part(r):X2}{Part(g):X2}{Part(b):X2}"; }
                try
                {
                    switch (word)
                    {
                        case "newmtl": Keep(); (now, shine, rough) = (new SolidModelMaterial(t.Rest), null, null); break;
                        case "kd": now = now with { Color = Three(ref t) }; break;
                        case "ke": now = now with { Glow = Three(ref t) }; break;
                        case "ns": shine = Math.Clamp(t.Value(), 0, 1000); break;
                        case "d": if (t.Rest.StartsWith('-')) t.Word(); now = now with { Opacity = Math.Clamp(t.Value(), 0, 1) }; break;
                        case "tr": now = now with { Opacity = Math.Clamp(1 - t.Value(), 0, 1) }; break;
                        case "pr": rough = t.Value(); break;
                        case "pm": now = now with { Metal = Math.Clamp(t.Value(), 0, 1) }; break;
                        case "map_kd": now = now with { Picture = m.Picture(File_(t.Rest, out _), $"the picture of \"{now.Name}\"") }; break;
                        case "map_ke": now = now with { GlowPicture = m.Picture(File_(t.Rest, out _), $"the glow picture of \"{now.Name}\""), Glow = now.Glow == "#000000" ? "#FFFFFF" : now.Glow }; break;
                        case "map_bump": case "bump": { var name = File_(t.Rest, out double k); now = now with { Bump = m.Picture(name, $"the bump picture of \"{now.Name}\""), Strength = k }; break; }
                        case "norm": case "map_kn": { var name = File_(t.Rest, out double k); now = now with { Normal = m.Picture(name, $"the normal picture of \"{now.Name}\""), Strength = k }; break; }
                    }
                }
                catch (SolidModelException ex) { m.Notes.Add($"in its material file, {ex.Message}"); }
            }
            Keep();
        }
    }

    /// <summary>The file a map names, after its options ("-bm 0.5 -s 1 1 1 name.png").</summary>
    private static string File_(string text, out double strength)
    {
        strength = 1;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && words[0].Length > 1 && words[0][0] == '-' && char.IsLetter(words[0][1]))
        {
            string option = words[0].ToLowerInvariant();
            words.RemoveAt(0);
            if (option == "-bm" && double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double k)) strength = k;
            for (int most = option switch { "-o" or "-s" or "-t" => 3, "-mm" => 2, _ => 1 }; most > 0 && words.Count > 1 && (option is not ("-o" or "-s" or "-t" or "-mm") || double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)); most--) words.RemoveAt(0);
        }
        return string.Join(' ', words);
    }
}

/// <summary>STL files: triangles only, as text or as numbers.</summary>
internal static class StlFile
{
    public static void Read(byte[] bytes, ModelMaker m)
    {
        m.Kind = "STL";
        var stuff = new SolidModelMaterial("");
        long said = bytes.Length >= 84 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(80)) : -1;
        // Many files in bytes begin with "solid" as well, but only they have a zero in them.
        bool text = bytes.AsSpan(0, Math.Min(5, bytes.Length)).SequenceEqual("solid"u8) && bytes.AsSpan(0, Math.Min(2048, bytes.Length)).IndexOf((byte)0) < 0;
        if (said >= 0 && bytes.Length == 84 + said * 50 || !text)
        {
            if (said < 0) throw new SolidModelException("it is too short to be an STL file.");
            if (said > SolidModels.MostTriangles) throw new SolidModelException(said > (bytes.Length - 84) / 50 ? "it says it has far more triangles than fit in it: it is damaged, or no STL file." : $"it has {said.ToString("N0", CultureInfo.InvariantCulture)} triangles; up to {SolidModels.MostTriangles.ToString("N0", CultureInfo.InvariantCulture)} are shown. Save it with fewer.");
            if (84 + said * 50 > bytes.Length) throw new SolidModelException($"it says it has {said:N0} triangles, but only {(bytes.Length - 84) / 50:N0} are in it: it is not complete.");
            m.Now(m.Stem, stuff);
            for (int k = 0, at = 84; k < said; k++, at += 50)
            {
                float F(int o) => BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at + o));
                int a = m.Place(F(12), F(16), F(20)), b = m.Place(F(24), F(28), F(32)), c = m.Place(F(36), F(40), F(44));
                m.Triangle(new(a, -1, -1), new(b, -1, -1), new(c, -1, -1));
            }
            return;
        }
        var t = new ModelText(bytes);
        var corner = new List<ModelCorner>();
        string name = "";
        int number = 0;
        while (t.Next())
        {
            var word = t.Word();
            if (word.SequenceEqual("vertex"u8)) corner.Add(new(m.Place(t.Value(), t.Value(), t.Value()), -1, -1));
            else if (word.SequenceEqual("endloop"u8)) { m.Face(corner); corner.Clear(); }
            else if (word.SequenceEqual("solid"u8)) { name = t.Rest is { Length: > 0 } given ? given : ++number == 1 ? m.Stem : ""; m.Now(name, stuff); }
            else if (!(word.SequenceEqual("facet"u8) || word.SequenceEqual("outer"u8) || word.SequenceEqual("endfacet"u8) || word.SequenceEqual("endsolid"u8)))
                throw new SolidModelException($"line {t.Number}: \"{Encoding.UTF8.GetString(word[..Math.Min(20, word.Length)])}\" does not belong in an STL file.");
        }
    }
}

/// <summary>PLY files: points with what belongs to them, and faces, as text or as numbers.</summary>
internal static class PlyFile
{
    private sealed record Column(string Name, string Type, string? Count);
    private sealed record Element(string Name, long Count, List<Column> Columns);

    public static void Read(byte[] bytes, ModelMaker m)
    {
        m.Kind = "PLY";
        if (!bytes.AsSpan().StartsWith("ply"u8)) throw new SolidModelException("it does not begin with \"ply\", so it is no PLY file.");
        int end = bytes.AsSpan().IndexOf("end_header"u8);
        if (end < 0) throw new SolidModelException("its head has no end (\"end_header\"): it is damaged.");
        var head = new ModelText(bytes.AsSpan(0, end));
        var all = new List<Element>();
        string how = "";
        while (head.Next())
        {
            var words = (Encoding.UTF8.GetString(head.Word()) + " " + head.Rest).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words[0] == "format" && words.Length > 1) how = words[1];
            else if (words[0] == "element" && words.Length > 2 && long.TryParse(words[2], out long n) && n >= 0) all.Add(new(words[1], n, new()));
            else if (words[0] == "property" && all.Count > 0 && words.Length > 2) all[^1].Columns.Add(words[1] == "list" && words.Length > 4 ? new(words[4], words[3], words[2]) : new(words[2], words[1], null));
        }
        int at = end + "end_header".Length;
        if (at < bytes.Length && bytes[at] == (byte)'\r') at++;
        if (at < bytes.Length && bytes[at] == (byte)'\n') at++;
        if (all.FirstOrDefault(e => e.Name == "face") is { Count: > SolidModels.MostTriangles } many) throw new SolidModelException($"it has {many.Count.ToString("N0", CultureInfo.InvariantCulture)} faces; up to {SolidModels.MostTriangles.ToString("N0", CultureInfo.InvariantCulture)} are shown.");
        bool text = how == "ascii", little = how == "binary_little_endian";
        if (!text && !little && how != "binary_big_endian") throw new SolidModelException($"it is written in a way that is not known here (\"{how}\").");
        m.Now(m.Stem, new SolidModelMaterial(""));
        var t = new ModelText(bytes.AsSpan(Math.Min(at, bytes.Length)));
        var data = bytes.AsSpan();
        foreach (var e in all)
        {
            bool points = e.Name == "vertex", faces = e.Name == "face";
            int Of(params string[] names) => e.Columns.FindIndex(c => c.Count is null && names.Contains(c.Name, StringComparer.OrdinalIgnoreCase));
            int x = Of("x"), y = Of("y"), z = Of("z"), nx = Of("nx"), ny = Of("ny"), nz = Of("nz"), u = Of("u", "s", "texture_u"), v = Of("v", "t", "texture_v"), r = Of("red", "diffuse_red", "r"), g = Of("green", "diffuse_green", "g"), b = Of("blue", "diffuse_blue", "b");
            int list = e.Columns.FindIndex(c => c.Count is not null && c.Name.StartsWith("vertex_ind", StringComparison.OrdinalIgnoreCase));
            if (points && (x < 0 || y < 0 || z < 0)) throw new SolidModelException("its points have no x, y and z.");
            if (faces && list < 0) throw new SolidModelException("its faces do not say which points they have.");
            // Without properties they take no room, however many there are said to be.
            if (!text && e.Columns.Count == 0) continue;
            var row = new double[e.Columns.Count];
            var corners = new List<ModelCorner>();
            var small = e.Columns.Select(c => c.Type is "uchar" or "uint8" or "char" or "int8").ToArray();
            for (long k = 0; k < e.Count; k++)
            {
                if (text && !t.Next()) throw new SolidModelException($"it ends too early: {e.Count:N0} of \"{e.Name}\" are announced, {k:N0} are there.");
                for (int c = 0; c < e.Columns.Count; c++)
                {
                    var column = e.Columns[c];
                    if (column.Count is null) { row[c] = text ? t.Value() : Number(data, ref at, column.Type, little); continue; }
                    int n = (int)(text ? t.Value() : Number(data, ref at, column.Count, little));
                    if (n is < 0 or > 100_000) throw new SolidModelException("a face has a senseless number of points: it is damaged.");
                    for (int i = 0; i < n; i++)
                    {
                        double one = text ? t.Value() : Number(data, ref at, column.Type, little);
                        if (!faces || c != list) continue;
                        int p = (int)one;
                        if (p < 0 || p >= m.P.Count / 3) throw new SolidModelException($"a face names point {p:N0}, but there are only {m.P.Count / 3:N0}.");
                        corners.Add(new(p, m.T.Count > 0 ? p : -1, m.N.Count > 0 ? p : -1));
                    }
                }
                if (points)
                {
                    m.Place(row[x], row[y], row[z]);
                    if (nx >= 0 && ny >= 0 && nz >= 0) { m.N.Add((float)row[nx]); m.N.Add((float)row[ny]); m.N.Add((float)row[nz]); }
                    if (u >= 0 && v >= 0) { m.T.Add((float)row[u]); m.T.Add((float)row[v]); }
                    if (r >= 0 && g >= 0 && b >= 0) { double most = small[r] ? 255 : 1; m.C.Add(ModelMaker.Light(row[r] / most)); m.C.Add(ModelMaker.Light(row[g] / most)); m.C.Add(ModelMaker.Light(row[b] / most)); }
                }
                else if (faces) { m.Face(corners); corners.Clear(); }
            }
        }
    }

    private static double Number(ReadOnlySpan<byte> data, ref int at, string type, bool little)
    {
        int size = type switch { "char" or "int8" or "uchar" or "uint8" => 1, "short" or "int16" or "ushort" or "uint16" => 2, "int" or "int32" or "uint" or "uint32" or "float" or "float32" => 4, "double" or "float64" => 8, _ => throw new SolidModelException($"it has numbers of a kind that is not known here (\"{type}\").") };
        if (at + size > data.Length) throw new SolidModelException("it ends too early: it is not complete.");
        var one = data.Slice(at, size);
        at += size;
        return type switch
        {
            "char" or "int8" => (sbyte)one[0],
            "uchar" or "uint8" => one[0],
            "short" or "int16" => little ? BinaryPrimitives.ReadInt16LittleEndian(one) : BinaryPrimitives.ReadInt16BigEndian(one),
            "ushort" or "uint16" => little ? BinaryPrimitives.ReadUInt16LittleEndian(one) : BinaryPrimitives.ReadUInt16BigEndian(one),
            "int" or "int32" => little ? BinaryPrimitives.ReadInt32LittleEndian(one) : BinaryPrimitives.ReadInt32BigEndian(one),
            "uint" or "uint32" => little ? BinaryPrimitives.ReadUInt32LittleEndian(one) : BinaryPrimitives.ReadUInt32BigEndian(one),
            "float" or "float32" => little ? BinaryPrimitives.ReadSingleLittleEndian(one) : BinaryPrimitives.ReadSingleBigEndian(one),
            _ => little ? BinaryPrimitives.ReadDoubleLittleEndian(one) : BinaryPrimitives.ReadDoubleBigEndian(one),
        };
    }
}
