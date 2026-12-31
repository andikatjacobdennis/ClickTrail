using Prism.Ioc;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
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
        r.RegisterSingleton<TakenKeys>();
        settingsPath ??= sessionRoot is null ? JsonFileSettingsService.DefaultPath : Path.Combine(sessionRoot, "settings.json");
        // Organisation rules (registry policy) are applied on top of the user's settings everywhere.
        var policy = sessionRoot is null ? ClickTrail.Windows.PolicyReader.Read() : OrganizationPolicy.None;
        r.RegisterInstance(policy);
        r.RegisterInstance<ISettingsService>(new PolicySettingsService(new JsonFileSettingsService(settingsPath), policy));
        var root = sessionRoot ?? FileRecordingStore.DefaultRoot;
        r.RegisterInstance<IRecordingStore>(new FileRecordingStore(root));
        r.RegisterInstance<IResourceMonitor>(new SystemResourceMonitor(root));
        // The names of shortcuts and controls are read again for each recording.
        var names = sessionRoot is null ? new NamingProfiles() : new NamingProfiles(Path.Combine(sessionRoot, "names"));
        r.RegisterInstance(names);
        r.RegisterInstance<Func<ClickTrail.Core.Text.StepNaming>>(() => new ClickTrail.Core.Text.StepNaming(names.All(out _)));
        r.RegisterSingleton<IRecordingService, RecordingService>();

        // Windows
        r.RegisterSingleton<IInputObservationService, LowLevelInputObservationService>();
        r.RegisterSingleton<IWindowInfoService, Win32WindowInfoService>();
        r.RegisterSingleton<IUiElementInspectionService, UiAutomationInspectionService>();
        r.RegisterSingleton<IFieldFinder, FieldFinder>();
        r.RegisterSingleton<IKeySigns, KeySigns>();
        // Asked for texts only when Settings says that they are kept.
        r.RegisterSingleton<IShownTextReader, ShownTextReader>();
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
        r.RegisterManySingleton<SpeechToText>(typeof(SpeechToText), typeof(ClickTrail.Core.Video.ISpeechReader));
        r.RegisterSingleton<ClickTrail.Core.Video.INarrator, ComputerVoices>();
        r.RegisterManySingleton<VideoWriter>(typeof(IVideoWriter), typeof(ClickTrail.Export.ICompositionWriter));
        r.RegisterSingleton<IImageResizer, ImageResizer>();
        r.RegisterSingleton<IPdfFontProvider, SystemPdfFonts>();
        r.RegisterSingleton<ClickTrail.Core.Video.IScreenVideoRecorder, ScreenVideoRecorder>();
        // What is recorded beside the screen. No device is opened before a recording starts that asks for it.
        r.RegisterSingleton<ClickTrail.Core.Video.ISoundDevices, SoundDevices>();
        r.RegisterSingleton<ClickTrail.Core.Video.ICameraRecorder, CameraRecorder>();
        r.RegisterSingleton<ClickTrail.Core.Video.IPointerReader, PointerReader>();
        r.RegisterSingleton<ClickTrail.Core.Video.TrackRecorder>(p => new ClickTrail.Core.Video.TrackRecorder(p.Resolve<ClickTrail.Core.Video.ISoundDevices>(),
            p.Resolve<ClickTrail.Core.Video.ICameraRecorder>(), p.Resolve<ClickTrail.Core.Video.IPointerReader>()));
        r.RegisterSingleton<IExportService, RecordingExporter>();

        // The video editor. Each of its windows plays sound by itself.
        if (policy.DisableSoundRecording) r.RegisterSingleton<ClickTrail.Core.Studio.IVoiceInput, ClickTrail.Core.Studio.NoVoiceInput>();
        else r.RegisterSingleton<ClickTrail.Core.Studio.IVoiceInput, WaveInput>();
        r.RegisterSingleton<StudioServices>(p =>
        {
            var (video, composer) = (p.Resolve<IVideoWriter>(), p.Resolve<ClickTrail.Export.ICompositionWriter>());
            var (messages, files, shell, voice) = (p.Resolve<IMessageService>(), p.Resolve<IFileDialogService>(), p.Resolve<IShellService>(), p.Resolve<ClickTrail.Core.Studio.IVoiceInput>());
            var (texts, helpers, settings) = (p.Resolve<IGuideTextUi>(), p.Resolve<TextHelpers>(), p.Resolve<ISettingsService>());
            ClickTrail.Export.Ai.SupportFacts Facts() => ClickTrail.Export.Ai.SupportFacts.Basic(settings.Current, AppPaths.Logs, sessionRoot ?? AppPaths.Sessions);
            return new StudioServices(video, composer, messages, files, shell, () => new WavePlayer(), voice, sessionRoot is null ? AppPaths.Root : Path.Combine(sessionRoot, "studio"), p.Resolve<BackgroundWork>())
                { Texts = texts, Helpers = helpers, Facts = Facts, Settings = settings, NewFaceCamera = policy.DisableCameraRecording ? null : () => new FaceCamera() };
        });
        // What takes long is made in the background, one after another: the editor's videos and guides saved in many forms.
        r.RegisterSingleton<BackgroundWork>(p => StudioServices.WorkIn(sessionRoot is null ? AppPaths.Root : Path.Combine(sessionRoot, "studio"), new ClickTrail.Export.Ai.VideoStudio(p.Resolve<IVideoWriter>()),
            new GuideSaver(GuideFiles.Open, p.Resolve<IVideoWriter>(), p.Resolve<IImageResizer>(), p.Resolve<IPdfFontProvider>(), p.Resolve<ClickTrail.Core.Privacy.ITextRecognizer>(), GuideFiles.Editor), p.Resolve<ISettingsService>()));
        r.RegisterSingleton<ISaveSeveralUi, SaveSeveralUi>();
        r.RegisterSingleton<IStudioUi>(p => new StudioWindows(() => p.Resolve<StudioServices>()));

        // The optional text helper: its key is kept for this Windows user only.
        r.RegisterInstance<ITextHelperKey>(sessionRoot is null ? new ProtectedTextHelperKey() : new ProtectedTextHelperKey(Path.Combine(sessionRoot, "text-helper.key")));
        r.RegisterSingleton<TextHelpers>();

        // Presentation
        r.RegisterSingleton<IMessageService, MessageBoxService>();
        r.RegisterSingleton<IThemeService, ThemeService>();
        r.RegisterSingleton<IStepEditUi, StepEditUi>();
        r.RegisterSingleton<IClipboardService, ClipboardService>();
        r.RegisterSingleton<ICountdownUi, CountdownUi>();
        r.RegisterSingleton<IRegionPicker, RegionPicker>();
        r.RegisterSingleton<IPrivacyUi, PrivacyUi>();
        r.RegisterSingleton<IGuideTextUi, GuideTextUi>();
        r.RegisterSingleton<IStepLibraryUi, StepLibraryUi>();
        r.RegisterSingleton<INamesUi, NamesUi>();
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
