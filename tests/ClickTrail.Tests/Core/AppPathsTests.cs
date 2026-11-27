using ClickTrail.Core.Storage;
using Xunit;

namespace ClickTrail.Tests.Core;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ct-paths-" + Guid.NewGuid().ToString("N"));
    public AppPathsTests() => Directory.CreateDirectory(_base);
    public void Dispose() { try { Directory.Delete(_base, true); } catch (IOException) { } }

    [Fact]
    public void Legacy_folder_is_moved_with_its_sessions()
    {
        var legacy = Path.Combine(_base, AppPaths.LegacyFolderName, "Sessions", "abc");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "session.json"), "{}");

        Assert.Equal(MigrationResult.Moved, AppPaths.MigrateLegacyData(_base));
        Assert.True(File.Exists(Path.Combine(_base, AppPaths.FolderName, "Sessions", "abc", "session.json")));
        Assert.False(Directory.Exists(Path.Combine(_base, AppPaths.LegacyFolderName)));
    }

    [Fact]
    public void Existing_new_folder_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.Combine(_base, AppPaths.LegacyFolderName));
        Directory.CreateDirectory(Path.Combine(_base, AppPaths.FolderName));
        Assert.Equal(MigrationResult.AlreadyMigrated, AppPaths.MigrateLegacyData(_base));
        Assert.True(Directory.Exists(Path.Combine(_base, AppPaths.LegacyFolderName)));
    }

    [Fact]
    public void Nothing_to_do_without_a_legacy_folder()
        => Assert.Equal(MigrationResult.NothingToMigrate, AppPaths.MigrateLegacyData(_base));
}
