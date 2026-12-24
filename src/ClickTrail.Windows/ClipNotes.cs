using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Looks at the filmed clips of a video before it is rendered, and says what is doubtful in what was worked out from them and
/// what to write then. What it finds out is kept, so the rendering that follows does not do it again.
/// </summary>
internal static class ClipNotes
{
#pragma warning disable CA2255 // Everything that uses this library needs it, also tests and tools without a start of their own.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start() => FilmedClips.Look ??= Find;

    internal static (IReadOnlyList<ContentNote> Found, string Done) Find(CompositionTimeline t, CancellationToken ct)
    {
        var (found, done) = (new List<ContentNote>(), new List<string>());
        var said = new HashSet<string>(StringComparer.Ordinal);
        var c = t.Composition;
        using var renderer = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        int told = 0;
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (var (at, p) in Moments(t, i))
            {
                ct.ThrowIfCancellationRequested();
                // Drawing a picture of the scene works out all it needs, at the size it is shown.
                int frame = Math.Clamp((int)Math.Round((t.Starts[i] + at) * c.Canvas.Fps), 0, Math.Max(0, t.FrameCount - 1));
                renderer.RenderAsync(frame).GetAwaiter().GetResult();
                foreach (var work in renderer.Clips.Repairs.Made().Skip(told))
                {
                    told++;
                    var teller = new Teller(t, i, at, p, work);
                    foreach (var note in teller.Notes()) if (said.Add(note.Text)) found.Add(note);
                    if (teller.Done() is { Length: > 0 } one && said.Add(one)) done.Add(one);
                }
                if (p?.Element.Track is not { OnSurface: true }) continue;
                foreach (var note in OnSurface(renderer, t, i, p, done)) if (said.Add(note.Text)) found.Add(note);
            }
        foreach (var note in Faces(renderer, t, done, ct)) if (said.Add(note.Text)) found.Add(note);
        return (found, string.Join("; ", done));
    }

