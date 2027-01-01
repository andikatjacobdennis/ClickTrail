using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What was recorded is kept whatever ends a recording: the program, the encoder, or one that does not answer any more. The
/// pictures are made up, and the encoder is the system's own.
/// </summary>
[Collection(nameof(RecordingSourcesTests))]
public class RecordingKeptTests : IDisposable
{
    private const int Width = 320, Height = 240;
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static readonly VideoOptions Options = VideoOptions.Defaults with { Pointer = VideoPointer.Apart, FramesPerSecond = 15 };

    /// <summary>A recorder whose pictures become lighter from one to the next, and then begin again.</summary>
    private static ScreenVideoRecorder Recorder(Func<MediaStreamSource, IRandomAccessStream, MediaEncodingProfile, Task>? code = null, double patience = 20)
    {
        int count = 0;
        byte[] Next(ScreenVideoRecorder.GdiFrameGrabber _)
        {
            var p = new byte[Width * Height * 4];
            Array.Fill(p, (byte)(40 + Interlocked.Increment(ref count) * 5 % 200));
            return p;
        }
        return code is null ? new ScreenVideoRecorder { GrabFrame = Next } : new ScreenVideoRecorder { GrabFrame = Next, Code = code, Patience = TimeSpan.FromSeconds(patience) };
    }

    private static void Start(ScreenVideoRecorder recorder, string path) => recorder.Start(path, new PixelRect(0, 0, Width, Height), Options);

    /// <summary>An encoder that codes so many pictures, as the system does, and then does what it is told to.</summary>
    private static Func<MediaStreamSource, IRandomAccessStream, MediaEncodingProfile, Task> Encoder(int pictures, Func<Task> then, Action? coded = null) => async (_, output, profile) =>
    {
        if (pictures > 0) await RecordedFile.CodeAsync(Pictures(pictures, (int)profile.Video.Width, (int)profile.Video.Height), output, profile);
        coded?.Invoke();
        await then();
    };

    private static MediaStreamSource Pictures(int count, int width, int height)
    {
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = (15, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero, CanSeek = false };
        int at = 0;
        source.SampleRequested += (_, e) =>
        {
            if (at == count) return;
            var p = new byte[width * height * 4];
            Array.Fill(p, (byte)(40 + at * 5 % 200));
            var sample = MediaStreamSample.CreateFromBuffer(p.AsBuffer(), TimeSpan.FromSeconds(at++ / 15.0));
            sample.Duration = TimeSpan.FromSeconds(1 / 15.0);
            e.Request.Sample = sample;
        };
        return source;
    }

    /// <summary>Reads a video with the system's reader: how many pictures it has, and when the last one is shown.</summary>
    private static (int Pictures, double Last) Played(string path)
    {
        using var clip = new ClipReader(path, Width);
        Assert.Equal((Width, Height), (clip.Width, clip.Height));
        int pictures = 0;
        double last = -1;
        while (clip.Next() is { } next) { Assert.True(next.At > last); (pictures, last) = (pictures + 1, next.At); }
        return (pictures, last);
    }

