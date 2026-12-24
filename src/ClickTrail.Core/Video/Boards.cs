namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>
    /// Maths scenes: the working of the maths scene before stays on the board, and this scene's lines go on under it and in the
    /// next column, as a teacher fills a board, until a scene without this or a duster ("wipes") clears it.
    /// </summary>
    public bool SameBoard { get; set; }

    /// <summary>
    /// Maths scenes: the title, the notes and the numbers in handwriting, each letter a little different. Working that is
    /// written by hand has it without asking; false prints them.
    /// </summary>
    public bool? Handwriting { get; set; }
}

public sealed partial class LessonSchedule
{
    /// <summary>A maths scene written by hand: when the note beside a line is written, by the line (from 0).</summary>
    public IReadOnlyDictionary<int, (double Start, double Length)> NoteWriting { get; init; } = new Dictionary<int, (double, double)>();

    /// <summary>What is heard while a maths scene is written by hand: the stick taps and scratches, the marker rubs.</summary>
    public IReadOnlyList<(double At, string Sound)> HandSounds { get; init; } = Array.Empty<(double, string)>();
}

/// <summary>Boards that are written on: working that stays from one maths scene to the next, and how long the hand is busy.</summary>
public static class Boards
{
    /// <summary>The maths scene before a scene; -1 when there is none.</summary>
    private static int Before(VideoComposition c, int scene)
    {
        for (int i = scene - 1; i >= 0; i--) if (c.Scenes[i].Kind == SceneKind.Math) return i;
        return -1;
    }

    private static bool GoesOnAt(VideoComposition c, int scene) => scene >= 0 && scene < c.Scenes.Count && c.Scenes[scene] is { Kind: SceneKind.Math, SameBoard: true } && Before(c, scene) >= 0;

    /// <summary>Whether a scene goes on with the board of the scene right before it.</summary>
    public static bool GoesOn(VideoComposition c, int scene) => GoesOnAt(c, scene) && Before(c, scene) == scene - 1;

    /// <summary>The scenes that share a board with a scene, in order: from the one that begins it to the last that goes on with it.</summary>
    public static IReadOnlyList<int> Shared(VideoComposition c, int scene)
    {
        int first = scene;
        while (GoesOnAt(c, first)) first = Before(c, first);
        var made = new List<int> { first };
        for (int i = first + 1; i < c.Scenes.Count; i++)
        {
            if (c.Scenes[i].Kind != SceneKind.Math) continue;
            if (!c.Scenes[i].SameBoard) break;
            made.Add(i);
        }
        return made;
    }

    /// <summary>A scene that goes on with a board is written on the same one, with the same tool, when it says no other.</summary>
    internal static void Clean(VideoComposition c)
    {
        for (int i = 0; i < c.Scenes.Count; i++)
            if (GoesOnAt(c, i))
            {
                c.Scenes[i].Board ??= c.Scenes[Before(c, i)].Board;
                c.Scenes[i].Write ??= c.Scenes[Before(c, i)].Write;
            }
    }

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind != SceneKind.Math)
            {
                if (s.SameBoard) yield return $"Scene {i + 1}: \"sameBoard\" belongs to maths scenes: the working of the one before stays on the board.";
                if (s.Handwriting is not null) yield return $"Scene {i + 1}: \"handwriting\" belongs to maths scenes: their title, notes and numbers.";
                continue;
            }
            if (!s.SameBoard) continue;
            int before = Before(c, i);
            if (before < 0) yield return $"Scene {i + 1}: \"sameBoard\": there is no maths scene before this one whose working could stay.";
            else if (s.Board != c.Scenes[before].Board) yield return $"Scene {i + 1}: \"sameBoard\": scene {before + 1} has {(c.Scenes[before].Board is { } board ? $"the board \"{board}\"" : "no board")}, and this one {(s.Board is { } own ? $"\"{own}\"" : "none")}: leave \"board\" out here.";
            if (s.Transition == TransitionKind.Duster) yield return $"Scene {i + 1}: \"sameBoard\" keeps the working and the \"duster\" transition wipes it: leave one of them out.";
        }
    }

    /// <summary>Whether the words of a maths scene are in handwriting.</summary>
    public static bool InHand(Scene s) => s.Handwriting ?? ByHand.Is(s.Write);

    /// <summary>How long the note beside a line takes to be written by hand; 0 when it is printed or there is none.</summary>
    internal static double NoteSeconds(Scene s, MathLine line) => ByHand.Is(s.Write) && InHand(s) && line.Note is { Length: > 0 } note ? 0.1 + ByHand.Writing(note) : 0;

    /// <summary>What is heard of a hand that writes these lines and notes, a stroke for each sign and each word.</summary>
    internal static IReadOnlyList<(double At, string Sound)> Sounds(Scene s, IReadOnlyList<(double Start, double Length, int Marks)> lines, IEnumerable<(double Start, double Length, string Note)> notes)
    {
        if (!ByHand.Is(s.Write)) return Array.Empty<(double, string)>();
        var strokes = new List<(double, double)>();
        void Many(double start, double length, int count)
        {
            double step = length / Math.Max(1, count);
            for (int i = 0; i < count; i++) strokes.Add((start + i * step, step * 0.78));
        }
        foreach (var (start, length, marks) in lines) Many(start, length, Math.Max(1, marks));
        foreach (var (start, length, note) in notes) Many(start, length, Math.Max(1, note.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length));
        return ByHand.Sounds(strokes, s.Write!);
    }
}
