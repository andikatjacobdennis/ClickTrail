using ClickTrail.Core.Text;

namespace ClickTrail.Core.Model;

/// <summary>Where a step's kept text was.</summary>
public enum KeptTextKind
{
    /// <summary>Typed into a field.</summary>
    Typed,
    /// <summary>What a code editor showed.</summary>
    Code,
    /// <summary>What a terminal or terminal screen showed.</summary>
    Terminal,
}

/// <summary>
/// Text that a step keeps because the user turned that on: what was typed into a field, or what a code editor or a
/// terminal showed. It comes from other programs, so it is made with <see cref="Of"/>, which tidies and bounds it.
/// </summary>
/// <param name="Language">The programming language, when it is known ("csharp"), for colouring where the guide is shown.</param>
public sealed record KeptText(KeptTextKind Kind, string Text, string? Language = null)
{
    public const int MaxLength = 20_000, MaxLines = 400;

    /// <summary>A typed text of one line that is no longer than this stands in the step's own sentence.</summary>
    public const int ShortLength = 60;

    /// <summary>The words over it in saved guides; each is one of <see cref="GuideWords.All"/>.</summary>
    public string Title => Kind switch { KeptTextKind.Code => "Code on the screen", KeptTextKind.Terminal => "Text in the terminal", _ => "Typed text" };

    /// <summary>Whether it is shown as a block of its own; otherwise the step's sentence says it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsBlock => Kind != KeptTextKind.Typed || Language is not null || Text.Length > ShortLength || Text.Contains('\n');

    public IReadOnlyList<string> Lines() => Text.Split('\n');

    /// <summary>The text without what does not belong into a document; null when nothing is left.</summary>
    public static KeptText? Of(KeptTextKind kind, string? text, string? language = null)
    {
        if (!Enum.IsDefined(kind)) return null;
        if (text is { Length: > MaxLength * 2 }) text = text[..(MaxLength * 2)];
        var clean = UntrustedText.Multiline(text, MaxLength);
        if (kind != KeptTextKind.Typed) clean = WithoutMargin(clean);
        var lines = clean.Split('\n');
        if (lines.Length > MaxLines) clean = string.Join('\n', lines.Take(MaxLines)) + "\n…";
        if (string.IsNullOrWhiteSpace(clean)) return null;
        return new KeptText(kind, clean, UntrustedText.SingleLine(language, 30)?.ToLowerInvariant());
    }

    /// <summary>Lines that all begin with the same spaces, as a part of a screen often does, are moved to the left.</summary>
    private static string WithoutMargin(string text)
    {
        var lines = text.Split('\n');
        int margin = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart(' ').Length).DefaultIfEmpty(0).Min();
        return margin == 0 ? text : string.Join('\n', lines.Select(l => l.Length >= margin ? l[margin..] : ""));
    }
}
