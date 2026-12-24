namespace ClickTrail.Core.Video;

/// <summary>What a thing in a 3D scene is made of at one moment, round its own middle.</summary>
internal sealed record SolidLocal(IReadOnlyList<SolidPart> Parts, IReadOnlyList<SolidLine> Lines)
{
    public static readonly SolidLocal Nothing = new(Array.Empty<SolidPart>(), Array.Empty<SolidLine>());
}

/// <summary>
/// A thing in a 3D scene over time: a cube, a surface, a molecule. It is turned, moved, sized, shown and lit in the same way
/// whatever it is; what it is made of is asked of it anew for each moment (a net that unfolds, a solid that grows).
/// </summary>
internal sealed class SolidThing
{
    public required string Name { get; init; }
    /// <summary>What it is called when it is told what the scene shows ("a blue cone").</summary>
    public string Said { get; init; } = "";
    public required Func<double, SolidLocal> Local { get; init; }
    /// <summary>Points on it, for the places labels point at: by words ("top front"), in its own measures.</summary>
    public Func<string, double, V3?> Spot { get; init; } = (_, _) => V3.Zero;
    /// <summary>It stands on the ground however it is turned.</summary>
    public bool Stands { get; init; }
    public double Level { get; init; }
    /// <summary>How it is turned at first.</summary>
    public Placing First { get; init; } = Placing.Same;
    /// <summary>It keeps to its place whatever the scene does to the rest (axes, a floor plan).</summary>
    public bool Quiets { get; init; } = true;
    /// <summary>It grows as it comes in; else it only fades in.</summary>
    public bool Grows { get; init; } = true;
    /// <summary>Its places are numbers on the axes.</summary>
    public bool Mapped { get; init; }
    /// <summary>The model or the word it is a part of: that draws it.</summary>
    public SolidThing? Whole { get; init; }
    /// <summary>Where it is, when it does not work that out itself (a part goes with its whole).</summary>
    public Func<double, Placing>? Placed { get; init; }
    /// <summary>The parts it is made of, when they have names.</summary>
    public SolidWhole? Holds { get; init; }
    /// <summary>Where it is while a hand carries it, and after that hand has let go of it; null before.</summary>
    public Func<double, Placing?>? Carried { get; set; }
    /// <summary>A few simple shapes that stand for it where only its room counts: for the places of labels.</summary>
    public Func<double, IReadOnlyList<SolidPart>>? Rough { get; init; }
    /// <summary>It breathes and looks about: it goes on moving after the last step.</summary>
    public bool Lives { get; init; }
    /// <summary>The words for places on it that are its own ("left hand"); null: those of all shapes.</summary>
    public Func<string, string?>? NoPlace { get; init; }
    /// <summary>How far below its middle it reaches when it is turned like this, when that is known better than from its meshes.</summary>
    public Func<double, Placing, double>? Lowest { get; init; }
    /// <summary>How much of it has been built up, from its foot (0 to 1).</summary>
    public NumberTrack Built { get; } = new(1);
    /// <summary>Settings of its surface that move, by their names: "glow", "ripples", a value of its shader.</summary>
    public Dictionary<string, (NumberTrack[] Numbers, WordTrack? Colour)> Sets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public NumberTrack X { get; } = new(0);
    public NumberTrack Y { get; } = new(0);
    public NumberTrack Z { get; } = new(0);
    public NumberTrack Size { get; } = new(1);
    public NumberTrack Seen { get; } = new(1);
    public NumberTrack Lit { get; } = new(0);
    public NumberTrack Quiet { get; } = new(0);
    public WordTrack? Colour { get; set; }
    /// <summary>It grows as it comes in.</summary>
    public NumberTrack Grown { get; } = new(1);
    /// <summary>Lines drawn on it besides its own (a measured height), each with how much of it is seen.</summary>
    public List<(SolidLine Line, Func<double, double> Seen, Func<double, Placing>? Goes)> Extras { get; } = new();
    /// <summary>The points it may ever take up, in its own measures, when that is known better than from its meshes.</summary>
    public Func<double, IEnumerable<V3>>? Reach { get; init; }
    /// <summary>It counts for the size of the picture.</summary>
    public bool Counts { get; init; } = true;
    /// <summary>When it is there, and when it goes.</summary>
    public bool There { get; private set; } = true;
    private readonly List<(double At, bool On)> _switches = new();

