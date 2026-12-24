using System.Globalization;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A chemistry scene: a formula, a reaction, a molecule, an atom, the periodic table, a set-up or amounts.</summary>
    public Chemistry? Chemistry { get; set; }
}

/// <summary>What a chemistry scene shows: one of its pictures, named by the setting that is given.</summary>
public sealed partial class Chemistry
{
    /// <summary>One formula, part by part: "CuSO4.5H2O", "[Cu(NH3)4]^2+".</summary>
    public string? Formula { get; set; }
    /// <summary>A reaction: "CH4 + O2 -> CO2 + H2O".</summary>
    public string? Equation { get; set; }

    /// <summary>Its name, shown under it.</summary>
    public string? Name { get; set; }
    /// <summary>With a formula: its molar mass is worked out, element by element.</summary>
    public bool Mass { get; set; }
    /// <summary>The masses of the elements are rounded to this many decimals first, as school data sheets do.</summary>
    public int? Places { get; set; }
    /// <summary>With a reaction: the numbers in front are put in one at a time, with the atoms counted on both sides.</summary>
    public bool Balance { get; set; }
    /// <summary>With a reaction: the atoms on both sides are counted at the end.</summary>
    public bool Count { get; set; }

    /// <summary>What happens one after another: each step comes with the next sentence, unless it has a moment of its own.</summary>
    public List<ChemistryStep> Steps { get; set; } = new();

    /// <summary>The formulae it shows, in the short notation.</summary>
    internal IEnumerable<string> Species()
    {
        var texts = new[] { Formula, Equation }.Concat(MoreSpecies()).Where(t => t is { Length: > 0 and <= 400 }).Select(t => t!);
        foreach (var text in texts)
        {
            IReadOnlyList<EquationTerm> terms;
            try { terms = ChemicalEquation.Is(text) ? ChemicalEquation.Parse(text).Terms.ToList() : ChemicalEquation.Sum(text); }
            catch (ChemistryException) { continue; }
            foreach (var t in terms) yield return t.Formula.State is { } s ? t.Formula.Short[..^(s.Length + 2)] : t.Formula.Short;
        }
    }
}

/// <summary>One step of a chemistry scene. Most pictures work their steps out themselves: a step then only says when it comes.</summary>
public sealed class ChemistryStep
{
    /// <summary>When it happens: seconds into the scene, or a word that is said.</summary>
    public Moment? At { get; set; }
    /// <summary>What is lit: atoms or a group of a molecule ("C2", "hydroxyl"), or a part of the periodic table ("group 17", "period 3", "noble gas", "Na K Rb").</summary>
    public string? Light { get; set; }
    /// <summary>In the periodic table: the element whose card is opened.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Open { get; set; }
    /// <summary>In a molecule: curly arrows, each from where electrons are to where they go ("O1 -> C1", "C1-Br1 -> Br1").</summary>
    public List<string> Arrows { get; set; } = new();
    /// <summary>Words shown with it.</summary>
    public string? Note { get; set; }
}

/// <summary>Chemistry scenes: formulae and reactions, molecules, atoms, the periodic table, set-ups and amounts.</summary>
public sealed class ChemistryFamily : SceneFamily<Chemistry>
{
    public override SceneKind Kind => SceneKind.Chemistry;
    public override string Summary => N("chemistry: formulae, equations balanced step by step, molecules and mechanisms, shells and orbitals, the periodic table, lab set-ups, amounts and energy");
    public override string Example => """{ "equation": "CH4 + O2 -> CO2 + H2O", "balance": true }""";
    public override string Guide => """
        chemistry { one of the pictures below, and steps [{ at, note }] }. Step N comes with sentence N + 1. Everything that can be worked out is
        worked out: write what it is about, not the numbers.
        Formulae are written short: H2O, Ca(OH)2, SO4^2-, Fe^3+, CuSO4.5H2O, [Cu(NH3)4]^2+, with a state after them (NaCl(aq)); e^- is an electron.
        The same works in maths and in words between dollar signs: \ce{SO4^2-}. The voice says formulae as chemists do ("H two O", "sulfate two
        minus"); "voice.pronounce" changes how one is said.
        formula: "CuSO4.5H2O", with name (words under it): each part is lit and counted. mass: true works out its molar mass (places: 1 rounds the
        masses first, as school data sheets do).
        equation: "CH4 + O2 -> CO2 + H2O"; <=> goes both ways, "->[heat][Fe]" writes what it needs over and under the arrow, " ^" after a gas given off,
        " v" after a solid that forms. balance: true puts the numbers in front one at a time, with the atoms counted on both sides; count: true counts
        them once at the end. An equation that does not balance is told, with the one that does.
        """ + "\n" + string.Join("\n", Views.Select(v => ChemText.Folded(v.Guide)).Where(g => g.Length > 0));

