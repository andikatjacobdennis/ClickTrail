using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>How a game's map is seen: side-on (a level that scrolls), or from above at an angle (a land of diamonds).</summary>
public enum GameView { Side, Above }

/// <summary>A named move cut from a sprite sheet: frames of one row, played at a speed, once or round and round.</summary>
public sealed class SpriteMove
{
    /// <summary>The row of the sheet its frames are on (0 = the top row).</summary>
    public int Row { get; set; }
    /// <summary>Its frames, as columns of the row in the order played (0 = the left one); a column may come more than once.</summary>
    public List<int>? Frames { get; set; }
    /// <summary>Or how many frames it has, from the left of the row.</summary>
    public int? Count { get; set; }
    /// <summary>Frames a second.</summary>
    public double Fps { get; set; } = 8;
    /// <summary>Whether it plays round and round (a walk), or once and stays on its last frame (a jump).</summary>
    public bool Loop { get; set; } = true;
    /// <summary>How long each frame is held, counted in frames: [12, 1] holds the first frame twelve times as long as the second.</summary>
    public List<int>? Holds { get; set; }

    /// <summary>The columns played, in order.</summary>
    public IReadOnlyList<int> Columns => Frames is { Count: > 0 } f ? f : Enumerable.Range(0, Math.Max(1, Count ?? 1)).ToList();

    /// <summary>How long it takes to play once, in seconds.</summary>
    public double Seconds => Enumerable.Range(0, Columns.Count).Sum(Hold) / Math.Max(0.1, Fps);

    private int Hold(int k) => Holds is { } h && k < h.Count ? Math.Max(1, h[k]) : 1;

    /// <summary>The frame shown <paramref name="seconds"/> after it starts, played at <paramref name="speed"/> times its speed.</summary>
    public (int Column, int Row) FrameAt(double seconds, double speed = 1)
    {
        var columns = Columns;
        int total = Enumerable.Range(0, columns.Count).Sum(Hold);
        long tick = (long)Math.Floor(Math.Max(0, seconds) * Math.Max(0.1, Fps) * Math.Max(0.05, speed));
        tick = Loop ? tick % total : Math.Min(tick, total - 1);
        for (int k = 0; k < columns.Count; k++)
        {
            tick -= Hold(k);
            if (tick < 0) return (columns[k], Row);
        }
        return (columns[^1], Row);
    }
}

/// <summary>A sprite of a game scene: its sheet, its moves, where it starts, and whether it is something to pick up.</summary>
public sealed class GameSprite
{
    /// <summary>
    /// The sprite sheet: a picture of frames in a grid (PNG), or one of ClickTrail's own: "sample:runner",
    /// "sample:blob", "sample:gem" or "sample:heart".
    /// </summary>
    public string? Sheet { get; set; }
    /// <summary>The size of one frame in the picture's pixels, [width, height]: 16 by 16 when not given (a sample has its own).</summary>
    public List<int>? Frame { get; set; }
    /// <summary>Its moves by name: stand, walk, run, jump, fall, climb, celebrate, hurt, spin… (a sample's own, with these added or changed).</summary>
    public Dictionary<string, SpriteMove>? Moves { get; set; }
    /// <summary>Where it starts: [column, row] of the map, standing on the floor of that cell (0, 0 is the top left).</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? At { get; set; }
    /// <summary>It faces left at the start (sprites are drawn facing right).</summary>
    public bool Left { get; set; }
    /// <summary>Taken when a sprite that moves touches it, adding its points to the score; it floats where it is. True for the sample gem.</summary>
    public bool? Pickup { get; set; }
    /// <summary>What it adds to the score when taken (10 when not given).</summary>
    public int? Points { get; set; }
    /// <summary>Tiles a second it walks (3 when not given; 2.5 seen from above); it runs at twice that.</summary>
    public double? Speed { get; set; }
    /// <summary>
    /// Seen from above: how many directions its sheet has, each move a row for each. 8: east, south-east, south,
    /// south-west, west, north-west, north, north-east; 5: east, south-east, south, north-east, north (the others are
    /// those turned round); 1: one row, turned round to face west (8 for the sample walker, else 1).
    /// </summary>
    public int? Directions { get; set; }
    /// <summary>Seen from above: how many pixels above the bottom of its frames it stands (a quarter of a tile when not given; a sample has its own).</summary>
    public int? Foot { get; set; }
}

/// <summary>One thing a sprite does: walk or run to a column, jump, wait, turn round, play a move, or take a hit.</summary>
public sealed class GameStep
{
    /// <summary>
    /// When it starts: seconds, or a word of the narration (not before its sprite's last step is over). Without it, a
    /// step starts when the step before it in the list is over, whichever sprite that was.
    /// </summary>
    public Moment? At { get; set; }
    /// <summary>It starts with the step before it, not after it: two sprites moving at once.</summary>
    public bool Together { get; set; }
    /// <summary>Which sprite (the first one that is not a pickup when not given).</summary>
    public string? Sprite { get; set; }
    /// <summary>"walk", "run", "jump", "wait", "turn", "play", "hit" or "build" (it rises from the ground; until then it is not there).</summary>
    public string? Do { get; set; }
    /// <summary>Walk, run or jump to this column of the map.</summary>
    public double? To { get; set; }
    /// <summary>Or this many columns on: to the right, or to the left when less than 0.</summary>
    public double? By { get; set; }
    /// <summary>Seen from above: walk or run to this cell, [column, row], along a way round what is in the way.</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? Cell { get; set; }
    /// <summary>Play: the move to play.</summary>
    public string? Move { get; set; }
    /// <summary>Wait: how long (1 second when not given); play: how long a move that loops is played (once round when not given).</summary>
    public double? Seconds { get; set; }
    /// <summary>Jump: how high, in tiles (3 when not given).</summary>
    public double? Height { get; set; }
    /// <summary>Points added to the score as it starts (reaching a goal, say).</summary>
    public int? Points { get; set; }
}

/// <summary>A background layer: a picture repeated across, moving more slowly than the map the further back it is.</summary>
public sealed class GameLayer
{
    /// <summary>The picture (PNG), or "sample:hills", "sample:mountains" or "sample:clouds".</summary>
    public string? Image { get; set; }
    /// <summary>How much it moves with the map: 0 stays still (far away), 1 moves with the map.</summary>
    public double Depth { get; set; } = 0.5;
    /// <summary>Where its top sits, in rows from the top of the map; when not given its bottom sits on the map's bottom.</summary>
    public double? Top { get; set; }
}

