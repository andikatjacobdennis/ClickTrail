using System.Globalization;

namespace ClickTrail.Core.Video;

internal sealed partial class HistoryDrawing
{
    /// <summary>A commit coming into a copy: when it sets off, when it is there, and how it comes.</summary>
    private sealed record Arrival(string Id, double At, double Land, string How);

    /// <summary>One step's movements, in seconds from when its command has been typed.</summary>
    private sealed record Beat(IReadOnlyList<Arrival> Mine, IReadOnlyList<Arrival> Theirs, double Flags, double End);

    public FigurePlan Draw()
    {
        Measure();
        _sheet = new FigureSheet(_width, _height);
        if (_graph) foreach (var c in Shown) Ground(c);
        var line = _commands ? _sheet.Commands(0, 0, _width, Bar, "$", 28) : null;
        var note = _sheet.Label(_width / 2, (_commands ? Bar + 8 : 0) + NoteHigh / 2, _width - 24, "", _in.Tall ? 29 : 26, "soft", "center", "regular", _in.Tall ? 2 : 1);
        note.Name = "note";

        double end = 0.8;
        double[] times;
        if (_h.Steps.Count == 0) times = Build(note, ref end);
        else
        {
            Begin();
            double Typing(int k) => _commands && _story.Moves[k]?.Command is { } typed ? Math.Clamp(typed.Length * 0.045, 0.3, 2.4) + 0.3 : 0.1;
            var beats = Enumerable.Range(0, _h.Steps.Count).Select(BeatOf).ToList();
            times = _in.Steps(_h.Steps.Select(s => s.At).ToList(), beats.Select((b, k) => Typing(k) + b.End).ToList());
            for (int k = 0; k < times.Length; k++)
            {
                double t = times[k];
                string said = _h.Steps[k].Note ?? (_story.Moves[k] is { } move ? Came(move, _h.Steps[k]) : "");
                bool refused = _story.Moves[k]?.Fault is not null;
                if (_story.Moves[k]?.Command is { } command && line is not null)
                {
                    // What was said before belongs to the command before.
                    if (note.LastText.Length > 0) note.Say(t, "", 0.15);
                    line.Type(t, command);
                }
                double act = t + Typing(k);
                note.Paint(act - 0.01, ink: refused ? "bad" : "soft", seconds: 0);
                note.Say(act, said);
                if (refused) _sounds.Add((act, "tock"));
                Act(k, beats[k], act);
                end = Math.Max(end, act + beats[k].End);
            }
            if (line is not null) { _keys.AddRange(line.Keys); _otherKeys.AddRange(line.OtherKeys); }
        }
        var notes = new List<string>();
        if (_graph && _mine.Places > _mine.Seen * 2.5)
            notes.Add($"{_mine.Places} commits are more than can be followed: {(_mine.Seen == 1 ? "only one is" : $"about {_mine.Seen} are")} seen at once. Show fewer{(_places ? " (or fewer files)" : "")}{(_up ? "" : ", or draw them one a row (\"direction\": \"up\")")}.");
        return new FigurePlan(_sheet) { Steps = times, Keys = _keys, OtherKeys = _otherKeys, Sounds = _sounds, End = end + 0.2, Notes = notes };
    }

    private IEnumerable<Copy> Shown => _remote ? new[] { _theirs, _mine } : new[] { _mine };
    private string Background => _remote ? "panel" : "back";

