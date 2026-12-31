using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>
    /// Recordings of a screen that "footage" scenes show parts of: the video, and what was recorded with it (the pointer's
    /// way, the microphone, the computer's sound, the camera), each in a file of its own.
    /// </summary>
    public List<ScreenRecording>? ScreenRecordings { get; set; }
    /// <summary>How the pointer of a recorded screen is drawn, when it was recorded apart from the picture. A scene's own "pointer" changes single settings.</summary>
    public PointerStyle? Pointer { get; set; }
    /// <summary>The camera's picture on recorded screens: where it sits, how large it is and what is done with its background. A scene's own "webcam" changes single settings.</summary>
    public WebcamLayer? Webcam { get; set; }
}

public sealed partial class Scene
{
    /// <summary>Footage scenes: the stretch of a recorded video the scene shows.</summary>
    public FootageStretch? Footage { get; set; }
    /// <summary>Footage scenes: parts of the action that are left out, in seconds of the action ("start" and "end").</summary>
    public List<StretchCut>? Cuts { get; set; }
    /// <summary>Footage scenes: how the pointer is drawn here, where it differs from the video's own "pointer".</summary>
    public PointerStyle? Pointer { get; set; }
    /// <summary>Footage scenes: the camera's picture here, where it differs from the video's own "webcam".</summary>
    public WebcamLayer? Webcam { get; set; }
}

/// <summary>A part of a scene's action that is left out: what comes after it follows at once.</summary>
public sealed class StretchCut
{
    /// <summary>Where the part left out starts, in seconds of the scene's action.</summary>
    public double Start { get; set; }
    /// <summary>Where the part left out ends, in seconds of the scene's action.</summary>
    public double End { get; set; }
}

/// <summary>A sound recorded with a screen: its file, and when it began.</summary>
public sealed class RecordedSound
{
    /// <summary>The sound file, or a video whose sound it is.</summary>
    public string File { get; set; } = "";
    /// <summary>When the file begins, in seconds of the screen's video (0.2: it was started a fifth of a second later).</summary>
    public double Start { get; set; }
    /// <summary>How loud it is, 0 to 2 (1 as it was recorded).</summary>
    public double Volume { get; set; } = 1;

    [JsonIgnore] public bool Heard => File is { Length: > 0 } && Volume > 0;
}

/// <summary>The camera's video recorded with a screen, and what the room behind looks like when it is empty.</summary>
public sealed class RecordedCamera
{
    /// <summary>The camera's video.</summary>
    public string File { get; set; } = "";
    /// <summary>When the file begins, in seconds of the screen's video.</summary>
    public double Start { get; set; }
    /// <summary>
    /// A picture of the empty room taken with the same camera in the same place. The background is found by comparing with
    /// it, so the camera has to stand still and the light has to stay as it is.
    /// </summary>
    public string? Room { get; set; }
    /// <summary>Instead of a picture: a stretch of the camera's video in which the room is empty, [from, to] in its own seconds.</summary>
    public double[]? RoomAt { get; set; }
}

/// <summary>A recording of a screen: its video and what was recorded with it.</summary>
public sealed class ScreenRecording
{
    /// <summary>What scenes call it ("of"). It can be left out when the video has one recording.</summary>
    public string? Name { get; set; }
    /// <summary>The screen's video.</summary>
    public string Clip { get; set; } = "";
    /// <summary>The pointer's way, looks and presses, recorded apart from the picture; the pointer is then drawn by ClickTrail.</summary>
    public string? Pointer { get; set; }
    /// <summary>Your voice. It is kept in step with the picture through cuts and freezes.</summary>
    public RecordedSound? Microphone { get; set; }
    /// <summary>What the computer played. It is lowered while the voice speaks.</summary>
    public RecordedSound? Computer { get; set; }
    /// <summary>What one program played, recorded apart. It is lowered while the voice speaks.</summary>
    public RecordedSound? Program { get; set; }
    /// <summary>The camera's video, shown as the "webcam" says.</summary>
    public RecordedCamera? Camera { get; set; }
    /// <summary>Stretches in which text was typed, each [from, to] in seconds of the recording: the pointer can be hidden in them, and they can be made faster.</summary>
    public List<double[]>? Typing { get; set; }