    internal static IReadOnlyList<ChemistryView> Views { get; } = new ChemistryView[]
    {
        new FormulaView(), new EquationView(), new StructureView(), new AtomView(), new BondView(), new OrbitalsView(), new TableView(), new AmountsView(), new EnergyView(), new LabView(),
    };

    protected override Chemistry? In(Scene s) => s.Chemistry;

    private static ChemistryView? Of(Chemistry c) => Views.FirstOrDefault(v => v.In(c));

    protected override IEnumerable<string?> Words(Chemistry c) => c.Steps.Select(s => s.Note).Append(c.Name).Concat(Of(c)?.Words(c) ?? Array.Empty<string?>());

    /// <summary>Settings that only some pictures read.</summary>
    private static IEnumerable<(string Name, bool Given)> Settings(Chemistry c) => new[]
    {
        ("name", c.Name is not null), ("mass", c.Mass), ("places", c.Places is not null), ("balance", c.Balance), ("count", c.Count),
    }.Concat(c.MoreSettings());

    protected override IEnumerable<string> Problems(Chemistry c, Scene s)
    {
        var given = Views.Where(v => v.In(c)).ToList();
        if (given.Count == 0)
        {
            yield return $"\"chemistry\": say what it shows with one of {string.Join(", ", Views.Select(v => "\"" + v.Name + "\""))}: {Example}.";
            yield break;
        }
        if (given.Count > 1)
        {
            yield return $"\"chemistry\": it shows one picture at a time: keep one of {string.Join(" and ", given.Select(v => "\"" + v.Name + "\""))}, and make a scene for each of the others.";
            yield break;
        }
        var view = given[0];
        foreach (var (name, _) in Settings(c).Where(x => x.Given && !view.Takes.Split(' ').Contains(x.Name)))
            yield return $"\"chemistry\": \"{name}\" goes with {string.Join(" or ", Views.Where(v => v.Takes.Split(' ').Contains(name)).Select(v => "\"" + v.Name + "\""))}, not with \"{view.Name}\": take it out.";
        for (int k = 0; k < c.Steps.Count; k++)
        {
            var step = c.Steps[k];
            foreach (var (name, isGiven) in new[] { ("light", step.Light is not null), ("open", step.Open is not null), ("arrows", step.Arrows.Count > 0) })
                if (isGiven && !view.TakesInSteps.Split(' ').Contains(name)) yield return $"\"chemistry\": step {k + 1}: \"{name}\" is not for \"{view.Name}\": its steps are worked out; a step only says when it comes and may have a \"note\".";
        }
        if (c.Places is < 0 or > 4) yield return "\"chemistry\": \"places\" is how many decimals the masses are rounded to: 0 to 4.";
        if (c.Name is { Length: > 60 }) yield return "\"chemistry\": \"name\" is longer than 60 letters: shorten it.";
        foreach (var (step, k) in c.Steps.Select((x, k) => (x, k)))
            if (step.Note is { Length: > 90 }) yield return $"\"chemistry\": step {k + 1}: its note is longer than 90 letters: say the rest in the narration.";
        foreach (var problem in view.Problems(c)) yield return "\"chemistry\": " + problem;
    }

    /// <summary>
    /// The picture, when nothing is wrong with it. A scene is planned and described before its problems are told: one with a
    /// mistake in it is an empty sheet until then.
    /// </summary>
    private static ChemistryView? Whole(Chemistry c) => Of(c) is { } view && !view.Problems(c).Any() ? view : null;

    protected override ScenePlan Plan(Chemistry c, Scene s, PlanInput input) => Whole(c)?.Plan(c, input) ?? new FigurePlan(new FigureSheet());

    protected override string? Describe(Chemistry c, Scene s) => Whole(c)?.Describe(c);
}

