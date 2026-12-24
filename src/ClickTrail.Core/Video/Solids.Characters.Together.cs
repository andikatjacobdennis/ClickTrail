namespace ClickTrail.Core.Video;

/// <summary>Steps that begin with the one before them ("together"): such a group counts as one step, for the sentences too.</summary>
internal static class SolidTogether
{
    public static IReadOnlyList<double> Times(PlanInput input, IReadOnlyList<SolidStep> steps, IReadOnlyList<double> takes)
    {
        if (!steps.Any(s => s.Together)) return input.Steps(steps.Select(s => s.At).ToList(), takes);
        var leads = new List<int>();
        for (int k = 0; k < steps.Count; k++) if (k == 0 || !steps[k].Together) leads.Add(k);
        int End(int g) => g + 1 < leads.Count ? leads[g + 1] : steps.Count;
        // The next step waits for the longest of them.
        var longest = leads.Select((k, g) => takes.Skip(k).Take(End(g) - k).Max()).ToList();
        var at = input.Steps(leads.Select(k => steps[k].At).ToList(), longest);
        var made = new double[steps.Count];
        for (int g = 0; g < leads.Count; g++)
            for (int k = leads[g]; k < End(g); k++) made[k] = k == leads[g] ? at[g] : Math.Max(at[g], input.At(steps[k].At) ?? at[g]);
        return made;
    }
}
