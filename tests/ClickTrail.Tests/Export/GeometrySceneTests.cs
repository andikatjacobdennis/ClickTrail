using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Geometry scenes: what is found, measured and refused, against cases worked out by hand, and how it is drawn.</summary>
public class GeometrySceneTests
{
    private static GeometryWork Work(params string[] steps) => new(steps);

    private static (double X, double Y) At(string point, params string[] steps)
    {
        var work = Work(steps);
        Assert.Empty(work.Problems);
        return (Math.Round(work.Points[point].X, 3), Math.Round(work.Points[point].Y, 3));
    }

    private static double Measure(string last, params string[] before)
    {
        var work = Work(before.Append(last).ToArray());
        Assert.Empty(work.Problems);
        return Math.Round(work.Items[^1].Value, 3);
    }

    // ------------------------------------------------------------------ points

    [Theory]
    [InlineData("M = midpoint of A B", 3, 0)]
    [InlineData("M = midpoint of BC", 4, 2)]
    [InlineData("M = point on A B at 0.25", 1.5, 0)]
    [InlineData("M = foot of C on A B", 2, 0)]
    [InlineData("M = foot of A on B C", 3, 3)]
    [InlineData("M = reflection of C in A B", 2, -4)]
    [InlineData("M = reflection of A in B", 12, 0)]
    [InlineData("M = rotation of B around A by 90", 0, 6)]
    [InlineData("M = centroid of A B C", 2.667, 1.333)]
    [InlineData("M = circumcentre of A B C", 3, 1)]
    [InlineData("M = orthocentre of A B C", 2, 2)]
    [InlineData("M = incentre of A B C", 2.408, 1.488)]
    [InlineData("M = intersection of A C and B (6, 0)", 0, 0, "is not known")]
    public void Points_are_found_from_other_points(string line, double x, double y, string? wrong = null)
    {
        string[] steps = { "A (0, 0); B (6, 0); C (2, 4)", line };
        if (wrong is null) Assert.Equal((x, y), At("M", steps));
        else Assert.NotEmpty(Work(steps).Problems);
    }

    [Fact]
    public void The_centre_inside_a_right_triangle_is_where_the_school_rule_puts_it()
    {
        // 3, 4, 5: the circle inside has radius 1.
        var work = Work("A (0, 0); B (4, 0); C (0, 3); triangle A B C", "k = incircle of A B C");
        Assert.Equal((1.0, 1.0, 1.0), (Math.Round(work.Items[^1].At[0].X, 6), Math.Round(work.Items[^1].At[0].Y, 6), Math.Round(work.Items[^1].Radius, 6)));
        // And the circle round it has the longest side as its diameter.
        work = Work("A (0, 0); B (4, 0); C (0, 3)", "k = circle through A B C");
        Assert.Equal((2.0, 1.5, 2.5), (Math.Round(work.Items[^1].At[0].X, 6), Math.Round(work.Items[^1].At[0].Y, 6), Math.Round(work.Items[^1].Radius, 6)));
    }

    [Fact]
    public void Two_circles_meet_at_two_points_the_upper_one_first()
    {
        // Radii 5 and 5, middles 6 apart: halfway, 4 up and 4 down.
        Assert.Equal((3.0, 4.0), At("P", "A (0, 0); B (6, 0); k = circle A radius 5; c = circle B radius 5; P, Q = intersection of k and c"));
        Assert.Equal((3.0, -4.0), At("Q", "A (0, 0); B (6, 0); k = circle A radius 5; c = circle B radius 5; P, Q = intersection of k and c"));
        Assert.Equal((3.0, -4.0), At("P", "A (0, 0); B (6, 0); k = circle A radius 5; c = circle B radius 5; P = lower intersection of k and c".Replace("P = lower intersection of k and c", "P = intersection of k and c lower")));
        // They touch: one point.
        Assert.Equal((2.0, 0.0), At("P", "A (0, 0); B (5, 0); k = circle A radius 2; c = circle B radius 3; P = intersection of k and c"));
    }

