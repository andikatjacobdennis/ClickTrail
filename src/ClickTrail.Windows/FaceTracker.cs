using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ClickTrail.Core.Video;
using FaceDetector = global::Windows.Media.FaceAnalysis.FaceDetector;
using SoftwareBitmap = global::Windows.Graphics.Imaging.SoftwareBitmap;
using BitmapPixelFormat = global::Windows.Graphics.Imaging.BitmapPixelFormat;

namespace ClickTrail.Windows;

/// <summary>What the face in a film does, picture by picture.</summary>
internal sealed class FaceWay
{
    /// <summary>The number of the first picture.</summary>
    public int First { get; init; }
    public FaceMove[] Moves { get; init; } = Array.Empty<FaceMove>();
    /// <summary>Why nothing was found, in words; null when a face was.</summary>
    public string? Trouble { get; init; }
    /// <summary>True when the eyes are seen to shut at least once: then it is known how a shut eye looks.</summary>
    public bool Blinks { get; init; }
    /// <summary>How far apart the eyes are in the film's own pictures, in pixels.</summary>
    public double Apart { get; init; }

    /// <summary>The face at a picture, or between two.</summary>
    public FaceMove At(double number)
    {
        if (Moves.Length == 0) return FaceMove.None;
        double at = Math.Clamp(number - First, 0, Moves.Length - 1);
        int i = (int)at;
        return i + 1 < Moves.Length && at > i ? FaceMove.Between(Moves[i], Moves[i + 1], at - i) : Moves[i];
    }

    /// <summary>The stretches of pictures in which the face is not seen.</summary>
    public IReadOnlyList<(int From, int To)> Unseen(int from, int to)
    {
        var found = new List<(int, int)>();
        int? since = null;
        for (int n = Math.Max(First, from); n <= Math.Min(First + Moves.Length - 1, to) + 1; n++)
        {
            bool gone = n <= Math.Min(First + Moves.Length - 1, to) && Moves[n - First].Seen < 0.5;
            if (gone) since ??= n;
            else if (since is { } a) { found.Add((a, n - 1)); since = null; }
        }
        return found;
    }

    internal byte[] Write()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(First); w.Write(Moves.Length); w.Write(Trouble ?? ""); w.Write(Blinks); w.Write(Apart);
        foreach (var m in Moves)
            foreach (double v in new[] { m.Seen, m.X, m.Y, m.Near, m.Tilt, m.Turn, m.Nod, m.EyeL, m.EyeR, m.BrowL, m.BrowR, m.Mouth }) w.Write((float)v);
        w.Flush();
        return stream.ToArray();
    }

    internal static FaceWay? Read(byte[] bytes)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            var (first, count, trouble, blinks, apart) = (r.ReadInt32(), r.ReadInt32(), r.ReadString(), r.ReadBoolean(), r.ReadDouble());
            if (count < 0 || count > 10_000_000) return null;
            var moves = new FaceMove[count];
            var v = new double[12];
            for (int i = 0; i < count; i++)
            {
                for (int k = 0; k < v.Length; k++) v[k] = r.ReadSingle();
                moves[i] = new(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11]);
            }
            return new FaceWay { First = first, Moves = moves, Trouble = trouble.Length > 0 ? trouble : null, Blinks = blinks, Apart = apart };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return null; }
    }
}

/// <summary>
/// Works out from a film of a person how the head is held, whether the eyes are open, how high the brows are and how far
/// the mouth is open. A face is looked for once with the finder that comes with the system (or where the author says it
/// is); all the rest is measured here, against how this person usually looks. Nothing leaves the computer, and of the
/// pictures only these few numbers are kept.
/// </summary>
internal sealed class FaceTracker
{
    /// <summary>Goes up whenever something is measured in another way, so that nothing old is taken for new.</summary>
    private const int Form = 2;

    /// <summary>What the face does in a part of a film (seconds of it), found once and kept; null when the film cannot be read.</summary>
    public static FaceWay? Of(string path, string stamp, FaceFilm film, double from, double to, (int Width, int Height, double Seconds, double Rate) facts, CancellationToken ct = default)
    {
        int end = Math.Max(0, (int)Math.Ceiling(facts.Seconds * facts.Rate) - 1);
        const int step = 128;
        int first = Math.Clamp((int)(from * facts.Rate) / step * step, 0, end), last = Math.Clamp(((int)Math.Ceiling(to * facts.Rate) / step + 1) * step, first, end);
        string box = film.Box is { Length: 4 } b ? string.Join(",", b.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) : "";
        string key = string.Create(CultureInfo.InvariantCulture, $"face|{Form}|{stamp}|{box}|{(box.Length > 0 ? film.At ?? 0 : 0):R}|{first}|{last}");
        if (WorkedOut.Find(key) is { } bytes && FaceWay.Read(bytes) is { } known) return known;
        var made = new FaceTracker(path, film, facts, first, last).Follow(ct);
        WorkedOut.Keep(key, made.Write());
        return made;
    }

