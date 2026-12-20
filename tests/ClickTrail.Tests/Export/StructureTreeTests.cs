using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Hash tables, heaps and search trees: their moves, their working, their checks and how they are drawn.</summary>
public sealed class StructureTreeTests
{
    private static StructurePlan Plan(Structure st) => Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());

    private static string One(Structure st) => string.Join("\n", Structures.Problems(st, "Scene 1"));

    private static Structure Make(StructureKind kind, params object[] items) =>
        new() { Type = kind, Items = items.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)!).ToList() };

    private static Structure With(Structure st, params StructureStep[] steps) { st.Steps.AddRange(steps); return st; }

    private static IEnumerable<string> Values(StructureState s) => s.Items.Select(x => x.Value);

    private static string ValueOf(StructureState s, int id) => s.Items.First(x => x.Id == id).Value;

    /// <summary>How much taller each node's right side is than its left.</summary>
    private static int Height(StructureState s, int id) => id < 0 ? 0 : 1 + Math.Max(Height(s, s.Links[id].Left), Height(s, s.Links[id].Right));

    // ------------------------------------------------------------------ hash tables

    [Fact]
    public void A_key_is_hashed_with_its_working_shown()
    {
        Assert.Equal(4, Structures.HashOf("cat", 7, out var cat));
        Assert.Equal("\"cat\": 99 + 97 + 116 = 312, and 312 mod 7 = 4", cat);
        Assert.Equal(1, Structures.HashOf("22", 7, out var number));
        Assert.Equal("22 mod 7 = 1", number);
        Assert.Equal(4, Structures.HashOf("-3", 7, out _));
        Assert.Equal(0, Structures.HashOf("banana", 7, out var longer));   // 609 = 87 × 7
        Assert.Equal("\"banana\": its letter codes add up to 609, and 609 mod 7 = 0", longer);
    }

    [Fact]
    public void A_chained_table_hashes_then_looks_along_the_chain()
    {
        var st = With(Make(StructureKind.Hash, 15, "cat"), new StructureStep { Add = "22" }, new StructureStep { Find = "22" }, new StructureStep { Remove = "15" });
        Assert.Empty(One(st));
        var plan = Plan(st);
        var first = plan.First;
        Assert.Equal(1, first.Buckets[first.Items.Single(x => x.Value == "15").Id]);
        Assert.Equal(4, first.Buckets[first.Items.Single(x => x.Value == "cat").Id]);
        // Add 22: the hash, a look at 15 in bucket 1, then 22 joins the chain after it.
        Assert.Equal(new[] { StructureAction.Hash, StructureAction.Compare, StructureAction.Insert }, plan.Moves.Take(3).Select(m => m.Action));
        Assert.Equal("22 mod 7 = 1", plan.Moves[0].After.Detail);
        Assert.Equal(1, plan.Moves[0].After.Slot);
        var added = plan.Moves[2].After;
        Assert.Equal(new[] { "15", "cat", "22" }, Values(added));
        Assert.Equal(1, added.Buckets[added.Items.Single(x => x.Value == "22").Id]);
        Assert.Contains("joins its chain", added.Detail);
        // Find 22: past 15, found.
        Assert.Equal(new[] { StructureAction.Hash, StructureAction.Compare, StructureAction.Show }, plan.Moves.Skip(3).Take(3).Select(m => m.Action));
        Assert.Equal("found 22 in bucket 1", plan.Moves[5].After.Detail);
        // Remove 15: found first, then taken out.
        Assert.Equal(StructureAction.Delete, plan.Moves[^1].Action);
        Assert.Equal(new[] { "cat", "22" }, Values(plan.Moves[^1].After));
        Assert.Equal(4, plan.Moves[^1].After.Comparisons);
    }

    [Fact]
    public void Linear_probing_takes_the_next_place_and_marks_keys_taken_out()
    {
        var st = Make(StructureKind.Hash, 14, 21, 3);
        st.Probe = ProbeKind.Linear;
        With(st, new StructureStep { Add = "28" }, new StructureStep { Remove = "21" }, new StructureStep { Find = "28" }, new StructureStep { Add = "35" });
        Assert.Empty(One(st));
        var plan = Plan(st);
        int Place(StructureState s, string v) => s.Buckets[s.Items.Single(x => x.Value == v && !s.Gone.Contains(x.Id)).Id];
        Assert.Equal(1, Place(plan.First, "21"));                       // 21 mod 7 = 0, taken by 14
        var end = plan.Moves[^1].After;
        Assert.Equal(2, Place(end, "28"));                              // 0 and 1 taken
        // 21 is marked, not gone: finding 28 looks on past it, and 35 (mod 7 = 0) takes its place.
        Assert.Contains(plan.Moves, m => m.After.Detail == "place 1 held a key that was taken out: look on");
        Assert.Contains(plan.Moves, m => m.After.Detail == "found 28 in place 2");
        Assert.Equal(1, Place(end, "35"));
        Assert.DoesNotContain(end.Items, x => x.Value == "21");
        Assert.Empty(end.Gone);

        var full = Make(StructureKind.Hash, 0, 1);
        full.Buckets = 2;
        full.Probe = ProbeKind.Linear;
        Assert.Contains("the table is full", One(With(full, new StructureStep { Add = "2" })));
    }

    [Fact]
    public void A_hash_table_is_checked()
    {
        Assert.Contains("\"cat\" is in the table twice", One(Make(StructureKind.Hash, "cat", "cat")));
        Assert.Contains("\"buckets\" is 2 to 13", One(new Structure { Type = StructureKind.Hash, Buckets = 20 }));
        Assert.Contains("\"buckets\" is for hash tables", One(new Structure { Type = StructureKind.Array, Items = { "1" }, Buckets = 5 }));
        Assert.Contains("\"cat\" is in the table already", One(With(Make(StructureKind.Hash, "cat"), new StructureStep { Add = "cat" })));
        Assert.Contains("\"dog\" is not in the table, so it cannot be taken out", One(With(Make(StructureKind.Hash, "cat"), new StructureStep { Remove = "dog" })));
        Assert.Contains("\"swap\" is not for a hash table", One(With(Make(StructureKind.Hash, "cat"), new StructureStep { Swap = new() { 0, 1 } })));
        Assert.Contains("\"add\", \"find\" and \"remove\" are for search trees and hash tables", One(With(Make(StructureKind.Array, 1), new StructureStep { Add = "2" })));
        // Not found is something to show, not a mistake.
        Assert.Empty(One(With(Make(StructureKind.Hash, "cat"), new StructureStep { Find = "dog" })));
    }

    // ------------------------------------------------------------------ heaps

    [Fact]
    public void A_heap_builds_pushes_and_pops_in_order()
    {
        var st = With(Make(StructureKind.Heap, 9, 4, 7, 1, 8, 2), new StructureStep { Build = true }, new StructureStep { Push = "3" }, new StructureStep { Pop = true });
        Assert.Empty(One(st));
        var plan = Plan(st);
        var built = plan.Moves.Last(m => m.Start < plan.Moves.First(x => x.Action == StructureAction.Push).Start).After;
        Assert.Equal(new[] { "1", "4", "2", "9", "8", "7" }, Values(built));
        Assert.Equal(7, built.Comparisons);
        Assert.Equal(4, built.Swaps);
        var end = plan.Moves[^1].After;
        Assert.Equal(new[] { "2", "4", "3", "9", "8", "7" }, Values(end));
        Assert.Equal((11, 5), (end.Comparisons, end.Swaps));
        var pop = plan.Moves.Single(m => m.Action == StructureAction.Pop);
        Assert.Equal("1 leaves the top, and the last item, 3, takes its place", pop.After.Detail);
        Assert.True(Structures.IsHeap(st, end.Items));

        // A max-heap keeps the largest at the top; random pushes and pops keep heap order and give values largest first.
        var random = new Random(3);
        for (int round = 0; round < 10; round++)
        {
            var max = new Structure { Type = StructureKind.Heap, Order = HeapOrder.Max };
            var pushed = Enumerable.Range(0, 8).Select(_ => random.Next(0, 50)).ToList();
            foreach (var v in pushed) max.Steps.Add(new StructureStep { Push = v.ToString(CultureInfo.InvariantCulture) });
            for (int k = 0; k < 4; k++) max.Steps.Add(new StructureStep { Pop = true });
            Assert.Empty(One(max));
            var maxPlan = Plan(max);
            var popped = maxPlan.Moves.Where(m => m.Action == StructureAction.Pop).Select(m => int.Parse(ValueOf(m.Before, m.Ids[0]), CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(pushed.OrderByDescending(x => x).Take(4), popped);
            Assert.True(Structures.IsHeap(max, maxPlan.Moves[^1].After.Items));
        }
    }

    [Fact]
    public void A_heap_is_checked()
    {
        Assert.Contains("not in min-heap order yet", One(With(Make(StructureKind.Heap, 5, 1), new StructureStep { Push = "3" })));
        Assert.Contains("\"pop\" on an empty heap", One(With(new Structure { Type = StructureKind.Heap }, new StructureStep { Pop = true })));
        Assert.Contains("\"build\" is for heaps", One(With(Make(StructureKind.Array, 1), new StructureStep { Build = true })));
        Assert.Contains("\"order\" is for heaps", One(new Structure { Type = StructureKind.Array, Items = { "1" }, Order = HeapOrder.Max }));
        Assert.Contains("give it a step of its own", One(With(Make(StructureKind.Heap, 1, 2), new StructureStep { Push = "3", Mark = new() { 0 } })));
        // Swaps and marks by place are a heap's own steps too.
        Assert.Empty(One(With(Make(StructureKind.Heap, 1, 2), new StructureStep { Swap = new() { 0, 1 } })));
    }

    // ------------------------------------------------------------------ search trees

    [Fact]
    public void A_tree_walks_down_to_add_find_and_remove()
    {
        var st = With(Make(StructureKind.Tree, 50, 30, 70, 20, 40, 60, 80),
            new StructureStep { Add = "45" }, new StructureStep { Find = "65" }, new StructureStep { Remove = "30" });
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal(new[] { "20", "30", "40", "50", "60", "70", "80" }, Values(plan.First));   // drawn in order, left to right
        Assert.Equal("50", ValueOf(plan.First, plan.First.Head));
        // Add 45: 50, 30, 40, then in as 40's right child.
        var add = plan.Moves.Take(4).ToList();
        Assert.Equal(new[] { "45 is smaller than 50: go left", "45 is bigger than 30: go right", "45 is bigger than 40: go right", "45 goes in as the right child of 40" },
            add.Select(m => m.After.Detail));
        var grown = add[^1].After;
        int forty = grown.Items.Single(x => x.Value == "40").Id;
        Assert.Equal("45", ValueOf(grown, grown.Links[forty].Right));
        // Find 65: not there.
        Assert.Contains(plan.Moves, m => m.After.Detail == "65 is not in the tree");
        // Remove 30 (two children): 40 is the smallest on its right and takes its place; 45 moves up.
        var set = plan.Moves.Single(m => m.Action == StructureAction.Set);
        Assert.Equal("40 takes the place of 30", set.After.Detail);
        var end = plan.Moves[^1].After;
        Assert.Equal(new[] { "20", "40", "45", "50", "60", "70", "80" }, Values(end));
        int newForty = end.Items.Single(x => x.Value == "40").Id;
        Assert.Equal(set.Ids[0], newForty);                                   // the node kept, its value changed
        Assert.Equal("45", ValueOf(end, end.Links[newForty].Right));
    }

    [Fact]
    public void A_tree_turns_left_and_right()
    {
        var st = With(Make(StructureKind.Tree, 50, 30, 70, 60, 80), new StructureStep { RotateLeft = "50" }, new StructureStep { RotateRight = "70" });
        var plan = Plan(st);
        var left = plan.Moves[0].After;
        Assert.Equal(StructureAction.Rotate, plan.Moves[0].Action);
        Assert.Equal("70", ValueOf(left, left.Head));
        int fifty = left.Items.Single(x => x.Value == "50").Id;
        Assert.Equal("60", ValueOf(left, left.Links[fifty].Right));        // 70's left child moves across to 50
        Assert.Equal("turn left at 50: 70 moves up", left.Detail);
        var back = plan.Moves[1].After;
        Assert.Equal("50", ValueOf(back, back.Head));
        Assert.Equal(Values(plan.First), Values(back));
        Assert.Contains("cannot turn left at \"30\": it has no right child", One(With(Make(StructureKind.Tree, 50, 30), new StructureStep { RotateLeft = "30" })));
    }

    [Fact]
    public void A_balanced_tree_stays_balanced_and_shows_each_turn()
    {
        var st = With(new Structure { Type = StructureKind.Tree, Balance = true, Items = { "10", "20" } },
            new StructureStep { Add = "30" }, new StructureStep { Add = "25" }, new StructureStep { Add = "28" });
        var plan = Plan(st);
        var turns = plan.Moves.Where(m => m.Action == StructureAction.Rotate).Select(m => m.After.Detail).ToList();
        Assert.Equal(new[]
        {
            "the right side of 10 is 2 levels taller: turn left at 10",
            "the left side of 30 is 2 levels taller, and 25 leans right: first turn left at 25",
            "now turn right at 30",
        }, turns);
        var end = plan.Moves[^1].After;
        Assert.Equal("20", ValueOf(end, end.Head));

        // Whatever is added and taken out, no node leans by more than one.
        var random = new Random(11);
        for (int round = 0; round < 10; round++)
        {
            var values = Enumerable.Range(1, 40).OrderBy(_ => random.Next()).Take(14).Select(v => v.ToString(CultureInfo.InvariantCulture)).ToList();
            var avl = new Structure { Type = StructureKind.Tree, Balance = true };
            foreach (var v in values) avl.Steps.Add(new StructureStep { Add = v });
            foreach (var v in values.Take(5)) avl.Steps.Add(new StructureStep { Remove = v });
            Assert.Empty(One(avl));
            var last = Plan(avl).Moves[^1].After;
            Assert.Equal(values.Skip(5).Select(int.Parse).OrderBy(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture)), Values(last));
            foreach (var item in last.Items)
                Assert.InRange(Height(last, last.Links[item.Id].Right) - Height(last, last.Links[item.Id].Left), -1, 1);
        }
    }

    [Fact]
    public void A_tree_is_checked()
    {
        var sorted = Enumerable.Range(1, 9).Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray();
        Assert.Contains("the tree is 9 levels deep, too deep to draw", One(Make(StructureKind.Tree, sorted)));
        var balanced = Make(StructureKind.Tree, sorted);
        balanced.Balance = true;
        Assert.Empty(One(balanced));
        Assert.Contains("\"5\" is in the tree twice", One(Make(StructureKind.Tree, 5, 5)));
        Assert.Contains("\"5\" is in the tree already", One(With(Make(StructureKind.Tree, 5), new StructureStep { Add = "5" })));
        Assert.Contains("\"6\" is not in the tree, so it cannot be taken out", One(With(Make(StructureKind.Tree, 5), new StructureStep { Remove = "6" })));
        Assert.Contains("\"balance\" is for search trees", One(new Structure { Type = StructureKind.Heap, Balance = true }));
        Assert.Contains("one change at a time", One(With(Make(StructureKind.Tree, 5), new StructureStep { Add = "6", Find = "5" })));
        // Text sorts as text.
        var words = With(Make(StructureKind.Tree, "kiwi", "apple"), new StructureStep { Add = "fig" });
        Assert.Equal(new[] { "apple", "fig", "kiwi" }, Values(Plan(words).Moves[^1].After));
        Assert.Contains(Plan(words).Moves, m => m.After.Detail == "\"fig\" comes before \"kiwi\": go left");
    }

    [Fact]
    public void Worked_moves_last_long_enough_to_read_and_speed_sets_them()
    {
        var st = With(Make(StructureKind.Tree, 50, 30), new StructureStep { Find = "30" });
        var plan = Plan(st);
        Assert.Equal(Structures.WorkedCompareSeconds, plan.Moves[0].Seconds, 6);
        st.Speed = 0.6;
        var quick = Plan(st);
        Assert.Equal(0.6, quick.Moves[0].Seconds, 6);
        Assert.Equal(plan.Moves[1].Seconds / 2, quick.Moves[1].Seconds, 6);
    }

    // ------------------------------------------------------------------ drawing

    private static List<(string Text, Rect Box)> Texts(Drawing d)
    {
        var found = new List<(string, Rect)>();
        void Walk(Drawing drawing, Matrix m)
        {
            switch (drawing)
            {
                case DrawingGroup g:
                    var inner = g.Transform is { } t ? t.Value * m : m;
                    foreach (var child in g.Children) Walk(child, inner);
                    break;
                case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                    var box = text.Bounds;
                    box.Transform(m);
                    found.Add((new string(chars.ToArray()).Trim(), box));
                    break;
            }
        }
        Walk(d, Matrix.Identity);
        return found;
    }

    private static List<(string Text, Rect Box)> Drawn(Structure st, double? at = null)
    {
        var c = new VideoComposition
        {
            Title = "Trees",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Structure, Seconds = 2, Structure = st } },
        };
        Assert.Empty(c.Validate());
        List<(string, Rect)> texts = new();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at ?? t.Lengths[0] - 0.05);
            texts = Texts(r.LastDrawing!);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return texts;
    }

    [Fact]
    public void A_tree_is_drawn_level_by_level_and_a_heap_twice()
    {
        var tree = Drawn(With(Make(StructureKind.Tree, 50, 30, 70), new StructureStep { Add = "20" }));
        Rect At(List<(string Text, Rect Box)> f, string v) => f.First(x => x.Text == v).Box;
        Assert.True(At(tree, "30").Y > At(tree, "50").Y + 20 && Math.Abs(At(tree, "30").Y - At(tree, "70").Y) < 2);
        Assert.True(At(tree, "20").Y > At(tree, "30").Y + 20 && At(tree, "20").X < At(tree, "30").X);
        Assert.Contains(tree, x => x.Text == "20 goes in as the left child of 30");

        var heap = Drawn(Make(StructureKind.Heap, 1, 4, 2));
        foreach (var v in new[] { "1", "4", "2" }) Assert.True(heap.Count(x => x.Text == v) >= 2, $"{v} in the tree and the array");
        var nodes = heap.Where(x => x.Text == "1").OrderBy(x => x.Box.Y).ToList();
        Assert.True(nodes[0].Box.Y < At(heap, "4").Y, "the top node above its children");

        var hash = Drawn(With(Make(StructureKind.Hash, 15), new StructureStep { Add = "22" }));
        Assert.True(At(hash, "22").X > At(hash, "15").X + 20 && Math.Abs(At(hash, "22").Y - At(hash, "15").Y) < 2, "22 chained after 15");
    }
}
