using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Adds captions to an MP4 as a subtitle track (MPEG-4 timed text) that viewers can turn on or off and players can
/// size to suit the reader, beside any captions drawn into the picture. The movie's own tracks are kept as they are:
/// the new track's text goes in a small media box at the end, and chunk offsets that the larger movie header moves
/// are corrected. A small file is rewritten through a temporary file next to it, keeping its movie header where it
/// was; a large one is added to in place (see <see cref="RewriteUpTo"/>), so it never needs room for a second copy.
/// </summary>
public static partial class Mp4Captions
{
    /// <summary>
    /// Files up to this size are rewritten through a copy. Larger ones get the new movie header and the captions at the
    /// end, and the old header becomes free space: nothing is copied, so a long video needs no room for a second copy.
    /// </summary>
    internal static long RewriteUpTo { get; set; } = 64L << 20;

    public readonly record struct Cue(double Start, double End, string Text);

    /// <summary>The cues of an .srt document.</summary>
    public static IReadOnlyList<Cue> ParseSrt(string srt)
    {
        var cues = new List<Cue>();
        foreach (var block in Regex.Split(srt.Replace("\r\n", "\n"), @"\n\s*\n"))
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            int timing = Array.FindIndex(lines, l => l.Contains("-->", StringComparison.Ordinal));
            if (timing < 0) continue;
            var m = TimingLine().Match(lines[timing]);
            if (!m.Success) continue;
            var text = string.Join('\n', lines.Skip(timing + 1)).Trim();
            if (text.Length == 0) continue;
            double start = Seconds(m, 1), end = Seconds(m, 5);
            if (end > start) cues.Add(new Cue(start, end, text));
        }
        return cues;

