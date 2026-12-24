using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>Automatic privacy checks. Everything runs on this computer.</summary>
public sealed record PrivacyOptions
{
    public const int MaxTerms = 200;

    /// <summary>Before saving, look for private information and offer to hide it.</summary>
    public bool CheckBeforeSaving { get; init; } = true;
    /// <summary>
    /// Look for names of accounts too: what stands after words such as "Signed in as" and "Subscription:", the name above an
    /// e-mail address, and the names of this computer's own account.
    /// </summary>
    public bool FindAccountNames { get; init; } = true;
    /// <summary>What the check before saving finds is hidden at once, without a window that asks which of it to hide.</summary>
    public bool HideWithoutAsking { get; init; }
    /// <summary>Black out password fields in screenshots while recording.</summary>
    public bool HidePasswordFields { get; init; } = true;
    /// <summary>Extra words to always find: plain words or phrases, or patterns written as /pattern/.</summary>
    public IReadOnlyList<string> CustomTerms { get; init; } = Array.Empty<string>();
    /// <summary>
    /// Fields to black out in screenshots while recording, by the name on the screen: "Card number", "orders: Card number"
    /// for one program, "Account *" with a star for anything.
    /// </summary>
    public IReadOnlyList<string> HiddenControls { get; init; } = Array.Empty<string>();
    public const int MaxHiddenControls = 100;

    /// <summary><see cref="HiddenControls"/>, read.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Recording.HiddenControl> Fields => _fields ??= Recording.HiddenControl.ParseAll(HiddenControls);
    private IReadOnlyList<Recording.HiddenControl>? _fields;

    public static PrivacyOptions Defaults { get; } = new();

    // A copy with other words must not keep what was read from the old ones.
    private PrivacyOptions(PrivacyOptions from) =>
        (CheckBeforeSaving, HidePasswordFields, CustomTerms, HiddenControls, FindAccountNames, HideWithoutAsking) =
            (from.CheckBeforeSaving, from.HidePasswordFields, from.CustomTerms, from.HiddenControls, from.FindAccountNames, from.HideWithoutAsking);
    public PrivacyOptions() { }

    public IEnumerable<string> Validate()
    {
        if ((CustomTerms?.Count ?? 0) > MaxTerms) yield return T($"The list of words to hide can hold at most {MaxTerms} entries.");
        foreach (var t in CustomTerms ?? Array.Empty<string>())
        {
            var s = t?.Trim() ?? "";
            if (s.Length > 2 && s[0] == '/' && s[^1] == '/' && Privacy.SensitiveText.CustomPattern(s) is null)
                yield return T($"\"{s}\" is not a valid pattern.");
        }
        if ((HiddenControls?.Count ?? 0) > MaxHiddenControls) yield return T($"The list of fields to black out can hold at most {MaxHiddenControls} entries.");
        foreach (var h in HiddenControls ?? Array.Empty<string>())
        {
            if ((h?.Length ?? 0) > Recording.HiddenControl.MaxLength) yield return T($"A field to black out can have at most {Recording.HiddenControl.MaxLength} letters.");
            else if (Recording.HiddenControl.Parse(h) is null) yield return T($"\"{h}\" does not name a field to black out.");
        }
    }

    public bool Equals(PrivacyOptions? other) =>
        other is not null && CheckBeforeSaving == other.CheckBeforeSaving && HidePasswordFields == other.HidePasswordFields
        && FindAccountNames == other.FindAccountNames && HideWithoutAsking == other.HideWithoutAsking
        && (CustomTerms ?? Array.Empty<string>()).SequenceEqual(other.CustomTerms ?? Array.Empty<string>())
        && (HiddenControls ?? Array.Empty<string>()).SequenceEqual(other.HiddenControls ?? Array.Empty<string>());

    public override int GetHashCode() => HashCode.Combine(CheckBeforeSaving, HidePasswordFields, FindAccountNames, HideWithoutAsking, CustomTerms?.Count ?? 0, HiddenControls?.Count ?? 0);
}
