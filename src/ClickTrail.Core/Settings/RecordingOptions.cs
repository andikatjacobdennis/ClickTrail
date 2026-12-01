using ClickTrail.Core.Model;

namespace ClickTrail.Core.Settings;

/// <summary>What a recording covers.</summary>
public enum RecordScope
{
    /// <summary>Every app on every screen (screenshots of the screen that was used).</summary>
    Everything,
    /// <summary>Only one app: input in other apps is not recorded and screenshots show just that app's window.</summary>
    OneApp,
    /// <summary>Only an area of the screen: clicks outside it are not recorded and screenshots show just the area.</summary>
    Region,
    /// <summary>Only one screen: clicks on other screens are not recorded.</summary>
    Monitor,
}

/// <summary>Recording behaviour added on top of the original three options. Every default keeps the original behaviour.</summary>
public sealed record RecordingOptions
{
    public const int MaxCountdown = 10;
    public const int MaxListEntries = 50;

    public RecordScope Scope { get; init; } = RecordScope.Everything;
    /// <summary>Program name for <see cref="RecordScope.OneApp"/>, for example <c>notepad</c> (with or without ".exe").</summary>
    public string? ScopeApp { get; init; }
    /// <summary>Screen area for <see cref="RecordScope.Region"/>, in physical screen pixels.</summary>
    public PixelRect? ScopeRegion { get; init; }
    /// <summary>Screen number (0 = first) for <see cref="RecordScope.Monitor"/>.</summary>
    public int ScopeMonitor { get; init; }

    /// <summary>Seconds counted down before recording starts (0 = start at once).</summary>
    public int CountdownSeconds { get; init; }
    /// <summary>Stop by itself after this many steps (0 = no limit).</summary>
    public int MaxSteps { get; init; }
    /// <summary>Stop by itself after this many minutes (0 = no limit).</summary>
    public int MaxMinutes { get; init; }

    /// <summary>Programs whose input is never recorded (password managers, private chats...).</summary>
    public IReadOnlyList<string> IgnoredApps { get; init; } = Array.Empty<string>();
    /// <summary>Programs whose windows are blacked out in every screenshot.</summary>
    public IReadOnlyList<string> MaskedApps { get; init; } = Array.Empty<string>();

    /// <summary>Shortcuts that work while another app is in front (Ctrl+Alt+F8 to F12).</summary>
    public bool GlobalHotkeys { get; init; } = true;
    /// <summary>Pause the recording when the computer is locked.</summary>
    public bool PauseWhenLocked { get; init; } = true;
    /// <summary>Note the page address of steps in web browsers.</summary>
    public bool PageAddresses { get; init; }
    /// <summary>Keep the part after "?" and "#" of page addresses (off: often personal data or tokens).</summary>
    public bool FullAddresses { get; init; }
    /// <summary>When a clicked element has no name, read the text under the pointer from the screenshot.</summary>
    public bool ReadNamesFromScreen { get; init; } = true;
    /// <summary>Bug-report mode: record the version of the program each step happened in.</summary>
    public bool ProgramVersions { get; init; }
    /// <summary>The keys of the global shortcuts.</summary>
    public GlobalShortcuts Shortcuts { get; init; } = GlobalShortcuts.Defaults;

    public static RecordingOptions Defaults { get; } = new();

    /// <summary>Value equality, including the program lists (a record compares lists by reference otherwise).</summary>
    public bool Equals(RecordingOptions? other) =>
        other is not null && Scope == other.Scope && ScopeApp == other.ScopeApp && ScopeRegion == other.ScopeRegion
        && ScopeMonitor == other.ScopeMonitor && CountdownSeconds == other.CountdownSeconds && MaxSteps == other.MaxSteps
        && MaxMinutes == other.MaxMinutes && GlobalHotkeys == other.GlobalHotkeys && PauseWhenLocked == other.PauseWhenLocked
        && Equals(Shortcuts, other.Shortcuts) && ProgramVersions == other.ProgramVersions && PageAddresses == other.PageAddresses
        && FullAddresses == other.FullAddresses && ReadNamesFromScreen == other.ReadNamesFromScreen
        && (IgnoredApps ?? Array.Empty<string>()).SequenceEqual(other.IgnoredApps ?? Array.Empty<string>())
        && (MaskedApps ?? Array.Empty<string>()).SequenceEqual(other.MaskedApps ?? Array.Empty<string>());

    public override int GetHashCode() =>
        HashCode.Combine(Scope, ScopeApp, ScopeRegion, ScopeMonitor, CountdownSeconds, MaxSteps, MaxMinutes,
            HashCode.Combine(GlobalHotkeys, PauseWhenLocked, IgnoredApps?.Count ?? 0, MaskedApps?.Count ?? 0));

    public IEnumerable<string> Validate()
    {
        if (!Enum.IsDefined(Scope)) yield return "Choose what to record: everything, one app, an area or one screen.";
        if (Scope == RecordScope.OneApp && string.IsNullOrWhiteSpace(ProgramNames.Normalize(ScopeApp)))
            yield return "Enter the program to record, for example notepad.";
        if (Scope == RecordScope.Region && ScopeRegion is not { Width: >= 32, Height: >= 32 })
            yield return "Choose the area to record (at least 32 by 32 pixels).";
        if (ScopeMonitor is < 0 or > 15) yield return "The screen number must be between 1 and 16.";
        if (CountdownSeconds is < 0 or > MaxCountdown) yield return $"The countdown must be between 0 and {MaxCountdown} seconds.";
        if (MaxSteps is < 0 or > 100_000) yield return "The step limit must be between 0 (no limit) and 100000.";
        if (MaxMinutes is < 0 or > 24 * 60) yield return "The time limit must be between 0 (no limit) and 1440 minutes.";
        if ((IgnoredApps?.Count ?? 0) > MaxListEntries || (MaskedApps?.Count ?? 0) > MaxListEntries)
            yield return $"Each program list can hold at most {MaxListEntries} programs.";
        foreach (var e in (Shortcuts ?? GlobalShortcuts.Defaults).Validate()) yield return e;
    }
}

/// <summary>Program names as users type them ("Notepad.exe", " notepad ") compared the same way.</summary>
public static class ProgramNames
{
    public static string Normalize(string? name)
    {
        var n = (name ?? "").Trim().Trim('"');
        n = Path.GetFileName(n);
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.Trim().ToLowerInvariant();
    }

    /// <summary>Splits "notepad, mail.exe; chat" into normalised names, without duplicates.</summary>
    public static IReadOnlyList<string> ParseList(string? text) =>
        (text ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize).Where(n => n.Length > 0).Distinct().Take(RecordingOptions.MaxListEntries).ToList();

    public static bool Contains(IReadOnlyList<string>? list, string? processName)
    {
        if (list is null || list.Count == 0 || string.IsNullOrWhiteSpace(processName)) return false;
        var n = Normalize(processName);
        return list.Any(x => Normalize(x) == n);
    }
}
