namespace ClickTrail.Core.Video;

/// <summary>What is said about a video's filmed clips before it is rendered. The clips are looked at by the part of ClickTrail that can read them.</summary>
public static class FilmedClips
{
    /// <summary>Looks at the clips of a video: what is doubtful, and what is done to each in one sentence. Null where clips cannot be read.</summary>
    public static Func<CompositionTimeline, CancellationToken, (IReadOnlyList<ContentNote> Found, string Done)>? Look { get; set; }

    /// <summary>True when something has to be worked out from a clip.</summary>
    public static bool In(VideoComposition c) =>
        c.Signer?.Repair is { Any: true } || c.Canvas.TitleFill?.Repair is { Any: true } || FaceFilms.In(c).Any() || c.Scenes.Any(In);

    /// <summary>True when something has to be worked out from a clip of this scene.</summary>
    public static bool In(Scene s) =>
        s.TitleFill?.Repair is { Any: true } || s.Elements?.Any(e => e.Repair is { Any: true } || e.TextFill?.Repair is { Any: true } || e.Track is { OnSurface: true }) == true;
}
