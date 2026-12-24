using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>What the parts of a video are called in the editor. In the file they keep the names of its format, which are the same in every language.</summary>
public static class PartNames
{
    public static string Of(SceneKind kind) => kind switch
    {
        SceneKind.Step => T("Screen"), SceneKind.Card => T("Card"), SceneKind.Image => T("Image"), SceneKind.Code => T("Code"), SceneKind.Diagram => T("Diagram"),
        SceneKind.Terminal => T("Terminal"), SceneKind.Memory => T("Memory"), SceneKind.Math => T("Math"), SceneKind.Chart => T("Chart"), SceneKind.Structure => T("Structure"),
        SceneKind.Plot => T("Plot"), SceneKind.Game => T("Game"), SceneKind.Stage => T("Stage"), SceneKind.Layers => T("Layers"), SceneKind.Flow => T("Flow"), SceneKind.Bits => T("Bits"),
        SceneKind.Pipeline => T("Pipeline"), SceneKind.Services => T("Services"), SceneKind.Dashboard => T("Dashboard"), SceneKind.Editor => T("Editor"), SceneKind.History => T("History"),
        SceneKind.Table => T("Table"), SceneKind.Network => T("Network"), SceneKind.Lanes => T("Lanes"), SceneKind.Cache => T("Cache"), SceneKind.Chemistry => T("Chemistry"),
        SceneKind.Logic => T("Logic"), SceneKind.Geometry => T("Geometry"), SceneKind.Automaton => T("State machine"), SceneKind.Solid => T("3D"), SceneKind.Footage => T("Footage"),
        _ => kind.ToString(),
    };

    public static string Of(OverlayType type) => type switch
    {
        OverlayType.Box => T("Box"), OverlayType.Highlight => T("Highlight"), OverlayType.Arrow => T("Arrow"), OverlayType.Spotlight => T("Spotlight"), OverlayType.Blur => T("Blur"),
        OverlayType.Text => T("Text"), OverlayType.Callout => T("Callout"), OverlayType.Ripple => T("Ripple"), OverlayType.Pointer => T("Pointer"), OverlayType.Keys => T("Keys"),
        OverlayType.Image => T("Image"), OverlayType.Typing => T("Typing"), OverlayType.Draw => T("Drawn line"), OverlayType.Countdown => T("Countdown"), OverlayType.Smoke => T("Smoke"),
        OverlayType.Cover => T("Hidden place"), OverlayType.Magnifier => T("Magnifier"), _ => type.ToString(),
    };

    public static string Of(ElementType type) => type switch
    {
        ElementType.Text => T("Text"), ElementType.Bubble => T("Speech bubble"), ElementType.Badge => T("Badge"), ElementType.Chips => T("Short labels"), ElementType.Panel => T("Panel"),
        ElementType.Icon => T("Icon"), ElementType.Counter => T("Counter"), ElementType.Timer => T("Timer"), ElementType.Meter => T("Meter"), ElementType.Shape => T("Shape"),
        ElementType.Image => T("Image"), ElementType.Compare => T("Before and after"), ElementType.LowerThird => T("Lower third"), ElementType.Reminder => T("Reminder"),
        ElementType.Sticker => T("Sticker"), ElementType.Logo => T("Logo"), ElementType.Particles => T("Particles"), ElementType.Adjust => T("Colour change"), ElementType.Bodies => T("Falling shapes"),
        ElementType.Rope => T("Rope"), ElementType.Flag => T("Flag"), ElementType.Drawing => T("Drawing"), _ => type.ToString(),
    };
}
