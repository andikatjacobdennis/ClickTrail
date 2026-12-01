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
            return PcmAudio.FromWav(await File.ReadAllBytesAsync(temp, ct).ConfigureAwait(false));
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
