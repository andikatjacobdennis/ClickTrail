using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Shader files of the author's own over the whole picture: as an effect, and as the change to the next scene.</summary>
public sealed partial class CompositionRenderer
{
    private OwnShaders.FlatNow TellShader(double time, double share, double much, Color? own)
    {
        var inks = InksOf(Color.FromRgb(Paper.R, Paper.G, Paper.B));
        (double R, double G, double B) Screen(string name) { var (r, g, b) = FigureInks.Parts(inks.Hex(name)); return (r / 255.0, g / 255.0, b / 255.0); }
        static (double, double, double) Of(Color c) => (c.R / 255.0, c.G / 255.0, c.B / 255.0);
        return new OwnShaders.FlatNow(time, U, share, Screen("back"), Screen("ink"), Of(Accent), own is { } c ? Of(c) : Of(Accent), Screen) { Much = much };
    }

    /// <summary>What lies under an effect, changed by a shader file.</summary>
    private BitmapSource Shaded(Under under, SceneNow now, PlannedElement p, double much, Color? colour)
    {
        var e = p.Element;
        double Number(string name)
        {
            foreach (var called in ShaderFile.Called(name)) if (p.Motion.Named(called, now.T) is { } moved) return moved;
            return ShaderFile.Usual(e.Shader!, e.Settings, name);
        }
        if (SolidOwn.From(e.Shader!, Number) is not { } own) return under.Picture;
        // It goes on while the action is frozen; one that does not ask for the time is the same in every frame.
        double time = own.Shader.Moves ? Math.Round(now.Seen, 4) : 0;
        much = Math.Round(Math.Min(1, much), 4);
        string recipe = FormattableString.Invariant($"shader|{own.Signature}|{time:R}|{much:R}|{_width}x{_height}|{U:R}|{HexOf(Accent)}|{HexOf(Color.FromRgb(Paper.R, Paper.G, Paper.B))}|{colour}");
        return Worked(under, "adjust " + ItemName(now, p), recipe, pixels => OwnShaders.Effect(pixels, _width, _height, own, TellShader(time, 1, much, colour)));
    }

    /// <summary>One scene on its way into the next, by a shader file.</summary>
    private byte[] ChangedByShader(byte[] before, byte[] after, Scene to, double t, double seconds) =>
        SolidOwn.From(to.TransitionShader!) is { } own ? OwnShaders.Change(before, after, _width, _height, own, TellShader(Math.Round(t * seconds, 4), Math.Round(VideoPlan.Ease(t), 5), 1, null)) : t < 0.5 ? before : after;
}
