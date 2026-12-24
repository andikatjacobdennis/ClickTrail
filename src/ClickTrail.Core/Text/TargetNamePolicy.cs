namespace ClickTrail.Core.Text;

/// <summary>How a UI element's accessible name may relate to text the user typed.</summary>
public enum TargetKind
{
    /// <summary>Buttons, menu items, list items and similar: the name is a caption.</summary>
    Other,
    /// <summary>Text boxes and documents: some applications expose the typed content as the name.</summary>
    Editable,
    /// <summary>Password fields.</summary>
    Password,
}

/// <summary>
/// Decides which name may be recorded for an action target. For editable and password controls the element's
/// own name is never used, because some applications expose typed text (even short text) as the name. Only the
/// name of a separate label element (UI Automation LabeledBy) is accepted for them.
/// </summary>
public static class TargetNamePolicy
{
    public const string EditableNote = "the name of this text field was not recorded because it may contain typed text";
    public const string PasswordNote = "password field: only its label is recorded";
    /// <summary>A field that is no password field, but is called like one.</summary>
    public const string SecretNote = "the field's name says that it holds a secret, so what was typed was not recorded";
    public const string NoNameNote = "the element has no accessible name";

    /// <summary>A classic control's caption as shown: "&amp;Save" → "Save", "&amp;&amp;" → "&amp;", spaces tidied.</summary>
    public static string? CleanCaption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '&') { if (i + 1 < text.Length && text[i + 1] == '&') { sb.Append('&'); i++; } continue; }
            sb.Append(text[i]);
        }
        return UntrustedText.SingleLine(sb.ToString(), 100) is { Length: > 0 } clean ? clean : null;
    }

    public static (string? Name, string? Note) Choose(string? elementName, TargetKind kind, string? labelName)
    {
        var label = Clean(labelName);
        switch (kind)
        {
            case TargetKind.Password:
                return (label, PasswordNote);
            case TargetKind.Editable:
                return label is null ? (null, EditableNote) : (label, null);
            default:
                var name = Clean(elementName);
                return name is null ? (null, NoNameNote) : (name, null);
        }
    }

    private static string? Clean(string? s) => UntrustedText.SingleLine(s, 100);
}
