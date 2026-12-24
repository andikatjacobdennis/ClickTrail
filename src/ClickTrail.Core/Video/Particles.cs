namespace ClickTrail.Core.Video;

/// <summary>
/// Small things in the air. A name sets all of it ("sparkles", "confetti", "snow", "rain", "dust", "fog", "sparks",
/// "embers", "bubbles", "fire"); each value can then be changed. Lengths and speeds are in shares of the frame's height.
/// The element's own "value" (0 to 1, and it can move) is how much of it there is at the moment.
/// </summary>
public sealed class ParticleSettings
{
    public string Kind { get; set; } = "sparkles";
    /// <summary>How much of it there is: 1 is usual, 2 is twice as many, 0.3 is a little. It changes neither their size nor their speed.</summary>
    public double? Amount { get; set; }
    /// <summary>
    /// How many are let go each second. Rain and snow fill the air with as many as fall in their "life"; they, dust and fog are
    /// as thick in a small or an upright frame as in a wide one.
    /// </summary>
    public double? Rate { get; set; }
    /// <summary>All at once: this many at the start, and no more.</summary>
    public int? Burst { get; set; }
    /// <summary>How long each lives, in seconds.</summary>
    public double? Life { get; set; }
    public double? Size { get; set; }
    public double? Speed { get; set; }
    /// <summary>The way they go, in degrees (0 is right, 90 is down, -90 is up), and how far either side of it.</summary>
    public double? Angle { get; set; }
    public double? Spread { get; set; }
    /// <summary>What pulls them down (below 0: up).</summary>
    public double? Pull { get; set; }
    /// <summary>What blows them sideways.</summary>
    public double? Wind { get; set; }
    /// <summary>How much they swirl on their way.</summary>
    public double? Swirl { get; set; }
    /// <summary>
    /// Where they start: "point", "line" (as wide as the element), "ring" or "area" (its whole box), or "air": they fill the box
    /// from the first moment, on their way through it, whatever their direction and speed (usual for rain and snow).
    /// </summary>
    public string? From { get; set; }
    /// <summary>
    /// They start from the letters or the outline of something: the "id" of an element of the scene, or "title" for the
    /// title of a card. Sparks fly off a word, embers rise from it.
    /// </summary>
    public string? Of { get; set; }
    /// <summary>"dot", "square", "star", "line" or "soft".</summary>
    public string? Shape { get; set; }
    public List<string>? Colors { get; set; }
    public int Seed { get; set; } = 1;

    public static readonly IReadOnlyList<string> Kinds = new[] { "sparkles", "confetti", "snow", "rain", "dust", "fog", "sparks", "embers", "bubbles", "fire" };

    internal IEnumerable<string> Problems()
    {
        if (!Kinds.Contains(Kind, StringComparer.OrdinalIgnoreCase)) yield return $"there are no particles called \"{Kind}\"; use {string.Join(", ", Kinds)}.";
        if (Amount is < 0 or > 10) yield return "particles: \"amount\" must be 0 to 10 (1 is usual, 2 is twice as many).";
        if (Speed is < 0 or > 10) yield return "particles: \"speed\" must be 0 to 10 (heights of the frame in a second).";
        if (Of is not null && From is not null) yield return "particles start from \"of\" (an element or the title) or from \"from\", not from both.";
        if (Of is not null && Kind.Equals("fire", StringComparison.OrdinalIgnoreCase)) yield return "a \"fire\" stands where its element is; for a burning word use the kind \"embers\" with \"of\".";
        if (Rate is < 0 or > 2000 || Burst is < 1 or > 5000) yield return "particles: \"rate\" must be 0 to 2000 a second, \"burst\" 1 to 5000.";
        if (Life is <= 0 or > 60) yield return "particles: \"life\" must be above 0 and up to 60 seconds.";
        if (Size is <= 0 or > 1) yield return "particles: \"size\" must be above 0 and up to 1 (a share of the frame's height).";
        if (From is { } from && from is not ("point" or "line" or "ring" or "area" or "air")) yield return "particles start from a \"point\", \"line\", \"ring\" or \"area\", or fill the \"air\".";
        if (Shape is { } shape && shape is not ("dot" or "square" or "star" or "line" or "soft")) yield return "particles are a \"dot\", \"square\", \"star\", \"line\" or \"soft\".";
        foreach (var c in Colors ?? new()) if (Colour.Parse(c) is null) yield return $"particles: \"{c}\" is not a colour like \"#F5C23D\".";
    }
}