    private readonly string _path;
    private readonly FaceFilm _film;
    private readonly (int Width, int Height, double Seconds, double Rate) _facts;
    private readonly int _first, _last;
    private int _w, _h, _fine;

    private FaceTracker(string path, FaceFilm film, (int Width, int Height, double Seconds, double Rate) facts, int first, int last) => (_path, _film, _facts, _first, _last) = (path, film, facts, first, last);

    // ------------------------------------------------------------------ where the parts of the face are

    /// <summary>The parts of a face in a picture, in its pixels.</summary>
    internal readonly record struct Parts((double X, double Y) EyeL, (double X, double Y) EyeR, (double X, double Y) Mouth, double Score)
    {
        public double Apart => Math.Sqrt(Math.Pow(EyeR.X - EyeL.X, 2) + Math.Pow(EyeR.Y - EyeL.Y, 2));
        public double Tilt => Math.Atan2(EyeR.Y - EyeL.Y, EyeR.X - EyeL.X);
        public (double X, double Y) Middle => ((EyeL.X + EyeR.X) / 2, (EyeL.Y + EyeR.Y) / 2);
    }

    private static float[] Greys(byte[] px, int w, int h)
    {
        var made = new float[w * h];
        for (int i = 0, o = 0; i < made.Length; i++, o += 4) made[i] = px[o] * 0.114f + px[o + 1] * 0.587f + px[o + 2] * 0.299f;
        return made;
    }

