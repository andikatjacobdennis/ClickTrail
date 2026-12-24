using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// How a movement speeds up and slows down: a name ("back"), a curve of your own ([0.3, 0, 0.1, 1], the two handles of
/// the curve), or a spring ({ "stiffness": 170, "settle": 0.8 }: how strongly it is pulled, and the seconds until it rests).
/// </summary>
[JsonConverter(typeof(EaseConverter))]
public sealed class Ease
{
    public string? Name { get; set; }
    public double[]? Curve { get; set; }
    public double? Stiffness { get; set; }
    public double? Settle { get; set; }

    /// <summary>
    /// The names: smooth (slow at both ends, the usual), out (lands softly), in (starts softly), line (one speed), snap
    /// (quick, then a long soft landing), back (goes a little past and returns), bounce, spring, elastic, hold (jumps at the end).
    /// </summary>
    public static readonly IReadOnlyList<string> Names = new[] { "smooth", "out", "in", "line", "snap", "back", "bounce", "spring", "elastic", "hold" };

    public static readonly Ease Smooth = new() { Name = "smooth" }, Out = new() { Name = "out" }, Back = new() { Name = "back" }, Line = new() { Name = "line" };

    /// <summary>True for a spring: the movement lasts until it settles.</summary>
    [JsonIgnore] public bool IsSpring => Stiffness is not null || Settle is not null;

    /// <summary>How long a movement written with <paramref name="seconds"/> lasts: a spring takes the time it needs to settle.</summary>
    public double Lasts(double seconds) => IsSpring ? Math.Clamp(Settle ?? 0.8, 0.1, 20) : seconds;

    public string? Problem() =>
        Curve is { } c ? c.Length != 4 || c.Any(v => !double.IsFinite(v)) || c[0] is < 0 or > 1 || c[2] is < 0 or > 1
            ? "an easing curve is four numbers, [x1, y1, x2, y2], with x1 and x2 from 0 to 1" : null
        : IsSpring ? Stiffness is <= 0 or > 5000 ? "a spring's \"stiffness\" must be above 0 and up to 5000 (170 is lively)"
            : Settle is <= 0 or > 20 ? "a spring's \"settle\" must be above 0 and up to 20 seconds" : null
        : Name is { } n && !Names.Contains(n, StringComparer.OrdinalIgnoreCase) ? $"\"{n}\" is not an easing; use {string.Join(", ", Names)}, a curve or a spring" : null;

    /// <summary>How far the movement has come at <paramref name="p"/> (0 to 1 of its time): 0 at its start, 1 at its end, past 1 on the way for some.</summary>
    public double At(double p)
    {
        if (p <= 0) return 0;
        if (p >= 1) return 1;
        if (Curve is { Length: 4 } c) return Bezier(p, c[0], c[1], c[2], c[3]);
        if (IsSpring)
        {
            double settle = Lasts(0), t = p * settle, damp = 4.6 / settle, pull = Math.Sqrt(Stiffness ?? 170);
            double left;
            if (damp >= pull) left = Math.Exp(-damp * t) * (1 + damp * t);
            else
            {
                double w = Math.Sqrt(pull * pull - damp * damp);
                left = Math.Exp(-damp * t) * (Math.Cos(w * t) + damp / w * Math.Sin(w * t));
            }
            // What is left at the end (about 1 %) is taken away little by little, so it rests exactly where it should.
            return 1 - left + p * p * p * Rest(settle, damp, pull);
        }
        switch (Name?.ToLowerInvariant())
        {
            case "line": return p;
            case "in": return p * p * p;
            case "out": return 1 - Math.Pow(1 - p, 3);
            case "snap": return 1 - Math.Pow(1 - p, 5);
            case "hold": return 0;
            case "back":
            {
                const double k = 1.70158;
                double q = p - 1;
                return 1 + (k + 1) * q * q * q + k * q * q;
            }
            case "bounce":
            {
                const double n = 7.5625, d = 2.75;
                if (p < 1 / d) return n * p * p;
                if (p < 2 / d) { p -= 1.5 / d; return n * p * p + 0.75; }
                if (p < 2.5 / d) { p -= 2.25 / d; return n * p * p + 0.9375; }
                p -= 2.625 / d;
                return n * p * p + 0.984375;
            }
            case "spring": return 1 - Math.Exp(-6 * p) * Math.Cos(9.5 * p) * (1 - p * p);
            case "elastic": return 1 - Math.Pow(2, -10 * p) * Math.Cos(p * 10 * Math.PI / 1.5) * (1 - p * p * p);
            default: return p * p * (3 - 2 * p);
        }
    }

