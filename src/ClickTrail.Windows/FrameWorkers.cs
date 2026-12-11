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

    public int Count => _drawers.Length;
    public int Width => _drawers[0].Width;
    public int Height => _drawers[0].Height;

    /// <summary>How many frames the encoder should ask for ahead, so every drawer has a run to work on.</summary>
    public int Ahead => _drawers.Length == 1 ? 3 : _drawers.Length * Run;

    /// <summary>Frames must be asked for in order, as the encoder does: each drawer then gets its frames in order.</summary>
    public Task<byte[]> RenderAsync(int frame) => _drawers[frame / Run % _drawers.Length].RenderAsync(frame);

    public int Reused => _drawers.Sum(d => d.Reused);

    public void Dispose()
    {
        foreach (var d in _drawers) d.Dispose();
    }
}
