using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Settings;

/// <summary>A named bundle of settings: built in, or saved by the user (a ".ctpreset" file).</summary>
public sealed record Preset(string Name, string Description, RecorderSettings Settings, bool BuiltIn = false);

/// <summary>
/// Ready-made profiles for common jobs plus the user's own, stored as files in <c>%LOCALAPPDATA%\ClickTrail\Presets</c>.
/// Applying a preset never changes the output location (that is the user's folder, not part of a profile).
/// </summary>
public sealed class PresetStore
{
    public const string Extension = ".ctpreset";
    private const string Format = "clicktrail.preset";
    private readonly string _folder;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public PresetStore() : this(Path.Combine(AppPaths.Root, "Presets")) { }
    public PresetStore(string folder) => _folder = folder;

    public static IReadOnlyList<Preset> BuiltIn { get; } = new[]
    {
        new Preset("Step-by-step guide (SOP)", "Screenshots with click markers, privacy check before saving, the last 100 screenshots kept.",
            new RecorderSettings
            {
                RecentScreenCaptureCount = 100,
                Clicks = ClickVisualizationSettings.Defaults with { AnnotateScreenshots = true, ShowLiveIndicators = true },
                Privacy = PrivacyOptions.Defaults with { CheckBeforeSaving = true },
            }, true),
        new Preset("Bug report", "Every screenshot kept, stops after 15 minutes, no countdown.",
            new RecorderSettings
            {
                RecentScreenCaptureCount = RecorderSettings.MaxRecentScreenCaptureCount,
                Recording = RecordingOptions.Defaults with { MaxMinutes = 15, CountdownSeconds = 0 },
            }, true),
        new Preset("Coding tutorial", "Big click effects and a halo around the pointer for viewers, 3-second countdown.",
            new RecorderSettings
            {
                RecentScreenCaptureCount = RecorderSettings.MaxRecentScreenCaptureCount,
                Clicks = ClickVisualizationSettings.Defaults with { ShowLiveIndicators = true, ShowCursorHalo = true, Size = 48 },
                Recording = RecordingOptions.Defaults with { CountdownSeconds = 3 },
            }, true),
        new Preset("Training material", "Screenshots kept, click markers, 5-second countdown, pause when locked.",
            new RecorderSettings
            {
                RecentScreenCaptureCount = 300,
                Recording = RecordingOptions.Defaults with { CountdownSeconds = 5, PauseWhenLocked = true },
            }, true),
        new Preset("Privacy first", "Check before saving, black out password fields, fewer screenshots kept, no global shortcuts.",
            new RecorderSettings
            {
                RecentScreenCaptureCount = 25,
                Privacy = PrivacyOptions.Defaults with { CheckBeforeSaving = true, HidePasswordFields = true },
                Recording = RecordingOptions.Defaults with { GlobalHotkeys = false },
            }, true),
    };

    private sealed class PresetFile
    {
        public string Format { get; set; } = PresetStore.Format;
        public int Version { get; set; } = 1;
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public RecorderSettings? Settings { get; set; }
    }

    /// <summary>Built-in presets first, then the user's own (damaged files are skipped).</summary>
    public IReadOnlyList<Preset> All()
    {
        var list = BuiltIn.ToList();
        try
        {
            if (Directory.Exists(_folder))
                foreach (var file in Directory.EnumerateFiles(_folder, "*" + Extension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(200))
                    if (TryRead(file) is { } p) list.Add(p);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>Reads a preset file; null when it is not a valid preset.</summary>
    public static Preset? TryRead(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024) return null;
            var file = JsonSerializer.Deserialize<PresetFile>(File.ReadAllBytes(path), Json);
            if (file is not { Format: Format, Settings: { } s } || file.Version > 1) return null;
            var name = Text.UntrustedText.SingleLine(file.Name, 80) ?? "";
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
            var settings = s with { OutputLocation = null };
            return SettingsValidator.Validate(settings).Count == 0
                ? new Preset(name, Text.UntrustedText.SingleLine(file.Description, 200) ?? "", settings)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Writes a preset to a file of the user's choice (to share) or into the presets folder when no path is given.</summary>
    public string Save(string name, string description, RecorderSettings settings, string? path = null)
    {
        var clean = Text.UntrustedText.SingleLine(name, 80) ?? "";
        if (clean.Length == 0) throw new ArgumentException("A preset needs a name.", nameof(name));
        path ??= Path.Combine(_folder, string.Concat(clean.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + Extension);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new PresetFile
        {
            Name = clean, Description = description, Settings = settings with { OutputLocation = null },
        }, Json);
        ResilientIO.WriteAtomic(path, s => s.Write(bytes));
        return path;
    }

    /// <summary>Copies a preset file into the presets folder (after checking it).</summary>
    public Preset Import(string path)
    {
        var preset = TryRead(path) ?? throw new InvalidDataException("This file is not a ClickTrail preset, or its settings are not valid.");
        Save(preset.Name, preset.Description, preset.Settings);
        return preset;
    }

    public bool Delete(Preset preset)
    {
        if (preset.BuiltIn) return false;
        foreach (var file in Directory.Exists(_folder) ? Directory.EnumerateFiles(_folder, "*" + Extension) : Enumerable.Empty<string>())
        {
            if (TryRead(file)?.Name == preset.Name)
            {
                try { File.Delete(file); return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }
        }
        return false;
    }

    /// <summary>The settings after applying a preset: everything from the preset, the output location kept.</summary>
    public static RecorderSettings Apply(RecorderSettings current, Preset preset) =>
        preset.Settings with { OutputLocation = current.OutputLocation, Style = current.Style, Theme = current.Theme };
}
