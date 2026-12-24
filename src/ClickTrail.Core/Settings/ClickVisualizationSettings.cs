using System.Globalization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>
/// Click visualization options. Live indicators (on-screen ripples), the cursor halo and saved screenshot
/// annotations are independent: turning animations off never removes the static markers from screenshots.
/// </summary>
public sealed record ClickVisualizationSettings
{
    public const double DefaultSize = 32;
    public const double MinSize = 16, MaxSize = 96;
    public const string DefaultColor = "#FFD400";
    public const double DefaultOpacity = 0.45;
    public const double MinOpacity = 0.1, MaxOpacity = 1.0;
    public const int DefaultAnimationMs = 400;
    public const int MinAnimationMs = 100, MaxAnimationMs = 2000;

    public bool ShowLiveIndicators { get; init; } = true;
    public bool ShowCursorHalo { get; init; }
    public bool AnnotateScreenshots { get; init; } = true;
    /// <summary>Marker diameter in device-independent units (scaled by each monitor's DPI).</summary>
    public double Size { get; init; } = DefaultSize;
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; init; } = DefaultColor;
    /// <summary>Fill opacity of the marker (the outline stays more opaque so the shape is always visible).</summary>
    public double Opacity { get; init; } = DefaultOpacity;
    public int AnimationMs { get; init; } = DefaultAnimationMs;

    public static ClickVisualizationSettings Defaults { get; } = new();

    /// <summary>Parses <see cref="Color"/> into (R, G, B); falls back to the default yellow when invalid.</summary>
    public (byte R, byte G, byte B) Rgb => TryParseColor(Color, out var c) ? c : ((byte)0xFF, (byte)0xD4, (byte)0x00);

    public static bool TryParseColor(string? text, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
        rgb = ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public IEnumerable<string> Validate()
    {
        if (Size is < MinSize or > MaxSize || double.IsNaN(Size))
            yield return T($"The click marker size must be between {MinSize:0} and {MaxSize:0}.");
        if (!TryParseColor(Color, out _))
            yield return T("The click marker colour must be written as #RRGGBB, for example #FFD400.");
        if (Opacity is < MinOpacity or > MaxOpacity || double.IsNaN(Opacity))
            yield return T($"The click marker opacity must be between {MinOpacity * 100:0}% and {MaxOpacity * 100:0}%.");
        if (AnimationMs is < MinAnimationMs or > MaxAnimationMs)
            yield return T($"The animation duration must be between {MinAnimationMs} and {MaxAnimationMs} milliseconds.");
    }
}
