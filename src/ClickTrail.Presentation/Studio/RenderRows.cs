using System.Collections.ObjectModel;
using System.IO;
using ClickTrail.Core.Studio;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

/// <summary>Something on the list of what is made in the background, as it is shown. It stays the same row while it is made, so a button on it can be pressed and keeps the focus.</summary>
public sealed class RenderRow : Prism.Mvvm.BindableBase
{
    internal RenderRow(RenderJob job, string state, double share) => (Job, State, Share) = (job, state, share);

    public RenderJob Job { get; private set; }
    public string Name => Path.GetFileName(Job.Output);
    public string Where => Path.GetDirectoryName(Job.Output) ?? "";
    /// <summary>How it is, in words.</summary>
    public string State { get; private set; }
    /// <summary>How much of it is made, from 0 to 1.</summary>
    public double Share { get; private set; }
    public bool IsWorking => Job.State == RenderState.Rendering;
    public bool IsDone => Job.State == RenderState.Done;
    public bool CanAgain => Job.State is RenderState.Failed or RenderState.Stopped;
    public bool CanMove => Job.State == RenderState.Waiting;
    /// <summary>Something private was found in the guide: it waits until the person says what to do.</summary>
    public bool IsHeld => Job.State == RenderState.Held;

    internal void Take(RenderRow now)
    {
        if (now.Job == Job && now.State == State && now.Share == Share) return;
        (Job, State, Share) = (now.Job, now.State, now.Share);
        RaisePropertyChanged(string.Empty);
    }
}

/// <summary>The list of what is made in the background, as a window shows it, with what its buttons do.</summary>
public sealed class RenderRows : Prism.Mvvm.BindableBase, IDisposable
{
    private readonly BackgroundWork _work;
    private readonly IShellService _shell;
    private readonly SynchronizationContext? _home = SynchronizationContext.Current;
    private readonly int _homeThread = Environment.CurrentManagedThreadId;
    private bool _over;

    public RenderRows(BackgroundWork work, IShellService shell)
    {
        (_work, _shell) = (work, shell);
        _work.Queue.Changed += OnChanged;
        Read();
    }

    public void Dispose() { _over = true; _work.Queue.Changed -= OnChanged; }

    public ObservableCollection<RenderRow> Items { get; } = new();
    public bool Any => Items.Count > 0;
    public bool Paused => _work.Queue.Paused;
    /// <summary>One line about them ("Making 1 of 3: lesson.mp4, 42 %").</summary>
    public string Text { get; private set; } = "";
    /// <summary>The list was read again.</summary>
    public event EventHandler? Changed;

    private void OnChanged(object? sender, EventArgs e)
    {
        // The queue works on threads of its own.
        if (_home is null || Environment.CurrentManagedThreadId == _homeThread) Read(); else _home.Post(_ => { if (!_over) Read(); }, null);
    }

    private void Read()
    {
        var queue = _work.Queue;
        var jobs = queue.Jobs;
        double share = queue.Share;
        var rows = jobs.Select(j => new RenderRow(j, j.State switch
        {
            RenderState.Waiting => queue.Paused ? T("Waits: paused") : T("Waits"),
            RenderState.Rendering => queue.Paused ? T($"Paused at {share:P0}") : Left(j, share) is { } left ? T($"{share:P0}, about {left} left") : $"{share:P0}",
            RenderState.Done => j is { Started: { } a, Ended: { } b } && (b - a).TotalSeconds >= 1 ? T($"Done in {StudioViewModel.Clock((b - a).TotalSeconds, false)}") : T("Done"),
            RenderState.Failed => T($"Not made: {j.Message}"),
            RenderState.Held => T($"Not saved yet. {j.Message}."),
            _ => T("Stopped"),
        }, j.State == RenderState.Rendering ? share : j.State == RenderState.Done ? 1 : 0)).ToList();
        for (int i = 0; i < rows.Count; i++)
            if (i >= Items.Count) Items.Add(rows[i]); else if (Items[i].Job.Id == rows[i].Job.Id) Items[i].Take(rows[i]); else Items[i] = rows[i];
        while (Items.Count > rows.Count) Items.RemoveAt(Items.Count - 1);
        int open = jobs.Count(j => j.State is RenderState.Waiting or RenderState.Rendering), held = jobs.Count(j => j.State == RenderState.Held);
        Text = jobs.FirstOrDefault(j => j.State == RenderState.Rendering) is { } now
            ? Making(Path.GetFileName(now.Output), share, open - 1, queue.Paused)
            : open > 0 ? T(open, $"{open} file waits", $"{open} files wait")
            : held > 0 ? T(held, $"{held} file waits for you to look", $"{held} files wait for you to look") : jobs.Count > 0 ? T("Everything on the list is done") : "";
        foreach (var name in new[] { nameof(Any), nameof(Paused), nameof(Text) }) RaisePropertyChanged(name);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Making(string file, double share, int more, bool paused) => (more > 0, paused) switch
    {
        (false, false) => T($"Making {file}: {share:P0}"),
        (true, false) => T($"Making {file}: {share:P0}, {more} more"),
        (false, true) => T($"Making {file}: {share:P0} (paused)"),
        _ => T($"Making {file}: {share:P0}, {more} more (paused)"),
    };

    /// <summary>How long it still takes. Null while nobody can say.</summary>
    private static string? Left(RenderJob j, double share)
    {
        if (j.Started is not { } started || share < 0.03) return null;
        double gone = (DateTime.UtcNow - started).TotalSeconds;
        return gone < 5 ? null : StudioViewModel.Clock(gone / share - gone, false);
    }

    public void PauseOrGoOn() { if (_work.Queue.Paused) _work.Queue.Resume(); else _work.Queue.Pause(); }
    public void Stop(RenderRow row) { if (row.IsWorking) _work.Queue.StopCurrent(); else { _work.Queue.Remove(row.Job.Id); _work.Tidy(); } }
    public void Again(RenderRow row) { _work.Queue.Again(row.Job.Id); _work.Start(); }
    /// <summary>The person has looked at what was found: the guide is saved, in this form and in the others that wait for the same.</summary>
    public void SaveAnyway(RenderRow row)
    {
        foreach (var job in _work.Queue.Jobs.Where(j => j.State == RenderState.Held && string.Equals(j.Copy ?? j.File, row.Job.Copy ?? row.Job.File, StringComparison.OrdinalIgnoreCase)))
            _work.Queue.Again(job.Id, looked: true);
        _work.Start();
    }
    public void Sooner(RenderRow row) { int k = Items.ToList().FindIndex(r => r.Job.Id == row.Job.Id); if (k > 0) _work.Queue.Move(row.Job.Id, k - 1); }
    public void Show(RenderRow row) => _shell.ShowInFolder(Made(row));
    public void Open(RenderRow row) => _shell.OpenFile(Made(row));
    public void Clear() { _work.Queue.Clear(); _work.Tidy(); }

    /// <summary>The finished file: a form that makes a folder has its text in there.</summary>
    private static string Made(RenderRow row) =>
        row.Job.Form is { } form && ClickTrail.Export.ExportFormats.Find(form) is { } f && ClickTrail.Export.RecordingExporter.MakesFolder(f)
            ? ClickTrail.Export.RecordingExporter.FolderTarget(row.Job.Output, ClickTrail.Export.ExportFormats.Extension(f)).File : row.Job.Output;
}