    private static double Rest(double settle, double damp, double pull)
    {
        if (damp >= pull) return Math.Exp(-damp * settle) * (1 + damp * settle);
        double w = Math.Sqrt(pull * pull - damp * damp);
        return Math.Exp(-damp * settle) * (Math.Cos(w * settle) + damp / w * Math.Sin(w * settle));
    }

    private static double Bezier(double x, double x1, double y1, double x2, double y2)
    {
        static double B(double t, double a, double b) { double u = 1 - t; return 3 * u * u * t * a + 3 * u * t * t * b + t * t * t; }
        double lo = 0, hi = 1, t = x;
        for (int i = 0; i < 40; i++)
        {
            double at = B(t, x1, x2);
            if (Math.Abs(at - x) < 1e-7) break;
            if (at < x) lo = t; else hi = t;
            t = (lo + hi) / 2;
        }
        return B(t, y1, y2);
    }
}

public sealed class EaseConverter : JsonConverter<Ease>
{
    public override Ease? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null: return null;
            case JsonTokenType.String: return new Ease { Name = reader.GetString() };
            case JsonTokenType.StartArray:
                var numbers = new List<double>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    numbers.Add(reader.TokenType == JsonTokenType.Number ? reader.GetDouble() : throw new JsonException("An easing curve is four numbers."));
                return new Ease { Curve = numbers.ToArray() };
            case JsonTokenType.StartObject:
                var e = new Ease();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var name = reader.GetString()?.ToLowerInvariant();
                    reader.Read();
                    if (name == "stiffness" && reader.TokenType == JsonTokenType.Number) e.Stiffness = reader.GetDouble();
                    else if (name == "settle" && reader.TokenType == JsonTokenType.Number) e.Settle = reader.GetDouble();
                    else throw new JsonException("A spring is { \"stiffness\": 170, \"settle\": 0.8 }.");
                }
                return e;
            default: throw new JsonException("An easing is a name (\"back\"), a curve ([0.3, 0, 0.1, 1]) or a spring ({ \"stiffness\": 170, \"settle\": 0.8 }).");
        }
    }

    public override void Write(Utf8JsonWriter writer, Ease value, JsonSerializerOptions options)
    {
        if (value.Curve is { } curve)
        {
            writer.WriteStartArray();
            foreach (var v in curve) writer.WriteNumberValue(v);
            writer.WriteEndArray();
        }
        else if (value.IsSpring)
        {
            writer.WriteStartObject();
            if (value.Stiffness is { } s) writer.WriteNumber("stiffness", s);
            if (value.Settle is { } r) writer.WriteNumber("settle", r);
            writer.WriteEndObject();
        }
        else writer.WriteStringValue(value.Name ?? "smooth");
    }
}

/// <summary>What a movement can change. Places and sizes are in the units of the thing moved (shares of the frame, or screenshot pixels).</summary>
public enum MotionValue { X, Y, Width, Height, Scale, ScaleX, ScaleY, Rotation, Opacity, Blur, Value, Tilt, Lean, Size }

