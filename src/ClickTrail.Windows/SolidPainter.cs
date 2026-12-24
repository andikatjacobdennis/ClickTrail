using System.Runtime.InteropServices;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Where the scene's own place is in a picture that may be larger than it, and how soft the picture's sides are (all in points of the picture).</summary>
internal readonly record struct SolidWindow(double X, double Y, double W, double H, double Left = 0, double Top = 0, double Right = 0, double Bottom = 0)
{
    /// <summary>From the place's own −1 to 1 to the picture's: times this, then moved by that.</summary>
    public (double Sx, double Sy, double Ox, double Oy) Into(int w, int h) => (W / w, H / h, (X * 2 + W) / w - 1, 1 - (Y * 2 + H) / h);
}

/// <summary>
/// Paints 3D pictures (<see cref="SolidFrame"/>) with the computer's graphics, or with the system's own software graphics
/// where there are none. One is kept for the whole program; the drawers of a video take turns. The same frame at the same
/// size always gives the same picture on a computer.
/// </summary>
internal sealed partial class SolidPainter : IDisposable
{
    private const int AroundSide = 256, CopyNumbers = 28, StrokeNumbers = 16, PassNumbers = 256, MapNumbers = 24;

    /// <summary>
    /// How finely it draws: how many times each picture is drawn with everything moved a very little, how large the maps of
    /// what stands in the light are, and along how many ways the shadows on the ground are thrown.
    /// </summary>
    private readonly record struct Care(int Passes, int Lamp, int Sky, int Fall, int Ways, int Lit, int LitWays)
    {
        public static Care Of(bool software) => Quick ? new(4, 512, 256, 192, 24, 256, 12) : software ? new(12, 1024, 512, 384, 64, 768, 32) : new(24, 1024, 512, 512, 128, 1024, 48);
    }

    /// <summary>For the tests: quickly drawn pictures, a little rough.</summary>
    internal static bool Quick { get; set; }

    // ------------------------------------------------------------------ one for the program

    private static readonly object Guard = new();
    private static readonly SolidPainter?[] Ones = new SolidPainter?[2];
    private static readonly string?[] Failed = new string?[2];

    /// <summary>The processor draws, even when the computer has graphics: for the tests, and to compare (the variable CT_SOFTWARE_3D does the same).</summary>
    internal static bool SoftwareOnly { get; set; } = Environment.GetEnvironmentVariable("CT_SOFTWARE_3D") is { Length: > 0 } wish && wish != "0";
    /// <summary>For the tests: as if no graphics could be used at all.</summary>
    internal static bool NoGraphics { get; set; } = Environment.GetEnvironmentVariable("CT_SOFTWARE_3D") == "plain";

    /// <summary>What the render's notes should say about how the 3D scenes were drawn; null when all was as usual.</summary>
    public static string? Note { get; private set; }

    /// <summary>
    /// Paints a picture: four bytes a point (blue, green, red and how solid it is; the colours already counted with it).
    /// Null when neither the computer's graphics nor the system's could do it: then it has to be drawn plainly.
    /// </summary>
    /// <param name="unit">How many points of this picture one of a full-HD frame takes, for the widths of lines.</param>
    /// <param name="window">Where in the picture the scene's own place is; without it, all of it.</param>
    public static byte[]? Picture(SolidFrame frame, int width, int height, FigureInks inks, double unit, SolidWindow? window = null) => Picture(frame, width, height, inks, unit, window, SoftwareOnly);

    /// <summary>The same, by the processor or by the computer's graphics, whatever the program uses otherwise.</summary>
    internal static byte[]? Picture(SolidFrame frame, int width, int height, FigureInks inks, double unit, SolidWindow? window, bool software)
    {
        var place = window ?? new SolidWindow(0, 0, width, height);
        lock (Guard)
        {
            for (int kind = software ? 1 : 0; kind < 2 && !NoGraphics; kind++)
                for (int go = 0; go < 2 && Failed[kind] is null; go++)
                {
                    try
                    {
                        if (Ones[kind] is { } other && other._care != Care.Of(kind == 1)) { other.Dispose(); Ones[kind] = null; }
                        var made = (Ones[kind] ??= new SolidPainter(kind == 1)).Paint(frame, width, height, inks, unit, place);
                        if (kind == 1 && !software) Note = "This computer's graphics could not be used for the 3D scenes, so the processor drew them: nearly the same picture, but slower.";
                        return made;
                    }
                    catch (Exception e) when (e is GraphicsException or DllNotFoundException or EntryPointNotFoundException)
                    {
                        // Graphics that were reset (a driver was updated, the computer slept) are asked for once more.
                        bool lost = Ones[kind] is { } old && old._g.Lost;
                        Ones[kind]?.Dispose();
                        Ones[kind] = null;
                        if (!lost || go == 1) Failed[kind] = e.Message;
                    }
                }
            Note = "The 3D scenes are drawn plainly, without shadows, fine light, pictures on shapes and mirrors, because this computer's graphics could not be used" + (Failed[1] is { } why ? $" ({why.TrimEnd('.')})." : ".");
            return null;
        }
    }

    /// <summary>How many times a picture is drawn, and how it was done last: for measuring.</summary>
    internal static (bool Software, double Seconds) Last { get; private set; }

    // ------------------------------------------------------------------ what it holds

    private readonly Graphics3D _g;
    private readonly Held _meshVs, _meshPs, _aroundPs, _glassPs, _mapVs, _mapPs, _floorVs, _floorPs, _strokeVs, _strokePs, _behindPs, _wholeVs, _addPs, _lastPs;
    private readonly Held _points, _strokes, _pass, _map, _soft, _nearer, _replace, _over, _add, _nothing;
    private readonly Held _near, _nearQuiet, _behind, _always, _both, _within, _bias;
    private readonly Held _fallVs, _fallPs, _fallAddPs, _fallen, _most, _under, _therePs;
    private readonly Target _lampMaps, _skyMaps, _skyColours;
    private Target? _fall, _fallSum, _fallColour, _lit, _litSum, _fallSoft;
    private readonly Held _floorSoftPs;
    private readonly List<Target> _around = new();
    private readonly Target?[] _four = new Target?[4];
    private Target? _copy, _depth, _sum, _last;
    private readonly Care _care;
    private Held? _staging, _copies, _lines;
    private int _copyRoom, _lineRoom;

    private sealed class OnCard(Held points, Held numbers, int count) : IDisposable
    {
        public Held Points { get; } = points;
        public Held Numbers { get; } = numbers;
        public int Count { get; } = count;
        public long Bytes { get; init; }
        public long Used;
        public void Dispose() { Points.Dispose(); Numbers.Dispose(); }
    }
    private readonly Dictionary<string, OnCard> _meshes = new(StringComparer.Ordinal);
    private long _clock, _pictureBegan, _meshBytes;
    private const long MostMeshBytes = 300L << 20;

