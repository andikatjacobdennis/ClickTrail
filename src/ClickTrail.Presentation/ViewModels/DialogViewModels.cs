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
public sealed class SettingsViewModel : BindableBase, IDialogAware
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
        ClickTrail.Core.Video.IVoiceModel? voiceModel = null)
    {
        _presets = presets ?? new PresetStore();
        _narrator = narrator;
        _voiceModel = voiceModel;
        _voices = ListVoices();
        DownloadVoicesCommand = new DelegateCommand(() => _ = DownloadVoicesAsync(), () => _voiceModel is { IsInstalled: false } && _download is null);
        RemoveVoicesCommand = new DelegateCommand(RemoveVoices, () => _voiceModel is { IsInstalled: true } && _download is null);
        CancelVoicesDownloadCommand = new DelegateCommand(() => _download?.Cancel(), () => _download is not null);
        ApplyPresetCommand = new DelegateCommand(ApplyPreset, () => SelectedPreset is not null);
        SavePresetCommand = new DelegateCommand(SavePreset, () => !string.IsNullOrWhiteSpace(NewPresetName));
        ImportPresetCommand = new DelegateCommand(ImportPreset);
        ExportPresetCommand = new DelegateCommand(ExportPreset, () => SelectedPreset is not null);
        DeletePresetCommand = new DelegateCommand(DeletePreset, () => SelectedPreset is { BuiltIn: false });
        RefreshPresets();
        _dialogs = dialogs;
        _regionPicker = regionPicker;
        PickRegionCommand = new DelegateCommand(() => _ = PickRegionAsync(), () => _regionPicker is not null);
        ShortcutsCommand = new DelegateCommand(() => _dialogs?.ShowDialog(DialogNames.Shortcuts, new DialogParameters(), _ => { }),
            () => _dialogs is not null);
        _settings = settings;
        _files = files;
        _messages = messages;
        OkCommand = new DelegateCommand(Ok);
        CancelCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.Cancel)));
        BrowseCommand = new DelegateCommand(Browse);
        Load(settings.Current);
    }

    public string Title => "ClickTrail Settings";
    public event Action<IDialogResult>? RequestClose;

    public string OutputLocation { get => _outputLocation; set => SetProperty(ref _outputLocation, value); }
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

    public static IReadOnlyList<UiStyle> Styles { get; } = Enum.GetValues<UiStyle>();
    public static IReadOnlyList<ThemePreference> Themes { get; } = Enum.GetValues<ThemePreference>();

    public UiStyle SelectedStyle
    {
        get => _style;
        set { if (SetProperty(ref _style, value)) RaisePropertyChanged(nameof(IsThemeSelectable)); }
    }

    public ThemePreference SelectedTheme { get => _theme; set => SetProperty(ref _theme, value); }

    /// <summary>The classic look follows the Windows system colours, so light/dark applies to the modern style only.</summary>
    public bool IsThemeSelectable => _style == UiStyle.Modern;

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

    public static IReadOnlyList<ScopeOption> ScopeOptions { get; } = new[]
    {
        new ScopeOption(RecordScope.Everything, "Everything"),
        new ScopeOption(RecordScope.OneApp, "One program only"),
        new ScopeOption(RecordScope.Region, "An area of the screen only"),
        new ScopeOption(RecordScope.Monitor, "One screen only"),
    };

    public static IReadOnlyList<int> CountdownOptions { get; } = new[] { 0, 3, 5, 10 };

    /// <summary>"Screen 1 (1920 × 1080)"... for the one-screen choice.</summary>
    public IReadOnlyList<string> Monitors { get; } = SafeMonitors();

    private static IReadOnlyList<string> SafeMonitors()
    {
        try
        {
            return ClickTrail.Windows.DisplayInfo.GetMonitors()
                .Select((m, i) => $"Screen {i + 1} ({m.Bounds.Width} × {m.Bounds.Height}{(m.IsPrimary ? ", main" : "")})").ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return new[] { "Screen 1" };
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
        }
    }

    public bool IsOneApp => _scope == RecordScope.OneApp;
    public bool IsRegion => _scope == RecordScope.Region;
    public bool IsMonitor => _scope == RecordScope.Monitor;
    public string ScopeApp { get => _scopeApp; set => SetProperty(ref _scopeApp, value ?? ""); }
    public PixelRect? ScopeRegion
    {
        get => _scopeRegion;
        set { if (SetProperty(ref _scopeRegion, value)) RaisePropertyChanged(nameof(ScopeRegionText)); }
    }
    public string ScopeRegionText => _scopeRegion is { } r ? $"{r.Width} × {r.Height} at {r.X}, {r.Y}" : "No area chosen yet";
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
    private bool _programVersions;
    /// <summary>Bug-report mode: each step records the version of the program it happened in.</summary>
    public bool ProgramVersions { get => _programVersions; set => SetProperty(ref _programVersions, value); }

    /// <summary>"Some settings are managed by your organisation: ..." (empty when nothing is managed).</summary>
    public string ManagedText => _settings is PolicySettingsService { Policy.IsManaged: true } p
        ? "Some settings are set by your organisation: " + string.Join("; ", p.Policy.Describe()) + "."
        : "";
    public bool IsManaged => ManagedText.Length > 0;
    public DelegateCommand PickRegionCommand { get; }

    private int _selectedPage;

    /// <summary>The page shown: 0 General, 1 Click highlights, 2 Recording.</summary>
    public int SelectedPage { get => _selectedPage; set => SetProperty(ref _selectedPage, Math.Clamp(value, 0, 5)); }

    private async Task PickRegionAsync()
    {
        if (_regionPicker is null) return;
        if (await _regionPicker.PickAsync() is { } r) ScopeRegion = r;
    }

    // ------------------------------------------------------------ presets

    private readonly PresetStore _presets;
    private Preset? _selectedPreset;
    private string _newPresetName = "";
    private const string PresetFilter = "ClickTrail preset (*.ctpreset)|*.ctpreset";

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

    public string PresetDescription => _selectedPreset?.Description ?? "Choose a preset to see what it sets.";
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
        var current = _settings.Current with { OutputLocation = string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation.Trim() };
        var keep = (OutputLocation, SelectedStyle, SelectedTheme);
        Load(PresetStore.Apply(current, preset));
        (OutputLocation, SelectedStyle, SelectedTheme) = keep;
        PresetStatus = $"\"{preset.Name}\" is filled in on every page. Select OK to use it.";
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
            _presets.Save(NewPresetName.Trim(), "Saved from Settings", settings);
            RefreshPresets(NewPresetName.Trim());
            PresetStatus = $"Saved the preset \"{NewPresetName.Trim()}\".";
            NewPresetName = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _messages.ShowError("The preset could not be saved.\n\n" + ex.Message);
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
            PresetStatus = $"Imported \"{preset.Name}\". Select Apply to use it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _messages.ShowError("The preset could not be imported.\n\n" + ex.Message);
        }
    }

    private void ExportPreset()
    {
        if (_selectedPreset is not { } preset) return;
        var path = _files.ShowSaveFileDialog(PresetFilter, preset.Name + PresetStore.Extension);
        if (path is null) return;
        try
        {
            _presets.Save(preset.Name, preset.Description, preset.Settings, path);
            PresetStatus = $"Exported \"{preset.Name}\" to share with others.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _messages.ShowError("The preset could not be exported.\n\n" + ex.Message);
        }
    }

    private void DeletePreset()
    {
        if (_selectedPreset is not { BuiltIn: false } preset) return;
        if (!_messages.AskYesNo($"Delete the preset \"{preset.Name}\"?")) return;
        _presets.Delete(preset);
        RefreshPresets();
    }

    // ------------------------------------------------------------ find a setting

    private string _findText = "";
    private string _findResult = "";

    /// <summary>Words people use for each setting, and the page it is on.</summary>
    private static readonly (string Words, int Page, string Label)[] SettingIndex =
    {
        ("output location folder file save default path", 0, "Output Location"),
        ("logo title page brand image width shrink smaller files markdown front matter yaml notes callout admonition wiki copy folder command after save script hook", 5, "Saved documents"),
        ("screen capture screenshots on off enable", 0, "Enable screen capture"),
        ("recent screen captures number keep store how many", 0, "Number of recent screen captures"),
        ("preset profile sop bug report tutorial training privacy first import export", 0, "Presets"),
        ("appearance theme dark light modern classic style colours colors window", 0, "Appearance"),
        ("click effects highlight marker halo pointer cursor size colour color opacity animation ripple", 1, "Click highlights"),
        ("record what scope one program app application area region screen monitor", 2, "Record"),
        ("countdown 3 2 1 delay start", 2, "Countdown"),
        ("stop after limit steps minutes time", 2, "Stop after"),
        ("never record ignore programs skip", 2, "Never record"),
        ("black out mask hide window programs mail chat", 2, "Black out"),
        ("global shortcuts hotkeys keys keyboard ctrl alt f9", 2, "Global shortcuts"),
        ("lock locked pause", 2, "Pause when locked"),
        ("web page address url browser link remote desktop terminal read screen names ocr", 2, "Web pages and screens"),
        ("privacy private check before saving redact secrets email phone card", 3, "Check before saving"),
        ("password fields black out", 3, "Password fields"),
        ("words patterns custom terms names customers regex", 3, "Words to always find"),
        ("video mp4 gif resolution size 4k 8k vga full hd frame rate fps zoom title ripple fade", 4, "Video"),
        ("voice narration narrate speech read aloud sound audio click wav", 4, "Narration and sound"),
    };

    public string FindText
    {
        get => _findText;
        set
        {
            if (!SetProperty(ref _findText, value ?? "")) return;
            var words = _findText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) { FindResult = ""; return; }
            var hit = SettingIndex.FirstOrDefault(e => words.All(w => e.Words.Contains(w, StringComparison.OrdinalIgnoreCase)
                                                                     || e.Label.Contains(w, StringComparison.OrdinalIgnoreCase)));
            if (hit.Words is null) { FindResult = "No setting matches."; return; }
            SelectedPage = hit.Page;
            FindResult = $"{hit.Label} — on the {PageNames[hit.Page]} page";
        }
    }

    private static readonly string[] PageNames = { "General", "Click highlights", "Recording", "Privacy", "Video", "Saving" };
    public string FindResult { get => _findResult; private set => SetProperty(ref _findResult, value); }

    // ------------------------------------------------------------ shortcuts

    private string _keyStart = "", _keyPause = "", _keyStop = "", _keyComment = "", _keyCapture = "";
    public string KeyStart { get => _keyStart; set => SetProperty(ref _keyStart, value ?? ""); }
    public string KeyPause { get => _keyPause; set => SetProperty(ref _keyPause, value ?? ""); }
    public string KeyStop { get => _keyStop; set => SetProperty(ref _keyStop, value ?? ""); }
    public string KeyComment { get => _keyComment; set => SetProperty(ref _keyComment, value ?? ""); }
    public string KeyCapture { get => _keyCapture; set => SetProperty(ref _keyCapture, value ?? ""); }

    // ------------------------------------------------------------ saved documents

    private string _logoPath = "", _maxImageWidth = "0", _copyFolder = "", _afterCommand = "";
    private string _jpegQuality = ClickTrail.Export.ExportImages.DefaultJpegQuality.ToString(CultureInfo.InvariantCulture);
    private bool _useJpeg;
    private bool _frontMatter;
    private MarkdownNotes _notes = MarkdownNotes.Quote;
    public sealed record NotesOption(MarkdownNotes Value, string Label);
    public static IReadOnlyList<NotesOption> NotesOptions { get; } = new[]
    {
        new NotesOption(MarkdownNotes.Quote, "Quote"),
        new NotesOption(MarkdownNotes.Alert, "[!NOTE] call-out"),
        new NotesOption(MarkdownNotes.Admonition, "!!! note"),
    };
    public bool FrontMatter { get => _frontMatter; set => SetProperty(ref _frontMatter, value); }
    public MarkdownNotes MarkdownNotes { get => _notes; set => SetProperty(ref _notes, value); }
    public string AfterSaveCopyFolder { get => _copyFolder; set => SetProperty(ref _copyFolder, value ?? ""); }
    public string AfterSaveCommand { get => _afterCommand; set => SetProperty(ref _afterCommand, value ?? ""); }
    public string LogoPath { get => _logoPath; set => SetProperty(ref _logoPath, value ?? ""); }
    public string MaxImageWidth { get => _maxImageWidth; set => SetProperty(ref _maxImageWidth, value ?? ""); }
    /// <summary>Save screenshots in documents as JPEG (much smaller files) instead of PNG (sharpest).</summary>
    public bool UseJpeg { get => _useJpeg; set => SetProperty(ref _useJpeg, value); }
    public string JpegQuality { get => _jpegQuality; set => SetProperty(ref _jpegQuality, value ?? ""); }
    public DelegateCommand BrowseLogoCommand => _browseLogo ??= new DelegateCommand(() =>
    {
        if (_files.ShowOpenDialog("PNG picture (*.png)|*.png") is { } path) LogoPath = path;
    });
    private DelegateCommand? _browseLogo;

    // ------------------------------------------------------------ video

    public static IReadOnlyList<ClickTrail.Core.Video.VideoResolution> VideoSizes => ClickTrail.Core.Video.VideoResolution.Presets;
    public static IReadOnlyList<int> FrameRates => ClickTrail.Core.Video.VideoOptions.FrameRates;
    private ClickTrail.Core.Video.VideoResolution _videoSize = ClickTrail.Core.Video.VideoResolution.Find(null);
    private int _fps = 30;
    private string _secondsPerStep = "3";
    private bool _zoom = true, _titles = true, _keys = true, _ripple = true, _fade = true;
    public ClickTrail.Core.Video.VideoResolution VideoSize { get => _videoSize; set => SetProperty(ref _videoSize, value); }
    public int FramesPerSecond { get => _fps; set => SetProperty(ref _fps, value); }
    public string SecondsPerStep { get => _secondsPerStep; set => SetProperty(ref _secondsPerStep, value ?? ""); }
    public bool ZoomToClick { get => _zoom; set => SetProperty(ref _zoom, value); }
    public bool StepTitles { get => _titles; set => SetProperty(ref _titles, value); }
    public bool KeyOverlay { get => _keys; set => SetProperty(ref _keys, value); }
    public bool ClickRipple { get => _ripple; set => SetProperty(ref _ripple, value); }
    public bool Fade { get => _fade; set => SetProperty(ref _fade, value); }
    public sealed record Choice(string? Value, string Label);

    public static IReadOnlyList<Choice> VideoStyles { get; } = new[]
    {
        new Choice(nameof(ClickTrail.Core.Video.VideoStyle.Simple), "Simple: the steps one after another"),
        new Choice(nameof(ClickTrail.Core.Video.VideoStyle.Tutorial), "Tutorial: presenter, narration, title and closing cards"),
    };

    public IReadOnlyList<Choice> PersonaChoices { get; } = ClickTrail.Core.Video.Personas.BuiltIn
        .Concat(ClickTrail.Core.Video.Personas.Load(ClickTrail.Core.Video.Personas.DefaultFolder))
        .Select(p => new Choice(p.Id, p.Name)).ToList();

    public IReadOnlyList<Choice> TemplateChoices { get; } = new[] { new Choice(null, "No template (plain)") }
        .Concat(ClickTrail.Core.Video.VideoTemplates.All().Select(t => new Choice(t.Id, t.Name))).ToList();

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

    public const string DefaultVoice = "Default voice";
    private readonly ClickTrail.Core.Video.INarrator? _narrator;
    private readonly ClickTrail.Core.Video.IVoiceModel? _voiceModel;
    private IReadOnlyList<string> _voices;
    private CancellationTokenSource? _download;
    private string _voiceModelStatus = "";
    public IReadOnlyList<string> Voices { get => _voices; private set => SetProperty(ref _voices, value); }
    public bool NarrationAvailable => _narrator?.IsAvailable == true;
    public bool CanManageVoiceModel => _voiceModel is not null;
    public DelegateCommand DownloadVoicesCommand { get; }
    public DelegateCommand RemoveVoicesCommand { get; }
    public DelegateCommand CancelVoicesDownloadCommand { get; }

    /// <summary>"Natural voices: not downloaded (330 MB)", "Downloading… 42%", "installed".</summary>
    public string VoiceModelStatus
    {
        get => _voiceModelStatus.Length > 0 ? _voiceModelStatus
            : _voiceModel is null ? "" : _voiceModel.IsInstalled ? "Natural voices are installed." : $"Natural voices: not downloaded ({_voiceModel.SizeText}, once).";
        private set => SetProperty(ref _voiceModelStatus, value);
    }

    private IReadOnlyList<string> ListVoices() => new[] { DefaultVoice }.Concat(_narrator?.Voices ?? Array.Empty<string>()).ToList();

    private void RefreshVoices()
    {
        var keep = Voice;
        Voices = ListVoices();
        Voice = Voices.Contains(keep) ? keep : DefaultVoice;
        RaisePropertyChanged(nameof(NarrationAvailable));
        VoiceModelStatus = "";
        RaisePropertyChanged(nameof(VoiceModelStatus));
        DownloadVoicesCommand.RaiseCanExecuteChanged();
        RemoveVoicesCommand.RaiseCanExecuteChanged();
        CancelVoicesDownloadCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Downloads the natural voices (on request only; the user is told the size first).</summary>
    public async Task DownloadVoicesAsync()
    {
        if (_voiceModel is null || _download is not null) return;
        _download = new CancellationTokenSource();
        DownloadVoicesCommand.RaiseCanExecuteChanged();
        RemoveVoicesCommand.RaiseCanExecuteChanged();
        CancelVoicesDownloadCommand.RaiseCanExecuteChanged();
        VoiceModelStatus = "Downloading natural voices…";
        try
        {
            var progress = new Progress<double>(p => VoiceModelStatus = $"Downloading natural voices… {p:P0}");
            await _voiceModel.DownloadAsync(progress, _download.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed) _messages.ShowInformation("The download was stopped. Nothing was kept.");
        }
        catch (System.Net.Http.HttpRequestException)
        {
            // Almost always no connection (or a proxy in the way): say what to do, not the socket error.
            if (!_closed) _messages.ShowError("The natural voices could not be downloaded. Check that this computer is connected to the internet, then select Download again.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!_closed) _messages.ShowError("The natural voices could not be downloaded: " + ex.Message);
        }
        finally
        {
            _download.Dispose();
            _download = null;
            RefreshVoices();
        }
    }

    private void RemoveVoices()
    {
        if (_voiceModel is null) return;
        try
        {
            _voiceModel.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The natural voices could not be removed: " + ex.Message);
        }
        RefreshVoices();
    }

    private bool _narrate, _clickSounds;
    private string _voice = DefaultVoice;
    public bool Narrate { get => _narrate; set => SetProperty(ref _narrate, value); }
    public bool ClickSounds { get => _clickSounds; set => SetProperty(ref _clickSounds, value); }
    public string Voice { get => _voice; set => SetProperty(ref _voice, string.IsNullOrEmpty(value) ? DefaultVoice : value); }
    private bool _recordScreen, _cursorInVideo = true;
    public bool RecordScreen { get => _recordScreen; set => SetProperty(ref _recordScreen, value); }
    public bool CursorInVideo { get => _cursorInVideo; set => SetProperty(ref _cursorInVideo, value); }

    private void LoadVideo(ClickTrail.Core.Video.VideoOptions o)
    {
        VideoSize = ClickTrail.Core.Video.VideoResolution.Find(o.Resolution);
        FramesPerSecond = o.FramesPerSecond;
        SecondsPerStep = o.SecondsPerStep.ToString(CultureInfo.CurrentCulture);
        (ZoomToClick, StepTitles, KeyOverlay, ClickRipple, Fade) = (o.ZoomToClick, o.StepTitles, o.KeyOverlay, o.ClickRipple, o.Fade);
        (RecordScreen, CursorInVideo) = (o.RecordScreen, o.ShowCursorInVideo);
        (Narrate, ClickSounds) = (o.Narrate, o.ClickSounds);
        VideoStyle = o.Style.ToString();
        Persona = PersonaChoices.Any(p => p.Value == o.Persona) ? o.Persona : ClickTrail.Core.Video.Personas.Default.Id;
        Template = TemplateChoices.Any(t => t.Value == o.Template) ? o.Template : null;
        Presenter = o.Presenter;
        Voice = o.Voice is { Length: > 0 } v && Voices.Contains(v) ? v : DefaultVoice;
    }

    private ClickTrail.Core.Video.VideoOptions? BuildVideo() =>
        double.TryParse(SecondsPerStep.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var seconds)
            ? new ClickTrail.Core.Video.VideoOptions
            {
                Resolution = VideoSize.Name, FramesPerSecond = FramesPerSecond, SecondsPerStep = seconds,
                ZoomToClick = ZoomToClick, StepTitles = StepTitles, KeyOverlay = KeyOverlay, ClickRipple = ClickRipple, Fade = Fade,
                RecordScreen = RecordScreen, ShowCursorInVideo = CursorInVideo,
                Narrate = Narrate, ClickSounds = ClickSounds, Voice = Voice == DefaultVoice ? null : Voice,
                Style = IsTutorial ? ClickTrail.Core.Video.VideoStyle.Tutorial : ClickTrail.Core.Video.VideoStyle.Simple,
                Persona = Persona, Template = Template, Presenter = Presenter,
            }
            : null;

    // ------------------------------------------------------------ privacy

    private bool _checkBeforeSaving = true, _hidePasswordFields = true;
    private string _customTerms = "";
    public bool CheckBeforeSaving { get => _checkBeforeSaving; set => SetProperty(ref _checkBeforeSaving, value); }
    public bool HidePasswordFields { get => _hidePasswordFields; set => SetProperty(ref _hidePasswordFields, value); }
    /// <summary>One word, phrase or /pattern/ per line.</summary>
    public string CustomTerms { get => _customTerms; set => SetProperty(ref _customTerms, value ?? ""); }

    private void LoadPrivacy(PrivacyOptions o)
    {
        CheckBeforeSaving = o.CheckBeforeSaving;
        HidePasswordFields = o.HidePasswordFields;
        CustomTerms = string.Join(Environment.NewLine, o.CustomTerms);
    }

    private PrivacyOptions BuildPrivacy() => new()
    {
        CheckBeforeSaving = CheckBeforeSaving,
        HidePasswordFields = HidePasswordFields,
        CustomTerms = CustomTerms.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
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
        (PageAddresses, FullAddresses, ReadNamesFromScreen) = (o.PageAddresses, o.FullAddresses, o.ReadNamesFromScreen);
        var k = o.Shortcuts ?? GlobalShortcuts.Defaults;
        (KeyStart, KeyPause, KeyStop, KeyComment, KeyCapture) = (k.StartOrResume, k.Pause, k.Stop, k.Comment, k.CaptureNow);
    }

    /// <summary>The recording options as entered, or an error for a field that is not a whole number.</summary>
    private (RecordingOptions? Options, string? Error) BuildRecording()
    {
        static bool Whole(string s, out int v) => int.TryParse(string.IsNullOrWhiteSpace(s) ? "0" : s.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out v);
        if (!Whole(MaxSteps, out int steps)) return (null, "The step limit must be a whole number (0 for no limit).");
        if (!Whole(MaxMinutes, out int minutes)) return (null, "The time limit must be a whole number of minutes (0 for no limit).");
        return (new RecordingOptions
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
            ReadNamesFromScreen = ReadNamesFromScreen,
            Shortcuts = new GlobalShortcuts
            {
                StartOrResume = Pretty(KeyStart), Pause = Pretty(KeyPause), Stop = Pretty(KeyStop), Comment = Pretty(KeyComment), CaptureNow = Pretty(KeyCapture),
            },
        }, null);
    }

    /// <summary>"ctrl+alt+f9" is stored as "Ctrl+Alt+F9"; anything unparsable is kept as typed so validation can name it.</summary>
    private static string Pretty(string text) => KeyCombo.Parse(text)?.ToString() ?? text.Trim();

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
        EnableScreenCapture = s.EnableScreenCapture;
        RecentCaptureCount = s.RecentScreenCaptureCount.ToString(CultureInfo.CurrentCulture);
        SelectedStyle = s.Style;
        SelectedTheme = s.Theme;
        LoadClicks(s.Clicks);
        LoadRecording(s.Recording ?? RecordingOptions.Defaults);
        LoadPrivacy(s.Privacy ?? PrivacyOptions.Defaults);
        LoadVideo(s.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults);
        LogoPath = s.LogoPath ?? "";
        FrontMatter = s.Markdown?.FrontMatter ?? false;
        MarkdownNotes = s.Markdown?.Notes ?? MarkdownNotes.Quote;
        AfterSaveCopyFolder = s.AfterSaveCopyFolder ?? "";
        AfterSaveCommand = s.AfterSaveCommand ?? "";
        MaxImageWidth = s.MaxImageWidth.ToString(CultureInfo.CurrentCulture);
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
            return new[] { $"The number of recent screen captures to store must be a whole number between {RecorderSettings.MinRecentScreenCaptureCount} and {RecorderSettings.MaxRecentScreenCaptureCount}." };
        var clicks = BuildClicks(lenient: false);
        if (clicks is null)
            return new[] { $"The animation duration must be a whole number of milliseconds between {ClickVisualizationSettings.MinAnimationMs} and {ClickVisualizationSettings.MaxAnimationMs}." };
        var (recording, recordingError) = BuildRecording();
        if (recording is null) return new[] { recordingError! };
        var video = BuildVideo();
        if (video is null) return new[] { "The time per step must be a number of seconds, for example 3 or 2.5." };
        if (!int.TryParse(string.IsNullOrWhiteSpace(MaxImageWidth) ? "0" : MaxImageWidth.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int maxWidth))
            return new[] { "The largest screenshot width must be a whole number of pixels (0 to keep screenshots as they are)." };
        int jpegQuality = 0;
        if (UseJpeg && !int.TryParse(JpegQuality.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out jpegQuality))
            return new[] { "The JPEG quality must be a whole number between 30 and 100." };
        settings = _settings.Current with
        {
            Recording = recording,
            Privacy = BuildPrivacy(),
            Video = video,
            LogoPath = string.IsNullOrWhiteSpace(LogoPath) ? null : LogoPath.Trim(),
            Markdown = new MarkdownOptions { FrontMatter = FrontMatter, Notes = MarkdownNotes },
            AfterSaveCopyFolder = string.IsNullOrWhiteSpace(AfterSaveCopyFolder) ? null : AfterSaveCopyFolder.Trim(),
            AfterSaveCommand = string.IsNullOrWhiteSpace(AfterSaveCommand) ? null : AfterSaveCommand.Trim(),
            MaxImageWidth = maxWidth,
            JpegQuality = UseJpeg ? jpegQuality : 0,
            OutputLocation = string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation.Trim(),
            EnableScreenCapture = EnableScreenCapture,
            RecentScreenCaptureCount = count,
            Clicks = clicks,
            Style = SelectedStyle,
            Theme = SelectedTheme,
        };
        return SettingsValidator.Validate(settings);
    }

    /// <summary>Validates and applies. Returns the validation errors (empty on success).</summary>
    internal IReadOnlyList<string> Apply()
    {
        var errors = Build(out var settings);
        return errors.Count > 0 ? errors : _settings.TryUpdate(settings);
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

    /// <summary>
    /// A download still going stops with the window: its progress shows only here, and a large download running on
    /// unseen, then popping up a message later, would surprise.
    /// </summary>
    public void OnDialogClosed()
    {
        _closed = true;
        _download?.Cancel();
    }

    private bool _closed;

    public void OnDialogOpened(IDialogParameters parameters)
    {
        _closed = false;
        Load(_settings.Current);
        if (parameters.TryGetValue<int>("page", out var page)) SelectedPage = page;
    }
}

