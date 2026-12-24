using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// How a whole 3D scene is drawn. Drawing: soft light, clear colours and thin edges, as in a good book. Realistic: real
/// materials in a studio's light. Flat: even colours with outlines. Clay: everything in one pale clay. Blueprint: white
/// lines on blue. Sketch: pencil lines and hatching. Cartoon: light in even steps, with thick outlines.
/// </summary>
public enum SolidLook { Drawing, Realistic, Flat, Clay, Blueprint, Sketch, Cartoon }

/// <summary>What a shape is made of, as light meets it.</summary>
/// <param name="Name">Its name ("wood"), which also gives its grain.</param>
/// <param name="Rough">0 is polished like a mirror, 1 is as dull as chalk.</param>
/// <param name="Metal">1: what it mirrors has its own colour.</param>
/// <param name="Coat">A clear, shiny skin over it (lacquer, new plastic).</param>
/// <param name="Glass">How much light goes through it, bent on its way.</param>
/// <param name="Grain">How strongly its grain shows.</param>
/// <param name="Color">Its usual colour, when none is given.</param>
public sealed record SolidMaterial(string Name, double Rough, double Metal = 0, double Coat = 0, double Glass = 0, double Grain = 0, string? Color = null)
{
    public static readonly SolidMaterial Plain = new("plain", 0.55, Coat: 0.12);

    /// <summary>The materials ready to use.</summary>
    public static readonly IReadOnlyList<SolidMaterial> All = new[]
    {
        Plain,
        new SolidMaterial("metal", 0.22, Metal: 1, Grain: 0.35, Color: "#C9CED6"),
        new SolidMaterial("glass", 0.03, Glass: 0.94, Color: "#D6EEF5"),
        new SolidMaterial("water", 0.05, Glass: 0.88, Color: "#7CC4E8"),
        new SolidMaterial("plastic", 0.32, Coat: 0.55),
        new SolidMaterial("rubber", 0.82, Color: "#3A3F47"),
        new SolidMaterial("wood", 0.55, Coat: 0.2, Grain: 1, Color: "#C08A54"),
        new SolidMaterial("stone", 0.85, Grain: 1, Color: "#A8A39A"),
        new SolidMaterial("paper", 0.95, Grain: 0.5, Color: "#F5F1E6"),
        new SolidMaterial("cloth", 0.95, Grain: 1, Color: "#7C6FB0"),
        new SolidMaterial("frosted", 0.42, Glass: 0.92, Color: "#DCECF3"),
        new SolidMaterial("hologram", 0.6, Color: "#38BDF8"),
    };

    public static SolidMaterial? Named(string? name) => All.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The number the painter knows its grain by.</summary>
    public int Number => Math.Max(0, All.ToList().FindIndex(m => m.Name == Name));
}

/// <summary>One piece of a 3D picture: a mesh, where it stands and how it looks.</summary>
public sealed record SolidPart(SolidMesh Mesh, Placing At)
{
    /// <summary>Its colour, on its way from one name to another (see <see cref="FigureInks"/>).</summary>
    public (string From, string To, double Share) Color { get; init; } = ("c1", "c1", 1);
    public SolidMaterial Material { get; init; } = SolidMaterial.Plain;
    /// <summary>1 is solid, 0.3 lets most of what is behind it through.</summary>
    public double Opacity { get; init; } = 1;
    /// <summary>How strongly its edges and its outline are drawn (0: not at all).</summary>
    public double Lines { get; init; } = 1;
    /// <summary>Its outline is only drawn where what is behind it lies at least this far away: a line round a body, and none inside a face (0: everywhere).</summary>
    public double Outer { get; init; }
    /// <summary>The edges behind it are drawn too, thin and dashed.</summary>
    public bool Hidden { get; init; }
    /// <summary>A light of its own on it (0 to 1): the thing that is talked about.</summary>
    public double Lit { get; init; }
    /// <summary>It steps back (0 to 1): its colour goes over to the paper's.</summary>
    public double Quiet { get; init; }
    /// <summary>It throws a shadow, and takes light from corners.</summary>
    public bool Casts { get; init; } = true;
    /// <summary>It shows its colour as it is, without light and shade (a picture's own colours, a scale).</summary>
    public bool Plain { get; init; }
    /// <summary>How much of its colour is there without light and shade: a cut face is to be read, however dark the corner is that it lies in (0 to 1).</summary>
    public double Even { get; init; }
    /// <summary>What its surface has beyond a colour and a material: a picture, a pattern, a glow; null for most.</summary>
    public SolidDress? Dress { get; init; }
}

/// <summary>A line in space, as thick everywhere as it is said to be (in pixels at full HD).</summary>
public sealed record SolidLine(IReadOnlyList<V3> Points, string Color, double Width = 2.4)
{
    public bool Closed { get; init; }
    public bool Dashed { get; init; }
    public double Opacity { get; init; } = 1;
    /// <summary>Where something is in front of it, it is still drawn, thin and dashed.</summary>
    public bool Hidden { get; init; }
    /// <summary>How much of it is drawn, from its start (0 to 1).</summary>
    public double Drawn { get; init; } = 1;
}

/// <summary>A light: where it shines from and to, its colour, how strong and how large it is (a large one gives soft shadows).</summary>
/// <param name="Shine">How much of it is seen in shiny things; 0 for a lamp that stands for the bright place of the surroundings, which are mirrored themselves.</param>
public sealed record SolidLamp(V3 From, V3 At, (string From, string To, double Share) Color, double Strength = 1, double Size = 1, double Shine = 1);