    [Fact]
    public void A_line_meets_a_circle_and_other_lines()
    {
        string[] round = { "M (0, 0); A (-9, 3); B (9, 3); k = circle M radius 5; g = line A B", "P, Q = intersection of g and k" };
        Assert.Equal((-4.0, 3.0), At("P", round));
        Assert.Equal((4.0, 3.0), At("Q", round));
        Assert.Equal((2.0, 2.0), At("X", "A (0, 0); B (4, 4); C (0, 4); D (4, 0); X = intersection of A B and C D"));
        // A tangent touches once.
        Assert.Equal((0.0, 5.0), At("P", "M (0, 0); A (-9, 5); B (9, 5); k = circle M radius 5; P = intersection of A B and k"));
    }

    [Fact]
    public void Tangents_touch_where_they_must()
    {
        // From (5, 0) to a circle with radius 3: the touching points are at x = 9/5, y = ±12/5, and both tangents are 4 long.
        string[] steps = { "M (0, 0); P (5, 0); k = circle M radius 3", "T, U = tangents to k from P" };
        Assert.Equal((1.8, 2.4), At("T", steps));
        Assert.Equal((1.8, -2.4), At("U", steps));
        Assert.Equal(4, Measure("length P T", steps));
        Assert.Equal(90, Measure("angle M T P", steps));
        // At a point of the circle it stands square on the radius.
        var work = Work("M (0, 0); k = circle M radius 5; P = point on k at 0; t = tangent to k at P");
        Assert.Empty(work.Problems);
        Assert.Equal(0, Math.Round((work.Items[^1].At[1] - work.Items[^1].At[0]).Dot(new GeoPoint(1, 0)), 9));
    }

    [Fact]
    public void Lines_stand_square_run_beside_and_halve()
    {
        GeoPoint Way(params string[] steps) { var w = Work(steps); Assert.Empty(w.Problems); return (w.Items[^1].At[1] - w.Items[^1].At[0]).Unit; }
        var ab = new GeoPoint(6, 2).Unit;
        const string given = "A (0, 0); B (6, 2); C (1, 5)";
        Assert.Equal(0, Way(given, "perpendicular to A B through C").Dot(ab), 9);
        Assert.Equal(0, Way(given, "perpendicular bisector of A B").Dot(ab), 9);
        Assert.Equal(1, Math.Abs(Way(given, "g = line A B; parallel to g through C").Dot(ab)), 9);
        // The bisector of a right angle leaves it at 45°.
        Assert.Equal(45, new GeoPoint(Way("A (4, 0); B (0, 0); C (0, 7)", "bisector of A B C").X, Way("A (4, 0); B (0, 0); C (0, 7)", "bisector of A B C").Y).Degrees, 6);
    }

    [Fact]
    public void Squares_and_regular_polygons_are_built_on_a_side()
    {
        Assert.Equal((4.0, 4.0), At("C", "A (0, 0); B (4, 0); C, D = square on A B"));
        Assert.Equal((0.0, 4.0), At("D", "A (0, 0); B (4, 0); C, D = square on A B"));
        Assert.Equal((2.0, 3.464), At("C", "A (0, 0); B (4, 0); C = regular 3 on A B"));
        // A regular hexagon with side 2 has the area 6·√3.
        Assert.Equal(10.392, Measure("area", "A (0, 0); B (2, 0); regular 6 on A B"));
    }

    // ------------------------------------------------------------------ measures

    [Theory]
    [InlineData("length A C", 5)]
    [InlineData("length B C", 4)]
    [InlineData("angle A B C", 90)]
    [InlineData("angle at A", 53.13)]
    [InlineData("angle at C", 36.87)]
    [InlineData("area of A B C", 6)]
    [InlineData("area", 6)]
    [InlineData("perimeter of A B C", 12)]
    public void A_right_triangle_measures_what_it_should(string line, double value) =>
        Assert.Equal(value, Math.Round(Measure(line, "A (0, 0); B (3, 0); C (3, 4); triangle A B C"), 2));

