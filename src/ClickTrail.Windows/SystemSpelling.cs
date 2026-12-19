using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The spelling checker built into the system, with its own word lists for each language installed: no word list is
/// shipped with the app and nothing leaves the computer. Null when the system has none for the language.
/// </summary>
internal static class SystemSpelling
{
    private static readonly Guid FactoryClass = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");

    /// <summary>A checker for <paramref name="language"/> (or another variety of it, then US English); null when there is none.</summary>
    public static Func<string, IReadOnlyList<Misspelling>>? For(string? language)
    {
        try
        {
            if (Type.GetTypeFromCLSID(FactoryClass, throwOnError: false) is not { } type || Activator.CreateInstance(type) is not ISpellCheckerFactory factory)
                return null;
            string wanted = string.IsNullOrWhiteSpace(language) ? "en-US" : language.Trim();
            string family = wanted.Split('-')[0];
            foreach (var tag in new[] { wanted, family + "-US", family + "-GB", "en-US" }.Distinct(StringComparer.OrdinalIgnoreCase))
                if (factory.IsSupported(tag))
                {
                    var checker = factory.CreateSpellChecker(tag);
                    return text => Check(checker, text);
                }
            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or TypeLoadException or ArgumentException)
        {
            return null;
        }
    }

    private static IReadOnlyList<Misspelling> Check(ISpellChecker checker, string text)
    {
        var found = new List<Misspelling>();
        if (string.IsNullOrWhiteSpace(text)) return found;
        try
        {
            var errors = checker.Check(text);
            while (errors.Next(out var error) == 0 && error is not null)
            {
                int start = (int)error.StartIndex(), length = (int)error.Length();
                if (start < 0 || length <= 0 || start + length > text.Length) continue;
                string? better = null;
                bool repeated = false;
                switch (error.CorrectiveAction())
                {
                    case 2: better = error.Replacement(); break;   // replace: a common slip with one right form
                    case 3: repeated = true; break;                // delete: a word said twice
                    case 1:
                        var suggestions = checker.Suggest(text.Substring(start, length));
                        var one = new string[1];
                        if (suggestions.Next(1, one, IntPtr.Zero) == 0) better = one[0];
                        break;
                }
                found.Add(new Misspelling(start, length, better, repeated));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException) { }
        return found;
    }

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        [return: MarshalAs(UnmanagedType.Interface)] object SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)] string LanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig] int Next(out ISpellingError? value);
    }

    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellingError
    {
        uint StartIndex();
        uint Length();
        int CorrectiveAction();
        [return: MarshalAs(UnmanagedType.LPWStr)] string Replacement();
    }
}
