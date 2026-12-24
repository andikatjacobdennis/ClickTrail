using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace ClickTrail.Core.Video;

/// <summary>Every moment written anywhere in a scene, for checks that look at all of them.</summary>
public static class Moments
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Known = new();

    public static IEnumerable<Moment> Of(object? root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<object>();
        if (root is not null) waiting.Push(root);
        while (waiting.Count > 0)
        {
            var at = waiting.Pop();
            if (at is Moment m) { yield return m; continue; }
            if (at is string || !seen.Add(at)) continue;
            if (at is IDictionary map) { foreach (var v in map.Values) if (v is not null) waiting.Push(v); continue; }
            if (at is IEnumerable list)
            {
                // Lists of numbers and words have no moments in them.
                if (at.GetType() is { IsArray: true } a && a.GetElementType()!.IsPrimitive) continue;
                foreach (var v in list) if (v is not null && !v.GetType().IsPrimitive && v is not string) waiting.Push(v);
                continue;
            }
            if (at.GetType().Namespace != typeof(Moment).Namespace) continue;
            foreach (var p in Known.GetOrAdd(at.GetType(), t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsPrimitive && !p.PropertyType.IsEnum && p.PropertyType != typeof(string)
                                     && Nullable.GetUnderlyingType(p.PropertyType) is null).ToArray()))
                if (p.GetValue(at) is { } v) waiting.Push(v);
        }
    }
}

/// <summary>
/// Hit-stops: the picture holds for a moment on a strong word or beat, then catches up, so nothing after it is late. The
/// voice goes on.
/// </summary>
public static class HitStops
{
    /// <summary>The most in one video: more of them stop being strong.</summary>
    public const int Most = 5;

    /// <summary>How long the picture takes to catch up afterwards.</summary>
    private const double CatchUp = 0.45;

    /// <summary>A scene's hit-stops in the viewer's time; null without any.</summary>
    internal static IReadOnlyList<(double At, double Seconds)>? Plan(Scene s, HeardWords heard, SceneClock? clock)
    {
        if (s.HitStops is not { Count: > 0 } hits) return null;
        var list = new List<(double At, double Seconds)>();
        foreach (var h in hits)
            if (LessonSchedule.Time(h.At, heard) is { } at) list.Add((clock?.Seen(at) ?? at, Math.Clamp(h.Seconds, 0.05, 0.4)));
        list.Sort();
        return list;
    }

    /// <summary>The time the picture shows at <paramref name="seen"/>.</summary>
    internal static double Held(IReadOnlyList<(double At, double Seconds)> hits, double seen)
    {
        foreach (var (at, seconds) in hits)
        {
            if (seen < at) break;
            if (seen < at + seconds) return at;
            // What it is behind melts away: quickly at first, softly at the end.
            double since = seen - at - seconds;
            if (since < CatchUp) seen -= seconds * Math.Pow(1 - since / CatchUp, 2);
        }
        return seen;
    }
}
