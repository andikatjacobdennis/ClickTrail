namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>
    /// Memory scenes: an object that nothing points to any more, from the stack, a static field or an object in use, is
    /// marked "unused" and fades by itself. No step has to leave it out of the heap.
    /// </summary>
    public bool FadeUnused { get; set; }
}

/// <summary>Which objects of a memory scene are still in use, and when the others go.</summary>
public static class MemoryLife
{
    /// <summary>How long an unused object is seen, marked, before it fades, and how long it fades.</summary>
    public const double MarkSeconds = 1.3, FadeSeconds = 0.6;

    /// <summary>The ids of the objects that can be reached from these variables and fields, straight or through other objects.</summary>
    public static HashSet<string> Used(IEnumerable<MemoryCell> from, IReadOnlyList<HeapObject> heap)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<MemoryCell>(from);
        while (open.Count > 0)
            if (open.Pop() is { IsReference: true, IsNull: false, Ref: { } id } && heap.FirstOrDefault(o => o.Id == id) is { } found && used.Add(id))
                foreach (var field in found.Fields) open.Push(field);
        return used;
    }

    /// <summary>
    /// The states of a scene with each object gone from the step in which nothing points to it any more. One that has
    /// just been made stays for its own step, so that it is seen at all. What is gone does not come back.
    /// </summary>
    public static IReadOnlyList<MemoryState> LetGo(IReadOnlyList<MemoryState> states)
    {
        HashSet<string> made = new(StringComparer.Ordinal), gone = new(StringComparer.Ordinal);
        var left = new List<MemoryState>();
        foreach (var state in states)
        {
            var heap = state.Heap.Where(o => !gone.Contains(o.Id)).ToList();
            var fresh = heap.Where(o => !made.Contains(o.Id)).ToList();
            var used = Used(state.Statics.Concat(state.Stack.SelectMany(f => f.Variables)).Concat(fresh.SelectMany(o => o.Fields)), heap);
            foreach (var o in fresh) { made.Add(o.Id); used.Add(o.Id); }
            foreach (var o in heap) if (!used.Contains(o.Id)) gone.Add(o.Id);
            left.Add(state with { Heap = heap.Where(o => used.Contains(o.Id)).ToList() });
        }
        return left;
    }

    /// <summary>Why an object that a step of the scene points at is not on its heap: words for the check, or nothing.</summary>
    public static string WhyGone(Scene s, IReadOnlyList<MemoryState> states, int step, string id)
    {
        if (!s.FadeUnused) return "";
        int last = Enumerable.Range(0, step).LastOrDefault(k => states[k].Heap.Any(o => o.Id == id), -1);
        return last < 0 ? "" : $": nothing pointed to it in step {last + 2}, so it is gone (\"fadeUnused\"). Keep a reference to it, or make a new object";
    }

    /// <summary>How long an unused object of a step is marked before it fades: less when the next step comes soon.</summary>
    public static double Marked(IReadOnlyList<double> steps, int step) =>
        step + 1 < steps.Count ? Math.Clamp(steps[step + 1] - steps[step] - FadeSeconds - 0.1, 0, MarkSeconds) : MarkSeconds;
}
