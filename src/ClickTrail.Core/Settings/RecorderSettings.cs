using static ClickTrail.Core.Text.AppWords;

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
    /// <summary>The language of the windows, for example "de"; null for that of the system. It is taken when ClickTrail starts.</summary>
    public string? Language { get; init; }
    /// <summary>The language that new guides are written in, for example "de"; null for the language of the windows.</summary>
    public string? GuideLanguage { get; init; }

    /// <summary>The language that a new guide gets: the chosen one as far as there are words for it, or null for English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LanguageOfGuides => (GuideLanguage is null ? Text.AppWords.Words : Text.LanguageWords.Of(GuideLanguage)) is { IsEnglish: false } words ? words.Language : null;
    public RecordingOptions Recording { get; init; } = RecordingOptions.Defaults;
    public PrivacyOptions Privacy { get; init; } = PrivacyOptions.Defaults;
    public Video.VideoOptions Video { get; init; } = ClickTrail.Core.Video.VideoOptions.Defaults;
    /// <summary>A PNG shown above the title in saved documents (DOCX, PDF, web page, Markdown).</summary>
    public string? LogoPath { get; init; }
    /// <summary>Screenshots wider than this are shrunk when saving (0: keep them as they are).</summary>
    public int MaxImageWidth { get; init; }
    /// <summary>Screenshots in saved documents are JPEG with this quality (30–100), for much smaller files; 0 keeps PNG (sharpest).</summary>
    public int JpegQuality { get; init; }
    /// <summary>Screenshots in saved web pages, Markdown and wiki pages are WebP: exactly as sharp as PNG in less than half of the room.</summary>
    public bool WebPImages { get; init; }
    public MarkdownOptions Markdown { get; init; } = MarkdownOptions.Defaults;
    /// <summary>How saved documents look: colours, letters, cover, header and footer (DOCX, PDF and web pages).</summary>
    public DocumentLook Look { get; init; } = DocumentLook.Plain;
    /// <summary>After each save, also copy the saved file (or folder) here, for example a shared or synced folder.</summary>
    public string? AfterSaveCopyFolder { get; init; }
    /// <summary>After each save, run this command; {file} is replaced by the saved file's path.</summary>
    public string? AfterSaveCommand { get; init; }
    /// <summary>The folder with the steps kept for other guides, for example one that a team shares; null for ClickTrail's own.</summary>
    public string? StepLibrary { get; init; }
    /// <summary>The program that opens a screenshot to change it there; null for the one the system uses for pictures.</summary>
    public string? ImageEditor { get; init; }
    /// <summary>
    /// Keys chosen for commands in ClickTrail's windows: the command's name ("main.save", "editor.split") and its keys ("Ctrl+B", several with " or "
    /// between them, empty for none). A command that is not here has its usual keys.
    /// </summary>
    public IReadOnlyDictionary<string, string> Keys { get => _keys; init => _keys = ChosenKeys.Of(value); }
    private readonly ChosenKeys _keys = ChosenKeys.None;
    /// <summary>The optional language model for rewriting and translating texts; off unless turned on. Its key is kept elsewhere.</summary>
    public TextHelperOptions TextHelper { get; init; } = TextHelperOptions.Defaults;
}

/// <summary>Keys chosen for commands. Two with the same keys are equal, so settings can be compared after they were read again.</summary>
internal sealed class ChosenKeys(IDictionary<string, string> keys) : System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(keys)
{
    public static ChosenKeys None { get; } = new(new Dictionary<string, string>());
    public static ChosenKeys Of(IReadOnlyDictionary<string, string>? keys) =>
        keys is ChosenKeys same ? same : keys is null || keys.Count == 0 ? None : new(keys.ToDictionary(k => k.Key, k => k.Value));