/// <summary>The ground: it is only seen by the shadow (and the reflection) on it, and fades into the backdrop.</summary>
/// <param name="Level">How high it is.</param>
/// <param name="Middle">The place it is clearest at.</param>
/// <param name="Reach">How far from there it has faded away.</param>
/// <param name="Strength">How dark its shadows are (1 as usual).</param>
/// <param name="Mirror">How much it reflects (0 to 1).</param>
/// <param name="Grid">The space between the lines of a grid on it; 0 for none.</param>
public sealed record SolidGround(double Level, V3 Middle, double Reach, double Strength = 1, double Mirror = 0, double Grid = 0);

/// <summary>Everything a 3D picture shows at one moment. The painter needs nothing else, and two that are signed alike give the same picture.</summary>
public sealed class SolidFrame
{
    public SolidLook Look { get; init; }
    public SolidCameraNow Camera { get; init; }
    /// <summary>Where the camera is while the picture is taken, from first to last, when it moves so fast that it blurs a little; else null.</summary>
    public (SolidCameraNow First, SolidCameraNow Last)? Shutter { get; init; }
    public IReadOnlyList<SolidLamp> Lamps { get; init; } = Array.Empty<SolidLamp>();
    /// <summary>How bright the light from all round is (1 as usual).</summary>
    public double Sky { get; init; } = 1;
    /// <summary>A room or a sky all round, which lights the scene and is mirrored; null: the usual even light.</summary>
    public SolidSurround? Around { get; init; }
    /// <summary>How far bright things shine beyond their edges (0: not at all).</summary>
    public double Glow { get; init; }
    public SolidGround? Ground { get; init; }
    public IReadOnlyList<SolidPart> Parts { get; init; } = Array.Empty<SolidPart>();
    public IReadOnlyList<SolidLine> Lines { get; init; } = Array.Empty<SolidLine>();
    /// <summary>Everything that stands in the light, for the size of the shadows' maps: its middle and how far it reaches.</summary>
    public (V3 Middle, double Reach) Room { get; init; } = (V3.Zero, 1);

    /// <summary>A fingerprint of all of it, the same in every run.</summary>
    public string Signature()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[4096];
        int at = 0;
        void Room_(int bytes) { if (at + bytes > buffer.Length) { hash.AppendData(buffer, 0, at); at = 0; } }
        void N(double v) { Room_(8); BinaryPrimitives.WriteDoubleLittleEndian(buffer.AsSpan(at), v == 0 ? 0 : v); at += 8; }
        void P(V3 p) { N(p.X); N(p.Y); N(p.Z); }
        void W(string s)
        {
            N(s.Length);
            var bytes = Encoding.UTF8.GetBytes(s);
            if (bytes.Length > 1024) { Room_(buffer.Length); hash.AppendData(bytes); return; }
            Room_(bytes.Length);
            bytes.CopyTo(buffer, at);
            at += bytes.Length;
        }
        void C(SolidCameraNow c) { P(c.Eye); P(c.Target); N(c.Lens); N(c.Focus); N(c.Blur); }
        N((int)Look);
        C(Camera);
        if (Shutter is { } s) { C(s.First); C(s.Last); }
        N(Sky);
        foreach (var l in Lamps) { P(l.From); P(l.At); W(l.Color.From); W(l.Color.To); N(l.Color.Share); N(l.Strength); N(l.Size); N(l.Shine); }
        N(-1);
        if (Around is { } round) { N(-3); W(round.Signature); }
        N(Glow);
        if (Ground is { } g) { N(g.Level); P(g.Middle); N(g.Reach); N(g.Strength); N(g.Mirror); N(g.Grid); }
        P(Room.Middle);
        N(Room.Reach);
        foreach (var p in Parts)
        {
            W(p.Mesh.Key);
            P(p.At.A); P(p.At.B); P(p.At.C); P(p.At.At);
            W(p.Color.From); W(p.Color.To); N(p.Color.Share);
            N(p.Material.Number); N(p.Material.Rough); N(p.Material.Metal); N(p.Material.Coat); N(p.Material.Glass); N(p.Material.Grain);
            N(p.Opacity); N(p.Lines); N(p.Lit); N(p.Quiet); N(p.Even);
            if (p.Outer > 0) N(p.Outer);
            N((p.Hidden ? 1 : 0) + (p.Casts ? 2 : 0) + (p.Plain ? 4 : 0));
            if (p.Dress is { } dress) { N(-4); W(dress.Signature); }
        }
        N(-2);
        foreach (var l in Lines)
        {
            N(l.Points.Count);
            foreach (var p in l.Points) P(p);
            W(l.Color); N(l.Width); N(l.Opacity); N(l.Drawn);
            N((l.Closed ? 1 : 0) + (l.Dashed ? 2 : 0) + (l.Hidden ? 4 : 0));
        }
        hash.AppendData(buffer, 0, at);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>A 3D scene over time, shown in a place on a sheet of figures (<see cref="FigureSheet.Space"/>).</summary>
public sealed class SolidWorld
{
    private readonly Func<double, SolidFrame> _at;
    private readonly object _guard = new();
    private readonly List<(double T, SolidFrame Frame)> _last = new();

    public SolidWorld(Func<double, SolidFrame> at) => _at = at;

    /// <summary>What it shows at a moment (the last few are kept: a frame is described first and painted later).</summary>
    public SolidFrame At(double t)
    {
        lock (_guard)
        {
            foreach (var (when, known) in _last) if (when == t) return known;
        }
        var made = _at(t);
        lock (_guard)
        {
            _last.Add((t, made));
            if (_last.Count > 6) _last.RemoveAt(0);
        }
        return made;
    }
}
