using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// One track of an MP4 (picture, sound or text): the boxes that describe it, and where each sample is in the file, how
/// long it is and how long it lasts.
/// </summary>
public sealed class Mp4Track
{
    /// <summary>"vide" for the picture, "soun" for sound.</summary>
    public required string Handler { get; init; }
    public required uint Timescale { get; init; }
    /// <summary>The picture's width and height (16.16 fixed point), from the track header.</summary>
    internal uint Width { get; init; }
    internal uint Height { get; init; }
    internal ushort Language { get; init; }
    /// <summary>Boxes copied as they are into a joined file: the handler, the media header (vmhd or smhd), dinf and stsd.</summary>
    internal byte[] Hdlr { get; init; } = default!;
    internal byte[] MediaHeader { get; init; } = default!;
    internal byte[] Dinf { get; init; } = default!;
    internal byte[] Stsd { get; init; } = default!;
    internal long[] Offsets { get; init; } = default!;
    internal int[] Sizes { get; init; } = default!;
    internal int[] Durations { get; init; } = default!;
    /// <summary>Which samples playback can start at; null when every one can.</summary>
    internal bool[]? Sync { get; init; }
    /// <summary>How much later than its turn each sample is shown (composition offsets); null when none is.</summary>
    internal int[]? Shown { get; init; }
    /// <summary>Where the track starts playing in its own time (its edit list), in its timescale; 0 without one.</summary>
    internal long Start { get; init; }

    public int Count => Sizes.Length;
    public long Duration { get; init; }
    public double Seconds => Duration / (double)Timescale;
    public bool IsSync(int sample) => Sync is null || Sync[sample];
}

/// <summary>Two video pieces that cannot be joined as they are: their pictures are coded differently.</summary>
public sealed class Mp4MismatchException(string message) : Exception(message);

/// <summary>
/// Joins video pieces into one MP4 without coding the picture again: each piece is a stretch of the video, coded on its
/// own and starting with a whole picture, so their samples follow on from one another. The sound is added as a second
/// track, laid out beside the stretch of picture it plays with. The movie header goes first, so the video can start
/// playing before it has all arrived. Also reads an MP4's tracks back, for the sound-and-picture check.
/// </summary>
public static partial class Mp4Pieces
{
    /// <summary>Movie headers larger than this are not read: no video ClickTrail makes comes near it.</summary>
    private const long MaxHeader = 256L << 20;

    // ------------------------------------------------------------------ reading

