using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Maps seen from above at an angle: ways round what is in the way, eight directions, buildings that rise, and steps in order.</summary>
public sealed class GameAboveTests
{
    private static readonly TimedWord[] None = Array.Empty<TimedWord>();

    /// <summary>A village ten cells square: grass, with a pond ("~") from row 2 to row 6 in column 4.</summary>
    private static Game Village(params GameStep[] steps) => new()
    {
        View = GameView.Above,
        Map = Enumerable.Range(0, 10).Select(r => r is >= 2 and <= 6 ? "####~#####" : "##########").ToList(),
        Key = new() { ["~"] = "3", ["H"] = "house", ["o"] = "gem" },
        Sprites =
        {
            ["villager"] = new GameSprite { Sheet = "sample:walker", At = new() { 1, 4 } },
            ["house"] = new GameSprite { Sheet = "sample:house", At = new() { 8, 8 } },
            ["gem"] = new GameSprite { Sheet = "sample:gem" },
        },
        Steps = steps.ToList(),
    };

    [Fact]
    public void The_samples_for_maps_seen_from_above_are_drawn()
    {
        var walker = GameSamples.SheetNamed("walker")!;
        Assert.Equal((16, 24), (walker.FrameWidth, walker.FrameHeight));
        for (int dir = 0; dir < 8; dir++)
        {
            Assert.True(walker.Art.AnyIn(0, dir * 24, 16, 24), $"standing, direction {dir}");
            for (int k = 0; k < 4; k++) Assert.True(walker.Art.AnyIn(k * 16, (8 + dir) * 24, 16, 24), $"walking, direction {dir}, frame {k}");
        }
        // Seen from the front it has eyes; from behind it has none.
        Assert.NotEqual(Pixels(walker.Art, 0, 2 * 24), Pixels(walker.Art, 0, 6 * 24));
        var house = GameSamples.SheetNamed("house")!;
        Assert.Equal(8, house.Foot);
        Assert.True(house.Art.AnyIn(0, 0, 32, 40));
        var ground = GameSamples.Ground();
        Assert.Equal(8 * 32, ground.Width);
        for (int n = 0; n < 8; n++) Assert.True(ground.AnyIn(n * 32, 12, 32, 20), $"ground tile {n + 1}");
        // The tree and the rock stand up out of their diamonds; flat ground does not.
        Assert.True(ground.AnyIn(5 * 32, 0, 32, 12));
        Assert.False(ground.AnyIn(0, 0, 32, 12));
    }

    private static uint[] Pixels(PixelArt art, int x, int y)
    {
        var list = new List<uint>();
        for (int j = 0; j < 24; j++) for (int i = 0; i < 16; i++) list.Add(art[x + i, y + j]);
        return list.ToArray();
    }

    [Fact]
    public void A_way_goes_round_what_is_in_the_way_and_never_cuts_a_corner()
    {
        bool[,] wall = new bool[6, 6];
        wall[2, 0] = wall[2, 1] = wall[2, 2] = true;
        bool Open(int c, int r) => !wall[c, r];
        var way = Games.Way(Open, (0, 0), (4, 0), 6, 6)!;
        Assert.Equal((4, 0), way[^1]);
        Assert.DoesNotContain(way, p => wall[p.C, p.R]);
        var all = new[] { (C: 0, R: 0) }.Concat(way).ToList();
        for (int k = 1; k < all.Count; k++)
        {
            var (a, b) = (all[k - 1], all[k]);
            Assert.True(Math.Abs(a.C - b.C) <= 1 && Math.Abs(a.R - b.R) <= 1, "one cell at a time");
            if (a.C != b.C && a.R != b.R) Assert.True(Open(b.C, a.R) && Open(a.C, b.R), "no corner cut");
        }
        Assert.Equal(8, way.Count);                                           // down round the end of the wall and back up
        wall[2, 3] = wall[2, 4] = wall[2, 5] = true;
        Assert.Null(Games.Way(Open, (0, 0), (4, 0), 6, 6));                  // walled off
        Assert.Empty(Games.Way(Open, (1, 1), (1, 1), 6, 6)!);

        // Directions on the screen: east first, then round clockwise.
        Assert.Equal(0, Games.DirectionOf(1, -1));
        Assert.Equal(1, Games.DirectionOf(1, 0));
        Assert.Equal(2, Games.DirectionOf(1, 1));
        Assert.Equal(3, Games.DirectionOf(0, 1));
        Assert.Equal(4, Games.DirectionOf(-1, 1));
        Assert.Equal(5, Games.DirectionOf(-1, 0));
        Assert.Equal(6, Games.DirectionOf(-1, -1));
        Assert.Equal(7, Games.DirectionOf(0, -1));
        // A sheet of five directions draws the western ones turned round.
        Assert.Equal((0, true), GamePlan.DirectionRow(4, 5));
        Assert.Equal((3, true), GamePlan.DirectionRow(5, 5));
        Assert.Equal((4, false), GamePlan.DirectionRow(6, 5));
        Assert.Equal((0, true), GamePlan.DirectionRow(3, 1));
    }

