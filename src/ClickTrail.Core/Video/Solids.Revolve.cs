using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A curve that is turned round an axis into a solid.</summary>
public sealed class SolidRevolve
{
    /// <summary>How far the curve is from the x axis: "sqrt(x)".</summary>
    public string? F { get; set; }
    /// <summary>Where the curve begins, on the x axis.</summary>
    public double From { get; set; }
    /// <summary>Where the curve ends, on the x axis.</summary>
    public double To { get; set; } = 1;
    /// <summary>The axis it is turned round: "x" (the usual) or "y".</summary>
    public string? About { get; set; }
    /// <summary>The colour of the solid.</summary>
    public string? Color { get; set; }
    /// <summary>What is written at the curve; without it, the function.</summary>
    public string? Label { get; set; }
}

/// <summary>The volume of what a curve makes when it is turned round an axis, and the same from a few discs.</summary>
internal static class SolidVolumes
{
    /// <summary>Round the x axis: π times the area under the square of the curve. Round the y axis: 2π times the area under x times the curve.</summary>
    public static double Of(Formula f, double a, double b, bool aboutY)
    {
        const int parts = 2000;
        double h = (b - a) / parts, sum = 0;
        double At(double x) { double y = f.At(x); y = double.IsFinite(y) ? y : 0; return aboutY ? 2 * x * y : y * y; }
        for (int k = 0; k <= parts; k++) sum += At(a + h * k) * (k == 0 || k == parts ? 1 : k % 2 == 1 ? 4 : 2);
        return Math.PI * sum * h / 3;
    }

    /// <summary>So many round discs, each as wide as the curve is in the middle of it.</summary>
    public static double Discs(Formula f, double a, double b, int discs)
    {
        double h = (b - a) / discs;
        return Enumerable.Range(0, discs).Sum(k => { double r = f.At(a + h * (k + 0.5)); return Math.PI * r * r * h; });
    }

    /// <summary>"8π ≈ 25.13", or only the number.</summary>
    public static string Written(double v)
    {
        double share = v / Math.PI;
        for (int k = 1; k <= 24; k++)
            if (Math.Abs(share * k - Math.Round(share * k)) < 1e-6 * Math.Max(1, share * k) && Math.Round(share * k) is > 0 and < 2000 and var over)
                return (k == 1 ? over == 1 ? @"\pi" : Solids.Number(over) + @"\pi" : $@"\frac{{{(over == 1 ? "" : Solids.Number(over))}\pi}}{{{k}}}") + @" \approx " + Solids.Number(v, 2);
        return @"\approx " + Solids.Number(v, 2);
    }

    /// <summary>A formula as it is typed, for the writer of formulae: "sqrt(x)" becomes a root.</summary>
    public static string Tex(string f)
    {
        string s = f.Trim();
        for (int at; (at = s.IndexOf("sqrt(", StringComparison.Ordinal)) >= 0;)
        {
            int open = at + 5, deep = 1, end = open;
            while (end < s.Length && deep > 0) { deep += s[end] == '(' ? 1 : s[end] == ')' ? -1 : 0; end++; }
            if (deep > 0) break;
            s = s[..at] + @"\sqrt{" + s[open..(end - 1)] + "}" + s[end..];
        }
        s = Regex.Replace(s, @"\^\(([^()]*)\)", "^{$1}");
        s = Regex.Replace(s, @"\^(-?\d+)", "^{$1}");
        s = Regex.Replace(s, @"(?<![\\a-z])(sin|cos|tan|ln|log|exp|pi)(?![a-z])", @"\$1 ");
        return Regex.Replace(s, @"(?<=\d)\s*\*\s*(?=[a-z\\(])", "").Replace("*", @" \cdot ", StringComparison.Ordinal);
    }
}

/// <summary>A curve, the area under it, and the solid it makes as it is turned: whole or from discs, with its volume worked out.</summary>
internal sealed class SolidRevolveView : SolidView
{
    private Formula _f = null!;
    private SolidRevolve _r = null!;
    private bool _aboutY;
    private double _kx, _kr, _middle;
    private readonly List<SolidTag> _inside = new();
    private readonly NumberTrack _sweep = new(0), _whole = new(1);
    private readonly List<(double At, int Count, double Each)> _discs = new();
    private SolidThing _solid = null!, _region = null!;
    private Figure? _said;

    /// <summary>From x and the height over the axis to a place: x to the right, y up.</summary>
    private V3 Map(double x, double y) => new((x - _middle) * _kx, 0, y * _kr);
    private double At(double x) => _f.At(x) is var y && double.IsFinite(y) ? y : 0;