    /// <summary>Its sounds other than the voice.</summary>
    internal IEnumerable<RecordedSound> Others => new[] { Computer, Program }.OfType<RecordedSound>().Where(s => s.Heard);
}

/// <summary>The stretch of a recorded video that a footage scene shows.</summary>
public sealed class FootageStretch
{
    /// <summary>Which of the video's "screenRecordings" it is, by name (the first when left out).</summary>
    public string? Of { get; set; }
    /// <summary>Instead of naming a recording: the video file itself.</summary>
    public string? Clip { get; set; }
    /// <summary>With "clip": the pointer's way recorded with it.</summary>
    public string? Pointer { get; set; }
    /// <summary>Where in the recording the scene begins, in seconds.</summary>
    public double From { get; set; }
    /// <summary>Where in the recording it ends, in seconds (the end of the recording when left out).</summary>
    public double? To { get; set; }
    /// <summary>How long the last picture stays, in seconds.</summary>
    public double Hold { get; set; }
    /// <summary>false leaves the recorded voice out: the words in "narration" are then read by the computer's voice.</summary>
    public bool Voice { get; set; } = true;
    /// <summary>How loud the other recorded sounds are here, 0 to 2 (times their own "volume").</summary>
    public double Volume { get; set; } = 1;
    /// <summary>In a frame narrower than the screen, the picture moves along with the pointer; false keeps it where the scene's first press is.</summary>
    public bool Follow { get; set; } = true;
    /// <summary>
    /// What was looked through for private text when the scene's covers were made: stretches [from, to] in seconds of the recording. Written by "video hide"; the check
    /// names a scene that shows more of the recording than that.
    /// </summary>
    public List<double[]>? Looked { get; set; }
}

/// <summary>A footage scene's recording and the stretch of it that is shown.</summary>
/// <param name="Recording">The recording.</param>
/// <param name="From">Where the scene begins, in seconds of the recording.</param>
/// <param name="To">Where it ends.</param>
public sealed record ShownFootage(ScreenRecording Recording, double From, double To, double Hold)
{
    public double Seconds => Math.Max(0, To - From);

    /// <summary>How long the viewer sees it, with the last picture that stays.</summary>
    /// <param name="clock">The scene's clock (its cuts, freezes and speed-ups).</param>
    public double Lasts(SceneClock? clock) => (clock?.Seen(Seconds) ?? Seconds) + Hold;
}

