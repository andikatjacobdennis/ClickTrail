namespace StepsRecorder.Core.Model;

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

    public TimeSpan Duration => (EndedAt ?? StartedAt) - StartedAt;
}
