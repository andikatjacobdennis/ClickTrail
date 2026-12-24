using ClickTrail.Core.Settings;
using Xunit;

namespace ClickTrail.Tests.Core;

public sealed class SettingsPersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sr-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public SettingsPersistenceTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Missing_file_gives_defaults_without_a_problem()
    {
        var s = new JsonFileSettingsService(FilePath);
        Assert.Equal(new RecorderSettings(), s.Current);
        Assert.Null(s.LoadProblem);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Saved_settings_survive_a_restart()
    {
        var first = new JsonFileSettingsService(FilePath);
        var wanted = new RecorderSettings
        {
            EnableScreenCapture = false,
            RecentScreenCaptureCount = 120,
            Style = UiStyle.Classic,
            Theme = ThemePreference.Dark,
            Clicks = ClickVisualizationSettings.Defaults with { Color = "#2F80ED", Size = 48, ShowCursorHalo = true },
            OutputLocation = Path.Combine(_dir, "Out.zip"),
            Keys = new Dictionary<string, string> { ["main.save"] = "Ctrl+B", ["main.copy"] = "" },
            Privacy = new PrivacyOptions { HiddenControls = new[] { "orders: Card number" } },
        };
        Assert.Empty(first.TryUpdate(wanted));
        Assert.NotEqual(wanted, wanted with { Keys = new Dictionary<string, string> { ["main.save"] = "Ctrl+B" } });

        var second = new JsonFileSettingsService(FilePath);
        Assert.Null(second.LoadProblem);
        Assert.Equal(wanted with { OutputLocation = Path.GetFullPath(wanted.OutputLocation!) }, second.Current);
    }

    [Fact]
    public void File_stores_enums_as_readable_names_and_no_temp_file_is_left()
    {
        var s = new JsonFileSettingsService(FilePath);
        Assert.Empty(s.TryUpdate(new RecorderSettings { Theme = ThemePreference.Light }));
        var text = File.ReadAllText(FilePath);
        Assert.Contains("\"theme\": \"light\"", text);
        Assert.Contains("\"version\": 1", text);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults_and_is_kept_aside()
    {
        File.WriteAllText(FilePath, "{ this is not json");
        var s = new JsonFileSettingsService(FilePath);
        Assert.Equal(new RecorderSettings(), s.Current);
        Assert.NotNull(s.LoadProblem);
        Assert.True(File.Exists(FilePath + ".bad"));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Out_of_range_values_in_the_file_are_rejected()
    {
        File.WriteAllText(FilePath, """{ "version": 1, "settings": { "recentScreenCaptureCount": 5000 } }""");
        var s = new JsonFileSettingsService(FilePath);
        Assert.Equal(RecorderSettings.DefaultRecentScreenCaptureCount, s.Current.RecentScreenCaptureCount);
        Assert.NotNull(s.LoadProblem);
    }

    [Fact]
    public void Unknown_enum_names_are_rejected()
    {
        File.WriteAllText(FilePath, """{ "version": 1, "settings": { "theme": "purple" } }""");
        var s = new JsonFileSettingsService(FilePath);
        Assert.Equal(ThemePreference.System, s.Current.Theme);
        Assert.NotNull(s.LoadProblem);
    }

    [Fact]
    public void Missing_fields_and_unknown_fields_keep_defaults()
    {
        File.WriteAllText(FilePath, """{ "version": 1, "settings": { "style": "classic", "somethingNew": 3 } }""");
        var s = new JsonFileSettingsService(FilePath);
        Assert.Null(s.LoadProblem);
        Assert.Equal(UiStyle.Classic, s.Current.Style);
        Assert.Equal(ClickVisualizationSettings.Defaults, s.Current.Clicks);
        Assert.True(s.Current.EnableScreenCapture);
    }

    [Fact]
    public void Output_location_in_a_folder_out_of_reach_is_kept_and_other_settings_load()
    {
        var gone = Path.Combine(_dir, "gone");
        Directory.CreateDirectory(gone);
        var s = new JsonFileSettingsService(FilePath);
        Assert.Empty(s.TryUpdate(new RecorderSettings { OutputLocation = Path.Combine(gone, "x.md"), RecentScreenCaptureCount = 7 }));
        Directory.Delete(gone);

        var again = new JsonFileSettingsService(FilePath);
        Assert.Null(again.LoadProblem);
        // Kept: the folder may be on a drive that is only not connected now. Saving other changes keeps it too.
        Assert.Equal(Path.Combine(gone, "x.md"), again.Current.OutputLocation);
        Assert.Equal(7, again.Current.RecentScreenCaptureCount);
        Assert.Empty(again.TryUpdate(again.Current with { RecentScreenCaptureCount = 8 }));
        Assert.Equal(Path.Combine(gone, "x.md"), new JsonFileSettingsService(FilePath).Current.OutputLocation);
        // A new location must still be somewhere that exists.
        Assert.NotEmpty(again.TryUpdate(again.Current with { OutputLocation = Path.Combine(_dir, "other-gone", "y.md") }));
    }

    [Fact]
    public void Invalid_update_is_not_saved_or_applied()
    {
        var s = new JsonFileSettingsService(FilePath);
        int changed = 0;
        s.Changed += (_, _) => changed++;
        Assert.NotEmpty(s.TryUpdate(new RecorderSettings { RecentScreenCaptureCount = 0 }));
        Assert.Equal(0, changed);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Reset_restores_and_saves_defaults()
    {
        var s = new JsonFileSettingsService(FilePath);
        Assert.Empty(s.TryUpdate(new RecorderSettings { Style = UiStyle.Classic }));
        Assert.Empty(s.Reset());
        Assert.Equal(new RecorderSettings(), new JsonFileSettingsService(FilePath).Current);
    }
}
