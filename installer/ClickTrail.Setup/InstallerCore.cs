using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;

namespace ClickTrail.Setup;

/// <summary>Where things go. The defaults are the per-user locations; tests point everything at a temporary folder.</summary>
public sealed record InstallEnvironment(
    string InstallDir,
    string StartMenuFolder,
    string DesktopFolder,
    string UninstallKeyPath,
    string SettingsKeyPath,
    string UserDataDir,
    string? ClassesKeyPath = null)
{
    /// <summary>The file type registered for projects, so a double-click opens them in ClickTrail.</summary>
    public const string ProjectExtension = ".ctrail";
    public const string ProgId = "ClickTrail.Project";

    public const string AppName = "ClickTrail";
    public const string AppExe = "ClickTrail.exe";
    public const string UninstallerExe = "Uninstall ClickTrail.exe";
    /// <summary>Lists every file setup installed (relative paths). Uninstall deletes only these files.</summary>
    public const string ManifestFile = "install-manifest.txt";

    public static InstallEnvironment PerUser(string? installDir = null) => new(
        installDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppName,
        @"Software\" + AppName + @"\Install",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName),
        @"Software\Classes");

    public string StartMenuShortcut => Path.Combine(StartMenuFolder, AppName + ".lnk");
    public string DesktopShortcut => Path.Combine(DesktopFolder, AppName + ".lnk");
}

public sealed record InstallOptions(bool DesktopShortcut = true, bool StartMenuShortcut = true);

/// <summary>
/// Per-user installation without administrator rights: files under the install folder, Start menu and desktop
/// shortcuts, and an entry in the Windows "Installed apps" list. Upgrades replace the program files through a staging
/// folder (the old version is restored if anything fails); user data in the app's data folder is never touched.
/// </summary>
public sealed class InstallerCore
{
    private readonly InstallEnvironment _env;

    public InstallerCore(InstallEnvironment env) => _env = env;

    public InstallEnvironment Environment => _env;

