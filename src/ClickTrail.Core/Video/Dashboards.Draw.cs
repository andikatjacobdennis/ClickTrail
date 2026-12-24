using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

public sealed partial class DashboardFamily
{
    internal readonly record struct Place(double Left, double Top, double W, double H)
    {
        public double Right => Left + W;
        public double Bottom => Top + H;
        public double X => Left + W / 2;
        public double Y => Top + H / 2;
    }

    /// <summary>Where everything stands: tiles over the charts (or in a column beside a single one), the places alerts come to, and the line of words under them.</summary>
    internal sealed record Grid(double W, double H, IReadOnlyList<Place> Tiles, IReadOnlyList<Place> Charts, IReadOnlyList<Place> Alerts)
    {
        private const double Edge = 20, Gap = 18, AlertH = 94, NoteH = 68;
        /// <summary>The width of a tile in the column beside a single chart.</summary>
        public const double Side = 372;

        /// <summary>How wide the sheet is: a wide frame's is narrower when only a few tiles are on it, so that they are larger.</summary>
        private static double Width(int tiles, int charts, bool tall) => tall ? 880 : charts > 0 ? 1480 : Math.Clamp((tiles <= 4 ? tiles : 3) * 360 + Edge * 2, 1000, 1480);

        /// <summary>How wide tile i of n is.</summary>
        public static double TileW(int i, int n, int charts, bool tall)
        {
            if (!tall && charts == 1 && n <= 3) return Side;
            int across = tall ? 2 : n <= 4 ? Math.Max(1, n) : 3, here = Math.Min(across, n - i / across * across);
            return (Width(n, charts, tall) - Edge * 2 - Gap * (here - 1)) / here;
        }

        public static Grid Of(Dashboard v, bool tall, bool lineBelow)
        {
            int n = v.Tiles.Count, m = v.Charts.Count, alerts = v.Charts.Count(c => c.Alert is not null);
            double w = Width(n, m, tall), inner = w - Edge * 2, y = Edge, tile = lineBelow ? 214 : tall && m > 1 ? 146 : 164;
            var (tiles, charts, places) = (new List<Place>(), new List<Place>(), new List<Place>());
            double after = (alerts == 0 ? 0 : tall ? alerts * (AlertH + Gap) : AlertH + Gap) + (v.Steps.Any(s => s.Note is not null) ? NoteH : 0) + Edge;
            // About how high the sheet may be before everything on it gets smaller (an upright frame has some 950 × 1130 pixels under a title).
            double room = (tall ? 1050 : 740) - after;

            if (!tall && m == 1 && n is > 0 and <= 3)
            {
                double h = Math.Clamp(room - y, Math.Max(380, n * 150 + (n - 1) * Gap), 540), each = (h - Gap * (n - 1)) / n;
                for (int i = 0; i < n; i++) tiles.Add(new Place(Edge, y + i * (each + Gap), Side, each));
                charts.Add(new Place(Edge + Side + Gap, y, inner - Side - Gap, h));
                y += h;
            }
            else
            {
                int across = tall ? 2 : n <= 4 ? Math.Max(1, n) : 3;
                for (int i = 0; i < n; i += across)
                {
                    int here = Math.Min(across, n - i);
                    double one = TileW(i, n, m, tall);
                    for (int k = 0; k < here; k++) tiles.Add(new Place(Edge + k * (one + Gap), y, one, tile));
                    y += tile + (i + across < n || m > 0 ? Gap : 0);
                }
                // The charts share what is left: in an upright frame one under the other, else side by side, a line widest.
                var rows = tall ? v.Charts.Select((_, c) => new[] { c }).ToList() : m == 4 ? new List<int[]> { new[] { 0, 1 }, new[] { 2, 3 } } : m > 0 ? Enumerable.Range(0, m).Chunk(4).ToList() : new List<int[]>();
                double left = room - y - Gap * Math.Max(0, rows.Count - 1);
                double[] low = rows.Select(r => r.Max(c => Low(v.Charts[c], tall))).ToArray(), high = rows.Select(r => r.Max(c => High(v.Charts[c], tall))).ToArray();
                double more = Math.Max(0, left - low.Sum()), can = high.Zip(low, (a, b) => a - b).Sum();
                for (int r = 0; r < rows.Count; r++)
                {
                    double h = low[r] + (can > 0 ? Math.Min(1, more / can) * (high[r] - low[r]) : 0), x = Edge;
                    double all = rows[r].Sum(c => m == 4 ? 1 : Wide(v.Charts[c])), space = inner - Gap * (rows[r].Length - 1);
                    foreach (int c in rows[r])
                    {
                        double one = space * (m == 4 ? 1 : Wide(v.Charts[c])) / all;
                        charts.Add(new Place(x, y, one, h));
                        x += one + Gap;
                    }
                    y += h + (r + 1 < rows.Count ? Gap : 0);
                }
            }
            for (int a = 0; a < alerts; a++)
            {
                double one = tall || alerts == 1 ? inner : (inner - Gap) / 2;
                places.Add(new Place(tall || alerts == 1 ? Edge : Edge + a * (one + Gap), y + Gap + (tall ? a * (AlertH + Gap) : 0), one, AlertH));
            }
            return new Grid(w, y + after, tiles, charts, places);
        }

        private static double Wide(DashboardChart c) => c.Type switch { DashboardChartKind.Line => 1.35, DashboardChartKind.Bar => 1.05, _ => 1.1 };
        private static double Low(DashboardChart c, bool tall) => c.Type switch
        {
            DashboardChartKind.Line => tall ? 264 : 280,
            DashboardChartKind.Bar => 92 + (c.Limit is null ? 0 : 34) + c.Values.Count * 40,
            _ => tall ? Math.Max(236, 88 + c.Values.Count * 38) : 270,
        };
        private static double High(DashboardChart c, bool tall) => Math.Max(Low(c, tall), c.Type switch { DashboardChartKind.Line => tall ? 620 : 540, DashboardChartKind.Bar => tall ? 110 + c.Values.Count * 74 : 540, _ => tall ? 420 : 540 });
    }

    protected override ScenePlan Plan(Dashboard v, Scene s, PlanInput input)
    {
        bool sound = v.Tiles.Count + v.Charts.Count > 0
            && v.Charts.All(c => c.Values.Count > 0 && c.Values.Count == c.Labels.Count && c.Values.All(double.IsFinite) && double.IsFinite(c.Limit ?? 0) && (c.Type == DashboardChartKind.Line || c.Values.All(x => x >= 0)) && (c.Type != DashboardChartKind.Ring || c.Values.Sum() > 0))
            && v.Tiles.All(t => (t.Values ?? new()).Append(t.Value ?? 0).Append(t.Before ?? 0).All(double.IsFinite));
        return sound ? new Painter(v, input).Draw() : new FigurePlan(new FigureSheet()) { End = 1 };
    }

