using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Game scenes: sprite sheets cut into moves, a tile map that scrolls, gravity and jumps, pickups, a score, hearts and sounds.</summary>
public sealed class GameTests
{
    private static readonly TimedWord[] None = Array.Empty<TimedWord>();

    /// <summary>A level ten rows high: ground on rows 8 and 9, with whatever rows are given above it.</summary>
    private static Game Level(string[] above, params GameStep[] steps)
    {
        var map = new List<string>();
        for (int r = 0; r < 8 - above.Length; r++) map.Add(new string(' ', 40));
        map.AddRange(above.Select(r => r.PadRight(40)));
        map.Add(new string('#', 40));
        map.Add(new string('#', 40));
        return new Game
        {
            Map = map, Key = new() { ["o"] = "gem", ["B"] = "4" },
            Sprites = { ["hero"] = new GameSprite { Sheet = "sample:runner", At = new() { 2, 7 } }, ["gem"] = new GameSprite { Sheet = "sample:gem" } },
            Steps = steps.ToList(),
        };
    }

    [Fact]
    public void The_samples_are_drawn_and_cut_into_moves()
    {
        foreach (var name in GameSamples.Sheets)
        {
            var sheet = GameSamples.SheetNamed(name)!;
            Assert.True(sheet.Moves.ContainsKey("stand"), name + " stands");
            foreach (var (move, m) in sheet.Moves)
                foreach (int column in m.Columns)
                {
                    Assert.True((column + 1) * sheet.FrameWidth <= sheet.Art.Width && (m.Row + 1) * sheet.FrameHeight <= sheet.Art.Height, $"{name} {move} is on its sheet");
                    Assert.True(sheet.Art.AnyIn(column * sheet.FrameWidth, m.Row * sheet.FrameHeight, sheet.FrameWidth, sheet.FrameHeight), $"{name} {move} frame {column} is drawn");
                }
        }
        var runner = GameSamples.SheetNamed("runner")!;
        foreach (var move in new[] { "walk", "run", "jump", "fall", "climb", "celebrate", "hurt" }) Assert.True(runner.Moves.ContainsKey(move), move);
        var tiles = GameSamples.Tiles();
        Assert.Equal(GameSamples.TileCount * 16, tiles.Width);
        for (int n = 0; n < GameSamples.TileCount; n++) Assert.True(tiles.AnyIn(n * 16, 0, 16, 16), $"tile {n + 1}");
        foreach (var name in GameSamples.Layers) Assert.True(GameSamples.Layer(name) is { } layer && layer.AnyIn(0, 0, layer.Width, layer.Height), name);
        Assert.Same(GameSamples.Tiles(), GameSamples.Art("sample"));          // made once
        Assert.Null(GameSamples.Art("pictures/hero.png"));                    // a file, not a sample

        // A move's frames: held as long as asked, round and round or stopping on the last.
        var stand = runner.Moves["stand"];
        Assert.Equal((0, 0), stand.FrameAt(0));
        Assert.Equal((0, 0), stand.FrameAt(11.5 / 4));
        Assert.Equal((1, 0), stand.FrameAt(12.5 / 4));
        Assert.Equal((0, 0), stand.FrameAt(13.5 / 4));
        var once = new SpriteMove { Row = 2, Count = 3, Fps = 10, Loop = false };
        Assert.Equal((2, 2), once.FrameAt(5));
        Assert.Equal(0.3, once.Seconds, 6);
    }

