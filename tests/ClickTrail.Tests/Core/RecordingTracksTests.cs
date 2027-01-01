using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What is recorded beside a screen video: sound, a camera, the pointer. No device is opened here: all of them are made up.</summary>
public class RecordingTracksTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();
    private string File_(string name) => Path.Combine(_dir.Path, name);
    private static long Ticks(double seconds) => (long)(seconds * Stopwatch.Frequency);

    // ------------------------------------------------------------------ settings

    [Fact]
    public void Settings_files_of_older_versions_say_the_same_about_the_pointer_and_record_nothing_new()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var hidden = JsonSerializer.Deserialize<VideoOptions>("""{"recordScreen":true,"showCursorInVideo":false}""", web)!;
        var shown = JsonSerializer.Deserialize<VideoOptions>("""{"recordScreen":true,"showCursorInVideo":true}""", web)!;
        Assert.Equal((VideoPointer.Hidden, VideoPointer.InPicture), (hidden.Pointer, shown.Pointer));
        Assert.Equal(VideoQuality.Balanced, shown.Quality);
        Assert.False(shown.Sources.Any);
        Assert.Equal(VideoPointer.InPicture, VideoOptions.Defaults.Pointer);
        Assert.False(VideoOptions.Defaults.Sources.Any);

        var apart = VideoOptions.Defaults with { Pointer = VideoPointer.Apart, Quality = VideoQuality.Sharp, Sources = new() { Microphone = true, MicrophoneName = "Desk microphone", Sound = ComputerSound.OneProgram, Camera = true, CameraSize = "VGA" } };
        var json = JsonSerializer.Serialize(apart, web);
        Assert.Contains("\"showCursorInVideo\":true", json);   // an older version, which cannot keep it apart, shows it
        Assert.DoesNotContain("\"pointer\"", json);
        Assert.Equal(apart, JsonSerializer.Deserialize<VideoOptions>(json, web));
        Assert.Equal(VideoPointer.Hidden, (apart with { Pointer = VideoPointer.Hidden }).Pointer);
        Assert.Equal(VideoPointer.InPicture, (apart with { Pointer = VideoPointer.InPicture }).Pointer);
    }

    [Fact]
    public void The_apps_settings_file_keeps_the_new_choices()
    {
        var service = new JsonFileSettingsService(File_("settings.json"));
        var video = VideoOptions.Defaults with { Pointer = VideoPointer.Apart, Quality = VideoQuality.Small, Sources = new() { Sound = ComputerSound.Everything, CameraName = "Desk camera" } };
        Assert.Empty(service.TryUpdate(new RecorderSettings { Video = video }));
        Assert.Equal(video, new JsonFileSettingsService(File_("settings.json")).Current.Video);
        Assert.NotEmpty(service.TryUpdate(new RecorderSettings { Video = video with { Sources = new() { CameraSize = "Huge" } } }));
        Assert.Empty(service.TryUpdate(new RecorderSettings { Video = video with { Sources = null! } }));   // a file that says null
    }

    [Theory]
    [InlineData(1366, 768, 1366, 768)]
    [InlineData(1365, 767, 1364, 766)]      // even numbers
    [InlineData(5120, 2880, 4096, 2304)]    // the most there is
    [InlineData(5120, 1440, 4096, 1152)]
    [InlineData(1440, 3440, 964, 2304)]
    [InlineData(3840, 2160, 3840, 2160)]
    public void With_the_pointer_kept_apart_a_video_has_the_size_of_what_is_recorded(int width, int height, int expectedWidth, int expectedHeight)
    {
        var apart = VideoOptions.Defaults with { Resolution = "Full HD", Pointer = VideoPointer.Apart };
        var size = ScreenVideoSize.Of(width, height, apart);
        Assert.Equal((expectedWidth, expectedHeight), size);
        // No bars: what is drawn covers the picture, up to the rounding to even numbers.
        var (x, y, w, h) = ScreenVideoSize.Fit(width, height, size.Width, size.Height);
        Assert.True(x is 0 or 1 && y is 0 or 1 && w >= size.Width - 2 && h >= size.Height - 2, $"{x},{y} {w} x {h} in {size}");
        Assert.Equal((1920, 1080), ScreenVideoSize.Of(width, height, apart with { Pointer = VideoPointer.InPicture }));
        Assert.Equal((3840, 2160), ScreenVideoSize.Of(width, height, apart with { Pointer = VideoPointer.Hidden, Resolution = "8K UHD" }));
    }

    [Fact]
    public void What_an_hour_and_a_minute_take_is_told_in_the_right_order()
    {
        Assert.InRange(VideoSources.MegabytesPerHour(1), 340, 350);
        Assert.InRange(VideoSources.MegabytesPerHour(2), 685, 695);
        double last = 0;
        foreach (var q in new[] { VideoQuality.Small, VideoQuality.Balanced, VideoQuality.Sharp })
        {
            var (calm, busy) = q.MegabytesPerMinute(1920, 1080, 30);
            Assert.True(calm > last && busy > calm * 3, $"{q}: {calm} to {busy}");
            Assert.InRange(q.MegabytesPerMinute(3840, 2160, 30).Calm, 2 * calm, 4 * calm);
            last = calm;
        }
        Assert.Equal(90, VideoQuality.Balanced.Level());   // as it was before there was a choice
    }

    // ------------------------------------------------------------------ rules

    [Fact]
    public void A_preset_never_turns_a_microphone_or_a_camera_on()
    {
        var sources = new VideoSources { Microphone = true, MicrophoneName = "Desk microphone", Sound = ComputerSound.Everything, Camera = true };
        var mine = new RecorderSettings { Video = VideoOptions.Defaults with { RecordScreen = true, Sources = sources } };
        // Nothing of the devices is in a preset that is given to others, and one that says so all the same is read without it.
        var store = new PresetStore(File_("presets"));
        store.Save("Mine", "", mine);
        var file = Assert.Single(Directory.GetFiles(File_("presets"), "*", SearchOption.AllDirectories));
        Assert.DoesNotContain("Desk microphone", File.ReadAllText(file));
        Assert.Equal(VideoSources.None, PresetStore.TryRead(file)!.Settings.Video.Sources);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"microphone\": false", "\"microphone\": true"));
        Assert.Contains("\"microphone\": true", File.ReadAllText(file));
        Assert.Equal(VideoSources.None, PresetStore.TryRead(file)!.Settings.Video.Sources);
        // One that was made by hand with a microphone in it does not turn mine on.
        var theirs = new Preset("x", "", mine);
        Assert.False(PresetStore.Apply(new RecorderSettings(), theirs).Video.Sources.Any);
        // Mine stay as they are, unless the preset itself turned the screen video on: then nothing is recorded with it.
        Assert.Equal(sources, PresetStore.Apply(mine, new Preset("y", "", new RecorderSettings())).Video.Sources);
        var off = mine with { Video = mine.Video with { RecordScreen = false } };
        var after = PresetStore.Apply(off, theirs).Video.Sources;
        Assert.False(after.Any);
        Assert.Equal("Desk microphone", after.MicrophoneName);
    }

    [Fact]
    public void An_organisation_can_forbid_sound_and_camera_and_the_users_own_choice_comes_back_without_the_rule()
    {
        var sources = new VideoSources { Microphone = true, Sound = ComputerSound.Everything, Camera = true, CameraName = "Desk camera" };
        var saved = new RecorderSettings { Video = VideoOptions.Defaults with { Sources = sources } };
        var sound = new OrganizationPolicy { DisableSoundRecording = true };
        var camera = new OrganizationPolicy { DisableCameraRecording = true };
        Assert.True(sound.IsManaged && camera.IsManaged);
        var quiet = sound.Enforce(saved);
        Assert.Equal((false, ComputerSound.None, true), (quiet.Video.Sources.Microphone, quiet.Video.Sources.Sound, quiet.Video.Sources.Camera));
        Assert.Equal((true, false), (camera.Enforce(saved).Video.Sources.Microphone, camera.Enforce(saved).Video.Sources.Camera));
        // Saving the settings under the rule does not lose what the user had.
        Assert.Equal(sources, sound.UserPart(quiet, saved).Video.Sources);
        Assert.Equal(sources with { CameraName = "Another" }, camera.UserPart(saved with { Video = saved.Video with { Sources = sources with { Camera = false, CameraName = "Another" } } }, saved).Video.Sources);
        Assert.Contains(sound.Describe(), d => d.Contains("microphone"));
        Assert.Contains(camera.Describe(), d => d.Contains("camera"));
        Assert.Equal(VideoSources.None, new OrganizationPolicy { DisableSoundRecording = true }.Enforce(saved with { Video = saved.Video with { Sources = null! } }).Video.Sources);
    }

    [Fact]
    public void A_problem_report_says_only_whether_a_microphone_or_camera_is_on()
    {
        var text = JsonSerializer.Serialize(Diagnostics.Anonymize(new RecorderSettings { Video = VideoOptions.Defaults with { Sources = new() { Microphone = true, MicrophoneName = "Headset of somebody", CameraName = "Camera of somebody" } } }));
        Assert.Contains("\"microphone\":true", text);
        Assert.DoesNotContain("somebody", text);
    }

    // ------------------------------------------------------------------ the clock

    [Fact]
    public void The_clock_knows_where_the_video_is_and_which_part_of_a_sound_is_in_it()
    {
        var clock = new TrackClock();
        Assert.False(clock.Runs);
        clock.Go(Ticks(100), 0.05);
        clock.Hold(Ticks(110));
        clock.Go(Ticks(130), 10.06);
        Assert.True(clock.Runs);
        Assert.Equal(5.05, clock.At(Ticks(105)), 4);
        Assert.Equal(10.05, clock.At(Ticks(120)), 4);     // the pause
        Assert.Equal(12.06, clock.At(Ticks(132)), 4);
        Assert.Null(clock.During(Ticks(120)));
        Assert.Null(clock.During(Ticks(99)));
        Assert.Equal(12.06, clock.During(Ticks(132))!.Value, 4);

        Assert.Empty(clock.Parts(Ticks(115), 1000, 1000));
        var whole = Assert.Single(clock.Parts(Ticks(104), 1000, 1000));
        Assert.Equal((0, 1000, 0), (whole.Skip, whole.Take, whole.Stretch));
        Assert.Equal(4.05, whole.At, 4);
        var start = Assert.Single(clock.Parts(Ticks(99.75), 1000, 1000));
        Assert.Equal((250, 750), (start.Skip, start.Take));
        Assert.Equal(0.05, start.At, 3);
        var end = Assert.Single(clock.Parts(Ticks(109.6), 1000, 1000));
        Assert.Equal((0, 400), (end.Skip, end.Take));
        // A block that is longer than the pause: its beginning and its end.
        var both = clock.Parts(Ticks(109), 30_000, 1000);
        Assert.Equal(new[] { (0, 1000, 0), (21_000, 9000, 1) }, both.Select(p => (p.Skip, p.Take, p.Stretch)));
        Assert.Equal(10.06, both[1].At, 3);
    }

    // ------------------------------------------------------------------ the sound file

    private static (int Channels, int Rate, short[] Samples) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(b, 0, 4));
        int bytes = BitConverter.ToInt32(b, 40);
        Assert.Equal(b.Length - 44, bytes);
        Assert.Equal(b.Length - 8, BitConverter.ToInt32(b, 4));
        var s = new short[bytes / 2];
        Buffer.BlockCopy(b, 44, s, 0, bytes);
        return (BitConverter.ToInt16(b, 22), BitConverter.ToInt32(b, 24), s);
    }

    /// <summary>
    /// A device whose clock runs faster or slower than the computer's, for an hour. Clicks are played at every minute of the
    /// video, and must be found there in the file.
    /// </summary>
    [Theory]
    [InlineData(1.0005)]      // half a thousandth fast: more than any real device
    [InlineData(0.9997)]
    [InlineData(1.0)]
    public void Sound_stays_in_step_with_the_video_for_an_hour(double device)
    {
        const int Rate = 8000, Block = 80;
        const double Hour = 3600;
        var random = new Random(5);
        long corrected;
        using (var file = new SoundTrackFile(File_("a.wav"), Rate, 1))
        {
            var block = new short[Block];
            long heard = 0, blocks = (long)(Hour * Rate * device / Block);
            for (long k = 0; k < blocks; k++, heard += Block)
            {
                double at = heard / (Rate * device);
                for (int s = 0; s < Block; s++)
                {
                    double moment = (heard + s) / (Rate * device);
                    block[s] = Math.Abs(moment - Math.Round(moment / 60) * 60) < 0.0005 && moment > 1 ? (short)20_000 : (short)0;
                }
                // The moment that a device gives for a block wavers a little.
                file.Add(block, at + random.NextDouble() * 0.002 - 0.001);
                if (k % 5000 == 0 && k > 0) Assert.InRange(file.Seconds - (at + Block / (double)Rate), -0.006, 0.006);
            }
            file.Finish(Hour);
            Assert.Equal(Hour, file.Seconds, 3);
            corrected = file.Corrected;
        }
        long expected = (long)Math.Abs(Hour * Rate * (device - 1));
        Assert.InRange(corrected, expected - Rate / 100, expected + Rate / 100);
        var samples = Read(File_("a.wav")).Samples;
        for (int minute = 1; minute < 60; minute++)
        {
            int middle = minute * 60 * Rate, found = Enumerable.Range(middle - 400, 800).FirstOrDefault(i => samples[i] > 10_000);
            Assert.InRange(found - middle, -60, 60);   // under 8 thousandths of a second
        }
    }

    [Fact]
    public void A_sound_that_begins_late_or_has_gaps_has_silence_there_and_ends_with_the_video()
    {
        const int Rate = 48_000;
        using (var file = new SoundTrackFile(File_("b.wav"), Rate, 2))
        {
            var loud = Enumerable.Repeat((short)9000, Rate / 10 * 2).ToArray();
            for (int k = 0; k < 10; k++) file.Add(loud, 0.7 + k * 0.1, k == 0);         // opened 0.7 seconds late
            file.Rest(4.5);                                                             // nothing was played
            for (int k = 0; k < 10; k++) file.Add(loud, 5.0 + k * 0.1);
            for (int k = 0; k < 10; k++) file.Add(loud, 6.0 + k * 0.1 - 0.35, k == 0);  // these overlap what is there
            file.Finish(8);
        }
        var (channels, rate, s) = Read(File_("b.wav"));
        Assert.Equal((2, Rate, 8 * Rate * 2), (channels, rate, s.Length));
        int At(double seconds) => s[(int)(seconds * Rate) * 2];
        foreach (var (at, value) in new[] { (0.69, 0), (0.71, 9000), (1.69, 9000), (1.71, 0), (4.99, 0), (5.01, 9000), (6.6, 9000), (6.7, 0), (7.99, 0) })
            Assert.True(At(at) == value, $"At {at} seconds: {At(at)}");
        Assert.Throws<ArgumentException>(() => new SoundTrackFile(File_("x.wav"), 48_000, 6));
    }

    [Fact]
    public void After_a_crash_a_sound_file_holds_all_that_was_heard()
    {
        var path = File_("c.wav");
        // What is in the file while it is written: it can be played even before it is repaired.
        using (var file = new SoundTrackFile(path, 48_000, 1))
        {
            for (int k = 0; k < 500; k++) file.Add(new short[480], k * 0.01);
            var copy = new MemoryStream();
            using (var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) other.CopyTo(copy);
            var bytes = copy.ToArray();
            int said = BitConverter.ToInt32(bytes, 40);
            Assert.InRange(said / 96_000.0, 2, 5);
            Assert.True(bytes.Length >= 44 + said);
            File.WriteAllBytes(File_("crash.wav"), bytes.Append((byte)1).ToArray());   // and half a sample
        }
        double length = SoundTrackFile.Repair(File_("crash.wav"))!.Value;
        Assert.InRange(length, 3.9, 5.01);
        Assert.Equal(length, Read(File_("crash.wav")).Samples.Length / 48_000.0, 4);
        Assert.Equal(length, SoundTrackFile.Repair(File_("crash.wav")));               // once more changes nothing
        File.WriteAllBytes(File_("no.wav"), new byte[500]);
        Assert.Null(SoundTrackFile.Repair(File_("no.wav")));
        new SoundTrackFile(File_("empty.wav"), 48_000, 1).Dispose();
        Assert.Null(SoundTrackFile.Repair(File_("empty.wav")));
    }

    [Fact]
    public void A_sound_file_ends_at_the_largest_size_there_is_instead_of_being_broken()
    {
        using (var file = new SoundTrackFile(File_("d.wav"), 8000, 1, most: 44 + 16_000))
        {
            for (int k = 0; k < 20; k++) file.Add(new short[800], k * 0.1);
            Assert.True(file.Full);
            file.Finish(file.Seconds);
        }
        Assert.Equal(8000, Read(File_("d.wav")).Samples.Length);
    }

    [Fact]
    public void The_meter_shows_how_loud_it_is_and_for_how_long_nothing_was_heard()
    {
        var meter = new SoundMeter();
        Assert.Equal(0, meter.Read());
        meter.Heard(new short[] { 0, 5, -8 }, 3);         // the noise of a quiet device
        Assert.Equal(0, meter.Read());
        Assert.Equal(12, meter.QuietFor(12), 3);
        meter.Heard(new short[] { 0, -16_384 }, 4);
        Assert.Equal(0.9, meter.Read(), 2);               // 6 decibels under the loudest
        Assert.Equal(8, meter.QuietFor(12), 3);
        Assert.InRange(meter.Read(), 0.7, 0.8);           // it falls slowly
        meter.Heard(new short[] { short.MinValue }, 5);
        Assert.Equal(1, meter.Read(), 3);
    }

    // ------------------------------------------------------------------ the pointer

    private sealed class FakePointer : IPointerReader
    {
        public Func<double, PointerReading?> At = _ => null;
        public long Begin = TrackClock.Now;
        public int Reads;
        public PointerReading? Read() { Interlocked.Increment(ref Reads); return At(TrackClock.Seconds(TrackClock.Now - Begin)); }
    }

    private static RecordedStep Step(ActionKind action, int x, int y, string? name = null) =>
        new() { Action = action, Pointer = new PixelPoint(x, y), TargetName = name, TargetBounds = name is null ? null : new PixelRect(x - 10, y - 5, 40, 20) };

    [Fact]
    public void The_pointers_track_holds_its_way_its_looks_and_the_presses_that_became_steps()
    {
        var clock = new TrackClock();
        var held = (Left: false, Right: false);
        var (x, shape) = (100, PointerShape.Arrow);
        var pointer = new FakePointer { At = _ => new(new PixelPoint(x, 50), shape, held.Left, held.Right) };
        using var recorder = new PointerRecorder(pointer, clock, File_("pointer.json"), (800, 600), p => new AreaPlace(p.X - 20, p.Y - 10, p.X < 900));
        void At(double seconds, int toX, bool left = false, bool right = false, PointerShape look = PointerShape.Arrow)
        {
            (x, shape, held) = (toX, look, (left, right));
            recorder.Look(Ticks(1000 + seconds));
        }
        clock.Go(Ticks(1000), 0);
        for (int k = 0; k < 60; k++) At(k / 60.0, 100 + k);
        At(1.00, 200, left: true, look: PointerShape.Hand);   // a click
        At(1.08, 200, look: PointerShape.Hand);
        At(2.00, 300, right: true);                           // a press on something that makes no step
        At(2.10, 300);
        At(3.00, 400, left: true);                            // held for a second
        At(4.00, 400);
        At(5.00, 500, left: true); At(5.05, 500); At(5.20, 500, left: true); At(5.26, 500);   // twice
        At(6.00, 950, look: PointerShape.Beam);               // over another window
        recorder.Add(Step(ActionKind.LeftClick, 200, 50, "Save"), 1.02);
        recorder.Add(Step(ActionKind.LeftClick, 400, 50), 3.05);
        recorder.Add(Step(ActionKind.DoubleClick, 500, 50, "Report"), 5.21);
        recorder.Add(new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "Ctrl+S" }, 7);
        recorder.Add(new RecordedStep { Action = ActionKind.KeyPress, Description = "Typed text" }, 7.5);   // no named keys: nothing is kept
        recorder.Add(new RecordedStep { Action = ActionKind.Comment, Comment = "A thought" }, 8);
        recorder.Add(new RecordedStep { Action = ActionKind.MouseWheel, Pointer = new PixelPoint(1, 1) }, 8);
        recorder.Stop();

        var track = PointerTrack.Load(File_("pointer.json"));
        Assert.Equal((800, 600), (track.Width, track.Height));
        Assert.Equal((80.0, 40.0), track.At(0)!.Value);                   // in the recorded area
        Assert.Equal(new[] { PointerShape.Arrow, PointerShape.Hand, PointerShape.Arrow, PointerShape.Hidden }, track.Looks.Select(l => l.Shape));
        Assert.Equal(new[] { (1.0, "left", 1, 180.0), (3.0, "left", 1, 380.0), (5.0, "left", 2, 480.0) }, track.Presses.Select(p => (p.At, p.Button, p.Times, p.X)));
        Assert.Equal(new double?[] { null, 4.0, null }, track.Presses.Select(p => p.Until));
        Assert.Equal(new[] { 170.0, 35, 40, 20 }, track.Presses[0].Bounds);
        Assert.Equal(new[] { "Save", null, "Report" }, track.Presses.Select(p => p.Name));
        Assert.Equal(new PointerKeys(7, "Ctrl+S"), Assert.Single(track.Keys));
    }

    [Fact]
    public async Task The_pointer_is_looked_at_about_sixty_times_a_second_and_not_in_a_pause()
    {
        var clock = new TrackClock();
        var pointer = new FakePointer { At = t => new(new PixelPoint((int)(t * 1000), 5), PointerShape.Arrow) };
        using var recorder = new PointerRecorder(pointer, clock, File_("p.json"), (5000, 100), p => new AreaPlace(p.X, p.Y)) { SaveEvery = TimeSpan.FromSeconds(0.2) };
        recorder.Start();
        await Task.Delay(100);
        Assert.Equal(0, pointer.Reads);   // the video has not begun
        clock.Go(TrackClock.Now, 0);
        var going = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(700);
        clock.Hold(TrackClock.Now);
        await Task.Delay(60);
        int reads = pointer.Reads;
        // On a busy computer the waits themselves last longer, and it is looked at less often: never more than 65 times a second.
        Assert.InRange(reads, 10, 5 + (int)(going.Elapsed.TotalSeconds * 65));
        Assert.True(File.Exists(File_("p.json")), "it is saved on the way, for a crash");
        await Task.Delay(200);
        Assert.InRange(pointer.Reads - reads, 0, 1);
        var track = recorder.Stop();
        Assert.True(track.Path[^1][0] < going.Elapsed.TotalSeconds - 0.15, $"The last place is at {track.Path[^1][0]}");
    }

    // ------------------------------------------------------------------ sources that come and go

    private sealed class FakeSound(string name, int channels = 1) : ISoundSource
    {
        public Action<SoundBlock>? Heard;
        public Action<Exception>? Failed;
        public Exception? Refuse;
        public int Stops, Disposed;
        /// <summary>It opens, or closes, only when this is set; null for one that answers at once.</summary>
        public ManualResetEventSlim? Opens, Closes;
        public int Rate => 48_000;
        public int Channels => channels;
        public string Name => name;
        public void Start(Action<SoundBlock> heard, Action<Exception> failed) { Opens?.Wait(); if (Refuse is not null) throw Refuse; (Heard, Failed) = (heard, failed); }
        public void Stop() { Closes?.Wait(); Stops++; }
        public void Dispose() => Disposed++;
        /// <summary>Plays a steady value for a while, beginning at a moment.</summary>
        public void Say(long from, double seconds, short value)
        {
            const int Block = 480;
            for (int k = 0; k < seconds * 100; k++)
                Heard!(new(Enumerable.Repeat(value, Block * channels).ToArray(), Block * channels, from + Ticks(k * 0.01), k == 0));
        }
    }

    private sealed class FakeDevices : ISoundDevices
    {
        public readonly List<string> Asked = new();
        public readonly Dictionary<string, FakeSound> Made = new();
        public Exception? Refuse;
        public ManualResetEventSlim? MicrophoneOpens, ComputerCloses;
        public IReadOnlyList<string> Microphones => new[] { "Desk microphone", "Headset" };
        private ISoundSource Make(string what, string name, int channels)
        {
            lock (Asked)
            {
                Asked.Add(what);
                return Made[what] = new FakeSound(name, channels) { Refuse = Refuse, Opens = what == "microphone" ? MicrophoneOpens : null, Closes = what == "computer" ? ComputerCloses : null };
            }
        }
        public ISoundSource Microphone(string? name) => Make("microphone", name ?? "Desk microphone", 1);
        public ISoundSource Computer() => Make("computer", "All sound of the computer", 2);
        public ISoundSource Program(string name) => Make("program", name, 2);
    }

    private sealed class FakeCamera : ICameraRecorder
    {
        public string? Path;
        public VideoResolution? Size;
        public Exception? Refuse;
        public Action<Exception>? Failed;
        /// <summary>It opens when this ends; by then it was stopped.</summary>
        public Task? Opening;
        public int Stops;
        public double? Begins { get; set; }
        public Task<IReadOnlyList<string>> CamerasAsync() => Task.FromResult<IReadOnlyList<string>>(new[] { "Desk camera" });
        public async Task<string> StartAsync(string path, string? name, VideoResolution size, TrackClock clock, Action<Exception> failed)
        {
            if (Refuse is not null) throw Refuse;
            if (Opening is not null) { await Opening; throw new IOException("It was stopped before it was open."); }
            (Path, Size, Failed) = (path, size, failed);
            await File.WriteAllBytesAsync(path, new byte[] { 1 });
            return name ?? "Desk camera";
        }
        public Task<(double Start, double Seconds)?> StopAsync(double seconds) { Stops++; return Task.FromResult<(double, double)?>(Path is null ? null : (0.8, seconds - 0.8)); }
    }

    private TrackPlan Plan(VideoSources sources, bool pointer = false, string? program = null) => new(_dir.Path, sources, pointer, (800, 600), p => new AreaPlace(p.X, p.Y), program);

    private static async Task Until(Func<bool> done)
    {
        for (int k = 0; k < 500 && !done(); k++) await Task.Delay(10);
        Assert.True(done(), "It did not happen in five seconds.");
    }

    [Fact]
    public async Task Nothing_is_opened_unless_it_was_turned_on()
    {
        var devices = new FakeDevices { Refuse = new IOException("must not be opened") };
        var camera = new FakeCamera { Refuse = new IOException("must not be opened") };
        using var recorder = new TrackRecorder(devices, camera, new FakePointer());
        var problems = new List<TrackProblem>();
        recorder.Failed += (_, p) => problems.Add(p);
        recorder.Start(Plan(VideoSources.None with { MicrophoneName = "Headset", CameraName = "Desk camera" }), 0);
        await Task.Delay(50);
        Assert.Empty(recorder.States());
        Assert.Empty(await recorder.StopAsync(1));
        Assert.Empty(devices.Asked);
        Assert.Empty(problems);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task Every_source_has_a_file_of_its_own_that_starts_pauses_and_ends_with_the_video()
    {
        var (devices, camera) = (new FakeDevices(), new FakeCamera());
        using var recorder = new TrackRecorder(devices, camera, new FakePointer { At = _ => new(new PixelPoint(3, 4), PointerShape.Arrow) });
        int changed = 0;
        recorder.Changed += (_, _) => Interlocked.Increment(ref changed);
        long begin = TrackClock.Now;
        recorder.Start(Plan(new() { Microphone = true, MicrophoneName = "Headset", Sound = ComputerSound.Everything, Camera = true, CameraSize = "VGA" }, pointer: true), 0);
        Assert.Throws<InvalidOperationException>(() => recorder.Start(Plan(VideoSources.None), 0));
        await Until(() => changed == 3);
        Assert.Equal(new[] { "computer", "microphone" }, devices.Asked.Order());
        Assert.Equal((640, 480), (camera.Size!.Width, camera.Size.Height));
        // The blocks say when they were heard, so the test need not wait: the clock is told what it needs first.
        await Task.Delay(60);
        recorder.Pause();
        double paused = TrackClock.Seconds(TrackClock.Now - begin);
        var microphone = devices.Made["microphone"];
        microphone.Say(begin, 5, 12_000);            // most of it falls into the pause
        devices.Made["computer"].Say(begin, 0.03, 700);
        var states = recorder.States();
        Assert.Equal(new[] { TrackKind.Microphone, TrackKind.System, TrackKind.Camera }, states.Select(s => s.Kind));
        Assert.True(states[0].Level > 0.8 && states[1].Level is > 0.3 and < 0.6 && states[0].Name == "Headset", string.Join(" ", states));
        Assert.Equal(4, recorder.Known().Count);
        var tracks = await recorder.StopAsync(2.5);
        Assert.False(recorder.IsRecording);
        Assert.Equal(new[] { ("pointer.json", 0.0, 2.5), ("microphone.wav", 0, 2.5), ("computer.wav", 0, 2.5), ("camera.mp4", 0.8, 1.7) }, tracks.Select(t => (t.File, t.Start, Math.Round(t.Seconds, 6))));
        Assert.Equal(new[] { null, "Headset", "All sound of the computer", "Desk camera" }, tracks.Select(t => t.Name));
        Assert.Equal((1, 1), (microphone.Stops, microphone.Disposed));
        var (channels, _, sound) = Read(File_("microphone.wav"));
        Assert.Equal((1, 120_000), (channels, sound.Length));
        int loud = sound.Count(v => v == 12_000);
        Assert.InRange(loud / 48_000.0, 0.02, paused + 0.001);     // nothing of the pause
        Assert.Equal(2, Read(File_("computer.wav")).Channels);
        Assert.NotEmpty(PointerTrack.Load(File_("pointer.json")).Path);
    }

    [Fact]
    public async Task A_source_that_fails_is_told_about_and_the_others_go_on()
    {
        var devices = new FakeDevices { Refuse = new IOException("The microphone is used by another program.") };
        var camera = new FakeCamera();
        using var recorder = new TrackRecorder(devices, camera);
        var problems = new System.Collections.Concurrent.ConcurrentQueue<TrackProblem>();
        recorder.Failed += (_, p) => problems.Enqueue(p);
        recorder.Start(Plan(new() { Microphone = true, Sound = ComputerSound.OneProgram, Camera = true }), 0);   // of one program, but none is recorded alone
        // (Each source is started by itself, so the camera can be the last one.)
        await Until(() => problems.Count == 2 && camera.Failed is not null);
        Assert.Contains(problems, p => p.Kind == TrackKind.Microphone && p.Message.Contains("used by another program"));
        Assert.Contains(problems, p => p.Kind == TrackKind.App && p.Message.Contains("one program"));
        Assert.Equal(TrackKind.Camera, Assert.Single(recorder.States()).Kind);
        camera.Failed!(new IOException("The camera was unplugged."));
        Assert.Equal(3, problems.Count);
        Assert.Empty(recorder.States());
        Assert.Equal("camera.mp4", Assert.Single(await recorder.StopAsync(3)).File);
        Assert.False(File.Exists(File_("microphone.wav")));

        // A microphone that is unplugged on the way: what was heard until then is kept, and is not longer than that.
        devices.Refuse = null;
        long begin = TrackClock.Now;
        recorder.Start(Plan(new() { Microphone = true, Sound = ComputerSound.OneProgram }, program: "editor"), 0);
        await Until(() => recorder.States() is { Count: 2 } s && s.All(x => !x.Waiting));
        Assert.Equal("editor", recorder.States().Single(s => s.Kind == TrackKind.App).Name);
        await Task.Delay(120);
        devices.Made["microphone"].Say(begin, 0.1, 5000);
        devices.Made["microphone"].Failed!(new IOException("It was unplugged."));
        Assert.Contains(problems, p => p.Message.Contains("It was unplugged."));
        var tracks = await recorder.StopAsync(9);
        Assert.InRange(tracks.Single(t => t.Kind == TrackKind.Microphone).Seconds, 0.05, 0.11);
        Assert.Equal(9, tracks.Single(t => t.Kind == TrackKind.App).Seconds, 3);   // it played nothing: silence, as long as the video
    }

    [Fact]
    public async Task Stopping_ends_when_devices_do_not_answer()
    {
        using var answer = new ManualResetEventSlim();
        var devices = new FakeDevices { MicrophoneOpens = answer, ComputerCloses = answer };
        var camera = new FakeCamera { Opening = Task.Run(() => answer.Wait()) };
        using var recorder = new TrackRecorder(devices, camera) { Patience = TimeSpan.FromMilliseconds(400) };
        var problems = new System.Collections.Concurrent.ConcurrentQueue<TrackProblem>();
        recorder.Failed += (_, p) => problems.Enqueue(p);
        long begin = TrackClock.Now;
        recorder.Start(Plan(new() { Microphone = true, Sound = ComputerSound.Everything, Camera = true }), 0);
        await Until(() => { lock (devices.Asked) return devices.Made.Count == 2 && devices.Made["computer"].Heard is not null; });
        await Task.Delay(80);
        devices.Made["computer"].Say(begin, 0.05, 900);

        // The microphone and the camera never open, and the computer's sound does not close.
        var time = Stopwatch.StartNew();
        var tracks = await recorder.StopAsync(2);
        Assert.InRange(time.Elapsed.TotalSeconds, 0.3, 30);      // much of it on a busy computer, but it ends
        Assert.False(recorder.IsRecording);
        var track = Assert.Single(tracks);
        Assert.Equal(("computer.wav", 2.0), (track.File, Math.Round(track.Seconds, 6)));     // what was heard until then is there
        Assert.Contains(Read(File_("computer.wav")).Samples, v => v == 900);
        var told = new[] { "The camera did not answer, so nothing of it was recorded.", "The microphone did not answer, so nothing of it was recorded." };
        Assert.Equal(told, problems.Select(p => p.Message).Order());
        Assert.Equal(new[] { "computer.wav" }, Directory.GetFiles(_dir.Path).Select(Path.GetFileName));

        // They answer after all: they are closed, nobody hears of it, and nothing of them comes into the folder.
        answer.Set();
        await Until(() => devices.Made["microphone"].Disposed == 1 && devices.Made["computer"].Disposed == 1);
        Assert.Equal(1, camera.Stops);
        await Task.Delay(60);
        Assert.Equal(2, problems.Count);
        Assert.Equal(new[] { "computer.wav" }, Directory.GetFiles(_dir.Path).Select(Path.GetFileName));

        // And the next recording is like any other.
        camera.Opening = null;
        recorder.Start(Plan(new() { Microphone = true, Camera = true }), 0);
        await Until(() => recorder.States() is { Count: 2 } s && s.All(x => !x.Waiting));
        Assert.Equal(new[] { "camera.mp4", "microphone.wav" }, (await recorder.StopAsync(3)).Select(t => t.File).Order());
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public async Task A_program_that_starts_later_or_again_is_listened_to_then()
    {
        string? running = null;
        var opened = new List<FakeSound>();
        var heard = new List<SoundBlock>();
        using var sound = new FollowedSound("editor", 48_000, 2, () => running, id => { var s = new FakeSound(id, 2) { Refuse = id == "never" ? new IOException("No.") : null }; lock (opened) opened.Add(s); return s; }, look: TimeSpan.FromMilliseconds(10));
        Exception? failed = null;
        sound.Start(b => { lock (heard) heard.Add(b); }, ex => failed = ex);
        Assert.False(sound.Ready);
        running = "1";
        await Until(() => sound.Ready);
        opened[0].Say(TrackClock.Now, 0.02, 5);
        running = null;
        await Until(() => !sound.Ready && opened[0].Disposed == 1);
        running = "2";
        await Until(() => sound.Ready);
        opened[1].Say(TrackClock.Now, 0.02, 6);
        opened[1].Failed!(new IOException("gone"));       // it says so itself: it is looked for again
        await Until(() => opened.Count == 3 && sound.Ready);
        lock (heard)
        {
            var loud = heard.Where(b => b.Count > 0).ToList();
            Assert.Equal(new[] { true, false, true, false }, loud.Select(b => b.Fresh));
        }
        running = "never";
        await Until(() => failed is not null);
        sound.Stop();
        Assert.All(opened.Take(3), s => Assert.Equal(1, s.Disposed));
        using var none = new FollowedSound("Microphone", 48_000, 1, () => null, _ => new FakeSound("x"), "This computer has no microphone.");
        Assert.Equal("This computer has no microphone.", Assert.Throws<IOException>(() => none.Start(_ => { }, _ => { })).Message);
    }

    // ------------------------------------------------------------------ files

    [Fact]
    public void After_a_crash_the_sounds_and_the_pointer_are_found_again()
    {
        using (var file = new SoundTrackFile(File_(TrackFiles.Microphone), 48_000, 1)) { file.Add(new short[48_000 * 3], 0); }   // closed without its end, as after a crash
        new PointerTrack { Width = 10, Height = 10, Path = { new[] { 0.0, 1, 1 }, new[] { 2.5, 2, 2 } } }.Save(File_(TrackFiles.Pointer));
        File.WriteAllBytes(File_(TrackFiles.Screen), new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        TrackFiles.Keep(_dir.Path, new(new[] { new RecordedTrack(TrackKind.Microphone, TrackFiles.Microphone, Name: "Headset") }, new[] { new VideoPause(3, 4) }));
        var session = new RecordingSession();
        Assert.True(TrackFiles.Recover(_dir.Path, session), "the video was not finished");
        Assert.Null(session.ScreenVideoFile);
        Assert.Equal(new[] { (TrackKind.Pointer, 2.5, null), (TrackKind.Microphone, 3.0, (string?)"Headset") }, session.Tracks.Select(t => (t.Kind, t.Seconds, t.Name)));
        Assert.Equal(3 * 48_000, Read(File_(TrackFiles.Microphone)).Samples.Length);
        Assert.True(TrackFiles.Recover(_dir.Path, session));          // once more finds nothing new
        Assert.Equal(2, session.Tracks.Count);
        TrackFiles.Forget(_dir.Path);
        Assert.False(File.Exists(File_(TrackFiles.Journal)));
        File.Delete(File_(TrackFiles.Screen));
        Assert.False(TrackFiles.Recover(_dir.Path, new RecordingSession()));
    }

    [Fact]
    public async Task After_a_crash_the_videos_are_found_again_up_to_their_last_fragment()
    {
        // The camera's first picture comes a moment after it was opened: where that is must be known by then.
        var camera = new FakeCamera();
        using var recorder = new TrackRecorder(cameras: camera);
        int changed = 0;
        recorder.Changed += (_, _) => Interlocked.Increment(ref changed);
        recorder.Start(Plan(new() { Camera = true, CameraName = "Other camera" }), 0);
        await Until(() => changed == 1);
        Assert.Equal(new RecordedTrack(TrackKind.Camera, TrackFiles.Camera, 0, 0, "Other camera"), Assert.Single(recorder.Known()));
        camera.Begins = 1.4;
        await Until(() => changed == 2);
        Assert.Equal(1.4, Assert.Single(recorder.Known()).Start);
        TrackFiles.Keep(_dir.Path, new(recorder.Known(), new[] { new VideoPause(3, 4) }));

        // The program ended in the middle of a fragment.
        var made = Directory.CreateDirectory(File_("made")).FullName;
        var (fragments, whole) = FragmentedVideo.Make(made, sound: false);
        File.WriteAllBytes(File_(TrackFiles.Screen), fragments.AsSpan(0, fragments.Length - 500).ToArray());
        File.WriteAllBytes(File_(TrackFiles.Camera), fragments.AsSpan(0, fragments.Length * 2 / 3).ToArray());
        var session = new RecordingSession();
        Assert.False(TrackFiles.Recover(_dir.Path, session), "nothing is lost but the last moments");
        Assert.Equal(TrackFiles.Screen, session.ScreenVideoFile);
        Assert.Equal(new VideoPause(3, 4), Assert.Single(session.VideoPauses));
        var track = Assert.Single(session.Tracks);
        Assert.Equal((TrackKind.Camera, 1.4, "Other camera"), (track.Kind, track.Start, track.Name));
        double length = Mp4Pieces.Read(whole)[0].Seconds;
        Assert.InRange(session.ScreenVideoSeconds, length / 2, length - 0.1);
        Assert.InRange(track.Seconds, length / 4, session.ScreenVideoSeconds - 0.1);
        Assert.Equal(session.ScreenVideoSeconds, Mp4Pieces.Read(File_(TrackFiles.Screen))[0].Seconds, 3);
        Assert.Equal(track.Seconds, Mp4Pieces.Read(File_(TrackFiles.Camera))[0].Seconds, 3);
    }

    [Fact]
    public void Tracks_outside_the_recordings_folder_are_not_taken_from_a_file()
    {
        File.WriteAllText(File_("microphone.wav"), "x");
        var session = new RecordingSession { ScreenVideoFile = "..\\other.mp4", ScreenVideoSeconds = 5 };
        session.Tracks.AddRange(new[]
        {
            new RecordedTrack(TrackKind.Microphone, "microphone.wav", 0, 5), new RecordedTrack(TrackKind.System, "..\\..\\secret.wav"), new RecordedTrack(TrackKind.App, "C:\\secret.wav"),
            new RecordedTrack(TrackKind.Camera, "gone.mp4"), new RecordedTrack(TrackKind.Microphone, "microphone.wav", double.NaN), null!,
        });
        TrackFiles.Clean(_dir.Path, session);
        Assert.Equal("microphone.wav", Assert.Single(session.Tracks).File);
        Assert.Null(session.ScreenVideoFile);
        session.Tracks = null!;
        TrackFiles.Clean(_dir.Path, session);
        Assert.Empty(session.Tracks);
    }

    [Fact]
    public void The_pointers_track_never_says_more_than_the_steps_do()
    {
        new PointerTrack { Width = 10, Height = 10, Presses = { new PointerPress { At = 1, Name = "Save" }, new PointerPress { At = 2, Name = "Letter to somebody" }, new PointerPress { At = 3 } } }.Save(File_(TrackFiles.Pointer));
        var session = new RecordingSession();
        session.Tracks.Add(new RecordedTrack(TrackKind.Pointer, TrackFiles.Pointer));
        session.Steps.Add(new RecordedStep { TargetName = "Save" });
        session.Steps.Add(new RecordedStep { TargetName = "Letter to (hidden)" });
        Assert.True(TrackFiles.KeepNamesOfSteps(_dir.Path, session));
        Assert.Equal(new[] { "Save", null, null }, PointerTrack.Load(File_(TrackFiles.Pointer)).Presses.Select(p => p.Name));
        Assert.False(TrackFiles.KeepNamesOfSteps(_dir.Path, session));
        Assert.False(TrackFiles.KeepNamesOfSteps(_dir.Path, new RecordingSession()));
    }

    [Theory]
    [InlineData(1280, 720, "1280x720@30")]
    [InlineData(1920, 1080, "1920x1080@30")]
    [InlineData(640, 480, "640x480@30")]
    [InlineData(3840, 2160, "1920x1080@30")]
    public void The_nearest_form_of_a_camera_is_taken(int width, int height, string expected)
    {
        var all = new[]
        {
            new CameraFormat(320, 240, 30, "YUY2"), new CameraFormat(640, 480, 30, "YUY2"), new CameraFormat(640, 480, 30, "NV12"), new CameraFormat(1280, 720, 10, "YUY2"),
            new CameraFormat(1280, 720, 30, "MJPG"), new CameraFormat(1280, 960, 30, "MJPG"), new CameraFormat(1920, 1080, 5, "YUY2"), new CameraFormat(1920, 1080, 30, "MJPG"), new CameraFormat(0, 0, 30, "NV12"),
        };
        var f = all[CameraFormats.Choose(all, width, height)];
        Assert.Equal(expected, $"{f.Width}x{f.Height}@{f.Fps}");
        Assert.Equal(-1, CameraFormats.Choose(Array.Empty<CameraFormat>(), 640, 480));
    }
}