    /// <summary>A copy's own ground: its frame and name when there are two, and the window its commits move behind when they do not all fit.</summary>
    private void Ground(Copy c)
    {
        double title = _titleHigh;
        if (_remote)
        {
            var panel = _sheet.Area(c.Left, c.Top, c.Width, c.Height, "", "panel", "line");
            (panel.Corner, panel.Name, panel.Layer) = (14, c.Away ? "remote copy" : "your copy", -2);
            bool beside = _titleWide > 0;
            string called = c.Away ? $"Remote copy{(beside ? "\n" : " ")}({HistoryFamily.Cut(_states.Select(s => s.Remote).LastOrDefault(r => r is not null) ?? "origin", 12)})" : "Your copy";
            var name = beside ? _sheet.Label(18, c.Top + c.Height / 2, _titleWide - 8, called, _size * 1.1, "soft", "left", "semibold", 2) : _sheet.Label(c.Left + 20, c.Top + title / 2 + 4, Math.Min(500, c.Width - 40), called, _size * 1.1, "soft", "left", "semibold");
            (name.Icon, name.Layer, name.Name) = (c.Away ? "cloud" : "laptop", -1, c.Away ? "remote copy's name" : "your copy's name");
        }
        c.Track = _sheet.Box(_width / 2, _height / 2, 10, 10, "", "none", "none");
        (c.Track.Shape, c.Track.Name) = ("none", c.Away ? "remote track" : "track");
        if (c.Places > c.Seen)
        {
            c.Window = _up ? _sheet.Area(c.Left, c.Top + title, c.Width, c.Height - title, "", "none", "none") : _sheet.Area(_titleWide + Margin - 4, c.Top + title, _width - _titleWide - Margin * 2 + 8, c.Height - title, "", "none", "none");
            (c.Window.Clips, c.Window.Corner, c.Window.Name) = (true, 0, c.Away ? "remote window" : "window");
            c.Track.On(c.Window);
        }
    }

    // ------------------------------------------------------------------ a commit and its lines

    /// <summary>A commit as it stands in a copy: its dot, its id and message, and the lines from the commits before it.</summary>
    /// <param name="at">When it comes in; null when it is there from the start.</param>
    private void Appear(Copy c, string id, double? at, string how)
    {
        var commit = _repo[id];
        var (x, y) = PlaceOf(c, id);
        string colour = Colour(LineOf(id)), who = (c.Away ? "remote " : "") + id;
        var parts = c.Parts[id] = new List<Figure>();
        Figure Put(Figure f, int layer, string name) { f.On(c.Track!); (f.Layer, f.Name) = (layer, name); parts.Add(f); return f; }

        var dot = Put(_sheet.Box(x, y, _dot, _dot, _inside ? id : "", colour, "none", "on-" + colour, _size * 1.05), 3, "commit " + who);
        (dot.Shape, dot.Font, dot.Pad) = ("circle", "code", 2);
        c.Dots[id] = dot;
        if (at is { } t) dot.Show(t, how, how == "pop" ? 0.4 : 0.05);
        if (commit.After.Count > 1 && !_inside)
        {
            // A merge is told apart by its hollow middle.
            var hole = _sheet.Box(x, y, _dot * 0.42, _dot * 0.42, "", Background, "none").On(dot);
            (hole.Shape, hole.Layer) = ("circle", 4);
        }
        if (_up)
        {
            if (!_inside) Words(_sheet.Label(c.WordsLeft, y, _idWide, id, _size, "soft", "left", "code"), "id " + who);
            if (!c.Away || Over) Words(_sheet.Label(c.MessageLeft, y, c.MessageWide, Fitting(MessageOf(id), c.MessageWide, _size, 1), _size, "ink", "left"), "message " + who);
        }
        else
        {
            double under = y + _dot / 2 + 8;
            if (!_inside) Words(_sheet.Label(x, under + _idHigh / 2, _step - 8, id, _size, "soft", "center", "code"), "id " + who);
            if (!c.Away)
            {
                var said = _sheet.Label(x, under + _idHigh + _wordsHigh / 2, _messageWide, Fitting(MessageOf(id), _messageWide, _size, _wordLines), _size, "ink", "center", "regular", _wordLines);
                (said.H, said.Rise) = (_wordsHigh, "top");
                Words(said, "message " + who);
            }
        }
        void Words(Figure f, string name) { Put(f, 3, name); if (at is { } when) f.Show(when + 0.1, "fade", 0.35); }

        var lines = c.Lines[id] = new List<Figure>();
        foreach (var (before, k) in commit.After.Where(c.Since.ContainsKey).Select((p, k) => (p, k)))
        {
            var way = _sheet.Lines(WayOf(c, before, id, k == 0), k == 0 ? colour : Colour(LineOf(before)), "none", Math.Max(4, _size * 0.27));
            way.On(c.Track!);
            // A line that leaves its lane, or joins another, goes under the one that runs along there; and a far one under a near one,
            // so that where they part from the same commit each is seen as far as its own lane.
            (way.Layer, way.Name) = (Math.Max(-1, 2 - Math.Abs(c.Lane[before] - c.Lane[id])), $"line {(c.Away ? "remote " : "")}{before}-{id}");
            if (at is { } when) way.Show(when, "draw", 0.4);
            lines.Add(way);
        }
        if (commit.Cut)
        {
            // Older commits are not shown: the line comes from before.
            double r = _dot / 2 + 3, far = c.Step * 0.42;
            var older = _up ? _sheet.Lines(FormattableString.Invariant($"M{x:0.##},{y + far:0.##} V{y + r:0.##}"), colour) : _sheet.Lines(FormattableString.Invariant($"M{x - far:0.##},{y:0.##} H{x - r:0.##}"), colour);
            older.On(c.Track!);
            (older.Dashed, older.Layer, older.Thick, older.Name) = (true, 1, Math.Max(3, _size * 0.2), "older " + who);
            if (at is { } when) older.Show(when);
            lines.Add(older);
        }
    }

