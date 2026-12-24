using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Editor scenes: what every step leaves (lines, values, calls, output), worked out by hand; the reader that finds classes,
/// uses and handlers in code; what is compared with the code; and that every view is drawn and can be read.
/// </summary>
public sealed class EditorSceneTests
{
    private static string Edit(string part, string narration = "") =>
        "{ \"kind\": \"editor\", \"title\": \"Code\", " + (narration.Length > 0 ? $"\"narration\": \"{narration}\", " : "") + "\"editor\": " + part + " }";

    private static Editor Read(string part) => FamilyCheck.Read(Edit(part)).Scenes[0].Editor!;

    private static EditorWalk Walk(string part) => Editors.Walk(Read(part));

    /// <summary>A scene's plan while its narration is said in so many seconds.</summary>
    private static FigurePlan Spoken(string scene, double seconds) =>
        Assert.IsType<FigurePlan>(new CompositionTimeline(FamilyCheck.Read(scene), new Dictionary<int, double> { [0] = seconds }).Lesson(0)!.Family);

    private static IEnumerable<string> Text(EditorState s, int file = 0) => s.Files[file].Select(r => r.Text);
    private static string Watch(EditorState s) => string.Join("; ", s.Watch.Select(v => $"{v.Name}={v.Value}" + (v.Was is null ? "" : $" was {v.Was}")));
    private static string Stack(EditorState s) => string.Join(" > ", s.Stack.Select(f => $"{f.Method}:{(f.Row is { } r ? s.Place(r)!.Value.Number : 0)}"));
    private static string? Ran(EditorState s, int line, int file = 0) => s.Ran.GetValueOrDefault(s.Files[file][line - 1].Id);
    private static CodeReader Reader(string name, params string[] lines) => new(new[] { new CodeText(name, CodeReader.LanguageOf(name, null), lines) });
    private static string Uses(CodeReader r) => string.Join("; ", r.Uses.Select(u => $"{u.From} {(u.Style == EdgeStyle.Uses ? "uses" : u.Style == EdgeStyle.Inherits ? "is a" : "does")} {u.To} {u.Count}: {string.Join(",", u.Places.Select(p => p.Line))}"));

    private const string Basket = """
        "name": "Basket.cs", "debug": true, "code": "public decimal Total(List<Item> items)\n{\n    decimal total = 0;\n    foreach (var item in items)\n    {\n        total += item.Price;\n    }\n    Console.WriteLine($\"Total: {total}\");\n    return total;\n}",
        "steps": [ { "stop": 3 }, { "line": 3, "values": { "total": 0 } }, { "line": 6, "values": { "item": "Lamp, 120", "total": 120 } },
                   { "line": 6, "values": { "item": "Cable, 80", "total": 200 } }, { "line": 8, "print": "Total: 200" } ]
        """;

    private const string Checkout = """
        "files": [
          { "name": "Checkout.cs", "code": "public class Checkout\n{\n    public void Pay(Order order)\n    {\n        decimal total = order.Total();\n        Console.WriteLine($\"Paid {total}\");\n    }\n}" },
          { "name": "Order.cs", "code": "public class Order\n{\n    private readonly List<Line> lines = new();\n\n    public decimal Total()\n    {\n        decimal sum = lines.Sum(l => l.Price);\n        decimal less = Discount(sum);\n        return sum - less;\n    }\n\n    private decimal Discount(decimal sum)\n    {\n        return sum * 0.1m;\n    }\n}" } ]
        """;

    private const string Paying = """
        "steps": [ { "line": 5, "call": "Order.Total" }, { "line": 7, "values": { "sum": 200 } }, { "line": 8, "call": "Discount", "values": { "sum": 200 } },
                   { "line": 14, "return": 20, "values": { "less": 20 } }, { "line": 9, "return": true, "values": { "total": 180 } }, { "line": 6, "print": "Paid 180" } ]
        """;

    // ------------------------------------------------------------------ what the steps leave

    [Fact]
    public void A_debugger_leaves_the_arrow_the_values_and_the_output_of_each_line()
    {
        var walk = Walk($"{{ {Basket} }}");
        var s = walk.States;
        Assert.Equal(new int?[] { null, null, 3, 6, 6, 8 }, s.Select(x => x.ArrowLine));
        Assert.Equal(new[] { "", "", "total=0", "total=120 was 0; item=Lamp, 120", "total=200 was 120; item=Cable, 80 was Lamp, 120", "total=200; item=Cable, 80" }, s.Select(Watch));
        Assert.Equal(3, s[1].Place(Assert.Single(s[1].Stops))!.Value.Number);
        Assert.Equal(("total = 0", "item = Cable, 80, total = 200", null), (Ran(s[5], 3), Ran(s[5], 6), Ran(s[5], 8)));
        Assert.Equal("item = Lamp, 120, total = 120", Ran(s[3], 6));
        Assert.Equal("Total: 200", Assert.Single(s[5].Output));
        Assert.Empty(s[4].Output);
        Assert.Equal("Total:8", Stack(s[5]));
    }

    [Fact]
    public void A_call_goes_to_its_method_in_any_file_and_a_return_brings_back_the_caller_and_its_values()
    {
        var walk = Walk($"{{ {Checkout}, {Paying} }}");
        var s = walk.States;
        Assert.Equal(new[] { 0, 1, 1, 1, 1, 0, 0 }, s.Select(x => x.Front));
        Assert.Equal(new[] { "", "Checkout.Pay:5 > Order.Total:5", "Checkout.Pay:5 > Order.Total:7", "Checkout.Pay:5 > Order.Total:8 > Order.Discount:12", "Checkout.Pay:5 > Order.Total:8", "Checkout.Pay:5", "Checkout.Pay:6" }, s.Select(Stack));
        // Each method has values of its own, and what stood behind the lines of one that is over is gone.
        Assert.Equal(new[] { "", "", "sum=200", "sum=200", "sum=200; less=20", "total=180", "total=180" }, s.Select(Watch));
        Assert.Equal(("sum = 200", null), (Ran(s[3], 12, 1), Ran(s[4], 12, 1)));
        Assert.Equal("less = 20", Ran(s[4], 8, 1));
        Assert.Null(Ran(s[5], 8, 1));
        Assert.Equal("total = 180", Ran(s[5], 5));
        Assert.Equal((5, 5), (s[0].Place(walk.Moves[0].Called!.Value.From)!.Value.Number, s[0].Place(walk.Moves[0].Called!.Value.To)!.Value.Number));
        // "true" gives back what the line works out: 200 − 20.
        Assert.Equal("180", walk.Moves[4].Returned!.Value.Value);
        Assert.Equal("Paid 180", s[6].Output[0]);
    }

    [Theory]
    [InlineData("Total")]
    [InlineData("Order.Total")]
    [InlineData("Order.Total()")]
    [InlineData("Order.cs:5")]
    public void A_method_is_named_with_its_class_without_it_or_by_its_line(string call) =>
        Assert.Equal("Checkout.Pay:5 > Order.Total:5", Stack(Walk($$"""{ {{Checkout}}, "steps": [ { "line": 5, "call": "{{call}}" } ] }""").States[1]));

    private static string Shop(string handler, string more = "") => $$"""
        "name": "Shop.cs", "code": "public class Shop\n{\n    public void Buy(Item item)\n    {\n        try\n        {\n            Place(item);\n        }\n        catch{{handler}}\n        {\n            Show(error.Message);\n        }\n    }\n\n    private void Place(Item item)\n    {\n        Take(item);\n    }\n\n    private void Take(Item item)\n    {\n        throw new StockException(\"none left\");\n    }\n}{{more}}",
        "steps": [ { "line": 7, "call": "Place" }, { "line": 17, "call": "Take" }, { "line": 22, "throw": true } ]
        """;

    [Theory]
    [InlineData(" (StockException error)", "", true)]
    [InlineData(" (Exception error)", "", true)]
    [InlineData("", "", true)]
    [InlineData(" (ShopException error)", "\\n\\npublic class ShopException : Exception { }\\npublic class StockException : ShopException { }", true)]
    [InlineData(" (OrderException error)", "", false)]
    public void An_error_goes_up_the_calls_to_the_first_handler_that_takes_its_kind(string handler, string more, bool caught)
    {
        var walk = Walk($"{{ {Shop(handler, more)} }}");
        var (from, error, passed, by) = walk.Moves[2].Thrown!.Value;
        var end = walk.States[3];
        Assert.Equal((22, "StockException: none left"), (end.Place(from)!.Value.Number, error));
        if (caught)
        {
            Assert.Equal(new[] { "Shop.Take", "Shop.Place" }, passed.Select(p => p.Method));
            Assert.Equal((9, "Shop.Buy:9", null), (end.Place(by!.Value)!.Value.Number, Stack(end), end.Stopped));
        }
        else
        {
            Assert.Equal(new[] { "Shop.Take", "Shop.Place", "Shop.Buy" }, passed.Select(p => p.Method));
            Assert.Equal((null, "", null, "StockException: none left"), (by, Stack(end), end.ArrowLine, end.Stopped));
        }
    }

