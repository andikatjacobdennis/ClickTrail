using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A machine of states that reads an input one symbol at a time and accepts or refuses it.</summary>
    public Automaton? Automaton { get; set; }
}

public sealed class Automaton
{
    /// <summary>"even -1-> odd": from even to odd when 1 is read. Several symbols: "q0 -a, b-> q1"; "0-9" is any digit, "*" any other symbol, and "q0 -> q1" is taken without reading anything.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> Moves { get; set; } = new();
    /// <summary>The states, when they are to be checked or put in an order; without it they are taken from the moves.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> States { get; set; } = new();
    /// <summary>The state it starts in; without it the first one.</summary>
    public string? Start { get; set; }
    /// <summary>The states in which an input is accepted when it ends there.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> Accept { get; set; } = new();
    /// <summary>What it reads: "1101", words with spaces between them ("coin push"), or a list of several inputs.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Input { get; set; }
    /// <summary>What happens, in order. Without it, everything is worked through to the end.</summary>
    public List<AutomatonStep> Steps { get; set; } = new();
}

/// <summary>One thing that happens.</summary>
public sealed class AutomatonStep
{
    /// <summary>When it happens: seconds into the scene, or a word that is said.</summary>
    public Moment? At { get; set; }
    /// <summary>"next" (one symbol), a number of symbols, "end" (to the end of this input) or "all" (every input).</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    /// <summary>The words shown with this step.</summary>
    public string? Note { get; set; }
}

/// <summary>Automata: which state a machine is in while it reads.</summary>
public sealed partial class AutomatonFamily : SceneFamily<Automaton>
{
    public override SceneKind Kind => SceneKind.Automaton;
    public override string Summary => N("a machine of states that reads an input one symbol at a time: the state it is in and the way it takes are lit, and it accepts or refuses");
    public override string Example => """{ "moves": ["even -1-> odd", "odd -1-> even", "even -0-> even", "odd -0-> odd"], "accept": ["even"], "input": "1101" }""";
    public override string Guide => """
        automaton { moves ["even -1-> odd", "odd -1-> even", "even -0-> even", "odd -0-> odd"], start: "even", accept ["even"], input: "1101" } reads the input one symbol at a time.
        A move is "from -symbol-> to". Several symbols: "q0 -a, b-> q1"; "0-9" is any of them in between, "*" any symbol that has no way of its own; "q0 -> q1" is taken without reading anything.
        Which states it goes through, and whether the input is accepted, is worked out: it is accepted when it ends in a state of "accept" (drawn with two rings). A symbol without a way is refused at once.
        A machine with choices (two ways for one symbol) is in several states at a time, and all of them are lit. The states place themselves; "states" lists them only if you want their names checked.
        input: symbols of one letter are written together ("1101"), words with spaces ("coin push"). A list reads several inputs one after another, and the side shows which were accepted.
        steps [{ run: "next", note }, { run: "3" }, { run: "end" }, { run: "all" }]: one symbol, three symbols, the rest of this input, or every input. Without steps each symbol of the first input is a
        step (step N comes with sentence N + 1), and each further input is read in one go. With "write" and "board" it is drawn by hand.
        """;

    public override bool DrawnByHand => true;
    protected override Automaton? In(Scene s) => s.Automaton;
    protected override IEnumerable<string?> Words(Automaton a) => a.Steps.Select(s => s.Note);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().ToLowerInvariant();

    /// <summary>What a step reads: so many symbols of an input (a big number: all that are left), of this one or of every one.</summary>
    private static (int Symbols, bool Every)? Asked(string? run) => Clean(run) switch
    {
        null => (0, false),
        "next" => (1, false),
        "end" => (int.MaxValue, false),
        "all" => (int.MaxValue, true),
        { } text => int.TryParse(text.Replace("symbols", "").Replace("symbol", "").Trim(), out int n) && n > 0 ? (n, false) : null,
    };

    protected override IEnumerable<string> Problems(Automaton a, Scene s)
    {
        if (a.Moves.All(string.IsNullOrWhiteSpace)) { yield return "\"automaton\": say how it goes from state to state: \"moves\": [\"even -1-> odd\", \"odd -1-> even\"]."; yield break; }
        var work = new AutomatonWork(a);
        foreach (var problem in work.Problems) yield return "\"automaton\": " + problem;
        if (work.Problems.Count > 0) yield break;
        if (work.States.Count > 12) yield return $"\"automaton\": {work.States.Count} states are more than can be followed: show at most 12.";
        foreach (var name in work.States.Where(n => n.Length > 16)) yield return $"\"automaton\": \"{name}\" is too long for a state: use at most 16 letters.";
        if (work.Inputs.Count == 0) yield return "\"automaton\": give it something to read: \"input\": \"1101\".";
        if (work.Inputs.Count > 6) yield return $"\"automaton\": {work.Inputs.Count} inputs are too many for one scene: read at most 6.";
        foreach (var input in work.Inputs.Where(i => i.Count > (work.Words ? 9 : 20))) yield return $"\"automaton\": an input of {input.Count} symbols is too long to be followed: use at most {(work.Words ? 9 : 20)}.";
        if (a.Accept.All(string.IsNullOrWhiteSpace) && work.Inputs.Count > 0) yield return $"\"automaton\": say in which states an input is accepted: \"accept\": [\"{work.States[^1]}\"].";
        for (int k = 0; k < a.Steps.Count; k++)
        {
            if (Asked(a.Steps[k].Run) is null) yield return $"\"automaton\": step {k + 1}: \"run\" is \"next\", a number of symbols, \"end\" or \"all\", not \"{a.Steps[k].Run}\".";
            else if (Clean(a.Steps[k].Run) is null && string.IsNullOrWhiteSpace(a.Steps[k].Note)) yield return $"\"automaton\": step {k + 1} does nothing: give it \"run\" or a \"note\".";
        }
    }

    protected override string? Describe(Automaton a, Scene s)
    {
        var work = new AutomatonWork(a);
        if (work.Problems.Count > 0 || work.Inputs.Count == 0) return null;
        var good = work.Accept.OrderBy(k => k).Select(k => work.States[k]).ToList();
        string says = $"A machine with the states {LanesFamily.Listed(work.States)}. It starts in {work.States[work.Start]} and accepts an input that ends in {(good.Count == 0 ? "none of them" : string.Join(" or ", good))}.";
        foreach (var run in work.Inputs.Select(work.Run))
        {
            string read = Written(work, run.Input);
            var way = run.Steps.Where(x => x.After.Count > 0).Select(x => x.After.Count > 1 ? work.Named(x.After).Replace(" or ", " and ") : work.Named(x.After)).ToList();
            says += $" It reads {(read.Length == 0 ? "nothing" : read)}{(way.Count > 0 ? $" and goes to {string.Join(", then ", way)}" : "")}: {(run.Accepted ? "accepted" : "refused")}, because {run.Why}.";
        }
        return says;
    }

    private static string Written(AutomatonWork work, IReadOnlyList<string> input) => string.Join(work.Words ? " " : "", input);
}
