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
using Windows.Media.Transcoding;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Records a camera with the system's own camera functions, into an MP4 without sound. Every picture comes with the moment it was
/// taken, and is put at that moment of the screen video; pictures from a pause are left out. The camera is on, with its light,
/// from the start until the stop.
/// </summary>
public sealed class CameraRecorder : ICameraRecorder, IDisposable
{
    private MediaCapture? _camera;
    private MediaFrameReader? _reader;
    private volatile CameraFile? _file;
    private TrackClock _clock = new();
    private Action<Exception>? _failed;
    private int _told;

    public async Task<IReadOnlyList<string>> CamerasAsync()
    {
        try { return (await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)).Select(d => d.Name).Distinct().ToList(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    public async Task<string> StartAsync(string path, string? name, VideoResolution size, TrackClock clock, Action<Exception> failed)
    {
        (_clock, _failed, _told) = (clock, failed, 0);
        try
        {
            var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            var device = all.FirstOrDefault(d => d.Name == name) ?? all.FirstOrDefault() ?? throw new IOException(T("This computer has no camera, or it is turned off."));
            _camera = new MediaCapture();
            await _camera.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = device.Id, StreamingCaptureMode = StreamingCaptureMode.Video, SharingMode = MediaCaptureSharingMode.ExclusiveControl, MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            });
            _camera.Failed += (_, e) => Fail(new IOException(e.Message.Trim() is { Length: > 0 } words ? words : T("The camera was unplugged or turned off.")));
            var colour = _camera.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color).ToList();
            var source = colour.FirstOrDefault(s => s.Info.MediaStreamType == MediaStreamType.VideoRecord) ?? colour.FirstOrDefault() ?? throw new IOException(T("This camera gives no picture in colour. Choose another one."));
            var formats = source.SupportedFormats.ToList();
            int best = CameraFormats.Choose(formats.Select(f => new CameraFormat((int)f.VideoFormat.Width, (int)f.VideoFormat.Height, f.FrameRate.Denominator == 0 ? 0 : f.FrameRate.Numerator / (double)f.FrameRate.Denominator, f.Subtype)).ToList(), size.Width, size.Height);
            if (best >= 0) await source.SetFormatAsync(formats[best]);
            var now = source.CurrentFormat;
            double fps = now.FrameRate is { Denominator: > 0 } rate ? rate.Numerator / (double)rate.Denominator : 30;
            var (width, height) = ((int)now.VideoFormat.Width & ~1, (int)now.VideoFormat.Height & ~1);
            _file = new CameraFile(path, width, height, Math.Clamp((int)Math.Round(fps), 5, 60), VideoSources.CameraBits(width, height));
            _reader = await _camera.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Nv12);
            _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _reader.FrameArrived += Arrived;
            if (await _reader.StartAsync() is var state && state != MediaFrameReaderStartStatus.Success) throw new IOException(T($"The camera did not start ({state})."));
            return device.Name;
        }
        catch (Exception ex)
        {
            await CloseAsync().ConfigureAwait(false);
            if (_file is { } file) { _file = null; await file.FinishAsync(0).ConfigureAwait(false); }
            Core.Storage.ResilientIO.TryDelete(path);
            throw ex is IOException ? ex : new IOException(Told(ex), ex);
        }
    }

    internal static string Told(Exception ex) => ex is UnauthorizedAccessException
        ? T("The system does not let programs on the desktop use the camera. Turn it on in the system's settings, under Privacy, Camera.")
        : unchecked((uint)ex.HResult) switch
        {
            0xC00D3704 or 0xC00D3EA3 => T("The camera is used by another program. Close that program and record again."),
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
            if (_file is not { } file || frame?.VideoMediaFrame?.SoftwareBitmap is not { } picture) return;
            long ticks = frame.SystemRelativeTime is { } taken ? (long)(taken.Ticks * (Stopwatch.Frequency / 1e7)) : TrackClock.Now;
            if (_clock.During(ticks) is not { } at) return;
            if (picture.BitmapPixelFormat == BitmapPixelFormat.Nv12) file.Add(Pixels(picture, file.Width, file.Height), at);
            else using (var changed = SoftwareBitmap.Convert(picture, BitmapPixelFormat.Nv12)) file.Add(Pixels(changed, file.Width, file.Height), at);
            if (file.Problem is { } problem) Fail(problem);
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

    private async Task CloseAsync()
    {
        var (reader, camera) = (_reader, _camera);
        (_reader, _camera) = (null, null);
        if (reader is not null)
        {
            reader.FrameArrived -= Arrived;
            try { await reader.StopAsync(); } catch (Exception ex) when (ex is COMException or ObjectDisposedException) { }
            reader.Dispose();
        }
        camera?.Dispose();   // turns its light off
    }

    public async Task<(double Start, double Seconds)?> StopAsync(double seconds)
    {
        Interlocked.Exchange(ref _told, 1);
        await CloseAsync().ConfigureAwait(false);
        var file = _file;
        _file = null;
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
    private readonly Channel<(byte[] Pixels, double At)> _frames;
    private readonly FileStream _file;
    private readonly Task _coding;
    private readonly int _fps;
    private byte[]? _shown;
    private (byte[] Pixels, double At)? _next;
    private long _count;
    private double _start = double.NaN, _at = double.NegativeInfinity, _end;

    public CameraFile(string path, int width, int height, int fps, int bits)
    {
        (Width, Height, _fps) = (width, height, fps);
        _frames = Channel.CreateBounded<(byte[], double)>(new BoundedChannelOptions(Math.Clamp(Waiting / (width * height * 3 / 2), 6, 60)) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)width, (uint)height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = ((uint)fps, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero, CanSeek = false, IsLive = true };
        source.SampleRequested += Asked;
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        profile.Audio = null;
        (profile.Video.Width, profile.Video.Height, profile.Video.Bitrate) = ((uint)width, (uint)height, (uint)bits);
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = ((uint)fps, 1);
        var output = _file.AsRandomAccessStream();
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        _coding = Task.Run(async () =>
        {
            var ready = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            if (!ready.CanTranscode) throw new IOException(T($"The video encoder could not be started ({ready.FailureReason})."));
            await ready.TranscodeAsync();
            await output.FlushAsync();
        });
    }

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
                    (_shown, _next) = (next.Pixels, null);
                }
                // After the last picture, that one stays until the end.
                if (_shown is null || _next is null && _start + (_count + 0.5) * each > _end) { request.Sample = null; return; }
                var sample = MediaStreamSample.CreateFromBuffer(_shown.AsBuffer(), TimeSpan.FromSeconds(_count++ * each));
                sample.Duration = TimeSpan.FromSeconds(each);
                request.Sample = sample;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { request.Sample = null; }
            finally { deferral.Complete(); }
        });
    }

    /// <summary>Ends the file at a moment of the screen video. Returns where it begins there and how long it is; null when there is no picture (the file is deleted then).</summary>
    public async Task<(double Start, double Seconds)?> FinishAsync(double end)
    {
        bool any = !double.IsNaN(_start);
        _end = any && end - _at > Gone ? _at + 1.0 / _fps : end;
        _frames.Writer.TryComplete();
        try { await _coding.ConfigureAwait(false); }
        catch (Exception ex) when (ex is COMException or IOException or InvalidOperationException) { if (any) throw; }
        finally
        {
            _file.Dispose();
            if (!any || _coding.IsFaulted) Core.Storage.ResilientIO.TryDelete(_file.Name);
        }
        return any ? (_start, Math.Max(1.0 / _fps, _end - _start)) : null;
    }
}
