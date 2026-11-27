using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using StepsRecorder.Core.Model;

namespace StepsRecorder.Core.Storage;

public interface IRecordingStore
{
    /// <summary>Creates the session folder and its first snapshot. Throws <see cref="IOException"/> when it cannot be created.</summary>
    void Create(RecordingSession session);
    /// <summary>Writes a full snapshot atomically and clears the step journal (pause, stop, save).</summary>
    void Save(RecordingSession session);
    /// <summary>Appends one committed step to the journal (constant cost per step).</summary>
    void AppendStep(Guid sessionId, RecordedStep step);
    /// <summary>Records in the journal that a step's screenshot was removed by retention.</summary>
    void AppendExpired(Guid sessionId, int stepNumber);
    /// <summary>Loads the latest snapshot and replays the journal. A torn final journal line (crash) is ignored.</summary>
    RecordingSession? Load(Guid sessionId);
    IReadOnlyList<Guid> ListSessions();
    /// <summary>Marks the session as owned by this process until disposed. Throws <see cref="IOException"/> if another process owns it.</summary>
    IDisposable AcquireLock(Guid sessionId);
    /// <summary>True when a running process currently owns the session.</summary>
    bool IsLocked(Guid sessionId);
    /// <summary>Opens a new screenshot file for writing; returns its session-relative name.</summary>
    Stream CreateScreenshot(Guid sessionId, int stepNumber, out string relativeName);
    /// <summary>Resolves a session-relative screenshot name to a full path, or null when invalid or missing.</summary>
    string? ResolveScreenshot(Guid sessionId, string? relativeName);
    void DeleteScreenshot(Guid sessionId, string relativeName);
    /// <summary>Atomically replaces an existing screenshot (written to a temporary file, then moved over the old one).</summary>
    void ReplaceScreenshot(Guid sessionId, string relativeName, Action<Stream> write);
    /// <summary>Deletes all session data. Only called after a verified save or an explicit discard.</summary>
    void Delete(Guid sessionId);
}

/// <summary>
/// Stores each session in its own folder:
/// <list type="bullet">
/// <item><c>session.json</c> — versioned snapshot, written atomically (temp file + move);</item>
/// <item><c>steps.jsonl</c> — append-only journal of steps committed since the snapshot, one JSON object per line;</item>
/// <item><c>img/NNNN.png</c> — screenshots, written once;</item>
/// <item><c>session.lock</c> — held open (delete-on-close) by the process that owns the session.</item>
/// </list>
/// Writing one journal line per step keeps the metadata cost per step constant instead of rewriting the growing
/// session each time.
/// </summary>
public sealed class FileRecordingStore : IRecordingStore
{
    public const string MetadataFile = "session.json";
    public const string JournalFile = "steps.jsonl";
    public const string LockFile = "session.lock";
    public const string ImageFolder = "img";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions JournalJson = new(Json) { WriteIndented = false };

    private readonly string _root;
    private readonly object _gate = new();

    public FileRecordingStore(string root)
    {
        _root = Path.GetFullPath(root);
    }

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StepsRecorderMd", "Sessions");

    public string Root => _root;

    public string SessionFolder(Guid id) => Path.Combine(_root, id.ToString("N"));

    public void Create(RecordingSession session)
    {
        Directory.CreateDirectory(Path.Combine(SessionFolder(session.Id), ImageFolder));
        Save(session);
    }

