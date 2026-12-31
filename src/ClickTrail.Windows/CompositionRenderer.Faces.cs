using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Characters moved by a film of a person's face (see <see cref="FaceFilm"/>), or by a face before the camera right now.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The character that a face before the camera moves now, in place of a film of its own; null when none does.</summary>
    internal LiveCharacter? Live { get; set; }

    /// <summary>What the face in a film does at a moment of the scene (of the video, for the presenter).</summary>
    /// <param name="length">How long that scene is: so much of the film is looked at.</param>
    private FaceMove FaceAt(FaceFilm film, double time, double length) =>
        string.IsNullOrWhiteSpace(film.Clip) || film.Second(time) is not { } second || Clips.Facts(film.Clip) is not { } facts || second > facts.Seconds || FaceWayOf(film, length) is not { } way ? FaceMove.None
            : FaceAt(film, way, time, length, facts.Seconds, facts.Rate);

    /// <param name="seconds">How long the film is.</param>
    internal static FaceMove FaceAt(FaceFilm film, FaceWay way, double time, double length, double seconds, double rate)
    {
        if (film.Second(time) is not { } second || second > seconds) return FaceMove.None;
        var now = way.At(second * rate);
        // Where the film starts late or ends early, the character goes over to it softly, and back.
        double soft = 1;
        if (film.Start > 0) soft = Math.Min(soft, (time - film.Start) / 0.3);
        if (film.Start + seconds - film.From < length - 0.05) soft = Math.Min(soft, (seconds - second) / 0.3);
        return soft < 1 ? now with { Seen = now.Seen * Math.Clamp(soft, 0, 1) } : now;
    }

    /// <summary>What was worked out from the part of a film that a scene (or the video) so long uses.</summary>
    internal FaceWay? FaceWayOf(FaceFilm film, double length) => film.Clip is { Length: > 0 } clip && Clips.Facts(clip) is { } facts
        ? Clips.Repairs.Face(film, film.From, FilmEnds(film, length, facts.Seconds)) : null;

    /// <summary>The second of a film at which a scene (or the video) so long is over.</summary>
    internal static double FilmEnds(FaceFilm film, double length, double seconds) => Math.Min(seconds, film.From + Math.Max(0.1, length - film.Start));

    private StagePose Faced(StagePose pose, int scene, string name, FaceFilm? film, double time) =>
        Live is { Scene: { } at } live && at == scene && string.Equals(live.Name, name, StringComparison.OrdinalIgnoreCase) ? FaceFilms.On(pose, live.Now(time), live.Film)
        : film is null ? pose : FaceFilms.On(pose, FaceAt(film, time, _timeline.Lengths[scene]), film);

    /// <summary>
    /// The face on its head. When the head is turned, the face goes to that side, and its far side gets narrower: as on
    /// something round.
    /// </summary>
    private static void DrawTurnedFace(DrawingContext dc, StagePose pose)
    {
        var (x, y) = pose.Turned;
        if (x == 0 && y == 0) { DrawFace(dc, pose); return; }
        var rig = pose.Rig;
        double half = StagePlan.HeadHalfWidth(rig), cx = rig.Eyes.Count > 0 ? rig.Eyes.Average(e => e.X) : rig.MouthAt.X, cy = rig.Eyes.Count > 0 ? (rig.Eyes.Average(e => e.Y) + rig.MouthAt.Y) / 2 : rig.MouthAt.Y;
        if (half <= 0) half = rig.Height * 0.08;
        double thin = Math.Sqrt(Math.Max(0.2, 1 - x * x)), low = Math.Sqrt(Math.Max(0.4, 1 - y * y * 0.6));
        // One that is drawn half turned already has an ear on one side and the edge of its head near on the other.
        double reach = rig.View == "front" ? 0.62 : 0.3;
        dc.PushTransform(new MatrixTransform(thin, 0, 0, low, cx - cx * thin + x * half * reach, cy - cy * low + y * half * 0.4));
        DrawFace(dc, pose);
        dc.Pop();
    }
}
