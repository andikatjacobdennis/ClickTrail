using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace ClickTrail.Core.Video;

/// <summary>What a scene is planned with: the narration's words and their times, and the shape of the frame.</summary>
/// <param name="Words">The narration's words, with when each is said (seconds into the scene); markers go with them.</param>
/// <param name="Sentences">When each sentence starts.</param>
/// <param name="Voice">When the voice starts.</param>
/// <param name="Previous">The scene before.</param>
/// <param name="Aspect">The frame's width over its height.</param>
public sealed record PlanInput(IReadOnlyList<TimedWord> Words, IReadOnlyList<double> Sentences, double Voice = 0, Scene? Previous = null, double Aspect = 16.0 / 9)
{
    public static readonly PlanInput Silent = new(Array.Empty<TimedWord>(), Array.Empty<double>());

    /// <summary>An upright frame (a short): things are placed one under another.</summary>
    public bool Tall => Aspect < 0.95;

    /// <summary>How the video writes its numbers (canvas.numbers).</summary>
    public NumberStyle Numbers { get; init; } = NumberStyle.Plain;

    /// <summary>When a moment is, or null when it has none (or its word is not said).</summary>
    public double? At(Moment? moment) => LessonSchedule.Time(moment, Words);

    /// <summary>When a phrase starts to be said.</summary>
    public double? Said(string? phrase, int occurrence = 1) => string.IsNullOrWhiteSpace(phrase) ? null : LessonSchedule.WordTime(Words, phrase, occurrence);

    /// <summary>
    /// When each step starts: at its own moment; else with its sentence (the first sentence is said over the start, so step
    /// N comes with sentence N + 1); else after the step before it. No step starts before the one before it is done.
    /// </summary>
    /// <param name="given">Each step's own moment, or null.</param>
    /// <param name="takes">How long each step's movement takes (0.8 s without it).</param>
    /// <param name="first">Which sentence the first step comes with (1: the second sentence).</param>
    /// <param name="start">When the first step comes in a scene without words.</param>
    /// <param name="gap">The rest between two steps that no words time.</param>
    public double[] Steps(IReadOnlyList<Moment?> given, IReadOnlyList<double>? takes = null, int first = 1, double start = 1.0, double gap = 1.2)
    {
        var times = new double[given.Count];
        for (int k = 0; k < times.Length; k++)
        {
            double? own = At(given[k]);
            double ready = k == 0 ? 0 : times[k - 1] + (takes is null ? 0.8 : takes[k - 1]);
            double at = own ?? (first + k < Sentences.Count ? Sentences[first + k] : k == 0 ? Math.Max(start, Sentences.Count > 0 ? Sentences[^1] + 0.6 : 0) : ready + gap);
            times[k] = k == 0 ? Math.Max(0, at) : Math.Max(at, own is null ? ready : times[k - 1] + 0.05);
        }
        return times;
    }
}

/// <summary>A scene worked out against its narration: when things happen, what is heard, and when the last of it is done.</summary>
public abstract class ScenePlan
{
    /// <summary>When each step starts (seconds into the scene).</summary>
    public IReadOnlyList<double> Steps { get; init; } = Array.Empty<double>();
    /// <summary>When a key is heard: what is typed.</summary>
    public IReadOnlyList<double> Keys { get; init; } = Array.Empty<double>();
    public IReadOnlyList<(double At, KeyKind Kind)> OtherKeys { get; init; } = Array.Empty<(double, KeyKind)>();
    /// <summary>Sounds of its own, by their names (see <see cref="SoundEffects.Names"/>), heard when "voice.effects" is on.</summary>
    public IReadOnlyList<(double At, string Sound)> Sounds { get; init; } = Array.Empty<(double, string)>();
    /// <summary>What the author should know that only shows once it is worked out ("two boxes overlap").</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>When the last of it has happened.</summary>
    public double End { get; init; }
    /// <summary>The moment that shows it best, for a thumbnail or a slide.</summary>
    public virtual double Poster => End;
}

