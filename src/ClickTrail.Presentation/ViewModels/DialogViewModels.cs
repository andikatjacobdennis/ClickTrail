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
        IRegionPicker? regionPicker = null)
    {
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
    public DelegateCommand PickRegionCommand { get; }

    private int _selectedPage;

    /// <summary>The page shown: 0 General, 1 Click highlights, 2 Recording.</summary>
    public int SelectedPage { get => _selectedPage; set => SetProperty(ref _selectedPage, Math.Clamp(value, 0, 3)); }

    private async Task PickRegionAsync()
    {
        if (_regionPicker is null) return;
        if (await _regionPicker.PickAsync() is { } r) ScopeRegion = r;
    }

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
        }, null);
    }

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
    }

    private void Browse()
    {
        var path = _files.BrowseOutputLocation(string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation);
        if (path is not null) OutputLocation = path;
    }

    /// <summary>Validates and applies. Returns the validation errors (empty on success).</summary>
    internal IReadOnlyList<string> Apply()
    {
        if (!int.TryParse(RecentCaptureCount.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int count))
            return new[] { $"The number of recent screen captures to store must be a whole number between {RecorderSettings.MinRecentScreenCaptureCount} and {RecorderSettings.MaxRecentScreenCaptureCount}." };
        var clicks = BuildClicks(lenient: false);
        if (clicks is null)
            return new[] { $"The animation duration must be a whole number of milliseconds between {ClickVisualizationSettings.MinAnimationMs} and {ClickVisualizationSettings.MaxAnimationMs}." };
        var (recording, recordingError) = BuildRecording();
        if (recording is null) return new[] { recordingError! };
        return _settings.TryUpdate(_settings.Current with
        {
            Recording = recording,
            Privacy = BuildPrivacy(),
            OutputLocation = string.IsNullOrWhiteSpace(OutputLocation) ? null : OutputLocation.Trim(),
            EnableScreenCapture = EnableScreenCapture,
            RecentScreenCaptureCount = count,
            Clicks = clicks,
            Style = SelectedStyle,
            Theme = SelectedTheme,
        });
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
    public void OnDialogClosed() { }
    public void OnDialogOpened(IDialogParameters parameters)
    {
        Load(_settings.Current);
        if (parameters.TryGetValue<int>("page", out var page)) SelectedPage = page;
    }
}

public sealed class AboutViewModel : BindableBase, IDialogAware
{
    public AboutViewModel()
    {
        OkCommand = new DelegateCommand(() => RequestClose?.Invoke(new DialogResult(ButtonResult.OK)));
        var asm = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        Version = "Version " + (asm.GetName().Version?.ToString(3) ?? "1.0.0");
    }

    public string Title => "About ClickTrail";
    public event Action<IDialogResult>? RequestClose;
    public DelegateCommand OkCommand { get; }

    public string ProductName => "ClickTrail";
    public string Version { get; }
    public string Ownership =>
        "ClickTrail turns what you do on screen into step-by-step guides. It is an independent project.";
    public string Privacy =>
        "Recordings stay on this computer. Typed text is not recorded, but screenshots show whatever was visible " +
        "on the screen. Review recordings before sharing them.";

    public bool CanCloseDialog() => true;
    public void OnDialogClosed() { }
    public void OnDialogOpened(IDialogParameters parameters) { }
}
