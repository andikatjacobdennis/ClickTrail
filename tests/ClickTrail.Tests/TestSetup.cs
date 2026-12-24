using System.Runtime.CompilerServices;
using ClickTrail.Core.Video;
using ClickTrail.Windows;

namespace ClickTrail.Tests;

/// <summary>Before any test: what the videos the tests make keep (pieces, earlier versions, stickers) and languages go in a folder of this run's own, not the user's.</summary>
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Start()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-test-pieces-" + Environment.ProcessId);
        RenderCache.DefaultFolder = folder;
        VersionHistory.DefaultFolder = Path.Combine(folder, "versions");
        CompositionRenderer.StickerFolder = Path.Combine(folder, "stickers");
        ClickTrail.Core.Text.WordFile.Folder = Path.Combine(folder, "languages");
        // To try everything as on a computer whose graphics card has no video encoder.
        if (Environment.GetEnvironmentVariable("CT_SOFTWARE_CODER") == "1") VideoWriter.UseHardware = false;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}
