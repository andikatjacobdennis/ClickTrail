namespace ClickTrail.Core.Settings;

/// <summary>Automatic privacy checks. Everything runs on this computer.</summary>
public sealed record PrivacyOptions
{
    public const int MaxTerms = 200;

    /// <summary>Before saving, look for private information and offer to hide it.</summary>
    public bool CheckBeforeSaving { get; init; } = true;
    /// <summary>Black out password fields in screenshots while recording.</summary>
    public bool HidePasswordFields { get; init; } = true;
    /// <summary>Extra words to always find: plain words or phrases, or patterns written as /pattern/.</summary>
    public IReadOnlyList<string> CustomTerms { get; init; } = Array.Empty<string>();

    public static PrivacyOptions Defaults { get; } = new();

    public IEnumerable<string> Validate()
    {
        if ((CustomTerms?.Count ?? 0) > MaxTerms) yield return $"The list of words to hide can hold at most {MaxTerms} entries.";
        foreach (var t in CustomTerms ?? Array.Empty<string>())
        {
            var s = t?.Trim() ?? "";
            if (s.Length > 2 && s[0] == '/' && s[^1] == '/' && Privacy.SensitiveText.CustomPattern(s) is null)
                yield return $"\"{s}\" is not a valid pattern.";
        }
    }

    public bool Equals(PrivacyOptions? other) =>
        other is not null && CheckBeforeSaving == other.CheckBeforeSaving && HidePasswordFields == other.HidePasswordFields
        && (CustomTerms ?? Array.Empty<string>()).SequenceEqual(other.CustomTerms ?? Array.Empty<string>());

    public override int GetHashCode() => HashCode.Combine(CheckBeforeSaving, HidePasswordFields, CustomTerms?.Count ?? 0);
}