/// <summary>What footage scenes show and say: which recording, which stretch of it, and what is wrong with their settings.</summary>
public static partial class Footages
{
    /// <summary>The recording a scene shows; null for one that shows none.</summary>
    public static ScreenRecording? RecordingOf(VideoComposition c, Scene s)
    {
        if (s.Kind != SceneKind.Footage || s.Footage is not { } f) return null;
        if (f.Clip is { Length: > 0 } clip) return new ScreenRecording { Clip = clip, Pointer = f.Pointer };
        if (c.ScreenRecordings is not { Count: > 0 } all) return null;
        return f.Of is { Length: > 0 } name ? all.FirstOrDefault(r => string.Equals(r.Name?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) : all[0];
    }

    /// <summary>What a scene shows of a recording; null for one that shows none.</summary>
    public static ShownFootage? Of(VideoComposition c, Scene s)
    {
        if (RecordingOf(c, s) is not { Clip.Length: > 0 } recording) return null;
        double from = Math.Max(0, s.Footage!.From);
        double to = s.Footage.To ?? Mp4Facts.Of(recording.Clip)?.Seconds ?? from + 4;
        return new ShownFootage(recording, from, Math.Max(from, to), Math.Max(0, s.Footage.Hold));
    }

    /// <summary>Whether the voice of a scene is the one recorded with its screen (not a file of its own, nor the computer's voice).</summary>
    public static bool Speaks(VideoComposition c, int scene)
    {
        var s = c.Scenes[scene];
        return s.Kind == SceneKind.Footage && s.Footage is { Voice: true } && RecordingOf(c, s)?.Microphone is { Heard: true } && c.RecordingParts(scene).Count == 0;
    }

    /// <summary>Whether two scenes show one recording without a break between them, so that its sound goes on over the cut.</summary>
    public static bool GoesOn(VideoComposition c, int scene)
    {
        if (scene < 0 || scene + 1 >= c.Scenes.Count) return false;
        if (Of(c, c.Scenes[scene]) is not { } a || Of(c, c.Scenes[scene + 1]) is not { } b) return false;
        return a.Hold <= 0 && c.Scenes[scene].CutAt is null && string.Equals(a.Recording.Clip, b.Recording.Clip, StringComparison.OrdinalIgnoreCase) && Math.Abs(a.To - b.From) < 0.002;
    }

    /// <summary>
    /// The first stretch of a recording (in its seconds) that a scene shows and that was not looked through for private text, although other parts of the recording were;
    /// null when there is none.
    /// </summary>
    public static (double From, double To)? NotLooked(VideoComposition c, int scene)
    {
        var s = c.Scenes[scene];
        if (Of(c, s) is not { } shown || !c.Scenes.Any(o => o.Footage?.Looked is { Count: > 0 } && string.Equals(RecordingOf(c, o)?.Clip, shown.Recording.Clip, StringComparison.OrdinalIgnoreCase))) return null;
        var looked = (s.Footage!.Looked ?? new()).Where(l => l is { Length: 2 }).OrderBy(l => l[0]).ToList();
        foreach (var (_, action, _, plays) in SceneClock.Pieces(SceneClock.For(s), shown.Seconds))
        {
            double from = shown.From + action, to = from + plays;
            foreach (var l in looked) if (l[0] <= from + 0.06) from = Math.Max(from, l[1]);
            if (to - from > 0.06) return (from, looked.Where(l => l[0] > from).Select(l => l[0]).Append(to).Min());
        }
        return null;
    }

    /// <summary>The pointer's settings in a scene: its own, then the video's, then the usual ones.</summary>
    public static PointerStyle PointerOf(VideoComposition c, Scene s) => PointerStyle.Of(s.Pointer, c.Pointer);

    private static readonly ConcurrentDictionary<string, Lazy<PointerTrack?>> Tracks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The pointer recorded with a screen, read once; null when there is none or it cannot be read.</summary>
    public static PointerTrack? TrackOf(ScreenRecording recording)
    {
        if (recording.Pointer is not { Length: > 0 } path || Mp4Facts.Stamp(path) is not { } stamp) return null;
        if (Tracks.Count > 40) Tracks.Clear();
        return Tracks.GetOrAdd(stamp, _ => new Lazy<PointerTrack?>(() =>
        {
            try { return PointerTrack.Load(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        })).Value;
    }

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (r, n) in (c.ScreenRecordings ?? new()).Select((r, i) => (r, i + 1)))
        {
            string at = $"\"screenRecordings\", number {n.ToString(CultureInfo.InvariantCulture)}";
            if (string.IsNullOrWhiteSpace(r.Clip)) yield return $"{at}: a recording needs a \"clip\": the screen's video.";
            if (c.ScreenRecordings!.Count > 1 && string.IsNullOrWhiteSpace(r.Name)) yield return $"{at}: with more than one recording, each needs a \"name\", so that scenes can say \"of\".";
            else if (r.Name is { Length: > 0 } name && !names.Add(name.Trim())) yield return $"{at}: another recording is called \"{name}\" too.";
            foreach (var (what, sound) in new[] { ("microphone", r.Microphone), ("computer", r.Computer), ("program", r.Program) })
            {
                if (sound is null) continue;
                if (string.IsNullOrWhiteSpace(sound.File)) yield return $"{at}: \"{what}\" needs a \"file\".";
                if (!(sound.Volume is >= 0 and <= 2)) yield return $"{at}: the \"volume\" of \"{what}\" must be 0 to 2 (1 as it was recorded).";
                if (!(Math.Abs(sound.Start) <= 36_000)) yield return $"{at}: the \"start\" of \"{what}\" is in seconds of the screen's video.";
            }
            if (r.Camera is { } camera)
            {
                if (string.IsNullOrWhiteSpace(camera.File)) yield return $"{at}: \"camera\" needs a \"file\".";
                if (!(Math.Abs(camera.Start) <= 36_000)) yield return $"{at}: the \"start\" of \"camera\" is in seconds of the screen's video.";
                if (camera.RoomAt is { } room && (room.Length != 2 || !(room[0] >= 0 && room[1] > room[0]))) yield return $"{at}: \"roomAt\" must be [from, to]: seconds of the camera's video in which the room is empty, such as [0, 2].";
            }
            foreach (var t in r.Typing ?? new())
                if (t is not { Length: 2 } || !(t[0] >= 0 && t[1] > t[0])) { yield return $"{at}: each of \"typing\" must be [from, to] in seconds of the recording."; break; }
        }
        foreach (var problem in PointerStyle.Problems(c.Pointer)) yield return "\"pointer\": " + problem;
        foreach (var problem in WebcamLayer.Problems(c.Webcam, whole: true)) yield return "\"webcam\": " + problem;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            string at = $"Scene {(i + 1).ToString(CultureInfo.InvariantCulture)}";
            foreach (var problem in PointerStyle.Problems(s.Pointer)) yield return $"{at}: \"pointer\": {problem}";
            foreach (var problem in WebcamLayer.Problems(s.Webcam, whole: false)) yield return $"{at}: \"webcam\": {problem}";
            if (s.Kind != SceneKind.Footage)
            {
                if (s.Footage is not null) yield return $"{at}: \"footage\" belongs to footage scenes (\"kind\": \"footage\").";
                if (s.Cuts is { Count: > 0 }) yield return $"{at}: \"cuts\" belong to footage scenes (\"kind\": \"footage\").";
                if (s.Webcam is not null) yield return $"{at}: \"webcam\" belongs to footage scenes (\"kind\": \"footage\").";
                if (s.Pointer is not null) yield return $"{at}: \"pointer\" belongs to footage scenes (\"kind\": \"footage\").";
                continue;
            }
            if (s.Footage is not { } f)
            {
                yield return $"{at}: a footage scene needs \"footage\": which stretch of a recording it shows ({{ \"clip\": \"screen.mp4\", \"from\": 12.5, \"to\": 20 }}).";
                continue;
            }
            if (f.Clip is { Length: > 0 } && f.Of is { Length: > 0 }) yield return $"{at}: \"footage\" names a recording (\"of\") or a video file (\"clip\"), not both.";
            else if (string.IsNullOrWhiteSpace(f.Clip) && RecordingOf(c, s) is null)
                yield return f.Of is { Length: > 0 } missing ? $"{at}: no recording in \"screenRecordings\" is called \"{missing}\"."
                    : $"{at}: \"footage\" needs a \"clip\" (a video file), or the video needs \"screenRecordings\".";
            if (!(f.From is >= 0 and <= 360_000)) yield return $"{at}: \"from\" is in seconds of the recording, 0 or more.";
            if (f.To is { } to && !(to > f.From)) yield return $"{at}: \"to\" must come after \"from\".";
            if (f.Looked is { } looked && looked.Any(l => l is not { Length: 2 } || !(l[1] >= l[0]))) yield return $"{at}: each of \"looked\" must be [from, to] in seconds of the recording.";
            if (f.To is { } last && last - f.From > VideoComposition.MaxSceneSeconds) yield return $"{at}: a footage scene shows at most {VideoComposition.MaxSceneSeconds:0} seconds. Split it into several.";
            if (!(f.Hold is >= 0 and <= 60)) yield return $"{at}: \"hold\" must be 0 to 60 seconds.";
            if (!(f.Volume is >= 0 and <= 2)) yield return $"{at}: \"volume\" must be 0 to 2 (1 as it was recorded).";
            double before = 0;
            foreach (var cut in (s.Cuts ?? new()).OrderBy(x => x.Start))
            {
                if (!(cut.Start >= 0 && cut.End > cut.Start)) { yield return $"{at}: each of \"cuts\" needs a \"start\" and an \"end\" after it, in seconds of the scene's action."; break; }
                if (cut.Start < before - 1e-6) { yield return $"{at}: two \"cuts\" lie over each other. Make one of them."; break; }
                if ((s.SpeedUps ?? new()).Any(u => u.Start < cut.End - 1e-6 && u.End > cut.Start + 1e-6)) { yield return $"{at}: a part cannot be cut out and played faster at once: a \"cuts\" and a \"speedUps\" lie over each other."; break; }
                before = cut.End;
            }
        }
    }

