using ClickTrail.Core.Storage;
using Xunit;

namespace ClickTrail.Tests.Core;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ct-paths-" + Guid.NewGuid().ToString("N"));
    public AppPathsTests() => Directory.CreateDirectory(_base);
    public void Dispose() { try { Directory.Delete(_base, true); } catch (IOException) { } }

    private string Legacy(params string[] parts) => Path.Combine(new[] { _base, AppPaths.LegacyFolderName }.Concat(parts).ToArray());
    private string Current(params string[] parts) => Path.Combine(new[] { _base, AppPaths.FolderName }.Concat(parts).ToArray());

    private static void WriteFile(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Legacy_folder_is_moved_with_its_sessions()
    {
        WriteFile(Legacy("Sessions", "abc", "session.json"), "{}");

        Assert.Equal(MigrationResult.Moved, AppPaths.MigrateLegacyData(_base));
        Assert.True(File.Exists(Current("Sessions", "abc", "session.json")));
        Assert.False(Directory.Exists(Legacy()));
    }

    [Fact]
    public void Existing_new_folder_is_merged_without_overwriting_anything()
    {
        WriteFile(Legacy("Sessions", "old", "session.json"), "old session");
        WriteFile(Legacy("Logs", "errors.log"), "old log");
        WriteFile(Legacy("settings.json"), "old settings");
        WriteFile(Current("settings.json"), "new settings");
        Directory.CreateDirectory(Current("Sessions"));

        Assert.Equal(MigrationResult.Merged, AppPaths.MigrateLegacyData(_base));
        Assert.Equal("old session", File.ReadAllText(Current("Sessions", "old", "session.json")));
        Assert.Equal("old log", File.ReadAllText(Current("Logs", "errors.log")));
        Assert.Equal("new settings", File.ReadAllText(Current("settings.json")));
        // The conflicting old file is left where it was, so nothing is lost.
        Assert.Equal("old settings", File.ReadAllText(Legacy("settings.json")));
        Assert.False(Directory.Exists(Legacy("Sessions")));
    }

    [Fact]
    public void Empty_new_folder_takes_everything_and_the_old_folder_disappears()
    {
        WriteFile(Legacy("Logs", "errors.log"), "x");
        Directory.CreateDirectory(Legacy("Sessions"));
        Directory.CreateDirectory(Current());

        Assert.Equal(MigrationResult.Merged, AppPaths.MigrateLegacyData(_base));
        Assert.True(File.Exists(Current("Logs", "errors.log")));
        Assert.True(Directory.Exists(Current("Sessions")));
        Assert.False(Directory.Exists(Legacy()));
    }

    [Fact]
    public void Nothing_to_do_without_a_legacy_folder()
        => Assert.Equal(MigrationResult.NothingToMigrate, AppPaths.MigrateLegacyData(_base));
}