    [Fact]
    public void Lines_that_are_typed_make_room_for_themselves_and_keep_what_stands_on_the_others()
    {
        var walk = Walk("""{ "name": "a.py", "debug": true, "code": "def total(marks):\n    sum = 0\n    return sum", "steps": [ { "stop": 3 }, { "type": { "line": 3, "text": "    for m in marks:\n        sum += m" } }, { "type": { "text": "    # done" } } ] }""");
        var s = walk.States;
        Assert.Equal(new[] { "def total(marks):", "    sum = 0", "    for m in marks:", "        sum += m", "    # done", "    return sum" }, Text(s[3]));
        // The breakpoint goes down with its line.
        Assert.Equal((3, 5), (s[1].Place(s[1].Stops[0])!.Value.Number, s[2].Place(s[2].Stops[0])!.Value.Number));
        Assert.Equal(new[] { EditKind.Insert, EditKind.Insert }, walk.Moves[1].Edits.Select(e => e.Kind));
    }

    [Fact]
    public void A_change_touches_only_the_lines_and_the_letters_that_differ()
    {
        Assert.Equal(new (int?, int?)[] { (0, 0), (1, 1), (2, 2), (null, 3), (3, 4) }, EditorRun.Aligned(new[] { "a", "b", "c", "d" }, new[] { "a", "x", "c", "y", "d" }));
        Assert.Equal(new (int?, int?)[] { (0, 0), (1, null), (2, 1) }, EditorRun.Aligned(new[] { "a", "b", "c" }, new[] { "a", "c" }));
        // "decimal " and " = 0;" stay; "total" does not keep its t.
        var edit = EditorRun.Changed(7, "decimal total = 0;", "decimal tax = 0;");
        Assert.Equal((8, 5), (edit.Keep, edit.KeepEnd));

        var walk = Walk("""{ "name": "a.cs", "code": "one();\ntwo();\nthree();\nfour();", "steps": [ { "replace": { "lines": "2-4", "with": "two(2);\nfour();" } } ] }""");
        Assert.Equal(new[] { "one();", "two(2);", "four();" }, Text(walk.States[1]));
        Assert.Equal(new[] { (EditKind.Change, "two(2);"), (EditKind.Remove, "") }, walk.Moves[0].Edits.Select(e => (e.Kind, e.After)));
        // The last line is the one it was.
        Assert.Equal(walk.States[0].Files[0][3].Id, walk.States[1].Files[0][2].Id);
    }

    [Fact]
    public void An_error_is_under_its_words_and_goes_when_they_are_put_right_and_a_list_puts_one_of_its_items_in()
    {
        var walk = Walk("""{ "name": "a.cs", "code": "return tasks.Co", "steps": [ { "line": 1, "suggest": { "items": ["Contains", "Count"], "pick": "Count", "then": "(t => t.Dane);" } }, { "error": { "line": 1, "text": "Dane", "message": "There is no Dane" } }, { "fix": "Done" } ] }""");
        var s = walk.States;
        Assert.Equal("return tasks.Count(t => t.Dane);", s[1].Files[0][0].Text);
        // The two letters that were there already are the start of the word that is taken.
        Assert.Equal((13, "Co", 1), (walk.Moves[0].Pick!.From, walk.Moves[0].Pick!.Typed, walk.Moves[0].Pick!.Pick));
        Assert.Equal((26, 4), (s[2].Mistake!.Letter, s[2].Mistake!.Length));
        Assert.Equal("return tasks.Count(t => t.Done);", s[3].Files[0][0].Text);
        Assert.Null(s[3].Mistake);
    }

    [Fact]
    public void Lines_fold_behind_the_first_of_them_keep_their_numbers_and_open_when_the_lesson_goes_there()
    {
        var walk = Walk("""{ "name": "a.cs", "folded": "1-3", "code": "a();\nb();\nc();\nd();\ne();\nf();", "steps": [ { "fold": "4-6" }, { "line": 5 }, { "open": "1-3" } ] }""");
        string Seen(EditorState s) => string.Join(" ", s.Files[0].Select((r, i) => r.Hidden ? "" : r.Folds > 0 ? $"{i + 1}+{r.Folds}" : $"{i + 1}").Where(x => x.Length > 0));
        Assert.Equal(new[] { "1+2 4 5 6", "1+2 4+2", "1+2 4 5 6", "1 2 3 4 5 6" }, walk.States.Select(Seen));

        var plan = FamilyCheck.Plan(Edit("""{ "name": "a.cs", "folded": "2-4", "code": "a();\nb();\nc();\nd();\ne();\nf();", "steps": [ { "line": 1 }, { "open": "2-4" } ] }"""));
        double before = plan.Steps[1] - 0.05, after = plan.End;
        double Y(string name, double t) => plan.Find(name)!.At(t).Y;
        double line = Y("line 6", before) - Y("line 5", before);
        Assert.Equal(("5", "… 2 lines"), (FamilyCheck.Says(plan, "number 5", before), FamilyCheck.Says(plan, "fold 2", before)));
        Assert.Equal(line, Y("line 5", before) - Y("line 2", before), 1);
        Assert.Equal(line * 3, Y("line 5", after) - Y("line 2", after), 1);
        Assert.Equal((0, 1), (plan.Find("line 3")!.At(before).Opacity, plan.Find("line 3")!.At(after).Opacity));
    }

    [Fact]
    public void Comments_are_answered_one_at_a_time_and_tests_run_with_the_result_of_that_run()
    {
        var walk = Walk("""
            { "name": "a.py", "code": "a = 1\nb = 2", "tests": [ { "name": "T", "result": ["fail", "pass"] }, { "name": "U" } ],
              "steps": [ { "comment": { "line": 1, "by": "Asha", "text": "Why one?" } }, { "comment": { "line": 2, "text": "And two?" } }, { "answer": { "text": "It is the first." }, "run": true }, { "answer": { "text": "So is that." }, "run": true } ] }
            """);
        Assert.Equal(new[] { "", "-", "--", "+-", "++" }, walk.States.Select(s => string.Concat(s.Remarks.Select(r => r.Answer is null ? "-" : "+"))));
        Assert.Equal(new int?[] { null, null, 1, 2 }, walk.Moves.Select(m => m.Answered));
        Assert.Equal(new[] { 0, 0, 0, 1, 2 }, walk.States.Select(s => s.Runs));
        var test = Read("""{ "code": "a", "tests": [ { "name": "T", "result": ["fail", "pass"] } ], "steps": [ { "run": true } ] }""").Tests[0];
        Assert.Equal(new[] { "fail", "pass", "pass" }, new[] { 1, 2, 3 }.Select(test.In));
    }

    // ------------------------------------------------------------------ typing with a slip

    [Fact]
    public void A_planned_slip_is_typed_taken_back_and_put_right()
    {
        Assert.Equal((2, "lbic"), EditorKeys.Slip("public int Open()", "pulbic"));
        // true: two letters in the middle of the longest word change places.
        Assert.Equal((6, "lb"), EditorKeys.Slip("    public int Open()", "true"));
        Assert.Null(EditorKeys.Slip("if (a) b;", "true"));
        Assert.Null(EditorKeys.Slip("total", "house"));
        Assert.Null(EditorKeys.Slip("total", null));

        var keys = EditorKeys.Of("  public", 1, 0.1, (4, "lb"));
        Assert.Equal(new[] { "  ", "  p", "  pu", "  pul", "  pulb", "  pul", "  pu", "  pub", "  publ", "  publi", "  public" }, keys.Select(k => k.Text));
        Assert.Equal(2, keys.Count(k => k.Pressed == '\b'));
        Assert.True(keys.Zip(keys.Skip(1)).All(p => p.First.At <= p.Second.At));
        // The pause before the first letter is taken back.
        Assert.InRange(keys[5].At - keys[4].At, 0.4, 0.7);
    }

    // ------------------------------------------------------------------ the reader

