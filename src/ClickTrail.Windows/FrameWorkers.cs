namespace ClickTrail.Windows;

/// <summary>
/// Several frame drawers, each on its own thread, sharing out a video's frames in runs: drawer k draws runs k, k + n,
/// k + 2n and so on. Every frame is drawn from the same instructions as with one drawer, so the pixels are the same;
/// inside a run, a frame that repeats the one before is still copied rather than drawn.
/// </summary>
internal sealed class FrameWorkers : IDisposable
{
    /// <summary>Frames in a run: long enough that still scenes are mostly copied, short enough to keep memory low.</summary>
    public const int Run = 15;

    private readonly CompositionRenderer[] _drawers;

    public FrameWorkers(int count, Func<CompositionRenderer> make) =>
        _drawers = Enumerable.Range(0, Math.Max(1, count)).Select(_ => make()).ToArray();

    /// <summary>
    /// One drawer for every two threads the computer runs (the encoder and picture scaling use the rest), at most six.
    /// </summary>
    public static int ForThisComputer => Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

    /// <summary>
    /// Frames' worth of memory a drawer uses: the run it has finished and is waiting to hand over, its own pictures
    /// (the frame it draws into, the backdrops, the scene before, the screenshot at several sizes), and the pictures of
    /// drawings it keeps between describing a frame and painting it (two frames' worth at most).
    /// </summary>
    private const int FramesPerDrawer = Run + 14;

    /// <summary>
    /// How many drawers fit both the computer's threads and its memory for frames of this size: about a quarter of
    /// the memory free for the program (at most 4 GB) goes to frames. Large frames (4K, 8K) get fewer drawers rather
    /// than running out of memory; at least one always draws.
    /// </summary>
    public static int For(int width, int height, int? wanted = null, long? memory = null)
    {
        long frame = (long)width * height * 4;
        long budget = Math.Min(4L << 30, (memory ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes) / 4);
        int fit = (int)Math.Clamp(budget / Math.Max(1, frame * FramesPerDrawer), 1, 64);
        return Math.Min(wanted ?? ForThisComputer, fit);
    }

    public int Count => _drawers.Length;
    public int Width => _drawers[0].Width;
    public int Height => _drawers[0].Height;

    /// <summary>How many frames the encoder should ask for ahead, so every drawer has a run to work on.</summary>
    public int Ahead => _drawers.Length == 1 ? 3 : _drawers.Length * Run;

    /// <summary>Frames must be asked for in order, as the encoder does: each drawer then gets its frames in order.</summary>
    public Task<byte[]> RenderAsync(int frame) => _drawers[frame / Run % _drawers.Length].RenderAsync(frame);

    /// <summary>The frame's fingerprint (see <see cref="CompositionRenderer.DescribeAsync"/>), worked out by the drawer that will paint it.</summary>
    public Task<byte[]?> DescribeAsync(int frame) => _drawers[frame / Run % _drawers.Length].DescribeAsync(frame);

    /// <summary>Drawings kept for frames <paramref name="from"/> to <paramref name="to"/> are let go: those frames are not needed.</summary>
    public void Forget(int from, int to)
    {
        foreach (var d in _drawers) d.Forget(from, to);
    }

    public int Reused => _drawers.Sum(d => d.Reused);

    /// <summary>Adds the time each scene took to draw, and its frames, over every drawer.</summary>
    public void AddSceneTimes((double Seconds, int Frames)[] scenes)
    {
        foreach (var d in _drawers)
            for (int i = 0; i < scenes.Length; i++)
                scenes[i] = (scenes[i].Seconds + d.SceneTicks[i] / (double)System.Diagnostics.Stopwatch.Frequency, scenes[i].Frames + d.SceneFrames[i]);
    }

    /// <summary>Every drawer stops taking frames: those waiting are given up at once (a stopped render ends quickly).</summary>
    public void BeginStop()
    {
        foreach (var d in _drawers) d.BeginStop();
    }

    public void Dispose()
    {
        // All are told to stop first, so they wind down together rather than one after another.
        foreach (var d in _drawers) d.BeginStop();
        foreach (var d in _drawers) d.Dispose();
    }
}
