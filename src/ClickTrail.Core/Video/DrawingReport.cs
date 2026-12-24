using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>How long each scene took to draw, so the scenes that make a render slow can be found and made simpler.</summary>
public static class DrawingReport
{
    /// <summary>Renders quicker than this to draw say nothing about their scenes.</summary>
    public const double WorthSaying = 60;

    /// <summary>
    /// "Slowest to draw: scene 12 (1 min 20 s, 45 ms a frame), scene 3 (…)": the scenes that took the most of the drawing,
    /// at most three, each at least a tenth of it; null when the drawing was quick or no scene stands out.
    /// </summary>
    /// <param name="scenes">For each scene, the seconds spent drawing it (all drawers together) and the frames drawn.</param>
    public static string? Note(IReadOnlyList<(double Seconds, int Frames)> scenes)
    {
        double total = scenes.Sum(s => s.Seconds);
        if (total < WorthSaying || scenes.Count < 2) return null;
        var slow = scenes.Select((s, i) => (Scene: i + 1, s.Seconds, s.Frames)).Where(s => s.Frames > 0 && s.Seconds >= total / 10 && s.Seconds > 1.5 * total / scenes.Count)
            .OrderByDescending(s => s.Seconds).Take(3).ToList();
        if (slow.Count == 0) return null;
        return "Slowest to draw: " + string.Join(", ", slow.Select(s => string.Create(CultureInfo.InvariantCulture,
            $"scene {s.Scene} ({Length(s.Seconds)}, {s.Seconds * 1000 / s.Frames:0} ms a frame)"))) + ".";
    }

    /// <summary>"48 s" or "1 min 20 s".</summary>
    private static string Length(double seconds)
    {
        int s = (int)Math.Round(seconds);
        return s < 60 ? s.ToString(CultureInfo.InvariantCulture) + " s" : string.Create(CultureInfo.InvariantCulture, $"{s / 60} min {s % 60} s");
    }
}
