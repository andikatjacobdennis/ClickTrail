using System.Diagnostics;
using System.Reflection;

namespace ClickTrail.Setup;

/// <summary>
/// ClickTrail setup and uninstaller (one program, two builds: the setup carries the program files as an embedded
/// package; the uninstaller, copied into the install folder, does not).
/// <code>
///   ClickTrail-Setup.exe                     interactive install or upgrade
///   ClickTrail-Setup.exe --silent [--dir P] [--no-desktop-shortcut] [--launch]
///   "Uninstall ClickTrail.exe" --uninstall [--silent] [--remove-data]
/// </code>
/// Exit codes: 0 success, 1 cancelled, 2 failed, 3 ClickTrail is running.
/// </summary>
internal static class Program
{
    private const string Title = "ClickTrail Setup";

    /// <summary>%TEMP%\ClickTrail-Setup.log: what setup did and, on failure, why (no personal data).</summary>
    internal static readonly string LogPath = Path.Combine(Path.GetTempPath(), "ClickTrail-Setup.log");

    internal static void Log(string message)
    {
        try { File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{System.Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Log("start: " + string.Join(' ', args));
        var a = new HashSet<string>(args.Select(x => x.ToLowerInvariant()));
        bool silent = a.Contains("--silent") || a.Contains("/s") || a.Contains("/quiet");
        string? dir = ValueAfter(args, "--dir");
        try
        {
            if (a.Contains("--uninstall") || Payload() is null)
                return Uninstall(silent, a.Contains("--remove-data"), args);
            return Install(silent, dir, !a.Contains("--no-desktop-shortcut"), a.Contains("--launch"));
        }
        catch (Exception ex)
        {
            Log("failed: " + ex);
            if (!silent) TaskDialogs.Message(Title, "Setup could not finish", ex.Message + "\n\nDetails: " + LogPath, error: true);
            return 2;
        }
    }

    private static string? ValueAfter(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    private static Stream? Payload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");

    private static string Version() =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "2.0.0";

    // ------------------------------------------------------------------ install

    private static int Install(bool silent, string? dir, bool desktopShortcut, bool launch)
    {
        var core = new InstallerCore(InstallEnvironment.PerUser(dir ?? ExistingInstallDir()));
        var version = Version();
        var installed = core.InstalledVersion();
        var options = installed is null ? new InstallOptions(DesktopShortcut: desktopShortcut) : core.PreviousOptions();
        if (silent && !desktopShortcut) options = options with { DesktopShortcut = false };

        if (!silent)
        {
            string instruction = installed is null ? $"Install ClickTrail {version}" : $"Update ClickTrail {installed} to {version}";
            string content =
                "ClickTrail turns what you do on screen into step-by-step guides — free, local and private.\n\n" +
                $"It will be installed for you only (no administrator rights needed) in:\n{core.Environment.InstallDir}\n\n" +
                (installed is null ? "" : "Your settings and recordings are kept.\n\n") +
                "Recordings stay on this computer. Screenshots show whatever is on the screen, so review them before sharing.";
            var r = TaskDialogs.Show(Title, instruction, content,
                new[] { (TaskDialogs.IdOk, installed is null ? "Install" : "Update") }, TaskDialogs.IdOk,
                checkbox: "Create a desktop shortcut", checkedByDefault: options.DesktopShortcut);
            if (r.Button != TaskDialogs.IdOk) return 1;
            options = options with { DesktopShortcut = r.Checked };
        }

        if (!WaitForClose(core, silent)) return 3;

        Exception? error;
        if (silent)
        {
            using var payload = Payload()!;
            core.Install(payload, version, options);
            error = null;
        }
        else
        {
            error = TaskDialogs.Progress(Title, "Installing ClickTrail…", p =>
            {
                using var payload = Payload()!;
                core.Install(payload, version, options, p);
            });
        }
        if (error is not null) throw error;
        Log($"installed {version} to {core.Environment.InstallDir}");

        var exe = Path.Combine(core.Environment.InstallDir, InstallEnvironment.AppExe);
        if (silent)
        {
            if (launch) Start(exe);
            return 0;
        }
        var done = TaskDialogs.Show(Title, "ClickTrail is ready",
            "You can start it from the Start menu" + (options.DesktopShortcut ? " or the desktop." : ".") +
            "\n\nTo remove it later, use Settings › Apps › Installed apps.",
            new[] { (TaskDialogs.IdOk, "Finish") }, TaskDialogs.IdOk,
            checkbox: "Start ClickTrail now", checkedByDefault: true, cancel: false);
        if (done.Checked) Start(exe);
        return 0;
    }

    private static string? ExistingInstallDir()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(InstallEnvironment.PerUser().SettingsKeyPath);
        return key?.GetValue("InstallDir") as string;
    }

    /// <summary>Asks the user to close a running ClickTrail (files cannot be replaced while it runs).</summary>
    private static bool WaitForClose(InstallerCore core, bool silent)
    {
        while (true)
        {
            var running = core.RunningCopies();
            if (running.Count == 0) return true;
            foreach (var p in running) p.Dispose();
            if (silent) return false;
            var r = TaskDialogs.Show(Title, "Please close ClickTrail",
                "ClickTrail is running. Save your recording and close it, then select Retry.",
                new[] { (4 /* IDRETRY */, "Retry") }, 4, warning: true);
            if (r.Button != 4) return false;
        }
    }

    /// <summary>The TEMP copy cannot delete itself while running: a hidden command removes it a moment after exit.</summary>
    private static void ScheduleSelfDelete(string self)
    {
        if (!Path.GetFileName(self).StartsWith("clicktrail-uninstall-", StringComparison.OrdinalIgnoreCase)) return; // only our TEMP copy
        try
        {
            var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add($"ping -n 3 127.0.0.1 >nul & del /f /q \"{self}\"");
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static void Start(string exe)
    {
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    // ------------------------------------------------------------------ uninstall

    private static int Uninstall(bool silent, bool removeData, string[] args)
    {
        var self = Environment.ProcessPath!;
        // The folder comes from the installation record or an explicit --dir — never from where this program runs.
        var installDirectory = ValueAfter(args, "--dir") ?? ExistingInstallDir();
        if (installDirectory is null)
        {
            Log("uninstall: no installation record");
            if (!silent) TaskDialogs.Message("Uninstall ClickTrail", "ClickTrail is not installed", "There is nothing to remove for this user.");
            return 0;
        }
        var core = new InstallerCore(InstallEnvironment.PerUser(installDirectory));

        // The program cannot delete its own file while it runs: continue from a copy in TEMP.
        var installDir = Path.GetFullPath(core.Environment.InstallDir) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(self).StartsWith(installDir, StringComparison.OrdinalIgnoreCase) && !args.Contains("--from-temp"))
        {
            var copy = Path.Combine(Path.GetTempPath(), $"clicktrail-uninstall-{Guid.NewGuid():N}.exe");
            File.Copy(self, copy);
            var psi = new ProcessStartInfo(copy) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            if (ValueAfter(args, "--dir") is null) { psi.ArgumentList.Add("--dir"); psi.ArgumentList.Add(installDirectory); }
            psi.ArgumentList.Add("--from-temp");
            psi.ArgumentList.Add("--parent-pid");
            psi.ArgumentList.Add(System.Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var child = Process.Start(psi)!;
            // Exit now so the copy can delete this file; the copy waits for this process to end first.
            return 0;
        }

        // Running as the TEMP copy: wait until the original uninstaller has exited so its file can be removed.
        if (ValueAfter(args, "--parent-pid") is { } parentText && int.TryParse(parentText, out var parentId))
        {
            try { using var parent = Process.GetProcessById(parentId); parent.WaitForExit(15000); }
            catch (ArgumentException) { /* already gone */ }
        }

        if (!silent)
        {
            var r = TaskDialogs.Show("Uninstall ClickTrail", "Remove ClickTrail from this computer?",
                $"The program in {core.Environment.InstallDir} and its shortcuts will be removed.",
                new[] { (TaskDialogs.IdOk, "Uninstall") }, TaskDialogs.IdOk,
                checkbox: "Also delete my settings and unsaved recordings", checkedByDefault: false);
            if (r.Button != TaskDialogs.IdOk) return 1;
            removeData = r.Checked;
        }
        if (!WaitForClose(core, silent)) return 3;
        core.Uninstall(removeData);
        Log("uninstalled from " + core.Environment.InstallDir);
        if (args.Contains("--from-temp")) ScheduleSelfDelete(self);
        if (!silent) TaskDialogs.Message("Uninstall ClickTrail", "ClickTrail was removed", "Thank you for using ClickTrail.");
        return 0;
    }
}
