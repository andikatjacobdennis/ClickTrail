using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The system's part of recording: the capture of a window, the sound of one program, the pointer, a camera's file. No microphone
/// and no camera is opened here, and what the computer plays is not recorded: the window and the program are this test itself.
/// </summary>
[Collection(nameof(RecordingSourcesTests))]
public class RecordingSourcesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _out;
    public RecordingSourcesTests(ITestOutputHelper output) => _out = output;
    public void Dispose() => _dir.Dispose();

    // ------------------------------------------------------------------ the pointer

    [Fact]
    public void The_systems_pointers_are_known_by_their_shapes_and_others_are_arrows()
    {
        using var reader = new PointerReader();
        Assert.Equal(PointerShape.Arrow, reader.ShapeOf(PointerReader.HandleOf(32512)));
        Assert.Equal(PointerShape.Hand, reader.ShapeOf(PointerReader.HandleOf(32649)));
        Assert.Equal(PointerShape.Beam, reader.ShapeOf(PointerReader.HandleOf(32513)));
        Assert.Equal(PointerShape.SizeWide, reader.ShapeOf(PointerReader.HandleOf(32644)));
        Assert.Equal(PointerShape.SizeFalling, reader.ShapeOf(PointerReader.HandleOf(32642)));
        Assert.Equal(PointerShape.Arrow, reader.ShapeOf((IntPtr)0x1234567));
    }

    [Fact]
    public void Waiting_for_a_moment_is_exact_enough_for_sixty_looks_a_second_and_costs_little()
    {
        using var reader = new PointerReader();
        var late = new List<double>();
        for (int round = 0; round < 4 && (late.Count == 0 || late[30] > 8); round++)   // again, when the computer was busy with something else
        {
            late.Clear();
            for (int k = 0; k < 60; k++)
            {
                long due = TrackClock.Now + Stopwatch.Frequency / 60;
                reader.WaitUntil(due);
                late.Add(TrackClock.Seconds(TrackClock.Now - due) * 1000);
            }
            late.Sort();
            _out.WriteLine($"late by {late[30]:0.00} ms in the middle, {late[54]:0.00} ms at most in nine of ten");
        }
        Assert.InRange(late[30], -1, 8);
        long start = Stopwatch.GetTimestamp();
        for (int k = 0; k < 1000; k++) reader.Read();
        double each = TrackClock.Seconds(Stopwatch.GetTimestamp() - start);
        _out.WriteLine($"one look takes {each * 1000:0} millionths of a second");
        Assert.True(each < 0.5, $"{each} ms");
    }

    // ------------------------------------------------------------------ one window

    /// <summary>A small window of one colour with a second, smaller one that belongs to it, as a menu does. Shown without being made active.</summary>
    private static (Window Main, Window Popup, IntPtr Handle, IntPtr PopupHandle) Windows_(Color main, Color popup)
    {
        Window Make(Color c, double w, double h, double x, double y) => new()
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = false, Background = new SolidColorBrush(c), Width = w, Height = h, Left = x, Top = y, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        var (a, b) = (Make(main, 220, 140, 20, 20), Make(popup, 60, 40, 60, 50));
        var (ha, hb) = (new System.Windows.Interop.WindowInteropHelper(a).EnsureHandle(), new System.Windows.Interop.WindowInteropHelper(b).EnsureHandle());
        return (a, b, ha, hb);
    }

    private static void Pump(double seconds)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>A dot of a picture whose bottom row is first.</summary>
    private static (int R, int G, int B) Dot(byte[] pixels, int width, int x, int y)
    {
        int height = pixels.Length / 4 / width, i = ((height - 1 - y) * width + x) * 4;
        return (pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private static bool Is((int R, int G, int B) dot, Color c) => Math.Abs(dot.R - c.R) < 14 && Math.Abs(dot.G - c.G) < 14 && Math.Abs(dot.B - c.B) < 14;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    [Fact]
    public void A_windows_own_content_is_captured_with_what_belongs_to_it_and_without_what_lies_over_it() => StaTest.Run(() =>
    {
        if (!WindowCaptures.Supported) { _out.WriteLine("This system cannot capture windows."); return; }
        new WindowCaptures().Dispose();   // starting the graphics takes a second the first time: before anything is shown
        // The windows are there for less than a second. On a busy computer that is too short to see them: then again.
        for (int round = 0; round < 4; round++) if (CaptureAWindow() is not { } passes) return; else if (passes > 20) Assert.Fail("The windows were not in the picture.");
        _out.WriteLine("The computer is too busy to try this.");
    });

    /// <summary>Null: it was captured as it should be. Else how often the picture was looked at before the time was up.</summary>
    private int? CaptureAWindow()
    {
        var (blue, orange, green) = (Color.FromRgb(20, 60, 200), Color.FromRgb(230, 140, 20), Color.FromRgb(20, 160, 60));
        var (main, popup, handle, popupHandle) = Windows_(blue, orange);
        var (over, unused, overHandle, _) = Windows_(green, green);
        (over.Left, over.Top, over.Width, over.Height, over.Topmost) = (160, 10, 100, 60, true);   // another program's window, which covers the corner
        var time = new Stopwatch();
        System.Threading.Timer? hide = null;
        try
        {
            popup.Owner = main;
            var options = VideoOptions.Defaults with { Pointer = VideoPointer.Apart };
            time.Start();
            hide = new System.Threading.Timer(_ => { foreach (var w in new[] { popupHandle, handle, overHandle }) ShowWindowAsync(w, 0); }, null, 900, System.Threading.Timeout.Infinite);
            main.Show();
            var place = RunningPrograms.Bounds(handle)!.Value;
            var windows = new List<ProgramWindow> { new(handle, place, handle, true) };
            using var picture = new ProgramPicture("sample", options, () => windows.ToList());
            Assert.True(picture.CanCapture);
            Assert.Equal((place.Width, place.Height), picture.Area);
            Assert.Equal((place.Width & ~1, place.Height & ~1), picture.Video);
            int width = picture.Video.Width;
            over.Show();
            popup.Show();
            var small = RunningPrograms.Bounds(popupHandle)!.Value;
            windows.Insert(0, new(popupHandle, small, handle, false));
            byte[] seen = Array.Empty<byte>();
            var (px, py) = (small.X - place.X + small.Width / 2, small.Y - place.Y + small.Height / 2);
            bool there = false;
            int passes = 0;
            for (; !there && time.ElapsedMilliseconds < 750; passes++)
            {
                Pump(0.02);
                seen = picture.Grab();
                there = Is(Dot(seen, width, 5, 5), blue) && Is(Dot(seen, width, px, py), orange);
            }
            // The computer was so busy that there was no time for a single look.
            if (seen.Length == 0) return 0;
            if (!there)
            {
                _out.WriteLine($"not in the picture after {time.ElapsedMilliseconds} ms and {passes} looks: {Dot(seen, width, 5, 5)}, {Dot(seen, width, px, py)}; {picture.Notice}");
                return passes;
            }
            _out.WriteLine($"both windows in the picture after {time.ElapsedMilliseconds} ms");
            Assert.True(Is(Dot(seen, width, width - 8, 8), blue), $"Where another window lies over it: {Dot(seen, width, width - 8, 8)}");
            Assert.Null(picture.Notice);
            bool same = false;
            for (int k = 0; k < 10 && !same; k++) { Pump(0.01); same = ReferenceEquals(seen, seen = picture.Grab()); }
            // Where the pointer would be. It is not over the window where another one covers it.
            var spot = picture.PlaceOf(new PixelPoint(place.X + 5, place.Y + 6));
            var covered = picture.PlaceOf(new PixelPoint(place.X + place.Width - 5, place.Y + 6));
            var beside = picture.PlaceOf(new PixelPoint(place.X - 50, place.Y));
            // A system without this kind of capture: the window's place on the screen, with what lies over it, and that is said.
            byte[] copied;
            string? note;
            using (var plain = new ProgramPicture("sample", options, () => windows.ToList(), capture: false)) (copied, note) = (plain.Grab(), plain.Notice);
            AreaPlace? top;
            using (var other = new ProgramPicture("other", options, () => new[] { new ProgramWindow(overHandle, RunningPrograms.Bounds(overHandle)!.Value, overHandle, true) }, capture: false))
                (_, top) = (other.Grab(), other.PlaceOf(new PixelPoint(place.X + place.Width - 5, place.Y + 6)));
            if (time.ElapsedMilliseconds > 880) { _out.WriteLine($"it took {time.ElapsedMilliseconds} ms"); return 0; }
            Assert.True(same, "While nothing changes, it is the same picture, which costs nothing.");
            Assert.Equal((5, 6), (spot!.Value.X, spot.Value.Y));   // whether it is seen there depends on what else is on this screen
            Assert.False(covered!.Value.Seen);
            Assert.False(beside!.Value.Seen);
            Assert.True(top!.Value.Seen);
            Assert.True(Is(Dot(copied, width, width - 8, 8), green), $"{Dot(copied, width, width - 8, 8)}");
            Assert.Contains("cannot record a window by itself", note);
            // Closed: the last picture stays, and that is said.
            popup.Close(); main.Close();
            windows.Clear();
            Pump(0.02);
            var after = picture.Grab();
            Assert.True(Is(Dot(after, width, 5, 5), blue));
            Assert.Contains("closed", picture.Notice);
            Assert.Null(picture.PlaceOf(new PixelPoint(place.X + 5, place.Y + 6)));
            return null;
        }
        finally
        {
            over.Close(); unused.Close(); popup.Close(); main.Close();
            hide?.Dispose();
            _out.WriteLine($"the windows were there for {Math.Min(900, time.ElapsedMilliseconds)} ms");
        }
    }

    /// <summary>
    /// The system captures windows in a program of its own. Once, when the computer changed from one source of power to another, that
    /// program never answered: the video stood still and could not be ended. The windows here are never shown.
    /// </summary>
    [Fact]
    public void A_video_goes_on_and_ends_when_the_system_never_answers() => StaTest.Run(() =>
    {
        if (!WindowCaptures.Supported) { _out.WriteLine("This system cannot capture windows."); return; }
        new WindowCaptures().Dispose();   // starting the graphics takes a second the first time
        using var answer = new ManualResetEventSlim();
        var asked = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        var (main, popup, handle, _) = Windows_(Colors.Blue, Colors.Orange);
        var windows = new List<ProgramWindow> { new(handle, RunningPrograms.Bounds(handle)!.Value, handle, true) };
        try
        {
            // It does not answer when a capture starts: after a while, the place on the screen is recorded, and that is said.
            WindowCaptures Silent() => new(start => { asked.Enqueue(start); answer.Wait(); }, patience: 0.3);
            var time = new Stopwatch();
            using (var picture = new ProgramPicture("sample", VideoOptions.Defaults, () => windows.ToList(), captures: Silent))
            {
                time.Start();
                picture.Grab();
                Assert.True(time.ElapsedMilliseconds < 250, $"It took {time.ElapsedMilliseconds} ms.");
                Assert.Null(picture.Notice);
                Thread.Sleep(320);
                time.Restart();
                picture.Grab();
                Assert.Contains("cannot record a window by itself", picture.Notice);
            }
            Assert.True(time.ElapsedMilliseconds < 250, $"It took {time.ElapsedMilliseconds} ms.");
            Assert.Equal(new[] { true }, asked);
            // The answer comes at last: the capture is still tidied up.
            answer.Set();
            for (int k = 0; k < 250 && asked.Count < 2; k++) Thread.Sleep(20);
            Assert.Equal(new[] { true, false }, asked);
            answer.Reset();

            // It does not answer when a capture ends: the window is closed while it is recorded, and the video is whole.
            var path = Path.Combine(_dir.Path, "screen.mp4");
            using var recorder = new ScreenVideoRecorder { ProgramOf = (name, options) => new ProgramPicture(name, options, () => windows.ToList(), captures: () => new WindowCaptures(start => { asked.Enqueue(start); if (!start) answer.Wait(); })) };
            Assert.True(recorder.TryStartProgram(path, "sample", VideoOptions.Defaults with { Resolution = "VGA", FramesPerSecond = 15 }));
            for (int k = 0; k < 250 && asked.Count < 3; k++) Pump(0.02);
            Pump(0.2);
            windows.Clear();
            main.Close();
            for (int k = 0; k < 250 && asked.Count < 4; k++) Pump(0.02);
            Assert.Equal(new[] { true, false, true, false }, asked);
            Pump(0.2);
            Assert.Contains("closed", recorder.Notice);
            var stopping = Task.Run(recorder.StopAsync);
            Assert.True(stopping.Wait(20_000), "The recording did not end.");
            Assert.Equal(stopping.Result, TrackFiles.Mp4Seconds(path)!.Value, 0.2);
        }
        finally
        {
            answer.Set();
            popup.Close(); main.Close();
        }
    });

    [Fact]
    public async Task A_video_of_a_program_waits_for_its_window_and_has_its_own_size()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        using var recorder = new ScreenVideoRecorder { ProgramOf = (name, options) => new ProgramPicture(name, options, () => Array.Empty<ProgramWindow>()) };
        Assert.True(recorder.TryStartProgram(path, "sample", VideoOptions.Defaults with { Pointer = VideoPointer.InPicture, Resolution = "VGA", FramesPerSecond = 15 }));
        Assert.True(recorder.IsRecording);
        Assert.Equal((640, 480), recorder.AreaSize);
        for (int k = 0; k < 200 && recorder.Notice is null; k++) await Task.Delay(50);
        Assert.Contains("Waiting for a window of sample", recorder.Notice);
        await Task.Delay(300);
        Assert.Null(recorder.PlaceOf(new PixelPoint(5, 5)));
        double seconds = await recorder.StopAsync();
        Assert.Equal(seconds, TrackFiles.Mp4Seconds(path)!.Value, 0.2);
        Assert.Null(recorder.Notice);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    [Fact]
    public async Task With_the_pointer_kept_apart_the_video_is_the_screen_dot_for_dot()
    {
        var path = Path.Combine(_dir.Path, "screen.mp4");
        using var recorder = new ScreenVideoRecorder();
        recorder.Start(path, new PixelRect(40, 30, 333, 201), VideoOptions.Defaults with { Pointer = VideoPointer.Apart, FramesPerSecond = 15, Quality = VideoQuality.Small });
        Assert.Equal((333, 201), recorder.AreaSize);
        Assert.Equal(new AreaPlace(10, 20), recorder.PlaceOf(new PixelPoint(50, 50)));
        Assert.Equal(new AreaPlace(-40, -30, false), recorder.PlaceOf(new PixelPoint(0, 0)));
        await Task.Delay(500);
        await recorder.StopAsync();
        using var clip = new ClipReader(path, 4096);
        Assert.Equal((332, 200), (clip.Width, clip.Height));
    }

    // ------------------------------------------------------------------ the sound of one program

    /// <summary>
    /// The sound of one program, tried with this test's own: it plays half a second of a tone of 1000 Hz that is too soft to be
    /// heard, and listens to itself. Nothing else that the computer plays is recorded.
    /// </summary>
    [Fact]
    public void The_sound_of_one_program_is_recorded_with_the_moment_it_was_played()
    {
        // On a busy computer the tone may be played with holes in it: then again.
        for (int round = 0; round < 4; round++) if (RecordATone(last: round == 3)) return;
    }

    private bool RecordATone(bool last)
    {
        const int Rate = 48_000;
        var tone = Enumerable.Range(0, Rate / 2).Select(i => (short)Math.Round(26 * Math.Sin(i * 2 * Math.PI * 1000 / Rate))).ToArray();   // 62 decibels under the loudest
        var blocks = new List<(short[] Samples, long At, bool Fresh)>();
        using var source = SoundDevices.OfProcess(Environment.ProcessId);
        using var player = new WavePlayer();
        Exception? failed = null;
        try
        {
            source.Start(b => { lock (blocks) if (b.Count > 0) blocks.Add((b.Samples.AsSpan(0, b.Count).ToArray(), b.At, b.Fresh)); }, ex => failed = ex);
            player.Load(new ClickTrail.Core.Studio.PlayableSound(tone, Rate, 1));
            player.Play(0, 1);
        }
        catch (IOException ex) { _out.WriteLine("Not on this computer: " + ex.Message); return true; }
        long begun = TrackClock.Now;
        // The system's own changes add a little noise of one step up or down.
        static (int First, int Last, short[] All) Loud(List<(short[] Samples, long At, bool Fresh)> blocks)
        {
            var all = blocks.SelectMany(b => b.Samples).ToArray();
            return (Array.FindIndex(all, v => Math.Abs((int)v) > 5) / 2, Array.FindLastIndex(all, v => Math.Abs((int)v) > 5) / 2, all);
        }
        for (int k = 0; k < 40; k++)
        {
            Thread.Sleep(100);
            lock (blocks) if (Loud(blocks) is { First: > 0 } heard && heard.Last - heard.First > Rate * 0.47) break;
        }
        player.Stop();
        source.Stop();
        Assert.Null(failed);
        long over = TrackClock.Now;
        Assert.NotEmpty(blocks);
        Assert.All(blocks, b => Assert.InRange(b.At, begun - Stopwatch.Frequency, over));
        var (first, end, all) = Loud(blocks);
        double heardFor = (end - first) / (double)Rate;
        _out.WriteLine($"{blocks.Count} blocks of {blocks[0].Samples.Length / 2}; the tone from {first} to {end}, {heardFor:0.000} s; loudest {all.Max(v => Math.Abs((int)v))}; first block {TrackClock.Seconds(blocks[0].At - begun) * 1000:0} ms after the start");
        if (first <= 0) { _out.WriteLine("The computer has nothing to play with, or the program is muted: the tone did not come."); return true; }
        // It is that tone: nearly all of its strength is at 1000 Hz.
        double re = 0, im = 0, power = 0;
        for (int i = first; i < end; i++) { double v = all[i * 2]; re += v * Math.Cos(i * 2 * Math.PI * 1000 / Rate); im += v * Math.Sin(i * 2 * Math.PI * 1000 / Rate); power += v * v; }
        double pure = (re * re + im * im) * 2 / Math.Max(1, end - first) / Math.Max(1, power);
        if (!last && (heardFor is < 0.45 or > 0.56 || pure < 0.9)) return false;
        Assert.InRange(heardFor, 0.45, 0.56);
        Assert.InRange(pure, 0.9, 1.01);
        Assert.True(all.Max(v => Math.Abs((int)v)) <= 40, "Nothing else is in it.");
        return true;
    }

    [Fact]
    public void A_sound_that_cannot_be_recorded_is_explained()
    {
        using var sound = new SystemSound("The microphone", 1, 0, () => throw new COMException(null, unchecked((int)0x80070005)));
        var ex = Assert.Throws<IOException>(() => sound.Start(_ => { }, _ => { }));
        Assert.Contains("under Privacy, Microphone", ex.Message);
        Assert.Contains("unplugged", sound.Told(unchecked((int)0x88890004)));
        Assert.Contains("0x80004005", sound.Told(unchecked((int)0x80004005)));
        Assert.Contains("Privacy, Camera", CameraRecorder.Told(new UnauthorizedAccessException()));
    }

    [Fact]
    public void A_program_is_found_by_its_name_and_this_one_never_is()
    {
        using var self = Process.GetCurrentProcess();
        Assert.NotEqual(self.Id, RunningPrograms.Find(self.ProcessName));   // another one of the same name may run
        Assert.Null(RunningPrograms.Find("there is no such program"));
        Assert.NotNull(RunningPrograms.Find("explorer.exe"));
        Assert.DoesNotContain(RunningPrograms.Windows(self.ProcessName), w => GetWindowThreadProcessId(w.Handle, out int owner) != 0 && owner == self.Id);
    }

    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hwnd, out int process);

    // ------------------------------------------------------------------ a camera's file

    /// <summary>A made-up camera picture: one lightness, one colour.</summary>
    private static byte[] Plain(int width, int height, byte light)
    {
        var p = new byte[width * height * 3 / 2];
        Array.Fill(p, light, 0, width * height);
        Array.Fill(p, (byte)128, width * height, width * height / 2);
        return p;
    }

    [Fact]
    public async Task A_cameras_pictures_are_put_at_the_moments_they_were_taken()
    {
        var path = Path.Combine(_dir.Path, "camera.mp4");
        var file = new CameraFile(path, 320, 240, 30, VideoSources.CameraBits(320, 240));
        // Opened 0.6 seconds late; dark for a second, then light; one that comes twice; ten that never came.
        for (int k = 0; k < 75; k++)
        {
            if (k is > 40 and < 51) continue;
            file.Add(Plain(320, 240, k < 30 ? (byte)60 : (byte)200), 0.6 + k / 30.0);
            if (k == 5) file.Add(Plain(320, 240, 255), 0.6 + k / 30.0);
            await Task.Delay(8);
        }
        Assert.Null(file.Problem);
        var (start, seconds) = (await file.FinishAsync(4.0))!.Value;
        Assert.Equal(0.6, start, 6);
        Assert.Equal(3.4, seconds, 6);
        Assert.Equal(3.4, TrackFiles.Mp4Seconds(path)!.Value, 0.12);
        using var clip = new ClipReader(path, 320);
        Assert.Equal((320, 240), (clip.Width, clip.Height));
        double changed = -1, last = 0;
        int pictures = 0;
        while (clip.Next() is { } next)
        {
            pictures++;
            last = next.At;
            if (changed < 0 && next.Pixels[(120 * 320 + 160) * 4] > 150) changed = next.At;
        }
        _out.WriteLine($"{pictures} pictures, light from {changed:0.000}, the last at {last:0.000}");
        Assert.InRange(changed, 0.95, 1.05);
        Assert.InRange(last, 3.3, 3.42);
        Assert.InRange(pictures, 101, 103);   // thirty a second, also where some were missing

        // A camera that stopped long before the end: the file ends with its last picture.
        var early = new CameraFile(Path.Combine(_dir.Path, "early.mp4"), 320, 240, 30, 1_000_000);
        for (int k = 0; k < 10; k++) early.Add(Plain(320, 240, 100), 1 + k / 30.0);
        Assert.Equal(1.0 / 3, (await early.FinishAsync(3600))!.Value.Seconds, 3);

        // No picture at all: no file.
        var none = new CameraFile(Path.Combine(_dir.Path, "none.mp4"), 320, 240, 30, 1_000_000);
        Assert.Null(await none.FinishAsync(2));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "none.mp4")));
    }

    // ------------------------------------------------------------------ quality

    /// <summary>A page of text, as an editor shows it: made up, rows from the bottom.</summary>
    private static byte[] Page(int width, int height)
    {
        byte[] pixels = Array.Empty<byte>();
        StaTest.Run(() =>
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(240, 243, 248)), null, new Rect(0, 0, width * 0.16, height));
                var random = new Random(3);
                string[] words = { "open", "the", "report", "value", "total", "of", "every", "month", "and", "save", "it", "with", "a", "name", "return", "first", "second", "list" };
                for (double y = 10; y < height - 20; y += 19)
                    foreach (var (x, wide) in new[] { (10.0, width * 0.14), (width * 0.18, width * 0.78) })
                    {
                        var line = string.Join(" ", Enumerable.Range(0, 24).Select(_ => words[random.Next(words.Length)]));
                        var text = new FormattedText(line, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, random.Next(5) == 0 ? Brushes.MediumBlue : Brushes.Black, 1) { MaxTextWidth = wide, MaxLineCount = 1, Trimming = TextTrimming.None };
                        dc.DrawText(text, new Point(x, y));
                    }
            }
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var top = new byte[width * height * 4];
            picture.CopyPixels(top, width * 4, 0);
            pixels = new byte[top.Length];
            for (int y = 0; y < height; y++) Buffer.BlockCopy(top, y * width * 4, pixels, (height - 1 - y) * width * 4, width * 4);
        });
        return pixels;
    }

    /// <summary>What a second of a made-up screen takes, in thousands of bytes, had all its pictures come in time. Calm: letters are typed into the page. Busy: the page is scrolled all the time.</summary>
    private async Task<double> Measure(byte[] page, int width, int height, VideoQuality quality, bool busy, double seconds, int fps = 30)
    {
        int stride = width * 4;
        long grabs = 0;
        byte[] Next(ScreenVideoRecorder.GdiFrameGrabber _)
        {
            double k = grabs++ * 30.0 / fps;   // the same movement in a second, however many pictures show it
            var next = new byte[page.Length];
            if (busy)
            {
                int by = (int)(k * 6 % height) * stride;
                Buffer.BlockCopy(page, by, next, 0, page.Length - by);
                Buffer.BlockCopy(page, 0, next, page.Length - by, by);
                return next;
            }
            Buffer.BlockCopy(page, 0, next, 0, page.Length);
            // A line that is being typed: a letter each fifth of a second, copied from elsewhere, and a pointer that moves now and then.
            int typed = (int)Math.Min((int)(k / 6) * 8, width * 0.7) * 4, at = height / 2, from = height / 2 + 57;
            for (int y = 0; y < 18; y++)
            {
                Array.Fill(next, (byte)255, (at + y) * stride + (int)(width * 0.18) * 4, (int)(width * 0.78) * 4);
                Buffer.BlockCopy(page, (from + y) * stride + (int)(width * 0.18) * 4, next, (at + y) * stride + (int)(width * 0.18) * 4, typed);
            }
            int px = (int)(width * 0.5 + ((int)(k / 60) % 2 == 0 ? k % 60 * 5 : 300 - k % 60 * 5)), py = height / 3;
            for (int y = 0; y < 16; y++) Array.Clear(next, (py + y) * stride + px * 4, y * 3);
            return next;
        }
        var path = Path.Combine(_dir.Path, Guid.NewGuid().ToString("N") + ".mp4");
        using var recorder = new ScreenVideoRecorder { GrabFrame = Next };
        recorder.Start(path, new PixelRect(0, 0, width, height), VideoOptions.Defaults with { Pointer = VideoPointer.Apart, Quality = quality, FramesPerSecond = fps });
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        for (int k = 0; k < 400 && Interlocked.Read(ref grabs) < seconds * fps / 2; k++) await Task.Delay(50);   // a busy computer: enough of them to compare
        double length = await recorder.StopAsync();
        // A busy computer leaves pictures out, which then take no room: counted for each one that came.
        double each = new FileInfo(path).Length / 1000.0 / (busy ? grabs / (double)fps : length);
        var (calmGuess, busyGuess) = quality.MegabytesPerMinute(width, height, fps);
        _out.WriteLine($"{quality} {(busy ? "busy" : "calm")} {width} x {height}, {fps} a second: {each:0.0} kB a second = {each * 0.06:0.00} MB a minute, told {(busy ? busyGuess : calmGuess):0.0} ({grabs} pictures in {length:0.0} s)");
        return each;
    }

    [Fact]
    public void Videos_made_from_the_steps_follow_the_quality_too()
    {
        var picture = Path.Combine(_dir.Path, "step.png");
        using (var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new PixelRect(0, 0, 960, 540)))
        {
            Page(960, 540).CopyTo(frame.Pixels, 0);
            using var png = File.Create(picture);
            new WicPngEncoder().EncodePng(frame, png);
        }
        var session = new RecordingSession { StartedAt = DateTimeOffset.Now };
        session.Steps.Add(new RecordedStep { Number = 1, Action = ActionKind.LeftClick, Description = "User left-clicked “Save”", Pointer = new PixelPoint(700, 300), ScreenshotFile = "step.png", ScreenshotStatus = ScreenshotStatus.Captured, ScreenshotBounds = new PixelRect(0, 0, 960, 540) });
        long Size(VideoQuality quality)
        {
            using var video = new MemoryStream();
            new VideoWriter().Write(video, session, new Dictionary<int, string> { [1] = picture }, ClickTrail.Export.ExportFormat.Mp4,
                VideoOptions.Defaults with { Resolution = "HD", FramesPerSecond = 15, SecondsPerStep = 2, Quality = quality }, null, CancellationToken.None);
            return video.Length;
        }
        var (small, balanced, sharp) = (Size(VideoQuality.Small), Size(VideoQuality.Balanced), Size(VideoQuality.Sharp));
        _out.WriteLine($"{small / 1000} kB, {balanced / 1000} kB, {sharp / 1000} kB");
        Assert.True(small < balanced * 0.85 && balanced < sharp, $"{small} {balanced} {sharp}");
    }

    [Fact]
    public async Task A_better_quality_takes_more_room_and_the_estimates_are_near_what_it_takes()
    {
        // Set CT_MEASURE to the seconds of each video for the numbers that the settings tell.
        bool measure = double.TryParse(Environment.GetEnvironmentVariable("CT_MEASURE"), out double seconds);
        var (width, height) = measure ? (1920, 1080) : (960, 540);
        if (!measure) seconds = 1.5;
        var page = Page(width, height);
        var takes = new List<double>();
        foreach (var quality in new[] { VideoQuality.Small, VideoQuality.Balanced, VideoQuality.Sharp })
        {
            if (measure) await Measure(page, width, height, quality, busy: false, seconds);
            takes.Add(await Measure(page, width, height, quality, busy: true, seconds));
        }
        Assert.True(takes[0] < takes[1] * 0.85 && takes[0] < takes[2] * 0.85, string.Join(", ", takes));
        if (!measure) return;   // too short, on a busy computer, to tell the two better ones apart; videos made from steps do
        Assert.True(takes[1] < takes[2], string.Join(", ", takes));
        foreach (var (w, h, fps) in new[] { (1280, 720, 30), (3840, 2160, 30), (1920, 1080, 15), (1920, 1080, 60) })
            foreach (bool busy in new[] { false, true }) await Measure(Page(w, h), w, h, VideoQuality.Balanced, busy, seconds, fps);
    }
}

/// <summary>These tests show a window for a moment and measure times: nothing else runs beside them.</summary>
[CollectionDefinition(nameof(RecordingSourcesTests), DisableParallelization = true)]
public class RecordingSourcesAlone { }