    public override void Build(SolidStage stage)
    {
        _r = stage.Solid.Revolve!;
        if (!Formula.TryParse(_r.F, out var f, out _) || !(_r.To > _r.From)) { _solid = null!; return; }
        (_f, _aboutY) = (f!, _r.About?.Trim().ToLowerInvariant() == "y");
        double a = _r.From, b = _r.To, most = Enumerable.Range(0, 201).Max(k => Math.Abs(At(a + (b - a) * k / 200)));
        if (most <= 0) most = 1;
        double left = _aboutY ? -b : Math.Min(0, a), right = Math.Max(b, 0), wide = right - left;
        _middle = _aboutY ? 0 : (left + right) / 2;
        (_kx, _kr) = (4 / wide, 4 / wide);
        // As it is when that looks well; else what stands up gets a scale of its own.
        double tall = _aboutY ? most : 2 * most;
        if (tall * _kr is < 1.4 or > 3.6) _kr = 2.8 / tall;
        if (_aboutY) _kx = 4 / wide;
        if (stage.Solid.Ground is null) stage.Floor = SolidFloor.None;
        stage.View = (26, 15);
        stage.Top += 16;
        string colour = _r.Color ?? "c1";
        bool turns = stage.Solid.Steps.Any(s => s.Sweep is not null);
        _sweep.First = turns ? 0 : 360;

        Axes(stage, left, right, most);
        var line = Enumerable.Range(0, 161).Select(k => { double x = a + (b - a) * k / 160; return Map(x, At(x)); }).ToList();
        var curve = new SolidThing { Name = "curve", Said = "curve", Grows = false, Local = _ => new(Array.Empty<SolidPart>(), new[] { new SolidLine(line, "accent", 6) { Hidden = true } }), Spot = (_, _) => line[100] };
        stage.Things.Add(curve);
        string words = _r.Label ?? "y = " + SolidFunction.Tidy(_r.F!);
        if (words.Length > 0) stage.Tags.Add(new SolidTag { Name = "curve", Text = words, Thing = curve, Side = "near", Inside = true, Ink = stage.LabelInk, Size = 32, Place = _ => line[118], Middle = _ => line[118] - new V3(line[114].Z - line[122].Z, 0, line[122].X - line[114].X).Unit });
        // The area under it.
        var under = new List<((double X, double Y) A, (double X, double Y) B)>();
        for (int k = 0; k < 160; k++) under.Add(((line[k].X, line[k].Z), (line[k + 1].X, line[k + 1].Z)));
        under.Add(((line[^1].X, line[^1].Z), (line[^1].X, 0)));
        under.Add(((line[^1].X, 0), (line[0].X, 0)));
        under.Add(((line[0].X, 0), (line[0].X, line[0].Z)));
        string name = FormattableString.Invariant($"{_r.F}|{a:R}|{b:R}|{_aboutY}|{_kx:R}|{_kr:R}");
        var flat = SolidShapes.Kept("area " + name, key =>
        {
            var m = new MeshMaker();
            foreach (var (p, q, r) in Filling.Of(under)) m.Triangle(m.Point(new(p.X, 0, p.Y), -V3.Away), m.Point(new(q.X, 0, q.Y), -V3.Away), m.Point(new(r.X, 0, r.Y), -V3.Away));
            m.Edge(new[] { new V3(line[^1].X, 0, line[^1].Z), new V3(line[^1].X, 0, 0), new V3(line[0].X, 0, 0), new V3(line[0].X, 0, line[0].Z) });
            return m.Done(key, sheet: true);
        });
        _region = new SolidThing { Name = "area", Said = "area", Grows = false, Colour = new WordTrack(colour), Local = _ => new(new[] { new SolidPart(flat, Placing.Same) { Color = ("own", "own", 1), Opacity = 0.4, Casts = false } }, Array.Empty<SolidLine>()) };
        stage.Things.Add(_region);
        // The solid, turned so far; and the discs instead of it.
        var pieces = new List<IReadOnlyList<Rim>>();
        const int fine = 96;
        if (_aboutY)
        {
            var back = Enumerable.Range(0, fine + 1).Select(k => { double x = b - (b - a) * k / fine; return new Rim(x * _kx, At(x) * _kr); }).ToList();
            pieces.Add(new Rim[] { new(a * _kx, 0), new(b * _kx, 0) });
            if (At(b) > 1e-9) pieces.Add(new Rim[] { new(b * _kx, 0), new(b * _kx, At(b) * _kr) });
            pieces.Add(back);
            if (a > 1e-9 && At(a) > 1e-9) pieces.Add(new Rim[] { new(a * _kx, At(a) * _kr), new(a * _kx, 0) });
        }
        else
        {
            var along = Enumerable.Range(0, fine + 1).Select(k => { double x = a + (b - a) * k / fine; return new Rim(Math.Abs(At(x)) * _kr, (x - _middle) * _kx); }).ToList();
            if (along[0].R > 1e-9) pieces.Add(new[] { new Rim(0, along[0].Z), along[0] });
            pieces.Add(along);
            if (along[^1].R > 1e-9) pieces.Add(new[] { along[^1], new Rim(0, along[^1].Z) });
        }
        // Round x: what was up in the turned line lies along x. The turn begins where the curve is, and goes towards the viewer.
        var place = _aboutY ? Placing.Same : new Placing(V3.Up, -V3.Away, V3.Right, V3.Zero);
        SolidMesh Turned(double sweep) => SolidShapes.Kept(FormattableString.Invariant($"turned {name} {sweep:0.#}"), key => { var m = new MeshMaker(); m.Lathe(pieces, 112, sweep); return m.Done(key, bent: true, sheet: sweep < 360); });
        var made = new Dictionary<int, SolidMesh>();
        SolidMesh Disc(int k, int count)
        {
            double h = (b - a) / count, x = a + h * (k + 0.5);
            return SolidShapes.Cylinder(Math.Abs(At(x)) * _kr, h * _kx);
        }
        _solid = new SolidThing
        {
            Name = "solid", Said = "solid of revolution", Grows = false, Alive = turns || stage.Solid.Steps.Any(s => s.Discs is not null), Colour = new WordTrack(colour),
            Reach = _ => _aboutY ? new V3[] { new(-b * _kx, 0, 0), new(b * _kx, 0, 0), new(0, -b * _kx, 0), new(0, b * _kx, 0), new(0, 0, most * _kr), new(b * _kx, 0, most * _kr) } : new[] { a, b }.SelectMany(x => new[] { V3.Up, -V3.Up, V3.Away, -V3.Away }.Select(d => Map(x, 0) + d * (most * _kr))),
            Local = t =>
            {
                double sweep = Math.Round(_sweep.At(t) / 3) * 3;
                if (_sweep.At(t) >= 359.9) sweep = 360;
                double whole = _whole.At(t);
                var parts = new List<SolidPart>();
                if (sweep > 0 && whole > 0.01) parts.Add(new SolidPart(Turned(sweep), place) { Color = ("own", "own", 1), Opacity = 0.62 * whole + (whole >= 1 ? 0.10 : 0), Lines = 1 });
                if (_discs.Count > 0 && _discs.LastOrDefault(d => d.At <= t) is { Count: > 0 } now)
                    for (int k = 0; k < now.Count; k++)
                    {
                        double age = Math.Clamp((t - now.At - k * now.Each) / 0.35, 0, 1);
                        if (age <= 0) continue;
                        double grown = Ease.Out.At(age);
                        parts.Add(new SolidPart(Disc(k, now.Count), new Placing(V3.Up * grown, -V3.Away * grown, V3.Right, Map(a + (b - a) * (k + 0.5) / now.Count, 0))) { Color = ("own", "own", 1), Opacity = 0.9, Lines = 1 });
                    }
                return new(parts, Array.Empty<SolidLine>());
            },
        };
        stage.Things.Add(_solid);
        if (stage.Solid.Steps.Any(s => s.Volume || s.Discs is > 0)) stage.Foot += stage.Tall ? 116 : 92;
    }

