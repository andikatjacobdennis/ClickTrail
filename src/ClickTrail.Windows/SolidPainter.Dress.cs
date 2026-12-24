using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>What lies on surfaces: their pictures on the graphics card, patterns, glow, waves, the author's shaders; and the picture of what is all round.</summary>
internal sealed partial class SolidPainter
{
    private const int DressNumbers = 36;
    private const long MostPictureBytes = 700L << 20;

    private readonly Held _repeated, _wide;
    private Held? _dressedPs, _dressedTherePs, _dressedGlassPs, _dressedMapPs, _dressedFallPs, _brightPs, _dress, _values;
    private readonly Dictionary<(string Key, bool Colours), (Target? Picture, long Bytes, long Used)> _pictures = new();
    private readonly Dictionary<string, (Held Surface, Held There)> _own = new(StringComparer.Ordinal);
    private (string Key, Target Levels)? _room;
    private Target? _bright;
    private SolidColours _look = null!;
    private (SolidDress? Dress, bool Hologram) _worn;
    private bool _frost, _heavy;
    private static readonly SolidDress Bare = new();

    private void Undress()
    {
        foreach (var h in new[] { _dressedPs, _dressedTherePs, _dressedGlassPs, _dressedMapPs, _dressedFallPs, _brightPs, _dress, _values }) h?.Dispose();
        foreach (var p in _pictures.Values) p.Picture?.Dispose();
        foreach (var (surface, there) in _own.Values) { surface.Dispose(); there.Dispose(); }
        _room?.Levels.Dispose();
        _bright?.Dispose();
    }

    /// <summary>Makes ready what this picture's surfaces need.</summary>
    private void Dressing(List<Batch> batches, SolidFrame f)
    {
        _worn = default;
        _heavy = batches.Any(b => b.Dress?.Own is not null);
        bool dressed = batches.Any(b => b.Dress is not null);
        if (dressed && _dressedPs is null || f.Glow > 0 && _brightPs is null)
        {
            Parallel.ForEach(dressed ? SolidShaders.Dressing : new[] { "BrightPS" }, name => SolidShaders.Of(name));
            Held Ps(string name) => _g.PixelShader(SolidShaders.Of(name));
            if (dressed) (_dressedPs, _dressedTherePs, _dressedGlassPs, _dressedMapPs, _dressedFallPs) = (Ps("DressedPS"), Ps("DressedTherePS"), Ps("DressedGlassPS"), Ps("DressedMapPS"), Ps("DressedFallPS"));
            _brightPs ??= Ps("BrightPS");
        }
        if (f.Around is { } round)
        {
            if (_room?.Key != round.Room.Key)
            {
                _room?.Levels.Dispose();
                _room = null;
                _room = (round.Room.Key, _g.Levels(Graphics3D.Rgba16F, 8, round.Room.Levels.Value));
            }
            _g.Textures(20, _room.Value.Levels.Seen);
        }
        else _g.Textures(20, (Held?)null);
    }

    private Held Surface(Batch b) => b.Dress?.Own is { } own ? Own(own.Shader).Surface : _dressedPs!;
    private Held There(Batch b) => b.Dress?.Own is { } own ? Own(own.Shader).There : _dressedTherePs!;

    private (Held Surface, Held There) Own(ShaderFile file)
    {
        if (_own.TryGetValue(file.Key, out var made)) return made;
        var (surface, there) = SolidShaders.Of(file);
        return _own[file.Key] = (_g.PixelShader(surface), _g.PixelShader(there));
    }

    /// <summary>The numbers and pictures of what lies on these copies.</summary>
    private void Wear(Batch b)
    {
        if (ReferenceEquals(_worn.Dress, b.Dress) && _worn.Hologram == b.Hologram) return;
        _worn = (b.Dress, b.Hologram);
        var d = b.Dress ?? Bare;
        _dress ??= _g.Changing(DressNumbers * 4, 4);
        var n = new float[DressNumbers];
        Held? picture = Shown(d.Picture, true), normal = Shown(d.Normal, false), bump = Shown(d.Bump, false), rough = Shown(d.RoughMetal, false), glow = Shown(d.GlowPicture, true);
        Four(n, 0, picture is null ? 0 : 1, normal is null ? 0 : 1, bump is null ? 0 : 1, rough is null ? 0 : 1);
        Four(n, 4, d.Pattern, d.Strength, picture is null ? 0 : d.Holes, glow is null ? 0 : 1);
        void Colour(int at, string name, double w, bool own) { var (r, g, bl) = own ? (1f, 1f, 1f) : _look.Linear(name); Four(n, at, r, g, bl, w); }
        Colour(8, d.ColorA, d.ColorA == "own" ? 1 : 0, d.ColorA == "own");
        Colour(12, d.ColorB, d.Painted, d.ColorB == "own");
        double turn = d.Turn * Math.PI / 180;
        Four(n, 16, d.Size, Math.Cos(turn), Math.Sin(turn), d.Soft);
        Colour(20, d.Glow, d.Glow == "own" ? 1 : 0, d.Glow == "own");
        Four(n, 24, d.GlowStrength > 0 || d.GlowPicture is null ? d.GlowStrength : 1, d.Ripples, d.Time, d.Seed);
        if (d.Scan is { } scan) Four(n, 28, scan.Level, scan.Wide, scan.Bright, 1);
        Four(n, 32, b.Hologram ? 1 : 0, 0, 0, 0);
        _g.Write<float>(_dress, n);
        _g.Numbers(2, _dress);
        var own = d.Own?.Pictures ?? Array.Empty<SolidPicture>();
        Held? Its(int k) => k < own.Count ? Shown(own[k], false) : null;
        _g.Textures(12, picture, normal, bump, rough, glow, Its(0), Its(1), Its(2));
        if (d.Own is not { } theirs) return;
        _values ??= _g.Changing(OwnShaders.ValueNumbers * 4, 4);
        _g.Write<float>(_values, OwnShaders.Numbers(theirs, _look.Screen));
        _g.Numbers(3, _values);
    }

