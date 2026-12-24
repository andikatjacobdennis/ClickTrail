using System.Runtime.InteropServices;
using System.Text;
using ClickTrail.Core.Studio;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>The system's plain sound functions: they work with every sound device and need nothing installed.</summary>
internal static partial class WaveNative
{
    public const int Mapper = -1, EventCallback = 0x50000, Done = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct Format
    {
        public short Tag, Channels;
        public int Rate, BytesPerSecond;
        public short Align, Bits, Extra;
        public static Format Pcm(int rate, int channels) => new() { Tag = 1, Channels = (short)channels, Rate = rate, Bits = 16, Align = (short)(2 * channels), BytesPerSecond = rate * 2 * channels };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Header
    {
        public IntPtr Data;
        public int Length, Recorded;
        public IntPtr User;
        public int Flags, Loops;
        public IntPtr Next, Reserved;
    }

    /// <summary>A place in the sound, asked in samples.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Time { public int Type, Value, More; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct InputFacts
    {
        public short Maker, Product;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public int Formats;
        public short Channels, Reserved;
    }

    [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr device);
    [DllImport("winmm.dll")] public static extern int waveOutGetPosition(IntPtr device, ref Time time, int size);
    [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern int waveInGetDevCapsW(IntPtr id, ref InputFacts facts, int size);
    [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr device);
    [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr device);
    [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr device);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetErrorTextW(int error, StringBuilder text, int size);

    public static readonly int HeaderSize = Marshal.SizeOf<Header>();

    public static string Told(int error)
    {
        var text = new StringBuilder(256);
        return waveInGetErrorTextW(error, text, text.Capacity) == 0 ? text.ToString().Trim() : "error " + error;
    }

    /// <summary>Blocks of memory that the device reads or fills.</summary>
    public sealed class Blocks : IDisposable
    {
        private readonly IntPtr _headers, _data;
        public readonly int Count, Samples;

        public Blocks(int count, int samples)
        {
            (Count, Samples) = (count, samples);
            _headers = Marshal.AllocHGlobal(HeaderSize * count);
            _data = Marshal.AllocHGlobal(samples * 2 * count);
            for (int k = 0; k < count; k++) Marshal.StructureToPtr(new Header { Data = _data + k * samples * 2, Length = samples * 2 }, this[k], false);
        }

        public IntPtr this[int k] => _headers + k * HeaderSize;
        public Header Read(int k) => Marshal.PtrToStructure<Header>(this[k]);
        public IntPtr Data(int k) => _data + k * Samples * 2;
        public void Dispose() { Marshal.FreeHGlobal(_headers); Marshal.FreeHGlobal(_data); }
    }
}

/// <summary>Plays the editor's sound with the system's sound functions. Without a sound device it stays silent and stops nothing.</summary>
public sealed class WavePlayer : ISoundPlayer
{
    private sealed class Run { public volatile bool Over; public Thread? Thread; public double From, Speed; public long Heard; public int Rate; public bool Playing; }

    private PlayableSound? _sound;
    private Run? _run;

    public void Load(PlayableSound? sound)
    {
        // A sound device that hangs may still read the sound before: that one is then left to go with the program.
        if (End()) _sound?.Dispose();
        _sound = sound;
    }

    public double? At => _run is { Playing: true } r ? r.From + Interlocked.Read(ref r.Heard) / (double)r.Rate * r.Speed : null;

    public void Play(double from, double speed)
    {
        Stop();
        if (_sound is not { } sound || sound.Samples.Length == 0 || speed is <= 0 or > 2) return;
        var run = new Run { From = Math.Max(0, from), Speed = speed, Rate = sound.Rate };
        run.Thread = new Thread(() => Work(run, sound)) { IsBackground = true, Name = "ClickTrail editor sound", Priority = ThreadPriority.AboveNormal };
        _run = run;
        run.Thread.Start();
    }

    public void Stop() => End();

    /// <summary>Stops it; false when the sound device does not let go.</summary>
    private bool End()
    {
        if (_run is not { } run) return true;
        run.Over = true;
        _run = null;
        return run.Thread?.Join(1000) != false;
    }

    /// <summary>The next block at a speed: between two samples, a mix of both. False when the sound has ended.</summary>
    internal static bool Fill(short[] block, PlayableSound sound, double from, double speed, long start)
    {
        var samples = sound.Samples.Span;
        int channels = sound.Channels, frames = block.Length / channels, all = samples.Length / channels;
        bool any = false;
        for (int k = 0; k < frames; k++)
        {
            double at = from * sound.Rate + (start + k) * speed;
            int a = (int)Math.Floor(at);
            float share = (float)(at - a);
            for (int c = 0; c < channels; c++)
            {
                if (a < 0 || a >= all) { block[k * channels + c] = 0; continue; }
                any = true;
                int one = samples[a * channels + c], two = a + 1 < all ? samples[(a + 1) * channels + c] : one;
                block[k * channels + c] = (short)(one + (two - one) * share);
            }
        }
        return any;
    }

    private static void Work(Run run, PlayableSound sound)
    {
        using var ready = new AutoResetEvent(false);
        var format = WaveNative.Format.Pcm(sound.Rate, sound.Channels);
        if (WaveNative.waveOutOpen(out var device, WaveNative.Mapper, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, WaveNative.EventCallback) != 0) return;
        // Four short blocks: quick to start and stop, and enough for a busy computer.
        int frames = sound.Rate / 25;
        using var blocks = new WaveNative.Blocks(4, frames * sound.Channels);
        var block = new short[frames * sound.Channels];
        try
        {
            long written = 0;
            bool more = true;
            void Next(int k)
            {
                more = Fill(block, sound, run.From, run.Speed, written);
                if (!more) return;
                written += frames;
                Marshal.Copy(block, 0, blocks.Data(k), block.Length);
                WaveNative.waveOutWrite(device, blocks[k], WaveNative.HeaderSize);
            }
            for (int k = 0; k < blocks.Count; k++) { WaveNative.waveOutPrepareHeader(device, blocks[k], WaveNative.HeaderSize); if (more) Next(k); }
            run.Playing = true;
            int turn = 0;
            while (!run.Over)
            {
                ready.WaitOne(15);
                var time = new WaveNative.Time { Type = 2 };
                if (WaveNative.waveOutGetPosition(device, ref time, Marshal.SizeOf<WaveNative.Time>()) == 0 && time.Type == 2) Interlocked.Exchange(ref run.Heard, (uint)time.Value);
                while (more && !run.Over && (blocks.Read(turn).Flags & WaveNative.Done) != 0) { Next(turn); turn = (turn + 1) % blocks.Count; }
                if (!more && run.Heard >= written) break;
            }
            run.Playing = false;
        }
        finally
        {
            WaveNative.waveOutReset(device);
            for (int k = 0; k < blocks.Count; k++) WaveNative.waveOutUnprepareHeader(device, blocks[k], WaveNative.HeaderSize);
            WaveNative.waveOutClose(device);
        }
    }

    public void Dispose() => Load(null);
}

/// <summary>Listens to a microphone with the system's sound functions: one channel, 48 000 samples a second.</summary>
public sealed class WaveInput : IVoiceInput
{
    private Thread? _thread;
    private volatile bool _over;

    public int Rate => 48_000;

    public IReadOnlyList<string> Microphones => Enumerable.Range(0, WaveNative.waveInGetNumDevs()).Select(k =>
    {
        var facts = new WaveNative.InputFacts();
        return WaveNative.waveInGetDevCapsW((IntPtr)k, ref facts, Marshal.SizeOf<WaveNative.InputFacts>()) == 0 ? facts.Name : T($"Microphone {(k + 1)}");
    }).ToList();

    public void Start(string? microphone, Action<short[]> heard)
    {
        Stop();
        if (WaveNative.waveInGetNumDevs() == 0) throw new IOException(T("This computer has no microphone, or it is turned off in the system's sound settings."));
        int id = microphone is null ? WaveNative.Mapper : Microphones.ToList().IndexOf(microphone);
        var opened = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _over = false;
        _thread = new Thread(() => Work(id, heard, opened)) { IsBackground = true, Name = "ClickTrail microphone", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        int error = opened.Task.GetAwaiter().GetResult();
        if (error == 0) return;
        _thread.Join();
        _thread = null;
        throw new IOException(T($"The microphone could not be opened ({WaveNative.Told(error).TrimEnd('.')}). See whether another program uses it, and whether apps may use it in the system's privacy settings."));
    }

    private void Work(int id, Action<short[]> heard, TaskCompletionSource<int> opened)
    {
        using var ready = new AutoResetEvent(false);
        var format = WaveNative.Format.Pcm(Rate, 1);
        int error = WaveNative.waveInOpen(out var device, id, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, WaveNative.EventCallback);
        if (error != 0) { opened.SetResult(error); return; }
        using var blocks = new WaveNative.Blocks(8, Rate / 20);
        for (int k = 0; k < blocks.Count; k++)
        {
            WaveNative.waveInPrepareHeader(device, blocks[k], WaveNative.HeaderSize);
            WaveNative.waveInAddBuffer(device, blocks[k], WaveNative.HeaderSize);
        }
        error = WaveNative.waveInStart(device);
        opened.SetResult(error);
        int turn = 0;
        void Take()
        {
            for (int n = 0; n < blocks.Count && blocks.Read(turn) is var h && (h.Flags & WaveNative.Done) != 0; n++, turn = (turn + 1) % blocks.Count)
            {
                if (h.Recorded > 1)
                {
                    var block = new short[h.Recorded / 2];
                    Marshal.Copy(h.Data, block, 0, block.Length);
                    heard(block);
                }
                if (!_over) WaveNative.waveInAddBuffer(device, blocks[turn], WaveNative.HeaderSize);
            }
        }
        while (error == 0 && !_over) { ready.WaitOne(100); Take(); }
        // What was heard last is in a block that is not full: ending the recording gives it back.
        WaveNative.waveInReset(device);
        if (error == 0) Take();
        for (int k = 0; k < blocks.Count; k++) WaveNative.waveInUnprepareHeader(device, blocks[k], WaveNative.HeaderSize);
        WaveNative.waveInClose(device);
    }

    public void Stop()
    {
        if (_thread is not { } thread) return;
        _over = true;
        thread.Join(2000);
        _thread = null;
    }
}