    /// <summary>It is not there at first.</summary>
    public void Later() { There = false; Seen.First = 0; Grown.First = Grows ? 0.001 : 1; }

    /// <summary>It is not there at first, and is built up from its foot later.</summary>
    public void Unbuilt() { There = false; Seen.First = 0; Built.First = 0; }

    public void Build(double at, double seconds, Ease ease)
    {
        if (!On(at)) { _switches.Add((at, true)); Seen.Set(at, 1, 0, Ease.Line); }
        Built.Set(at, 0, 0, Ease.Line);
        Built.Set(at + 1e-4, 1, seconds, ease);
    }

    public void Show(double at, double seconds = 0.7)
    {
        if (On(at)) return;
        _switches.Add((at, true));
        Seen.Set(at, 1, Grows ? Math.Min(0.25, seconds) : seconds * 0.8, Ease.Smooth);
        if (!Grows) return;
        Grown.Set(at, 0.55, 0, Ease.Line);
        Grown.Set(at + 1e-4, 1, seconds, Ease.Out);
    }

    public void Hide(double at, double seconds = 0.4)
    {
        if (!On(at)) return;
        _switches.Add((at, false));
        Seen.Set(at, 0, seconds, Ease.Smooth);
    }

    public bool On(double t) { bool on = There; foreach (var (at, now) in _switches) if (at <= t + 1e-9) on = now; return on; }

    /// <summary>From when to when it is there.</summary>
    public IReadOnlyList<(double From, double To)> Times => SolidTimes.Of(There, _switches);

    /// <summary>It stays as it is all the time.</summary>
    public bool Still => !X.Changes && !Y.Changes && !Z.Changes && !Size.Changes && _turns.Count == 0 && _spins.Count == 0 && !Alive && Carried is null;
    /// <summary>What it is made of changes over time.</summary>
    public bool Alive { get; init; }
    private readonly List<(double At, double Seconds, V3 About, double Degrees, Ease Ease)> _turns = new();
    private readonly List<(double At, V3 About, double Speed)> _spins = new();
    private const double Ramp = 0.8;

    public void Turn(double at, double seconds, V3 about, double degrees, Ease ease) => _turns.Add((at, seconds, about, degrees, ease));
    public void Spin(double at, V3 about, double speed) => _spins.Add((at, about, speed));
    /// <summary>It turns by itself from some moment on.</summary>
    public bool Spins => Lives || _spins.Any(s => s.Speed != 0);

    internal static double Turned(double age, double? until)
    {
        // It starts softly and comes to rest softly.
        double On(double d) => d <= 0 ? 0 : d < Ramp ? d * d / (2 * Ramp) : d - Ramp / 2;
        if (until is not { } end || age <= end) return On(age);
        double after = Math.Min(Ramp, age - end), rate = Math.Min(1, end / Ramp);
        return On(end) + rate * (after - after * after / (2 * Ramp));
    }

    public Placing TurnedAt(double t)
    {
        var now = First;
        int s = 0;
        void Spinning(double before)
        {
            for (; s < _spins.Count && _spins[s].At <= before; s++)
            {
                var (at, about, speed) = _spins[s];
                if (speed == 0 || t <= at) continue;
                double? until = s + 1 < _spins.Count ? _spins[s + 1].At - at : null;
                now = Placing.Turned(about, speed * Turned(t - at, until)).After(now);
            }
        }
        foreach (var (at, seconds, about, degrees, ease) in _turns)
        {
            Spinning(at);
            if (t <= at) break;
            now = Placing.Turned(about, degrees * (seconds <= 0 ? 1 : ease.At(Math.Min(1, (t - at) / seconds)))).After(now);
        }
        Spinning(double.PositiveInfinity);
        return now;
    }

    public Placing At(double t)
    {
        if (Placed is { } placed) return placed(t);
        return Carried?.Invoke(t) ?? Own(t);
    }

    /// <summary>Where it is by itself, when no hand carries it.</summary>
    public Placing Own(double t)
    {
        double k = Math.Max(1e-4, Size.At(t) * Grown.At(t));
        var turned = TurnedAt(t).After(Placing.Sized(k, k, k));
        double z = Z.At(t);
        if (Stands) z += Level + (Lowest is { } low ? low(t, turned) : Local(t).Parts.Select(p => Under(turned, p)).DefaultIfEmpty(0).Max());
        return turned with { At = new V3(X.At(t), Y.At(t), z) };
    }

