using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Automata: how moves are read, what a machine does with an input (against cases worked out by hand), and how it is shown.</summary>
public class AutomatonSceneTests
{
    private const string Even = """{ "moves": ["even -1-> odd", "odd -1-> even", "even -0-> even", "odd -0-> odd"], "accept": ["even"], "input": "1101" }""";
    private const string EndsInAb = """{ "moves": ["q0 -a, b-> q0", "q0 -a-> q1", "q1 -b-> q2"], "accept": ["q2"], "input": ["aab", "aba"] }""";
    private const string Number = """{ "moves": ["start -0-9-> whole", "start - +, - -> sign", "sign -0-9-> whole", "whole -0-9-> whole", "whole -.-> point", "point -0-9-> part", "part -0-9-> part"], "accept": ["whole", "part"], "input": ["-3.14", "7.", "2x"] }""";

    private static string Text(string automaton, string more = "") => $$"""{ "kind": "automaton", {{more}} "automaton": {{automaton}} }""";
    private static AutomatonWork Work(string automaton) { var w = new AutomatonWork(FamilyCheck.Read(Text(automaton)).Scenes[0].Automaton!); Assert.Empty(w.Problems); return w; }

    private static string Way(AutomatonWork work, string input)
    {
        var run = work.Run(work.Words ? input.Split(' ', StringSplitOptions.RemoveEmptyEntries) : input.Select(c => c.ToString()).ToList());
        return string.Join(" ", run.Steps.Select(s => s.After.Count == 0 ? "-" : string.Join("+", s.After.Select(k => work.States[k])))) + (run.Accepted ? " yes" : " no");
    }

    // ------------------------------------------------------------------ what it does

    [Theory]
    [InlineData("1101", "odd even even odd no")]
    [InlineData("11", "odd even yes")]
    [InlineData("", " yes")]
    [InlineData("0", "even yes")]
    [InlineData("12", "odd - no")]
    public void A_machine_goes_the_way_its_moves_say(string input, string way) => Assert.Equal(way, Way(Work(Even), input));

    [Theory]
    [InlineData("aab", "q0+q1 q0+q1 q0+q2 yes")]
    [InlineData("aba", "q0+q1 q0+q2 q0+q1 no")]
    [InlineData("b", "q0 no")]
    public void With_a_choice_it_is_in_several_states_at_once(string input, string way)
    {
        var work = Work(EndsInAb);
        Assert.False(work.Single);
        Assert.Equal(way, Way(work, input));
    }

    [Theory]
    [InlineData("-3.14", "sign whole point part part yes")]
    [InlineData("7", "whole yes")]
    [InlineData("7.", "whole point no")]
    [InlineData("2x", "whole - no")]
    [InlineData("--1", "sign - no")]
    public void Ranges_and_signs_are_symbols(string input, string way)
    {
        var work = Work(Number);
        Assert.True(work.Single);
        Assert.Equal(way, Way(work, input));
    }

    [Fact]
    public void Free_moves_are_taken_without_reading()
    {
        // a*b*: from the first part to the second at any time.
        var work = Work("""{ "moves": ["p -a-> p", "p -> q", "q -b-> q"], "accept": ["q"], "input": "aabb" }""");
        Assert.False(work.Single);
        Assert.Equal(new[] { 0, 1 }, work.Run(Array.Empty<string>()).First);
        Assert.Equal("p+q p+q q q yes", Way(work, "aabb"));
        Assert.Equal("p+q q - no", Way(work, "aba"));
    }

    [Fact]
    public void Any_other_symbol_is_taken_only_when_no_way_names_it()
    {
        // A text in quotes: whatever stands between them, up to the next quote.
        var work = Work("""{ "moves": ["out -'-> in", "in -*-> in", "in -'-> done"], "accept": ["done"], "input": "'a b'" }""");
        Assert.True(work.Single);
        Assert.Equal("in in in done yes", Way(work, "'ab'"));
        Assert.Equal("in in done - no", Way(work, "'a'b"));
    }

    [Fact]
    public void Symbols_can_be_words()
    {
        var work = Work("""{ "moves": ["locked -coin-> open", "open -push-> locked", "locked -push-> locked", "open -coin-> open"], "accept": ["locked"], "input": "push coin push" }""");
        Assert.True(work.Words);
        Assert.Equal(new[] { "push", "coin", "push" }, work.Inputs[0]);
        Assert.Equal("locked open locked yes", Way(work, "push coin push"));
    }