    [Fact]
    public void A_unit_walks_round_the_pond_and_a_house_rises_after_it()
    {
        var g = Village(new GameStep { Do = "walk", Cell = new() { 7, 4 } }, new GameStep { Do = "build", Sprite = "house" }, new GameStep { Do = "jump" });
        var plan = Games.Plan(g, None);
        Assert.Empty(plan.Notes);
        int villager = plan.Bodies.ToList().FindIndex(b => b.Name == "villager"), house = plan.Bodies.ToList().FindIndex(b => b.Name == "house");
        Assert.True(plan.Bodies[house].Building);
        var (walkStart, walkEnd) = plan.StepTimes[0];
        var end = plan.Pose(villager, walkEnd);
        Assert.Equal((7.5, 4.5), (end.X, end.Y));
        // Round the pond (column 4, rows 2 to 6): longer than straight across, and never in the water.
        Assert.True((walkEnd - walkStart) * Games.AboveSpeed > 6.5);
        for (double t = walkStart; t < walkEnd; t += 0.05)
        {
            var p = plan.Pose(villager, t);
            Assert.False((int)Math.Floor(p.X) == 4 && p.Y is >= 2 and < 7, $"in the pond at {t:0.00}: {p.X:0.00}, {p.Y:0.00}");
        }
        // Walking: a row of the walk for its direction, the frames turning over.
        var walk = GameSamples.SheetNamed("walker")!.Moves["walk"];
        var mid = plan.Pose(villager, (walkStart + walkEnd) / 2);
        Assert.InRange(mid.Row, walk.Row, walk.Row + 7);
        Assert.Contains(plan.Sounds, s => s.Sound == "step");
        // The house: not there until the walk is over, then it rises, eased, with its sound.
        var (built, risen) = plan.StepTimes[1];
        Assert.Equal(walkEnd, built, 3);
        Assert.False(plan.Pose(house, built - 0.1).Visible);
        double half = plan.Pose(house, built + Games.RiseSeconds / 2).Rise;
        Assert.InRange(half, 0.3, 0.7);
        Assert.Equal(1, plan.Pose(house, risen + 0.1).Rise, 3);
        Assert.Contains(plan.Sounds, s => s.Sound == "build" && Math.Abs(s.At - built) < 0.02);
        // The hop comes after, and lands where it rose.
        var (hop, landed) = plan.StepTimes[2];
        Assert.InRange(hop - risen, 0, 1.5 / GamePlan.Rate);                 // the next moment after
        Assert.True(plan.Pose(villager, hop + Games.HopSeconds / 2).Lift > 0.4);
        Assert.Equal(0, plan.Pose(villager, landed + 0.05).Lift, 3);

        // A step "together" starts with the one before; the house is built as the villager walks.
        g = Village(new GameStep { Do = "walk", Cell = new() { 7, 4 } }, new GameStep { Do = "build", Sprite = "house", Together = true });
        plan = Games.Plan(g, None);
        Assert.Equal(plan.StepTimes[0].Start, plan.StepTimes[1].Start, 3);
    }

