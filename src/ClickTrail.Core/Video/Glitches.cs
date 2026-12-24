namespace ClickTrail.Core.Video;

/// <summary>When a glitch bursts and how strong it is, the same on every render: its picture and its sound go by these times.</summary>
public static class GlitchBursts
{
    /// <summary>A number from 0 to 1 that only depends on what is given.</summary>
    private static double Chance(uint n, uint what, int seed)
    {
        uint h = n * 0x9E3779B1u ^ what * 0x85EBCA77u ^ (uint)seed * 0xC2B2AE3Du;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return h / (double)uint.MaxValue;
    }

    private static double Share(uint n, int seed) => 0.35 + 0.3 * Chance(n, 1, seed);
    private static double Strong(uint n, int seed) => n == 0 ? 1 : 0.35 + 0.65 * Chance(n, 2, seed);

    /// <summary>
    /// How strong the burst is at a moment: 0 between bursts, 0.35 to 1 in one. The first starts at once and is a strong one.
    /// </summary>
    /// <param name="run">How many bursts have started since the effect began (its time times its speed).</param>
    public static double At(double run, int seed)
    {
        if (run < 0) return 0;
        uint n = (uint)Math.Floor(run);
        return run - n <= Share(n, seed) ? Strong(n, seed) : 0;
    }

    /// <summary>
    /// How far an effect with a speed has run since it began: its time times its speed, added up where the speed changes.
    /// </summary>
    /// <param name="age">Seconds since the effect began.</param>
    public static double RunOf(PlannedElement p, string effect, double age)
    {
        if (!PixelEffects.HasSpeed(effect)) return 0;
        if (!p.Motion.Changes("speed")) return age * Speed(p, effect, 0);
        double run = 0;
        for (double t = 0; t < age; t += Step) run += Speed(p, effect, t + Step / 2) * Math.Min(Step, age - t);
        return run;
    }

    private const double Step = 1 / 60.0;

    private static double Speed(PlannedElement p, string effect, double age) => p.Motion.Named("speed", p.Start + age) ?? PixelEffects.Setting(effect, p.Element.Settings, "speed");

    /// <summary>
    /// Every burst of the glitches of a scene, in the scene's own seconds: when it starts, how long it lasts, how strong it is
    /// (0 to 1, with how much of the effect is on at that moment) and a number that is always the same for it.
    /// </summary>
    public static IEnumerable<(double At, double Seconds, double Strength, int Seed)> In(CompositionTimeline timeline, int scene)
    {
        if (timeline.Elements(scene) is not { } plan) yield break;
        foreach (var p in plan.Items)
        {
            if (p.Element.Type != ElementType.Adjust || !string.Equals(p.Element.Effect, "glitch", StringComparison.OrdinalIgnoreCase)) continue;
            int seed = (int)PixelEffects.Setting("glitch", p.Element.Settings, "seed");
            double whole = Math.Min(double.IsInfinity(p.End) ? timeline.Lengths[scene] : p.End, timeline.Lengths[scene]) - p.Start, run = 0, began = 0;
            uint n = 0;
            bool on = true;
            for (double t = 0; t < whole && n < 10_000; t += Step)
            {
                double next = run + Speed(p, "glitch", t + Step / 2) * Step;
                // The moment within this step at which the burst is over, or the next one starts.
                if (on && next >= n + Share(n, seed))
                {
                    double over = t + Step * Math.Clamp((n + Share(n, seed) - run) / Math.Max(1e-9, next - run), 0, 1);
                    if (Heard(n, began, Math.Min(over, whole)) is { } burst) yield return burst;
                    on = false;
                }
                if (next >= n + 1)
                {
                    began = t + Step * Math.Clamp((n + 1 - run) / Math.Max(1e-9, next - run), 0, 1);
                    n++;
                    on = true;
                }
                run = next;
            }
            if (on && began < whole && Heard(n, began, whole) is { } last) yield return last;

            (double, double, double, int)? Heard(uint burst, double from, double to)
            {
                double middle = (from + to) / 2, come = p.EnterSeconds <= 0 ? 1 : Math.Clamp(middle / p.EnterSeconds, 0, 1), gone = p.ExitSeconds <= 0 || double.IsInfinity(p.End) ? 1 : Math.Clamp((p.End - p.Start - middle) / p.ExitSeconds, 0, 1);
                var state = p.Motion.At(p.Start + middle);
                double strong = Strong(burst, seed) * Math.Clamp(state.Value, 0, 1) * Math.Clamp(state.Opacity, 0, 1) * come * gone;
                return strong < 0.03 || to - from < 0.01 ? null : (p.Start + from, to - from, strong, unchecked(seed * 977 + (int)burst));
            }
        }
    }
}