    private SolidPainter(bool software)
    {
        // The shaders are built first: without them there is no use for a device.
        _care = Care.Of(software);
        Parallel.ForEach(SolidShaders.All, name => SolidShaders.Of(name));
        _g = new Graphics3D(software);
        Held Vs(string name) => _g.VertexShader(SolidShaders.Of(name));
        Held Ps(string name) => _g.PixelShader(SolidShaders.Of(name));
        (_meshVs, _mapVs, _floorVs, _strokeVs, _wholeVs) = (Vs("MeshVS"), Vs("MapVS"), Vs("FloorVS"), Vs("StrokeVS"), Vs("WholeVS"));
        (_meshPs, _aroundPs, _glassPs, _mapPs, _floorPs, _strokePs, _behindPs, _addPs, _lastPs) = (Ps("MeshPS"), Ps("AroundPS"), Ps("GlassPS"), Ps("MapPS"), Ps("FloorPS"), Ps("StrokePS"), Ps("BehindPS"), Ps("AddPS"), Ps("LastPS"));
        _points = _g.Layout(SolidShaders.Of("MeshVS"), ("POSITION", 0, 3, false), ("NORMAL", 0, 3, false), ("TEXCOORD", 0, 2, false), ("COLOR", 0, 4, false),
            ("PLACE", 0, 4, true), ("PLACE", 1, 4, true), ("PLACE", 2, 4, true), ("TINT", 0, 4, true), ("STUFF", 0, 4, true), ("STUFF", 1, 4, true), ("STUFF", 2, 4, true));
        _strokes = _g.Layout(SolidShaders.Of("StrokeVS"), ("FROM", 0, 4, true), ("TO", 0, 4, true), ("TINT", 0, 4, true), ("ALONG", 0, 4, true));
        (_fallVs, _fallPs, _fallAddPs, _most) = (Vs("FallVS"), Ps("FallPS"), Ps("FallAddPS"), _g.Blend(Graphics3D.Mix.Most));
        _fallen = _g.Layout(SolidShaders.Of("FallVS"), 4, new[] { ("POSITION", 0, 3, false), ("NORMAL", 0, 3, false), ("TEXCOORD", 0, 2, false), ("COLOR", 0, 4, false),
            ("PLACE", 0, 4, true), ("PLACE", 1, 4, true), ("PLACE", 2, 4, true), ("TINT", 0, 4, true), ("STUFF", 0, 4, true), ("STUFF", 1, 4, true), ("STUFF", 2, 4, true) });
        (_pass, _map) = (_g.Changing(PassNumbers * 4, 4), _g.Changing(MapNumbers * 4, 4));
        (_under, _within, _therePs) = (_g.Blend(Graphics3D.Mix.Under), _g.Raster(1, within: true), Ps("TherePS"));
        (_floorSoftPs, _repeated, _wide) = (Ps("FloorSoftPS"), _g.Repeating(false), _g.Repeating(true));
        (_soft, _nearer) = (_g.Sampler(false), _g.Sampler(true));
        (_replace, _over, _add, _nothing) = (_g.Blend(Graphics3D.Mix.Replace), _g.Blend(Graphics3D.Mix.Over), _g.Blend(Graphics3D.Mix.Add), _g.Blend(Graphics3D.Mix.Replace, colours: false));
        (_near, _nearQuiet, _behind, _always) = (_g.DepthRule(2, true), _g.DepthRule(4, false), _g.DepthRule(5, false), _g.DepthRule(0, false));
        (_both, _bias) = (_g.Raster(1), _g.Raster(1, 0, 1.6f, clip: false));
        _lampMaps = _g.Depths(_care.Lamp, _care.Lamp, SolidShaders.Lamps, read: true);
        _skyMaps = _g.Depths(_care.Sky, _care.Sky, SolidShaders.Skies, read: true);
        _skyColours = _g.Colours(_care.Sky, _care.Sky, Graphics3D.Rgba8, SolidShaders.Skies);
    }

    public void Dispose()
    {
        foreach (var m in _meshes.Values) m.Dispose();
        foreach (var t in _around) t.Dispose();
        Undress();
        foreach (var t in new[] { _lampMaps, _skyMaps, _skyColours, _copy, _depth, _sum, _last, _fall, _fallSum, _fallColour, _lit, _litSum, _fallSoft }.Concat(_four)) t?.Dispose();
        foreach (var h in new[] { _floorSoftPs, _repeated, _wide }) h.Dispose();
        foreach (var h in new[] { _fallVs, _fallPs, _fallAddPs, _fallen, _most, _under, _within, _therePs, _meshVs, _meshPs, _aroundPs, _glassPs, _mapVs, _mapPs, _floorVs, _floorPs, _strokeVs, _strokePs, _behindPs, _wholeVs, _addPs, _lastPs, _points, _strokes, _pass, _map, _soft, _nearer,
                     _replace, _over, _add, _nothing, _near, _nearQuiet, _behind, _always, _both, _bias, _staging, _copies, _lines }) h?.Dispose();
        _g.Dispose();
    }

    private void Sized(int w, int h)
    {
        if (_four[3] is { } now && now.Width == w && now.Height == h) return;
        foreach (var t in new[] { _copy, _depth, _sum, _last, _bright }.Concat(_four)) t?.Dispose();
        _staging?.Dispose();
        (_four[3], _copy, _bright) = (null, null, null);
        _depth = _g.Depths(w, h);
        _sum = _g.Colours(w, h, Graphics3D.Rgba32F);
        _last = _g.Colours(w, h, Graphics3D.Bgra8);
        _staging = _g.Staging(w, h, Graphics3D.Bgra8);
        for (int k = 0; k < 4; k++) _four[k] = _g.Colours(w, h, Graphics3D.Rgba16F);
    }

    private OnCard Card(SolidMesh mesh)
    {
        if (!_meshes.TryGetValue(mesh.Key, out var card))
        {
            // Those that were not used for longest go when there are many of them, or very large ones; never one of this picture.
            long bytes = mesh.Points.LongLength * 4 + mesh.Faces.LongLength * 4;
            if (_meshes.Count > 160 || _meshBytes + bytes > MostMeshBytes)
                foreach (var old in _meshes.Where(m => m.Value.Used <= _pictureBegan).OrderBy(m => m.Value.Used).ToList())
                {
                    if (_meshes.Count <= 100 && _meshBytes + bytes <= MostMeshBytes) break;
                    _meshBytes -= old.Value.Bytes;
                    old.Value.Dispose();
                    _meshes.Remove(old.Key);
                }
            _meshes[mesh.Key] = card = new OnCard(_g.Buffer<float>(mesh.Points, 1), _g.Buffer<int>(mesh.Faces, 2), mesh.Faces.Length) { Bytes = bytes };
            _meshBytes += bytes;
        }
        card.Used = ++_clock;
        return card;
    }