/// <summary>A game-style scene: a level built from tiles, background layers, and sprites directed in time with the words.</summary>
public sealed class Game
{
    /// <summary>Side-on (a level that scrolls), or seen from above at an angle.</summary>
    public GameView View { get; set; } = GameView.Side;
    /// <summary>The tile set: a picture of tiles in a grid, numbered from 1 left to right and row by row; or "sample" (the default).</summary>
    public string? Tiles { get; set; }
    /// <summary>The size of a tile in the picture's pixels (16 when not given).</summary>
    public int Tile { get; set; } = 16;
    /// <summary>
    /// The level, a row of letters a line: "#" ground (grass on top, earth below), "1" to "9" tile numbers, a space or
    /// "." nothing, and the letters of <see cref="Key"/>.
    /// </summary>
    [JsonConverter(typeof(LinesConverter))]
    public List<string> Map { get; set; } = new();
    /// <summary>What other letters of the map are: a tile number, or the name of a sprite placed in that cell ({ "o": "gem", "B": 4 }).</summary>
    [JsonConverter(typeof(GameKeyConverter))]
    public Dictionary<string, string>? Key { get; set; }
    /// <summary>Tile numbers sprites pass through, like plants (for the sample tiles: 6 and 7, the bush and the flower).</summary>
    public List<int>? Pass { get; set; }
    /// <summary>Seen from above: tile numbers units cannot cross (for the sample tiles: 3, 6 and 7, water, a tree and a rock).</summary>
    public List<int>? Block { get; set; }
    /// <summary>Background layers, the furthest first. When not given, the sample tiles come with mountains, clouds and hills.</summary>
    public List<GameLayer>? Layers { get; set; }
    /// <summary>The colour of the sky.</summary>
    public string? Sky { get; set; }
    /// <summary>The sprites, by name.</summary>
    public Dictionary<string, GameSprite> Sprites { get; set; } = new();
    /// <summary>What the sprites do, in order.</summary>
    public List<GameStep> Steps { get; set; } = new();
    /// <summary>Show a score that counts up as things are picked up.</summary>
    public bool Score { get; set; }
    /// <summary>Show a health bar of this many hearts; each "hit" takes one.</summary>
    public int? Health { get; set; }
    /// <summary>The sprite the view follows as the level scrolls (the first that is not a pickup when not given).</summary>
    public string? Follow { get; set; }
    /// <summary>How many pixels of the video each pixel of the art takes, a whole number: as big as fits the map's height when not given.</summary>
    public int? Pixel { get; set; }
    /// <summary>The sounds of steps, jumps, landings, pickups and hits (made by ClickTrail).</summary>
    public bool Sounds { get; set; } = true;
}

/// <summary>A map key's values are tile numbers (4) or sprite names ("gem").</summary>
public sealed class GameKeyConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("\"key\" gives each letter a tile number or a sprite's name: { \"o\": \"gem\", \"B\": 4 }.");
        var key = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var letter = reader.GetString() ?? "";
            reader.Read();
            key[letter] = reader.TokenType switch
            {
                JsonTokenType.Number => reader.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonTokenType.String => reader.GetString() ?? "",
                _ => throw new JsonException($"\"key\": \"{letter}\" is a tile number or a sprite's name."),
            };
        }
        return key;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (letter, v) in value)
        {
            if (int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n)) writer.WriteNumber(letter, n);
            else writer.WriteString(letter, v);
        }
        writer.WriteEndObject();
    }
}

/// <summary>Where a sprite is and how it looks at a moment.</summary>
/// <param name="X">The middle of its feet, in tiles from the map's left.</param>
/// <param name="Y">Its feet, in tiles from the map's top.</param>
/// <param name="Squeeze">How wide it is drawn (a pickup turning: 1 full, 0 edge on, less than 0 turned round).</param>
/// <param name="Lift">How far above its place it is drawn, in tiles (a pickup flying up as it is taken, a hop).</param>
/// <param name="Rise">How far a building has risen from the ground, 0 to 1 (1 for everything else).</param>
public readonly record struct SpritePose(double X, double Y, bool Left, int Column, int Row, bool Visible, double Opacity, double Squeeze, double Lift, double Rise = 1);

/// <summary>A sprite in the level: its sheet worked out, and whether it is to be picked up.</summary>
public sealed record GameBody(string Name, GameSprite Sprite, string Source, int FrameWidth, int FrameHeight,
    IReadOnlyDictionary<string, SpriteMove> Moves, bool Pickup, int Points)
{
    /// <summary>Seen from above: how many directions its sheet has (1, 5 or 8).</summary>
    public int Directions { get; init; } = 1;
    /// <summary>It rises from the ground at its "build" step, and is not there before.</summary>
    public bool Building { get; init; }
    /// <summary>Seen from above: how many pixels above the bottom of its frames it stands.</summary>
    public int Foot { get; init; }
    public IReadOnlyList<string> MoveNames { get; } = Moves.Keys.ToList();
}

/// <summary>A game scene worked out: the level's cells, and every sprite's place and move at each moment.</summary>
public sealed class GamePlan
{
    public const double Rate = 60;
    /// <summary>How long a score takes to count up to its new total.</summary>
    public const double CountSeconds = 0.5;
    /// <summary>How long a pickup takes to fly up and fade once taken.</summary>
    public const double TakeSeconds = 0.45;

    internal struct Tick
    {
        public float X, Y, MoveStart, Rate, FlashUntil, Lift, Rise;
        public short Move;
        public sbyte Dir;
        public bool Left;
    }

    /// <summary>The row of a sheet a direction is on (from a move's first row), and whether it is drawn turned round.</summary>
    public static (int Row, bool Turned) DirectionRow(int dir, int directions) => directions switch
    {
        8 => (dir, false),
        5 => dir switch { 3 => (1, true), 4 => (0, true), 5 => (3, true), 6 => (4, false), 7 => (3, false), _ => (dir, false) },
        _ => (0, dir is 3 or 4 or 5),
    };

    internal GamePlan(Game game, int tile, int[,] cells, string tiles, IReadOnlyList<GameBody> bodies, IReadOnlyList<GameLayer> layers)
    {
        Game = game;
        Tile = tile;
        Cells = cells;
        TileSource = tiles;
        Bodies = bodies;
        Layers = layers;
    }