    /// <summary>What its surface is like at a moment: the settings that move, and the time for what moves by itself.</summary>
    public SolidDress? Dressed(SolidDress? dress, double t)
    {
        if (dress is null && Sets.Count == 0) return null;
        var d = dress ?? new SolidDress();
        if (Sets.TryGetValue("glow", out var glow)) d = d with { GlowStrength = glow.Numbers[0].At(t) };
        if (Sets.TryGetValue("ripples", out var waves) && waves.Numbers[0].At(t) is var high) d = d with { Ripples = high, Moves = d.Moves || high > 0.0005 };
        if (d.Own is { } own && Sets.Count > 0)
            d = d with
            {
                Own = own with
                {
                    Values = own.Shader.Values.Select((v, k) => !Sets.TryGetValue(v.Name, out var set) ? own.Values[k]
                        : set.Colour?.At(t) is { } c ? new ShaderNow(own.Values[k].Numbers, c.From, c.To, c.Share) : new ShaderNow(set.Numbers.Select(n => Math.Round(n.At(t), 6)).ToList())).ToList(),
                },
            };
        return d.Moves ? d with { Time = Math.Round(t, 4) } : d;
    }

    /// <summary>A pattern or a picture with colours of its own, when the thing is painted another colour: they step back behind it.</summary>
    /// <param name="first">What its colour was before it was painted.</param>
    public static SolidDress? Painted(SolidDress? dress, string first, (string From, string To, double Share) c) =>
        dress is null || dress.ColorA == "own" || dress.Picture is null && dress.Pattern == 0 ? dress
        : dress with { Painted = (c.From == first, c.To == first) switch { (true, true) => 0, (true, false) => c.Share, (false, true) => 1 - c.Share, _ => 1 } };

    internal static double Under(Placing turned, SolidPart p)
    {
        var whole = turned.After(p.At);
        return p.Mesh.Under(whole with { At = V3.Zero }) - whole.At.Z;
    }

    /// <summary>The same, or the simple shapes that stand for it.</summary>
    public void Stand(double t, List<SolidPart> parts, List<SolidLine> lines) { if (Rough is null) Add(t, parts, lines); else if (On(t)) parts.AddRange(Rough(t)); }

    /// <summary>Its parts and lines in the scene, as they are seen at that moment.</summary>
    public void Add(double t, List<SolidPart> parts, List<SolidLine> lines)
    {
        if (Whole is not null) return;
        double seen = Math.Clamp(Seen.At(t), 0, 1), built = Math.Clamp(Built.At(t), 0, 1);
        if (seen <= 0.004 || built <= 0.0005) return;
        var at = At(t);
        double lit = Math.Clamp(Lit.At(t), 0, 1), quiet = Math.Clamp(Quiet.At(t), 0, 1);
        var local = Local(t);
        var colour = Colour?.At(t);
        (string From, string To, double Share) Painted(SolidPart p) =>
            colour is not { } c ? p.Color : p.Color.To == "own" ? c : Colour!.First != "own" ? p.Color : (c.From == "own" ? p.Color.To : c.From, c.To == "own" ? p.Color.To : c.To, c.Share);
        SolidScan? scan = null;
        if (built < 0.9995 && local.Parts.Count > 0)
        {
            // From its lowest to its highest point, as it stands now.
            double low = double.MaxValue, high = double.MinValue;
            foreach (var p in local.Parts) { var whole = at.After(p.At); foreach (var q in p.Mesh.Box) { double z = whole.Of(q).Z; (low, high) = (Math.Min(low, z), Math.Max(high, z)); } }
            scan = new SolidScan(low + (high - low) * built * 1.02, Math.Max(1e-4, (high - low) * 0.022), Math.Min(1, (1 - built) * 12));
        }
        foreach (var p in local.Parts)
        {
            // What is seen through is pale already: it steps back less.
            var one = p with { At = at.After(p.At), Opacity = p.Opacity * seen, Lit = Math.Max(p.Lit, lit), Quiet = Math.Max(p.Quiet, p.Opacity < 0.6 ? quiet * 0.45 : quiet), Color = Painted(p) };
            if (p.Dress is not null || Sets.Count > 0)
            {
                var dress = Dressed(p.Dress, t);
                if (colour is { } c && Colour!.First is var first && (c.From != first || c.To != first)) dress = SolidThing.Painted(dress, first, c);
                one = one with { Dress = dress };
            }
            if (scan is { } line) one = one with { Dress = (one.Dress ?? new SolidDress()) with { Scan = line } };
            parts.Add(one);
        }
        if (scan is not null) return;
        foreach (var l in local.Lines)
            lines.Add(l with { Points = l.Points.Select(at.Of).ToList(), Opacity = l.Opacity * seen * (1 - quiet * 0.7) });
        foreach (var (l, much, goes) in Extras)
            if (much(t) is > 0.003 and var share) lines.Add(l with { Points = l.Points.Select((goes is null ? at : at.After(goes(t))).Of).ToList(), Opacity = l.Opacity * seen * share });
    }

