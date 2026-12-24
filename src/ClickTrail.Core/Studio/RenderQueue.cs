using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>Lets a render rest: while it is closed, no more frames are drawn; opened again, it goes on where it was.</summary>
public sealed class RenderGate
{
    private static readonly AsyncLocal<RenderGate?> Here = new();
    private readonly object _lock = new();
    private TaskCompletionSource? _closed;

    /// <summary>The gate of the render that is started from here, if it has one.</summary>
    public static RenderGate? Current { get => Here.Value; set => Here.Value = value; }

    public bool IsClosed { get { lock (_lock) return _closed is not null; } }
    public void Close() { lock (_lock) _closed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); }
    public void Open() { lock (_lock) { _closed?.TrySetResult(); _closed = null; } }

    /// <summary>Done at once while the gate is open; else when it opens, or when the render is stopped.</summary>
    public Task WhenOpen(CancellationToken ct = default)
    {
        lock (_lock) return _closed is null ? Task.CompletedTask : _closed.Task.WaitAsync(ct);
    }
}

public enum RenderState
{
    Waiting, Rendering, Done, Failed, Stopped,
    /// <summary>Not made until the person has looked at what was found in it.</summary>
    Held,
}

/// <summary>Something was found that a person must look at first; the message says what.</summary>
public sealed class LookFirstException(string message) : Exception(message);

/// <summary>One video, or one file of a guide, to be made: from which file, to which.</summary>
/// <param name="Preset">How it is saved (a delivery preset's id); null as the composition says.</param>
public sealed record RenderJob(string Id, string File, string Output, string? Preset, DateTime Added)
{
    public RenderState State { get; init; }
    /// <summary>The composition as it was when it was put in, so that going on with the file changes nothing of this video; null to read the file itself.</summary>
    public string? Copy { get; init; }
    /// <summary>For a guide: the kind of file it is saved as, by its short name ("pdf"); null for a video of the editor.</summary>
    public string? Form { get; init; }
    /// <summary>What the privacy check finds in the guide has been looked at: it is saved all the same.</summary>
    public bool Looked { get; init; }
    /// <summary>What went wrong, or what there is to know about the finished video.</summary>
    public string? Message { get; init; }
    public DateTime? Started { get; init; }
    public DateTime? Ended { get; init; }
    [JsonIgnore] public string Name => Path.GetFileName(File);
    [JsonIgnore] public bool IsOver => State is RenderState.Done or RenderState.Failed or RenderState.Stopped;
}

/// <summary>
/// Videos, and guides in several forms, to be made one after another. The list is kept in a file, so what was waiting is
/// still there after a restart; what was being made then is made again from its start.
/// </summary>
public sealed class RenderQueue
{
    /// <summary>How many videos that are over stay in the list.</summary>
    public const int Kept = 30;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly object _lock = new();
    private readonly string _path;
    private readonly Func<DateTime> _now;
    private readonly RenderGate _gate = new();
    private List<RenderJob> _jobs;
    private CancellationTokenSource? _current;
    private string? _running;
    private bool _working;

    public RenderQueue(string path, Func<DateTime>? now = null)
    {
        (_path, _now) = (path, now ?? (() => DateTime.UtcNow));
        _jobs = Load(path).Select(j => j.State == RenderState.Rendering ? j with { State = RenderState.Waiting, Started = null } : j).ToList();
    }

    public static string DefaultPath => Path.Combine(AppPaths.Root, "render-queue.json");