    /// <summary>The names of the boxes a file is made of.</summary>
    private static List<string> Boxes(string path)
    {
        using var f = File.OpenRead(path);
        var names = new List<string>();
        var head = new byte[16];
        for (long at = 0; at + 8 <= f.Length;)
        {
            f.Position = at;
            f.ReadAtLeast(head, 8, throwOnEndOfStream: false);
            long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1) size = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
            names.Add(System.Text.Encoding.ASCII.GetString(head, 4, 4));
            at += size == 0 ? f.Length : size;
        }
        return names;
    }

    private static void NothingHolds(string path)
    {
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Assert.False(File.Exists(PictureTimes.PathOf(path)), "Its times are still beside it.");
    }

    /// <summary>What there would be of a video if the program ended now, in a folder of its own.</summary>
    private static string Crashed(string path, string folder)
    {
        var to = Path.Combine(Directory.CreateDirectory(folder).FullName, TrackFiles.Screen);
        foreach (var name in new[] { "", ".times" }.Where(n => File.Exists(path + n)))
            using (var from = new FileStream(path + name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var copy = File.Create(to + name)) from.CopyTo(copy);
        return to;
    }

    [Fact]
    public async Task A_video_that_is_still_being_recorded_can_be_used_up_to_its_last_moments()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        using var recorder = Recorder();
        Start(recorder, path);
        // The program ends here for whoever has only this copy. On a busy computer the encoder takes a while to begin.
        var crashed = Path.Combine(_dir.Path, "crashed");
        var session = new RecordingSession();
        double when = 0;
        for (int k = 0; k < 40 && session.ScreenVideoSeconds < 1; k++)
        {
            await Task.Delay(k == 0 ? 4000 : 500);
            when = recorder.Seconds;
            Crashed(path, crashed);
            TrackFiles.Keep(crashed, new(Array.Empty<RecordedTrack>(), new[] { new VideoPause(1, 2) }));
            session = new RecordingSession();
            TrackFiles.Recover(crashed, session);
        }
        Assert.Equal((TrackFiles.Screen, 1), (session.ScreenVideoFile, session.VideoPauses.Count));
        Assert.InRange(session.ScreenVideoSeconds, 1, when);
        NothingHolds(Path.Combine(crashed, TrackFiles.Screen));
        var (pictures, last) = Played(Path.Combine(crashed, TrackFiles.Screen));
        Assert.InRange(last, session.ScreenVideoSeconds - 0.5, session.ScreenVideoSeconds);
        Assert.InRange(pictures, 3, session.ScreenVideoSeconds * 15 + 1);

        // The recording itself went on: at its end it is a video like any other.
        double seconds = await recorder.StopAsync();
        Assert.Null(recorder.EndsEarlyAt);
        Assert.Equal(seconds, Mp4Pieces.Read(path)[0].Seconds, 0.2);
        Assert.InRange(Played(path).Last, seconds - 0.3, seconds);
        var boxes = Boxes(path);
        Assert.Equal(("ftyp", "moov", 1), (boxes[0], boxes[^1], boxes.Count(b => b == "moov")));
        Assert.DoesNotContain(boxes, b => b is "moof" or "mfra");
        NothingHolds(path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]      // the system's own encoder, for a computer whose graphics card has none
    public async Task Pictures_that_were_left_out_do_not_move_the_others(bool hardware)
    {
        // Each picture says when it was taken: its lightness grows with the time. Some take long, and the encoder is slow to begin.
        var path = Path.Combine(_dir.Path, "screen.mp4");
        var random = new Random(4);
        int copied = 0;
        ScreenVideoRecorder? recorder = null;
        recorder = new ScreenVideoRecorder
        {
            GrabFrame = _ =>
            {
                Interlocked.Increment(ref copied);
                var p = new byte[Width * Height * 4];
                Array.Fill(p, (byte)Math.Min(250, 30 + recorder!.Seconds * 40));
                if (random.Next(5) == 0) Thread.Sleep(random.Next(100, 900));
                return p;
            },
            Code = async (source, output, profile) => { await Task.Delay(700); await RecordedFile.CodeAsync(source, output, profile, hardware); },
        };
        Start(recorder, path);
        await Task.Delay(2500);
        recorder.Pause();
        await Task.Delay(400);
        recorder.Resume();
        await Task.Delay(1500);
        // What a crash would have left is right too, as far as it goes. On a busy computer the encoder is behind: it is asked again until a few pictures are there.
        const int few = 6;
        int left = 0;
        for (int k = 0; k < 60 && left <= few; k++)
        {
            if (k > 0) await Task.Delay(500);
            var crashed = Crashed(path, Path.Combine(_dir.Path, "crashed" + k));
            if (Mp4Pieces.Finish(crashed) is null) continue;
            NothingHolds(crashed);
            left = Shown(crashed);
        }
        Assert.True(left > few, $"only {left} pictures");
        double seconds = await recorder.StopAsync();
        recorder.Dispose();
        Assert.Null(recorder.EndsEarlyAt);
        Assert.InRange(Mp4Pieces.Read(path)[0].Seconds, seconds - 0.01, seconds + 0.08);     // a whole number of frames
        NothingHolds(path);
        Assert.Equal(copied, Shown(path));      // each picture once, however long it is seen

        static int Shown(string path)
        {
            using var clip = new ClipReader(path, Width);
            var taken = new List<(double At, double Taken)>();
            while (clip.Next() is { } next) taken.Add((next.At, (next.Pixels[(120 * Width + 160) * 4] - 30) / 40.0));
            if (taken.Count == 0) return 0;
            Assert.InRange(taken[0].Taken, 0.6, 3);
            Assert.Equal(0, taken[0].At);
            // All but the first, which is there from the start, are shown when they were taken.
            Assert.All(taken.Skip(1).Where(t => t.Taken < 5.4), t => Assert.InRange(t.At - t.Taken, -0.15, 0.15));
            return taken.Count;
        }
    }

    [Fact]
    public async Task A_computer_that_cannot_keep_up_takes_fewer_pictures_and_is_not_left_with_work()
    {
        // Sixty pictures a second are asked for, and there is time for six.
        var path = Path.Combine(_dir.Path, "screen.mp4");
        var copied = new ConcurrentQueue<double>();
        ScreenVideoRecorder? recorder = null;
        recorder = new ScreenVideoRecorder { GrabFrame = _ => { copied.Enqueue(recorder!.Seconds); Thread.Sleep(150); return new byte[Width * Height * 4]; } };
        recorder.Start(path, new PixelRect(0, 0, Width, Height), Options with { FramesPerSecond = 60 });
        for (int k = 0; k < 600 && copied.Count < 24; k++) await Task.Delay(50);
        int before = copied.Count;
        double seconds = await recorder.StopAsync();
        recorder.Dispose();
        Assert.Null(recorder.EndsEarlyAt);
        Assert.InRange(copied.Count - before, 0, 3);      // at the end only the last moment is missing
        var (pictures, last) = Played(path);
        Assert.Equal(copied.Count, pictures);
        Assert.InRange(last, seconds - 0.05, seconds);
        Assert.Equal(60, Mp4Pieces.MomentsOf(path)!.Value, 6);      // each is exactly at one of them, after some seconds too
        NothingHolds(path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_camera_that_gave_nothing_for_hours_is_not_given_a_picture_for_each_moment_of_them(bool hardware)
    {
        // The computer slept in between.
        const double slept = 9 * 3600;
        var path = Path.Combine(_dir.Path, "camera.mp4");
        var file = new CameraFile(path, Width, Height, 15, 1_000_000, (source, output, profile) => RecordedFile.CodeAsync(source, output, profile, hardware));
        for (int k = 0; k < 20; k++)
        {
            var picture = new byte[Width * Height * 3 / 2];
            Array.Fill(picture, (byte)128);
            picture.AsSpan(0, Width * Height).Fill((byte)(40 + k * 9));
            file.Add(picture, 3 + k % 10 / 15.0 + (k < 10 ? 0 : slept));
        }
        var (start, seconds) = (await file.FinishAsync(3 + slept + 10 / 15.0))!.Value;
        Assert.Equal(3, start);
        Assert.Equal(slept + 10 / 15.0, seconds, 6);
        Assert.Equal(seconds, Mp4Pieces.Read(path)[0].Seconds, 2);
        NothingHolds(path);
        using var clip = new ClipReader(path, Width);
        for (int k = 0; k < 20; k++)
        {
            var (pixels, at) = clip.Next()!.Value;
            Assert.Equal(k % 10 / 15.0 + (k < 10 ? 0 : slept), at, 3);
            Assert.InRange(pixels[(100 * Width + 100) * 4], (40 + k * 9 - 16) * 255 / 219.0 - 5, (40 + k * 9 - 16) * 255 / 219.0 + 5);
        }
        Assert.Null(clip.Next());
    }

    [Fact]
    public async Task An_encoder_that_fails_on_the_way_leaves_what_it_wrote()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        var said = new ConcurrentQueue<string>();
        using var recorder = Recorder(Encoder(15, () => throw new IOException("The encoder went away.")));
        recorder.Failed += (_, ex) => said.Enqueue(ex.Message);
        Start(recorder, path);
        for (int k = 0; k < 600 && (said.IsEmpty || recorder.Seconds < 1.8); k++) await Task.Delay(50);
        Assert.Equal("The encoder went away.", Assert.Single(said));     // it is said at once, not at the end
        Assert.True(recorder.IsRecording);
        double seconds = await recorder.StopAsync();
        Assert.True(seconds >= 1.8);
        Assert.Equal(1, recorder.EndsEarlyAt!.Value, 0.1);
        Assert.Equal(15, Played(path).Pictures);
        NothingHolds(path);

        // One that failed before it wrote anything leaves no file.
        var none = Path.Combine(_dir.Path, "none.mp4");
        using var other = Recorder(Encoder(0, () => throw new IOException("There is no encoder.")));
        Start(other, none);
        while (other.Seconds < 0.7) await Task.Delay(50);
        await other.StopAsync();
        Assert.Equal(0, other.EndsEarlyAt);
        Assert.False(File.Exists(none));
    }

    [Fact]
    public async Task An_encoder_that_does_not_answer_does_not_hold_up_the_end()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        var said = new ConcurrentQueue<string>();
        var answer = new TaskCompletionSource();
        var ended = new TaskCompletionSource();
        bool coded = false;
        var silent = Encoder(15, async () => { try { await answer.Task; } finally { ended.TrySetResult(); } }, () => coded = true);
        int recordings = 0;
        using var recorder = Recorder((source, output, profile) => ++recordings == 1 ? silent(source, output, profile) : RecordedFile.CodeAsync(source, output, profile), patience: 0.4);
        recorder.Failed += (_, ex) => said.Enqueue(ex.Message);
        Start(recorder, path);
        for (int k = 0; k < 600 && (!coded || recorder.Seconds < 1.8); k++) await Task.Delay(50);
        var time = Stopwatch.StartNew();
        await recorder.StopAsync();
        Assert.InRange(time.Elapsed.TotalSeconds, 0.3, 15);
        Assert.False(recorder.IsRecording);
        Assert.Equal(1, recorder.EndsEarlyAt!.Value, 0.1);
        Assert.Equal(15, Played(path).Pictures);
        NothingHolds(path);

        // While the next one is recorded it answers after all: nobody hears of it.
        var next = Path.Combine(_dir.Path, "next.mp4");
        Start(recorder, next);
        await Task.Delay(300);
        answer.SetException(new IOException("Too late."));
        await ended.Task;
        await Task.Delay(700);
        double seconds = await recorder.StopAsync();
        Assert.Empty(said);
        Assert.Null(recorder.EndsEarlyAt);
        Assert.Equal(seconds, Mp4Pieces.Read(next)[0].Seconds, 0.2);
        Assert.Equal(1, Mp4Pieces.Read(path)[0].Seconds, 0.1);
    }

    [Fact]
    public async Task A_cameras_file_is_kept_too_when_its_encoder_fails_or_does_not_answer()
    {
        static byte[] Grey() { var p = new byte[Width * Height * 3 / 2]; Array.Fill(p, (byte)128); return p; }
        static void Fill(CameraFile file) { for (int k = 0; k < 30; k++) file.Add(Grey(), 0.5 + k / 15.0); }

        var fails = Path.Combine(_dir.Path, "fails.mp4");
        var file = new CameraFile(fails, Width, Height, 15, 1_000_000, Encoder(15, () => throw new IOException("The encoder went away.")));
        Assert.Null(file.Begins);
        Fill(file);
        Assert.Equal(0.5, file.Begins);
        var (start, seconds) = (await file.FinishAsync(2.5))!.Value;
        Assert.Equal(0.5, start);
        Assert.Equal(1, seconds, 0.1);
        Assert.Equal("The encoder went away.", file.Problem!.Message);
        Assert.Equal(15, Played(fails).Pictures);

        var silent = Path.Combine(_dir.Path, "silent.mp4");
        bool coded = false;
        file = new CameraFile(silent, Width, Height, 15, 1_000_000, Encoder(15, () => Task.Delay(Timeout.Infinite), () => coded = true)) { Patience = TimeSpan.FromSeconds(0.4) };
        Fill(file);
        for (int k = 0; k < 600 && !coded; k++) await Task.Delay(50);
        var time = Stopwatch.StartNew();
        (start, seconds) = (await file.FinishAsync(2.5))!.Value;
        Assert.InRange(time.Elapsed.TotalSeconds, 0.3, 15);
        Assert.Equal((0.5, 1), (start, Math.Round(seconds, 1)));
        Assert.Equal(15, Played(silent).Pictures);

        // Nothing at all was written, although there were pictures: that is said, and there is no file.
        var nothing = Path.Combine(_dir.Path, "nothing.mp4");
        file = new CameraFile(nothing, Width, Height, 15, 1_000_000, Encoder(0, () => throw new IOException("There is no encoder.")));
        Fill(file);
        Assert.Equal("There is no encoder.", (await Assert.ThrowsAsync<IOException>(() => file.FinishAsync(2.5))).Message);
        Assert.False(File.Exists(nothing));
    }
}