    /// <summary>Lists what is empty as nothing.</summary>
    internal static void Clean(VideoComposition c)
    {
        c.ScreenRecordings?.RemoveAll(r => r is null);
        foreach (var r in c.ScreenRecordings ?? new())
        {
            r.Clip ??= "";
            r.Typing?.RemoveAll(t => t is null);
            foreach (var sound in new[] { r.Microphone, r.Computer, r.Program }.OfType<RecordedSound>()) sound.File ??= "";
            if (r.Camera is { } camera) camera.File ??= "";
        }
        if (c.ScreenRecordings is { Count: 0 }) c.ScreenRecordings = null;
        c.Webcam?.Moves?.RemoveAll(m => m is null);
        foreach (var s in c.Scenes)
        {
            s.Cuts?.RemoveAll(x => x is null);
            s.Webcam?.Moves?.RemoveAll(m => m is null);
        }
    }

    /// <summary>Every file the recordings and footage scenes name.</summary>
    internal static void Files(VideoComposition c, Action<int?, NamedFileKind, string, string?, Action<string>> add)
    {
        foreach (var r in c.ScreenRecordings ?? new())
        {
            add(null, NamedFileKind.Clip, "the screen's video", r.Clip, p => r.Clip = p);
            add(null, NamedFileKind.Text, "the pointer of the recording", r.Pointer, p => r.Pointer = p);
            if (r.Microphone is { } voice) add(null, NamedFileKind.Sound, "the recorded voice", voice.File, p => voice.File = p);
            if (r.Computer is { } computer) add(null, NamedFileKind.Sound, "the computer's sound", computer.File, p => computer.File = p);
            if (r.Program is { } program) add(null, NamedFileKind.Sound, "the program's sound", program.File, p => program.File = p);
            if (r.Camera is { } camera)
            {
                add(null, NamedFileKind.Clip, "the camera's video", camera.File, p => camera.File = p);
                add(null, NamedFileKind.Picture, "the picture of the empty room", camera.Room, p => camera.Room = p);
            }
        }
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Footage is { } f)
            {
                add(i, NamedFileKind.Clip, "the recorded video", f.Clip, p => f.Clip = p);
                add(i, NamedFileKind.Text, "the pointer of the recording", f.Pointer, p => f.Pointer = p);
            }
    }
}

