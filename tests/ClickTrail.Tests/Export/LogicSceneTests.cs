using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Logic scenes: expressions are read with words and signs, their truth tables come out as in the books, two are compared, the gates stand and work as they should; what is wrong is said; and every view is drawn.</summary>
public sealed class LogicSceneTests
{
    private static string Scene(string part) =>
        $$"""{ "kind": "logic", "title": "True or false", "narration": "Every input is either on or off. We write down every case, one row for each, and work it out from left to right. When all of them are there, we see when it comes to one.", "logic": {{part}} }""";

    private static LogicPart Read(string text)
    {
        var (part, _, wrong) = LogicText.Read(text);
        Assert.True(wrong is null, wrong);
        return part!;
    }

    private static string Table(string text, bool trueFirst = false)
    {
        var table = new LogicTable(Read(text), null, trueFirst);
        return string.Concat(Enumerable.Range(0, table.Rows).Select(r => table.Value(r, table.First) ? '1' : '0'));
    }

    // ------------------------------------------------------------------ the tables, worked out by hand

    [Theory]
    [InlineData("A and B", "0001")]
    [InlineData("A or B", "0111")]
    [InlineData("not A", "10")]
    [InlineData("A nand B", "1110")]
    [InlineData("A nor B", "1000")]
    [InlineData("A xor B", "0110")]
    [InlineData("A xnor B", "1001")]
    [InlineData("A implies B", "1101")]
    [InlineData("A iff B", "1001")]
    [InlineData("A and (B or not C)", "00001011")]     // A, and B or no C: 100, 110, 111
    [InlineData("A xor B xor C", "01101001")]          // an odd number of ones: the sum bit of a full adder
    [InlineData("A and B or C and (A xor B)", "00010111")]  // two or three ones: its carry
    [InlineData("(A or B) and not (A and B)", "0110")]
    [InlineData("A or not A", "11")]
    [InlineData("A and not A", "00")]
    [InlineData("A and B and C and D", "0000000000000001")]
    [InlineData("not not A", "01")]
    [InlineData("A and 1", "01")]
    [InlineData("A or true", "11")]
    [InlineData("rain and not umbrella", "0010")]
    public void Tables_come_out_as_in_the_books(string text, string values) => Assert.Equal(values, Table(text));

    [Theory]
    [InlineData("A and (B or not C)", "A ∧ (B ∨ ¬C)")]
    [InlineData("A and (B or not C)", "A && (B || !C)")]
    [InlineData("A and (B or not C)", "a & (b | ~c)")]
    [InlineData("A and (B or not C)", "A(B + C')")]
    [InlineData("A and (B or not C)", "A·(B + C′)")]
    [InlineData("A and (B or not C)", "A AND (B OR NOT C)")]
    [InlineData("A and B or C", "AB + C")]
    [InlineData("not (A and B) and C", "(AB)'C")]
    [InlineData("A xor B", "A ⊕ B")]
    [InlineData("A xor B", "A ^ B")]
    [InlineData("A implies B", "A -> B")]
    [InlineData("A implies B", "A ⇒ B")]
    [InlineData("A iff B", "A <-> B")]
    [InlineData("A nand B", "A ⊼ B")]
    public void Words_and_signs_say_the_same(string words, string signs) => Assert.Equal(Read(words).Key, Read(signs).Key);

    [Fact]
    public void What_holds_most_is_read_first()
    {
        Assert.Equal(Read("(A and B) or C").Key, Read("A and B or C").Key);
        Assert.Equal(Read("A or (B and C)").Key, Read("A or B and C").Key);
        Assert.Equal(Read("((not A) and B) or (C xor D)").Key, Read("not A and B or C xor D").Key);
        Assert.Equal(Read("(A or B) implies C").Key, Read("A or B implies C").Key);
        Assert.NotEqual(Read("not (A and B)").Key, Read("not A and B").Key);
        // A row of the same sign is one gate with three inputs, not two.
        Assert.Equal(3, Read("A and B and C").Args.Count);
        Assert.Equal(2, Read("(A and B) and C").Args.Count);
    }

