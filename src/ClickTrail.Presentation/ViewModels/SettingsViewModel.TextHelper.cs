using System.IO;
using ClickTrail.Core.Settings;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The settings page of the optional text helper.</summary>
public sealed partial class SettingsViewModel
{
    private readonly TextHelpers? _helpers;
    private bool _helperOn, _forgetKey;
    private string _helperAddress = "", _helperModel = "", _helperKey = "", _helperStatus = "";
    private CancellationTokenSource? _trying;

    /// <summary>False when the organisation has turned it off, or there is none here.</summary>
    public bool HelperAllowed => _helpers is { Allowed: true };
    public bool HelperNotAllowed => _helpers is { Allowed: false };

    public bool HelperOn { get => _helperOn; set { if (SetProperty(ref _helperOn, value)) RaiseHelper(); } }
    public string HelperAddress { get => _helperAddress; set { if (SetProperty(ref _helperAddress, value ?? "")) RaiseHelper(); } }
    public string HelperModel { get => _helperModel; set { if (SetProperty(ref _helperModel, value ?? "")) RaiseHelper(); } }

    /// <summary>A new key as it is typed; a key that is kept already is never shown.</summary>
    public string HelperKey { get => _helperKey; set { if (SetProperty(ref _helperKey, value ?? "")) RaiseHelper(); } }

    /// <summary>Whether a key is kept for the address that is typed in.</summary>
    public bool HasHelperKey => !_forgetKey && _helpers?.KeyFor(HelperOptions().Target) is not null;

    public string HelperKeyText => HasHelperKey ? T("A key is kept for this address. Type another one to change it.")
        : T("Kept encrypted for your Windows account, and sent only to this address. A model on this computer needs none.");

    /// <summary>Where the texts go.</summary>
    public string HelperWhere => HelperOn ? TextHelpers.Told(HelperOptions()) : "";

    /// <summary>What came of trying it.</summary>
    public string HelperStatus { get => _helperStatus; private set => SetProperty(ref _helperStatus, value); }

    public DelegateCommand TryHelperCommand => _tryHelper ??= new DelegateCommand(() => _ = TryHelperAsync(), () => HelperAllowed && HelperOn && _trying is null);
    private DelegateCommand? _tryHelper;
    public DelegateCommand ForgetHelperKeyCommand => _forgetHelperKey ??= new DelegateCommand(() => { _forgetKey = true; HelperKey = ""; RaiseHelper(); }, () => HasHelperKey);
    private DelegateCommand? _forgetHelperKey;

    private void RaiseHelper()
    {
        foreach (var name in new[] { nameof(HasHelperKey), nameof(HelperKeyText), nameof(HelperWhere) }) RaisePropertyChanged(name);
        TryHelperCommand.RaiseCanExecuteChanged();
        ForgetHelperKeyCommand.RaiseCanExecuteChanged();
    }

    private TextHelperOptions HelperOptions() => new()
    {
        On = HelperOn,
        Address = string.IsNullOrWhiteSpace(HelperAddress) ? null : HelperAddress.Trim(),
        Model = string.IsNullOrWhiteSpace(HelperModel) ? null : HelperModel.Trim(),
    };

    private void LoadHelper(TextHelperOptions o)
    {
        (HelperOn, HelperAddress, HelperModel) = (o.On, o.Address ?? "", o.Model ?? "");
        (_forgetKey, HelperKey, HelperStatus) = (false, "", "");
        RaiseHelper();
    }

    /// <summary>Keeps or lets go of the key, when the other settings were taken.</summary>
    private string? KeepHelperKey()
    {
        if (_helpers is not { KeepsKeys: true } || !_forgetKey && string.IsNullOrWhiteSpace(HelperKey)) return null;
        try { _helpers.KeepKey(string.IsNullOrWhiteSpace(HelperKey) ? null : HelperKey, HelperOptions().Target); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return T("The text helper's key could not be kept: ") + ex.Message; }
    }

    /// <summary>The sentence that is sent to try the helper: nothing of the user's own.</summary>
    internal const string TryText = "In order to save the report, the user has to perform a click on the button that is called “Save”.";

    /// <summary>Asks the model for one short sentence, so that the person sees whether it works before a guide depends on it.</summary>
    public async Task TryHelperAsync()
    {
        if (_helpers is null || _trying is not null) return;
        var options = HelperOptions();
        if (options.Validate().FirstOrDefault() is { } problem) { HelperStatus = problem; return; }
        _trying = new CancellationTokenSource();
        TryHelperCommand.RaiseCanExecuteChanged();
        HelperStatus = T("Asking the model...");
        try
        {
            string? key = !string.IsNullOrWhiteSpace(HelperKey) ? HelperKey.Trim() : _forgetKey ? null : _helpers.KeyFor(options.Target);
            var ct = _trying.Token;
            var answers = await Task.Run(async () =>
            {
                var helper = _helpers.Create(options, key);
                try { return await helper.EachAsync("Write each text again as one short instruction.", new[] { new HelperText(1, TryText, "an example") }, ct: ct); }
                finally { (helper as IDisposable)?.Dispose(); }
            }, ct);
            HelperStatus = answers.Texts.TryGetValue(1, out var made) ? T("It works. The model wrote: ") + made : T("The model answered, but not in the way that is needed. ") + answers.Notes.FirstOrDefault();
        }
        catch (OperationCanceledException) { HelperStatus = ""; }
        catch (TextHelperException ex) { HelperStatus = ex.Message; }
        finally
        {
            _trying.Dispose();
            _trying = null;
            TryHelperCommand.RaiseCanExecuteChanged();
        }
    }
}
