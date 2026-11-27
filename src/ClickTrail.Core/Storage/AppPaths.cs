namespace ClickTrail.Core.Storage;

/// <summary>
/// Where ClickTrail keeps its working data: <c>%LOCALAPPDATA%\ClickTrail</c> (Sessions, Logs, settings.json).
/// Versions before the rename used <c>%LOCALAPPDATA%\StepsRecorderMd</c>; <see cref="MigrateLegacyData"/> moves that
/// folder once so unsaved recordings and settings are not lost.
/// </summary>
public static class AppPaths
{
    public const string FolderName = "ClickTrail";
    public const string LegacyFolderName = "StepsRecorderMd";

    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Root => Path.Combine(LocalAppData, FolderName);
    public static string Sessions => Path.Combine(Root, "Sessions");
    public static string Logs => Path.Combine(Root, "Logs");
    public static string Settings => Path.Combine(Root, "settings.json");

    /// <summary>
    /// Moves the pre-rename data folder to the new location when only the old one exists.
    /// Returns what happened; never throws (a folder in use is simply left where it is and tried again next start).
    /// </summary>
    public static MigrationResult MigrateLegacyData(string? localAppData = null)
    {
        var baseDir = localAppData ?? LocalAppData;
        var legacy = Path.Combine(baseDir, LegacyFolderName);
        var current = Path.Combine(baseDir, FolderName);
        if (!Directory.Exists(legacy)) return MigrationResult.NothingToMigrate;
        if (Directory.Exists(current)) return MigrationResult.AlreadyMigrated;
        try
        {
            Directory.Move(legacy, current);
            return MigrationResult.Moved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return MigrationResult.Failed;
        }
    }
}

public enum MigrationResult
{
    NothingToMigrate,
    AlreadyMigrated,
    Moved,
    Failed,
}
