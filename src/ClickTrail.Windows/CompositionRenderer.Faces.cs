using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Characters moved by a film of a person's face (see <see cref="FaceFilm"/>).</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>What the face in a film does at a moment of the scene (of the video, for the presenter).</summary>
    /// <param name="length">How long that scene is: so much of the film is looked at.</param>
    private FaceMove FaceAt(FaceFilm film, double time, double length)
    {
        if (string.IsNullOrWhiteSpace(film.Clip) || film.Second(time) is not { } second || Clips.Facts(film.Clip) is not { } facts || second > facts.Seconds) return FaceMove.None;
        if (FaceWayOf(film, length) is not { } way) return FaceMove.None;
        var now = way.At(second * facts.Rate);
        // Where the film starts late or ends early, the character goes over to it softly, and back.
        double soft = 1;
        if (film.Start > 0) soft = Math.Min(soft, (time - film.Start) / 0.3);
        if (film.Start + facts.Seconds - film.From < length - 0.05) soft = Math.Min(soft, (facts.Seconds - second) / 0.3);
        return soft < 1 ? now with { Seen = now.Seen * Math.Clamp(soft, 0, 1) } : now;
    }

    /// <summary>What was worked out from the part of a film that a scene (or the video) so long uses.</summary>
    internal FaceWay? FaceWayOf(FaceFilm film, double length) => film.Clip is { Length: > 0 } clip && Clips.Facts(clip) is { } facts
        ? Clips.Repairs.Face(film, film.From, Math.Min(facts.Seconds, film.From + Math.Max(0.1, length - film.Start))) : null;

    private StagePose Faced(StagePose pose, FaceFilm? film, double time, double length) => film is null ? pose : FaceFilms.On(pose, FaceAt(film, time, length), film);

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