    [Fact]
    public void Circles_measure_what_they_should()
    {
        Assert.Equal(28.274, Measure("area k", "M (1, 1); k = circle M radius 3"));
        Assert.Equal(18.85, Math.Round(Measure("circumference k", "M (1, 1); k = circle M radius 3"), 2));
        Assert.Equal(5, Measure("radius k", "M (0, 0); A (3, 4); k = circle M through A"));
        // The order of the corners does not change an area.
        Assert.Equal(12, Measure("area of A D C B", "A (0, 0); B (4, 0); C (4, 3); D (0, 3)"));
    }

    [Fact]
    public void Measures_are_written_with_their_unit_and_the_videos_numbers()
    {
        var plan = Planned("""{ "unit": "cm", "steps": ["A (0, 0); B (5, 5); segment A B", "length A B; length A B as c = {}"] }""");
        Assert.Equal("7.07\u202Fcm", plan.Find("length words")!.Text);
        Assert.Equal("c = 7.07\u202Fcm", plan.Find("length c = {} words")!.Text);
        var scene = Scene("""{ "unit": "cm", "steps": ["A (0, 0); B (3000, 0); C (3000, 3000); triangle A B C", "area; angle at A"] }""");
        var there = (FigurePlan)SceneFamilies.Of(SceneKind.Geometry)!.Plan(scene, PlanInput.Silent with { Numbers = NumberStyle.Read("dot")! });
        Assert.Equal("Area of ABC = 4.500.000\u202Fcm²", there.Find("fact 1")!.Text);
        Assert.Equal("45°", there.Find("angle words")!.Text);
    }

    // ------------------------------------------------------------------ what cannot be

    [Theory]
    [InlineData("A (0, 0); B (9, 0); k = circle A radius 2; c = circle B radius 3; P = intersection of k and c", "do not meet: their middles are 9 apart, and their radii are 2 and 3, 5 together")]
    [InlineData("A (0, 0); B (1, 0); k = circle A radius 5; c = circle B radius 2; P = intersection of k and c", "one lies inside the other")]
    [InlineData("A (0, 0); B (4, 0); C (0, 2); D (4, 2); X = intersection of A B and C D", "are parallel: they do not meet")]
    [InlineData("M (0, 0); A (-5, 4); B (5, 4); k = circle M radius 3; P = intersection of A B and k", "passes k at a distance of 4")]
    [InlineData("A (0, 0); B (1, 0); C (4, -2); D (4, 2); g = segment A B; h = segment C D; X = intersection of g and h", "would meet at (4, 0)")]
    [InlineData("M (0, 0); P (1, 0); k = circle M radius 3; tangents to k from P", "inside the circle k: no tangent")]
    [InlineData("M (0, 0); P (5, 0); k = circle M radius 3; tangent to k at P", "is not on the circle k: it is 5 from its middle")]
    [InlineData("A (0, 0); B (1, 1); C (2, 2); circle through A B C", "lie on one line: no circle goes through all three")]
    [InlineData("A (0, 0); B (1, 1); C (2, 2); triangle A B C", "lie on one line: they make no triangle")]
    [InlineData("A (0, 0); B (4, 0); C (3, 3); right angle A B C", "is 71.57°, not a right angle")]
    [InlineData("A (0, 0); B (4, 0); C (0, 3); equal A B, A C", "AB is 4 and AC is 3: they are not equally long")]
    [InlineData("A (0, 0); B (4, 0); C (0, 3); D (4, 4); parallel A B, C D", "AB and CD are not parallel")]
    [InlineData("A (0, 0); B (0, 0); segment A B", "are the same place")]
    [InlineData("A (0, 0); segment A B", "there is no point B yet")]
    [InlineData("A (0, 0); A (1, 0)", "there is a point A already")]
    [InlineData("A (0, 0); B (1, 0); sgment A B", "did you mean \"segment\"?")]
    [InlineData("A (0, 0); B (1, 0); segment A B dahsed", "did you mean \"dashed\"?")]
    [InlineData("A (0, 0); B (1, 0); m = midpoint of A B", "points have capital letters: write M = …")]
    [InlineData("A (0, 0); B (1, 0); G = line A B", "capital letters are for points: call it g")]
    [InlineData("A (0, 0); B (1, 0); circle A radius 0", "more than 0")]
    [InlineData("A (0, 0); B (1, 0); A B", "say what is drawn first")]
    [InlineData("A (0, 0); parallel to g through A", "there is no g yet")]
    [InlineData("A (0, 0); B (4, 0); parallel to A B through A", "the parallel through it is the same line")]
    [InlineData("A (0, 0); B (4, 0); angle at B", "no polygon has the corner B")]
    [InlineData("A (0, 0); B (4, 0); k = circle A radius 1; k = circle B radius 1", "there is a k already")]
    public void What_cannot_be_is_said(string line, string says)
    {
        var problem = Assert.Single(Work(line).Problems);
        Assert.Contains(says, problem);
        Assert.StartsWith("step 1, \"", problem);
    }

