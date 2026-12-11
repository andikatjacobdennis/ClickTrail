using ClickTrail.Core.Video;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ClickTrail.Windows;

/// <summary>
/// Reads sound files the way people record them: WAV directly, and compressed files (.m4a from the sound recorder,
/// .mp3, .wma, .aac) through the decoders built into Windows, into mono 16-bit sound.
/// </summary>
public static class AudioFiles
{
    public static readonly string[] Extensions = { ".wav", ".m4a", ".mp3", ".wma", ".aac" };

    public static async Task<PcmAudio> ReadAsync(string path, CancellationToken ct = default)
    {
        if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            return PcmAudio.FromWav(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));

        var temp = Path.Combine(Path.GetTempPath(), "ClickTrail-audio-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            var source = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(temp, Array.Empty<byte>(), ct).ConfigureAwait(false);
            var target = await StorageFile.GetFileFromPathAsync(temp).AsTask(ct).ConfigureAwait(false);
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
            profile.Audio = AudioEncodingProperties.CreatePcm(48_000, 1, 16);
            var prepared = await new MediaTranscoder().PrepareFileTranscodeAsync(source, target, profile).AsTask(ct).ConfigureAwait(false);
            if (!prepared.CanTranscode)
                throw new InvalidDataException($"\"{Path.GetFileName(path)}\" could not be read as sound ({prepared.FailureReason}).");
            await prepared.TranscodeAsync().AsTask(ct).ConfigureAwait(false);
            return PcmAudio.FromWav(await ReadFinishedAsync(temp, ct).ConfigureAwait(false));
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The decoded file, once Windows lets go of it: the decoder, or a virus scan of the new file, can still hold it for
    /// a moment after decoding has finished. Reading shares the file with them, and waits and tries again while it is locked.
    /// </summary>
    private static async Task<byte[]> ReadFinishedAsync(string path, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var bytes = new byte[stream.Length];
                await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
                return bytes;
            }
            catch (IOException) when (attempt < 20 && File.Exists(path))
            {
                await Task.Delay(50 * attempt, ct).ConfigureAwait(false);
            }
        }
    }
}
