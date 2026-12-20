namespace ClickTrail.Core.Video;

public static partial class Characters
{
    /// <summary>
    /// The mouth shapes of words as they are said: each word's letters share its time (vowels a little more), each
    /// letter (or pair, like "th" and "oo") a shape; the lips close for m, b and p. Between words with a gap the mouth
    /// rests. Only words that start inside [<paramref name="from"/>, <paramref name="to"/>).
    /// </summary>
    public static List<(double At, string Shape)> MouthShapes(IReadOnlyList<TimedWord> words, double from = 0, double to = double.PositiveInfinity)
    {
        var shapes = new List<(double, string)>();
        void Put(double at, string shape)
        {
            if (shapes.Count > 0 && shapes[^1].Item2 == shape) return;
            if (shapes.Count > 0 && at - shapes[^1].Item1 < 1e-6) shapes[^1] = (at, shape);
            else shapes.Add((at, shape));
        }
        for (int w = 0; w < words.Count; w++)
        {
            var word = words[w];
            if (word.Start < from - 1e-9 || word.Start >= to) continue;
            var sounds = Sounds(word.Text);
            if (sounds.Count == 0) continue;
            double total = sounds.Sum(s => s.Weight), at = word.Start, length = Math.Max(0.05, word.End - word.Start);
            foreach (var (shape, weight) in sounds)
            {
                Put(at, shape);
                at += length * weight / total;
            }
            // A gap before the next word (or the end of the line) lets the lips rest.
            double next = w + 1 < words.Count && words[w + 1].Start < to ? words[w + 1].Start : double.PositiveInfinity;
            if (next - word.End > 0.12 || double.IsPositiveInfinity(next)) Put(word.End, "rest");
        }
        return shapes;
    }

    /// <summary>The sounds of a written word as mouth shapes, each with its share of the word's time.</summary>
    public static List<(string Shape, double Weight)> Sounds(string text)
    {
        var letters = new string(text.ToLowerInvariant().Where(char.IsLetter).ToArray());
        var list = new List<(string, double)>();
        for (int i = 0; i < letters.Length; i++)
        {
            char ch = letters[i];
            char next = i + 1 < letters.Length ? letters[i + 1] : '\0';
            // A last "e" after a consonant is not said ("make", "code").
            if (ch == 'e' && i == letters.Length - 1 && i > 1 && !"aeiouy".Contains(letters[i - 1])) continue;
            string pair = next == '\0' ? "" : $"{ch}{next}";
            (string Shape, double Weight)? two = pair switch
            {
                "th" => ("l", 1), "ph" => ("fv", 1), "sh" or "ch" => ("u", 1), "oo" or "ou" or "ow" => ("u", 1.6),
                "ee" or "ea" => ("e", 1.6), "ng" or "ck" => ("e", 1), _ => null,
            };
            if (two is { } found) { list.Add(found); i++; continue; }
            list.Add(ch switch
            {
                'm' or 'b' or 'p' => ("mbp", 1.0),
                'f' or 'v' => ("fv", 1.0),
                'o' => ("o", 1.5),
                'u' or 'w' or 'q' => ("u", 1.3),
                'a' or 'i' => ("a", 1.5),
                'e' or 'y' => ("e", 1.4),
                'l' or 't' or 'd' or 'n' => ("l", 0.9),
                'h' => ("a", 0.6),
                _ => ("e", 0.8),
            });
        }
        return list;
    }

    private static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "or", "but", "of", "to", "in", "on", "at", "for", "with", "by", "from", "is", "are", "was", "were",
        "be", "it", "its", "this", "that", "these", "those", "i", "you", "he", "she", "we", "they", "me", "him", "her", "us", "them",
        "my", "your", "our", "their", "as", "if", "so", "do", "does", "did", "has", "have", "had", "not", "can", "will", "just",
        "then", "than", "there", "here", "what", "which", "who", "when", "how", "all", "up", "out", "into", "about", "very",
    };

    /// <summary>
    /// The words said with weight, for gestures to land on: in each sentence, up to two that are not small words,
    /// chosen by how long they are held, whether a pause follows, and how long they are; at least a second apart.
    /// </summary>
    public static List<TimedWord> StressedWords(IReadOnlyList<TimedWord> words, double from = 0, double to = double.PositiveInfinity)
    {
        var picked = new List<TimedWord>();
        var sentence = new List<(TimedWord Word, double Score)>();
        void Close()
        {
            foreach (var (word, _) in sentence.OrderByDescending(s => s.Score).Take(2))
                if (picked.All(p => Math.Abs(p.Start - word.Start) >= 1.0)) picked.Add(word);
            sentence.Clear();
        }
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (w.Start < from - 1e-9 || w.Start >= to) continue;
            string plain = new string(w.Text.Where(char.IsLetterOrDigit).ToArray());
            if (plain.Length > 1 && !Small.Contains(plain))
            {
                double pause = i + 1 < words.Count ? words[i + 1].Start - w.End : 0.5;
                double score = (w.End - w.Start) / Math.Max(3, plain.Length) * 4 + (pause >= 0.25 ? 0.35 : 0) + (plain.Length >= 6 ? 0.2 : 0)
                               + (w.Text.Any(char.IsDigit) ? 0.3 : 0);
                sentence.Add((w, score));
            }
            if (w.Text.TrimEnd().EndsWith('.') || w.Text.TrimEnd().EndsWith('!') || w.Text.TrimEnd().EndsWith('?')) Close();
        }
        Close();
        return picked.OrderBy(p => p.Start).ToList();
    }

    /// <summary>When a phrase is over (the end of its last word), or null when it is not said.</summary>
    public static double? EndOf(Moment? until, IReadOnlyList<TimedWord> words)
    {
        if (until is null) return null;
        if (until.Word is not { Length: > 0 } phrase) return until.Seconds;
        if (LessonSchedule.WordTime(words, phrase, until.Occurrence) is not { } start) return until.Seconds;
        int first = -1;
        for (int i = 0; i < words.Count; i++) if (Math.Abs(words[i].Start - start) < 1e-9) { first = i; break; }
        if (first < 0) return start;
        int count = phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return words[Math.Min(words.Count - 1, first + count - 1)].End;
    }
}
