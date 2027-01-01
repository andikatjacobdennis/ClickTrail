using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A thought that a voice said in one go, and when it begins, in seconds from the start of the sound.</summary>
public readonly record struct SpokenThought(string Text, double Start);

/// <summary>A word as the voice says it; without a text it is not heard.</summary>
/// <param name="Written">Which word of the narration it belongs to (from 0).</param>
/// <param name="Lasts">About how long it is said, counted in syllables.</param>
/// <param name="Pause">How surely the voice pauses after it: 1.6 at the end of a sentence, 0.8 at the end of a part of one.</param>
internal readonly record struct SaidWord(string Text, int Written, double Lasts, double Pause);

/// <summary>
/// How a narration is read aloud: what is said for each of its words ("C#" is "C sharp"; as code, "2&gt;&amp;1" is "2 greater than and 1"), and with
/// which of them a thought begins. With it, everything on the screen goes by what is heard and not by what is written.
/// </summary>
internal sealed class Reading
{
    /// <summary>A word that is shown and not said, such as an emoji, takes almost no time.</summary>
    private const double Unheard = 0.05;
    private readonly int[] _first;

    private Reading(string written, IReadOnlyList<SaidWord> said, IReadOnlyList<int> begins, int words)
    {
        (Written, Said, Begins) = (written, said, begins);
        _first = new int[words];
        for (int k = said.Count - 1; k >= 0; k--) _first[said[k].Written] = k;
    }

    /// <summary>The narration as it is written, with its marks.</summary>
    public string Written { get; }

    /// <summary>What is said, in order. Every written word has at least one of them.</summary>
    public IReadOnlyList<SaidWord> Said { get; }

    /// <summary>For each thought, the said word that it begins with.</summary>
    public IReadOnlyList<int> Begins { get; }

    /// <summary>The first word that is said for a written one.</summary>
    public int First(int word) => _first[word];

    /// <param name="written">The narration as it is written, with its marks.</param>
    /// <param name="say">What the voice is given for a piece of a narration.</param>
    /// <param name="thoughts">What it was given for the whole of it, one thought after the other.</param>
    public static Reading Of(string written, Func<string, string> say, IReadOnlyList<SpokenThought> thoughts)
    {
        var words = VoiceMarks.Places(written);
        var pauses = VoiceMarks.Pause().Matches(written).Select(m => m.Index).ToList();
        // Where one thought may end and the next begin: after a sentence, and at a pause that is marked.
        bool Ends(int word) => SpokenWords.EndsSentence(words[word].Text) || word + 1 < words.Count && pauses.Any(p => p >= words[word].To && p < words[word + 1].From);
        var said = new List<string>();
        var begins = new List<int>();
        foreach (var t in thoughts)
        {
            begins.Add(said.Count);
            said.AddRange(Split(t.Text));
        }
        var whose = Whose(words.Select(w => (w.Text, w.Code)).ToList(), Ends, say, said, begins);

        var all = new List<SaidWord>(said.Count);
        var starts = Enumerable.Repeat(-1, begins.Count).ToArray();
        for (int i = 0, j = 0; i < words.Count; i++)
        {
            if (j >= said.Count || whose[j] != i) all.Add(new SaidWord("", i, Unheard, 0));
            for (; j < said.Count && whose[j] == i; j++)
            {
                for (int t = 0; t < begins.Count; t++) if (begins[t] == j) starts[t] = Start(all);
                double pause = PauseAfter(said[j], j + 1 < said.Count && !begins.Contains(j + 1) ? said[j + 1] : null);
                all.Add(new SaidWord(said[j], i, Lasts(said[j], pause), pause));
            }
        }
        for (int t = 0; t < starts.Length; t++) if (starts[t] < 0) starts[t] = all.Count;
        return new Reading(written, all, starts, words.Count);

        // An emoji that stands before the first word of a thought, after the end of the one before, is shown with it.
        int Start(List<SaidWord> before)
        {
            int at = before.Count;
            for (int k = before.Count - 1; k >= 0 && before[k].Text.Length == 0; k--)
                if (k == 0 || Ends(before[k].Written - 1)) at = k;
            return at;
        }
    }

