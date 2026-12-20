using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Structure scenes: arrays, stacks, queues and linked lists step by step, sorts that run themselves, their checks,
/// their timing with the narration, and how they are drawn.
/// </summary>
public sealed class StructureTests
{
    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Structures",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes = scenes.ToList(),
    };

    private static Scene StructureScene(Structure st, string? narration = null) =>
        new() { Kind = SceneKind.Structure, Title = "Steps", Seconds = 3, Narration = narration, Structure = st };

    private static StructurePlan Plan(Structure st) => Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());

    private static Structure Cells(params string[] items) => new() { Items = items.ToList() };

    private static IEnumerable<string> Values(StructureState s) => s.Items.Select(x => x.Value);

    /// <summary>Every piece of text drawn, with where it is.</summary>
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

    /// <summary>The texts drawn at each of <paramref name="times"/>.</summary>
    private static List<List<(string Text, Rect Box)>> Drawn(VideoComposition c, params double[] times) => Sta(() =>
    {
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
        return times.Select(time => { r.Render(time); return Texts(r.LastDrawing!); }).ToList();
    });

    // ------------------------------------------------------------------ reading

    [Fact]
    public void Values_are_read_as_written_numbers_or_text()
    {
        const string json = """
            { "kind": "structure", "structure": { "type": "stack", "items": [2.50, "x", 7],
              "steps": [ { "push": 3 }, { "push": "y" } ] } }
            """;
        var scene = JsonSerializer.Deserialize<Scene>(json, VideoComposition.Json)!;
        Assert.Equal(StructureKind.Stack, scene.Structure!.Type);
        Assert.Equal(new[] { "2.50", "x", "7" }, scene.Structure.Items);
        Assert.Equal("3", scene.Structure.Steps[0].Push);
        Assert.Equal("y", scene.Structure.Steps[1].Push);
    }

    // ------------------------------------------------------------------ moves

    [Fact]
    public void An_array_swaps_sets_and_counts_and_its_items_keep_who_they_are()
    {
        var st = Cells("5", "2", "9");
        st.Steps.Add(new StructureStep { Compare = new() { 0, 1 } });
        st.Steps.Add(new StructureStep { Swap = new() { 0, 1 } });
        st.Steps.Add(new StructureStep { Set = new StructureValue { Index = 2, Value = "4" } });
        st.Steps.Add(new StructureStep { Done = new() { 0 }, Pointers = new() { ["i"] = 1 } });
        st.Steps.Add(new StructureStep { Pointers = new() { ["i"] = null }, Compare = new() { 2 } });
        var plan = Plan(st);
        Assert.Equal(new[] { StructureAction.Compare, StructureAction.Swap, StructureAction.Set, StructureAction.Show, StructureAction.Compare }, plan.Moves.Select(m => m.Action));
        var last = plan.Moves[^1].After;
        Assert.Equal(new[] { "2", "5", "4" }, Values(last));
        Assert.Equal(new[] { 1, 0, 2 }, last.Items.Select(x => x.Id));      // "2" was item 1, and is still
        Assert.Equal(2, last.Comparisons);                                // one cell against the value looked for counts too
        Assert.Equal(1, last.Swaps);
        Assert.Contains(1, last.Done);
        Assert.Equal(1, plan.Moves[3].After.Pointers["i"]);
        Assert.False(last.Pointers.ContainsKey("i"));
    }

    [Theory]
    [InlineData(SortKind.Bubble)]
    [InlineData(SortKind.Selection)]
    [InlineData(SortKind.Insertion)]
    [InlineData(SortKind.Quick)]
    public void Each_sort_ends_sorted_with_every_item_placed(SortKind sort)
    {
        var random = new Random(7);
        for (int round = 0; round < 20; round++)
        {
            var items = Enumerable.Range(0, random.Next(2, 10)).Select(_ => random.Next(0, 30).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var st = Cells(items);
            st.Sort = sort;
            Assert.Empty(Structures.Problems(st, "Scene 1"));
            var end = Plan(st).Moves[^1].After;
            Assert.Equal(items.Select(int.Parse).OrderBy(x => x), end.Items.Select(x => int.Parse(x.Value)));
            Assert.Equal(items.Length, end.Done.Count);
            Assert.Empty(end.Pointers);
        }
    }

    [Fact]
    public void Sorts_count_their_comparisons_and_swaps()
    {
        StructureState End(SortKind sort, params string[] items) { var st = Cells(items); st.Sort = sort; return Plan(st).Moves[^1].After; }
        var sorted = End(SortKind.Bubble, "1", "2", "3", "4");
        Assert.Equal((3, 0), (sorted.Comparisons, sorted.Swaps));            // one pass finds nothing to swap, and stops
        var selection = End(SortKind.Selection, "5", "2", "9", "1", "7", "3");
        Assert.Equal(15, selection.Comparisons);                             // always n(n - 1) / 2
        var reversed = End(SortKind.Insertion, "4", "3", "2", "1");
        Assert.Equal((6, 6), (reversed.Comparisons, reversed.Swaps));
        // Text is sorted as text, numbers as numbers.
        Assert.Equal(new[] { "2", "10", "33" }, Values(End(SortKind.Quick, "33", "10", "2")));
        Assert.Equal(new[] { "apple", "fig", "kiwi" }, Values(End(SortKind.Insertion, "kiwi", "apple", "fig")));
    }

    [Fact]
    public void A_stack_is_last_in_first_out_and_a_queue_first_in_first_out()
    {
        var stack = new Structure { Type = StructureKind.Stack };
        foreach (var v in new[] { "4", "7", "1" }) stack.Steps.Add(new StructureStep { Push = v });
        stack.Steps.Add(new StructureStep { Pop = true });
        var s = Plan(stack);
        Assert.Equal(new[] { "4", "7" }, Values(s.Moves[^1].After));
        Assert.Equal(StructureAction.Pop, s.Moves[^1].Action);
        Assert.Equal("1", s.Moves[^1].Before.Items.Single(x => x.Id == s.Moves[^1].Ids[0]).Value);

        var queue = new Structure { Type = StructureKind.Queue, Items = { "A", "B" } };
        queue.Steps.Add(new StructureStep { Enqueue = "C" });
        queue.Steps.Add(new StructureStep { Dequeue = true });
        Assert.Equal(new[] { "B", "C" }, Values(Plan(queue).Moves[^1].After));
    }

    [Fact]
    public void A_list_changes_one_arrow_at_a_time()
    {
        var list = new Structure { Type = StructureKind.List, Items = { "10", "20", "30" } };
        list.Steps.Add(new StructureStep { Insert = new StructureValue { Index = 1, Value = "15" } });
        var plan = Plan(list);
        Assert.Equal(new[] { StructureAction.Insert, StructureAction.Link }, plan.Moves.Select(m => m.Action));
        int added = plan.Moves[0].Ids[0];
        // First the new node points on to 20 while 10 still points past it; then 10 points to it.
        Assert.Equal(1, plan.Moves[0].After.Next[added]);
        Assert.Equal(1, plan.Moves[0].After.Next[0]);
        Assert.Equal(added, plan.Moves[1].After.Next[0]);

        list.Steps.Add(new StructureStep { Delete = 2 });     // 20
        plan = Plan(list);
        Assert.Equal(new[] { StructureAction.Insert, StructureAction.Link, StructureAction.Link, StructureAction.Delete }, plan.Moves.Select(m => m.Action));
        Assert.Equal(2, plan.Moves[2].After.Next[added]);    // 15 skips 20 and points to 30, 20 still there
        Assert.Contains(plan.Moves[2].After.Items, x => x.Value == "20");
        Assert.Equal(new[] { "10", "15", "30" }, Values(plan.Moves[3].After));
    }

    [Fact]
    public void A_list_reverses_one_arrow_at_a_time_then_settles()
    {
        var list = new Structure { Type = StructureKind.List, Items = { "10", "20", "30", "40" } };
        list.Steps.Add(new StructureStep { Reverse = true });
        var plan = Plan(list);
        Assert.Equal(Enumerable.Repeat(StructureAction.Flip, 4).Append(StructureAction.Settle), plan.Moves.Select(m => m.Action));
        // After the second flip: 20 points back to 10, prev and curr on 10 and 20, the nodes not yet moved.
        var two = plan.Moves[1].After;
        Assert.Equal(0, two.Next[1]);
        Assert.Equal((0, 1), (two.Pointers["prev"], two.Pointers["curr"]));
        Assert.Equal(new[] { "10", "20", "30", "40" }, Values(two));
        var end = plan.Moves[^1].After;
        Assert.Equal(new[] { "40", "30", "20", "10" }, Values(end));
        Assert.Equal(3, end.Head);
        Assert.Equal(-1, end.Next[0]);
        Assert.False(end.Pointers.ContainsKey("curr"));
        // The moves follow one another.
        for (int k = 1; k < plan.Moves.Count; k++) Assert.True(plan.Moves[k].Start >= plan.Moves[k - 1].End - 1e-9);
    }

    // ------------------------------------------------------------------ checks

    [Fact]
    public void A_structure_scene_is_checked_before_rendering()
    {
        string Problems(Scene s) => string.Join("\n", Video(s).Validate());
        var good = Cells("1", "2");
        good.Steps.Add(new StructureStep { Swap = new() { 0, 1 } });
        Assert.Empty(Video(StructureScene(good)).Validate());
        Assert.Contains("a structure scene needs \"structure\"", Problems(new Scene { Kind = SceneKind.Structure, Seconds = 2 }));
        Assert.Contains("\"structure\" belongs to structure scenes", Problems(new Scene { Kind = SceneKind.Card, Title = "x", Structure = good }));

        string One(Structure st) => string.Join("\n", Structures.Problems(st, "Scene 1"));
        var far = Cells("1", "2", "3");
        far.Steps.Add(new StructureStep { Compare = new() { 0, 7 } });
        Assert.Contains("step 1: \"compare\" names place 7, but there are places 0 to 2", One(far));
        var three = Cells("1", "2", "3");
        three.Steps.Add(new StructureStep { Swap = new() { 0, 1, 2 } });
        Assert.Contains("\"swap\" names two places", One(three));
        var both = Cells("1", "2");
        both.Steps.Add(new StructureStep { Swap = new() { 0, 1 }, Delete = 0 });
        Assert.Contains("one change at a time", One(both));
        var idle = Cells("1");
        idle.Steps.Add(new StructureStep());
        Assert.Contains("it does nothing", One(idle));
        var empty = new Structure { Type = StructureKind.Stack };
        empty.Steps.Add(new StructureStep { Pop = true });
        Assert.Contains("\"pop\" on an empty stack", One(empty));
        var wrongKind = Cells("1");
        wrongKind.Steps.Add(new StructureStep { Push = "2" });
        Assert.Contains("\"push\" is for stacks", One(wrongKind));
        var sortedStack = new Structure { Type = StructureKind.Stack, Items = { "2", "1" }, Sort = SortKind.Bubble };
        Assert.Contains("\"sort\" is for arrays", One(sortedStack));
        var both2 = Cells("2", "1");
        both2.Sort = SortKind.Quick;
        both2.Steps.Add(new StructureStep { Done = new() { 0 } });
        Assert.Contains("takes no \"steps\"", One(both2));
        var words = Cells("a", "b");
        words.Bars = true;
        Assert.Contains("\"bars\" needs every item to be a number", One(words));
        Assert.Contains("too long for a cell", One(Cells("a very long value")));
        Assert.Contains("up to 16 items", One(Cells(Enumerable.Range(0, 17).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray())));
        // A later step is checked against the structure as earlier steps left it.
        var shrinking = new Structure { Type = StructureKind.List, Items = { "1", "2" } };
        shrinking.Steps.Add(new StructureStep { Delete = 1 });
        shrinking.Steps.Add(new StructureStep { Mark = new() { 1 } });
        Assert.Contains("step 2: \"mark\" names place 1, but there are places 0 to 0", One(shrinking));
    }

    [Fact]
    public void Steps_come_with_their_sentences_and_the_scene_waits_for_them()
    {
        const string said = "Here are three numbers. Compare the first two. Now swap them.";
        var st = Cells("5", "2", "9");
        st.Steps.Add(new StructureStep { Compare = new() { 0, 1 } });
        st.Steps.Add(new StructureStep { Swap = new() { 0, 1 } });
        var t = new CompositionTimeline(Video(StructureScene(st, said)));
        var plan = t.Lesson(0)!.Structure!;
        var named = Cells("5", "2", "9");
        named.Steps.Add(new StructureStep { Compare = new() { 0, 1 }, At = new Moment { Word = "Compare" } });
        named.Steps.Add(new StructureStep { Swap = new() { 0, 1 }, At = new Moment { Word = "Now" } });
        var byWords = new CompositionTimeline(Video(StructureScene(named, said))).Lesson(0)!.Structure!;
        Assert.Equal(byWords.Moves[0].Start, plan.Moves[0].Start, 3);
        Assert.Equal(byWords.Moves[1].Start, plan.Moves[1].Start, 3);
        Assert.True(plan.Moves[0].Start > 0.5);
        Assert.True(t.Lengths[0] >= plan.Last + 1.2);

        // A sort runs from the second sentence, a comparison each "speed" seconds, and the scene lasts for all of it.
        var sorting = Cells("4", "3", "2", "1");
        sorting.Sort = SortKind.Bubble;
        sorting.Speed = 0.4;
        var st2 = new CompositionTimeline(Video(StructureScene(sorting, "Four numbers. Watch them sort.")));
        var sortPlan = st2.Lesson(0)!.Structure!;
        Assert.Equal(0.4, sortPlan.Moves.First(m => m.Action == StructureAction.Compare).Seconds, 6);
        Assert.True(st2.Lengths[0] >= sortPlan.Last + 1.2);
    }

    [Fact]
    public void A_long_sort_and_a_crowded_row_are_noted()
    {
        var slow = Cells(Enumerable.Range(0, 14).Select(i => (14 - i).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        slow.Sort = SortKind.Bubble;
        var notes = string.Join("\n", ContentChecks.StructureNotes(Video(StructureScene(slow))).Select(n => n.Text));
        Assert.Contains("the bubble sort of 14 items takes", notes);
        Assert.Contains("14 items in a row make small cells", notes);
        var quick = Cells("3", "1", "2");
        quick.Sort = SortKind.Insertion;
        Assert.Empty(ContentChecks.StructureNotes(Video(StructureScene(quick))));
    }

    // ------------------------------------------------------------------ drawing

    [Fact]
    public void A_swap_arcs_one_value_over_and_the_other_under()
    {
        var st = Cells("9", "1", "5");
        st.Indexes = false;   // so that "1" is only the value
        st.Steps.Add(new StructureStep { Swap = new() { 0, 1 }, At = new Moment { Seconds = 1 } });
        var c = Video(StructureScene(st));
        var frames = Drawn(c, 0.9, 1 + Structures.SwapSeconds / 2, 1 + Structures.SwapSeconds + 0.3);
        Rect Box(List<(string Text, Rect Box)> f, string v) => f.First(x => x.Text == v).Box;
        double row = Box(frames[0], "5").Y;
        Assert.True(Box(frames[0], "9").X < Box(frames[0], "1").X);
        // Half way: one above the row, the other below it, both between their places.
        var up = Box(frames[1], "9");
        var down = Box(frames[1], "1");
        Assert.True(Math.Min(up.Y, down.Y) < row - 20 && Math.Max(up.Y, down.Y) > row + 20, $"{up.Y} {down.Y} {row}");
        Assert.True(Box(frames[2], "1").X < Box(frames[2], "9").X);
        Assert.True(Math.Abs(row - Box(frames[2], "9").Y) < 3, "back on the row");
    }

    [Fact]
    public void Pointers_slide_and_share_a_label_where_they_meet()
    {
        var st = Cells("2", "5", "8", "12");
        st.Steps.Add(new StructureStep { Pointers = new() { ["low"] = 0, ["high"] = 3 }, At = new Moment { Seconds = 0.6 } });
        st.Steps.Add(new StructureStep { Pointers = new() { ["low"] = 3 }, At = new Moment { Seconds = 2 } });
        var frames = Drawn(Video(StructureScene(st)), 1.5, 3.5);
        Assert.Contains(frames[0], x => x.Text == "low");
        Assert.Contains(frames[0], x => x.Text == "high");
        Assert.Contains(frames[1], x => x.Text == "high, low");
        Assert.DoesNotContain(frames[1], x => x.Text == "low");
    }

    [Fact]
    public void A_sorted_array_is_shaded_and_a_reversed_list_reads_backwards()
    {
        var st = Cells("3", "1", "2");
        st.Sort = SortKind.Insertion;
        st.Speed = 0.3;
        var c = Video(StructureScene(st));
        double end = new CompositionTimeline(c).Lengths[0] - 0.1;
        var pixels = Sta(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false, GridPictures = false };
            return r.Render(end);
        });
        int green = 0;
        for (int i = 0; i < pixels.Length; i += 4) if (pixels[i + 2] < 30 && pixels[i + 1] is > 160 and < 185 && pixels[i] < 50) green++;
        Assert.True(green > 3000, $"three cells shaded as placed: {green}");

        var list = new Structure { Type = StructureKind.List, Items = { "10", "20", "30" } };
        list.Steps.Add(new StructureStep { Reverse = true, At = new Moment { Seconds = 0.5 } });
        var lc = Video(StructureScene(list));
        var texts = Drawn(lc, new CompositionTimeline(lc).Lengths[0] - 0.1)[0];
        var order = texts.Where(x => x.Text is "10" or "20" or "30").OrderBy(x => x.Box.X).Select(x => x.Text);
        Assert.Equal(new[] { "30", "20", "10" }, order);
        Assert.Contains(texts, x => x.Text == "head");
    }
}