    public void Save(RecordingSession session)
    {
        lock (_gate)
        {
            var folder = SessionFolder(session.Id);
            var target = Path.Combine(folder, MetadataFile);
            var temp = target + ".tmp";
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(fs, session, Json);
                fs.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true);
            // The snapshot now contains every journalled step; a crash before this delete only causes a harmless replay.
            var journal = Path.Combine(folder, JournalFile);
            if (File.Exists(journal)) File.Delete(journal);
        }
    }

    private sealed class JournalEntry
    {
        public RecordedStep? Step { get; set; }
        public int? Expired { get; set; }
    }

    public void AppendStep(Guid sessionId, RecordedStep step) => Append(sessionId, new JournalEntry { Step = step });

    public void AppendExpired(Guid sessionId, int stepNumber) => Append(sessionId, new JournalEntry { Expired = stepNumber });

    private void Append(Guid sessionId, JournalEntry entry)
    {
        var line = JsonSerializer.Serialize(entry, JournalJson) + "\n";
        var bytes = Encoding.UTF8.GetBytes(line);
        lock (_gate)
        {
            using var fs = new FileStream(Path.Combine(SessionFolder(sessionId), JournalFile), FileMode.Append, FileAccess.Write, FileShare.Read);
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
    }

    public RecordingSession? Load(Guid sessionId)
    {
        var folder = SessionFolder(sessionId);
        var path = Path.Combine(folder, MetadataFile);
        if (!File.Exists(path)) return null;
        RecordingSession? session;
        string[] journal;
        lock (_gate)
        {
            using (var fs = File.OpenRead(path))
                session = JsonSerializer.Deserialize<RecordingSession>(fs, Json);
            journal = ReadJournalLines(Path.Combine(folder, JournalFile));
        }
        if (session is null) return null;
        if (session.SchemaVersion is < 1 or > RecordingSession.CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported session schema version {session.SchemaVersion}.");
        if (session.Id != sessionId)
            throw new InvalidDataException("Session metadata does not match its folder.");

        // Replay the journal on top of the snapshot. Unreadable lines (a write torn by a crash) are skipped.
        var steps = session.Steps.ToDictionary(s => s.Number);
        foreach (var line in journal)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JournalEntry? entry;
            try { entry = JsonSerializer.Deserialize<JournalEntry>(line, JournalJson); }
            catch (JsonException) { continue; }
            if (entry?.Step is { Number: > 0 } step) steps[step.Number] = step;
            if (entry?.Expired is { } n && steps.TryGetValue(n, out var expired))
            {
                expired.ScreenshotFile = null;
                expired.ScreenshotStatus = ScreenshotStatus.Expired;
                expired.ScreenshotNote = null;
            }
        }
        session.Steps = steps.Values.OrderBy(s => s.Number).ToList();

        // Treat stored references as untrusted: any screenshot outside the session folder (or missing) is dropped.
        foreach (var step in session.Steps)
        {
            if (step.ScreenshotFile is not null && ResolveScreenshot(sessionId, step.ScreenshotFile) is null)
            {
                step.ScreenshotFile = null;
                if (step.ScreenshotStatus == ScreenshotStatus.Captured)
                {
                    step.ScreenshotStatus = ScreenshotStatus.Failed;
                    step.ScreenshotNote = "the screenshot file is missing from the session store";
                }
            }
        }
        return session;
    }

    /// <summary>Reads the journal while it may still be appended to (writers keep it open with shared read access).</summary>
    public static string[] ReadJournalLines(string path)
    {
        if (!File.Exists(path)) return Array.Empty<string>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines.ToArray();
    }

    public IReadOnlyList<Guid> ListSessions()
    {
        if (!Directory.Exists(_root)) return Array.Empty<Guid>();
        return Directory.EnumerateDirectories(_root)
            .Select(d => Guid.TryParseExact(Path.GetFileName(d), "N", out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .OrderBy(g => g)
            .ToList();
    }

    public IDisposable AcquireLock(Guid sessionId)
    {
        var path = Path.Combine(SessionFolder(sessionId), LockFile);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    public bool IsLocked(Guid sessionId)
    {
        var path = Path.Combine(SessionFolder(sessionId), LockFile);
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return false; // a stale lock left by a crash; opening it with delete-on-close removed it
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public Stream CreateScreenshot(Guid sessionId, int stepNumber, out string relativeName)
    {
        relativeName = $"{ImageFolder}/{stepNumber:D4}.png";
        var full = Path.Combine(SessionFolder(sessionId), ImageFolder, $"{stepNumber:D4}.png");
        return new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
    }

    public string? ResolveScreenshot(Guid sessionId, string? relativeName)
    {
        if (string.IsNullOrWhiteSpace(relativeName)) return null;
        var folder = SessionFolder(sessionId) + Path.DirectorySeparatorChar;
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(folder, relativeName.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(full) ? full : null;
    }

    public void DeleteScreenshot(Guid sessionId, string relativeName)
    {
        var full = ResolveScreenshot(sessionId, relativeName);
        if (full is not null) File.Delete(full);
    }

    public void ReplaceScreenshot(Guid sessionId, string relativeName, Action<Stream> write)
    {
        var full = ResolveScreenshot(sessionId, relativeName) ?? throw new FileNotFoundException("The screenshot file is missing.", relativeName);
        var temp = full + ".tmp";
        try
        {
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(flushToDisk: true);
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public void Delete(Guid sessionId)
    {
        var folder = SessionFolder(sessionId);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