    /// <summary>Enough points of it to know what room it takes at a moment.</summary>
    public IEnumerable<V3> Room(double t)
    {
        var at = At(t);
        double grown = Math.Max(1e-4, Grown.At(t));
        at = at with { A = at.A / grown, B = at.B / grown, C = at.C / grown };
        if (Reach is { } reach) { foreach (var p in reach(t)) yield return at.Of(p); yield break; }
        var local = Local(t);
        foreach (var p in local.Parts) { var whole = at.After(p.At); foreach (var q in Hulls.Of(p.Mesh)) yield return whole.Of(q); }
        foreach (var l in local.Lines) foreach (var q in l.Points) yield return at.Of(q);
    }
}

/// <summary>For each mesh the few points that stick out furthest: they stand for all of it when room is measured.</summary>
internal static class Hulls
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SolidMesh, V3[]> Known = new();
    public static readonly V3[] Ways = Enumerable.Range(0, 60).Select(k =>
    {
        double z = 1 - (k + 0.5) / 30, r = Math.Sqrt(1 - z * z), a = k * 2.399963229728653;
        return new V3(r * Math.Cos(a), r * Math.Sin(a), z);
    }).ToArray();

    public static V3[] Of(SolidMesh mesh) => Known.GetValue(mesh, m =>
    {
        if (m.Ball) return Ways;
        var all = m.Corners;
        return all.Length <= 40 ? all : Ways.Select(w => all.MaxBy(p => p.Dot(w))).Distinct().ToArray();
    });
}

/// <summary>The camera over time: what it looks at, from which side, how high, how far away and through which lens.</summary>
internal sealed class SolidEye
{
    public NumberTrack X { get; } = new(0);
    public NumberTrack Y { get; } = new(0);
    public NumberTrack Z { get; } = new(0);
    /// <summary>From which side, in degrees: 0 from the front, 90 from the right.</summary>
    public NumberTrack Around { get; } = new(28);
    /// <summary>How high over the thing, in degrees.</summary>
    public NumberTrack Above { get; } = new(20);
    public NumberTrack Far { get; } = new(10);
    public NumberTrack Lens { get; } = new(26);
    public NumberTrack Blur { get; } = new(0);
    private readonly List<(double At, double Speed)> _spins = new();
    /// <summary>From then on it goes round by itself, this many degrees a second.</summary>
    public void Spin(double at, double speed) => _spins.Add((at, speed));
    public bool Spins => _spins.Any(s => s.Speed != 0);

    /// <summary>From which side it looks at a moment, with all it has gone round by itself.</summary>
    public double Side(double t)
    {
        double a = Around.At(t);
        for (int k = 0; k < _spins.Count && t > _spins[k].At; k++) a += _spins[k].Speed * SolidThing.Turned(t - _spins[k].At, k + 1 < _spins.Count ? _spins[k + 1].At - _spins[k].At : null);
        return a;
    }
    /// <summary>What is sharp: the way to it from the camera is measured at each moment; without it, what is looked at.</summary>
    public List<(double At, Func<double, V3> Place)> Focus { get; } = new();

    public static V3 Way(double around, double above)
    {
        double a = around * Math.PI / 180, b = Math.Clamp(above, -89.5, 89.5) * Math.PI / 180;
        return new(Math.Sin(a) * Math.Cos(b), -Math.Cos(a) * Math.Cos(b), Math.Sin(b));
    }

