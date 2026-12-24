using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>What is said about a download. Each is a whole sentence, so that it can be put into any language.</summary>
/// <param name="NotYet">That it was not downloaded, with its size.</param>
/// <param name="Percent">That it is being downloaded, with how much is done (0 to 1).</param>
/// <param name="NoConnection">What to do when the internet cannot be reached.</param>
/// <param name="Failed">What stands before the reason why it could not be downloaded.</param>
/// <param name="NotRemoved">What stands before the reason why it could not be removed.</param>
public sealed record ModelWords(string Installed, Func<string, string> NotYet, string Going, Func<double, string> Percent, string NoConnection, string Failed, string NotRemoved);

/// <summary>
/// A row of the settings for something large that is downloaded once, and only when it is asked for: whether it is there, its size, how far the download is,
/// and the buttons that get it, stop that and take it away.
/// </summary>
public sealed class ModelDownload : BindableBase
{
    private readonly IDownloadedModel? _model;
    private readonly IMessageService _messages;
    private readonly ModelWords _says;
    private readonly Action? _changed;
    private CancellationTokenSource? _going;
    private bool _closed;
    private string _status = "";

    /// <param name="changed">Called after it was downloaded or removed, and when the download was stopped.</param>
    public ModelDownload(IDownloadedModel? model, IMessageService messages, ModelWords says, Action? changed = null)
    {
        (_model, _messages, _says, _changed) = (model, messages, says, changed);
        DownloadCommand = new DelegateCommand(() => _ = DownloadAsync(), () => _model is { IsInstalled: false } && _going is null);
        StopCommand = new DelegateCommand(() => _going?.Cancel(), () => _going is not null);
        RemoveCommand = new DelegateCommand(Remove, () => _model is { IsInstalled: true } && _going is null);
    }

    public DelegateCommand DownloadCommand { get; }
    public DelegateCommand StopCommand { get; }
    public DelegateCommand RemoveCommand { get; }

    /// <summary>"Natural voices: not downloaded (383 MB, once).", "Downloading natural voices… 42%", "Natural voices are installed."</summary>
    public string Status
    {
        get => _status.Length > 0 ? _status : _model is null ? "" : _model.IsInstalled ? _says.Installed : _says.NotYet(_model.SizeText);
        private set => SetProperty(ref _status, value);
    }

    private void Raise()
    {
        DownloadCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
    }

    private void Rest()
    {
        Status = "";
        RaisePropertyChanged(nameof(Status));
        Raise();
        _changed?.Invoke();
    }

    /// <summary>Downloads it. A window that was closed meanwhile shows no message.</summary>
    public async Task DownloadAsync()
    {
        if (_model is null || _going is not null) return;
        _going = new CancellationTokenSource();
        Raise();
        Status = _says.Going;
        try
        {
            await _model.DownloadAsync(new Progress<double>(p => { if (_going is not null) Status = _says.Percent(p); }), _going.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed) _messages.ShowInformation(T("The download was stopped. Nothing was kept."));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException { StatusCode: null } or System.Net.Http.HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException })
        {
            // No connection, or one that broke off: say what to do, not the socket error.
            if (!_closed) _messages.ShowError(_says.NoConnection);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!_closed) _messages.ShowError(_says.Failed + ex.Message);
        }
        finally
        {
            _going.Dispose();
            _going = null;
            Rest();
        }
    }

    private void Remove()
    {
        if (_model is null) return;
        try { _model.Remove(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _messages.ShowError(_says.NotRemoved + ex.Message); }
        Rest();
    }

    /// <summary>The window is open: what happens is told in it.</summary>
    public void Open() => _closed = false;

    /// <summary>
    /// The window was closed, and a download that is still going stops with it: its progress shows only there, and a large download that runs on
    /// unseen, then brings up a message later, would surprise.
    /// </summary>
    public void Close()
    {
        _closed = true;
        _going?.Cancel();
    }
}
