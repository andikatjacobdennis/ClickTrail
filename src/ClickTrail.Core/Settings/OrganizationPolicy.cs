using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>
/// Rules an organisation sets for everyone (registry policy keys, see docs/POLICY.md). A rule that is set cannot be
/// changed in Settings; everything else stays the user's choice.
/// </summary>
public sealed record OrganizationPolicy
{
    public bool? CheckBeforeSaving { get; init; }
    public bool? HidePasswordFields { get; init; }
    /// <summary>Whether names of accounts are looked for.</summary>
    public bool? FindAccountNames { get; init; }
    /// <summary>Whether what the check finds is hidden without asking.</summary>
    public bool? HideWithoutAsking { get; init; }
    /// <summary>Words always looked for, added to the user's own list.</summary>
    public IReadOnlyList<string> CustomTerms { get; init; } = Array.Empty<string>();
    /// <summary>Fields that are always blacked out in screenshots, written as in the user's own list.</summary>
    public IReadOnlyList<string> HiddenControls { get; init; } = Array.Empty<string>();
    /// <summary>Allowed save types by command-line name (md, pdf, docx...); empty means all.</summary>
    public IReadOnlyList<string> AllowedFormats { get; init; } = Array.Empty<string>();
    /// <summary>Turns off Copy for AI, the text helper and the assistant server.</summary>
    public bool DisableAiFeatures { get; init; }
    public bool? GlobalHotkeys { get; init; }
    /// <summary>At most this many screenshots kept (0: no rule).</summary>
    public int MaxScreenshots { get; init; }
    /// <summary>Turns off looking for a new version: the organisation installs them.</summary>
    public bool DisableUpdateCheck { get; init; }
    /// <summary>Where ClickTrail keeps its own data (recordings that are not saved yet, settings, drafts, versions); null for the usual folder.</summary>
    public string? DataFolder { get; init; }
    /// <summary>The folder offered first when a guide is saved; null for the last one used.</summary>
    public string? SaveFolder { get; init; }
    /// <summary>The folder with the steps that everybody can put into guides; null when each person chooses.</summary>
    public string? StepLibrary { get; init; }
    /// <summary>Turns off recording a microphone and the sound the computer plays.</summary>
    public bool DisableSoundRecording { get; init; }
    /// <summary>Turns off recording a camera.</summary>
    public bool DisableCameraRecording { get; init; }
    /// <summary>Turns off keeping what is typed, and what terminals and code editors show, as text.</summary>
    public bool DisableTextRecording { get; init; }

    public static OrganizationPolicy None { get; } = new();

    public bool IsManaged => CheckBeforeSaving is not null || HidePasswordFields is not null || FindAccountNames is not null || HideWithoutAsking is not null || CustomTerms.Count > 0 || HiddenControls.Count > 0
                             || AllowedFormats.Count > 0 || DisableAiFeatures || GlobalHotkeys is not null || MaxScreenshots > 0
                             || DisableUpdateCheck || DataFolder is not null || SaveFolder is not null || StepLibrary is not null
                             || DisableSoundRecording || DisableCameraRecording || DisableTextRecording;

