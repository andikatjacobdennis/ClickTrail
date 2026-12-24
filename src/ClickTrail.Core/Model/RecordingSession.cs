namespace ClickTrail.Core.Model;

public sealed class RecordingSession
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public List<RecordedStep> Steps { get; set; } = new();
    /// <summary>Raw input events dropped because the input queue overflowed.</summary>
    public int DroppedInputEvents { get; set; }
    /// <summary>Steps whose screenshot failed or was dropped.</summary>
    public int FailedCaptures { get; set; }
    public bool IsSaved { get; set; }
    public string? OperatingSystem { get; set; }
    /// <summary>True when the summary file was missing or damaged and the recording was rebuilt from its step log.</summary>
    public bool RebuiltFromJournal { get; set; }
    /// <summary>Document title chosen in the review; exports fall back to "Recorded Steps".</summary>
    public string? Title { get; set; }
    public string? Author { get; set; }
    /// <summary>Short introduction shown under the title in exports.</summary>
    public string? Summary { get; set; }
    /// <summary>The language of the guide ("fr"): the one it was recorded in, or was put into. Null for English.</summary>
    public string? Language { get; set; }
    /// <summary>The fixed words of its documents in that language, by their English text, when the guide brings its own (see <see cref="Text.GuideWords"/>).</summary>
    public Dictionary<string, string>? FixedWords { get; set; }

    /// <summary>
    /// The session as it is exported: steps left out by the user are dropped and the rest renumbered 1..n.
    /// Returns this same instance when nothing is left out.
    /// </summary>
    public RecordingSession ForExport()
    {
        if (!Steps.Any(s => s.ExcludeFromExport)) return this;
        var copy = (RecordingSession)MemberwiseClone();
        copy.Steps = Steps.Where(s => !s.ExcludeFromExport).Select(s => s.Clone()).ToList();
        for (int i = 0; i < copy.Steps.Count; i++) copy.Steps[i].Number = i + 1;
        copy.FailedCaptures = copy.Steps.Count(s => s.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped);
        return copy;
    }

    /// <summary>A copy with steps of its own, to be changed without changing this one.</summary>
    public RecordingSession Copy()
    {
        var copy = (RecordingSession)MemberwiseClone();
        copy.Steps = Steps.Select(s => s.Clone()).ToList();
        copy.VideoPauses = VideoPauses.ToList();
        copy.Tracks = Tracks.ToList();
        copy.FixedWords = FixedWords is null ? null : new Dictionary<string, string>(FixedWords, StringComparer.Ordinal);
        return copy;
    }

    /// <summary>The screen video recorded with the steps (a file in the session folder), if any.</summary>
    public string? ScreenVideoFile { get; set; }
    public double ScreenVideoSeconds { get; set; }
    /// <summary>Pauses during the screen video, to place each step at its moment in the video.</summary>
    public List<Video.VideoPause> VideoPauses { get; set; } = new();
    /// <summary>
    /// What was recorded beside the steps, each in a file of its own: the pointer, the microphone, the computer's sound, the
    /// camera. The screen video itself is <see cref="ScreenVideoFile"/>, and is not listed again.
    /// </summary>
    public List<RecordedTrack> Tracks { get; set; } = new();

    public const string DefaultTitle = "Recorded Steps";
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Text.GuideWords.Of(this)[DefaultTitle] : Title.Trim();

    public TimeSpan Duration => (EndedAt ?? StartedAt) - StartedAt;
}