/// <summary>A file a scene names: what it is, its path, and how to change the path.</summary>
public delegate void NameFile(NamedFileKind kind, string what, string? path, Action<string> set);

/// <summary>
/// A kind of scene kept in one place: the part of the scene that holds it, its checks, its plan against the narration, its
/// words and files, and its page of the guide. <see cref="SceneFamilies.All"/> lists them; everything else that has to know
/// about scenes asks there.
/// </summary>
public abstract class SceneFamily
{
    public abstract SceneKind Kind { get; }
    /// <summary>The kind's name, which is also the name of the scene's part that holds what it shows ("history").</summary>
    public string Name => Kind.ToString().ToLowerInvariant();
    /// <summary>What it shows, in one line of the guide.</summary>
    public abstract string Summary { get; }
    /// <summary>Its page of the guide: how to write one.</summary>
    public abstract string Guide { get; }
    /// <summary>The smallest one that works, as JSON: said when the scene has none ("a history scene needs …").</summary>
    public abstract string Example { get; }

    /// <summary>The scene's part that holds it, or null.</summary>
    public abstract object? Part(Scene s);
    /// <summary>What is wrong with it (the part is there).</summary>
    public abstract IEnumerable<string> Problems(Scene s);
    public abstract ScenePlan Plan(Scene s, PlanInput input);
    /// <summary>Its words, for the check of spellings (never code).</summary>
    public virtual IEnumerable<string?> Words(Scene s) => Array.Empty<string?>();
    public virtual void Files(Scene s, NameFile name) { }
    /// <summary>What it shows, said in words for viewers who cannot see it; null when there is nothing to add to the narration.</summary>
    public virtual string? Describe(Scene s) => null;
    /// <summary>Whether it can be drawn by hand ("write": "chalk") on a "board".</summary>
    public virtual bool DrawnByHand => false;
}

/// <summary>A kind of scene whose part is a <typeparamref name="T"/>.</summary>
public abstract class SceneFamily<T> : SceneFamily where T : class
{
    protected abstract T? In(Scene s);
    protected abstract IEnumerable<string> Problems(T part, Scene s);
    protected abstract ScenePlan Plan(T part, Scene s, PlanInput input);
    protected virtual IEnumerable<string?> Words(T part) => Array.Empty<string?>();
    protected virtual void Files(T part, NameFile name) { }
    protected virtual string? Describe(T part, Scene s) => null;

    public sealed override object? Part(Scene s) => In(s);
    public sealed override IEnumerable<string> Problems(Scene s) => In(s) is { } part ? Problems(part, s) : Array.Empty<string>();
    /// <summary>
    /// Its plan. A scene is planned before its author is told what is wrong with it (the check and the editor show both),
    /// so one with a problem has nothing to show yet: no kind has to guard its plan against what its checks refuse.
    /// </summary>
    public sealed override ScenePlan Plan(Scene s, PlanInput input) => In(s) is { } part && !Problems(part, s).Any() ? Plan(part, s, input) : new FigurePlan(new FigureSheet());
    public sealed override IEnumerable<string?> Words(Scene s) => In(s) is { } part ? Words(part) : Array.Empty<string?>();
    public sealed override void Files(Scene s, NameFile name) { if (In(s) is { } part) Files(part, name); }
    public sealed override string? Describe(Scene s) => In(s) is { } part && !Problems(part, s).Any() ? Describe(part, s) : null;
}

/// <summary>Every kind of scene that is kept in one place.</summary>
public static class SceneFamilies
{
    /// <summary>One line for each kind.</summary>
    public static IReadOnlyList<SceneFamily> All { get; } = new SceneFamily[]
    {
        new BitsFamily(),
        new PipelineFamily(),
        new ServicesFamily(),
        new DashboardFamily(),
        new EditorFamily(),
        new HistoryFamily(),
        new TableFamily(),
        new NetworkFamily(),
        new LanesFamily(),
        new CacheFamily(),
        new ChemistryFamily(),
        new LogicFamily(),
        new GeometryFamily(),
        new AutomatonFamily(),
        new SolidFamily(),
    };