    [Theory]
    [InlineData("even -1-> odd", "even", "odd", "1")]
    [InlineData("even - 0, 1 -> odd", "even", "odd", "0 1")]
    [InlineData("even --> odd", "even", "odd", "")]
    [InlineData("even -> odd", "even", "odd", "")]
    [InlineData("even → odd on 1, 0", "even", "odd", "1 0")]
    [InlineData("even -> odd: coin", "even", "odd", "coin")]
    [InlineData("even -ε-> odd", "even", "odd", "")]
    [InlineData("no coin -coin-> one coin", "no coin", "one coin", "coin")]
    [InlineData("a ---> b", "a", "b", "")]
    [InlineData("a - - -> b", "a", "b", "-")]
    public void Moves_can_be_written_in_several_ways(string line, string from, string to, string on)
    {
        var work = Work($$"""{ "moves": ["{{line}}"], "accept": ["{{to}}"], "input": "1" }""");
        var move = Assert.Single(work.Moves);
        Assert.Equal((from, to, on), (work.States[move.From], work.States[move.To], string.Join(" ", move.On)));
    }

    // ------------------------------------------------------------------ what is told

    [Theory]
    [InlineData("""{ "moves": [] }""", "say how it goes from state to state")]
    [InlineData("""{ "moves": ["even 1 odd"], "accept": ["even"], "input": "1" }""", "move 1, \"even 1 odd\", cannot be read")]
    [InlineData("""{ "moves": ["even -1-> od"], "states": ["even", "odd"], "accept": ["even"], "input": "1" }""", "move 1: there is no state \"od\" (did you mean \"odd\"?)")]
    [InlineData("""{ "moves": ["even -1-> odd"], "accept": ["evn"], "input": "1" }""", "\"accept\": there is no state \"evn\" (did you mean \"even\"?)")]
    [InlineData("""{ "moves": ["even -1-> odd"], "accept": ["even"] }""", "give it something to read")]
    [InlineData("""{ "moves": ["even -1-> odd"], "input": "1" }""", "say in which states an input is accepted")]
    [InlineData("""{ "moves": ["even -1-> odd"], "accept": ["even"], "input": "1", "steps": [ { "run": "fast" } ] }""", "step 1: \"run\" is \"next\"")]
    [InlineData("""{ "moves": ["even -1-> odd"], "accept": ["even"], "input": "1", "steps": [ { } ] }""", "step 1 does nothing")]
    [InlineData("""{ "moves": ["even -1-> odd"], "accept": ["even"], "input": "111111111111111111111" }""", "too long to be followed")]
    [InlineData("""{ "moves": ["even -1-> a state with a long name"], "accept": ["even"], "input": "1" }""", "too long for a state")]
    public void Problems_are_told(string automaton, string says) => FamilyCheck.Wrong(Text(automaton), says);

    [Fact]
    public void A_state_that_cannot_be_reached_is_a_hint()
    {
        var plan = FamilyCheck.Plan(Text("""{ "moves": ["even -1-> odd", "odd -1-> even", "evn -0-> even"], "accept": ["even"], "input": "11" }"""));
        Assert.Contains("evn can never be reached from the start \"even\"", Assert.Single(plan.Notes));
    }

    [Fact]
    public void What_happens_is_described()
    {
        var says = SceneFamilies.Of(SceneKind.Automaton)!.Describe(FamilyCheck.Read(Text(Even)).Scenes[0]);
        Assert.Equal("A machine with the states even and odd. It starts in even and accepts an input that ends in even. It reads 1101 and goes to odd, then even, then even, then odd: refused, because odd is not an accepting state.", says);
        says = SceneFamilies.Of(SceneKind.Automaton)!.Describe(FamilyCheck.Read(Text(EndsInAb)).Scenes[0]);
        Assert.Contains("It reads aba and goes to q0 and q1, then q0 and q2, then q0 and q1: refused, because neither q0 nor q1 is an accepting state.", says);
    }

    // ------------------------------------------------------------------ where the states stand

    [Fact]
    public void States_stand_apart_with_the_start_first_and_no_way_over_another_state()
    {
        foreach (var (text, columns, rows) in new[] { (Even, 4, 1), (EndsInAb, 4, 1), (Number, 5, 3), (Number, 4, 3) })
        {
            var work = Work(text);
            var places = work.Places(columns, rows);
            Assert.Equal(places.Length, places.Distinct().Count());
            Assert.All(places, p => Assert.True(p.Column >= places[work.Start].Column && p.Column < columns && p.Row >= 0));
            foreach (var m in work.Moves.Where(m => m.From != m.To))
                for (int k = 0; k < places.Length; k++)
                    if (k != m.From && k != m.To) Assert.False(AutomatonWork.Over(places[k], places[m.From], places[m.To]), $"{work.States[m.From]} to {work.States[m.To]} runs over {work.States[k]}");
            Assert.Equal(places, Work(text).Places(columns, rows));   // the same every time
        }
    }