/// <summary>
/// One movement: from "at" (or when the one before has ended), over "seconds", to the values given; what is not given
/// stays. Two movements may run at once on different values: across at one speed while up and down bounces.
/// </summary>
public sealed class ElementMove
{
    public Moment? At { get; set; }
    /// <summary>How long it takes (0.6 without one).</summary>
    public double? Seconds { get; set; }
    public Ease? Ease { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    /// <summary>Its size against its own: 1 as it is, 2 twice as large.</summary>
    public double? Scale { get; set; }
    public double? ScaleX { get; set; }
    public double? ScaleY { get; set; }
    /// <summary>Degrees, clockwise.</summary>
    public double? Rotation { get; set; }
    /// <summary>0 (gone) to 1.</summary>
    public double? Opacity { get; set; }
    /// <summary>How soft it is, in pixels at full HD.</summary>
    public double? Blur { get; set; }
    /// <summary>What it shows: a counter's number, a slider's place, how much of a meter is full.</summary>
    public double? Value { get; set; }
    /// <summary>Turned in depth about its upright middle, in degrees (a screen seen from the side).</summary>
    public double? Tilt { get; set; }
    /// <summary>Leaned back in depth, in degrees.</summary>
    public double? Lean { get; set; }
    public double? Size { get; set; }
    /// <summary>For an "adjust": the settings its effect turns to ({ "size": 60, "angle": 90 }), each from what it is.</summary>
    public Dictionary<string, double>? Settings { get; set; }
    /// <summary>The colour it turns to.</summary>
    public string? Color { get; set; }
    /// <summary>The way it goes: [x, y] points it passes through on a smooth curve, from where it is (instead of x and y).</summary>
    public List<double[]>? Path { get; set; }
    /// <summary>Turned to face the way it travels along the path.</summary>
    public bool Face { get; set; }
    /// <summary>The numbers are changes from where it is, not places.</summary>
    public bool By { get; set; }
    /// <summary>There and back again.</summary>
    public bool Back { get; set; }
    /// <summary>How many times in all (each time as long).</summary>
    public int? Times { get; set; }

    internal double? this[MotionValue v] => v switch
    {
        MotionValue.X => X, MotionValue.Y => Y, MotionValue.Width => Width, MotionValue.Height => Height, MotionValue.Scale => Scale,
        MotionValue.ScaleX => ScaleX, MotionValue.ScaleY => ScaleY, MotionValue.Rotation => Rotation, MotionValue.Opacity => Opacity,
        MotionValue.Blur => Blur, MotionValue.Value => Value, MotionValue.Tilt => Tilt, MotionValue.Lean => Lean, _ => Size,
    };

    internal IEnumerable<string> Problems(string at)
    {
        if (Seconds is <= 0 or > 600) yield return $"{at}: a move's \"seconds\" must be above 0 and up to 600.";
        if (Ease?.Problem() is { } ease) yield return $"{at}: {ease}.";
        if (Times is < 1 or > 1000) yield return $"{at}: a move's \"times\" must be 1 to 1000.";
        if (Opacity is < 0 or > 1 && !By) yield return $"{at}: a move's \"opacity\" must be 0 to 1.";
        if (Blur is < 0 or > 200) yield return $"{at}: a move's \"blur\" must be 0 to 200.";
        if (Scale is < 0 or > 50) yield return $"{at}: a move's \"scale\" must be 0 to 50.";
        if (Color is { } c && Colour.Parse(c) is null) yield return $"{at}: \"{c}\" is not a colour like \"#F5C23D\".";
        if (Path is { } path && (path.Count is < 1 or > 200 || path.Any(p => p is not { Length: 2 } || !double.IsFinite(p[0]) || !double.IsFinite(p[1]))))
            yield return $"{at}: a move's \"path\" is 1 to 200 [x, y] points.";
        if (Path is not null && (X is not null || Y is not null)) yield return $"{at}: a move goes along a \"path\" or to \"x\" and \"y\", not both.";
        if (Face && Path is null && X is null && Y is null) yield return $"{at}: \"face\" turns a thing the way it travels: give \"path\", \"x\" or \"y\".";
        if (Enum.GetValues<MotionValue>().All(v => this[v] is null) && Color is null && Path is null && Settings is not { Count: > 0 })
            yield return $"{at}: a move needs something to change (\"x\", \"y\", \"scale\", \"rotation\", \"opacity\", \"path\" …).";
        foreach (var v in Enum.GetValues<MotionValue>())
            if (this[v] is { } n && !double.IsFinite(n)) yield return $"{at}: a move's \"{v.ToString().ToLowerInvariant()}\" must be a number.";
    }
}

/// <summary>A gentle random drift, the same on every render: how far each value wanders, how fast, and the seed that chooses its way.</summary>
public sealed class MotionDrift
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; }
    public double Scale { get; set; }
    public double Opacity { get; set; }
    /// <summary>Changes of direction a second, about (0.4 without one).</summary>
    public double Speed { get; set; } = 0.4;
    public int Seed { get; set; } = 1;

    internal double Of(MotionValue v) => v switch { MotionValue.X => X, MotionValue.Y => Y, MotionValue.Rotation => Rotation, MotionValue.Scale => Scale, MotionValue.Opacity => Opacity, _ => 0 };
}