    /// <summary>From which side and how high something is seen from there.</summary>
    public static (double Around, double Above, double Far) Of(V3 eye, V3 at)
    {
        var d = eye - at;
        double far = Math.Max(1e-6, d.Length);
        return (Math.Atan2(d.X, -d.Y) * 180 / Math.PI, Math.Asin(Math.Clamp(d.Z / far, -1, 1)) * 180 / Math.PI, far);
    }

    public SolidCameraNow At(double t) => At(t, true);

    public SolidCameraNow At(double t, bool focused)
    {
        V3 target = new(X.At(t), Y.At(t), Z.At(t));
        double far = Math.Max(0.01, Far.At(t));
        var eye = target + Way(Side(t), Above.At(t)) * far;
        double focus = far;
        for (int k = 0; focused && k < Focus.Count && Focus[k].At <= t; k++)
        {
            double wanted = (Focus[k].Place(t) - eye).Dot((target - eye).Unit), share = double.IsInfinity(Focus[k].At) ? 1 : Ease.Smooth.At(Math.Min(1, (t - Focus[k].At) / 0.9));
            focus += (wanted - focus) * share;
        }
        return new SolidCameraNow(eye, target, Math.Clamp(Lens.At(t), 2, 140), Math.Max(0.05, focus), Math.Max(0, Blur.At(t)));
    }

    /// <summary>How far away it has to be, looking at a place from a side, to have all these points in a part of the picture (0 to 1 across and down).</summary>
    public static double Far_(IReadOnlyList<V3> points, V3 target, double around, double above, double lens, double aspect, (double X0, double Y0, double X1, double Y1) room)
    {
        var cam = new SolidCameraNow(target + Way(around, above), target, lens, 1, 0);
        V3 across = cam.Across, rise = cam.Rise, forward = cam.Forward;
        var (zx, zy) = cam.Zoom(aspect);
        double left = (0.5 - room.X0) * 2, right = (room.X1 - 0.5) * 2, up = (0.5 - room.Y0) * 2, down = (room.Y1 - 0.5) * 2, far = 0.01;
        foreach (var p in points)
        {
            var d = p - target;
            double x = d.Dot(across), y = d.Dot(rise), z = d.Dot(forward);
            far = Math.Max(far, Math.Max(zx * (x < 0 ? -x / left : x / right), zy * (y < 0 ? -y / down : y / up)) - z);
        }
        return far;
    }

    /// <summary>Where it has to look and how far away it has to be, from a side, for these points to fill a part of the picture.</summary>
    public static (V3 Target, double Far) Fit(IReadOnlyList<V3> points, double around, double above, double lens, double aspect, (double X0, double Y0, double X1, double Y1) room)
    {
        var target = Solids.Ball(points).Middle;
        double far = 1;
        for (int go = 0; go < 12; go++)
        {
            // The points as they are seen from here, and the middle of that moved to the middle of their room.
            far = Math.Max(Far_(points, target, around, above, lens, aspect, (0, 0, 1, 1)), 0.01);
            var cam = new SolidCameraNow(target + Way(around, above) * far, target, lens, far, 0);
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (var p in points) { var (x, y, _) = cam.See(p, aspect); (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y)); }
            var (zx, zy) = cam.Zoom(aspect);
            target += cam.Across * ((x0 + x1 - 1) * far / zx) - cam.Rise * ((y0 + y1 - 1) * far / zy);
        }
        // Now in the middle of the whole picture; the room may lie to one side of that.
        double wide = room.X1 - room.X0, high = room.Y1 - room.Y0;
        far = Far_(points, target, around, above, lens, aspect, (0.5 - wide / 2, 0.5 - high / 2, 0.5 + wide / 2, 0.5 + high / 2));
        var last = new SolidCameraNow(target + Way(around, above) * far, target, lens, far, 0);
        var (kx, ky) = last.Zoom(aspect);
        return (target - last.Across * ((room.X0 + room.X1 - 1) * far / kx) + last.Rise * ((room.Y0 + room.Y1 - 1) * far / ky), far);
    }
}

/// <summary>Where words lead on a shape: "top", "front right", "corner top front", "rim top", "middle".</summary>
internal static class SolidSpots
{
    public static readonly IReadOnlyList<string> Words = new[] { "top", "bottom", "left", "right", "front", "back", "middle", "corner", "edge", "face", "side", "rim", "apex", "base" };

