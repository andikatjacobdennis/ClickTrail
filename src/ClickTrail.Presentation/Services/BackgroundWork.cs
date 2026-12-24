using System.IO;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Everything that takes long is made here, one after another, while the person works on: the videos of the video editor,
/// and guides that are saved in several forms. There is one list for both, so the computer is never asked for two at once.
/// </summary>
public sealed class BackgroundWork
{
    private readonly VideoStudio _studio;
    private readonly GuideSaver? _guides;
    private readonly ISettingsService? _settings;
    private CancellationTokenSource _end = new();
    private Task _working = Task.CompletedTask;
    private bool _resting;
    /// <summary>The copies this ClickTrail has seen on its list. Another one that runs at the same time has a list of its own.</summary>
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="folder">Where what is on the list is kept as it was when it was put there.</param>
    public BackgroundWork(RenderQueue queue, string folder, VideoStudio studio, GuideSaver? guides = null, ISettingsService? settings = null) =>
        (Queue, Folder, _studio, _guides, _settings) = (queue, folder, studio, guides, settings);

    public RenderQueue Queue { get; }
    internal string Folder { get; }

    /// <summary>What follows when a guide was saved (copying it, running a command). Called from any thread.</summary>
    public Func<string, Task>? Saved { get; set; }

    /// <summary>Makes what waits. While it is at work already, it takes what was added too.</summary>
    public void Start()
    {
        See();
        if (_working.IsCompleted) _working = WorkAsync(_end.Token); else if (!Queue.Working) _working = _working.ContinueWith(_ => WorkAsync(_end.Token), TaskScheduler.Default).Unwrap();
    }

    private async Task WorkAsync(CancellationToken ct)
    {
        try { await Task.Run(() => Queue.WorkAsync(MakeAsync, ct), CancellationToken.None).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        Tidy();
    }

    private async Task<string?> MakeAsync(RenderJob job, IProgress<double> progress, CancellationToken ct)
    {
        Tidy();
        var file = job.Copy is { } copy && File.Exists(copy) ? copy : job.File;
        if (job.Form is null)
        {
            // Read from the copy made when it was put on the list; what it names is found from the video's own folder.
            var c = VideoComposition.FromText(File.ReadAllText(file), Path.GetDirectoryName(job.File)!);
            return (await _studio.RenderVideoAsync(c, job.Output, true, new RenderShare(progress), ct, job.File).ConfigureAwait(false)).Note;
        }
        if (_guides is null || ExportFormats.Find(job.Form) is not { } form) throw new NotSupportedException(T("This version of ClickTrail cannot save guides like that."));
        if (!File.Exists(file)) throw new FileNotFoundException(T($"\"{file}\" is not there any more."));
        var settings = _settings?.Current ?? new RecorderSettings();
        var (made, steps) = await _guides.SaveAsync(new SaveOrder(file, job.Output, form), settings, replace: true,
            check: !job.Looked && (settings.Privacy ?? PrivacyOptions.Defaults).CheckBeforeSaving, progress, ct).ConfigureAwait(false);
        if (Saved is { } saved) await saved(made.OutputPath).ConfigureAwait(false);
        return made.Note ?? T(steps, $"{steps} step", $"{steps} steps");
    }

    /// <summary>A file of its own for something that is put on the list; it stays until the list needs it no more.</summary>
    internal string NewCopy(string ending)
    {
        Directory.CreateDirectory(Folder);
        Tidy();
        return Path.Combine(Folder, Guid.NewGuid().ToString("N") + ending);
    }

    private void See() { lock (_seen) _seen.UnionWith(Queue.Jobs.Where(j => j.Copy is not null).Select(j => j.Copy!)); }

    /// <summary>
    /// Removes the copies of what is done or no longer on the list: a guide's copy holds its screenshots. A file this list
    /// never had may belong to another ClickTrail that runs, so it stays for some days.
    /// </summary>
    internal void Tidy()
    {
        See();
        try
        {
            if (!Directory.Exists(Folder)) return;
            var needed = Queue.Jobs.Where(j => j.State != RenderState.Done && j.Copy is not null).Select(j => j.Copy!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> old;
            lock (_seen) old = Directory.EnumerateFiles(Folder).Where(f => !needed.Contains(f) && (_seen.Contains(f) || DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > Strays)).ToList();
            foreach (var file in old) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly TimeSpan Strays = TimeSpan.FromDays(3);

    /// <summary>
    /// While steps are recorded, nothing is made: the recording needs the computer. Afterwards it goes on, unless the
    /// person had stopped it.
    /// </summary>
    public void Rest(bool rest)
    {
        if (rest && !Queue.Paused) { _resting = true; Queue.Pause(); }
        else if (!rest && _resting) { _resting = false; if (Queue.Paused) Queue.Resume(); }
    }

    /// <summary>ClickTrail closes: what is being made is stopped, and made again from its start the next time.</summary>
    public async Task EndAsync()
    {
        var working = _working;
        _end.Cancel();
        await Task.WhenAny(working, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        _end = new CancellationTokenSource();
    }
}
