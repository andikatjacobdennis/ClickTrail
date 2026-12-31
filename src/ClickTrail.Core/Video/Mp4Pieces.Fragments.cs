using System.Buffers.Binary;
using System.Text;

namespace ClickTrail.Core.Video;

public static partial class Mp4Pieces
{
    /// <summary>What a sample is like where its fragment does not say so; from the movie header.</summary>
    private sealed record Usual(uint Duration, uint Size, uint Flags);

    /// <summary>The samples of one track, gathered from the fragments.</summary>
    private sealed class Gathered(Mp4Track like, Usual usual)
    {
        public Mp4Track Like { get; } = like;
        public Usual Usual { get; } = usual;
        public List<long> Offsets { get; } = new();
        public List<int> Sizes { get; } = new();
        public List<int> Durations { get; } = new();
        public List<int> Shown { get; } = new();
        public List<bool> Sync { get; } = new();
        /// <summary>The first sample of each stretch that lies in one piece in the file.</summary>
        public List<int> Runs { get; } = new();
        public long Time { get; set; }

        /// <summary>The samples of an ordinary file, which has a list of them.</summary>
        public static Gathered Of(Mp4Track track)
        {
            var all = new Gathered(track, new(0, 0, 0));
            for (int i = 0; i < track.Count; i++)
            {
                if (i == 0 || track.Offsets[i] != track.Offsets[i - 1] + track.Sizes[i - 1]) all.Runs.Add(i);
                all.Offsets.Add(track.Offsets[i]);
                all.Sizes.Add(track.Sizes[i]);
                all.Durations.Add(track.Durations[i]);
                all.Shown.Add(track.Shown?[i] ?? 0);
                all.Sync.Add(track.IsSync(i));
                all.Time += track.Durations[i];
            }
            return all;
        }

        /// <summary>
        /// A recorder gives an encoder its pictures one right after another, whatever was left out between them (see <see
        /// cref="PictureTimes"/>). Now each of them is seen from the moment at which it came, until the next one. An encoder may
        /// put them into the file in another order than they are seen in.
        /// </summary>
        /// <returns>False when there was nothing to put right, or when they have their times already.</returns>
        public bool Retime(IReadOnlyList<(int Picture, long Time)> times)
        {
            int count = Durations.Count;
            if (count == 0 || Durations[0] <= 0 || Durations.SkipLast(1).Any(d => Math.Abs((long)d - Durations[0]) > 1 + Durations[0] / 100)) return false;
            double step = count == 1 ? Durations[0] : Durations.SkipLast(1).Average();
            // The place of each in the order in which they are seen: no encoder moves one by more than 16.
            var places = Shown.Select((s, i) => i + (int)Math.Round(((long)s - Shown[0]) / step)).ToArray();
            if (places.Where((p, i) => p < 0 || Math.Abs(p - i) > 16).Any()) return false;
            // When each of these is seen: at its moment, or right after the one before.
            var seen = new long[places.Max() + 1];
            bool changed = Shown.Exists(s => s != 0);
            var (from, at) = (0, 0L);
            for (int place = 1, k = 0; place < seen.Length; place++)
            {
                seen[place] = at + (long)Math.Round((place - from) * step);
                while (k < times.Count && times[k].Picture < place) k++;
                if (k == times.Count || times[k].Picture != place || (long)Math.Round(times[k].Time / (double)TimeSpan.TicksPerSecond * Like.Timescale) is var came && came <= seen[place]) continue;
                (seen[place], from, at, changed) = (came, place, came, true);
            }
            if (!changed) return false;
            // Each is decoded before it is seen, and before the one after it in the file.
            long end = seen[^1] + (long)Math.Round(step), next = end;
            for (int i = count - 1; i >= 0; i--)
            {
                long sees = seen[places[i]], begins = i == count - 1 ? sees : Math.Min(sees, next - Math.Max(1, (long)step / 20));
                (Durations[i], Shown[i]) = ((int)Math.Min(int.MaxValue, next - begins), (int)Math.Min(int.MaxValue, sees - begins));
                next = begins;
            }
            Time = end - next;
            return true;
        }