    /// <summary>A picture on the graphics card; null when it cannot be read.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="colours">Its numbers are colours, to be read as light; else they are numbers.</param>
    private Held? Shown(SolidPicture? picture, bool colours)
    {
        if (picture is null) return null;
        var key = (picture.Key, colours);
        if (!_pictures.TryGetValue(key, out var one))
        {
            Target? made = null;
            long bytes = 0;
            if (SolidPictures.Read(picture) is { } p)
            {
                bytes = p.W * (long)p.H * 16 / 3;
                foreach (var old in _pictures.Where(x => x.Value.Used <= _pictureBegan).OrderBy(x => x.Value.Used).ToList())
                {
                    if (_pictures.Values.Sum(x => x.Bytes) + bytes <= MostPictureBytes) break;
                    old.Value.Picture?.Dispose();
                    _pictures.Remove(old.Key);
                }
                made = _g.Picture(p.W, p.H, colours ? 91 : Graphics3D.Bgra8, p.Points, 4);
            }
            one = (made, bytes, 0);
        }
        _pictures[key] = one with { Used = ++_clock };
        return one.Picture?.Seen;
    }

    /// <summary>What is bright shines beyond its edges: the bright part of the picture, smaller and softer again and again.</summary>
    private void Shine(int w, int h, float[] numbers)
    {
        _bright ??= _g.Colours(Math.Max(1, w / 2), Math.Max(1, h / 2), Graphics3D.Rgba16F, mips: true);
        _g.Write<float>(_pass, numbers);
        _g.Textures(8, (Held?)null);
        _g.Into(_bright.Drawn[0], null, _bright.Width, _bright.Height);
        _g.Rules(_replace, _always, _both);
        _g.Points(null, null, 0);
        _g.Use(_wholeVs, _brightPs);
        _g.Textures(3, _sum!.Seen);
        _g.DrawPlain(3);
        _g.Textures(3, (Held?)null);
        _g.Into(null, null, 1, 1);
        _g.Smaller(_bright.Seen!);
    }

    /// <summary>The part of the picture that can be seen through these copies of glass, bent as they bend it.</summary>
    private static (int Left, int Top, int Right, int Bottom) Behind(Batch b, float[] numbers, int w, int h)
    {
        double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9, more = numbers[47] * 0.45 + 1e-3;
        foreach (var p in b.Parts)
            for (int k = 0; k < 8; k++)
            {
                var at = p.At.Of(new V3((k & 1) == 0 ? p.Mesh.Low.X : p.Mesh.High.X, (k & 2) == 0 ? p.Mesh.Low.Y : p.Mesh.High.Y, (k & 4) == 0 ? p.Mesh.Low.Z : p.Mesh.High.Z));
                double One(int row) => numbers[row] * at.X + numbers[row + 1] * at.Y + numbers[row + 2] * at.Z + numbers[row + 3];
                double z = One(12);
                if (z < more * 1.5) return (0, 0, w, h);
                // As far as a bent way can lead away from it, as large as that looks from here.
                double x = (One(0) / z * 0.5 + 0.5) * w, y = (0.5 - One(4) / z * 0.5) * h, wide = more / (z - more) * numbers[19] * 1.5 + 70 * numbers[35] + 2;
                (x0, y0, x1, y1) = (Math.Min(x0, x - wide), Math.Min(y0, y - wide), Math.Max(x1, x + wide), Math.Max(y1, y + wide));
            }
        return ((int)Math.Clamp(x0, 0, w), (int)Math.Clamp(y0, 0, h), (int)Math.Clamp(Math.Ceiling(x1), 0, w), (int)Math.Clamp(Math.Ceiling(y1), 0, h));
    }
}