/// <summary>Values that follow a sound: "voice", "music" or "beat" (each beat of the music, dying away), and how far each value goes at its loudest.</summary>
public sealed class MotionFollow
{
    public string Sound { get; set; } = "voice";
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; }
    public double Scale { get; set; }
    public double Opacity { get; set; }
    public double Blur { get; set; }
    public double Value { get; set; }

    internal double Of(MotionValue v) => v switch
    {
        MotionValue.X => X, MotionValue.Y => Y, MotionValue.Rotation => Rotation, MotionValue.Scale => Scale, MotionValue.Opacity => Opacity,
        MotionValue.Blur => Blur, MotionValue.Value => Value, _ => 0,
    };
}

/// <summary>Where a thing is and how it looks at one moment.</summary>
public struct MotionState
{
    public double X, Y, Width, Height, Scale, ScaleX, ScaleY, Rotation, Opacity, Blur, Value, Tilt, Lean, Size;
    /// <summary>The middle of what it goes with (0, 0 for a thing of its own): its x, y and far end are from there.</summary>
    public double LeadX, LeadY;
    /// <summary>The colour on the way to another (ARGB, 0 to 255 each), or null for its own.</summary>
    public (double A, double R, double G, double B)? Colour;

    public MotionState() { Scale = ScaleX = ScaleY = Opacity = Size = 1; }

    public double this[MotionValue v]
    {
        readonly get => v switch
        {
            MotionValue.X => X, MotionValue.Y => Y, MotionValue.Width => Width, MotionValue.Height => Height, MotionValue.Scale => Scale,
            MotionValue.ScaleX => ScaleX, MotionValue.ScaleY => ScaleY, MotionValue.Rotation => Rotation, MotionValue.Opacity => Opacity,
            MotionValue.Blur => Blur, MotionValue.Value => Value, MotionValue.Tilt => Tilt, MotionValue.Lean => Lean, _ => Size,
        };
        set
        {
            switch (v)
            {
                case MotionValue.X: X = value; break;
                case MotionValue.Y: Y = value; break;
                case MotionValue.Width: Width = value; break;
                case MotionValue.Height: Height = value; break;
                case MotionValue.Scale: Scale = value; break;
                case MotionValue.ScaleX: ScaleX = value; break;
                case MotionValue.ScaleY: ScaleY = value; break;
                case MotionValue.Rotation: Rotation = value; break;
                case MotionValue.Opacity: Opacity = value; break;
                case MotionValue.Blur: Blur = value; break;
                case MotionValue.Value: Value = value; break;
                case MotionValue.Tilt: Tilt = value; break;
                case MotionValue.Lean: Lean = value; break;
                default: Size = value; break;
            }
        }
    }
}

/// <summary>
/// The movements of one thing worked out: its values at any moment. A movement that starts while another on the same
/// value is still running takes over from where that one has got to.
/// </summary>
public sealed class Motion
{
    private readonly record struct Part(double Start, double End, double From, double To, Ease Ease, SmoothPath? Path, bool Across);
    private readonly record struct Tint(double Start, double End, (double A, double R, double G, double B) From, (double A, double R, double G, double B) To, Ease Ease);

    private readonly MotionState _first;
    private readonly List<Part>?[] _parts = new List<Part>?[Enum.GetValues<MotionValue>().Length];
    private readonly List<Tint> _tints = new();
    /// <summary>The settings of an effect that change, by name.</summary>
    private Dictionary<string, List<Part>>? _named;
    private readonly List<(double Start, double End, SmoothPath? Path, Ease Ease, double AngleX, double AngleY)> _facing = new();

    /// <summary>When its last movement ends (0 without any).</summary>
    public double End { get; }

    /// <summary>When each movement starts and ends.</summary>
    public IReadOnlyList<(double Start, double End)> Spans { get; }