    [Fact]
    public void A_unit_with_no_way_says_so_and_pickups_are_taken_on_the_way()
    {
        var g = Village(new GameStep { Do = "walk", Cell = new() { 4, 4 } });
        var plan = Games.Plan(g, None);
        Assert.Contains(plan.Notes, n => n.Contains("villager finds no way from [1, 4] to [4, 4] (step 1)"));

        g = Village(new GameStep { Do = "walk", Cell = new() { 1, 8 } });
        g.Map[6] = "#o##~#####";
        g.Score = true;
        plan = Games.Plan(g, None);
        Assert.Single(plan.Taken);
        Assert.Equal(10, plan.ScoreAt(plan.Last + 1));
    }

    [Fact]
    public void Maps_seen_from_above_are_checked()
    {
        string[] Problems(Action<Game> change)
        {
            var g = Village(new GameStep { Do = "walk", Cell = new() { 7, 4 } }, new GameStep { Do = "build", Sprite = "house" });
            change(g);
            var c = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Game, Seconds = 3, Game = g } } };
            return c.Validate().ToArray();
        }
        Assert.Empty(Problems(_ => { }));
        Assert.Contains(Problems(g => g.Steps[0].To = 3), p => p.Contains("seen from above, a step goes to a \"cell\""));
        Assert.Contains(Problems(g => g.Steps[0].Cell = null), p => p.Contains("say where to walk: \"cell\""));
        Assert.Contains(Problems(g => g.Steps[0].Cell = new() { 12, 1 }), p => p.Contains("\"cell\" is a column and row inside the map"));
        Assert.Contains(Problems(g => g.Sprites["villager"].At = new() { 4, 3 }), p => p.Contains("is ground that cannot be crossed"));
        Assert.Contains(Problems(g => g.Sprites["villager"].Directions = 4), p => p.Contains("\"directions\" is 1, 5 or 8"));
        Assert.Contains(Problems(g => g.Steps.Add(new GameStep { Do = "wait", Sprite = "gem" })), p => p.Contains("\"gem\" is picked up, so it does not move"));
        Assert.Contains(Problems(g => g.View = GameView.Side), p => p.Contains("\"cell\" is for maps seen from above"));
        // Steps without a sprite go to the villager, not to the house that is built.
        Assert.Equal("villager", Games.Lead(Village(new GameStep { Do = "build", Sprite = "house" })));
    }

    [Fact]
    public void The_land_is_drawn_in_diamonds_on_whole_pixels_with_the_unit_among_the_trees()
    {
        var g = Village(new GameStep { Do = "walk", Cell = new() { 3, 9 } });
        g.Map[8] = "###T######";                                            // a tree in front of the way
        g.Key!["T"] = "6";
        var c = new VideoComposition { Title = "Land", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Game, Seconds = 2, Game = g } } };
        Assert.Empty(c.Validate());
        var images = new List<(Rect Box, int Order)>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(0.3);
            int order = 0;
            void Walk(Drawing d, Matrix m)
            {
                switch (d)
                {
                    case DrawingGroup group:
                        var inner = group.Transform is { } x ? x.Value * m : m;
                        foreach (var child in group.Children) Walk(child, inner);
                        break;
                    case ImageDrawing image:
                        var box = image.Rect;
                        box.Transform(m);
                        images.Add((box, order++));
                        break;
                }
            }
            Walk(r.LastDrawing!, Matrix.Identity);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        // At 720 high the map (10 + 10 cells) is 208 high: grown 3 times (the least seen from above at 720 high is 2).
        const int px = 3;
        var tiles = images.Where(i => i.Box.Width == 32 * px && i.Box.Height == 32 * px).ToList();
        Assert.Equal(101, tiles.Count);                                     // the tree again, among the units
        Assert.Equal(100, tiles.Select(i => i.Box).Distinct().Count());
        foreach (var (box, _) in images)
        {
            Assert.Equal(Math.Round(box.X), box.X, 6);
            Assert.Equal(Math.Round(box.Y), box.Y, 6);
        }
        // The villager (16 by 24) stands at [1, 4], behind the tree at [3, 8]: it is drawn before the tree.
        var villager = images.Single(i => i.Box.Width == 16 * px && i.Box.Height == 24 * px);
        var tree = tiles.MaxBy(i => i.Order);
        Assert.True(villager.Order < tree.Order);
    }
}