    private void Axes(SolidStage stage, double left, double right, double most)
    {
        var parts = new List<SolidPart>();
        var lines = new List<SolidLine>();
        double low = _aboutY ? 0 : -most, stepX = Plots.Nice((right - left) / 5), stepY = Plots.Nice(most / (_aboutY ? 4 : 2.4));
        void Axis(V3 a, V3 b, string name, double off)
        {
            V3 way = (b - a).Unit;
            lines.Add(new SolidLine(new[] { a, b }, stage.LabelInk, 2.8) { Hidden = true });
            parts.Add(SolidShapesView.Tip(b + way * 0.12, way, 0.16) with { Color = (stage.LabelInk, stage.LabelInk, 1), Lines = 0, Plain = true, Casts = false });
            stage.Tags.Add(Number(b + way * off, name, true));
        }
        SolidTag Number(V3 at, string text, bool name = false) => new() { Name = "axes", Text = text, Upon = true, Inside = true, Size = name ? 30 : 23, Font = name ? "semibold" : "regular", Ink = name ? stage.LabelInk : stage.QuietInk, Place = _ => at, Middle = _ => at };
        Axis(Map(left, 0) - V3.Right * 0.25, Map(right, 0) + V3.Right * 0.45, "x", 0.32);
        Axis(Map(0, low) - V3.Up * 0.2, Map(0, most) + V3.Up * 0.35, "y", 0.3);
        foreach (double x in Plots.Ticks(left, right, stepX)) if (x != 0) { var at = Map(x, 0); lines.Add(new SolidLine(new[] { at - V3.Up * 0.05, at + V3.Up * 0.05 }, stage.LabelInk, 2.2) { Hidden = true }); Covered(Number(at - V3.Up * 0.17, Solids.Number(x)), _aboutY ? Math.Abs(x) < _r.To * 0.999 : x > _r.From + 1e-9 && (x < _r.To - 1e-9 || x < _r.To + 1e-9 && Math.Abs(_f.At(_r.To)) > most * 0.05)); }
        foreach (double y in Plots.Ticks(low, most, stepY)) if (y != 0) { var at = Map(0, y); lines.Add(new SolidLine(new[] { at - V3.Right * 0.05, at + V3.Right * 0.05 }, stage.LabelInk, 2.2) { Hidden = true }); Covered(Number(at - V3.Right * 0.18, Solids.Number(y)), _aboutY ? y > 0 && !(y >= _f.At(_r.From) * 0.98) : _r.From < -1e-9 && Math.Abs(y) < most * 0.98); }
        // Numbers that will lie inside the solid go when it is there: through it they are hardly read.
        void Covered(SolidTag number, bool inside) { stage.Tags.Add(number); if (inside) _inside.Add(number); }
        var local = new SolidLocal(parts, lines);
        stage.Things.Add(new SolidThing { Name = "axes", Said = "axes", Quiets = false, Grows = false, Local = _ => local });
    }