    [Fact]
    public void Classes_methods_and_uses_are_read_from_code_with_braces()
    {
        var r = Reader("Report.cs",
            "public class Report", "{", "    private readonly Printer printer = new Printer();", "", "    public void Send(string text)", "    {", "        // The Printer starts.", "        printer.Start();", "        printer.Write(\"Printer\");", "    }", "}",
            "", "public interface IOutput { void Write(string text); }", "", "public class Printer : IOutput", "{", "    public void Start() { }", "    public void Write(string text) { }", "}");
        Assert.Equal(new[] { ("Report", "class", 1, 11), ("IOutput", "interface", 13, 13), ("Printer", "class", 15, 19) }, r.Classes.Select(c => (c.Name, c.Kind, c.From, c.To)));
        Assert.Equal(new[] { "Report.Send 5-10", "IOutput.Write 13-13", "Printer.Start 17-17", "Printer.Write 18-18" }, r.Methods.Select(m => $"{m.Full} {m.From}-{m.To}"));
        // Its type, "new", and two calls; not the comment, not the text in quotes; and what a class is made from is no use of it.
        Assert.Equal("Report uses Printer 4: 3,3,8,9; Printer does IOutput 1: 15", Uses(r));
        Assert.Equal(("Report.Send", "Report", null), (r.MethodAt(0, 8)!.Full, r.ClassAt(0, 2)!.Name, r.ClassAt(0, 12)));

        r = Reader("Dog.java",
            "public abstract class Animal { abstract String sound(); }", "class Dog extends Animal implements Pet {", "    private final Voice voice;", "    Dog(Voice voice) { this.voice = voice; }", "    String sound() { return voice.say(\"woof\"); }", "}",
            "interface Pet { }", "class Voice { String say(String word) { return word; } }");
        Assert.Equal("Dog is a Animal 1: 2; Dog does Pet 1: 2; Dog uses Voice 3: 3,4,5", Uses(r));
        Assert.True(r.Classes[0].Abstract);
        Assert.Contains(r.Methods, m => m.Full == "Dog.Dog" && m.From == 4);

        r = Reader("cart.ts", "export class Cart {", "  private items: Item[] = [];", "  constructor(private shop: Shop) { }", "  total(): number { return this.shop.sum(this.items); }", "}", "class Shop { sum(items: Item[]): number { return 0; } }", "interface Item { price: number; }");
        Assert.Equal("Cart uses Item 1: 2; Cart uses Shop 2: 3,4; Shop uses Item 1: 6", Uses(r));

        r = Reader("Order.cs", "public class Order(Discount discount) : Paper", "{", "    public decimal Pay(decimal price) => discount.Apply(price);", "}", "public class Discount { public decimal Apply(decimal price) => price; }", "public class Paper { }");
        Assert.Equal("Order is a Paper 1: 1; Order uses Discount 2: 1,3", Uses(r));
    }

    private static string[] Lines(string code) => code.Replace("\r", "").Split('\n');
    private static string Methods(CodeReader r) => string.Join("; ", r.Methods.Select(m => $"{m.Full} {m.From}-{m.To}"));
    private static string Run(CodeReader r, int count) => string.Join(",", Enumerable.Range(1, count).Where(n => r.Runs(0, n)));

    [Fact]
    public void Code_as_people_write_it_is_read_the_same_way()
    {
        var r = Reader("Shop.cs", Lines("""
            namespace Shop;

            public record Item(string Name, decimal Price);

            public interface IStore
            {
                void Save(Order order);
                IReadOnlyList<Order> All();
            }

            public sealed class Order
            {
                private readonly List<Item> items = [];
                public Item? First => items.FirstOrDefault();
                public void Add(Item item) => items.Add(item);
                [Obsolete]
                public decimal Total()
                {
                    decimal sum = 0;
                    foreach (Item item in items)
                    {
                        sum += item.Price;
                    }
                    return sum;
                }
            }

            public class Shop(IStore store)
            {
                public Order Order { get; } = new();
                public void Buy(Item item)
                {
                    Order.Add(item);
                    store.Save(Order);
                }
                public int Count { get; set; }
            }
            """));
        Assert.Equal("Item record 3-3; IStore interface 5-9; Order class 11-26; Shop class 28-37", string.Join("; ", r.Classes.Select(c => $"{c.Name} {c.Kind} {c.From}-{c.To}")));
        Assert.Equal("IStore.Save 7-7; IStore.All 8-8; Order.First 14-14; Order.Add 15-15; Order.Total 17-25; Shop.Buy 31-35", Methods(r));
        // The property Order on line 30 works nothing out: it is no method, and its name is no use of the class.
        Assert.Equal("IStore uses Order 2: 7,8; Order uses Item 5: 13,14,15,20,22; Shop uses IStore 2: 28,34; Shop uses Order 3: 30,33,34; Shop uses Item 1: 31", Uses(r));
        Assert.Equal("14,15,19,20,22,24,33,34", Run(r, 37));

        r = Reader("Basket.java", Lines("""
            import java.util.List;

            public class Basket {
                private final List<Item> items = new ArrayList<>();

                public Basket(Store store) throws IOException {
                    this.store = store;
                }

                @Override
                public String toString() {
                    return "Basket";
                }

                public Item find(String name) {
                    for (Item item : items) {
                        if (item.named(name)) return item;
                    }
                    return null;
                }

                public int[] prices() { return null; }
            }

            class Item {
                boolean named(String name) { return true; }
            }
            """));
        Assert.Equal("Basket.Basket 6-8; Basket.toString 10-13; Basket.find 15-20; Basket.prices 22-22; Item.named 26-26", Methods(r));
        Assert.Equal(11, r.Methods[1].Named.Line);
        Assert.Equal("Basket uses Item 4: 4,15,16,17", Uses(r));
        Assert.Equal("7,12,16,17,19,22,26", Run(r, 27));

        r = Reader("total.js", Lines("""
            const total = (items) => items.reduce((sum, i) => sum + i.price, 0);
            const twice = async n => {
              return n * 2;
            };
            export function pay(order) {
              return total(order.items);
            }
            const rate = 0.1;
            """));
        Assert.Equal("total 1-1; twice 2-4; pay 5-7", Methods(r));
        Assert.Equal("1,3,6,8", Run(r, 8));

        r = Reader("Tree.cs", Lines("""
            public class Tree
            {
                private Node root;
                private class Node
                {
                    public Node Next;
                    public Leaf Leaf { get; set; }
                }
            }
            public class Leaf { }
            public class Box<T> : Holder<T>, IBox<T> where T : Leaf { }
            public class Holder<T> { }
            public interface IBox<T> { }
            """));
        Assert.Equal("Tree uses Node 1: 3; Node uses Leaf 1: 7; Box is a Holder 1: 11; Box does IBox 1: 11", Uses(r));
    }

    [Theory]
    [InlineData("A.cs", "catch (ArgumentNullException e) when (e.Bad)", "catch (ArgumentException)", "ArgumentNullException: no name", 1)]
    [InlineData("A.cs", "catch (ArgumentNullException e) when (e.Bad)", "catch (ArgumentException)", "ArgumentOutOfRangeException", 2)]
    [InlineData("A.cs", "catch (ArgumentNullException e)", "catch (ArgumentException)", "InvalidOperationException", 0)]
    [InlineData("A.cs", "catch (ArgumentNullException e)", "catch", "InvalidOperationException", 2)]
    [InlineData("A.java", "catch (IOException | SQLException e)", "catch (RuntimeException e)", "SQLException: no table", 1)]
    [InlineData("A.java", "catch (IOException | SQLException e)", "catch (RuntimeException e)", "FileNotFoundException", 1)]
    [InlineData("A.java", "catch (IOException | SQLException e)", "catch (RuntimeException e)", "NumberFormatException", 2)]
    [InlineData("A.java", "catch (IOException | SQLException e)", "catch (RuntimeException e)", "StockException: none left", 2)]
    [InlineData("A.java", "catch (IOException | SQLException e)", "catch (RuntimeException e)", "TimeoutException", 0)]
    [InlineData("A.java", "catch (RuntimeException e)", "catch (Exception e)", "StackOverflowError", 0)]
    [InlineData("A.java", "catch (RuntimeException e)", "catch (OwnException e)", "OwnException", 2)]
    [InlineData("a.ts", "catch (e: unknown)", "finally", "RangeError: too many", 1)]
    [InlineData("a.js", "catch (e)", "finally", "TypeError", 1)]
    public void A_handler_takes_the_errors_its_language_says_it_takes(string file, string first, string second, string error, int taken)
    {
        // Lines 1 to 9: class, method, try, the line it happens on, the two handlers with a line each.
        var r = Reader(file, "class A {", "  void go() {", "    try {", "      run();", $"    }} {first} {{", "      stop();", $"    }} {second} {{", "      stop();", "    }", "  }", "}", "class OwnException extends Exception { }");
        Assert.Equal(taken switch { 1 => 5, 2 => 7, _ => null }, r.CatchFor(0, 4, error));
    }

    [Fact]
    public void Classes_methods_and_uses_are_read_from_code_written_by_indentation()
    {
        var r = Reader("car.py", "class Engine:", "    def start(self):", "        print(\"on\")", "", "class Car(Vehicle):", "    def __init__(self):", "        self.engine = Engine()", "", "    def go(self):", "        self.engine.start()", "", "class Vehicle:", "    pass");
        Assert.Equal(new[] { ("Engine", 1, 3), ("Car", 5, 10), ("Vehicle", 12, 13) }, r.Classes.Select(c => (c.Name, c.From, c.To)));
        Assert.Equal(new[] { "Engine.start 2-3", "Car.__init__ 6-7", "Car.go 9-10" }, r.Methods.Select(m => $"{m.Full} {m.From}-{m.To}"));
        Assert.Equal("Car is a Vehicle 1: 5; Car uses Engine 2: 7,10", Uses(r));

        r = Reader("read.py", "def read(text):", "    try:", "        return int(text)", "    except KeyError:", "        return 0", "    except (ValueError, TypeError) as e:", "        return 1");
        Assert.Equal((6, 4, null, 4), (r.CatchFor(0, 3, "ValueError: no number"), r.CatchFor(0, 3, "KeyError"), r.CatchFor(0, 3, "OSError: gone"), r.CatchFor(0, 3)));
        Assert.Null(r.CatchFor(0, 5, "KeyError"));
        r = Reader("find.py", "def find(d):", "    try:", "        return d[1]", "    except RuntimeError:", "        return 2", "    except LookupError:", "        return 3", "", "find({})");
        Assert.Equal((6, null), (r.CatchFor(0, 3, "KeyError: 1"), r.CatchFor(0, 3, "ValueError")));
        Assert.Equal("3,5,7,9", Run(r, 9));
    }

