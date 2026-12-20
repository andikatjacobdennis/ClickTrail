namespace ClickTrail.Core.Video;

/// <summary>
/// Game scenes seen from above at an angle: units that walk across the grid in eight directions along a way round
/// what is in the way, hop, turn and play their moves, buildings that rise from the ground, and pickups.
/// </summary>
public static partial class Games
{
    /// <summary>Tiles a second a unit walks, seen from above, unless its sprite says.</summary>
    public const double AboveSpeed = 2.5;
    /// <summary>How long a building takes to rise.</summary>
    public const double RiseSeconds = 1.2;
    /// <summary>How long a hop takes.</summary>
    public const double HopSeconds = 0.45;

    /// <summary>The tile numbers units cannot cross, seen from above.</summary>
    public static IReadOnlySet<int> Blocked(Game g) =>
        new HashSet<int>(g.Block ?? (GameSamples.NameOf(g.Tiles is { Length: > 0 } t ? t : "sample") == "tiles" ? GameSamples.Blocked.ToList() : new List<int>()));

    /// <summary>The direction (0 east, then clockwise round the screen to 7 north-east) of a move across the grid.</summary>
    public static int DirectionOf(double dx, double dy)
    {
        double sx = dx - dy, sy = (dx + dy) / 2;
        return ((int)Math.Round(Math.Atan2(sy, sx) / (Math.PI / 4)) % 8 + 8) % 8;
    }

    /// <summary>
    /// The shortest way from one cell to another across open cells, moving to any of the eight cells round (never
    /// across the corner of a cell that is not open); the cells after the first, or null when there is no way.
    /// </summary>
    public static List<(int C, int R)>? Way(Func<int, int, bool> open, (int C, int R) from, (int C, int R) to, int columns, int rows)
    {
        if (from == to) return new List<(int, int)>();
        if (!open(to.C, to.R)) return null;
        var cost = new Dictionary<(int, int), double> { [from] = 0 };
        var came = new Dictionary<(int, int), (int, int)>();
        var queue = new PriorityQueue<(int C, int R), double>();
        queue.Enqueue(from, 0);
        double Guess((int C, int R) a)
        {
            double dx = Math.Abs(a.C - to.C), dy = Math.Abs(a.R - to.R);
            return Math.Max(dx, dy) + (Math.Sqrt(2) - 1) * Math.Min(dx, dy);
        }
        while (queue.TryDequeue(out var at, out _))
        {
            if (at == to)
            {
                var way = new List<(int, int)>();
                for (var c = at; c != from; c = came[c]) way.Add(c);
                way.Reverse();
                return way;
            }
            for (int dc = -1; dc <= 1; dc++)
                for (int dr = -1; dr <= 1; dr++)
                {
                    if (dc == 0 && dr == 0) continue;
                    var next = (C: at.C + dc, R: at.R + dr);
                    if (next.C < 0 || next.R < 0 || next.C >= columns || next.R >= rows || !open(next.C, next.R)) continue;
                    if (dc != 0 && dr != 0 && (!open(at.C + dc, at.R) || !open(at.C, at.R + dr))) continue;
                    double through = cost[at] + (dc != 0 && dr != 0 ? Math.Sqrt(2) : 1);
                    if (cost.TryGetValue(next, out var known) && known <= through) continue;
                    cost[next] = through;
                    came[next] = at;
                    queue.Enqueue(next, through + Guess(next));
                }
        }
        return null;
    }