    private sealed class Painter
    {
        /// <summary>How long the lines stand when an alert comes, how long numbers take to change, and when the picture starts to build.</summary>
        private const double Stand = 1.5, Count = 0.8, Start = 0.3;
        private readonly Dashboard _v;
        private readonly PlanInput _input;
        private readonly DashboardStory _story;
        private readonly StoryClock[] _clocks;
        private readonly double[] _at, _ran;
        private readonly double _built;
        private readonly Grid _grid;
        private readonly FigureSheet _sheet;
        private readonly List<(double, string)> _sounds = new();
        private readonly List<(string Name, Figure Card, double From)> _cards = new();

        public Painter(Dashboard v, PlanInput input)
        {
            (_v, _input, _story) = (v, input, DashboardStory.Follow(v));
            _clocks = v.Charts.Select(_ => new StoryClock()).ToArray();
            // What is there at the start is built first; then each step has its time.
            double opening = Math.Max(0.9, Length(0));
            var takes = v.Steps.Select((_, k) => Length(k + 1) is > 0 and var goes ? goes + 0.9 : 0.9).ToList();
            _at = input.Steps(v.Steps.Select(s => s.At).ToList(), takes, 1, Start + opening + 0.7, 1.3);
            double scale = _at.Length == 0 ? 1 : Math.Clamp((_at[0] - Start - 0.2) / opening, 0, 1);
            Lay(0, Start * Math.Min(1, scale * 4), scale);
            _built = Start + opening * scale;
            _ran = _at.Select((t, k) => Length(k + 1) > 0 ? Lay(k + 1, t + 0.2, 1) : t).ToArray();
            _grid = Grid.Of(v, input.Tall, v.Tiles.Select((t, i) => t.Values is not null && !Beside(i)).Any(below => below));
            _sheet = new FigureSheet(_grid.W, _grid.H);
        }

        private int[] Reached(int state) => (int[])_story.States[state].Reached;
        private bool Line(int c) => _v.Charts[c].Type == DashboardChartKind.Line;

        /// <summary>How long the lines take to get to a state from the one before it, and the parts of the way they stand at because an alert comes.</summary>
        private (double Seconds, List<double> Stops) Stretch(int state)
        {
            double seconds = 0;
            var stops = new SortedSet<double>();
            for (int c = 0; c < _clocks.Length; c++)
            {
                if (!Line(c)) continue;
                int from = state == 0 ? 0 : Reached(state - 1)[c], to = Reached(state)[c];
                if (to <= from) continue;
                double pace = Math.Clamp(9.0 / Math.Max(1, _v.Charts[c].Values.Count - 1), 0.5, 1.6);
                seconds = Math.Max(seconds, state == 0 ? Math.Clamp((to - from) * 0.3, 0.9, 3.2) : Math.Max(0.6, (to - from) * pace));
                foreach (var a in _story.Alarms) if (a.Step == state - 1 && a.Chart == c && a.At > from && a.At < to && _v.Charts[c].Alert is not null) stops.Add((double)(a.At - from) / (to - from));
            }
            return (seconds, stops.ToList());
        }

        private double Length(int state) => Stretch(state) is var (seconds, stops) ? seconds + stops.Count * Stand : 0;

        private double Lay(int state, double start, double scale)
        {
            var (seconds, stops) = Stretch(state);
            double t = start, p = 0;
            foreach (double stop in stops.Append(1))
            {
                double takes = seconds * (stop - p) * scale;
                for (int c = 0; c < _clocks.Length; c++)
                {
                    int from = !Line(c) || state == 0 ? 0 : Reached(state - 1)[c], to = Reached(state)[c];
                    if (Line(c) && to > from) _clocks[c].Add(t, takes, from + p * (to - from), from + stop * (to - from));
                }
                t += takes + (stop < 1 ? Stand * scale : 0);
                p = stop;
            }
            return t;
        }

        /// <summary>When a line gets to a place on it.</summary>
        private double? When(int c, double place) => _clocks[c].Ends(place) ?? _clocks[c].Starts(place) ?? (place <= Reached(0)[c] ? 0 : null);
        private int PlaceAt(int c, double t) => (int)Math.Floor(_clocks[c].At(t) + 1e-6);
        private NumberStyle Style => _input.Numbers;

        public FigurePlan Draw()
        {
            for (int i = 0; i < _v.Tiles.Count; i++) DrawTile(i, _grid.Tiles[i]);
            for (int c = 0; c < _v.Charts.Count; c++)
                switch (_v.Charts[c].Type)
                {
                    case DashboardChartKind.Line: DrawLine(c, _grid.Charts[c]); break;
                    case DashboardChartKind.Bar: DrawBars(c, _grid.Charts[c]); break;
                    default: DrawRing(c, _grid.Charts[c]); break;
                }
            int place = 0;
            for (int c = 0; c < _v.Charts.Count; c++) if (_v.Charts[c].Alert is not null) DrawAlert(c, _grid.Alerts[place++]);
            Focus();
            if (_v.Steps.Any(s => s.Note is not null))
            {
                var words = _sheet.Label(_sheet.Width / 2, _sheet.Height - 46, _sheet.Width - 80, "", 30, "soft", "center", "regular", 2);
                words.Name = "note";
                for (int k = 0; k < _at.Length; k++) if (_v.Steps[k].Note is { } text) words.Say(_at[k], text);
            }
            double end = _at.Length == 0 ? _built : Math.Max(_at[^1] + 0.9, _ran[^1] + (_story.Alarms.Any(a => a.Step == _at.Length - 1) ? 0.9 : 0.3));
            return new FigurePlan(_sheet) { Steps = _at, End = Math.Max(end, _built) + 0.4, Sounds = _sounds.DistinctBy(x => x).OrderBy(x => x.Item1).ToList() };
        }

        /// <summary>What the words are about stays as it is, and the others step back until the next step.</summary>
        private void Focus()
        {
            for (int k = 0; k < _at.Length; k++)
            {
                var about = _v.Steps[k].Focus is { Count: > 0 } f ? f : null;
                var before = k > 0 && _v.Steps[k - 1].Focus is { Count: > 0 } b ? b : null;
                if (about is null && before is null) continue;
                foreach (var (name, card, from) in _cards)
                {
                    // An alert that is still to come arrives in full light.
                    if (from > _at[k]) continue;
                    bool lit = about is null || about.Any(a => DashboardStory.Same(a, name)), was = before is null || before.Any(a => DashboardStory.Same(a, name));
                    if (lit != was) card.Fade(_at[k], lit ? 1 : 0.3, 0.4);
                }
            }
        }