    [Fact]
    public void The_lines_that_do_something_are_told_from_those_that_only_declare_or_close()
    {
        static string Lines(CodeReader r, int count) => string.Join(",", Enumerable.Range(1, count).Where(n => r.Runs(0, n)));
        Assert.Equal("4,5,7", Lines(Reader("Price.java", "public class Price {", "    // The price.", "    public int of(int price, boolean member) {", "        if (member) {", "            return price - price / 10;", "        }", "        return price;", "    }", "}"), 9));
        Assert.Equal("4,5,9", Lines(Reader("A.cs", "using System;", "public class A", "{", "    public int One() => 1;", "    public int Two() { return 2; }", "    public int Three()", "    {", "        // three", "        return 3;", "    }", "}"), 11));
        Assert.Equal("4,5", Lines(Reader("a.py", "import math", "", "def area(r):", "    x = r * r", "    return math.pi * x"), 5));
        Assert.Equal("2,3", Lines(Reader("b.py", "import math", "r = 2", "print(r)"), 3));
    }

    [Fact]
    public void Files_of_infrastructure_say_what_they_make_and_what_each_needs()
    {
        static string Made(CodeReader r) => string.Join("; ", r.Infrastructure.Select(x => $"{x.Kind} {x.Name} {x.From}-{x.To}{(x.Needs.Count > 0 ? " needs " + string.Join("+", x.Needs) : "")}"));
        Assert.Equal("network shop 1-3; server web 5-8 needs shop; database orders 10-14 needs shop+web", Made(Reader("main.tf",
            "resource \"network\" \"shop\" {", "  range = \"10.0.0.0/16\"", "}", "", "resource \"server\" \"web\" {", "  size    = \"small\"", "  network = network.shop.id", "}", "", "resource \"database\" \"orders\" {", "  engine  = \"sql\"", "  network = network.shop.id", "  allow   = server.web.id", "}")));
        Assert.Equal("page:1.0 web 2-5 needs api; service api 6-8 needs db; sql:16 db 9-10", Made(Reader("compose.yaml",
            "services:", "  web:", "    image: page:1.0", "    depends_on:", "      - api", "  api:", "    environment:", "      STORE: db", "  db:", "    image: sql:16", "volumes:", "  data:")));
        Assert.Equal("Service shop 1-4; Deployment shop-pods 6-9", Made(Reader("shop.yml",
            "kind: Service", "metadata:", "  name: shop", "  port: 80", "---", "kind: Deployment", "metadata:", "  name: shop-pods", "  copies: 3")));
    }

    // ------------------------------------------------------------------ what is compared with the code

    [Theory]
    [InlineData("int total = 5;", "a.cs", "total", "5")]
    [InlineData("    total += 3 * price;", "a.cs", "total", "16")]
    [InlineData("count++;", "a.cs", "count", "8")]
    [InlineData("half = 7 / 2", "a.py", "half", "3.5")]
    [InlineData("half = 7 // 2  # whole", "a.py", "half", "3")]
    [InlineData("int half = 7 / 2; // whole", "a.cs", "half", "3")]
    [InlineData("var part = price * 0.1m;", "a.cs", "part", "0.4")]
    [InlineData("let rest: number = 10 % price;", "a.ts", "rest", "2")]
    [InlineData("string name = \"Asha\";", "a.cs", "name", "\"Asha\"")]
    [InlineData("done = True", "a.py", "done", "True")]
    [InlineData("var again = total;", "a.cs", "again", "4")]
    // A whole number or not? Its value does not say, so nothing is said of 4 / 3.
    [InlineData("var part = price / 3;", "a.cs", null, null)]
    [InlineData("total += item.Price;", "a.cs", null, null)]
    [InlineData("var x = Sum(total);", "a.cs", null, null)]
    [InlineData("if (total == 4)", "a.cs", null, null)]
    [InlineData("list.ForEach(x => total = x);", "a.cs", null, null)]
    // Past the largest whole number it starts again at the smallest in some languages.
    [InlineData("int big = 2147483647 + 1;", "a.cs", null, null)]
    [InlineData("big = 2147483647 + 1", "a.py", "big", "2147483648")]
    [InlineData("for (int i = 0; i < 3; i++)", "a.cs", null, null)]
    [InlineData("int a = 1; int b = 2;", "a.cs", null, null)]
    [InlineData("total: int = 5", "a.py", "total", "5")]
    [InlineData("total = -price + (count - 1) * 2;", "a.java", "total", "8")]
    public void What_a_simple_line_puts_in_a_variable_is_worked_out(string line, string file, string? name, string? value)
    {
        string? Known(string n) => n switch { "total" => "4", "price" => "4", "count" => "7", _ => null };
        Assert.Equal(name is null ? null : (name, value!), EditorTruth.Assigned(line, Known, Known, CodeReader.LanguageOf(file, null)));
    }

    [Theory]
    [InlineData("Console.WriteLine($\"Paid {total}\");", "a.cs", "Paid 180")]
    [InlineData("System.out.println(\"Paid \" + total);", "a.java", "Paid 180")]
    [InlineData("print(f\"{name} paid {total}\")", "a.py", "Asha paid 180")]
    [InlineData("console.log(`Paid ${total}`);", "a.js", "Paid 180")]
    [InlineData("print(total - 80)", "a.py", "100")]
    [InlineData("Console.WriteLine($\"Paid {total:C}\");", "a.cs", null)]
    [InlineData("Console.WriteLine($\"Paid {order.Total}\");", "a.cs", null)]
    [InlineData("print(\"Paid:\", total)", "a.py", "Paid: 180")]
    [InlineData("print(\"Paid:\", total, sep=\"\")", "a.py", null)]
    [InlineData("print(\"Paid:\", tax)", "a.py", null)]
    [InlineData("console.log(\"Paid\", total);", "a.ts", "Paid 180")]
    [InlineData("Console.WriteLine(\"Hello\");", "a.cs", "Hello")]
    [InlineData("print(True)", "a.py", null)]
    [InlineData("printer.Print(total);", "a.cs", null)]
    public void What_a_line_prints_is_worked_out(string line, string file, string? said) =>
        Assert.Equal(said, EditorTruth.Printed(line, n => n switch { "total" => "180", "name" => "\"Asha\"", _ => null }, CodeReader.LanguageOf(file, null)));

    [Theory]
    [InlineData("33.33", "33.333333", false)]
    [InlineData("33.3", "33.333333", false)]
    [InlineData("33.34", "33.333333", true)]
    [InlineData("33", "33.333333", true)]
    [InlineData("180.0", "180", false)]
    [InlineData("₹180", "200", false)]
    [InlineData("1000001", "1000000", true)]
    [InlineData("\"Asha\"", "Asha", false)]
    [InlineData("Asha", "\"Ravi\"", true)]
    [InlineData("As…", "\"Ravi\"", false)]
    [InlineData("True", "true", false)]
    public void Numbers_are_compared_as_people_write_them(string shown, string worked, bool other) => Assert.Equal(other, EditorTruth.Contradicts(shown, worked));

    [Fact]
    public void What_a_line_raises_and_what_a_method_is_given_are_read_from_it()
    {
        Assert.Equal(("StockException", "StockException: none left"), EditorTruth.Raised("    throw new StockException(\"none left\");", "csharp"));
        Assert.Equal(("ValueError", "ValueError: too small"), EditorTruth.Raised("raise ValueError('too small')", "python"));
        Assert.Equal(("ValueError", "ValueError"), EditorTruth.Raised("raise ValueError", "python"));
        Assert.Equal(("StockException", null), EditorTruth.Raised("throw new StockException($\"no {name}\");", "csharp"));
        Assert.Null(EditorTruth.Raised("throw error;", "java"));
        Assert.Null(EditorTruth.Raised("int.Parse(text);", "csharp"));

        string? None(string n) => null;
        Assert.Equal(new[] { ("price", "1000"), ("name", "\"Asha\"") }, EditorTruth.Handed("Pay(1000, tax, \"Asha\");", "Pay", "Pay(decimal price, decimal tax, string name)", None, "csharp"));
        Assert.Equal(new[] { ("n", "4") }, EditorTruth.Handed("twice(4)", "twice", "twice = n => n * f(a, b)", None, "javascript"));
        Assert.Equal(new[] { ("who", "'Asha'") }, EditorTruth.Handed("dog.greet('Asha')", "greet", "greet(self, who: str = \"\") -> str:", None, "python"));
    }