    [Theory]
    [InlineData("A and (B or not C)", "words", "A and (B or not C)")]
    [InlineData("A and (B or not C)", "logic", "A ∧ (B ∨ ¬C)")]
    [InlineData("A and (B or not C)", "code", "A && (B || !C)")]
    [InlineData("A and (B or not C)", "algebra", "A · (B + C′)")]
    [InlineData("not (A and B)", "algebra", "(A · B)′")]
    [InlineData("not (A and B)", "logic", "¬(A ∧ B)")]
    [InlineData("A and B or C", "words", "A and B or C")]
    [InlineData("(A and B) or C", "words", "(A and B) or C")]
    [InlineData("not not A", "logic", "¬¬A")]
    [InlineData("(A or B)'", "words", "not (A or B)")]
    public void Parts_are_written_as_their_author_would(string text, string style, string written) => Assert.Equal(written, LogicText.Write(Read(text), style));

    [Fact]
    public void Every_part_comes_once_after_what_goes_into_it()
    {
        var table = new LogicTable(Read("(A and B) or (not (A and B) and C)"), null, false);
        Assert.Equal(new[] { "A", "B", "C" }, table.Names);
        Assert.Equal(new[] { "A and B", "not (A and B)", "not (A and B) and C", "(A and B) or (not (A and B) and C)" }, table.Parts.Select(p => LogicText.Write(p, "words")));
        // Letters stand in the order of the alphabet, names as they are written.
        Assert.Equal(new[] { "A", "B" }, new LogicTable(Read("B or A"), null, false).Names);
        Assert.Equal(new[] { "rain", "cold" }, new LogicTable(Read("rain or cold"), null, false).Names);
        // With T and F the first row has T everywhere.
        Assert.Equal("1000", Table("A and B", trueFirst: true));
    }

    [Theory]
    [InlineData("not (A and B)", "not A or not B", "")]                 // the two laws every book has
    [InlineData("not (A or B)", "not A and not B", "")]
    [InlineData("A and (B or C)", "A and B or A and C", "")]
    [InlineData("A implies B", "not A or B", "")]
    [InlineData("A implies B", "not B implies not A", "")]
    [InlineData("A implies B", "B implies A", "2,3")]
    [InlineData("A or (B and C)", "(A or B) and C", "5,7")]             // 100 and 110: A alone is enough only on the left
    [InlineData("A xor B", "A or B", "4")]
    [InlineData("A and B", "A nand B", "1,2,3,4")]
    public void Two_are_compared_row_by_row(string first, string second, string rows)
    {
        var table = new LogicTable(Read(first), Read(second), false);
        Assert.Equal(rows, string.Join(",", table.Differ));
    }

    // ------------------------------------------------------------------ what is wrong is said

    [Theory]
    [InlineData("""{ }""", "\"expression\" is empty")]
    [InlineData("""{ "expression": "A and" }""", "something is missing after \"and\"")]
    [InlineData("""{ "expression": "and B" }""", "something is missing before \"and\"")]
    [InlineData("""{ "expression": "A or or B" }""", "something is missing between \"or\" and \"or\"")]
    [InlineData("""{ "expression": "A B" }""", "a sign is missing before \"B\"")]
    [InlineData("""{ "expression": "(A or B" }""", "a \"(\" is not closed")]
    [InlineData("""{ "expression": "A or B)" }""", "a \")\" without its \"(\"")]
    [InlineData("""{ "expression": "A or ()" }""", "nothing in one of its brackets")]
    [InlineData("""{ "expression": "A or 7" }""", "\"7\" is not a name")]
    [InlineData("""{ "expression": "A ? B" }""", "\"?\" is not a sign that is known")]
    [InlineData("""{ "expression": "A nand B nand C" }""", "can be read in two ways")]
    [InlineData("""{ "expression": "A and B nand C" }""", "\"and\" and then \"nand\"")]
    [InlineData("""{ "expression": "1 or 0" }""", "there is no input")]
    [InlineData("""{ "expression": "A and B and C and D and E" }""", "32 rows")]
    [InlineData("""{ "expression": "A", "with": "B or" }""", "\"with\" \"B or\" cannot be read")]
    [InlineData("""{ "expression": "A or B", "show": "picture" }""", "\"show\" is")]
    [InlineData("""{ "expression": "A or B", "values": "words", "signs": "greek" }""", "\"values\" is", "\"signs\" is")]
    [InlineData("""{ "expression": "not A and not B or not C and not D or A and D or B and C" }""", "more columns than can be read")]
    [InlineData("""{ "expression": "A and B or C and D or A and C or B and D or A and D", "parts": false }""", "more than 8 wires")]
    [InlineData("""{ "expression": "A or B", "steps": [ { "run": "row 5" }, { "run": "row 0" }, { "run": "soon" }, {} ] }""", "there are only 4 rows", "the rows are 1 to 4", "\"soon\" is not known", "step 4 says nothing")]
    [InlineData("""{ "expression": "A or B", "steps": [ { "run": "end" }, { "run": "next" } ] }""", "there are only 4 rows")]
    [InlineData("""{ "expression": "A or not B", "steps": [ { "light": "not A" }, { "run": "next", "light": "not B" } ] }""", "is not a part of the expression: write one of \"not B\", \"A or not B\"", "step 2 does one thing")]
    public void What_is_wrong_is_said(string part, params string[] says)
    {
        foreach (var one in says) FamilyCheck.Wrong(Scene(part), one);
    }

