using System.Buffers.Binary;
using System.Text;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A made-up video, as a recording writes it: in fragments, with samples that are only noise.</summary>
internal static class FragmentedVideo
{
    private static Mp4Track Like(string handler, uint scale) => new()
    {
        Handler = handler, Timescale = scale, Width = 320u << 16, Height = 240u << 16,
        Hdlr = Mp4Pieces.Box("hdlr", w => { w.U32(0); w.U32(0); w.Ascii(handler); w.Zeros(13); }),
        MediaHeader = handler == "vide" ? Mp4Pieces.Box("vmhd", w => { w.U32(1); w.Zeros(8); }) : Mp4Pieces.Box("smhd", w => w.Zeros(8)),
        Dinf = Array.Empty<byte>(),
        Stsd = Mp4Pieces.Box("stsd", w => { w.U32(0); w.U32(1); w.Bytes(Mp4Pieces.Box(handler == "vide" ? "avc1" : "mp4a", e => e.Zeros(40))); }),
        Offsets = Array.Empty<long>(), Sizes = Array.Empty<int>(), Durations = Array.Empty<int>(),
    };

    /// <summary>An ordinary MP4 of one track: every tenth picture is a whole one.</summary>
    public static string Piece(string path, string handler, uint scale, int count, Func<int, int> lasts)
    {
        var random = new Random(count);
        var sizes = Enumerable.Range(0, count).Select(_ => random.Next(20, 900)).ToArray();
        var data = new MemoryStream();
        var offsets = new long[count];
        for (int i = 0; i < count; i++)
        {
            offsets[i] = data.Length;
            var bytes = new byte[sizes[i]];
            random.NextBytes(bytes);
            data.Write(bytes);
        }
        using var output = File.Create(path);
        Mp4Pieces.WritePicture(output, Like(handler, scale), data, offsets, sizes, Enumerable.Range(0, count).Select(lasts).ToArray(), Enumerable.Range(0, count).Select(i => handler == "soun" || i % 10 == 0).ToArray());
        return path;
    }

    /// <summary>The same video twice: in fragments (of 12, 13, 14… pictures), and as an ordinary file.</summary>
    public static (byte[] Fragments, string Whole) Make(string folder, int fragments = 6, bool sound = true, bool steady = false)
    {
        var parts = Enumerable.Range(0, fragments).Select(k => Piece(Path.Combine(folder, $"piece{k}.mp4"), "vide", 15_000, 12 + k, i => i % 7 == 3 && !steady ? 4000 : 1000)).ToList();
        double seconds = parts.Sum(p => Mp4Pieces.Read(p)[0].Seconds);
        var heard = sound ? Piece(Path.Combine(folder, "piece.m4a"), "soun", 48_000, (int)Math.Ceiling(seconds * 48_000 / 1024), _ => 1024) : null;
        var (grown, whole) = (Path.Combine(folder, "grown.mp4"), Path.Combine(folder, "whole.mp4"));
        using (var growing = new Mp4Pieces.Growing(grown, parts[0], heard))
            for (int k = 0; k < fragments; k++) growing.Add(parts[k], last: k == fragments - 1);
        using (var output = File.Create(whole)) Mp4Pieces.Join(output, parts, heard);
        return (File.ReadAllBytes(grown), whole);
    }
}