    [Fact]
    public void What_is_shown_has_to_be_what_the_code_does()
    {
        string Line(string code, string steps, string more = "") => Edit($$"""{ "name": "a.cs", "debug": true, "code": "{{code}}", {{more}} "steps": [ {{steps}} ] }""");
        FamilyCheck.Wrong(Line("int total = 0;", """{ "line": 1, "values": { "total": 1 } }"""), "line 1 makes total 0, not \"1\"");
        FamilyCheck.Wrong(Line("int a = 2;\\na += 3;", """{ "line": 1, "values": { "a": 2 } }, { "line": 2, "values": { "a": 6 } }"""), "line 2 makes a 5, not \"6\"");
        FamilyCheck.Wrong(Line("int a = 2;\\nConsole.WriteLine(a);", """{ "line": 1, "values": { "a": 2 } }, { "line": 2, "print": "3" }"""), "line 2 prints \"2\", not \"3\"");
        FamilyCheck.Wrong(Edit($$"""{ {{Checkout}}, {{Paying.Replace("\"return\": true", "\"return\": 170")}} }"""), "line 9 gives back 180, not \"170\"");
        FamilyCheck.Wrong(Edit($$"""{ {{Checkout}}, {{Paying.Replace("\"less\": 20", "\"less\": 30")}} }"""), "Discount gives back 20, and line 8 puts that in less, not \"30\"");
        FamilyCheck.Wrong(Edit($$"""{ {{Checkout}}, {{Paying.Replace("\"call\": \"Discount\", \"values\": { \"sum\": 200 }", "\"call\": \"Discount\", \"values\": { \"sum\": 100 }")}} }"""), "line 8 gives Order.Discount sum = 200, not \"100\"");
        FamilyCheck.Wrong(Edit("{ " + Shop(" (Exception error)").Replace("\"throw\": true", "\"throw\": \"KeyError: gone\"") + " }"), "line 22 raises StockException, not KeyError");
        // A number written in a way of its own cannot be judged; in a loop, the times that were not shown may have changed it.
        Assert.Empty(FamilyCheck.Problems(Line("int total = 0;", """{ "line": 1, "values": { "total": "₹0" } }""")));
        Assert.Empty(FamilyCheck.Problems(Line("int sum = 0;\\nforeach (int n in numbers)\\n    sum += n;", """{ "line": 3, "values": { "n": 1, "sum": 1 } }, { "line": 3, "values": { "n": 10, "sum": 55 } }""")));
        // A byte that is full starts again at 0.
        Assert.Empty(FamilyCheck.Problems(Line("byte b = 255;\\nb++;", """{ "line": 1, "values": { "b": 255 } }, { "line": 2, "values": { "b": 0 } }""")));
        // 180.0 is how 180 is printed by some.
        Assert.Empty(FamilyCheck.Problems(Line("decimal a = 180;\\nConsole.WriteLine(a);", """{ "line": 1, "values": { "a": 180 } }, { "line": 2, "print": "180.0" }""")));
    }

    // ------------------------------------------------------------------ the picture

