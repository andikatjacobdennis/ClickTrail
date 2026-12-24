using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>
/// The optional text helper: a language model the user names, on this computer or elsewhere, that can rewrite a guide's
/// steps, write its introduction and fill in translations. It is off unless the user turns it on, private details are
/// taken out of every text before it is asked, and nothing it writes is used without being shown first.
/// </summary>
public sealed record TextHelperOptions
{
    public static TextHelperOptions Defaults { get; } = new();

    public bool On { get; init; }

    /// <summary>The full address requests go to. How it ends says how to ask: /chat/completions or /messages.</summary>
    public string? Address { get; init; }

    /// <summary>The model's name, as the server at that address knows it.</summary>
    public string? Model { get; init; }

    /// <summary>The address, when it is one.</summary>
    [JsonIgnore]
    public Uri? Target => Uri.TryCreate(Address?.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : null;

    /// <summary>Whether the model runs on this computer, so that nothing leaves it.</summary>
    [JsonIgnore]
    public bool OnThisComputer => Target is { IsLoopback: true };

    /// <summary>Whether requests are asked the "messages" way (the address ends in /messages), not the "chat" way.</summary>
    [JsonIgnore]
    public bool Messages => Target?.AbsolutePath.TrimEnd('/').EndsWith("/messages", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>What keeps it from being used; a helper that is off is never a problem.</summary>
    public IEnumerable<string> Validate()
    {
        if (!On) yield break;
        if (string.IsNullOrWhiteSpace(Address))
            yield return T("The text helper needs the address of a model, such as http://localhost:8080/v1/chat/completions.");
        else if (Target is not { } to)
            yield return T("The text helper's address must be a full web address, such as http://localhost:8080/v1/chat/completions.");
        else if (to.UserInfo.Length > 0 || to.Query.Length > 0 && to.Query.Contains("key", StringComparison.OrdinalIgnoreCase))
            yield return T("Keep the key out of the text helper's address: it has a box of its own.");
        else if (to.Scheme == "http" && !to.IsLoopback)
            yield return T("The text helper's address must start with https:// (http:// is only for a model on this computer).");
        else if (!Messages && !to.AbsolutePath.TrimEnd('/').EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            yield return T("The text helper's address must end in /chat/completions or /messages.");
        if (string.IsNullOrWhiteSpace(Model)) yield return T("Type the name of the model the text helper is to use.");
        else if (Model.Trim().Length > 200) yield return T("The text helper's model name is too long.");
    }
}

/// <summary>
/// Where the text helper's key is kept: for this Windows user only, never in the settings file, and together with the
/// address it is for, so that it never goes to another one.
/// </summary>
public interface ITextHelperKey
{
    /// <summary>The key kept for this address; null when there is none, or it is for another address, user or computer.</summary>
    string? Read(Uri? address);
    /// <summary>Keeps the key for an address; null or empty removes it.</summary>
    void Save(string? key, Uri? address);
}
