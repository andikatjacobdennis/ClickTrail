using System.Globalization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Editing;

/// <summary>Step numbers as people write them: "3", "2-5" or "1, 4-6".</summary>
public static class StepNumbers
{
    /// <summary>
    /// Reads the numbers of a guide with <paramref name="count"/> steps, in order and each once. False with what is wrong
    /// when it cannot be read or a number is not a step.
    /// </summary>
    public static bool TryParse(string? text, int count, out IReadOnlyList<int> numbers, out string problem)
    {
        numbers = Array.Empty<int>();
        problem = "";
        var found = new SortedSet<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // A dash of any length: people paste them.
            var ends = part.Split(new[] { '-', '–', '—' }, StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !Number(ends[0], out int from) || !Number(ends[^1], out int to))
            {
                problem = T($"\"{part}\" is not a step number. Write numbers such as 3, 2-5 or 1, 4-6.");
                return false;
            }
            if (from > to) (from, to) = (to, from);
            if (from < 1 || to > count)
            {
                problem = count == 1 ? T("The guide has only step 1.") : T($"The guide has the steps 1 to {count}.");
                return false;
            }
            for (int n = from; n <= to; n++) found.Add(n);
        }
        if (found.Count == 0)
        {
            problem = T("Write which steps, such as 3, 2-5 or 1, 4-6.");
            return false;
        }
        numbers = found.ToList();
        return true;
    }

    private static bool Number(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
}
