using Prism.Ioc;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;

namespace ClickTrail.Presentation;

/// <summary>Dependency registrations for the whole application (called from the Prism application).</summary>
public static class PresentationRegistrations
{
    /// <param name="sessionRoot">Folder for recordings (tests pass a temporary folder).</param>
    /// <param name="settingsPath">Settings file; defaults to the user's file, or to one inside <paramref name="sessionRoot"/> when that is given.</param>
    public static void Register(IContainerRegistry r, string? sessionRoot = null, string? settingsPath = null)
    {
        // Core
        r.RegisterSingleton<IClock, SystemClock>();
        settingsPath ??= sessionRoot is null ? JsonFileSettingsService.DefaultPath : Path.Combine(sessionRoot, "settings.json");
        // Organisation rules (registry policy) are applied on top of the user's settings everywhere.
        var policy = sessionRoot is null ? ClickTrail.Windows.PolicyReader.Read() : OrganizationPolicy.None;
        r.RegisterInstance(policy);
        r.RegisterInstance<ISettingsService>(new PolicySettingsService(new JsonFileSettingsService(settingsPath), policy));
        var root = sessionRoot ?? FileRecordingStore.DefaultRoot;
        r.RegisterInstance<IRecordingStore>(new FileRecordingStore(root));
        r.RegisterInstance<IResourceMonitor>(new SystemResourceMonitor(root));
        r.RegisterSingleton<IRecordingService, RecordingService>();

        // Windows
        r.RegisterSingleton<IInputObservationService, LowLevelInputObservationService>();
        r.RegisterSingleton<IWindowInfoService, Win32WindowInfoService>();
        r.RegisterSingleton<IUiElementInspectionService, UiAutomationInspectionService>();
        r.RegisterSingleton<IScreenCaptureService, GdiScreenCaptureService>();
        r.RegisterSingleton<IImageEncoder, WicPngEncoder>();
        r.RegisterSingleton<ClickTrail.Core.Editing.IImageDecoder, WicPngEncoder>();
        r.RegisterSingleton<ClickTrail.Core.Editing.ISessionEditor, ClickTrail.Core.Editing.SessionEditor>();
        r.RegisterSingleton<ClickTrail.Core.Editing.IReviewEditor, ClickTrail.Core.Editing.ReviewEditor>();
        // One renderer (one drawing thread) serves click markers during recording and the image editor in the review.
        r.RegisterManySingleton<WpfClickAnnotationRenderer>(typeof(ClickTrail.Core.Imaging.IClickAnnotationRenderer), typeof(ClickTrail.Core.Editing.IImageAnnotator));

        // Export
        r.RegisterSingleton<SystemNarrator>();
        r.RegisterManySingleton<NaturalVoices>(typeof(NaturalVoices), typeof(ClickTrail.Core.Video.IVoiceModel));
        r.RegisterSingleton<ClickTrail.Core.Video.INarrator, ComputerVoices>();
        r.RegisterManySingleton<VideoWriter>(typeof(IVideoWriter), typeof(ClickTrail.Export.ICompositionWriter));
        r.RegisterSingleton<IImageResizer, ImageResizer>();
        r.RegisterSingleton<IPdfFontProvider, SystemPdfFonts>();
        r.RegisterSingleton<ClickTrail.Core.Video.IScreenVideoRecorder, ScreenVideoRecorder>();
        r.RegisterSingleton<IExportService, RecordingExporter>();

        // Presentation
        r.RegisterSingleton<IMessageService, MessageBoxService>();
        r.RegisterSingleton<IThemeService, ThemeService>();
        r.RegisterSingleton<IStepEditUi, StepEditUi>();
        r.RegisterSingleton<IClipboardService, ClipboardService>();
        r.RegisterSingleton<ICountdownUi, CountdownUi>();
        r.RegisterSingleton<IRegionPicker, RegionPicker>();
        r.RegisterSingleton<IPrivacyUi, PrivacyUi>();
        r.RegisterSingleton<ClickTrail.Core.Privacy.ITextRecognizer, SystemTextRecognizer>();
        r.RegisterInstance(sessionRoot is null ? new UiState() : new UiState(Path.Combine(sessionRoot, "ui-state.json")));
        r.RegisterInstance(sessionRoot is null ? new RecentFiles() : new RecentFiles(Path.Combine(sessionRoot, "recent.json")));
        r.RegisterSingleton<IFileDialogService, Win32FileDialogService>();
        r.RegisterSingleton<IShellService, ShellService>();
        r.RegisterSingleton<ICommentUi, CommentUi>();
        r.RegisterSingleton<ILiveClickOverlay, ClickOverlayService>();
        r.RegisterSingleton<RecorderViewModel>();
        r.RegisterDialog<SettingsView, SettingsViewModel>(DialogNames.Settings);
        r.RegisterDialog<AboutView, AboutViewModel>(DialogNames.About);
        r.RegisterDialog<ShortcutsView, ShortcutsViewModel>(DialogNames.Shortcuts);
    }
}