        /// <summary>Leaves out the samples that lie behind a place of the file.</summary>
        public void EndAt(long place)
        {
            int left = Offsets.FindIndex(o => o >= place);
            if (left < 0) return;
            int gone = Offsets.Count - left;
            Time -= Durations.Skip(left).Sum(d => (long)d);
            Offsets.RemoveRange(left, gone);
            foreach (var list in new[] { Sizes, Durations, Shown }) list.RemoveRange(left, gone);
            Sync.RemoveRange(left, gone);
            Runs.RemoveAll(r => r >= left);
        }
    }

    /// <summary>
    /// Makes an ordinary MP4 of one that was written in fragments, in its place: a list of all its samples goes to its end, and the
    /// lists of the fragments become free space. No picture is copied, so it takes a moment, however long the video is. A recording
    /// is written in fragments, each with a list of its own samples, so that all of it can be used up to its last moments when the
    /// encoder, the program or the computer stopped on the way; what was cut short at the end is left out. On a full disk, the last
    /// fragments make room for the list.
    /// </summary>
    /// <param name="times">When its pictures are seen, where some moments have none; null: as it was written down beside it.</param>
    /// <returns>The video's length in seconds; null when there is nothing whole in the file, which stays as it is then.</returns>
    /// <exception cref="InvalidDataException">It is damaged, or no such file.</exception>
    public static double? Finish(string path, PictureTimes? times = null)
    {
        double? seconds;
        // Without a buffer: what does not fit on a full disk must not be tried again when it is closed.
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, 1))
            seconds = Finish(fs, path, times ?? PictureTimes.Of(path));
        if (seconds is not null) PictureTimes.Forget(path);
        return seconds;
    }

    internal static double? Finish(Stream file, string path, PictureTimes? times = null) => Careful(path, () => Finished(file, path, times));

    private static double? Finished(Stream file, string path, PictureTimes? times)
    {
        var came = times?.All ?? Array.Empty<(int, long)>();
        var tracks = new Dictionary<uint, Gathered>();
        var fragments = new List<long>();   // where each of them begins
        var spent = new List<long>();       // other boxes that are of no use when it is finished
        bool described = false, listed = false;
        double seconds = 0;
        long at = 0, whole = 0, own = 0;
        while (Next(file, at) is { } box)
        {
            if (box.Type == "moof")
            {
                // The samples come right after their list: a list without all of them is worth nothing.
                if (Next(file, box.End) is not { Type: "mdat" } data) break;
                if (!listed) Gather(Contents(file, box), box.At, data.End, tracks);
                fragments.Add(box.At);
                at = whole = data.End;
                continue;
            }
            if (box.Type == "moov")
            {
                var b = Contents(file, box);
                var usual = Find(b, 0, b.Length, "mvex");
                if (usual is null) (seconds, listed) = (Seconds(b), true);   // an ordinary file, or nearly
                if (!described && (usual is not null || came.Count > 0))
                    foreach (var (type, start, end) in Boxes(b, 0, b.Length))
                        if (type == "trak" && Find(b, start, end, "tkhd") is { } header)
                        {
                            uint id = U32(b, header.Start + (b[header.Start] == 1 ? 20 : 12));
                            var track = Track(b, start, end, file.Length, path);
                            tracks[id] = usual is { } u ? new Gathered(track, UsualOf(b, u, id)) : Gathered.Of(track);
                        }
                described |= usual is not null;
                if (usual is not null) spent.Add(box.At);
                else own = box.At;
            }
            else if (box.Type is "mfra" or "sidx") spent.Add(box.At);
            at = box.End;
            if (box.Type is "moov" or "mdat") whole = at;
        }
        // The list that is made of fragments has the true times. A system that writes none has listed the pictures itself: it gets a new list.
        if (!(listed && described) && tracks.Values.FirstOrDefault(t => t.Like.Handler == "vide") is { } picture && picture.Retime(came) && listed)
        {
            listed = false;
            spent.Add(own);
        }
        while (!listed)
        {
            if (tracks.Values.All(t => t.Sizes.Count == 0)) return null;
            var (moov, length) = Listed(tracks, path);
            try
            {
                file.SetLength(whole);
                file.Position = whole;
                file.Write(moov);
                file.Flush();
                (seconds, listed) = (length, true);
            }
            catch (IOException) when (fragments.Count > 1)
            {
                // No room for the list: the last fragments give it theirs.
                file.SetLength(whole);
                for (long room = 0; room < moov.Length + 4096 && fragments.Count > 1; fragments.RemoveAt(fragments.Count - 1)) (room, whole) = (room + whole - fragments[^1], fragments[^1]);
                foreach (var t in tracks.Values) t.EndAt(whole);
            }
        }
        // Only now, with all of it in one list: a reader never finds a file that has none.
        if (file is FileStream real && spent.Count > 0) real.Flush(flushToDisk: true);
        foreach (long place in spent.Concat(fragments).Where(p => p < whole))
        {
            file.Position = place + 4;
            file.Write("free"u8);
        }
        file.Flush();
        return seconds;
    }

    /// <summary>The box at a place of the file; null at the end, and when it is not all there.</summary>
    private static (string Type, long At, long Body, long End)? Next(Stream file, long at)
    {
        Span<byte> head = stackalloc byte[16];
        if (at + 8 > file.Length) return null;
        file.Position = at;
        int got = file.ReadAtLeast(head, 8, throwOnEndOfStream: false);
        long size = BinaryPrimitives.ReadUInt32BigEndian(head), body = at + 8;
        if (size == 1)
        {
            if (got < 16) return null;
            size = (long)BinaryPrimitives.ReadUInt64BigEndian(head[8..]);
            body = at + 16;
        }
        // After a power cut, places that were not written yet: no type has such letters.
        foreach (byte letter in head.Slice(4, 4)) if (letter is < 0x20 or > 0x7E) return null;
        if (size < body - at || size > file.Length - at) return null;
        return (Encoding.ASCII.GetString(head.Slice(4, 4)), at, body, at + size);
    }

    private static byte[] Contents(Stream file, (string Type, long At, long Body, long End) box)
    {
        if (box.End - box.Body > MaxHeader) throw new InvalidDataException($"The box \"{box.Type}\" is too large.");
        var b = new byte[box.End - box.Body];
        file.Position = box.Body;
        file.ReadExactly(b);
        return b;
    }

    private static double Seconds(byte[] moov)
    {
        if (Find(moov, 0, moov.Length, "mvhd") is not { } h) return 0;
        bool wide = moov[h.Start] == 1;
        uint scale = U32(moov, h.Start + (wide ? 20 : 12));
        return scale == 0 ? 0 : (wide ? U64(moov, h.Start + 24) : U32(moov, h.Start + 16)) / (double)scale;
    }

    private static Usual UsualOf(byte[] moov, (int Start, int End) mvex, uint track)
    {
        foreach (var (type, start, _) in Boxes(moov, mvex.Start, mvex.End))
            if (type == "trex" && U32(moov, start + 4) == track) return new(U32(moov, start + 12), U32(moov, start + 16), U32(moov, start + 20));
        return new(0, 0, 0);
    }

    /// <summary>Adds the samples of one fragment.</summary>
    /// <param name="moof">Its list, which begins at <paramref name="moofAt"/>.</param>
    /// <param name="end">Where in the file the samples end that belong to it.</param>
    private static void Gather(byte[] moof, long moofAt, long end, Dictionary<uint, Gathered> tracks)
    {
        long next = moofAt;
        foreach (var (type, start, stop) in Boxes(moof, 0, moof.Length))
        {
            if (type != "traf" || Find(moof, start, stop, "tfhd") is not { } header) continue;
            uint flags = U32(moof, header.Start) & 0xFFFFFF;
            if (!tracks.TryGetValue(U32(moof, header.Start + 4), out var track)) continue;
            int at = header.Start + 8;
            long from = next;
            if ((flags & 0x1) != 0) { from = (long)U64(moof, at); at += 8; }
            else if ((flags & 0x20000) != 0) from = moofAt;
            if ((flags & 0x2) != 0) at += 4;
            var (duration, size, kind) = (track.Usual.Duration, track.Usual.Size, track.Usual.Flags);
            if ((flags & 0x8) != 0) { duration = U32(moof, at); at += 4; }
            if ((flags & 0x10) != 0) { size = U32(moof, at); at += 4; }
            if ((flags & 0x20) != 0) kind = U32(moof, at);
            if (Find(moof, start, stop, "tfdt") is { } time) Begin(track, moof[time.Start] == 1 ? (long)U64(moof, time.Start + 4) : U32(moof, time.Start + 4));
            next = from;
            foreach (var (inner, first, last) in Boxes(moof, start, stop))
            {
                if (inner != "trun") continue;
                uint has = U32(moof, first) & 0xFFFFFF;
                int count = (int)U32(moof, first + 4), k = first + 8;
                if ((has & 0x1) != 0) { next = from + (int)U32(moof, k); k += 4; }
                uint begins = kind;
                if ((has & 0x4) != 0) { begins = U32(moof, k); k += 4; }
                int each = 4 * System.Numerics.BitOperations.PopCount(has & 0xF00);
                if (count < 0 || k + (long)count * each > last || each == 0 && size == 0 && count > 0) throw new InvalidDataException("The list of a fragment is cut short.");
                if ((has & 0x200) == 0 && count > 0 && size * (long)count > end - next) throw new InvalidDataException("A fragment says that it has more samples than fit in it.");
                if (count > 0) track.Runs.Add(track.Sizes.Count);
                for (int i = 0; i < count; i++)
                {
                    var (lasts, bytes, what, shown) = ((int)duration, (int)size, i == 0 ? begins : kind, 0);
                    if ((has & 0x100) != 0) { lasts = (int)U32(moof, k); k += 4; }
                    if ((has & 0x200) != 0) { bytes = (int)U32(moof, k); k += 4; }
                    if ((has & 0x400) != 0) { what = U32(moof, k); k += 4; }
                    if ((has & 0x800) != 0) { shown = (int)U32(moof, k); k += 4; }
                    if (bytes < 0 || lasts < 0 || next < moofAt || next + bytes > end) throw new InvalidDataException("A sample lies outside of its fragment.");
                    track.Offsets.Add(next);
                    track.Sizes.Add(bytes);
                    track.Durations.Add(lasts);
                    track.Shown.Add(shown);
                    track.Sync.Add((what & 0x10000) == 0);
                    track.Time += lasts;
                    next += bytes;
                }
            }
        }
    }

    /// <summary>A fragment says when it begins: the sample before it lasts until then.</summary>
    private static void Begin(Gathered track, long time)
    {
        if (track.Durations.Count == 0) { track.Time = time; return; }
        long lasts = Math.Clamp(track.Durations[^1] + time - track.Time, 0, int.MaxValue);
        track.Time += lasts - track.Durations[^1];
        track.Durations[^1] = (int)lasts;
    }

    /// <summary>The movie header with the list of all samples that were gathered, and the movie's length in seconds.</summary>
    private static (byte[] Moov, double Seconds) Listed(Dictionary<uint, Gathered> tracks, string path)
    {
        var all = tracks.Where(t => t.Value.Sizes.Count > 0).OrderBy(t => t.Key).Select(t =>
        {
            var (like, g) = (t.Value.Like, t.Value);
            var track = new Mp4Track
            {
                Handler = like.Handler, Timescale = like.Timescale, Width = like.Width, Height = like.Height, Language = like.Language,
                Hdlr = like.Hdlr, MediaHeader = like.MediaHeader, Dinf = like.Dinf, Stsd = like.Stsd,
                Offsets = g.Offsets.ToArray(), Sizes = g.Sizes.ToArray(), Durations = g.Durations.ToArray(), Shown = g.Shown.ToArray(),
                Sync = g.Sync.ToArray(), Start = like.Start, Duration = g.Durations.Sum(d => (long)d),
            };
            var runs = g.Runs.Select((from, i) => (new Run(0, path, track, from, i + 1 < g.Runs.Count ? g.Runs[i + 1] : track.Count), track.Offsets[from])).ToList();
            return (Id: t.Key, Track: track, Runs: runs);
        }).ToList();
        var main = all.FirstOrDefault(t => t.Track.Handler == "vide").Track ?? all[0].Track;
        long length = all.Max(t => t.Track.Duration * main.Timescale / t.Track.Timescale);
        var moov = Box("moov", w =>
        {
            w.Bytes(MovieHeader(main.Timescale, length, all.Max(t => t.Id) + 1));
            foreach (var (id, track, runs) in all) w.Bytes(TrackBox(id, track, track.Duration, main.Timescale, runs));
        });
        return (moov, length / (double)main.Timescale);
    }
}