    public override double Takes(SolidStage stage, SolidStep step) => step.Sweep is not null ? step.Seconds ?? 2.6 : step.Discs is not null ? step.Seconds ?? 1.8 : step.Volume ? 1 : 0;

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        if (_f is null) return;
        if (step.Sweep is { } far)
        {
            foreach (var n in _inside) n.Switches.Add((far > 60 ? t : t + (step.Seconds ?? 2.6) * 0.85, far <= 60));
            _sweep.Set(t, Math.Clamp(far, 0, 360), step.Seconds ?? 2.6, ease);
        }
        else if (step.Discs is > 0) foreach (var n in _inside) n.Switches.Add((t, false));
        double a = _r.From, b = _r.To;
        string from = Solids.Number(a), to = Solids.Number(b);
        if (step.Discs is { } count)
        {
            count = Math.Clamp(count, 0, 60);
            if (count > 0 && _sweep.Last < 360) _sweep.Set(t, 360, 0, Ease.Line);
            _whole.Set(t, count > 0 ? 0 : 1, 0.4, Ease.Smooth);
            _discs.Add((t, count, count == 0 ? 0 : (step.Seconds ?? 1.8) * 0.8 / count));
            if (count > 0) Say(stage, t + 0.4, $@"{count}\ \text{{discs}}:\quad V \approx {Solids.Number(SolidVolumes.Discs(_f, a, b, count), 2)}");
        }
        if (!step.Volume) return;
        string f = SolidVolumes.Tex(_r.F!);
        double v = SolidVolumes.Of(_f, a, b, _aboutY);
        Say(stage, t, _aboutY ? $@"V = 2\pi \int_{{{from}}}^{{{to}}} x \cdot \left({f}\right) \, dx = {SolidVolumes.Written(v)}".Replace(@"= \approx", @"\approx", StringComparison.Ordinal)
            : $@"V = \pi \int_{{{from}}}^{{{to}}} \left({f}\right)^2 \, dx = {SolidVolumes.Written(v)}".Replace(@"= \approx", @"\approx", StringComparison.Ordinal));
    }

    private readonly List<(double At, string Tex)> _lines = new();
    private void Say(SolidStage stage, double t, string tex) => _lines.Add((t, tex));

    public override void Finish(SolidStage stage)
    {
        // Under the picture: what it all comes to.
        for (int k = 0; k < _lines.Count; k++)
        {
            double y = stage.Sheet.Height - stage.NoteRoom - 50;
            _said = stage.Sheet.Formula(stage.Sheet.Width / 2, y, stage.Sheet.Width - 60, 84, _lines[k].Tex, stage.Tall ? 32 : 36, stage.LabelInk);
            (_said.Name, _said.Layer) = ("volume", 6);
            _said.Show(_lines[k].At, "fade", 0.4);
            if (k + 1 < _lines.Count) _said.Hide(_lines[k + 1].At - 0.22, 0.2);
        }
    }
}
