using System.Text;

namespace ClickTrail.Export;

/// <summary>Safe, deterministic names for exported files and folders.</summary>
public static class ExportNaming
{
    public const string ScreenshotFolder = "screenshots";
    private const int MaxNameLength = 100;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string DefaultRecordingName(DateTimeOffset startedAt) =>
        "Recording_" + startedAt.ToString("yyyyMMdd_HHmm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Screenshot path relative to the Markdown file, always with forward slashes.</summary>
    public static string ScreenshotRelativePath(int stepNumber, string extension = ".png") =>
        $"{ScreenshotFolder}/{ScreenshotFileName(stepNumber, extension)}";

    /// <param name="extension">".png", ".jpg" or ".webp" (see <see cref="ExportImages.Extension"/>).</param>
    public static string ScreenshotFileName(int stepNumber, string extension = ".png") =>
        (stepNumber == 0 ? "logo" : $"step-{stepNumber:D4}") + (extension is ".jpg" or ".webp" ? extension : ".png");

    /// <summary>
    /// Produces a file-system-safe name: no path separators, invalid or control characters, reserved device names,
    /// or trailing dots/spaces. Never returns an empty string, "." or "..".
    /// </summary>
    public static string SafeName(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name ?? "")
        {
            if (char.IsControl(c) || invalid.Contains(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
                sb.Append('_');
            else
                // A fixed space of a French title looks like a usual one, and nobody could type it.
                sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
        }
        var s = sb.ToString().Trim().TrimEnd('.', ' ').TrimStart('.');
        if (s.Length > MaxNameLength) s = s[..MaxNameLength].TrimEnd('.', ' ');
        if (s.Length == 0) s = "Recording";
        var stem = s.Split('.')[0];
        if (Reserved.Contains(stem)) s = "_" + s;
        return s;
    }

    /// <summary>Returns <paramref name="child"/> if it is inside <paramref name="root"/>; throws otherwise.</summary>
    public static string EnsureInside(string root, string child)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullChild = Path.GetFullPath(child);
        if (!fullChild.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to write outside the export folder.");
        return fullChild;
    }
}
