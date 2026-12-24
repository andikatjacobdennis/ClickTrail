using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>Stands in for the microphone where an organisation has turned off recording sound.</summary>
public sealed class NoVoiceInput : IVoiceInput
{
    public IReadOnlyList<string> Microphones => Array.Empty<string>();
    public int Rate => 48_000;
    public void Start(string? microphone, Action<short[]> heard) => throw new IOException(T("Your organisation has turned off recording a microphone."));
    public void Stop() { }
}