    private static string[] Split(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// For each said word, the written word that it belongs to. Each written word is said alone, and what is said for all of them together is laid
    /// beside what was really said: the two are the same but for formulas and names of several words, which are said as one.
    /// </summary>
    private static int[] Whose(List<(string Text, bool Code)> words, Func<int, bool> ends, Func<string, string> say, List<string> said, List<int> begins)
    {
        var whose = new int[said.Count];
        var plain = said.Select(LessonSchedule.Plain).ToHashSet(StringComparer.Ordinal);
        var asked = new Dictionary<(string, bool), string[]>();
        var alone = new List<(string Text, int Word)>();
        for (int i = 0; i < words.Count; i++)
        {
            var (text, code) = words[i];
            // Most words are said as they are written: these need not be asked for.
            if (plain.Contains(LessonSchedule.Plain(text))) { alone.Add((text, i)); continue; }
            if (!asked.TryGetValue(words[i], out var parts)) asked[words[i]] = parts = Split(say(code ? "`" + text + "`" : text));
            foreach (var part in parts) alone.Add((part, i));
        }
        var found = SpokenWords.Align(alone.Select(a => a.Text).ToList(), said);
        for (int k = 0, from = 0, first = 0; k <= alone.Count; k++)
        {
            int at = k < alone.Count ? found[k] : said.Count;
            if (at < 0) continue;
            Share(from, at, first, k);
            if (k < alone.Count) whose[at] = alone[k].Word;
            (from, first) = (at + 1, k + 1);
        }
        return whose;

        // Between two words that were found again: the said words from "from" to before "to", and the ones that were said alone from "first" to before "last".
        void Share(int from, int to, int first, int last)
        {
            if (from >= to) return;
            if (begins.Find(b => b > from && b < to) is > 0 and var begin)
            {
                // A new thought begins among them: what is written before the end of a sentence was said before that.
                int end = first;
                while (end < last && !ends(alone[end].Word)) end++;
                while (end + 1 < last && alone[end + 1].Word == alone[end].Word) end++;
                int next = end < last ? end + 1 : first > 0 && ends(alone[first - 1].Word) ? first : last;
                Share(from, begin, first, next);
                Share(begin, to, next, last);
                return;
            }
            int before = first > 0 ? alone[first - 1].Word : -1, after = last < alone.Count ? alone[last].Word : -1;
            for (int j = from; j < to; j++)
                whose[j] = last > first ? alone[first + (int)((long)(j - from) * (last - first) / (to - from))].Word
                    // Nothing else is written there: more is said for the word before, or for the one that a thought begins with.
                    : Math.Max(0, after >= 0 && (before < 0 || begins.Contains(from)) ? after : before);
        }
    }

    // ------------------------------------------------------------------------------------------------ how long a word is said

    /// <summary>The last word before a pause is drawn out. (Measured on 1593 thoughts of a natural voice: they last as long as this says, give or take 9 %.)</summary>
    private static double Lasts(string word, double pause) => Syllables(word) is > 0 and var syllables ? syllables + 0.3 + pause switch { > 1 => 1.5, > 0 => 0.5, _ => 0 } : Unheard;

    /// <summary>The voice runs on over one full stop before a small letter: "approx. five". (A sentence that begins with one is said with a capital letter.)</summary>
    /// <param name="next">The word that is said next in the same thought.</param>
    private static double PauseAfter(string word, string? next)
    {
        if (next is not null && char.IsLower(next[0]) && word.EndsWith('.') && !word.EndsWith("..", StringComparison.Ordinal)) return 0;
        if (SpokenWords.EndsSentence(word)) return 1.6;
        return word.TrimEnd('"', '\'', '”', '’', '»', ')') is { Length: > 0 } bare && ",;:—–".Contains(bare[^1], StringComparison.Ordinal) ? 0.8 : 0;
    }

    /// <summary>
    /// About how many syllables are heard for a word as it is given to the voice: a number is read as number words, some signs have a name, and letters
    /// without a vowel are read one by one.
    /// </summary>
    internal static double Syllables(string word)
    {
        double heard = 0;
        for (int i = 0; i < word.Length;)
        {
            int from = i;
            if (char.IsAsciiDigit(word[i]))
            {
                // "1,024" is one number.
                bool Thousands(int at) => word[at] == ',' && at + 3 < word.Length && word.AsSpan(at + 1, 3).IndexOfAnyExceptInRange('0', '9') < 0 && (at + 4 == word.Length || !char.IsAsciiDigit(word[at + 4]));
                while (i < word.Length && (char.IsAsciiDigit(word[i]) || Thousands(i))) i++;
                heard += Digits(word[from..i].Replace(",", "", StringComparison.Ordinal), from > 1 && word[from - 1] == '.' && char.IsAsciiDigit(word[from - 2]));
            }
            else if (Spells(word[i]))
            {
                while (i < word.Length && Spells(word[i])) i++;
                heard += Letters(word[from..i]);
            }
            else
            {
                bool inside = i > 0 && i + 1 < word.Length && char.IsLetterOrDigit(word[i - 1]) && char.IsLetterOrDigit(word[i + 1]);
                heard += Sign(word[i++], inside);
            }
        }
        return heard;
    }

    private static bool Spells(char c) => char.IsLetter(c) || c is '\'' or '’' || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    /// <summary>The name of a sign that is read out: and, plus, at, slash, hash; equals, percent, backslash, tilde, dollar; asterisk; and a dot or point inside a word.</summary>
    private static double Sign(char c, bool inside) => c switch
    {
        '&' or '+' or '@' or '/' or '#' => 1,
        '=' or '%' or '\\' or '~' or '$' or '€' or '£' => 2,
        '*' => 3,
        '.' when inside => 1,
        _ => char.IsDigit(c) ? 1 : 0,
    };

    private static double Letters(string part)
    {
        const string vowels = "aeiouy";
        var plain = new StringBuilder();
        foreach (char c in part.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetter(c)) plain.Append(char.ToLowerInvariant(c));
            // An accent does not make a vowel longer, but an "é" at the end of a word is never silent as an "e" can be.
            else if (plain.Length > 0 && vowels.Contains(plain[^1], StringComparison.Ordinal) && c is not ('\'' or '’')) plain[^1] = 'a';
        }
        string said = plain.ToString();
        if (said.Length == 0) return 0;
        // Another script: most of its letters are consonants that are said with a vowel.
        if (!said.Any(char.IsAsciiLetter)) return Math.Max(1, said.Length * 0.7);
        return said.AsSpan().IndexOfAny(vowels) < 0 ? said.Sum(c => c == 'w' ? 3 : 1) : SpeechTiming.Syllables(said);
    }

