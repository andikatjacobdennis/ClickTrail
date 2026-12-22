using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;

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
/// <item>each finished piece is added to a video that can be watched while the rest is still being made.</item>
/// </list>
/// The sound is coded once, on its own, before the frames.
/// </summary>
internal sealed class VideoPieces
{
    /// <summary>How long a piece is: long enough that starting the encoder for each costs little, short enough that a change redraws little.</summary>
    public const double PieceSeconds = 6;

    /// <summary>At most this many pieces are coded at once: one starts while the one before finishes.</summary>
    private const int Coding = 2;

    private readonly FrameWorkers _drawers;
    private readonly int _fps, _frames;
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
    public VideoPieces(FrameWorkers drawers, int fps, int frames, string? cacheFolder, string? render, IProgress<int>? progress, EncodingLayer? coding = null)
    {
        (_drawers, _fps, _frames, _render, _progress, _coding) = (drawers, fps, frames, render, progress, coding);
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

    /// <summary>The frames of each piece: [start, end). A short last stretch joins the piece before it.</summary>
    public static List<(int Start, int End)> Ranges(int frames, int fps)
    {
        int per = Math.Max(1, (int)Math.Round(PieceSeconds * fps));
        var ranges = new List<(int, int)>();
        for (int start = 0; start < frames; start += per) ranges.Add((start, Math.Min(frames, start + per)));
        if (ranges.Count > 1 && ranges[^1].Item2 - ranges[^1].Item1 < per / 3)
        {
            ranges[^2] = (ranges[^2].Item1, ranges[^1].Item2);
            ranges.RemoveAt(ranges.Count - 1);
        }
        return ranges;
    }

    /// <summary>
    /// Writes the video to <paramref name="destination"/>: the pieces joined, with <paramref name="sound"/> (16-bit,
    /// channels interleaved) beside them. While it is being made, <paramref name="watch"/> (when given) holds every
    /// piece finished so far, with its sound.
    /// </summary>
    public async Task WriteAsync(Stream destination, short[]? sound, int channels, string? watch, CancellationToken ct)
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
            string? soundFile = null;
            if (sound is not null)
            {
                soundFile = Path.Combine(work, "sound.m4a");
                using (var fs = new FileStream(soundFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await VideoWriter.EncodeSoundAsync(fs, sound, channels, ct).ConfigureAwait(false);
            }
            var ranges = Ranges(_frames, _fps);
            var pieces = new string?[ranges.Count];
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

            for (int c = 0; c < ranges.Count; c++)
            {
                ct.ThrowIfCancellationRequested();
                if (coding.FirstOrDefault(t => t.IsFaulted || t.IsCanceled) is { } failed) await failed.ConfigureAwait(false);
                var (start, end) = ranges[c];
                string? key = null, found = null;
                byte[]?[]? ids = null;
                // A piece is described only when it can be coded straight away, so at most two pieces' drawings are kept.
                await gate.WaitAsync(stop.Token).ConfigureAwait(false);
                // Carrying on: this piece of this very render was made before.
                if (made.TryGetValue(c, out var noted) && _cache!.Find(noted) is { } again && Usable(again, end - start))
                    (key, found) = (noted, again);
                else if (_cache is not null || Repeats)
                {
                    ids = await Task.WhenAll(Enumerable.Range(start, end - start).Select(_drawers.DescribeAsync)).ConfigureAwait(false);
                    if (_cache is not null) key = PieceKey(ids);
                    if (key is not null && _cache?.Find(key) is { } same && Usable(same, end - start)) found = same;
                    if (found is not null) _drawers.Forget(start, end);
                }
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
            ReusedSeconds = reusedFrames / (double)_fps;
            if (reusedFrames > 0)
                _steps?.Note(string.Create(CultureInfo.InvariantCulture,
                    $"{Clock(ReusedSeconds)} of {Clock(_frames / (double)_fps)} was already made and was used again."));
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
    private async Task<string> CodeAsync(int start, int end, byte[]?[]? ids, string work, int number, CancellationToken ct)
    {
        int counted = 0;
        void Upto(int frames)
        {
            if (frames <= counted) return;
            Count(frames - counted);
            counted = frames;
        }
        var path = _cache?.NewPiecePath() ?? Path.Combine(work, "piece-" + number.ToString("D5", CultureInfo.InvariantCulture) + ".mp4");
        if (ids is not null && Repeats && Different(ids) is var (frames, times) && frames.Length < ids.Length)
        {
            // The drawings kept for the repeats are not needed.
            for (int i = 0; i < frames.Length; i++)
                if (times[i] > 1) _drawers.Forget(start + frames[i] + 1, start + frames[i] + times[i]);
            var different = Path.Combine(work, "different-" + number.ToString("D5", CultureInfo.InvariantCulture) + ".mp4");
            try
            {
                await CodeFramesAsync(different, frames.Length, i => start + frames[i], n => Upto(n < frames.Length ? frames[n] : end - start), ct).ConfigureAwait(false);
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
            await CodeFramesAsync(path, end - start, i => start + i, Upto, ct).ConfigureAwait(false);
            if (!Usable(path, end - start))
                throw new ExportException(ExportError.WriteFailed, $"Piece {number + 1} of the video came out incomplete.");
            return path;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>Codes <paramref name="count"/> frames into a file: the i-th is frame <paramref name="which"/>(i) of the video.</summary>
    private async Task CodeFramesAsync(string path, int count, Func<int, int> which, Action<int> coded, CancellationToken ct)
    {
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
                    new Progress(coded), ct, ahead: _drawers.Ahead, taken: () => { Interlocked.Decrement(ref _waiting); _room.Release(); }, coding: _coding).ConfigureAwait(false);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>True when the file is a whole piece of <paramref name="frames"/> frames starting with a whole picture.</summary>
    private bool Usable(string path, int frames)
    {
        try
        {
            var video = Mp4Pieces.Read(path).SingleOrDefault(t => t.Handler == "vide");
            if (video is not null && video.Count == frames && video.IsSync(0)) return true;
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

    /// <summary>How the pieces are coded, in their key (nothing for the usual H.264 at a set bit rate, so those keys stay as they were).</summary>
    private string Coded => _coding is null || _coding.Codec == VideoCodec.H264 && _coding.Quality is null ? ""
        : string.Create(CultureInfo.InvariantCulture, $"|{_coding.Codec}|{_coding.Quality}");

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
        var json = composition.ToJson();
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
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(audio.Samples.AsSpan()));
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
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