    // ------------------------------------------------------------------ one picture

    /// <summary>Copies of one mesh that are drawn together.</summary>
    private readonly record struct Batch(OnCard Mesh, int First, int Count, bool Casts, bool Glass, int Around, bool Whole)
    {
        /// <summary>What lies on it, when it has more than a colour.</summary>
        public SolidDress? Dress { get; init; }
        public bool Hologram { get; init; }
        public bool Frosted { get; init; }
        /// <summary>Its shape is cut out by its picture, or it is only partly built.</summary>
        public bool Holes => Dress is { } d && (d.Holes != 0 && d.Picture is not null || d.Scan is not null);
        /// <summary>Whether it is there is not known from its points alone.</summary>
        public bool Sparse => Holes || Hologram || Dress?.Own is not null;
        /// <summary>Coarser copies of a heavy mesh, for the light from all round and for the shade on the ground: both are soft.</summary>
        public required OnCard Sky { get; init; }
        public required OnCard Fall { get; init; }
        /// <summary>The boxes of its parts, for what lies behind it.</summary>
        public IReadOnlyList<SolidPart> Parts { get; init; } = Array.Empty<SolidPart>();
    }

    private byte[] Paint(SolidFrame f, int w, int h, FigureInks inks, double unit, SolidWindow window)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        _pictureBegan = _clock;
        Sized(w, h);
        var look = _look = SolidColours.Of(f.Look, inks);
        var (batches, copies, mirrors) = Copies(f, look);
        var strokes = SolidStrokes.Of(f, look, (int)window.H, (int)window.W, unit);
        Fill(ref _copies, ref _copyRoom, copies, CopyNumbers);
        Fill(ref _lines, ref _lineRoom, strokes, StrokeNumbers);
        int lines = strokes.Count / StrokeNumbers;
        bool glass = batches.Any(b => b.Glass), floor = f.Ground is not null && f.Look != SolidLook.Blueprint && f.Camera.Eye.Z > f.Ground.Level;
        bool mirror = floor && f.Ground is { Mirror: > 0.005 } && f.Look != SolidLook.Sketch;
        // The floor is drawn once, behind all the rest; with every pass when it is seen through glass, or when the camera makes it soft.
        bool often = floor && (glass || f.Camera.Blur > 0 || f.Shutter is not null);
        if (glass)
        {
            bool frosted = batches.Any(b => b.Frosted);
            if (_copy is not null && _frost != frosted) { _copy.Dispose(); _copy = null; }
            _copy ??= _g.Colours(w, h, Graphics3D.Rgba16F, mips: _frost = frosted);
        }
        Dressing(batches, f);

