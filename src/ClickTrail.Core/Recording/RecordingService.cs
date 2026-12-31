using System.Threading.Channels;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Recording;

/// <param name="Notes">What was on the screen when the picture was taken; null when it was taken just now.</param>
public sealed record CommentInput(string Text, PixelRect? Region, CapturedFrame? Frame, string? CaptureFailure, long Timestamp,
    string? Description = null, ScreenNotes? Notes = null);

public interface IRecordingService
{
    RecordingSession? Session { get; }
    bool IsObserving { get; }
    /// <summary>Raised on a worker thread after a step has been committed to the session store.</summary>
    event EventHandler<RecordedStep>? StepRecorded;
    /// <summary>Raised on a worker thread for a recoverable problem (one step or one write failed); recording continues.</summary>
    event EventHandler<Exception>? PipelineFaulted;
    /// <summary>Raised on a worker thread when input observation itself stopped working. Recording cannot continue;
    /// the caller should stop the recording and offer the captured steps for review.</summary>
    event EventHandler<Exception>? ObservationFailed;
    /// <summary>Raised on the observer thread for each click that starts or completes an action, after its screenshot
    /// was taken. Never raised for input on recorder windows or while paused.</summary>
    event EventHandler<LiveClick>? ClickObserved;
    Task StartAsync();
    Task PauseAsync();
    Task ResumeAsync();
    Task<RecordingSession> StopAsync();
    Task AddCommentAsync(CommentInput comment);
    /// <summary>Blacks out what Settings hides, for pictures of the screen that are taken elsewhere; null when that cannot be done.</summary>
    ScreenHiding? Hiding => null;
    /// <summary>Whether texts are kept when Settings asks for it. A recording that nobody can see keeps none.</summary>
    bool MayKeepTexts { get => true; set { } }
    /// <summary>Opens a previously stored, finished session (crash recovery) for review and saving.</summary>
    void OpenForReview(RecordingSession session);
    /// <summary>Ends the finished session. Deletes its stored data when <paramref name="deleteData"/> is true.</summary>
    void CloseSession(bool deleteData);
    Task ShutdownAsync();
}

/// <summary>Reports how recording is adapting to memory and disk pressure.</summary>
public interface IResourceAwareRecording
{
    ResourceLevel ResourceLevel { get; }
    /// <summary>Raised on the observer thread when the level changes while recording.</summary>
    event EventHandler<ResourceLevel>? ResourceLevelChanged;
}

/// <summary>
/// Recording pipeline:
/// <code>
/// hook thread ──► raw channel ──► observer (grouping, capture, UIA start) ──► draft channel ──► committer (UIA await,
///  (TryWrite, O(1))                (one per run, ordered)                        (ordered)      annotate, PNG, journal)
/// </code>
/// Screenshots are taken by the observer as soon as the event that starts an action is dequeued, so each
/// image represents the screen at the moment of the action (normally before the target reacts). At most
/// <see cref="MaxFramesInFlight"/> uncompressed frames exist at once; beyond that a step is recorded with a
/// <see cref="ScreenshotStatus.Dropped"/> screenshot instead of blocking input processing.
/// </summary>
public sealed class RecordingService : IRecordingService, IResourceAwareRecording
{
    private readonly IInputObservationService _input;
    private readonly IWindowInfoService _windows;
    private readonly IUiElementInspectionService _inspector;
    private readonly IScreenCaptureService _capture;
    private readonly IImageEncoder _encoder;
    private readonly IRecordingStore _store;
    private readonly ISettingsService _settings;
    private readonly IClock _clock;
    private readonly IClickAnnotationRenderer? _annotations;
    private readonly IResourceMonitor? _resources;
    private readonly Privacy.ITextRecognizer? _ocr;
    private readonly Func<StepNaming>? _makeNaming;
    private readonly ScreenHiding _hiding;
    private readonly IShownTextReader? _texts;
    private readonly IKeySigns? _signs;
    /// <summary>Follows typing while a run observes; null when typed text is not kept.</summary>
    private volatile TypingNotes? _typing;
    /// <summary>The text of each program that the last step with its text shows.</summary>
    private readonly Dictionary<string, string> _lastShown = new();
    /// <summary>Finished as soon as something else is done.</summary>
    private TaskCompletionSource _nextInput = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _watching;
    /// <summary>The names of shortcuts and controls, as they were when the recording started.</summary>
    private StepNaming _naming = StepNaming.Known;
    private int _resourceLevel; // ResourceLevel, read and written atomically

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sessionLock = new();
    private Channel<StepDraft>? _drafts;
    private Task? _committer;
    private IInputObservationRun? _run;
    private Task? _observer;
    private IDisposable? _ownership;
    private long _startTimestamp;
    private int _framesInFlight;
    private int _nextNumber;

    public RecordingService(
        IInputObservationService input,
        IWindowInfoService windows,
        IUiElementInspectionService inspector,
        IScreenCaptureService capture,
        IImageEncoder encoder,
        IRecordingStore store,
        ISettingsService settings,
        IClock clock,
        IClickAnnotationRenderer? annotations = null,
        IResourceMonitor? resources = null,
        Privacy.ITextRecognizer? textRecognizer = null,
        Func<StepNaming>? naming = null,
        IFieldFinder? fieldFinder = null,
        IShownTextReader? texts = null,
        IKeySigns? signs = null)
    {
        _texts = texts;
        _signs = signs;
        _hiding = new ScreenHiding(windows, settings, fieldFinder);
        _ocr = textRecognizer;
        _makeNaming = naming;
        _resources = resources;
        _input = input;
        _windows = windows;
        _inspector = inspector;
        _capture = capture;
        _encoder = encoder;
        _store = store;
        _settings = settings;
        _clock = clock;
        _annotations = annotations;
    }

    public int MaxFramesInFlight { get; init; } = 4;
    public TimeSpan InspectionTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public ScreenHiding Hiding => _hiding;
    public RecordingSession? Session { get; private set; }
    public bool IsObserving => _run is not null;
    internal int FramesInFlight => Volatile.Read(ref _framesInFlight);

    public event EventHandler<RecordedStep>? StepRecorded;
    public event EventHandler<Exception>? PipelineFaulted;
    public event EventHandler<Exception>? ObservationFailed;
    public event EventHandler<LiveClick>? ClickObserved;
    public event EventHandler<ResourceLevel>? ResourceLevelChanged;