    /// <summary>The way from a commit to the one after it: straight in its lane; else out of its lane right after it, or into the other just before.</summary>
    private string WayOf(Copy c, string from, string to, bool first)
    {
        var (px, py) = PlaceOf(c, from);
        var (cx, cy) = PlaceOf(c, to);
        double r = _dot / 2 + 3;
        int a = c.Lane[from], b = c.Lane[to], start = _along[from], end = _along[to];
        string S(FormattableString s) => FormattableString.Invariant(s);
        if (a == b) return _up ? S($"M{px:0.##},{py - r:0.##} V{cy + r:0.##}") : S($"M{px + r:0.##},{py:0.##} H{cx - r:0.##}");
        bool freeThere = Free(c, b, start, end, to), freeHere = Free(c, a, start, end, to), early = first ? freeThere || !freeHere : !freeHere && freeThere;
        if (_up)
        {
            double mid = early ? py - c.Step / 2 : cy + c.Step / 2, turn = Math.Max(1, Math.Min(Math.Min(14, Math.Abs(cx - px) / 2), Math.Min(py - r - mid, mid - cy - r))), way = Math.Sign(cx - px) * turn;
            return S($"M{px:0.##},{py - r:0.##} V{mid + turn:0.##} Q{px:0.##},{mid:0.##} {px + way:0.##},{mid:0.##} H{cx - way:0.##} Q{cx:0.##},{mid:0.##} {cx:0.##},{mid - turn:0.##} V{cy + r:0.##}");
        }
        else
        {
            double mid = early ? px + c.Step / 2 : cx - c.Step / 2, turn = Math.Max(1, Math.Min(Math.Min(22, Math.Abs(cy - py) / 2), Math.Min(mid - px - r, cx - r - mid))), way = Math.Sign(cy - py) * turn;
            return S($"M{px + r:0.##},{py:0.##} H{mid - turn:0.##} Q{mid:0.##},{py:0.##} {mid:0.##},{py + way:0.##} V{cy - way:0.##} Q{mid:0.##},{cy:0.##} {mid + turn:0.##},{cy:0.##} H{cx - r:0.##}");
        }
    }

    // ------------------------------------------------------------------ labels

    /// <summary>Where the labels of a state go.</summary>
    private List<Flag> Laid(Copy c, HistoryState s)
    {
        var flags = FlagsAt(c, s);
        if (_up)
        {
            foreach (var g in flags.GroupBy(f => f.Commit))
            {
                double y = PlaceOf(c, g.Key).Y + (c.SameLine ? 0 : _size * 0.7 + 4 + _flagHigh / 2), x = c.FlagsLeft;
                // Where you are comes first, then the branch, then the rest.
                foreach (var f in g.Reverse()) { (f.X, f.Y) = (x + f.Width / 2, y); x += f.Width + 8; }
            }
            return flags;
        }
        Levels(c, flags);
        foreach (var f in flags)
        {
            var (x, y) = PlaceOf(c, f.Commit);
            f.Y = y - _dot / 2 - 12 - f.Y * (_flagHigh + 4) - f.High / 2;
            f.X = c.Places > c.Seen ? x : Math.Clamp(x, f.Width / 2 + 4, _width - f.Width / 2 - 4);
        }
        return flags;
    }