        private Figure Card(string name, string kind, Place r)
        {
            var card = _sheet.Area(r.Left, r.Top, r.W, r.H, "", "panel", "line");
            (card.Corner, card.Name) = (14, $"{kind} {name}");
            _cards.Add((name, card, 0));
            return card;
        }

        /// <summary>A number over the story: it counts from what it was to what a step sets.</summary>
        private Func<double, double> Counting(IReadOnlyList<double> values) => t =>
        {
            double x = values[0];
            for (int k = 0; k < _at.Length && t >= _at[k]; k++) if (values[k + 1] != values[k]) x = values[k] + (values[k + 1] - values[k]) * Ease.Smooth.At(Math.Clamp((t - _at[k]) / Count, 0, 1));
            return x;
        };

        // -------------------------------------------------------------- tiles

        private const double Big = 46;

        private static int ChartOf(Dashboard v, DashboardTile t) => v.Charts.FindIndex(c => c.Type == DashboardChartKind.Line && DashboardStory.Same(c.Name, t.Of));

        private List<double> Numbers(int i) => ChartOf(_v, _v.Tiles[i]) is >= 0 and var of ? _v.Charts[of].Values : _story.States.Select(s => s.Tiles[i].Value).ToList();

        private string Write(int i, double x)
        {
            var t = _v.Tiles[i];
            var of = ChartOf(_v, t) is >= 0 and var c ? _v.Charts[c] : null;
            int decimals = t.Decimals ?? of?.Decimals ?? DashboardStory.Places(Numbers(i));
            return Elements.Number(Math.Round(x, decimals), decimals, t.Prefix ?? of?.Prefix, t.Suffix ?? of?.Suffix, Style);
        }

        /// <summary>Whether a tile's small line has room beside its number.</summary>
        private bool Beside(int i) => Grid.TileW(i, _v.Tiles.Count, _v.Charts.Count, _input.Tall) - 48 - Numbers(i).Max(x => FigureKit.WidthOf(Write(i, x), Big)) * 1.06 - 30 >= 100;

        private void DrawTile(int i, Place r)
        {
            var t = _v.Tiles[i];
            var card = Card(t.Name, "tile", r);
            int of = ChartOf(_v, t), n = _at.Length;
            var values = _story.States.Select(s => s.Tiles[i].Value).ToList();
            string longest = Numbers(i).Select(x => Write(i, x)).MaxBy(x => x.Length)!;
            // A tile with more room (one or two beside a chart) has a larger number; a small line under it takes some of that room.
            bool line = t.Values is not null, low = line && (r.H >= 200 || !Beside(i));
            double tallness = Math.Clamp((r.H - (low ? 70 : 0)) / 150, 0.9, 1.9), big = Math.Clamp((r.W - 50) / Math.Max(1, longest.Length) / 0.56, 30, Big * tallness), small = 24 * Math.Clamp(tallness, 1, 1.2), gap = tallness < 1 ? 2 : 6;
            double left = r.Left + 24, numberW = FigureKit.WidthOf(longest, big) * 1.06;
            bool beside = line && !low;
            double block = small * 1.4 + gap + big * 1.3 + gap + small * 1.4, below = low ? Math.Clamp(r.H - block - 40, 44, 120) : 0;
            double y = r.Top + (r.H - block - below) / 2;
            _sheet.Label(left, y + small * 0.7, r.W - 48 - 34, t.Name, small, "soft", "left").On(card).Name = $"name {t.Name}";
            double signY = y + small * 0.7;
            y += small * 1.4 + gap;
            var number = _sheet.Label(left, y + big * 0.65, beside ? numberW : r.W - 48, "", big, "ink", "left", "semibold").On(card);
            number.Name = $"value {t.Name}";
            var counting = Counting(values);
            number.Words = of >= 0 ? time => Write(i, _v.Charts[of].Values[PlaceAt(of, time)]) : time => Write(i, counting(time));
            double numberY = y + big * 0.65;
            y += big * 1.3 + gap;

            // How it has changed: a triangle that points the way, by how much, and a sign in the corner when that is not good.
            var changes = new List<(double At, double Now, double? Before)>();
            if (of >= 0) { for (int k = 0; k < _v.Charts[of].Values.Count; k++) if (When(of, k) is { } at) changes.Add((at, _v.Charts[of].Values[k], _story.States[0].Tiles[i].Before)); }
            else
            {
                changes.Add((0, values[0], _story.States[0].Tiles[i].Before));
                for (int k = 0; k < n; k++) if (values[k + 1] != values[k]) changes.Add((_at[k] + Count * 0.4, values[k + 1], _story.States[k + 1].Tiles[i].Before));
            }
            string? since = t.Since ?? (of >= 0 && t.Before is null ? _v.Charts[of].Labels[0] : null);
            string? suffix = t.Suffix ?? (of >= 0 ? _v.Charts[of].Suffix : null);
            if (changes.Any(c => c.Before is not null))
            {
                double line0 = y + small * 0.7, side = small * 0.62, size = small * 0.94;
                var sign = _sheet.Box(left + side / 2 + 1, line0 + 1, side, side * 0.86, "", "soft", "none").On(card);
                (sign.Shape, sign.Name) = ("triangle", $"way {t.Name}");
                var none = _sheet.Line(left + 1, line0, left + side + 1, line0, "soft", 4).On(card);
                var words = _sheet.Label(left + side + 11, line0, r.W - 40 - side - 11, "", size, "ink", "left").On(card);
                words.Name = $"change {t.Name}";
                var bad = _sheet.Icon(r.Right - 24 - 14, signY, 28, "warning", "bad").On(card);
                bad.Name = $"bad {t.Name}";
                (sign.Opacity, none.Opacity, bad.Opacity) = (0, 0, 0);
                int way = 0;
                bool first = true;
                foreach (var (at, now, before) in changes.OrderBy(c => c.At))
                {
                    if (before is not { } b) continue;
                    var change = DashboardStory.Change(now, b, suffix, x => Write(i, x), Style);
                    // A line's first value is what the others are compared with: there is nothing to say of it yet.
                    bool still = of >= 0 && t.Before is null && at == changes.Min(z => z.At);
                    string said = still ? "" : (change.Way == 0 ? "no change" : change.By) + (since is { Length: > 0 } ? $" since {since}" : "");
                    bool good = t.Good == DashboardGood.Up ? change.Way > 0 : change.Way < 0, wrong = change.Way != 0 && !good && t.Good != DashboardGood.Neither;
                    string ink = change.Way == 0 || t.Good == DashboardGood.Neither ? "soft" : good ? "good" : "bad";
                    if (first)
                    {
                        (words.Text, sign.Fill, sign.Turn) = (said, ink, change.Way < 0 ? 180 : 0);
                        (sign.Opacity, none.Opacity, bad.Opacity) = (change.Way != 0 ? 1 : 0, change.Way == 0 && !still ? 1 : 0, wrong ? 1 : 0);
                    }
                    else
                    {
                        words.Say(at, said, 0.2);
                        sign.Paint(at, fill: ink, seconds: 0.2).Fade(at, change.Way != 0 ? 1 : 0, 0.2);
                        none.Fade(at, change.Way == 0 ? 1 : 0, 0.2);
                        if (change.Way != 0 && way != change.Way) sign.Rotate(at, change.Way < 0 ? 180 : 0, 0.3);
                        bad.Fade(at, wrong ? 1 : 0, 0.2);
                    }
                    if (change.Way != 0) way = change.Way;
                    first = false;
                }
            }
            y += small * 1.4;

            for (int k = 0; k < n; k++)
                if (of < 0 && values[k + 1] != values[k]) { card.Light(_at[k], _at[k] + 1.4, 0.8); _sounds.Add((_at[k], "tick")); }
            if (!line) return;

            // The small line: what was, quiet, with a dot at the number now.
            var points = t.Values!.ToList();
            var steps = new List<double>();
            for (int k = 0; k < n; k++) if (values[k + 1] != values[k]) { points.Add(values[k + 1]); steps.Add(_at[k]); }
            var place = beside ? new Place(left + numberW + 30, numberY - 30, r.Right - 24 - left - numberW - 30, 60) : new Place(left, y + 10, r.W - 48, below - 10);
            double lo = points.Min(), hi = points.Max();
            if (hi - lo < 1e-9) (lo, hi) = (lo - 1, hi + 1);
            (double X, double Y) P(int p) => (place.Left + 6 + (place.W - 12) * p / (points.Count - 1), place.Bottom - 6 - (points[p] - lo) / (hi - lo) * (place.H - 12));
            var way1 = Enumerable.Range(0, points.Count).Select(P).ToList();
            var lengths = new double[points.Count];
            for (int p = 1; p < points.Count; p++) lengths[p] = lengths[p - 1] + Math.Sqrt(Math.Pow(way1[p].X - way1[p - 1].X, 2) + Math.Pow(way1[p].Y - way1[p - 1].Y, 2));
            var drawn = _sheet.Lines(PathOf(way1), "soft", "none", 3.5).On(card);
            drawn.Name = $"small line {t.Name}";
            int shown = t.Values!.Count - 1;
            if (steps.Count > 0) drawn.Draw(0, lengths[shown] / lengths[^1], 0);
            var dot = _sheet.Box(way1[shown].X, way1[shown].Y, 14, 14, "", "accent", "panel").On(card);
            (dot.Shape, dot.Thick, dot.Name) = ("circle", 2.5, $"last {t.Name}");
            foreach (double at in steps)
            {
                shown++;
                drawn.Draw(at, lengths[shown] / lengths[^1], Count);
                dot.Move(at, way1[shown].X, way1[shown].Y, Count);
            }
        }