    private static readonly Dictionary<SceneKind, SceneFamily> ByKind = All.ToDictionary(f => f.Kind);

    public static SceneFamily? Of(SceneKind kind) => ByKind.GetValueOrDefault(kind);

    /// <summary>A scene's checks: its part is there, is not there on another kind, its moments can be, and what the kind says itself.</summary>
    internal static IEnumerable<string> Problems(Scene s, string at)
    {
        foreach (var family in All)
        {
            var part = family.Part(s);
            if (part is null)
            {
                if (s.Kind == family.Kind) yield return $"{at}: a {family.Name} scene needs \"{family.Name}\": {family.Summary.TrimEnd('.')} ({family.Example}).";
                continue;
            }
            if (s.Kind != family.Kind) { yield return $"{at}: \"{family.Name}\" belongs to {family.Name} scenes (\"kind\": \"{family.Name}\")."; continue; }
            foreach (var problem in family.Problems(s)) yield return $"{at}: {problem}";
            foreach (var moment in Moments.Of(part))
                if (VideoComposition.MomentProblem(moment, $"{at}: a moment in \"{family.Name}\"") is { } wrong) yield return wrong;
        }
    }

    /// <summary>Fills the gaps JSON's null leaves in every kind's part (see <see cref="NullGaps"/>).</summary>
    internal static void Clean(Scene s)
    {
        foreach (var family in All) NullGaps.Fill(family.Part(s));
    }
}

/// <summary>
/// JSON may say null, or leave a null in a list, where a value is expected. This puts the usual value back in every such
/// gap of an object and of everything in it, so nothing further on has to guard against them.
/// </summary>
internal static class NullGaps
{
    private sealed record Place(PropertyInfo Property, bool MayBeNull);
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<Place>> Known = new();
    private static readonly ConcurrentDictionary<Type, object?> Fresh = new();

    public static void Fill(object? root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<object>();
        if (root is not null) waiting.Push(root);
        while (waiting.Count > 0)
        {
            var at = waiting.Pop();
            if (at is string || at.GetType().IsValueType || !seen.Add(at)) continue;
            if (at is IDictionary map)
            {
                foreach (var key in map.Keys.Cast<object>().Where(k => map[k] is null).ToList()) map.Remove(key);
                foreach (var v in map.Values) if (v is not null) waiting.Push(v);
                continue;
            }
            if (at is IList list)
            {
                if (!list.IsFixedSize)
                    for (int i = list.Count - 1; i >= 0; i--) if (list[i] is null) list.RemoveAt(i);
                if (at.GetType() is { IsArray: true } a && a.GetElementType()!.IsPrimitive) continue;
                foreach (var v in list) if (v is not null) waiting.Push(v);
                continue;
            }
            var type = at.GetType();
            if (type.Namespace != typeof(Moment).Namespace) continue;
            foreach (var place in Known.GetOrAdd(type, Places))
            {
                var value = place.Property.GetValue(at);
                if (value is null && !place.MayBeNull && Usual(type) is { } usual && place.Property.GetValue(usual) is { } filled)
                    // A list or an object of its own, never the one kept as the pattern.
                    place.Property.SetValue(at, value = filled is string ? filled : Activator.CreateInstance(filled.GetType()));
                if (value is not null) waiting.Push(value);
            }
        }
    }

    private static object? Usual(Type type) => Fresh.GetOrAdd(type, t => t.GetConstructor(Type.EmptyTypes) is null ? null : Activator.CreateInstance(t));

    private static IReadOnlyList<Place> Places(Type type)
    {
        var context = new NullabilityInfoContext();
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p is { CanRead: true, CanWrite: true } && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType)
            .Select(p => new Place(p, context.Create(p).WriteState != NullabilityState.NotNull)).ToList();
    }
}
