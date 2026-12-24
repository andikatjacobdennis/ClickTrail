namespace ClickTrail.Core.Video;

/// <summary>
/// Where the atoms of a molecule stand, with a bond as the unit and y going down. Rings are regular, chains run in a zigzag (straight on, when every
/// atom is shown), branches take the widest free angle, and what would lie on something else is turned over or moved out.
/// </summary>
internal sealed class MolLayout
{
    private sealed class RingSystem
    {
        public HashSet<int> Atoms { get; } = new();
        public List<IReadOnlyList<int>> Rings { get; } = new();
    }

    private readonly MolGraph _g;
    private readonly bool _all;
    private readonly List<RingSystem> _systems = new();
    private readonly double[] _x, _y;
    private readonly bool[] _set;
    private readonly int[] _from;

    private MolLayout(MolGraph g, bool all)
    {
        (_g, _all) = (g, all);
        (_x, _y, _set, _from) = (new double[g.Atoms.Count], new double[g.Atoms.Count], new bool[g.Atoms.Count], Enumerable.Repeat(-1, g.Atoms.Count).ToArray());
        foreach (var ring in g.Rings())
        {
            var touching = _systems.Where(s => ring.Any(s.Atoms.Contains)).ToList();
            var into = touching.FirstOrDefault() ?? new RingSystem();
            foreach (var other in touching.Skip(1)) { into.Atoms.UnionWith(other.Atoms); into.Rings.AddRange(other.Rings); _systems.Remove(other); }
            if (touching.Count == 0) _systems.Add(into);
            into.Atoms.UnionWith(ring);
            into.Rings.Add(ring);
        }
    }

    /// <summary>Places every atom; each molecule stands around its own middle. <paramref name="all"/>: every atom is shown, so chains run straight.</summary>
    public static void Place(MolGraph g, bool all)
    {
        var layout = new MolLayout(g, all);
        foreach (var part in g.Atoms.Select((a, i) => (a.Part, i)).GroupBy(x => x.Part).OrderBy(x => x.Key)) layout.Part(part.Select(x => x.i).ToList());
        for (int i = 0; i < g.Atoms.Count; i++) (g.Atoms[i].X, g.Atoms[i].Y) = (layout._x[i], layout._y[i]);
    }

    /// <summary>The turns that keep a molecule's usual look: rings stay on a corner, chains level.</summary>
    public static IReadOnlyList<double> Turns(MolGraph g, int part, bool tall)
    {
        var rings = g.Rings().Where(r => g.Atoms[r[0]].Part == part).ToList();
        if (rings.Count == 1) { int n = rings[0].Count; return Enumerable.Range(0, n).Select(k => k * 360.0 / n).ToList(); }
        return rings.Count > 1 ? (tall ? new double[] { 0, 90, 180 } : new double[] { 0, 180 }) : tall ? new double[] { 0, 90 } : new double[] { 0 };
    }

    private static double Rad(double d) => d * Math.PI / 180;
    private double Direction(int a, int b) => Math.Atan2(_y[a] - _y[b], _x[b] - _x[a]) * 180 / Math.PI;
    private static double Near(double a) { a %= 360; return a > 180 ? a - 360 : a <= -180 ? a + 360 : a; }
    private RingSystem? System(int i) => _systems.FirstOrDefault(s => s.Atoms.Contains(i));

    /// <summary>How far the molecule goes on behind <paramref name="to"/>, in atoms that are not hydrogen.</summary>
    private double Reach(int to, int from)
    {
        var seen = new HashSet<int> { from, to };
        var row = new List<int> { to };
        double far = _g.Atoms[to].Symbol == "H" ? 0.1 : 1;
        for (int depth = 2; row.Count > 0; depth++)
        {
            row = row.SelectMany(_g.Next).Where(seen.Add).ToList();
            if (row.Any(n => _g.Atoms[n].Symbol != "H")) far = depth;
        }
        return far;
    }