    // ------------------------------------------------------------------ how it is shown

    [Fact]
    public void The_state_it_is_in_and_the_way_it_takes_are_lit()
    {
        var plan = FamilyCheck.Plan(Text(Even));
        var (even, odd, way) = (plan.Find("state even")!, plan.Find("state odd")!, plan.Find("way even odd")!);
        double t = plan.Steps[0];
        Assert.Equal(("accent", "line"), (even.At(t - 0.05).Edge.To, odd.At(t - 0.05).Edge.To));
        Assert.Equal("accent", way.At(t + 0.6).Edge.To);
        Assert.Contains(plan.Sheet.Figures, f => f.Name == "token" && f.At(t + 0.6).Seen);
        Assert.Equal(("line", "accent"), (even.At(t + 1.3).Edge.To, odd.At(t + 1.3).Edge.To));
        Assert.Equal("soft", way.At(t + 1.6).Edge.To);
        Assert.Equal("\"1\": from even to odd", FamilyCheck.Says(plan, "now", t + 0.6));
        // It ends in odd: refused, in words and with a sign.
        Assert.Equal("Refused: odd is not an accepting state", plan.Sheet.Figures.Single(f => f.Name == "verdict").Text);
        Assert.Equal("bad", odd.At(plan.End).Edge.To);
        // The marker stands under the last symbol.
        Assert.Equal(plan.Find("input 1 symbol 4")!.X, plan.Find("marker")!.At(plan.End).X, 3);
        // Accepting states have two rings.
        Assert.NotNull(plan.Find("ring even"));
        Assert.Null(plan.Find("ring odd"));
    }

    [Fact]
    public void Further_inputs_are_read_in_one_go_and_listed()
    {
        var plan = FamilyCheck.Plan(Text(EndsInAb));
        Assert.Equal(4, plan.Steps.Count);   // three symbols of the first, then the second input
        Assert.Equal("Accepted: q2 is an accepting state", plan.Sheet.Figures.First(f => f.Name == "verdict").Text);
        Assert.True(plan.Find("sign 1")!.At(plan.Steps[3]).Seen);
        Assert.False(plan.Find("sign 2")!.At(plan.Steps[3]).Seen);
        Assert.True(plan.Find("sign 2")!.At(plan.End).Seen);
        Assert.False(plan.Find("input 1 symbol 1")!.At(plan.End).Seen);
        Assert.True(plan.Find("input 2 symbol 1")!.At(plan.End).Seen);
    }

    [Fact]
    public void Steps_read_as_much_as_they_say()
    {
        var plan = FamilyCheck.Plan(Text("""{ "moves": ["p -a-> p", "p -b-> q"], "accept": ["q"], "input": "aaaab", "steps": [ { "run": "next" }, { "run": 2 }, { "note": "Two are left" }, { "run": "end" } ] }"""));
        double After(int symbol) => Enumerable.Range(0, 4000).Select(k => k * 0.01).First(t => plan.Find($"input 1 symbol {symbol}")!.At(t).Edge.To == "accent");
        Assert.InRange(After(1), plan.Steps[0], plan.Steps[1]);
        Assert.InRange(After(2), plan.Steps[1], plan.Steps[2]);
        Assert.InRange(After(3), plan.Steps[1], plan.Steps[2]);
        Assert.InRange(After(4), plan.Steps[3], plan.End);
        Assert.Equal("Two are left", FamilyCheck.Says(plan, "note", plan.Steps[2] + 0.5));
    }

    [Fact]
    public async Task Every_view_is_calm_and_readable()
    {
        await FamilyCheck.AllAsync(new[]
        {
            Text(Even), Text(EndsInAb), Text(Number),
            Text("""{ "moves": ["locked -coin-> open", "open -push-> locked", "locked -push-> locked", "open -coin-> open"], "accept": ["locked"], "input": "push coin push", "steps": [ { "run": "next", "note": "Pushing a locked gate does nothing" }, { "run": "end" } ] }"""),
            Text("""{ "moves": ["idle -r-> ready", "ready -s-> run", "run -w-> wait", "wait -r-> ready", "run -p-> ready", "run -x-> done", "wait -x-> done", "idle -x-> done"], "accept": ["done"], "input": "rswrsx" }"""),
        }, uprightToo: true);
    }

    [Fact]
    public async Task By_hand_every_view_is_calm_and_readable()
    {
        await FamilyCheck.AllAsync(new[] { Text(Even, "\"write\": \"chalk\", \"board\": \"chalkboard\","), Text(EndsInAb, "\"write\": \"pen\", \"board\": \"whiteboard\",") }, uprightToo: true);
    }
}