    /// <summary>The labels go where they belong at a state: new ones come in, those that are gone leave, the others move.</summary>
    private void Flags(Copy c, HistoryState s, double? at)
    {
        var now = Laid(c, s).Where(f => !Outside(c, s, f.Commit)).ToList();
        int fresh = 0;
        foreach (var f in now)
        {
            var (dotX, dotY) = PlaceOf(c, f.Commit);
            double foot = dotY - _dot / 2 - 2, low = f.Y + f.High / 2 - 2, stemHigh = Math.Max(1, foot - low);
            if (!c.Flags.TryGetValue(f.Key, out var known))
            {
                var flag = _sheet.Box(f.X, f.Y, f.Width, f.High, f.Text, f.Fill, f.Edge, f.Ink, _size).On(c.Track!);
                (flag.Shape, flag.Corner, flag.Font, flag.Icon, flag.IconSize, flag.Layer, flag.Pad) = (f.Key == "head" && f.Places == 1 ? "pill" : "box", f.Places > 1 ? 14 : 8, f.Bold ? "semibold" : "regular", f.Icon, _size * 1.05, 6, 4);
                flag.Lines = f.Places;
                flag.Name = (c.Away ? "remote " : "") + f.Key;
                Figure? stem = null;
                if (!_up)
                {
                    stem = _sheet.Box(dotX, low + stemHigh / 2, 3, stemHigh, "", f.Key == "head" ? f.Fill : f.Edge, "none").On(c.Track!);
                    (stem.Corner, stem.Layer) = (0, 2);
                }
                if (at is { } t) { flag.Show(t + fresh * 0.12, "pop", 0.35); stem?.Show(t + fresh * 0.12, "fade", 0.25); fresh++; }
                c.Flags[f.Key] = (flag, stem);
                continue;
            }
            double when = at ?? 0, seconds = at is null ? 0 : Labels;
            var (label, pole) = known;
            if (label.LastText != f.Text)
            {
                label.Say(when, f.Text).Resize(when, f.Width, seconds: 0.3).Paint(when, f.Fill, ink: f.Ink);
                if (f.Key == "head") pole?.Paint(when, f.Fill);
            }
            if (c.Gone.Remove(f.Key))
            {
                label.Move(when, f.X, f.Y, 0).Fade(when + 0.01, 1, 0.3);
                pole?.Move(when, dotX, low + stemHigh / 2, 0).Resize(when, h: stemHigh, seconds: 0).Fade(when + 0.01, 1, 0.3);
            }
            else if (Math.Abs(label.LastX - f.X) > 0.5 || Math.Abs(label.LastY - f.Y) > 0.5)
            {
                label.Move(when, f.X, f.Y, seconds);
                pole?.Move(when, dotX, low + stemHigh / 2, seconds).Resize(when, h: stemHigh, seconds: seconds);
            }
        }
        foreach (var key in c.Flags.Keys.Where(k => now.All(f => f.Key != k) && !c.Gone.Contains(k)).ToList())
        {
            c.Gone.Add(key);
            c.Flags[key].Flag.Hide(at ?? 0, 0.3);
            c.Flags[key].Stem?.Hide(at ?? 0, 0.3);
        }
    }

    // ------------------------------------------------------------------ the start

    /// <summary>What is there before the first step.</summary>
    private void Begin()
    {
        var s = _states[0];
        if (_graph)
            foreach (var c in Shown)
            {
                foreach (var id in c.Commits.Where(id => c.Since[id] == 0))
                {
                    Appear(c, id, null, "none");
                    if (!Kept(c, s).Contains(id)) LeaveBehind(c, id, 0, 0);
                }
                Flags(c, s, null);
                double shift = ShiftAt(c, s);
                if (shift > 0) c.Track!.Move(0, _up ? null : c.Track.X - shift, _up ? c.Track.Y + shift : null, 0);
                Edge(c, s, 0, 0);
            }
        if (_places) Cards(0, null);
    }

