using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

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
    /// <summary>Ask business programs that answer scripts for the names of their fields and buttons and for the transaction code.</summary>
    public bool AskBusinessPrograms { get; init; }
    /// <summary>When a clicked element has no name, read the text under the pointer from the screenshot.</summary>
    public bool ReadNamesFromScreen { get; init; } = true;
    /// <summary>Bug-report mode: record the version of the program each step happened in.</summary>
    public bool ProgramVersions { get; init; }
    /// <summary>Write what a shortcut does behind its keys ("Ctrl+S to save") when it is known.</summary>
    public bool NameShortcuts { get; init; } = true;
    /// <summary>Keep what is typed into fields as steps ("Type “Contoso” in “Name”"); never what is typed into a password field.</summary>
    public bool KeepTypedText { get; init; }
    /// <summary>Keep the text that terminals and code editors show, as a block under the step.</summary>
    public bool KeepShownText { get; init; }
    /// <summary>Other programs whose text is kept then, for example a terminal screen of a large computer.</summary>
    public IReadOnlyList<string> ShownTextApps { get; init; } = Array.Empty<string>();
    /// <summary>The keys of the global shortcuts.</summary>
    public GlobalShortcuts Shortcuts { get; init; } = GlobalShortcuts.Defaults;

    /// <summary>These options without keeping anyone's text, for example for a preset that comes from somebody else.</summary>
    public RecordingOptions WithoutTexts() => this with { KeepTypedText = false, KeepShownText = false, ShownTextApps = Array.Empty<string>() };

    /// <summary>These options with what others say about keeping texts.</summary>
    public RecordingOptions WithTextsOf(RecordingOptions? other) => other is null ? WithoutTexts()
        : this with { KeepTypedText = other.KeepTypedText, KeepShownText = other.KeepShownText, ShownTextApps = other.ShownTextApps ?? Array.Empty<string>() };

    public static RecordingOptions Defaults { get; } = new();

    /// <summary>Value equality, including the program lists (a record compares lists by reference otherwise).</summary>
    public bool Equals(RecordingOptions? other) =>
        other is not null && Scope == other.Scope && ScopeApp == other.ScopeApp && ScopeRegion == other.ScopeRegion
        && ScopeMonitor == other.ScopeMonitor && CountdownSeconds == other.CountdownSeconds && MaxSteps == other.MaxSteps
        && MaxMinutes == other.MaxMinutes && GlobalHotkeys == other.GlobalHotkeys && PauseWhenLocked == other.PauseWhenLocked
        && Equals(Shortcuts, other.Shortcuts) && ProgramVersions == other.ProgramVersions && PageAddresses == other.PageAddresses
        && FullAddresses == other.FullAddresses && ReadNamesFromScreen == other.ReadNamesFromScreen && NameShortcuts == other.NameShortcuts
        && KeepTypedText == other.KeepTypedText && KeepShownText == other.KeepShownText && AskBusinessPrograms == other.AskBusinessPrograms
        && (ShownTextApps ?? Array.Empty<string>()).SequenceEqual(other.ShownTextApps ?? Array.Empty<string>())
        && (IgnoredApps ?? Array.Empty<string>()).SequenceEqual(other.IgnoredApps ?? Array.Empty<string>())
        && (MaskedApps ?? Array.Empty<string>()).SequenceEqual(other.MaskedApps ?? Array.Empty<string>());

    public override int GetHashCode() =>
        HashCode.Combine(Scope, ScopeApp, ScopeRegion, ScopeMonitor, CountdownSeconds, MaxSteps, MaxMinutes,
            HashCode.Combine(GlobalHotkeys, PauseWhenLocked, IgnoredApps?.Count ?? 0, MaskedApps?.Count ?? 0, KeepTypedText, KeepShownText, AskBusinessPrograms));

    public IEnumerable<string> Validate()
    {
        if (!Enum.IsDefined(Scope)) yield return T("Choose what to record: everything, one app, an area or one screen.");
        if (Scope == RecordScope.OneApp && string.IsNullOrWhiteSpace(ProgramNames.Normalize(ScopeApp)))
            yield return T("Enter the program to record, for example notepad.");
        if (Scope == RecordScope.Region && ScopeRegion is not { Width: >= 32, Height: >= 32 })
            yield return T("Choose the area to record (at least 32 by 32 pixels).");
        if (ScopeMonitor is < 0 or > 15) yield return T("The screen number must be between 1 and 16.");
        if (CountdownSeconds is < 0 or > MaxCountdown) yield return T($"The countdown must be between 0 and {MaxCountdown} seconds.");
        if (MaxSteps is < 0 or > 100_000) yield return T("The step limit must be between 0 (no limit) and 100000.");
        if (MaxMinutes is < 0 or > 24 * 60) yield return T("The time limit must be between 0 (no limit) and 1440 minutes.");
        if ((IgnoredApps?.Count ?? 0) > MaxListEntries || (MaskedApps?.Count ?? 0) > MaxListEntries || (ShownTextApps?.Count ?? 0) > MaxListEntries)
            yield return T($"Each program list can hold at most {MaxListEntries} programs.");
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
