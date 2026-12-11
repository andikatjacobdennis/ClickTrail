namespace ClickTrail.Core.Settings;

/// <summary>Overall look of the windows.</summary>
public enum UiStyle
{
    /// <summary>Windows 11 Fluent controls, follows <see cref="ThemePreference"/>.</summary>
    Modern,
    /// <summary>The compact classic toolbar (system colours, light only).</summary>
    Classic,
}

/// <summary>Light or dark colours for the modern style.</summary>
public enum ThemePreference
{
    /// <summary>Follow the Windows "app mode" setting, live.</summary>
    System,
    Light,
    Dark,
}

/// <summary>
/// Application settings: the original three recording options plus the added
/// click-highlight and appearance options. Persisted between runs by <see cref="JsonFileSettingsService"/>.
/// </summary>
public sealed record RecorderSettings
{
    public const int DefaultRecentScreenCaptureCount = 25;
    public const int MinRecentScreenCaptureCount = 1;
    public const int MaxRecentScreenCaptureCount = 999;

    /// <summary>Optional default file for Save (".zip" or ".md"). Null means "ask every time".</summary>
    public string? OutputLocation { get; init; }
    public bool EnableScreenCapture { get; init; } = true;
    public int RecentScreenCaptureCount { get; init; } = DefaultRecentScreenCaptureCount;
    public ClickVisualizationSettings Clicks { get; init; } = ClickVisualizationSettings.Defaults;
    public UiStyle Style { get; init; } = UiStyle.Modern;
    public ThemePreference Theme { get; init; } = ThemePreference.System;
    public RecordingOptions Recording { get; init; } = RecordingOptions.Defaults;
    public PrivacyOptions Privacy { get; init; } = PrivacyOptions.Defaults;
    public Video.VideoOptions Video { get; init; } = ClickTrail.Core.Video.VideoOptions.Defaults;
    /// <summary>A PNG shown above the title in saved documents (DOCX, PDF, web page, Markdown).</summary>
    public string? LogoPath { get; init; }
    /// <summary>Screenshots wider than this are shrunk when saving (0: keep them as they are).</summary>
    public int MaxImageWidth { get; init; }
    /// <summary>Screenshots in saved documents are JPEG with this quality (30–100), for much smaller files; 0 keeps PNG (sharpest).</summary>
    public int JpegQuality { get; init; }
    public MarkdownOptions Markdown { get; init; } = MarkdownOptions.Defaults;
    /// <summary>After each save, also copy the saved file (or folder) here, for example a shared or synced folder.</summary>
    public string? AfterSaveCopyFolder { get; init; }
    /// <summary>After each save, run this command; {file} is replaced by the saved file's path.</summary>
    public string? AfterSaveCommand { get; init; }
}

/// <summary>How notes look in Markdown.</summary>
public enum MarkdownNotes
{
    /// <summary>A quote: "> **Note:** text" (works everywhere).</summary>
    Quote,
    /// <summary>"> [!NOTE]" call-outs, shown as coloured boxes by code-hosting sites and many wikis.</summary>
    Alert,
    /// <summary>"!!! note" blocks, used by several static documentation-site generators.</summary>
    Admonition,
}

/// <summary>Markdown variants for documentation sites and wikis.</summary>
public sealed record MarkdownOptions
{
    /// <summary>A YAML header (title, author, date, steps) that static site generators read.</summary>
    public bool FrontMatter { get; init; }
    public MarkdownNotes Notes { get; init; } = MarkdownNotes.Quote;
    public static MarkdownOptions Defaults { get; } = new();
}

public interface ISettingsService
{
    RecorderSettings Current { get; }
    /// <summary>Validates and applies new settings. Returns validation errors; empty when applied.</summary>
    IReadOnlyList<string> TryUpdate(RecorderSettings settings);
    event EventHandler<RecorderSettings>? Changed;
}

public sealed class InMemorySettingsService : ISettingsService
{
    private RecorderSettings _current = new();
    public RecorderSettings Current => Volatile.Read(ref _current);
    public event EventHandler<RecorderSettings>? Changed;

    public IReadOnlyList<string> TryUpdate(RecorderSettings settings)
    {
        var errors = SettingsValidator.Validate(settings);
        if (errors.Count > 0) return errors;
        var normalized = settings with
        {
            OutputLocation = string.IsNullOrWhiteSpace(settings.OutputLocation) ? null : Path.GetFullPath(settings.OutputLocation.Trim()),
        };
        Volatile.Write(ref _current, normalized);
        Changed?.Invoke(this, normalized);
        return errors;
    }
}

public static class SettingsValidator
{
    public static IReadOnlyList<string> Validate(RecorderSettings s)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(s.Style)) errors.Add("The window style must be Modern or Classic.");
        if (!Enum.IsDefined(s.Theme)) errors.Add("The theme must be System, Light or Dark.");
        errors.AddRange((s.Clicks ?? ClickVisualizationSettings.Defaults).Validate());
        errors.AddRange((s.Recording ?? RecordingOptions.Defaults).Validate());
        errors.AddRange((s.Privacy ?? PrivacyOptions.Defaults).Validate());
        errors.AddRange((s.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults).Validate());
        if (!string.IsNullOrWhiteSpace(s.AfterSaveCopyFolder) && !Path.IsPathFullyQualified(s.AfterSaveCopyFolder.Trim()))
            errors.Add("The folder to copy saved files to must be a full path.");
        if (s.Markdown is { } md && !Enum.IsDefined(md.Notes)) errors.Add("Choose how notes look in Markdown.");
        if (s.MaxImageWidth is < 0 or > 16_384 || s.MaxImageWidth is > 0 and < 320)
            errors.Add("The largest screenshot width must be 0 (keep) or between 320 and 16384 pixels.");
        if (s.JpegQuality is not 0 and (< 30 or > 100))
            errors.Add("The JPEG quality must be between 30 and 100 (or JPEG turned off).");
        if (!string.IsNullOrWhiteSpace(s.LogoPath) && (!Path.IsPathFullyQualified(s.LogoPath) || !s.LogoPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            errors.Add("The logo must be a PNG file, given with its full path.");
        if (s.RecentScreenCaptureCount is < RecorderSettings.MinRecentScreenCaptureCount or > RecorderSettings.MaxRecentScreenCaptureCount)
            errors.Add($"The number of recent screen captures to store must be between {RecorderSettings.MinRecentScreenCaptureCount} and {RecorderSettings.MaxRecentScreenCaptureCount}.");

        if (!string.IsNullOrWhiteSpace(s.OutputLocation))
        {
            var path = s.OutputLocation.Trim();
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(path))
            {
                errors.Add("The output location must be a full path to a file, for example C:\\Users\\Me\\Documents\\Recording.zip.");
            }
            else
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is not (".zip" or ".md" or ".docx" or ".pdf" or ".html" or ".htm" or ".txt" or ".ctrail" or ".json" or ".mp4" or ".gif"))
                    errors.Add("The output location must end with .zip, .md, .docx, .pdf, .html, .txt, .ctrail, .json, .mp4 or .gif.");
                var name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    errors.Add("The output location does not contain a valid file name.");
                var dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    errors.Add("The folder for the output location does not exist.");
            }
        }
        return errors;
    }
}