/// <summary>One picture of chemistry scenes.</summary>
internal abstract class ChemistryView
{
    /// <summary>The setting that asks for it.</summary>
    public abstract string Name { get; }
    /// <summary>The other settings it reads, with a space between them.</summary>
    public virtual string Takes => "";
    /// <summary>What it reads of each step beside "at" and "note".</summary>
    public virtual string TakesInSteps => "";
    /// <summary>How to write one, for the kind's page of the guide.</summary>
    public virtual string Guide => "";

    public abstract bool In(Chemistry c);
    public abstract IEnumerable<string> Problems(Chemistry c);
    public abstract ScenePlan Plan(Chemistry c, PlanInput input);
    public abstract string? Describe(Chemistry c);
    public virtual IEnumerable<string?> Words(Chemistry c) => Array.Empty<string?>();

    /// <summary>When each of <paramref name="n"/> steps comes; the moments of the author's steps count where they are given.</summary>
    protected static double[] Times(Chemistry c, PlanInput input, int n, double takes = 0.9) =>
        input.Steps(Enumerable.Range(0, n).Select(k => c.Steps.ElementAtOrDefault(k)?.At).ToList(), Enumerable.Repeat(takes, n).ToList());

    protected static string? Note(Chemistry c, int k) => c.Steps.ElementAtOrDefault(k)?.Note is { Length: > 0 } note ? note : null;

    /// <summary>What to say when there are more steps than the picture has.</summary>
    protected static IEnumerable<string> TooMany(Chemistry c, int n)
    {
        if (c.Steps.Count > n) yield return $"it has {ChemText.Count(n, "step")} and \"steps\" has {c.Steps.Count}: take the last {(c.Steps.Count - n == 1 ? "one" : c.Steps.Count - n)} out.";
    }

    protected static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Words that may be a formula ("Fe", "H2SO4") with their small figures, others as they are.</summary>
    protected static string Marked(string text) => ChemicalFormula.Try(text) is { } f && (f.Charge != 0 || text.Any(char.IsAsciiDigit) || text.Skip(1).Any(char.IsUpper)) ? f.Marked + (f.State is null ? "" : $"~({f.State})~") : Plain(text);

    /// <summary>Words whose signs are not marks.</summary>
    protected static string Plain(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("*", "\\*", StringComparison.Ordinal).Replace("~", "\\~", StringComparison.Ordinal).Replace("^", "\\^", StringComparison.Ordinal).Replace("`", "\\`", StringComparison.Ordinal);

    protected static Figure Words(FigureSheet sheet, double x, double y, double w, string marked, double size, string ink = "ink", string align = "center", string font = "semibold", int lines = 1)
    {
        var f = sheet.Label(x, y, w, marked, size, ink, align, font, lines);
        f.Marks = true;
        return f;
    }

    protected static string Charge(int charge) => charge == 0 ? "" : (Math.Abs(charge) == 1 ? "" : Math.Abs(charge).ToString(CultureInfo.InvariantCulture)) + (charge > 0 ? "+" : "−");

    protected static string List(IReadOnlyList<string> words) => words.Count switch { 0 => "", 1 => words[0], _ => string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1] };
}