    /// <summary>Movements over how things are.</summary>
    /// <param name="first">The values before any movement.</param>
    /// <param name="start">When the thing appears: the first movement without "at" starts then.</param>
    /// <param name="time">Turns a moment into seconds (null when its word is not said).</param>
    /// <param name="aspect">Width over height of the units, so that a path is travelled at an even speed as seen.</param>
    /// <param name="setting">An effect's settings before any movement, by name.</param>
    public Motion(MotionState first, IReadOnlyList<ElementMove>? moves, double start, Func<Moment, double?> time, double aspect = 1, (double A, double R, double G, double B)? colour = null, Ease? usual = null,
        Func<string, double>? setting = null)
    {
        _first = first;
        double after = start, last = 0;
        var spans = new List<(double, double)>();
        foreach (var m in moves ?? Array.Empty<ElementMove>())
        {
            double from = Math.Max(0, m.At is { } at ? time(at) ?? after : after);
            var ease = m.Ease ?? usual ?? Ease.Smooth;
            double one = ease.Lasts(m.Seconds ?? 0.6);
            int times = Math.Clamp(m.Times ?? 1, 1, 1000);
            double legs = m.Back ? 2 : 1;
            SmoothPath? path = null;
            if (m.Path is { Count: > 0 })
            {
                double x = At(MotionValue.X, from), y = At(MotionValue.Y, from);
                path = new SmoothPath(m.Path.Where(p => p is { Length: >= 2 }).Select(p => m.By ? (x + p[0], y + p[1]) : (p[0], p[1])).Prepend((x, y)).ToList(), aspect);
            }
            for (int k = 0; k < times; k++)
            {
                double s = from + k * one * legs, e = s + one;
                if (path is not null)
                {
                    Add(MotionValue.X, new Part(s, e, 0, 1, ease, path, true));
                    Add(MotionValue.Y, new Part(s, e, 0, 1, ease, path, false));
                    if (m.Back) { Add(MotionValue.X, new Part(e, e + one, 1, 0, ease, path, true)); Add(MotionValue.Y, new Part(e, e + one, 1, 0, ease, path, false)); }
                    if (m.Face) _facing.Add((s, e, path, ease, 0, 0));
                }
                foreach (var v in Enum.GetValues<MotionValue>())
                    if (m[v] is { } to)
                    {
                        double now = At(v, s), target = m.By ? now + to : to;
                        Add(v, new Part(s, e, now, target, ease, null, false));
                        if (m.Back) Add(v, new Part(e, e + one, target, now, ease, null, false));
                    }
                if (setting is not null)
                    foreach (var (name, to) in m.Settings ?? new())
                    {
                        double now = Named(name, s) ?? setting(name), target = m.By ? now + to : to;
                        if (!(_named ??= new(StringComparer.OrdinalIgnoreCase)).TryGetValue(name, out var parts)) _named[name] = parts = new();
                        parts.Add(new Part(s, e, now, target, ease, null, false));
                        if (m.Back) parts.Add(new Part(e, e + one, target, now, ease, null, false));
                    }
                if (m.Face && path is null && (m.X is not null || m.Y is not null))
                {
                    double x = At(MotionValue.X, s), y = At(MotionValue.Y, s), x1 = At(MotionValue.X, e), y1 = At(MotionValue.Y, e);
                    _facing.Add((s, e, null, ease, (x1 - x) * aspect, y1 - y));
                }
                if (m.Color is { } c && ClickTrail.Core.Video.Colour.Parse(c) is { } rgb)
                {
                    var now = Tinted(s) ?? colour ?? (255, 255, 255, 255);
                    _tints.Add(new Tint(s, e, now, (rgb.A, rgb.R, rgb.G, rgb.B), ease));
                    if (m.Back) _tints.Add(new Tint(e, e + one, (rgb.A, rgb.R, rgb.G, rgb.B), now, ease));
                }
            }
            double end = from + times * one * legs;
            spans.Add((from, end));
            after = end;
            last = Math.Max(last, end);
        }
        End = last;
        Spans = spans;
    }

    private void Add(MotionValue v, Part p) => (_parts[(int)v] ??= new()).Add(p);

    /// <summary>True when a movement changes this setting of the effect.</summary>
    public bool Changes(string setting) => _named?.ContainsKey(setting) == true;

    /// <summary>A setting of the effect at a moment, when a movement has begun to change it (null: it is as it was).</summary>
    public double? Named(string setting, double t)
    {
        if (_named is null || !_named.TryGetValue(setting, out var parts)) return null;
        Part? now = null;
        foreach (var p in parts) if (p.Start <= t && (now is not { } n || p.Start >= n.Start)) now = p;
        if (now is not { } part) return null;
        return part.From + (part.To - part.From) * part.Ease.At(part.End <= part.Start ? 1 : (t - part.Start) / (part.End - part.Start));
    }

