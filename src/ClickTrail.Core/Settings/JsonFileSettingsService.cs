using System.Text.Json;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>
/// Settings kept between runs in a small JSON file (by default <c>%LOCALAPPDATA%\ClickTrail\settings.json</c>).
/// Loading never fails the application: a missing file gives the defaults, and a file whose content is invalid is
/// renamed to <c>settings.json.bad</c> (an earlier one is kept) and replaced by the defaults. A file that cannot be
/// read just now (locked, say) is left as it is. Saving is atomic (temporary file + move), so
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

    public JsonFileSettingsService(string path) : this(path, readOnly: false) { }

    /// <param name="readOnly">
    /// Only reads (the command line, the assistant server): a bad file is left where it is for ClickTrail itself to
    /// deal with, and nothing is saved.
    /// </param>
    public JsonFileSettingsService(string path, bool readOnly)
    {
        FilePath = path;
        _readOnly = readOnly;
        _current = Load(path, out var problem, moveBadFile: !readOnly);
        LoadProblem = problem;
    }

    /// <summary>The user's settings, read only.</summary>
    public static JsonFileSettingsService ForReading() => new(DefaultPath, readOnly: true);

    private readonly bool _readOnly;

    public static string DefaultPath => Storage.AppPaths.Settings;

    public string FilePath { get; }

    /// <summary>Why the stored settings could not be used at start-up (null when they loaded, or there were none).</summary>
    public string? LoadProblem { get; }

    public RecorderSettings Current => Volatile.Read(ref _current);
    public event EventHandler<RecorderSettings>? Changed;

    public IReadOnlyList<string> TryUpdate(RecorderSettings settings)
    {
        if (_readOnly) return new[] { "The settings are only read here." };
        var errors = SettingsValidator.Validate(ForChecking(settings, Current.OutputLocation));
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
                return new[] { T("The settings could not be saved: ") + ex.Message };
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
        var doc = new SettingsDocument { Version = SchemaVersion, Settings = settings };
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(doc, Json));
        Storage.ResilientIO.WriteAtomic(path, fs => fs.Write(bytes));
    }

    /// <summary>
    /// The settings as checked: a save location kept from before whose folder is out of reach just now (a network or
    /// removable drive) is kept as it is, so it is not lost; only a new location's folder must exist.
    /// </summary>
    internal static RecorderSettings ForChecking(RecorderSettings s, string? kept) =>
        s.OutputLocation is { } o && kept is not null && string.Equals(o.Trim(), kept, StringComparison.OrdinalIgnoreCase)
            && !FolderExists(o) ? s with { OutputLocation = null } : s;

    private static bool FolderExists(string file)
    {
        try { return Path.GetDirectoryName(file.Trim()) is { Length: > 0 } dir && Directory.Exists(dir); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static RecorderSettings Load(string path, out string? problem, bool moveBadFile = true)
    {
        problem = null;
        if (!File.Exists(path)) return new RecorderSettings();
        string text;
        try
        {
            // Read again after a moment if another program has the file open: a lock is not a broken file.
            text = Storage.ResilientIO.Run(() => File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = T($"The saved settings could not be read just now, so the defaults are used this time ({ex.Message})");
            return new RecorderSettings();
        }
        try
        {
            var doc = JsonSerializer.Deserialize<SettingsDocument>(text, Json);
            var s = doc?.Settings ?? throw new JsonException(T("The file has no settings."));
            s = s with { Clicks = s.Clicks ?? ClickVisualizationSettings.Defaults };
            // A save location whose folder is out of reach is kept (see ForChecking); everything else must be valid.
            var errors = SettingsValidator.Validate(ForChecking(s, s.OutputLocation?.Trim()));
            if (errors.Count > 0) throw new JsonException(string.Join(" ", errors));
            return s;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            problem = T($"The saved settings could not be read and the defaults are used instead ({ex.Message})");
            if (moveBadFile)
                try { File.Move(path, BadName(path), overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return new RecorderSettings();
        }
    }

    /// <summary>Where a bad file is moved: settings.json.bad, or a dated name when that is already taken (it may be the only copy).</summary>
    private static string BadName(string path) =>
        File.Exists(path + ".bad")
            ? path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".bad"
            : path + ".bad";

    private sealed class SettingsDocument
    {
        public int Version { get; set; }
        public RecorderSettings? Settings { get; set; }
    }
}
