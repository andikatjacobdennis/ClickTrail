using System.Globalization;
using System.Reflection;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Services.Dialogs;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>"ClickTrail Settings": output location, screen capture, number of recent screen captures, appearance.</summary>
public sealed partial class SettingsViewModel : BindableBase, IDialogAware
{
    private readonly ISettingsService _settings;
    private readonly IFileDialogService _files;
    private readonly IMessageService _messages;
    private string _outputLocation = "";
    private bool _enableScreenCapture = true;
    private string _recentCaptureCount = RecorderSettings.DefaultRecentScreenCaptureCount.ToString(CultureInfo.CurrentCulture);

    private readonly IDialogService? _dialogs;

    public SettingsViewModel(ISettingsService settings, IFileDialogService files, IMessageService messages, IDialogService? dialogs = null,
        IRegionPicker? regionPicker = null, PresetStore? presets = null, ClickTrail.Core.Video.INarrator? narrator = null,
        ClickTrail.Core.Video.IVoiceModel? voiceModel = null, TextHelpers? helpers = null, NamingProfiles? names = null, INamesUi? namesUi = null,
        ClickTrail.Core.Video.ISoundDevices? soundDevices = null, ClickTrail.Core.Video.ICameraRecorder? cameras = null, ClickTrail.Core.Video.ISpeechReader? speech = null)
    {
        _helpers = helpers;
        NamesCommand = new DelegateCommand(() => namesUi?.Show(new NamesViewModel(names ?? new NamingProfiles(), files)), () => namesUi is not null);
        (_soundDevices, _cameras) = (soundDevices, cameras);
        _presets = presets ?? new PresetStore();
        _narrator = narrator;
        _voices = ListVoices();
        VoicesDownload = new ModelDownload(voiceModel, messages, new ModelWords(T("Natural voices are installed."), size => T($"Natural voices: not downloaded ({size}, once)."),
            T("Downloading natural voices…"), p => T($"Downloading natural voices… {p:P0}"),
            T("The natural voices could not be downloaded. Check that this computer is connected to the internet, then select Download again."),
            T("The natural voices could not be downloaded: "), T("The natural voices could not be removed: ")), RefreshVoices);
        SpeechDownload = new ModelDownload(speech, messages, new ModelWords(T("Speech to text is installed."), size => T($"Speech to text: not downloaded ({size}, once)."),
            T("Downloading speech to text…"), p => T($"Downloading speech to text… {p:P0}"),
            T("Speech to text could not be downloaded. Check that this computer is connected to the internet, then select Download again."),
            T("Speech to text could not be downloaded: "), T("Speech to text could not be removed: ")));
        ApplyPresetCommand = new DelegateCommand(ApplyPreset, () => SelectedPreset is not null);
        SavePresetCommand = new DelegateCommand(SavePreset, () => !string.IsNullOrWhiteSpace(NewPresetName));
        ImportPresetCommand = new DelegateCommand(ImportPreset);
        ExportPresetCommand = new DelegateCommand(ExportPreset, () => SelectedPreset is not null);
        DeletePresetCommand = new DelegateCommand(DeletePreset, () => SelectedPreset is { BuiltIn: false });
        RefreshPresets();
        _dialogs = dialogs;
        _regionPicker = regionPicker;
        PickRegionCommand = new DelegateCommand(() => _ = PickRegionAsync(), () => _regionPicker is not null);
        ShortcutsCommand = new DelegateCommand(() =>
        {
            var before = _settings!.Current.Recording?.Shortcuts;
            _dialogs?.ShowDialog(DialogNames.Shortcuts, new DialogParameters(), _ => { if (_settings.Current.Recording?.Shortcuts != before) ReadShortcuts(); RaisePropertyChanged(nameof(ShortcutsKeys)); });
        }, () => _dialogs is not null);
        _settings = settings;
        _files = files;
        _messages = messages;
        OkCommand = new DelegateCommand(Ok);
        CancelCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.Cancel)));
        BrowseCommand = new DelegateCommand(Browse);
        BrowseImageEditorCommand = new DelegateCommand(() => ImageEditor = _files.ShowOpenDialog(FileKinds.Of(T("Programs"), "*.exe")) ?? ImageEditor);
        Load(settings.Current);
    }

    public string Title => T("ClickTrail Settings");
    public event Action<IDialogResult>? RequestClose;

    public string OutputLocation { get => _outputLocation; set => SetProperty(ref _outputLocation, value); }
    private string _imageEditor = "";
    /// <summary>The program that opens screenshots to change them; empty for the system's.</summary>
    public string ImageEditor { get => _imageEditor; set => SetProperty(ref _imageEditor, value ?? ""); }
    public DelegateCommand BrowseImageEditorCommand { get; }
    public bool EnableScreenCapture
    {
        get => _enableScreenCapture;
        set
        {
            if (SetProperty(ref _enableScreenCapture, value)) RaisePropertyChanged(nameof(DisableScreenCapture));
        }
    }
    public bool DisableScreenCapture { get => !_enableScreenCapture; set => EnableScreenCapture = !value; }
    public string RecentCaptureCount { get => _recentCaptureCount; set => SetProperty(ref _recentCaptureCount, value); }

    // ------------------------------------------------------------ appearance

    private UiStyle _style = UiStyle.Modern;
    private ThemePreference _theme = ThemePreference.System;

    public sealed record StyleChoice(UiStyle Value, string Label);
    public sealed record ThemeChoice(ThemePreference Value, string Label);

    public static IReadOnlyList<StyleChoice> Styles => [new(UiStyle.Modern, T("Modern")), new(UiStyle.Classic, T("Classic"))];
    public static IReadOnlyList<ThemeChoice> Themes => [new(ThemePreference.System, T("System")), new(ThemePreference.Light, T("Light")), new(ThemePreference.Dark, T("Dark"))];

    public UiStyle SelectedStyle
    {
        get => _style;
        set { if (SetProperty(ref _style, value)) RaisePropertyChanged(nameof(IsThemeSelectable)); }
    }

    public ThemePreference SelectedTheme { get => _theme; set => SetProperty(ref _theme, value); }

    /// <summary>The classic look follows the Windows system colours, so light/dark applies to the modern style only.</summary>
    public bool IsThemeSelectable => _style == UiStyle.Modern;

    // The language of the windows. It is taken when ClickTrail starts, because windows that are open keep their words.
    private IReadOnlyList<Choice>? _languages;
    public IReadOnlyList<Choice> Languages => _languages ??=
        [new Choice(null, T($"As the system ({ClickTrail.Core.Text.AppWords.Found(null).Name})")), .. ClickTrail.Core.Text.AppWords.Languages().Select(l => new Choice(l.Code, l.Name))];

    private string? _language;
    public string? SelectedLanguage
    {
        get => _language;
        set { if (SetProperty(ref _language, value)) RaisePropertyChanged(nameof(LanguageNote)); }
    }

    public string LanguageNote => ClickTrail.Core.Text.AppWords.Found(_language).Code == ClickTrail.Core.Text.AppWords.Language ? "" : T("From the next start of ClickTrail.");

    /// <summary>The languages that new guides can be written in.</summary>
    public IReadOnlyList<Choice> GuideLanguages => _guideLanguages ??= [new Choice(null, T("As the windows")), .. Languages.Skip(1)];
    private IReadOnlyList<Choice>? _guideLanguages;
    public string? SelectedGuideLanguage { get => _guideLanguage; set => SetProperty(ref _guideLanguage, value); }
    private string? _guideLanguage;

    public DelegateCommand OkCommand { get; }
    public DelegateCommand CancelCommand { get; }
    public DelegateCommand BrowseCommand { get; }
    /// <summary>Opens the Keyboard shortcuts page from Settings.</summary>
    public DelegateCommand ShortcutsCommand { get; }
    public DelegateCommand RestoreClickDefaultsCommand => _restoreDefaults ??= new DelegateCommand(() => LoadClicks(ClickVisualizationSettings.Defaults));
    private DelegateCommand? _restoreDefaults;

    // ------------------------------------------------------------ recording

    private readonly IRegionPicker? _regionPicker;
    private RecordScope _scope = RecordScope.Everything;
    private string _scopeApp = "";
    private PixelRect? _scopeRegion;
    private int _scopeMonitor;
    private int _countdown;
    private string _maxSteps = "0", _maxMinutes = "0", _ignoredApps = "", _maskedApps = "";
    private bool _globalHotkeys = true, _pauseWhenLocked = true;

    public sealed record ScopeOption(RecordScope Value, string Label);

    public static IReadOnlyList<ScopeOption> ScopeOptions => new[]
    {
        new ScopeOption(RecordScope.Everything, T("Everything")),
        new ScopeOption(RecordScope.OneApp, T("One program only")),
        new ScopeOption(RecordScope.Region, T("An area of the screen only")),
        new ScopeOption(RecordScope.Monitor, T("One screen only")),
    };

    public static IReadOnlyList<int> CountdownOptions { get; } = new[] { 0, 3, 5, 10 };

    /// <summary>"Screen 1 (1920 × 1080)"... for the one-screen choice.</summary>
    public IReadOnlyList<string> Monitors { get; } = SafeMonitors();

    private static IReadOnlyList<string> SafeMonitors()
    {
        try
        {
            return ClickTrail.Windows.DisplayInfo.GetMonitors()
                .Select((m, i) => m.IsPrimary ? T($"Screen {i + 1} ({m.Bounds.Width} × {m.Bounds.Height}, main)") : T($"Screen {i + 1} ({m.Bounds.Width} × {m.Bounds.Height})")).ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return new[] { T("Screen 1") };
        }
    }

    public RecordScope Scope
    {
        get => _scope;
        set
        {
            if (!SetProperty(ref _scope, value)) return;
            RaisePropertyChanged(nameof(IsOneApp));
            RaisePropertyChanged(nameof(IsRegion));
            RaisePropertyChanged(nameof(IsMonitor));
            RaisePropertyChanged(nameof(HasProgramSoundNote));
            RaisePropertyChanged(nameof(WhatIsRecordedText));
        }
    }

    public bool IsOneApp => _scope == RecordScope.OneApp;
    public bool IsRegion => _scope == RecordScope.Region;
    public bool IsMonitor => _scope == RecordScope.Monitor;
    public string ScopeApp { get => _scopeApp; set { if (SetProperty(ref _scopeApp, value ?? "")) RaisePropertyChanged(nameof(WhatIsRecordedText)); } }
    public PixelRect? ScopeRegion
    {
        get => _scopeRegion;
        set { if (SetProperty(ref _scopeRegion, value)) RaisePropertyChanged(nameof(ScopeRegionText)); }
    }
    public string ScopeRegionText => _scopeRegion is { } r ? T($"{r.Width} × {r.Height} at {r.X}, {r.Y}") : T("No area chosen yet");
    public int ScopeMonitor { get => _scopeMonitor; set => SetProperty(ref _scopeMonitor, Math.Max(0, value)); }
    public int CountdownSeconds { get => _countdown; set => SetProperty(ref _countdown, value); }
    public string MaxSteps { get => _maxSteps; set => SetProperty(ref _maxSteps, value ?? ""); }
    public string MaxMinutes { get => _maxMinutes; set => SetProperty(ref _maxMinutes, value ?? ""); }
    public string IgnoredApps { get => _ignoredApps; set => SetProperty(ref _ignoredApps, value ?? ""); }
    public string MaskedApps { get => _maskedApps; set => SetProperty(ref _maskedApps, value ?? ""); }
    public bool GlobalHotkeys { get => _globalHotkeys; set => SetProperty(ref _globalHotkeys, value); }
    public bool PauseWhenLocked { get => _pauseWhenLocked; set => SetProperty(ref _pauseWhenLocked, value); }
    private bool _pageAddresses, _fullAddresses, _readNames = true;
    public bool PageAddresses { get => _pageAddresses; set => SetProperty(ref _pageAddresses, value); }
    public bool FullAddresses { get => _fullAddresses; set => SetProperty(ref _fullAddresses, value); }
    public bool ReadNamesFromScreen { get => _readNames; set => SetProperty(ref _readNames, value); }
    private bool _askBusinessPrograms;
    /// <summary>Ask business programs that answer scripts for names and for the transaction code.</summary>
    public bool AskBusinessPrograms { get => _askBusinessPrograms; set => SetProperty(ref _askBusinessPrograms, value); }
    private bool _nameShortcuts = true;
    /// <summary>Write what a known shortcut does behind its keys.</summary>
    public bool NameShortcuts { get => _nameShortcuts; set => SetProperty(ref _nameShortcuts, value); }
    /// <summary>Opens the names for the shortcuts and controls of programs.</summary>
    public DelegateCommand NamesCommand { get; }
    private bool _programVersions;
    /// <summary>Bug-report mode: each step records the version of the program it happened in.</summary>
    public bool ProgramVersions { get => _programVersions; set => SetProperty(ref _programVersions, value); }

    private bool _keepTyped, _keepShown;
    private string _shownApps = "";
    /// <summary>What is typed into fields is kept as steps.</summary>
    public bool KeepTypedText { get => _keepTyped; set => SetProperty(ref _keepTyped, value); }
    /// <summary>What terminals and code editors show is kept as text under the steps.</summary>
    public bool KeepShownText { get => _keepShown; set => SetProperty(ref _keepShown, value); }
    /// <summary>More programs whose text is kept then, with commas between them.</summary>
    public string ShownTextApps { get => _shownApps; set => SetProperty(ref _shownApps, value ?? ""); }
    /// <summary>False when the organisation has turned it off.</summary>
    public bool TextsAllowed => !Rules.DisableTextRecording;

    private RecordingOptions WithTexts(RecordingOptions o) => o with { KeepTypedText = KeepTypedText, KeepShownText = KeepShownText, ShownTextApps = ProgramNames.ParseList(ShownTextApps) };

    /// <summary>"Some settings are managed by your organisation: ..." (empty when nothing is managed).</summary>
    public string ManagedText => _settings is PolicySettingsService { Policy.IsManaged: true } p
        ? T($"Some settings are set by your organisation: {string.Join(T("; "), p.Policy.Describe())}.")
        : "";
    public bool IsManaged => ManagedText.Length > 0;
    public DelegateCommand PickRegionCommand { get; }

    private int _selectedPage;

    /// <summary>The page shown, by its place in <see cref="PageNames"/>.</summary>
    public int SelectedPage { get => _selectedPage; set => SetProperty(ref _selectedPage, Math.Clamp(value, 0, PageNames.Length - 1)); }

    /// <summary>The page of the text helper.</summary>
    public const int TextHelperPage = 6;

    private async Task PickRegionAsync()
    {
        if (_regionPicker is null) return;
        if (await _regionPicker.PickAsync() is { } r) ScopeRegion = r;
    }

    // ------------------------------------------------------------ presets

    private readonly PresetStore _presets;
    private Preset? _selectedPreset;
    private string _newPresetName = "";
    private static string PresetFilter => FileKinds.Of(T("ClickTrail preset"), "*.ctpreset");

    public System.Collections.ObjectModel.ObservableCollection<Preset> Presets { get; } = new();

    public Preset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (!SetProperty(ref _selectedPreset, value)) return;
            RaisePropertyChanged(nameof(PresetDescription));
            ApplyPresetCommand.RaiseCanExecuteChanged();
            ExportPresetCommand.RaiseCanExecuteChanged();
            DeletePresetCommand.RaiseCanExecuteChanged();
        }
    }

    public string PresetDescription => _selectedPreset?.About ?? T("Choose a preset to see what it sets.");
    public string NewPresetName
    {
        get => _newPresetName;
        set { if (SetProperty(ref _newPresetName, value ?? "")) SavePresetCommand.RaiseCanExecuteChanged(); }
    }

    public DelegateCommand ApplyPresetCommand { get; }
    public DelegateCommand SavePresetCommand { get; }
    public DelegateCommand ImportPresetCommand { get; }
    public DelegateCommand ExportPresetCommand { get; }
    public DelegateCommand DeletePresetCommand { get; }

    private void RefreshPresets(string? select = null)
    {
        Presets.Clear();
        foreach (var p in _presets.All()) Presets.Add(p);
        SelectedPreset = select is null ? null : Presets.FirstOrDefault(p => p.Name == select);
    }

    /// <summary>Fills every page with the preset's values; nothing is stored until OK.</summary>
    private void ApplyPreset()
    {
        if (_selectedPreset is not { } preset) return;
        var current = _settings.Current with
        {
            OutputLocation = string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation.Trim(),
            Video = WithScreenVideo(_settings.Current.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults),
            Recording = WithTexts(_settings.Current.Recording ?? RecordingOptions.Defaults),
        };
        var keep = (OutputLocation, SelectedStyle, SelectedTheme, SelectedLanguage, SelectedGuideLanguage, AfterSaveCopyFolder, AfterSaveCommand, ImageEditor);
        var helper = (HelperOn, HelperAddress, HelperModel, HelperKey, _forgetKey);
        Load(PresetStore.Apply(current, preset));
        (OutputLocation, SelectedStyle, SelectedTheme, SelectedLanguage, SelectedGuideLanguage, AfterSaveCopyFolder, AfterSaveCommand, ImageEditor) = keep;
        (HelperOn, HelperAddress, HelperModel, HelperKey, _forgetKey) = helper;
        RaiseHelper();
        PresetStatus = T($"\"{preset.Title}\" is filled in on every page. Select OK to use it.");
    }

    private string _presetStatus = "";
    public string PresetStatus { get => _presetStatus; private set => SetProperty(ref _presetStatus, value); }

    /// <summary>The settings as entered on all pages, or null with the errors shown.</summary>
    private RecorderSettings? Entered()
    {
        var errors = Build(out var settings);
        if (errors.Count == 0) return settings;
        _messages.ShowError(string.Join("\n", errors));
        return null;
    }

    private void SavePreset()
    {
        if (Entered() is not { } settings) return;
        try
        {
            _presets.Save(NewPresetName.Trim(), T("Saved from Settings"), settings);
            RefreshPresets(NewPresetName.Trim());
            PresetStatus = T($"Saved the preset \"{NewPresetName.Trim()}\".");
            NewPresetName = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _messages.ShowError(T("The preset could not be saved.\n\n") + ex.Message);
        }
    }

    private void ImportPreset()
    {
        var path = _files.ShowOpenDialog(PresetFilter);
        if (path is null) return;
        try
        {
            var preset = _presets.Import(path);
            RefreshPresets(preset.Name);
            PresetStatus = T($"Imported \"{preset.Name}\". Select Apply to use it.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _messages.ShowError(T("The preset could not be imported.\n\n") + ex.Message);
        }
    }

    private void ExportPreset()
    {
        if (_selectedPreset is not { } preset) return;
        var path = _files.ShowSaveFileDialog(PresetFilter, preset.Title + PresetStore.Extension);
        if (path is null) return;
        try
        {
            _presets.Save(preset.Title, preset.About, preset.Settings, path);
            PresetStatus = T($"Exported \"{preset.Title}\" to share with others.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _messages.ShowError(T("The preset could not be exported.\n\n") + ex.Message);
        }
    }

    private void DeletePreset()
    {
        if (_selectedPreset is not { BuiltIn: false } preset) return;
        if (!_messages.AskYesNo(T($"Delete the preset \"{preset.Name}\"?"))) return;
        _presets.Delete(preset);
        RefreshPresets();
    }

    // ------------------------------------------------------------ find a setting

    private string _findText = "";
    private string _findResult = "";

    public string FindText
    {
        get => _findText;
        set
        {
            if (!SetProperty(ref _findText, value ?? "")) return;
            var words = ClickTrail.Core.Text.WordSearch.Words(_findText);
            if (words.Count == 0) { FindResult = ""; return; }
            var hit = SettingSearch.All.FirstOrDefault(e => ClickTrail.Core.Text.WordSearch.Has(words, e.Words, e.Label));
            if (hit.Words is null) { FindResult = T("No setting matches."); return; }
            SelectedPage = hit.Page;
            FindResult = T($"{hit.Label} — on the {PageNames[hit.Page]} page");
        }
    }

    internal static string[] PageNames => [ T("General"), T("Click highlights"), T("Recording"), T("Privacy"), T("Video"), T("Saving"), T("Text helper"), T("Screen video") ];
    public string FindResult { get => _findResult; private set => SetProperty(ref _findResult, value); }

    // The keys of the global shortcuts, which the Keyboard shortcuts page changes.
    private GlobalShortcuts _globalKeys = GlobalShortcuts.Defaults;

    // ------------------------------------------------------------ saved documents

    private string _logoPath = "", _maxImageWidth = "0", _copyFolder = "", _afterCommand = "";
    private string _jpegQuality = ClickTrail.Export.ExportImages.DefaultJpegQuality.ToString(CultureInfo.InvariantCulture);
    private bool _useJpeg, _useWebP;
    private bool _frontMatter;
    private MarkdownNotes _notes = MarkdownNotes.Quote;
    public sealed record NotesOption(MarkdownNotes Value, string Label);
    public static IReadOnlyList<NotesOption> NotesOptions => new[]
    {
        new NotesOption(MarkdownNotes.Quote, T("Quote")),
        new NotesOption(MarkdownNotes.Alert, T("[!NOTE] call-out")),
        new NotesOption(MarkdownNotes.Admonition, T("!!! note")),
    };
    public bool FrontMatter { get => _frontMatter; set => SetProperty(ref _frontMatter, value); }
    public MarkdownNotes MarkdownNotes { get => _notes; set => SetProperty(ref _notes, value); }
    public string AfterSaveCopyFolder { get => _copyFolder; set => SetProperty(ref _copyFolder, value ?? ""); }
    public string AfterSaveCommand { get => _afterCommand; set => SetProperty(ref _afterCommand, value ?? ""); }
    public string LogoPath { get => _logoPath; set => SetProperty(ref _logoPath, value ?? ""); }
    public string MaxImageWidth { get => _maxImageWidth; set => SetProperty(ref _maxImageWidth, value ?? ""); }
    /// <summary>Save screenshots in documents as JPEG (much smaller files) instead of PNG (sharpest).</summary>
    public bool UseJpeg { get => _useJpeg; set => SetProperty(ref _useJpeg, value); }
    /// <summary>Save screenshots in web pages, Markdown and wiki pages as WebP: smaller files, exactly as sharp.</summary>
    public bool UseWebP { get => _useWebP; set => SetProperty(ref _useWebP, value); }
    public string JpegQuality { get => _jpegQuality; set => SetProperty(ref _jpegQuality, value ?? ""); }
    public DelegateCommand BrowseLogoCommand => _browseLogo ??= new DelegateCommand(() =>
    {
        if (_files.ShowOpenDialog(FileKinds.Of(T("PNG picture"), "*.png")) is { } path) LogoPath = path;
    });
    private DelegateCommand? _browseLogo;

    // ------------------------------------------------------------ video

    public static IReadOnlyList<ClickTrail.Core.Video.VideoResolution> VideoSizes => ClickTrail.Core.Video.VideoResolution.Presets;
    public static IReadOnlyList<int> FrameRates => ClickTrail.Core.Video.VideoOptions.FrameRates;
    private ClickTrail.Core.Video.VideoResolution _videoSize = ClickTrail.Core.Video.VideoResolution.Find(null);
    private int _fps = 30;
    private string _secondsPerStep = "3";
    private bool _zoom = true, _titles = true, _keys = true, _ripple = true, _fade = true;
    public ClickTrail.Core.Video.VideoResolution VideoSize { get => _videoSize; set { if (SetProperty(ref _videoSize, value)) RaiseVideoSizes(); } }
    public int FramesPerSecond { get => _fps; set { if (SetProperty(ref _fps, value)) RaiseVideoSizes(); } }
    public string SecondsPerStep { get => _secondsPerStep; set => SetProperty(ref _secondsPerStep, value ?? ""); }
    private string _largestFile = "";
    /// <summary>The most a video's file may take, in megabytes; empty for no limit.</summary>
    public string LargestFile { get => _largestFile; set => SetProperty(ref _largestFile, value ?? ""); }
    public bool ZoomToClick { get => _zoom; set => SetProperty(ref _zoom, value); }
    public bool StepTitles { get => _titles; set => SetProperty(ref _titles, value); }
    public bool KeyOverlay { get => _keys; set => SetProperty(ref _keys, value); }
    public bool ClickRipple { get => _ripple; set => SetProperty(ref _ripple, value); }
    public bool Fade { get => _fade; set => SetProperty(ref _fade, value); }
    public sealed record Choice(string? Value, string Label);

    public static IReadOnlyList<Choice> VideoStyles => new[]
    {
        new Choice(nameof(ClickTrail.Core.Video.VideoStyle.Simple), T("Simple: the steps one after another")),
        new Choice(nameof(ClickTrail.Core.Video.VideoStyle.Tutorial), T("Tutorial: presenter, narration, title and closing cards")),
    };

    public IReadOnlyList<Choice> PersonaChoices { get; } = ClickTrail.Core.Video.Personas.BuiltIn
        .Concat(ClickTrail.Core.Video.Personas.Load(ClickTrail.Core.Video.Personas.DefaultFolder))
        .Select(p => new Choice(p.Id, p.Title)).ToList();

    public IReadOnlyList<Choice> TemplateChoices { get; } = new[] { new Choice(null, T("No template (plain)")) }
        .Concat(ClickTrail.Core.Video.VideoTemplates.All().Select(t => new Choice(t.Id, t.Title))).ToList();

    private string _videoStyle = nameof(ClickTrail.Core.Video.VideoStyle.Simple);
    private string? _persona = ClickTrail.Core.Video.Personas.Default.Id, _template;
    public string VideoStyle
    {
        get => _videoStyle;
        set { if (SetProperty(ref _videoStyle, value ?? nameof(ClickTrail.Core.Video.VideoStyle.Simple))) RaisePropertyChanged(nameof(IsTutorial)); }
    }
    public bool IsTutorial => _videoStyle == nameof(ClickTrail.Core.Video.VideoStyle.Tutorial);
    public string? Persona { get => _persona; set => SetProperty(ref _persona, value); }
    public string? Template { get => _template; set => SetProperty(ref _template, value); }
    private bool _presenter;
    public bool Presenter { get => _presenter; set => SetProperty(ref _presenter, value); }

    public static string DefaultVoice => T("Default voice");
    private readonly ClickTrail.Core.Video.INarrator? _narrator;
    private IReadOnlyList<string> _voices;
    public IReadOnlyList<string> Voices { get => _voices; private set => SetProperty(ref _voices, value); }
    public bool NarrationAvailable => _narrator?.IsAvailable == true;

    /// <summary>The natural voices, which are downloaded once.</summary>
    public ModelDownload VoicesDownload { get; }
    /// <summary>What writes down what is said in recordings, which is downloaded once.</summary>
    public ModelDownload SpeechDownload { get; }

    private IReadOnlyList<string> ListVoices() => new[] { DefaultVoice }.Concat(_narrator?.Voices ?? Array.Empty<string>()).ToList();

    private void RefreshVoices()
    {
        var keep = Voice;
        Voices = ListVoices();
        Voice = Voices.Contains(keep) ? keep : DefaultVoice;
        RaisePropertyChanged(nameof(NarrationAvailable));
    }

    private bool _narrate, _clickSounds;
    private string _voice = DefaultVoice;
    public bool Narrate { get => _narrate; set => SetProperty(ref _narrate, value); }
    public bool ClickSounds { get => _clickSounds; set => SetProperty(ref _clickSounds, value); }
    public string Voice { get => _voice; set => SetProperty(ref _voice, string.IsNullOrEmpty(value) ? DefaultVoice : value); }
    private bool _recordScreen;
    public bool RecordScreen { get => _recordScreen; set => SetProperty(ref _recordScreen, value); }

    private void LoadVideo(ClickTrail.Core.Video.VideoOptions o)
    {
        VideoSize = ClickTrail.Core.Video.VideoResolution.Find(o.Resolution);
        FramesPerSecond = o.FramesPerSecond;
        SecondsPerStep = o.SecondsPerStep.ToString(CultureInfo.CurrentCulture);
        LargestFile = o.Megabytes?.ToString(CultureInfo.CurrentCulture) ?? "";
        (ZoomToClick, StepTitles, KeyOverlay, ClickRipple, Fade) = (o.ZoomToClick, o.StepTitles, o.KeyOverlay, o.ClickRipple, o.Fade);
        LoadScreenVideo(o);
        (Narrate, ClickSounds) = (o.Narrate, o.ClickSounds);
        VideoStyle = o.Style.ToString();
        Persona = PersonaChoices.Any(p => p.Value == o.Persona) ? o.Persona : ClickTrail.Core.Video.Personas.Default.Id;
        Template = TemplateChoices.Any(t => t.Value == o.Template) ? o.Template : null;
        Presenter = o.Presenter;
        Voice = o.Voice is { Length: > 0 } v && Voices.Contains(v) ? v : DefaultVoice;
    }

    private ClickTrail.Core.Video.VideoOptions? BuildVideo(double? largest) =>
        double.TryParse(SecondsPerStep.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var seconds)
            ? WithScreenVideo(new ClickTrail.Core.Video.VideoOptions
            {
                Resolution = VideoSize.Name, FramesPerSecond = FramesPerSecond, SecondsPerStep = seconds, Megabytes = largest,
                ZoomToClick = ZoomToClick, StepTitles = StepTitles, KeyOverlay = KeyOverlay, ClickRipple = ClickRipple, Fade = Fade,
                Narrate = Narrate, ClickSounds = ClickSounds, Voice = Voice == DefaultVoice ? null : Voice,
                Style = IsTutorial ? ClickTrail.Core.Video.VideoStyle.Tutorial : ClickTrail.Core.Video.VideoStyle.Simple,
                Persona = Persona, Template = Template, Presenter = Presenter,
            })
            : null;

    // ------------------------------------------------------------ privacy

    private bool _checkBeforeSaving = true, _hidePasswordFields = true, _findAccountNames = true, _hideWithoutAsking;
    private string _customTerms = "", _hiddenControls = "";
    public bool CheckBeforeSaving { get => _checkBeforeSaving; set => SetProperty(ref _checkBeforeSaving, value); }
    public bool HidePasswordFields { get => _hidePasswordFields; set => SetProperty(ref _hidePasswordFields, value); }
    public bool FindAccountNames { get => _findAccountNames; set => SetProperty(ref _findAccountNames, value); }
    public bool HideWithoutAsking { get => _hideWithoutAsking; set => SetProperty(ref _hideWithoutAsking, value); }
    /// <summary>One word, phrase or /pattern/ per line.</summary>
    public string CustomTerms { get => _customTerms; set => SetProperty(ref _customTerms, value ?? ""); }
    /// <summary>One field to black out per line: "Card number", "orders: Card number", "Account *".</summary>
    public string HiddenControls { get => _hiddenControls; set => SetProperty(ref _hiddenControls, value ?? ""); }

    private void LoadPrivacy(PrivacyOptions o)
    {
        CheckBeforeSaving = o.CheckBeforeSaving;
        HidePasswordFields = o.HidePasswordFields;
        FindAccountNames = o.FindAccountNames;
        HideWithoutAsking = o.HideWithoutAsking;
        CustomTerms = string.Join(Environment.NewLine, o.CustomTerms);
        HiddenControls = string.Join(Environment.NewLine, o.HiddenControls);
    }

    private static List<string> Lines(string text) => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private PrivacyOptions BuildPrivacy() => new()
    {
        CheckBeforeSaving = CheckBeforeSaving,
        HidePasswordFields = HidePasswordFields,
        FindAccountNames = FindAccountNames,
        HideWithoutAsking = HideWithoutAsking,
        CustomTerms = Lines(CustomTerms),
        HiddenControls = Lines(HiddenControls),
    };

    private void LoadRecording(RecordingOptions o)
    {
        Scope = o.Scope;
        ScopeApp = o.ScopeApp ?? "";
        ScopeRegion = o.ScopeRegion;
        ScopeMonitor = o.ScopeMonitor;
        CountdownSeconds = o.CountdownSeconds;
        MaxSteps = o.MaxSteps.ToString(CultureInfo.CurrentCulture);
        MaxMinutes = o.MaxMinutes.ToString(CultureInfo.CurrentCulture);
        IgnoredApps = string.Join(", ", o.IgnoredApps);
        MaskedApps = string.Join(", ", o.MaskedApps);
        GlobalHotkeys = o.GlobalHotkeys;
        PauseWhenLocked = o.PauseWhenLocked;
        ProgramVersions = o.ProgramVersions;
        (PageAddresses, FullAddresses, ReadNamesFromScreen, NameShortcuts) = (o.PageAddresses, o.FullAddresses, o.ReadNamesFromScreen, o.NameShortcuts);
        AskBusinessPrograms = o.AskBusinessPrograms;
        (KeepTypedText, KeepShownText, ShownTextApps) = (o.KeepTypedText, o.KeepShownText, string.Join(", ", o.ShownTextApps ?? Array.Empty<string>()));
        _globalKeys = o.Shortcuts ?? GlobalShortcuts.Defaults;
    }

    /// <summary>The recording options as entered, or an error for a field that is not a whole number.</summary>
    private (RecordingOptions? Options, string? Error) BuildRecording()
    {
        static bool Whole(string s, out int v) => int.TryParse(string.IsNullOrWhiteSpace(s) ? "0" : s.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out v);
        if (!Whole(MaxSteps, out int steps)) return (null, T("The step limit must be a whole number (0 for no limit)."));
        if (!Whole(MaxMinutes, out int minutes)) return (null, T("The time limit must be a whole number of minutes (0 for no limit)."));
        return (WithTexts(new RecordingOptions
        {
            Scope = Scope,
            ScopeApp = string.IsNullOrWhiteSpace(ScopeApp) ? null : ProgramNames.Normalize(ScopeApp),
            ScopeRegion = ScopeRegion,
            ScopeMonitor = ScopeMonitor,
            CountdownSeconds = CountdownSeconds,
            MaxSteps = steps,
            MaxMinutes = minutes,
            IgnoredApps = ProgramNames.ParseList(IgnoredApps),
            MaskedApps = ProgramNames.ParseList(MaskedApps),
            GlobalHotkeys = GlobalHotkeys,
            PauseWhenLocked = PauseWhenLocked,
            ProgramVersions = ProgramVersions,
            PageAddresses = PageAddresses,
            FullAddresses = FullAddresses,
            AskBusinessPrograms = AskBusinessPrograms,
            ReadNamesFromScreen = ReadNamesFromScreen,
            NameShortcuts = NameShortcuts,
            Shortcuts = _globalKeys,
        }), null);
    }

    /// <summary>The keys of the Keyboard shortcuts page, for the button that opens it.</summary>
    public string ShortcutsKeys => new KeyMap(KeyMap.Main, MainActions.All, _settings.Current.Keys)["shortcuts"];

    /// <summary>Takes over the keys that were changed on the Keyboard shortcuts page while the settings were open.</summary>
    private void ReadShortcuts() => _globalKeys = _settings.Current.Recording?.Shortcuts ?? GlobalShortcuts.Defaults;

    // ------------------------------------------------------------ click highlights

    private bool _showLive = true, _showHalo, _annotate = true;
    private double _markerSize = ClickVisualizationSettings.DefaultSize;
    private string _markerColor = ClickVisualizationSettings.DefaultColor;
    private double _opacityPercent = ClickVisualizationSettings.DefaultOpacity * 100;
    private string _animationMs = ClickVisualizationSettings.DefaultAnimationMs.ToString(CultureInfo.CurrentCulture);

    public bool ShowLiveIndicators { get => _showLive; set { if (SetProperty(ref _showLive, value)) RaisePreview(); } }
    public bool ShowCursorHalo { get => _showHalo; set { if (SetProperty(ref _showHalo, value)) RaisePreview(); } }
    public bool AnnotateScreenshots { get => _annotate; set { if (SetProperty(ref _annotate, value)) RaisePreview(); } }
    public double MarkerSize { get => _markerSize; set { if (SetProperty(ref _markerSize, Math.Round(value))) RaisePreview(); } }
    public string MarkerColor { get => _markerColor; set { if (SetProperty(ref _markerColor, value)) RaisePreview(); } }
    public double OpacityPercent { get => _opacityPercent; set { if (SetProperty(ref _opacityPercent, Math.Round(value))) RaisePreview(); } }
    public string AnimationMs { get => _animationMs; set { if (SetProperty(ref _animationMs, value)) RaisePreview(); } }

    public static IReadOnlyList<string> ColorPresets { get; } = new[] { "#FFD400", "#FF9500", "#3DBF4A", "#2F80ED", "#E040A0" };

    /// <summary>The click settings as currently entered (invalid fields fall back to defaults for the preview only).</summary>
    public ClickVisualizationSettings PreviewSettings => BuildClicks(lenient: true)!;

    private void RaisePreview() => RaisePropertyChanged(nameof(PreviewSettings));

    private ClickVisualizationSettings? BuildClicks(bool lenient)
    {
        bool msOk = int.TryParse(AnimationMs?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int ms);
        if (!msOk && !lenient) return null;
        var color = MarkerColor?.Trim() ?? "";
        if (lenient && !ClickVisualizationSettings.TryParseColor(color, out _)) color = ClickVisualizationSettings.DefaultColor;
        var s = new ClickVisualizationSettings
        {
            ShowLiveIndicators = ShowLiveIndicators,
            ShowCursorHalo = ShowCursorHalo,
            AnnotateScreenshots = AnnotateScreenshots,
            Size = MarkerSize,
            Color = color.StartsWith('#') ? color.ToUpperInvariant() : "#" + color.ToUpperInvariant(),
            Opacity = OpacityPercent / 100.0,
            AnimationMs = msOk ? ms : ClickVisualizationSettings.DefaultAnimationMs,
        };
        if (lenient)
        {
            s = s with
            {
                Size = Math.Clamp(s.Size, ClickVisualizationSettings.MinSize, ClickVisualizationSettings.MaxSize),
                Opacity = Math.Clamp(s.Opacity, ClickVisualizationSettings.MinOpacity, ClickVisualizationSettings.MaxOpacity),
                AnimationMs = Math.Clamp(s.AnimationMs, ClickVisualizationSettings.MinAnimationMs, ClickVisualizationSettings.MaxAnimationMs),
            };
        }
        return s;
    }

    private void LoadClicks(ClickVisualizationSettings c)
    {
        ShowLiveIndicators = c.ShowLiveIndicators;
        ShowCursorHalo = c.ShowCursorHalo;
        AnnotateScreenshots = c.AnnotateScreenshots;
        MarkerSize = c.Size;
        MarkerColor = c.Color;
        OpacityPercent = c.Opacity * 100;
        AnimationMs = c.AnimationMs.ToString(CultureInfo.CurrentCulture);
    }

    private void Load(RecorderSettings s)
    {
        OutputLocation = s.OutputLocation ?? "";
        ImageEditor = s.ImageEditor ?? "";
        EnableScreenCapture = s.EnableScreenCapture;
        RecentCaptureCount = s.RecentScreenCaptureCount.ToString(CultureInfo.CurrentCulture);
        SelectedStyle = s.Style;
        SelectedTheme = s.Theme;
        SelectedLanguage = Languages.Any(l => l.Value == s.Language) ? s.Language : null;
        SelectedGuideLanguage = GuideLanguages.Any(l => l.Value == s.GuideLanguage) ? s.GuideLanguage : null;
        LoadClicks(s.Clicks);
        LoadRecording(s.Recording ?? RecordingOptions.Defaults);
        LoadPrivacy(s.Privacy ?? PrivacyOptions.Defaults);
        LoadVideo(s.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults);
        LoadHelper(s.TextHelper ?? TextHelperOptions.Defaults);
        LogoPath = s.LogoPath ?? "";
        FrontMatter = s.Markdown?.FrontMatter ?? false;
        MarkdownNotes = s.Markdown?.Notes ?? MarkdownNotes.Quote;
        WikiText = s.Markdown?.Wiki ?? WikiMarkup.Equals;
        LoadLook(s.Look ?? DocumentLook.Plain);
        AfterSaveCopyFolder = s.AfterSaveCopyFolder ?? "";
        AfterSaveCommand = s.AfterSaveCommand ?? "";
        MaxImageWidth = s.MaxImageWidth.ToString(CultureInfo.CurrentCulture);
        UseWebP = s.WebPImages;
        UseJpeg = s.JpegQuality > 0;
        JpegQuality = (s.JpegQuality > 0 ? s.JpegQuality : ClickTrail.Export.ExportImages.DefaultJpegQuality).ToString(CultureInfo.CurrentCulture);
    }

    private void Browse()
    {
        var path = _files.BrowseOutputLocation(string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation);
        if (path is not null) OutputLocation = path;
    }

    /// <summary>The settings entered on every page; errors for fields that are not numbers.</summary>
    private IReadOnlyList<string> Build(out RecorderSettings settings)
    {
        settings = _settings.Current;
        if (!int.TryParse(RecentCaptureCount.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int count))
            return new[] { T($"The number of recent screen captures to store must be a whole number between {RecorderSettings.MinRecentScreenCaptureCount} and {RecorderSettings.MaxRecentScreenCaptureCount}.") };
        var clicks = BuildClicks(lenient: false);
        if (clicks is null)
            return new[] { T($"The animation duration must be a whole number of milliseconds between {ClickVisualizationSettings.MinAnimationMs} and {ClickVisualizationSettings.MaxAnimationMs}.") };
        var (recording, recordingError) = BuildRecording();
        if (recording is null) return new[] { recordingError! };
        double? largest = null;
        if (!string.IsNullOrWhiteSpace(LargestFile))
        {
            if (!double.TryParse(LargestFile.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double entered))
                return new[] { T("The largest file must be a number of megabytes, such as 25. Leave it empty for no limit.") };
            largest = entered;
        }
        var video = BuildVideo(largest);
        if (video is null) return new[] { T($"The time per step must be a number of seconds, for example 3 or {2.5}.") };
        if (!int.TryParse(string.IsNullOrWhiteSpace(MaxImageWidth) ? "0" : MaxImageWidth.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int maxWidth))
            return new[] { T("The largest screenshot width must be a whole number of pixels (0 to keep screenshots as they are).") };
        int jpegQuality = 0;
        if (UseJpeg && !int.TryParse(JpegQuality.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out jpegQuality))
            return new[] { T("The JPEG quality must be a whole number between 30 and 100.") };
        settings = _settings.Current with
        {
            Recording = recording,
            Privacy = BuildPrivacy(),
            Video = video,
            TextHelper = _helpers is null ? _settings.Current.TextHelper : HelperOptions(),
            LogoPath = string.IsNullOrWhiteSpace(LogoPath) ? null : LogoPath.Trim(),
            Markdown = new MarkdownOptions { FrontMatter = FrontMatter, Notes = MarkdownNotes, Wiki = WikiText },
            Look = BuildLook(),
            AfterSaveCopyFolder = string.IsNullOrWhiteSpace(AfterSaveCopyFolder) ? null : AfterSaveCopyFolder.Trim(),
            AfterSaveCommand = string.IsNullOrWhiteSpace(AfterSaveCommand) ? null : AfterSaveCommand.Trim(),
            MaxImageWidth = maxWidth,
            JpegQuality = UseJpeg ? jpegQuality : 0,
            WebPImages = UseWebP,
            OutputLocation = string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation.Trim(),
            ImageEditor = string.IsNullOrWhiteSpace(ImageEditor) ? null : ImageEditor.Trim().Trim('"'),
            EnableScreenCapture = EnableScreenCapture,
            RecentScreenCaptureCount = count,
            Clicks = clicks,
            Style = SelectedStyle,
            Theme = SelectedTheme,
            Language = SelectedLanguage,
            GuideLanguage = SelectedGuideLanguage,
        };
        return SettingsValidator.Validate(settings);
    }

    /// <summary>Validates and applies. Returns the validation errors (empty on success).</summary>
    internal IReadOnlyList<string> Apply()
    {
        var errors = Build(out var settings);
        if (errors.Count == 0) errors = _settings.TryUpdate(settings);
        return errors.Count == 0 && KeepHelperKey() is { } problem ? new[] { problem } : errors;
    }

    private void Ok()
    {
        var errors = Apply();
        if (errors.Count > 0)
        {
            _messages.ShowError(string.Join("\n", errors));
            return;
        }
        RequestClose?.Invoke(new DialogResult(ButtonResult.OK));
    }

    public bool CanCloseDialog() => true;

    /// <summary>A download that is still going stops with the window.</summary>
    public void OnDialogClosed()
    {
        VoicesDownload.Close();
        SpeechDownload.Close();
        _trying?.Cancel();
    }

    public void OnDialogOpened(IDialogParameters parameters)
    {
        VoicesDownload.Open();
        SpeechDownload.Open();
        Load(_settings.Current);
        if (parameters.TryGetValue<int>("page", out var page)) SelectedPage = page;
    }
}

/// <summary>The project's web pages, opened from About (and only on request).</summary>
public static class ProjectLinks
{
    public const string Home = ClickTrail.Core.Updates.UpdateCheck.Home;
    public const string Problems = Home + "/issues";
    public const string Latest = ClickTrail.Core.Updates.UpdateCheck.LatestPage;
}

public sealed class AboutViewModel : BindableBase, IDialogAware
{
    private readonly IShellService _shell;
    private readonly IClipboardService _clipboard;
    private readonly IMessageService _messages;
    private string _copyStatus = "";

    public AboutViewModel(IShellService shell, IClipboardService clipboard, IMessageService messages)
    {
        _shell = shell;
        _clipboard = clipboard;
        _messages = messages;
        OkCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.OK)));
        var asm = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        VersionNumber = asm.GetName().Version?.ToString(3) ?? "1.0.0";
        Version = T($"Version {VersionNumber} · {(Environment.Is64BitProcess ? T("64-bit") : T("32-bit"))}");
        // "Copyright (c) 2026 ClickTrail Project contributors" from the build, shown with the © sign.
        var copyright = asm.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        Copyright = string.IsNullOrWhiteSpace(copyright)
            ? T("© ClickTrail Project contributors")
            : copyright.Replace("Copyright (c)", "©", StringComparison.OrdinalIgnoreCase).Replace("Copyright", "©", StringComparison.OrdinalIgnoreCase);
        OpenHelpCommand = new DelegateCommand(() => { if (!_shell.OpenHelp()) ShowCannotOpen(T("the user guide")); });
        OpenLinkCommand = new DelegateCommand<string>(url =>
        {
            if (url is not (ProjectLinks.Home or ProjectLinks.Problems or ProjectLinks.Latest)) return;
            if (!_shell.OpenWebPage(url)) ShowCannotOpen(url);
        });
        CopyVersionCommand = new DelegateCommand(() =>
        {
            CopyStatus = _clipboard.SetText(VersionInfo) ? T("Copied.") : T("Could not copy. Try again.");
        });
    }

    public string Title => T("About ClickTrail");
    public event Action<IDialogResult>? RequestClose;
    public DelegateCommand OkCommand { get; }
    public DelegateCommand OpenHelpCommand { get; }
    public DelegateCommand<string> OpenLinkCommand { get; }
    public DelegateCommand CopyVersionCommand { get; }

    public string ProductName => "ClickTrail";
    public string VersionNumber { get; }
    public string Version { get; }
    public string Copyright { get; }
    public string Tagline => T("Do a task on screen once. Get a step-by-step guide and a finished tutorial video.");
    public string Ownership =>
        T("ClickTrail is an independent project. It is free and open source (MIT licence), works offline and keeps your recordings on this computer.");
    public string Privacy =>
        T("Recordings stay on this computer and nothing is uploaded. ClickTrail never records passwords or the clipboard, and the text you " +
        "type only if you turn that on. Screenshots show whatever is on the screen, so review a guide before you share it.");

    public string HomeLink => ProjectLinks.Home;
    public string ProblemsLink => ProjectLinks.Problems;
    public string LatestLink => ProjectLinks.Latest;

    /// <summary>What support needs to know, in a form that pastes into a message or a problem report.</summary>
    public string VersionInfo =>
        $"ClickTrail {VersionNumber} ({(Environment.Is64BitProcess ? T("64-bit") : T("32-bit"))})\n" +
        $"Windows {Environment.OSVersion.Version}\n";

    /// <summary>"Copied." after Copy version information.</summary>
    public string CopyStatus { get => _copyStatus; private set => SetProperty(ref _copyStatus, value); }

    private void ShowCannotOpen(string what) =>
        _messages.ShowError(T($"ClickTrail could not open {what}. Check that a web browser is set up on this computer."));

    public bool CanCloseDialog() => true;
    public void OnDialogClosed() { }
    public void OnDialogOpened(IDialogParameters parameters) { }
}
