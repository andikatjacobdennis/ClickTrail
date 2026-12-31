using System.Runtime.InteropServices;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// How a video is written while it is recorded: in fragments, each with a list of its own pictures. So what there is of it can be
/// used up to its last moments, whatever stops it: the encoder, the program or the computer. At the end an ordinary MP4 is made of
/// it, in its place (see <see cref="Mp4Pieces.Finish(string, PictureTimes)"/>). The pictures are given one right after another; where some
/// moments have none, it is written down when the next one came (see <see cref="PictureTimes"/>).
/// </summary>
internal static class RecordedFile
{
    /// <summary>The system's name for an MP4 that is written in fragments.</summary>
    private const string Fragments = "{9BA876F1-419F-4B77-A1E0-35959D9D4004}";

    /// <summary>Codes the pictures of <paramref name="source"/> into <paramref name="output"/>, until it has no more.</summary>
    public static Task CodeAsync(MediaStreamSource source, IRandomAccessStream output, MediaEncodingProfile profile) => CodeAsync(source, output, profile, hardware: true);

    /// <param name="hardware">The graphics card codes them, where it can; else the system's own encoder does.</param>
    internal static async Task CodeAsync(MediaStreamSource source, IRandomAccessStream output, MediaEncodingProfile profile, bool hardware)
    {
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = hardware };
        string ordinary = profile.Container.Subtype;
        PrepareTranscodeResult? ready = null;
        try
        {
            profile.Container.Subtype = Fragments;
            ready = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
        }
        catch (Exception ex) when (ex is ArgumentException or COMException or InvalidOperationException) { }
        if (ready is not { CanTranscode: true })
        {
            // A system that does not write fragments: an ordinary file, which can be used when it was ended as it should be.
            profile.Container.Subtype = ordinary;
            ready = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
        }
        if (!ready.CanTranscode) throw new IOException(T($"The video encoder could not be started ({ready.FailureReason})."));
        await ready.TranscodeAsync();
        await output.FlushAsync();
    }

    /// <summary>
    /// Waits until coding has ended, and returns why it failed; null when it did not. One that neither ends nor asks for more
    /// pictures is waited for as long as the patience lasts, and then left to itself.
    /// </summary>
    /// <param name="asked">When it asked for a picture last, on the system's clock (<see cref="Environment.TickCount64"/>).</param>
    public static async Task<Exception?> EndsAsync(Task coding, Func<long> asked, TimeSpan patience)
    {
        long from = Environment.TickCount64;
        while (!coding.IsCompleted)
        {
            if (Environment.TickCount64 - Math.Max(from, asked()) > patience.TotalMilliseconds) return new TimeoutException(T("The video encoder did not answer any more."));
            await Task.WhenAny(coding, Task.Delay(100)).ConfigureAwait(false);
        }
        return coding.Exception?.GetBaseException();
    }

    /// <summary>Lets go of a file. When the disk is full its last bytes find no room: what is there is used without them.</summary>
    public static void Close(FileStream? file)
    {
        try { file?.Dispose(); }
        catch (IOException) { }
    }

    /// <summary>Makes an ordinary MP4 of what was written, once nothing writes to it any more. Returns its length in seconds; null when there is nothing to use in it: it is deleted then.</summary>
    /// <param name="times">When its pictures are seen, where some moments have none.</param>
    public static double? Finish(string path, PictureTimes? times = null)
    {
        // Tried for some seconds: a scanner likes to look into a file that was just closed.
        try { if (ResilientIO.Run(() => Mp4Pieces.Finish(path, times), ResilientIO.PatientAttempts) is { } seconds && seconds > 0) return seconds; }
        catch (InvalidDataException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // the disk is not there: it is kept, as it may come back
        ResilientIO.TryDelete(path);
        PictureTimes.Forget(path);
        return null;
    }
}
