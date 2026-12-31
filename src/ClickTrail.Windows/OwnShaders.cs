using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Shader files of the author's own: put between a beginning and an end that say what they are given and what they give back,
/// built, tried out on a small picture (a loop that never ends is found there, and how long a large picture takes), and
/// drawn over a whole picture: an effect, or a change from one scene to the next.
/// </summary>
internal static partial class OwnShaders
{
    /// <summary>How long building one may take, and how long one picture of full HD may take, in seconds: beyond that it is not used.</summary>
    internal const double MostBuilding = 20, MostDrawing = 4;
    public const int ValueNumbers = ShaderFile.MostValues * 4;

    // ------------------------------------------------------------------ the text

    /// <summary>What every shader is given: the words of the little contract in the guide.</summary>
    internal const string Given = """

        Texture2D Own1_ : register(t17);
        Texture2D Own2_ : register(t18);
        Texture2D Own3_ : register(t19);
        cbuffer Own_ : register(b3) { float4 V_[24]; };
        namespace Theirs
        {
            static float Time, Unit, Share, Rough, Metal, Height;
            static float2 Size, AtX_, AtY_;
            static float3 Paper, Ink, Accent, Color, Place, Normal, Glow;
            static int Rounds_, Stuck_;

            // A number that is none (something divided by nothing) becomes 0.
            float Sound_(float x) { return (asuint(x) & 0x7F800000) == 0x7F800000 ? 0 : x; }
            float3 Sound_(float3 x) { return float3(Sound_(x.x), Sound_(x.y), Sound_(x.z)); }
            float4 Sound_(float4 x) { return float4(Sound_(x.x), Sound_(x.y), Sound_(x.z), Sound_(x.w)); }

            // Asked in every round of a loop: false when all of them together had more rounds than they may.
            bool Going_(int from)
            {
                if (Stuck_ > 0) return false;
                Rounds_++;
                if (Rounds_ <= 20000) return true;
                Stuck_ = from;
                return false;
            }

            float4 Image1(float2 at) { return Own1_.SampleGrad(Laid_, at, AtX_, AtY_); }
            float4 Image2(float2 at) { return Own2_.SampleGrad(Laid_, at, AtX_, AtY_); }
            float4 Image3(float2 at) { return Own3_.SampleGrad(Laid_, at, AtX_, AtY_); }
            float Chance(float2 p) { float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973)); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
            float Chance(float p) { return Chance(float2(p, p * 1.7 + 3.1)); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Chance(i), Chance(i + float2(1, 0)), f.x), lerp(Chance(i + float2(0, 1)), Chance(i + float2(1, 1)), f.x), f.y);
            }
            float Noise(float3 p)
            {
                float z = floor(p.z), f = frac(p.z);
                f = f * f * (3 - 2 * f);
                return lerp(Noise(p.xy + z * float2(37.2, 17.9)), Noise(p.xy + (z + 1) * float2(37.2, 17.9)), f);
            }
            float2 Turned(float2 p, float degrees) { float a = radians(degrees), c = cos(a), s = sin(a); return float2(p.x * c - p.y * s, p.x * s + p.y * c); }
        }

        """;

    /// <summary>The beginning for a whole picture.</summary>
    private const string Flat = """
        cbuffer Flat_ : register(b0)
        {
            float4 F_Size;       // the picture's size in points, how many of them one of full HD takes, the moment
            float4 F_Paper; float4 F_Ink; float4 F_Accent; float4 F_Color;
            float4 F_More;       // how far the change has got; 1 when it is only tried out
        };
        Texture2D F_A : register(t0);
        Texture2D F_B : register(t1);
        SamplerState Edge_ : register(s0);
        SamplerState Laid_ : register(s2);
        struct Whole { float4 at : SV_Position; };
        Whole WholeVS(uint id : SV_VertexID)
        {
            Whole o;
            o.at = float4(float2((id << 1) & 2, id & 2) * float2(2, -2) + float2(-1, 1), 0, 1);
            return o;
        }
        """;

    /// <summary>A file may hold an effect as well; on a surface there is no picture to change.</summary>
    internal const string NoPicture = """
        namespace Theirs
        {
            float4 Picture(float2 at) { return 0; }
            float4 Before(float2 at) { return 0; }
            float4 After(float2 at) { return 0; }
        }

        """;

