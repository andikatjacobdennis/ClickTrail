using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A number and what it is counted in, set as they should be: "5 cm" with a narrow space that never breaks, "90°" and "20%" without one.</summary>
public static partial class Units
{
    /// <summary>A space that is narrower than between words, and that keeps the unit on the number's line.</summary>
    public const char Narrow = '\u202F';

    /// <summary>Signs that stand close to their number.</summary>
    private static bool Close(string unit) => unit[0] is '°' or '%' or '‰' or '′' or '″' or '\'' or '"' && unit is not ("°C" or "°F");

    /// <summary>The number with its unit behind it; the number alone without one.</summary>
    public static string After(string number, string? unit) =>
        string.IsNullOrWhiteSpace(unit) ? number : unit.Trim() is var u && Close(u) ? number + u : number + Narrow + u;

    /// <summary>A number with no more places after its mark than it needs, and at most so many.</summary>
    public static string Number(double value, int most, NumberStyle numbers)
    {
        int places = 0;
        double rounded = Math.Round(value, Math.Clamp(most, 0, 10));
        while (places < most && Math.Abs(rounded * Math.Pow(10, places) - Math.Round(rounded * Math.Pow(10, places))) > 1e-6 * Math.Max(1, Math.Abs(rounded))) places++;
        return numbers.Write(rounded, places);
    }

    /// <summary>The unit of an area: "cm" becomes "cm²".</summary>
    public static string? Squared(string? unit) => string.IsNullOrWhiteSpace(unit) ? null : unit.Trim() + "²";

    // Units that are not words of their own. "in", "a" and "at" are, so inches, years and the like are not here.
    private const string Known = "ns|µs|μs|ms|s|min|h|nm|µm|μm|mm|cm|dm|m|km|mm²|cm²|m²|km²|cm³|m³|mg|g|kg|t|ml|mL|cl|l|L|bit|kbit|Mbit|Gbit|B|kB|KB|MB|GB|TB|PB|KiB|MiB|GiB|TiB|Hz|kHz|MHz|GHz"
        + "|V|mV|kV|A|mA|W|mW|kW|MW|GW|Wh|kWh|MWh|Ω|kΩ|N|kN|J|kJ|MJ|cal|kcal|Pa|hPa|kPa|bar|mbar|K|°C|°F|mol|cd|lm|lx|dB|px|pt|em|fps|rpm|km/h|m/s|m/s²|kbit/s|Mbit/s|Gbit/s|MB/s|GB/s|%|‰|€|₹|£|kr";

    /// <summary>A number with a unit behind it, with or without a space.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_.,/:\\#-])\d+(?:[.,\u00A0\u202F’']\d+)*(?<space>[ \u00A0\u202F]?)(?<unit>ms|µs|μs|ns|kB|KB|MB|GB|TB|KiB|MiB|GiB|km|cm|mm|kg|mg|ml|Hz|kHz|MHz|GHz|kW|kWh|fps|px|%)(?![\p{L}\p{N}_/])", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    internal static partial Regex Written();

    [GeneratedRegex(@"(?<=\d)[ \u00A0](?=(?:" + Known + @")(?![\p{L}\p{N}_’']))", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Gap();

    /// <summary>A text with the space before each unit narrow, so that "10 ms" is read as one and never parted at a line's end. As long as before.</summary>
    public static string Spaced(string text)
    {
        // Nearly every text has no digit before a space: told without the search.
        for (int i = 1; i < text.Length; i++)
            if (text[i] is ' ' or '\u00A0' && char.IsAsciiDigit(text[i - 1])) return Closer(text);
        return text;
    }

    private static string Closer(string text) => Text.PatternTime.Twice(() => Gap().Replace(text, "\u202F"), () => text);
}
