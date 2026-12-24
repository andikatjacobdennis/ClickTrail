using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>
    /// The words ClickTrail adds to a video itself, in the video's own language: each in English ("By the end you can")
    /// with what to write instead. <c>video words</c> lists the ones a video uses.
    /// </summary>
    public Dictionary<string, string>? Phrases { get; set; }

    /// <summary>One of ClickTrail's own phrases, in the video's words, with its gaps ({0}, {1}) filled.</summary>
    public string Phrase(string english, params object[] with) => OwnPhrases.Say(Phrases, english, with);

    /// <summary>A title the video may give itself: ClickTrail's usual one is said in the video's words.</summary>
    internal string PhraseOr(string given, string usual) => given == usual ? Phrase(usual) : given;

    /// <summary>"a, b and c", in the video's words.</summary>
    internal string Listed(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => Phrase("{0} and {1}", string.Join(", ", items.Take(items.Count - 1)), items[^1]),
    };
}

/// <summary>The words ClickTrail puts into videos itself: on the cards it makes, under a countdown, and in a description.</summary>
public static partial class OwnPhrases
{
    [ThreadStatic] private static List<string>? _asked;

    /// <summary>The phrases <paramref name="work"/> asks for on this thread, in the order they are first used.</summary>
    internal static IReadOnlyList<string> AskedBy(Action work)
    {
        var before = _asked;
        var asked = _asked = new List<string>();
        try { work(); }
        finally { _asked = before; }
        return asked;
    }

    internal static string Say(IReadOnlyDictionary<string, string>? own, string english, params object[] with)
    {
        if (_asked is { } asked && !asked.Contains(english)) asked.Add(english);
        string text = own is null ? english
            : own.TryGetValue(english, out var exact) && !string.IsNullOrWhiteSpace(exact) ? exact
            : own.FirstOrDefault(p => p.Key.Trim().Equals(english, StringComparison.OrdinalIgnoreCase)).Value is { } near && !string.IsNullOrWhiteSpace(near) ? near : english;
        return with.Length == 0 ? text : Fill(text, with) ?? Fill(english, with) ?? english;
    }

    /// <summary>The gaps filled; null when the phrase asks for more than there is, or cannot be read.</summary>
    private static string? Fill(string text, object[] with)
    {
        try { return string.Format(CultureInfo.InvariantCulture, text, with); }
        catch (FormatException) { return null; }
    }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Gap();

    /// <summary>What is wrong with a composition's "phrases": a gap ({0}) that is lost, or one that is not in the English.</summary>
    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        foreach (var (english, own) in c.Phrases ?? new())
        {
            if (string.IsNullOrWhiteSpace(own)) continue;
            var wanted = Gap().Matches(english).Select(m => m.Value).ToHashSet();
            var given = Gap().Matches(own).Select(m => m.Value).ToHashSet();
            if (!wanted.SetEquals(given))
                yield return $"\"phrases\": \"{english}\" has {(wanted.Count == 0 ? "no gaps" : "the gaps " + string.Join(" and ", wanted))}, so \"{own}\" must have {(wanted.Count == 0 ? "none" : "the same")}.";
        }
    }
}
