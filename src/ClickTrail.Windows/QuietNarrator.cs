using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Reads nothing aloud. Words the real voice has read before come back as they were (they are kept), and the rest is a
/// silence as long as reading them takes: for pictures of a video, which need its timing and not its sound.
/// </summary>
internal sealed class QuietNarrator(INarrator? voice) : INarrator
{
    /// <summary>How many times words were not read before, so their length is a guess.</summary>
    public int Guessed { get; private set; }

    public bool IsAvailable => true;
    public IReadOnlyList<string> Voices => voice?.Voices ?? Array.Empty<string>();
    public IReadOnlyList<string> VoicesFor(string language) => voice?.VoicesFor(language) ?? Array.Empty<string>();

    public Task<PcmAudio?> SpeakAsync(string text, string? name, CancellationToken ct = default) => SpeakAsync(text, name, 1, ct);

    public Task<PcmAudio?> SpeakAsync(string text, string? name, double pace, CancellationToken ct)
    {
        if (voice is not null && SpeechCache.Kept(voice, text, name, pace) is { } before) return Task.FromResult<PcmAudio?>(before);
        Guessed++;
        const int rate = 8_000;
        return Task.FromResult<PcmAudio?>(new PcmAudio(rate, new short[(int)(rate * Math.Max(0.2, Pacing.ReadingSeconds(text) / Math.Clamp(pace, 0.5, 2)))]));
    }
}