        _g.Samplers(_soft, _nearer, _repeated, _wide);
        _g.Clear(_sum!.Drawn[0], 0, 0, 0, 0);
        var numbers = new float[PassNumbers];
        var (left, top, right, bottom) = Seen(f, w, h, unit, window, mirror);
        _g.Within(left, top, right, bottom);
        var care = _care with { Passes = Passes(f, h) };
        int passes = care.Passes;
        var box = floor ? ShadowBox(f, look) : default;
        for (int pass = 0; pass < passes; pass++)
        {
            var maps = Numbers(numbers, f, look, w, h, unit, window, pass, care, box);
            Maps(maps, batches, pass, f.Lamps.Count);
            _g.Numbers(0, _pass);
            if (pass == 0 && mirrors.Count > 0) Surroundings(mirrors, batches, numbers, f);
            if (pass == 0 && floor) { _g.Write<float>(_pass, numbers); Falls(batches, f, look, box); }
            _g.Write<float>(_pass, numbers);
            Scene(_four[pass % 4]!, batches, lines, mirror, often, glass, numbers, mirrors);
            if (_heavy) _g.Now();
            if (pass % 4 < 3) continue;
            // Four of them are added to the whole at once.
            _g.Textures(3, (Held?)null);
            _g.Into(_sum.Drawn[0], null, w, h);
            _g.Rules(_add, _always, _within);
            _g.Points(null, null, 0);
            _g.Use(_wholeVs, _addPs);
            _g.Textures(8, _four[0]!.Seen, _four[1]!.Seen, _four[2]!.Seen, _four[3]!.Seen);
            _g.DrawPlain(3);
            _g.Textures(8, null, null, null, null);
        }
        _g.Numbers(0, _pass);
        if (floor && !often)
        {
            // Seen from the middle of its point, not from the last pass's own.
            Numbers(numbers, f, look, w, h, unit, window, -1, care, box);
            _g.Write<float>(_pass, numbers);
            _g.Into(_sum.Drawn[0], null, w, h);
            Floor(_both);
        }
        if (f.Glow > 0) Shine(w, h, numbers);
        _g.Into(_last!.Drawn[0], null, w, h);
        _g.Rules(_replace, _always, _both);
        _g.Points(null, null, 0);
        _g.Use(_wholeVs, _lastPs);
        _g.Textures(3, _sum.Seen);
        _g.Textures(8, f.Glow > 0 ? _bright!.Seen : null);
        _g.DrawPlain(3);
        var pixels = GC.AllocateUninitializedArray<byte>(w * h * 4);
        _g.Read(_staging!, _last.Texture, w, h, pixels);
        _g.Rest();
        Last = (_g.Software, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds);
        return pixels;
    }

    /// <summary>How often the picture is drawn: more often when the camera moves fast, and when what is out of focus is very soft, or its edges would be seen one by one.</summary>
    private int Passes(SolidFrame f, int h)
    {
        var c = f.Camera;
        if (c.Blur <= 0) return f.Shutter is null ? Math.Min(16, _care.Passes) : _care.Passes;
        double middle = (f.Room.Middle - c.Eye).Dot(c.Forward), near = Math.Max(c.Focus * 0.2, middle - f.Room.Reach), far = Math.Max(near, middle + f.Room.Reach);
        double soft = c.Blur * c.Zoom(1).Y * h * 0.5 * Math.Max(Math.Abs(1 / c.Focus - 1 / near), Math.Abs(1 / c.Focus - 1 / far));
        return Math.Clamp((int)Math.Ceiling(_care.Passes * (0.8 + soft / 18) / 4) * 4, _care.Passes, _care.Passes * 3);
    }

    private void Fill(ref Held? buffer, ref int room, List<float> numbers, int one)
    {
        if (numbers.Count == 0) return;
        if (buffer is null || room < numbers.Count)
        {
            buffer?.Dispose();
            room = Math.Max(numbers.Count * 5 / 4, one * 64);
            buffer = _g.Changing(room * 4, 1);
        }
        _g.Write<float>(buffer, CollectionsMarshal.AsSpan(numbers));
    }

    /// <summary>The part of the picture in which shapes and lines are seen: nothing is drawn outside it.</summary>
    private static (int Left, int Top, int Right, int Bottom) Seen(SolidFrame f, int w, int h, double unit, SolidWindow window, bool mirror)
    {
        double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9, more = 8 * unit + 3;
        var (sx, sy, ox, oy) = window.Into(w, h);
        double level = f.Ground?.Level ?? 0;
        foreach (var c in f.Shutter is { } s ? new[] { s.First, s.First.To(s.Last, 0.5), s.Last } : new[] { f.Camera })
        {
            V3 forward = c.Forward, across = c.Across, rise = c.Rise;
            var (zx, zy) = c.Zoom(window.W / window.H);
            double near = Math.Max(0.02, (c.Target - c.Eye).Length * 0.05), soft = c.Blur * zy * h * 0.5;
            bool See(V3 p)
            {
                for (int k = 0; k < (mirror ? 2 : 1); k++)
                {
                    var d = (k == 0 ? p : new V3(p.X, p.Y, 2 * level - p.Z)) - c.Eye;
                    double z = d.Dot(forward);
                    if (z < near) return false;
                    double x = (d.Dot(across) * zx / z * sx + ox + 1) * w / 2, y = (1 - d.Dot(rise) * zy / z * sy - oy) * h / 2, wide = more + soft * Math.Abs(1 / z - 1 / Math.Max(0.01, c.Focus));
                    (x0, y0, x1, y1) = (Math.Min(x0, x - wide), Math.Min(y0, y - wide), Math.Max(x1, x + wide), Math.Max(y1, y + wide));
                }
                return true;
            }
            foreach (var p in f.Parts)
                for (int k = 0; k < 8; k++)
                    if (!See(p.At.Of(new V3((k & 1) == 0 ? p.Mesh.Low.X : p.Mesh.High.X, (k & 2) == 0 ? p.Mesh.Low.Y : p.Mesh.High.Y, (k & 4) == 0 ? p.Mesh.Low.Z : p.Mesh.High.Z)))) return (0, 0, w, h);
            foreach (var l in f.Lines)
                foreach (var p in l.Points)
                    if (!See(p)) return (0, 0, w, h);
        }
        return ((int)Math.Clamp(x0, 0, w), (int)Math.Clamp(y0, 0, h), (int)Math.Clamp(Math.Ceiling(x1), 0, w), (int)Math.Clamp(Math.Ceiling(y1), 0, h));
    }

    /// <summary>The floor behind what is drawn already.</summary>
    private void Floor(Held within)
    {
        _g.Rules(_under, _always, within);
        _g.Points(null, null, 0);
        _g.Use(_floorVs, _floorPs);
        _g.Textures(5, null, _fallSoft?.Seen, _litSum?.Seen);
        _g.DrawPlain(64 * 3);
        _g.Textures(5, null, null, null);
    }

    /// <summary>Everything drawn once into a picture: first what the floor mirrors, then shapes, lines, the floor behind them, and what is of glass.</summary>
    private void Scene(Target into, List<Batch> batches, int lines, bool mirror, bool floor, bool glass, float[] numbers, List<(SolidPart Part, int Batch)> mirrors)
    {
        _g.Textures(0, null, null, null, null, null);
        _g.Into(into.Drawn[0], _depth!.Drawn[0], into.Width, into.Height);
        _g.Clear(into.Drawn[0], 0, 0, 0, 0);
        _g.ClearDepth(_depth.Drawn[0]);
        _g.Textures(0, _lampMaps.Seen, _skyMaps.Seen, _skyColours.Seen);
        for (int go = mirror ? 0 : 1; go < 2; go++)
        {
            if (mirror)
            {
                numbers[52] = go == 0 ? 1 : 0;
                _g.Write<float>(_pass, numbers);
                if (go == 1) _g.ClearDepth(_depth.Drawn[0]);
            }
            // First only how near everything is: then light is worked out only for what is really seen.
            _g.Rules(_nothing, _near, _within);
            foreach (var b in batches)
            {
                if (b.Glass) continue;
                if (b.Sparse) Wear(b);
                _g.Use(_meshVs, b.Sparse ? There(b) : b.Whole && go == 1 ? null : _therePs);
                Draw(b);
            }
            _g.Rules(_replace, _nearQuiet, _within);
            foreach (var b in batches)
            {
                if (b.Glass) continue;
                if (go == 1) Around(b, numbers, mirrors);
                if (b.Dress is not null) Wear(b);
                _g.Use(_meshVs, b.Dress is null ? _meshPs : Surface(b));
                Draw(b);
            }
            if (go == 1) Around(default, numbers, null);
            if (lines == 0) continue;
            _g.Points(_strokes, null, 0, _lines, StrokeNumbers * 4);
            if (go == 1)
            {
                _g.Rules(_over, _behind, _within);
                _g.Use(_strokeVs, _behindPs);
                _g.DrawPlain(6, lines);
            }
            _g.Rules(_over, _nearQuiet, _within);
            _g.Use(_strokeVs, _strokePs);
            _g.DrawPlain(6, lines);
        }
        if (floor) { _g.Within(0, 0, into.Width, into.Height); Floor(_both); }
        if (!glass) return;
        // Glass shows what is behind it: the picture so far, bent. The far side of each first, then the near one.
        foreach (var b in batches)
        {
            if (!b.Glass) continue;
            _g.Into(null, null, into.Width, into.Height);
            // Only what can be seen through it is copied.
            var (l, t, r, u) = Behind(b, numbers, into.Width, into.Height);
            _g.CopyPart(_copy!.Texture, into.Texture, l, t, r, u);
            if (b.Frosted) _g.Smaller(_copy.Seen!);
            _g.Into(into.Drawn[0], _depth.Drawn[0], into.Width, into.Height);
            _g.Textures(3, _copy.Seen);
            _g.Rules(_replace, _near, _within);
            if (b.Dress is not null) Wear(b);
            _g.Use(_meshVs, b.Dress is null ? _glassPs : _dressedGlassPs!);
            Around(b, numbers, mirrors);
            Draw(b);
            _g.Textures(3, (Held?)null);
        }
        Around(default, numbers, null);
    }

    private int _aroundNow = -1;

    /// <summary>What a polished thing mirrors: its own surroundings, or only the studio.</summary>
    private void Around(Batch b, float[]? numbers, List<(SolidPart Part, int Batch)>? mirrors)
    {
        int wanted = mirrors is null || b.Mesh is null ? -1 : b.Around;
        if (wanted == _aroundNow || numbers is null) return;
        _aroundNow = wanted;
        if (wanted >= 0)
        {
            var at = MiddleOf(mirrors![wanted].Part);
            (numbers[52], numbers[53], numbers[54], numbers[55]) = (3, (float)at.X, (float)at.Y, (float)at.Z);
            _g.Textures(4, _around[wanted].Seen);
        }
        else
        {
            (numbers[52], numbers[53], numbers[54], numbers[55]) = (0, 0, 0, 0);
            _g.Textures(4, (Held?)null);
        }
        _g.Write<float>(_pass, numbers);
    }

    private void Draw(Batch b) => Draw(b, b.Mesh);

    private void Draw(Batch b, OnCard mesh)
    {
        _g.Points(_points, mesh.Points, SolidMesh.Stride * 4, _copies, CopyNumbers * 4, mesh.Numbers);
        _g.Draw(mesh.Count, b.Count, b.First);
    }

    /// <summary>What stands in the way of each lamp, and of each way the light from all round comes.</summary>
    private void Maps(float[][] to, List<Batch> batches, int pass, int lamps)
    {
        _g.Textures(0, null, null, null, null, null);
        _g.Numbers(1, _map);
        var numbers = new float[MapNumbers];
        for (int k = 0; k < to.Length; k++)
        {
            bool sky = k >= lamps;
            int layer = sky ? k - lamps : k;
            Array.Copy(to[k], numbers, 16);
            numbers[16] = pass * to.Length + k;
            _g.Write<float>(_map, numbers);
            var map = sky ? _skyMaps : _lampMaps;
            _g.Into(sky ? _skyColours.Drawn[layer] : null, map.Drawn[layer], map.Width, map.Height);
            _g.ClearDepth(map.Drawn[layer]);
            if (sky) _g.Clear(_skyColours.Drawn[layer], 0, 0, 0, 0);
            _g.Rules(sky ? _replace : _nothing, _near, _bias);
            _g.Use(_mapVs, sky ? _mapPs : null);
            foreach (var b in batches) if (b.Casts && !b.Holes) Draw(b, sky ? b.Sky : b.Mesh);
            foreach (var b in batches)
            {
                if (!b.Casts || !b.Holes) continue;
                Wear(b);
                _g.Use(_mapVs, _dressedMapPs);
                Draw(b);
            }
        }
        _g.Into(null, null, 1, 1);
    }

    /// <summary>
    /// How much of the sky each place of the ground cannot see, and what colour is in its way: everything is thrown down on
    /// the ground along many ways, four at a time.
    /// </summary>
    private void Falls(List<Batch> batches, SolidFrame f, SolidColours look, (double X, double Y, double W, double H) box)
    {
        int side = _care.Fall, lit = _care.Lit;
        _lit ??= _g.Colours(lit, lit, Graphics3D.Rgba8);
        _litSum ??= _g.Colours(lit, lit, Graphics3D.Rgba16F);
        _g.Textures(0, null, null, null, null, null);
        _g.Textures(5, null, null, null);
        _g.Numbers(1, _map);
        var numbers = new float[MapNumbers];

        void Throw(Target one, Target sum, Target? colour, int ways)
        {
            for (int k = 0; k < ways; k += 4)
            {
                (numbers[16], numbers[17]) = (k, ways);
                _g.Write<float>(_map, numbers);
                _g.Textures(3, (Held?)null);
                _g.Into(one.Drawn[0], null, one.Width, one.Height, colour?.Drawn[0]);
                _g.Clear(one.Drawn[0], 0, 0, 0, 0);
                _g.Rules(_most, _always, _both);
                _g.Use(_fallVs, _fallPs);
                foreach (var b in batches)
                {
                    if (!b.Casts) continue;
                    if (b.Holes) Wear(b);
                    _g.Use(_fallVs, b.Holes ? _dressedFallPs! : _fallPs);
                    var mesh = b.Holes ? b.Mesh : b.Fall;
                    _g.Points(_fallen, mesh.Points, SolidMesh.Stride * 4, _copies, CopyNumbers * 4, mesh.Numbers);
                    _g.Draw(mesh.Count, b.Count * 4, b.First);
                }
                _g.Into(sum.Drawn[0], null, sum.Width, sum.Height);
                _g.Rules(_add, _always, _both);
                _g.Points(null, null, 0);
                _g.Use(_wholeVs, _fallAddPs);
                _g.Textures(3, one.Seen);
                _g.DrawPlain(3);
            }
            _g.Textures(3, (Held?)null);
            _g.Into(null, null, 1, 1);
        }

        // What the lamps throw: along the ways to many points of each lamp.
        _g.Clear(_litSum.Drawn[0], 0, 0, 0, 0);
        Four(numbers, 20, box.X, box.Y, box.W, box.H);
        for (int k = 0; k < f.Lamps.Count && k < SolidShaders.Lamps; k++)
        {
            var (middle, x, y, wide) = LampOf(f.Lamps[k], look);
            if (middle.Z < 0.04) continue;
            Four(numbers, 0, middle.X, middle.Y, middle.Z, 0);
            Four(numbers, 4, x.X * wide, x.Y * wide, x.Z * wide, 0);
            Four(numbers, 8, y.X * wide, y.Y * wide, y.Z * wide, 0);
            Four(numbers, 12, k + 1, 0, 0, 0);
            Throw(_lit, _litSum, null, _care.LitWays);
        }
        if (f.Look == SolidLook.Flat) return;
        // And what is in the way of the light from all round.
        _fall ??= _g.Colours(side, side, Graphics3D.Rgba8);
        _fallSum ??= _g.Colours(side, side, Graphics3D.Rgba16F, mips: true);
        _fallColour ??= _g.Colours(side, side, Graphics3D.Rgba16F, mips: true);
        _g.Clear(_fallSum.Drawn[0], 0, 0, 0, 0);
        _g.Clear(_fallColour.Drawn[0], 0, 0, 0, 0);
        Array.Clear(numbers);
        double reach = Math.Max(1e-3, f.Room.Reach * 1.04) * FallReach;
        Four(numbers, 20, f.Room.Middle.X, f.Room.Middle.Y, reach, reach);
        Throw(_fall, _fallSum, _fallColour, _care.Ways);
        _g.Smaller(_fallSum.Seen!);
        _g.Smaller(_fallColour.Seen!);
        // Its softness is the same for every pass, so it is worked out once.
        _fallSoft ??= _g.Colours(side, side, Graphics3D.Rgba16F);
        _g.Into(_fallSoft.Drawn[0], null, side, side);
        _g.Rules(_replace, _always, _both);
        _g.Points(null, null, 0);
        _g.Use(_wholeVs, _floorSoftPs);
        _g.Textures(5, _fallSum.Seen, _fallColour.Seen);
        _g.DrawPlain(3);
        _g.Textures(5, null, null);
        _g.Into(null, null, 1, 1);
    }

    /// <summary>How far the ground's little map of the light from all round reaches, in reaches of the room.</summary>
    private const double FallReach = 2.3;

    /// <summary>The way to a lamp's middle, two ways across it, and how large it looks.</summary>
    private static (V3 Middle, V3 X, V3 Y, double Wide) LampOf(SolidLamp lamp, SolidColours look)
    {
        V3 middle = (lamp.From - lamp.At).Unit, x = middle.Aside;
        return (middle, x, middle.Cross(x), Math.Max(0, lamp.Size) * look.LampSize);
    }

    /// <summary>The part of the ground on which the lamps' shadows fall.</summary>
    private static (double X, double Y, double W, double H) ShadowBox(SolidFrame f, SolidColours look)
    {
        double level = f.Ground!.Level, x0 = 1e18, y0 = 1e18, x1 = -1e18, y1 = -1e18;
        var ways = new List<V3>();
        foreach (var lamp in f.Lamps.Take(SolidShaders.Lamps))
        {
            var (middle, x, y, wide) = LampOf(lamp, look);
            if (middle.Z < 0.04) continue;
            foreach (var way in new[] { middle, middle + x * wide, middle - x * wide, middle + y * wide, middle - y * wide }) ways.Add(way * (1 / Math.Max(0.05, way.Z)));
        }
        foreach (var p in f.Parts)
        {
            if (!p.Casts || p.Opacity <= 0.004) continue;
            for (int k = 0; k < 8; k++)
            {
                var at = p.At.Of(new V3((k & 1) == 0 ? p.Mesh.Low.X : p.Mesh.High.X, (k & 2) == 0 ? p.Mesh.Low.Y : p.Mesh.High.Y, (k & 4) == 0 ? p.Mesh.Low.Z : p.Mesh.High.Z));
                double up = Math.Max(0, at.Z - level);
                foreach (var way in ways)
                {
                    double x = at.X - way.X * up, y = at.Y - way.Y * up;
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                }
            }
        }
        double reach = Math.Max(1e-3, f.Room.Reach) * 5;
        V3 room = f.Room.Middle;
        (x0, y0, x1, y1) = (Math.Max(x0, room.X - reach), Math.Max(y0, room.Y - reach), Math.Min(x1, room.X + reach), Math.Min(y1, room.Y + reach));
        if (x1 <= x0 || y1 <= y0) return (room.X, room.Y, reach, reach);
        return ((x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) * 0.51 + 1e-3, (y1 - y0) * 0.51 + 1e-3);
    }

    private static V3 MiddleOf(SolidPart p) => p.At.Of((p.Mesh.Low + p.Mesh.High) / 2);

    /// <summary>What each polished thing sees round itself, as six small pictures.</summary>
    private void Surroundings(List<(SolidPart Part, int Batch)> mirrors, List<Batch> batches, float[] usual, SolidFrame f)
    {
        while (_around.Count < mirrors.Count) _around.Add(_g.Colours(AroundSide, AroundSide, Graphics3D.Rgba16F, 6, cube: true, mips: true));
        using var depth = _g.Depths(AroundSide, AroundSide);
        // Where each side looks, what is to its right and what is up.
        var sides = new (V3 Out, V3 Right, V3 Up)[]
        {
            (new(1, 0, 0), new(0, 0, -1), new(0, 1, 0)), (new(-1, 0, 0), new(0, 0, 1), new(0, 1, 0)), (new(0, 1, 0), new(1, 0, 0), new(0, 0, -1)),
            (new(0, -1, 0), new(1, 0, 0), new(0, 0, 1)), (new(0, 0, 1), new(1, 0, 0), new(0, 1, 0)), (new(0, 0, -1), new(-1, 0, 0), new(0, 1, 0)),
        };
        for (int m = 0; m < mirrors.Count; m++)
        {
            var at = MiddleOf(mirrors[m].Part);
            // What it stands in the middle of (the wheel round a hub) would fill all it mirrors.
            bool Holds(Batch b) => b.Parts.Any(p => { var q = p.At.Back.Of(at); return q.X >= p.Mesh.Low.X && q.X <= p.Mesh.High.X && q.Y >= p.Mesh.Low.Y && q.Y <= p.Mesh.High.Y && q.Z >= p.Mesh.Low.Z && q.Z <= p.Mesh.High.Z; });
            var round = batches.Select((b, k) => k != mirrors[m].Batch && !Holds(b)).ToList();
            var numbers = (float[])usual.Clone();
            for (int side = 0; side < 6; side++)
            {
                double near = f.Room.Reach * 0.02, far = f.Room.Reach * 6;
                var (way, right, up) = sides[side];
                Rows(numbers, 0, (right, -right.Dot(at)), (up, -up.Dot(at)), (way * (far / (far - near)), -way.Dot(at) * far / (far - near) - near * far / (far - near)), (way, -way.Dot(at)));
                (numbers[16], numbers[17], numbers[18]) = ((float)at.X, (float)at.Y, (float)at.Z);
                numbers[52] = 2;
                _g.Write<float>(_pass, numbers);
                _g.Into(_around[m].Drawn[side], depth.Drawn[0], AroundSide, AroundSide);
                _g.Clear(_around[m].Drawn[side], 0, 0, 0, 0);
                _g.ClearDepth(depth.Drawn[0]);
                _g.Textures(0, _lampMaps.Seen, _skyMaps.Seen, _skyColours.Seen);
                _g.Rules(_replace, _near, _both);
                for (int b = 0; b < batches.Count; b++)
                {
                    if (!round[b]) continue;
                    bool worn = batches[b].Dress is not null && !batches[b].Glass;
                    if (worn) Wear(batches[b]);
                    _g.Use(_meshVs, worn ? Surface(batches[b]) : _aroundPs);
                    Draw(batches[b]);
                }
            }
            _g.Into(null, null, 1, 1);
            _g.Smaller(_around[m].Seen!);
        }
    }

    // ------------------------------------------------------------------ the numbers of one pass

    private static void Rows(float[] into, int at, params (V3 N, double D)[] rows)
    {
        foreach (var (n, d) in rows) { into[at++] = (float)n.X; into[at++] = (float)n.Y; into[at++] = (float)n.Z; into[at++] = (float)d; }
    }

    private static void Four(float[] into, int at, double a, double b, double c, double d) => (into[at], into[at + 1], into[at + 2], into[at + 3]) = ((float)a, (float)b, (float)c, (float)d);

    /// <summary>The world as a lamp that far away in this direction sees it.</summary>
    private static float[] MapOf(V3 way, V3 middle, double reach)
    {
        V3 x = way.Aside, y = way.Cross(x);
        var m = new float[16];
        Rows(m, 0, (x / reach, -x.Dot(middle) / reach), (y / reach, -y.Dot(middle) / reach), (-way / (2.1 * reach), 0.5 + way.Dot(middle) / (2.1 * reach)), (V3.Zero, 1));
        return m;
    }

    /// <summary>A point of a round disc (−1 to 1 both ways) from two numbers of 0 to 1.</summary>
    private static (double X, double Y) Disc(double u, double v) { double r = Math.Sqrt(u), a = 2 * Math.PI * v; return (r * Math.Cos(a), r * Math.Sin(a)); }

    /// <param name="pass">Which pass; −1: seen from the very middle, for what is drawn only once.</param>
    private static float[][] Numbers(float[] n, SolidFrame f, SolidColours look, int w, int h, double unit, SolidWindow window, int pass, Care care, (double X, double Y, double W, double H) box)
    {
        double E(int number, int direction, int directions = 2) => Solids.Even(number, direction, directions);
        // The camera, at its own moment while the picture is taken, seen through another point of the lens.
        int passes = care.Passes;
        bool middle_ = pass < 0;
        if (middle_) pass = 0;
        double share = middle_ ? 0.5 : (pass + 0.5) / passes;
        var c = f.Shutter is { } s ? s.First.To(s.Last, share) : f.Camera;
        V3 forward = c.Forward, across = c.Across, rise = c.Rise, eye = c.Eye;
        double aspect = window.W / window.H, focus = Math.Max(0.01, c.Focus), far = (c.Target - c.Eye).Length;
        var (zx, zy) = c.Zoom(aspect);
        var (sx, sy, ox, oy) = window.Into(w, h);
        (zx, zy) = (zx * sx, zy * sy);
        double near = Math.Max(0.02, far * 0.05), end = far + f.Room.Reach * 4 + (f.Ground?.Reach ?? 0) + 1, dx = 0, dy = 0;
        if (c.Blur > 0 && !middle_)
        {
            var (lx, ly) = Disc(E(pass * 11 % passes, 0), E(pass * 11 % passes, 1));
            (dx, dy) = (lx * c.Blur, ly * c.Blur);
            eye += across * dx + rise * dy;
        }
        // Moved by less than a point, more often by little: smooth edges that stay sharp.
        static double Tent(double u) => u < 0.5 ? Math.Sqrt(2 * u) - 1 : 1 - Math.Sqrt(2 - 2 * u);
        double jx = (middle_ ? 0 : Tent(E(pass, 0)) * 0.82 * 2 / w) + ox, jy = (middle_ ? 0 : Tent(E(pass, 1)) * 0.82 * 2 / h) + oy;
        Rows(n, 0,
            (across * zx + forward * (zx * dx / focus + jx), -(across * zx + forward * (zx * dx / focus + jx)).Dot(eye)),
            (rise * zy + forward * (zy * dy / focus + jy), -(rise * zy + forward * (zy * dy / focus + jy)).Dot(eye)),
            (forward * (end / (end - near)), -forward.Dot(eye) * end / (end - near) - near * end / (end - near)),
            (forward, -forward.Dot(eye)));
        Four(n, 16, eye.X, eye.Y, eye.Z, zy * h / 2);
        Four(n, 20, w, h, 1.0 / w, 1.0 / h);
        Four(n, 24, pass, passes, (int)f.Look, f.Lamps.Count);
        Four(n, 28, look.Paper.R, look.Paper.G, look.Paper.B, look.Light ? 1 : 0);
        Four(n, 32, look.Ink.R, look.Ink.G, look.Ink.B, unit);
        var ground = f.Ground;
        Four(n, 36, ground?.Level ?? -1e6, Math.Max(0.01, ground?.Reach ?? 1), ground?.Strength ?? 0, ground?.Grid ?? 0);
        Four(n, 40, ground?.Middle.X ?? 0, ground?.Middle.Y ?? 0, 0, ground?.Mirror ?? 0);
        double reach = Math.Max(1e-3, f.Room.Reach * 1.04);
        Four(n, 44, f.Room.Middle.X, f.Room.Middle.Y, f.Room.Middle.Z, reach);
        double sky = f.Sky * look.Sky;
        Four(n, 48, sky, sky * (ground is null ? 0.62 : look.Light ? 0.62 : 0.42), look.Fill, ground is null ? 0 : 1);
        Four(n, 52, 0, 0, 0, 0);
        var maps = new List<float[]>();
        for (int k = 0; k < SolidShaders.Lamps; k++)
        {
            if (k >= f.Lamps.Count) { Array.Clear(n, 56 + k * 16, 16); Four(n, 120 + k * 4, 0, 0, 1, 0); Four(n, 136 + k * 4, 0, 0, 1, 0); Four(n, 152 + k * 4, 0, 0, 0, 0); continue; }
            var lamp = f.Lamps[k];
            var (middle, x, y, wide) = LampOf(lamp, look);
            // Another point of the lamp each time: that is what makes its shadows soft.
            var (u, v) = Disc(E((pass * 7 + k * 5) % passes, 0), E((pass * 7 + k * 5) % passes, 1));
            var way = (middle + x * (u * wide) + y * (v * wide)).Unit;
            var map = MapOf(way, f.Room.Middle, reach);
            maps.Add(map);
            map.CopyTo(n, 56 + k * 16);
            Four(n, 120 + k * 4, way.X, way.Y, way.Z, 0);
            Four(n, 136 + k * 4, middle.X, middle.Y, middle.Z, wide);
            var (r, g, b) = look.Linear(lamp.Color);
            double strong = lamp.Strength * look.Lamp;
            Four(n, 152 + k * 4, r * strong, g * strong, b * strong, lamp.Shine);
        }
        int all = passes * SolidShaders.Skies;
        for (int k = 0; k < SolidShaders.Skies; k++)
        {
            // Ways that share out the whole round evenly: three in four from above, where most of the light comes from.
            int number = (pass * SolidShaders.Skies + k) * 37 % all;
            double t = (number + 0.5) / all, z = t < 0.75 ? t / 0.75 : -(t - 0.75) / 0.25, a = number * 2.399963229728653, r = Math.Sqrt(Math.Max(0, 1 - z * z));
            var way = new V3(r * Math.Cos(a), r * Math.Sin(a), z);
            var map = MapOf(way, f.Room.Middle, reach);
            maps.Add(map);
            map.CopyTo(n, 168 + k * 16);
            Four(n, 216 + k * 4, way.X, way.Y, way.Z, (z > 0 ? 2 / 0.75 : 2 / 0.25) / SolidShaders.Skies);
        }
        Four(n, 228, window.Left, window.Top, window.Right, window.Bottom);
        Four(n, 232, box.X, box.Y, box.W, box.H);
        Four(n, 236, care.Lamp, care.Sky, care.Fall, FallReach);
        double round = (f.Around?.Turn ?? 0) * Math.PI / 180;
        Four(n, 240, Math.Cos(round), Math.Sin(round), f.Around?.Strength ?? 0, f.Around is null ? 0 : 1);
        var accent = look.Linear("accent");
        Four(n, 244, accent.R, accent.G, accent.B, f.Glow);
        return maps.ToArray();
    }

    // ------------------------------------------------------------------ the shapes' own numbers

    private (List<Batch>, List<float>, List<(SolidPart, int)>) Copies(SolidFrame f, SolidColours look)
    {
        var parts = f.Parts.Where(p => p.Opacity > 0.004 && p.Mesh.Faces.Length > 0).ToList();
        bool Glass(SolidPart p) => p.Material.Glass > 0.02 && f.Look is SolidLook.Drawing or SolidLook.Realistic && p.Material.Glass > 0.02;
        // The few most polished ones mirror what stands round them.
        var polished = f.Look is SolidLook.Drawing or SolidLook.Realistic && parts.Count is > 1 and < 400
            ? parts.Where(p => p.Material.Metal > 0.5 && p.Material.Rough < 0.5 || Glass(p)).OrderByDescending(p => p.At.Size * (p.Mesh.High - p.Mesh.Low).Length).Take(4).ToList() : new();
        int clear = parts.Count(p => p.Opacity < 0.999 || Glass(p)), ways = Math.Clamp(clear * 3, 3, 12), order = 0;
        double root = 1.5;
        for (int i = 0; i < 40; i++) root = Math.Pow(1 + root, 1.0 / (ways + 1));
        double Step() { int k = order++; return k < 12 ? Math.Pow(1 / root, k % 12 + 1) : (0.754877666 * (k + 1) + 0.13) % 1; }
        var numbers = new List<float>(parts.Count * CopyNumbers);
        var batches = new List<Batch>();
        var mirrors = new List<(SolidPart, int)>();
        int at = 0;
        // How far away glass is, for its order: what stands inside something else counts as behind it.
        double Far(SolidPart p) => (p.At.Of((p.Mesh.Low + p.Mesh.High) / 2) - f.Camera.Eye).Length - p.At.Size * (p.Mesh.High - p.Mesh.Low).Length * 0.25;
        bool Hologram(SolidPart p) => p.Material.Name == "hologram" && f.Look is not (SolidLook.Blueprint or SolidLook.Sketch);
        // What is bare is drawn by the simpler shaders.
        static SolidDress? Worn(SolidPart p) => p.Dress?.Own is { } own && !OwnShaders.Ready(own.Shader, ShaderUse.Surface) ? p.Dress with { Own = null } : p.Dress is { } d && (d.Pictures.Any() || d.Pattern > 0 || d.GlowStrength > 0 || d.Ripples > 0 || d.Scan is not null || d.Own is not null || p.Material.Name == "hologram") ? d : p.Material.Name == "hologram" ? Bare : null;
        foreach (var group in parts.GroupBy(p => (Glass: Glass(p), Casts: p.Casts && !Hologram(p), p.Mesh.Key, Own: polished.IndexOf(p), Dress: Worn(p)?.Signature, Frosted: p.Material.Rough > 0.1)).OrderBy(g => g.Key.Glass).ThenByDescending(g => g.Key.Glass ? g.Max(Far) : 0).ThenByDescending(g => g.Key.Casts))
        {
            IEnumerable<SolidPart> list = group;
            // Glass that stands behind other glass is drawn first.
            if (group.Key.Glass) list = group.OrderByDescending(Far);
            int first = at;
            bool whole = true, sparse = Worn(group.First()) is { } d && (d.Holes < 0 || d.Own is not null) || Hologram(group.First());
            foreach (var p in list)
            {
                var (r, g, b) = look.Linear(p.Color);
                bool asGlass = group.Key.Glass;
                double solid = asGlass ? 1 : p.Material.Glass > 0.02 ? p.Opacity * 0.4 : p.Opacity;
                var a = p.At;
                void Four(double x, double y, double z, double w) { numbers.Add((float)x); numbers.Add((float)y); numbers.Add((float)z); numbers.Add((float)w); }
                Four(a.A.X, a.B.X, a.C.X, a.At.X);
                Four(a.A.Y, a.B.Y, a.C.Y, a.At.Y);
                Four(a.A.Z, a.B.Z, a.C.Z, a.At.Z);
                Four(r, g, b, solid);
                Four(p.Material.Number, p.Material.Rough, p.Material.Metal, p.Material.Coat);
                Four(asGlass ? p.Material.Glass : 0, p.Material.Grain, p.Lit, p.Quiet);
                whole &= solid >= 0.999;
                double even = p.Plain ? 1 : Math.Min(p.Even, 0.9);
                if (solid < 0.999 || asGlass || sparse) Four(Step(), Step(), Step(), even); else Four(0, 0, 0, even);
                at++;
            }
            if (group.Key.Own >= 0) mirrors.Add((group.First(), batches.Count));
            var shape = group.First().Mesh;
            batches.Add(new Batch(Card(shape), first, at - first, group.Key.Casts, group.Key.Glass, group.Key.Own >= 0 ? mirrors.Count - 1 : -1, whole)
            {
                Sky = Card(shape.Coarser(96)), Fall = Card(shape.Coarser(48)), Dress = Worn(group.First()), Hologram = Hologram(group.First()), Frosted = group.Key.Glass && group.Key.Frosted, Parts = group.Key.Glass || polished.Count > 0 ? group.ToList() : Array.Empty<SolidPart>(),
            });
        }
        // Glass further away comes first.
        return (batches.Where(b => !b.Glass).Concat(batches.Where(b => b.Glass)).ToList(), numbers, mirrors);
    }
}
