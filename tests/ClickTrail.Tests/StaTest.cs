using System.Runtime.ExceptionServices;
using System.Windows;

namespace ClickTrail.Tests;

/// <summary>Runs WPF code on a dedicated STA thread with an Application instance for pack URIs.</summary>
internal static class StaTest
{
    private static readonly object Gate = new();

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                // One WPF test body at a time: WPF keeps process-wide caches (fonts, resources) that are not safe to fill
                // from several UI threads at once, which made view tests fail now and then when run in parallel.
                lock (Gate)
                {
                    if (Application.Current is null)
                    {
                        // Registers the pack:// scheme and makes Application.Current available for resource lookups.
                        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    }
                    MadeUpWords.UseChosen();
                    action();
                }
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