    private const string FlatGiven = """
        namespace Theirs
        {
            float4 Clear_(float4 c) { return float4(c.rgb / max(c.a, 0.0001), c.a); }
            float4 Picture(float2 at) { return Clear_(F_A.SampleLevel(Edge_, at, 0)); }
            float4 Before(float2 at) { return Clear_(F_A.SampleLevel(Edge_, at, 0)); }
            float4 After(float2 at) { return Clear_(F_B.SampleLevel(Edge_, at, 0)); }
        }

        """;

    private static string Type(ShaderValue v) => (v.Kind == "bool" ? "bool" : v.Kind == "int" ? "int" : "float") + (v.Usual.Count > 1 ? v.Usual.Count.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>The author's own lines, with their numbers as in the file, and the values that can be set.</summary>
    internal static string Text(ShaderFile file, ShaderUse use)
    {
        var made = new StringBuilder("\nnamespace Theirs\n{\n");
        foreach (var v in file.Values) made.Append("    static ").Append(Type(v)).Append(' ').Append(v.Name).Append(";\n");
        made.Append("#line 1 \"").Append(file.Name).Append("\"\n").Append(file.Text).Append("\n#line 1 \"around it\"\n}\n");
        // Names that stand for other text end with the file.
        foreach (Match m in Defined().Matches(ShaderFile.Clean(file.Text))) made.Append("#undef ").Append(m.Groups[1].Value).Append('\n');
        return made.ToString();
    }

    [GeneratedRegex(@"#\s*define\s+([A-Za-z_]\w*)")]
    private static partial Regex Defined();

    /// <summary>What sets the values before the author's function is asked.</summary>
    internal static string Begin(ShaderFile file)
    {
        var made = new StringBuilder("Theirs::Rounds_ = 0; Theirs::Stuck_ = 0;");
        foreach (var (v, k) in file.Values.Select((v, k) => (v, k)))
        {
            string some = $"V_[{k}].{"xyzw"[..v.Usual.Count]}";
            made.Append(" Theirs::").Append(v.Name).Append(" = ").Append(v.Kind == "bool" ? $"{some} > 0.5" : v.Kind == "int" ? $"({Type(v)})round({some})" : some).Append(';');
        }
        return made.ToString();
    }

    private static string Whole(ShaderFile file, ShaderUse use)
    {
        int back = file.Uses[use];
        string call = back == 4 ? $"Theirs::{use}(at)" : use == ShaderUse.Effect ? "float4(Theirs::Effect(at), Theirs::Picture(at).a)" : $"float4(Theirs::{use}(at), 1)";
        return Flat + Given + FlatGiven + Text(file, use) + $$"""

            float4 FlatPS(Whole i) : SV_Target
            {
                float2 at = i.at.xy / F_Size.xy;
                {{Begin(file)}}
                Theirs::Time = F_Size.w; Theirs::Size = F_Size.xy; Theirs::Unit = F_Size.z; Theirs::Share = F_More.x;
                Theirs::Paper = F_Paper.rgb; Theirs::Ink = F_Ink.rgb; Theirs::Accent = F_Accent.rgb; Theirs::Color = F_Color.rgb;
                Theirs::Place = float3(at, 0); Theirs::Normal = float3(0, 0, 1); Theirs::Glow = 0; Theirs::Rough = 0.5; Theirs::Metal = 0; Theirs::Height = 0;
                Theirs::AtX_ = float2(1 / F_Size.x, 0); Theirs::AtY_ = float2(0, 1 / F_Size.y);
                float4 c = saturate(Theirs::Sound_({{call}}));
                if (F_More.y < 0.5 && F_More.z < 1) { float4 was = F_A.SampleLevel(Edge_, at, 0); return lerp(was, float4(c.rgb * c.a, c.a), F_More.z); }
                if (F_More.y > 0.5) return float4((Theirs::Stuck_ & 255) / 255.0, (Theirs::Stuck_ >> 8) / 255.0, c.r * 0.5 + c.g * 0.25 + c.b * 0.25, 1);
                return float4(c.rgb * c.a, c.a);
            }
            """;
    }

    /// <summary>The values as the shader reads them: four numbers for each.</summary>
    public static float[] Numbers(SolidOwn own, Func<string, (double R, double G, double B)> colour)
    {
        var n = new float[ValueNumbers];
        for (int k = 0; k < own.Values.Count && k < ShaderFile.MostValues; k++)
        {
            var v = own.Values[k];
            for (int c = 0; c < v.Numbers.Count && c < 4; c++) n[k * 4 + c] = (float)v.Numbers[c];
            if (v.To is null) continue;
            var (a, b) = (colour(v.From ?? v.To), colour(v.To));
            double s = Math.Clamp(v.Share, 0, 1);
            (n[k * 4], n[k * 4 + 1], n[k * 4 + 2]) = ((float)(a.R + (b.R - a.R) * s), (float)(a.G + (b.G - a.G) * s), (float)(a.B + (b.B - a.B) * s));
            if (v.Numbers.Count > 3) n[k * 4 + 3] = (float)v.Numbers[3];
        }
        return n;
    }

    // ------------------------------------------------------------------ drawing

    private sealed class Runner : IDisposable
    {
        private readonly Graphics3D _g;
        private readonly Held _vs, _flat, _values, _edge, _nearer, _laid, _replace, _always, _all, _part;
        private readonly Dictionary<string, Held> _shaders = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Target?> _pictures = new(StringComparer.Ordinal);
        private Target? _into, _a, _b;
        private Held? _staging;

        public bool Software => _g.Software;

        public Runner(bool software)
        {
            _g = new Graphics3D(software);
            _vs = _g.VertexShader(Graphics3D.Build(Flat, "WholeVS", "vs_5_0", "WholeVS"));
            (_flat, _values) = (_g.Changing(24 * 4, 4), _g.Changing(ValueNumbers * 4, 4));
            (_edge, _nearer, _laid) = (_g.Sampler(false), _g.Sampler(true), _g.Repeating(false));
            (_replace, _always, _all, _part) = (_g.Blend(Graphics3D.Mix.Replace), _g.DepthRule(0, false), _g.Raster(1), _g.Raster(1, within: true));
        }

        public bool Lost => _g.Lost;

        private Held Shader(string key, Func<byte[]> code)
        {
            if (_shaders.TryGetValue(key, out var made)) return made;
            if (_shaders.Count > 60) { foreach (var s in _shaders.Values) s.Dispose(); _shaders.Clear(); }
            return _shaders[key] = _g.PixelShader(code());
        }

        /// <summary>One picture, drawn in so many parts that no part keeps the graphics busy for long.</summary>
        public byte[] Draw(string key, Func<byte[]> code, SolidOwn own, FlatNow now, int w, int h, byte[]? a, byte[]? b, bool trial, int parts, int only = 0)
        {
            if (_into is null || _into.Width != w || _into.Height != h)
            {
                foreach (var t in new[] { _into, _a, _b }) t?.Dispose();
                _staging?.Dispose();
                (_a, _b) = (null, null);
                _into = _g.Colours(w, h, Graphics3D.Bgra8);
                _staging = _g.Staging(w, h, Graphics3D.Bgra8);
            }
            void Fill(ref Target? to, byte[]? points)
            {
                if (points is null) return;
                if (to is null) to = _g.Picture(w, h, Graphics3D.Bgra8, points, 4, smaller: false); else _g.Again(to, points, 4);
            }
            Fill(ref _a, a);
            Fill(ref _b, b);
            var n = new float[24];
            void Four(int at, double x, double y, double z, double v) => (n[at], n[at + 1], n[at + 2], n[at + 3]) = ((float)x, (float)y, (float)z, (float)v);
            Four(0, w, h, now.Unit, now.Time);
            foreach (var (c, k) in new[] { now.Paper, now.Ink, now.Accent, now.Color }.Select((c, k) => (c, k))) Four(4 + k * 4, c.R, c.G, c.B, 1);
            Four(20, now.Share, trial ? 1 : 0, now.Much, 0);
            _g.Write<float>(_flat, n);
            _g.Write<float>(_values, Numbers(own, now.Colour));
            _g.Samplers(_edge, _nearer, _laid);
            _g.Into(_into.Drawn[0], null, w, h);
            _g.Clear(_into.Drawn[0], 0, 0, 0, 0);
            _g.Rules(_replace, _always, _part);
            _g.Points(null, null, 0);
            _g.Use(_vs, Shader(key, code));
            _g.Numbers(0, _flat);
            _g.Numbers(3, _values);
            _g.Textures(0, a is null ? null : _a!.Seen, b is null ? null : _b!.Seen);
            Held? Its(int k) => k < own.Pictures.Count ? Shown(own.Pictures[k]) : null;
            _g.Textures(17, Its(0), Its(1), Its(2));
            int rows = Math.Clamp(parts, 1, h), last = only > 0 ? Math.Min(only, h) : h;
            for (int k = 0; k < rows; k++)
            {
                int top = (int)((long)last * k / rows), bottom = (int)((long)last * (k + 1) / rows);
                if (bottom <= top) continue;
                _g.Within(0, top, w, bottom);
                _g.DrawPlain(3);
                if (rows > 1) _g.Now();
            }
            var made = GC.AllocateUninitializedArray<byte>(w * h * 4);
            _g.Read(_staging!, _into.Texture, w, h, made);
            _g.Rest();
            return made;
        }

        private Held? Shown(SolidPicture picture)
        {
            if (!_pictures.TryGetValue(picture.Key, out var one))
            {
                if (_pictures.Count > 12) { foreach (var p in _pictures.Values) p?.Dispose(); _pictures.Clear(); }
                _pictures[picture.Key] = one = SolidPictures.Read(picture) is { } p2 ? _g.Picture(p2.W, p2.H, Graphics3D.Bgra8, p2.Points, 4) : null;
            }
            return one?.Seen;
        }

        public void Dispose()
        {
            foreach (var s in _shaders.Values) s.Dispose();
            foreach (var t in _pictures.Values.Concat(new[] { _into, _a, _b })) t?.Dispose();
            foreach (var h in new[] { _vs, _flat, _values, _edge, _nearer, _laid, _replace, _always, _all, _part, _staging }) h?.Dispose();
            _g.Dispose();
        }
    }

    /// <summary>What a shader is told about the moment and the picture.</summary>
    internal readonly record struct FlatNow(double Time, double Unit, double Share, (double R, double G, double B) Paper, (double R, double G, double B) Ink, (double R, double G, double B) Accent, (double R, double G, double B) Color, Func<string, (double R, double G, double B)> Colour)
    {
        /// <summary>How much of an effect is mixed into the picture.</summary>
        public double Much { get; init; } = 1;
    }

    private static readonly object Guard = new();
    private static readonly Runner?[] Ones = new Runner?[2];
    private static readonly bool[] Failed = new bool[2];

    /// <summary>What the render's notes should say about shader files; null when all was as usual.</summary>
    public static string? Note { get; private set; }

    /// <summary>Called when a 3D shape with a shader file had to be drawn without it.</summary>
    internal static void LeftOut() => Note = "The shader files of the video were left out, because this computer's graphics could not be used.";

    private static T? With<T>(Func<Runner, T> use) where T : class
    {
        lock (Guard)
        {
            for (int kind = SolidPainter.SoftwareOnly ? 1 : 0; kind < 2 && !SolidPainter.NoGraphics; kind++)
                for (int go = 0; go < 2 && !Failed[kind]; go++)
                {
                    try { return use(Ones[kind] ??= new Runner(kind == 1)); }
                    catch (Exception e) when (e is GraphicsException or DllNotFoundException or EntryPointNotFoundException)
                    {
                        bool lost = Ones[kind]?.Lost == true;
                        Ones[kind]?.Dispose();
                        Ones[kind] = null;
                        if (!lost || go == 1) Failed[kind] = true;
                    }
                }
            LeftOut();
            return null;
        }
    }

    private static readonly Dictionary<string, Lazy<byte[]>> Built = new(StringComparer.Ordinal);

    private static byte[] Code(ShaderFile file, ShaderUse use)
    {
        Lazy<byte[]> one;
        lock (Built)
        {
            if (Built.Count > 100) Built.Clear();
            if (!Built.TryGetValue($"{file.Key}|{file.Name}|{use}", out one!)) Built[$"{file.Key}|{file.Name}|{use}"] = one = new(() => Graphics3D.Build(Whole(file, use), "FlatPS", "ps_5_0", file.Name));
        }
        return one.Value;
    }

    /// <summary>The picture with the author's effect on it; as it was when nothing can draw it.</summary>
    public static byte[] Effect(byte[] points, int w, int h, SolidOwn own, FlatNow now) => Drawn(own, ShaderUse.Effect, now, w, h, points, null) ?? points;

    /// <summary>A picture on the way from one scene to the next.</summary>
    public static byte[] Change(byte[] before, byte[] after, int w, int h, SolidOwn own, FlatNow now) => Drawn(own, ShaderUse.Change, now, w, h, before, after) ?? (now.Share < 0.5 ? before : after);

    private static byte[]? Drawn(SolidOwn own, ShaderUse use, FlatNow now, int w, int h, byte[] a, byte[]? b)
    {
        if (!Ready(own.Shader, use)) return null;
        // Asked before drawing begins: whoever tries the same shader out at this moment has to wait until nobody draws.
        int parts = Parts(own.Shader, use, w, h);
        return With(r => r.Draw($"{own.Shader.Key}|{use}", () => Code(own.Shader, use), own, now, w, h, a, b, false, parts));
    }

    /// <summary>It was tried out and does no harm: one that cannot be built must never look like graphics that fail.</summary>
    /// <remarks>One that is only slow is drawn: a busy moment must not make another picture.</remarks>
    internal static bool Ready(ShaderFile file, ShaderUse use) => file.Wrong.Count == 0 && file.Uses.ContainsKey(use) && Try(file, use).Known is { Wrong: null } or { Slow: true };

    private static int Parts(ShaderFile file, ShaderUse use, int w, int h) => (int)Math.Clamp(Math.Ceiling(Takes(file, use) * w * h / (1920.0 * 1080) / 0.12), 1, 200);

    // ------------------------------------------------------------------ trying out

    internal sealed record Told(string? Wrong, double Takes = 0, bool Slow = false);

    /// <summary>
    /// What was found out about one shader. How long it takes may have been measured in a busy moment, so what is not quick is
    /// measured again when somebody asks later, until two of them say the same or it is quick: no file is called too slow for
    /// good because of one moment.
    /// </summary>
    internal sealed class Finding
    {
        /// <summary>After so many seconds it is measured again; then after twice as many, and so on.</summary>
        internal const double Rest = 5, LongestRest = 60;

        private readonly Lazy<Told> _first;
        private readonly Func<Told> _again;
        private readonly Func<double> _clock;
        private Told? _better;
        private double _rest = Rest, _next;

        /// <param name="first">Tries it out.</param>
        /// <param name="again">Measures again how long it takes.</param>
        /// <param name="clock">The time in seconds.</param>
        public Finding(Func<Told> first, Func<Told> again, Func<double>? clock = null)
        {
            (_again, _clock) = (again, clock ?? (() => Environment.TickCount64 / 1000.0));
            _first = new(() => { var told = first(); _next = _clock() + _rest; return told; });
        }

        /// <summary>What is known, for drawing with it.</summary>
        public Told Known => Volatile.Read(ref _better) ?? _first.Value;

        /// <summary>What is to be said about it now.</summary>
        public Told Now()
        {
            if (Known.Takes <= Quick) return Known;
            lock (_first)
            {
                if (_clock() < _next || Known.Takes <= Quick) return Known;
                var (told, before) = (_again(), Known.Takes);
                _rest = Math.Min(LongestRest, _rest * 2);
                _next = Math.Abs(told.Takes - before) < before / 4 ? double.PositiveInfinity : _clock() + _rest;
                if (told.Takes < before) Volatile.Write(ref _better, told);
                return Known;
            }
        }
    }

    private static readonly Dictionary<string, Finding> Tried = new(StringComparer.Ordinal);

    private static Finding Try(ShaderFile file, ShaderUse use)
    {
        lock (Tried)
        {
            string key = $"{file.Key}|{file.Name}|{use}";
            if (Tried.Count > 200) Tried.Clear();
            if (!Tried.TryGetValue(key, out var one)) Tried[key] = one = new(() => TryNow(file, use), () => Measured(file, use, Code(file, use)));
            return one;
        }
    }

    /// <summary>What is wrong with a shader when it is built and drawn; null when it works, or when nothing here can try it.</summary>
    public static string? Trial(ShaderFile file, ShaderUse use) => file.Uses.ContainsKey(use) && file.Wrong.Count == 0 ? Try(file, use).Now().Wrong : null;

    /// <summary>How long a picture of full HD takes with it here, in seconds.</summary>
    public static double Takes(ShaderFile file, ShaderUse use) => file.Uses.ContainsKey(use) && file.Wrong.Count == 0 ? Try(file, use).Known.Takes : 0;

    /// <summary>
    /// Does something beside, so that a file that keeps the builder busy for ever keeps no one else waiting. False when it was given up.
    /// What counts is how long the processor worked on it: that the computer is busy with other things is not the file's fault.
    /// </summary>
    private static bool Within(string name, double seconds, Action work, out Exception? failed)
    {
        Exception? fault = null;
        nint own = 0;
        using var begun = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            own = OpenThread(0x0040, false, GetCurrentThreadId());
            begun.Set();
            try { work(); } catch (Exception e) { fault = e; }
        }) { IsBackground = true, Name = "Shader " + name };
        thread.Start();
        begun.Wait();
        bool done;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            while (!(done = thread.Join(100)))
            {
                double gone = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalSeconds;
                double worked = own != 0 && GetThreadTimes(own, out _, out _, out long system, out long user) ? (system + user) / 1e7 : gone;
                if (worked <= seconds && gone <= seconds * 15) continue;
                // It cannot be stopped, but it can stand behind everything else until the program ends.
                try { thread.Priority = ThreadPriority.Lowest; } catch (ThreadStateException) { }
                break;
            }
        }
        finally { if (own != 0) CloseHandle(own); }
        failed = fault;
        return done;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")]
    private static extern nint OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long made, out long ended, out long system, out long user);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    private static Told TryNow(ShaderFile file, ShaderUse use)
    {
        byte[]? code = null;
        if (!Within(file.Name, MostBuilding, () => code = Code(file, use), out var failed)) return new($"\"{file.Name}\" takes longer than {MostBuilding:0} seconds to be built: it is too long or has too many rounds in its loops.");
        if (failed is DllNotFoundException or EntryPointNotFoundException) return new(null);
        if (failed is GraphicsException built) return new(Plain(file, use, built.Message));
        if (failed is not null) throw failed;
        if (use == ShaderUse.Surface)
        {
            // Put into the way surfaces are lit; what is made here is what the pictures are drawn with later.
            if (!Within(file.Name, MostBuilding * 2, () => SolidShaders.Of(file), out failed)) return new($"\"{file.Name}\" takes longer than {MostBuilding * 2:0} seconds to be built as a surface: it is too long or has too many rounds in its loops.");
            if (failed is GraphicsException lit) return new(Plain(file, use, lit.Message));
        }

        const int Small = 64;
        var (own, now) = OnTrial(file);
        var first = With(r => r.Draw($"{file.Key}|{use}", () => code!, own, now, Small, Small, Board(Small, Small), Board(Small, Small), true, 16));
        if (first is null) return new(null);
        int stuck = 0;
        for (int k = 0; k < first.Length && stuck == 0; k += 4) stuck = first[k + 2] | first[k + 1] << 8;
        if (stuck > 0) return new($"\"{file.Name}\", line {stuck}: this loop does not end. It was stopped after {ShaderFile.MostRounds:N0} rounds; look at what should end it.");
        return Measured(file, use, code!);
    }

    /// <summary>A shader with its usual values, and a moment to draw it at.</summary>
    private static (SolidOwn Own, FlatNow Now) OnTrial(ShaderFile file) =>
        (new SolidOwn(file, file.Values.Select(v => new ShaderNow(v.Usual)).ToList(), Array.Empty<SolidPicture>()),
         new FlatNow(1.3, 0.2, 0.4, (1, 1, 1), (0.1, 0.1, 0.1), (0.2, 0.4, 0.9), (0.6, 0.6, 0.6), _ => (0.5, 0.5, 0.5)));

    /// <summary>A picture to try it on, in two colours.</summary>
    private static byte[] Board(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int k = 0; k < p.Length; k += 4)
        {
            bool on = (k / 4 % w / 8 + k / 4 / w / 8) % 2 == 0;
            (p[k], p[k + 1], p[k + 2], p[k + 3]) = on ? ((byte)200, (byte)120, (byte)60, (byte)255) : ((byte)40, (byte)80, (byte)220, (byte)255);
        }
        return p;
    }

    /// <summary>How long it takes, and whether that is too long.</summary>
    private static Told Measured(ShaderFile file, ShaderUse use, byte[] code)
    {
        const int Wide = 480, High = 270;
        var (own, now) = OnTrial(file);
        var board = Board(Wide, High);
        bool software = true;
        double Draw(int rows)
        {
            double took = 0;
            return With(r =>
            {
                software = r.Software;
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                var p = r.Draw($"{file.Key}|{use}", () => code, own, now, Wide, High, board, board, false, 1, rows);
                took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
                return p;
            }) is null ? 0 : took;
        }
        Draw(1);            // gets everything ready
        // A surface is worked out many times for one picture, and covers a part of it. The system takes a graphics card away
        // that is busy with one drawing for two seconds.
        double takes = Whole(Draw, High, 1920.0 * 1080 / Wide * (use == ShaderUse.Surface ? 5 : 1), software ? 3 : 1), most = software ? MostDrawing * 4 : MostDrawing;
        return takes > most ? new($"\"{file.Name}\" takes about {takes.ToString(takes < 10 ? "0.0" : "N0", CultureInfo.InvariantCulture)} seconds for one picture of full HD on this computer; {most:0} are the most. Give its loops fewer rounds, or work out less for each point.", takes, true) : new(null, takes);
    }

    /// <summary>A picture that takes no longer than this, in seconds, holds nobody up.</summary>
    internal const double Quick = 1 / 60.0;

    /// <summary>
    /// How long a whole picture takes, as some rows of a smaller one show it. On a busy computer each drawing waits for its turn
    /// first, a small one as long as a large one, and now and then one is held up for a second or two besides. So what does not
    /// look quick is drawn several times, and the quickest of them is compared with the quickest drawing of a single row.
    /// </summary>
    /// <param name="draw">Draws so many rows and says how many seconds that took.</param>
    /// <param name="high">How many rows can be drawn.</param>
    /// <param name="whole">How many of them make a whole picture.</param>
    /// <param name="longest">How long one drawing may take, in seconds.</param>
    internal static double Whole(Func<int, double> draw, int high, double whole, double longest)
    {
        double one = draw(1), takes = 0;
        int[] sizes = { 2, 30, high };
        for (int size = 0; size < sizes.Length; size++)
        {
            // More rows say it better, but they are only drawn when that does not take too long.
            double enough = size + 1 < sizes.Length ? longest * whole / sizes[size + 1] : Quick, all = double.MaxValue, spent = 0;
            for (int k = 0; k == 0 || k < 6 && takes > enough && (spent < 4 || k < 4 && all < 2); k++)
            {
                double more = draw(sizes[size]), again = draw(1);
                (all, one, spent) = (Math.Min(all, more), Math.Min(one, again), spent + more + again);
                takes = Math.Max(0, all - one) / (sizes[size] - 1) * whole;
            }
            if (takes > enough) break;
        }
        return takes;
    }

    // ------------------------------------------------------------------ what is wrong, in plain words

    [GeneratedRegex(@"^(?<file>.*)\((?<line>\d+),(?<at>\d+)(?:-\d+)?\):\s*error\s+(?<code>X\d+):\s*(?<says>.*)$", RegexOptions.Multiline)]
    private static partial Regex Said();

    /// <summary>What the builder said, as the author of the file can use it: the line, and why.</summary>
    internal static string Plain(ShaderFile file, ShaderUse use, string said)
    {
        var all = Said().Matches(said.Replace("\r", "")).ToList();
        // Lines around the file are told only when nothing in it is wrong.
        var one = all.FirstOrDefault(m => m.Groups["file"].Value.EndsWith(file.Name, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
        if (one is null) return $"\"{file.Name}\" could not be built: {said.Split(": ", 3).Last().Trim()}";
        bool own = one.Groups["file"].Value.EndsWith(file.Name, StringComparison.OrdinalIgnoreCase);
        string says = one.Groups["says"].Value.Trim(), quoted = Regex.Match(says, "'([^']*)'").Groups[1].Value;
        string where = own ? $"\"{file.Name}\", line {one.Groups["line"].Value}: " : $"\"{file.Name}\": ";
        string Known()
        {

            if (quoted is "Sample" or "tex2D" or "texture" or "texture2D") return "pictures are read with Image1(at), and the picture itself with Picture(at).";
            string? near = ShaderFile.Nearest(quoted, ShaderFile.Given.Concat(file.Values.Select(v => v.Name)).Concat(Usual));
            string? other = quoted switch { "vec2" => "float2", "vec3" => "float3", "vec4" => "float4", "mix" => "lerp", "fract" => "frac", "mod" => "fmod", "iTime" => "Time", "iResolution" => "Size", _ => null };
            return $"\"{quoted}\" is not known here{(other is not null ? $": in this language it is called {other}" : near is not null ? $" (did you mean {near}?)" : "; it has to be written above the line that uses it")}.";
        }
        return where + one.Groups["code"].Value switch
        {
            "X3000" when says.Contains("unexpected token", StringComparison.Ordinal) => $"\"{quoted}\" is not expected here. Often a ; or a bracket is missing just before it, or on the line above.",
            "X3000" when says.Contains("unrecognized identifier", StringComparison.Ordinal) => Known(),
            "X3000" when says.Contains("end of file", StringComparison.Ordinal) => "the file ends too early: a } is missing.",
            "X3004" => Known(),
            "X3001" or "X3002" or "X3003" => $"\"{quoted}\" is there twice: give one of them another name.",
            "X3005" => $"\"{quoted}\" is a value, not a function: it takes no ( ).",
            "X3013" => $"\"{quoted}\" is given the wrong number or kind of values.",
            "X3014" => "there are too many or too few numbers in the brackets: float3( ) needs three together.",
            "X3017" => $"{Regex.Replace(says, @"^.*?cannot (?:implicitly )?convert (?:output parameter )?(?:from )?'?([\w ]+?)'? to '?([\w ]+?)'?$", "a $1 cannot become a $2")}: say which of its numbers are meant, such as .rgb or .x.",
            "X3018" => $"there is no part \"{quoted}\" here: a float4 has x, y, z, w or r, g, b, a, and a float2 only x and y.",
            "X3020" => "the kinds of numbers do not go together here (such as a float2 and a float3).",
            "X3025" => $"{(quoted.Length > 0 ? $"\"{quoted}\"" : "this")} cannot be changed: it is given from outside. Use a value of its own.",
            "X3080" or "X3507" => "a function ends on some way without \"return\".",
            "X3511" or "X3531" or "X3696" => "this loop never ends, or has more rounds than can be built. Give it an end with plain numbers.",
            "X3570" or "X4014" => "ddx, ddy and Sample cannot be used inside of a loop or an \"if\" here: work them out before it.",
            "X3500" or "X3504" or "X3509" or "X3512" => "a list cannot be used in this way here.",
            _ => own ? $"it cannot be built ({says.TrimEnd('.')})." : $"it does not fit into its place ({says.TrimEnd('.')}). Are all its brackets closed?",
        };
    }

    private static readonly string[] Usual = { "abs", "acos", "all", "any", "asin", "atan", "atan2", "ceil", "clamp", "cos", "cross", "ddx", "ddy", "degrees", "distance", "dot", "exp", "float", "float2", "float3", "float4", "floor", "fmod", "frac", "fwidth", "int", "length", "lerp", "log", "max", "min", "normalize", "pow", "radians", "reflect", "return", "round", "saturate", "sign", "sin", "smoothstep", "sqrt", "static", "step", "tan" };
}