/// <summary>What a video file says of itself: its picture's size, its length and whether it has sound, read from its header.</summary>
public sealed record Mp4Facts(int Width, int Height, double Seconds, bool Sound)
{
    /// <summary>How many pictures a second it has, on the whole.</summary>
    public double Rate { get; init; } = 30;

    private static readonly ConcurrentDictionary<string, Mp4Facts?> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A file's path, length and time of its last change; null when it is not there.</summary>
    public static string? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? string.Create(CultureInfo.InvariantCulture, $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>What the file is; null when it is not there or is not an MP4 that can be read.</summary>
    public static Mp4Facts? Of(string path)
    {
        if (Stamp(path) is not { } stamp) return null;
        if (Known.TryGetValue(stamp, out var known)) return known;
        Mp4Facts? facts = null;
        try
        {
            var tracks = Mp4Pieces.Read(path, pictureOnly: true);
            if (tracks.FirstOrDefault(t => t.Handler == "vide") is { } picture)
                facts = new Mp4Facts((int)(picture.Width >> 16), (int)(picture.Height >> 16), picture.Seconds, tracks.Any(t => t.Handler == "soun")) { Rate = picture.Seconds > 0 ? picture.Count / picture.Seconds : 30 };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException or IndexOutOfRangeException) { }
        if (Known.Count > 200) Known.Clear();
        return Known[stamp] = facts;
    }
}