    // ------------------------------------------------------------------ the gates

    [Fact]
    public void Gates_stand_right_of_what_goes_into_them_and_no_wire_crosses_a_gate()
    {
        foreach (var text in new[] { "A and (B or not C)", "(A and not B) or (not A and B)", "not (A or B) and (C xor D)", "A and B and C and D", "(A nand B) nor (C xnor not D)" })
        {
            var part = Read(text);
            var circuit = new LogicCircuit(part, new LogicTable(part, null, false).Names);
            var gates = circuit.Spots.Where(s => !s.Part.Leaf).ToList();
            Assert.Equal(part.Inside().Count(p => !p.Leaf), gates.Count);
            foreach (var gate in gates)
            {
                foreach (var from in gate.From) Assert.True(from.Part.Leaf || from.Out + 60 < gate.X - gate.W / 2, $"{text}: the gates stand too close");
                foreach (var other in gates.Where(g => g != gate))
                    Assert.True(Math.Abs(gate.X - other.X) >= (gate.W + other.W) / 2 || Math.Abs(gate.Y - other.Y) >= (gate.H + other.H) / 2, $"{text}: two gates lie on each other");
                for (int k = 0; k < gate.From.Count; k++)
                {
                    var way = circuit.Wire(gate, k);
                    for (int i = 1; i < way.Count; i++)
                        foreach (var other in gates.Where(g => g != gate && g != gate.From[k]))
                        {
                            double left = Math.Min(way[i - 1].X, way[i].X), right = Math.Max(way[i - 1].X, way[i].X), top = Math.Min(way[i - 1].Y, way[i].Y), bottom = Math.Max(way[i - 1].Y, way[i].Y);
                            Assert.False(right > other.X - other.W / 2 && left < other.X + other.W / 2 && bottom > other.Y - other.H / 2 && top < other.Y + other.H / 2, $"{text}: a wire goes through a gate");
                        }
                }
            }
        }
    }

