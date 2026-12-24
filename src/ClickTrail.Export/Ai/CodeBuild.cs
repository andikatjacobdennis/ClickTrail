using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>
/// Builds the C# code of a video's code scenes with the computer's own C# build tools (version 10 or newer, which build a
/// single file without a project), so code that does not build is found before the video shows it. Each scene's code
/// (and its code before a change) is built once, two at a time, in a folder of its own that is deleted afterwards; the
/// build servers are not kept, so nothing is left running.
/// </summary>
public static partial class CodeBuild
{
    /// <summary>The longest one build may take.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    private static readonly HashSet<string> CSharp = new(StringComparer.OrdinalIgnoreCase) { "csharp", "cs", "c#" };

    [GeneratedRegex(@"\((\d+),(\d+)\): error (CS\d+): (.*?)(?: \[[^\]]*\])?\s*$", RegexOptions.CultureInvariant, ClickTrail.Core.Text.PatternTime.Limit)]
    private static partial Regex Error();

    [GeneratedRegex(@"error (CS\d+): (.*?)(?: \[[^\]]*\])?\s*$", RegexOptions.CultureInvariant, ClickTrail.Core.Text.PatternTime.Limit)]
    private static partial Regex Whole();

    /// <summary>One finding a scene: its errors (up to three), or why it could not be built.</summary>
    public static async Task<IReadOnlyList<ContentNote>> CheckAsync(VideoComposition c, CancellationToken ct = default)
    {
        var jobs = new List<(int Scene, string Which, string Code)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind != SceneKind.Code || s.Language is not { } language || !CSharp.Contains(language)) continue;
            if (!string.IsNullOrWhiteSpace(s.Code)) jobs.Add((i, "code", s.Code));
            if (!string.IsNullOrWhiteSpace(s.Before)) jobs.Add((i, "code before the change", s.Before));
        }
        if (jobs.Count == 0) return Array.Empty<ContentNote>();
        // The same code shown in several scenes is built once.
        var distinct = jobs.Select(j => j.Code).Distinct(StringComparer.Ordinal).ToList();
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var gate = new SemaphoreSlim(2);
            var results = await Task.WhenAll(distinct.Select(async (code, k) =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try { return await BuildAsync(Path.Combine(folder, "scene" + k), code, ct).ConfigureAwait(false); }
                finally { gate.Release(); }
            })).ConfigureAwait(false);
            if (results.FirstOrDefault(r => r.Failure is not null).Failure is { } failure)
                return new[] { new ContentNote(null, "build", "The code could not be built: " + failure) };
            var notes = new List<ContentNote>();
            var said = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (scene, which, code) in jobs)
            {
                var errors = results[distinct.IndexOf(code)].Errors;
                if (errors.Count == 0 || !said.Add(code)) continue;
                var shown = errors.Take(3).Select(e => (e.Line > 0 ? $"line {e.Line}: " : "") + e.Id + " " + e.Text);
                notes.Add(new(scene, "build", $"Scene {scene + 1}, {which}, does not build: " + string.Join("; ", shown)
                    + (errors.Count > 3 ? $"; and {errors.Count - 3} more." : ".")));
            }
            return notes;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Builds one file: its errors (a part of a program, with no place to start, is not an error), or why it could not be built.</summary>
    internal static async Task<(List<(int Line, string Id, string Text)> Errors, string? Failure)> BuildAsync(string folder, string code, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Program.cs");
        await File.WriteAllTextAsync(file, code, new UTF8Encoding(false), ct).ConfigureAwait(false);
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "build", file, "-nologo", "-v", "q", "--disable-build-servers" }) start.ArgumentList.Add(a);
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        Process process;
        try { process = Process.Start(start) ?? throw new Win32Exception(); }
        catch (Win32Exception) { return (new(), "the C# build tools were not found on this computer."); }
        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var errorText = process.StandardError.ReadToEndAsync(ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Longest);
            try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
                ct.ThrowIfCancellationRequested();
                return (new(), $"a build took longer than {Longest.TotalMinutes:0} minutes.");
            }
            string text;
            try { text = await output.ConfigureAwait(false) + "\n" + await errorText.ConfigureAwait(false); }
            catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); throw; }
            var errors = new List<(int, string, string)>();
            foreach (var line in text.Split('\n'))
            {
                if (Error().Match(line) is { Success: true } m)
                    errors.Add((int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[3].Value, m.Groups[4].Value.Trim()));
                else if (Whole().Match(line) is { Success: true } w && w.Groups[1].Value != "CS5001")
                    errors.Add((0, w.Groups[1].Value, w.Groups[2].Value.Trim()));
            }
            errors = errors.Distinct().ToList();
            if (process.ExitCode != 0 && errors.Count == 0 && !text.Contains("CS5001", StringComparison.Ordinal))
            {
                // Not a compile error: the tools are too old for a single file, or something else went wrong.
                var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "the build failed.";
                return (new(), first.Length > 200 ? first[..200] + "…" : first);
            }
            return (errors, null);
        }
    }
}