    public ResourceLevel ResourceLevel => (ResourceLevel)Volatile.Read(ref _resourceLevel);

    /// <summary>Samples the resource monitor (cheap, cached) and raises <see cref="ResourceLevelChanged"/> on a change.</summary>
    private ResourceLevel SampleResources()
    {
        if (_resources is null) return ResourceLevel.Normal;
        ResourceLevel level;
        try { level = ResourcePolicy.Evaluate(_resources.Current); }
        catch (Exception) { level = ResourceLevel.Normal; } // a failed measurement must never stop recording
        if ((int)level != Interlocked.Exchange(ref _resourceLevel, (int)level))
        {
            try { ResourceLevelChanged?.Invoke(this, level); } catch { /* a notification must never break recording */ }
        }
        return level;
    }

    // ------------------------------------------------------------------ lifecycle

    public async Task StartAsync()
    {
        var opts = _settings.Current.Recording ?? Settings.RecordingOptions.Defaults;
        _inspector.ConfigureAddresses(opts.PageAddresses, opts.FullAddresses);
        _inspector.AskBusinessPrograms(opts.AskBusinessPrograms);
        _naming = NamesFor();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Session is not null) throw new InvalidOperationException("A recording session is already open.");
            var session = new RecordingSession
            {
                StartedAt = _clock.Now,
                OperatingSystem = DescribeOperatingSystem(),
                Language = _settings.Current.LanguageOfGuides,
            };
            // Words that did not come with ClickTrail go along with the guide, for a computer that does not have them.
            if (session.Language is { } language && !WordFile.Shipped.Contains(language)) session.FixedWords = GuideWords.InItself(language);
            _startTimestamp = _clock.Timestamp;
            _store.Create(session);
            _ownership = _store.AcquireLock(session.Id);
            _nextNumber = 0;
            _lastShown.Clear();
            _drafts = Channel.CreateBounded<StepDraft>(new BoundedChannelOptions(256)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait,
            });
            Session = session;
            var reader = _drafts.Reader;
            _committer = Task.Run(() => CommitLoopAsync(session, reader));
            try
            {
                StartRunCore();
            }
            catch
            {
                _drafts.Writer.TryComplete();
                await _committer.ConfigureAwait(false);
                Session = null;
                _drafts = null;
                _committer = null;
                ReleaseOwnership();
                TryDelete(session.Id);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The names a recording that starts now would use.</summary>
    internal StepNaming NamesFor()
    {
        try { return _makeNaming?.Invoke() ?? StepNaming.Known; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return StepNaming.Known; }
    }

    public async Task PauseAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Session is null) throw new InvalidOperationException("No recording is active.");
            await StopRunCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ResumeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Session is null || _drafts is null) throw new InvalidOperationException("No recording is active.");
            if (_run is null) StartRunCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RecordingSession> StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = Session ?? throw new InvalidOperationException("No recording is active.");
            await StopRunCoreAsync().ConfigureAwait(false);
            if (_drafts is not null)
            {
                _drafts.Writer.TryComplete();
                if (_committer is not null) await _committer.ConfigureAwait(false);
                _drafts = null;
                _committer = null;
                session.EndedAt ??= _clock.Now;
                SaveSnapshot(session);
                _inspector.AskBusinessPrograms(false);
            }
            return session;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddCommentAsync(CommentInput comment)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var writer = _drafts?.Writer;
            if (Session is null || writer is null)
            {
                comment.Frame?.Dispose();
                throw new InvalidOperationException("No recording is active.");
            }
            var notes = comment.Notes;
            if (notes is null && comment.Frame is not null) _hiding.Taken(notes = _hiding.Begin(), comment.Frame.Bounds);
            // Only the part of the screen that is being recorded, as for a click's screenshot.
            var (frame, failure) = comment.Frame is { } taken ? KeepInScope(taken) : (null, comment.CaptureFailure);
            var ctx = new ActionContext
            {
                Frame = frame,
                Notes = notes,
                CaptureFailure = failure,
                CaptureDisabled = frame is null && failure is null,
            };
            if (frame is { } f && notes is not null) ctx.Masked = MaskWindows(f, notes);
            // Text that is being typed stands before what is said about it.
            if (_typing is { } typing && TypedStep(typing, comment.Timestamp, ctx) is { } typed) await writer.WriteAsync(typed).ConfigureAwait(false);
            await writer.WriteAsync(new StepDraft(ActionKind.Comment, comment.Timestamp, null, ctx, comment)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void OpenForReview(RecordingSession session)
    {
        if (Session is not null) throw new InvalidOperationException("A recording session is already open.");
        _ownership = _store.AcquireLock(session.Id);
        session.EndedAt ??= session.Steps.Count > 0 ? session.Steps[^1].Timestamp : session.StartedAt;
        Session = session;
    }

    public void CloseSession(bool deleteData)
    {
        if (_run is not null || _drafts is not null)
            throw new InvalidOperationException("Stop the recording before closing the session.");
        var session = Session;
        Session = null;
        ReleaseOwnership();
        if (session is not null && deleteData) TryDelete(session.Id);
    }

    public async Task ShutdownAsync()
    {
        if (Session is not null && (_run is not null || _drafts is not null))
        {
            try { await StopAsync().ConfigureAwait(false); }
            catch (Exception ex) { PipelineFaulted?.Invoke(this, ex); }
        }
        ReleaseOwnership();
    }

    private void ReleaseOwnership()
    {
        _ownership?.Dispose();
        _ownership = null;
    }

    private void StartRunCore()
    {
        var writer = _drafts!.Writer;
        var options = _windows.GetGroupingOptions(Math.Max(1, _clock.Frequency / 1000));
        var run = _input.Start();
        _run = run;
        var grouper = new InputGrouper(options, _signs is null ? null : _signs.On);
        _programs.Clear();
        _typing = _texts is not null && MayKeepTexts && Recording.KeepTypedText
            ? new TypingNotes(_texts, () => _clock.Timestamp, _clock.Frequency / 1000.0, (field, window) => _hiding.Lists(field, ProgramOf(window))) : null;
        _observer = Task.Run(() => ObserveLoopAsync(run, grouper, writer));
        if (_hiding.Watches)
        {
            var watching = _watching = new CancellationTokenSource();
            _ = Task.Run(() => _hiding.WatchAsync(watching.Token));
        }
    }

    private async Task StopRunCoreAsync()
    {
        var run = _run;
        if (run is null) return;
        run.Stop();
        _watching?.Cancel();
        _watching = null;
        if (_observer is not null) await _observer.ConfigureAwait(false);
        if (Session is { } s)
        {
            lock (_sessionLock) s.DroppedInputEvents += run.DroppedEvents;
        }
        run.Dispose();
        _run = null;
        _observer = null;
        _typing = null;
        // A paused recording is a natural checkpoint: compact the journal into a snapshot.
        if (Session is { } session && _drafts is not null)
        {
            await WaitForCommitsAsync().ConfigureAwait(false);
            SaveSnapshot(session);
        }
    }

    /// <summary>Waits until the committer has drained drafts written so far (bounded wait).</summary>
    private async Task WaitForCommitsAsync()
    {
        var reader = _drafts?.Reader;
        if (reader is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (reader.Count > 0 && sw.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(10).ConfigureAwait(false);
    }

    private void TryDelete(Guid id)
    {
        try { _store.Delete(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for manual cleanup */ }
    }

    private void RaiseClick(LiveClick click)
    {
        try { ClickObserved?.Invoke(this, click); }
        catch { /* a visual effect must never break recording */ }
    }

    // ------------------------------------------------------------------ observer

    private async Task ObserveLoopAsync(IInputObservationRun run, InputGrouper grouper, ChannelWriter<StepDraft> writer)
    {
        var contexts = new Dictionary<long, ActionContext>();
        var typing = _typing;
        IReadOnlyList<PixelRect> monitors;
        try { monitors = _capture.GetMonitorBounds(); }
        catch { monitors = Array.Empty<PixelRect>(); }
        var reader = run.Events;
        double ticksPerMs = _clock.Frequency / 1000.0;
        long lastId = 0;

        async Task EmitAsync(IReadOnlyList<GroupedAction> actions)
        {
            foreach (var a in actions)
            {
                contexts.Remove(a.OriginEventId, out var ctx);
                if (a.Kind == ActionKind.Drag && a.EndPoint is { } end && a.Point is { } start)
                {
                    if (ctx is not null && !ctx.Excluded) ctx.DropInspection = SafeInspect(end);
                    RaiseClick(new LiveClick(LiveClickKind.DragEnd, end, start));
                }
                await writer.WriteAsync(new StepDraft(a.Kind, a.Timestamp, a, ctx, null)).ConfigureAwait(false);
            }
        }

        try
        {
            if (typing is not null && SafeForeground() is { } first && MayKeepText(first)) typing.Calm(first);
            while (true)
            {
                long? deadline = grouper.NextDeadline;
                bool more;
                if (deadline is null)
                {
                    more = await reader.WaitToReadAsync().ConfigureAwait(false);
                }
                else
                {
                    long remaining = deadline.Value - _clock.Timestamp;
                    if (remaining <= 0)
                    {
                        await EmitAsync(grouper.FlushDue(_clock.Timestamp)).ConfigureAwait(false);
                        continue;
                    }
                    using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Ceiling(remaining / ticksPerMs)));
                    try
                    {
                        more = await reader.WaitToReadAsync(cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        continue; // deadline reached; handled at the top of the loop
                    }
                }
                if (!more) break;

                while (reader.TryRead(out var e))
                {
                    // Event ids are consecutive per run, including events the hook had to drop. A gap means input
                    // was lost (for example a Ctrl release): resynchronise key and button state from the real keyboard.
                    if (e.Id != lastId + 1)
                        await EmitAsync(grouper.Resync(SafeHeldModifiers())).ConfigureAwait(false);
                    lastId = e.Id;

                    await EmitAsync(grouper.FlushDue(e.Timestamp)).ConfigureAwait(false);
                    var target = ResolveTarget(e);
                    bool excluded = target?.IsRecorderOwned == true || !InScope(e, target, monitors);
                    var sequences = e.Kind == RawInputKind.KeyDown && !excluded && target is not null ? _naming.SequencesIn(ProgramOf(target)) : null;
                    // Keys that move and delete in a text that is being typed are part of the typing.
                    bool inText = typing is not null && !excluded && typing.Takes(grouper.KeysOf(e), target, IsTerminal(target));
                    var result = grouper.Process(e, excluded || inText, sequences);
                    ActionContext? begun = null;
                    if (result.Disposition == InputDisposition.StartsAction)
                        contexts[e.Id] = begun = BeginAction(e, target);
                    var typed = NoteTyping(typing, e, target, begun, result.Typed || inText, inText ? null : e.VirtualKey == KeyNames.VK_BACK ? -1 : 1);

                    // Live click feedback is raised only after the screenshot for the action was taken.
                    if (e.Kind == RawInputKind.MouseDown)
                    {
                        if (result.Disposition == InputDisposition.StartsAction)
                        {
                            RaiseClick(new LiveClick(e.Button switch
                            {
                                MouseButton.Right => LiveClickKind.Right,
                                MouseButton.Middle => LiveClickKind.Middle,
                                _ => LiveClickKind.Left,
                            }, e.Point));
                        }
                        else if (result.Disposition == InputDisposition.ContinuesAction
                                 && result.Emitted.Any(a => a.Kind == ActionKind.DoubleClick))
                        {
                            RaiseClick(new LiveClick(LiveClickKind.Double, e.Point));
                        }
                    }
                    if (typed is null) { await EmitAsync(result.Emitted).ConfigureAwait(false); continue; }
                    // What was done before the text was typed comes first, and what ended the typing after it.
                    long id = e.Id;
                    await EmitAsync(result.Emitted.Where(a => a.OriginEventId != id).ToList()).ConfigureAwait(false);
                    await writer.WriteAsync(typed).ConfigureAwait(false);
                    await EmitAsync(result.Emitted.Where(a => a.OriginEventId == id).ToList()).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            // Observation can no longer continue. Pending steps are still flushed below.
            ObservationFailed?.Invoke(this, ex);
        }
        finally
        {
            _nextInput.TrySetResult();
            try
            {
                await EmitAsync(grouper.FlushAll()).ConfigureAwait(false);
                if (typing is not null && TypedStep(typing, _clock.Timestamp, null) is { } typed) await writer.WriteAsync(typed).ConfigureAwait(false);
            }
            catch (Exception ex) { PipelineFaulted?.Invoke(this, ex); }
            foreach (var c in contexts.Values) c.Dispose();
        }
    }

    /// <summary>Scope and ignore list: input outside them is treated like input in ClickTrail's own windows.</summary>
    private bool InScope(in RawInputEvent e, WindowTarget? target, IReadOnlyList<PixelRect> monitors)
    {
        var options = _settings.Current.Recording ?? RecordingOptions.Defaults;
        if (!RecordingScope.Filters(options)) return true;
        if (e.Kind is not (RawInputKind.MouseDown or RawInputKind.MouseWheel or RawInputKind.KeyDown)) return true;
        string? process = target is null ? null : ProgramOf(target);
        bool isMouse = e.Kind is RawInputKind.MouseDown or RawInputKind.MouseWheel;
        return RecordingScope.Accepts(options, process, isMouse ? e.Point : null, target?.Bounds, monitors);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string?> _programs = new();

    /// <summary>The program a window belongs to; asked once for each process.</summary>
    private string? ProgramOf(WindowTarget target)
    {
        if (_programs.TryGetValue(target.ProcessId, out var process)) return process;
        try { process = _windows.Describe(target).ProcessName; }
        catch { process = null; }
        if (_programs.Count > 512) _programs.Clear();
        return _programs[target.ProcessId] = process;
    }

    private RecordingOptions Recording => _settings.Current.Recording ?? RecordingOptions.Defaults;

    private WindowTarget? SafeForeground()
    {
        try { return _windows.ForegroundTarget(); }
        catch { return null; }
    }

    // ------------------------------------------------------------------ typed and shown text

    public bool MayKeepTexts { get; set; } = true;

    /// <summary>Text is never taken out of ClickTrail's own windows, nor out of programs that are ignored or blacked out.</summary>
    private bool MayKeepText(WindowTarget target)
    {
        if (target.IsRecorderOwned) return false;
        var program = ProgramOf(target);
        return !ProgramNames.Contains(Recording.MaskedApps, program) && !ProgramNames.Contains(Recording.IgnoredApps, program);
    }

    /// <summary>What kind of text a window shows; null when that is not known.</summary>
    private KeptTextKind? KindOf(WindowTarget? target) =>
        target is null ? null : target.IsConsole ? KeptTextKind.Terminal : TextPrograms.KindOf(ProgramOf(target), Recording.ShownTextApps);

    private bool IsTerminal(WindowTarget? target) => KindOf(target) == KeptTextKind.Terminal;

    /// <summary>Follows typing with every key and click. When something else begins, what was typed until then is given as a step.</summary>
    /// <param name="begun">The action that this input began.</param>
    /// <param name="types">The key belongs to a text.</param>
    /// <param name="letters">How many letters the text has more after it; null when that cannot be said.</param>
    private StepDraft? NoteTyping(TypingNotes? typing, in RawInputEvent e, WindowTarget? target, ActionContext? begun, bool types, int? letters)
    {
        if (begun is not null || types || e.Kind == RawInputKind.MouseDown) Interlocked.Exchange(ref _nextInput, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        if (begun is not null) KeepShown(begun, afterwards: e is { Kind: RawInputKind.KeyDown, VirtualKey: KeyNames.VK_RETURN } && IsTerminal(target));
        if (typing is null) return null;
        bool may = target is not null && MayKeepText(target);
        types &= may;
        StepDraft? typed = null;
        if (begun is not null || e.Kind == RawInputKind.MouseDown || types && !typing.IsIn(target!)) typed = TypedStep(typing, e.Timestamp, begun);
        if (types) typing.Key(e.Timestamp, target!, letters);
        else if (begun is not null && may) typing.Calm(target!);
        return typed;
    }

    /// <summary>What was typed, as a step of its own; null when nothing was being typed.</summary>
    /// <param name="next">What was done after it. Its picture was taken before that changed anything, so it shows the finished text.</param>
    private StepDraft? TypedStep(TypingNotes typing, long at, ActionContext? next)
    {
        if (typing.End(at) is not var (target, start, field)) return null;
        var ctx = new ActionContext { Target = target };
        try { ctx.Window = next?.Window is { } same && next.Target?.Handle == target.Handle ? same : _windows.Describe(target); }
        catch { ctx.Window = null; }
        var middle = target.Bounds is { IsEmpty: false } b ? new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2) : default;
        if (next?.Frame is not { } frame || !frame.Bounds.Contains(middle)) TakePicture(ctx, middle, target);
        else if (Interlocked.Increment(ref _framesInFlight) > ResourcePolicy.MaxFramesInFlight(SampleResources(), MaxFramesInFlight))
        {
            Interlocked.Decrement(ref _framesInFlight);
            ctx.CaptureDropped = true;
        }
        else
        {
            var copy = frame.Crop(new PixelRect(0, 0, frame.Width, frame.Height));
            copy.OnDispose(() => Interlocked.Decrement(ref _framesInFlight));
            (ctx.Frame, ctx.Notes, ctx.Masked) = (copy, next.Notes, next.Masked);
        }
        return new StepDraft(ActionKind.TypeText, start, new GroupedAction(ActionKind.TypeText, 0, start), ctx, null, field);
    }

    /// <summary>Begins to read what a terminal or code editor shows, when that is wanted.</summary>
    /// <param name="afterwards">What the window shows a moment later is wanted: the answer to a command.</param>
    private void KeepShown(ActionContext ctx, bool afterwards)
    {
        if (_texts is null || !MayKeepTexts || ctx.Target is not { } target || !Recording.KeepShownText || !MayKeepText(target)) return;
        if (KindOf(target) is not { } kind) return;
        var program = ProgramOf(target);
        // The program's own text would show what is black on the picture, so there the picture is read.
        bool text = !_hiding.NamesFieldsIn(program);
        ctx.ShownKind = kind;
        ctx.ReadsPicture = kind == KeptTextKind.Terminal || ProgramNames.Contains(Recording.ShownTextApps, program);
        if (text || ctx.ReadsPicture) ctx.Shown = ShownAsync(target.Handle, text, afterwards ? _nextInput.Task : null);
    }

    private async Task<ShownScreen?> ShownAsync(long window, bool text, Task? next)
    {
        try
        {
            string? before = null;
            for (int i = 0; next is not null && i < 5; i++)
            {
                // Until it stands still, or until something else is done.
                if (await Task.WhenAny(next, Task.Delay(300)).ConfigureAwait(false) == next) break;
                var shown = await _texts!.ReadShownAsync(window, text).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                if (shown?.Text is null || i > 0 && shown.Text == before) return shown;
                before = shown.Text;
            }
            return await _texts!.ReadShownAsync(window, text).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    private static string Joined(string? note, string more) => note is null ? more : note + "; " + more;

    /// <summary>Puts what the terminal or code editor showed under the step, unless the step before shows the same.</summary>
    private async Task AddShownAsync(RecordedStep step, ActionContext? ctx)
    {
        if (ctx?.Shown is not { } reading) return;
        ShownScreen? shown;
        try { shown = await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
        catch (TimeoutException) { shown = null; }
        string? text = shown?.Text, how = "text read from the window";
        if (string.IsNullOrWhiteSpace(text) && ctx.ReadsPicture)
        {
            text = await TextOnPictureAsync(step, shown?.Place ?? ctx.Target?.Bounds).ConfigureAwait(false);
            how = "text read from the picture, so it can have mistakes";
        }
        if (KeptText.Of(ctx.ShownKind, text, ctx.ShownKind == KeptTextKind.Code ? TextPrograms.LanguageOf(step.WindowTitle) : null) is not { } kept) return;
        var program = ProgramNames.Normalize(step.ProcessName);
        if (_lastShown.GetValueOrDefault(program) == kept.Text) return;
        _lastShown[program] = kept.Text;
        step.Kept = kept;
        step.InspectionNote = Joined(step.InspectionNote, how);
    }

    /// <summary>The words on a part of the step's saved picture, in their rows and columns. What is black on it is not among them.</summary>
    private async Task<string?> TextOnPictureAsync(RecordedStep step, PixelRect? place)
    {
        if (_ocr is not { IsAvailable: true } || place is not { } on || step.ScreenshotBounds is not { Width: > 0, Height: > 0 } b || !step.HasScreenshot) return null;
        if (_store.ResolveScreenshot(Session?.Id ?? Guid.Empty, step.ScreenshotFile) is not { } path || ImageSize(path) is not var (width, height)) return null;
        var area = RecordingScope.OnPicture(on.Intersect(b), b, width, height);
        if (area.IsEmpty) return null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return TextGrid.Of(await _ocr.RecognizeAsync(path, area, cts.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }

    /// <summary>
    /// A screenshot taken apart from a click, cut to what is being recorded (the area, the program, the screen). When
    /// none of that is on it, it is not kept: the step says why instead.
    /// </summary>
    private (CapturedFrame? Frame, string? Failure) KeepInScope(CapturedFrame frame)
    {
        var options = _settings.Current.Recording ?? RecordingOptions.Defaults;
        if (options.Scope == RecordScope.Everything) return (frame, null);
        PixelRect? area;
        try
        {
            IReadOnlyList<PixelRect> monitors;
            try { monitors = _capture.GetMonitorBounds(); } catch { monitors = Array.Empty<PixelRect>(); }
            area = RecordingScope.AllowedArea(options, frame.Bounds, options.Scope == RecordScope.OneApp ? _windows.VisibleWindows() : Array.Empty<VisibleWindow>(), monitors);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { area = null; }
        var kept = area is { } a ? RecordingScope.Crop(frame, a) : null;
        if (kept is null)
        {
            frame.Dispose();
            return (null, "the screenshot showed nothing of what is being recorded, so it was not kept");
        }
        if (!ReferenceEquals(kept, frame)) frame.Dispose();
        return (kept, null);
    }

    /// <summary>Blacks out the windows of programs chosen in Settings; never fails the step.</summary>
    private int MaskWindows(CapturedFrame frame, ScreenNotes notes)
    {
        try { return _hiding.HidePrograms(frame, notes); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return 0; }
    }

    private IReadOnlyCollection<int> SafeHeldModifiers()
    {
        try { return _windows.GetHeldModifierKeys(); }
        catch { return Array.Empty<int>(); }
    }

    private Task<UiElementInfo> SafeInspect(PixelPoint point)
    {
        try { return _inspector.InspectAtAsync(point); }
        catch (Exception ex) { return Task.FromResult(UiElementInfo.Unavailable("the element could not be inspected (" + ex.GetType().Name + ")")); }
    }

    private WindowTarget? ResolveTarget(in RawInputEvent e)
    {
        try
        {
            return e.Kind switch
            {
                RawInputKind.MouseDown or RawInputKind.MouseWheel => _windows.TargetAt(e.Point),
                RawInputKind.KeyDown or RawInputKind.KeyUp => _windows.ForegroundTarget(),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private ActionContext BeginAction(in RawInputEvent e, WindowTarget? target)
    {
        var ctx = new ActionContext { Target = target };
        bool isMouse = e.Kind is RawInputKind.MouseDown or RawInputKind.MouseWheel or RawInputKind.MouseUp;
        PixelPoint capturePoint = isMouse
            ? e.Point
            : target?.Bounds is { IsEmpty: false } b ? new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2) : default;

        // 1. Screenshot first: closest to the moment of the action.
        TakePicture(ctx, capturePoint, target);

        // 2. UI Automation runs on its own worker; the committer awaits it with a timeout.
        if (e.Kind == RawInputKind.MouseDown && !ctx.Excluded)
            ctx.Inspection = SafeInspect(e.Point);

        // 3. Window and process description (bounded by timeouts inside the service).
        if (target is not null)
        {
            try { ctx.Window = _windows.Describe(target); }
            catch { ctx.Window = null; }
        }
        return ctx;
    }

    /// <summary>
    /// Takes the picture of a step. Under memory or disk pressure the step is still recorded (it is tiny) and the
    /// screenshot — the large, optional part — is skipped or limited.
    /// </summary>
    private void TakePicture(ActionContext ctx, PixelPoint capturePoint, WindowTarget? target)
    {
        var level = SampleResources();
        if (!_settings.Current.EnableScreenCapture)
        {
            ctx.CaptureDisabled = true;
        }
        else if (ResourcePolicy.PausedReason(level) is { } paused)
        {
            ctx.CaptureFailure = paused;
        }
        else if (Interlocked.Increment(ref _framesInFlight) > ResourcePolicy.MaxFramesInFlight(level, MaxFramesInFlight))
        {
            Interlocked.Decrement(ref _framesInFlight);
            ctx.CaptureDropped = true;
        }
        else
        {
            CaptureResult r;
            var notes = _hiding.Begin();
            try { r = _capture.CaptureMonitorAt(capturePoint); }
            catch (OutOfMemoryException) { r = CaptureResult.Failed("the computer ran out of memory for the screenshot"); }
            catch (Exception ex) { r = CaptureResult.Failed("unexpected capture error (" + ex.GetType().Name + ")"); }
            CapturedFrame? frame = r.Frame;
            // What must not be seen on it is looked for at once, before the click changes the screen.
            if (frame is not null) _hiding.Taken(notes, frame.Bounds, target?.Handle ?? 0);
            // One app or one area: keep only that part (smaller files, nothing else on show).
            if (frame is not null && RecordingScope.CropFor(_settings.Current.Recording ?? RecordingOptions.Defaults, target?.Bounds) is { } keep)
            {
                // Nothing of the recorded area on this screen: no screenshot, rather than everything else on it.
                CapturedFrame? cropped;
                try { cropped = RecordingScope.Crop(frame, keep); }
                catch (ArgumentException) { cropped = null; }
                if (!ReferenceEquals(cropped, frame)) { frame.Dispose(); frame = cropped; }
                if (frame is null) r = CaptureResult.Failed("the screenshot showed nothing of what is being recorded, so it was not kept");
            }
            if (frame is not null)
            {
                frame.OnDispose(() => Interlocked.Decrement(ref _framesInFlight));
                ctx.Masked = MaskWindows(frame, notes);
                ctx.Notes = notes;
                ctx.Frame = frame;
            }
            else
            {
                Interlocked.Decrement(ref _framesInFlight);
                ctx.CaptureFailure = r.FailureReason ?? "unknown capture error";
            }
        }
    }

    // ------------------------------------------------------------------ committer

    private async Task CommitLoopAsync(RecordingSession session, ChannelReader<StepDraft> reader)
    {
        await foreach (var draft in reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                TypedField? typed = null;
                if (draft.Typed is { } reading)
                {
                    try { typed = await reading.WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false); }
                    catch (TimeoutException) { typed = new TypedField(null, null, null, null, null, TypingNotes.UnreadNote); }
                    if (typed is null) continue; // the keys changed no text
                }
                var step = await CommitAsync(session, draft, typed).ConfigureAwait(false);
                StepRecorded?.Invoke(this, step);
            }
            catch (Exception ex)
            {
                PipelineFaulted?.Invoke(this, ex);
            }
            finally
            {
                draft.Dispose();
            }
        }
    }

    private async Task<UiElementInfo> AwaitInspection(Task<UiElementInfo> inspection)
    {
        var completed = await Task.WhenAny(inspection, Task.Delay(InspectionTimeout)).ConfigureAwait(false);
        return completed == inspection && inspection.IsCompletedSuccessfully
            ? inspection.Result
            : UiElementInfo.Unavailable("UI Automation did not respond in time");
    }

    private async Task<RecordedStep> CommitAsync(RecordingSession session, StepDraft d, TypedField? typed = null)
    {
        var ctx = d.Context;
        var elapsed = TimeSpan.FromSeconds(Math.Max(0, d.Timestamp - _startTimestamp) / (double)_clock.Frequency);
        var step = new RecordedStep
        {
            Number = ++_nextNumber,
            Action = d.Kind,
            Language = session.Language,
            Elapsed = elapsed,
            Timestamp = session.StartedAt + elapsed,
            WindowTitle = UntrustedText.SingleLine(ctx?.Window?.WindowTitle),
            ProcessName = UntrustedText.SingleLine(ctx?.Window?.ProcessName, 100),
            ApplicationName = UntrustedText.SingleLine(ctx?.Window?.ApplicationName, 100),
            ProcessId = ctx?.Target?.ProcessId,
            ProgramVersion = _settings.Current.Recording?.ProgramVersions == true ? UntrustedText.SingleLine(ctx?.Window?.ProgramVersion, 60) : null,
        };
        if (d.Action is { } a)
        {
            step.Pointer = a.Point;
            step.KeyChord = a.PrintedKeys ?? a.KeyChord;
            step.UsKeys = a.PrintedKeys is null ? null : a.KeyChord;
            if (a.Kind == ActionKind.KeyPress && _settings.Current.Recording?.NameShortcuts != false) step.Command = _naming.CommandOf(step.ProcessName, step.KeyChord, step.UsKeys);
            step.RepeatCount = a.RepeatCount;
            step.ScrolledDown = a.WheelDown;
            if (a.Kind == ActionKind.Drag)
            {
                step.DragEndPoint = a.EndPoint;
                step.DragPath = a.Path is { Count: >= 2 } path ? path.ToList() : null;
            }
        }
        if (d.Comment is { } c)
        {
            var text = UntrustedText.Multiline(c.Text);
            step.Comment = text.Length == 0 ? null : text;
            step.CommentRegion = c.Region is { IsEmpty: false } ? c.Region : null;
        }

        TableNaming? table = null; // a table whose cells are found on the screenshot
        UiElementInfo? clicked = null;
        if (typed is not null)
        {
            // A field whose name says that it holds a secret is blacked out like a password field.
            clicked = new UiElementInfo(typed.Name, typed.ControlType, typed.Place, typed.Note, typed.Note is TargetNamePolicy.PasswordNote or TypingNotes.SecretNote, Id: typed.Id);
            step.TargetName = UntrustedText.SingleLine(_naming.ControlOf(step.ProcessName, typed.Name, typed.Id) ?? _hiding.Told(clicked, step.ProcessName).Name, 100);
            step.TargetControlType = UntrustedText.SingleLine(typed.ControlType, 40);
            step.TargetBounds = typed.Place;
            if (_naming.NotesIds(step.ProcessName)) step.TargetId = UntrustedText.SingleLine(typed.Id, 200);
            step.InspectionNote = typed.Note;
            step.Kept = KeptText.Of(KeptTextKind.Typed, typed.Text,
                TextPrograms.KindOf(step.ProcessName, Recording.ShownTextApps) == KeptTextKind.Code ? TextPrograms.LanguageOf(step.WindowTitle) : null);
        }
        if (ctx?.Inspection is { } inspection)
        {
            var info = clicked = await AwaitInspection(inspection).ConfigureAwait(false);
            (info, table) = Named(_hiding.Told(info, step.ProcessName), step.ProcessName);
            step.TargetName = UntrustedText.SingleLine(info.Name, 100);
            step.TargetControlType = UntrustedText.SingleLine(info.ControlType, 40);
            step.TargetBounds = info.Bounds;
            step.TargetPath = UntrustedText.SingleLine(info.Path, 200);
            if (_naming.NotesIds(step.ProcessName))
                step.TargetId = UntrustedText.SingleLine(string.IsNullOrWhiteSpace(info.Id) ? info.Kind : string.IsNullOrWhiteSpace(info.Kind) ? info.Id : info.Id.Trim() + " (" + info.Kind.Trim() + ")", 200);
            step.PageAddress = UntrustedText.SingleLine(info.Address, 2048);
            step.Transaction = UntrustedText.SingleLine(info.Transaction, 100);
            step.TargetState = UntrustedText.SingleLine(info.State, 30);
            step.InspectionNote = info.Note;
        }
        if (ctx?.DropInspection is { } drop)
        {
            var (info, _) = Named(_hiding.Told(await AwaitInspection(drop).ConfigureAwait(false), step.ProcessName), step.ProcessName);
            step.DropTargetName = UntrustedText.SingleLine(info.Name, 100);
        }
        // Password fields (their dots still give away the length) and the fields from the user's list, wherever they are on it.
        if (ctx is { Frame: { } shown })
        {
            if (ctx.Masked > 0) step.NoteHidden(new[] { ScreenHiding.ProgramKind });
            var hidden = await _hiding.HideFieldsAsync(shown, ctx.Notes, clicked, step.ProcessName).ConfigureAwait(false);
            ctx.Masked += hidden.Places;
            step.NoteHidden(hidden.Kinds);
            if (hidden.Note is not null) step.InspectionNote = (step.InspectionNote is null ? "" : step.InspectionNote + "; ") + hidden.Note;
        }
        step.Description = d.Comment?.Description is { Length: > 0 } custom ? UntrustedText.SingleLine(custom, 200) ?? StepText.Describe(step) : StepText.Describe(step);
        if (d.Comment?.Description is { Length: > 0 }) step.DescriptionEdited = true; // used as the heading
        step.RedactedAreas = ctx?.Masked ?? 0;

        // Screenshot.
        if (ctx?.Frame is { } frame)
        {
            try
            {
                PixelRect? highlight = d.Kind switch
                {
                    ActionKind.Comment => step.CommentRegion?.Intersect(frame.Bounds),
                    ActionKind.KeyPress => null,
                    _ => FrameAnnotator.ChooseHighlight(frame.Bounds, step.Pointer, step.TargetBounds),
                };
                if (highlight is { IsEmpty: false } h) FrameAnnotator.DrawRectangle(frame, h);
                AnnotateClick(step, frame);
                string? relative = null;
                try
                {
                    using (var stream = _store.CreateScreenshot(session.Id, step.Number, out relative))
                    {
                        _encoder.EncodePng(frame, stream);
                        // On the disk before the step is in the log: after a power cut no step has an empty picture.
                        (stream as FileStream)?.Flush(flushToDisk: true);
                    }
                    step.ScreenshotFile = relative;
                    step.ScreenshotBounds = frame.Bounds;
                    step.ScreenshotStatus = ScreenshotStatus.Captured;
                }
                catch (Exception ex)
                {
                    step.ScreenshotStatus = ScreenshotStatus.Failed;
                    step.ScreenshotNote = DescribeIoFailure(ex);
                    if (relative is not null)
                    {
                        try { _store.DeleteScreenshot(session.Id, relative); } catch { /* best effort */ }
                    }
                }
            }
            finally
            {
                frame.Dispose();
                ctx.Frame = null;
            }
        }
        else if (ctx?.CaptureDropped == true)
        {
            step.ScreenshotStatus = ScreenshotStatus.Dropped;
        }
        else if (ctx?.CaptureFailure is { } failure)
        {
            step.ScreenshotStatus = ScreenshotStatus.Failed;
            step.ScreenshotNote = failure;
        }
        else
        {
            step.ScreenshotStatus = ScreenshotStatus.Disabled;
        }

        await NameFromScreenAsync(step, table).ConfigureAwait(false);
        await AddShownAsync(step, ctx).ConfigureAwait(false);

        IReadOnlyList<string> released;
        List<RecordedStep> expiredSteps;
        lock (_sessionLock)
        {
            if (step.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped) session.FailedCaptures++;
            session.Steps.Add(step);
            var before = session.Steps.Where(s => s.HasScreenshot).ToList();
            released = ScreenshotRetention.Apply(session.Steps, _settings.Current.RecentScreenCaptureCount);
            expiredSteps = before.Where(s => s.ScreenshotStatus == ScreenshotStatus.Expired).ToList();
        }
        try
        {
            _store.AppendStep(session.Id, step);
            foreach (var s in expiredSteps) _store.AppendExpired(session.Id, s.Number);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PipelineFaulted?.Invoke(this, ex);
        }
        foreach (var file in released)
        {
            try { _store.DeleteScreenshot(session.Id, file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* stays on disk until the session is closed */ }
        }
        return step;
    }

    /// <summary>
    /// What was found out about an element, with the user's own name for it. A cell is named by its place when that is
    /// asked for; the second value is set when the element is a table that has to be read from the screenshot.
    /// </summary>
    private (UiElementInfo Info, TableNaming? Read) Named(UiElementInfo info, string? program)
    {
        if (_naming.TablesIn(program) is { } tables && !info.IsPassword)
        {
            if (info.Cell is { } cell) return (info with { Name = cell.In(LanguageWords.Of(Session?.Language)), ControlType = "cell", Note = null }, null);
            if (info.Bounds is not null && tables.Covers(info.Id, info.Kind, info.Name)) return (info with { Name = null }, tables);
        }
        if (_naming.ControlOf(program, info.Name, info.Id) is not { } own) return (info, null);
        // The last part of a way through menus is the control itself.
        string? path = info is { Path: { } way, Name: { } old } && way.EndsWith(" › " + old, StringComparison.Ordinal) ? way[..^old.Length] + own : info.Path;
        return (info with { Name = own, Path = path, Note = info.IsPassword ? info.Note : null }, null);
    }

    /// <summary>
    /// A click on something with no accessible name (remote desktops, terminal screens, drawn interfaces): read the
    /// words under the pointer from the saved screenshot on this computer and use them, marked as read from the screen.
    /// In a table whose cells are named by their place, the place is found instead, and what stands in the cell is not kept.
    /// </summary>
    private async Task NameFromScreenAsync(RecordedStep step, TableNaming? table)
    {
        if (step.TargetName is not null || step.Action is not (ActionKind.LeftClick or ActionKind.RightClick or ActionKind.DoubleClick or ActionKind.MiddleClick)) return;
        if (table is { Measured: true } && step is { Pointer: { } at, TargetBounds: { } around })
        {
            Place(TableReader.CellAt(around, at, table, Array.Empty<Privacy.OcrLine>()), null);
            return;
        }
        if (_ocr is not { IsAvailable: true } || (_settings.Current.Recording?.ReadNamesFromScreen) == false) return;
        if (!step.HasScreenshot || _store.ResolveScreenshot(Session?.Id ?? Guid.Empty, step.ScreenshotFile) is not { } path) return;
        if (step.Pointer is not { } p || step.ScreenshotBounds is not { Width: > 0 } b) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            // Screenshot pixels: the frame may be scaled relative to the screen.
            var size = ImageSize(path);
            double sx = size is { } z ? z.Width / (double)b.Width : 1, sy = size is { } y ? y.Height / (double)b.Height : 1;
            var click = new PixelPoint((int)((p.X - b.X) * sx), (int)((p.Y - b.Y) * sy));
            if (table is not null)
            {
                if (step.TargetBounds is not { } t) return;
                var whole = new PixelRect((int)((t.X - b.X) * sx), (int)((t.Y - b.Y) * sy), (int)(t.Width * sx), (int)(t.Height * sy)).Intersect(new PixelRect(0, 0, (int)(b.Width * sx), (int)(b.Height * sy)));
                var read = await _ocr.RecognizeAsync(path, TableReader.AreaFor(whole, click), cts.Token).ConfigureAwait(false);
                Place(TableReader.CellAt(whole, click, table, read, sx), "row and column read from the screen");
                return;
            }
            // Only a strip around the pointer is read, wide enough for a whole label: the rest of the screen is not
            // needed, and reading all of it for every click was slow.
            var near = new PixelRect(click.X - NameStripWidth / 2, click.Y - NameStripHeight / 2, NameStripWidth, NameStripHeight);
            var lines = await _ocr.RecognizeAsync(path, near, cts.Token).ConfigureAwait(false);
            if (ScreenText.NameAt(lines, click) is not { } name) return;
            step.TargetName = name;
            step.InspectionNote = (step.InspectionNote is null ? "" : step.InspectionNote + "; ") + "name read from the screen";
            if (!step.DescriptionEdited) step.Description = StepText.Describe(step);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            // Reading the screen is a bonus; the step is recorded without a name.
        }

        void Place(TableCell? cell, string? how)
        {
            if (cell is null) how = "the table's rows and columns could not be found";
            else (step.TargetName, step.TargetControlType) = (cell.In(LanguageWords.Of(step.Language)), "cell");
            if (how is not null) step.InspectionNote = (step.InspectionNote is null ? "" : step.InspectionNote + "; ") + how;
            if (!step.DescriptionEdited) step.Description = StepText.Describe(step);
        }
    }

    /// <summary>The area read for a click's name, in screenshot pixels, centred on the pointer.</summary>
    internal const int NameStripWidth = 900, NameStripHeight = 140;

    private static (int Width, int Height)? ImageSize(string png)
    {
        try
        {
            using var fs = File.OpenRead(png);
            Span<byte> head = stackalloc byte[24];
            if (fs.Read(head) != 24) return null;
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[16..20]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[20..24]));
        }
        catch (IOException) { return null; }
    }

    /// <summary>Draws the static click marker (and drag arrow) when screenshot annotations are on.</summary>
    private void AnnotateClick(RecordedStep step, CapturedFrame frame)
    {
        if (_annotations is null) return;
        var plan = ClickAnnotationPlanner.Plan(step.Action, step.Pointer, step.DragEndPoint, frame.Bounds, frame.Scale,
            _settings.Current.Clicks);
        if (plan is null) return;
        try
        {
            _annotations.Render(frame, plan);
        }
        catch (Exception ex)
        {
            step.InspectionNote = (step.InspectionNote is null ? "" : step.InspectionNote + "; ")
                                  + "the click marker could not be drawn (" + ex.GetType().Name + ")";
        }
    }

    private void SaveSnapshot(RecordingSession session)
    {
        try
        {
            lock (_sessionLock) _store.Save(session);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PipelineFaulted?.Invoke(this, ex);
        }
    }

    /// <summary>"Windows 10.0.26300" — the platform and version only, without vendor or build-lab text.</summary>
    internal static string DescribeOperatingSystem()
    {
        var v = Environment.OSVersion.Version;
        return OperatingSystem.IsWindows() ? $"Windows {v.Major}.{v.Minor}.{v.Build}" : $"{Environment.OSVersion.Platform} {v}";
    }

    internal static string DescribeIoFailure(Exception ex) => ex switch
    {
        IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 => "the disk is full",
        OutOfMemoryException => "the computer ran out of memory while saving the screenshot",
        UnauthorizedAccessException => "access to the session folder was denied",
        IOException => "the screenshot file could not be written",
        _ => "the screenshot could not be encoded (" + ex.GetType().Name + ")",
    };

    // ------------------------------------------------------------------ drafts

    private sealed class ActionContext : IDisposable
    {
        public WindowTarget? Target;
        public WindowContext? Window;
        public CapturedFrame? Frame;
        public string? CaptureFailure;
        public bool CaptureDisabled;
        public bool CaptureDropped;
        /// <summary>Windows and fields blacked out in the screenshot.</summary>
        public int Masked;
        public ScreenNotes? Notes;
        public Task<UiElementInfo>? Inspection;
        public Task<UiElementInfo>? DropInspection;
        /// <summary>What a terminal or code editor shows; null when that is not kept.</summary>
        public Task<ShownScreen?>? Shown;
        public KeptTextKind ShownKind;
        /// <summary>When the program does not tell its text, the words on the picture are read.</summary>
        public bool ReadsPicture;
        public bool Excluded => Target?.IsRecorderOwned == true;

        public void Dispose()
        {
            Frame?.Dispose();
            Frame = null;
        }
    }

    /// <param name="Typed">What came of typing, for a step of that kind.</param>
    private sealed record StepDraft(ActionKind Kind, long Timestamp, GroupedAction? Action, ActionContext? Context, CommentInput? Comment, Task<TypedField?>? Typed = null) : IDisposable
    {
        public void Dispose() => Context?.Dispose();
    }
}
