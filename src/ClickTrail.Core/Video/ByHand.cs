using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>One stroke of the hand on a sheet: a line that is drawn, or words that are written.</summary>
/// <param name="Boxed">A box that is drawn with its words: its outline first, then what stands in it.</param>
/// <param name="Comes">What would fade or pop in when it is printed: by hand it is drawn or written in that time.</param>
public sealed record HandStroke(Figure Figure, double Start, double Seconds, bool Words, bool Boxed = false, bool Comes = false)
{
    public double End => Start + Seconds;
}

/// <summary>
/// Things put on a board by hand, with a pen, chalk, a crayon or a brush: which stroke comes when, how each letter differs a
/// little from the next, and what is heard. The same every time it is worked out.
/// </summary>
public static class ByHand
{
    /// <summary>What "write" can be besides "type".</summary>
    public static readonly IReadOnlyList<string> Tools = new[] { "pen", "chalk", "brush", "crayon" };

    public static bool Is(string? write) => write is not null && Tools.Contains(write);

    /// <summary>How long a letter takes to be written.</summary>
    public const double LetterSeconds = 0.075;

    /// <summary>How long words take to be written by hand.</summary>
    public static double Writing(string? text) => Math.Clamp((text ?? "").Count(c => c != ' ') * LetterSeconds, 0.22, 3.2);

    /// <summary>Every stroke on a sheet, in the order the hand makes them.</summary>
    public static IReadOnlyList<HandStroke> Strokes(FigureSheet sheet)
    {
        var made = new List<HandStroke>();
        foreach (var f in sheet.Figures)
        {
            if (f.Kind == FigureKind.Picture) continue;
            foreach (var (at, seconds, line) in f.Drawings) made.Add(new HandStroke(f, at, seconds, !line));
            if (f.Entrance is { } come && !made.Any(m => m.Figure == f)) made.Add(new HandStroke(f, come.At, Math.Max(0.3, come.Seconds), !f.Outlined, f.Outlined, true));
        }
        return made.OrderBy(m => m.Start).ThenBy(m => m.Figure.Id).ToList();
    }

    /// <summary>A number from a text that is the same on every computer and every day.</summary>
    public static int Seed(string text)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in text) h = (h ^ c) * 16777619;
            return (int)(h & 0x7FFFFFFF);
        }
    }

    /// <summary>A number from 0 to 1 that belongs to a seed and a place in it.</summary>
    public static double Noise(int seed, int k)
    {
        unchecked
        {
            uint h = (uint)seed * 374761393u + (uint)k * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }

    /// <summary>
    /// How one letter differs from the way it is printed: turned a little (degrees), a little higher or lower and to the side
    /// (shares of the letters' size), and a little larger or smaller. The line itself rises and falls slowly, as a hand's does.
    /// </summary>
    public static (double Turn, double Up, double Side, double Size) Letter(int seed, int k)
    {
        double N(int part) => Noise(seed, k * 7 + part) * 2 - 1;
        double wave = Math.Sin(k * 0.42 + Noise(seed, -1) * 6.28);
        return (N(1) * 2.6, N(2) * 0.018 + wave * 0.014, N(3) * 0.012, 1 + N(4) * 0.04);
    }

    /// <summary>Whether letters of this text are joined or stacked by their script, so that they must stay together.</summary>
    public static bool Joined(string text) => text.Any(c => c is >= '\u0600' and <= '\u08FF' or >= '\u0900' and <= '\u109F' or >= '\u1780' and <= '\u17FF' or >= '\uFB50' and <= '\uFEFC');

    /// <summary>The letters of a text, each with the marks that stand on it; a joined script is one piece.</summary>
    public static IReadOnlyList<string> Letters(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        if (Joined(text)) return new[] { text };
        var made = new List<string>();
        var each = StringInfo.GetTextElementEnumerator(text);
        while (each.MoveNext()) made.Add(each.GetTextElement());
        return made;
    }

    /// <summary>
    /// What is heard while the hand works: the stick taps the board where a stroke begins and scratches along it (a marker only
    /// rubs softly). Strokes made at the same time are heard once.
    /// </summary>
    public static IReadOnlyList<(double At, string Sound)> Sounds(IEnumerable<(double Start, double Seconds)> strokes, string tool)
    {
        if (tool is not ("chalk" or "pen")) return Array.Empty<(double, string)>();
        string rub = tool == "chalk" ? "scratch" : "marker";
        var made = new List<(double, string)>();
        double free = double.NegativeInfinity;
        int k = 0;
        foreach (var (start, seconds) in strokes.OrderBy(s => s.Start))
        {
            double end = start + seconds, at = Math.Max(start, free);
            if (end - at < 0.05) continue;
            if (tool == "chalk" && at - free > 0.02 || tool == "chalk" && free == double.NegativeInfinity) { made.Add((at, "chalk")); at += 0.05; }
            // One rub after another, none quite as long as the last.
            for (; at < end - 0.03; at += 0.13 + 0.07 * Noise(91, k++)) made.Add((at, rub));
            free = Math.Max(free, end);
        }
        return made;
    }
}
