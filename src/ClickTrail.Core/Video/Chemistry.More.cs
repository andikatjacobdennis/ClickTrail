namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    private IEnumerable<string?> MoreSpecies() => new[] { Atom, Bond, Orbitals, Amounts?.Equation, Energy?.Reactants, Energy?.Products, Energy?.With }.Concat(AmountsView.Species(Amounts)).Concat(StructureView.Species(this)).Concat(LabView.Species(this));
    internal IEnumerable<(string Name, bool Given)> MoreSettings() => new[] { ("style", Style is not null), ("groups", Groups.Count > 0), ("contents", Contents is { Count: > 0 }) };
}