    // The longest way on comes first; of two that are the same, the one with a single bond.
    private List<int> Unset(int i) => _g.Next(i).Where(n => !_set[n]).OrderByDescending(n => Reach(n, i)).ThenBy(n => _g.Between(i, n)!.Order).ThenBy(n => _g.Atoms[n].Hydrogens > 0 ? 0 : 1).ThenBy(n => n).ToList();

    private void Part(List<int> part)
    {
        var rings = _systems.Where(s => part.Contains(s.Atoms.First())).OrderByDescending(s => s.Atoms.Count).ToList();
        if (rings.Count > 0) { Ring(rings[0], -1, 0); foreach (int i in rings[0].Atoms.OrderBy(a => a)) Out(i); }
        else
        {
            var heavy = part.Where(i => _g.Atoms[i].Symbol != "H").DefaultIfEmpty(part[0]).ToList();
            int start = heavy.OrderByDescending(i => Reach(i, -1)).ThenBy(i => i).First();
            _set[start] = true;
            First(start, heavy.Count);
        }
        Settle(part);
        double mx = (part.Min(i => _x[i]) + part.Max(i => _x[i])) / 2, my = (part.Min(i => _y[i]) + part.Max(i => _y[i])) / 2;
        foreach (int i in part) { _x[i] -= mx; _y[i] -= my; }
    }

    private bool Straight(int i) => _g.At(i).Any(b => b.Order == 3) || _g.At(i).Count(b => b.Order == 2) >= 2;

    private void First(int i, int heavy)
    {
        var u = Unset(i);
        if (u.Count == 0) return;
        double[] to;
        // Two hydrogens on oxygen or sulphur stand at an angle, as in water.
        if (u.Count == 2 && _g.Atoms[i].Symbol is "O" or "S" && u.All(n => _g.Atoms[n].Symbol == "H")) to = new[] { -37.75, 217.75 };
        // Ammonia is no flat molecule: its hydrogens stand under it.
        else if (u.Count == 3 && _g.Atoms[i].Symbol is "N" or "P" or "O" && u.All(n => _g.Atoms[n].Symbol == "H")) to = new[] { -25.0, 205, 270 };
        else if (u.Count == 1) to = new[] { u[0] < i ? 180.0 : _all || heavy <= 2 || Straight(i) || Straight(u[0]) ? 0 : 30 };
        else if (u.Count == 2) to = _all || Straight(i) ? new double[] { 0, 180 } : new double[] { 30, 150 };
        else if (u.Count == 3) to = _all ? new double[] { 0, 120, 240 } : new double[] { 30, 150, 270 };
        else if (u.Count == 4 && u.Count(n => Way(i, n) != 0) == 2)
        {
            // As a tetrahedron is drawn: two bonds in the plane, one towards the viewer and one away.
            var flat = u.Where(n => Way(i, n) == 0).ToList();
            to = u.Select(n => Way(i, n) > 0 ? -65.0 : Way(i, n) < 0 ? -20 : n == flat[0] ? 200 : 90).ToArray();
        }
        else to = Enumerable.Range(0, u.Count).Select(k => k * 360.0 / u.Count).ToArray();
        Go(i, u.Select((n, k) => (n, to[k], to[k] > 0 && to[k] < 90 ? -1 : 1)).ToList());
    }

    private int Way(int i, int n) => _g.Between(i, n)!.Way * (_g.Between(i, n)!.A == i ? 1 : -1);

    private void Go(int i, List<(int Atom, double To, int Turn)> ways)
    {
        foreach (var (n, to, _) in ways)
        {
            (_x[n], _y[n]) = (_x[i] + Math.Cos(Rad(to)), _y[i] - Math.Sin(Rad(to)));
            (_set[n], _from[n]) = (true, i);
        }
        foreach (var (n, to, turn) in ways) Walk(n, to, turn);
    }