        private static string PathOf(IEnumerable<(double X, double Y)> points, bool close = false)
        {
            var d = new StringBuilder();
            foreach (var (x, y) in points) d.Append(CultureInfo.InvariantCulture, $"{(d.Length == 0 ? 'M' : 'L')}{x:0.##},{y:0.##} ");
            return close ? d.Append('Z').ToString() : d.ToString().TrimEnd();
        }

        // -------------------------------------------------------------- a line

        private Figure Title(int c, Place r, Figure card, double free = 0)
        {
            var title = _sheet.Label(r.Left + 24, r.Top + 34, r.W - 48 - free, _v.Charts[c].Name, 26, "ink", "left", "semibold").On(card);
            title.Name = $"title {_v.Charts[c].Name}";
            return title;
        }

        /// <summary>How much of a way of points runs through a place (0: it is free).</summary>
        private static double Through(Place p, IReadOnlyList<(double X, double Y)> way)
        {
            double hits = 0;
            for (int i = 1; i < way.Count; i++)
                for (int s = 0; s <= 24; s++)
                {
                    double x = way[i - 1].X + (way[i].X - way[i - 1].X) * s / 24, y = way[i - 1].Y + (way[i].Y - way[i - 1].Y) * s / 24;
                    if (x > p.Left - 6 && x < p.Right + 6 && y > p.Top - 6 && y < p.Bottom + 6) hits++;
                }
            return hits;
        }

