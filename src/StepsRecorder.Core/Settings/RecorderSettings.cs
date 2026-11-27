namespace StepsRecorder.Core.Settings;

/// <summary>
/// The three options shown in the reference "Steps Recorder Settings" dialog. As in the reference,
/// settings last for the current run of the application only (assumption recorded in docs/REFERENCE_SPEC.md).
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
        errors.AddRange((s.Clicks ?? ClickVisualizationSettings.Defaults).Validate());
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
                var ext = Path.GetExtension(path);
                if (!ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".md", StringComparison.OrdinalIgnoreCase))
                    errors.Add("The output location must end with .zip or .md.");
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