    /// <summary>Without steps the history builds itself up, one commit after another, then its labels come.</summary>
    private double[] Build(Figure note, ref double end)
    {
        double speech = _in.Words.Count > 0 ? _in.Words[^1].End : 4;
        int n = Math.Max(1, _along.Count);
        double start = 0.7, pace = Math.Clamp((speech - start - 1.2) / n, 0.14, 0.45);
        if (!string.IsNullOrWhiteSpace(_h.Repository))
            note.Text = _repo.Commits.Any(c => c.Cut) ? $"The last {_along.Count} commits" : _along.Count == 1 ? "Its only commit" : $"All its {_along.Count} commits";
        if (_graph)
            foreach (var c in Shown)
                foreach (var id in c.Commits)
                {
                    double at = start + _along[id] * pace;
                    Appear(c, id, at, "pop");
                    int over = c.Place[id] + 1 - c.Seen;
                    if (over > 0) c.Track!.Move(at - pace * 0.2, _up ? null : c.Track.X - over * c.Step, _up ? c.Track.Y + over * c.Step : null, pace, ease: Ease.Line);
                }
        double labels = start + n * pace + 0.2;
        if (_graph)
            foreach (var c in Shown)
            {
                double shift = ShiftAt(c, _states[0]);
                bool moves = c.Places > c.Seen;
                if (moves) c.Track!.Move(labels - 0.1, _up ? null : c.Track.X - shift, _up ? c.Track.Y + shift : null, 0.4);
                Flags(c, _states[0], labels + (moves ? 0.4 : 0));
            }
        if (_places) Cards(0, labels);
        end = labels + 1.4;
        return new[] { start, labels };
    }

    // ------------------------------------------------------------------ a step

    /// <summary>What comes into a copy at a step, one after another.</summary>
    private List<Arrival> Arrivals(Copy c, Copy other, int step, double from)
    {
        var made = new List<Arrival>();
        var fresh = c.Commits.Where(id => c.Since[id] == step + 1).ToList();
        double next = from;
        int k = 0;
        foreach (var id in fresh.Where(Travels)) { double at = from + k++ * 0.16; made.Add(new(id, at, at + Travel, "travel")); next = at + Travel + 0.1; }
        foreach (var id in fresh.Where(id => !Travels(id)))
        {
            var commit = _repo[id];
            if (commit.CopyOf is { } old && c.Since.TryGetValue(old, out int since) && since <= step)
            {
                bool instead = _instead.Contains(id);
                double takes = instead ? 0.45 : Flight;
                made.Add(new(id, next, next + takes, instead ? "replace" : "fly"));
                next += takes + 0.2;
            }
            else { made.Add(new(id, next, next, "pop")); next += 0.45; }
        }
        return made;
        bool Travels(string id) => _remote && other.Since.TryGetValue(id, out int since) && since <= step;
    }

    private Beat BeatOf(int step)
    {
        if (!_graph) return new Beat(Array.Empty<Arrival>(), Array.Empty<Arrival>(), 0, 0.9);
        double from = Shown.Any(c => Math.Abs(ShiftAt(c, _states[step + 1]) - ShiftAt(c, _states[step])) > 0.5) ? 0.55 : 0;
        var mine = Arrivals(_mine, _theirs, step, from);
        var theirs = _remote ? Arrivals(_theirs, _mine, step, from) : new();
        double landed = mine.Concat(theirs).Select(a => a.Land).DefaultIfEmpty(from).Max();
        bool many = mine.Count + theirs.Count > 0;
        double flags = landed + (many ? 0.12 : 0), end = flags + Labels + 0.1;
        if (Shown.Any(c => c.Until.Any(u => u.Value == step + 1) || Kept(c, _states[step + 1]).Any(id => c.Since[id] <= step && !Kept(c, _states[step]).Contains(id)))) end += 0.4;
        if (_story.Moves[step] is { Lit.Count: > 0 } looks) end = Math.Max(end, looks.Lit.Count * 0.24 + 0.7);
        return new Beat(mine, theirs, flags, Math.Max(0.9, end));
    }