    /// <summary>Goes on from an atom that was reached in the direction <paramref name="d"/>; <paramref name="s"/> is the side of the next turn.</summary>
    private void Walk(int i, double d, int s)
    {
        if (System(i) is { } system && system.Atoms.All(a => a == i || !_set[a]))
        {
            int others = _g.Next(i).Count(n => !_set[n] && !system.Atoms.Contains(n));
            Ring(system, i, d + 180 - (others > 0 ? 30 : 0));
            if (others > 0) Go(i, Unset(i).Select(n => (n, d + 180 - 60, -1)).Take(1).ToList());
            foreach (int a in system.Atoms.OrderBy(a => a)) if (a != i) Out(a);
            return;
        }
        var u = Unset(i);
        if (u.Count == 0) return;
        List<(int, double, int)> ways;
        bool leaves = u.All(n => Reach(n, i) <= 1);
        if (u.Count == 1)
        {
            bool level = Math.Abs(Near(d) % 90) < 1;
            ways = new() { (u[0], Straight(i) || _all && level ? d : d + 60 * s, Straight(i) || _all && level ? s : -s) };
        }
        else if (u.Count == 2) ways = new() { (u[0], d + 60 * s, -s), (u[1], d - 60 * s, s) };
        else if (u.Count == 3 && (_all || leaves && u.All(n => Way(i, n) == 0))) ways = new() { (u[0], d, s), (u[1], d + 90, 1), (u[2], d - 90, -1) };
        else if (u.Count == 3)
        {
            // The chain goes on in its zigzag; the two others stand on the other side, the one towards the viewer first.
            var rest = u.Skip(1).OrderByDescending(n => Way(i, n)).ToList();
            if (Way(i, u[0]) != 0 && u.FirstOrDefault(n => Way(i, n) == 0, -1) is var plain && plain >= 0) rest = u.Where(n => n != plain).OrderByDescending(n => Way(i, n)).ToList();
            int main = u.First(n => !rest.Contains(n));
            ways = new() { (main, d + 60 * s, -s), (rest[0], d - 60 * s + 27 * s, s), (rest[1], d - 60 * s - 27 * s, s) };
        }
        else ways = u.Select((n, k) => (n, d + 180 + (k + 1) * 360.0 / (u.Count + 1), 1)).ToList();
        Go(i, ways);
    }

    /// <summary>What hangs on an atom of a ring goes away from the ring.</summary>
    private void Out(int i)
    {
        var u = Unset(i);
        if (u.Count == 0) return;
        double d = Outward(i);
        int Level(double to) => Math.Abs(Math.Sin(Rad(to + 60))) < Math.Abs(Math.Sin(Rad(to - 60))) - 0.01 ? 1 : -1;
        Go(i, u.Count == 1 ? new() { (u[0], d, Level(d)) } : u.Select((n, k) => (n, d + (u.Count == 2 ? 60 * (0.5 - k) : 50 * (1 - k)), k == 0 ? 1 : -1)).ToList());
    }

    private double Outward(int i)
    {
        double x = 0, y = 0;
        foreach (int n in _g.Next(i)) if (System(i)!.Atoms.Contains(n)) { double a = Rad(Direction(i, n)); x -= Math.Cos(a); y -= Math.Sin(a); }
        return Math.Atan2(y, x) * 180 / Math.PI;
    }

    // ------------------------------------------------------------------------------------------------ rings

    private static List<int> Shared(IReadOnlyList<int> a, IReadOnlyList<int> b) => a.Where(b.Contains).ToList();

