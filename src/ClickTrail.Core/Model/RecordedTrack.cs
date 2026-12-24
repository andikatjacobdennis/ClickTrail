namespace ClickTrail.Core.Model;

/// <summary>What a file recorded beside the steps holds. Pointer: numbers (see <see cref="Video.PointerTrack"/>); the sounds are WAV or M4A files, screen and camera MP4 files.</summary>
public enum TrackKind { Screen, Pointer, Microphone, System, App, Camera }

/// <summary>
/// A file recorded beside the steps, in the session's folder: each source has its own, so that they can be mixed and laid out
/// afterwards.
/// </summary>
/// <param name="Start">When it begins, in seconds of the screen video (a camera or a microphone may start a little later).</param>
/// <param name="Name">Where it came from, in words: "Headset microphone"; for one program's sound, the program.</param>
public sealed record RecordedTrack(TrackKind Kind, string File, double Start = 0, double Seconds = 0, string? Name = null);