    private static double End(FigurePlan plan, int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;

    [Fact]
    public void The_arrow_stands_on_the_line_that_runs_and_its_values_behind_it()
    {
        // Step N comes with sentence N + 1.
        var plan = Spoken(Edit($"{{ {Basket} }}", "This program adds up. It stops here first. The total is zero. Then comes the lamp. Then comes the cable. And it is printed."), 24);
        Assert.Equal(5, plan.Steps.Count);
        for (int k = 0; k < 5; k++) Assert.InRange(plan.Steps[k], 3.0 * (k + 1), 5.2 * (k + 1));
        foreach (var (step, line) in new[] { (2, 3), (3, 6), (4, 6), (5, 8) })
            Assert.Equal(plan.Find("line " + line)!.At(End(plan, step)).Y, plan.Find("arrow")!.At(End(plan, step)).Y, 1);
        // Before its line has run a value is not there; then it stands right of the code and does not touch it.
        var line3 = plan.Find("line 3")!;
        var value = plan.Find("value 3")!;
        Assert.Equal("total = 0", value.At(End(plan, 2)).Text.To);
        Assert.True(plan.Find("value 3 plate")!.At(plan.Steps[1] + 0.1).Opacity < 0.1);
        double letter = plan.Find("number 3")!.At(9).W / 2, left = line3.At(9).X - line3.At(9).W / 2;
        Assert.True(value.At(9).X - value.At(9).W / 2 > left + "    decimal total = 0;".Length * 10, $"{value.At(9).X} {left} {letter}");
        Assert.Equal(("200", "was 120", "Total: 200"), (FamilyCheck.Says(plan, "watch total", End(plan, 4)), FamilyCheck.Says(plan, "was total", End(plan, 4)), FamilyCheck.Says(plan, "output 1", plan.End)));
        // What changed flashes, and only then.
        Assert.True(plan.Find("flash total")!.At(plan.Steps[3] + 0.7).Opacity > 0.8 && plan.Find("flash total")!.At(plan.Steps[3] - 0.05).Opacity < 0.1);
        // Code is at least 20 units high on a sheet of 1600.
        Assert.True(line3.TextSize * 1600 / plan.Sheet.Width >= 20 && plan.Find("stop 3") is not null);
    }

    [Fact]
    public void A_long_file_scrolls_to_the_line_in_focus_and_its_map_goes_along()
    {
        string code = string.Join("\\n", Enumerable.Range(1, 60).Select(n => $"step{n}();"));
        var plan = FamilyCheck.Plan(Edit($$"""{ "name": "long.js", "code": "{{code}}", "steps": [ { "line": 50 }, { "line": 52 }, { "line": 3 } ] }""", "This is a long file with many steps. First look at the fiftieth line of it. Two lines down is the next one to see. And back up at the top is the third."));
        var view = plan.Find("view")!.At(0);
        foreach (var (step, line) in new[] { (1, 50), (2, 52), (3, 3) })
        {
            double y = plan.Find("line " + line)!.At(End(plan, step)).Y, box = plan.Find("map window")!.At(End(plan, step)).Y;
            Assert.InRange(y, view.Y - view.H / 2 + 20, view.Y + view.H / 2 - 20);
            // The frame on the map stands lower the farther down the window is.
            Assert.Equal(step < 3, box > plan.Find("map window")!.At(0).Y + 20);
        }
        // Line 52 was in the window already: nothing moved for it.
        Assert.Equal(plan.Find("line 50")!.At(End(plan, 1)).Y, plan.Find("line 50")!.At(End(plan, 2)).Y, 1);
        Assert.True(plan.Find("line 1")!.TextSize * 1600 / plan.Sheet.Width >= 20);
        // A file that fits has no map.
        Assert.Null(FamilyCheck.Plan(Edit($"{{ {Basket} }}")).Find("map window"));
    }

    [Fact]
    public void Calls_go_on_the_stack_and_an_error_takes_them_off_until_it_is_caught()
    {
        var plan = FamilyCheck.Plan(Edit("{ " + Shop(" (StockException error)") + " }", "It asks. It places. It takes. It fails."));
        Assert.Equal(("Shop.Buy", "Shop.Place", "Shop.Take"), (FamilyCheck.Says(plan, "frame 1 method", 9), FamilyCheck.Says(plan, "frame 2 method", 9), FamilyCheck.Says(plan, "frame 3 method", 9)));
        double before = plan.Steps[2] - 0.05;
        Assert.Equal(new[] { 1.0, 1, 1 }, new[] { 1, 2, 3 }.Select(i => plan.Find("frame " + i)!.At(before).Opacity));
        Assert.Equal(new[] { 1.0, 0, 0 }, new[] { 1, 2, 3 }.Select(i => plan.Find("frame " + i)!.At(plan.End).Opacity));
        Assert.Equal("caught on line 9", FamilyCheck.Says(plan, "frame 1 line", plan.End));
        Assert.Equal(plan.Find("line 9")!.At(plan.End).Y, plan.Find("arrow")!.At(plan.End).Y, 1);
        Assert.Contains("caught", FamilyCheck.Seen(plan, plan.End));

        plan = FamilyCheck.Plan(Edit("{ " + Shop(" (OrderException error)") + " }"));
        Assert.Equal("The program stops", FamilyCheck.Says(plan, "error on stack", plan.End));
        Assert.DoesNotContain("caught", FamilyCheck.Seen(plan, plan.End));
        Assert.True(plan.Find("frame 1")!.At(plan.End).Opacity < 0.1);
    }

    private const string Report = """
        "name": "Report.cs", "panels": ["classes"], "code": "public class Report\n{\n    private readonly Printer printer = new Printer();\n\n    public void Send(string text)\n    {\n        printer.Start();\n        printer.Write(text);\n    }\n}\n\npublic class Printer\n{\n    public void Start() { }\n    public void Write(string text) { }\n}",
        "steps": [ { "uses": "Report", "lines": "1-10" }, { "lines": "12-16" },
                   { "replace": { "lines": "1-16", "with": "public class Report\n{\n    private readonly IOutput output;\n\n    public void Send(string text)\n    {\n        output.Write(text);\n    }\n}\n\npublic interface IOutput\n{\n    void Write(string text);\n}\n\npublic class Printer : IOutput\n{\n    public void Write(string text) { }\n}" } }, { "uses": true } ]
        """;

    [Fact]
    public void Classes_are_lit_with_their_code_and_the_lines_between_them_are_as_thick_as_the_uses_are_many_and_change_with_the_code()
    {
        var plan = FamilyCheck.Plan(Edit($"{{ {Report} }}", "The report uses it. It is the printer. Now an interface. That is less."));
        string Fill(string name, double t) => plan.Find(name)!.At(t).Fill.To;
        double first = End(plan, 1), second = End(plan, 2), before = plan.Steps[2] - 0.05, after = plan.Steps[3] - 0.05;
        Assert.Equal(("accent-soft", "head"), (Fill("class Report", first), Fill("class Printer", first)));
        Assert.Equal(("head", "accent-soft"), (Fill("class Report", second), Fill("class Printer", second)));
        // Four uses, then two of the interface and none of the printer.
        Assert.Equal("4 uses", FamilyCheck.Says(plan, "times Report Printer", first));
        Assert.Equal(("4 uses", 1.0, 0.0), (FamilyCheck.Says(plan, "count Report Printer", before), plan.Find("link Report Printer")!.At(before).Opacity, plan.Find("link Report IOutput")!.At(before).Opacity));
        Assert.Equal(("2 uses", 0.0, 1.0), (FamilyCheck.Says(plan, "count Report IOutput", after), plan.Find("link Report Printer")!.At(after).Opacity, plan.Find("link Report IOutput")!.At(after).Opacity));
        Assert.True(plan.Find("link Report Printer")!.At(before).Thick > plan.Find("link Report IOutput")!.At(after).Thick + 2);
        Assert.Equal((0.0, 1.0), (plan.Find("class IOutput")!.At(before).Opacity, plan.Find("class IOutput")!.At(after).Opacity));
        Assert.Equal(1, plan.Find("link Printer IOutput kind")!.At(after).Opacity);
        Assert.Equal(("2 uses", "implements"), (FamilyCheck.Says(plan, "times Report IOutput", plan.End), FamilyCheck.Says(plan, "times Printer IOutput", plan.End)));
        // Each thing changes when its own line is typed, not when the whole change is over; and each class is lit while it is typed.
        double First(Func<double, bool> when) => Enumerable.Range(0, 400).Select(i => plan.Steps[2] + i * 0.05).First(when);
        double comes = First(t => plan.Find("class IOutput")!.At(t).Opacity > 0.9);
        Assert.True(comes < First(t => plan.Find("link Printer IOutput kind")!.At(t).Opacity > 0.9) - 0.5);
        // The printer was lit by the step before; it is lit again when its own line comes.
        double report = First(t => Fill("class Report", t) == "accent-soft"), output = First(t => Fill("class IOutput", t) == "accent-soft");
        Assert.True(report < output && Fill("class Printer", output + 0.05) == "head" && Fill("class Printer", after) == "accent-soft", $"{report} {output}");
    }

    [Fact]
    public void Tests_get_their_marks_and_the_lines_they_never_ran_are_shown()
    {
        var plan = FamilyCheck.Plan(Edit("""
            { "name": "Price.java", "covered": "4,7", "testFirst": true, "code": "public class Price {\n    // The price.\n    public int of(int price, boolean member) {\n        if (member) {\n            return price - price / 10;\n        }\n        return price;\n    }\n}",
              "tests": [ { "name": "A guest", "result": ["fail", "pass"], "seconds": 0.012 }, { "name": "A member", "result": "skip" }, { "name": "Zero", "seconds": 1.25 } ],
              "steps": [ { "run": true }, { "run": true }, { "run": true } ] }
            """, "One. Two. Three. Four."));
        Assert.Equal("not run yet", FamilyCheck.Says(plan, "tests say", 0));
        Assert.Equal("1 passed, 1 failed, 1 skipped", FamilyCheck.Says(plan, "tests say", End(plan, 1)));
        Assert.Equal("2 passed, 1 skipped", FamilyCheck.Says(plan, "tests say", End(plan, 2)));
        Assert.Equal(("✗ Failing", "2 Passing", "3 Tidied up"), (FamilyCheck.Says(plan, "phase 1", End(plan, 1)), FamilyCheck.Says(plan, "phase 2", End(plan, 1)), FamilyCheck.Says(plan, "phase 3", End(plan, 1))));
        Assert.Equal(("✓ Passing", "✓ Tidied up"), (FamilyCheck.Says(plan, "phase 2", plan.End), FamilyCheck.Says(plan, "phase 3", plan.End)));
        Assert.Equal(("12 ms", "skipped", "1.25 s"), (FamilyCheck.Says(plan, "time 1", 99), FamilyCheck.Says(plan, "time 2", 99), FamilyCheck.Says(plan, "time 3", 99)));
        // Lines 4 and 7 ran, 5 did not; the others do nothing. They are marked when the tests have run for the last time.
        Assert.Equal("The tests ran 2 of 3 lines (67 %)", FamilyCheck.Says(plan, "covered", plan.End));
        Assert.Equal(new[] { "ran 4", "never ran 5", "ran 7" }, FamilyCheck.Seen(plan, plan.End).Where(n => n.Contains("ran ")).OrderBy(n => n[^1]));
        Assert.DoesNotContain(FamilyCheck.Seen(plan, End(plan, 2)), n => n.Contains("ran "));
    }

    [Fact]
    public void Who_changed_each_run_of_lines_last_stands_beside_its_first_line_with_the_date()
    {
        var plan = FamilyCheck.Plan(Edit("""
            { "name": "average.py", "code": "def average(marks):\n    total = 0\n    for m in marks:\n        total += m\n    return total / len(marks)",
              "authors": [ { "lines": "1-3,5", "by": "Asha", "date": "3 Dec" }, { "lines": "4", "by": "Ravi" } ], "steps": [ { "line": 4 }, { "type": { "line": 4, "text": "        # each mark" } } ] }
            """, "One. Two. Three."));
        Assert.Equal(new[] { "author 1", "author 4", "author 5" }, plan.Sheet.Figures.Select(f => f.Name).Where(n => n.StartsWith("author", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(("Asha · 3 Dec", "Ravi", "Asha · 3 Dec"), (FamilyCheck.Says(plan, "author 1", 1), FamilyCheck.Says(plan, "author 4", 1), FamilyCheck.Says(plan, "author 5", 1)));
        // Level with its line, left of the numbers, and it goes down with the line when another comes in above it.
        double Down(string name, double t) => plan.Find(name)!.At(t).Y;
        double row = Down("author 5", 1) - Down("author 4", 1);
        Assert.Equal(row * 3, Down("author 4", 1) - Down("author 1", 1), 1);
        Assert.Equal(Down("line 4", 1), Down("author 4", 1), 1);
        Assert.True(plan.Find("author 4")!.At(1).X + plan.Find("author 4")!.At(1).W / 2 < plan.Find("number 4")!.At(1).X);
        Assert.Equal(row, Down("author 4", plan.End) - Down("author 4", 1), 1);
        Assert.Equal(0, Down("author 1", plan.End) - Down("author 1", 1), 1);
    }

    [Fact]
    public void What_a_block_makes_appears_when_the_block_is_read_and_a_file_goes_through_its_blocks_by_itself()
    {
        const string file = """ "name": "main.tf", "code": "resource \"network\" \"shop\" {\n  range = \"10.0.0.0/16\"\n}\n\nresource \"server\" \"web\" {\n  network = network.shop.id\n}" """;
        Assert.Equal(new[] { "1-3", "5-7" }, Walk($"{{ {file} }}").Steps.Select(s => s.Lines));
        var plan = FamilyCheck.Plan(Edit($"{{ {file} }}", "Here is a file. This is the network. And this is the server."));
        double Shown(string name, double t) => plan.Find(name)!.At(t).Opacity;
        Assert.Equal((0.0, 0.0), (Shown("resource shop", plan.Steps[0]), Shown("resource web", plan.Steps[0])));
        Assert.Equal((1.0, 0.0, 0.0), (Shown("resource shop", End(plan, 1)), Shown("resource web", End(plan, 1)), Shown("needs web shop", End(plan, 1))));
        Assert.Equal((1.0, 1.0, 1.0), (Shown("resource shop", plan.End + 1), Shown("resource web", plan.End + 1), Shown("needs web shop", plan.End + 1)));
        // Without steps, the classes that are asked for are gone through one by one, too.
        Assert.Equal(new[] { "1-1", "2-2" }.Select(x => x.Split('-')[0]), Walk("""{ "name": "a.cs", "panels": ["classes"], "code": "class A { B b; }\nclass B { }" }""").Steps.Select(s => s.Lines));
    }

    [Fact]
    public void A_name_in_the_code_is_underlined_when_it_is_said_and_an_everyday_word_only_when_it_is_written_as_code()
    {
        const string code = """{ "name": "a.cs", "code": "decimal orderTotal = Price(count);\nstring name = first;" }""";
        List<string> Named(string narration) => Spoken(Edit(code, narration), narration.Split(' ').Length * 0.4).Sheet.Figures.Where(f => f.Name.StartsWith("named ")).Select(f => f.Name[6..]).ToList();
        Assert.Equal(new[] { "orderTotal", "Price" }, Named("Now the order total is worked out from its price."));
        Assert.Empty(Named("The name comes first and nothing else."));
        Assert.Equal(new[] { "name" }, Named("Now the `name` comes in."));
        // It is there while it is said, under the word.
        var plan = Spoken(Edit(code, "One two three four five price."), 2.4);
        var line = plan.Find("named Price")!;
        double said = Enumerable.Range(0, 200).Select(i => i * 0.05).First(t => line.At(t).Opacity > 0.5);
        Assert.InRange(said, 1.2, 4);
        Assert.True(line.At(said + 3).Opacity < 0.1);
        // In a file that describes servers, what stands in quotes is a name as well; and the lines that are talked about come first.
        var servers = Spoken(Edit("""{ "name": "main.tf", "code": "resource \"server\" \"web\" {\n  network = network.shop.id\n}\n\nresource \"network\" \"shop\" {\n} # a network", "steps": [ { "lines": "5-6", "at": 0.5 } ] }""", "One two three four five six network."), 3.5);
        Assert.InRange(servers.Find("named network")!.At(3).Y - servers.Find("line 5")!.At(3).Y, 2, 24);
        // What stands behind # is no code there; and two strokes are a sign, not a comment, where # starts one.
        Assert.Equal("total=a//b", string.Concat(CodeReader.NamesIn(new CodeText { Name = "a.py" }, "total = a // b  # the total").Select(t => t.Text)));
    }

    [Fact]
    public void One_call_gives_what_each_class_makes_of_it()
    {
        string? Work(string code, string call, string name = "A.cs") => EditorVersus.Work(new EditorSide { Name = name, Code = code.Split('\n').ToList() }, call);
        Assert.Equal("1000", Work("class A\n{\n    public decimal Apply(decimal price)\n    {\n        return price;\n    }\n}", "discount.Apply(1000)"));
        Assert.Equal("900", Work("class A { public decimal Apply(decimal price) => price * 0.9m; }", "discount.Apply(1000)"));
        Assert.Equal("13", Work("class A { int Add(int a, int b) { return a * b + 1; } }", "x.Add(3, 4)", "A.java"));
        Assert.Equal("Hello Asha", Work("class A:\n    def greet(self, who):\n        return f\"Hello {who}\"", "a.greet(\"Asha\")", "a.py"));
        Assert.Equal("quack", Work("class Duck { say(): string { return 'quack'; } }", "animal.say()", "duck.ts"));
        Assert.Null(Work("class A { int F(int a) { int b = a; return b; } }", "x.F(3)", "A.java"));
        Assert.Null(Work("class A { public decimal Apply(decimal price) => price - rate; }", "d.Apply(5)"));

        const string two = """ "two": [ { "name": "A.cs", "code": "class A { public int Of(int n) => n + 1; }" }, { "name": "B.cs", "code": "class B { public int Of(int n) => Twice(n); }", "result": 8 } ] """;
        var plan = FamilyCheck.Plan(Edit($$"""{ "same": { "call": "x.Of(4)", {{two}} } }"""));
        Assert.Equal(("5", "8"), (FamilyCheck.Says(plan, "gives 1", plan.End), FamilyCheck.Says(plan, "gives 2", plan.End)));
        Assert.Equal(("", ""), (FamilyCheck.Says(plan, "gives 1", 0), FamilyCheck.Says(plan, "gives 2", plan.Steps[1])));
        FamilyCheck.Wrong(Edit($$"""{ "same": { "call": "x.Of(4)", {{two.Replace("\", \"result\": 8", "\"")}} } }"""), "what B.cs gives cannot be worked out");
        FamilyCheck.Wrong(Edit($$"""{ "same": { "call": "x.Of(4)", {{two.Replace("n + 1; }\"", "n + 1; }\", \"result\": 6")}} } }"""), "A.cs gives 5, not \"6\"");
        FamilyCheck.Wrong(Edit($$"""{ "same": { "call": "x.No(4)", {{two}} } }"""), "A.cs has no method \"No\"");
        FamilyCheck.Wrong(Edit("""{ "same": { "call": "x.Of", "two": [] } }"""), "is not a call");
    }

    // ------------------------------------------------------------------ problems, and what is said

    [Theory]
    [InlineData("""{ "name": "a.cs" }""", "it needs code")]
    [InlineData("""{ "code": "a();", "files": [ { "name": "b.cs", "code": "b();" } ] }""", "give \"files\" or \"code\", not both")]
    [InlineData("""{ "files": [ { "name": "a.cs", "code": "a();" }, { "name": "A.cs", "code": "b();" } ] }""", "two files are named")]
    [InlineData("""{ "files": [ { "name": "a.cs", "code": "a();" }, { "code": "b();" } ] }""", "file 2 needs a \"name\"")]
    [InlineData("""{ "code": "a();", "steps": [ { "line": 2 } ] }""", "line 2 is not in the code, which has 1 line then")]
    [InlineData("""{ "code": "a();", "steps": [ {} ] }""", "step 1 does nothing")]
    [InlineData("""{ "code": "a();", "steps": [ { "line": 1, "lines": "1" } ] }""", "give \"line\" or \"lines\", not both")]
    [InlineData("""{ "code": "a();", "steps": [ { "lines": "x" } ] }""", "are written \"4-6\"")]
    [InlineData("""{ "code": "a();", "steps": [ { "file": "b.cs" } ] }""", "there is no file \"b.cs\"")]
    [InlineData("""{ "code": "a();\n\nb();", "debug": true, "steps": [ { "line": 2 } ] }""", "line 2 has no code")]
    [InlineData("""{ "code": "a();\n// b", "steps": [ { "stop": 2 } ] }""", "would never be reached")]
    [InlineData("""{ "code": "int total = Sum();", "steps": [ { "line": 1, "values": { "totl": 3 } } ] }""", "did you mean \"total\"?")]
    [InlineData("""{ "code": "a();", "panels": ["wotch"] }""", "there is no panel \"wotch\"")]
    [InlineData("""{ "code": "a();", "panels": ["classes"] }""", "no class was found")]
    [InlineData("""{ "code": "a();", "panels": ["resources"] }""", "no resource was found")]
    [InlineData("""{ "code": "a();", "classes": ["A -->"] }""", "\"classes\": line 1: \"A -->\" could not be read")]
    [InlineData("""{ "code": "a();", "steps": [ { "run": true } ] }""", "and there are none")]
    [InlineData("""{ "code": "a();", "tests": [ { "name": "T", "result": "ok" } ] }""", "is pass, fail or skip")]
    [InlineData("""{ "code": "a();", "testFirst": true, "tests": [ { "name": "T" } ], "steps": [ { "run": true }, { "run": true } ] }""", "starts with a test that fails")]
    [InlineData("""{ "code": "a();", "testFirst": true, "tests": [ { "name": "T", "result": "fail" } ], "steps": [ { "run": true } ] }""", "twice or three times")]
    [InlineData("""{ "code": "a();", "covered": "1-3" }""", "are not lines of the code")]
    [InlineData("""{ "code": "a();", "folded": "2-3" }""", "are not lines of the code")]
    [InlineData("""{ "code": "a();", "authors": [ { "lines": "4", "by": "Asha" } ] }""", "are not lines of the code")]
    [InlineData("""{ "code": "a();\nb();", "steps": [ { "fold": "2" } ] }""", "two lines or more")]
    [InlineData("""{ "code": "a();\nb();", "steps": [ { "open": "1-2" } ] }""", "nothing is folded")]
    [InlineData("""{ "code": "a();", "steps": [ { "replace": { "lines": "1", "with": "a();" } } ] }""", "changes nothing")]
    [InlineData("""{ "code": "a();", "steps": [ { "type": { "line": 1, "text": "total();", "slip": "house" } } ] }""", "is like no word of the text")]
    [InlineData("""{ "code": "a();", "steps": [ { "error": { "line": 1, "text": "b", "message": "No b" } } ] }""", "has no \"b\" in it")]
    [InlineData("""{ "code": "a();", "steps": [ { "fix": "b" } ] }""", "there is no error to fix")]
    [InlineData("""{ "code": "a();", "steps": [ { "line": 1, "suggest": { "items": ["x", "y"], "pick": "z" } } ] }""", "is not one of the \"items\"")]
    [InlineData("""{ "code": "a();", "steps": [ { "answer": { "text": "Yes" } } ] }""", "no comment left to answer")]
    [InlineData("""{ "code": "a();", "steps": [ { "return": true } ] }""", "nothing to return from")]
    [InlineData("""{ "code": "a();", "steps": [ { "line": 1, "call": "b" } ] }""", "no method of that name was found")]
    [InlineData("""{ "name": "a.py", "code": "def b():\n    pass\nc()", "steps": [ { "line": 3, "call": "b" } ] }""", "line 3 does not call b")]
    [InlineData("""{ "code": "a();", "steps": [ { "line": 1, "throw": true } ] }""", "says what the error is")]
    [InlineData("""{ "name": "a.cs", "code": "class A { }", "steps": [ { "uses": "B" } ] }""", "there is no class \"B\" in a.cs; it has A")]
    [InlineData("""{ "name": "a.cs", "code": "class A { }\nclass B { }", "steps": [ { "uses": true } ] }""", "no class here uses another")]
    [InlineData("""{ "code": "a();", "resources": [ { "name": "web", "lines": "1", "needs": ["db"] } ] }""", "which is not one of the resources")]
    public void What_cannot_be_is_said_with_what_to_write(string part, string says) => FamilyCheck.Wrong(Edit(part), says);

    [Fact]
    public void A_line_that_runs_in_another_method_has_to_be_called_first() =>
        FamilyCheck.Wrong(Edit($$"""{ {{Checkout}}, "steps": [ { "line": 5, "call": "Order.Total" }, { "line": 14 } ] }"""), "line 14 is in Order.Discount, but Order.Total is what runs: call it first");

    [Fact]
    public void Half_of_it_would_show_the_wrong_thing_so_it_is_not_split()
    {
        var c = SceneEdits.Read($$"""{ "scenes": [ {{Edit($"{{ {Basket} }}", "One. Two. Three. Four. Five. Six.")}} ] }""");
        var ex = Assert.Throws<ArgumentException>(() => SceneEdits.Split(c, 1, 3, 5));
        Assert.Contains("Scene 1 is an editor scene, whose parts build on one another", ex.Message);
        Assert.Single(c["scenes"]!.AsArray());
    }

    [Fact]
    public void It_is_described_for_viewers_who_cannot_see_it()
    {
        string Said(string part) => SceneFamilies.Of(SceneKind.Editor)!.Describe(FamilyCheck.Read(Edit(part)).Scenes[0])!;
        Assert.Equal("A code editor shows Basket.cs. A debugger runs lines 3, 6 and 8. At the end total is 200 and item is Cable, 80. It prints: Total: 200.", Said($"{{ {Basket} }}"));
        Assert.Contains("An error, StockException: none left, goes up 2 calls until a handler takes it.", Said("{ " + Shop("") + " }"));
        Assert.Equal("The same call, a.Of(4), gives 5 with A.cs behind it and 8 with B.cs.",
            Said("""{ "same": { "call": "a.Of(4)", "two": [ { "name": "A.cs", "code": "class A { public int Of(int n) => n + 1; }" }, { "name": "B.cs", "code": "class B { public int Of(int n) => n * 2; }" } ] } }"""));
    }

    // ------------------------------------------------------------------ every view is drawn

    [Fact]
    public async Task Debugging_calling_and_failing_are_drawn_wide_and_upright() => await FamilyCheck.AllAsync(new[]
    {
        Edit($"{{ {Basket} }}", "The program stops here. The total is zero. Then the lamp. Then the cable. And the total is printed."),
        Edit($"{{ {Checkout}, {Paying} }}"),
        Edit("{ " + Shop(" (StockException error)") + " }"),
        Edit("""
            { "files": [ { "name": "main.py", "code": "from reader import read_age\n\ndef main():\n    age = read_age(\"ten\")\n    print(age)\n\nmain()" }, { "name": "reader.py", "code": "def read_age(text):\n    try:\n        return int(text)\n    except KeyError:\n        return 0" } ],
              "steps": [ { "line": 4, "call": "read_age", "values": { "text": "\"ten\"" } }, { "line": 3 }, { "throw": "ValueError: ten is no number" } ] }
            """),
    }, uprightToo: true);

    [Fact]
    public async Task Writing_testing_and_reviewing_are_drawn_wide_and_upright() => await FamilyCheck.AllAsync(new[]
    {
        Edit("""
            { "name": "TaskList.cs", "code": "public class TaskList\n{\n    private readonly List<Todo> tasks = new();\n}",
              "steps": [ { "type": { "line": 4, "text": "\n    public int Open()\n    {\n        return tasks.\n    }", "slip": true } }, { "line": 7, "suggest": { "items": ["Any", "Clear", "Count", "First"], "pick": "Count", "then": "(t => !t.Dane);" } },
                         { "error": { "line": 7, "text": "Dane", "message": "Todo has no member called Dane" } }, { "fix": "Done" } ] }
            """),
        Edit("""
            { "name": "Fare.cs", "testFirst": true, "covered": "3-4", "code": "public decimal Fare(int age)\n{\n    return 0;\n}", "tests": [ { "name": "A child goes free", "seconds": 0.004 }, { "name": "An adult pays 40", "result": ["fail", "pass"] } ],
              "steps": [ { "run": true, "note": "The test comes first" }, { "replace": { "lines": "3", "with": "    if (age < 5) return 0;\n    return 40;" } }, { "run": true }, { "replace": { "lines": "3-4", "with": "    bool child = age < 5;\n    return child ? 0 : 40;" }, "run": true } ] }
            """),
        Edit("""
            { "name": "average.py", "code": "def average(marks):\n    total = 0\n    for m in marks:\n        total += m\n    return total / len(marks)", "authors": [ { "lines": "1-3", "by": "Asha", "date": "3 Dec" }, { "lines": "4-5", "by": "Ravi", "date": "18 Nov" } ],
              "steps": [ { "comment": { "line": 5, "by": "Ravi", "text": "What happens when there are no marks? Dividing by zero stops the program." } }, { "replace": { "lines": "2", "with": "    if not marks:\n        return 0\n    total = 0" }, "answer": { "by": "Asha", "text": "Good point. It now gives 0 for an empty list." } } ] }
            """),
        Edit("""
            { "files": [ { "name": "stock.ts", "code": "export class Stock {\n  private items: Item[] = [];\n\n  add(item: Item): void {\n    this.items.push(item);\n  }\n}", "folded": "4-6" }, { "name": "item.ts", "code": "export interface Item {\n  name: string;\n  price: number;\n}" } ],
              "steps": [ { "open": "4-6" }, { "fold": "4-6" }, { "file": "item.ts", "lines": "2-3" }, { "lines": "all" } ] }
            """),
    }, uprightToo: true);

    [Fact]
    public async Task Classes_resources_long_files_and_one_call_with_two_classes_are_drawn_wide_and_upright() => await FamilyCheck.AllAsync(new[]
    {
        Edit($"{{ {Report} }}"),
        Edit("""
            { "files": [ { "name": "Discount.cs", "code": "public interface IDiscount\n{\n    decimal Apply(decimal price);\n}\n\npublic class NoDiscount : IDiscount\n{\n    public decimal Apply(decimal price) => price;\n}" }, { "name": "Order.cs", "code": "public class Order(IDiscount discount)\n{\n    public decimal Pay(decimal price) => discount.Apply(price);\n}" } ],
              "classes": [ "interface IDiscount", "Order --> IDiscount", "Order: Pay(price)", "NoDiscount ..|> IDiscount" ], "steps": [ { "lines": "1-4" }, { "lines": "6-9" }, { "file": "Order.cs", "line": 3 } ] }
            """),
        Edit("""
            { "name": "compose.yaml", "code": "services:\n  web:\n    image: page:1.0\n    depends_on:\n      - api\n  api:\n    image: api:1.0\n    environment:\n      STORE: db\n  db:\n    image: sql:16" }
            """),
        Edit("""
            { "name": "setup.txt", "code": "make web\n  small\nmake store\n  large", "steps": [ { "lines": "1-2" }, { "lines": "3-4" } ],
              "resources": [ { "name": "web", "kind": "server", "lines": "1-2", "needs": ["store"] }, { "name": "store", "kind": "bucket", "icon": "database", "lines": "3-4" } ] }
            """),
        Edit($$"""{ "name": "long.js", "code": "{{string.Join("\\n", Enumerable.Range(1, 60).Select(n => $"step{n}();"))}}", "steps": [ { "line": 50 }, { "lines": "3-9" } ] }"""),
        Edit("""{ "same": { "call": "discount.Apply(1000)", "two": [ { "name": "NoDiscount.cs", "code": "public class NoDiscount : IDiscount\n{\n    public decimal Apply(decimal price)\n    {\n        return price;\n    }\n}" }, { "name": "MemberDiscount.cs", "code": "public class MemberDiscount : IDiscount\n{\n    public decimal Apply(decimal price)\n    {\n        return price * 0.9m;\n    }\n}" } ] } }"""),
    }, uprightToo: true);
}
