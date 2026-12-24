using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace ClickTrail.Core.Video;

/// <summary>
/// A sound of the recording, written to a WAV file (16 bits) while it is heard and kept in step with the screen video. Nothing of
/// it stays in memory, and the file says how long it is every few seconds, so that after a crash all but the last moments can be
/// played.
/// </summary>
/// <remarks>
/// A sound device has a clock of its own, which runs a little faster or slower than the computer's: over an hour that is a second
/// or more. So each block comes with the moment it was heard. When the file has moved away from the video by a few
/// milliseconds, a block is made one or a few samples longer or shorter, which cannot be heard. When nothing came for
/// longer (a computer that plays nothing sends nothing; a device that had a problem), the gap is filled with silence.
/// </remarks>
public sealed class SoundTrackFile : IDisposable
{
    internal const int HeaderBytes = 44;
    /// <summary>A WAV file gives its length in 32 bits: about six hours of two channels, twelve of one.</summary>
    internal const long MostBytes = 4_200_000_000;
    /// <summary>In seconds: a gap that is filled or cut at once, the drift that is let be, and how long the drift is looked at before anything is done.</summary>
    private const double Gap = 0.08, Fine = 0.003, Calm = 1.0;

    private readonly FileStream _file;
    private readonly int _rate, _channels;
    private readonly long _most;
    private long _samples, _said;
    private double _late;
    private bool _fresh = true;
    private short[] _work = Array.Empty<short>();

    public SoundTrackFile(string path, int rate, int channels, long most = MostBytes)
    {
        if (rate is < 8000 or > 384_000 || channels is < 1 or > 2) throw new ArgumentException($"A sound of {channels} channels with {rate} samples a second cannot be recorded.");
        (_rate, _channels, _most) = (rate, channels, most);
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        _file.Write(Header(rate, channels, 0));
    }

    public double Seconds => _samples / (double)_rate;
    /// <summary>The file cannot take any more.</summary>
    public bool Full { get; private set; }
    /// <summary>How many samples (of each channel) were added or left out to keep it in step.</summary>
    public long Corrected { get; private set; }

    /// <summary>The next block, whose first sample belongs at <paramref name="at"/> seconds of the video.</summary>
    /// <param name="fresh">It does not follow on the one before (a pause, a problem of the device): it is put exactly in its place.</param>
    public void Add(ReadOnlySpan<short> block, double at, bool fresh = false)
    {
        int count = block.Length / _channels;
        if (count == 0 || Full) return;
        double late = at * _rate - _samples;   // above 0: the file is behind the video
        if (fresh || _fresh || Math.Abs(late) > Gap * _rate)
        {
            if (late > 0) Silence((long)Math.Round(late));
            else block = block[(int)(Math.Min(count, Math.Round(-late)) * _channels)..];
            (_late, _fresh) = (0, false);
            Write(block);
        }
        else
        {
            _late += (late - _late) * Math.Min(1, count / (_rate * Calm));
            int most = Math.Max(1, count / 400), by = Math.Abs(_late) < Fine * _rate ? 0 : Math.Clamp((int)Math.Round(_late), -most, most);
            if (by == 0 || count + by < 2) Write(block);
            else
            {
                Write(Stretched(block, count, count + by));
                _late -= by;
                Corrected += Math.Abs(by);
            }
        }
        if (_samples - _said > _rate * 2L) Say();
    }

    /// <summary>Nothing was heard until this moment of the video.</summary>
    public void Rest(double until)
    {
        long missing = (long)Math.Round(until * _rate) - _samples;
        if (missing <= 0 || Full) return;
        Silence(missing);
        _fresh = true;
        if (_samples - _said > _rate * 2L) Say();
    }

    /// <summary>Ends the file at exactly this length: with silence, or without what came after it.</summary>
    public void Finish(double seconds)
    {
        long length = Math.Max(0, (long)Math.Round(seconds * _rate));
        if (length > _samples) Silence(length - _samples);
        else if (length < _samples)
        {
            _samples = length;
            _file.SetLength(HeaderBytes + _samples * _channels * 2);
        }
        Say();
    }

    private void Silence(long samples)
    {
        var none = new short[(int)Math.Min(samples, _rate) * _channels];
        for (long left = samples; left > 0 && !Full; left -= none.Length / _channels)
            Write(none.AsSpan(0, (int)Math.Min(none.Length, left * _channels)));
    }

