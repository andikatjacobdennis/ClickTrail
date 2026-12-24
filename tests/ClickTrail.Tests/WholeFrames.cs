using ClickTrail.Core.Video;

namespace ClickTrail.Tests;

/// <summary>Scenes last whole pictures: a scene that needs 4.95 seconds at 15 pictures a second lasts 75 of them, 5 seconds.</summary>
internal static class WholeFrames
{
    /// <summary>The first moment, from <paramref name="seconds"/> on, at which a picture of this video begins.</summary>
    public static double From(this CompositionTimeline t, double seconds)
    {
        double fps = t.Composition.Canvas.Fps;
        return Math.Ceiling(seconds * fps - 1e-6) / fps;
    }
}