/// <summary>The project's web pages, opened from About (and only on request).</summary>
public static class ProjectLinks
{
    public const string Home = "https://github.com/andikatjacobdennis/ClickTrail";
    public const string Problems = Home + "/issues";
    public const string Latest = Home + "/releases/latest";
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
        Version = $"Version {VersionNumber} · {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}";
        // "Copyright (c) 2026 ClickTrail Project contributors" from the build, shown with the © sign.
        var copyright = asm.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        Copyright = string.IsNullOrWhiteSpace(copyright)
            ? "© ClickTrail Project contributors"
            : copyright.Replace("Copyright (c)", "©", StringComparison.OrdinalIgnoreCase).Replace("Copyright", "©", StringComparison.OrdinalIgnoreCase);
        OpenHelpCommand = new DelegateCommand(() => { if (!_shell.OpenHelp()) ShowCannotOpen("the user guide"); });
        OpenLinkCommand = new DelegateCommand<string>(url =>
        {
            if (url is not (ProjectLinks.Home or ProjectLinks.Problems or ProjectLinks.Latest)) return;
            if (!_shell.OpenWebPage(url)) ShowCannotOpen(url);
        });
        CopyVersionCommand = new DelegateCommand(() =>
        {
            CopyStatus = _clipboard.SetText(VersionInfo) ? "Copied." : "Could not copy. Try again.";
        });
    }

    public string Title => "About ClickTrail";
    public event Action<IDialogResult>? RequestClose;
    public DelegateCommand OkCommand { get; }
    public DelegateCommand OpenHelpCommand { get; }
    public DelegateCommand<string> OpenLinkCommand { get; }
    public DelegateCommand CopyVersionCommand { get; }

    public string ProductName => "ClickTrail";
    public string VersionNumber { get; }
    public string Version { get; }
    public string Copyright { get; }
    public string Tagline => "Do a task on screen once. Get a step-by-step guide and a finished tutorial video.";
    public string Ownership =>
        "ClickTrail is an independent project. It is free, works offline and keeps your recordings on this computer.";
    public string Privacy =>
        "Recordings stay on this computer and nothing is uploaded. ClickTrail never records the text you type, " +
        "passwords or the clipboard. Screenshots show whatever is on the screen, so review a guide before you share it.";

    public string HomeLink => ProjectLinks.Home;
    public string ProblemsLink => ProjectLinks.Problems;
    public string LatestLink => ProjectLinks.Latest;

    /// <summary>What support needs to know, in a form that pastes into a message or a problem report.</summary>
    public string VersionInfo =>
        $"ClickTrail {VersionNumber} ({(Environment.Is64BitProcess ? "64-bit" : "32-bit")})\n" +
        $"Windows {Environment.OSVersion.Version}\n";

    /// <summary>"Copied." after Copy version information.</summary>
    public string CopyStatus { get => _copyStatus; private set => SetProperty(ref _copyStatus, value); }

    private void ShowCannotOpen(string what) =>
        _messages.ShowError($"ClickTrail could not open {what}. Check that a web browser is set up on this computer.");

    public bool CanCloseDialog() => true;
    public void OnDialogClosed() { }
    public void OnDialogOpened(IDialogParameters parameters) { }
}
