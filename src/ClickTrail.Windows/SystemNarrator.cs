using ClickTrail.Core.Video;
using Windows.Media.SpeechSynthesis;

namespace ClickTrail.Windows;

/// <summary>Reads text aloud with the voices installed on this computer. Nothing leaves the computer.</summary>
public sealed class SystemNarrator : INarrator
{
    private IReadOnlyList<string>? _voices;

    public bool IsAvailable => Voices.Count > 0;

    public IReadOnlyList<string> Voices => _voices ??= LoadVoices();

    /// <summary>The voices installed for <paramref name="language"/> ("fr" finds "fr-FR" and "fr-CA" voices; "fr-CA" puts those first).</summary>
    public IReadOnlyList<string> VoicesFor(string language)
    {
        try
        {
            var wanted = LanguageCodes.Culture(language);
            return SpeechSynthesizer.AllVoices.Where(v => LanguageCodes.Same(v.Language, language))
                .OrderBy(v => wanted is not null && string.Equals(v.Language, wanted.Name, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Select(v => v.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or TypeLoadException)
        {
            return Array.Empty<string>();
        }
    }

    private static IReadOnlyList<string> LoadVoices()
    {
        try
        {
            return SpeechSynthesizer.AllVoices.Select(v => v.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or TypeLoadException)
        {
            return Array.Empty<string>();
        }
    }

    public async Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsAvailable) return null;
        try
        {
            using var synth = new SpeechSynthesizer();
            if (voice is { Length: > 0 } &&
                SpeechSynthesizer.AllVoices.FirstOrDefault(v => string.Equals(v.DisplayName, voice, StringComparison.OrdinalIgnoreCase)) is { } chosen)
                synth.Voice = chosen;
            // No pauses added at the start and end: the video's timing places the speech.
            synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
            synth.Options.PunctuationSilence = SpeechPunctuationSilence.Min;
            // These voices know no [pause] marks: what stands between two marks is said in one go, and the quiet put in between.
            var said = new List<(PcmAudio Speech, double Pause)>();
            foreach (var (stretch, pause) in SpeechPhrasing.Stretches(text))
            {
                using var stream = await synth.SynthesizeTextToStreamAsync(stretch).AsTask(ct).ConfigureAwait(false);
                using var reader = stream.AsStreamForRead();
                using var ms = new MemoryStream();
                await reader.CopyToAsync(ms, ct).ConfigureAwait(false);
                said.Add((PcmAudio.FromWav(ms.ToArray()), pause));
            }
            return Joined(said);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The stretches as one clip with their pauses. The voice's own silence where a pause is put in is cut off first, so
    /// the pause lasts as long as it says; a single stretch stays the very same sound.
    /// </summary>
    internal static PcmAudio? Joined(IReadOnlyList<(PcmAudio Speech, double Pause)> said)
    {
        if (said.Count == 0) return null;
        if (said.Count == 1) return said[0].Speech;
        int rate = said[0].Speech.SampleRate;
        var all = new List<short>();
        foreach (var (speech, pause) in said)
        {
            all.AddRange(SpeechPhrasing.Trim(Array.ConvertAll(speech.Samples, s => (float)s), rate).Select(v => (short)Math.Clamp(MathF.Round(v), short.MinValue, short.MaxValue)));
            all.AddRange(new short[(int)(pause * rate)]);
        }
        return new PcmAudio(rate, all.ToArray());
    }
}
