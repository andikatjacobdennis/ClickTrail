using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClickTrail.Core.Settings;

namespace ClickTrail.Core.Storage;

/// <summary>
/// A ZIP for support: versions, settings with personal values removed, and the error logs (which hold exception types
/// only). It never contains recordings, screenshots, step texts, window titles, file names or the user's words.
/// </summary>
public static class Diagnostics
{
    /// <param name="more">Other files to put in, and <paramref name="aboutMore"/> the sentence that says what they are.</param>
    public static void Write(string zipPath, IReadOnlyDictionary<string, string> facts, RecorderSettings? settings, string? logsFolder, string? sessionsFolder,
        IEnumerable<(string Name, byte[] Content)>? more = null, string? aboutMore = null)
    {
        ResilientIO.WriteAtomic(zipPath, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            void Text(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            var about = new StringBuilder();
            foreach (var (k, v) in facts.OrderBy(p => p.Key, StringComparer.Ordinal)) about.Append(k).Append(": ").Append(v).Append('\n');
            if (sessionsFolder is not null) about.Append("Unsaved recordings: ").Append(CountSessions(sessionsFolder)).Append('\n');
            Text("about.txt", about.ToString());
            if (settings is not null) Text("settings.json", JsonSerializer.Serialize(Anonymize(settings), new JsonSerializerOptions { WriteIndented = true }));
            foreach (var log in logsFolder is null ? Array.Empty<string>() : new[] { "errors.log", "errors.1.log" })
            {
                var path = Path.Combine(logsFolder!, log);
                if (File.Exists(path) && new FileInfo(path).Length < 4 * 1024 * 1024) Text(log, File.ReadAllText(path));
            }
            foreach (var (name, content) in more ?? Array.Empty<(string, byte[])>())
            {
                using var to = zip.CreateEntry(name).Open();
                to.Write(content);
            }
            Text("README.txt", "ClickTrail diagnostics. Contains versions, settings without personal values, and error types. " +
                               "No recordings, screenshots, texts, window titles or file names are included.\n" + aboutMore);
        });
    }

    /// <summary>Settings with every personal value replaced by whether it is set (and how many entries a list has).</summary>
    public static object Anonymize(RecorderSettings s) => new
    {
        outputLocation = s.OutputLocation is null ? "not set" : "set (" + Path.GetExtension(s.OutputLocation) + ")",
        s.EnableScreenCapture,
        s.RecentScreenCaptureCount,
        clicks = s.Clicks,
        style = s.Style.ToString(),
        theme = s.Theme.ToString(),
        recording = new
        {
            scope = s.Recording.Scope.ToString(),
            scopeApp = s.Recording.ScopeApp is null ? "not set" : "set",
            scopeRegion = s.Recording.ScopeRegion is null ? "not set" : "set",
            s.Recording.ScopeMonitor,
            s.Recording.CountdownSeconds,
            s.Recording.MaxSteps,
            s.Recording.MaxMinutes,
            ignoredApps = s.Recording.IgnoredApps.Count,
            maskedApps = s.Recording.MaskedApps.Count,
            s.Recording.GlobalHotkeys,
            s.Recording.PauseWhenLocked,
            shortcuts = s.Recording.Shortcuts,
            s.Recording.ProgramVersions,
            s.Recording.KeepTypedText,
            s.Recording.KeepShownText,
            shownTextApps = s.Recording.ShownTextApps.Count,
        },
        screenVideo = new
        {
            on = s.Video.RecordScreen,
            pointer = s.Video.Pointer.ToString(),
            quality = s.Video.Quality.ToString(),
            microphone = s.Video.Sources?.Microphone == true,
            sound = (s.Video.Sources?.Sound ?? ClickTrail.Core.Video.ComputerSound.None).ToString(),
            camera = s.Video.Sources?.Camera == true,
        },
        privacy = new
        {
            s.Privacy.CheckBeforeSaving,
            s.Privacy.HidePasswordFields,
            s.Privacy.FindAccountNames,
            s.Privacy.HideWithoutAsking,
            customTerms = s.Privacy.CustomTerms.Count,
            hiddenControls = s.Privacy.HiddenControls.Count,
        },
    };

    private static int CountSessions(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetDirectories(folder).Length : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
    }
}
