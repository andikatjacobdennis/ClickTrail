using System.Net.Http;
using ClickTrail.Core.Updates;
using Prism.Commands;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Asking for a new version: only on request, and only to say what there is.</summary>
public sealed partial class RecorderViewModel
{
    private DelegateCommand? _checkForUpdate;
    private bool _asking;

    /// <summary>Looks up the newest version, says what is new in it and offers to open its page. An organisation can turn it off.</summary>
    public DelegateCommand CheckForUpdateCommand => _checkForUpdate ??= new DelegateCommand(() => _ = CheckForUpdateAsync(), () => !_policy.DisableUpdateCheck && !_asking);

    /// <summary>Finds the newest version (a test gives its own answer).</summary>
    internal Func<CancellationToken, Task<PublishedVersion>> NewestVersion { get; set; } = async ct =>
    {
        using var http = new HttpClient();
        return await UpdateCheck.LatestAsync(http, ct);
    };

    /// <summary>The version in use.</summary>
    internal Version OwnVersion { get; set; } = typeof(RecorderViewModel).Assembly.GetName().Version ?? new Version(1, 0, 0);

    internal async Task CheckForUpdateAsync()
    {
        if (_asking || _policy.DisableUpdateCheck) return;
        _asking = true;
        CheckForUpdateCommand.RaiseCanExecuteChanged();
        try
        {
            var newest = await NewestVersion(CancellationToken.None);
            if (!newest.IsAfter(OwnVersion))
            {
                _messages.ShowInformation(T($"You have the newest version of ClickTrail, {OwnVersion.ToString(3)}."));
                return;
            }
            string news = newest.News.Count == 0 ? "" : T("\n\nWhat is new:\n") + string.Join("\n", newest.News.Select(n => "• " + n));
            if (_messages.AskYesNo(T($"ClickTrail {newest.Number} is out. You have {OwnVersion.ToString(3)}.{news}\n\nOpen its page to download it? ClickTrail downloads and installs nothing by itself."))
                && !_shell.OpenWebPage(newest.Page))
                _messages.ShowError(T($"ClickTrail could not open {newest.Page}. Check that a web browser is set up on this computer."));
        }
        catch (UpdateCheckException ex) { _messages.ShowError(T("ClickTrail could not look for a new version.\n\n") + ex.Message); }
        finally
        {
            _asking = false;
            CheckForUpdateCommand.RaiseCanExecuteChanged();
        }
    }
}
