namespace ClickTrail.Core.Video;

/// <summary>
/// Finds a voice by the name a person writes. Voices are listed with their full names ("Heart (natural, American,
/// female)"), and a video may name one shorter ("Heart"). A name that fits no voice is told, never quietly replaced.
/// </summary>
public static class VoiceNames
{
    /// <summary>
    /// The full name of the voice meant by <paramref name="name"/>: written in full, or what stands before its brackets,
    /// or words that only one voice has in its name. Null when no voice fits, or when several do.
    /// </summary>
    /// <param name="voices">The full names of the voices there are, best first.</param>
    /// <param name="preferred">The ones to take first when two have the same short name (those that speak the video's language).</param>
    public static string? Find(string? name, IReadOnlyList<string> voices, IReadOnlyList<string>? preferred = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string wanted = name.Trim();
        bool Is(string a) => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase);
        if (voices.FirstOrDefault(Is) is { } whole) return whole;
        if ((preferred ?? Array.Empty<string>()).Where(voices.Contains).Concat(voices).FirstOrDefault(v => Is(Short(v))) is { } shorter) return shorter;
        var words = Words(wanted);
        if (words.Count == 0) return null;
        var fitting = voices.Where(v => words.IsSubsetOf(Words(v))).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        return fitting.Count == 1 ? fitting[0] : null;
    }

    /// <summary>The voices a video names that are not on this computer, each with where it is named and what happens instead.</summary>
    /// <param name="voices">The full names of the voices there are; with none, nothing is said here (the render says so itself).</param>
    public static IReadOnlyList<ContentNote> Unknown(VideoComposition c, IReadOnlyList<string> voices)
    {
        var notes = new List<ContentNote>();
        if (voices.Count == 0) return notes;
        void Look(string? name, int? scene, string where, string instead)
        {
            if (string.IsNullOrWhiteSpace(name) || Find(name, voices) is not null) return;
            notes.Add(new ContentNote(scene, "voice", $"{where} names the voice \"{name.Trim()}\", which is not on this computer, so {instead}. \"ClickTrail video voices\" lists the ones that are."));
        }
        // Only voices that would be heard: a scene with your own recording needs none.
        var spoken = Enumerable.Range(0, c.Scenes.Count)
            .Where(i => !string.IsNullOrWhiteSpace(c.Scenes[i].Narration) && c.RecordingParts(i).Count == 0 && !Footages.Speaks(c, i)).ToList();
        if (spoken.Count > 0) Look(c.Voice.Name, null, "\"voice.name\"", "the usual voice reads the video");
        foreach (var speaker in c.Speakers ?? new List<SpeakerLayer>())
        {
            int at = spoken.FindIndex(i => string.Equals(c.Scenes[i].Speaker?.Trim(), speaker.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (at >= 0) Look(speaker.Voice, spoken[at], $"The speaker \"{speaker.Name.Trim()}\"", "the video's own voice reads these scenes");
        }
        if (c.Scenes.Any(s => !string.IsNullOrWhiteSpace(s.Description))) Look(c.Voice.Describer, null, "\"voice.describer\"", "the video's own voice reads the descriptions");
        foreach (var layer in c.Languages ?? new List<LanguageLayer>())
            Look(layer.Voice, null, $"The language \"{layer.Code}\"", "another voice for that language is looked for");
        return notes;
    }

    /// <summary>What stands before the brackets: "Heart" of "Heart (natural, American, female)".</summary>
    private static string Short(string voice) => voice.IndexOf(" (", StringComparison.Ordinal) is > 0 and var at ? voice[..at] : voice;

    private static HashSet<string> Words(string text) =>
        new(text.Split(new[] { ' ', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
}
