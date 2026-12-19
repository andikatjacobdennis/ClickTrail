namespace ClickTrail.Core.Settings;

/// <summary>
/// Rules an organisation sets for everyone (registry policy keys, see docs/POLICY.md). A rule that is set cannot be
/// changed in Settings; everything else stays the user's choice.
/// </summary>
public sealed record OrganizationPolicy
{
    public bool? CheckBeforeSaving { get; init; }
    public bool? HidePasswordFields { get; init; }
    /// <summary>Words always looked for, added to the user's own list.</summary>
    public IReadOnlyList<string> CustomTerms { get; init; } = Array.Empty<string>();
    /// <summary>Allowed save types by command-line name (md, pdf, docx...); empty means all.</summary>
    public IReadOnlyList<string> AllowedFormats { get; init; } = Array.Empty<string>();
    /// <summary>Turns off Copy for AI and the assistant server.</summary>
    public bool DisableAiFeatures { get; init; }
    public bool? GlobalHotkeys { get; init; }
    /// <summary>At most this many screenshots kept (0: no rule).</summary>
    public int MaxScreenshots { get; init; }

    public static OrganizationPolicy None { get; } = new();

    public bool IsManaged => CheckBeforeSaving is not null || HidePasswordFields is not null || CustomTerms.Count > 0
                             || AllowedFormats.Count > 0 || DisableAiFeatures || GlobalHotkeys is not null || MaxScreenshots > 0;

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
            // The rules' words first: a full list of the user's own never pushes them out.
            CustomTerms = CustomTerms.Concat(privacy.CustomTerms).Distinct(StringComparer.OrdinalIgnoreCase).Take(PrivacyOptions.MaxTerms).ToList(),
        };
        var recording = s.Recording ?? RecordingOptions.Defaults;
        if (GlobalHotkeys is { } g) recording = recording with { GlobalHotkeys = g };
        int keep = MaxScreenshots > 0 ? Math.Min(s.RecentScreenCaptureCount, MaxScreenshots) : s.RecentScreenCaptureCount;
        return s with { Privacy = privacy, Recording = recording, RecentScreenCaptureCount = keep };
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
            CustomTerms = privacy.CustomTerms
                .Where(t => !CustomTerms.Contains(t, StringComparer.OrdinalIgnoreCase) || before.CustomTerms.Contains(t, StringComparer.OrdinalIgnoreCase))
                .ToList(),
        };
        var recording = s.Recording ?? RecordingOptions.Defaults;
        if (GlobalHotkeys is not null) recording = recording with { GlobalHotkeys = (saved.Recording ?? RecordingOptions.Defaults).GlobalHotkeys };
        // Unchanged from what Settings showed (the rule's limit): the user's own number is kept for when the rule is lifted.
        int keep = MaxScreenshots > 0 && s.RecentScreenCaptureCount == Math.Min(saved.RecentScreenCaptureCount, MaxScreenshots)
            ? saved.RecentScreenCaptureCount : s.RecentScreenCaptureCount;
        return s with { Privacy = privacy, Recording = recording, RecentScreenCaptureCount = keep };
    }

    /// <summary>Plain-language list of what is managed, for Settings.</summary>
    public IEnumerable<string> Describe()
    {
        if (CheckBeforeSaving is { } c) yield return c ? "the privacy check before saving is always on" : "the privacy check before saving is off";
        if (HidePasswordFields is { } h) yield return h ? "password fields are always blacked out" : "password fields are not blacked out";
        if (CustomTerms.Count > 0) yield return $"{CustomTerms.Count} words are always looked for";
        if (AllowedFormats.Count > 0) yield return "saving is limited to: " + string.Join(", ", AllowedFormats);
        if (DisableAiFeatures) yield return "Copy for AI and the assistant server are turned off";
        if (GlobalHotkeys is { } k) yield return k ? "global shortcuts are on" : "global shortcuts are off";
        if (MaxScreenshots > 0) yield return $"at most {MaxScreenshots} screenshots are kept";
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
