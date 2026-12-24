using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace ClickTrail.Core.Video;

/// <summary>
/// Room for the sound of a whole video while it is mixed and coded. A video of ordinary length gets plain memory. The
/// sound of a long one (three hours take billions of bytes before they are coded) gets files that are mapped into
/// memory: the system holds in memory what fits and is in use, and the files are gone when the room is let go. So a
/// three-hour video takes about as much memory as one of ten minutes, and sounds exactly as it would without them.
/// </summary>
public sealed class SoundRoom : IDisposable
{
    /// <summary>How long a video's sound may be, in seconds, and still be held in plain memory.</summary>
    public const int LongSeconds = 600;

    private readonly long _long;
    private readonly List<IDisposable> _files = new();
    private Shelf? _shelf;
    private long _held;

    /// <param name="longSeconds">From this length on, files are used (tests give their own).</param>
    public SoundRoom(double longSeconds = LongSeconds) => _long = (long)(longSeconds * SoundTrack.SampleRate);

    /// <summary>How many files are in use.</summary>
    internal int Files => _files.Count;

    /// <summary>
    /// Room for <paramref name="count"/> values, all zero. When no file can be made for a long one (the disk is almost
    /// full, say), it is plain memory after all.
    /// </summary>
    internal Memory<T> Take<T>(long count) where T : unmanaged
    {
        if (count >= _long && count <= int.MaxValue && !(DiskRoom.Free(Path.GetTempPath()) is { } free && free - count * System.Runtime.CompilerServices.Unsafe.SizeOf<T>() < DiskRoom.Kept))
        {
            try
            {
                var file = new Mapped<T>((int)count);
                _files.Add(file);
                return file.Memory;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return new T[count];
    }

    /// <summary>Lets go of a room before the end, when it is not looked at again.</summary>
    internal void Release<T>(Memory<T> room) where T : unmanaged
    {
        if (!MemoryMarshal.TryGetMemoryManager<T, Mapped<T>>(room, out var file)) return;
        _files.Remove(file);
        ((IDisposable)file).Dispose();
    }

    /// <summary>
    /// The same sound, laid down on the disk and read again each time it is listened to: for the many scenes of a long
    /// video, whose speech is only needed for a moment. The first minutes stay in memory, so for a video of ordinary
    /// length nothing is written.
    /// </summary>
    public PcmAudio Rest(PcmAudio audio)
    {
        if ((_held += (long)audio.Length * SoundTrack.SampleRate / audio.SampleRate) < _long) return audio;
        try { return (_shelf ??= new Shelf()).Put(audio); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return audio; }
    }

    /// <summary>
    /// A long sound in a file of its own, which goes with the last who holds it; one of ordinary length stays as it is.
    /// Hours of a recorded voice are then read a stretch at a time (see <see cref="PcmAudio.Part"/>).
    /// </summary>
    public static PcmAudio InFile(PcmAudio audio, double longSeconds = LongSeconds)
    {
        if (audio.Seconds < longSeconds) return audio;
        try { return new Shelf().Put(audio); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return audio; }
    }

    public void Dispose()
    {
        foreach (var file in _files) file.Dispose();
        _files.Clear();
        _shelf?.Dispose();
        _shelf = null;
    }

    private static FileStream Temporary(long bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "ClickTrail-sound-" + Guid.NewGuid().ToString("N") + ".tmp");
        var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.ReadWrite | FileShare.Delete,
            // Gone when it is closed, also when the program is stopped.
            Options = FileOptions.DeleteOnClose, PreallocationSize = bytes, BufferSize = 0,
        });
        // A hint that its contents need not reach the disk while there is memory for them.
        try { File.SetAttributes(path, FileAttributes.Temporary); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return stream;
    }

    /// <summary>Values in a file of their own that is mapped into memory.</summary>
    private sealed unsafe class Mapped<T> : MemoryManager<T> where T : unmanaged
    {
        private readonly int _count;
        private readonly MemoryMappedFile _file;
        private readonly MemoryMappedViewAccessor _view;
        private byte* _start;

