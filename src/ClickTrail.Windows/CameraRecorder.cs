using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using ClickTrail.Core.Video;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Records a camera with the system's own camera functions, into an MP4 without sound. Every picture comes with the moment it was
/// taken, and is put at that moment of the screen video; pictures from a pause are left out. The camera is on, with its light,
/// from the start until the stop. It can also be only looked at, and films then when it is asked to.
/// </summary>
public sealed class CameraRecorder : ICameraRecorder, ILiveCamera, IDisposable
{
    /// <summary>What the open camera gives: how large its pictures are, and how many come in a second.</summary>
    private sealed record Given(int Width, int Height, int Rate);

    private MediaCapture? _camera;
    private MediaFrameReader? _reader;
    private volatile CameraFile? _file;
    private volatile TrackClock _clock = new();
    private volatile Action<CameraPicture>? _seen;
    private volatile Given? _gives;
    private Action<Exception>? _failed;
    /// <summary>Counts starts and stops: what still answers to an earlier one is of no interest any more.</summary>
    private int _told, _turn;

    public double? Begins => _file?.Begins;

    public async Task<IReadOnlyList<string>> CamerasAsync()
    {
        try { return (await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)).Select(d => d.Name).Distinct().ToList(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    public Task<string> StartAsync(string path, string? name, VideoResolution size, TrackClock clock, Action<Exception> failed)
    {
        (_clock, _seen) = (clock, null);
        return OpenAsync(path, name, size, failed);
    }

    public Task<string> OpenAsync(string? name, VideoResolution size, Action<CameraPicture> seen, Action<Exception> failed)
    {
        _seen = seen;
        return OpenAsync(null, name, size, failed);
    }

    /// <param name="path">What it is recorded into from the start; null when it is only looked at.</param>
    private async Task<string> OpenAsync(string? path, string? name, VideoResolution size, Action<Exception> failed)
    {
        int turn = Interlocked.Increment(ref _turn);
        (_failed, _told, _gives) = (failed, 0, null);
        MediaCapture? camera = null;
        MediaFrameReader? reader = null;
        CameraFile? file = null;
        // It was stopped while it was being opened: it is closed as soon as it answers.
        void GoOn() { if (turn != Volatile.Read(ref _turn)) throw new IOException(T("The camera was unplugged or turned off.")); }
        try
        {
            var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            var device = all.FirstOrDefault(d => d.Name == name) ?? all.FirstOrDefault() ?? throw new IOException(T("This computer has no camera, or it is turned off."));
            GoOn();
            _camera = camera = new MediaCapture();
            await camera.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = device.Id, StreamingCaptureMode = StreamingCaptureMode.Video, SharingMode = MediaCaptureSharingMode.ExclusiveControl, MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            });
            GoOn();
            camera.Failed += (_, e) => { if (turn == Volatile.Read(ref _turn)) Fail(new IOException(e.Message.Trim() is { Length: > 0 } words ? words : T("The camera was unplugged or turned off."))); };
            var colour = camera.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color).ToList();
            var source = colour.FirstOrDefault(s => s.Info.MediaStreamType == MediaStreamType.VideoRecord) ?? colour.FirstOrDefault() ?? throw new IOException(T("This camera gives no picture in colour. Choose another one."));
            var formats = source.SupportedFormats.ToList();
            int best = CameraFormats.Choose(formats.Select(f => new CameraFormat((int)f.VideoFormat.Width, (int)f.VideoFormat.Height, f.FrameRate.Denominator == 0 ? 0 : f.FrameRate.Numerator / (double)f.FrameRate.Denominator, f.Subtype)).ToList(), size.Width, size.Height);
            if (best >= 0) await source.SetFormatAsync(formats[best]);
            var now = source.CurrentFormat;
            double fps = now.FrameRate is { Denominator: > 0 } rate ? rate.Numerator / (double)rate.Denominator : 30;
            var (width, height) = ((int)now.VideoFormat.Width & ~1, (int)now.VideoFormat.Height & ~1);
            GoOn();
            var gives = new Given(width, height, Math.Clamp((int)Math.Round(fps), 5, 60));
            if (path is not null) _file = file = FileFor(path, gives);
            _reader = reader = await camera.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Nv12);
            GoOn();
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _gives = gives;
            reader.FrameArrived += Arrived;
            if (await reader.StartAsync() is var state && state != MediaFrameReaderStartStatus.Success) throw new IOException(T($"The camera did not start ({state})."));
            GoOn();
            return device.Name;
        }
        catch (Exception ex)
        {
            await CloseAsync(reader, camera).ConfigureAwait(false);
            // A file that the stop has taken is finished there.
            if (file is null || Interlocked.CompareExchange(ref _file, null, file) == file)
            {
                if (file is not null) await file.FinishAsync(0).ConfigureAwait(false);
                if (path is not null) Core.Storage.ResilientIO.TryDelete(path);
            }
            throw ex is IOException ? ex : new IOException(Told(ex), ex);
        }
    }

    private static CameraFile FileFor(string path, Given g) => new(path, g.Width, g.Height, g.Rate, VideoSources.CameraBits(g.Width, g.Height));

    public void Film(string path, TrackClock clock)
    {
        if (_gives is not { } gives) throw new IOException(T("The camera was unplugged or turned off."));
        _clock = clock;
        _file = FileFor(path, gives);
    }

    public Task<(double Start, double Seconds)?> CutAsync(double seconds) =>
        Interlocked.Exchange(ref _file, null) is { } file ? file.FinishAsync(seconds) : Task.FromResult<(double Start, double Seconds)?>(null);

    public Task CloseAsync() => StopAsync(0);

    internal static string Told(Exception ex) => ex is UnauthorizedAccessException
        ? T("The system does not let programs on the desktop use the camera. Turn it on in the system's settings, under Privacy, Camera.")
        : unchecked((uint)ex.HResult) switch
        {
            0xC00D3704 or 0xC00D3EA3 => T("The camera is used by another program. Close that program and try again."),
            0xC00D3EA2 => T("The camera was unplugged or turned off."),
            _ => T("The camera could not be opened: ") + ex.Message.Trim(),
        };

    private void Fail(Exception ex)
    {
        if (Interlocked.Exchange(ref _told, 1) == 0) _failed?.Invoke(ex);
    }

    private void Arrived(MediaFrameReader reader, MediaFrameArrivedEventArgs e)
    {
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            var (file, seen) = (_file, _seen);
            if (_gives is not { } gives || frame?.VideoMediaFrame?.SoftwareBitmap is not { } picture) return;
            long ticks = frame.SystemRelativeTime is { } taken ? (long)(taken.Ticks * (Stopwatch.Frequency / 1e7)) : TrackClock.Now;
            double? at = file is null ? null : _clock.During(ticks);
            if (at is null && seen is null) return;
            byte[] pixels;
            if (picture.BitmapPixelFormat == BitmapPixelFormat.Nv12) pixels = Pixels(picture, gives.Width, gives.Height);
            else using (var changed = SoftwareBitmap.Convert(picture, BitmapPixelFormat.Nv12)) pixels = Pixels(changed, gives.Width, gives.Height);
            if (at is { } moment) file!.Add(pixels, moment);
            seen?.Invoke(new CameraPicture(pixels, gives.Width, gives.Height, ticks));
            if (file?.Problem is { } problem) Fail(problem);
        }
        catch (Exception ex) when (ex is COMException or IOException or InvalidOperationException or ObjectDisposedException) { Fail(ex); }
    }

    /// <summary>The picture's bytes without the gaps between its rows: how light each dot is, then the colours at half the size.</summary>
    internal static unsafe byte[] Pixels(SoftwareBitmap picture, int width, int height)
    {
        var all = GC.AllocateUninitializedArray<byte>(width * height * 3 / 2);
        using var buffer = picture.LockBuffer(BitmapBufferAccessMode.Read);
        using var memory = buffer.CreateReference();
        var access = WinRT.CastExtensions.As<IMemoryBufferByteAccess>(memory);
        access.GetBuffer(out byte* from, out uint size);
        int to = 0;
        for (int plane = 0; plane < 2; plane++)
        {
            var d = buffer.GetPlaneDescription(plane);
            for (int y = 0, rows = plane == 0 ? height : height / 2; y < rows; y++, to += width)
            {
                long at = d.StartIndex + (long)Math.Min(y, d.Height - 1) * d.Stride;
                int wide = Math.Min(width, Math.Abs(d.Stride));
                if (at >= 0 && at + wide <= size) new ReadOnlySpan<byte>(from + at, wide).CopyTo(all.AsSpan(to));
            }
        }
        return all;
    }

    private async Task CloseAsync(MediaFrameReader? reader, MediaCapture? camera)
    {
        try
        {
            if (reader is not null)
            {
                reader.FrameArrived -= Arrived;
                try { await reader.StopAsync(); } catch (Exception ex) when (ex is COMException or ObjectDisposedException) { }
                reader.Dispose();
            }
            camera?.Dispose();   // turns its light off
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException) { /* unplugged: it is closed */ }
    }

    public async Task<(double Start, double Seconds)?> StopAsync(double seconds)
    {
        Interlocked.Increment(ref _turn);
        Interlocked.Exchange(ref _told, 1);
        var (reader, camera, file) = (_reader, _camera, Interlocked.Exchange(ref _file, null));
        (_reader, _camera, _seen, _gives) = (null, null, null, null);
        // One whose driver does not answer is left to itself: its pictures are in the file.
        await Task.WhenAny(Task.Run(() => CloseAsync(reader, camera)), Task.Delay(5000)).ConfigureAwait(false);
        return file is null ? null : await file.FinishAsync(seconds).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _camera?.Dispose();
        _camera = null;
    }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess { void GetBuffer(out byte* value, out uint capacity); }
}

