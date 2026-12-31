using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The pictures of a clip, one after another or from anywhere in it, read through the system's own media reader at the
/// size they are shown. Not for more than one thread at a time (see <see cref="ClipFrames"/>).
/// </summary>
internal sealed unsafe class ClipReader : IDisposable
{
    private nint _reader;
    private bool _ended;
    private readonly object _lock = new();

    /// <summary>The size its pictures come in.</summary>
    public int Width { get; }
    public int Height { get; }
    /// <summary>Its length in seconds (0 when the file does not say).</summary>
    public double Seconds { get; }
    /// <summary>Pictures a second; of a clip in which the ones between are left out where nothing new came, as many as it would have with them.</summary>
    public double Rate { get; }
    /// <summary>When the last picture read is shown; below 0 before the first.</summary>
    public double At { get; private set; } = -1;

    private const uint FirstVideo = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE, Source = 0xFFFFFFFF;

    private static readonly Guid AdvancedProcessing = new("0F81DA2C-B537-4672-A8B2-A681B17307A3"), MajorType = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F"), SubType = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5"),
        Video = new("73646976-0000-0010-8000-00AA00389B71"), Rgb32 = new("00000016-0000-0010-8000-00AA00389B71"), FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D"), FrameRate = new("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0"),
        PixelShape = new("C6376A1E-8D0A-4027-BE45-6D9A0AD39BB6"), Stride = new("644B4E48-1E02-4516-B0EB-C01CA9D49AC6"), Rotation = new("C380465D-2271-428C-9B83-ECEA3B4A85C1"), Duration = new("6C990D33-BB8E-477A-8598-0D5D96FCD88A"),
        Transforms = new("7B981CF0-560E-4116-9875-B099895F23D7"), Converter = new("302EA3FC-AA5F-47F9-9F7A-C2188BB16302"), AsTheyCome = new("2C0AFA19-7A97-4D5A-9EE8-16D4FC518D8C");

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out nint attributes, uint size);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out nint type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(PropVariant* value);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Number;
    }

    private static readonly Guid Nv12 = new("3231564E-0000-0010-8000-00AA00389B71");
    private int _line;
    /// <summary>True when its pictures come in shades of grey, a byte for each pixel, as they are kept in the file: nothing is turned into colours and no size is changed, which is quick.</summary>
    public bool Grey { get; private set; }

    /// <param name="longest">The most pictures may be across (their own size when smaller).</param>
    /// <param name="grey">Only the shades are wanted, in the clip's own size. Where that cannot be had, <see cref="Grey"/> stays false and colours come.</param>
    public ClipReader(string path, int longest, bool grey = false)
    {
        Check(MFStartup(0x00020070, 0), "start the media reader");
        Check(MFCreateAttributes(out nint attributes, 1), "set up the media reader");
        nint native = 0, wanted = 0, got = 0;
        try
        {
            if (!grey) SetNumber(attributes, AdvancedProcessing, 1);
            Check(MFCreateSourceReaderFromURL(Path.GetFullPath(path), attributes, out _reader), "open the clip");
            var stream = (delegate* unmanaged[Stdcall]<nint, uint, int, int>)Slot(_reader, 4);
            stream(_reader, AllStreams, 0);
            Check(stream(_reader, FirstVideo, 1), "find its picture");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, int>)Slot(_reader, 5))(_reader, FirstVideo, 0, &native), "read its size");
            ulong size = GetLong(native, FrameSize) ?? 0, rate = GetLong(native, FrameRate) ?? 0, shape = GetLong(native, PixelShape) ?? 0;
            double w = size >> 32, h = size & 0xFFFFFFFF;
            if (w < 2 || h < 2) throw new InvalidDataException("This clip has no picture.");
            // Pixels that are not square: the picture is as wide as it is shown.
            double across = shape >> 32, up = shape & 0xFFFFFFFF;
            if (across > 0 && up > 0 && across != up) w = w * across / up;
            Rate = (rate & 0xFFFFFFFF) == 0 ? 30 : Math.Clamp((rate >> 32) / (double)(rate & 0xFFFFFFFF), 1, 240);
            double k = Math.Min(1, longest / w);
            Width = Math.Max(2, (int)Math.Round(w * k / 2) * 2);
            Height = Math.Max(2, (int)Math.Round(h * k / 2) * 2);

            Check(MFCreateMediaType(out wanted), "choose its size");
            SetId(wanted, MajorType, Video);
            var choose = (delegate* unmanaged[Stdcall]<nint, uint, uint*, nint, int>)Slot(_reader, 7);
            if (grey)
            {
                SetId(wanted, SubType, Nv12);
                Grey = choose(_reader, FirstVideo, null, wanted) >= 0;
                if (Grey) (Width, Height) = ((int)(size >> 32), (int)(size & 0xFFFFFFFF));
            }
            SetId(wanted, SubType, Rgb32);
            SetLong(wanted, FrameSize, ((ulong)(uint)Width << 32) | (uint)Height);
            if (Grey) Line();
            else
            if (choose(_reader, FirstVideo, null, wanted) < 0)
            {
                // A reader that cannot make it smaller gives the clip's own size.
                Width = (int)(size >> 32); Height = (int)(size & 0xFFFFFFFF);
                SetLong(wanted, FrameSize, size);
                Check(choose(_reader, FirstVideo, null, wanted), "read its pictures");
            }
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_reader, 6))(_reader, FirstVideo, &got), "read its pictures");
            if (!Grey && GetLong(got, FrameSize) is { } real) (Width, Height) = ((int)(real >> 32), (int)(real & 0xFFFFFFFF));
            if (Mp4Pieces.MomentsOf(path) is { } moments && (grey || KeepTimes())) Rate = moments;
            PropVariant length = default;
            var id = Duration;
            if (((delegate* unmanaged[Stdcall]<nint, uint, Guid*, PropVariant*, int>)Slot(_reader, 12))(_reader, Source, &id, &length) >= 0)
            {
                Seconds = length.Number / 1e7;
                PropVariantClear(&length);
            }
        }
        catch { Dispose(); throw; }
        finally { Release(ref attributes); Release(ref native); Release(ref wanted); Release(ref got); }
    }

    /// <summary>
    /// What turns the pictures into colours also makes them come evenly, at the average rate: in a clip in which some are seen for
    /// longer, all of them would be seen too early or too late. False when it cannot be told to leave their times as they are.
    /// </summary>
    private bool KeepTimes()
    {
        var id = Transforms;
        if (Marshal.QueryInterface(_reader, in id, out nint all) < 0) return false;
        try
        {
            bool kept = false;
            for (uint i = 0; ; i++)
            {
                Guid kind;
                nint one = 0, settings = 0;
                if (((delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, nint*, int>)Slot(all, 16))(all, FirstVideo, i, &kind, &one) < 0) return kept;
                try
                {
                    if (kind == Converter && ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(one, 8))(one, &settings) >= 0) SetNumber(settings, AsTheyCome, 1);
                    kept |= settings != 0;
                }
                finally { Release(ref settings); Release(ref one); }
            }
        }
        finally { Release(ref all); }
    }

    /// <summary>The next picture, in the order they are shown; null after the last.</summary>
    /// <param name="into">An array of a picture's size that is no longer needed: a coloured picture is put there instead of into a new one.</param>
    public (byte[] Pixels, double At)? Next(byte[]? into = null)
    {
        while (!_ended)
        {
            uint stream, flags;
            long time;
            nint sample = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, uint*, long*, nint*, int>)Slot(_reader, 9))(_reader, FirstVideo, 0, &stream, &flags, &time, &sample), "read a picture of the clip");
            if ((flags & 2) != 0) _ended = true;
            if ((flags & 1) != 0) throw new InvalidDataException("The clip could not be read further.");
            if (Grey && (flags & 32) != 0) Line();
            if (sample == 0) continue;
            try { return (Copy(sample, into), At = time / 1e7); }
            finally { Release(ref sample); }
        }
        return null;
    }

    /// <summary>Goes to the last whole picture at or before a time: the next ones read lead up to it.</summary>
    public void Seek(double seconds)
    {
        var to = new PropVariant { Type = 20, Number = (long)(Math.Max(0, seconds) * 1e7) };
        var any = Guid.Empty;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, PropVariant*, int>)Slot(_reader, 8))(_reader, &any, &to), "move in the clip");
        (_ended, At) = (false, -1);
    }

    /// <summary>How many bytes a line of a grey picture takes in the reader's memory.</summary>
    private void Line()
    {
        nint now = 0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_reader, 6))(_reader, FirstVideo, &now), "read its pictures");
            uint line = 0;
            var id = Stride;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)Slot(now, 7))(now, &id, &line) < 0 || (int)line < Width) line = GetLong(now, FrameSize) is { } real ? (uint)(real >> 32) : (uint)Width;
            _line = Math.Max((int)line, Width);
        }
        finally { Release(ref now); }
    }

    private byte[] Copy(nint sample, byte[]? into)
    {
        nint buffer = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sample, 41))(sample, &buffer), "read a picture of the clip");
        try
        {
            byte* data;
            uint most, length;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, &most, &length), "read a picture of the clip");
            try
            {
                if (Grey)
                {
                    var shades = new byte[Width * Height];
                    int lines = Math.Min(Height, (int)(length / (uint)_line));
                    fixed (byte* to = shades) for (int y = 0; y < lines; y++) Buffer.MemoryCopy(data + (long)y * _line, to + (long)y * Width, Width, Width);
                    return shades;
                }
                int row = Width * 4, rows = Math.Min(Height, (int)(length / (uint)row));
                var pixels = into?.Length == row * Height ? into : new byte[row * Height];
                if (rows < Height) Array.Clear(pixels, rows * row, (Height - rows) * row);
                fixed (byte* to = pixels)
                    for (int y = 0; y < rows; y++)
                    {
                        Buffer.MemoryCopy(data + (long)y * row, to + (long)y * row, row, row);
                        // The fourth byte says nothing: every pixel is solid.
                        for (byte* p = to + (long)y * row + 3, end = to + (long)(y + 1) * row; p < end; p += 4) *p = 255;
                    }
                return pixels;
            }
            finally { ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer); }
        }
        finally { Release(ref buffer); }
    }

    // ------------------------------------------------------------------ calls to the system's reader

    private static nint Slot(nint thing, int slot) => (*(nint**)thing)[slot];

    private static void SetNumber(nint attributes, Guid key, uint value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)Slot(attributes, 21))(attributes, &key, value), "set up the media reader");
    private static void SetLong(nint attributes, Guid key, ulong value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, ulong, int>)Slot(attributes, 22))(attributes, &key, value), "set up the media reader");
    private static void SetId(nint attributes, Guid key, Guid value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, &key, &value), "set up the media reader");

    private static ulong? GetLong(nint attributes, Guid key)
    {
        ulong value;
        return ((delegate* unmanaged[Stdcall]<nint, Guid*, ulong*, int>)Slot(attributes, 8))(attributes, &key, &value) >= 0 ? value : null;
    }

    private static void Release(ref nint thing)
    {
        if (thing != 0) Marshal.Release(thing);
        thing = 0;
    }

    private static void Check(int result, string what)
    {
        if (result < 0) throw new InvalidDataException($"This computer could not {what} (0x{result:X8}).", Marshal.GetExceptionForHR(result));
    }

    public void Dispose()
    {
        lock (_lock) Release(ref _reader);
        GC.SuppressFinalize(this);
    }

    ~ClipReader() => Release(ref _reader);
}