    private void Write(ReadOnlySpan<short> samples)
    {
        if (HeaderBytes + (_samples * _channels + samples.Length) * 2 > _most) { Full = true; return; }
        _file.Write(MemoryMarshal.AsBytes(samples));
        _samples += samples.Length / _channels;
    }

    /// <summary>The same sound with a few samples more or less, spread over the whole block.</summary>
    private ReadOnlySpan<short> Stretched(ReadOnlySpan<short> block, int from, int to)
    {
        if (_work.Length < to * _channels) _work = new short[to * _channels];
        for (int k = 0; k < to; k++)
        {
            double at = k * (double)from / to;
            int a = (int)at, b = Math.Min(a + 1, from - 1);
            float share = (float)(at - a);
            for (int c = 0; c < _channels; c++)
            {
                int one = block[a * _channels + c];
                _work[k * _channels + c] = (short)MathF.Round(one + (block[b * _channels + c] - one) * share);
            }
        }
        return _work.AsSpan(0, to * _channels);
    }

    /// <summary>Writes how long the file is by now, and gives all of it to the system: a crash of this program loses nothing before this.</summary>
    private void Say()
    {
        long end = HeaderBytes + _samples * _channels * 2;
        _file.Position = 0;
        _file.Write(Header(_rate, _channels, end - HeaderBytes));
        _file.Position = end;
        _file.Flush();
        _said = _samples;
    }

    private static byte[] Header(int rate, int channels, long bytes)
    {
        var h = new byte[HeaderBytes];
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), (uint)(36 + bytes));
        "WAVEfmt "u8.CopyTo(h.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(28), rate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(32), (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(34), 16);
        "data"u8.CopyTo(h.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), (uint)bytes);
        return h;
    }

    /// <summary>
    /// After a crash: makes the file say how much is really in it. Returns its length in seconds, or null when it is not one of
    /// these files or holds nothing.
    /// </summary>
    public static double? Repair(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var h = new byte[HeaderBytes];
        if (f.Length <= HeaderBytes || f.Read(h) != HeaderBytes || !h.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !h.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8) || !h.AsSpan(36, 4).SequenceEqual("data"u8)) return null;
        int channels = BinaryPrimitives.ReadInt16LittleEndian(h.AsSpan(22)), rate = BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(24));
        if (channels is < 1 or > 2 || rate is < 8000 or > 384_000 || BinaryPrimitives.ReadInt16LittleEndian(h.AsSpan(34)) != 16) return null;
        long whole = (Math.Min(f.Length, MostBytes) - HeaderBytes) / (channels * 2);
        if (whole == 0) return null;
        long bytes = whole * channels * 2;
        if (BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(40)) != (uint)bytes || f.Length != HeaderBytes + bytes)
        {
            f.SetLength(HeaderBytes + bytes);
            f.Position = 0;
            f.Write(Header(rate, channels, bytes));
        }
        return whole / (double)rate;
    }

    public void Dispose() => _file.Dispose();
}

/// <summary>How loud a sound is while it is recorded, for the small meter, and for how long nothing has been heard.</summary>
public sealed class SoundMeter
{
    /// <summary>Below this nothing is heard: 60 decibels under the loudest there is.</summary>
    internal const double Nothing = 0.001;
    private readonly object _gate = new();
    private double _peak, _shown, _heardAt;

    /// <param name="at">Where the block ends, in seconds of the video.</param>
    public void Heard(ReadOnlySpan<short> block, double at)
    {
        int most = 0;
        foreach (var s in block) most = Math.Max(most, Math.Abs((int)s));
        double peak = most / 32768.0;
        lock (_gate)
        {
            _peak = Math.Max(_peak, peak);
            if (peak > Nothing) _heardAt = at;
        }
    }

    /// <summary>From 0 (nothing) to 1 (as loud as can be), as the ear hears it; it falls slowly, so that it can be read. For one reader, about ten times a second.</summary>
    public double Read()
    {
        lock (_gate)
        {
            double now = _peak <= Nothing ? 0 : Math.Clamp(1 + 20 * Math.Log10(_peak) / 60, 0, 1);
            _peak = 0;
            return _shown = Math.Max(now, _shown - 0.12);
        }
    }

    /// <summary>For how many seconds of the video nothing has been heard.</summary>
    public double QuietFor(double now) { lock (_gate) return Math.Max(0, now - _heardAt); }
}
