namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>What is wrong with drawing this scene by hand: which kinds of scene can be, and with what.</summary>
    private static IEnumerable<string> HandProblems(Scene s)
    {
        foreach (var problem in HandOverlays.Problems(s)) yield return problem;
        if (s.Kind == SceneKind.Math || s.Write is null && s.Board is null) yield break;
        var name = s.Kind == SceneKind.Diagram ? "diagram" : SceneFamilies.Of(s.Kind) is { DrawnByHand: true } family ? family.Name : null;
        if (name is null)
        {
            var others = SceneFamilies.All.Where(f => f.DrawnByHand).Select(f => f.Name).ToList();
            yield return $"\"write\" and \"board\" belong to scenes that a hand can draw: math, diagram, {string.Join(", ", others)}.";
        }
        else if (s.Write == "type") yield return $"\"write\": \"type\" belongs to maths scenes; a {name} scene is drawn with \"pen\", \"chalk\", \"brush\" or \"crayon\".";
        else if (s.Write is not null && !ByHand.Is(s.Write)) yield return $"\"write\": \"{s.Write}\" is not known: \"pen\", \"chalk\", \"brush\" or \"crayon\".";
        else if (s.Board is not null && s.Write is null) yield return $"\"board\" goes with \"write\" on a {name} scene: what is it drawn with (\"chalk\" on a chalkboard, \"pen\" on a whiteboard)?";
    }
}