        static double Seconds(Match m, int g) =>
            int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) * 3600 + int.Parse(m.Groups[g + 1].Value, CultureInfo.InvariantCulture) * 60
            + int.Parse(m.Groups[g + 2].Value, CultureInfo.InvariantCulture) + int.Parse(m.Groups[g + 3].Value, CultureInfo.InvariantCulture) / 1000.0;
    }

    [GeneratedRegex(@"(\d+):(\d{2}):(\d{2})[,.](\d{3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{3})")]
    private static partial Regex TimingLine();

    /// <summary>
    /// Adds the cues to the MP4 at <paramref name="path"/> as a subtitle track in <paramref name="language"/> (three
    /// letters). <paramref name="showByDefault"/> off lists the track for viewers to turn on without showing it, as when
    /// the captions are already in the picture.
    /// </summary>
    public static void Embed(string path, IReadOnlyList<Cue> cues, bool showByDefault, string language = "eng", string name = "Captions")
    {
        if (cues.Count == 0) return;
        var (samples, sizes, durations) = Samples(cues);
        long milliseconds = durations.Sum(d => (long)d);
        AddTrack(path, samples, "captions", (trackId, timescale, picture, textAt) =>
            Track(trackId, textAt, (uint)Math.Min(uint.MaxValue, milliseconds * (long)timescale / 1000), picture.Width, picture.Height,
                showByDefault, language, sizes, durations, name));
    }

    /// <summary>
    /// Adds a track to the MP4 at <paramref name="path"/>: <paramref name="track"/> makes its box from the new track's
    /// number, the movie's timescale, the picture's size and where its <paramref name="samples"/> will be in the file
    /// (the box's size must not depend on that place). The samples go in a media box at the end.
    /// </summary>
    /// <param name="header">Changes the movie header before the track goes in (it is given the new track's number).</param>
    internal static void AddTrack(string path, byte[] samples, string what, Func<uint, uint, (uint Width, uint Height), long, byte[]> track, Func<byte[], uint, byte[]>? header = null)
    {
        long length = new FileInfo(path).Length;
        var (moovAt, moovSize) = FindMoov(path, length);
        byte[] moov = new byte[moovSize];
        using (var fs = File.OpenRead(path))
        {
            fs.Position = moovAt;
            fs.ReadExactly(moov);
        }
        if (BinaryPrimitives.ReadUInt32BigEndian(moov) != moovSize) throw new InvalidDataException("The movie header is too large to extend.");

        var (timescale, nextTrackAt) = MovieHeader(moov);
        uint trackId = BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(nextTrackAt));
        if (trackId is 0 or uint.MaxValue) trackId = HighestTrackId(moov) + 1;
        var picture = PictureSize(moov);
        int grown = 0;
        if (header is not null)
        {
            var changed = header(moov, trackId);
            grown = changed.Length - moov.Length;
            moov = changed;
            nextTrackAt = MovieHeader(moov).NextTrackAt;
        }

        bool inPlace = length > RewriteUpTo;
        // The track's size doesn't depend on where its samples land, so it is built once to measure, then for real.
        // The samples follow the larger header: in place, the whole new header goes after the file's end.
        int trakLength = track(trackId, timescale, picture, 0).Length;
        long textAt = length + trakLength + 8 + (inPlace ? moov.Length : grown);
        byte[] trak = track(trackId, timescale, picture, textAt);
        if (trak.Length != trakLength) throw new InvalidOperationException("A track's size changed with where its samples are.");

        BinaryPrimitives.WriteUInt32BigEndian(moov.AsSpan(nextTrackAt), trackId + 1);
        // In place, the movie's own data stays where it is; rewritten, everything after the header moves on.
        if (!inPlace) ShiftChunkOffsets(moov, 8, moov.Length, moovAt, trak.Length + grown);
        long newSize = (long)moov.Length + trak.Length;
        if (newSize > uint.MaxValue) throw new InvalidDataException("The movie header is too large to extend.");
        BinaryPrimitives.WriteUInt32BigEndian(moov, (uint)newSize);
        // The new track goes straight after the last one, ahead of the movie's other boxes, where readers look for tracks.
        int insertAt = 8;
        for (int at = 8; at < moov.Length;)
        {
            var (size, type) = Header(moov, at, moov.Length);
            at += size;
            if (type == "trak") insertAt = at;
        }

        if (inPlace)
        {
            AddInPlace(path, length, moovAt, moov, insertAt, trak, samples);
            return;
        }

        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "." + Path.GetFileName(path) + "." + what + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var src = File.OpenRead(path))
            using (var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Copy(src, dst, 0, moovAt);
                dst.Write(moov.AsSpan(0, insertAt));
                dst.Write(trak);
                dst.Write(moov.AsSpan(insertAt));
                Copy(src, dst, moovAt + moovSize, length - moovAt - moovSize);
                var mdat = new byte[8];
                BinaryPrimitives.WriteUInt32BigEndian(mdat, (uint)(8 + samples.Length));
                "mdat"u8.CopyTo(mdat.AsSpan(4));
                dst.Write(mdat);
                dst.Write(samples);
                dst.Flush(flushToDisk: true);
            }
            Storage.ResilientIO.Run(() => File.Move(temp, path, overwrite: true), Storage.ResilientIO.PatientAttempts);
        }
        catch
        {
            Storage.ResilientIO.TryDelete(temp);
            throw;
        }
    }

    /// <summary>
    /// Adds the chapters as a track of their names, which every other track points to: how phones, tablets and players
    /// for listening find them (the chapter list in the file's details serves the others).
    /// </summary>
    public static void EmbedChapters(string path, IReadOnlyList<(double Start, string Title)> chapters, double seconds)
    {
        var list = chapters.Where(c => c.Start < seconds).OrderBy(c => c.Start).ToList();
        if (list.Count == 0) return;
        var data = new MemoryStream();
        var sizes = new List<uint>();
        var durations = new List<uint>();
        for (int i = 0; i < list.Count; i++)
        {
            // The first name starts with the video, whatever its own time says: a track cannot start late.
            long from = i == 0 ? 0 : (long)Math.Round(list[i].Start * 1000), to = (long)Math.Round((i + 1 < list.Count ? list[i + 1].Start : seconds) * 1000);
            if (to <= from) continue;
            var name = Encoding.UTF8.GetBytes(list[i].Title.Trim());
            if (name.Length > 1000) name = Encoding.UTF8.GetBytes(list[i].Title.Trim()[..250]);
            // The name's length, the name, and a note that it is UTF-8.
            var sample = new Writer().U16((ushort)name.Length).Bytes(name).U32(12).Ascii("encd").U32(0x100).ToArray();
            data.Write(sample);
            sizes.Add((uint)sample.Length);
            durations.Add((uint)Math.Min(uint.MaxValue, to - from));
        }
        long milliseconds = durations.Sum(d => (long)d);
        AddTrack(path, data.ToArray(), "chapters", (trackId, timescale, _, textAt) => ChapterTrack(trackId, textAt, (uint)Math.Min(uint.MaxValue, milliseconds * (long)timescale / 1000), sizes, durations), PointToChapters);
    }

    /// <summary>The movie header with each picture and sound track pointing to track <paramref name="chapters"/> for its chapters.</summary>
    private static byte[] PointToChapters(byte[] moov, uint chapters)
    {
        var made = new Writer();
        for (int at = 8; at < moov.Length;)
        {
            var (size, type) = Header(moov, at, moov.Length);
            made.Bytes(type == "trak" && Handler(moov, at + 8, at + size) is "vide" or "soun" ? Pointed(moov, at, size, chapters) : moov.AsSpan(at, size));
            at += size;
        }
        return new Writer().Box("moov", made).ToArray();

        static string? Handler(byte[] b, int start, int end)
        {
            string? found = null;
            // After the box's size and name: its version and flags, an unused number, then what the track is.
            Walk(b, start, end, (type, at, size) => { if (type == "hdlr" && size >= 20) found ??= Encoding.ASCII.GetString(b, at + 16, 4); });
            return found;
        }
        static byte[] Pointed(byte[] b, int at, int size, uint chapters)
        {
            var body = new Writer();
            var mark = new Writer().Box("chap", new Writer().U32(chapters));
            bool placed = false;
            for (int inner = at + 8; inner < at + size;)
            {
                var (s, t) = Header(b, inner, at + size);
                // The references go before the media, after the track's own header (and its edits).
                if (t == "mdia" && !placed) { body.Box("tref", mark); placed = true; }
                if (t == "tref")
                {
                    // References it has already stay; one to other chapters is replaced.
                    var kept = new Writer();
                    for (int k = inner + 8; k < inner + s;)
                    {
                        var (ks, kt) = Header(b, k, inner + s);
                        if (kt != "chap") kept.Bytes(b.AsSpan(k, ks));
                        k += ks;
                    }
                    body.Box("tref", kept.Bytes(mark.ToArray()));
                    placed = true;
                }
                else body.Bytes(b.AsSpan(inner, s));
                inner += s;
            }
            return new Writer().Box("trak", body).ToArray();
        }
    }

    private static byte[] ChapterTrack(uint id, long textAt, uint movieDuration, List<uint> sizes, List<uint> durations)
    {
        uint mediaDuration = (uint)Math.Min(uint.MaxValue, durations.Sum(d => (long)d));
        // In the movie but not enabled: a list to jump by, never shown over the picture.
        var tkhd = new Writer().Full(0, 2).U32(0).U32(0).U32(id).U32(0).U32(movieDuration).Zero(8).U16(0).U16(0).U16(0).U16(0).Matrix().U32(0).U32(0);
        var mdhd = new Writer().Full(0, 0).U32(0).U32(0).U32(1000).U32(mediaDuration).U16(Language("und")).U16(0);
        var hdlr = new Writer().Full(0, 0).U32(0).Ascii("text").Zero(12).Bytes("Chapters"u8).Zero(1);
        var gmhd = new Writer()
            .Box("gmin", new Writer().Full(0, 0).U16(0x40).U16(0x8000).U16(0x8000).U16(0x8000).U16(0).U16(0))
            .Box("text", new Writer().U16(1).U32(0).U32(0).U32(0).U32(1).U32(0).U32(0).U32(0).U32(0x4000).U16(0));
        var dinf = new Writer().Box("dref", new Writer().Full(0, 0).U32(1).Box("url ", new Writer().Full(0, 1)));
        // Display flags, alignment, colours, box and font: all plain, as nothing is drawn.
        var entry = new Writer().Zero(6).U16(1).U32(0).U32(1).Zero(6).Zero(8).Zero(8).U16(0).U16(0).U8(0).U16(0).Zero(6).U8(0);
        var stsd = new Writer().Full(0, 0).U32(1).Box("text", entry);
        var stts = new Writer().Full(0, 0).U32((uint)durations.Count);
        foreach (var d in durations) stts.U32(1).U32(d);
        var stsc = new Writer().Full(0, 0).U32(1).U32(1).U32((uint)sizes.Count).U32(1);
        var stsz = new Writer().Full(0, 0).U32(0).U32((uint)sizes.Count);
        foreach (var s in sizes) stsz.U32(s);
        var co64 = new Writer().Full(0, 0).U32(1).U64((ulong)textAt);
        var stbl = new Writer().Box("stsd", stsd).Box("stts", stts).Box("stsc", stsc).Box("stsz", stsz).Box("co64", co64);
        var minf = new Writer().Box("gmhd", gmhd).Box("dinf", dinf).Box("stbl", stbl);
        var mdia = new Writer().Box("mdhd", mdhd).Box("hdlr", hdlr).Box("minf", minf);
        return new Writer().Box("trak", new Writer().Box("tkhd", tkhd).Box("mdia", mdia)).ToArray();
    }

    /// <summary>
    /// The new movie header and the captions go after the file's end; only then does the old header become free space,
    /// so a file cut short (a full disk, say) is put back as it was and still plays.
    /// </summary>
    private static void AddInPlace(string path, long length, long moovAt, byte[] moov, int insertAt, byte[] trak, byte[] samples)
    {
        using var fs = Storage.ResilientIO.Run(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None), Storage.ResilientIO.PatientAttempts);
        try
        {
            fs.Position = length;
            fs.Write(moov.AsSpan(0, insertAt));
            fs.Write(trak);
            fs.Write(moov.AsSpan(insertAt));
            Span<byte> mdat = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(mdat, (uint)(8 + samples.Length));
            "mdat"u8.CopyTo(mdat[4..]);
            fs.Write(mdat);
            fs.Write(samples);
            fs.Flush(flushToDisk: true);
        }
        catch
        {
            try { fs.SetLength(length); } catch (IOException) { }
            throw;
        }
        fs.Position = moovAt + 4;
        fs.Write("free"u8);
        fs.Flush(flushToDisk: true);
    }

    /// <summary>Where the movie header ("moov") is among the file's top-level boxes.</summary>
    internal static (long At, int Size) FindMoov(string path, long length)
    {
        using var fs = File.OpenRead(path);
        var head = new byte[16];
        long at = 0;
        while (at + 8 <= length)
        {
            fs.Position = at;
            fs.ReadExactly(head, 0, (int)Math.Min(16, length - at));
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1) size = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
            else if (size == 0) size = length - at;
            if (size < 8 || at + size > length) throw new InvalidDataException("This is not a complete MP4 file.");
            if (head.AsSpan(4, 4).SequenceEqual("moov"u8))
            {
                if (size > int.MaxValue / 2) throw new InvalidDataException("The movie header is too large.");
                return (at, (int)size);
            }
            at += size;
        }
        throw new InvalidDataException("This MP4 file has no movie header.");
    }

    internal static (int Size, string Type) Header(byte[] b, int at, int end)
    {
        if (at + 8 > end) throw new InvalidDataException("A box in the movie header is cut short.");
        long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
        if (size == 0) size = end - at;
        if (size < 8 || at + size > end) throw new InvalidDataException("A box in the movie header has a wrong size.");
        return ((int)size, Encoding.ASCII.GetString(b, at + 4, 4));
    }

    /// <summary>Visits every box under [start, end), descending into the containers that lead to the sample tables.</summary>
    private static void Walk(byte[] b, int start, int end, Action<string, int, int> visit)
    {
        for (int at = start; at < end;)
        {
            var (size, type) = Header(b, at, end);
            visit(type, at, size);
            if (type is "trak" or "mdia" or "minf" or "stbl") Walk(b, at + 8, at + size, visit);
            at += size;
        }
    }

    private static (uint Timescale, int NextTrackAt) MovieHeader(byte[] moov)
    {
        (uint, int)? found = null;
        Walk(moov, 8, moov.Length, (type, at, _) =>
        {
            if (type != "mvhd" || found is not null) return;
            int p = at + 8;
            bool v1 = moov[p] == 1;
            uint timescale = BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(p + (v1 ? 20 : 12)));
            found = (timescale == 0 ? 1000u : timescale, p + (v1 ? 108 : 96));
        });
        return found ?? throw new InvalidDataException("The movie header has no timing.");
    }

    private static uint HighestTrackId(byte[] moov)
    {
        uint highest = 0;
        Walk(moov, 8, moov.Length, (type, at, _) =>
        {
            if (type != "tkhd") return;
            int p = at + 8;
            highest = Math.Max(highest, BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(p + (moov[p] == 1 ? 20 : 12))));
        });
        return highest;
    }

    /// <summary>The picture's size (16.16 fixed point) from the first track that has one.</summary>
    private static (uint Width, uint Height) PictureSize(byte[] moov)
    {
        (uint, uint) size = (0, 0);
        Walk(moov, 8, moov.Length, (type, at, _) =>
        {
            if (type != "tkhd" || size.Item1 != 0) return;
            int p = at + 8 + (moov[at + 8] == 1 ? 88 : 76);
            size = (BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(p)), BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(p + 4)));
        });
        return size;
    }

    /// <summary>Moves every chunk offset that points past the movie header's start by <paramref name="delta"/>.</summary>
    internal static void ShiftChunkOffsets(byte[] b, int start, int end, long moovAt, int delta)
    {
        Walk(b, start, end, (type, at, _) =>
        {
            if (type is not ("stco" or "co64")) return;
            int p = at + 12;
            uint count = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p));
            p += 4;
            for (uint i = 0; i < count; i++)
            {
                if (type == "stco")
                {
                    long offset = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p));
                    if (offset >= moovAt) offset += delta;
                    if (offset > uint.MaxValue) throw new InvalidDataException("The file is too large for its chunk table.");
                    BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p), (uint)offset);
                    p += 4;
                }
                else
                {
                    ulong offset = BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(p));
                    if (offset >= (ulong)moovAt) offset += (ulong)delta;
                    BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(p), offset);
                    p += 8;
                }
            }
        });
    }

    /// <summary>One sample per cue (a 16-bit length, then UTF-8 text), with empty samples for the gaps; times in ms.</summary>
    private static (byte[] Data, List<uint> Sizes, List<uint> Durations) Samples(IReadOnlyList<Cue> cues)
    {
        var data = new MemoryStream();
        var sizes = new List<uint>();
        var durations = new List<uint>();
        long cursor = 0;
        void Add(string text, long until)
        {
            if (until <= cursor) return;
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > ushort.MaxValue) bytes = bytes[..ushort.MaxValue];
            Span<byte> len = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)bytes.Length);
            data.Write(len);
            data.Write(bytes);
            sizes.Add((uint)(2 + bytes.Length));
            durations.Add((uint)(until - cursor));
            cursor = until;
        }
        foreach (var c in cues.OrderBy(c => c.Start))
        {
            long start = (long)Math.Round(c.Start * 1000), end = (long)Math.Round(c.End * 1000);
            Add("", start);
            Add(c.Text, end);
        }
        return (data.ToArray(), sizes, durations);
    }

    private static byte[] Track(uint id, long textAt, uint movieDuration, uint width, uint height, bool show, string language,
        List<uint> sizes, List<uint> durations, string name)
    {
        uint mediaDuration = (uint)Math.Min(uint.MaxValue, durations.Sum(d => (long)d));
        var tkhd = new Writer().Full(0, show ? 3u : 2u).U32(0).U32(0).U32(id).U32(0).U32(movieDuration).Zero(8)
            .U16(0).U16(0).U16(0).U16(0).Matrix().U32(width).U32(height);
        var mdhd = new Writer().Full(0, 0).U32(0).U32(0).U32(1000).U32(mediaDuration).U16(Language(language)).U16(0);
        var hdlr = new Writer().Full(0, 0).U32(0).Ascii("sbtl").Zero(12).Bytes(Encoding.UTF8.GetBytes(name)).Zero(1);
        var nmhd = new Writer().Full(0, 0);
        var dinf = new Writer().Box("dref", new Writer().Full(0, 0).U32(1).Box("url ", new Writer().Full(0, 1)));

        var ftab = new Writer().U16(1).U16(1).U8(4).Ascii("Sans");
        var entry = new Writer().Zero(6).U16(1)       // reserved, data reference 1
            .U32(0)                                     // display flags
            .U8(1).U8(0xFF)                             // centred, at the bottom
            .U32(0)                                     // no background
            .U16(0).U16(0).U16((ushort)(height >> 16)).U16((ushort)(width >> 16))   // text box
            .U16(0).U16(0).U16(1).U8(0).U8(0x12).U32(0xFFFFFFFF)                   // default style: white
            .Box("ftab", ftab);
        var stsd = new Writer().Full(0, 0).U32(1).Box("tx3g", entry);
        var stts = new Writer().Full(0, 0).U32((uint)durations.Count);
        foreach (var d in durations) stts.U32(1).U32(d);
        var stsc = new Writer().Full(0, 0).U32(1).U32(1).U32((uint)sizes.Count).U32(1);
        var stsz = new Writer().Full(0, 0).U32(0).U32((uint)sizes.Count);
        foreach (var s in sizes) stsz.U32(s);
        var co64 = new Writer().Full(0, 0).U32(1).U64((ulong)textAt);
        var stbl = new Writer().Box("stsd", stsd).Box("stts", stts).Box("stsc", stsc).Box("stsz", stsz).Box("co64", co64);

        var minf = new Writer().Box("nmhd", nmhd).Box("dinf", dinf).Box("stbl", stbl);
        var mdia = new Writer().Box("mdhd", mdhd).Box("hdlr", hdlr).Box("minf", minf);
        var trak = new Writer().Box("tkhd", tkhd).Box("mdia", mdia);
        return new Writer().Box("trak", trak).ToArray();
    }

    /// <summary>ISO 639-2 letters packed into 15 bits, as the media header keeps them.</summary>
    internal static ushort Language(string code)
    {
        code = (code is { Length: 3 } && code.All(char.IsAsciiLetterLower) ? code : "und");
        return (ushort)(((code[0] - 0x60) << 10) | ((code[1] - 0x60) << 5) | (code[2] - 0x60));
    }

    internal sealed class Writer
    {
        private readonly MemoryStream _s = new();
        public Writer U8(byte v) { _s.WriteByte(v); return this; }
        public Writer U16(ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); _s.Write(b); return this; }
        public Writer U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _s.Write(b); return this; }
        public Writer U64(ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); _s.Write(b); return this; }
        public Writer Zero(int n) { for (int i = 0; i < n; i++) _s.WriteByte(0); return this; }
        public Writer Ascii(string s) { _s.Write(Encoding.ASCII.GetBytes(s)); return this; }
        public Writer Bytes(ReadOnlySpan<byte> b) { _s.Write(b); return this; }
        public Writer Full(byte version, uint flags) => U32(((uint)version << 24) | (flags & 0xFFFFFF));
        public Writer Matrix() => U32(0x00010000).U32(0).U32(0).U32(0).U32(0x00010000).U32(0).U32(0).U32(0).U32(0x40000000);
        public Writer Box(string type, Writer body)
        {
            var payload = body.ToArray();
            U32((uint)(8 + payload.Length));
            _s.Write(Encoding.Latin1.GetBytes(type));
            _s.Write(payload);
            return this;
        }
        public byte[] ToArray() => _s.ToArray();
    }

    internal static void Copy(Stream src, Stream dst, long from, long count)
    {
        src.Position = from;
        var buffer = new byte[1 << 20];
        while (count > 0)
        {
            int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (n <= 0) throw new EndOfStreamException();
            dst.Write(buffer, 0, n);
            count -= n;
        }
    }
}
