using System.Buffers.Binary;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Captions as a track in the MP4 itself, which viewers can turn on, off or resize.</summary>
public sealed class CaptionTrackTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>"Speaks" a 440 Hz tone, a second per ten characters.</summary>
    private sealed class ToneNarrator : INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            var s = new short[22050 * Math.Max(1, text.Length / 10)];
            for (int i = 0; i < s.Length; i++) s[i] = (short)(4000 * Math.Sin(2 * Math.PI * 440 * i / 22050.0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, s));
        }
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        var body = parts.SelectMany(p => p).ToArray();
        var b = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)b.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
        body.CopyTo(b, 8);
        return b;
    }
    private static byte[] U32(params uint[] v) { var b = new byte[v.Length * 4]; for (int i = 0; i < v.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(i * 4), v[i]); return b; }

    /// <summary>A small MP4: one track whose two chunks hold "ABCD" and "EFGH", the movie header before or after them.</summary>
    private static byte[] Movie(bool headerFirst)
    {
        var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("isom"), U32(0x200), Encoding.ASCII.GetBytes("isommp42"));
        var mvhd = Box("mvhd", U32(0, 0, 0, 1000, 5000, 0x00010000), new byte[2 + 10], new byte[36], new byte[24], U32(2));
        var tkhd = Box("tkhd", U32(3, 0, 0, 1, 0, 5000), new byte[8 + 8], new byte[36], U32(1280u << 16, 720u << 16));
        byte[] Moov(uint first) => Box("moov", mvhd, Box("trak", tkhd, Box("mdia", Box("minf", Box("stbl", Box("stco", U32(0, 2, first, first + 4)))))));
        var mdat = Box("mdat", Encoding.ASCII.GetBytes("ABCDEFGH"));
        int moovLength = Moov(0).Length;
        return headerFirst
            ? [.. ftyp, .. Moov((uint)(ftyp.Length + moovLength + 8)), .. mdat]
            : [.. ftyp, .. mdat, .. Moov((uint)(ftyp.Length + 8))];
    }

    /// <summary>Every box of the given type, with its payload's offset, searching the containers that lead to them.</summary>
    private static List<(int At, int Size)> Find(byte[] b, string type, int start = 0, int end = -1)
    {
        var found = new List<(int, int)>();
        if (end < 0) end = b.Length;
        for (int at = start; at + 8 <= end;)
        {
            // A box gives its size in 32 bits, or 1 there and its size in the 64 bits after the type (the coded
            // picture's box, when the encoder could not know its size ahead), or 0 for "to the end of the file".
            long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
            int head = 8;
            if (size == 1) { size = (long)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(at + 8)); head = 16; }
            else if (size == 0) size = end - at;
            if (size < head) break;
            var t = Encoding.ASCII.GetString(b, at + 4, 4);
            if (t == type) found.Add((at + head, (int)size - head));
            if (t is "moov" or "trak" or "mdia" or "minf" or "stbl") found.AddRange(Find(b, type, at + 8, at + (int)size));
            if (t == "stsd") found.AddRange(Find(b, type, at + 16, at + (int)size));
            at += (int)size;
        }
        return found;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Captions_go_into_the_mp4_as_a_track_and_the_pictures_still_point_at_their_data(bool headerFirst, bool inPlace)
    {
        var path = Path.Combine(_dir.Path, "movie.mp4");
        var before = Movie(headerFirst);
        File.WriteAllBytes(path, before);
        var cues = Mp4Captions.ParseSrt("1\n00:00:00,500 --> 00:00:01,500\nHello there.\n\n2\n00:00:02,000 --> 00:00:03,250\nDecide once,\nuse everywhere.\n\n");
        Assert.Equal(2, cues.Count);
        Assert.Equal("Decide once,\nuse everywhere.", cues[1].Text);

        var rewriteUpTo = Mp4Captions.RewriteUpTo;
        if (inPlace) Mp4Captions.RewriteUpTo = 0;
        try { Mp4Captions.Embed(path, cues, showByDefault: false); }
        finally { Mp4Captions.RewriteUpTo = rewriteUpTo; }
        var b = File.ReadAllBytes(path);

        // In place, nothing before the end moved: the old header is only marked as free space.
        if (inPlace)
        {
            var moovAt = Find(before, "moov").Single().At - 8;
            Assert.Equal("free", Encoding.ASCII.GetString(b, moovAt + 4, 4));
            Assert.Equal(before.AsSpan(0, moovAt + 4).ToArray(), b.AsSpan(0, moovAt + 4).ToArray());
            Assert.Equal(before.AsSpan(moovAt + 8).ToArray(), b.AsSpan(moovAt + 8, before.Length - moovAt - 8).ToArray());
        }
        Assert.Single(Find(b, "moov"));

        // The picture track's chunks still hold their data.
        var stco = Find(b, "stco").Single();
        Assert.Equal("ABCD", Encoding.ASCII.GetString(b, (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(stco.At + 8)), 4));
        Assert.Equal("EFGH", Encoding.ASCII.GetString(b, (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(stco.At + 12)), 4));

        // A second track: subtitles, listed but not shown at first, numbered 2, with the next number moved on.
        Assert.Equal(2, Find(b, "trak").Count);
        var tkhd = Find(b, "tkhd")[1];
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(tkhd.At)) & 0xFFFFFF);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(tkhd.At + 12)));
        var mvhd = Find(b, "mvhd").Single();
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(mvhd.At + 96)));
        var hdlr = Find(b, "hdlr").Single();
        Assert.Equal("sbtl", Encoding.ASCII.GetString(b, hdlr.At + 8, 4));
        Assert.Single(Find(b, "tx3g"));

        // Its samples: a gap, a cue, a gap, a cue, with the timing of the captions.
        var stts = Find(b, "stts").Single();
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(stts.At + 4)));
        var durations = Enumerable.Range(0, 4).Select(i => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(stts.At + 12 + i * 8))).ToArray();
        Assert.Equal(new uint[] { 500, 1000, 500, 1250 }, durations);
        var co64 = Find(b, "co64").Single();
        int at = (int)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(co64.At + 8));
        var texts = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            int n = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
            texts.Add(Encoding.UTF8.GetString(b, at + 2, n));
            at += 2 + n;
        }
        Assert.Equal(new[] { "", "Hello there.", "", "Decide once,\nuse everywhere." }, texts);
        Assert.Equal(b.Length, at);
    }

    [Fact]
    public async Task A_rendered_video_carries_its_captions_as_a_track_and_still_plays()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()));
        var composition = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "Captions",
              "canvas": { "resolution": "VGA", "captions": true },
              "scenes": [ { "kind": "card", "title": "One", "narration": "First we decide. Then we build.", "seconds": 2 },
                          { "kind": "card", "title": "Two", "narration": "And then we run it.", "seconds": 2 } ] }
            """);
        var output = Path.Combine(_dir.Path, "Captions.mp4");
        await studio.RenderVideoAsync(composition, output, overwrite: false);

        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } keep) File.Copy(output, Path.Combine(keep, "captions-track.mp4"), true);
        var b = File.ReadAllBytes(output);
        Assert.Single(Find(b, "tx3g"));
        var tkhd = Find(b, "tkhd");
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(tkhd[^1].At)) & 0xFFFFFF);   // the picture has captions: off at first

        // The file has one sound track of its own, beside the picture and the captions: read from the file itself.
        var handlers = Find(b, "hdlr").Select(h => Encoding.ASCII.GetString(b, h.At + 8, 4)).ToList();
        Assert.Equal(1, handlers.Count(h => h == "soun"));
        Assert.Equal(1, handlers.Count(h => h == "vide"));

        // The system's own media stack still opens it, with its sound, and can draw a frame. Under a heavy load it
        // has now and then listed no sound track for a file it opened a moment later with one: it is asked again.
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(output);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        for (int attempt = 1; clip.EmbeddedAudioTracks.Count == 0 && attempt < 4; attempt++)
        {
            await Task.Delay(400 * attempt);
            clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        }
        Assert.Single(clip.EmbeddedAudioTracks);
        Assert.True(clip.OriginalDuration > TimeSpan.FromSeconds(3));
        var edit = new global::Windows.Media.Editing.MediaComposition();
        edit.Clips.Add(clip);
        using var thumb = await edit.GetThumbnailAsync(TimeSpan.FromSeconds(1), 320, 240, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
        Assert.True(thumb.Size > 0);
    }
}