        public Mapped(int count)
        {
            _count = count;
            long bytes = Math.Max(1, (long)count * sizeof(T));
            var stream = Temporary(bytes);
            try
            {
                stream.SetLength(bytes);
                _file = MemoryMappedFile.CreateFromFile(stream, null, bytes, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            }
            catch { stream.Dispose(); throw; }
            try
            {
                _view = _file.CreateViewAccessor(0, bytes, MemoryMappedFileAccess.ReadWrite);
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _start);
                _start += _view.PointerOffset;
            }
            catch { _view?.Dispose(); _file.Dispose(); throw; }
        }

        public override Span<T> GetSpan()
        {
            ObjectDisposedException.ThrowIf(_start == null, this);
            return new Span<T>(_start, _count);
        }

        public override MemoryHandle Pin(int elementIndex = 0) => new((T*)_start + elementIndex, default, this);
        public override void Unpin() { }

        protected override void Dispose(bool disposing)
        {
            if (_start == null) return;
            _start = null;
            // The view's handle is closed first: closing the view itself would write gigabytes to a file that is about to go.
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.SafeMemoryMappedViewHandle.Dispose();
            _view.Dispose();
            _file.Dispose();
        }
    }

    /// <summary>One file with the speech of many scenes, one after another.</summary>
    internal sealed class Shelf : IDisposable
    {
        private readonly FileStream _file = Temporary(0);
        private readonly object _lock = new();
        private long _end;

        public PcmAudio Put(PcmAudio audio)
        {
            var samples = audio.Samples;
            long at;
            lock (_lock) { at = _end; _end += samples.Length * 2L; }
            RandomAccess.Write(_file.SafeFileHandle, MemoryMarshal.AsBytes(samples.AsSpan()), at);
            return PcmAudio.Resting(audio.SampleRate, new Rested(this, at, samples.Length));
        }

        public void Read(long at, Span<short> into)
        {
            var bytes = MemoryMarshal.AsBytes(into);
            for (int got = 0; got < bytes.Length;)
            {
                int now = RandomAccess.Read(_file.SafeFileHandle, bytes[got..], at + got);
                if (now <= 0) throw new EndOfStreamException("The speech kept on the disk could not be read back.");
                got += now;
            }
        }

        public void Dispose() => _file.Dispose();
    }

    /// <summary>Where one scene's speech lies, and its samples for as long as someone still looks at them.</summary>
    internal sealed class Rested(Shelf shelf, long at, int length)
    {
        private readonly WeakReference<short[]> _awake = new(null!);
        public int Length => length;

        /// <summary>A stretch of the samples, read on its own.</summary>
        public void Read(int from, Span<short> into) => shelf.Read(at + from * 2L, into);

        public short[] Samples
        {
            get
            {
                lock (_awake)
                {
                    if (_awake.TryGetTarget(out var here)) return here;
                    var read = GC.AllocateUninitializedArray<short>(length);
                    shelf.Read(at, read);
                    _awake.SetTarget(read);
                    return read;
                }
            }
        }
    }
}

/// <summary>
/// Finished 16-bit sound, its channels interleaved: in memory, or for a long video in a file mapped into memory (see
/// <see cref="SoundRoom"/>), read in the same way.
/// </summary>
public sealed class SoundSamples(ReadOnlyMemory<short> samples) : IReadOnlyList<short>
{
    [return: NotNullIfNotNull(nameof(samples))]
    public static implicit operator SoundSamples?(short[]? samples) => samples is null ? null : new(samples);

    public ReadOnlyMemory<short> Memory => samples;
    public ReadOnlySpan<short> Span => samples.Span;
    public int Length => samples.Length;
    /// <summary>True when there is nothing to hear.</summary>
    public bool Silent => samples.Span.IndexOfAnyExcept((short)0) < 0;
    int IReadOnlyCollection<short>.Count => samples.Length;
    public short this[int index] => samples.Span[index];

    /// <summary>The samples as an array: the very one they are in when there is one, otherwise a copy.</summary>
    public short[] ToArray() =>
        MemoryMarshal.TryGetArray(samples, out var part) && part.Offset == 0 && part.Count == part.Array!.Length ? part.Array : samples.ToArray();

    public IEnumerator<short> GetEnumerator()
    {
        for (int k = 0; k < samples.Length; k++) yield return samples.Span[k];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