    /// <summary>The first word that leads nowhere, or null.</summary>
    public static string? Unknown(string? words) => words?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => !Words.Contains(w.ToLowerInvariant()) && w.ToLowerInvariant() is not ("centre" or "center" or "of" or "the"));

    /// <summary>The place on a mesh (round its own middle).</summary>
    public static V3 On(SolidMesh mesh, string words)
    {
        var w = words.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        bool Has(params string[] any) => w.Any(any.Contains);
        V3 way = V3.Zero;
        if (Has("right")) way += V3.Right;
        if (Has("left")) way -= V3.Right;
        if (Has("front")) way -= V3.Away;
        if (Has("back")) way += V3.Away;
        if (Has("top", "apex")) way += V3.Up;
        if (Has("bottom", "base")) way -= V3.Up;
        double tall = Math.Max(1e-9, mesh.High.Z - mesh.Low.Z);
        if (Has("apex")) return Enumerable.Range(0, mesh.PointCount).Select(mesh.Place).MaxBy(p => p.Z);
        if (Has("middle", "centre", "center")) return way == V3.Zero ? V3.Zero : new(way.X * (mesh.High.X - mesh.Low.X) / 4, way.Y * (mesh.High.Y - mesh.Low.Y) / 4, way.Z * tall / 4);
        if (way == V3.Zero) way = new V3(1, -1, 0);
        if (Has("rim") && mesh.Edges.Where(e => !e.Guide && e.Points.Count > 12).ToList() is { Count: > 0 } rings)
        {
            var ring = way.Z < 0 ? rings.MinBy(r => r.Points[0].Z)! : rings.MaxBy(r => r.Points[0].Z)!;
            V3 flat = new(way.X, way.Y, 0);
            if (flat == V3.Zero) flat = new(1, -1, 0);
            return ring.Points.MaxBy(p => p.Dot(flat.Unit));
        }
        var corners = mesh.Edges.Where(e => !e.Guide && e.Points.Count <= 12).SelectMany(e => e.Points).Distinct().ToList();
        // When several are as good, the ones nearer to the viewer's right win.
        V3 lean = way.Unit + new V3(0.03, -0.05, 0.02);
        if (Has("corner") && corners.Count > 0) return corners.MaxBy(p => p.Dot(lean));
        if (Has("edge") && mesh.Edges.Where(e => !e.Guide && e.Points.Count == 2).ToList() is { Count: > 0 } edges) return edges.Select(e => (e.Points[0] + e.Points[1]) / 2).MaxBy(p => p.Dot(lean));
        // The place its surface is met at when one comes from that side.
        V3 outside = way.Unit * ((mesh.High - mesh.Low).Length * 2);
        if (Has("side", "face") && way.Z == 0 && !mesh.Ball) outside = outside with { Z = 0 };
        return mesh.Hit(outside, -way.Unit) is { } far ? outside - way.Unit * far : way.Unit * ((mesh.High - mesh.Low).Length / 4);
    }
}

/// <summary>From a list of switches, the times in between.</summary>
internal static class SolidTimes
{
    public static IReadOnlyList<(double From, double To)> Of(bool first, IReadOnlyList<(double At, bool On)> switches)
    {
        var made = new List<(double, double)>();
        double? from = first ? 0 : null;
        foreach (var (at, on) in switches.OrderBy(s => s.At))
        {
            if (on && from is null) from = at;
            else if (!on && from is { } began) { if (at > began) made.Add((began, at)); from = null; }
        }
        if (from is { } last) made.Add((last, double.PositiveInfinity));
        return made;
    }

    /// <summary>How much is seen of what comes and goes at these times (0 to 1).</summary>
    public static double Seen(IReadOnlyList<(double From, double To)> times, double t)
    {
        double most = 0;
        foreach (var (from, to) in times) most = Math.Max(most, Math.Min(from <= 0.01 ? 1 : Math.Clamp((t - from) / 0.35, 0, 1), double.IsInfinity(to) ? 1 : Math.Clamp((to + 0.25 - t) / 0.25, 0, 1)));
        return most;
    }

    /// <summary>When both are.</summary>
    public static IReadOnlyList<(double From, double To)> Both(IReadOnlyList<(double From, double To)> a, IReadOnlyList<(double From, double To)> b) =>
        a.SelectMany(x => b.Select(y => (From: Math.Max(x.From, y.From), To: Math.Min(x.To, y.To)))).Where(x => x.To > x.From + 0.01).OrderBy(x => x.From).ToList();
}