    [Theory]
    [InlineData("""{ "steps": [] }""", "say what is drawn")]
    [InlineData("""{ "steps": ["A (0, 0); B (4, 0); segment A B"], "digits": 9 }""", "\"digits\" is 0 to 6")]
    [InlineData("""{ "steps": ["A (0, 0); B (4, 0); segment A B", { "at": 3 }] }""", "step 2 says nothing")]
    [InlineData("""{ "steps": ["A (0, 0); B (4, 0); segment A B", "light k"] }""", "nothing drawn that \"light k\" could show")]
    [InlineData("""{ "steps": ["A (0, 0) hidden"] }""", "say what is drawn")]
    public void Problems_of_the_scene_are_told(string geometry, string says)
    {
        FamilyCheck.Wrong(Text(geometry), geometry.Contains("hidden", StringComparison.Ordinal) ? "nothing of it is seen" : says);
    }

    // ------------------------------------------------------------------ how it is written

    [Fact]
    public void A_step_is_text_an_object_or_a_list_and_is_written_back_the_same_way()
    {
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "geometry", "geometry": { "steps": ["A (0, 0); B (3, 0)", { "draw": ["segment A B", "length A B"], "note": "It is 3 long", "at": 4 }, null] } } ] }""");
        var steps = c.Scenes[0].Geometry!.Steps;
        Assert.Equal(new[] { "A (0, 0); B (3, 0)", "segment A B; length A B" }, steps.Select(s => s.Draw).ToArray());
        Assert.Equal("It is 3 long", steps[1].Note);
        string written = c.ToJson();
        Assert.Contains("\"A (0, 0); B (3, 0)\"", written);
        Assert.Contains("\"note\": \"It is 3 long\"", written);
        Assert.Equal(steps.Count, VideoComposition.FromJson(written).Scenes[0].Geometry!.Steps.Count);
    }

    [Fact]
    public void The_drawing_is_described_in_words()
    {
        var says = SceneFamilies.Of(SceneKind.Geometry)!.Describe(Scene("""{ "unit": "cm", "steps": ["A (0, 0); B (3, 0); C (3, 4); triangle A B C", "M = midpoint of A C; right angle A B C; length A C; equal A M, M C"] }"""));
        Assert.Equal("A drawing with the points A, B and C, the triangle ABC, the midpoint M of AC and a right angle at B. AC is 5\u202Fcm long. AM and MC are equally long.", says);
    }

    // ------------------------------------------------------------------ how it is drawn

    [Fact]
    public void Things_are_drawn_in_order_and_the_newest_is_lit()
    {
        var plan = Planned("""{ "steps": ["A (0, 0); B (6, 0); segment A B", "k = circle A radius 4", "M = midpoint of A B"] }""");
        var (line, ring, middle) = (plan.Find("segment AB")!, plan.Find("k")!, plan.Find("point M")!);
        double one = plan.Steps[1] + 0.3;
        Assert.True(line.At(one).Drawn >= 1 && ring.At(one).Drawn is > 0 and < 1 && !middle.At(one).Seen);
        Assert.Equal(("ink", "accent"), (line.At(plan.Steps[1] + 1).Edge.To, ring.At(plan.Steps[1] + 1).Edge.To));
        Assert.Equal("ink", ring.At(plan.Steps[2] + 1).Edge.To);
        Assert.True(middle.At(plan.End).Seen);
    }

    [Fact]
    public void Words_are_never_on_a_line_or_on_each_other_when_there_is_room()
    {
        foreach (var (steps, tall) in new[] { ("A (0, 0); B (8, 0); C (2, 5); triangle A B C\", \"length A B; length B C; length A C; angle at A; angle at B; angle at C\", \"M = midpoint of A B; segment C M", false),
            ("A (0, 0); B (8, 0); C (2, 5); triangle A B C\", \"length A B; length B C; length A C; angle at A; angle at B; angle at C\", \"M = midpoint of A B; segment C M", true) })
        {
            var plan = Planned($$"""{ "steps": ["{{steps}}"] }""", tall);
            var words = plan.Sheet.Figures.Where(f => f.Name.EndsWith(" words", StringComparison.Ordinal)).ToList();
            Assert.Equal(10, words.Count);
            for (int i = 0; i < words.Count; i++)
                for (int j = i + 1; j < words.Count; j++)
                    Assert.False(Math.Abs(words[i].X - words[j].X) < (words[i].W + words[j].W) / 2 - 1 && Math.Abs(words[i].Y - words[j].Y) < (words[i].H + words[j].H) / 2 * 0.86 - 1, $"{words[i].Name} lies on {words[j].Name}");
        }
    }

    [Fact]
    public void Labels_find_the_free_place()
    {
        var spots = new LabelSpots(0, 0, 200, 200);
        spots.Line(0, 100, 200, 100);
        spots.Box(50, 80, 60, 24);
        // The first place is taken, the second lies on the line, the third is free.
        Assert.Equal((150.0, 60.0), spots.Place(new[] { (50.0, 80.0), (150.0, 100.0), (150.0, 60.0) }, 40, 24));
        // And now it is taken too.
        Assert.Equal(0, spots.Room(150, 60, 40, 24));
        // Off the sheet is no place; a faint line is better than a strong one.
        spots.Line(100, 0, 100, 200, faint: true);
        Assert.Equal((100.0, 160.0), spots.Place(new[] { (195.0, 160.0), (60.0, 100.0), (100.0, 160.0) }, 40, 24));
    }

    // ------------------------------------------------------------------ by hand

    [Fact]
    public void By_hand_each_word_is_written_after_its_line_and_one_thing_at_a_time()
    {
        var plan = Planned("""{ "steps": ["A (0, 0); B (6, 0); segment A B", "k = circle A radius 4; length A B"] }""", write: "chalk");
        var strokes = ByHand.Strokes(plan.Sheet);
        Assert.Equal(new[] { "point A words", "point B words", "segment AB", "k", "k words", "length words" }, strokes.Select(s => s.Figure.Name).ToArray());
        for (int k = 1; k < strokes.Count; k++) Assert.True(strokes[k].Start >= strokes[k - 1].End - 0.001, $"{strokes[k].Figure.Name} starts before {strokes[k - 1].Figure.Name} is done");
        Assert.Contains(plan.Sounds, s => s.Sound == "chalk");
        Assert.Contains(plan.Sounds, s => s.Sound == "scratch");
        Assert.Empty(Planned("""{ "steps": ["A (0, 0); B (6, 0); segment A B"] }""").Sounds);
        Assert.All(Planned("""{ "steps": ["A (0, 0); B (6, 0); segment A B"] }""", write: "pen").Sounds, s => Assert.Equal("marker", s.Sound));
    }

    [Theory]
    [InlineData("\"write\": \"type\",", "belongs to maths scenes")]
    [InlineData("\"board\": \"chalkboard\",", "what is it drawn with")]
    [InlineData("\"write\": \"feather\",", "\"write\" must be")]
    [InlineData("\"write\": \"chalk\", \"board\": \"slate\",", "\"board\" must be")]
    public void What_a_hand_needs_is_told(string settings, string says)
    {
        var c = VideoComposition.FromJson($$"""{ "scenes": [ { "kind": "geometry", {{settings}} "geometry": { "steps": ["A (0, 0); B (3, 0); segment A B"] } } ] }""");
        Assert.Contains(c.Validate(), p => p.Contains(says, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_scenes_a_hand_can_draw_take_a_board()
    {
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "Hello", "write": "chalk", "board": "chalkboard" } ] }""");
        Assert.Contains(c.Validate(), p => p.Contains("belong to scenes that a hand can draw: math, ", StringComparison.Ordinal));
        c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "geometry", "write": "chalk", "board": "chalkboard", "geometry": { "steps": ["A (0, 0); B (3, 0); segment A B"] } } ] }""");
        Assert.DoesNotContain(c.Validate(), p => p.Contains("board", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_view_is_calm_and_readable()
    {
        await FamilyCheck.AllAsync(new[]
        {
            Text("""{ "unit": "cm", "steps": ["A (0, 0); B (8, 0); C (2, 5); triangle A B C", { "draw": "length A B; length A C; length B C", "note": "Every side has its length" }, "angle at A; angle at B; angle at C", "M = midpoint of A B; segment C M; equal A M, M B", "area of A B C; perimeter"] }"""),
            Text("""{ "steps": ["A (0, 0); B (6, 0); segment A B", "k = circle A radius 4 faint; c = circle B radius 4 faint", "P, Q = intersection of k and c; g = line P Q", "M = intersection of g and A B; right angle P M B; equal A M, M B; length A M"] }"""),
            Text("""{ "grid": true, "steps": ["M (0, 0); k = circle M radius 3 filled; P (7, 1)", "T, U = tangents to k from P", "segment M T dashed; segment M U dashed; right angle M T P; right angle M U P", "equal P T, P U; radius k; length M P; circumference k"] }"""),
        }, uprightToo: true);
    }

    [Fact]
    public async Task By_hand_every_view_is_calm_and_readable()
    {
        await FamilyCheck.AllAsync(new[]
        {
            Text("""{ "steps": ["A (0, 0); B (8, 0); C (2, 5); triangle A B C", "angle at A; angle at B; angle at C; area"] }""", "\"write\": \"chalk\", \"board\": \"chalkboard\","),
            Text("""{ "steps": ["A (0, 0); B (8, 0); C (2, 5); triangle A B C", "bisector of A B C; length A B"] }""", "\"write\": \"brush\", \"title\": \"Halving an angle\","),
        }, uprightToo: true);
    }

    // ------------------------------------------------------------------ helpers

    private static string Text(string geometry, string more = "") => $$"""{ "kind": "geometry", {{more}} "geometry": {{geometry}} }""";
    private static Scene Scene(string geometry, string more = "") => FamilyCheck.Read(Text(geometry, more)).Scenes[0];

    private static FigurePlan Planned(string geometry, bool tall = false, string? write = null)
    {
        string scene = Text(geometry, write is null ? "" : $"\"write\": \"{write}\",");
        Assert.Empty(FamilyCheck.Problems(scene));
        return FamilyCheck.Plan(scene, tall);
    }
}
