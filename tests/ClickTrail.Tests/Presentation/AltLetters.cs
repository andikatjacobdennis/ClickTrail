using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClickTrail.Core.Text;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// The letters for the Alt key in the languages of ClickTrail. What stands together in a window in English stands together in all of them, so
/// every picture of a window in English also shows where a translation has given one letter to two things.
/// </summary>
internal static class AltLetters
{
    /// <summary>Texts with a letter and with places for numbers or names, and what they look like when these are filled in.</summary>
    private static readonly Lazy<(string Text, Regex Shown)[]> Filled = new(() => WordFile.Texts.Where(t => WordFile.Marks(t) == 1 && t.Contains("{0}", StringComparison.Ordinal))
        .Select(t => (t, new Regex("^" + Regex.Replace(Regex.Escape(t), @"\\\{\d+\}", "(.+)") + "$", RegexOptions.Singleline))).ToArray());

    private static readonly Lazy<IReadOnlyList<WordFile>> Languages = new(() => WordFile.Shipped.Select(c => WordFile.Of(c)!).ToList());

    /// <summary>What stands in the place of something else at another moment, so that the pictures show only one of the two.</summary>
    private static readonly (string Shown, string Instead)[] Changing =
    [
        ("_Pause", "_Resume"), ("_Next", "_Done"), ("_Put in {0} steps", "_Put in"), ("_Put in {0} steps", "_Put in 1 step"), ("_Save {0} files", "_Save"), ("_Save {0} files", "_Save 1 file"),
        ("_Put into this guide", "_Add to this video"), ("Save as a _guide of its own...", "Save as a _video of its own..."), ("_Fill in the rest", "_Stop"),
        ("_Steps, such as 3, 2-5 or 1, 4-6 (the guide has {0}):", "_Step:"),
    ];
    private static readonly Lock Gate = new();

    /// <summary>What is wrong with the letters of texts that stand together, given as they are shown in English.</summary>
    public static IEnumerable<string> Wrong(IEnumerable<string> shown) => Wrong(shown, Languages.Value);

    internal static IEnumerable<string> Wrong(IEnumerable<string> shown, IEnumerable<WordFile> languages)
    {
        var together = shown.Select(s => WordFile.Texts.Contains(s) ? s : Filled.Value.FirstOrDefault(f => f.Shown.IsMatch(s)).Text).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (together.Count < 2) yield break;
        var moments = Changing.Where(c => together.Contains(c.Shown) && !together.Contains(c.Instead)).Select(c => together.Select(t => t == c.Shown ? c.Instead : t).ToList()).Prepend(together).ToList();
        // For whoever gives the letters: every group of texts that stand together.
        if (Environment.GetEnvironmentVariable("CT_LETTERS_LIST") is { Length: > 0 } list)
            lock (Gate) File.AppendAllLines(list, moments.Select(m => JsonSerializer.Serialize(m, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
        foreach (var language in languages.Prepend(English))
            foreach (var same in moments.SelectMany(m => m.SelectMany(t => Letters(language, t).Select(l => (Letter: l, Text: t))).Distinct().GroupBy(x => x.Letter).Where(g => g.Count() > 1))
                         .Select(g => $"in \"{language.Language}\" Alt+{g.Key} belongs to more than one thing: {string.Join(", ", g.Select(s => $"\"{s.Text}\"").Order(StringComparer.Ordinal))}").Distinct())
                yield return same;
    }

    /// <summary>No translation at all: every text keeps its own letter.</summary>
    private static readonly WordFile English = new("en", "English", new Dictionary<string, WordForms>());

    /// <summary>The letter of a text in a language; several when it has a text for each form of a number.</summary>
    private static IEnumerable<char> Letters(WordFile language, string text)
    {
        var said = language.Words.TryGetValue(text, out var forms) && !forms.IsEmpty ? forms.All.Select(f => f.Text) : [text];
        return said.Select(t => WordFile.Mark(t) is >= 0 and var at ? char.ToUpperInvariant(t[at + 1]) : '\0').Where(l => l != '\0').Distinct();
    }
}