    public Game Game { get; }
    public int Tile { get; }
    /// <summary>The tile number in each cell, [column, row] (0: none).</summary>
    public int[,] Cells { get; }
    public int Columns => Cells.GetLength(0);
    public int Rows => Cells.GetLength(1);
    /// <summary>The tile set: a file, or "sample".</summary>
    public string TileSource { get; }
    /// <summary>The sprites in the level, those to be picked up first (they are drawn behind the others).</summary>
    public IReadOnlyList<GameBody> Bodies { get; }
    public IReadOnlyList<GameLayer> Layers { get; }
    /// <summary>When each sound is heard: "step", "jump", "land", "pickup", "hurt" or "build".</summary>
    public IReadOnlyList<(double At, string Sound)> Sounds { get; internal set; } = Array.Empty<(double, string)>();
    /// <summary>When the score changes, and its new total.</summary>
    public IReadOnlyList<(double At, int Total)> Scores { get; internal set; } = Array.Empty<(double, int)>();
    /// <summary>When the hearts change, and how many are left.</summary>
    public IReadOnlyList<(double At, int Hearts)> Hearts { get; internal set; } = Array.Empty<(double, int)>();
    /// <summary>The pickups taken: when, which, and the points they gave.</summary>
    public IReadOnlyList<(double At, int Body, int Points)> Taken { get; internal set; } = Array.Empty<(double, int, int)>();
    /// <summary>When each step of the game started and ended (NaN when it never did).</summary>
    public IReadOnlyList<(double Start, double End)> StepTimes { get; internal set; } = Array.Empty<(double, double)>();
    /// <summary>What may not go as the author meant: a walk stopped by a wall, a sprite falling off the map, a step late for its word.</summary>
    public IReadOnlyList<string> Notes { get; internal set; } = Array.Empty<string>();
    /// <summary>When the last step is over and every sprite has landed.</summary>
    public double Last { get; internal set; }

    internal List<Tick>[] Tracks = Array.Empty<List<Tick>>();
    internal List<(float X, float Y)> Camera = new();
    internal double[] TakenAt = Array.Empty<double>();

    /// <summary>Where the view looks at a moment (in tiles): the followed sprite, a little ahead of it, followed softly.</summary>
    public (double X, double Y) CameraAt(double t)
    {
        if (Camera.Count == 0) return (Columns / 2.0, Rows / 2.0);
        double f = Math.Clamp(t * Rate, 0, Camera.Count - 1);
        int i = (int)f;
        var a = Camera[i];
        var b = Camera[Math.Min(i + 1, Camera.Count - 1)];
        double u = f - i;
        return (a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u);
    }

    /// <summary>Where sprite <paramref name="body"/> is and which frame it shows at <paramref name="t"/> seconds into the scene.</summary>
    public SpritePose Pose(int body, double t)
    {
        var track = Tracks[body];
        var b = Bodies[body];
        double f = Math.Clamp(t * Rate, 0, track.Count - 1);
        int i = (int)f;
        var a = track[i];
        var n = track[Math.Min(i + 1, track.Count - 1)];
        double u = f - i;
        double x = a.X + (n.X - a.X) * u, y = a.Y + (n.Y - a.Y) * u;
        var (column, row) = a.Move >= 0 ? b.Moves[b.MoveNames[a.Move]].FrameAt(t - a.MoveStart, a.Rate) : (0, 0);
        bool left = a.Left;
        if (Game.View == GameView.Above)
        {
            var (offset, turned) = DirectionRow(a.Dir, b.Directions);
            row += offset;
            left = turned;
        }
        // A sprite that is hit blinks.
        bool visible = !(t < a.FlashUntil && (int)Math.Floor(t * 12) % 2 == 1);
        double opacity = 1, lift = a.Lift + (n.Lift - a.Lift) * u, squeeze = 1;
        if (b.Pickup)
        {
            if (!b.Moves.ContainsKey("spin")) squeeze = Math.Cos(2 * Math.PI * 0.8 * t + x * 0.7);
            if (TakenAt[body] is var taken && !double.IsNaN(taken) && t >= taken)
            {
                double k = (t - taken) / TakeSeconds;
                if (k >= 1) visible = false;
                lift = 1.2 * VideoPlan.Ease(Math.Min(1, k));
                opacity = Math.Clamp(1 - k, 0, 1);
            }
        }
        double rise = a.Rise + (n.Rise - a.Rise) * u;
        if (b.Building && rise <= 0) visible = false;
        return new SpritePose(x, y, left, column, row, visible, opacity, squeeze, lift, rise);
    }

    /// <summary>The score shown at <paramref name="t"/>: counting up to each new total.</summary>
    public int ScoreAt(double t)
    {
        int before = 0;
        foreach (var (at, total) in Scores)
        {
            if (t < at) break;
            double k = Math.Min(1, (t - at) / CountSeconds);
            int shown = (int)Math.Round(before + (total - before) * k);
            if (k < 1) return shown;
            before = total;
        }
        return before;
    }

    /// <summary>The hearts left at <paramref name="t"/>.</summary>
    public int HeartsAt(double t)
    {
        int left = Game.Health ?? 0;
        foreach (var (at, hearts) in Hearts) if (t >= at) left = hearts;
        return left;
    }
}

/// <summary>Game scenes: the level and its sprites checked, and their moves worked out in steps of a sixtieth of a second.</summary>
public static partial class Games
{
    public const double Gravity = 36;
    public const double WalkSpeed = 3;
    public static readonly string[] Actions = { "walk", "run", "jump", "wait", "turn", "play", "hit", "build" };

    private static string Act(GameStep s) => (s.Do ?? "walk").Trim().ToLowerInvariant();

    /// <summary>The sprite of that name (any case), or null.</summary>
    public static (string Name, GameSprite Sprite)? SpriteNamed(Game g, string? name) =>
        name is null ? null : g.Sprites.FirstOrDefault(p => p.Key.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: not null } found
            ? (found.Key, found.Value) : null;

    public static bool IsPickup(GameSprite s) => s.Pickup ?? GameSamples.NameOf(s.Sheet) == "gem";