/// <summary>
/// The pictures of the clips a video shows, shared by its drawers: each is read once, in order where it can be, and the
/// last ones are kept for the drawers working a few frames apart.
/// </summary>
internal sealed class ClipFrames : IDisposable
{
    /// <summary>
    /// The most memory the kept pictures of all clips take: drawers work up to 90 pictures apart, and one that finds its picture gone has
    /// to have it read again.
    /// </summary>
    private static readonly long MostKept = Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 10, 320L << 20, 1200L << 20);

    private sealed class Clip : IDisposable
    {
        public ClipReader? Reader;
        public string? Problem;
        /// <summary>Pictures by their number (their time in the clip times its rate).</summary>
        public readonly Dictionary<int, (BitmapSource Picture, long Used)> Kept = new();
        /// <summary>The last picture read, and its number: it is shown until the next one's time.</summary>
        public (byte[] Pixels, int Number)? Ahead;
        public byte[]? Last;
        public int LastNumber = -1;
        /// <summary>The picture made last, and its pixels: the next one is the same object when nothing changed (a screen often stands still).</summary>
        public (byte[] Pixels, BitmapSource Picture)? Made;
        /// <summary>The number asked for last.</summary>
        public int Asked;
        public int Final = int.MaxValue;
        public void Dispose() => Reader?.Dispose();
    }

    private readonly Dictionary<string, Clip> _clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Width, int Height, double Seconds, double Rate)?> _facts = new(StringComparer.OrdinalIgnoreCase);
    private long _clock, _bytes;

    /// <summary>What a clip is: its size, length and rate; null when it cannot be read here.</summary>
    public (int Width, int Height, double Seconds, double Rate)? Facts(string path)
    {
        lock (_facts)
        {
            if (_facts.TryGetValue(path, out var known)) return known;
            try
            {
                using var reader = new ClipReader(path, int.MaxValue);
                return _facts[path] = (reader.Width, reader.Height, reader.Seconds, reader.Rate);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException) { return _facts[path] = null; }
        }
    }

    /// <summary>
    /// Picture number <paramref name="number"/> of a clip (the one shown at number ÷ rate seconds), at most
    /// <paramref name="width"/> pixels across; past the end, the last one. Null when the clip cannot be read.
    /// </summary>
    public BitmapSource? Get(string path, int number, int width)
    {
        lock (_clips)
        {
            string key = path + "|" + width.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!_clips.TryGetValue(key, out var clip)) _clips[key] = clip = new Clip();
            if (clip.Problem is not null) return null;
            try
            {
                clip.Reader ??= new ClipReader(path, width);
                clip.Asked = number = Math.Clamp(number, 0, clip.Final);
                if (clip.Kept.TryGetValue(number, out var kept))
                {
                    clip.Kept[number] = (kept.Picture, ++_clock);
                    return kept.Picture;
                }
                var read = Read(clip, number);
                if (clip.Kept.TryGetValue(Math.Min(number, clip.Final), out var asked)) clip.Kept[Math.Min(number, clip.Final)] = (asked.Picture, ++_clock);
                return read;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException)
            {
                clip.Problem = ex.Message;
                return null;
            }
        }
    }

    private BitmapSource? Read(Clip clip, int number)
    {
        var reader = clip.Reader!;
        long each = reader.Width * (long)reader.Height * 4;
        // Backward (a clip played in reverse), a run of pictures is read at once and kept; drawers working a few frames
        // apart may also ask for the ones just before.
        int run = (int)Math.Clamp(MostKept / 2 / each, 4, 40);
        bool ahead = number >= clip.LastNumber && number - Math.Max(0, clip.LastNumber) <= reader.Rate * 3;
        int from = Math.Max(0, clip.LastNumber);
        if (!ahead)
        {
            from = Math.Max(0, number - (number < clip.LastNumber ? run - 1 : Math.Min(run, 10)));
            reader.Seek(from / reader.Rate);
            (clip.Last, clip.LastNumber, clip.Ahead) = (null, -1, null);
        }
        BitmapSource? found = null;
        while (found is null)
        {
            var next = clip.Ahead ?? (reader.Next() is { } n ? (n.Pixels, (int)Math.Round(n.At * reader.Rate)) : null);
            clip.Ahead = null;
            int until = next?.Number ?? int.MaxValue;
            // The picture before is shown up to this one's time.
            if (clip.Last is { } last)
                for (int i = Math.Max(from, clip.LastNumber); i < until && i <= number; i++)
                {
                    var made = Keep(clip, i, last);
                    if (i == number) found = made;
                }
            else if (next is { } first && number < first.Number) found = Keep(clip, number, first.Pixels);   // before the first one
            if (next is null)
            {
                clip.Final = Math.Max(0, clip.LastNumber);
                if (found is null && clip.Last is { } final) found = Keep(clip, clip.Final, final);
                return found;
            }
            if (found is not null) { clip.Ahead = next; return found; }
            (clip.Last, clip.LastNumber) = next.Value;
        }
        return found;
    }

    private BitmapSource Keep(Clip clip, int number, byte[] pixels)
    {
        if (clip.Kept.TryGetValue(number, out var kept)) return kept.Picture;
        var reader = clip.Reader!;
        BitmapSource made;
        if (clip.Made is { } last && (ReferenceEquals(last.Pixels, pixels) || last.Pixels.AsSpan().SequenceEqual(pixels))) made = last.Picture;
        else
        {
            made = BitmapSource.Create(reader.Width, reader.Height, 96, 96, PixelFormats.Bgr32, null, pixels, reader.Width * 4);
            made.Freeze();
        }
        clip.Made = (pixels, made);
        // Not asked for yet: 0.
        clip.Kept[number] = (made, 0);
        int shown = _uses.GetValueOrDefault(made);
        if (shown == 0) _bytes += pixels.Length;
        _uses[made] = shown + 1;
        while (_bytes > MostKept && Drop(made)) { }
        return made;
    }

    /// <summary>How many numbers each kept picture has.</summary>
    private readonly Dictionary<BitmapSource, int> _uses = new(ReferenceEqualityComparer.Instance);
    /// <summary>The pictures of a clip shown last stay: one that stands still is asked for again and again.</summary>
    private const int KeepShown = 12;

    /// <summary>
    /// Lets go of one kept picture: the one shown longest ago, when enough of its clip's were shown; else the one farthest ahead of
    /// what is being asked for, as that is needed last. False when there is none to spare.
    /// </summary>
    private bool Drop(BitmapSource made)
    {
        (Clip Clip, int Number)? goes = null;
        long oldest = long.MaxValue;
        foreach (var c in _clips.Values)
        {
            int count = 0, number = -1;
            long first = long.MaxValue;
            foreach (var (n, k) in c.Kept)
            {
                if (k.Used == 0) continue;
                count++;
                if (k.Used < first && !ReferenceEquals(k.Picture, made)) (first, number) = (k.Used, n);
            }
            if (count > KeepShown && number >= 0 && first < oldest) (goes, oldest) = ((c, number), first);
        }
        if (goes is null)
        {
            int farthest = -1;
            foreach (var c in _clips.Values)
                foreach (var (n, k) in c.Kept)
                    if (k.Used == 0 && !ReferenceEquals(k.Picture, made) && Math.Abs(n - c.Asked) > farthest) (goes, farthest) = ((c, n), Math.Abs(n - c.Asked));
        }
        if (goes is null)
            foreach (var c in _clips.Values)
                foreach (var (n, k) in c.Kept)
                    if (!ReferenceEquals(k.Picture, made) && k.Used < oldest) (goes, oldest) = ((c, n), k.Used);
        if (goes is not { } gone) return false;
        var picture = gone.Clip.Kept[gone.Number].Picture;
        gone.Clip.Kept.Remove(gone.Number);
        int left = _uses.GetValueOrDefault(picture) - 1;
        if (left > 0) _uses[picture] = left;
        else
        {
            _uses.Remove(picture);
            _bytes -= picture.PixelWidth * (long)picture.PixelHeight * 4;
        }
        return true;
    }
    private ClipRepairer? _repairs;
    /// <summary>The same clips put right.</summary>
    public ClipRepairer Repairs { get { lock (_facts) return _repairs ??= new ClipRepairer(this); } }

    private readonly Dictionary<string, MotionTracker.Way?> _ways = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where something marked in a clip goes, found once; null when it cannot be followed.</summary>
    public MotionTracker.Way? Way(string path, Core.Video.ElementTrack t, double from, double to)
    {
        lock (_ways)
        {
            string key = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{path}|{t.X:R}|{t.Y:R}|{t.Size:R}|{t.At:R}|{from:0.000}|{to:0.000}");
            if (_ways.TryGetValue(key, out var known)) return known;
            try { return _ways[key] = MotionTracker.Follow(path, t, from, to); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException) { return _ways[key] = null; }
        }
    }

    public void Dispose()
    {
        lock (_clips)
        {
            foreach (var clip in _clips.Values) clip.Dispose();
            _clips.Clear();
            _uses.Clear();
            _bytes = 0;
        }
    }
}