    [Fact]
    public void A_wire_is_lit_while_it_carries_a_one_and_each_gate_says_its_value()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "expression": "A and (B or not C)", "steps": [ { "run": "row 1" }, { "run": "row 5" }, { "run": "row 8" } ] }"""));
        // The first row: 0 0 0. "not C" is 1, the brackets are 1, all of it 0.
        double first = plan.Steps[1] - 0.05, second = plan.Steps[2] - 0.05;
        Assert.Equal("1", FamilyCheck.Says(plan, "out not C", first));
        Assert.Equal("1", FamilyCheck.Says(plan, "out B or not C", first));
        Assert.Equal("0", FamilyCheck.Says(plan, "out A and (B or not C)", first));
        Assert.Equal("0", FamilyCheck.Says(plan, "lamp", first));
        Assert.Equal("0", FamilyCheck.Says(plan, "value A", first));
        // The fifth: 1 0 0. Now all of it is 1, and the last wire is lit.
        Assert.Equal("1", FamilyCheck.Says(plan, "lamp", second));
        Assert.Equal("1", FamilyCheck.Says(plan, "value A", second));
        Assert.True(plan.Find("wire out")!.At(second).Drawn > 0.99);
        Assert.True(plan.Find("wire out")!.At(first).Drawn < 0.01);
        // The table: five rows are filled by then, the sixth is not.
        Assert.Contains("A and (B or not C) 5", FamilyCheck.Seen(plan, second));
        Assert.DoesNotContain("A and (B or not C) 6", FamilyCheck.Seen(plan, second));
        Assert.Contains("not C 1", FamilyCheck.Seen(plan, first));
        // A part is worked out before what needs it.
        double At(string name) => Enumerable.Range(0, 400).Select(i => i * 0.02).First(t => plan.Find(name)!.At(t).Opacity > 0.5);
        Assert.True(At("not C 1") < At("B or not C 1") && At("B or not C 1") < At("A and (B or not C) 1"));
    }

    [Fact]
    public void What_it_comes_to_is_said_at_the_end()
    {
        string Last(string part) => LogicFamily.Verdict(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Logic!).Text;
        Assert.Equal("1 in 3 of the 8 rows.", Last("""{ "expression": "A and (B or not C)" }"""));
        Assert.Equal("Always 1, whatever goes in.", Last("""{ "expression": "A or not A" }"""));
        Assert.Equal("Never T: always F, whatever goes in.", Last("""{ "expression": "A and not A", "values": "letters" }"""));
        Assert.Equal("They are equal: the same in every row.", Last("""{ "expression": "not (A and B)", "with": "not A or not B" }"""));
        Assert.Equal("Not equal: they differ in rows 5 and 7.", Last("""{ "expression": "A or (B and C)", "with": "(A or B) and C" }"""));
        Assert.Equal("Not equal: they differ in row 4.", Last("""{ "expression": "A xor B", "with": "A or B" }"""));
        var plan = FamilyCheck.Plan(Scene("""{ "expression": "A or (B and C)", "with": "(A or B) and C" }"""));
        Assert.Equal("≠", FamilyCheck.Says(plan, "same?", plan.End));
        Assert.Contains("differs in 5", FamilyCheck.Seen(plan, plan.End));
        Assert.Contains("differs 5", FamilyCheck.Seen(plan, plan.End));
        Assert.Contains("same 6", FamilyCheck.Seen(plan, plan.End));
        var family = SceneFamilies.Of(SceneKind.Logic)!;
        var scene = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene("""{ "expression": "A && !B" }""")}} ] }""").Scenes[0];
        Assert.Equal("The truth table of \"A and not B\", and the same as gates, for every value of A and B. It is true when A is true, B is false.", family.Describe(scene));
    }

    [Fact]
    public async Task Every_view_is_drawn_and_can_be_read() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "expression": "A and (B or not C)" }"""),
        Scene("""{ "expression": "A and (B or not C)", "steps": [ { "run": "row 3", "note": "Only C is off here." }, { "light": "not C", "note": "This part turns C round." }, { "run": "end" } ] }"""),
        Scene("""{ "expression": "(A and not B) or (not A and B)", "values": "letters", "signs": "logic" }"""),
        Scene("""{ "expression": "not (A and B)", "with": "not A or not B" }"""),
        Scene("""{ "expression": "A or (B and C)", "with": "(A or B) and C", "steps": [ { "run": "row 5" }, { "run": "end" } ] }"""),
        Scene("""{ "expression": "A xor B xor C", "show": "gates" }"""),
        Scene("""{ "expression": "(A or B) and (C or D)", "show": "table" }"""),
        Scene("""{ "expression": "A or B and C and D", "parts": false }"""),
        Scene("""{ "expression": "A implies B" }"""),
        Scene("""{ "expression": "not (A or B)", "with": "not A and not B", "show": "gates" }"""),
        Scene("""{ "expression": "rain and not umbrella", "values": "letters" }"""),
    }, uprightToo: true);
}
