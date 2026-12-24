using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>What a check says about things worked out from pictures and clips: subjects cut out, and clips put right.</summary>
internal static class PictureSections
{
    /// <param name="own">The video as its author wrote it.</param>
    /// <param name="t">The same laid out in time.</param>
    /// <param name="place">Where a scene of the author's is in the timeline.</param>
    public static IEnumerable<CheckSection> Of(VideoComposition own, CompositionTimeline t, Func<int, int?> place, CancellationToken ct)
    {
        if (CutOuts.In(own)) yield return new("Subjects cut out", CutOuts.Notes(own, place, ct), "each one stands out clearly from its background");
        if (FilmedClips.Look is not { } look || !FilmedClips.In(t.Composition)) yield break;
        (IReadOnlyList<ContentNote> Found, string Done) clips;
        try { clips = look(t, ct); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or ArgumentException) { clips = (new[] { new ContentNote(null, "clip", "The clips could not be looked at: " + ex.Message) }, ""); }
        yield return new("Filmed clips", clips.Found, clips.Done.Length > 0 ? clips.Done : "nothing to change");
        if (clips.Found.Count > 0 && clips.Done.Length > 0) yield return new("What is done to them", Array.Empty<ContentNote>(), clips.Done);
    }
}
