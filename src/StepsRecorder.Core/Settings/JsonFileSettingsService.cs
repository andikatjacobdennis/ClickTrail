using System.Text.Json;
using System.Text.Json.Serialization;

namespace StepsRecorder.Core.Settings;

/// <summary>
/// Settings kept between runs in a small JSON file (by default <c>%LOCALAPPDATA%\StepsRecorderMd\settings.json</c>).
/// Loading never fails the application: a missing file gives the defaults, and an unreadable or invalid file is
/// renamed to <c>settings.json.bad</c> and replaced by the defaults. Saving is atomic (temporary file + move), so
/// a crash while saving cannot leave a half-written file. Only option values are stored: no recordings,
/// window titles or other captured content.
/// </summary>
public sealed class JsonFileSettingsService : ISettingsService
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    private readonly object _gate = new();
    private RecorderSettings _current;

    public JsonFileSettingsService() : this(DefaultPath) { }

    public JsonFileSettingsService(string path)
    {
        FilePath = path;
        _current = Load(path, out var problem);
        LoadProblem = problem;
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepsRecorderMd", "settings.json");

    public string FilePath { get; }

    /// <summary>Why the stored settings could not be used at start-up (null when they loaded, or there were none).</summary>
    public string? LoadProblem { get; }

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
        lock (_gate)
        {
            try
            {
                Save(FilePath, normalized);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new[] { "The settings could not be saved: " + ex.Message };
            }
            Volatile.Write(ref _current, normalized);
        }
        Changed?.Invoke(this, normalized);
        return Array.Empty<string>();
    }

    /// <summary>Restores every option to its default value (and saves that).</summary>
    public IReadOnlyList<string> Reset() => TryUpdate(new RecorderSettings());

    internal static void Save(string path, RecorderSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        var doc = new SettingsDocument { Version = SchemaVersion, Settings = settings };
        File.WriteAllText(tmp, JsonSerializer.Serialize(doc, Json));
        File.Move(tmp, path, overwrite: true);
    }

    internal static RecorderSettings Load(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return new RecorderSettings();
        try
        {
            var doc = JsonSerializer.Deserialize<SettingsDocument>(File.ReadAllText(path), Json);
            var s = doc?.Settings ?? throw new JsonException("The file has no settings.");
            s = s with { Clicks = s.Clicks ?? ClickVisualizationSettings.Defaults };
            // A folder that no longer exists only invalidates the default output location, not everything else.
            if (s.OutputLocation is not null && !Directory.Exists(Path.GetDirectoryName(s.OutputLocation)))
                s = s with { OutputLocation = null };
            var errors = SettingsValidator.Validate(s);
            if (errors.Count > 0) throw new JsonException(string.Join(" ", errors));
            return s;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problem = "The saved settings could not be read and the defaults are used instead (" + ex.Message + ")";
            try { File.Move(path, path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return new RecorderSettings();
        }
    }

    private sealed class SettingsDocument
    {
        public int Version { get; set; }
        public RecorderSettings? Settings { get; set; }
    }
}