    private double At(MotionValue v, double t)
    {
        if (_parts[(int)v] is not { } parts) return _first[v];
        Part? now = null;
        foreach (var p in parts) if (p.Start <= t && (now is not { } n || p.Start >= n.Start)) now = p;
        if (now is not { } part) return _first[v];
        double share = part.Ease.At(part.End <= part.Start ? 1 : (t - part.Start) / (part.End - part.Start));
        double at = part.From + (part.To - part.From) * share;
        if (part.Path is not { } path) return at;
        var (x, y) = path.At(at);
        return part.Across ? x : y;
    }

    private (double A, double R, double G, double B)? Tinted(double t)
    {
        Tint? now = null;
        foreach (var x in _tints) if (x.Start <= t && (now is not { } n || x.Start >= n.Start)) now = x;
        if (now is not { } tint) return null;
        double k = Math.Clamp(tint.Ease.At(tint.End <= tint.Start ? 1 : (t - tint.Start) / (tint.End - tint.Start)), 0, 1);
        double Mix(double a, double b) => a + (b - a) * k;
        return (Mix(tint.From.A, tint.To.A), Mix(tint.From.R, tint.To.R), Mix(tint.From.G, tint.To.G), Mix(tint.From.B, tint.To.B));
    }

    public MotionState At(double t)
    {
        var s = _first;
        foreach (var v in Values)
            if (_parts[(int)v] is not null) s[v] = At(v, t);
        s.Colour = Tinted(t) ?? _first.Colour;
        // Facing the way it goes: from the start of the movement on, and as it was left once it has ended.
        (double Start, double End, SmoothPath? Path, Ease Ease, double AngleX, double AngleY)? facing = null;
        foreach (var f in _facing) if (f.Start <= t && (facing is not { } n || f.Start >= n.Start)) facing = f;
        if (facing is { } way)
        {
            double p = way.End <= way.Start ? 1 : Math.Clamp((t - way.Start) / (way.End - way.Start), 0, 1);
            var (dx, dy) = way.Path is { } path ? path.Direction(way.Ease.At(p)) : (way.AngleX, way.AngleY);
            if (dx != 0 || dy != 0) s.Rotation += Math.Atan2(dy, dx) * 180 / Math.PI;
        }
        return s;
    }

    private static readonly MotionValue[] Values = Enum.GetValues<MotionValue>();

    /// <summary>A smooth random wander from -1 to 1 for a seed: the same at the same time in every render.</summary>
    public static double Wander(double t, int seed)
    {
        static double Hash(long i, int seed)
        {
            ulong h = unchecked((ulong)i * 0x9E3779B97F4A7C15UL + (ulong)(uint)seed * 0xC2B2AE3D27D4EB4FUL);
            h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 29; h *= 0x94D049BB133111EBUL; h ^= h >> 32;
            return (h >> 11) / (double)(1UL << 53) * 2 - 1;
        }
        double Layer(double x, int s)
        {
            long i = (long)Math.Floor(x);
            double f = x - i, k = f * f * f * (f * (f * 6 - 15) + 10);
            return Hash(i, s) + (Hash(i + 1, s) - Hash(i, s)) * k;
        }
        return (Layer(t, seed) + 0.5 * Layer(t * 2.03 + 17.3, seed + 1)) / 1.5;
    }

    /// <summary>The same state with a drift and what follows a sound added.</summary>
    public static MotionState With(MotionState s, MotionDrift? drift, IReadOnlyList<MotionFollow>? follow, double t, Func<string, double>? level)
    {
        if (drift is not null)
            foreach (var v in Values)
                if (drift.Of(v) is not 0 and var far) s[v] += far * Wander(t * Math.Max(0.01, drift.Speed) * 2, drift.Seed * 31 + (int)v);
        if (follow is not null && level is not null)
            foreach (var f in follow)
            {
                double loud = level(f.Sound);
                foreach (var v in Values)
                    if (f.Of(v) is not 0 and var far) s[v] += far * loud;
            }
        s.Opacity = Math.Clamp(s.Opacity, 0, 1);
        s.Blur = Math.Max(0, s.Blur);
        return s;
    }

    public static string Name(MotionValue v) => char.ToLowerInvariant(v.ToString()[0]) + v.ToString()[1..];
}

/// <summary>A smooth curve through points, travelled at an even speed.</summary>
public sealed class SmoothPath
{
    private readonly (double X, double Y)[] _points;
    private readonly double[] _far;
    private readonly double _aspect;

