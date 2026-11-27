using Prism.Ioc;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.Storage;
using StepsRecorder.Export;
using StepsRecorder.Presentation.Services;
using StepsRecorder.Presentation.ViewModels;
using StepsRecorder.Presentation.Views;
using StepsRecorder.Windows;

namespace StepsRecorder.Presentation;

/// <summary>Dependency registrations for the whole application (called from the Prism application).</summary>
public static class PresentationRegistrations
{
    public static void Register(IContainerRegistry r, string? sessionRoot = null)
    {
        // Core
        r.RegisterSingleton<IClock, SystemClock>();
        r.RegisterSingleton<ISettingsService, InMemorySettingsService>();
        r.RegisterInstance<IRecordingStore>(new FileRecordingStore(sessionRoot ?? FileRecordingStore.DefaultRoot));
        r.RegisterSingleton<IRecordingService, RecordingService>();

        // Windows
        r.RegisterSingleton<IInputObservationService, LowLevelInputObservationService>();
        r.RegisterSingleton<IWindowInfoService, Win32WindowInfoService>();
        r.RegisterSingleton<IUiElementInspectionService, UiAutomationInspectionService>();
        r.RegisterSingleton<IScreenCaptureService, GdiScreenCaptureService>();
        r.RegisterSingleton<IImageEncoder, WicPngEncoder>();
        r.RegisterSingleton<StepsRecorder.Core.Editing.IImageDecoder, WicPngEncoder>();
        r.RegisterSingleton<StepsRecorder.Core.Editing.ISessionEditor, StepsRecorder.Core.Editing.SessionEditor>();
        r.RegisterSingleton<StepsRecorder.Core.Imaging.IClickAnnotationRenderer, WpfClickAnnotationRenderer>();

        // Export
        r.RegisterSingleton<IExportService, RecordingExporter>();

        // Presentation
        r.RegisterSingleton<IMessageService, MessageBoxService>();
        r.RegisterSingleton<IFileDialogService, Win32FileDialogService>();
        r.RegisterSingleton<IShellService, ShellService>();
        r.RegisterSingleton<ICommentUi, CommentUi>();
        r.RegisterSingleton<ILiveClickOverlay, ClickOverlayService>();
        r.RegisterSingleton<RecorderViewModel>();
        r.RegisterDialog<SettingsView, SettingsViewModel>(DialogNames.Settings);
        r.RegisterDialog<AboutView, AboutViewModel>(DialogNames.About);
    }
}
