using ClickTrail.Core.Settings;
using ClickTrail.Export.Ai;

namespace ClickTrail.Presentation.Services;

/// <summary>Makes the optional text helper from the settings and the kept key, each time it is asked for.</summary>
/// <param name="key">Where the key is kept; null when none can be kept.</param>
public sealed class TextHelpers(ISettingsService settings, ITextHelperKey? key = null, OrganizationPolicy? policy = null)
{
    private readonly OrganizationPolicy _policy = policy ?? (settings as PolicySettingsService)?.Policy ?? OrganizationPolicy.None;

    private TextHelperOptions Options => settings.Current.TextHelper ?? TextHelperOptions.Defaults;

    /// <summary>False when the organisation has turned it off.</summary>
    public bool Allowed => !_policy.DisableAiFeatures;

    public bool On => Allowed && Options.On;

    /// <summary>Whether a key can be kept.</summary>
    public bool KeepsKeys => key is not null;

    /// <summary>For tests: answers instead of a model.</summary>
    internal Func<TextHelperOptions, string?, ITextHelper>? Make { get; init; }

    public string? KeyFor(Uri? address) => key?.Read(address);
    public void KeepKey(string? text, Uri? address) => key?.Save(text, address);

    /// <summary>The helper of the settings. Says why (<see cref="TextHelperException"/>) when it cannot be used.</summary>
    public ITextHelper Create() => Create(Options, KeyFor(Options.Target));

    /// <summary>A helper with other settings, to try them before they are kept.</summary>
    public ITextHelper Create(TextHelperOptions options, string? with)
    {
        if (!Allowed) throw new TextHelperException(T("Your organisation has turned off the text helper."));
        return Make is not null ? Make(options, with) : new TextHelper(options, with, (settings.Current.Privacy ?? PrivacyOptions.Defaults).CustomTerms);
    }

    /// <summary>Where the texts go, in words.</summary>
    public string Where => Told(Options);

    public static string Told(TextHelperOptions options) => options.OnThisComputer ? T("The model runs on this computer: nothing leaves it.")
        : options.Target is { } to ? T($"The texts go to {to.Host}. Private details are taken out first, and put back in the answer here.") : "";
}
