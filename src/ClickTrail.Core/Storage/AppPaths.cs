namespace ClickTrail.Core.Storage;

/// <summary>
/// Where ClickTrail keeps its working data: <c>%LOCALAPPDATA%\ClickTrail</c> (Sessions, Logs, settings.json), or beside the program in a portable copy.
/// Versions before the rename used <c>%LOCALAPPDATA%\StepsRecorderMd</c>; <see cref="MigrateLegacyData"/> moves that
/// folder once so unsaved recordings and settings are not lost.
/// </summary>
public static class AppPaths
{
    public const string FolderName = "ClickTrail";
    public const string LegacyFolderName = "StepsRecorderMd";

    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Root => _root ?? Path.Combine(LocalAppData, FolderName);
    private static string? _root;

    /// <summary>
    /// Keeps the data in another folder from now on, as an organisation can ask for. Called once, before anything is read.
    /// False when the folder cannot be written to: then the usual one stays, so a recording is never lost.
    /// </summary>
    public static bool Use(string? folder)
    {
        _root = null;
        IsPortable = false;
        if (folder is null) return true;
        try
        {
            Directory.CreateDirectory(folder);
            var test = Path.Combine(folder, Path.GetRandomFileName());
            using (File.Create(test, 1, FileOptions.DeleteOnClose)) { }
            _root = folder;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>A file beside the program that makes a copy portable: everything it keeps then goes into the folder "Data" there.</summary>
    public const string PortableMark = "portable.txt";

    /// <summary>This copy keeps everything beside the program, so it can be carried from computer to computer.</summary>
    public static bool IsPortable { get; private set; }

    /// <summary>
    /// Like <see cref="Use"/>, for a copy whose folder holds the mark; nothing happens without it. False when the program's folder cannot be written to:
    /// then the usual folder is used, so a recording is never lost.
    /// </summary>
    public static bool UsePortable(string programFolder)
    {
        if (!File.Exists(Path.Combine(programFolder, PortableMark))) return true;
        return IsPortable = Use(Path.Combine(programFolder, "Data"));
    }

    /// <summary>What can be made or fetched again: pieces of video, spoken words, voices. On this computer also where an organisation keeps the recordings elsewhere.</summary>
    public static string Local => IsPortable ? Root : Path.Combine(LocalAppData, FolderName);
    /// <summary>What a person collects: templates, personas, stickers.</summary>
    public static string Collected => IsPortable ? Root : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);
    public static string Sessions => Path.Combine(Root, "Sessions");
    public static string Logs => Path.Combine(Root, "Logs");
    public static string Settings => Path.Combine(Root, "settings.json");
    /// <summary>The step library, unless another folder is chosen for it.</summary>
    public static string StepLibrary => Path.Combine(Root, "Library");
    /// <summary>The user's own names for the shortcuts and controls of programs.</summary>
    public static string ProgramNames => Path.Combine(Root, "Names");
    /// <summary>The text helper's key, readable only by this Windows user.</summary>
    public static string TextHelperKey => Path.Combine(Root, "text-helper.key");

    /// <summary>
    /// Moves the pre-rename data folder to the new location. When the new folder already exists, everything from the
    /// old folder that is not already there (sessions, settings, logs) is merged into it — nothing is overwritten —
    /// and the old folder is removed once empty. Returns what happened; never throws (anything in use stays where it
    /// is and is tried again at the next start).
    /// </summary>
    public static MigrationResult MigrateLegacyData(string? localAppData = null)
    {
        var baseDir = localAppData ?? LocalAppData;
        var legacy = Path.Combine(baseDir, LegacyFolderName);
        var current = Path.Combine(baseDir, FolderName);
        if (!Directory.Exists(legacy)) return MigrationResult.NothingToMigrate;
        try
        {
            if (!Directory.Exists(current))
            {
                Directory.Move(legacy, current);
                return MigrationResult.Moved;
            }
            // Same-named entries in both folders keep the new copy; the old one is left behind untouched.
            if (Merge(legacy, current)) Directory.Delete(legacy, recursive: false);
            return MigrationResult.Merged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return MigrationResult.Failed;
        }
    }

    /// <summary>Moves entries that do not exist at the destination; recurses into folders present in both. True when the source ends up empty.</summary>
    private static bool Merge(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(dir));
            if (!Directory.Exists(target)) Directory.Move(dir, target);
            else if (Merge(dir, target)) Directory.Delete(dir, recursive: false);
        }
        foreach (var file in Directory.GetFiles(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(file));
            if (!File.Exists(target)) File.Move(file, target);
        }
        return Directory.GetFileSystemEntries(source).Length == 0;
    }
}

public enum MigrationResult
{
    NothingToMigrate,
    /// <summary>The old folder was moved as a whole.</summary>
    Moved,
    /// <summary>The new folder already existed; old entries not present there were moved into it.</summary>
    Merged,
    /// <summary>Moving failed (for example a file in use); what was not moved stays in the old folder.</summary>
    Failed,
}
