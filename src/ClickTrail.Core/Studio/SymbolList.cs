using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>A sign to pick: as it looks, its name, and how it is written in a formula.</summary>
public sealed record PickedSymbol(string Group, string Text, string Name)
{
    /// <summary>Its other names, for a search: "to" is "rightarrow" too, and people call it "arrow right".</summary>
    public IReadOnlyList<string> Also { get; init; } = Array.Empty<string>();
    /// <summary>As it is written in a formula ("\alpha").</summary>
    public string Tex => "\\" + Name;
}

/// <summary>Every sign a formula can hold, in groups, for the symbol picker.</summary>
public static class SymbolList
{
    public static IReadOnlyList<PickedSymbol> All
    {
        get
        {
            if (_made is not { } made || made.Language != Language) _made = made = new(Language, Made().ToList());
            return made.All;
        }
    }

    private sealed record InLanguage(string Language, IReadOnlyList<PickedSymbol> All);
    private static InLanguage? _made;

    // What people call the signs that have no word for a name, in the same order as the names after them.
    internal const string Signs = "≠≤≥≈∞×÷±→←↑↓∈∅∂°∠∀∃¬∧∨∪∩⊂∝∥⊥⇒⇔∴∵…✓⋅√∑∏∫";
    internal static readonly string English = N("not equal, less or equal, greater or equal, about equal, infinity, times multiplied, divided, plus minus, arrow right, arrow left, arrow up, arrow down, in element of, empty set, partial derivative, degrees, angle, for all every, there is, not, and, or, union, intersection, subset part, proportional, parallel, right angle, if then follows, same as, therefore, because, dots, tick, dot times, root, sum, product, integral");

    /// <summary>The names of the signs in English and in the language of the windows.</summary>
    private static Dictionary<string, List<string>> Called()
    {
        var called = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var words in new[] { English, T(English) }.Distinct(StringComparer.Ordinal))
            if (words.Split(',', StringSplitOptions.TrimEntries) is var names && names.Length == Signs.Length)
                for (int i = 0; i < Signs.Length; i++) (called.TryGetValue(Signs[i].ToString(), out var all) ? all : called[Signs[i].ToString()] = new()).Add(names[i]);
        return called;
    }

    private static IEnumerable<PickedSymbol> Made()
    {
        var called = Called();
        IEnumerable<string> Said(string text) => called.TryGetValue(text, out var names) ? names : Enumerable.Empty<string>();
        foreach (var (name, text) in MathNotation.Greek) yield return new(char.IsLower(name[0]) ? T("Greek") : T("Greek capitals"), text, name);
        // A sign with two names is shown once; signs on every keyboard are not shown.
        foreach (var same in MathNotation.Symbols.Where(s => s.Value.Text is not { Length: 1 } text || text[0] >= 128).GroupBy(s => s.Value.Text, StringComparer.Ordinal))
            yield return new(Group(same.First().Key, same.Key, same.First().Value.Class), same.Key, same.First().Key) { Also = same.Skip(1).Select(s => s.Key).Concat(Said(same.Key)).ToList() };
        foreach (var (name, (text, _)) in MathNotation.BigOperators) yield return new(T("Sums and integrals"), text, name) { Also = Said(text).ToList() };
    }

    private static string Group(string name, string text, MathClass kind)
    {
        if ("←→↑↓↔⇐⇒⇔⟵⟶⟸⟹⟺↦".Contains(text, StringComparison.Ordinal)) return T("Arrows");
        if ("∈∉∋⊂⊆⊃⊇⊈⊊∪∩∖∅⊔⊓ℵ".Contains(text, StringComparison.Ordinal)) return T("Sets");
        if ("∧∨⊻¬∀∃∄⊤⊥⊢⊨∴∵".Contains(text, StringComparison.Ordinal)) return T("Logic");
        return kind switch { MathClass.Relation => T("Comparisons"), MathClass.Binary => T("Operators"), MathClass.Open or MathClass.Close => T("Brackets"), _ => T("Other signs") };
    }

    /// <summary>The signs whose name, group or look has every word asked for.</summary>
    public static IEnumerable<PickedSymbol> Find(string query)
    {
        var words = WordSearch.Words(query);
        return All.Where(s => words.All(w => WordSearch.Has(s.Name, w) || s.Also.Any(a => WordSearch.Has(a, w)) || WordSearch.Has(s.Group, w) || s.Text == w));
    }
}