    public override bool Equals(object? obj) =>
        obj is ChosenKeys other && Count == other.Count && this.All(k => other.TryGetValue(k.Key, out var value) && value == k.Value);
    public override int GetHashCode() => this.Aggregate(Count, (sum, k) => sum + HashCode.Combine(k.Key, k.Value));   // in any order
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

/// <summary>The two families of wiki text.</summary>
public enum WikiMarkup
{
    /// <summary>"== Heading ==", '''bold''' and [[File:picture.png]].</summary>
    Equals,
    /// <summary>"h2. Heading", *bold* and !picture.png!.</summary>
    Numbered,
}

/// <summary>Markdown variants for documentation sites and wikis.</summary>
public sealed record MarkdownOptions
{
    /// <summary>A YAML header (title, author, date, steps) that static site generators read.</summary>
    public bool FrontMatter { get; init; }
    public MarkdownNotes Notes { get; init; } = MarkdownNotes.Quote;
    /// <summary>Which family of wikis a guide saved as wiki text is for.</summary>
    public WikiMarkup Wiki { get; init; }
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
        if (!Enum.IsDefined(s.Style)) errors.Add(T("The window style must be Modern or Classic."));
        if (!Enum.IsDefined(s.Theme)) errors.Add(T("The theme must be System, Light or Dark."));
        errors.AddRange((s.Clicks ?? ClickVisualizationSettings.Defaults).Validate());
        errors.AddRange((s.Recording ?? RecordingOptions.Defaults).Validate());
        errors.AddRange((s.Privacy ?? PrivacyOptions.Defaults).Validate());
        errors.AddRange((s.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults).Validate());
        errors.AddRange((s.TextHelper ?? TextHelperOptions.Defaults).Validate());
        if (s.Keys is { } keys && (keys.Count > 500 || keys.Any(k => k.Key.Length > 80 || k.Value is { Length: > 200 })))
            errors.Add(T("The keys chosen for commands cannot be used: there are too many, or their texts are too long."));
        if (!string.IsNullOrWhiteSpace(s.AfterSaveCopyFolder) && !Path.IsPathFullyQualified(s.AfterSaveCopyFolder.Trim()))
            errors.Add(T("The folder to copy saved files to must be a full path."));
        if (!string.IsNullOrWhiteSpace(s.StepLibrary) && !Path.IsPathFullyQualified(s.StepLibrary.Trim()))
            errors.Add(T("The folder of the step library must be a full path."));
        if (!string.IsNullOrWhiteSpace(s.ImageEditor) && (!Path.IsPathFullyQualified(s.ImageEditor.Trim()) || !s.ImageEditor.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            errors.Add(T("The image editor must be a program (.exe) with its full path. Leave it empty for the one your system uses."));
        if (s.Markdown is { } md && !Enum.IsDefined(md.Notes)) errors.Add(T("Choose how notes look in Markdown."));
        if (s.Markdown is { } wiki && !Enum.IsDefined(wiki.Wiki)) errors.Add(T("Choose which kind of wiki text is written."));
        errors.AddRange((s.Look ?? DocumentLook.Plain).Validate());
        if (s.MaxImageWidth is < 0 or > 16_384 || s.MaxImageWidth is > 0 and < 320)
            errors.Add(T("The largest screenshot width must be 0 (keep) or between 320 and 16384 pixels."));
        if (s.JpegQuality is not 0 and (< 30 or > 100))
            errors.Add(T("The JPEG quality must be between 30 and 100 (or JPEG turned off)."));
        if (!string.IsNullOrWhiteSpace(s.LogoPath) && (!Path.IsPathFullyQualified(s.LogoPath) || !s.LogoPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            errors.Add(T("The logo must be a PNG file, given with its full path."));
        if (s.RecentScreenCaptureCount is < RecorderSettings.MinRecentScreenCaptureCount or > RecorderSettings.MaxRecentScreenCaptureCount)
            errors.Add(T($"The number of recent screen captures to store must be between {RecorderSettings.MinRecentScreenCaptureCount} and {RecorderSettings.MaxRecentScreenCaptureCount}."));

        if (!string.IsNullOrWhiteSpace(s.OutputLocation))
        {
            var path = s.OutputLocation.Trim();
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(path))
            {
                errors.Add(T("The output location must be a full path to a file, for example C:\\Users\\Me\\Documents\\Recording.zip."));
            }
            else
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is not (".zip" or ".md" or ".docx" or ".pdf" or ".html" or ".htm" or ".txt" or ".ctrail" or ".json" or ".mp4" or ".gif" or ".wav" or ".m4a" or ".wiki" or ".ps1"))
                    errors.Add(T("The output location must end with .zip, .md, .wiki, .docx, .pdf, .html, .txt, .ctrail, .json, .ps1, .mp4, .gif, .wav or .m4a."));
                var name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    errors.Add(T("The output location does not contain a valid file name."));
                var dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    errors.Add(T("The folder for the output location does not exist."));
            }
        }
        return errors;
    }
}