    private void Act(int step, Beat beat, double t)
    {
        var (before, after) = (_states[step], _states[step + 1]);
        if (_graph)
        {
            foreach (var c in Shown)
            {
                double shift = ShiftAt(c, after);
                if (Math.Abs(shift - ShiftAt(c, before)) > 0.5) c.Track!.Move(t, _up ? null : c.Track.X - shift, _up ? c.Track.Y + shift : null, 0.5);
                Edge(c, after, t, 0.3);
                foreach (var a in c.Away ? beat.Theirs : beat.Mine) Land(c, a, t, step);
                // What nothing leads to any more steps back; what is found again comes forward.
                var (kept, had) = (Kept(c, after), Kept(c, before));
                foreach (var id in had.Where(id => !kept.Contains(id) && c.Dots.ContainsKey(id))) LeaveBehind(c, id, t + beat.Flags + 0.3, 0.45);
                foreach (var id in kept.Where(id => !had.Contains(id) && c.Since[id] <= step && c.Dots.ContainsKey(id))) TakeBack(c, id, t + beat.Flags);
                Flags(c, after, t + beat.Flags);
                Claim(c, before, after, t + beat.Flags);
            }
            if (_story.Moves[step] is { } looks)
                for (int k = 0; k < looks.Lit.Count; k++)
                    if (_mine.Dots.TryGetValue(looks.Lit[k], out var dot)) dot.Light(t + k * 0.24, t + k * 0.24 + 0.5).Pulse(t + k * 0.24, 1.16);
        }
        if (_places) Cards(step + 1, t);
    }

    private readonly HashSet<(bool, string)> _asides = new();

    private void Land(Copy c, Arrival a, double t, int step)
    {
        var commit = _repo[a.Id];
        var (x, y) = PlaceOf(c, a.Id);
        double at = t + a.At, land = t + a.Land;
        (double, double) OnSheet(Copy of, string id) { var (px, py) = PlaceOf(of, id); double shift = ShiftAt(of, _states[step + 1]); return _up ? (px, py + shift) : (px - shift, py); }
        // A commit nothing leads to any more makes way when a new one is put, or its line drawn, where it stands.
        string? p = First(c, a.Id);
        foreach (var x2 in c.Commits.Where(x2 => x2 != a.Id && c.Dots.ContainsKey(x2) && c.Until[x2] <= step + 1 && c.Lane[x2] == c.Lane[a.Id]
            && (_along[x2] == _along[a.Id] || c.Until[x2] <= step && p is not null && c.Lane[p] == c.Lane[a.Id] && _along[x2] > _along[p] && _along[x2] < _along[a.Id])).ToList())
            Aside(c, x2, at);
        if (a.How is "travel" or "fly")
        {
            var (fromX, fromY) = a.How == "travel" ? OnSheet(c.Away ? _mine : _theirs, a.Id) : OnSheet(c, commit.CopyOf!);
            var (toX, toY) = OnSheet(c, a.Id);
            string colour = Colour(LineOf(a.Id));
            var ghost = _sheet.Box(fromX, fromY, _dot, _dot, _inside ? a.Id : "", colour, Background, "on-" + colour, _size * 1.05);
            (ghost.Shape, ghost.Font, ghost.Pad, ghost.Layer, ghost.Corner, ghost.Shadow, ghost.Name) = ("circle", "code", 2, 9, _dot / 2, true, $"moving {a.Id}");
            ghost.Show(at, "none");
            double arc = a.How == "fly" ? Math.Max(_dot * 1.2, _size * 3) : 0;
            if (_up && a.How == "fly") ghost.Move(at, toX, toY, a.Land - a.At);
            else ghost.Move(at, toX, toY, a.Land - a.At, arc);
            ghost.Hide(land, 0.05);
            Appear(c, a.Id, land - 0.02, "none");
            _sounds.Add((land, a.How == "travel" ? "swish" : "pop"));
        }
        else
        {
            Appear(c, a.Id, land, "pop");
            _sounds.Add((land, "pop"));
        }
        c.Dots[a.Id].Light(land, land + 1.1);
    }

