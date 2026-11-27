using System.Globalization;
using System.Reflection;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Services.Dialogs;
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

    public SettingsViewModel(ISettingsService settings, IFileDialogService files, IMessageService messages, IDialogService? dialogs = null)
    {
        _dialogs = dialogs;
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
        return _settings.TryUpdate(new RecorderSettings
        {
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
    public void OnDialogOpened(IDialogParameters parameters) => Load(_settings.Current);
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
