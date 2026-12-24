using System.Text.RegularExpressions;
using ClickTrail.Core.Text;

namespace ClickTrail.Tests;

/// <summary>
/// A language that nobody speaks: every text of the windows stands between brackets and is a third longer, as German or French texts often are.
/// What shows no brackets in a picture was never given to be translated, and what is cut off is too narrow for other languages.
/// The variable CT_WORDS runs all window tests in it ("made-up"), or in a language that ClickTrail has ("de").
/// </summary>
internal static class MadeUpWords
{
    public const char Opens = '\u27E6', Closes = '\u27E7';

    public static string Chosen => Environment.GetEnvironmentVariable("CT_WORDS") ?? "";

    public static void UseChosen()
    {
        if (Chosen == "made-up") Use();
        else if (Chosen.Length > 0) AppWords.Try(Chosen);
    }

    public static void Use() => AppWords.Try(Of);

    public static string Of(string text)
    {
        // Spaces and line breaks at the ends, and three dots, stay where they are.
        var parts = Regex.Match(text, @"^(\s*)(.*?)(\.\.\.|:)?(\s*)$", RegexOptions.Singleline);
        string words = parts.Groups[2].Value;
        int letters = words.Count(char.IsLetter);
        return parts.Groups[1].Value + Opens + words + new string('~', letters / 3) + Closes + parts.Groups[3].Value + parts.Groups[4].Value;
    }
}