    [Fact]
    public void A_sprite_walks_jumps_onto_a_ledge_and_lands()
    {
        var g = Level(new[] { "          BBBB" }, new GameStep { Do = "walk", To = 6 }, new GameStep { Do = "jump", To = 11 });
        var plan = Games.Plan(g, None);
        Assert.Empty(plan.Notes);
        var hero = plan.Bodies.ToList().FindIndex(b => b.Name == "hero");
        var (start, end) = plan.StepTimes[0];
        Assert.Equal(0.5, start, 2);
        Assert.Equal(0.5 + 4 / Games.WalkSpeed, end, 1);                     // four tiles at three a second
        var walked = plan.Pose(hero, end);
        Assert.Equal(6.5, walked.X, 2);
        Assert.Equal(8, walked.Y, 3);                                         // on the ground
        var (jumped, landed) = plan.StepTimes[1];
        double top = Enumerable.Range(0, 60).Select(k => plan.Pose(hero, jumped + (landed - jumped) * k / 60.0).Y).Min();
        Assert.True(top < 7 - 0.9, $"it rises above the bricks first ({top:0.00})");
        var after = plan.Pose(hero, landed + 0.1);
        Assert.Equal(7, after.Y, 3);                                          // on top of the bricks
        Assert.Equal(11.5, after.X, 1);
        Assert.False(after.Left);
        Assert.Contains(plan.Sounds, s => s.Sound == "jump" && Math.Abs(s.At - jumped) < 0.02);
        Assert.Contains(plan.Sounds, s => s.Sound == "land" && Math.Abs(s.At - landed) < 0.05);
        Assert.InRange(plan.Sounds.Count(s => s.Sound == "step" && s.At < end + 0.01), 4, 6);   // a footstep every 0.3 s
        Assert.Equal(landed, plan.Last, 2);
        // The frames: walking while it walks, in the air while it jumps, standing after.
        var runner = GameSamples.SheetNamed("runner")!;
        Assert.Equal(runner.Moves["walk"].Row, plan.Pose(hero, 1.0).Row);
        Assert.Equal(runner.Moves["jump"].Row, plan.Pose(hero, jumped + 0.1).Row);
        Assert.Equal(runner.Moves["stand"].Row, plan.Pose(hero, landed + 0.5).Row);
    }

    [Fact]
    public void A_wall_stops_a_walk_and_an_edge_makes_a_sprite_fall()
    {
        var g = Level(new[] { "      B" }, new GameStep { Do = "walk", To = 10 });
        var plan = Games.Plan(g, None);
        Assert.Contains(plan.Notes, n => n.Contains("hero is stopped by a wall near column 5 (step 1)"));
        Assert.True(plan.Pose(0, plan.Last).X < 6 - 0.2);

        var ledge = Level(new[] { "BBBB" }, new GameStep { Do = "walk", To = 8 });
        ledge.Sprites["hero"].At = new() { 1, 6 };
        plan = Games.Plan(ledge, None);
        Assert.Equal(7, plan.Pose(0, 0.4).Y, 3);                               // standing on the bricks
        var end = plan.Pose(0, plan.Last);
        Assert.Equal(8, end.Y, 3);                                            // fell to the ground
        Assert.Equal(8.5, end.X, 2);
        Assert.Contains(plan.Sounds, s => s.Sound == "land");

        var pit = Level(Array.Empty<string>(), new GameStep { Do = "walk", To = 12 });
        pit.Map[8] = pit.Map[9] = new string('#', 8) + "    " + new string('#', 28);
        plan = Games.Plan(pit, None);
        Assert.Contains(plan.Notes, n => n.Contains("hero falls off the bottom of the map near column"));
    }

    [Fact]
    public void Pickups_add_to_a_score_that_counts_up_and_hits_cost_hearts()
    {
        var g = Level(new[] { "    o o o" }, new GameStep { Do = "walk", To = 10 }, new GameStep { Do = "hit" }, new GameStep { Do = "wait", Points = 50 });
        g.Score = true;
        g.Health = 3;
        var plan = Games.Plan(g, None);
        Assert.Equal(3, plan.Taken.Count);
        Assert.Equal(new[] { 10, 20, 30, 80 }, plan.Scores.Select(s => s.Total));
        Assert.Equal(3, plan.Sounds.Count(s => s.Sound == "pickup"));
        var first = plan.Scores[0].At;
        Assert.Equal(5, plan.ScoreAt(first + GamePlan.CountSeconds / 2));    // counting up
        Assert.Equal(80, plan.ScoreAt(plan.Last + 1));
        // A taken gem flies up and fades, then is gone.
        int gem = plan.Taken[0].Body;
        Assert.True(plan.Pose(gem, first + 0.2).Lift > 0.3 && plan.Pose(gem, first + 0.2).Opacity < 1);
        Assert.False(plan.Pose(gem, first + GamePlan.TakeSeconds + 0.05).Visible);
        // The hit: a heart goes, the sprite blinks and plays its hurt frame.
        var hit = plan.StepTimes[1].Start;
        Assert.Equal(3, plan.HeartsAt(hit - 0.01));
        Assert.Equal(2, plan.HeartsAt(hit + 0.01));
        int hero = plan.Bodies.ToList().FindIndex(b => b.Name == "hero");
        var seen = Enumerable.Range(0, 12).Select(k => plan.Pose(hero, hit + 0.05 + k / 24.0).Visible).ToList();
        Assert.Contains(true, seen);
        Assert.Contains(false, seen);
        Assert.Equal(GameSamples.SheetNamed("runner")!.Moves["hurt"].Row, plan.Pose(hero, hit + 0.1).Row);
        Assert.Contains(plan.Sounds, s => s.Sound == "hurt");
        // A gem with no spin of its own would turn by squeezing: the sample has a spin.
        Assert.Equal(1, plan.Pose(gem, 0.1).Squeeze);
    }

