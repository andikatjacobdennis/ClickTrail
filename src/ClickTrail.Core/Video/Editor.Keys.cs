namespace ClickTrail.Core.Video;

/// <summary>How code is typed: letter by letter, each with its time; and with a planned slip when it is asked for.</summary>
internal static class EditorKeys
{
    /// <summary>What the typed text is at a moment, and the key that made it ('\b' for the one that takes a letter back).</summary>
    public readonly record struct Key(double At, string Text, char Pressed);

    private static bool IsLetter(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Where a slip is made: the letter it starts at, and what is typed wrongly there before it is taken back. For "true" two
    /// letters of the longest word change places; a word given is typed instead of the one it is most like. Null: no such word.
    /// </summary>
    public static (int At, string Wrong)? Slip(string text, string? wanted)
    {
        if (wanted is null || wanted.Trim().Equals("false", StringComparison.OrdinalIgnoreCase)) return null;
        var words = new List<(int At, string Word)>();
        for (int i = 0; i < text.Length;)
        {
            if (!IsLetter(text[i])) { i++; continue; }
            int j = i;
            while (j < text.Length && IsLetter(text[j])) j++;
            words.Add((i, text[i..j]));
            i = j;
        }
        if (wanted.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (at, word) in words.Where(w => w.Word.Length >= 4).OrderByDescending(w => w.Word.Length))
                for (int k = word.Length / 2 - 1, tried = 0; tried < word.Length - 1; tried++, k = (k + 1) % (word.Length - 1))
                    if (word[k] != word[k + 1] && char.IsLower(word[k]) && char.IsLower(word[k + 1])) return (at + k, $"{word[k + 1]}{word[k]}");
            return null;
        }
        string slip = wanted.Trim();
        foreach (var (at, word) in words.Where(w => w.Word != slip).OrderBy(w => Far(w.Word, slip)))
        {
            if (Far(word, slip) > Math.Max(2, word.Length / 3)) return null;
            int same = 0;
            while (same < word.Length && same < slip.Length && word[same] == slip[same]) same++;
            return same == slip.Length ? null : (at + same, slip[same..]);
        }
        return null;
    }

    /// <summary>How many letters have to change, come or go to make one word the other.</summary>
    private static int Far(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int before = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int was = row[j];
                row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, before + (a[i - 1] == b[j - 1] ? 0 : 1));
                before = was;
            }
        }
        return row[^1];
    }

    /// <summary>
    /// The keys pressed to type a text, from <paramref name="at"/>: spaces at its start come at once (the editor puts them there).
    /// With a slip the wrong letters are typed, there is a short pause, they are taken back one by one, and it goes on.
    /// </summary>
    public static IReadOnlyList<Key> Of(string text, double at, double perLetter, (int At, string Wrong)? slip = null)
    {
        var made = new List<Key>();
        int first = text.Length - text.TrimStart().Length;
        double t = at;
        if (first > 0) made.Add(new Key(t, text[..first], '\0'));
        for (int i = first; i < text.Length; i++)
        {
            if (slip is var (wrongAt, wrong) && wrongAt == i)
            {
                for (int k = 1; k <= wrong.Length; k++) { made.Add(new Key(t, text[..i] + wrong[..k], wrong[k - 1])); t += perLetter; }
                t += 0.45;
                for (int k = wrong.Length - 1; k >= 0; k--) { made.Add(new Key(t, text[..i] + wrong[..k], '\b')); t += 0.13; }
                t += 0.12;
            }
            made.Add(new Key(t, text[..(i + 1)], text[i]));
            t += perLetter;
        }
        return made;
    }
}