    /// <summary>What is to be said about the films of faces that move drawn characters: where the face is not seen, and whether it is found at all.</summary>
    private static IEnumerable<ContentNote> Faces(CompositionRenderer renderer, CompositionTimeline t, List<string> done, CancellationToken ct)
    {
        foreach (var (scene, who, film) in FaceFilms.In(t.Composition))
        {
            ct.ThrowIfCancellationRequested();
            if (film.Clip is not { Length: > 0 } clip || renderer.Clips.Facts(clip) is not { } facts) continue;
            double begins = scene is { } i ? t.Starts[i] : 0, length = scene is { } k ? t.Lengths[k] : t.Duration;
            string S(double v, string form = "0.#") => v.ToString(form, CultureInfo.InvariantCulture);
            string file = $"\"{Path.GetFileName(clip)}\"", name = scene is null ? "The presenter's face" : $"The face of {who}", whom = scene is null ? "the presenter" : who;
            ContentNote Note(string text, double? at = null) => new(scene, "clip", (scene is { } s ? $"Scene {t.Composition.Scenes[s].Number ?? s + 1}: {char.ToLowerInvariant(text[0])}{text[1..]}" : text), at is { } a ? begins + a : begins);
            if (film.From >= facts.Seconds - 0.05)
            {
                yield return Note($"{name}: {file} is {S(facts.Seconds)} s long, so nothing of it is left at \"from\": {S(film.From)}. Give an earlier second.");
                continue;
            }
            if (renderer.FaceWayOf(film, length) is not { } way) continue;
            if (way.Trouble is { } trouble)
            {
                yield return Note($"{name} does not follow {file}: {trouble}. " + (film.Box is null
                    ? "Say where the face is with \"box\": [x, y, width, height] in shares of the picture, from the hairline to the chin and from ear to ear, and \"at\", a second in which it looks into the camera; or film it nearer and in better light."
                    : "Give \"box\" from the hairline to the chin and from ear to ear, and \"at\" for a second in which the face looks into the camera with open eyes."));
                continue;
            }
            // The part of the film that is used.
            double ends = Math.Min(facts.Seconds, film.From + length - film.Start);
            int a0 = (int)Math.Round(film.From * facts.Rate), b0 = (int)Math.Round(ends * facts.Rate);
            double gone = 0;
            var lost = way.Unseen(a0, b0).Where(u => (u.To - u.From + 1) / facts.Rate >= 0.3).ToList();
            foreach (var (from, to) in lost) gone += (to - from + 1) / facts.Rate;
            if (lost.Count > 0)
            {
                string where = string.Join(", ", lost.Take(4).Select(u => $"{S(u.From / facts.Rate)} to {S((u.To + 1) / facts.Rate)} s")) + (lost.Count > 4 ? $" and {lost.Count - 4} more times" : "");
                yield return Note($"{name}: in {file} the face is not seen from {where}. There {whom} moves as without it. Film that part again, or let that be.", film.Start + lost[0].From / facts.Rate - film.From);
            }
            if (way.Apart < 26)
                yield return Note($"{name}: the face is small in {file} ({S(way.Apart * 2.4, "0")} pixels wide), so its eyes and mouth cannot be made out well. Film it nearer.");
            if (ends - film.From < length - film.Start - 0.5)
                yield return Note($"{name}: {file} ends {S(film.Start + ends - film.From)} s into {(scene is null ? "the video" : "the scene")}; from there on {whom} moves as without it. Give a longer film, or an earlier \"from\".", film.Start + ends - film.From);
            done.Add($"{(scene is null ? "the presenter's face" : $"the face of {who}")} follows {file} for {S(Math.Max(0, ends - film.From - gone))} s{(film.Follows("eyes") && !way.Blinks ? " (the eyes are never seen to shut in it)" : "")}");
        }
    }

    /// <summary>The moments of a scene (seconds into it) at which its clips are seen.</summary>
    private static IEnumerable<(double At, PlannedElement? P)> Moments(CompositionTimeline t, int scene)
    {
        var (c, s, length) = (t.Composition, t.Composition.Scenes[scene], t.Lengths[scene]);
        foreach (var p in t.Elements(scene)?.Items ?? Array.Empty<PlannedElement>())
            if (p.Element.Repair is { Any: true } || p.Element.TextFill?.Repair is { Any: true } || p.Element.Track is { OnSurface: true })
            {
                double end = Math.Min(p.End, length);
                yield return ((Math.Min(p.Start + p.EnterSeconds, end) + end) / 2, p);
            }
        if ((s.TitleFill ?? (s.Kind == SceneKind.Card ? c.Canvas.TitleFill : null))?.Repair is { Any: true } || c.Signer?.Repair is { Any: true }) yield return (length / 2, null);
    }

    /// <summary>What is to be said about an element that lies on a surface in a clip: where that is lost, what it is held by, and whether it can be read.</summary>
    private static IEnumerable<ContentNote> OnSurface(CompositionRenderer renderer, CompositionTimeline t, int scene, PlannedElement p, List<string> done)
    {
        var (e, track, length) = (p.Element, p.Element.Track!, t.Lengths[scene]);
        if (t.Elements(scene)?.Find(track.On) is not { Element.Clip: { Length: > 0 } clip } film || renderer.Clips.Facts(clip) is not { } facts || renderer.WayOfSurface(length, film, track) is not { } way) yield break;
        string S(double v, string form = "0.#") => v.ToString(form, CultureInfo.InvariantCulture);
        ContentNote Note(string text, double at) => new(scene, "clip", $"Scene {t.Composition.Scenes[scene].Number ?? scene + 1}: {text}", t.Starts[scene] + at);
        string name = CompositionRenderer.NameOf(e), file = $"\"{Path.GetFileName(clip)}\"";
        if (e.Id is not null) name = $"\"{name}\"";
        else if (!name.StartsWith('"')) name = $"the {name}";

        // Frame by frame: which picture of the clip is shown, and what is known of the surface in it.
        var play = film.Element.Play ?? new ClipPlay();
        double from = Math.Max(p.Start, film.Start), to = Math.Min(Math.Min(p.End, film.End), length), step = 1.0 / t.Composition.Canvas.Fps;
        var shown = new List<(double At, int Number, SurfaceWay.State State)>();
        for (double at = from; at < to - 1e-6; at += step) { int n = play.At(at - film.Start, facts.Seconds, facts.Rate).Picture; shown.Add((at, n, way.At(n))); }
        if (shown.Count == 0) yield break;
        double Share(SurfaceWay.State s) => shown.Count(x => x.State == s) / (double)shown.Count;

        if (way.Held <= 0)
            yield return Note($"the surface that {name} lies on is too plain to be followed, so it goes along with the movement of the whole of {file}. That is right only when it is as far away as most of the picture. Look at it, or mark a surface that has something on it: an edge, a pattern, writing.", (from + to) / 2);
        else if (way.Held > 1.2)
            yield return Note($"the surface that {name} lies on is too plain to be followed by itself, so what is round it in {file} is followed as well. That is right when that lies in the same plane, as a wall round a bare place does. Look at it.", (from + to) / 2);
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i].State != SurfaceWay.State.Lost) continue;
            int j = i;
            while (j + 1 < shown.Count && shown[j + 1].State == SurfaceWay.State.Lost) j++;
            // A moment is not worth a word: it fades and comes back.
            if ((j - i + 1) * step >= 0.12 || j - i + 1 == shown.Count)
            {
                var c = way.Corners(shown[Math.Max(0, i - 1)].Number);
                string where = $"[{S(Math.Clamp(c.Average(q => q.X) + 0.5, 0, 1), "0.00")}, {S(Math.Clamp(c.Average(q => q.Y) * facts.Width / facts.Height + 0.5, 0, 1), "0.00")}]";
                bool on = j + 1 < shown.Count;
                double lost = shown[i].Number / facts.Rate, again = shown[j].Number / facts.Rate;
                yield return Note($"the surface that {name} lies on is lost {(on ? $"from {S(lost, "0.0#")} to {S(again, "0.0#")} s" : $"from {S(lost, "0.0#")} s to the end")} of {file}, where it was last seen at {where} of the picture: {name} is hidden there. " +
                    (on ? "That is right when something passes in front of it. " : "") + $"If the surface can be seen there, mark a larger part of it, or end this element there (\"until\") and add a second one with a \"track\" of its own, marked at \"at\": {S(Math.Min(facts.Seconds, again), "0.0")}.", shown[i].At);
            }
            i = j;
        }
        double outside = Share(SurfaceWay.State.Outside);
        if (outside > 0.5)
        {
            int last = shown.FindLastIndex(x => x.State is SurfaceWay.State.Found or SurfaceWay.State.Carried);
            yield return Note($"the surface that {name} lies on is outside the picture of {file} for most of the time ({S(outside * 100, "0")}%): {name} is seen for {S((1 - outside) * shown.Count * step)} s only{(last >= 0 && last < shown.Count - 1 ? $", up to {S(shown[last].At)} s of the scene" : "")}. Let what is said about it come while it is seen.", from);
        }
        if (renderer.LettersSeen.TryGetValue(p, out double letters) && letters * 1080 / Math.Min(t.Composition.Size.Width, t.Composition.Size.Height) is var high && high < 20)
            yield return Note($"the letters of {name} are only {S(high, "0")} pixels high at full HD on their surface: they are as large as fits, so give it fewer words, or mark a larger surface.", (from + to) / 2);
        double known = Share(SurfaceWay.State.Found) + Share(SurfaceWay.State.Carried);
        done.Add($"{name} lies on a surface in {file}, {(known > 0.9999 ? "followed all the time it shows" : $"seen and followed for {S(known * shown.Count * step)} of {S(shown.Count * step)} s")}");
    }

    /// <summary>Says what is to be said about one clip.</summary>
    private sealed class Teller(CompositionTimeline t, int scene, double at, PlannedElement? p, ClipRepairer.Work work)
    {
        private readonly string _name = $"\"{Path.GetFileName(work.Shot.Path)}\"";
        private readonly double _rate = work.Facts.Rate;
        private ClipRepair Repair => work.Repair;

        private static string S(double v, string form = "0.#") => v.ToString(form, CultureInfo.InvariantCulture);
        private static string Percent(double share) => S(share * 100, share < 0.095 ? "0.#" : "0") + "%";
        private double Seconds(int number) => number / _rate;

        /// <summary>A note, at the moment of the video that shows a second of the clip.</summary>
        private ContentNote Note(string text, double? second = null)
        {
            double local = at;
            if (second is { } s && p is not null && p.Element.Clip is not null)
            {
                var play = p.Element.Play ?? new ClipPlay();
                double own = p.Start + (s - play.From) / Math.Max(0.01, play.Speed);
                if (play.Play is not "reverse" && own >= p.Start && own <= Math.Min(p.End, t.Lengths[scene])) local = own;
            }
            return new ContentNote(scene, "clip", $"Scene {t.Composition.Scenes[scene].Number ?? scene + 1}: {text}", t.Starts[scene] + local);
        }

        /// <summary>Stretches of the shown pictures for which something holds, longer than <paramref name="least"/> seconds: the longest first.</summary>
        private List<(int From, int To)> Stretches(int first, int last, Func<int, bool> holds, double least)
        {
            var all = new List<(int From, int To)>();
            for (int n = first; n <= last; n++)
            {
                if (!holds(n)) continue;
                int to = n;
                while (to < last && holds(to + 1)) to++;
                if (to - n + 1 >= least * _rate) all.Add((n, to));
                n = to;
            }
            return all.OrderByDescending(s => s.To - s.From).ToList();
        }

        private string Span((int From, int To) s) => $"from {S(Seconds(s.From))} to {S(Seconds(s.To + 1))} s";

        public IEnumerable<ContentNote> Notes()
        {
            foreach (var n in Moves()) yield return n;
            foreach (var n in Lens()) yield return n;
            if (Repair.Clean is { Value: > 0 } && work.GrainSeen is { } grain && grain.Middle < 1.3)
                yield return Note($"{_name} has hardly any grain ({S(grain.Middle)} of 255 shades): leave out \"clean\", it only takes time.");
            if (Repair.Even is { Value: > 0 } && work.Flicker is var jumps && jumps < 0.004)
                yield return Note($"the light of {_name} hardly jumps ({Percent(jumps)}): leave out \"even\".");
            foreach (var n in Removed()) yield return n;
            foreach (var n in Sky()) yield return n;
        }

        private IEnumerable<ContentNote> Moves()
        {
            if (!Repair.Steadies || work.Steady is not { } steady) yield break;
            bool stand = Repair.Steady is { Stand: true };
            var lost = Stretches(work.First, work.Last, n => work.Moves.Sure[n - work.Moves.First] <= 0 && !work.Moves.Cut[n - work.Moves.First], 0.3);
            if (lost.Count > 0)
                yield return Note($"how the camera moves {Span(lost[0])} of {_name} could not be made out (too dark, too blurred, or the same all over): there the shake stays.", Seconds(lost[0].From));
            var part = Stretches(work.First, work.Last, n => steady.Kept[Math.Clamp(n - steady.First, 0, steady.Kept.Length - 1)] < 0.7, 0.1);
            if (part.Count > 0)
            {
                string crop = steady.Wish < 0.4 ? $"\"crop\": {S(Math.Ceiling(steady.Wish * 20 + 0.2) / 20, "0.00")} allows it" : "that is too much";
                yield return Note(stand
                    ? $"the camera of {_name} moves too far to be held still {Span(part[0])}: that would cut off {Percent(steady.Wish)} of the picture ({crop}). Write \"steady\": true in place of \"stand\" to keep its calm movement."
                    : $"{_name} is steadied only in part {Span(part[0])}: all of it would cut off {Percent(steady.Wish)} of the picture ({crop}).", Seconds((part[0].From + part[0].To) / 2));
            }
            else if (steady.Cost > 0.12)
                yield return Note($"steadying {_name} cuts off {Percent(steady.Cost)} of its width and height, so what is close to its edges is lost: {(stand ? "\"steady\": true in place of \"stand\"" : "\"steady\": 0.25")} cuts off less, and \"crop\": 0.1 sets the most.");
            else if (lost.Count == 0 && steady.Taken * 1920 < 0.8)
                yield return Note($"{_name} hardly shakes ({S(steady.Taken * 1920)} pixels at full HD): leave out \"steady\", it only costs time and a little sharpness.");
        }

        private IEnumerable<ContentNote> Lens()
        {
            double bend = work.Lens.Bend;
            if (work.Lines is not { } lines) yield break;
            if (lines.Bow * 1920 < 1.5)
                yield return Note($"the lines given for the lens of {_name} are hardly bent ({S(lines.Bow * 1920)} pixels at full HD): leave out \"lens\"; or give lines close to the edges of the picture, where a lens bends most.");
            else if (lines.Left * 1920 > 3 || lines.Left > lines.Bow * 0.35)
                yield return Note($"the lines given for the lens of {_name} do not get straight ({S(lines.Left * 1920)} pixels are left of {S(lines.Bow * 1920)}): see that all places of each line lie on one straight edge.");
            else if (bend is < -0.24 or > 0.59)
                yield return Note($"the lines given for the lens of {_name} bend more than can be put right: see that all places of each line lie on one straight edge.");
        }

        private IEnumerable<ContentNote> Removed()
        {
            if (work.Painted is not { } painted) yield break;
            for (int i = 0; i < painted.Things.Count; i++)
            {
                var thing = painted.Things[i];
                string which = painted.Things.Count == 1 ? $"what is painted out of {_name}" : $"thing {i + 1} painted out of {_name}";
                double shape = work.Height;
                ClipPaintOut.Place Place(int n) => thing.Places[Math.Clamp(n - painted.First, 0, thing.Places.Length - 1)];
                // Out of the picture there is nothing to find.
                bool Lost(int n) => Place(n) is var q && q.X + q.W * 0.5 is > 0.02 and < 0.98 && (q.Y + q.H * 0.5) / shape is > 0.02 and < 0.98 && !(thing.Followed && thing.Found[Math.Clamp(n - painted.First, 0, thing.Found.Length - 1)]);
                var lost = Stretches(thing.From, thing.Until, Lost, 0.3);
                if (lost.Count > 0)
                {
                    int middle = (lost[0].From + lost[0].To) / 2;
                    var q = Place(middle);
                    yield return Note($"{which} is not found again {Span(lost[0])} of the clip; its box goes on with the camera there. Look at it, and give the box where it is wrong: \"also\": [{{ \"at\": {S(Seconds(middle), "0.0#")}, \"box\": [{S(Math.Max(0, q.X), "0.00")}, {S(Math.Max(0, q.Y / shape), "0.00")}, {S(q.W, "0.00")}, {S(q.H / shape, "0.00")}] }}].", Seconds(middle));
                }
                if (thing.Behinds.Where(b => b.MadeUp > 0.3).MaxBy(b => b.MadeUp * (b.Until - b.From + 1)) is { } worst)
                    yield return Note($"what lies behind {(painted.Things.Count == 1 ? "the thing" : $"thing {i + 1}")} painted out of {_name} is {(worst.MadeUp > 0.97 ? "never seen" : $"not seen in {Percent(worst.MadeUp)} of its place")} {Span((worst.From, worst.Until))}: there it is filled in from what is round it. Look at it at {S(Seconds(worst.Seen))} s of the clip.", Seconds(worst.Seen));
            }
        }

        private IEnumerable<ContentNote> Sky()
        {
            if (Repair.Sky is null) yield break;
            const string how = "\"keep\": [[0.5, 0.1]] with a place in it ([x, y] in shares of the clip's picture)";
            if (work.Sky?.Learned is not { } sky || sky.Part < 0.004) { yield return Note($"no sky was found in {_name}: say where it is with {how}."); yield break; }
            if (Repair.Sky.Keep is null && (sky.Top < 0.4 || sky.Lighter < 0))
                yield return Note($"what was taken for the sky of {_name} is doubtful ({(sky.Top < 0.4 ? $"only {Percent(sky.Top)} of the top edge is sky" : "it is darker than the rest")}): look at it. Say where the sky is with {how}, and name places that are not sky with \"drop\": [[0.2, 0.5]].");
            else if (sky.Part < 0.03) yield return Note($"hardly any sky was found in {_name} ({Percent(sky.Part)} of the picture): when there is more of it, say where with {how}.");
            else if (sky.Grown > 0.3) yield return Note($"much of what was taken for the sky of {_name} ({Percent(sky.Grown)}) looks other than the rest of it: look at it, and name places that are not sky with \"drop\": [[0.2, 0.5]].");
            if (sky.Alike > 0.3) yield return Note($"the sky of {_name} has the colours of other things in it, so its edge is doubtful: look at it, and name places that are not sky with \"drop\": [[0.2, 0.5]].");
        }

        /// <summary>What is done to the clip, in a few words.</summary>
        public string Done()
        {
            var all = new List<string>();
            if (Repair.Steadies) all.Add(Repair.Steady is { Stand: true } ? "held still" : "steadied");
            if (Repair.Lens is { Bends: true }) all.Add(work.Lines is null ? "its lens bending taken out" : $"its lens bending taken out ({S(work.Lens.Bend, "0.###")}, found from {(Repair.Lens.Lines!.Count == 1 ? "the line" : "the lines")})");
            if (Repair.Clean is { Value: > 0 }) all.Add("grain cleaned");
            if (Repair.Even is { Value: > 0 }) all.Add("light evened");
            if (Repair.Remove is { Count: > 0 } things) all.Add(things.Count == 1 ? "one thing painted out" : $"{things.Count} things painted out");
            if (Repair.Sky is not null && work.Sky is { } sky) all.Add($"a new sky on {Percent(sky.Learned.Part)} of the picture");
            if (all.Count == 0) return "";
            return $"{_name}: {string.Join(", ", all)}{(work.Steady is { } steady ? steady.Cost < 0.0005 ? "; nothing is cut off" : $"; {Percent(steady.Cost)} of its width and height cut off" : "")}";
        }
    }
}