/// <summary>
/// One small thing at one moment: its place in shares of the frame's height from the element's middle, its size, turn and
/// strength. Age: how much of its life is over (0 to 1); what is hot goes through its colours by it. Near: 0 far away to 1 close by.
/// </summary>
public readonly record struct Particle(double X, double Y, double Size, double Turn, double Opacity, int Colour, double Dx, double Dy, double Age = 0, double Near = 0.5);

/// <summary>
/// Where every particle is at any moment, worked out from its number and the seed alone: the same on every render, and
/// any frame can be drawn first.
/// </summary>
public static class ParticleMotion
{
    /// <summary>The usual colours on a light ground, where white snow or pale dust would not be seen.</summary>
    private static List<string>? OnLight(string kind) => kind switch
    {
        "snow" => new() { "#94AAC6" }, "rain" => new() { "#6C90BA" }, "dust" => new() { "#9A8350" }, "fog" => new() { "#15909DAF" }, "bubbles" => new() { "#8056A3D9" },
        "sparks" => new() { "#FFC247", "#FF9A1F", "#EE5A12", "#A82409" }, "embers" => new() { "#FFA62B", "#F77A18", "#DB430F", "#7E1B0A" }, "fire" => new() { "#FFEFB8", "#FFC03A", "#FA7415", "#B5270A" },
        "sparkles" => new() { "#E5A50A", "#F2BD33" }, _ => null,
    };

    /// <summary>The settings with those of the name filled in where they are not given.</summary>
    /// <param name="light">True when they are seen on a light ground: their usual colours are then darker.</param>
    public static ParticleSettings Full(ParticleSettings s, bool light = false)
    {
        var d = s.Kind.ToLowerInvariant() switch
        {
            "confetti" => new ParticleSettings { Burst = 140, Life = 4, Size = 0.018, Speed = 1.3, Angle = -90, Spread = 55, Pull = 1.1, Swirl = 0.03, From = "point", Shape = "square", Colors = new() { "#F5C23D", "#38BDF8", "#F472B6", "#4ADE80", "#A78BFA" } },
            "snow" => new ParticleSettings { Rate = 40, Life = 9, Size = 0.012, Speed = 0.11, Angle = 90, Spread = 12, Swirl = 0.02, From = "air", Shape = "soft", Colors = new() { "#FFFFFF" } },
            "rain" => new ParticleSettings { Rate = 600, Life = 0.8, Size = 0.055, Speed = 1.5, Angle = 97, Spread = 1, From = "air", Shape = "line", Colors = new() { "#B9D3EE" } },
            "dust" => new ParticleSettings { Rate = 7, Life = 9, Size = 0.006, Speed = 0.02, Angle = 0, Spread = 180, Swirl = 0.04, From = "area", Shape = "soft", Colors = new() { "#FFF4D6" } },
            "fog" => new ParticleSettings { Rate = 1.3, Life = 14, Size = 0.75, Speed = 0.03, Angle = 0, Spread = 20, Swirl = 0.03, From = "area", Shape = "soft", Colors = new() { "#1FFFFFFF" } },
            "sparks" => new ParticleSettings { Rate = 90, Life = 0.7, Size = 0.024, Speed = 0.75, Angle = -90, Spread = 60, Pull = 1.4, From = "point", Shape = "line", Colors = new() { "#FFF6D8", "#FFD36B", "#FF8A2B", "#C8330F" } },
            "embers" => new ParticleSettings { Rate = 22, Life = 3.5, Size = 0.008, Speed = 0.14, Angle = -90, Spread = 25, Pull = -0.03, Swirl = 0.04, From = "line", Shape = "soft", Colors = new() { "#FFD27A", "#FF9A3D", "#F2581E", "#8E1F0C" } },
            "fire" => new ParticleSettings { Rate = 12, Life = 1.8, Size = 0.006, Speed = 0.3, Angle = -90, Spread = 18, Pull = -0.05, Swirl = 0.03, From = "line", Shape = "soft", Colors = new() { "#FFF4CF", "#FFCB52", "#FF7E1F", "#B5270A" } },
            "bubbles" => new ParticleSettings { Rate = 9, Life = 5, Size = 0.02, Speed = 0.16, Angle = -90, Spread = 10, Swirl = 0.02, From = "line", Shape = "dot", Colors = new() { "#80D7F0FF" } },
            _ => new ParticleSettings { Burst = 26, Life = 0.9, Size = 0.022, Speed = 0.42, Angle = -90, Spread = 180, Pull = 0.25, From = "ring", Shape = "star", Colors = new() { "#FFE7A3", "#FFFFFF" } },
        };
        return new ParticleSettings
        {
            Amount = s.Amount ?? 1, Of = s.Of,
            Kind = s.Kind, Rate = s.Rate ?? (s.Burst is null ? d.Rate : 0), Burst = s.Burst ?? (s.Rate is null ? d.Burst : null), Life = s.Life ?? d.Life, Size = s.Size ?? d.Size,
            Speed = s.Speed ?? d.Speed, Angle = s.Angle ?? d.Angle, Spread = s.Spread ?? d.Spread, Pull = s.Pull ?? d.Pull ?? 0, Wind = s.Wind ?? d.Wind ?? 0, Swirl = s.Swirl ?? d.Swirl ?? 0,
            From = s.From ?? d.From, Shape = s.Shape ?? d.Shape, Colors = s.Colors is { Count: > 0 } ? s.Colors : light && OnLight(s.Kind.ToLowerInvariant()) is { } darker ? darker : d.Colors, Seed = s.Seed,
        };
    }