    private static GamePlan PlanAbove(Game g, IReadOnlyList<TimedWord> words)
    {
        int tile = g.Tile is >= 4 and <= 128 ? g.Tile : 16;
        var (cells, placed) = Cells(g);
        int columns = cells.GetLength(0), rows = cells.GetLength(1);
        string tiles = g.Tiles is { Length: > 0 } t0 ? t0 : "sample";
        string source = GameSamples.NameOf(tiles) == "tiles" ? "sample:ground" : tiles;
        var blocked = Blocked(g);
        var (bodies, starts) = Bodies(g, tile, placed, (c, r) => (c + 0.5, r + 0.5));
        var plan = new GamePlan(g, tile, cells, source, bodies, Array.Empty<GameLayer>())
        {
            Tracks = bodies.Select(_ => new List<GamePlan.Tick>()).ToArray(),
            TakenAt = bodies.Select(_ => double.NaN).ToArray(),
        };
        if (bodies.Count == 0) { plan.Last = 0.5; return plan; }

        var standing = new bool[columns, rows];
        bool Open(int c, int r) => c >= 0 && r >= 0 && c < columns && r < rows && cells[c, r] > 0 && !blocked.Contains(cells[c, r]) && !standing[c, r];

        var movers = new List<Mover>();
        for (int b = 0; b < bodies.Count; b++)
        {
            if (bodies[b].Pickup) continue;
            var body = bodies[b];
            movers.Add(new Mover
            {
                Body = b, X = starts[b].X, Y = starts[b].Y, Speed = body.Sprite.Speed ?? AboveSpeed, Half = 0.3, Height = 1, Ground = true,
                Dir = body.Sprite.Left ? 4 : 2, Building = body.Building, Rise = body.Building ? 0 : 1,
            });
        }
        var assigned = AssignSteps(g, bodies, movers);
        string? lead = Lead(g);
        var follow = movers.FirstOrDefault(m => bodies[m.Body].Name == (SpriteNamed(g, g.Follow ?? lead)?.Name ?? "") && !m.Building)
                     ?? movers.FirstOrDefault(m => !m.Building) ?? movers[0];

        var sounds = new List<(double, string)>();
        var scores = new List<(double, int)>();
        var hearts = new List<(double, int)>();
        var taken = new List<(double, int, int)>();
        var notes = new List<string>();
        var stepTimes = g.Steps.Select(_ => (double.NaN, double.NaN)).ToArray();
        int score = 0, health = g.Health ?? 0;
        const double dt = 1 / GamePlan.Rate;
        double camX = follow.X, camY = follow.Y, camVx = 0, camVy = 0;
        double? quiet = null;
        double now = 0;
        void Finish(Mover m, double t)
        {
            stepTimes[m.DoingIndex].Item2 = t;
            m.Doing = null;
            m.Way = null;
            m.Next++;
        }

        for (int k = 0; k <= (int)(600 * GamePlan.Rate); k++)
        {
            double t = now = k * dt;
            bool busy = false;
            foreach (var m in movers)
            {
                var body = bodies[m.Body];
                if (m.Doing is null && m.Next < m.Steps.Count)
                {
                    var (step, index) = m.Steps[m.Next];
                    double start = StartOf(step, index, words, stepTimes, assigned) ?? double.PositiveInfinity;
                    if (t + 1e-9 >= start)
                    {
                        m.Doing = step;
                        m.DoingIndex = index;
                        m.Since = t;
                        stepTimes[index] = (t, double.NaN);
                        if (step.At is not null && t - start > 1) notes.Add($"step {index + 1} starts {t - start:0.0} seconds after its word, as {body.Name} is still busy.");
                        if (step.Points is int points) { score += points; scores.Add((t, score)); }
                        m.StepClock = 1;
                        switch (Act(step))
                        {
                            case "walk" or "run" when step.Cell is { Count: 2 } cell:
                                var from = ((int)Math.Floor(m.X), (int)Math.Floor(m.Y));
                                var to = ((int)Math.Floor(cell[0]), (int)Math.Floor(cell[1]));
                                m.Way = Way(Open, from, to, columns, rows)?.Select(p => (p.C + 0.5, p.R + 0.5)).ToList();
                                if (m.Way is null)
                                {
                                    notes.Add($"{body.Name} finds no way from [{from.Item1}, {from.Item2}] to [{to.Item1}, {to.Item2}] (step {index + 1}): something is in the way, or the cell is not open ground.");
                                    Finish(m, t);
                                }
                                break;
                            case "jump":
                                sounds.Add((t, "jump"));
                                break;
                            case "turn":
                                m.Dir = (m.Dir + 4) % 8;
                                break;
                            case "hit":
                                m.FlashUntil = t + 1;
                                sounds.Add((t, "hurt"));
                                if (g.Health is not null) { health = Math.Max(0, health - 1); hearts.Add((t, health)); }
                                break;
                            case "build":
                                standing[(int)Math.Floor(m.X), (int)Math.Floor(m.Y)] = true;
                                sounds.Add((t, "build"));
                                break;
                        }
                    }
                }

                string act = m.Doing is { } doing ? Act(doing) : "";
                double age = t - m.Since, rate = 1, moved = 0;
                m.Lift = 0;
                switch (act)
                {
                    case "walk" or "run" when m.Way is { } way:
                    {
                        double full = (act == "run" ? 2 : 1) * m.Speed;
                        double v = act == "run" ? full * Math.Min(1, 0.35 + 0.65 * age / 0.7) : full;
                        rate = v / full;
                        double left = v * dt;
                        while (left > 1e-12 && way.Count > 0)
                        {
                            var (wx, wy) = way[0];
                            double dx = wx - m.X, dy = wy - m.Y, d = Math.Sqrt(dx * dx + dy * dy);
                            if (d > 1e-9) m.Dir = DirectionOf(dx, dy);
                            if (d <= left) { m.X = wx; m.Y = wy; way.RemoveAt(0); left -= d; moved += d; }
                            else { m.X += dx / d * left; m.Y += dy / d * left; moved += left; left = 0; }
                        }
                        if (way.Count == 0) Finish(m, t);
                        break;
                    }
                    case "jump":
                        double u = age / HopSeconds;
                        m.Lift = 4 * (m.Doing!.Height ?? 0.6) * u * (1 - u);
                        if (u >= 1) { m.Lift = 0; sounds.Add((t, "land")); Finish(m, t); }
                        break;
                    case "hit":
                        double h = age / 0.3;
                        m.Lift = h < 1 ? 1.2 * h * (1 - h) : 0;
                        if (age >= 0.4) Finish(m, t);
                        break;
                    case "build":
                        m.Rise = VideoPlan.Ease(Math.Min(1, age / RiseSeconds));
                        if (age >= RiseSeconds) { m.Rise = 1; sounds.Add((t, "land")); Finish(m, t); }
                        break;
                    case "wait" when age >= (m.Doing!.Seconds ?? 1):
                    case "turn" when age >= 0.15:
                        Finish(m, t);
                        break;
                    case "play":
                        var move = body.Moves.TryGetValue(m.Doing!.Move ?? "", out var mv) ? mv : null;
                        if (age >= (move is null ? 0 : move.Loop ? m.Doing.Seconds ?? move.Seconds : move.Seconds)) Finish(m, t);
                        break;
                }

                short want = moved > 0 ? MoveIndex(body, act == "run" ? "run" : "walk", "walk", "stand")
                    : act switch
                    {
                        "play" when m.Doing is not null => MoveIndex(body, m.Doing.Move ?? "stand"),
                        "hit" => MoveIndex(body, "hurt", "stand"),
                        "jump" => MoveIndex(body, "jump", "stand"),
                        _ => MoveIndex(body, "stand", "idle"),
                    };
                if (want != m.Move) { m.Move = want; m.MoveStart = t; }
                m.Rate = rate;

                if (moved > 0)
                {
                    m.StepClock += dt;
                    double every = act == "run" ? 0.2 / Math.Max(0.4, rate) : 0.32;
                    if (m.StepClock >= every) { sounds.Add((t, "step")); m.StepClock = 0; }
                }

                if (m.Steps.Count > 0 && !m.Building)
                    for (int p = 0; p < bodies.Count; p++)
                    {
                        if (!bodies[p].Pickup || !double.IsNaN(plan.TakenAt[p])) continue;
                        if (Math.Abs(m.X - starts[p].X) < 0.6 && Math.Abs(m.Y - starts[p].Y) < 0.6)
                        {
                            plan.TakenAt[p] = t;
                            score += bodies[p].Points;
                            scores.Add((t, score));
                            taken.Add((t, p, bodies[p].Points));
                            sounds.Add((t, "pickup"));
                        }
                    }
                busy |= m.Doing is not null || m.Next < m.Steps.Count;
                RecordTick(plan, m);
            }
            for (int p = 0; p < bodies.Count; p++)
                if (bodies[p].Pickup)
                    plan.Tracks[p].Add(new GamePlan.Tick { X = (float)starts[p].X, Y = (float)starts[p].Y, Move = MoveIndex(bodies[p], "spin", "stand"), Rate = 1, Rise = 1, Dir = 2 });

            const double w = 3.5;
            camVx += (w * w * (follow.X - camX) - 2 * w * camVx) * dt;
            camVy += (w * w * (follow.Y - camY) - 2 * w * camVy) * dt;
            camX += camVx * dt;
            camY += camVy * dt;
            plan.Camera.Add(((float)camX, (float)camY));

            if (busy) quiet = null;
            else if (quiet is null) quiet = t;
            else if (t - quiet >= 1) break;
        }
        if (quiet is null && movers.Any(m => m.Next < m.Steps.Count || m.Doing is not null))
            notes.Add("some steps never finish within ten minutes.");

        plan.Sounds = g.Sounds ? sounds : new List<(double, string)>();
        plan.Scores = scores;
        plan.Hearts = hearts;
        plan.Taken = taken;
        plan.Notes = notes.Distinct().ToList();
        plan.StepTimes = stepTimes;
        plan.Last = quiet ?? now;
        return plan;
    }
}
