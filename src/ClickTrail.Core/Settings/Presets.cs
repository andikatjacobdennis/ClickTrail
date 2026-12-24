using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>A named bundle of settings: built in, or saved by the user (a ".ctpreset" file).</summary>
public sealed record Preset(string Name, string Description, RecorderSettings Settings, bool BuiltIn = false)
{
    /// <summary>Applying it turns off keeping typed text and the text of programs. No preset ever turns that on.</summary>
    public bool KeepsNoTexts { get; init; }

    /// <summary>Its name and what it does, in the language of the windows. A preset of the user's own says what they wrote.</summary>
    public string Title => BuiltIn ? T(Name) : Name;
    public string About => BuiltIn ? T(Description) : Description;
}

/// <summary>
/// Ready-made profiles for common jobs plus the user's own, stored as files in <c>%LOCALAPPDATA%\ClickTrail\Presets</c>.
/// Applying a preset never changes where files go, what runs after a save or which language model is asked, and it never
/// turns a microphone, the computer's sound, a camera or the keeping of texts on: those are the user's own, and a preset
/// from someone else must not be able to set them.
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
        new Preset(N("Step-by-step guide (SOP)"), N("Screenshots with click markers, privacy check before saving, the last 100 screenshots kept."),
            new RecorderSettings
            {
                RecentScreenCaptureCount = 100,
                Clicks = ClickVisualizationSettings.Defaults with { AnnotateScreenshots = true, ShowLiveIndicators = true },
                Privacy = PrivacyOptions.Defaults with { CheckBeforeSaving = true },
            }, true),
        new Preset(N("Bug report"), N("Every screenshot kept, stops after 15 minutes, no countdown."),
            new RecorderSettings
            {
                RecentScreenCaptureCount = RecorderSettings.MaxRecentScreenCaptureCount,
                Recording = RecordingOptions.Defaults with { MaxMinutes = 15, CountdownSeconds = 0 },
            }, true),
        new Preset(N("Coding tutorial"), N("Big click effects and a halo around the pointer for viewers, 3-second countdown."),
            new RecorderSettings
            {
                RecentScreenCaptureCount = RecorderSettings.MaxRecentScreenCaptureCount,
                Clicks = ClickVisualizationSettings.Defaults with { ShowLiveIndicators = true, ShowCursorHalo = true, Size = 48 },
                Recording = RecordingOptions.Defaults with { CountdownSeconds = 3 },
            }, true),
        new Preset(N("Training material"), N("Screenshots kept, click markers, 5-second countdown, pause when locked."),
            new RecorderSettings
            {
                RecentScreenCaptureCount = 300,
                Recording = RecordingOptions.Defaults with { CountdownSeconds = 5, PauseWhenLocked = true },
            }, true),
        new Preset(N("Privacy first"), N("Check before saving, black out password fields, keep no typed text, fewer screenshots kept, no global shortcuts."),
            new RecorderSettings
            {
                RecentScreenCaptureCount = 25,
                Privacy = PrivacyOptions.Defaults with { CheckBeforeSaving = true, HidePasswordFields = true },
                Recording = RecordingOptions.Defaults with { GlobalHotkeys = false },
            }, true) { KeepsNoTexts = true },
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
            var settings = Shared(s);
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
            Name = clean, Description = description, Settings = Shared(settings),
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

    /// <summary>The settings without what is the user's own and never part of a preset.</summary>
    private static RecorderSettings Shared(RecorderSettings s) =>
        s with
        {
            OutputLocation = null, AfterSaveCopyFolder = null, AfterSaveCommand = null, StepLibrary = null, ImageEditor = null, TextHelper = TextHelperOptions.Defaults, Keys = new RecorderSettings().Keys, Language = null, GuideLanguage = null,
            Video = (s.Video ?? Video.VideoOptions.Defaults) with { Sources = Video.VideoSources.None },
            Recording = (s.Recording ?? RecordingOptions.Defaults).WithoutTexts(),
        };

    /// <summary>The settings after applying a preset: everything from the preset, except what is the user's own.</summary>
    public static RecorderSettings Apply(RecorderSettings current, Preset preset) => preset.Settings with
    {
        OutputLocation = current.OutputLocation, Style = current.Style, Theme = current.Theme, Language = current.Language, GuideLanguage = current.GuideLanguage,
        AfterSaveCopyFolder = current.AfterSaveCopyFolder, AfterSaveCommand = current.AfterSaveCommand, StepLibrary = current.StepLibrary, ImageEditor = current.ImageEditor,
        TextHelper = current.TextHelper, Keys = current.Keys,
        Video = (preset.Settings.Video ?? Video.VideoOptions.Defaults) with { Sources = SourcesAfter(current.Video, preset.Settings.Video) },
        Recording = (preset.Settings.Recording ?? RecordingOptions.Defaults).WithTextsOf(preset.KeepsNoTexts
            ? (current.Recording ?? RecordingOptions.Defaults) with { KeepTypedText = false, KeepShownText = false } : current.Recording),
    };

    /// <summary>
    /// The user's own microphone, sound and camera. A preset that turns on the screen video, which was off, turns none of them on
    /// with it: they are off then, with the devices remembered.
    /// </summary>
    private static Video.VideoSources SourcesAfter(Video.VideoOptions? current, Video.VideoOptions? preset)
    {
        var own = current?.Sources ?? Video.VideoSources.None;
        return preset?.RecordScreen == true && current?.RecordScreen != true ? own.Off() : own;
    }
}
