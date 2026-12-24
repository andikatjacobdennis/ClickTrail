namespace ClickTrail.Core.Video;

public sealed partial class CanvasLayer
{
    /// <summary>
    /// A soft light around the marked lines of code scenes ("highlightLines" and "focus"). Off unless asked for, or on
    /// with the "lively" style; a scene's own "codeGlow" says otherwise.
    /// </summary>
    public bool CodeGlow { get; set; }
}

public sealed partial class Scene
{
    /// <summary>Code scenes: a soft light around the marked lines (true) or none (false), whatever the canvas says.</summary>
    public bool? CodeGlow { get; set; }
    /// <summary>Code scenes with "wrong": the design rule the two windows show ("A class has one job"), as a heading over both.</summary>
    public string? Rule { get; set; }
}
