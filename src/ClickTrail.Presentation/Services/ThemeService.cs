using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using ClickTrail.Core.Settings;

namespace ClickTrail.Presentation.Services;

/// <summary>The concrete look in use: a metrics set plus a colour palette (and, for the modern ones, the WPF Fluent theme).</summary>
public enum ThemeVariant
{
    Classic,
    ModernLight,
    ModernDark,
}

public interface IThemeService
{
    ThemeVariant Current { get; }
    /// <summary>Applies the style and theme from the settings to the application and every open window.</summary>
    void Apply(RecorderSettings settings);
    event EventHandler<ThemeVariant>? Changed;
}

/// <summary>
/// Switches the application between the classic look and the modern Fluent look (light or dark) while it runs.
/// Styles reference brushes and metrics with DynamicResource, so replacing two merged dictionaries restyles
/// every window at once. With <see cref="ThemePreference.System"/> the Windows "app mode" is followed live.
/// </summary>
public sealed class ThemeService : IThemeService, IDisposable
{
    private const string Base = "pack://application:,,,/ClickTrail.Presentation;component/Themes/";
    internal const string ControlsUri = Base + "Controls.xaml";
    private static bool _classHandlerRegistered;

    private RecorderSettings _settings = new();
    private bool _listening;

    public ThemeVariant Current { get; private set; } = ThemeVariant.Classic;
    public event EventHandler<ThemeVariant>? Changed;

    /// <summary>Pure choice of the variant, so it can be tested without a UI.</summary>
    public static ThemeVariant Resolve(UiStyle style, ThemePreference theme, bool systemUsesDarkMode) => style switch
    {
        UiStyle.Classic => ThemeVariant.Classic,
        _ => theme switch
        {
            ThemePreference.Dark => ThemeVariant.ModernDark,
            ThemePreference.Light => ThemeVariant.ModernLight,
            _ => systemUsesDarkMode ? ThemeVariant.ModernDark : ThemeVariant.ModernLight,
        },
    };

    public static (Uri Metrics, Uri Palette) DictionariesFor(ThemeVariant v) => v switch
    {
        ThemeVariant.ModernLight => (new Uri(Base + "ModernMetrics.xaml"), new Uri(Base + "ModernLight.xaml")),
        ThemeVariant.ModernDark => (new Uri(Base + "ModernMetrics.xaml"), new Uri(Base + "ModernDark.xaml")),
        _ => (new Uri(Base + "Metrics.xaml"), new Uri(Base + "Colors.xaml")),
    };

    /// <summary>Windows "Choose your app mode": HKCU\...\Themes\Personalize\AppsUseLightTheme = 0 means dark.</summary>
    public static bool SystemUsesDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public void Apply(RecorderSettings settings)
    {
        _settings = settings;
        var app = Application.Current;
        if (app is null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => Apply(settings));
            return;
        }

        // High contrast: the classic look uses the system colours, so it follows the user's contrast theme exactly.
        var variant = SystemParameters.HighContrast ? ThemeVariant.Classic : Resolve(settings.Style, settings.Theme, SystemUsesDarkMode());
        ApplyTo(app, variant);
        if (!_listening && settings.Style == UiStyle.Modern && settings.Theme == ThemePreference.System)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
        }
        if (variant == Current) return;
        Current = variant;
        Changed?.Invoke(this, variant);
    }

    private void ApplyTo(Application app, ThemeVariant variant)
    {
#pragma warning disable WPF0001 // ThemeMode (Fluent) is marked experimental in .NET 10.
        app.ThemeMode = variant switch
        {
            ThemeVariant.ModernDark => ThemeMode.Dark,
            ThemeVariant.ModernLight => ThemeMode.Light,
            _ => ThemeMode.None,
        };
#pragma warning restore WPF0001

        var (metrics, palette) = DictionariesFor(variant);
        var merged = app.Resources.MergedDictionaries;
        if (!merged.Any(d => d.Source?.OriginalString == ControlsUri))
            merged.Add(new ResourceDictionary { Source = new Uri(ControlsUri) });
        Replace(merged, "Metrics", metrics);
        Replace(merged, "Palette", palette);

        EnsureWindowHook();
        foreach (Window w in app.Windows) ApplyCaption(w, variant == ThemeVariant.ModernDark);
    }

    /// <summary>
    /// Puts the dictionary for a slot ("Metrics"/"Palette") at the end of the merged dictionaries. Later dictionaries win,
    /// so this also overrides the system control theme's sizes (compact density) whenever that theme was merged earlier.
    /// </summary>
    private static void Replace(System.Collections.ObjectModel.Collection<ResourceDictionary> merged, string slot, Uri source)
    {
        var existing = merged.FirstOrDefault(d => IsSlot(d, slot));
        bool isLast = existing is not null && merged.IndexOf(existing) >= merged.Count - 2;
        if (existing?.Source == source && isLast) return;
        if (existing is not null) merged.Remove(existing);
        merged.Add(existing?.Source == source ? existing : new ResourceDictionary { Source = source });
    }

    private static bool IsSlot(ResourceDictionary d, string slot)
    {
        var name = Path.GetFileName(d.Source?.OriginalString ?? "");
        return slot == "Metrics"
            ? name is "Metrics.xaml" or "ModernMetrics.xaml"
            : name is "Colors.xaml" or "ModernLight.xaml" or "ModernDark.xaml";
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle
            && _settings.Style == UiStyle.Modern && _settings.Theme == ThemePreference.System)
        {
            Apply(_settings);
        }
    }

    private void EnsureWindowHook()
    {
        if (_classHandlerRegistered) return;
        _classHandlerRegistered = true;
        // Windows opened later (dialogs, viewer, overlays) get the matching caption colour too.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => { if (s is Window w) ApplyCaption(w, Current == ThemeVariant.ModernDark); }));
    }

    /// <summary>Dark or light title bar (DWMWA_USE_IMMERSIVE_DARK_MODE). Harmless on systems that do not support it.</summary>
    internal static void ApplyCaption(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public void Dispose()
    {
        if (_listening) SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _listening = false;
    }
}