/// <summary>
/// Pictures that come with times of their own, coded into an MP4 file while they come. The file has a steady number of pictures a
/// second: where a camera gives fewer (in a dark room), or one was left out, the picture before stays a little longer.
/// </summary>
internal sealed class CameraFile
{
    /// <summary>So many bytes of pictures may wait for the encoder, which takes a moment to begin; more are left out rather than fill the memory.</summary>
    private const int Waiting = 60_000_000;
    /// <summary>In seconds: when no picture came for so long before the end, the camera had stopped, and the file ends there.</summary>
    private const double Gone = 5;
    /// <summary>In seconds: when no picture came for longer (the computer slept), the one before is seen until the next; else there is one for each moment.</summary>
    private const int Long = 2;
    private readonly Channel<(byte[] Pixels, double At)> _frames;
    private readonly FileStream _file;
    private readonly PictureTimes _times;
    private readonly Task _coding;
    private readonly int _fps;
    private byte[]? _shown;
    private (byte[] Pixels, double At)? _next;
    /// <summary>The picture shown is in the file already.</summary>
    private bool _again;
    private long _count, _asked;
    private int _given;
    private double _start = double.NaN, _at = double.NegativeInfinity, _end;

    /// <param name="code">What codes the pictures into the file (tests make it fail, or never end).</param>
    public CameraFile(string path, int width, int height, int fps, int bits, Func<MediaStreamSource, IRandomAccessStream, MediaEncodingProfile, Task>? code = null)
    {
        (Width, Height, _fps) = (width, height, fps);
        _frames = Channel.CreateBounded<(byte[], double)>(new BoundedChannelOptions(Math.Clamp(Waiting / (width * height * 3 / 2), 6, 60)) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        _times = new PictureTimes(path);
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)width, (uint)height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = ((uint)fps, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero, CanSeek = false, IsLive = true };
        source.SampleRequested += Asked;
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        profile.Audio = null;
        (profile.Video.Width, profile.Video.Height, profile.Video.Bitrate) = ((uint)width, (uint)height, (uint)bits);
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = ((uint)fps, 1);
        var output = _file.AsRandomAccessStream();
        _coding = Task.Run(() => (code ?? RecordedFile.CodeAsync)(source, output, profile));
    }