    /// <summary>Commits that were made on no branch take the colour of the branch that is made for them.</summary>
    private void Claim(Copy c, HistoryState before, HistoryState after, double at)
    {
        if (c.Away) return;
        foreach (var name in after.Branches.Keys.Where(b => !before.Branches.ContainsKey(b)))
            for (string? id = after.Branches[name]; id is not null && LineOf(id).Length == 0 && c.Dots.TryGetValue(id, out var dot); id = First(c, id))
            {
                dot.Paint(at, Colour(name), ink: "on-" + Colour(name));
                foreach (var line in c.Lines[id].Take(1)) line.Paint(at, edge: Colour(name));
            }
    }

    /// <summary>The commits the window's edge would cut are not shown; the lines to them go on to the edge.</summary>
    private readonly HashSet<(bool, string)> _cut = new();

    private void Edge(Copy c, HistoryState s, double at, double seconds)
    {
        foreach (var id in c.Commits.Where(c.Dots.ContainsKey))
        {
            bool cut = Outside(c, s, id);
            if (cut == _cut.Contains((c.Away, id)) || _asides.Contains((c.Away, id))) continue;
            bool weak = c.Rings.TryGetValue(id, out var ring) && !Kept(c, s).Contains(id);
            foreach (var f in c.Parts[id]) f.Fade(cut ? at : at + seconds / 2, cut ? 0 : weak ? 0.35 : 1, seconds);
            ring?.Fade(cut ? at : at + seconds / 2, cut || !weak ? 0 : 0.8, seconds);
            if (cut) _cut.Add((c.Away, id)); else _cut.Remove((c.Away, id));
        }
    }

    /// <summary>What of a commit can be seen: its lines, and itself unless it is cut by the window's edge.</summary>
    private IEnumerable<Figure> SeenOf(Copy c, string id) => _cut.Contains((c.Away, id)) ? c.Lines[id] : c.Parts[id].Concat(c.Lines[id]);

    /// <summary>Nothing leads to it any more: it steps back, with a dashed ring.</summary>
    private void LeaveBehind(Copy c, string id, double at, double seconds)
    {
        if (_asides.Contains((c.Away, id))) return;
        foreach (var f in SeenOf(c, id)) f.Fade(at, 0.35, seconds);
        if (!c.Rings.TryGetValue(id, out var ring))
        {
            var (x, y) = PlaceOf(c, id);
            ring = _sheet.Box(x, y, _dot + 10, _dot + 10, "", "none", "soft").On(c.Track!);
            (ring.Shape, ring.Dashed, ring.Layer, ring.Name, ring.Opacity) = ("circle", true, 4, "left behind " + (c.Away ? "remote " : "") + id, 0);
            c.Rings[id] = ring;
        }
        if (!_cut.Contains((c.Away, id))) ring.Fade(at, 0.8, seconds);
    }

    private void TakeBack(Copy c, string id, double at)
    {
        foreach (var f in SeenOf(c, id)) f.Fade(at, 1, 0.4);
        if (c.Rings.TryGetValue(id, out var ring)) ring.Fade(at, 0, 0.3);
        _asides.Remove((c.Away, id));
    }

    /// <summary>It drops out of the line and is gone from the picture.</summary>
    private void Aside(Copy c, string id, double at)
    {
        if (!_asides.Add((c.Away, id))) return;
        var (x, y) = PlaceOf(c, id);
        c.Dots[id].Move(at, _up ? x + _dot * 1.5 : null, _up ? null : y + _dot * 1.6, 0.4);
        foreach (var f in c.Parts[id].Concat(c.Lines[id])) f.Hide(at, 0.35);
        if (c.Rings.TryGetValue(id, out var ring)) ring.Hide(at, 0.2);
    }

    // ------------------------------------------------------------------ what a command came to

