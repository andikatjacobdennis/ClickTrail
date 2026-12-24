using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>What happens to the mouse pointer in a screen video: drawn into its picture, kept beside it as numbers so that it can be changed afterwards, or not recorded.</summary>
public enum VideoPointer { InPicture, Apart, Hidden }

/// <summary>How well a video is coded: for a small file, as usual, or for the sharpest text.</summary>
public enum VideoQuality { Small, Balanced, Sharp }

/// <summary>Which of the computer's sounds are recorded with the screen: none, all that it plays, or those of the recorded program alone.</summary>
public enum ComputerSound { None, Everything, OneProgram }

/// <summary>What is recorded beside the screen video, each in a file of its own. All of it is off until the user turns it on.</summary>
public sealed record VideoSources
{
    public bool Microphone { get; init; }
    /// <summary>The microphone's name as the system shows it; null for the one the system uses.</summary>
    public string? MicrophoneName { get; init; }
    public ComputerSound Sound { get; init; }
    public bool Camera { get; init; }
    /// <summary>The camera's name as the system shows it; null for the first one.</summary>
    public string? CameraName { get; init; }
    /// <summary>One of <see cref="CameraSizes"/>, by its name; the camera gives the nearest it has.</summary>
    public string CameraSize { get; init; } = "HD";

    public static VideoSources None { get; } = new();

    public static IReadOnlyList<VideoResolution> CameraSizes { get; } =
        new[] { VideoResolution.Find("VGA"), VideoResolution.Find("HD"), VideoResolution.Find("Full HD") };

    [JsonIgnore] public bool Any => Microphone || Sound != ComputerSound.None || Camera;

    /// <summary>All of it off; the devices that were chosen are remembered.</summary>
    public VideoSources Off() => this with { Microphone = false, Sound = ComputerSound.None, Camera = false };

    public IEnumerable<string> Validate()
    {
        if (!Enum.IsDefined(Sound)) yield return T("Choose which of the computer's sounds are recorded.");
        if (!CameraSizes.Any(s => s.Name == CameraSize)) yield return T("Choose one of the camera sizes.");
        if (MicrophoneName is { Length: > 300 } || CameraName is { Length: > 300 }) yield return T("The name of a microphone or camera is too long.");
    }

    /// <summary>Sound is kept with 48 000 samples a second of 16 bits: a microphone has one channel, the computer's sound two.</summary>
    public const int SoundRate = 48_000;
    public static double MegabytesPerHour(int channels) => SoundRate * 2.0 * channels * 3600 / 1e6;

    /// <summary>The camera's picture is coded to a fixed rate, in bits a second, as a face before a wall takes little and noise in a dark room would take a lot.</summary>
    public static int CameraBits(int width, int height) => Math.Clamp((int)(width * (long)height * 9 / 2), 1_000_000, 8_000_000);
}

/// <summary>What the choices of <see cref="VideoQuality"/> mean to the encoder, and what they take on the disk.</summary>
public static class VideoQualities
{
    /// <summary>The quality each part of the picture is coded to, 1 to 100.</summary>
    public static int Level(this VideoQuality quality) => quality switch { VideoQuality.Small => 55, VideoQuality.Sharp => 100, _ => 90 };

    /// <summary>
    /// What a minute takes, in megabytes: of a screen on which someone types and clicks, and of one where most of it moves all
    /// the time. Measured with made-up pictures in Full HD at 30 frames a second; other sizes in proportion.
    /// </summary>
    public static (double Calm, double Busy) MegabytesPerMinute(this VideoQuality quality, int width, int height, int fps)
    {
        var (calm, busy) = quality switch { VideoQuality.Small => (4.7, 110.0), VideoQuality.Sharp => (10.9, 215.0), _ => (8.4, 190.0) };
        // Measured: four times the picture takes about two and a half times the room, and so do four times the frames.
        double size = Math.Pow(width * (double)height / (1920 * 1080), 0.7) * Math.Pow(Math.Max(1, fps) / 30.0, 0.6);
        return (calm * size, busy * size);
    }
}