    /// <summary>The sprite steps without "sprite" are for: the first that is not a pickup, nor built by a "build" step.</summary>
    public static string? Lead(Game g)
    {
        var built = g.Steps.Where(s => Act(s) == "build" && s.Sprite is not null).Select(s => s.Sprite!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return g.Sprites.FirstOrDefault(p => !IsPickup(p.Value) && !built.Contains(p.Key)).Key ?? g.Sprites.FirstOrDefault(p => !IsPickup(p.Value)).Key ?? g.Sprites.Keys.FirstOrDefault();
    }

    /// <summary>Whether sprite <paramref name="name"/> is built (it rises at its "build" step, and is not there before).</summary>
    public static bool IsBuilt(Game g, string name) => g.Steps.Any(s => Act(s) == "build" && SpriteNamed(g, s.Sprite ?? Lead(g))?.Name == name);

    /// <summary>A sprite's frame size and moves: a sample's, with the author's added or changed.</summary>
    public static (int Width, int Height, Dictionary<string, SpriteMove> Moves) SheetOf(GameSprite s, int tile)
    {
        var sample = GameSamples.NameOf(s.Sheet) is { } n ? GameSamples.SheetNamed(n) : null;
        var moves = new Dictionary<string, SpriteMove>(StringComparer.OrdinalIgnoreCase);
        if (sample is not null) foreach (var (name, move) in sample.Moves) moves[name] = move;
        foreach (var (name, move) in s.Moves ?? new()) moves[name] = move;
        if (moves.Count == 0) moves["stand"] = new SpriteMove { Row = 0, Frames = new() { 0 }, Loop = false };
        int w = s.Frame is { Count: 2 } f ? f[0] : sample?.FrameWidth ?? tile, h = s.Frame is { Count: 2 } g ? g[1] : sample?.FrameHeight ?? tile;
        return (w, h, moves);
    }

    /// <summary>The map's cells as tile numbers, and the sprites the key places in it.</summary>
    public static (int[,] Cells, List<(int Column, int Row, string Sprite)> Placed) Cells(Game g)
    {
        int columns = g.Map.Count == 0 ? 1 : Math.Max(1, g.Map.Max(r => r.Length)), rows = Math.Max(1, g.Map.Count);
        var cells = new int[columns, rows];
        var placed = new List<(int, int, string)>();
        for (int r = 0; r < g.Map.Count; r++)
            for (int c = 0; c < g.Map[r].Length; c++)
            {
                char letter = g.Map[r][c];
                if (g.Key is { } key && key.TryGetValue(letter.ToString(), out var value))
                {
                    if (int.TryParse(value, out int number)) cells[c, r] = number;
                    else
                    {
                        placed.Add((c, r, value));
                        if (g.View == GameView.Above) cells[c, r] = 1;   // seen from above, a sprite stands on grass
                    }
                }
                // Side-on, ground under ground is earth; seen from above, it is all grass.
                else if (letter == '#') cells[c, r] = g.View == GameView.Side && r > 0 && c < g.Map[r - 1].Length && g.Map[r - 1][c] == '#' ? 2 : 1;
                else if (letter is >= '1' and <= '9') cells[c, r] = letter - '0';
            }
        return (cells, placed);
    }

    /// <summary>What is wrong with a game scene, each problem said plainly.</summary>
    public static IEnumerable<string> Problems(Game g, string at)
    {
        if (g.Map.Count == 0 || g.Map.All(r => r.Trim().Length == 0))
        {
            yield return $"{at}: a game needs \"map\": its rows, a letter a cell (\"#\" ground, \"1\" to \"9\" tiles, a space for nothing).";
            yield break;
        }
        if (g.Tile is < 4 or > 128) yield return $"{at}: \"tile\" is the size of a tile in the tile picture's pixels, 4 to 128.";
        if (g.Pixel is < 1 or > 20) yield return $"{at}: \"pixel\" is how many pixels of the video each pixel of the art takes, 1 to 20.";
        if (g.Health is < 1 or > 10) yield return $"{at}: \"health\" is a number of hearts, 1 to 10.";
        if (GameSamples.NameOf(g.Tiles) is { } tiles && tiles != "tiles") yield return $"{at}: \"tiles\" is a picture of tiles, or \"sample\".";
        foreach (var (letter, value) in g.Key ?? new())
        {
            if (letter.Length != 1) yield return $"{at}: \"key\": \"{letter}\" must be one letter.";
            else if (int.TryParse(value, out int n) ? n < 0 : SpriteNamed(g, value) is null)
                yield return $"{at}: \"key\": \"{letter}\" is \"{value}\", which is neither a tile number nor one of the sprites.";
        }
        var unknown = new SortedSet<char>();
        foreach (var row in g.Map)
            foreach (char letter in row)
                if (letter is not (' ' or '.' or '#') && letter is not (>= '1' and <= '9') && g.Key?.ContainsKey(letter.ToString()) != true) unknown.Add(letter);
        foreach (char letter in unknown) yield return $"{at}: the map has \"{letter}\", which is not in \"key\".";
        var (cells, _) = Cells(g);
        int columns = cells.GetLength(0), rows = cells.GetLength(1);
        bool above = g.View == GameView.Above;
        if (g.Sprites.Count == 0 && g.Steps.Count > 0) yield return $"{at}: the game has steps but no \"sprites\".";
        foreach (var (name, s) in g.Sprites)
        {
            string who = $"{at}: sprite \"{name}\"";
            if (s.Sheet is not { Length: > 0 } sheet) { yield return $"{who} needs \"sheet\": a picture of its frames, or \"sample:runner\"."; continue; }
            if (GameSamples.NameOf(sheet) is { } sample && GameSamples.SheetNamed(sample) is null)
                yield return $"{who}: there is no sample \"{sample}\"; the samples are {string.Join(", ", GameSamples.Sheets.Select(x => "sample:" + x))}.";
            if (s.Frame is { } frame && (frame.Count != 2 || frame.Any(v => v is < 1 or > 1024)))
                yield return $"{who}: \"frame\" is the width and height of one frame, [16, 16].";
            foreach (var (move, m) in s.Moves ?? new())
            {
                if (m.Row < 0 || m.Frames?.Any(f => f < 0) == true || m.Count is < 1) yield return $"{who}: move \"{move}\" has a row or frame less than 0.";
                if (m.Fps is <= 0 or > 60) yield return $"{who}: move \"{move}\"'s \"fps\" must be more than 0 and at most 60.";
                if (m.Holds is { } holds && (holds.Count != m.Columns.Count || holds.Any(h => h < 1)))
                    yield return $"{who}: move \"{move}\" needs one hold (1 or more) for each of its frames.";
            }
            if (s.At is { } place && (place.Count != 2 || place[0] < 0 || place[0] >= columns || place[1] < 0 || place[1] >= rows))
                yield return $"{who}: \"at\" is a column and row inside the map, [2, 5].";
            else if (!above && s.At is { } inside && cells[(int)inside[0], (int)inside[1]] is > 0 and var number && !Passed(g).Contains(number))
                yield return $"{who}: \"at\" [{inside[0]:0.#}, {inside[1]:0.#}] is a solid tile; give the empty cell it stands in, just above the ground.";
            else if (above && s.At is { } cell && cells[(int)cell[0], (int)cell[1]] is var ground && (ground <= 0 || Blocked(g).Contains(ground)))
                yield return $"{who}: \"at\" [{cell[0]:0.#}, {cell[1]:0.#}] is {(ground <= 0 ? "not ground" : "ground that cannot be crossed")}; put it on open ground.";
            if (s.Directions is not (null or 1 or 5 or 8)) yield return $"{who}: \"directions\" is 1, 5 or 8.";
            if (s.Speed is <= 0 or > 20) yield return $"{who}: \"speed\" is tiles a second, more than 0 and at most 20.";
            if (s.At is null && g.Key?.ContainsValue(name) != true && !IsPickup(s) && g.Steps.Any(x => SpriteNamed(g, x.Sprite ?? Lead(g))?.Name == name))
                yield return $"{who} has steps but no place: give it \"at\", or put it in the map with \"key\".";
        }
        foreach (var (step, k) in g.Steps.Select((x, k) => (x, k)))
        {
            string which = $"{at}: step {k + 1}";
            string act = Act(step);
            if (!Actions.Contains(act)) { yield return $"{which}: \"do\" is one of {string.Join(", ", Actions.Select(x => "\"" + x + "\""))}."; continue; }
            var sprite = SpriteNamed(g, step.Sprite ?? Lead(g));
            if (step.Sprite is not null && sprite is null) yield return $"{which}: there is no sprite \"{step.Sprite}\".";
            else if (sprite is { } picked && IsPickup(picked.Sprite)) yield return $"{which}: \"{picked.Name}\" is picked up, so it does not move; give the step to another sprite.";
            if (above)
            {
                if (step.To is not null || step.By is not null) yield return $"{which}: seen from above, a step goes to a \"cell\": [column, row], not \"to\" or \"by\".";
                else if (act is "walk" or "run" && step.Cell is null) yield return $"{which}: say where to {act}: \"cell\": [column, row].";
                if (step.Cell is { } cell && (cell.Count != 2 || cell[0] < 0 || cell[0] >= columns || cell[1] < 0 || cell[1] >= rows))
                    yield return $"{which}: \"cell\" is a column and row inside the map, [4, 2].";
            }
            else
            {
                if (step.Cell is not null) yield return $"{which}: \"cell\" is for maps seen from above (\"view\": \"above\"); side-on, a step goes \"to\" a column.";
                else if (act is "walk" or "run" && step.To is null && step.By is null) yield return $"{which}: say where to {act}: \"to\" a column, or \"by\" a number of columns.";
                if (step.To is { } to && (to < 0 || to >= columns)) yield return $"{which}: \"to\" is a column of the map, 0 to {columns - 1}.";
            }
            if (step.Height is < 0.5 or > 12) yield return $"{which}: \"height\" is how many tiles high to jump, 0.5 to 12.";
            if (step.Seconds is <= 0 or > 600) yield return $"{which}: \"seconds\" must be more than 0.";
            if (act == "play")
            {
                if (step.Move is not { Length: > 0 } move) yield return $"{which}: say which move to play: \"move\": \"celebrate\".";
                else if (sprite is { } found && !SheetOf(found.Sprite, g.Tile).Moves.ContainsKey(move))
                    yield return $"{which}: sprite \"{found.Name}\" has no move \"{move}\"; it has {string.Join(", ", SheetOf(found.Sprite, g.Tile).Moves.Keys.Select(x => "\"" + x + "\""))}.";
            }
        }
        foreach (var (layer, k) in (g.Layers ?? new()).Select((x, k) => (x, k)))
        {
            if (layer.Image is not { Length: > 0 } image) yield return $"{at}: layer {k + 1} needs \"image\".";
            else if (GameSamples.NameOf(image) is { } sample && GameSamples.Layer(sample) is null)
                yield return $"{at}: layer {k + 1}: there is no sample \"{sample}\"; the samples are {string.Join(", ", GameSamples.Layers.Select(x => "sample:" + x))}.";
            if (layer.Depth is < 0 or > 1) yield return $"{at}: layer {k + 1}'s \"depth\" is 0 (still) to 1 (moves with the map).";
        }
        if (g.Follow is { } follow && SpriteNamed(g, follow) is null) yield return $"{at}: \"follow\" names no sprite: \"{follow}\".";
    }

    /// <summary>The tile numbers sprites pass through.</summary>
    public static IReadOnlySet<int> Passed(Game g) =>
        new HashSet<int>(g.Pass ?? (GameSamples.NameOf(g.Tiles is { Length: > 0 } t ? t : "sample") == "tiles" ? GameSamples.Passed.ToList() : new List<int>()));

    private sealed class Mover
    {
        public int Dir;
        public double Lift, Rise = 1;
        public bool Building;
        public List<(double X, double Y)>? Way;
        public required int Body;
        public required double X, Y, Half, Height, Speed;
        public bool Left, Ground, Gone, LeftGround;
        public double Vy, JumpVx, Knock, Since, Air, StepClock, FlashUntil;
        public double? Target;
        public List<(GameStep Step, int Index)> Steps = new();
        public int Next;
        public GameStep? Doing;
        public int DoingIndex;
        public short Move = -1;
        public double MoveStart, Rate = 1;
        public bool Blocked;
    }

    /// <summary>
    /// Works out the game: every step started at its word (or straight after the last), sprites walking, running (speeding
    /// up), jumping and falling with gravity, landing on tiles, stopped by walls, picking things up, and the view following.
    /// </summary>
    public static GamePlan Plan(Game g, IReadOnlyList<TimedWord> words)
    {
        if (g.View == GameView.Above) return PlanAbove(g, words);
        int tile = g.Tile is >= 4 and <= 128 ? g.Tile : 16;
        var (cells, placed) = Cells(g);
        int columns = cells.GetLength(0), rows = cells.GetLength(1);
        string tiles = g.Tiles is { Length: > 0 } t0 ? t0 : "sample";
        bool sampleTiles = GameSamples.NameOf(tiles) == "tiles";
        var passed = Passed(g);
        var layers = g.Layers ?? (sampleTiles
            ? new List<GameLayer> { new() { Image = "sample:mountains", Depth = 0.15 }, new() { Image = "sample:clouds", Depth = 0.25 }, new() { Image = "sample:hills", Depth = 0.4 } }
            : new List<GameLayer>());

        var (bodies, starts) = Bodies(g, tile, placed, (c, r) => (c + 0.5, r + 1));

        var plan = new GamePlan(g, tile, cells, tiles, bodies, layers)
        {
            Tracks = bodies.Select(_ => new List<GamePlan.Tick>()).ToArray(),
            TakenAt = bodies.Select(_ => double.NaN).ToArray(),
        };
        if (bodies.Count == 0) { plan.Last = 0.5; return plan; }

        bool Solid(int c, int r) => c < 0 || c >= columns || (r >= 0 && r < rows && cells[c, r] > 0 && !passed.Contains(cells[c, r]));
        bool Across(double x, double half, int r)
        {
            for (int c = (int)Math.Floor(x - half); c <= (int)Math.Floor(x + half - 1e-9); c++) if (Solid(c, r)) return true;
            return false;
        }
        bool Inside(double x, double y, double half, double height)
        {
            for (int r = (int)Math.Floor(y - height + 0.05); r <= (int)Math.Floor(y - 0.05); r++)
                if (Across(x, half, r)) return true;
            return false;
        }

        var movers = new List<Mover>();
        for (int b = 0; b < bodies.Count; b++)
        {
            if (bodies[b].Pickup) continue;
            var body = bodies[b];
            var m = new Mover
            {
                Body = b, X = starts[b].X, Y = starts[b].Y, Left = body.Sprite.Left, Speed = body.Sprite.Speed ?? WalkSpeed,
                Half = Math.Clamp(body.FrameWidth / (double)tile * 0.3, 0.2, 0.45), Height = Math.Max(0.4, body.FrameHeight / (double)tile * 0.9),
                Building = body.Building, Rise = body.Building ? 0 : 1,
            };
            // A building stands where it is put; everything else falls to the ground.
            m.Ground = m.Building || Across(m.X, m.Half, (int)Math.Round(m.Y));
            movers.Add(m);
        }
        string? lead = Lead(g);
        var assigned = AssignSteps(g, bodies, movers);
        var follow = movers.FirstOrDefault(m => bodies[m.Body].Name == (SpriteNamed(g, g.Follow ?? lead)?.Name ?? "") && !m.Building)
                     ?? movers.FirstOrDefault(m => !m.Building) ?? movers.FirstOrDefault();

        var sounds = new List<(double, string)>();
        var scores = new List<(double, int)>();
        var hearts = new List<(double, int)>();
        var taken = new List<(double, int, int)>();
        var notes = new List<string>();
        var stepTimes = g.Steps.Select(_ => (double.NaN, double.NaN)).ToArray();
        int score = 0, health = g.Health ?? 0;
        const double dt = 1 / GamePlan.Rate;
        double camX = 0, camY = 0, camVx = 0, camVy = 0;
        (double X, double Y) CameraTarget() => follow is null ? (columns / 2.0, rows / 2.0) : (follow.X + (follow.Left ? -1.5 : 1.5), follow.Y - 2);
        (camX, camY) = CameraTarget();
        double? quiet = null;
        int ticks = (int)(600 * GamePlan.Rate);
        double now = 0;

        void Finish(Mover m, double t)
        {
            stepTimes[m.DoingIndex].Item2 = t;
            m.Doing = null;
            m.Target = null;
            m.Next++;
        }

        for (int k = 0; k <= ticks; k++)
        {
            now = k * dt;
            double t = now;
            bool busy = false;
            foreach (var m in movers)
            {
                var body = bodies[m.Body];
                if (m.Gone) { RecordTick(plan, m); continue; }
                // The next step starts at its moment, or straight away; a jump waits until the sprite is on the ground.
                if (m.Doing is null && m.Next < m.Steps.Count)
                {
                    var (step, index) = m.Steps[m.Next];
                    double start = StartOf(step, index, words, stepTimes, assigned) ?? double.PositiveInfinity;
                    if (t + 1e-9 >= start && (Act(step) != "jump" || m.Ground))
                    {
                        m.Doing = step;
                        m.DoingIndex = index;
                        m.Since = t;
                        m.Blocked = false;
                        stepTimes[index] = (t, double.NaN);
                        if (step.At is not null && t - start > 1) notes.Add($"step {index + 1} starts {t - start:0.0} seconds after its word, as {body.Name} is still busy.");
                        if (step.Points is int points) { score += points; scores.Add((t, score)); }
                        string act0 = Act(step);
                        m.Target = step.To is { } to ? to + 0.5 : step.By is { } by ? m.X + by : null;
                        if (m.Target is { } target && Math.Abs(target - m.X) > 1e-6) m.Left = target < m.X;
                        m.StepClock = 1;
                        switch (act0)
                        {
                            case "jump":
                                // A jump to a column comes down on what is there: high enough to be a tile above it,
                                // and fast enough across to get there as it lands.
                                double high = step.Height ?? 3, rising = 0;
                                if (m.Target is { } aim)
                                {
                                    int column = Math.Clamp((int)Math.Floor(aim), 0, columns - 1);
                                    for (int r = Math.Max(0, (int)Math.Ceiling(m.Y - 12)); r < rows; r++)
                                        if (Solid(column, r)) { rising = m.Y - r; break; }
                                    high = Math.Max(high, rising + 1);
                                }
                                double rise = Math.Sqrt(2 * Gravity * (high + 0.3));
                                m.Vy = -rise;
                                m.Ground = false;
                                m.LeftGround = true;
                                m.Air = 0;
                                double airtime = (rise + Math.Sqrt(Math.Max(0, rise * rise - 2 * Gravity * rising))) / Gravity;
                                m.JumpVx = m.Target is { } goal ? Math.Clamp((goal - m.X) / airtime, -3 * m.Speed, 3 * m.Speed) : 0;
                                sounds.Add((t, "jump"));
                                break;
                            case "turn":
                                m.Left = !m.Left;
                                break;
                            case "build":
                                sounds.Add((t, "build"));
                                break;
                            case "hit":
                                m.FlashUntil = t + 1;
                                m.Vy = -7;
                                m.Ground = false;
                                m.Knock = m.Left ? 2.5 : -2.5;
                                sounds.Add((t, "hurt"));
                                if (g.Health is not null) { health = Math.Max(0, health - 1); hearts.Add((t, health)); }
                                break;
                        }
                    }
                }

                double vx = 0;
                string act = m.Doing is { } doing ? Act(doing) : "";
                double rate = 1;
                switch (act)
                {
                    case "walk" or "run":
                        if (m.Target is { } target)
                        {
                            double full = (act == "run" ? 2 : 1) * m.Speed;
                            // A run speeds up over the first part of a second.
                            double v = act == "run" ? full * Math.Min(1, 0.35 + 0.65 * (t - m.Since) / 0.7) : full;
                            rate = v / full;
                            vx = Math.Abs(target - m.X) <= v * dt ? (target - m.X) / dt : Math.Sign(target - m.X) * v;
                        }
                        break;
                    case "jump":
                        vx = m.JumpVx;
                        if (m.Target is { } aim && Math.Abs(aim - m.X) <= Math.Abs(vx) * dt) { vx = (aim - m.X) / dt; m.JumpVx = 0; }
                        break;
                    case "hit":
                        vx = m.Ground ? 0 : m.Knock;
                        break;
                }
                if (Math.Abs(vx) > 1e-9)
                {
                    double nx = m.X + vx * dt;
                    if (Inside(nx, m.Y, m.Half, m.Height))
                    {
                        if (!m.Blocked && act is "walk" or "run")
                            notes.Add($"{body.Name} is stopped by a wall near column {(int)Math.Floor(m.X)} (step {m.DoingIndex + 1}): add a jump, or walk to a nearer column.");
                        // A walk ends at a wall; a jump keeps pressing on, so it slides up past an edge and over.
                        m.Blocked = true;
                        vx = 0;
                        if (act is "walk" or "run") Finish(m, t);
                    }
                    else m.X = nx;
                }
                if (act is "walk" or "run" && m.Doing is not null && m.Target is { } done && Math.Abs(done - m.X) < 1e-6) Finish(m, t);

                if (act == "build") m.Rise = VideoPlan.Ease(Math.Min(1, (t - m.Since) / RiseSeconds));
                // Gravity: falling, landing on the top of a tile, bumping a head on one above.
                if (!m.Ground)
                {
                    m.Air += dt;
                    m.Vy = Math.Min(m.Vy + Gravity * dt, 30);
                    double ny = m.Y + m.Vy * dt;
                    if (m.Vy > 0)
                    {
                        int r = (int)Math.Floor(ny);
                        if (m.Y <= r + 1e-9 && ny > r + 1e-9 && Across(m.X, m.Half, r))
                        {
                            ny = r;
                            m.Ground = true;
                            m.Vy = 0;
                            if (m.Air > 0.15) sounds.Add((t, "land"));
                            m.Air = 0;
                        }
                    }
                    else if (m.Vy < 0)
                    {
                        double head = m.Y - m.Height, newHead = ny - m.Height;
                        int r = (int)Math.Floor(newHead);
                        if (head >= r + 1 - 1e-9 && newHead < r + 1 - 1e-9 && Across(m.X, m.Half, r))
                        {
                            ny = r + 1 + m.Height;
                            m.Vy = 0;
                        }
                    }
                    m.Y = ny;
                    if (m.Y > rows + 4)
                    {
                        m.Gone = true;
                        notes.Add($"{body.Name} falls off the bottom of the map near column {(int)Math.Floor(m.X)}.");
                        if (m.Doing is not null) Finish(m, t);
                        m.Next = m.Steps.Count;
                    }
                }
                else if (!m.Building && !Across(m.X, m.Half, (int)Math.Round(m.Y)))
                {
                    m.Ground = false;   // walked off an edge
                    m.Vy = 0;
                    m.Air = 0;
                }

                // Steps that end on the ground or after a time.
                if (m.Doing is { } now0)
                {
                    double age = t - m.Since;
                    switch (Act(now0))
                    {
                        case "jump" when m.Ground && age > dt:
                            if (m.Target is { } aimed && Math.Abs(aimed - m.X) > 0.5)
                                notes.Add($"{body.Name}'s jump (step {m.DoingIndex + 1}) lands at column {(int)Math.Floor(m.X)}, not {(int)Math.Floor(aimed)}: jump from nearer, or higher.");
                            Finish(m, t);
                            break;
                        case "hit" when m.Ground && age >= 0.35:
                        case "wait" when age >= (now0.Seconds ?? 1):
                        case "turn" when age >= 0.15:
                        case "build" when age >= RiseSeconds:
                        case "walk" or "run" when m.Target is null:
                            Finish(m, t);
                            break;
                        case "play":
                            var move = body.Moves.TryGetValue(now0.Move ?? "", out var mv) ? mv : null;
                            double length = move is null ? 0 : move.Loop ? now0.Seconds ?? move.Seconds : move.Seconds;
                            if (age >= length) Finish(m, t);
                            break;
                    }
                }

                // The move shown: in the air, walking, running, playing, hurt, or standing.
                short want = !m.Ground
                    ? act == "hit" ? MoveIndex(body, "hurt", "fall", "stand") : m.Vy < 0 ? MoveIndex(body, "jump", "fall", "stand") : MoveIndex(body, "fall", "jump", "stand")
                    : act switch
                    {
                        "walk" when m.Doing is not null => MoveIndex(body, "walk", "run", "stand"),
                        "run" when m.Doing is not null => MoveIndex(body, "run", "walk", "stand"),
                        "play" => MoveIndex(body, m.Doing?.Move ?? "stand"),
                        "hit" => MoveIndex(body, "hurt", "stand"),
                        _ => MoveIndex(body, "stand", "idle"),
                    };
                if (want != m.Move) { m.Move = want; m.MoveStart = t; }
                m.Rate = rate;

                // Footsteps while walking or running on the ground.
                if (m.Ground && Math.Abs(vx) > 1e-9 && act is "walk" or "run")
                {
                    m.StepClock += dt;
                    double every = act == "run" ? 0.2 / Math.Max(0.4, rate) : 0.3;
                    if (m.StepClock >= every) { sounds.Add((t, "step")); m.StepClock = 0; }
                }

                // Pickups touched by a sprite that has steps.
                if (m.Steps.Count > 0)
                    for (int p = 0; p < bodies.Count; p++)
                    {
                        if (!bodies[p].Pickup || !double.IsNaN(plan.TakenAt[p])) continue;
                        var (px, py) = starts[p];
                        double ph = bodies[p].FrameHeight / (double)tile;
                        if (Math.Abs(m.X - px) < m.Half + 0.35 && m.Y - m.Height < py - 0.15 && m.Y > py - ph + 0.15)
                        {
                            plan.TakenAt[p] = t;
                            score += bodies[p].Points;
                            scores.Add((t, score));
                            taken.Add((t, p, bodies[p].Points));
                            sounds.Add((t, "pickup"));
                        }
                    }
                busy |= m.Doing is not null || m.Next < m.Steps.Count || !m.Ground;
                RecordTick(plan, m);
            }
            for (int p = 0; p < bodies.Count; p++)
                if (bodies[p].Pickup)
                    plan.Tracks[p].Add(new GamePlan.Tick { X = (float)starts[p].X, Y = (float)starts[p].Y, Move = MoveIndex(bodies[p], "spin", "stand"), MoveStart = 0, Rate = 1, Rise = 1 });

            // The view follows softly (a spring that does not overshoot).
            var (tx, ty) = CameraTarget();
            const double w = 3.5;
            camVx += (w * w * (tx - camX) - 2 * w * camVx) * dt;
            camVy += (w * w * (ty - camY) - 2 * w * camVy) * dt;
            camX += camVx * dt;
            camY += camVy * dt;
            plan.Camera.Add(((float)camX, (float)camY));

            if (busy) quiet = null;
            else if (quiet is null) quiet = t;
            else if (t - quiet >= 1) break;
        }
        if (quiet is null && movers.Any(m => m.Next < m.Steps.Count || m.Doing is not null))
            notes.Add("some steps never finish within ten minutes: check that every walk can reach its column.");

        plan.Sounds = g.Sounds ? sounds : new List<(double, string)>();
        plan.Scores = scores;
        plan.Hearts = hearts;
        plan.Taken = taken;
        plan.Notes = notes.Distinct().ToList();
        plan.StepTimes = stepTimes;
        plan.Last = quiet ?? now;
        return plan;
    }

    private static void RecordTick(GamePlan plan, Mover m) =>
        plan.Tracks[m.Body].Add(new GamePlan.Tick
        {
            X = (float)m.X, Y = (float)m.Y, Left = m.Left, Move = m.Move, MoveStart = (float)m.MoveStart, Rate = (float)m.Rate, FlashUntil = (float)m.FlashUntil,
            Lift = (float)m.Lift, Rise = (float)m.Rise, Dir = (sbyte)m.Dir,
        });

    /// <summary>
    /// The sprites in the level: those the key places (pickups first, so they are drawn behind), then those placed
    /// with "at"; and where each starts.
    /// </summary>
    private static (List<GameBody> Bodies, List<(double X, double Y)> Starts) Bodies(Game g, int tile, List<(int Column, int Row, string Sprite)> placed,
        Func<double, double, (double X, double Y)> place)
    {
        var bodies = new List<GameBody>();
        var starts = new List<(double X, double Y)>();
        GameBody Make(string name, GameSprite s)
        {
            var (w, h, moves) = SheetOf(s, tile);
            return new GameBody(name, s, s.Sheet ?? "", w, h, moves, IsPickup(s), s.Points ?? 10)
            {
                Directions = s.Directions ?? (GameSamples.NameOf(s.Sheet) == "walker" ? 8 : 1),
                Building = IsBuilt(g, name),
                Foot = s.Foot ?? (GameSamples.NameOf(s.Sheet) is { } sample && GameSamples.SheetNamed(sample) is { } own ? own.Foot : tile / 4),
            };
        }
        foreach (var (column, row, sprite) in placed.OrderBy(p => SpriteNamed(g, p.Sprite) is { } s && IsPickup(s.Sprite) ? 0 : 1))
            if (SpriteNamed(g, sprite) is { } found)
            {
                bodies.Add(Make(found.Name, found.Sprite));
                starts.Add(place(column, row));
            }
        foreach (var (name, s) in g.Sprites.OrderBy(p => IsPickup(p.Value) ? 0 : 1))
            if (s.At is { Count: 2 } at)
            {
                int index = IsPickup(s) ? bodies.FindLastIndex(b => b.Pickup) + 1 : bodies.Count;
                bodies.Insert(index, Make(name, s));
                starts.Insert(index, place(at[0], Math.Floor(at[1])));
            }
        return (bodies, starts);
    }

    /// <summary>
    /// Each step to its sprite (the lead sprite when it names none); a sprite placed more than once takes them on its
    /// first. Says which steps a sprite does.
    /// </summary>
    private static bool[] AssignSteps(Game g, List<GameBody> bodies, List<Mover> movers)
    {
        string? lead = Lead(g);
        var assigned = new bool[g.Steps.Count];
        foreach (var (step, k) in g.Steps.Select((x, k) => (x, k)))
        {
            var name = SpriteNamed(g, step.Sprite ?? lead)?.Name;
            if (movers.FirstOrDefault(m => bodies[m.Body].Name == name) is { } mover)
            {
                mover.Steps.Add((step, k));
                assigned[k] = true;
            }
        }
        return assigned;
    }

    /// <summary>
    /// When a step may start: at its moment; else as the step before it starts ("together") or ends; the first at half
    /// a second. Null while that is not known yet.
    /// </summary>
    private static double? StartOf(GameStep step, int index, IReadOnlyList<TimedWord> words, (double Start, double End)[] times, bool[] assigned)
    {
        if (LessonSchedule.Time(step.At, words) is { } at) return at;
        // The step before it that some sprite does (a step for a sprite that cannot move is passed over).
        int k = index - 1;
        while (k >= 0 && !assigned[k]) k--;
        if (k < 0) return 0.5;
        double before = step.Together ? times[k].Start : times[k].End;
        return double.IsNaN(before) ? null : before;
    }

    /// <summary>The first of the moves named that the sprite has (its first move when it has none of them).</summary>
    private static short MoveIndex(GameBody b, params string[] names)
    {
        foreach (var n in names)
            for (short i = 0; i < b.MoveNames.Count; i++)
                if (b.MoveNames[i].Equals(n, StringComparison.OrdinalIgnoreCase)) return i;
        return (short)(b.MoveNames.Count > 0 ? 0 : -1);
    }
}