    /// <summary>A number from 0 to 1 for the <paramref name="i"/>th particle's <paramref name="n"/>th choice.</summary>
    public static double Pick(int seed, int i, int n)
    {
        ulong h = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)i * 0xBF58476D1CE4E5B9UL ^ (ulong)(uint)n * 0x94D049BB133111EBUL);
        h ^= h >> 30; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 27; h *= 0x94D049BB133111EBUL; h ^= h >> 31;
        return (h >> 11) / (double)(1UL << 53);
    }

    /// <summary>What is hot: it cools as it goes, through its colours from the first to the last.</summary>
    public static bool Hot(ParticleSettings s) => s.Kind.ToLowerInvariant() is "sparks" or "embers" or "fire";

    /// <summary>
    /// Those that fill a box and move through it: as many at every moment, whatever their way and their speed. Each comes round
    /// again at the other side, at another place. The near ones are larger and faster than those far away.
    /// </summary>
    private static void Fill(List<Particle> list, ParticleSettings s, double t, double width, double height, double until, Func<double, double>? much)
    {
        double angle = s.Angle!.Value * Math.PI / 180, spread = s.Spread!.Value * Math.PI / 180, size = s.Size!.Value, sway = s.Swirl!.Value;
        // A little room round the box, in which they go and come unseen.
        double room = size * 1.8 + sway * 2 + 0.03, w = width + 2 * room, h = height + 2 * room;
        int count = (int)Math.Min(8000, Math.Round((s.Burst ?? s.Rate!.Value * s.Life!.Value) * s.Amount!.Value * (w * h) / 2));
        double share = Math.Clamp(much?.Invoke(t) ?? 1, 0, 1);
        for (int i = 0; i < count; i++)
        {
            // As there comes to be more of it, one after another comes into view.
            double shown = Math.Clamp((share * 1.15 - i / (double)count) / 0.15, 0, 1);
            if (shown <= 0) break;
            double near = Math.Pow(Pick(s.Seed, i, 0), 1.7), way = angle + (Pick(s.Seed, i, 1) * 2 - 1) * spread, speed = s.Speed!.Value * (0.6 + 0.8 * near);
            double vx = (Math.Cos(way) * speed + s.Wind!.Value * (0.6 + 0.8 * near)), vy = Math.Sin(way) * speed + s.Pull!.Value * 0.5;
            double px = Pick(s.Seed, i, 2) + vx * t / w, py = Pick(s.Seed, i, 3) + vy * t / h;
            bool upright = Math.Abs(vy) / h >= Math.Abs(vx) / w;
            double round = Math.Floor(upright ? py : px);
            if (t > until && round != Math.Floor(upright ? Pick(s.Seed, i, 3) + vy * until / h : Pick(s.Seed, i, 2) + vx * until / w)) continue;
            if (upright) px += Pick(s.Seed, i, 40 + (int)round); else py += Pick(s.Seed, i, 40 + (int)round);
            double x = (px - Math.Floor(px)) * w - w / 2, y = (py - Math.Floor(py)) * h - h / 2;
            double edge = Math.Min(Math.Min(x + w / 2, w / 2 - x), Math.Min(y + h / 2, h / 2 - y)), turn = Pick(s.Seed, i, 5) * 2 * Math.PI, beat = 0.8 + 0.8 * Pick(s.Seed, i, 7);
            x += sway * (0.5 + near) * Math.Sin(t * beat + turn);
            y += sway * 0.3 * Math.Cos(t * beat * 0.8 + turn);
            // Far ones are faint, and the nearest are out of focus.
            double clear = near < 0.6 ? 0.42 + 0.58 * near / 0.6 : 1 - 0.45 * (near - 0.6) / 0.4;
            list.Add(new Particle(x, y, size * (0.4 + 1.4 * near), turn + t * (Pick(s.Seed, i, 9) * 3 - 1.5), Math.Clamp(edge / (room * 0.6), 0, 1) * shown * clear,
                (int)(Pick(s.Seed, i, 8) * s.Colors!.Count) % s.Colors.Count, vx, vy, 0, near));
        }
    }

    /// <summary>Those in the air <paramref name="t"/> seconds after the element came in.</summary>
    /// <param name="s">Settings filled in by <see cref="Full"/>.</param>
    /// <param name="width">The element's box, in shares of the frame's height.</param>
    /// <param name="until">When no more are let go (seconds after it came in).</param>
    /// <param name="start">Where one starts, when it starts from the letters or the outline of something: a choice from 0 to 1 and the second it starts at.</param>
    /// <param name="much">How much of it there is at a moment (0 to 1).</param>
    public static List<Particle> At(ParticleSettings s, double t, double width, double height, double until = double.PositiveInfinity,
        Func<double, double, (double X, double Y)?>? start = null, Func<double, double>? much = null)
    {
        var list = new List<Particle>();
        if (t < 0) return list;
        if (s.From == "air" && start is null) { Fill(list, s, t, width, height, until, much); return list; }
        double life = s.Life!.Value, amount = s.Amount ?? 1;
        int burst = (int)Math.Round((s.Burst ?? 0) * amount);
        double rate = (s.Rate ?? 0) * amount;
        bool hot = Hot(s), dust = s.Kind.Equals("dust", StringComparison.OrdinalIgnoreCase);
        // As many as in a wide frame for the room there is.
        if (start is null && s.From == "area" && (dust || s.Kind.Equals("fog", StringComparison.OrdinalIgnoreCase)))
            rate *= (width + s.Size!.Value) * (height + s.Size.Value) / ((1.1 * 16 / 9 + s.Size.Value) * (1 + s.Size.Value));
        // What fills the air from the start: weather has been going on for a while when the scene begins.
        bool going = start is null && s.Kind.ToLowerInvariant() is "snow" or "rain" or "dust" or "fog" or "embers" or "bubbles" or "fire";
        for (int i = 0; i < burst; i++) Add(i, 0);
        if (rate > 0)
        {
            long first = (long)Math.Ceiling((t - life * 1.3) * rate), last = (long)Math.Floor(Math.Min(t, until) * rate);
            if (!going) first = Math.Max(0, first);
            for (long k = first; k <= last; k++) Add(unchecked((int)(k + 100_003)), k / rate);
        }
        return list;

        void Add(int i, double born)
        {
            double age = t - born, lives = life * (0.7 + 0.6 * Pick(s.Seed, i, 0));
            if (age < 0 || age > lives) return;
            if (much is not null && Pick(s.Seed, i, 9) >= much(Math.Max(0, born))) return;
            double x = 0, y = 0, angle = (s.Angle!.Value + (Pick(s.Seed, i, 1) * 2 - 1) * s.Spread!.Value) * Math.PI / 180;
            double u = Pick(s.Seed, i, 2) - 0.5, v = Pick(s.Seed, i, 3) - 0.5;
            if (start is not null)
            {
                if (start(u + 0.5, Math.Max(0, born)) is not { } from) return;
                (x, y) = from;
            }
            else switch (s.From)
            {
                case "line": x = u * width; break;
                case "area": x = u * width; y = v * height; break;
                case "ring":
                    // Outwards from the edge of the box.
                    double a = u * 2 * Math.PI;
                    x = Math.Cos(a) * width / 2; y = Math.Sin(a) * height / 2; angle = Math.Atan2(y, x);
                    break;
            }
            double near = dust ? Math.Pow(Pick(s.Seed, i, 10), 1.7) : 0.5, speed = s.Speed!.Value * (0.55 + 0.9 * Pick(s.Seed, i, 4));
            // The air slows what is thrown.
            double drag = s.Burst is > 0 ? 1.6 : 0;
            double far = drag > 0 ? (1 - Math.Exp(-drag * age)) / drag : age;
            double fall = drag > 0 ? s.Pull!.Value * (age - far) / drag : s.Pull!.Value * age * age / 2;
            double turn = Pick(s.Seed, i, 5) * 2 * Math.PI, sway = s.Swirl!.Value;
            double px = x + Math.Cos(angle) * speed * far + s.Wind!.Value * age + sway * (Math.Sin(age * 2.1 + turn) - Math.Sin(turn));
            double py = y + Math.Sin(angle) * speed * far + fall + sway * 0.5 * (Math.Cos(age * 1.7 + turn) - Math.Cos(turn));
            double vx = Math.Cos(angle) * speed * (drag > 0 ? Math.Exp(-drag * age) : 1) + s.Wind.Value;
            double vy = Math.Sin(angle) * speed * (drag > 0 ? Math.Exp(-drag * age) : 1) + (drag > 0 ? s.Pull.Value * far : s.Pull.Value * age);
            double p = age / lives, fade = Math.Min(1, Math.Min(p / 0.12, (1 - p) / 0.3));
            if (s.Kind.Equals("sparkles", StringComparison.OrdinalIgnoreCase)) fade *= 0.55 + 0.45 * Math.Sin(age * 22 + turn);
            // Embers glow and dim on their way, and dust shows where light falls on it.
            if (hot && s.Shape == "soft") fade *= 0.72 + 0.28 * Math.Sin(age * (5 + 6 * Pick(s.Seed, i, 7)) + turn);
            if (dust) fade *= (0.35 + 0.5 * (1 - Math.Abs(near - 0.5) * 2)) * (0.75 + 0.25 * Math.Sin(age * 1.1 + turn));
            double size = s.Size!.Value * (dust ? 0.45 + 2.6 * near * near : 0.6 + 0.8 * Pick(s.Seed, i, 6)) * (hot && s.Shape == "soft" ? 1.15 - 0.6 * p : 1);
            list.Add(new Particle(px, py, size, turn + age * (Pick(s.Seed, i, 7) * 8 - 4), Math.Clamp(fade, 0, 1),
                (int)(Pick(s.Seed, i, 8) * s.Colors!.Count) % s.Colors.Count, vx, vy, p, near));
        }
    }
}
