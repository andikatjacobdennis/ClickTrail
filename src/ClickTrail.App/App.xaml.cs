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
        // The main window is ClickTrail: when it is gone, also before it was ever shown, the program ends.
        if (MainWindow is { } main) main.Closed += (_, _) => Shutdown(0);
        // "/edit" opens only the video editor; the recording toolbar stays away until ClickTrail is started again.
        bool editor = MainWindow is MainWindow && Presentation.Services.InstanceArguments.Parse(_startArgs).EditsOnly;
        if (editor) ((MainWindow)MainWindow!).StayAway(); else base.OnInitialized();
        _instance?.Listen(args => Dispatcher.BeginInvoke(() => HandleArguments(args)), AppLog.Error);
        if (editor) Dispatcher.BeginInvoke(() => HandleArguments(_startArgs));
        else if (_startArgs.Length > 0 && MainWindow is { } shell)
        {
            bool done = false;
            shell.ContentRendered += (_, _) => { if (done) return; done = true; HandleArguments(_startArgs); };
        }
        var settingsService = Container.Resolve<Core.Settings.ISettingsService>();
        var fileSettings = ((settingsService as Core.Settings.PolicySettingsService)?.Inner ?? settingsService) as Core.Settings.JsonFileSettingsService;
        if (fileSettings is { LoadProblem: { } problem })
        {
            AppLog.Error("Settings could not be loaded", null);
            Container.Resolve<Presentation.Services.IMessageService>().ShowInformation(problem);
        }
        if (_cannotCarry) Container.Resolve<Presentation.Services.IMessageService>().ShowInformation(Presentation.Services.AppMessages.CannotCarry);
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        PresentationRegistrations.Register(containerRegistry);
        containerRegistry.Register<MainWindow>();
    }

    private bool _commandLineOnly;
    /// <summary>What to tell the user of a portable copy whose folder cannot be written to.</summary>
    private bool _cannotCarry;
    private Presentation.Services.SingleInstance? _instance;
    private string[] _startArgs = Array.Empty<string>();

    /// <summary>Runs what a launch asked for in the window's view model, and brings the window forward.</summary>
    private void HandleArguments(string[] args)
    {
        var asked = Presentation.Services.InstanceArguments.Parse(args);
        if (MainWindow is { } w && !asked.EditsOnly)
        {
            if (!w.IsVisible && (args.Length == 0 || asked.OpenFile is not null)) w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            if (w.IsVisible) w.Activate();
        }
        if (args.Length == 0) return;
        var vm = Container.Resolve<Presentation.ViewModels.RecorderViewModel>();
        _ = vm.HandleArgumentsAsync(asked);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // How pictures, letters and shader files of 3D scenes are read has to be known before the first check of a video.
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof(ClickTrail.Windows.PolicyReader).Module.ModuleHandle);
        // Before anything is read: an organisation may keep ClickTrail's data in a folder of its own, and a portable copy has it beside the program.
        if (ClickTrail.Windows.PolicyReader.Read().DataFolder is { } asked)
        {
            if (!Core.Storage.AppPaths.Use(asked)) AppLog.Error("The data folder set by policy cannot be used", null);
        }
        else if (!Core.Storage.AppPaths.UsePortable(AppContext.BaseDirectory))
        {
            _cannotCarry = true;
            AppLog.Error("The folder of the portable copy cannot be written to", null);
        }
        // It starts itself once more for work that must not take this one with it: the names in Java programs, and writing down what is said.
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) is { } own && !own.Equals("dotnet", StringComparison.OrdinalIgnoreCase)) ClickTrail.Windows.Helpers.Program = Environment.ProcessPath;
        // "ClickTrail mcp", "ClickTrail export ...": run the command without any window and exit.
        if (CommandLine.IsCommand(e.Args))
        {
            _commandLineOnly = true;
            if (_cannotCarry) try { Console.Error.WriteLine(Presentation.Services.AppMessages.CannotCarry); } catch (IOException) { }
            int code;
            try { code = CommandLine.Run(e.Args); }
            catch (Exception ex)
            {
                AppLog.Error("Command line", ex);
                try { Console.Error.WriteLine("ClickTrail could not finish: " + ex.Message); } catch (IOException) { }
                code = CommandLine.Failed;
            }
            Shutdown(code);
            return;
        }

        // Before the first window or message: the language chosen in the settings, or that of the system.
        Core.Text.AppWords.Use(new Core.Settings.PolicySettingsService(Core.Settings.JsonFileSettingsService.ForReading(), ClickTrail.Windows.PolicyReader.Read()).Current.Language);

        // One ClickTrail per user: a second launch (double-click on a project, /start, /stop...) hands over and exits.
        _instance = Presentation.Services.SingleInstance.Claim();
        if (!_instance.IsFirst && _instance.Forward(e.Args))
        {
            _commandLineOnly = true;
            Shutdown(0);
            return;
        }
        // The running copy did not answer. It may be closing: wait for it a little. If it is still there, it is
        // busy; a second copy beside it would record into the same folders, so say so and stop here.
        if (!_instance.TakeOver(TimeSpan.FromSeconds(5)))
        {
            _commandLineOnly = true;
            MessageBox.Show(Presentation.Services.AppMessages.NotAnswering,
                "ClickTrail", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }
        _startArgs = e.Args;
        // Tooltips: half a second to appear, long enough to read, and shown on greyed-out buttons too.
        Presentation.Controls.Tip.ConfigureDefaults();
        // Data written by versions released before the rename moves to %LOCALAPPDATA%\ClickTrail once. A portable copy leaves the profile alone.
        if (!Core.Storage.AppPaths.IsPortable && Core.Storage.AppPaths.MigrateLegacyData() == Core.Storage.MigrationResult.Failed)
            AppLog.Error("Legacy data folder could not be moved", null);
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true; // keep running: the recording and its journal are intact
            OnUnexpectedUiError(args.Exception);
        };
        // Faults in fire-and-forget tasks must not crash the process later on the finalizer thread.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception", args.Exception?.GetBaseException());
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLog.Error(args.IsTerminating ? "Fatal exception" : "Unhandled exception", args.ExceptionObject as Exception);
            if (args.IsTerminating) EmergencySave();
        };
        base.OnStartup(e);
    }

    private readonly Presentation.Services.ErrorThrottle _errors = new();

    /// <summary>
    /// Logs every unexpected UI error, tells the user about the first one (not about each repeat), and when errors
    /// keep coming, stops a running recording so its steps are kept for review instead of being lost.
    /// </summary>
    private void OnUnexpectedUiError(Exception ex)
    {
        AppLog.Error("Unhandled UI exception", ex);
        if (ex is OutOfMemoryException)
        {
            // Give memory back before trying to show anything.
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
        var reaction = _errors.Register(DateTime.UtcNow);
        if (reaction == Presentation.Services.ErrorThrottle.Reaction.LogOnly) return;
        string message = reaction == Presentation.Services.ErrorThrottle.Reaction.Storm
            ? Presentation.Services.AppMessages.StopsRecording : Presentation.Services.AppMessages.GoesOn(ex.Message);
        try
        {
            if (reaction == Presentation.Services.ErrorThrottle.Reaction.Storm && Container.Resolve<Presentation.ViewModels.RecorderViewModel>() is { } vm
                && vm.State is Core.State.RecorderState.Recording or Core.State.RecorderState.Paused)
            {
                _ = vm.StopAsync();
            }
            MessageBox.Show(message, "ClickTrail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception inner)
        {
            AppLog.Error("Error dialog could not be shown", inner);
        }
    }

    /// <summary>
    /// Last chance before the process ends after a fatal error: write the session summary so the next start can offer
    /// the recording (the step journal is written as each step is recorded, so this only completes it). Bounded: a lock
    /// held by the failing thread must not hang the exit.
    /// </summary>
    private void EmergencySave()
    {
        try
        {
            var recording = Container.Resolve<IRecordingService>();
            var store = Container.Resolve<Core.Storage.IRecordingStore>();
            if (recording.Session is { IsSaved: false } session)
                Task.Run(() => store.Save(session)).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            AppLog.Error("Emergency save failed", ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        if (_commandLineOnly)
        {
            base.OnExit(e);
            return;
        }
        try
        {
            // Releases hooks and completes pending work if the process is ending unexpectedly.
            var recording = Container.Resolve<IRecordingService>();
            recording.ShutdownAsync().Wait(TimeSpan.FromSeconds(5));
            (Container.Resolve<Core.Recording.IUiElementInspectionService>() as IDisposable)?.Dispose();
            (Container.Resolve<Core.Recording.IFieldFinder>() as IDisposable)?.Dispose();
            (Container.Resolve<Core.Recording.IShownTextReader>() as IDisposable)?.Dispose();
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
    private const long MaxLogBytes = 1024 * 1024;

    public static void Error(string context, Exception? ex)
    {
        try
        {
            var dir = Core.Storage.AppPaths.Logs;
            Directory.CreateDirectory(dir);
            var line = $"{DateTimeOffset.Now:O} {context}: {ex?.GetType().FullName} {ex?.HResult:X8}{Environment.NewLine}";
            var path = Path.Combine(dir, "errors.log");
            lock (Gate)
            {
                // Bounded: at most about 2 MB of logs, even if an error repeats for hours.
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxLogBytes) File.Move(path, Path.Combine(dir, "errors.1.log"), overwrite: true);
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // Logging must never fail the application.
        }
    }
}