/// <summary>A video that is written in fragments while it is recorded becomes an ordinary one, wherever it was cut off.</summary>
public sealed class UnfinishedVideoTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Random _random = new(8);
    public void Dispose() => _dir.Dispose();
    private string File_(string name) => Path.Combine(_dir.Path, name);

    private string Written(byte[] bytes, string name = "screen.mp4")
    {
        File.WriteAllBytes(File_(name), bytes);
        return File_(name);
    }

    private static byte[] Sample(byte[] file, Mp4Track track, int i) => file.AsSpan((int)track.Offsets[i], track.Sizes[i]).ToArray();

    private static void Same(string expected, string path, int? pictures = null)
    {
        var (a, b) = (Mp4Pieces.Read(expected), Mp4Pieces.Read(path));
        var (x, y) = (File.ReadAllBytes(expected), File.ReadAllBytes(path));
        Assert.Equal(a.Count, b.Count);
        foreach (var (p, q) in a.Zip(b))
        {
            int count = p.Handler == "vide" && pictures is { } some ? some : q.Count;
            Assert.Equal((p.Handler, p.Timescale, count), (q.Handler, q.Timescale, q.Count));
            Assert.Equal((p.Width, p.Height, p.Language), (q.Width, q.Height, q.Language));
            Assert.Equal(p.Stsd, q.Stsd);
            Assert.Equal(p.Durations.Take(count), q.Durations);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(p.IsSync(i), q.IsSync(i));
                Assert.Equal(Sample(x, p, i), Sample(y, q, i));
            }
        }
    }

    private static List<(string Type, int At, int End)> BoxesOf(byte[] file)
    {
        var all = new List<(string, int, int)>();
        for (int at = 0; at + 8 <= file.Length;)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
            if (size == 1) size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at + 8));
            all.Add((Encoding.ASCII.GetString(file, at + 4, 4), at, at + (int)size));
            at += (int)size;
        }
        return all;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_video_in_fragments_becomes_an_ordinary_one_in_its_place(bool sound)
    {
        var (fragments, whole) = FragmentedVideo.Make(_dir.Path, sound: sound);
        var path = Written(fragments);
        Assert.Contains("fragments", Assert.Throws<InvalidDataException>(() => Mp4Pieces.Read(path)).Message);
        double seconds = Mp4Pieces.Finish(path)!.Value;
        Assert.Equal(Mp4Pieces.Read(whole).Max(t => t.Seconds), seconds, 3);
        Same(whole, path);
        // Nothing was moved: every byte of the pictures is where it was.
        var after = File.ReadAllBytes(path);
        foreach (var (type, at, end) in BoxesOf(fragments).Where(b => b.Type == "mdat")) Assert.True(fragments.AsSpan(at, end - at).SequenceEqual(after.AsSpan(at, end - at)), type);
        Assert.DoesNotContain(BoxesOf(after), b => b.Type == "moof");
        Assert.Equal("moov", BoxesOf(after)[^1].Type);
        // Once more, and for an ordinary file: nothing changes, and the length is told.
        Assert.Equal(seconds, Mp4Pieces.Finish(path));
        Assert.Equal(after, File.ReadAllBytes(path));
        var ordinary = File.ReadAllBytes(whole);
        Assert.Equal(seconds, Mp4Pieces.Finish(whole)!.Value, 3);
        Assert.Equal(ordinary, File.ReadAllBytes(whole));
    }

    [Fact]
    public void Wherever_it_is_cut_off_all_whole_fragments_are_kept()
    {
        var (fragments, whole) = FragmentedVideo.Make(_dir.Path, sound: false);
        var boxes = BoxesOf(fragments);
        var ends = boxes.Where(b => b.Type == "mdat").Select(b => b.End).ToList();
        int[] pictures = { 0, 12, 25, 39, 54, 70, 87 };   // after none, one, two… fragments
        var cuts = boxes.SelectMany(b => new[] { b.At, b.At + 1, b.At + 7, b.At + 8, b.At + 12, b.End - 1 }).Append(fragments.Length).Concat(Enumerable.Range(0, 120).Select(_ => _random.Next(fragments.Length))).Where(n => n <= fragments.Length);
        foreach (int cut in cuts.Distinct())
        {
            int there = ends.Count(e => e <= cut);
            var path = Written(fragments.AsSpan(0, cut).ToArray());
            double? seconds = Mp4Pieces.Finish(path);
            Assert.True(seconds is null == (there == 0), $"cut at {cut}: {seconds}");
            if (there == 0) Assert.Equal(cut, new FileInfo(path).Length);
            else Same(whole, path, pictures[there]);
        }
    }

    [Fact]
    public void Places_that_were_never_written_end_it()
    {
        // After a power cut a file can have its full length, with nothing in its last part.
        var (fragments, whole) = FragmentedVideo.Make(_dir.Path, sound: false);
        var third = BoxesOf(fragments).Where(b => b.Type == "moof").ElementAt(3);
        fragments.AsSpan(third.At).Clear();
        var path = Written(fragments);
        Assert.NotNull(Mp4Pieces.Finish(path));
        Same(whole, path, 39);
    }

    [Fact]
    public void Finishing_can_be_interrupted_at_any_point()
    {
        var (fragments, whole) = FragmentedVideo.Make(_dir.Path);
        var path = Written(fragments);
        double seconds = Mp4Pieces.Finish(path)!.Value;
        var finished = File.ReadAllBytes(path);
        int list = BoxesOf(finished)[^1].At;
        var marked = BoxesOf(finished).Where(b => b.Type == "free").Select(b => b.At).ToList();
        Assert.Equal(7, marked.Count);
        // Written in part.
        foreach (int some in new[] { 1, 8, 20, 300 })
        {
            Written(finished.AsSpan(0, list + some).ToArray().Select((b, i) => i < list ? fragments[i] : b).ToArray());
            Assert.Equal(seconds, Mp4Pieces.Finish(path));
            Assert.Equal(finished, File.ReadAllBytes(path));
        }
        // Written, and only some of the old lists marked, in the order they are marked in.
        for (int done = 0; done <= marked.Count; done++)
        {
            var part = finished.ToArray();
            foreach (int at in marked.Skip(done)) fragments.AsSpan(at, 8).CopyTo(part.AsSpan(at));
            Written(part);
            Assert.Equal(seconds, Mp4Pieces.Finish(path));
            Assert.Equal(finished, File.ReadAllBytes(path));
        }
        Same(whole, path);
    }

    /// <summary>A disk with room for so many bytes.</summary>
    private sealed class SmallDisk : MemoryStream
    {
        private readonly long _room;
        public SmallDisk(byte[] content, long room) { base.Write(content, 0, content.Length); _room = room; }
        public override void Write(ReadOnlySpan<byte> buffer) => Write(buffer.ToArray(), 0, buffer.Length);
        public override void Write(byte[] buffer, int offset, int count)
        {
            int some = (int)Math.Clamp(_room - Position, 0, count);
            base.Write(buffer, offset, some);
            if (some < count) throw new IOException("There is not enough space on the disk.");
        }
    }

    [Fact]
    public void On_a_full_disk_the_last_fragments_make_room_for_the_list()
    {
        var (fragments, whole) = FragmentedVideo.Make(_dir.Path, sound: false);
        using var full = new SmallDisk(fragments, fragments.Length + 100);
        double seconds = Mp4Pieces.Finish(full, "screen.mp4")!.Value;
        Assert.True(full.Length <= fragments.Length + 100);
        var path = Written(full.ToArray());
        int left = Mp4Pieces.Read(path)[0].Count;
        Assert.Contains(left, new[] { 39, 54, 70 });
        Assert.Equal(seconds, Mp4Pieces.Read(path)[0].Seconds, 3);
        Same(whole, path, left);
        // With no room at all, it is said, and the file can still be finished when there is some.
        var one = BoxesOf(fragments).First(b => b.Type == "mdat").End;
        using var tight = new SmallDisk(fragments.AsSpan(0, one).ToArray(), one + 10);
        Assert.Throws<IOException>(() => Mp4Pieces.Finish(tight, "screen.mp4"));
        Written(tight.ToArray());
        Assert.NotNull(Mp4Pieces.Finish(path));
        Same(whole, path, 12);
    }

    /// <summary>Writes down when some pictures came: all others came a fifteenth of a second after the one before. Returns when each of them came, in units of the video.</summary>
    private static long[] WrittenDown(PictureTimes times, int pictures, params (int Picture, double After)[] gaps)
    {
        var came = new long[pictures];
        double at = 0;
        for (int i = 1; i < pictures; i++)
        {
            double gap = gaps.FirstOrDefault(g => g.Picture == i).After;
            at += gap > 0 ? gap : 1 / 15.0;
            if (gap > 0) times.Add(i, TimeSpan.FromSeconds(at));
            came[i] = (long)Math.Round(at * 15_000);
        }
        return came;
    }

    private static long[] Begins(Mp4Track track)
    {
        var begins = new long[track.Count];
        for (int i = 1; i < begins.Length; i++) begins[i] = begins[i - 1] + track.Durations[i - 1];
        return begins;
    }

    private static readonly (int, double)[] Gaps = { (1, 2.5), (2, 0.2), (13, 0.7), (26, 0.4), (39, 5), (40, 0.3), (86, 9 * 3600) };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pictures_get_the_times_that_were_written_down_beside_the_video(bool crashed)
    {
        // A picture came late, some in the middle of a fragment, some at its begin; once the computer slept all night.
        var (fragments, _) = FragmentedVideo.Make(_dir.Path, sound: false, steady: true);
        var path = Written(fragments);
        var times = new PictureTimes(path);
        var came = WrittenDown(times, 87, Gaps);
        Assert.True(File.Exists(PictureTimes.PathOf(path)));
        times.Dispose();
        // Whoever recorded it has them still; after a crash there is only what is on the disk.
        if (!crashed) File.Delete(PictureTimes.PathOf(path));
        double seconds = Mp4Pieces.Finish(path, crashed ? null : times)!.Value;
        var track = Assert.Single(Mp4Pieces.Read(path));
        Assert.Equal(came, Begins(track));
        Assert.Equal((came[^1] + 1000) / 15_000.0, seconds, 3);
        Assert.False(File.Exists(PictureTimes.PathOf(path)));

        // Once more, with what was left of another video: a finished one has its times, and keeps them.
        var after = File.ReadAllBytes(path);
        using (var other = new PictureTimes(path)) other.Add(3, TimeSpan.FromSeconds(100));
        Assert.Equal(seconds, Mp4Pieces.Finish(path));
        Assert.Equal(after, File.ReadAllBytes(path));
        Assert.False(File.Exists(PictureTimes.PathOf(path)));
    }

    [Fact]
    public void Whatever_is_missing_of_the_video_or_of_its_times_the_rest_is_right()
    {
        var (fragments, _) = FragmentedVideo.Make(_dir.Path, sound: false, steady: true);
        var path = File_("screen.mp4");
        long[] came;
        using (var times = new PictureTimes(path)) came = WrittenDown(times, 87, Gaps);
        var all = File.ReadAllBytes(PictureTimes.PathOf(path));
        long[] After(byte[] video, byte[] times)
        {
            Written(video);
            File.WriteAllBytes(PictureTimes.PathOf(path), times);
            Assert.NotNull(Mp4Pieces.Finish(path));
            Assert.False(File.Exists(PictureTimes.PathOf(path)));
            return Begins(Mp4Pieces.Read(path)[0]);
        }
        // The video ends sooner than what was written down.
        foreach (int whole in new[] { 1, 2, 3, 5 })
        {
            var some = After(fragments.AsSpan(0, BoxesOf(fragments).Where(b => b.Type == "mdat").ElementAt(whole - 1).End).ToArray(), all);
            Assert.Equal(came.Take(some.Length), some);
        }
        // What was written down ends sooner than the video, in the middle of a line or not, or its last part was never written.
        var lines = Encoding.ASCII.GetString(all).Split('\n');
        Assert.Equal(Gaps.Length + 1, lines.Length);
        for (int cut = 0; cut < all.Length; cut++)
        {
            int left = all.Take(cut).Count(b => b == '\n'), right = left < Gaps.Length ? Gaps[left].Item1 : 87;
            foreach (var rest in new[] { all.AsSpan(0, cut).ToArray(), all.Select((b, i) => i < cut ? b : (byte)0).ToArray() })
            {
                var some = After(fragments, rest);
                Assert.Equal(came.Take(right), some.Take(right));
                Assert.All(some.Zip(some.Skip(1)).Skip(right - 1), p => Assert.Equal(1000, p.Second - p.First));
            }
        }
        // Lines that say nothing, or go back, do not count.
        var mixed = lines.SelectMany(l => new[] { "", "x", "7", "-3 5", "5 -3", "50 9x", "99999999999 1", l });
        Assert.Equal(came, After(fragments, Encoding.ASCII.GetBytes(string.Join('\n', mixed))));
        Assert.Equal(came.Take(2), After(fragments, Encoding.ASCII.GetBytes(lines[0] + "\n1 1\n0 90000000\n")).Take(2));
        // And without the file there is a picture every fifteenth of a second.
        Written(fragments);
        Assert.Equal(87 / 15.0, Mp4Pieces.Finish(path)!.Value, 3);
    }

    [Fact]
    public void On_a_full_disk_the_times_are_right_too()
    {
        var (fragments, _) = FragmentedVideo.Make(_dir.Path, sound: false, steady: true);
        using var times = new PictureTimes(File_("no such folder/screen.mp4"));      // they cannot be written down either
        var came = WrittenDown(times, 87, Gaps);
        using var full = new SmallDisk(fragments, fragments.Length + 100);
        double seconds = Mp4Pieces.Finish(full, "screen.mp4", times)!.Value;
        var track = Mp4Pieces.Read(Written(full.ToArray()))[0];
        Assert.InRange(track.Count, 39, 70);
        Assert.Equal(came.Take(track.Count), Begins(track));
        Assert.Equal(seconds, track.Seconds, 3);
    }

    [Theory]
    [InlineData(new int[0], new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })]
    [InlineData(new[] { 4 }, new[] { 0, 1, 2, 3, 14, 15, 16, 17, 18, 19 })]
    [InlineData(new[] { 5 }, new[] { 0, 1, 2, 3, 4, 15, 16, 17, 18, 19 })]
    [InlineData(new[] { 1, 2, 3, 6, 9 }, new[] { 0, 11, 22, 33, 34, 35, 46, 47, 48, 59 })]
    public void Pictures_that_an_encoder_gives_in_another_order_are_seen_at_their_times(int[] late, int[] seen)
    {
        int[] order = { 0, 3, 1, 2, 6, 4, 5, 9, 7, 8 };
        new Mp4Pieces.Growing(File_("header.mp4"), FragmentedVideo.Piece(File_("piece.mp4"), "vide", 15_000, 3, _ => 1000), null).Dispose();
        using var file = new MemoryStream();
        file.Write(File.ReadAllBytes(File_("header.mp4")));
        byte[] Made(uint from) => Mp4Pieces.Box("moof", w =>
        {
            w.Bytes(Mp4Pieces.Box("mfhd", m => m.Zeros(8)));
            w.Bytes(Mp4Pieces.Box("traf", t =>
            {
                t.Bytes(Mp4Pieces.Box("tfhd", h => { h.U32(0x020000); h.U32(1); }));
                t.Bytes(Mp4Pieces.Box("trun", r =>
                {
                    r.U32(0x000B01);
                    r.U32((uint)order.Length);
                    r.U32(from);
                    for (int i = 0; i < order.Length; i++) { r.U32(1000); r.U32(10); r.U32((uint)(order[i] + 1 - i) * 1000); }
                }));
            }));
        });
        file.Write(Made((uint)Made(0).Length + 8));
        file.Write(Mp4Pieces.Box("mdat", w => w.Zeros(100)));
        var path = Written(file.ToArray());
        // Ten moments without a picture before each one that is late.
        using (var times = new PictureTimes(path)) foreach (int p in late) times.Add(p, TimeSpan.FromSeconds(seen[p] / 15.0));
        Assert.Equal((seen[^1] + 1) / 15.0, Mp4Pieces.Finish(path)!.Value, 3);
        var track = Mp4Pieces.Read(path)[0];
        Assert.Equal(order.Select(o => seen[o] * 1000L), Begins(track).Zip(track.Shown!, (b, s) => b + s));
        Assert.All(track.Shown!, s => Assert.True(s >= 0));
        Assert.All(track.Durations, d => Assert.True(d > 0));
        Assert.Equal(late.Length > 0 ? 15 : null, Mp4Pieces.MomentsOf(path));
    }

    [Fact]
    public void The_pictures_of_a_system_that_writes_no_fragments_get_their_times_too()
    {
        var path = FragmentedVideo.Piece(File_("screen.mp4"), "vide", 15_000, 87, _ => 1000);
        var before = Mp4Pieces.Read(path)[0];
        Assert.Equal(87 / 15.0, Mp4Pieces.Finish(path)!.Value, 3);
        Assert.Equal(before.Durations, Mp4Pieces.Read(path)[0].Durations);
        var times = new PictureTimes(path);
        var came = WrittenDown(times, 87, Gaps);
        times.Dispose();
        double seconds = Mp4Pieces.Finish(path)!.Value;
        Assert.False(File.Exists(PictureTimes.PathOf(path)));
        var track = Assert.Single(Mp4Pieces.Read(path));
        Assert.Equal(came, Begins(track));
        Assert.Equal((came[^1] + 1000) / 15_000.0, seconds, 3);
        Assert.Equal(before.Offsets, track.Offsets);
        Assert.Equal(before.Sizes, track.Sizes);
        Assert.Equal(Enumerable.Range(0, 87).Select(before.IsSync), Enumerable.Range(0, 87).Select(track.IsSync));
        Assert.Single(BoxesOf(File.ReadAllBytes(path)), b => b.Type == "moov");
    }

    [Fact]
    public void It_is_known_how_many_moments_a_second_a_video_with_gaps_has()
    {
        double? Of(uint scale, Func<int, int> lasts, string handler = "vide") => Mp4Pieces.MomentsOf(FragmentedVideo.Piece(File_("some.mp4"), handler, scale, 40, lasts));
        Assert.Equal(15, Of(15_000, i => i % 7 == 3 ? 4000 : 1000));
        Assert.Equal(15, Of(15_000, i => i % 2 == 0 ? 2000 : 3000));          // no picture right after another
        Assert.Equal(30_000 / 1001.0, Of(30_000, i => i % 5 == 0 ? 2002 : 1001)!.Value, 6);
        Assert.Null(Of(15_000, _ => 1000));                                  // one for each moment
        Assert.Null(Of(15_000, i => i == 39 ? 4000 : 1000));                 // the last one stays for a while
        Assert.Null(Of(90_000, i => 3000 + i % 3));                          // a camera that is not exact
        Assert.Null(Of(15_000, i => i % 7 == 3 ? 4000 : 1000, "soun"));
        // Files that cannot be read.
        Assert.Null(Mp4Pieces.MomentsOf(File_("not there.mp4")));
        Assert.Null(Mp4Pieces.MomentsOf(Written(FragmentedVideo.Make(_dir.Path).Fragments)));
        var good = File.ReadAllBytes(FragmentedVideo.Piece(File_("good.mp4"), "vide", 15_000, 40, i => i % 7 == 3 ? 4000 : 1000));
        int header = BoxesOf(good).First(b => b.Type == "moov").At, end = BoxesOf(good).First(b => b.Type == "moov").End;
        for (int k = 0; k < 3000; k++)
        {
            var bad = good.ToArray();
            for (int n = 0; n <= k % 3; n++) bad[_random.Next(header, end)] = (byte)(_random.Next(3) == 0 ? 255 : _random.Next(256));
            Assert.InRange(Mp4Pieces.MomentsOf(Written(k % 10 == 0 ? bad.AsSpan(0, _random.Next(bad.Length)).ToArray() : bad)) ?? 1, 0, 240);
        }
    }

    [Fact]
    public void Lists_can_leave_out_what_is_as_usual()
    {
        // The header of a growing video, with what is usual for its samples written into it.
        var first = FragmentedVideo.Piece(File_("piece.mp4"), "vide", 15_000, 3, _ => 1000);
        new Mp4Pieces.Growing(File_("header.mp4"), first, null).Dispose();
        var header = File.ReadAllBytes(File_("header.mp4"));
        int trex = header.AsSpan().IndexOf("trex"u8) + 4;
        void Usual(int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(trex + at), value);
        Usual(12, 500);
        Usual(16, 10);
        Usual(20, 0x10000);
        using var file = new MemoryStream();
        file.Write(header);
        void Fragment(int data, Func<uint, byte[]> track)
        {
            // Made once to measure it: where the samples are follows from its size.
            byte[] Made(uint from) => Mp4Pieces.Box("moof", w => { w.Bytes(Mp4Pieces.Box("mfhd", m => m.Zeros(8))); w.Bytes(track(from)); });
            file.Write(Made((uint)Made(0).Length + 8));
            file.Write(Mp4Pieces.Box("mdat", w => w.Bytes(Enumerable.Range(0, data).Select(_ => (byte)_random.Next(256)).ToArray())));
        }
        // All as usual but the first, which is a whole picture.
        Fragment(30, from => Mp4Pieces.Box("traf", t =>
        {
            t.Bytes(Mp4Pieces.Box("tfhd", h => { h.U32(0x020000); h.U32(1); }));
            t.Bytes(Mp4Pieces.Box("trun", r => { r.U32(0x000005); r.U32(3); r.U32(from); r.U32(0x02000000); }));
        }));
        // Usual for this fragment, which begins later than the last one ended; two lists, the second right behind the first.
        Fragment(120, from => Mp4Pieces.Box("traf", t =>
        {
            t.Bytes(Mp4Pieces.Box("tfhd", h => { h.U32(0x020038); h.U32(1); h.U32(1000); h.U32(20); h.U32(0x10000); }));
            t.Bytes(Mp4Pieces.Box("tfdt", h => { h.U32(0); h.U32(4500); }));
            t.Bytes(Mp4Pieces.Box("trun", r => { r.U32(0x000001); r.U32(2); r.U32(from); }));
            t.Bytes(Mp4Pieces.Box("trun", r => { r.U32(0x000200); r.U32(2); r.U32(30); r.U32(50); }));
        }));
        // A place in the file, not in the fragment; pictures shown later than their turn; a track nobody described.
        long place = file.Length;
        Fragment(40, from => Mp4Pieces.Box("traf", t =>
        {
            t.Bytes(Mp4Pieces.Box("tfhd", h => { h.U32(0x000003); h.U32(1); h.U64((ulong)(place + from)); h.U32(1); }));
            t.Bytes(Mp4Pieces.Box("trun", r => { r.U32(0x000D00); r.U32(1); r.U32(700); r.U32(0); r.U32(1000); }));
        }).Concat(Mp4Pieces.Box("traf", t => { t.Bytes(Mp4Pieces.Box("tfhd", h => { h.U32(0x020000); h.U32(9); })); t.Bytes(Mp4Pieces.Box("trun", r => { r.U32(0); r.U32(1); })); })).ToArray());

        var path = Written(file.ToArray());
        Assert.Equal((4500 + 4000 + 700) / 15_000.0, Mp4Pieces.Finish(path)!.Value, 4);
        var track = Assert.Single(Mp4Pieces.Read(path));
        Assert.Equal(new[] { 10, 10, 10, 20, 20, 30, 50, 10 }, track.Sizes);
        Assert.Equal(new[] { 500, 500, 3500, 1000, 1000, 1000, 1000, 700 }, track.Durations);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 1000 }, track.Shown);
        Assert.Equal(new[] { 0, 7 }, Enumerable.Range(0, 8).Where(track.IsSync));
        Assert.Equal(track.Offsets[0] + 10, track.Offsets[1]);
        Assert.Equal(track.Offsets[4] + 20, track.Offsets[5]);
    }

    /// <summary>Reads a small file, and makes sure that little memory is asked for, whatever the numbers in it say.</summary>
    private static T Frugal<T>(Func<T> read)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        try { return read(); }
        finally { Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8_000_000); }
    }

    [Fact]
    public void A_film_with_uncompressed_sound_is_looked_at_without_a_list_of_every_moment()
    {
        // As cameras write it: every moment of the sound is a sample of its own.
        const uint many = 2_000_000;
        var picture = File.ReadAllBytes(FragmentedVideo.Make(_dir.Path, 2, sound: false).Whole);
        var (_, start, end) = BoxesOf(picture).Single(b => b.Type == "moov");
        static byte[] List(string type, params uint[] numbers) => Mp4Pieces.Box(type, w => { w.U32(0); foreach (uint n in numbers) w.U32(n); });
        static byte[] In(string type, params byte[][] boxes) => Mp4Pieces.Box(type, w => { foreach (var b in boxes) w.Bytes(b); });
        byte[] Sound(uint at) => In("trak", Mp4Pieces.Box("tkhd", w => w.Zeros(84)), In("mdia", List("mdhd", 0, 0, 48_000, many, 0),
            Mp4Pieces.Box("hdlr", w => { w.U32(0); w.U32(0); w.Ascii("soun"); w.Zeros(13); }),
            In("minf", Mp4Pieces.Box("smhd", w => w.Zeros(8)), In("stbl", List("stsd", 0), List("stts", 1, many, 1), List("stsz", 4, many), List("stsc", 1, 1, many, 1), List("stco", 1, at)))));
        uint length = (uint)(picture.Length + Sound(0).Length);
        var film = picture[..end].Concat(Sound(length)).Concat(picture[end..]).ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(film.AsSpan(start), (uint)(end - start + Sound(0).Length));
        var path = Written(film, "camera.mov");
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Write)) file.SetLength(length + 4L * many);

        var facts = Frugal(() => Mp4Facts.Of(path))!;
        var whole = Mp4Pieces.Read(path);
        Assert.Equal((320, 240, true), (facts.Width, facts.Height, facts.Sound));
        Assert.Equal(whole[0].Seconds, facts.Seconds, 6);
        Assert.Equal(whole[0].Count / whole[0].Seconds, facts.Rate, 6);
        Assert.Equal(("soun", (int)many), (whole[1].Handler, whole[1].Count));
    }

    [Fact]
    public void An_ordinary_file_that_is_damaged_is_refused_too()
    {
        var good = File.ReadAllBytes(FragmentedVideo.Make(_dir.Path, 3).Whole);
        IReadOnlyList<Mp4Track>? Read(byte[] file)
        {
            using var stream = new MemoryStream(file);
            try { return Frugal(() => Mp4Pieces.Read(stream, "clip.mp4")); }
            catch (InvalidDataException) { return null; }
        }
        Assert.Equal(2, Read(good)!.Count);
        // Numbers of things that are not there: samples of one size, samples, chunks, times, and which samples a chunk has.
        byte[] With(string box, int at, params uint[] numbers)
        {
            var file = good.ToArray();
            int from = good.AsSpan().IndexOf(Encoding.ASCII.GetBytes(box)) + 4 + at;
            for (int i = 0; i < numbers.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(from + 4 * i), numbers[i]);
            return file;
        }
        foreach (uint many in new[] { 0x10000000u, 0x7FFFFFFFu, 0xFFFFFFFFu })
        {
            Assert.Null(Read(With("stsz", 4, 1, many)));
            Assert.Null(Read(With("stsz", 8, many)));
            Assert.Null(Read(With("co64", 4, many)));
            Assert.Null(Read(With("stts", 4, many)));
            Assert.Null(Read(With("stsc", 4, many)));
        }
        int read = 0, refused = 0;
        var (_, start, end) = BoxesOf(good).Single(b => b.Type == "moov");
        for (int k = 0; k < 1500; k++)
        {
            var damaged = good.ToArray();
            for (int n = _random.Next(1, 4); n > 0; n--) damaged[_random.Next(start, end)] = (byte)_random.Next(256);
            if (Read(damaged) is null) refused++; else read++;
        }
        Assert.True(read > 100 && refused > 100, $"{read} read, {refused} refused");
    }

    [Fact]
    public void A_damaged_file_is_refused_and_never_makes_it_fail_in_another_way()
    {
        var (fragments, _) = FragmentedVideo.Make(_dir.Path, 3);
        int read = 0, none = 0, refused = 0;
        for (int k = 0; k < 1500; k++)
        {
            var damaged = fragments.ToArray();
            // In the lists, where it matters: the pictures themselves are not looked at.
            var (_, at, end) = BoxesOf(fragments).Where(b => b.Type is not "mdat").ElementAt(_random.Next(5));
            for (int n = _random.Next(1, 4); n > 0; n--) damaged[_random.Next(at, end)] = (byte)_random.Next(256);
            using var file = new MemoryStream();
            file.Write(damaged);
            try { if (Frugal(() => Mp4Pieces.Finish(file, "screen.mp4")) is null) none++; else read++; }
            catch (InvalidDataException) { refused++; }
        }
        Assert.True(read > 100 && refused > 100, $"{read} read, {none} with nothing in them, {refused} refused");
        Assert.Null(Mp4Pieces.Finish(Written(Array.Empty<byte>())));
        Assert.Null(Mp4Pieces.Finish(Written(new byte[5000])));
        Assert.Null(Mp4Pieces.Finish(Written(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("This is no video. ", 50))))));
    }
}