    [Fact]
    public void A_run_speeds_up_and_steps_wait_for_their_words()
    {
        var words = new[] { new TimedWord("Now", 0.2, 0.4), new TimedWord("it", 0.5, 0.6), new TimedWord("runs", 3.0, 3.3) };
        var g = Level(Array.Empty<string>(), new GameStep { Do = "run", To = 30, At = new Moment { Word = "runs" } });
        var plan = Games.Plan(g, words);
        Assert.Equal(3.0, plan.StepTimes[0].Start, 2);
        double At(double t) => plan.Pose(0, t).X;
        double early = At(3.25) - At(3.0), later = At(4.25) - At(4.0);
        Assert.True(later > early * 1.5, $"it speeds up: {early:0.00} then {later:0.00} tiles");
        Assert.Equal(2 * Games.WalkSpeed * 0.25, later, 1);
        // The view follows it along the level, a little ahead.
        Assert.True(plan.CameraAt(plan.Last).X > plan.CameraAt(3).X + 15);
    }

    [Fact]
    public void Game_scenes_are_checked()
    {
        string[] Problems(Action<Game> change)
        {
            var g = Level(new[] { "  o" }, new GameStep { Do = "walk", To = 6 });
            change(g);
            var c = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Game, Seconds = 3, Game = g } } };
            return c.Validate().ToArray();
        }
        Assert.Empty(Problems(_ => { }));
        Assert.Contains(Problems(g => g.Map.Clear()), p => p.Contains("a game needs \"map\""));
        Assert.Contains(Problems(g => g.Map[3] = "  x"), p => p.Contains("the map has \"x\", which is not in \"key\""));
        Assert.Contains(Problems(g => g.Key!["o"] = "coin"), p => p.Contains("\"key\": \"o\" is \"coin\", which is neither a tile number nor one of the sprites"));
        Assert.Contains(Problems(g => g.Sprites["hero"].Sheet = "sample:dragon"), p => p.Contains("there is no sample \"dragon\""));
        Assert.Contains(Problems(g => g.Sprites["hero"].At = new() { 2, 8 }), p => p.Contains("is a solid tile"));
        Assert.Contains(Problems(g => g.Sprites["hero"].At = new() { 99, 1 }), p => p.Contains("\"at\" is a column and row inside the map"));
        Assert.Contains(Problems(g => g.Steps[0].Do = "fly"), p => p.Contains("\"do\" is one of"));
        Assert.Contains(Problems(g => g.Steps[0].To = null), p => p.Contains("say where to walk"));
        Assert.Contains(Problems(g => g.Steps.Add(new GameStep { Do = "play", Move = "dance" })), p => p.Contains("has no move \"dance\""));
        Assert.Contains(Problems(g => g.Steps.Add(new GameStep { Do = "wait", Sprite = "ghost" })), p => p.Contains("there is no sprite \"ghost\""));
        Assert.Contains(Problems(g => g.Layers = new() { new GameLayer { Image = "sample:sea" } }), p => p.Contains("layer 1: there is no sample \"sea\""));
        Assert.Contains(Problems(g => g.Sprites["hero"].Moves = new() { ["wave"] = new SpriteMove { Frames = new() { 0, 1 }, Holds = new() { 2 } } }),
            p => p.Contains("move \"wave\" needs one hold"));
        var wrong = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Game, Seconds = 3 }, new Scene { Kind = SceneKind.Card, Title = "Hi", Seconds = 2, Game = new Game() } } };
        Assert.Contains(wrong.Validate(), p => p.Contains("a game scene needs \"game\""));
        Assert.Contains(wrong.Validate(), p => p.Contains("\"game\" belongs to game scenes"));
    }

    [Fact]
    public void A_game_is_written_in_the_composition()
    {
        var c = VideoComposition.FromJson("""
        {
          "title": "Game",
          "scenes": [
            {
              "kind": "game",
              "game": {
                "map": "      \n  o B \n######",
                "key": { "o": "gem", "B": 4 },
                "sprites": { "hero": { "sheet": "sample:runner", "at": [0, 1], "moves": { "wave": { "row": 4, "count": 2, "fps": 6 } } }, "gem": { "sheet": "sample:gem" } },
                "steps": [ { "do": "walk", "to": 3, "at": { "word": "walks" } }, { "do": "play", "move": "wave", "seconds": 1 } ],
                "layers": [ { "image": "sample:hills", "depth": 0.3 } ],
                "score": true,
                "health": 2
              }
            }
          ]
        }
        """);
        var g = c.Scenes[0].Game!;
        Assert.Equal(3, g.Map.Count);
        Assert.Equal("4", g.Key!["B"]);
        Assert.Equal("gem", g.Key["o"]);
        Assert.Equal(6, g.Sprites["hero"].Moves!["wave"].Fps);
        Assert.Equal("walks", g.Steps[0].At!.Word);
        Assert.Empty(c.Validate());
        var (cells, placed) = Games.Cells(g);
        Assert.Equal(4, cells[4, 1]);
        Assert.Equal((2, 1, "gem"), placed.Single());
        Assert.Equal(1, cells[0, 2]);                                         // the ground: grass on top
        // Paths: samples stay samples; files are found beside the composition.
        g.Layers!.Add(new GameLayer { Image = "far.png" });
        c.ResolvePaths(@"C:\videos");
        Assert.Equal("sample:hills", g.Layers[0].Image);
        Assert.Equal(@"C:\videos\far.png", g.Layers[1].Image);
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal("4", again.Scenes[0].Game!.Key!["B"]);
    }

    [Fact]
    public void Game_sounds_are_made_here_and_end_softly()
    {
        foreach (var name in new[] { "step", "jump", "land", "pickup", "hurt" })
        {
            var sound = SoundEffects.Make(name, 48000)!;
            Assert.True(sound.Length is > 1000 and < 48000, name);
            double peak = sound.Max(Math.Abs);
            Assert.InRange(peak, 500, 9000);                                   // well under the voice
            Assert.True(Math.Abs(sound[^1]) < peak * 0.05, name + " ends without a click");
            Assert.Contains(name, SoundEffects.Names);
        }
    }

    [Fact]
    public void The_level_scrolls_with_the_sprite_and_its_pixels_stay_whole()
    {
        var g = Level(new[] { "    o o o" }, new GameStep { Do = "run", To = 34 });
        g.Score = true;
        var c = new VideoComposition { Title = "Run", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Game, Seconds = 2, Game = g } } };
        Assert.Empty(c.Validate());
        var frames = new List<List<Rect>>();
        var texts = new List<string>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            foreach (double at in new[] { 0.2, t.Lengths[0] - 0.2 })
            {
                r.Render(at);
                var boxes = new List<Rect>();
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
                            boxes.Add(box);
                            break;
                        case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                            texts.Add(new string(chars.ToArray()));
                            break;
                    }
                }
                Walk(r.LastDrawing!, Matrix.Identity);
                frames.Add(boxes);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        // At 720 high, ten rows of 16 pixels grow 4 times: every tile, layer and sprite on whole pixels, in steps of 4.
        foreach (var boxes in frames)
        {
            Assert.True(boxes.Count > 20);
            foreach (var b in boxes)
            {
                Assert.Equal(Math.Round(b.X), b.X, 6);
                Assert.Equal(Math.Round(b.Y), b.Y, 6);
                Assert.Equal(0, Math.Round(b.Width) % 4);
                Assert.Equal(0, Math.Round(b.Height) % 4);
            }
        }
        // The view scrolled along with the runner, and the far mountains (192 by 80, a depth of 0.15) moved less.
        double Mountains(List<Rect> boxes) => boxes.Where(b => b.Width == 192 * 4 && b.Height == 80 * 4).Min(b => b.X);
        Assert.Equal(0, Mountains(frames[0]));
        Assert.Equal(-Math.Round((40 - 20) * 16 * 0.15) * 4, Mountains(frames[1]));   // the view at the map's end: 20 tiles on
        Assert.Contains(texts, x => x.Contains("Score 30"));
    }
}