    /// <summary>The tracks of the MP4 at <paramref name="path"/>, with their samples. Throws <see cref="InvalidDataException"/> for a damaged file.</summary>
    /// <param name="pictureOnly">
    /// Only the picture's samples are listed; of the other tracks only what they are is told. Uncompressed sound, as cameras
    /// write it, has a sample for every moment: 170 million of them in an hour.
    /// </param>
    public static IReadOnlyList<Mp4Track> Read(string path, bool pictureOnly = false)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(fs, path, pictureOnly);
    }

    internal static IReadOnlyList<Mp4Track> Read(Stream fs, string path, bool pictureOnly = false) => Careful(path, () => Tracks(fs, path, pictureOnly));

    /// <summary>What is written to a disk is written in pages of this size.</summary>
    private const int Page = 4096;

    /// <summary>
    /// False when the end of a track's samples was never written. After a power cut a file can have its full length and a
    /// good header, and only zeros from one of its pages on. So the last page with samples is looked at as a whole: a few
    /// zeros at the end mean nothing, as some encoders fill up a picture with them.
    /// </summary>
    public static bool HasItsEnd(string path, Mp4Track track)
    {
        long end = 0;
        for (int i = 0; i < track.Count; i++) end = Math.Max(end, track.Offsets[i] + track.Sizes[i]);
        if (end == 0) return true;
        var page = new byte[(end - 1) % Page + 1];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        fs.Position = end - page.Length;
        fs.ReadExactly(page);
        return page.AsSpan().ContainsAnyExcept((byte)0);
    }

    /// <summary>Reads lists that may be damaged: whatever a wrong number in them leads to, it is said that the file is damaged.</summary>
    private static T Careful<T>(string path, Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException) { throw Damaged(path, "its lists of samples are damaged"); }
    }

    /// <summary>
    /// How many moments a second a video has in which some have no picture of their own, as the one before is still seen: each picture
    /// begins at one of them. Null when its pictures come evenly, when they keep to no such moments, and for a file that cannot be read.
    /// </summary>
    public static double? MomentsOf(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Careful(path, () => Moments(Header(fs, path)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    private static double? Moments(byte[] m)
    {
        foreach (var (type, start, end) in Boxes(m, 0, m.Length))
        {
            if (type != "trak" || Find(m, start, end, "mdia") is not { } mdia || Find(m, mdia.Start, mdia.End, "hdlr") is not { } hdlr || Encoding.ASCII.GetString(m, hdlr.Start + 8, 4) != "vide") continue;
            if (Find(m, mdia.Start, mdia.End, "mdhd") is not { } mdhd || Find(m, mdia.Start, mdia.End, "minf") is not { } minf
                || Find(m, minf.Start, minf.End, "stbl") is not { } stbl || Find(m, stbl.Start, stbl.End, "stts") is not { } stts) return null;
            // Stretches of samples that last equally long and are seen equally long after they are decoded.
            var ctts = Find(m, stbl.Start, stbl.End, "ctts");
            int Entries((int Start, int End) list) => (int)Math.Min(U32(m, list.Start + 4), (list.End - list.Start - 8) / 8);
            var (lasting, moved) = (Entries(stts), ctts is { } list ? Entries(list) : 0);
            var (count, decoded, first, last, step) = (0L, 0L, long.MaxValue, long.MinValue, 0L);
            long restLasting = 0, restMoved = 0, lasts = 0, later = 0;
            for (int e = 0, c = 0; ;)
            {
                for (; restLasting == 0 && e < lasting; e++) (restLasting, lasts) = (U32(m, stts.Start + 8 + 8 * e), U32(m, stts.Start + 12 + 8 * e));
                for (; restMoved == 0 && c < moved; c++) (restMoved, later) = (U32(m, ctts!.Value.Start + 8 + 8 * c), (int)U32(m, ctts.Value.Start + 12 + 8 * c));
                if (restLasting == 0 || moved > 0 && restMoved == 0) break;
                long many = moved > 0 ? Math.Min(restLasting, restMoved) : restLasting, seen = decoded + later;
                if (count == 0) first = last = seen;
                Common(seen - first);
                if (many > 1) Common(lasts);
                (first, last) = (Math.Min(first, seen), Math.Max(last, seen + (many - 1) * lasts));
                (count, decoded, restLasting, restMoved) = (count + many, decoded + many * lasts, restLasting - many, moved > 0 ? restMoved - many : 0);
            }
            void Common(long other) { for (long rest = Math.Abs(other); rest != 0;) (step, rest) = (rest, step % rest); }
            // As many pictures as moments: none is missing.
            if (step == 0 || (last - first) / step + 1 <= count) return null;
            uint timescale = U32(m, mdhd.Start + (m[mdhd.Start] == 1 ? 20 : 12));
            return timescale / (double)step is var rate and <= 240 ? rate : null;
        }
        return null;
    }

    private static List<Mp4Track> Tracks(Stream fs, string path, bool pictureOnly)
    {
        var moov = Header(fs, path);
        var tracks = new List<Mp4Track>();
        foreach (var (type, start, end) in Boxes(moov, 0, moov.Length))
            if (type == "trak") tracks.Add(Track(moov, start, end, fs.Length, path, pictureOnly));
        return tracks;
    }

    /// <summary>The header of an ordinary file, with the lists of its samples.</summary>
    private static byte[] Header(Stream fs, string path)
    {
        long length = fs.Length, at = 0;
        byte[]? moov = null;
        bool data = false;
        Span<byte> head = stackalloc byte[16];
        while (at + 8 <= length)
        {
            fs.Position = at;
            fs.ReadExactly(head[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            string type = Encoding.ASCII.GetString(head.Slice(4, 4));
            int header = 8;
            if (size == 1)
            {
                fs.ReadExactly(head.Slice(8, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head[8..]);
                header = 16;
            }
            else if (size == 0) size = length - at;
            if (size < header || at + size > length) throw Damaged(path, $"the box \"{type}\" runs past the end of the file");
            if (type == "moov")
            {
                if (size - header > MaxHeader) throw Damaged(path, "its movie header is too large");
                moov = new byte[size - header];
                fs.ReadExactly(moov);
            }
            else if (type == "mdat") data = true;
            else if (type == "moof") throw Damaged(path, "it is made of fragments");
            at += size;
        }
        if (moov is null) throw Damaged(path, "it has no movie header (it may not have been finished)");
        if (!data) throw Damaged(path, "it has no samples");
        return moov;
    }

    private static InvalidDataException Damaged(string path, string why) =>
        new($"The video file \"{Path.GetFileName(path)}\" cannot be used: {why}.");

    /// <summary>The boxes directly inside [start, end): their type and the range of their contents.</summary>
    private static IEnumerable<(string Type, int Start, int End)> Boxes(byte[] b, int start, int end)
    {
        int at = start;
        while (at + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
            string type = Encoding.ASCII.GetString(b, at + 4, 4);
            int header = 8;
            if (size == 1)
            {
                if (at + 16 > end) yield break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(at + 8));
                header = 16;
            }
            else if (size == 0) size = end - at;
            if (size < header || at + size > end) throw new InvalidDataException($"The box \"{type}\" in the movie header runs past its end.");
            yield return (type, at + header, (int)(at + size));
            at += (int)size;
        }
    }

    private static (int Start, int End)? Find(byte[] b, int start, int end, string type)
    {
        foreach (var (t, s, e) in Boxes(b, start, end))
            if (t == type) return (s, e);
        return null;
    }

    private static byte[] WholeBox(byte[] b, (int Start, int End) contents, string type)
    {
        var box = new byte[contents.End - contents.Start + 8];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type, box.AsSpan(4));
        b.AsSpan(contents.Start, contents.End - contents.Start).CopyTo(box.AsSpan(8));
        return box;
    }

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
    private static ulong U64(byte[] b, int at) => BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(at));

    private static Mp4Track Track(byte[] m, int start, int end, long fileLength, string path, bool pictureOnly = false)
    {
        var tkhd = Find(m, start, end, "tkhd") ?? throw Damaged(path, "a track has no header");
        var mdia = Find(m, start, end, "mdia") ?? throw Damaged(path, "a track has no media");
        var mdhd = Find(m, mdia.Start, mdia.End, "mdhd") ?? throw Damaged(path, "a track has no media header");
        var hdlr = Find(m, mdia.Start, mdia.End, "hdlr") ?? throw Damaged(path, "a track has no handler");
        var minf = Find(m, mdia.Start, mdia.End, "minf") ?? throw Damaged(path, "a track has no media information");
        var stbl = Find(m, minf.Start, minf.End, "stbl") ?? throw Damaged(path, "a track has no sample tables");
        var mediaHeader = Find(m, minf.Start, minf.End, "vmhd") is { } v ? WholeBox(m, v, "vmhd")
            : Find(m, minf.Start, minf.End, "smhd") is { } s ? WholeBox(m, s, "smhd")
            : Find(m, minf.Start, minf.End, "nmhd") is { } nm ? WholeBox(m, nm, "nmhd")
            : Find(m, minf.Start, minf.End, "sthd") is { } st ? WholeBox(m, st, "sthd") : Array.Empty<byte>();
        var dinf = Find(m, minf.Start, minf.End, "dinf") is { } d ? WholeBox(m, d, "dinf") : Array.Empty<byte>();

        bool v1 = m[mdhd.Start] == 1;
        uint timescale = U32(m, mdhd.Start + (v1 ? 20 : 12));
        ushort language = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(mdhd.Start + (v1 ? 32 : 20)));
        if (timescale == 0) throw Damaged(path, "a track has no timescale");
        uint width = U32(m, tkhd.End - 8), height = U32(m, tkhd.End - 4);
        string handler = Encoding.ASCII.GetString(m, hdlr.Start + 8, 4);
        if (pictureOnly && handler != "vide")
            return new Mp4Track
            {
                Handler = handler, Timescale = timescale, Width = width, Height = height, Language = language,
                Hdlr = WholeBox(m, hdlr, "hdlr"), MediaHeader = mediaHeader, Dinf = dinf, Stsd = Array.Empty<byte>(),
                Offsets = Array.Empty<long>(), Sizes = Array.Empty<int>(), Durations = Array.Empty<int>(),
            };

        // Edit list: where the track starts playing in its own time (only the first entry that plays something).
        long startAt = 0;
        if (Find(m, start, end, "edts") is { } edts && Find(m, edts.Start, edts.End, "elst") is { } elst)
        {
            bool e1 = m[elst.Start] == 1;
            int count = (int)U32(m, elst.Start + 4), entry = elst.Start + 8, size = e1 ? 20 : 12;
            for (int i = 0; i < count && entry + size <= elst.End; i++, entry += size)
            {
                long media = e1 ? (long)U64(m, entry + 8) : (int)U32(m, entry + 4);
                if (media >= 0) { startAt = media; break; }
            }
        }

        var stsd = Find(m, stbl.Start, stbl.End, "stsd") ?? throw Damaged(path, "a track has no sample description");
        var stts = Find(m, stbl.Start, stbl.End, "stts") ?? throw Damaged(path, "a track has no sample times");
        var stsz = Find(m, stbl.Start, stbl.End, "stsz") ?? throw Damaged(path, "a track has no sample sizes");
        var stsc = Find(m, stbl.Start, stbl.End, "stsc") ?? throw Damaged(path, "a track has no chunk table");
        var stco = Find(m, stbl.Start, stbl.End, "stco");
        var co64 = Find(m, stbl.Start, stbl.End, "co64");
        if (stco is null && co64 is null) throw Damaged(path, "a track has no chunk offsets");

        int count1 = (int)U32(m, stsz.Start + 8);
        uint fixedSize = U32(m, stsz.Start + 4);
        if (count1 < 0 || (fixedSize == 0 && stsz.Start + 12 + 4L * count1 > stsz.End)) throw Damaged(path, "its sample sizes are cut short");
        // Before room is made for them: one wrong number would ask for gigabytes.
        if (fixedSize * (long)count1 > fileLength) throw Damaged(path, "it says that it has more samples than fit in it");
        var sizes = new int[count1];
        for (int i = 0; i < count1; i++) sizes[i] = (int)(fixedSize != 0 ? fixedSize : U32(m, stsz.Start + 12 + 4 * i));

        var durations = new int[count1];
        {
            int entries = (int)U32(m, stts.Start + 4), k = 0;
            for (int e = 0; e < entries; e++)
            {
                int at = stts.Start + 8 + 8 * e;
                if (at + 8 > stts.End) throw Damaged(path, "its sample times are cut short");
                uint n = U32(m, at), delta = U32(m, at + 4);
                for (uint j = 0; j < n && k < count1; j++) durations[k++] = (int)delta;
            }
            if (k != count1) throw Damaged(path, "its sample times do not cover every sample");
        }

        int[]? shown = null;
        if (Find(m, stbl.Start, stbl.End, "ctts") is { } ctts)
        {
            shown = new int[count1];
            int entries = (int)U32(m, ctts.Start + 4), k = 0;
            bool any = false;
            for (int e = 0; e < entries; e++)
            {
                int at = ctts.Start + 8 + 8 * e;
                if (at + 8 > ctts.End) throw Damaged(path, "its display times are cut short");
                uint n = U32(m, at);
                int offset = (int)U32(m, at + 4);
                any |= offset != 0;
                for (uint j = 0; j < n && k < count1; j++) shown[k++] = offset;
            }
            if (!any) shown = null;
        }

        bool[]? sync = null;
        if (Find(m, stbl.Start, stbl.End, "stss") is { } stss)
        {
            sync = new bool[count1];
            int entries = (int)U32(m, stss.Start + 4);
            for (int e = 0; e < entries; e++)
            {
                int at = stss.Start + 8 + 4 * e;
                if (at + 4 > stss.End) throw Damaged(path, "its list of whole pictures is cut short");
                uint number = U32(m, at);
                if (number >= 1 && number <= count1) sync[number - 1] = true;
            }
        }

        // Chunk offsets, then each sample's place: the samples of a chunk follow one another.
        var list = co64 ?? stco!.Value;
        int wide = co64 is null ? 4 : 8, many = (int)U32(m, list.Start + 4);
        if (many < 0 || list.Start + 8 + (long)wide * many > list.End) throw Damaged(path, "its list of chunks is cut short");
        var chunks = new long[many];
        for (int i = 0; i < many; i++) chunks[i] = wide == 8 ? (long)U64(m, list.Start + 8 + 8 * i) : U32(m, list.Start + 8 + 4 * i);
        var offsets = new long[count1];
        {
            int entries = (int)U32(m, stsc.Start + 4), sample = 0;
            for (int e = 0; e < entries; e++)
            {
                int at = stsc.Start + 8 + 12 * e;
                if (at + 12 > stsc.End) throw Damaged(path, "its chunk table is cut short");
                int first = (int)U32(m, at) - 1, per = (int)U32(m, at + 4);
                int last = e + 1 < entries ? (int)U32(m, at + 12) - 1 : chunks.Length;
                for (int chunk = first; chunk < last && chunk < chunks.Length; chunk++)
                {
                    long offset = chunks[chunk];
                    for (int j = 0; j < per && sample < count1; j++)
                    {
                        offsets[sample] = offset;
                        offset += sizes[sample++];
                    }
                }
            }
            if (sample != count1) throw Damaged(path, "its chunk table does not cover every sample");
        }
        for (int i = 0; i < count1; i++)
            if (offsets[i] < 0 || offsets[i] + sizes[i] > fileLength) throw Damaged(path, "a sample lies past the end of the file");

        long duration = 0;
        foreach (var x in durations) duration += x;
        return new Mp4Track
        {
            Handler = handler, Timescale = timescale, Width = width, Height = height, Language = language,
            Hdlr = WholeBox(m, hdlr, "hdlr"), MediaHeader = mediaHeader, Dinf = dinf, Stsd = WholeBox(m, stsd, "stsd"),
            Offsets = offsets, Sizes = sizes, Durations = durations, Sync = sync, Shown = shown, Start = startAt, Duration = duration,
        };
    }

    /// <summary>
    /// Adds the sound of <paramref name="m4a"/> to the MP4 at <paramref name="mp4"/> as one more sound track, in
    /// <paramref name="language"/> (three letters) and called <paramref name="name"/> ("Français", "Audio description").
    /// It is in the same group as the movie's own sound, so players offer one or the other, and it is off until chosen.
    /// The movie's own tracks are kept as they are.
    /// </summary>
    public static void AddSound(string mp4, string m4a, string language, string name)
    {
        var source = Only(Read(m4a), "soun", m4a);
        if (source.Count == 0) throw new InvalidDataException($"\"{Path.GetFileName(m4a)}\" has no sound in it.");
        long total = 0;
        for (int s = 0; s < source.Count; s++) total += source.Sizes[s];
        if (total > int.MaxValue / 2) throw new InvalidDataException("The sound track is too long to add.");
        var data = new byte[total];
        using (var fs = new FileStream(m4a, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            int at = 0;
            for (int s = 0; s < source.Count; s++)
            {
                fs.Position = source.Offsets[s];
                fs.ReadExactly(data, at, source.Sizes[s]);
                at += source.Sizes[s];
            }
        }
        // Its own name and language; the rest of how it is described (its coding) is copied as it is.
        var named = new Mp4Track
        {
            Handler = source.Handler, Timescale = source.Timescale, Language = Mp4Captions.Language(language),
            Hdlr = Box("hdlr", w => { w.U32(0); w.U32(0); w.Ascii("soun"); w.Zeros(12); w.Bytes(Encoding.UTF8.GetBytes(name)); w.Zeros(1); }),
            MediaHeader = source.MediaHeader, Dinf = source.Dinf, Stsd = source.Stsd, Offsets = source.Offsets, Sizes = source.Sizes,
            Durations = source.Durations, Sync = source.Sync, Shown = source.Shown, Start = source.Start, Duration = source.Duration,
        };
        Mp4Captions.AddTrack(mp4, data, "sound", (id, movieScale, _, dataAt) =>
        {
            // About a second of sound to a chunk, one after another from where the samples start.
            const int PerChunk = 48;
            var chunks = new List<(Run Run, long At)>();
            long at = dataAt;
            for (int from = 0; from < named.Count; from += PerChunk)
            {
                int to = Math.Min(named.Count, from + PerChunk);
                chunks.Add((new Run(0, m4a, named, from, to), at));
                for (int s = from; s < to; s++) at += named.Sizes[s];
            }
            return TrackBox(id, named, named.Duration, movieScale, chunks, enabled: false);
        });
    }

    private static Mp4Track Only(IReadOnlyList<Mp4Track> tracks, string handler, string path) =>
        tracks.SingleOrDefault(t => t.Handler == handler)
        ?? throw new InvalidDataException($"\"{Path.GetFileName(path)}\" has no {(handler == "vide" ? "picture" : "sound")} track.");

    /// <summary>The bytes the picture of a file takes: its samples, and their places in the tables of the file.</summary>
    public static long PictureBytes(string path)
    {
        var video = Only(Read(path), "vide", path);
        return video.Sizes.Sum(s => (long)s) + 5L * video.Count;
    }

    /// <summary>Whether the pictures of two files are coded in one way, so that they can be joined.</summary>
    public static bool CodedAlike(string path, string other) => Alike(Only(Read(path), "vide", path), Only(Read(other), "vide", other));

    private static bool Alike(Mp4Track a, Mp4Track b) => a.Timescale == b.Timescale && a.Stsd.AsSpan().SequenceEqual(b.Stsd);

    // ------------------------------------------------------------------ joining

    /// <summary>
    /// Writes one MP4 to <paramref name="output"/>: the picture of <paramref name="pieces"/> (in order) and the sound of
    /// <paramref name="sound"/> (an .m4a), if any. Throws <see cref="Mp4MismatchException"/> when the pieces' pictures
    /// are coded differently and so cannot be joined.
    /// </summary>
    public static void Join(Stream output, IReadOnlyList<string> pieces, string? sound)
    {
        if (pieces.Count == 0) throw new ArgumentException("There are no pieces to join.", nameof(pieces));
        var videos = pieces.Select(p => Only(Read(p), "vide", p)).ToList();
        var first = videos[0];
        for (int i = 1; i < videos.Count; i++)
            if (!Alike(videos[i], first))
                throw new Mp4MismatchException($"Piece {i + 1} of the video was coded differently from the first.");
        var audio = sound is null ? null : Only(Read(sound), "soun", sound);

        // Each stretch of picture, then the sound that plays with it.
        var runs = new List<Run>();
        int fromAudio = 0;
        long videoTime = 0;
        for (int i = 0; i < videos.Count; i++)
        {
            runs.Add(new Run(0, pieces[i], videos[i], 0, videos[i].Count));
            videoTime += videos[i].Duration;
            if (audio is null) continue;
            int to = i == videos.Count - 1 ? audio.Count : SamplesBefore(audio, fromAudio, videoTime / (double)first.Timescale);
            if (to > fromAudio) runs.Add(new Run(1, sound!, audio, fromAudio, to));
            fromAudio = to;
        }
        Start(output, videos, audio, runs);
        Samples(output, runs);
    }

    /// <summary>
    /// Writes an MP4 with one picture track, described as <paramref name="like"/> is: its samples are in
    /// <paramref name="data"/>, one after another.
    /// </summary>
    internal static void WritePicture(Stream output, Mp4Track like, MemoryStream data, long[] offsets, int[] sizes, int[] durations, bool[] sync)
    {
        long duration = 0;
        foreach (var d in durations) duration += d;
        var track = new Mp4Track
        {
            Handler = like.Handler, Timescale = like.Timescale, Width = like.Width, Height = like.Height, Language = like.Language,
            Hdlr = like.Hdlr, MediaHeader = like.MediaHeader, Dinf = like.Dinf, Stsd = like.Stsd,
            Offsets = offsets, Sizes = sizes, Durations = durations, Sync = sync, Start = like.Start, Duration = duration,
        };
        Start(output, new List<Mp4Track> { track }, null, new List<Run> { new(0, "", track, 0, track.Count) });
        data.WriteTo(output);
    }

    /// <summary>Writes everything before the samples: the file type, the movie header, and the start of the samples' box.</summary>
    private static void Start(Stream output, List<Mp4Track> videos, Mp4Track? audio, List<Run> runs)
    {
        var ftyp = Box("ftyp", w => { w.Ascii("mp42"); w.U32(0); w.Ascii("mp42"); w.Ascii("mp41"); w.Ascii("isom"); });
        // The movie header's size does not depend on the offsets in it (they are all 64-bit): made once to measure it.
        var moov = Movie(videos, audio, runs, 0);
        long dataStart = ftyp.Length + moov.Length + 16;
        moov = Movie(videos, audio, runs, dataStart);
        long dataLength = runs.Sum(r => r.Bytes);

        output.Write(ftyp);
        output.Write(moov);
        Span<byte> mdat = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(mdat, 1);
        Encoding.ASCII.GetBytes("mdat", mdat[4..]);
        BinaryPrimitives.WriteUInt64BigEndian(mdat[8..], (ulong)(dataLength + 16));
        output.Write(mdat);
    }

    /// <summary>Copies the samples of <paramref name="runs"/>, in order, from the files they are in.</summary>
    private static void Samples(Stream output, List<Run> runs)
    {
        var buffer = new byte[1 << 20];
        var open = new Dictionary<string, FileStream>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var run in runs)
            {
                if (!open.TryGetValue(run.File, out var src))
                    open[run.File] = src = new FileStream(run.File, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
                // Samples that lie one after another in the source are copied in one go.
                int s = run.From;
                while (s < run.To)
                {
                    long from = run.Track.Offsets[s], length = run.Track.Sizes[s];
                    int next = s + 1;
                    while (next < run.To && run.Track.Offsets[next] == from + length) length += run.Track.Sizes[next++];
                    Copy(src, output, from, length, buffer);
                    s = next;
                }
            }
        }
        finally
        {
            foreach (var f in open.Values) f.Dispose();
        }
    }

    /// <summary>The samples of one track from one file that lie together in the joined file (one chunk).</summary>
    private sealed record Run(int TrackIndex, string File, Mp4Track Track, int From, int To)
    {
        public long Bytes { get; } = Enumerable.Range(From, To - From).Sum(i => (long)Track.Sizes[i]);
    }

    /// <summary>The first sample at or after <paramref name="from"/> that starts at or after <paramref name="seconds"/>.</summary>
    private static int SamplesBefore(Mp4Track track, int from, double seconds)
    {
        long limit = (long)Math.Round(seconds * track.Timescale), time = 0;
        for (int i = 0; i < from; i++) time += track.Durations[i];
        int s = from;
        while (s < track.Count && time < limit) time += track.Durations[s++];
        return s;
    }

    private static void Copy(FileStream src, Stream dst, long from, long count, byte[] buffer)
    {
        src.Position = from;
        while (count > 0)
        {
            int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (n <= 0) throw new EndOfStreamException("A video piece ended early while it was being joined.");
            dst.Write(buffer, 0, n);
            count -= n;
        }
    }

    private static byte[] Movie(List<Mp4Track> videos, Mp4Track? audio, List<Run> runs, long dataStart)
    {
        var video = videos[0];
        uint scale = video.Timescale;
        long videoDuration = videos.Sum(v => v.Duration);
        long audioDuration = audio?.Duration ?? 0;
        long movieDuration = Math.Max(videoDuration, audio is null ? 0 : audioDuration * scale / audio.Timescale);

        // Where each run lands in the joined file.
        var chunkAt = new long[runs.Count];
        long at = dataStart;
        for (int i = 0; i < runs.Count; i++) { chunkAt[i] = at; at += runs[i].Bytes; }

        var tracks = new List<byte[]>();
        tracks.Add(TrackBox(1, video, videoDuration, scale, runs.Select((r, i) => (r, chunkAt[i])).Where(x => x.r.TrackIndex == 0).ToList()));
        if (audio is not null)
            tracks.Add(TrackBox(2, audio, audioDuration, scale, runs.Select((r, i) => (r, chunkAt[i])).Where(x => x.r.TrackIndex == 1).ToList()));
        return Box("moov", w =>
        {
            w.Bytes(MovieHeader(scale, movieDuration, (uint)tracks.Count + 1));
            foreach (var t in tracks) w.Bytes(t);
        });
    }

    private static byte[] MovieHeader(uint timescale, long duration, uint nextTrack, bool wide = false) => Box("mvhd", w =>
    {
        bool v1 = wide || duration > uint.MaxValue;
        w.U32(v1 ? 0x01000000u : 0);
        if (v1) { w.U64(0); w.U64(0); w.U32(timescale); w.U64((ulong)duration); }
        else { w.U32(0); w.U32(0); w.U32(timescale); w.U32((uint)duration); }
        w.U32(0x00010000); // rate 1.0
        w.U16(0x0100);     // volume 1.0
        w.Zeros(10);
        Matrix(w);
        w.Zeros(24);
        w.U32(nextTrack);
    });

    private static void Matrix(Writer w)
    {
        foreach (var v in new uint[] { 0x00010000, 0, 0, 0, 0x00010000, 0, 0, 0, 0x40000000 }) w.U32(v);
    }

    /// <summary>A track of the joined file: its header, media header and sample tables made anew, the rest copied.</summary>
    private static byte[] TrackBox(uint id, Mp4Track source, long duration, uint movieScale, List<(Run Run, long At)> chunks, bool enabled = true)
    {
        long movieDuration = duration * movieScale / source.Timescale;
        bool picture = source.Handler == "vide";
        var tkhd = Box("tkhd", w =>
        {
            bool v1 = movieDuration > uint.MaxValue;
            w.U32((v1 ? 0x01000000u : 0) | (enabled ? 3u : 2u)); // (enabled,) in the movie
            if (v1) { w.U64(0); w.U64(0); w.U32(id); w.U32(0); w.U64((ulong)movieDuration); }
            else { w.U32(0); w.U32(0); w.U32(id); w.U32(0); w.U32((uint)movieDuration); }
            w.Zeros(8);
            w.U16(0);                        // layer
            w.U16((ushort)(picture ? 0 : 1)); // alternate group
            w.U16((ushort)(picture ? 0 : 0x0100));
            w.U16(0);
            Matrix(w);
            w.U32(picture ? source.Width : 0);
            w.U32(picture ? source.Height : 0);
        });
        var mdhd = Box("mdhd", w =>
        {
            bool v1 = duration > uint.MaxValue;
            w.U32(v1 ? 0x01000000u : 0);
            if (v1) { w.U64(0); w.U64(0); w.U32(source.Timescale); w.U64((ulong)duration); }
            else { w.U32(0); w.U32(0); w.U32(source.Timescale); w.U32((uint)duration); }
            w.U16(source.Language);
            w.U16(0);
        });
        var stbl = Box("stbl", w =>
        {
            w.Bytes(source.Stsd);
            var durations = new List<int>();
            var sizes = new List<int>();
            var shown = new List<int>();
            var sync = new List<uint>();
            bool anyShown = false, allSync = true;
            foreach (var (run, _) in chunks)
                for (int s = run.From; s < run.To; s++)
                {
                    durations.Add(run.Track.Durations[s]);
                    sizes.Add(run.Track.Sizes[s]);
                    int offset = run.Track.Shown?[s] ?? 0;
                    shown.Add(offset);
                    anyShown |= offset != 0;
                    if (run.Track.IsSync(s)) sync.Add((uint)sizes.Count);
                    else allSync = false;
                }
            w.Bytes(Box("stts", b => RunLength(b, durations)));
            if (anyShown) w.Bytes(Box("ctts", b => RunLength(b, shown)));
            if (!allSync) w.Bytes(Box("stss", b => { b.U32(0); b.U32((uint)sync.Count); foreach (var n in sync) b.U32(n); }));
            w.Bytes(Box("stsz", b =>
            {
                b.U32(0);
                bool same = sizes.Count > 0 && sizes.TrueForAll(x => x == sizes[0]);
                b.U32(same ? (uint)sizes[0] : 0);
                b.U32((uint)sizes.Count);
                if (!same) foreach (var x in sizes) b.U32((uint)x);
            }));
            w.Bytes(Box("stsc", b =>
            {
                var entries = new List<(uint First, uint Per)>();
                for (int c = 0; c < chunks.Count; c++)
                {
                    uint per = (uint)(chunks[c].Run.To - chunks[c].Run.From);
                    if (entries.Count == 0 || entries[^1].Per != per) entries.Add(((uint)c + 1, per));
                }
                b.U32(0);
                b.U32((uint)entries.Count);
                foreach (var (firstChunk, per) in entries) { b.U32(firstChunk); b.U32(per); b.U32(1); }
            }));
            w.Bytes(Box("co64", b => { b.U32(0); b.U32((uint)chunks.Count); foreach (var (_, chunkAt) in chunks) b.U64((ulong)chunkAt); }));
        });
        var minf = Box("minf", w =>
        {
            w.Bytes(source.MediaHeader);
            w.Bytes(source.Dinf.Length > 0 ? source.Dinf : SelfReference());
            w.Bytes(stbl);
        });
        var mdia = Box("mdia", w => { w.Bytes(mdhd); w.Bytes(source.Hdlr); w.Bytes(minf); });
        return Box("trak", w => { w.Bytes(tkhd); w.Bytes(mdia); });
    }

    /// <summary>A data reference saying the samples are in this same file.</summary>
    private static byte[] SelfReference() =>
        Box("dinf", w => w.Bytes(Box("dref", d => { d.U32(0); d.U32(1); d.Bytes(Box("url ", u => u.U32(1))); })));

    private static void RunLength(Writer w, List<int> values)
    {
        var entries = new List<(uint Count, int Value)>();
        foreach (var v in values)
        {
            if (entries.Count > 0 && entries[^1].Value == v) entries[^1] = (entries[^1].Count + 1, v);
            else entries.Add((1, v));
        }
        w.U32(0);
        w.U32((uint)entries.Count);
        foreach (var (count, value) in entries) { w.U32(count); w.U32((uint)value); }
    }

    // ------------------------------------------------------------------ checking

    /// <summary>
    /// Checks a finished video against what was made for it: every frame there and lasting as long as it should, the
    /// picture starting on a whole picture, and the sound as long as the sound track made (so sound and picture stay
    /// together to the end). Null when all is well; otherwise what is wrong, in a sentence.
    /// </summary>
    public static string? SyncProblem(string path, int frames, int fps, double? soundSeconds)
    {
        IReadOnlyList<Mp4Track> tracks;
        try { tracks = Read(path); }
        catch (InvalidDataException ex) { return ex.Message; }
        catch (EndOfStreamException) { return "The video file is cut short."; }
        var video = tracks.FirstOrDefault(t => t.Handler == "vide");
        if (video is null) return "The video has no picture.";
        if (video.Count != frames) return string.Create(CultureInfo.InvariantCulture, $"The video has {video.Count:N0} frames; it should have {frames:N0}.");
        double expected = frames / (double)fps, half = 0.5 / fps;
        if (Math.Abs(video.Seconds - expected) > half)
            return string.Create(CultureInfo.InvariantCulture, $"The picture lasts {video.Seconds:0.000} s; it should last {expected:0.000} s.");
        if (video.Count > 0 && !video.IsSync(0)) return "The video does not start with a whole picture.";
        var audio = tracks.FirstOrDefault(t => t.Handler == "soun");
        if (soundSeconds is { } want)
        {
            if (audio is null) return "The video has no sound, but a sound track was made for it.";
            // The sound coder pads its last block and adds a short lead-in: up to about 70 ms more, never less.
            if (audio.Seconds < want - 0.03 || audio.Seconds > want + 0.1)
                return string.Create(CultureInfo.InvariantCulture,
                    $"The sound lasts {audio.Seconds:0.000} s; it should last {want:0.000} s, so sound and picture would drift apart.");
        }
        if (audio is not null)
        {
            double apart = Math.Abs(audio.Start / (double)audio.Timescale - video.Start / (double)video.Timescale);
            if (apart > half)
                return string.Create(CultureInfo.InvariantCulture, $"The sound starts {apart * 1000:0} ms away from the picture.");
        }
        return null;
    }

    // ------------------------------------------------------------------ writing boxes

    internal static byte[] Box(string type, Action<Writer> body)
    {
        var w = new Writer();
        w.U32(0);
        w.Ascii(type);
        body(w);
        var bytes = w.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length);
        return bytes;
    }

    internal sealed class Writer
    {
        private readonly MemoryStream _s = new();
        public void U16(ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); _s.Write(b); }
        public void U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _s.Write(b); }
        public void U64(ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); _s.Write(b); }
        public void Ascii(string s) => _s.Write(Encoding.ASCII.GetBytes(s));
        public void Bytes(ReadOnlySpan<byte> b) => _s.Write(b);
        public void Zeros(int n) { for (int i = 0; i < n; i++) _s.WriteByte(0); }
        public long Length => _s.Length;
        public byte[] ToArray() => _s.ToArray();
    }

    // ------------------------------------------------------------------ a video that grows

    /// <summary>
    /// A video that can be watched while it is still being made: pieces are added at its end as they are finished, each
    /// as a fragment with its own stretch of sound, so a player shows everything finished when the file is opened.
    /// </summary>
    public sealed class Growing : IDisposable
    {
        private readonly FileStream _file;
        private readonly Mp4Track? _audio;
        private readonly string? _sound;
        private readonly uint _videoScale;
        private readonly byte[] _stsd;
        private long _videoTime, _audioTime;
        /// <summary>Where in the file the movie's length is written (in its header, and in the header for its fragments).</summary>
        private readonly long _movieLengthAt, _fragmentsLengthAt;
        private int _audioNext;
        private uint _sequence;

        /// <param name="firstPiece">The first piece: its picture's coding describes the whole video.</param>
        /// <param name="sound">The video's sound (.m4a), or null for none.</param>
        public Growing(string path, string firstPiece, string? sound)
        {
            var video = Only(Read(firstPiece), "vide", firstPiece);
            (_videoScale, _stsd) = (video.Timescale, video.Stsd);
            if (sound is not null) (_audio, _sound) = (Only(Read(sound), "soun", sound), sound);
            _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete);
            var ftyp = Box("ftyp", w => { w.Ascii("isom"); w.U32(0x200); w.Ascii("isom"); w.Ascii("iso6"); w.Ascii("mp41"); });
            var moov = Box("moov", w =>
            {
                w.Bytes(MovieHeader(_videoScale, 0, _audio is null ? 2u : 3u, wide: true));
                w.Bytes(EmptyTrack(1, video));
                if (_audio is not null) w.Bytes(EmptyTrack(2, _audio));
                w.Bytes(Box("mvex", x =>
                {
                    // The length so far, written again after every piece, so a player opening the file knows how long it is.
                    x.Bytes(Box("mehd", h => { h.U32(0x01000000); h.U64(0); }));
                    x.Bytes(Box("trex", t => { t.U32(0); t.U32(1); t.U32(1); t.U32(0); t.U32(0); t.U32(0); }));
                    if (_audio is not null) x.Bytes(Box("trex", t => { t.U32(0); t.U32(2); t.U32(1); t.U32(0); t.U32(0); t.U32(0); }));
                }));
            });
            // mvhd is the first box in moov: its 64-bit length follows the box header, version, and two 64-bit times and the timescale.
            _movieLengthAt = ftyp.Length + 8 + 8 + 4 + 8 + 8 + 4;
            _fragmentsLengthAt = ftyp.Length + moov.AsSpan().IndexOf("mehd"u8) + 4 + 4;
            _file.Write(ftyp);
            _file.Write(moov);
            _file.Flush();
        }

        /// <summary>Adds the next piece, with the sound that plays with it (the rest of the sound with the last piece).</summary>
        public void Add(string piece, bool last)
        {
            var video = Only(Read(piece), "vide", piece);
            if (video.Timescale != _videoScale || !video.Stsd.AsSpan().SequenceEqual(_stsd))
                throw new Mp4MismatchException("This piece of the video was coded differently from the first.");
            _videoTime += video.Duration;
            int audioFrom = _audioNext, audioTo = _audioNext;
            if (_audio is not null)
            {
                audioTo = last ? _audio.Count : SamplesBefore(_audio, _audioNext, _videoTime / (double)_videoScale);
                _audioNext = audioTo;
            }
            long videoBytes = video.Sizes.Sum(s => (long)s);
            long audioBytes = 0;
            for (int i = audioFrom; i < audioTo; i++) audioBytes += _audio!.Sizes[i];

            byte[] Fragment(int videoOffset, int audioOffset) => Box("moof", w =>
            {
                w.Bytes(Box("mfhd", m => { m.U32(0); m.U32(_sequence + 1); }));
                w.Bytes(Box("traf", t =>
                {
                    t.Bytes(Box("tfhd", h => { h.U32(0x020000); h.U32(1); }));
                    t.Bytes(Box("tfdt", h => { h.U32(0x01000000); h.U64((ulong)(_videoTime - video.Duration)); }));
                    bool shown = video.Shown is not null;
                    t.Bytes(Box("trun", r =>
                    {
                        r.U32((shown ? 0x01000000u : 0) | 0x000001 | 0x000100 | 0x000200 | 0x000400 | (shown ? 0x000800u : 0));
                        r.U32((uint)video.Count);
                        r.U32((uint)videoOffset);
                        for (int i = 0; i < video.Count; i++)
                        {
                            r.U32((uint)video.Durations[i]);
                            r.U32((uint)video.Sizes[i]);
                            r.U32(video.IsSync(i) ? 0x02000000u : 0x01010000u);
                            if (shown) r.U32((uint)video.Shown![i]);
                        }
                    }));
                }));
                if (_audio is not null && audioTo > audioFrom)
                    w.Bytes(Box("traf", t =>
                    {
                        t.Bytes(Box("tfhd", h => { h.U32(0x020000); h.U32(2); }));
                        t.Bytes(Box("tfdt", h => { h.U32(0x01000000); h.U64((ulong)_audioTime); }));
                        t.Bytes(Box("trun", r =>
                        {
                            r.U32(0x000001 | 0x000100 | 0x000200);
                            r.U32((uint)(audioTo - audioFrom));
                            r.U32((uint)audioOffset);
                            for (int i = audioFrom; i < audioTo; i++) { r.U32((uint)_audio.Durations[i]); r.U32((uint)_audio.Sizes[i]); }
                        }));
                    }));
            });
            // The fragment's size does not depend on the offsets in it: made once to measure, then with them.
            int moofLength = Fragment(0, 0).Length;
            var moof = Fragment(moofLength + 16, (int)(moofLength + 16 + videoBytes));
            _file.Write(moof);
            Span<byte> mdat = stackalloc byte[16];
            BinaryPrimitives.WriteUInt32BigEndian(mdat, 1);
            Encoding.ASCII.GetBytes("mdat", mdat[4..]);
            BinaryPrimitives.WriteUInt64BigEndian(mdat[8..], (ulong)(videoBytes + audioBytes + 16));
            _file.Write(mdat);
            var buffer = new byte[1 << 20];
            using (var src = new FileStream(piece, FileMode.Open, FileAccess.Read, FileShare.Read))
                for (int i = 0; i < video.Count; i++) Copy(src, _file, video.Offsets[i], video.Sizes[i], buffer);
            if (audioTo > audioFrom)
            {
                using var src = new FileStream(_sound!, FileMode.Open, FileAccess.Read, FileShare.Read);
                for (int i = audioFrom; i < audioTo; i++)
                {
                    Copy(src, _file, _audio!.Offsets[i], _audio.Sizes[i], buffer);
                    _audioTime += _audio.Durations[i];
                }
            }
            _file.Flush();
            _sequence++;
            // Only now, with the piece wholly written, does the file say it is longer.
            Span<byte> length = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(length, (ulong)_videoTime);
            long end = _file.Position;
            _file.Position = _movieLengthAt;
            _file.Write(length);
            _file.Position = _fragmentsLengthAt;
            _file.Write(length);
            _file.Position = end;
            _file.Flush();
        }

        private static byte[] EmptyTrack(uint id, Mp4Track source)
        {
            bool picture = source.Handler == "vide";
            var tkhd = Box("tkhd", w =>
            {
                w.U32(3); w.U32(0); w.U32(0); w.U32(id); w.U32(0); w.U32(0);
                w.Zeros(8); w.U16(0); w.U16((ushort)(picture ? 0 : 1)); w.U16((ushort)(picture ? 0 : 0x0100)); w.U16(0);
                Matrix(w);
                w.U32(picture ? source.Width : 0); w.U32(picture ? source.Height : 0);
            });
            var mdhd = Box("mdhd", w => { w.U32(0); w.U32(0); w.U32(0); w.U32(source.Timescale); w.U32(0); w.U16(source.Language); w.U16(0); });
            var stbl = Box("stbl", w =>
            {
                w.Bytes(source.Stsd);
                w.Bytes(Box("stts", b => { b.U32(0); b.U32(0); }));
                w.Bytes(Box("stsc", b => { b.U32(0); b.U32(0); }));
                w.Bytes(Box("stsz", b => { b.U32(0); b.U32(0); b.U32(0); }));
                w.Bytes(Box("stco", b => { b.U32(0); b.U32(0); }));
            });
            var minf = Box("minf", w => { w.Bytes(source.MediaHeader); w.Bytes(source.Dinf.Length > 0 ? source.Dinf : SelfReference()); w.Bytes(stbl); });
            var mdia = Box("mdia", w => { w.Bytes(mdhd); w.Bytes(source.Hdlr); w.Bytes(minf); });
            return Box("trak", w => { w.Bytes(tkhd); w.Bytes(mdia); });
        }

        public void Dispose() => _file.Dispose();
    }
}