    /// <summary>What a command came to, in a few plain words: from what is different after it.</summary>
    private string Came(HistoryMove m, HistoryStep step)
    {
        static string Big(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        static string Many(int n, string one) => n == 1 ? "One " + one : $"{n.ToString(CultureInfo.InvariantCulture)} {one}s";
        static string List(IEnumerable<string> names) { var n = names.ToList(); return n.Count > 3 ? $"{string.Join(", ", n.Take(2))} and {n.Count - 2} more" : n.Count < 2 ? string.Concat(n) : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[^1]; }
        if (m.Fault is { } fault) return m.Rejected ? Big(fault) : "Refused: " + fault;
        var (a, b) = (m.Before, m.After);
        if (step.Other is not null) return $"{step.By ?? "Someone else"} sends a commit to the remote copy";
        if (m.Command is null)
        {
            var names = (step.Edit ?? step.Delete ?? new()).ToList();
            var fresh = names.Where(n => !a.Work.ContainsKey(n)).ToList();
            return step.Delete is not null ? $"{List(names)} {(names.Count == 1 ? "is" : "are")} deleted" : fresh.Count == names.Count ? $"{List(names)} {(names.Count == 1 ? "is a new file" : "are new files")}" : $"{List(names)} {(names.Count == 1 ? "is" : "are")} changed";
        }
        if (m.Result is { } result) return Big(result);
        var words = HistoryRepo.Split(m.Command);
        string name = words.Count > 1 ? words[1] : "";
        int came = b.Here.Except(a.Here).Count(id => a.Away.Contains(id)), sent = b.Away.Except(a.Away).Count();
        var added = b.Branches.Keys.Except(a.Branches.Keys).ToList();
        switch (name)
        {
            case "init": return "An empty repository: no commits yet";
            case "clone": return came == 0 ? "A copy of a repository that has no commits yet" : $"A whole copy, with {(came == 1 ? "its one commit" : came == 2 ? "both commits" : $"all {came} commits")}";
            case "add":
            {
                var staged = _repo.Places(b).Staged.Select(s => s.Path).Except(_repo.Places(a).Staged.Where(s => a.Index.GetValueOrDefault(s.Path) == b.Index.GetValueOrDefault(s.Path)).Select(s => s.Path)).ToList();
                return staged.Count == 0 ? "" : $"{List(staged)} {(staged.Count == 1 ? "is" : "are")} staged: ready for the next commit";
            }
            case "fetch": return came > 0 ? $"{Many(came, "new commit")} {(came == 1 ? "comes" : "come")} in; your own branch has not moved" : "";
            case "push":
                if (words.Contains("--delete") || words.Contains("-d")) return "The remote copy no longer has it";
                return sent > 0 ? $"{Many(sent, "commit")} {(sent == 1 ? "was" : "were")} sent to the remote copy" : b.RemoteTags.Count > a.RemoteTags.Count ? "The remote copy has the tag now" : b.RemoteBranches.Count > a.RemoteBranches.Count ? "The remote copy has the branch now" : "The remote copy's branch moves";
            case "tag": return b.Tags.Count > a.Tags.Count ? $"{b.Tags.Keys.Except(a.Tags.Keys).First()} is a name that stays on this commit" : b.Tags.Count < a.Tags.Count ? "The name is gone; the commit stays" : "";
            case "stash": return b.Stash.Count > a.Stash.Count ? "The changes are put aside, and the files are as in the last commit" : words.Contains("pop") || words.Contains("apply") ? "The changes are back" : "";
            case "restore": return words.Contains("--staged") || words.Contains("-S") ? "Not staged any more; the change is still in the file" : "The change is gone from the file";
            case "remote": return b.Remote is not null && a.Remote is null ? $"This copy now knows the remote one, as {b.Remote}" : "";
        }
        if (name == "commit" && a.Here.Count == 0) return $"The first commit{(b.Branch is { } starts ? $": the branch {starts} starts here" : "")}";
        if (added.Count > 0) return b.Branch == added[0] ? $"A new branch, {added[0]}, and you are on it" : $"A new branch, {added[0]}; you are still {(b.Branch is { } on ? "on " + on : "on a commit")}";
        if (a.Branches.Keys.Except(b.Branches.Keys).ToList() is { Count: > 0 } less) return b.Branches.Count == a.Branches.Count ? "" : $"The name {less[0]} is gone; its commits stay";
        if (b.Branch != a.Branch && b.Branch is { } now) return $"You are on {now}";
        return "";
    }
}
