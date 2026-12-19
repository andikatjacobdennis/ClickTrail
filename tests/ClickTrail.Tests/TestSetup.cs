using System.Runtime.CompilerServices;
using ClickTrail.Windows;

namespace ClickTrail.Tests;

/// <summary>Before any test: pieces of the videos the tests make are kept in a folder of this run's own, not the user's.</summary>
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Start()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-test-pieces-" + Environment.ProcessId);
        RenderCache.DefaultFolder = folder;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}
