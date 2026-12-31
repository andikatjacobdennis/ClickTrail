namespace ClickTrail.Core.Video;

/// <summary>A picture of a camera that is on. Nobody writes into it any more.</summary>
/// <param name="Pixels">First how light each dot is, one byte each, row by row; colours may come after them.</param>
/// <param name="At">When it was taken, on the computer's steady clock.</param>
public sealed record CameraPicture(byte[] Pixels, int Width, int Height, long At);

/// <summary>A camera that is looked at while it is on, and that films when it is asked to. Fakes stand in for it in tests.</summary>
public interface ILiveCamera
{
    /// <summary>The names of the cameras, as the system shows them. None is opened for this.</summary>
    Task<IReadOnlyList<string>> CamerasAsync();

    /// <summary>Opens the camera. It is on, with its light, until it is closed.</summary>
    /// <param name="name">Null, or one that is not there: the first one.</param>
    /// <param name="size">One of <see cref="VideoSources.CameraSizes"/>.</param>
    /// <param name="seen">Gets every picture, on a thread of the camera; it has to be quick.</param>
    /// <param name="failed">Called once when it cannot go on (the camera was unplugged).</param>
    /// <returns>The camera's name.</returns>
    /// <exception cref="IOException">It cannot be opened; the message says why.</exception>
    Task<string> OpenAsync(string? name, VideoResolution size, Action<CameraPicture> seen, Action<Exception> failed);

    /// <summary>From now on its pictures go into a film too, as long as the clock runs.</summary>
    /// <exception cref="IOException">The film cannot be written, or the camera is not open.</exception>
    void Film(string path, TrackClock clock);

    /// <summary>Ends the film; the camera stays on. Returns where it begins on its clock and how long it is; null when it has no picture.</summary>
    /// <param name="seconds">Where it ends, on its clock.</param>
    Task<(double Start, double Seconds)?> CutAsync(double seconds);

    /// <summary>Closes the camera. It always ends, also when the camera does not answer.</summary>
    Task CloseAsync();
}

/// <summary>How far ClickTrail is with a face that is filmed now.</summary>
public enum LiveFaceState
{
    /// <summary>No face was found yet.</summary>
    Looking,
    /// <summary>One was found, and it is learnt how this person usually looks.</summary>
    Learning,
    /// <summary>What it does is read from every picture.</summary>
    Following,
    /// <summary>It is not seen at the moment.</summary>
    Lost,
}

/// <summary>What is seen of the person before the camera at a moment.</summary>
/// <param name="Head">Where the head is: its middle, its width and its height, in shares of the picture; null when it is not seen.</param>
public sealed record FaceSight(FaceMove Move, LiveFaceState State, CameraPicture Picture, (double X, double Y, double Width, double Height)? Head);

/// <summary>What a film of a face says once it was read as a whole.</summary>
/// <param name="Trouble">Why it cannot be followed, in words; null when it can.</param>
/// <param name="At">What the face does at a second of the scene (of the video, for the presenter), as in the finished video.</param>
public sealed record FilmedFace(string? Trouble, Func<double, FaceMove> At);

/// <summary>A camera that follows the face before it, and films it when it is asked to.</summary>
public interface IFaceCamera : IDisposable
{
    /// <summary>The names of the cameras, as the system shows them. None is opened for this.</summary>
    Task<IReadOnlyList<string>> CamerasAsync();

    /// <summary>Opens a camera and follows the face before it until it is closed.</summary>
    /// <param name="name">Null, or one that is not there: the first one.</param>
    /// <param name="seen">Gets what is seen in the newest picture, on a thread of its own.</param>
    /// <param name="failed">Called once when it cannot go on.</param>
    /// <returns>The camera's name.</returns>
    /// <exception cref="IOException">It cannot be opened; the message says why.</exception>
    Task<string> OpenAsync(string? name, Action<FaceSight> seen, Action<Exception> failed);

    /// <summary>Forgets the face, and learns the next one that is found.</summary>
    void StartOver();

    /// <inheritdoc cref="ILiveCamera.Film"/>
    void Film(string path, TrackClock clock);

    /// <inheritdoc cref="ILiveCamera.CutAsync"/>
    Task<(double Start, double Seconds)?> CutAsync(double seconds);

    /// <summary>Reads a film as a whole, more exactly than it could be followed; what is found is kept for the video.</summary>
    /// <param name="length">How long the scene is (the video, for the presenter), in seconds.</param>
    /// <exception cref="IOException">The film cannot be read.</exception>
    Task<FilmedFace> ReadAsync(FaceFilm film, double length, CancellationToken ct = default);

    /// <summary>Closes the camera. It always ends, also when the camera does not answer.</summary>
    Task CloseAsync();
}

/// <summary>A drawn character that is moved by a face before the camera right now, in place of a film of its own.</summary>
/// <param name="Scene">The place of its scene in the video as it is laid out; null for the presenter.</param>
/// <param name="Name">The character's name; null for the presenter.</param>
/// <param name="Film">What follows the face, and how much.</param>
/// <param name="Now">What the face does, asked for a second of the scene (of the video, for the presenter). Called on the drawer's thread.</param>
public sealed record LiveCharacter(int? Scene, string? Name, FaceFilm Film, Func<double, FaceMove> Now);
