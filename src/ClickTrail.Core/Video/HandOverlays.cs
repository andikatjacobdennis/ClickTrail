namespace ClickTrail.Core.Video;

/// <summary>What a hand draws over a picture ("write" on an overlay): arrows, boxes, marks, labels and strokes.</summary>
public static class HandOverlays
{
    public static bool Can(OverlayType type) =>
        type is OverlayType.Arrow or OverlayType.Box or OverlayType.Highlight or OverlayType.Text or OverlayType.Callout or OverlayType.Draw;

    /// <summary>How long the hand takes over one, in seconds.</summary>
    public static double Takes(Overlay o) => o.Type switch
    {
        OverlayType.Arrow => 0.9,
        OverlayType.Box => 1.1,
        OverlayType.Highlight => 0.7,
        OverlayType.Text or OverlayType.Callout => 0.9 + ByHand.Writing(o.Text),
        _ => 0.35,
    };

    /// <summary>What is heard while the overlays of a scene are drawn.</summary>
    public static IReadOnlyList<(double At, string Sound)> Sounds(Scene s, HandTrack? hand)
    {
        var strokes = s.Overlays.Where(o => ByHand.Is(o.Write) && Can(o.Type) && o.Type != OverlayType.Draw).Select(o => (o.Write, o.Start, Seconds: Takes(o)))
            .Concat((hand?.Strokes ?? Array.Empty<PlacedStroke>()).Where(p => ByHand.Is(p.Overlay.Write)).Select(p => (p.Overlay.Write, p.Start, p.Stroke.Seconds)));
        return strokes.GroupBy(p => p.Write!).SelectMany(g => ByHand.Sounds(g.Select(p => (p.Start, p.Seconds)), g.Key)).OrderBy(p => p.At).ToList();
    }

    internal static IEnumerable<string> Problems(Scene s)
    {
        for (int k = 0; k < s.Overlays.Count; k++)
        {
            var o = s.Overlays[k];
            if (o.Write is null) continue;
            if (!Can(o.Type)) yield return $"overlay {k + 1}: \"write\" belongs to an arrow, a box, a highlight, a text, a callout or a \"draw\", not to a {o.Type.ToString().ToLowerInvariant()}.";
            else if (!ByHand.Is(o.Write)) yield return $"overlay {k + 1}: \"write\": \"{o.Write}\" is not known: \"pen\", \"chalk\", \"brush\" or \"crayon\".";
        }
    }
}
