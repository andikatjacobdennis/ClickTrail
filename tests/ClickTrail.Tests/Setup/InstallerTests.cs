using System.IO.Compression;
using ClickTrail.Setup;
using Microsoft.Win32;
using Xunit;

namespace ClickTrail.Tests.Setup;

/// <summary>Install → upgrade → uninstall against temporary folders and test-only registry keys.</summary>
public sealed class InstallerTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _keyRoot = @"Software\ClickTrailTests\" + Guid.NewGuid().ToString("N");
    private readonly InstallEnvironment _env;
    private readonly InstallerCore _core;

    public InstallerTests()
    {
        _env = new InstallEnvironment(
            Path.Combine(_dir.Path, "Programs", "ClickTrail"),
            Path.Combine(_dir.Path, "StartMenu"),
            Path.Combine(_dir.Path, "Desktop"),
            _keyRoot + @"\Uninstall\ClickTrail",
            _keyRoot + @"\ClickTrail\Install",
            Path.Combine(_dir.Path, "UserData"));
        _core = new InstallerCore(_env);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_keyRoot, throwOnMissingSubKey: false);
        _dir.Dispose();
    }

    private static MemoryStream Payload(string marker, bool withExe = true)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
            if (withExe) Add(InstallEnvironment.AppExe, "exe " + marker);
            Add("lib/ClickTrail.Core.dll", "core " + marker);
            Add(InstallEnvironment.UninstallerExe, "uninstaller");
        }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Install_puts_files_shortcuts_and_registry_entries_in_place()
    {
        var reports = new List<int>();
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions(DesktopShortcut: true), new SyncProgress(reports.Add));

        Assert.Equal("exe v1", File.ReadAllText(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe)));
        Assert.True(File.Exists(Path.Combine(_env.InstallDir, "lib", "ClickTrail.Core.dll")));
        Assert.True(File.Exists(_env.StartMenuShortcut));
        Assert.True(File.Exists(_env.DesktopShortcut));
        Assert.Equal(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe), Shortcuts.ReadTarget(_env.StartMenuShortcut), ignoreCase: true);
        Assert.Equal("2.0.0", _core.InstalledVersion());
        using (var key = Registry.CurrentUser.OpenSubKey(_env.UninstallKeyPath)!)
        {
            Assert.Equal("ClickTrail", key.GetValue("DisplayName"));
            Assert.Contains("--uninstall", (string)key.GetValue("UninstallString")!);
            Assert.Contains("--silent", (string)key.GetValue("QuietUninstallString")!);
            Assert.Equal(1, key.GetValue("NoModify"));
        }
        Assert.Equal(100, reports[^1]);
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetDirectoryName(_env.InstallDir)!), d => d.Contains(".new-") || d.Contains(".old-"));
    }

    [Fact]
    public void Upgrade_replaces_program_files_keeps_user_data_and_honours_the_shortcut_choice()
    {
        Directory.CreateDirectory(_env.UserDataDir);
        File.WriteAllText(Path.Combine(_env.UserDataDir, "settings.json"), "{}");
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions(DesktopShortcut: false));
        File.WriteAllText(Path.Combine(_env.InstallDir, "stale-from-v1.dll"), "old");
        Assert.False(_core.PreviousOptions().DesktopShortcut);

        _core.Install(Payload("v2"), "2.1.0", _core.PreviousOptions());

        Assert.Equal("exe v2", File.ReadAllText(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe)));
        Assert.False(File.Exists(Path.Combine(_env.InstallDir, "stale-from-v1.dll"))); // a clean program folder
        Assert.False(File.Exists(_env.DesktopShortcut));
        Assert.Equal("2.1.0", _core.InstalledVersion());
        Assert.True(File.Exists(Path.Combine(_env.UserDataDir, "settings.json")));
    }

    [Fact]
    public void A_broken_package_leaves_the_existing_installation_untouched()
    {
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions());
        Assert.Throws<InvalidDataException>(() => _core.Install(Payload("v2", withExe: false), "2.1.0", new InstallOptions()));
        Assert.Equal("exe v1", File.ReadAllText(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe)));
        Assert.Equal("2.0.0", _core.InstalledVersion());
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetDirectoryName(_env.InstallDir)!), d => d.Contains(".new-"));
    }

    [Fact]
    public void Package_entries_outside_the_install_folder_are_refused()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("../escaped.txt").Open());
            w.Write("x");
        }
        ms.Position = 0;
        Assert.Throws<InvalidDataException>(() => _core.Install(ms, "2.0.0", new InstallOptions()));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Programs", "escaped.txt")));
    }

    [Fact]
    public void Uninstall_removes_everything_but_keeps_user_data_unless_asked()
    {
        Directory.CreateDirectory(_env.UserDataDir);
        File.WriteAllText(Path.Combine(_env.UserDataDir, "keep.txt"), "x");
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions(DesktopShortcut: true));

        _core.Uninstall(removeUserData: false);
        Assert.False(Directory.Exists(_env.InstallDir));
        Assert.False(File.Exists(_env.StartMenuShortcut));
        Assert.False(File.Exists(_env.DesktopShortcut));
        Assert.Null(_core.InstalledVersion());
        Assert.Null(Registry.CurrentUser.OpenSubKey(_env.SettingsKeyPath));
        Assert.True(File.Exists(Path.Combine(_env.UserDataDir, "keep.txt")));

        _core.Install(Payload("v1"), "2.0.0", new InstallOptions());
        _core.Uninstall(removeUserData: true);
        Assert.False(Directory.Exists(_env.UserDataDir));
    }

    [Fact]
    public void The_running_uninstaller_file_is_skipped_and_everything_else_removed()
    {
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions());
        var self = Path.Combine(_env.InstallDir, InstallEnvironment.UninstallerExe);
        _core.Uninstall(removeUserData: false, runningUninstallerPath: self);
        Assert.True(File.Exists(self));
        Assert.Equal(new[] { InstallEnvironment.UninstallerExe, InstallEnvironment.ManifestFile },
            Directory.GetFileSystemEntries(_env.InstallDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void Uninstall_deletes_only_the_files_setup_installed()
    {
        _core.Install(Payload("v1"), "2.0.0", new InstallOptions());
        var foreign = Path.Combine(_env.InstallDir, "my-notes.txt");
        File.WriteAllText(foreign, "not ours");
        _core.Uninstall(removeUserData: false);
        Assert.True(File.Exists(foreign));                                   // untouched
        Assert.Equal(new[] { "my-notes.txt" }, Directory.GetFileSystemEntries(_env.InstallDir).Select(Path.GetFileName));
    }

    [Fact]
    public void Uninstall_refuses_a_folder_that_is_not_a_clicktrail_installation()
    {
        Directory.CreateDirectory(_env.InstallDir);
        var other = Path.Combine(_env.InstallDir, "important.docx");
        File.WriteAllText(other, "x");
        File.WriteAllText(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe), "x"); // no manifest
        Assert.Throws<InvalidOperationException>(() => _core.Uninstall(removeUserData: false));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void Dangerous_folders_are_never_install_or_uninstall_targets()
    {
        Assert.False(InstallerCore.IsSafeInstallFolder(Path.GetTempPath()));
        Assert.False(InstallerCore.IsSafeInstallFolder(Path.GetTempPath().TrimEnd('\\')));
        Assert.False(InstallerCore.IsSafeInstallFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.False(InstallerCore.IsSafeInstallFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.False(InstallerCore.IsSafeInstallFolder(@"C:\"));
        Assert.False(InstallerCore.IsSafeInstallFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")));
        Assert.True(InstallerCore.IsSafeInstallFolder(InstallEnvironment.PerUser().InstallDir));

        var temp = new InstallerCore(_env with { InstallDir = Path.GetTempPath() });
        Assert.Throws<InvalidOperationException>(() => temp.Uninstall(removeUserData: false));
        Assert.Throws<InvalidOperationException>(() => temp.Install(Payload("v1"), "2.0.0", new InstallOptions()));
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