    public bool AllowsFormat(string name) =>
        AllowedFormats.Count == 0 || AllowedFormats.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The settings with every rule applied on top.</summary>
    public RecorderSettings Enforce(RecorderSettings s)
    {
        if (!IsManaged) return s;
        var privacy = s.Privacy ?? PrivacyOptions.Defaults;
        privacy = privacy with
        {
            CheckBeforeSaving = CheckBeforeSaving ?? privacy.CheckBeforeSaving,
            HidePasswordFields = HidePasswordFields ?? privacy.HidePasswordFields,
            FindAccountNames = FindAccountNames ?? privacy.FindAccountNames,
            HideWithoutAsking = HideWithoutAsking ?? privacy.HideWithoutAsking,
            // The rules' words first: a full list of the user's own never pushes them out.
            CustomTerms = CustomTerms.Concat(privacy.CustomTerms).Distinct(StringComparer.OrdinalIgnoreCase).Take(PrivacyOptions.MaxTerms).ToList(),
            HiddenControls = HiddenControls.Concat(privacy.HiddenControls).Distinct(StringComparer.OrdinalIgnoreCase).Take(PrivacyOptions.MaxHiddenControls).ToList(),
        };
        var recording = s.Recording ?? RecordingOptions.Defaults;
        if (GlobalHotkeys is { } g) recording = recording with { GlobalHotkeys = g };
        if (DisableTextRecording) recording = recording.WithoutTexts();
        int keep = MaxScreenshots > 0 ? Math.Min(s.RecentScreenCaptureCount, MaxScreenshots) : s.RecentScreenCaptureCount;
        if (DisableAiFeatures) s = s with { TextHelper = (s.TextHelper ?? TextHelperOptions.Defaults) with { On = false } };
        if (DisableSoundRecording || DisableCameraRecording) s = WithSources(s, own => Allowed(own));
        return s with { Privacy = privacy, Recording = recording, RecentScreenCaptureCount = keep, StepLibrary = StepLibrary ?? s.StepLibrary };
    }

    /// <summary>
    /// The part of <paramref name="s"/> that is the user's own, to keep in their file: what a rule decides stays as
    /// the user had it in <paramref name="saved"/>, and the rules' words are not added to the user's list. Kept
    /// otherwise, they would stay after the rule is lifted.
    /// </summary>
    public RecorderSettings UserPart(RecorderSettings s, RecorderSettings saved)
    {
        if (!IsManaged) return s;
        var privacy = s.Privacy ?? PrivacyOptions.Defaults;
        var before = saved.Privacy ?? PrivacyOptions.Defaults;
        privacy = privacy with
        {
            CheckBeforeSaving = CheckBeforeSaving is null ? privacy.CheckBeforeSaving : before.CheckBeforeSaving,
            HidePasswordFields = HidePasswordFields is null ? privacy.HidePasswordFields : before.HidePasswordFields,
            FindAccountNames = FindAccountNames is null ? privacy.FindAccountNames : before.FindAccountNames,
            HideWithoutAsking = HideWithoutAsking is null ? privacy.HideWithoutAsking : before.HideWithoutAsking,
            CustomTerms = privacy.CustomTerms
                .Where(t => !CustomTerms.Contains(t, StringComparer.OrdinalIgnoreCase) || before.CustomTerms.Contains(t, StringComparer.OrdinalIgnoreCase))
                .ToList(),
            HiddenControls = privacy.HiddenControls
                .Where(t => !HiddenControls.Contains(t, StringComparer.OrdinalIgnoreCase) || before.HiddenControls.Contains(t, StringComparer.OrdinalIgnoreCase))
                .ToList(),
        };
        var recording = s.Recording ?? RecordingOptions.Defaults;
        if (GlobalHotkeys is not null) recording = recording with { GlobalHotkeys = (saved.Recording ?? RecordingOptions.Defaults).GlobalHotkeys };
        if (DisableTextRecording) recording = recording.WithTextsOf(saved.Recording);
        // Unchanged from what Settings showed (the rule's limit): the user's own number is kept for when the rule is lifted.
        int keep = MaxScreenshots > 0 && s.RecentScreenCaptureCount == Math.Min(saved.RecentScreenCaptureCount, MaxScreenshots)
            ? saved.RecentScreenCaptureCount : s.RecentScreenCaptureCount;
        if (DisableAiFeatures) s = s with { TextHelper = (s.TextHelper ?? TextHelperOptions.Defaults) with { On = saved.TextHelper?.On == true } };
        if (DisableSoundRecording || DisableCameraRecording)
        {
            var had = saved.Video?.Sources ?? Video.VideoSources.None;
            s = WithSources(s, now => now with
            {
                Microphone = DisableSoundRecording ? had.Microphone : now.Microphone, Sound = DisableSoundRecording ? had.Sound : now.Sound,
                Camera = DisableCameraRecording ? had.Camera : now.Camera,
            });
        }
        return s with { Privacy = privacy, Recording = recording, RecentScreenCaptureCount = keep, StepLibrary = StepLibrary is null ? s.StepLibrary : saved.StepLibrary };
    }

