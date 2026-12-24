using ClickTrail.Core.Settings;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// The keys for any program that another program had first. The system gives them to that program only, so they do nothing here; the page
/// with the keyboard shortcuts says so.
/// </summary>
public sealed class TakenKeys
{
    private HashSet<string> _now = new(StringComparer.Ordinal);

    public event EventHandler? Changed;

    /// <summary>What the system refused when the keys were asked for.</summary>
    public void Set(IEnumerable<string> keys)
    {
        var now = keys.ToHashSet(StringComparer.Ordinal);
        if (now.SetEquals(_now)) return;
        _now = now;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Has(string keys) => _now.Count > 0 && _now.Contains(KeyCombo.Parse(keys)?.ToString() ?? keys);

    /// <summary>The keys as menus and tips show them: one that does nothing here is empty.</summary>
    public GlobalShortcuts Working(GlobalShortcuts keys)
    {
        string Left(string k) => Has(k) ? "" : k;
        return _now.Count == 0 ? keys
            : new GlobalShortcuts { StartOrResume = Left(keys.StartOrResume), Pause = Left(keys.Pause), Stop = Left(keys.Stop), Comment = Left(keys.Comment), CaptureNow = Left(keys.CaptureNow) };
    }
}
