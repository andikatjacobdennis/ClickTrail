using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Makes a composed video in pieces of a few seconds, each coded on its own and joined at the end without coding the
/// picture again:
/// <list type="bullet">
/// <item>a piece whose frames are drawn exactly as a piece already made (same drawing, same pictures, same look) is
/// used again instead of being drawn, so after a small change only the changed pieces are drawn;</item>
/// <item>a frame that repeats the one before is neither drawn nor coded: the coder is given the frames that differ, and
/// the repeats are put in afterwards as frames that say "the same as before" (see <see cref="StillFrames"/>);</item>
/// <item>finished pieces are kept as they are made, so a render stopped by a crash or a restart carries on from where
/// it stopped when it is started again;</item>
/// <item>each finished piece is added to a video that can be watched while the rest is still being made;</item>
/// <item>when the picture may take only so much room and takes more, the pieces are coded once more, each at the best
/// quality that lets them all fit (see <see cref="SizeFit"/>).</item>
/// </list>
/// The sound was coded before, in a file of its own (see <see cref="SoundsKept"/>).
/// </summary>
internal sealed class VideoPieces
{
    /// <summary>How long a piece is: long enough that starting the encoder for each costs little, short enough that a change redraws little.</summary>
    public const double PieceSeconds = 12;

    /// <summary>The shortest stretch between two cuts that is worth a piece of its own.</summary>
    public const double LeastSeconds = 1;

    /// <summary>At most this many pieces are coded at once: one starts while the one before finishes.</summary>
    private const int Coding = 2;

    private readonly FrameWorkers _drawers;
    private readonly int _fps, _frames;
    private readonly IReadOnlyList<int>? _cuts;
    private readonly EncodingLayer? _coding;
    private readonly RenderCache? _cache;
    private readonly string? _render;
    private readonly IRenderProgress? _steps;
    private readonly IProgress<int>? _progress;
    private int _done;

    /// <summary>
    /// Room for frames drawn and waiting for an encoder: the same as one encoder alone asks for, shared by the pieces
    /// being coded at once, so memory stays as planned for the drawers.
    /// </summary>
    private readonly SemaphoreSlim _room;
    private int _waiting, _mostWaiting;

    /// <summary>The most frames that were drawn, or being drawn, and waiting for an encoder at one time.</summary>
    internal int MostWaiting => Volatile.Read(ref _mostWaiting);

    /// <param name="cacheFolder">Where pieces are kept between renders; null to keep nothing.</param>
    /// <param name="render">The fingerprint of everything this render is made from (see <see cref="RenderFingerprint"/>), for carrying on.</param>
    /// <param name="coding">How the pieces are coded (H.264 at a set bit rate when null).</param>
    /// <param name="cuts">The frames where one scene ends and another begins (see <see cref="CompositionTimeline.PieceCuts"/>).</param>
    public VideoPieces(FrameWorkers drawers, int fps, int frames, string? cacheFolder, string? render, IProgress<int>? progress, EncodingLayer? coding = null,
        IReadOnlyList<int>? cuts = null)
    {
        (_drawers, _fps, _frames, _render, _progress, _coding, _cuts) = (drawers, fps, frames, render, progress, coding, cuts);
        _steps = progress as IRenderProgress;
        _room = new SemaphoreSlim(drawers.Ahead + 1);
        if (cacheFolder is not null)
        {
            try
            {
                _cache = new RenderCache(cacheFolder);
                _cache.Tidy();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _cache = null; }
        }
    }

    /// <summary>Seconds of the video that were already made and were used again.</summary>
    public double ReusedSeconds { get; private set; }

    /// <summary>How many pieces the video was made in.</summary>
    public int Pieces { get; private set; }

    /// <summary>Says when the disk is almost full, asked before each piece: the render then stops, and its finished pieces are kept to carry on from.</summary>
    public Func<string?>? LowRoom { get; init; }

    /// <summary>The most bytes the picture may take; null for as many as its quality needs.</summary>
    public long? Room { get; init; }

    /// <summary>The qualities the pieces were given so that they fit into <see cref="Room"/>, and whether they do; null when they fitted as they were.</summary>
    public (int Usual, int Least, int Most, bool Fits)? Fitted { get; private set; }