        private static double Shared(Place a, Place b) => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));

        private void DrawLine(int c, Place r)
        {
            var chart = _v.Charts[c];
            var card = Card(chart.Name, "chart", r);
            var values = chart.Values;
            int last = values.Count - 1;
            string Num(double x) => Said(chart, x, Style);
            var clock = _clocks[c];

            // What it shows now, at the right of its name.
            double numberW = values.Max(x => FigureKit.WidthOf(Num(x), 28)) * 1.06, labelW = chart.Labels.Max(l => FigureKit.WidthOf(l, 23)) * 1.06, sign = chart.Limit is null ? 0 : 34;
            Title(c, r, card, numberW + labelW + sign + 40);
            var now = _sheet.Label(r.Right - 24, r.Top + 34, numberW, "", 28, "ink", "right", "semibold").On(card);
            now.Name = $"now {chart.Name}";
            now.Words = t => Num(values[PlaceAt(c, t)]);
            var when = _sheet.Label(r.Right - 24 - numberW - 14, r.Top + 35, labelW, "", 23, "soft", "right").On(card);
            when.Name = $"when {chart.Name}";
            when.Words = t => chart.Labels[PlaceAt(c, t)];

            // The axes: from 0 when that does not press the line flat.
            double lo = values.Append(chart.Limit ?? values[0]).Min(), hi = values.Append(chart.Limit ?? values[0]).Max();
            // Round steps, as many as have room; of those the ones that leave the least of the height empty.
            var (from, to, step) = new[] { 5, 4, 3, 2 }.Select(k => Charts.Axis(lo, hi, lo >= 0 && lo < hi * 0.6 || lo <= 0 && hi >= 0, k))
                .Where(a => (r.H - 138) / Math.Round((a.Max - a.Min) / a.Step) >= 36).DefaultIfEmpty(Charts.Axis(lo, hi, false, 1)).MinBy(a => a.Max - a.Min);
            var ticks = Enumerable.Range(0, (int)Math.Round((to - from) / step) + 1).Select(k => from + k * step).ToList();
            int places = DashboardStory.Places(ticks, 4);
            string Tick(double x) => Elements.Number(Math.Round(x, places), places, chart.Prefix, chart.Suffix, Style);
            double digits = ticks.Max(x => FigureKit.WidthOf(Tick(x), 22)) * 1.04;
            double x0 = r.Left + 22 + digits + 14, x1 = r.Right - 30, y0 = r.Bottom - 54, y1 = r.Top + (Marks(c).Any() ? 94 : 84);
            double X(double at) => last == 0 ? x0 : x0 + at / last * (x1 - x0);
            double Y(double value) => y0 - (value - from) / (to - from) * (y0 - y1);
            var way = Enumerable.Range(0, last + 1).Select(i => (X: X(i), Y: Y(values[i]))).ToList();

            var glass = _sheet.Area(x0, y1 - 14, x1 - x0, y0 - y1 + 14, "", "none", "none").On(card);
            (glass.Corner, glass.Clips) = (0, true);
            // Shaded down to 0 only: over an axis that starts elsewhere a shade would say more than the numbers do.
            if (Math.Abs(from) < 1e-9) _sheet.Lines(PathOf(way.Prepend((X(0), y0)).Append((X(last), y0)), true), "none", "accent").On(glass).Opacity = 0.13;
            var story = DashboardStory.AtLimit(chart);
            double limitY = chart.Limit is { } limit ? Y(limit) : 0;
            double Between(double at) => values[(int)Math.Floor(at)] + (values[Math.Min(last, (int)Math.Floor(at) + 1)] - values[(int)Math.Floor(at)]) * (at - Math.Floor(at));
            List<(double X, double Y)> Part(double a, double b) => Enumerable.Range((int)Math.Ceiling(a - 1e-9), Math.Max(0, (int)Math.Floor(b + 1e-9) - (int)Math.Ceiling(a - 1e-9) + 1)).Select(i => (double)i).Prepend(a).Append(b).Distinct().Select(p => (X(p), Y(Between(p)))).ToList();
            foreach (var (a, b) in story.Over)
                _sheet.Lines(PathOf(Part(a, b).Prepend((X(a), limitY)).Append((X(b), limitY)), true), "none", "bad").On(glass).Opacity = 0.35;
            var drawn = _sheet.Lines(PathOf(way), "accent", "none", 5).On(glass);
            drawn.Name = $"line {chart.Name}";
            foreach (var (a, b) in story.Over) if (b > a) _sheet.Lines(PathOf(Part(a, b)), "bad", "none", 5).On(glass).Name = $"beyond {chart.Name}";

            // A cover over what is still to come goes away to the right.
            double wide = x1 - x0 + 10;
            var cover = _sheet.Box(x0 + wide / 2 + 3, (y0 + y1) / 2 - 7, wide, y0 - y1 + 30, "", "panel", "none").On(glass);
            (cover.Corner, cover.Layer, cover.Name) = (0, 1, $"cover {chart.Name}");
            if (last > 0) foreach (var (t, seconds, share) in clock.Between(0, last)) cover.Move(t, x: x0 + wide / 2 + 3 + share * (x1 - x0), seconds: seconds, ease: Ease.Line);
            foreach (double x in ticks)
            {
                var line = _sheet.Line(x0, Y(x), x1, Y(x), "line", 1.5).On(card);
                (line.Layer, line.Opacity) = (2, Math.Abs(x - from) < 1e-9 ? 1 : 0.5);
                _sheet.Label(x0 - 12, Y(x), digits + 6, Tick(x), 22, "soft", "right").On(card).Layer = 2;
            }
            double word = chart.Labels.Max(l => FigureKit.WidthOf(l, 22)) + 22;
            int each = last == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(word / ((x1 - x0) / last)));
            for (int i = 0; i <= last; i += each)
                _sheet.Label(Math.Clamp(X(i), r.Left + 14 + word / 2, r.Right - 10 - word / 2), y0 + 28, word, chart.Labels[i], 22, "soft").On(card).Layer = 2;

            var taken = new List<Place>();
            if (chart.Limit is { } most)
            {
                var line = _sheet.Line(x0, limitY, x1, limitY, "ink", 2.5).On(card);
                (line.Dashed, line.Layer, line.Name) = (true, 2, $"limit {chart.Name}");
                string words = $"{(string.IsNullOrWhiteSpace(chart.LimitName) ? "Limit" : chart.LimitName!.Trim())} {Num(most)}";
                double w = FigureKit.WidthOf(words, 23) * 1.04, h = 32;
                // It stands where the line does not run: over or under the limit, at the left, the right or in the middle.
                var free = new[] { x0 + 8, x1 - 8 - w, (x0 + x1 - w) / 2 }.SelectMany(x => new[] { limitY - h - 3, limitY + 3 }.Select(y => new Place(x, y, w, h))).Where(p => p.Top > y1 - 16 && p.Bottom < y0 + 2).ToList();
                var best = free.Count > 0 ? free.MinBy(p => Through(p, way)) : new Place(x0 + 8, limitY - h - 3, w, h);
                var name = _sheet.Label(best.Left, best.Y, w, words, 23, "ink", "left").On(card);
                (name.H, name.Layer, name.Name) = (h, 2, $"limit name {chart.Name}");
                taken.Add(best);
            }
            var dot = _sheet.Box(X(0), Y(values[0]), 20, 20, "", "accent", "panel").On(card);
            (dot.Shape, dot.Layer, dot.Thick, dot.Name) = ("circle", 4, 3, $"dot {chart.Name}");
            for (int i = 0; i < last; i++)
                foreach (var (t, seconds, share) in clock.Between(i, i + 1)) dot.Move(t, X(i + share), Y(values[i] + (values[i + 1] - values[i]) * share), seconds, ease: Ease.Line);

            // Where the limit is passed: a ring on the line, and a sign beside the number while it stays so.
            if (chart.Limit is not null)
            {
                var warn = _sheet.Icon(r.Right - 24 - numberW - 14 - labelW - 20, r.Top + 33, 28, "warning", "bad").On(card);
                (warn.Opacity, warn.Name) = (0, $"warning {chart.Name}");
                int passed = 0;
                foreach (var (a, b) in story.Over)
                {
                    if (When(c, a) is not { } starts) continue;
                    if (a > 0)
                    {
                        var ring = _sheet.Box(X(a), limitY, 26, 26, "", "none", "bad").On(card);
                        (ring.Shape, ring.Thick, ring.Layer, ring.Name) = ("circle", 4, 3, $"passed {chart.Name} {++passed}");
                        ring.Show(starts, "pop", 0.35);
                        _sounds.Add((starts, "hit"));
                    }
                    // The number changes when the next value is reached.
                    double known = When(c, Math.Ceiling(a - 1e-9)) ?? starts;
                    bool over = When(c, Math.Ceiling(a - 1e-9)) is not null;
                    card.Paint(starts, edge: "bad", thick: 3);
                    dot.Paint(starts, fill: "bad");
                    if (over) warn.Fade(known, 1, 0.2);
                    if (b >= last - 1e-9 && DashboardStory.Beyond(chart, values[last]) || When(c, b) is not { } ends) continue;
                    card.Paint(ends, edge: "line", thick: 2);
                    dot.Paint(ends, fill: "accent");
                    if (When(c, Math.Ceiling(b - 1e-9)) is { } well) warn.Fade(well, 0, 0.2);
                }
            }

            foreach (var (k, place, until) in Marks(c))
            {
                string words = $"{chart.Labels[place]}: {Num(values[place])}";
                double w = FigureKit.WidthOf(words, 25) * 1.04 + 28, h = 44, px = way[place].X, py = way[place].Y;
                // Beside the ring around the value, where the line does not run: over it, under it, or to one side.
                double side = w / 2 + 25;
                var free = new[] { (0.0, -46.0), (0, 46), (-w * 0.35, -46), (w * 0.35, -46), (-w * 0.35, 46), (w * 0.35, 46), (-side, 0), (side, 0), (-side, -20), (side, -20), (-side, 20), (side, 20), (0, -84), (0, 84) }
                    .Select(d => new Place(Math.Clamp(px + d.Item1 - w / 2, x0 + 4, x1 + 14 - w), Math.Clamp(py + d.Item2 - h / 2, r.Top + 58, y0 - h - 4), w, h));
                var best = free.MinBy(p => Through(p, way) * 4 + taken.Sum(q => Shared(p, q)) / 20 + (Math.Abs(p.X - px) + Math.Abs(p.Y - py)) / 100 + (Math.Abs(p.X - px) < w / 2 + 19 && Math.Abs(p.Y - py) < h / 2 + 19 ? 40 : 0));
                var lit = _sheet.Box(px, py, 28, 28, "", "panel", "accent").On(card);
                (lit.Shape, lit.Thick, lit.Layer, lit.Name) = ("circle", 6, 5, $"marked {chart.Name} {k + 1}");
                var plate = _sheet.Area(best.Left, best.Top, w, h, words, "accent-soft", "accent", "ink", 25).On(card);
                (plate.Corner, plate.Layer, plate.Font, plate.Pad, plate.Thick, plate.Name) = (10, 5, "semibold", 10, 3, $"mark {chart.Name} {k + 1}");
                double at = _ran[k] + 0.1;
                foreach (var f in new[] { lit, plate }) { f.Show(at, "pop", 0.35); if (until is { } u) f.Hide(u, 0.3); }
                _sounds.Add((at, "pop"));
            }
        }

        /// <summary>The values a chart has called out: with which step, which one, and until when.</summary>
        private IEnumerable<(int Step, int Place, double? Until)> Marks(int c)
        {
            for (int k = 0; k < _at.Length; k++)
                foreach (var (name, label) in _v.Steps[k].Mark ?? new())
                {
                    if (!DashboardStory.Same(name, _v.Charts[c].Name)) continue;
                    var state = _story.States[k + 1];
                    int place = DashboardStory.PlaceOf(_v.Charts[c], label, state.Charts[c], state.Reached[c]);
                    if (place >= 0 && place <= state.Reached[c]) yield return (k, place, k + 1 < _at.Length ? _at[k + 1] : null);
                }
        }

        // -------------------------------------------------------------- bars

        private void DrawBars(int c, Place r)
        {
            var chart = _v.Charts[c];
            var card = Card(chart.Name, "chart", r);
            Title(c, r, card);
            var states = _story.States.Select(s => s.Charts[c]).ToList();
            int n = chart.Values.Count, places = chart.Decimals ?? DashboardStory.Places(states.SelectMany(s => s));
            string Num(double x) => Elements.Number(Math.Round(x, places), places, chart.Prefix, chart.Suffix, Style);
            bool limited = chart.Limit is not null;
            double top = r.Top + 66 + (limited ? 34 : 0), bottom = r.Bottom - 24, row = Math.Min(78, (bottom - top) / n), first = top + (bottom - top - row * n) / 2, thick = Math.Min(34, row * 0.56), size = r.W > 700 ? Math.Clamp(row * 0.42, 24, 29) : 24;
            double labelW = Math.Min(r.W * 0.36, chart.Labels.Max(l => FigureKit.WidthOf(l, size)) * 1.04 + 4), numberW = states.SelectMany(s => s).Max(x => FigureKit.WidthOf(Num(x), size + 1)) * 1.06 + 6;
            double x0 = r.Left + 24 + labelW + 14, x1 = r.Right - 24 - numberW - 10 - (limited ? 34 : 0), most = Math.Max(1e-9, states.SelectMany(s => s).Append(chart.Limit ?? 0).Max());
            double X(double value) => x0 + (x1 - x0) * value / most;
            var glass = _sheet.Area(x0, top - 4, r.Right - 10 - x0, bottom - top + 8, "", "none", "none").On(card);
            (glass.Corner, glass.Clips) = (0, true);
            var bars = new List<(Figure Bar, Figure Number, Figure Label)>();
            for (int i = 0; i < n; i++)
            {
                double y = first + row * (i + 0.5);
                var values = states.Select(s => s[i]).ToList();
                var label = _sheet.Label(r.Left + 24, y, labelW, chart.Labels[i], size, "ink", "left").On(card);
                label.Name = $"label {chart.Name}/{chart.Labels[i]}";
                // Its left end is cut off square at the start of the scale: 8 units of it are hidden.
                var bar = _sheet.Box(x0 - 4, y, 8, thick, "", "accent", "none").On(glass);
                (bar.Corner, bar.Name) = (6, $"bar {chart.Name}/{chart.Labels[i]}");
                var number = _sheet.Label(x0 + 12, y, numberW, "", size + 1, "ink", "left", "semibold").On(card);
                number.Name = $"number {chart.Name}/{chart.Labels[i]}";
                var counting = Counting(values);
                number.Words = t => Num(counting(t));
                double grow = Math.Clamp(_built - Start, 0.2, 0.9);
                void Goes(double at, double value, double seconds)
                {
                    double w = X(value) - x0 + 8;
                    bar.Resize(at, w: w, seconds: seconds).Move(at, x: x0 - 8 + w / 2, seconds: seconds);
                    number.Move(at, x: X(value) + 12 + numberW / 2, seconds: seconds);
                }
                Goes(Start, values[0], grow);
                number.Show(Start, "fade", grow);
                for (int k = 0; k < _at.Length; k++) if (values[k + 1] != values[k]) Goes(_at[k], values[k + 1], Count);
                bars.Add((bar, number, label));
                if (!limited) continue;
                var warn = _sheet.Icon(r.Right - 24 - 13, y, 26, "warning", "bad").On(card);
                (warn.Opacity, warn.Name) = (0, $"warning {chart.Name}/{chart.Labels[i]}");
                bool over = false;
                for (int k = 0; k < states.Count; k++)
                {
                    bool beyond = DashboardStory.Beyond(chart, values[k]);
                    if (beyond == over) continue;
                    double at = k == 0 ? Start + grow : _at[k - 1] + Count * 0.7;
                    bar.Paint(at, fill: beyond ? "bad" : "accent");
                    warn.Fade(at, beyond ? 1 : 0, 0.25);
                    if (beyond) _sounds.Add((at, "hit"));
                    over = beyond;
                }
            }
            for (int k = 0; k < _at.Length; k++) if (!states[k + 1].SequenceEqual(states[k])) _sounds.Add((_at[k], "swish"));
            if (chart.Limit is { } limit)
            {
                var line = _sheet.Line(X(limit), top - 6, X(limit), bottom + 2, "ink", 2.5).On(card);
                (line.Dashed, line.Layer, line.Name) = (true, 2, $"limit {chart.Name}");
                string words = $"{(string.IsNullOrWhiteSpace(chart.LimitName) ? "Limit" : chart.LimitName!.Trim())} {Num(limit)}";
                double w = FigureKit.WidthOf(words, 23) * 1.06;
                var name = _sheet.Label(Math.Clamp(X(limit), r.Left + 24 + w / 2, r.Right - 24 - w / 2), top - 24, w, words, 23, "ink").On(card);
                name.Name = $"limit name {chart.Name}";
            }
            foreach (var (k, place, until) in Marks(c))
            {
                double at = _ran[k] + 0.1;
                for (int i = 0; i < n; i++)
                {
                    var (bar, number, label) = bars[i];
                    if (i == place) { bar.Light(at, until); number.Grow(at, 1.2); if (until is { } back) number.Grow(back, 1); continue; }
                    foreach (var f in new[] { bar, number, label }) { f.Fade(at, 0.35, 0.35); if (until is { } u) f.Fade(u, 1, 0.35); }
                }
                _sounds.Add((at, "pop"));
            }
        }

        // -------------------------------------------------------------- a ring

        private void DrawRing(int c, Place r)
        {
            var chart = _v.Charts[c];
            var card = Card(chart.Name, "chart", r);
            Title(c, r, card);
            var states = _story.States.Select(s => s.Charts[c]).ToList();
            int n = chart.Values.Count, places = chart.Decimals ?? DashboardStory.Places(states.SelectMany(s => s));
            string Num(double x) => Elements.Number(Math.Round(x, places), places, chart.Prefix, chart.Suffix, Style);
            double top = r.Top + 62, bottom = r.Bottom - 22;
            // The names are larger in a card that has the room for it.
            double size = 24 * (r.W > 700 ? Math.Clamp((bottom - top) / (n * 46), 1, 1.35) : 1), numberW = size * 2.7, longest = chart.Labels.Max(l => FigureKit.WidthOf(l, size)) * 1.04, list = 30 + longest + 24 + numberW;
            // They stand beside the ring when that leaves it larger than with the names under it.
            double rowH = size * 1.58, besideR = Math.Min((bottom - top) / 2, (r.W - 48 - 40 - Math.Min(list, r.W * 0.5)) / 2), underR = Math.Min((bottom - top - n * rowH - 18) / 2, (r.W - 48) / 2);
            bool beside = besideR >= underR;
            double radius = Math.Max(30, beside ? besideR : underR), listW = Math.Min(list, beside ? r.W - 48 - 40 - radius * 2 : r.W - 48);
            // The ring and its names stand in the middle of the card together.
            double all = beside ? radius * 2 + 40 + listW : 0, cx = beside ? r.X - all / 2 + radius : r.X, cy = beside ? (top + bottom) / 2 : top + radius + (bottom - top - radius * 2 - 18 - n * rowH) / 2;
            double thick = radius * 0.36, mid = radius - thick / 2, round = 2 * Math.PI * mid;
            string circle = PathOf(Enumerable.Range(0, 181).Select(k => (mid + mid * Math.Sin(k * Math.PI / 90), mid - mid * Math.Cos(k * Math.PI / 90))));
            double grow = Math.Clamp(_built - Start, 0.2, 0.9);
            var shares = states.Select(DashboardStory.Shares).ToList();
            var parts = new List<Figure[]>();
            (double Share, double Turn) Arc(int k, int i)
            {
                double sum = states[k].Sum(), before = states[k].Take(i).Sum() / Math.Max(1e-12, sum), own = states[k][i] / Math.Max(1e-12, sum);
                double gap = own > 1 - 1e-9 ? 0 : Math.Min(own, 4 / round);
                return (own - gap, (before + gap / 2) * 360);
            }
            for (int i = 0; i < n; i++)
            {
                string ink = $"c{i % 8 + 1}";
                var arc = _sheet.Path(cx, cy, mid * 2, mid * 2, circle, mid * 2, mid * 2, ink, "none", thick).On(card);
                (arc.Flat, arc.Name) = (true, $"part {chart.Name}/{chart.Labels[i]}");
                arc.Draw(0, 0, 0);
                var (share, turn) = Arc(0, i);
                arc.Turn = 0;
                arc.Draw(Start, share, grow).Rotate(Start, turn, grow);
                double ly = beside ? cy + (i - (n - 1) / 2.0) * rowH : cy + radius + 18 + (i + 0.5) * rowH, lx = beside ? cx + radius + 40 : r.X - listW / 2;
                var swatch = _sheet.Box(lx + 10, ly, 20, 20, "", ink, "none").On(card);
                swatch.Corner = 5;
                var label = _sheet.Label(lx + 32, ly, listW - 32 - numberW, chart.Labels[i], size, "ink", "left").On(card);
                label.Name = $"label {chart.Name}/{chart.Labels[i]}";
                var said = _sheet.Label(lx + listW, ly, numberW, $"{shares[0][i]}%", size, "ink", "right", "semibold").On(card);
                said.Name = $"share {chart.Name}/{chart.Labels[i]}";
                for (int k = 0; k < _at.Length; k++)
                {
                    if (states[k + 1].SequenceEqual(states[k])) continue;
                    var (now, to) = Arc(k + 1, i);
                    arc.Draw(_at[k], now, Count).Rotate(_at[k], to, Count);
                    if (shares[k + 1][i] != shares[k][i]) said.Say(_at[k] + Count * 0.4, $"{shares[k + 1][i]}%", 0.25);
                }
                parts.Add(new[] { arc, swatch, label, said });
            }
            for (int k = 0; k < _at.Length; k++) if (!states[k + 1].SequenceEqual(states[k])) _sounds.Add((_at[k], "swish"));

            // In its middle the whole; while a part is called out, that part.
            double room = (radius - thick) * 2 * 0.86;
            bool percent = chart.Suffix?.Contains('%') == true;
            var sums = Counting(states.Select(s => s.Sum()).ToList());
            // Two lines round the middle: a number and a few quiet words under it.
            (Figure Number, Figure Words) Middle(string number, string words, double size)
            {
                size = Math.Min(size, room * 0.42);
                var one = _sheet.Label(cx, cy - 14, room, number, size, "ink", "center", "semibold").On(card);
                return (one, _sheet.Label(cx, cy - 14 + size * 0.68 + 16, room * 0.86, words, 22, "soft").On(card));
            }
            var (whole, under) = Middle("", "in all", Math.Clamp(room / Math.Max(3, states.Max(s => Num(s.Sum()).Length)) / 0.56, 22, 48));
            whole.Name = $"whole {chart.Name}";
            whole.Words = t => Num(sums(t));
            if (percent) (whole.Opacity, under.Opacity) = (0, 0);
            else foreach (var f in new[] { whole, under }) f.Show(Start, "fade", grow);
            foreach (var (k, place, until) in Marks(c))
            {
                double at = _ran[k] + 0.1;
                var (big, small) = Middle($"{shares[k + 1][place]}%", percent ? chart.Labels[place] : Num(states[k + 1][place]), Math.Clamp(room / 4 / 0.56, 24, 56));
                big.Name = $"mark {chart.Name} {k + 1}";
                foreach (var f in new[] { big, small }) { f.Show(at, "fade", 0.35); if (until is { } u) f.Hide(u, 0.3); }
                if (!percent) foreach (var f in new[] { whole, under }) { f.Fade(at, 0, 0.25); if (until is { } u) f.Fade(u, 1, 0.35); }
                for (int i = 0; i < n; i++)
                    if (i != place) foreach (var f in parts[i]) { f.Fade(at, 0.3, 0.35); if (until is { } u) f.Fade(u, 1, 0.35); }
                _sounds.Add((at, "pop"));
            }
        }

        // -------------------------------------------------------------- an alert

        private void DrawAlert(int c, Place r)
        {
            var chart = _v.Charts[c];
            var alert = chart.Alert!;
            var alarms = _story.Alarms.Where(a => a.Chart == c).ToList();
            if (alarms.Count == 0 || chart.Limit is not { } limit) return;
            string Num(double x) => Said(chart, x, Style);
            double to = alert.To is { Length: > 0 } who ? FigureKit.WidthOf(who, 24) * 1.04 + 62 : 0;
            string Short(DashboardAlarm a) => $"{chart.Labels[a.At]}: {Num(a.Value)}, {(chart.Below ? "under" : "over")} the limit of {Num(limit)}";
            // With the chart's name when there is room for it (the chart's own edge shows which one it is, too).
            bool named = alarms.Max(a => FigureKit.WidthOf($"{chart.Name}, {Short(a)}", 23)) <= r.W - 96 - 26 - to;
            string Why(DashboardAlarm a) => named ? $"{chart.Name}, {Short(a)}" : Short(a);
            string Well(DashboardAlarm a) => chart.Type == DashboardChartKind.Line ? $"Back to normal, {chart.Labels[a.Ends!.Value]}: {Num(chart.Values[a.Ends.Value])}" : "Back to normal: all are within the limit";
            double words = Math.Max(FigureKit.WidthOf(alert.Text, 28), alarms.Max(a => Math.Max(FigureKit.WidthOf(Why(a), 23), a.Ends is null ? 0 : FigureKit.WidthOf(Well(a), 23)))) * 1.03;
            double w = Math.Min(r.W, 96 + words + 26 + to), left = Math.Clamp(_grid.Charts[c].Left, r.Left, r.Right - w);
            var card = _sheet.Area(left, r.Top, w, r.H, "", "panel", "bad");
            (card.Corner, card.Thick, card.Shadow, card.Name) = (14, 3, true, $"alert {chart.Name}");
            var sign = _sheet.Box(left + 48, r.Y, 56, 56, "", "bad", "none").On(card);
            (sign.Shape, sign.Name) = ("circle", $"alert sign {chart.Name}");
            var bell = _sheet.Icon(left + 48, r.Y, 34, "bell", "on-bad").On(sign);
            var tick = _sheet.Icon(left + 48, r.Y, 34, "check", "on-good").On(sign);
            tick.Opacity = 0;
            double room = w - 96 - 20 - to;
            _sheet.Label(left + 92, r.Y - 17, room, alert.Text, 28, "ink", "left", "semibold").On(card).Name = $"alert text {chart.Name}";
            var why = _sheet.Label(left + 92, r.Y + 20, room, Why(alarms[0]), 23, "ink", "left").On(card);
            why.Name = $"alert why {chart.Name}";
            if (to > 0)
            {
                double x = left + w - to;
                _sheet.Line(x, r.Top + 18, x, r.Bottom - 18, "line", 2).On(card);
                _sheet.Icon(x + 30, r.Y, 30, "user", "ink").On(card);
                _sheet.Label(x + 52, r.Y, to - 62, alert.To!, 24, "ink", "left").On(card).Name = $"alert to {chart.Name}";
            }
            bool first = true;
            foreach (var a in alarms)
            {
                bool line = chart.Type == DashboardChartKind.Line;
                double at = (line ? When(c, a.At) ?? _built : a.Step < 0 ? _built : _at[a.Step] + Count) + 0.15;
                if (first)
                {
                    card.Show(at, "right", 0.5);
                    _cards.Add((chart.Name, card, at));
                }
                else
                {
                    why.Say(at, Why(a));
                    card.Paint(at, edge: "bad").Pulse(at, 1.03);
                    sign.Paint(at, fill: "bad");
                    bell.Fade(at, 1, 0.2);
                    tick.Fade(at, 0, 0.2);
                }
                first = false;
                _sounds.Add((at, "ding"));
                if (a.Ends is not { } ends) continue;
                double well = (line ? When(c, ends) ?? _built : _at[ends] + Count) + 0.15;
                why.Say(well, Well(a));
                card.Paint(well, edge: "good");
                sign.Paint(well, fill: "good");
                bell.Fade(well, 0, 0.2);
                tick.Fade(well, 1, 0.2);
                _sounds.Add((well, "chime"));
            }
        }
    }
}
