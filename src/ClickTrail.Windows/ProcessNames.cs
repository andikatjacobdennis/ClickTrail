using System.Diagnostics;

namespace ClickTrail.Windows;

/// <summary>
/// The program name of a running process, kept for a short while: clicks come many to a window, and finding a
/// process's name means going through every process on the computer.
/// </summary>
internal static class ProcessNames
{
    private static readonly object Gate = new();
    private static readonly Dictionary<int, (string? Name, long At)> Known = new();
    /// <summary>Short, because a number is given to a new process once the old one has ended.</summary>
    internal static readonly TimeSpan Keep = TimeSpan.FromSeconds(10);

    /// <summary>The name, or null when there is no such process (any more).</summary>
    public static string? Of(int processId)
    {
        long now = Stopwatch.GetTimestamp();
        lock (Gate)
            if (Known.TryGetValue(processId, out var known) && Stopwatch.GetElapsedTime(known.At, now) < Keep) return known.Name;
        string? name;
        try
        {
            using var process = Process.GetProcessById(processId);   // a handle: let go of it at once
            name = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { name = null; }
        lock (Gate)
        {
            if (Known.Count >= 256) Known.Clear();
            Known[processId] = (name, now);
        }
        return name;
    }

    internal static void Forget() { lock (Gate) Known.Clear(); }
}