    /// <summary>Puts rings that hang together: on their own, or joined at <paramref name="at"/> so that they look away from what is in the direction <paramref name="outward"/>.</summary>
    private void Ring(RingSystem system, int at, double outward)
    {
        var done = new List<(IReadOnlyList<int> Ring, double X, double Y)>();
        var place = new Dictionary<int, (double X, double Y)>();
        void Round(IReadOnlyList<int> ring, double cx, double cy, int first, double angle, int way)
        {
            int n = ring.Count, s = ring.ToList().IndexOf(first);
            double r = 0.5 / Math.Sin(Math.PI / n);
            for (int k = 0; k < n; k++)
            {
                double a = Rad(angle + way * k * 360.0 / n);
                (double X, double Y) p = (cx + r * Math.Cos(a), cy - r * Math.Sin(a));
                int atom = ring[(s + k) % n];
                if (place.TryGetValue(atom, out var was) && Math.Abs(was.X - p.X) + Math.Abs(was.Y - p.Y) > 0.2) throw new ChemistryException("its rings do not lie flat as regular rings: such a molecule is not drawn yet.");
                place.TryAdd(atom, p);
            }
            done.Add((ring, cx, cy));
        }
        foreach (var a in system.Rings) foreach (var b in system.Rings) if (a != b && Shared(a, b).Count > 2) throw new ChemistryException("two of its rings share more than one bond (a cage): such a molecule is not drawn yet.");
        var left = system.Rings.OrderBy(r => r.Min()).ToList();
        var ring = left[0];
        left.RemoveAt(0);
        int size = ring.Count;
        if (left.FirstOrDefault(r => Shared(ring, r).Count == 2) is { } second)
        {
            // The bond that two rings share stands upright, so that they lie side by side.
            var both = Shared(ring, second);
            int a = ring.ToList().IndexOf(both[0]);
            int first = ring[(a + 1) % size] == both[1] ? both[0] : both[1];
            Round(ring, 0, 0, first, 180.0 / size, -1);
        }
        else
        {
            int main = ring.OrderByDescending(i => _g.Next(i).Where(n => !system.Atoms.Contains(n)).Select(n => Reach(n, i)).DefaultIfEmpty(0).Max()).ThenBy(i => _g.Atoms[i].Symbol == "C" ? 1 : 0).ThenBy(i => i).First();
            Round(ring, 0, 0, main, size == 4 ? 45 : 90, -1);
        }
        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(r => done.Any(d => Shared(d.Ring, r).Count == 2)) ?? left.First(r => done.Any(d => Shared(d.Ring, r).Count == 1));
            left.Remove(next);
            int n = next.Count;
            var by = done.Where(d => Shared(d.Ring, next).Count > 0).OrderByDescending(d => Shared(d.Ring, next).Count).First();
            var shared = Shared(by.Ring, next);
            var (ax, ay) = place[shared[0]];
            var (bx, by2) = shared.Count == 2 ? place[shared[1]] : (ax, ay);
            double mx = (ax + bx) / 2, my = (ay + by2) / 2, ux = mx - by.X, uy = my - by.Y, l = Math.Sqrt(ux * ux + uy * uy);
            double far = shared.Count == 2 ? 0.5 / Math.Tan(Math.PI / n) : 0.5 / Math.Sin(Math.PI / n), cx = mx + ux / l * far, cy = my + uy / l * far;
            double Angle(double x, double y) => Math.Atan2(cy - y, x - cx) * 180 / Math.PI;
            int way = 1;
            if (shared.Count == 2)
            {
                way = Near(Angle(bx, by2) - Angle(ax, ay)) > 0 ? 1 : -1;
                if (next[(next.ToList().IndexOf(shared[0]) + 1) % n] != shared[1]) way = -way;
            }
            Round(next, cx, cy, shared[0], Angle(ax, ay), way);
        }
        double x0 = at < 0 ? 0 : _x[at], y0 = at < 0 ? 0 : _y[at];
        foreach (var (atom, p) in place)
        {
            if (atom != at) _from[atom] = at;
            (_x[atom], _y[atom], _set[atom]) = (p.X, p.Y, true);
        }
        if (at < 0) return;
        double turn = Rad(outward - Outward(at)), c = Math.Cos(turn), s2 = Math.Sin(turn);
        var (ox, oy) = place[at];
        foreach (var (atom, p) in place)
        {
            double dx = p.X - ox, dy = -(p.Y - oy);
            (_x[atom], _y[atom]) = (x0 + dx * c - dy * s2, y0 - (dx * s2 + dy * c));
        }
    }

    // ------------------------------------------------------------------------------------------------ nothing on anything else

    private List<int> Behind(int i, List<int> part) => part.Where(a => { for (int at = _from[a]; at >= 0; at = _from[at]) if (at == i) return true; return false; }).ToList();

    private static double ToLine(double px, double py, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / Math.Max(1e-9, dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(ax + t * dx - px, 2) + Math.Pow(ay + t * dy - py, 2));
    }

    internal static bool Cross(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        static double Side(double x1, double y1, double x2, double y2, double x, double y) => (x2 - x1) * (y - y1) - (y2 - y1) * (x - x1);
        return Side(ax, ay, bx, by, cx, cy) * Side(ax, ay, bx, by, dx, dy) < -1e-9 && Side(cx, cy, dx, dy, ax, ay) * Side(cx, cy, dx, dy, bx, by) < -1e-9;
    }

    private double Crowd(List<int> part)
    {
        double sum = 0;
        for (int a = 0; a < part.Count; a++)
            for (int b = a + 1; b < part.Count; b++)
            {
                int i = part[a], j = part[b];
                double d = Math.Sqrt(Math.Pow(_x[i] - _x[j], 2) + Math.Pow(_y[i] - _y[j], 2));
                if (d < 0.8 && _g.Between(i, j) is null) sum += (0.8 - d) * 4 + 0.2;
            }
        var bonds = _g.Bonds.Where(b => part.Contains(b.A)).ToList();
        for (int a = 0; a < bonds.Count; a++)
        {
            var (p, q) = (bonds[a].A, bonds[a].B);
            for (int b = a + 1; b < bonds.Count; b++)
            {
                var (r, s) = (bonds[b].A, bonds[b].B);
                if (p != r && p != s && q != r && q != s && Cross(_x[p], _y[p], _x[q], _y[q], _x[r], _y[r], _x[s], _y[s])) sum += 3;
            }
            foreach (int i in part)
                if (i != p && i != q && ToLine(_x[i], _y[i], _x[p], _y[p], _x[q], _y[q]) is var d && d < 0.38) sum += (0.38 - d) * 4 + 0.2;
        }
        return sum;
    }

    private void Over(int i, List<int> part)
    {
        int f = _from[i];
        double dx = _x[i] - _x[f], dy = _y[i] - _y[f], l = dx * dx + dy * dy;
        foreach (int a in Behind(i, part))
        {
            double px = _x[a] - _x[f], py = _y[a] - _y[f], t = (px * dx + py * dy) / l;
            (_x[a], _y[a]) = (_x[f] + 2 * t * dx - px, _y[f] + 2 * t * dy - py);
        }
    }

    private void Further(int i, List<int> part, double by)
    {
        int f = _from[i];
        double dx = _x[i] - _x[f], dy = _y[i] - _y[f], l = Math.Sqrt(dx * dx + dy * dy);
        foreach (int a in Behind(i, part).Append(i)) { _x[a] += dx / l * by; _y[a] += dy / l * by; }
    }

    private void Settle(List<int> part)
    {
        double now = Crowd(part);
        if (now < 1e-6) return;
        // Only what hangs on a chain or a ring can be turned over, not an atom of a ring.
        var free = part.Where(i => _from[i] >= 0 && (System(i) is not { } s || !s.Atoms.Contains(_from[i])) && Behind(i, part).Count > 0).ToList();
        var longer = new Dictionary<int, double>();
        for (int round = 0; round < 12 && now > 1e-6; round++)
        {
            double best = now - 1e-6;
            Action? take = null;
            void Try(Action forth, Action back, double cost)
            {
                forth();
                double then = Crowd(part) + cost;
                back();
                if (then < best) (best, take) = (then, forth);
            }
            foreach (int i in free) Try(() => Over(i, part), () => Over(i, part), 0);
            if (take is null && free.Count <= 16)
                foreach (int i in free) foreach (int j in free) if (i < j) Try(() => { Over(i, part); Over(j, part); }, () => { Over(j, part); Over(i, part); }, 0);
            if (take is null)
                foreach (int i in free)
                    if (longer.GetValueOrDefault(i) < 1.4) Try(() => { Further(i, part, 0.5); longer[i] = longer.GetValueOrDefault(i) + 0.5; }, () => { Further(i, part, -0.5); longer[i] = longer.GetValueOrDefault(i) - 0.5; }, 0.1);
            if (take is null) break;
            take();
            now = Crowd(part);
        }
        if (now > 0.9) throw new ChemistryException("its atoms would lie on each other when it is drawn flat: show a part of it, with R for the rest.");
    }
}