    /// <summary>
    /// The frames of each piece: [start, end). A piece ends at each of <paramref name="cuts"/> (see
    /// <see cref="CompositionTimeline.PieceCuts"/>), so that a scene has pieces of its own: they can be used again in
    /// another video, or after the scenes before it became longer. Between two cuts a piece ends every few seconds. A
    /// stretch too short for a piece of its own belongs to the piece after it, and at the end to the one before.
    /// </summary>
    public static List<(int Start, int End)> Ranges(int frames, int fps, IReadOnlyList<int>? cuts = null)
    {
        int per = Math.Max(1, (int)Math.Round(PieceSeconds * fps)), least = Math.Max(1, (int)Math.Round(LeastSeconds * fps));
        var ranges = new List<(int Start, int End)>();
        int from = 0;
        void Upto(int end)
        {
            for (; end - from >= per + per / 3; from += per) ranges.Add((from, from + per));
            if (end > from) ranges.Add((from, end));
            from = end;
        }
        foreach (int cut in cuts ?? Array.Empty<int>())
            if (cut - from >= least && frames - cut >= least) Upto(cut);
        Upto(frames);
        return ranges;
    }

    /// <summary>
    /// Writes the video to <paramref name="destination"/>: the pieces joined, with the sound of
    /// <paramref name="soundFile"/> (an .m4a; null for none) beside them. While it is being made,
    /// <paramref name="watch"/> (when given) holds every piece finished so far, with its sound.
    /// </summary>
    public async Task WriteAsync(Stream destination, string? soundFile, string? watch, CancellationToken ct)
    {
        var work = Directory.CreateTempSubdirectory("ClickTrail-pieces-").FullName;
        Mp4Pieces.Growing? growing = null;
        // Pieces still being coded when something goes wrong are stopped, and waited for, before the drawers go.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Stopped by the caller, the frames queued to be described or drawn are given up rather than worked through
        // first. (Not on this render's own stop at its end: the drawers may make the video again.)
        using var giveUp = ct.Register(_drawers.BeginStop);
        var coding = new List<Task>();
        try
        {
            var ranges = Ranges(_frames, _fps, _cuts);
            bool graphics = Graphics;
            Pieces = ranges.Count;
            var pieces = new string?[ranges.Count];
            // For a picture that must fit: what each piece is known by, and its frames' fingerprints, for making it once more.
            var keys = new string?[ranges.Count];
            var described = new byte[]?[]?[ranges.Count];
            var made = _render is not null && _cache is not null ? _cache.Record(_render) : new Dictionary<int, string>();
            using var gate = new SemaphoreSlim(Coding);
            var appendLock = new object();
            int appended = 0, reusedFrames = 0;
            bool watching = watch is not null;

            // Finished pieces go into the video being watched in order, as soon as every piece before them is in.
            void AddFinished()
            {
                lock (appendLock)
                {
                    while (watching && appended < ranges.Count && Volatile.Read(ref pieces[appended]) is { } piece)
                    {
                        try
                        {
                            if (growing is null)
                            {
                                growing = new Mp4Pieces.Growing(watch!, piece, soundFile);
                                _steps?.Note("Watch the video so far while the rest is made: " + watch);
                            }
                            growing.Add(piece, last: appended == ranges.Count - 1);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Mp4MismatchException)
                        {
                            // Only a convenience: the video itself carries on.
                            watching = false;
                        }
                        appended++;
                    }
                }
            }

            async Task Ready()
            {
                ct.ThrowIfCancellationRequested();
                if (coding.FirstOrDefault(t => t.IsFaulted || t.IsCanceled) is { } failed) await failed.ConfigureAwait(false);
                if (LowRoom?.Invoke() is { } low)
                {
                    // The pieces being coded are finished first: they are small, and kept for the next time.
                    try { await Task.WhenAll(coding).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { }
                    throw new ExportException(ExportError.DiskFull, low + (_cache is null ? "" : T(" The parts already made are kept: free some space and start it again to carry on from there.")));
                }
            }

            for (int c = 0; c < ranges.Count; c++)
            {
                await Ready().ConfigureAwait(false);
                var (start, end) = ranges[c];
                string? key = null, found = null;
                byte[]?[]? ids = null;
                // A piece is described only when it can be coded straight away, so at most two pieces' drawings are kept.
                await gate.WaitAsync(stop.Token).ConfigureAwait(false);
                // Carrying on: this piece of this very render was made before.
                if (made.TryGetValue(c, out var noted) && _cache!.Find(noted) is { } again && Usable(again, end - start, kept: true))
                    (key, found) = (noted, again);
                else if (_cache is not null || Repeats)
                {
                    ids = await Task.WhenAll(Enumerable.Range(start, end - start).Select(_drawers.DescribeAsync)).ConfigureAwait(false);
                    if (_cache is not null) key = PieceKey(ids);
                    if (key is not null && _cache?.Find(key) is { } same && Usable(same, end - start, kept: true)) found = same;
                    if (found is not null) _drawers.Forget(start, end);
                }
                keys[c] = key;
                if (Room is not null) described[c] = ids;
                if (found is not null)
                {
                    gate.Release();
                    pieces[c] = found;
                    reusedFrames += end - start;
                    Count(end - start);
                    if (_render is not null) _cache!.Note(_render, c, key!);
                    AddFinished();
                    continue;
                }
                int number = c;
                string? pieceKey = key;
                coding.Add(Task.Run(async () =>
                {
                    try
                    {
                        var piece = await CodeAsync(start, end, ids, work, number, stop.Token).ConfigureAwait(false);
                        if (pieceKey is not null && _cache is not null)
                        {
                            piece = _cache.Keep(pieceKey, piece);
                            if (_render is not null) _cache.Note(_render, number, pieceKey);
                        }
                        Volatile.Write(ref pieces[number], piece);
                    }
                    finally
                    {
                        gate.Release();
                    }
                    AddFinished();
                }, CancellationToken.None));
            }
            await Task.WhenAll(coding).ConfigureAwait(false);
            AddFinished();
            if (graphics && !Graphics) _steps?.Note("The graphics card's video encoder could not be started, so the system's own was used: the file is a little larger.");
            ReusedSeconds = reusedFrames / (double)_fps;
            if (reusedFrames > 0)
                _steps?.Note(string.Create(CultureInfo.InvariantCulture,
                    $"{Clock(ReusedSeconds)} of {Clock(_frames / (double)_fps)} was already made and was used again."));
            if (Room is { } room) await FitAsync(room, ranges, pieces, keys, described, work, coding, Ready, stop.Token).ConfigureAwait(false);
            growing?.Dispose();
            growing = null;
            try
            {
                Mp4Pieces.Join(destination, pieces.Select(p => p!).ToList(), soundFile);
            }
            catch (Mp4MismatchException)
            {
                // The encoder codes pictures differently from when some kept pieces were made (a system update, say):
                // those pieces cannot be used, so none of this render's kept pieces are; the caller makes it again whole.
                foreach (var p in pieces) if (p is not null && _cache is not null && !p.StartsWith(work, StringComparison.OrdinalIgnoreCase)) _cache.Drop(p);
                throw;
            }
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(coding).ConfigureAwait(false); }
            catch (Exception) when (coding.Count > 0) { } // the first failure is already on its way out
            growing?.Dispose();
            if (watch is not null) TryDelete(watch);
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Makes the pieces smaller when their pictures take more than <paramref name="room"/> together: a few are tried at
    /// lower qualities (read back from what is there, which is quick), then each is drawn and coded once more at the quality
    /// <see cref="SizeFit"/> gives it. What is made is kept as in the first round, and what a trial came to is noted, so a
    /// render that was stopped carries on, and the same video is not made twice.
    /// </summary>
    private async Task FitAsync(long room, List<(int Start, int End)> ranges, string?[] pieces, string?[] keys, byte[]?[]?[] described, string work,
        List<Task> coding, Func<Task> ready, CancellationToken ct)
    {
        int usual = _coding?.Quality ?? VideoWriter.DefaultQuality;
        int Frames(int piece) => ranges[piece].End - ranges[piece].Start;
        var first = pieces.Select((p, i) => (Bytes: Mp4Pieces.PictureBytes(p!), Frames: Frames(i))).ToList();
        if (first.Sum(p => p.Bytes) <= room) return;
        var fit = new SizeFit(first, usual, room);
        var made = new System.Collections.Concurrent.ConcurrentDictionary<(int Piece, int Quality), string>();
        for (int i = 0; i < pieces.Length; i++) made[(i, usual)] = pieces[i]!;

        // The frames' fingerprints, for leaving out the repeats.
        async Task<byte[]?[]?> Ids(int piece) => !Repeats ? described[piece]
            : described[piece] ??= await Task.WhenAll(Enumerable.Range(ranges[piece].Start, Frames(piece)).Select(_drawers.DescribeAsync)).ConfigureAwait(false);

        // What a piece would take at a quality. What was noted before counts first, so the same video is always made the same way.
        async Task<(long Bytes, bool Joins)> Try(int piece, int quality)
        {
            string? key = keys[piece] is { } own ? KeyAt(own, quality) : null;
            if (key is not null && _cache?.Tried(key) is { } noted)
            {
                Count(Frames(piece));
                return noted;
            }
            var ids = await Ids(piece).ConfigureAwait(false);
            int[]? which = ids is not null && Repeats ? Different(ids).Frames : null;
            _drawers.Forget(ranges[piece].Start, ranges[piece].End);
            int counted = 0;
            void Upto(int coded)
            {
                int now = which is null ? coded : coded < which.Length ? which[coded] : Frames(piece);
                if (now <= counted) return;
                Count(now - counted);
                counted = now;
            }
            if (await VideoWriter.TryQualityAsync(pieces[piece]!, Frames(piece), which, _fps, CodingAt(quality), work, Upto, ct).ConfigureAwait(false) is { } tried)
            {
                if (key is not null) _cache?.NoteTrial(key, tried.Bytes, tried.Joins);
                return tried;
            }
            // It cannot be read back here: made as it would be used.
            long bytes = await At(piece, quality).ConfigureAwait(false);
            return (bytes, Mp4Pieces.CodedAlike(made[(piece, quality)], pieces[piece]!));
        }

        // A piece at a quality: made before, kept from an earlier render, or coded now. Gives the bytes of its picture.
        async Task<long> At(int piece, int quality)
        {
            if (made.TryGetValue((piece, quality), out var file)) Count(Frames(piece));
            else
            {
                var (start, end) = ranges[piece];
                string? key = keys[piece] is { } own ? KeyAt(own, quality) : null;
                if (key is not null && _cache?.Find(key) is { } kept && Usable(kept, end - start, kept: true))
                {
                    file = kept;
                    Count(end - start);
                }
                else
                {
                    file = await CodeAsync(start, end, await Ids(piece).ConfigureAwait(false), work, piece, ct, quality).ConfigureAwait(false);
                    if (key is not null && _cache is not null) file = _cache.Keep(key, file);
                }
                made[(piece, quality)] = file;
            }
            return Mp4Pieces.PictureBytes(file);
        }
        Task<T> Start<T>(Func<int, int, Task<T>> make, int piece, int quality)
        {
            var task = Task.Run(() => make(piece, quality), CancellationToken.None);
            coding.Add(task);
            return task;
        }
        void Begin(string step, int frames)
        {
            lock (_counting) _done = 0;
            _steps?.Begin(step, "frames", frames);
        }
        async Task<T[]> Each<T>(string step, Func<int, int, Task<T>> make, IReadOnlyList<(int Piece, int Quality)> wanted)
        {
            Begin(step, wanted.Sum(w => Frames(w.Piece)));
            var running = new List<Task<T>>();
            foreach (var (piece, quality) in wanted)
            {
                if (running.Count >= Coding) await running[^Coding].ConfigureAwait(false);
                await ready().ConfigureAwait(false);
                running.Add(Start(make, piece, quality));
            }
            return await Task.WhenAll(running).ConfigureAwait(false);
        }

        while (fit.Next() is { } quality)
        {
            var tried = await Each(RenderProgressText.Trying, Try, fit.Samples.Select(s => (s, quality)).ToList()).ConfigureAwait(false);
            // Some coders write into a piece what quality it has: such pieces are joined only when it is the same for all.
            if (tried.Any(t => !t.Joins)) fit.Same = true;
            fit.Tried(quality, tried.Select(t => t.Bytes).ToList());
        }
        Begin(RenderProgressText.Fitting, _frames);
        var tasks = new Task<long>[pieces.Length];
        for (int c = 0; c < pieces.Length; c++)
        {
            // What all pieces but the one before took is known, always the same ones: the same video comes out the same.
            if (c >= Coding) fit.Done(c - Coding, await tasks[c - Coding].ConfigureAwait(false));
            await ready().ConfigureAwait(false);
            tasks[c] = Start(At, c, fit.QualityOf(c));
        }
        for (int c = Math.Max(0, pieces.Length - Coding); c < pieces.Length; c++) fit.Done(c, await tasks[c].ConfigureAwait(false));
        while (fit.Again() is { Count: > 0 } again)
        {
            var sizes = await Each(RenderProgressText.Fitting, At, again).ConfigureAwait(false);
            for (int i = 0; i < sizes.Length; i++) fit.Done(again[i].Piece, sizes[i]);
        }
        for (int c = 0; c < pieces.Length; c++) pieces[c] = made[(c, fit[c])];
        Fitted = (usual, fit.Used.Least, fit.Used.Most, fit.Fits);
    }

    /// <summary>
    /// False once this computer's coder has been found to code in a way repeats cannot be put into (see
    /// <see cref="StillFrames"/>): every frame is then coded, for as long as the program runs.
    /// </summary>
    private static volatile bool _canRepeat = true;

    /// <summary>Tests: code every frame, repeats too.</summary>
    internal bool CodeEveryFrame { get; init; }

    /// <summary>Whether frames that repeat are put in rather than coded: H.264 only, not the HEVC large sizes need.</summary>
    private bool Repeats => _canRepeat && !CodeEveryFrame && _coding?.Codec != VideoCodec.Hevc && (long)_drawers.Width * _drawers.Height <= 4096L * 2304;

    /// <summary>
    /// The frames of a piece that differ from the one before (numbered from the piece's start), and how many times
    /// each is shown. A frame that is not known exactly counts as different.
    /// </summary>
    internal static (int[] Frames, int[] Times) Different(byte[]?[] ids)
    {
        var frames = new List<int>();
        var times = new List<int>();
        for (int i = 0; i < ids.Length; i++)
        {
            if (i > 0 && ids[i] is { } id && ids[i - 1] is { } before && id.AsSpan().SequenceEqual(before)) times[^1]++;
            else { frames.Add(i); times.Add(1); }
        }
        return (frames.ToArray(), times.ToArray());
    }

    /// <summary>
    /// Codes frames [start, end) as a piece of its own. With the frames' fingerprints (<paramref name="ids"/>), only
    /// those that differ from the one before are drawn and coded, and the repeats are put in.
    /// </summary>
    /// <param name="quality">The quality it is coded to, when that is not the video's.</param>
    private async Task<string> CodeAsync(int start, int end, byte[]?[]? ids, string work, int number, CancellationToken ct, int? quality = null)
    {
        string name = number.ToString("D5", CultureInfo.InvariantCulture) + (quality is { } q ? "-" + q.ToString(CultureInfo.InvariantCulture) : "") + ".mp4";
        int counted = 0;
        void Upto(int frames)
        {
            if (frames <= counted) return;
            Count(frames - counted);
            counted = frames;
        }
        var path = _cache?.NewPiecePath() ?? Path.Combine(work, "piece-" + name);
        if (ids is not null && Repeats && Different(ids) is var (frames, times) && frames.Length < ids.Length)
        {
            // The drawings kept for the repeats are not needed.
            for (int i = 0; i < frames.Length; i++)
                if (times[i] > 1) _drawers.Forget(start + frames[i] + 1, start + frames[i] + times[i]);
            var different = Path.Combine(work, "different-" + name);
            try
            {
                await CodeFramesAsync(different, frames.Length, i => start + frames[i], n => Upto(n < frames.Length ? frames[n] : end - start), quality, ct).ConfigureAwait(false);
                bool put;
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    put = StillFrames.Repeat(different, times, fs);
                if (put && Usable(path, end - start)) return path;
                // Coded in a way this cannot be done to: every frame is coded, here and from now on.
                _canRepeat = false;
                TryDelete(path);
            }
            catch
            {
                TryDelete(path);
                throw;
            }
            finally
            {
                TryDelete(different);
            }
        }
        try
        {
            await CodeFramesAsync(path, end - start, i => start + i, Upto, quality, ct).ConfigureAwait(false);
            if (!Usable(path, end - start))
                throw new ExportException(ExportError.WriteFailed, T($"Piece {number + 1} of the video came out incomplete."));
            return path;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>Codes <paramref name="count"/> frames into a file: the i-th is frame <paramref name="which"/>(i) of the video.</summary>
    private async Task CodeFramesAsync(string path, int count, Func<int, int> which, Action<int> coded, int? quality, CancellationToken ct)
    {
        var coding = quality is { } other ? CodingAt(other) : _coding;
        try
        {
            // Each frame waits for room before it is drawn, in the order the encoder asks for them: the frame an encoder
            // needs next never waits behind its later frames, so two encoders can never hold each other up.
            Task queue = Task.CompletedTask;
            Task<byte[]> Frame(int i)
            {
                var turn = Turn(queue);
                queue = turn;
                return Draw(turn, which(i));
            }
            async Task Turn(Task before)
            {
                try { await before.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                await _room.WaitAsync(ct).ConfigureAwait(false);
            }
            async Task<byte[]> Draw(Task turn, int frame)
            {
                await turn.ConfigureAwait(false);
                int now = Interlocked.Increment(ref _waiting), most;
                while ((most = Volatile.Read(ref _mostWaiting)) < now && Interlocked.CompareExchange(ref _mostWaiting, now, most) != most) { }
                return await _drawers.RenderAsync(frame).ConfigureAwait(false);
            }
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await VideoWriter.EncodeMp4Async(fs, _drawers.Width, _drawers.Height, _fps, count, Frame, null,
                    new Progress(coded), ct, ahead: _drawers.Ahead, taken: () => { Interlocked.Decrement(ref _waiting); _room.Release(); }, coding: coding).ConfigureAwait(false);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>How a piece is coded when it gets a quality of its own.</summary>
    private EncodingLayer CodingAt(int quality) => new() { Codec = _coding?.Codec ?? VideoCodec.H264, Quality = quality, Encoder = _coding?.Encoder ?? VideoEncoder.Auto };

    /// <summary>True when the file is a whole piece of <paramref name="frames"/> frames starting with a whole picture.</summary>
    /// <param name="kept">It was made some time ago: the computer may have lost its power before all of it was on the disk.</param>
    private bool Usable(string path, int frames, bool kept = false)
    {
        try
        {
            var video = Mp4Pieces.Read(path).SingleOrDefault(t => t.Handler == "vide");
            if (video is not null && video.Count == frames && video.IsSync(0) && (!kept || Mp4Pieces.HasItsEnd(path, video))) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        _cache?.Drop(path);
        return false;
    }

    /// <summary>
    /// A piece's key: its frames' fingerprints, its size and speed, and the builds of the code that draws and codes it
    /// (a new build of ClickTrail makes its pieces again). Null when a frame cannot be known exactly.
    /// </summary>
    private string? PieceKey(byte[]?[] frames)
    {
        if (frames.Any(f => f is null)) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"clicktrail piece 1|{Builds}|{_drawers.Width}x{_drawers.Height}@{_fps}|{frames.Length}{Coded}")));
        foreach (var f in frames) hash.AppendData(f!);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>The key of a piece coded to another quality than the video's, so that the video fits its size.</summary>
    private string KeyAt(string key, int quality) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"{key}|quality {quality}{(Graphics ? "" : "|software")}")))).ToLowerInvariant();

    /// <summary>How the pieces are coded, in their key: nothing for the usual H.264 at the usual quality.</summary>
    private string Coded => (_coding is null || _coding.Codec == VideoCodec.H264 && _coding.Quality is null ? ""
        : string.Create(CultureInfo.InvariantCulture, $"|{_coding.Codec}|{_coding.Quality}")) + (Graphics ? "" : "|software");

    /// <summary>Whether the graphics card's encoder is asked for: pieces made by the two encoders do not go into one video.</summary>
    private bool Graphics => VideoWriter.UseHardware && _coding?.Encoder != VideoEncoder.Software;

    /// <summary>The builds of the code that draws and codes the video.</summary>
    internal static string Builds { get; } = string.Join(",",
        new[] { typeof(VideoPieces).Assembly, typeof(VideoComposition).Assembly }.Select(a => a.ManifestModule.ModuleVersionId));

    /// <summary>Frames finished: reported one at a time, so the count only goes up, though pieces are coded at once.</summary>
    private void Count(int frames)
    {
        if (frames <= 0) return;
        lock (_counting)
        {
            _done += frames;
            _progress?.Report(_done);
        }
    }

    private readonly object _counting = new();

    /// <summary>"3:24", or "1:02:03" past an hour.</summary>
    private static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Progress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}

/// <summary>
/// The fingerprint of everything a render is made from: the composition, every file it names (by what is in it), the
/// screenshots, the narration, and the builds of the code. Two renders with the same fingerprint make the same video,
/// so the second carries on from the pieces the first finished.
/// </summary>
internal static class RenderFingerprint
{
    public static string Of(VideoComposition composition, IReadOnlyDictionary<int, string> screenshots, IReadOnlyDictionary<int, PcmAudio> narrations, int frames)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Text(string s) => hash.AppendData(Encoding.UTF8.GetBytes(s + "\n"));
        Text("clicktrail render 1|" + VideoPieces.Builds + "|" + frames.ToString(CultureInfo.InvariantCulture));
        var json = AsLargeAsItIs(composition).ToJson();
        Text(json);
        // Every file the composition names (pictures, recordings, look files, sounds), by what is in it.
        var files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Walk(doc.RootElement, files);
        }
        catch (System.Text.Json.JsonException) { }
        foreach (var f in files) Text(f + "=" + LookBook.FileId(f));
        foreach (var (step, path) in screenshots.OrderBy(s => s.Key)) Text("step " + step.ToString(CultureInfo.InvariantCulture) + "=" + LookBook.FileId(path));
        foreach (var (scene, audio) in narrations.OrderBy(n => n.Key))
        {
            Text("voice " + scene.ToString(CultureInfo.InvariantCulture) + " " + audio.SampleRate.ToString(CultureInfo.InvariantCulture));
            // The words on the screen go by when each thought begins.
            foreach (var thought in audio.Thoughts ?? Array.Empty<SpokenThought>()) Text(thought.Start.ToString("R", CultureInfo.InvariantCulture) + " " + thought.Text);
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(audio.Samples.AsSpan()));
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// The composition without the size its file may have: that changes nothing of what is made first, so a video that is
    /// already there at its usual quality is only made to fit.
    /// </summary>
    private static VideoComposition AsLargeAsItIs(VideoComposition composition)
    {
        if (composition.Encoding?.Megabytes is null) return composition;
        var copy = DeliveryPresets.Copy(composition);
        copy.Encoding!.Megabytes = null;
        if (copy.Encoding is { Codec: VideoCodec.H264, Quality: null, Encoder: VideoEncoder.Auto }) copy.Encoding = null;
        return copy;
    }

    private static void Walk(System.Text.Json.JsonElement e, SortedSet<string> files)
    {
        switch (e.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) Walk(p.Value, files);
                break;
            case System.Text.Json.JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) Walk(x, files);
                break;
            case System.Text.Json.JsonValueKind.String when e.GetString() is { Length: > 3 and < 1024 } s
                                                         && s.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(s) && File.Exists(s):
                files.Add(Path.GetFullPath(s));
                break;
        }
    }
}