    /// <summary>What may be recorded beside a screen video under these rules.</summary>
    public Video.VideoSources Allowed(Video.VideoSources wanted) => wanted with
    {
        Microphone = wanted.Microphone && !DisableSoundRecording, Sound = DisableSoundRecording ? Video.ComputerSound.None : wanted.Sound,
        Camera = wanted.Camera && !DisableCameraRecording,
    };

    private static RecorderSettings WithSources(RecorderSettings s, Func<Video.VideoSources, Video.VideoSources> change)
    {
        var video = s.Video ?? Video.VideoOptions.Defaults;
        return s with { Video = video with { Sources = change(video.Sources ?? Video.VideoSources.None) } };
    }

    /// <summary>Plain-language list of what is managed, for Settings.</summary>
    public IEnumerable<string> Describe()
    {
        if (CheckBeforeSaving is { } c) yield return c ? T("the privacy check before saving is always on") : T("the privacy check before saving is off");
        if (HidePasswordFields is { } h) yield return h ? T("password fields are always blacked out") : T("password fields are not blacked out");
        if (FindAccountNames is { } a) yield return a ? T("names of accounts are always looked for") : T("names of accounts are not looked for");
        if (HideWithoutAsking is { } w) yield return w ? T("what the privacy check finds is hidden without asking") : T("you always choose what the privacy check hides");
        if (CustomTerms.Count > 0) yield return T(CustomTerms.Count, "1 word is always looked for", $"{CustomTerms.Count} words are always looked for");
        if (HiddenControls.Count > 0) yield return T(HiddenControls.Count, "1 field is always blacked out in screenshots", $"{HiddenControls.Count} fields are always blacked out in screenshots");
        if (AllowedFormats.Count > 0) yield return T($"saving is limited to: {string.Join(", ", AllowedFormats)}");
        if (DisableAiFeatures) yield return T("Copy for AI, the text helper and the assistant server are turned off");
        if (GlobalHotkeys is { } k) yield return k ? T("global shortcuts are on") : T("global shortcuts are off");
        if (MaxScreenshots > 0) yield return T(MaxScreenshots, "at most 1 screenshot is kept", $"at most {MaxScreenshots} screenshots are kept");
        if (DisableUpdateCheck) yield return T("looking for a new version is turned off");
        if (DataFolder is not null) yield return T($"ClickTrail keeps its data in {DataFolder}");
        if (SaveFolder is not null) yield return T($"guides are saved in {SaveFolder} unless you choose another folder");
        if (StepLibrary is not null) yield return T($"the step library is in {StepLibrary}");
        if (DisableSoundRecording) yield return T("a microphone and the computer's sound cannot be recorded");
        if (DisableCameraRecording) yield return T("a camera cannot be recorded");
        if (DisableTextRecording) yield return T("typed text and the text of programs cannot be kept");
    }
}

/// <summary>Settings with the organisation's rules always applied on top.</summary>
public sealed class PolicySettingsService : ISettingsService
{
    private readonly ISettingsService _inner;
    public PolicySettingsService(ISettingsService inner, OrganizationPolicy policy)
    {
        _inner = inner;
        Policy = policy;
        _inner.Changed += (_, s) => Changed?.Invoke(this, policy.Enforce(s));
    }

    public OrganizationPolicy Policy { get; }
    public ISettingsService Inner => _inner;
    public RecorderSettings Current => Policy.Enforce(_inner.Current);
    public IReadOnlyList<string> TryUpdate(RecorderSettings settings) => _inner.TryUpdate(Policy.UserPart(settings, _inner.Current));
    public event EventHandler<RecorderSettings>? Changed;
}