    /// <param name="fraction">They stand after a point.</param>
    private static double Digits(string digits, bool fraction)
    {
        // "007", the places after a point and very long numbers are read digit by digit.
        if (digits.Length > 12 || digits.Length > 1 && digits[0] == '0' || fraction && digits.Length > 2) return digits.Sum(d => d is '0' or '7' ? 2 : 1);
        return Number(long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    /// <summary>The syllables of a number in words: 1981 is "nineteen hundred eighty-one", 5001 "five thousand one".</summary>
    private static int Number(long n)
    {
        ReadOnlySpan<byte> small = [2, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 3, 1, 2, 2, 2, 2, 3, 2, 2];
        int Rest(long part) => part == 0 ? 0 : Number(part);
        if (n < 20) return small[(int)n];
        if (n < 100) return (n / 10 == 7 ? 3 : 2) + Rest(n % 10);
        if (n < 1000 || n is >= 1100 and < 2000) return Number(n / 100) + 2 + Rest(n % 100);
        long unit = n < 1_000_000 ? 1000 : n < 1_000_000_000 ? 1_000_000 : 1_000_000_000;
        return Number(n / unit) + 2 + Rest(n % unit);
    }
}

/// <summary>Where a voice speaks in speech that was made here, together with how the narration is said in it and when each of its thoughts begins.</summary>
internal sealed class SaidStretches(IEnumerable<(double Start, double End)> stretches, Reading reading, IReadOnlyList<SpokenThought> thoughts) : List<(double Start, double End)>(stretches)
{
    public Reading Reading => reading;

    /// <summary>The said word that each thought begins with, and when it does.</summary>
    public IEnumerable<(int Said, double At)> Begins => reading.Begins.Zip(thoughts, (said, thought) => (said, thought.Start));
}