    public SmoothPath(IReadOnlyList<(double X, double Y)> through, double aspect = 1)
    {
        _aspect = aspect <= 0 ? 1 : aspect;
        var pts = new List<(double X, double Y)> { through[0] };
        for (int i = 0; i + 1 < through.Count; i++)
        {
            var p0 = through[Math.Max(0, i - 1)];
            var p1 = through[i];
            var p2 = through[i + 1];
            var p3 = through[Math.Min(through.Count - 1, i + 2)];
            for (int k = 1; k <= 24; k++) pts.Add(Between(p0, p1, p2, p3, k / 24.0));
        }
        _points = pts.ToArray();
        _far = new double[_points.Length];
        for (int i = 1; i < _points.Length; i++)
        {
            double dx = (_points[i].X - _points[i - 1].X) * _aspect, dy = _points[i].Y - _points[i - 1].Y;
            _far[i] = _far[i - 1] + Math.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>Points of the curve, for drawing the way.</summary>
    public IReadOnlyList<(double X, double Y)> Points => _points;

    private static (double, double) Between((double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, double t)
    {
        double C(double a, double b, double c, double d) =>
            0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
        return (C(p0.X, p1.X, p2.X, p3.X), C(p0.Y, p1.Y, p2.Y, p3.Y));
    }

    private (int I, double F) Find(double share)
    {
        double want = share * _far[^1];
        int j = Array.BinarySearch(_far, want);
        if (j < 0) j = ~j;
        j = Math.Clamp(j, 1, _far.Length - 1);
        double span = _far[j] - _far[j - 1];
        return (j, span <= 0 ? 1 : (want - _far[j - 1]) / span);
    }

    /// <summary>The place at a share of the way; a little before or past the ends runs straight on (an overshoot).</summary>
    public (double X, double Y) At(double share)
    {
        if (_points.Length == 1 || _far[^1] <= 0) return _points[^1];
        var (j, f) = Find(share);
        return (_points[j - 1].X + (_points[j].X - _points[j - 1].X) * f, _points[j - 1].Y + (_points[j].Y - _points[j - 1].Y) * f);
    }

    /// <summary>The way it goes there, as seen (down is positive).</summary>
    public (double X, double Y) Direction(double share)
    {
        if (_points.Length == 1 || _far[^1] <= 0) return (0, 0);
        var (j, _) = Find(Math.Clamp(share, 0, 1));
        int a = Math.Max(0, j - 2), b = Math.Min(_points.Length - 1, j + 1);
        return ((_points[b].X - _points[a].X) * _aspect, _points[b].Y - _points[a].Y);
    }
}

/// <summary>
/// A value worked out from others, as a short formula: "wheel.rotation * 2", "0.5 + 0.2 * sin(t)". It knows t (seconds
/// into the scene), i and n (which copy it is, and how many), pi, and any value of a named element (id.x, id.rotation,
/// id.value …); + - * / % ^, brackets, and sin cos tan sqrt abs min max floor ceil round exp ln clamp(v, low, high) mix(a, b, share) wave(t).
/// </summary>
public sealed class ValueFormula
{
    private readonly Func<Func<string, double>, double> _at;
    private ValueFormula(Func<Func<string, double>, double> at, List<string> names) { _at = at; Names = names; }

    /// <summary>The values of elements it uses ("wheel.rotation").</summary>
    public IReadOnlyList<string> Names { get; }

    public double At(Func<string, double> value) => _at(value);

    public static ValueFormula? Read(string text, out string? problem)
    {
        problem = null;
        try
        {
            var r = new Reader(text);
            var f = r.Sum();
            r.End();
            return new ValueFormula(f, r.Names);
        }
        catch (FormatException ex) { problem = $"the formula \"{text}\" could not be read: {ex.Message}"; return null; }
    }

    private sealed class Reader(string s)
    {
        private int _i;
        public readonly List<string> Names = new();
        private static readonly Dictionary<string, (int Args, Func<double[], double> Do)> Functions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["sin"] = (1, a => Math.Sin(a[0])), ["cos"] = (1, a => Math.Cos(a[0])), ["tan"] = (1, a => Math.Tan(a[0])), ["sqrt"] = (1, a => Math.Sqrt(Math.Max(0, a[0]))),
            ["abs"] = (1, a => Math.Abs(a[0])), ["min"] = (2, a => Math.Min(a[0], a[1])), ["max"] = (2, a => Math.Max(a[0], a[1])), ["floor"] = (1, a => Math.Floor(a[0])),
            ["ceil"] = (1, a => Math.Ceiling(a[0])), ["round"] = (1, a => Math.Round(a[0], MidpointRounding.AwayFromZero)), ["exp"] = (1, a => Math.Exp(a[0])),
            ["ln"] = (1, a => a[0] > 0 ? Math.Log(a[0]) : 0), ["clamp"] = (3, a => Math.Min(Math.Max(a[0], a[1]), a[2])), ["mix"] = (3, a => a[0] + (a[1] - a[0]) * a[2]),
            ["wave"] = (1, a => 0.5 - 0.5 * Math.Cos(2 * Math.PI * a[0])),
        };

        private char Peek() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; return _i < s.Length ? s[_i] : '\0'; }
        private bool Take(char c) { if (Peek() != c) return false; _i++; return true; }
        public void End() { if (Peek() != '\0') throw new FormatException($"\"{s[_i..]}\" was not expected"); }

        public Func<Func<string, double>, double> Sum()
        {
            var a = Product();
            while (true)
            {
                if (Take('+')) { var (l, r) = (a, Product()); a = v => l(v) + r(v); }
                else if (Take('-') || Take('−')) { var (l, r) = (a, Product()); a = v => l(v) - r(v); }
                else return a;
            }
        }

        private Func<Func<string, double>, double> Product()
        {
            var a = Signed();
            while (true)
            {
                if (Take('*') || Take('×')) { var (l, r) = (a, Signed()); a = v => l(v) * r(v); }
                else if (Take('/')) { var (l, r) = (a, Signed()); a = v => r(v) is not 0 and var d ? l(v) / d : 0; }
                else if (Take('%')) { var (l, r) = (a, Signed()); a = v => r(v) is not 0 and var d ? l(v) - d * Math.Floor(l(v) / d) : 0; }
                else return a;
            }
        }

        private Func<Func<string, double>, double> Signed()
        {
            if (Take('-') || Take('−')) { var x = Signed(); return v => -x(v); }
            var b = One();
            if (!Take('^')) return b;
            var p = Signed();
            return v => Math.Pow(b(v), p(v));
        }

        private Func<Func<string, double>, double> One()
        {
            char c = Peek();
            if (Take('(')) { var x = Sum(); return Take(')') ? x : throw new FormatException("a bracket is not closed"); }
            if (char.IsAsciiDigit(c) || c == '.')
            {
                int from = _i;
                while (_i < s.Length && (char.IsAsciiDigit(s[_i]) || s[_i] == '.')) _i++;
                return double.TryParse(s[from.._i], NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? _ => n : throw new FormatException($"\"{s[from.._i]}\" is not a number");
            }
            if (!char.IsLetter(c)) throw new FormatException(c == '\0' ? "it ends too soon" : $"\"{c}\" was not expected");
            int start = _i;
            // An element's id may have a hyphen in it ("big-wheel.x"): it belongs to the name when a letter follows and a dot comes later.
            while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] is '_' or '.' || s[_i] == '-' && _i + 1 < s.Length && char.IsLetter(s[_i + 1]) && DotAhead())) _i++;
            string name = s[start.._i];
            if (Peek() == '(' && Functions.TryGetValue(name, out var f))
            {
                _i++;
                var args = new List<Func<Func<string, double>, double>>();
                do args.Add(Sum()); while (Take(','));
                if (!Take(')')) throw new FormatException("a bracket is not closed");
                if (args.Count != f.Args) throw new FormatException($"{name} takes {f.Args} value{(f.Args == 1 ? "" : "s")}");
                return v => f.Do(args.Select(a => a(v)).ToArray());
            }
            if (name.Equals("pi", StringComparison.OrdinalIgnoreCase)) return _ => Math.PI;
            if (name is "t" or "i" or "n") return v => v(name);
            if (!name.Contains('.')) throw new FormatException($"\"{name}\" is not known (t, i, n, pi, or an element's value such as wheel.rotation)");
            Names.Add(name);
            return v => v(name);
        }

        private bool DotAhead()
        {
            for (int k = _i + 1; k < s.Length; k++)
            {
                if (s[k] == '.') return true;
                if (!char.IsLetterOrDigit(s[k]) && s[k] is not ('_' or '-')) return false;
            }
            return false;
        }
    }
}