    /// <summary>How long the encoder may take for its last pictures.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>The moment of the first picture in the screen video, in seconds; null until there is one.</summary>
    public double? Begins => double.IsNaN(_start) ? null : _start;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Why coding ended early; null while all is well.</summary>
    public Exception? Problem => _coding.Exception?.GetBaseException();

    /// <param name="pixels">Lightness of all dots, then their colours at half the size (NV12).</param>
    /// <param name="at">Its moment in the screen video, in seconds.</param>
    public void Add(byte[] pixels, double at)
    {
        if (at <= _at + 0.25 / _fps) return;   // twice the same, or late
        if (double.IsNaN(_start)) _start = at;
        _at = at;
        _frames.Writer.TryWrite((pixels, at));
    }

    /// <summary>The encoder asks for the next picture: the last one taken until its moment, which is known when the one after it is there.</summary>
    private void Asked(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs e)
    {
        Interlocked.Exchange(ref _asked, Environment.TickCount64);
        var request = e.Request;
        var deferral = request.GetDeferral();
        Task.Run(async () =>
        {
            try
            {
                double each = 1.0 / _fps;
                while (true)
                {
                    if (_next is null && await _frames.Reader.WaitToReadAsync() && _frames.Reader.TryRead(out var read)) _next = read;
                    if (_next is not { } next || _shown is not null && next.At - _start > (_count + 0.5) * each) break;
                    (_shown, _next, _again) = (next.Pixels, null, false);
                }
                // After the last picture, that one stays until the end.
                if (_shown is null || _next is null && _start + (_count + 0.5) * each > _end) { request.Sample = null; return; }
                if (_again && _next is { } late && (long)Math.Round((late.At - _start) * _fps) is var then && then > _count + _fps * Long)
                {
                    (_shown, _next, _count) = (late.Pixels, null, then);
                    _times.Add(_given, TimeSpan.FromSeconds(then * each));
                }
                var sample = MediaStreamSample.CreateFromBuffer(_shown.AsBuffer(), TimeSpan.FromSeconds(_given * each));
                sample.Duration = TimeSpan.FromSeconds(each);
                (_count, _given, _again) = (_count + 1, _given + 1, true);
                request.Sample = sample;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { request.Sample = null; }
            finally { deferral.Complete(); }
        });
    }

    /// <summary>
    /// Ends the file at a moment of the screen video. Returns where it begins there and how long it is; null when there is no picture
    /// (the file is deleted then). When the encoder failed on the way or does not answer, the file ends with what it wrote.
    /// </summary>
    public async Task<(double Start, double Seconds)?> FinishAsync(double end)
    {
        bool any = !double.IsNaN(_start);
        _end = any && end - _at > Gone ? _at + 1.0 / _fps : end;
        _frames.Writer.TryComplete();
        var problem = await RecordedFile.EndsAsync(_coding, () => Interlocked.Read(ref _asked), Patience).ConfigureAwait(false);
        RecordedFile.Close(_file);
        _times.Dispose();
        double? length = await Task.Run(() => RecordedFile.Finish(_file.Name, _times)).ConfigureAwait(false);
        if (!any) return null;
        if (length is not { } seconds) throw new IOException((problem ?? new TimeoutException(T("The video encoder did not answer any more."))).Message, problem);
        return (_start, problem is null ? Math.Max(1.0 / _fps, _end - _start) : seconds);
    }
}
