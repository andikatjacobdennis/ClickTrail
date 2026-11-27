using System.Windows;
using Prism.DryIoc;
using Prism.Ioc;
using ClickTrail.Core.Recording;
using ClickTrail.Presentation;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;

namespace ClickTrail.App;

/// <summary>
/// Prism bootstrapper. The application is a single window; no regions or modules are used because the
/// toolbar does not need them.
/// </summary>
public partial class App : PrismApplication
{
    protected override Window CreateShell()
    {
        // Apply the saved look before the first window exists, and again whenever the settings change.
        var settings = Container.Resolve<Core.Settings.ISettingsService>();
        var theme = Container.Resolve<Presentation.Services.IThemeService>();
        theme.Apply(settings.Current);
        settings.Changed += (_, s) => theme.Apply(s);
        return Container.Resolve<MainWindow>();
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (Container.Resolve<Core.Settings.ISettingsService>() is Core.Settings.JsonFileSettingsService { LoadProblem: { } problem })
        {
            AppLog.Error("Settings could not be loaded", null);
            Container.Resolve<Presentation.Services.IMessageService>().ShowInformation(problem);
        }
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        PresentationRegistrations.Register(containerRegistry);
        containerRegistry.Register<MainWindow>();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Data written by versions released as "Steps Recorder" moves to %LOCALAPPDATA%\ClickTrail once.
        if (Core.Storage.AppPaths.MigrateLegacyData() == Core.Storage.MigrationResult.Failed)
            AppLog.Error("Legacy data folder could not be moved", null);
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show("An unexpected error occurred. " + args.Exception.Message, "ClickTrail",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled exception", args.ExceptionObject as Exception);
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            // Releases hooks and completes pending work if the process is ending unexpectedly.
            var recording = Container.Resolve<IRecordingService>();
            recording.ShutdownAsync().Wait(TimeSpan.FromSeconds(5));
            (Container.Resolve<Core.Recording.IUiElementInspectionService>() as IDisposable)?.Dispose();
            Container.Resolve<Presentation.Services.ILiveClickOverlay>().Dispose();
            (Container.Resolve<Core.Imaging.IClickAnnotationRenderer>() as IDisposable)?.Dispose();
            (Container.Resolve<Presentation.Services.IThemeService>() as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error("Shutdown", ex);
        }
        base.OnExit(e);
    }
}

/// <summary>
/// Minimal local diagnostics log. It records exception types and messages only: never screen contents,
/// window titles, element names, keys or comments.
/// </summary>
internal static class AppLog
{
    private static readonly object Gate = new();

    public static void Error(string context, Exception? ex)
    {
        try
        {
            var dir = Core.Storage.AppPaths.Logs;
            Directory.CreateDirectory(dir);
            var line = $"{DateTimeOffset.Now:O} {context}: {ex?.GetType().FullName} {ex?.HResult:X8}{Environment.NewLine}";
            lock (Gate) File.AppendAllText(Path.Combine(dir, "errors.log"), line);
        }
        catch
        {
            // Logging must never fail the application.
        }
    }
}
