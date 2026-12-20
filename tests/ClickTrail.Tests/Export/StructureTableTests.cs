using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Tables that fill cell by cell, call trees, set diagrams and maps: their working, checks and drawing.</summary>
public sealed class StructureTableTests
{
    private static StructurePlan Plan(Structure st) => Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());

    private static string One(Structure st) => string.Join("\n", Structures.Problems(st, "Scene 1"));

    private static Structure With(Structure st, params StructureStep[] steps) { st.Steps.AddRange(steps); return st; }

    private static string Cell(StructureState s, Structure st, int row, int column) => s.Items[row * Structures.TableShape(st).Columns.Count + column].Value;

    // ------------------------------------------------------------------ tables

    [Fact]
    public void A_table_solves_the_longest_common_subsequence_cell_by_cell()
    {
        var st = new Structure { Type = StructureKind.Table, Solve = SolveKind.Lcs, Texts = new() { "ABCBDAB", "BDCABA" } };
        Assert.Empty(One(st));
        var (rows, columns) = Structures.TableShape(st);
        Assert.Equal(new[] { "", "A", "B", "C", "B", "D", "A", "B" }, rows);
        Assert.Equal(new[] { "", "B", "D", "C", "A", "B", "A" }, columns);
        var plan = Plan(st);
        Assert.Equal("0", Cell(plan.First, st, 0, 3));
        Assert.Equal("", Cell(plan.First, st, 1, 1));
        Assert.Equal(7 * 6, plan.Moves.Count(m => m.Action == StructureAction.Fill));
        var first = plan.Moves[0];
        Assert.Equal("A and B differ: the larger of the cell above (0) and the cell to the left (0) = 0", first.After.Detail);
        Assert.Equal(new[] { 1 * 7 + 1, 0 * 7 + 1, 1 * 7 + 0 }, first.Ids);     // the cell, then the cells it comes from
        var end = plan.Moves[^1];
        Assert.Equal(StructureAction.Show, end.Action);
        Assert.Equal("4", Cell(end.After, st, 7, 6));
        Assert.Equal("the longest common subsequence is \"BCBA\": 4 letters", end.After.Detail);
        Assert.Contains(7 * 7 + 6, end.After.Lit);
        Assert.True(end.Seconds >= 2.4, "the answer stays long enough to read");
        Assert.Equal(Structures.SolveSeconds, first.Seconds, 6);
    }

    [Fact]
    public void A_table_solves_edit_distance_fibonacci_and_factorial()
    {
        var edit = new Structure { Type = StructureKind.Table, Solve = SolveKind.Edit, Texts = new() { "kitten", "sitting" } };
        var editEnd = Plan(edit).Moves[^1].After;
        Assert.Equal("\"kitten\" becomes \"sitting\" in 3 changes", editEnd.Detail);
        Assert.Contains(0, editEnd.Lit);                                  // the way back reaches the first cell
        Assert.Equal("3", Cell(editEnd, edit, 6, 7));
        Assert.Contains(Plan(edit).Moves, m => m.After.Detail == "k and s differ: 1 + the smallest of the three cells before (0, 1, 1) = 1");

        var fib = new Structure { Type = StructureKind.Table, Solve = SolveKind.Fibonacci, N = 10 };
        var fibPlan = Plan(fib);
        Assert.Equal("F(10) = 55", fibPlan.Moves[^1].After.Detail);
        Assert.Contains(fibPlan.Moves, m => m.After.Detail == "F(5) = F(4) + F(3) = 3 + 2 = 5");
        Assert.Equal(new[] { "0", "1", "1", "2", "3", "5", "8", "13", "21", "34", "55" }, fibPlan.Moves[^1].After.Items.Select(x => x.Value));

        var fact = new Structure { Type = StructureKind.Table, Solve = SolveKind.Factorial, N = 5 };
        var factPlan = Plan(fact);
        Assert.Equal("5! = 120", factPlan.Moves[^1].After.Detail);
        Assert.Contains(factPlan.Moves, m => m.After.Detail == "4! = 4 × 3! = 4 × 6 = 24");
    }

    [Fact]
    public void A_table_fills_the_cells_it_is_given()
    {
        const string json = """
            { "type": "table", "rows": ["a", "b"], "columns": ["x", "y"], "cells": [[1, null], [2.50, "z"]],
              "steps": [ { "fill": { "row": 0, "column": 1, "value": 3, "from": [[0, 0], [1, 0]] } } ] }
            """;
        var st = JsonSerializer.Deserialize<Structure>(json, VideoComposition.Json)!;
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal(new[] { "1", "", "2.50", "z" }, plan.First.Items.Select(x => x.Value));
        Assert.Equal(new[] { 1, 0, 2 }, plan.Moves[0].Ids);
        Assert.Equal("3", Cell(plan.Moves[0].After, st, 0, 1));

        Assert.Contains("\"fill\" names row 2, column 0, but the table has rows 0 to 1 and columns 0 to 1",
            One(With(new Structure { Type = StructureKind.Table, Rows = new() { "a", "b" }, Columns = new() { "x", "y" } }, new StructureStep { Fill = new TableFill { Row = 2, Value = "1" } })));
        Assert.Contains("a table needs \"rows\" and \"columns\"", One(new Structure { Type = StructureKind.Table }));
        Assert.Contains("\"fill\" is for tables", One(With(new Structure { Items = { "1" } }, new StructureStep { Fill = new TableFill { Value = "1" } })));
        Assert.Contains("\"lcs\" needs \"texts\"", One(new Structure { Type = StructureKind.Table, Solve = SolveKind.Lcs }));
        Assert.Contains("\"n\" is for \"solve\": \"fibonacci\" or \"factorial\"", One(new Structure { Type = StructureKind.Table, Rows = new() { "a" }, Columns = new() { "b" }, N = 3 }));
        Assert.Contains("\"solve\" is for tables, call trees and graphs", One(new Structure { Items = { "1" }, Solve = SolveKind.Fibonacci, N = 3 }));
    }

    // ------------------------------------------------------------------ call trees

    [Fact]
    public void A_call_tree_makes_every_call_and_passes_answers_up()
    {
        var st = new Structure { Type = StructureKind.Calls, Solve = SolveKind.Fibonacci, N = 5 };
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal(15, plan.Moves.Count(m => m.Action == StructureAction.Call));
        Assert.Equal(15, plan.Moves.Count(m => m.Action == StructureAction.Return));
        Assert.Equal("fib(5) = 5, after 15 calls", plan.Moves[^1].After.Detail);
        Assert.Equal("call fib(5)", plan.Moves[0].After.Detail);
        Assert.Equal("fib(5) calls fib(4)", plan.Moves[1].After.Detail);
        Assert.Contains(plan.Moves, m => m.After.Detail == "fib(2) = fib(1) + fib(0) = 1 + 0 = 1");
        var end = plan.Moves[^1].After;
        Assert.Equal(-1, end.Head);                                          // nothing under way at the end
        int root = end.Items[0].Id;
        Assert.Equal("5", end.Results[root]);
        Assert.Equal(-1, end.Callers[root]);
        Assert.Equal(2, end.Callers.Count(c => c.Value == root));            // fib(5) calls fib(4) and fib(3)
        // While fib(1) runs under fib(2), the calls under way are fib(5), fib(4), fib(3), fib(2), fib(1).
        var deep = plan.Moves.First(m => m.Action == StructureAction.Call && m.After.Items[^1].Value == "fib(1)").After;
        var path = new List<string>();
        for (int id = deep.Head; id >= 0; id = deep.Callers[id]) path.Insert(0, deep.Items.First(x => x.Id == id).Value);
        Assert.Equal(new[] { "fib(5)", "fib(4)", "fib(3)", "fib(2)", "fib(1)" }, path);

        var memo = new Structure { Type = StructureKind.Calls, Solve = SolveKind.Fibonacci, N = 6, Memo = true };
        var memoEnd = Plan(memo).Moves[^1].After;
        Assert.Equal("fib(6) = 8, after 11 calls", memoEnd.Detail);
        Assert.Equal(4, memoEnd.Remembered.Count);
        Assert.Contains(Plan(memo).Moves, m => m.After.Detail == "fib(2) was worked out before: 1");

        var fact = new Structure { Type = StructureKind.Calls, Solve = SolveKind.Factorial, N = 4 };
        Assert.Equal("fact(4) = 24, after 4 calls", Plan(fact).Moves[^1].After.Detail);
        Assert.Contains(Plan(fact).Moves, m => m.After.Detail == "fact(3) = 3 × fact(2) = 3 × 2 = 6");
    }

    [Fact]
    public void A_call_tree_is_checked()
    {
        Assert.Contains("fib(8) makes 67 calls, too many to draw", One(new Structure { Type = StructureKind.Calls, Solve = SolveKind.Fibonacci, N = 8 }));
        Assert.Empty(One(new Structure { Type = StructureKind.Calls, Solve = SolveKind.Fibonacci, N = 8, Memo = true }));
        Assert.Contains("\"memo\" is for a call tree that solves \"fibonacci\"", One(new Structure { Type = StructureKind.Table, Solve = SolveKind.Factorial, N = 3, Memo = true }));
        Assert.Contains("\"lcs\" is solved in a table", One(new Structure { Type = StructureKind.Calls, Solve = SolveKind.Lcs, Texts = new() { "a", "b" } }));
        Assert.Contains("\"return\" with no call under way", One(With(new Structure { Type = StructureKind.Calls }, new StructureStep { Return = "1" })));
        Assert.Contains("the first call has returned already",
            One(With(new Structure { Type = StructureKind.Calls }, new StructureStep { Call = "f(1)" }, new StructureStep { Return = "1" }, new StructureStep { Call = "g()" })));
        Assert.Contains("a call tree takes no \"items\"", One(new Structure { Type = StructureKind.Calls, Items = { "f" } }));
        // Calls and returns written out by hand.
        var hand = With(new Structure { Type = StructureKind.Calls },
            new StructureStep { Call = "sum(2)" }, new StructureStep { Call = "sum(1)" }, new StructureStep { Return = "1" }, new StructureStep { Return = "3" });
        Assert.Empty(One(hand));
        var plan = Plan(hand);
        Assert.Equal("sum(2) calls sum(1)", plan.Moves[1].After.Detail);
        Assert.Equal("sum(1) returns 1", plan.Moves[2].After.Detail);
        Assert.Equal(plan.Moves[0].After.Items[0].Id, plan.Moves[2].After.Head);
    }

    // ------------------------------------------------------------------ sets and maps

    [Fact]
    public void Set_regions_are_worked_out_from_their_names()
    {
        var names = new[] { "A", "B" };
        Assert.True(Structures.TryRegions(names, "A & B", out int both, out string shown, out _));
        Assert.Equal(1 << 3, both);
        Assert.Equal("A ∩ B", shown);
        Assert.True(Structures.TryRegions(names, "A|B", out int either, out _, out _));
        Assert.Equal((1 << 1) | (1 << 2) | (1 << 3), either);
        Assert.True(Structures.TryRegions(names, "A ^ B", out int one, out string xor, out _));
        Assert.Equal((1 << 1) | (1 << 2), one);
        Assert.Equal("A △ B", xor);
        var three = new[] { "Cats", "Pets", "Black" };
        Assert.True(Structures.TryRegions(three, "(Cats ∪ Black) − Pets", out int mixed, out string words, out _));
        Assert.Equal("(Cats ∪ Black) ∖ Pets", words);
        Assert.Equal((1 << 0b001) | (1 << 0b100) | (1 << 0b101), mixed);
        Assert.False(Structures.TryRegions(names, "A & C", out _, out _, out var unknown));
        Assert.Equal("\"light\" names \"C\", but the sets are A and B.", unknown);
        Assert.False(Structures.TryRegions(names, "A & & B", out _, out _, out var broken));
        Assert.Contains("could not be read", broken);

        var st = With(new Structure
        {
            Type = StructureKind.Sets,
            Sets = new() { new StructureSet { Name = "A", Items = { "1", "2", "3" } }, new StructureSet { Name = "B", Items = { "3", "4" } } },
        }, new StructureStep { Light = "A - B" }, new StructureStep { Note = "The rest stays lit." }, new StructureStep { Light = "B - A & A" });
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal("A ∖ B = { 1, 2 }", plan.Moves[0].After.Detail);
        Assert.Equal(2, plan.Moves[1].After.Lit.Count);
        Assert.Equal("B ∖ A ∩ A = { }", plan.Moves[2].After.Detail);
        Assert.Contains("a set diagram shows two or three \"sets\"", One(new Structure { Type = StructureKind.Sets, Sets = new() { new StructureSet { Name = "A" } } }));
    }

    [Fact]
    public void A_map_puts_gets_and_takes_out_pairs()
    {
        var st = With(new Structure
        {
            Type = StructureKind.Map, Name = "ages",
            Pairs = new() { new StructurePair { Key = "ann", Value = "31" }, new StructurePair { Key = "bo", Value = "7" } },
        }, new StructureStep { Put = new StructurePair { Key = "cy", Value = "45" } }, new StructureStep { Get = "bo" },
            new StructureStep { Put = new StructurePair { Key = "ann", Value = "32" } }, new StructureStep { Get = "zed" }, new StructureStep { Remove = "bo" });
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal(new[] { StructureAction.Insert, StructureAction.Show, StructureAction.Set, StructureAction.Show, StructureAction.Delete }, plan.Moves.Select(m => m.Action));
        Assert.Equal(new[] { "ages[\"cy\"] = 45: a new pair", "ages[\"bo\"] is 7", "ages[\"ann\"] changes from 31 to 32", "\"zed\" is not a key in ages", "\"bo\" and its value are taken out" },
            plan.Moves.Select(m => m.After.Detail));
        var end = plan.Moves[^1].After;
        Assert.Equal(new[] { "ann", "cy" }, end.Items.Select(x => end.Keys[x.Id]));
        Assert.Equal(new[] { "32", "45" }, end.Items.Select(x => x.Value));
        Assert.Contains("the key \"ann\" is in the map twice", One(new Structure
        {
            Type = StructureKind.Map, Pairs = new() { new StructurePair { Key = "ann", Value = "1" }, new StructurePair { Key = "ann", Value = "2" } },
        }));
        Assert.Contains("the key \"x\" is not in the map", One(With(new Structure { Type = StructureKind.Map }, new StructureStep { Remove = "x" })));
        Assert.Contains("\"light\" is not for a map", One(With(new Structure { Type = StructureKind.Map }, new StructureStep { Light = "A" })));
    }

    [Fact]
    public void A_long_solve_is_noted()
    {
        Scene Scene(Structure st) => new() { Kind = SceneKind.Structure, Seconds = 2, Structure = st };
        var video = new VideoComposition { Title = "x", Scenes = { Scene(new Structure { Type = StructureKind.Table, Solve = SolveKind.Lcs, Texts = new() { "ABCDEFGHIJK", "ABCDEFGHIJKLM" } }) } };
        Assert.Contains(ContentChecks.StructureNotes(video), n => n.Text.Contains("solving \"lcs\" takes"));
        video.Scenes[0] = Scene(new Structure { Type = StructureKind.Table, Solve = SolveKind.Fibonacci, N = 6 });
        Assert.Empty(ContentChecks.StructureNotes(video));
    }

    // ------------------------------------------------------------------ drawing

    private static List<(string Text, Rect Box)> Drawn(Structure st, Func<CompositionTimeline, double> at)
    {
        var c = new VideoComposition
        {
            Title = "Tables",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Structure, Seconds = 2, Structure = st } },
        };
        Assert.Empty(c.Validate());
        var found = new List<(string, Rect)>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at(t));
            void Walk(Drawing drawing, Matrix m)
            {
                switch (drawing)
                {
                    case DrawingGroup g:
                        var inner = g.Transform is { } x ? x.Value * m : m;
                        foreach (var child in g.Children) Walk(child, inner);
                        break;
                    case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                        var box = text.Bounds;
                        box.Transform(m);
                        found.Add((new string(chars.ToArray()).Trim(), box));
                        break;
                }
            }
            Walk(r.LastDrawing!, Matrix.Identity);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return found;
    }

    [Fact]
    public void Tables_call_trees_sets_and_maps_are_drawn_where_they_belong()
    {
        var table = Drawn(new Structure { Type = StructureKind.Table, Solve = SolveKind.Fibonacci, N = 4 }, t => t.Lengths[0] - 0.05);
        Assert.Contains(table, x => x.Text == "F(n)");
        Assert.Contains(table, x => x.Text == "F(4) = 3");
        var three = table.Where(x => x.Text == "3").OrderByDescending(x => x.Box.Y).First();   // the value, under the label "3"
        var four = table.First(x => x.Text == "4");
        Assert.True(four.Box.Bottom < three.Box.Y && Math.Abs((four.Box.X + four.Box.Width / 2) - (three.Box.X + three.Box.Width / 2)) < 3, "the column's label over its cell");

        var calls = Drawn(new Structure { Type = StructureKind.Calls, Solve = SolveKind.Factorial, N = 3 }, t => 0.05 + t.Lesson(0)!.Structure!.Moves[2].Start + 0.7 * t.Lesson(0)!.Structure!.Moves[2].Seconds);
        Assert.Contains(calls, x => x.Text == "call stack");
        var tree = calls.Where(x => x.Text.StartsWith("fact(")).ToList();
        Assert.True(tree.Count(x => x.Text == "fact(1)") == 2, "fact(1) in the tree and on the call stack");
        var stackTop = calls.Where(x => x.Text.StartsWith("fact(")).OrderByDescending(x => x.Box.X).Take(3).OrderBy(x => x.Box.Y).First();
        Assert.Equal("fact(1)", stackTop.Text);

        var sets = Drawn(With(new Structure
        {
            Type = StructureKind.Sets,
            Sets = new() { new StructureSet { Name = "A", Items = { "1", "2" } }, new StructureSet { Name = "B", Items = { "2", "3" } } },
        }, new StructureStep { Light = "A & B" }), t => t.Lengths[0] - 0.05);
        Rect At(List<(string Text, Rect Box)> f, string v) => f.First(x => x.Text == v).Box;
        Assert.True(At(sets, "1").X < At(sets, "2").X && At(sets, "2").X < At(sets, "3").X, "A's own item, the shared one, B's own");
        Assert.Contains(sets, x => x.Text == "A ∩ B = { 2 }");

        var map = Drawn(new Structure { Type = StructureKind.Map, Pairs = new() { new StructurePair { Key = "ann", Value = "31" } } }, _ => 1);
        Assert.True(At(map, "ann").X < At(map, "31").X && Math.Abs(At(map, "ann").Bottom - At(map, "31").Bottom) < 3);
    }
}