    /// <summary>
    /// The eyes and the mouth in a face whose box is known. An eye is a dark round thing with something lighter to both
    /// sides: seen from its middle, the edges round it all point outward. Brows are dark too, but long; and of two pairs
    /// one above the other the lower ones are the eyes.
    /// </summary>
    internal static Parts? PartsOf(float[] light, int w, int h, (double X, double Y, double W, double H) box)
    {
        const int wide = 100;
        double k = box.W / wide;
        int high = (int)Math.Clamp(box.H / k, 60, 180);
        // The face, always about as large, a little softened.
        var small = new float[wide * high];
        int fine = Math.Clamp((int)Math.Ceiling(k), 1, 6);
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                float sum = 0;
                for (int b = 0; b < fine; b++) for (int a = 0; a < fine; a++) sum += GreyPicture.Sample(light, w, h, box.X + (x + (a + 0.5) / fine) * k, box.Y + (y + (b + 0.5) / fine) * k);
                small[y * wide + x] = sum / (fine * fine);
            }
        var soft = GreyPicture.Of(small, wide, high).Levels[0].Light;
        var skin = soft.OrderBy(v => v).ElementAt(soft.Length * 6 / 10);
        var (gx, gy, g) = (new float[soft.Length], new float[soft.Length], new float[soft.Length]);
        for (int y = 1; y < high - 1; y++)
            for (int x = 1; x < wide - 1; x++)
            {
                int i = y * wide + x;
                var (a, d) = ((soft[i + 1] - soft[i - 1]) * 0.5f, (soft[i + wide] - soft[i - wide]) * 0.5f);
                float much = MathF.Sqrt(a * a + d * d);
                if (much < 0.018f * skin + 0.6f) continue;
                (gx[i], gy[i], g[i]) = (a / much, d / much, MathF.Min(much, 0.14f * skin));
            }
        int lowest = Math.Min(high - 9, (int)(0.56 * high));
        List<(double Score, int X, int Y)> Darks(int left, int right)
        {
            var found = new List<(double Score, int X, int Y)>();
            var map = new double[wide * high];
            for (int cy = 8; cy < lowest; cy++)
                for (int cx = left; cx < right; cx++)
                {
                    double sum = 0, sides = 0;
                    for (int dy = -7; dy <= 7; dy++)
                        for (int dx = -7; dx <= 7; dx++)
                        {
                            double far = dx * dx + dy * dy;
                            if (far is < 4 or > 49) continue;
                            int i = (cy + dy) * wide + cx + dx;
                            if (g[i] == 0) continue;
                            double along = (dx * gx[i] + dy * gy[i]) / Math.Sqrt(far);
                            if (along <= 0.5) continue;
                            double much = along * along * g[i];
                            sum += much;
                            if (Math.Abs(dx) > Math.Abs(dy)) sides += much;
                        }
                    // Light to the left and to the right of it as well, or it is a brow.
                    double dark = Math.Clamp((skin - soft[cy * wide + cx]) / Math.Max(1, skin), 0, 0.8);
                    map[cy * wide + cx] = Math.Sqrt(sum * sides) * (0.15 + dark);
                }
            for (int cy = 9; cy < lowest - 1; cy++)
                for (int cx = left + 1; cx < right - 1; cx++)
                {
                    double v = map[cy * wide + cx];
                    if (v <= 0) continue;
                    bool top = true;
                    for (int dy = -3; dy <= 3 && top; dy++) for (int dx = -3; dx <= 3 && top; dx++) if (cy + dy >= 8 && cy + dy < high && cx + dx >= 0 && cx + dx < wide && map[(cy + dy) * wide + cx + dx] > v) top = false;
                    if (top) found.Add((v, cx, cy));
                }
            return found.OrderByDescending(f => f.Score).Take(9).ToList();
        }
        var (lefts, rights) = (Darks(9, 50), Darks(50, 91));
        var pairs = new List<(double Score, (double Score, int X, int Y) L, (double Score, int X, int Y) R)>();
        foreach (var l in lefts)
            foreach (var r in rights)
            {
                double apart = r.X - l.X, step = r.Y - l.Y, middle = (l.X + r.X) / 2.0 - 50;
                if (apart is < 24 or > 66 || Math.Abs(step) > 0.45 * apart) continue;
                pairs.Add((Math.Sqrt(l.Score * r.Score) * Math.Exp(-Math.Pow((apart - 43) / 15, 2) - Math.Pow(step / 14, 2) - Math.Pow(middle / 13, 2)), l, r));
            }
        if (pairs.Count == 0) return null;
        double most = pairs.Max(p => p.Score);
        (double X, double Y) Out((double Score, int X, int Y) p) => (box.X + (p.X + 0.5) * k, box.Y + (p.Y + 0.5) * k);
        Parts? found = null;
        double top = 0;
        foreach (var pair in pairs.Where(p => p.Score > 0.12 * most).OrderByDescending(p => p.Score).Take(24))
        {
            var (left, right) = (Out(pair.L), Out(pair.R));
            double size = Math.Sqrt(Math.Pow(right.X - left.X, 2) + Math.Pow(right.Y - left.Y, 2)), ax = (right.X - left.X) / size, ay = (right.Y - left.Y) / size;
            var (mx, my) = ((left.X + right.X) / 2, (left.Y + right.Y) / 2);
            float At(double x, double y) => GreyPicture.Sample(light, w, h, mx + size * (x * ax - y * ay), my + size * (x * ay + y * ax));

            // How light a part of the face is, and how much that differs in it.
            (double Light, double Differs) Part(double x, double wide, double y0, double y1)
            {
                Span<double> v = stackalloc double[56];
                double sum = 0, off = 0;
                for (int j = 0; j < 8; j++) for (int c = -3; c <= 3; c++) sum += v[j * 7 + c + 3] = At(x + c * wide / 3, y0 + (y1 - y0) * (j + 0.5) / 8);
                foreach (double one in v) off += Math.Abs(one - sum / 56);
                return (sum / 56, off / Math.Max(1, sum));
            }
            // What every face has on both sides: something dark in the eye, a plain cheek below it, and a brow above it that is
            // darker than the forehead. Taken for eyes, brows have eyes where the cheeks should be, and nothing above.
            double Side(int side)
            {
                var cheek = Part(side * 0.5, 0.16, 0.3, 0.6);
                double light = Math.Max(1, cheek.Light), eye = Part(side * 0.5, 0.05, -0.05, 0.05).Light, brow = Part(side * 0.5, 0.18, -0.42, -0.26).Light, forehead = Part(side * 0.34, 0.2, -0.86, -0.6).Light;
                return 1.2 * Math.Clamp(1 - eye / light, 0, 0.4) - 2.5 * Math.Clamp(cheek.Differs - 0.03, 0, 0.2) + 0.7 * Math.Clamp((forehead - brow) / light, -0.1, 0.25);
            }
            var (one0, one1) = (Side(-1), Side(1));
            double like = 0.75 * Math.Min(one0, one1) + 0.25 * Math.Max(one0, one1);
            // They are a little above the middle of the box.
            double row = ((pair.L.Y + pair.R.Y) / 2.0 + 0.5) / high, place = Math.Exp(-Math.Pow((row - 0.39) / 0.13, 2));

            // The mouth: the darkest line across, below the middle of the eyes, as the head is tilted.
            const int rows = 90;
            var line = new double[rows];
            for (int i = 0; i < rows; i++)
            {
                double t = 0.55 + i * 0.0125, sum = 0;
                for (int c = -10; c <= 10; c++) sum += At(c * 0.028, t);
                line[i] = sum / 21;
            }
            var (mouth, best) = (1.08, double.MinValue);
            for (int i = 0; i < rows; i++)
            {
                double t = 0.55 + i * 0.0125, round = 0;
                int count = 0;
                for (int d = 9; d <= 16; d++) foreach (int o in new[] { i - d, i + d }) if (o >= 0 && o < rows) { round += line[o]; count++; }
                double dark = (round / Math.Max(1, count) - line[i]) / Math.Max(1, skin) * Math.Exp(-Math.Pow((t - 1.08) / 0.26, 2));
                if (dark > best) (best, mouth) = (dark, t);
            }
            double all = Math.Sqrt(pair.Score * most) * (0.4 + Math.Clamp(best * 4, 0, 0.6)) * Math.Max(0.02, like) * 2 * place;
            if (all <= top) continue;
            (top, found) = (all, new Parts(left, right, (mx - size * mouth * ay, my + size * mouth * ax), all / Math.Max(1, skin)));
        }
        return found;
    }

    /// <summary>The system's finder of faces, made once and kept, one picture at a time.</summary>
    private static readonly SemaphoreSlim OneFace = new(1, 1);
    private static FaceDetector? _finder;

    /// <summary>Faces found by the system in a grey picture, the largest first; none when it has no finder.</summary>
    internal static IReadOnlyList<(double X, double Y, double W, double H)> Find(float[] light, int w, int h)
    {
        OneFace.Wait();
        try
        {
            if (!FaceDetector.IsSupported) return Array.Empty<(double, double, double, double)>();
            return Task.Run(async () =>
            {
                if (_finder is null) VoiceLibrary.Load();   // before the system brings its own copy
                var detector = _finder ??= await FaceDetector.CreateAsync().AsTask().ConfigureAwait(false);
                using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(Array.ConvertAll(light, v => (byte)Math.Clamp(v + 0.5f, 0, 255)).AsBuffer(), BitmapPixelFormat.Gray8, w, h);
                var faces = await detector.DetectFacesAsync(bitmap).AsTask().ConfigureAwait(false);
                return faces.Select(f => ((double)f.FaceBox.X, (double)f.FaceBox.Y, (double)f.FaceBox.Width, (double)f.FaceBox.Height)).OrderByDescending(f => f.Item3 * f.Item4).ToList();
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException or TypeLoadException or ArgumentException or UnauthorizedAccessException) { return Array.Empty<(double, double, double, double)>(); }
        finally { OneFace.Release(); }
    }

    // ------------------------------------------------------------------ the whole film


    private FaceWay Follow(CancellationToken ct)
    {
        FaceWay None(string why) => new() { First = _first, Trouble = why };
        var looks = Begin(ct);
        if (looks.Count == 0) return None(_film.Box is null ? "no face was found in it" : "no eyes were found in the box");
        // Everything is measured from the picture in which the face is seen best.
        var best = looks.MaxBy(l => l.Good(l.Pose))!;
        var pose = best.Pose;
        var (poses, flats) = (new HeadPose[_last - _first + 1], new byte[]?[_last - _first + 1]);
        double crooked = 0;
        for (int pass = 0; ; pass++)
        {
            if (HeadMatch.Of(best.Picture, pose, _w) is not { } match) return None("the face is too small or too dark in it to see how it moves");
            // From the picture it begins with to the last, and back to the first: how the head was held in the picture before tells about how it is held now.
            if (best.Number < _first || best.Number > _last) Go(Forward(_first, _last, ct), null, pose, new() { match }, poses, flats);
            else
            {
                var (from, start) = (best.Number, pose);
                Parallel.Invoke(() => Go(Forward(from, _last, ct), (start, start), start, new() { match }, poses, flats), () => Go(Backward(from - 1, _first, ct), (start, start), start, new() { match }, poses, flats));
            }
            // One picture alone says badly where straight ahead is. How the head is held in each against the first is known
            // now, so all have their say, and the middle of what they say is believed.
            var known = looks.Where(l => l.Number >= _first && l.Number <= _last && flats[l.Number - _first] is not null).Select(l => (Look: l, Held: poses[l.Number - _first])).ToArray();
            if (known.Length < 6) break;
            double turned = Middle(known.Select(k => k.Held.Turn - k.Look.Pose.Turn)), nod = Middle(known.Select(k => k.Held.Nod));
            crooked = Middle(known.Select(k => k.Held.Tilt - k.Look.Pose.Tilt));
            if (pass > 0 || Math.Abs(turned) < 0.1) break;
            HeadPose Held((Look Look, HeadPose Held) k) => k.Held with { Turn = k.Held.Turn - turned, Nod = k.Held.Nod - nod, Tilt = k.Held.Tilt - crooked };
            var better = known.MaxBy(k => k.Look.Good(Held(k)));
            (best, var held) = (better.Look, Held(better));
            pose = PoseOf(best.Parts, _w, held.Turn, held.Tilt);
            Array.Clear(flats);
        }
        var reading = new FaceReading(poses, flats, crooked);
        if (!reading.Enough) return None("the face could not be followed in it");
        return new FaceWay { First = _first, Moves = Calm(reading.Read()), Blinks = reading.Blinks, Apart = reading.Usual.Size * _facts.Width / _w };
    }

    private static double Middle(IEnumerable<double> values)
    {
        var v = values.ToArray();
        Array.Sort(v);
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    /// <summary>The pictures from one number to another in greys; where one is missing, the one before it is still shown.</summary>
    private IEnumerable<(int Number, float[] Light, bool Same)> Forward(int from, int to, CancellationToken ct)
    {
        if (from > to) yield break;
        using var reader = new ClipReader(_path, Math.Max(_w, _h));
        reader.Seek(Math.Max(0, from - 0.5) / reader.Rate);
        float[]? shown = null;
        int next = from;
        while (reader.Next() is { } read)
        {
            ct.ThrowIfCancellationRequested();
            int number = (int)Math.Round(read.At * reader.Rate);
            var light = Greys(read.Pixels, _w, _h);
            if (number > from) for (bool again = false; next < number && next <= to; next++, again = true) yield return (next, shown ?? light, again);
            if (next > to) yield break;
            shown = light;
        }
        if (shown is not null) for (bool again = false; next <= to; next++, again = true) yield return (next, shown, again);
    }

    /// <summary>The pictures from one number back to an earlier one, read in runs.</summary>
    private IEnumerable<(int Number, float[] Light, bool Same)> Backward(int from, int to, CancellationToken ct)
    {
        const int run = 48;
        for (int end = from; end >= to; end -= run)
        {
            var some = Forward(Math.Max(to, end - run + 1), end, ct).ToList();
            for (int i = some.Count - 1; i >= 0; i--) yield return (some[i].Number, some[i].Light, i + 1 < some.Count && some[i + 1].Same);
        }
    }

    private void Go(IEnumerable<(int Number, float[] Light, bool Same)> pictures, (HeadPose Pose, HeadPose Before)? held, HeadPose pose, List<HeadMatch> keys, HeadPose[] poses, byte[]?[] flats)
    {
        int missing = 0;
        (HeadPose Pose, byte[]? Flat) last = default;
        static double Apart(HeadPose a, HeadPose b) => Math.Sqrt(Math.Pow(a.Turn - b.Turn, 2) + Math.Pow(a.Nod - b.Nod, 2) + 0.3 * Math.Pow(a.Tilt - b.Tilt, 2));
        foreach (var (n, greys, same) in pictures)
        {
            // A picture that is missing in the film looks like the one shown before it.
            if (same) { (poses[n - _first], flats[n - _first]) = last; continue; }
            HeadMatch.Found best = default;
            HeadPicture? picture = null;
            void Try(HeadPose guess, bool again)
            {
                picture = PartOf(greys, guess, again ? 0.8 : 0.3);
                double most = 0;
                // The oldest that shows it as well as any is believed: in it, the least has added up.
                foreach (var key in keys.OrderBy(k => Apart(k.From, guess)).Take(3).OrderBy(k => keys.IndexOf(k)))
                {
                    var f = key.Find(picture, guess);
                    if (!Good(f, guess, again) || f.Like * f.Kept <= most + (most > 0 ? 0.08 : 0)) continue;
                    (best, most) = (f, f.Like * f.Kept);
                    if (best.Like > 0.8 && best.Kept > 0.7) break;
                }
            }
            if (held is { } h)
            {
                // It goes on as it went, a little less.
                HeadPose p = h.Pose, b = h.Before;
                Try(missing > 0 ? p : new(p.X + (p.X - b.X) * 0.7, p.Y + (p.Y - b.Y) * 0.7, p.Size, p.Tilt + (p.Tilt - b.Tilt) * 0.6, p.Turn + (p.Turn - b.Turn) * 0.6, p.Nod + (p.Nod - b.Nod) * 0.6), false);
                if (best.Like <= 0) Try(p, false);
            }
            if (best.Like <= 0 && (held is null || missing is 0 or 3 or 8 || missing % 15 == 14))
            {
                // Lost, or not seen yet: the face is looked for anew.
                foreach (var face in _film.Box is null ? Find(greys, _w, _h).Take(2) : Array.Empty<(double X, double Y, double W, double H)>())
                    if (PartsOf(greys, _w, _h, face) is { } found) Try(Turned(greys, _w, _h, found).Pose, true);
                if (best.Like <= 0) Try(pose, true);
            }
            last = default;
            if (best.Like > 0)
            {
                // Turned further than before, it is known from there on by how it looks now.
                if (best.Like > 0.6 && best.Kept > 0.6 && keys.Count < 16 && keys.All(k => Apart(k.From, best.Pose) > 0.2) && HeadMatch.Of(picture!, best.Pose, _w) is { } more) keys.Add(more);
                last = (best.Pose, FlatFace.Of(picture!, best.Pose, _w));
                held = (best.Pose, missing == 0 && held is { } was ? was.Pose : best.Pose);
                missing = 0;
            }
            else missing++;
            (poses[n - _first], flats[n - _first]) = last;
        }
    }

    /// <summary>In how many pictures of a film a face is looked for at first.</summary>
    private const int Looks = 24;

    /// <summary>Some pictures from all over the film in which a face is found, each with what it says for itself about how the head is held.</summary>
    private List<Look> Begin(CancellationToken ct)
    {
        var looks = new List<Look>();
        int count = _last - _first + 1;
        int[] numbers = _film.Box is not null
            ? new[] { Math.Clamp((int)Math.Round((_film.At ?? 0) * _facts.Rate), 0, Math.Max(0, (int)Math.Ceiling(_facts.Seconds * _facts.Rate) - 1)) }
            : Enumerable.Range(0, Looks).Select(i => _first + (int)((i + 0.3) * count / Looks)).Distinct().ToArray();
        int wide = Math.Min(_facts.Width, 640);
        for (int look = 0; look < 2; look++)
        {
            using var reader = new ClipReader(_path, (int)Math.Round(wide * Math.Max(1, _facts.Height / (double)_facts.Width)));
            (_w, _h) = (reader.Width, reader.Height);
            looks.Clear();
            int at = -1, looked = -1;
            foreach (int wanted in numbers)
            {
                ct.ThrowIfCancellationRequested();
                // A film can only be read from some of its pictures on. In a long one any picture thereabouts will do.
                bool far = at < 0 || wanted < at || wanted - at > 60;
                if (far) reader.Seek(Math.Max(0, wanted - 0.5) / reader.Rate);
                (byte[] Pixels, double At) picture = default;
                while (reader.Next() is { } read)
                {
                    at = (int)Math.Round(read.At * reader.Rate);
                    if (at < wanted && !(far && _film.Box is null && at > looked && wanted - at > 45)) continue;
                    picture = read;
                    break;
                }
                if (picture.Pixels is null || at == looked) continue;
                int number = looked = at;
                var light = Greys(picture.Pixels, _w, _h);
                var faces = _film.Box is { Length: 4 } b ? new[] { (b[0] * _w, b[1] * _h, b[2] * _w, b[3] * _h) } : Find(light, _w, _h);
                // In a box that was marked nobody else has seen a face: what is found there has to look like one.
                if (faces.Count == 0 || PartsOf(light, _w, _h, faces[0]) is not { } parts || _film.Box is not null && parts.Score < 0.15) continue;
                // Whoever marks the face does it where it looks into the camera.
                var (pose, even) = _film.Box is null ? Turned(light, _w, _h, parts) : (PoseOf(parts, _w), 1);
                if (looks.Count == 0) _fine = HeadPicture.FineOf(pose.Size);
                looks.Add(new Look(number, PartOf(light, pose, 0.9), parts, pose, even));
            }
            // A small face is looked at in a larger picture.
            if (looks.Count == 0 || look == 1 || looks.MaxBy(l => l.Good(l.Pose))!.Parts.Apart is not (< 44 and var apart) || _w >= _facts.Width) break;
            wide = (int)Math.Min(_facts.Width, Math.Clamp(_w * 56 / Math.Max(4, apart), 640, 1920));
        }
        return looks;
    }

    /// <summary>One of the pictures in which a face is looked for at first.</summary>
    private sealed record Look(int Number, HeadPicture Picture, Parts Parts, HeadPose Pose, double Even)
    {
        /// <summary>Best is a face that looks into the camera: the same on both sides.</summary>
        public double Good(HeadPose held) => Parts.Score * Math.Exp(-Math.Pow(held.Turn / 0.3, 2) - Math.Pow(held.Nod / 0.4, 2)) * (0.3 + 0.7 * Even);
    }

    /// <summary>How a head is held that is turned, tilted and nodded so far, from where its eyes are.</summary>
    internal static unsafe HeadPose PoseOf(Parts p, int w, double turn = 0, double? tilt = null, double nod = 0)
    {
        double* r = stackalloc double[9];
        var held = new HeadPose(0, 0, 1, tilt ?? p.Tilt, turn, nod);
        held.Turned(r);
        double z = HeadShape.Depth(0.5, 0), size = p.Apart, near = 1, across = Math.Max(0.3, Math.Sqrt(r[0] * r[0] + r[3] * r[3]));
        for (int i = 0; i < 5; i++)
        {
            near = 1 / (1 - z * r[8] / HeadShape.Far(size, w));
            size = p.Apart / (near * across);
        }
        // The eyes are seen where they are; the middle of the head is behind them.
        return held with { X = p.Middle.X - size * near * z * r[2], Y = p.Middle.Y - size * near * z * r[5], Size = size };
    }

    /// <summary>
    /// How far a face is turned, from one picture: laid on the form of a head as if turned so far, its left half looks like its
    /// right half only when that is right.
    /// </summary>
    /// <returns>How the head is held, and how alike the halves are.</returns>
    internal static (HeadPose Pose, double Even) Turned(float[] light, int w, int h, Parts parts)
    {
        const int steps = 25;
        const double step = 0.035;
        var picture = PartOf(light, w, h, PoseOf(parts, w), 0.4, Math.Max(1, HeadPicture.FineOf(parts.Apart)));
        var level = picture.Levels[0];
        double k = 1.0 / (1 << picture.Fine);
        var even = new double[steps];
        for (int i = 0; i < steps; i++)
        {
            var pose = PoseOf(parts, w, (i - steps / 2) * step);
            double far = HeadShape.Far(pose.Size, w), aa = 0, bb = 0, ab = 0;
            float At(double x, double y) { var (u, v) = pose.Seen(x, y, HeadShape.Depth(x, y), far); return GreyPicture.Sample(level.Light, level.W, level.H, (u - picture.X) * k, (v - picture.Y) * k); }
            for (double y = -0.62; y < 1.5; y += 0.06)
                for (double x = 0.05; x < 0.98 - 0.25 * Math.Max(0, y - 0.6); x += 0.06)
                {
                    double a = At(x, y), b = At(-x, y);
                    (a, b) = (Math.Clamp(a, -40, 40), Math.Clamp(b, -40, 40));
                    aa += a * a; bb += b * b; ab += a * b;
                }
            even[i] = ab / Math.Sqrt(Math.Max(1e-9, aa * bb)) - 0.08 * Math.Pow((i - steps / 2) * step, 2);
        }
        int best = Array.IndexOf(even, even.Max());
        double part = 0;
        if (best > 0 && best < steps - 1 && even[best - 1] - 2 * even[best] + even[best + 1] is < -1e-9 and var bend) part = Math.Clamp((even[best - 1] - even[best + 1]) / (2 * bend), -0.5, 0.5);
        return (PoseOf(parts, w, (best + part - steps / 2) * step), Math.Clamp(even[best], 0, 1));
    }

    private HeadPicture PartOf(float[] light, HeadPose pose, double room) => PartOf(light, _w, _h, pose, room, _fine);

    /// <summary>The part of a picture round a head.</summary>
    /// <param name="room">How much more round it, in distances between the eyes.</param>
    private static HeadPicture PartOf(float[] light, int _w, int _h, HeadPose pose, double room, int fine)
    {
        double far = HeadShape.Far(pose.Size, _w), near = pose.Size / (1 - HeadShape.C / far);
        var (cx, cy) = (pose.X - Math.Sin(pose.Tilt) * 0.3 * near, pose.Y + Math.Cos(pose.Tilt) * 0.3 * near);
        double wide = (1.75 + room) * near, high = (2.1 + room) * near;
        int x0 = (int)Math.Clamp(cx - wide, 0, _w - 40), y0 = (int)Math.Clamp(cy - high, 0, _h - 40);
        int x1 = (int)Math.Clamp(cx + wide, x0 + 40, _w), y1 = (int)Math.Clamp(cy + high, y0 + 40, _h), w = x1 - x0;
        var part = new float[w * (y1 - y0)];
        for (int y = y0; y < y1; y++) Array.Copy(light, y * _w + x0, part, (y - y0) * w, w);
        return new HeadPicture(part, w, y1 - y0, x0, y0, pose.Size, fine);
    }

    private static bool Good(HeadMatch.Found f, HeadPose guess, bool again) =>
        f.Inside > 0.4 && f.Like > (again ? 0.6 : 0.5) && f.Kept > (again ? 0.5 : 0.4) && f.Pose.Real && Math.Abs(f.Pose.Turn) < 1.05 && Math.Abs(f.Pose.Nod) < 0.85
        && f.Pose.Size / guess.Size is > 0.6 and < 1.7 && Math.Abs(f.Pose.X - guess.X) < guess.Size * (again ? 1.2 : 0.8) && Math.Abs(f.Pose.Y - guess.Y) < guess.Size * (again ? 1.2 : 0.8);

    /// <summary>
    /// Without the little trembling of the measuring: the head and brows are smoothed over a few pictures, eyes and mouth
    /// hardly, as a blink takes only a few pictures. Where the face is not seen, everything goes back softly.
    /// </summary>
    private FaceMove[] Calm(FaceMove[] from)
    {
        double slow = Math.Max(0.8, _facts.Rate * 0.045), quick = Math.Max(0.35, _facts.Rate * 0.016);
        double[] Smooth(Func<FaceMove, double> what, double spread, bool jumps = false)
        {
            var v = from.Select(what).ToArray();
            if (jumps) v = Middle(v);
            var made = new double[v.Length];
            int reach = (int)Math.Ceiling(spread * 3);
            for (int i = 0; i < v.Length; i++)
            {
                double sum = 0, all = 0;
                for (int d = -reach; d <= reach; d++)
                {
                    if (i + d < 0 || i + d >= v.Length || from[i + d].Seen < 0.5 && from[i].Seen >= 0.5) continue;
                    double w = Math.Exp(-d * d / (2 * spread * spread));
                    sum += w * v[i + d]; all += w;
                }
                made[i] = all > 0 ? sum / all : v[i];
            }
            return made;
        }
        var seen = Smooth2(from.Select(f => f.Seen).ToArray(), Math.Max(2, _facts.Rate * 0.12));
        var (x, y, near, tilt, turn, nod) = (Smooth(f => f.X, slow, true), Smooth(f => f.Y, slow, true), Smooth(f => f.Near, slow, true), Smooth(f => f.Tilt, slow, true), Smooth(f => f.Turn, slow * 1.3, true),
            Smooth(f => f.Nod, slow * 1.3, true));
        var (el, er, bl, br, mouth) = (Smooth(f => f.EyeL, quick), Smooth(f => f.EyeR, quick), Smooth(f => f.BrowL, slow * 1.5), Smooth(f => f.BrowR, slow * 1.5), Smooth(f => f.Mouth, quick * 1.4));
        return Enumerable.Range(0, from.Length).Select(i => new FaceMove(seen[i], x[i], y[i], near[i], tilt[i], turn[i], nod[i], el[i], er[i], bl[i], br[i], mouth[i])).ToArray();

        // A picture that says something else than those before and after it is not believed.
        double[] Middle(double[] v)
        {
            var made = (double[])v.Clone();
            var some = new double[5];
            for (int i = 2; i < v.Length - 2; i++)
            {
                bool all = true;
                for (int d = -2; d <= 2; d++) { some[d + 2] = v[i + d]; all &= from[i + d].Seen >= 0.5; }
                if (!all) continue;
                Array.Sort(some);
                made[i] = some[2];
            }
            return made;
        }

        // Gone within a few pictures, and only where it is seen: at its last picture it is already on its way back.
        static double[] Smooth2(double[] v, double over)
        {
            var made = (double[])v.Clone();
            double room = double.MaxValue;
            for (int i = 0; i < v.Length; i++) { room = v[i] < 0.5 ? 0 : room + 1; made[i] = Math.Min(made[i], Math.Clamp(room / over, 0, 1)); }
            room = double.MaxValue;
            for (int i = v.Length - 1; i >= 0; i--) { room = v[i] < 0.5 ? 0 : room + 1; made[i] = Math.Min(made[i], Math.Clamp(room / over, 0, 1)); }
            return made;
        }
    }
}
