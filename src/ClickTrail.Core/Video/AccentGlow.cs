namespace ClickTrail.Core.Video;

public sealed partial class CanvasLayer
{
    /// <summary>A soft light round the *accent* words of titles and texts once they are in: 0 (none) to 1. Keep it for a dark background; 0.6 is plenty.</summary>
    public double AccentGlow { get; set; }
}

public sealed partial class Scene
{
    /// <summary>The light round this scene's *accent* words (0 to 1); left out: "canvas.accentGlow".</summary>
    public double? AccentGlow { get; set; }
}