    public IReadOnlyList<RenderJob> Jobs { get { lock (_lock) return _jobs.ToList(); } }
    /// <summary>True while nothing is drawn: the video being made rests where it is, and no other is begun.</summary>
    public bool Paused => _gate.IsClosed;
    public bool Working { get { lock (_lock) return _working; } }
    /// <summary>How much of the video being made is done (0 to 1).</summary>
    public double Share { get; private set; }
    /// <summary>The list, or how far it is, has changed. May come from any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Puts a video at the end. The same file to the same place that is still waiting is not put in twice; it is then made
    /// from the newer <paramref name="copy"/>.
    /// </summary>
    /// <param name="form">For a guide: the kind of file it is saved as.</param>
    /// <param name="looked">For a guide: what is private in it was looked at before.</param>
    public RenderJob Add(string file, string output, string? preset = null, string? copy = null, string? form = null, bool looked = false)
    {
        (file, output) = (Path.GetFullPath(file), Path.GetFullPath(output));
        RenderJob job;
        lock (_lock)
        {
            int there = _jobs.FindIndex(j => j.State is RenderState.Waiting or RenderState.Held && Same(j.File, file) && Same(j.Output, output) && j.Preset == preset && j.Form == form);
            if (there >= 0) job = _jobs[there] = _jobs[there] with { State = RenderState.Waiting, Copy = copy, Looked = looked, Message = null };
            else
            {
                if (_jobs.Any(j => !j.IsOver && Same(j.Output, output))) throw new ArgumentException(form is null
                    ? T($"Another video in the queue is saved as {Path.GetFileName(output)}. Choose another name.")
                    : T($"Another file on the list is saved as {Path.GetFileName(output)}. Choose another name."));
                _jobs.Add(job = new RenderJob(Guid.NewGuid().ToString("N")[..12], file, output, preset, _now()) { Copy = copy, Form = form, Looked = looked });
            }
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return job;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes a video out of the list; the one being made is stopped first.</summary>
    public void Remove(string id) => Do(jobs =>
    {
        if (_running == id) _current?.Cancel();
        jobs.RemoveAll(j => j.Id == id);
    });

    /// <summary>Moves a waiting video to another place among those that wait (0: the next to be made).</summary>
    public void Move(string id, int to) => Do(jobs =>
    {
        if (jobs.FirstOrDefault(j => j.Id == id && j.State == RenderState.Waiting) is not { } job) return;
        jobs.Remove(job);
        var waiting = jobs.Where(j => j.State == RenderState.Waiting).ToList();
        to = Math.Clamp(to, 0, waiting.Count);
        jobs.Insert(to < waiting.Count ? jobs.IndexOf(waiting[to]) : jobs.Count, job);
    });

    /// <summary>Lets a video that failed or was stopped wait again, at the end; or one that somebody had to look at.</summary>
    /// <param name="looked">What was found in it was looked at: it is made all the same.</param>
    public void Again(string id, bool looked = false) => Do(jobs =>
    {
        if (jobs.FirstOrDefault(j => j.Id == id && (j.IsOver || j.State == RenderState.Held)) is not { } job) return;
        jobs.Remove(job);
        jobs.Add(job with { State = RenderState.Waiting, Message = null, Started = null, Ended = null, Added = _now(), Looked = job.Looked || looked });
    });

    /// <summary>Takes every video that is over out of the list. The videos themselves stay where they are.</summary>
    public void Clear() => Do(jobs => jobs.RemoveAll(j => j.IsOver));

    public void Pause() { _gate.Close(); Changed?.Invoke(this, EventArgs.Empty); }
    public void Resume() { _gate.Open(); Changed?.Invoke(this, EventArgs.Empty); }

    /// <summary>Stops the video being made; the others go on.</summary>
    public void StopCurrent() { lock (_lock) _current?.Cancel(); }

    private void Do(Action<List<RenderJob>> change)
    {
        lock (_lock) { change(_jobs); Save(); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Put(string id, Func<RenderJob, RenderJob> change) => Do(jobs =>
    {
        int k = jobs.FindIndex(j => j.Id == id);
        if (k >= 0) jobs[k] = change(jobs[k]);
        // Only the last ones that are over are kept.
        foreach (var old in jobs.Where(j => j.IsOver).OrderByDescending(j => j.Ended).Skip(Kept).ToList()) jobs.Remove(old);
    });

    /// <summary>
    /// Makes the waiting videos, one after another, until none is left. Called again while it works, it does nothing: the
    /// one at work takes what was added too.
    /// </summary>
    /// <param name="render">Makes one video, telling how much is done, and returns what there is to know about it.</param>
    public async Task WorkAsync(Func<RenderJob, IProgress<double>, CancellationToken, Task<string?>> render, CancellationToken ct = default)
    {
        lock (_lock) { if (_working) return; _working = true; }
        try
        {
            while (true)
            {
                await _gate.WhenOpen(ct).ConfigureAwait(false);
                RenderJob? job;
                CancellationTokenSource stop;
                lock (_lock)
                {
                    job = _jobs.FirstOrDefault(j => j.State == RenderState.Waiting);
                    // Looked at and left in one go, so a video added just now is never missed.
                    if (job is null) { _working = false; break; }
                    (_running, _current) = (job.Id, stop = CancellationTokenSource.CreateLinkedTokenSource(ct));
                }
                Share = 0;
                Put(job.Id, j => j with { State = RenderState.Rendering, Started = _now() });
                try
                {
                    RenderGate.Current = _gate;
                    var said = await render(job, new Told(this), stop.Token).ConfigureAwait(false);
                    Put(job.Id, j => j with { State = RenderState.Done, Ended = _now(), Message = said });
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    // Closing the program is no wish to have the video no more: it waits for the next start.
                    if (ct.IsCancellationRequested) { Put(job.Id, j => j with { State = RenderState.Waiting, Started = null }); throw; }
                    Put(job.Id, j => j with { State = RenderState.Stopped, Ended = _now(), Message = null });
                }
                catch (LookFirstException ex)
                {
                    Put(job.Id, j => j with { State = RenderState.Held, Message = ex.Message });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Put(job.Id, j => j with { State = RenderState.Failed, Ended = _now(), Message = ex.Message });
                }
                finally
                {
                    RenderGate.Current = null;
                    lock (_lock) (_running, _current) = (null, null);
                    stop.Dispose();
                }
            }
        }
        finally { lock (_lock) _working = false; Changed?.Invoke(this, EventArgs.Empty); }
    }

    private sealed class Told(RenderQueue queue) : IProgress<double>
    {
        public void Report(double share)
        {
            share = Math.Clamp(share, 0, 1);
            // A thousandth is as fine as it is shown.
            if (Math.Abs(share - queue.Share) < 0.001 && share < 1) return;
            queue.Share = share;
            queue.Changed?.Invoke(queue, EventArgs.Empty);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(_jobs, Json);
            ResilientIO.WriteAtomic(_path, s => s.Write(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the queue works on without its file
    }

    private static List<RenderJob> Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<RenderJob>>(File.ReadAllBytes(path), Json)?.Where(j => j is { Id: not null, File: not null, Output: not null }).ToList() ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
}