    /// <summary>The installed version, or null when ClickTrail is not installed for this user.</summary>
    public string? InstalledVersion()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_env.UninstallKeyPath);
        return key?.GetValue("DisplayVersion") as string;
    }

    /// <summary>Running copies of the installed program (they must close before files can be replaced).</summary>
    public IReadOnlyList<Process> RunningCopies()
    {
        var exe = Path.GetFullPath(Path.Combine(_env.InstallDir, InstallEnvironment.AppExe));
        var result = new List<Process>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(InstallEnvironment.AppExe)))
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) result.Add(p);
                else p.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                p.Dispose();
            }
        }
        return result;
    }

    /// <summary>Installs (or upgrades) from a ZIP of the published program. <paramref name="progress"/> reports 0–100.</summary>
    public void Install(Stream payloadZip, string version, InstallOptions options, IProgress<int>? progress = null)
    {
        var target = Path.GetFullPath(_env.InstallDir);
        if (!IsSafeInstallFolder(target))
            throw new InvalidOperationException($"ClickTrail cannot be installed directly into \"{target}\". Choose a folder of its own.");
        var parent = Path.GetDirectoryName(target) ?? throw new InvalidOperationException("The install folder is not valid.");
        Directory.CreateDirectory(parent);
        var staging = target + ".new-" + Guid.NewGuid().ToString("N")[..8];
        var backup = target + ".old-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            Extract(payloadZip, staging, progress);
            if (!File.Exists(Path.Combine(staging, InstallEnvironment.AppExe)))
                throw new InvalidDataException("The installation package is incomplete (the program file is missing).");
            var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            var installed = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetFullPath(f)[root.Length..]).Append(InstallEnvironment.ManifestFile).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            File.WriteAllLines(Path.Combine(staging, InstallEnvironment.ManifestFile), installed);

            // Swap: current → backup, staging → current; restore on failure.
            bool hadPrevious = Directory.Exists(target);
            if (hadPrevious) Retry(() => Directory.Move(target, backup));
            try
            {
                Retry(() => Directory.Move(staging, target));
            }
            catch
            {
                if (hadPrevious && !Directory.Exists(target)) Directory.Move(backup, target);
                throw;
            }
            if (hadPrevious) TryDeleteDirectory(backup);

            var exe = Path.Combine(target, InstallEnvironment.AppExe);
            if (options.StartMenuShortcut) Shortcuts.Create(_env.StartMenuShortcut, exe, target, "Turn what you do on screen into step-by-step guides");
            else TryDeleteFile(_env.StartMenuShortcut);
            if (options.DesktopShortcut) Shortcuts.Create(_env.DesktopShortcut, exe, target, "Turn what you do on screen into step-by-step guides");
            else TryDeleteFile(_env.DesktopShortcut);

            Register(target, version, options);
            progress?.Report(100);
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    private static void Extract(Stream payloadZip, string staging, IProgress<int>? progress)
    {
        Directory.CreateDirectory(staging);
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        using var zip = new ZipArchive(payloadZip, ZipArchiveMode.Read, leaveOpen: true);
        long total = Math.Max(1, zip.Entries.Sum(e => e.Length)), done = 0;
        foreach (var entry in zip.Entries)
        {
            var path = Path.GetFullPath(Path.Combine(staging, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The installation package contains an invalid path.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(path);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
            done += entry.Length;
            progress?.Report((int)(done * 95 / total));
        }
    }

    private void Register(string target, string version, InstallOptions options)
    {
        var uninstaller = Path.Combine(target, InstallEnvironment.UninstallerExe);
        long sizeKb = new DirectoryInfo(target).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
        using (var key = Registry.CurrentUser.CreateSubKey(_env.UninstallKeyPath))
        {
            key.SetValue("DisplayName", InstallEnvironment.AppName);
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", "ClickTrail project");
            key.SetValue("InstallLocation", target);
            key.SetValue("DisplayIcon", Path.Combine(target, InstallEnvironment.AppExe) + ",0");
            key.SetValue("UninstallString", $"\"{uninstaller}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{uninstaller}\" --uninstall --silent");
            key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeKb), RegistryValueKind.DWord);
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        RegisterFileType(target);
        using var settings = Registry.CurrentUser.CreateSubKey(_env.SettingsKeyPath);
        settings.SetValue("InstallDir", target);
        settings.SetValue("DesktopShortcut", options.DesktopShortcut ? 1 : 0, RegistryValueKind.DWord);
        settings.SetValue("Version", version);
    }

    /// <summary>Per-user file association: .ctrail → ClickTrail.Project → "ClickTrail.exe" "%1".</summary>
    private void RegisterFileType(string target)
    {
        if (_env.ClassesKeyPath is not { } classes) return;
        var exe = Path.Combine(target, InstallEnvironment.AppExe);
        using (var ext = Registry.CurrentUser.CreateSubKey(classes + "\\" + InstallEnvironment.ProjectExtension))
        {
            ext.SetValue("", InstallEnvironment.ProgId);
            ext.SetValue("Content Type", "application/vnd.clicktrail.project+zip");
        }
        using (var prog = Registry.CurrentUser.CreateSubKey(classes + "\\" + InstallEnvironment.ProgId))
        {
            prog.SetValue("", "ClickTrail project");
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", "\"" + exe + "\",0");
            using var command = prog.CreateSubKey(@"shell\open\command");
            command.SetValue("", "\"" + exe + "\" \"%1\"");
        }
        NotifyShell();
    }

    private void UnregisterFileType()
    {
        if (_env.ClassesKeyPath is not { } classes) return;
        string? owner;
        using (var ext = Registry.CurrentUser.OpenSubKey(classes + "\\" + InstallEnvironment.ProjectExtension))
            owner = ext?.GetValue("") as string;
        // Only remove the extension when it still points to ClickTrail (another program may have taken it over).
        if (owner is null || owner == InstallEnvironment.ProgId)
            Registry.CurrentUser.DeleteSubKeyTree(classes + "\\" + InstallEnvironment.ProjectExtension, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(classes + "\\" + InstallEnvironment.ProgId, throwOnMissingSubKey: false);
        NotifyShell();
    }

    private static void NotifyShell()
    {
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } // SHCNE_ASSOCCHANGED: refresh icons and "Open with"
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    /// <summary>The options of the existing installation, so an upgrade keeps the user's choices.</summary>
    public InstallOptions PreviousOptions()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_env.SettingsKeyPath);
        return new InstallOptions(DesktopShortcut: key?.GetValue("DesktopShortcut") is not int v || v != 0);
    }

    /// <summary>Removes program files, shortcuts and the registry entries. User data is removed only when asked.</summary>
    public void Uninstall(bool removeUserData, string? runningUninstallerPath = null)
    {
        var target = Path.GetFullPath(_env.InstallDir);
        if (Directory.Exists(target))
        {
            // Safety first: only a real ClickTrail installation is touched, and only the files setup put there.
            var manifest = Path.Combine(target, InstallEnvironment.ManifestFile);
            if (!IsSafeInstallFolder(target) || !File.Exists(Path.Combine(target, InstallEnvironment.AppExe)) || !File.Exists(manifest))
                throw new InvalidOperationException($"\"{target}\" does not look like a ClickTrail installation, so nothing was removed.");
            var root = target + Path.DirectorySeparatorChar;
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(manifest))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var file = Path.GetFullPath(Path.Combine(target, line.Trim()));
                if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // never outside the folder
                // The uninstaller cannot delete itself while it runs; it is removed by the copy started from TEMP.
                if (runningUninstallerPath is not null && string.Equals(file, Path.GetFullPath(runningUninstallerPath), StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(file, manifest, StringComparison.OrdinalIgnoreCase)) continue;
                TryDeleteFile(file);
                for (var d = Path.GetDirectoryName(file); d is not null && d.Length > target.Length; d = Path.GetDirectoryName(d)) dirs.Add(d);
            }
            if (runningUninstallerPath is null || !Path.GetFullPath(runningUninstallerPath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                TryDeleteFile(manifest);
            foreach (var dir in dirs.OrderByDescending(d => d.Length)) TryDeleteEmptyDirectory(dir);
            TryDeleteEmptyDirectory(target);
        }
        TryDeleteFile(_env.StartMenuShortcut);
        TryDeleteFile(_env.DesktopShortcut);
        Registry.CurrentUser.DeleteSubKeyTree(_env.UninstallKeyPath, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(_env.SettingsKeyPath, throwOnMissingSubKey: false);
        UnregisterFileType();
        var parentKey = Path.GetDirectoryName(_env.SettingsKeyPath);
        if (parentKey is not null)
        {
            using var parent = Registry.CurrentUser.OpenSubKey(parentKey);
            if (parent is { SubKeyCount: 0, ValueCount: 0 }) Registry.CurrentUser.DeleteSubKey(parentKey, throwOnMissingSubKey: false);
        }
        if (removeUserData) TryDeleteDirectory(_env.UserDataDir);
    }

    /// <summary>
    /// Refuses folders that must never be emptied, whatever the registry or command line says: drive roots, the user
    /// profile and its main folders, the temporary folder, Windows and the program-files roots.
    /// </summary>
    public static bool IsSafeInstallFolder(string folder)
    {
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (string.Equals(full, Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? ""), StringComparison.OrdinalIgnoreCase)) return false;
        string[] forbidden =
        {
            Path.GetTempPath(),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        return !forbidden.Where(f => !string.IsNullOrEmpty(f))
            .Any(f => string.Equals(full, Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)), StringComparison.OrdinalIgnoreCase));
    }

    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception ex) when (attempt < 8 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(150 * attempt); // antivirus scanning freshly extracted files, Explorer thumbnails, …
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) Retry(() => File.Delete(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Retry(() => Directory.Delete(path, recursive: true)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try { if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
