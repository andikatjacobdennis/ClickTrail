using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The pictures of clips put right (see <see cref="ClipRepair"/>), for all drawers of a video. How a clip moves and what
/// its light does is looked at once and kept; each picture is then made when it is shown, from the few beside it.
/// </summary>
internal sealed class ClipRepairer(ClipFrames clips) : IDisposable
{
    /// <summary>One clip as one element shows it: which part, and what is put right.</summary>
    /// <param name="From">The first second of the clip that is shown, and the last.</param>
    public readonly record struct Shot(string Path, ClipRepair Repair, double From, double To)
    {
        /// <summary>All that the pictures depend on beside the clip's own file.</summary>
        public string Name => string.Create(CultureInfo.InvariantCulture, $"{Repair.Signature}|{From:0.###}|{To:0.###}|{Stamp(Repair.Sky?.Image)}|{Stamp(Repair.Sky?.Clip)}");
        private static string? Stamp(string? file) => string.IsNullOrWhiteSpace(file) ? null : WorkedOut.Stamp(file) ?? "none";
    }

    private readonly ConcurrentDictionary<string, Lazy<Work?>> _works = new(StringComparer.Ordinal);

    /// <summary>What is known of a shot; null when the clip cannot be read.</summary>
    public Work? Of(Shot shot)
    {
        string key = shot.Path + "|" + WorkedOut.Stamp(shot.Path) + "|" + shot.Name;
        return _works.GetOrAdd(key, _ => new Lazy<Work?>(() =>
        {
            if (clips.Facts(shot.Path) is not { } facts || WorkedOut.Stamp(shot.Path) is not { } stamp) return null;
            var made = new Work(clips, shot, facts, Counted(shot.Path, stamp));
            lock (_order) _order.Add(made);
            return made;
        })).Value;
    }

    /// <summary>What is worked out goes by the numbers of a clip's pictures: what it is kept under says how they are counted, where that is not one after another.</summary>
    private static string Counted(string path, string stamp) => Mp4Pieces.MomentsOf(path) is { } moments ? string.Create(CultureInfo.InvariantCulture, $"{stamp} by {moments:R}") : stamp;

    private readonly List<Work> _order = new();
    /// <summary>All shots asked for so far, in the order they came.</summary>
    public IReadOnlyList<Work> Made() { lock (_order) return _order.ToArray(); }

    private readonly ConcurrentDictionary<string, Lazy<SurfaceWay?>> _surfaces = new(StringComparer.Ordinal);

    /// <summary>The way of a flat surface through the part of a clip that is shown (seconds of the clip); null when it cannot be read.</summary>
    public SurfaceWay? Surface(string path, ElementTrack track, double from, double to)
    {
        if (track.Marked is not { } marked || clips.Facts(path) is not { } facts || WorkedOut.Stamp(path) is not { } stamp) return null;
        string key = string.Create(CultureInfo.InvariantCulture, $"{path}|{stamp}|{string.Join(";", marked.Select(p => $"{p.X:R},{p.Y:R}"))}|{track.Corners is null}|{track.At:R}|{from:0.000}|{to:0.000}");
        return _surfaces.GetOrAdd(key, _ => new(() =>
        {
            try { return SurfaceTracker.Of(path, Counted(path, stamp), track, from, to, facts); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException) { return null; }
        })).Value;
    }

    private readonly ConcurrentDictionary<string, Lazy<FaceWay?>> _faces = new(StringComparer.Ordinal);

    /// <summary>What the face in a part of a film does (seconds of the film); null when it cannot be read.</summary>
    public FaceWay? Face(FaceFilm film, double from, double to)
    {
        if (film.Clip is not { Length: > 0 } path || clips.Facts(path) is not { } facts || WorkedOut.Stamp(path) is not { } stamp) return null;
        string key = string.Create(CultureInfo.InvariantCulture, $"{path}|{stamp}|{(film.Box is { } b ? string.Join(",", b.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) : "")}|{film.At:R}|{from:0.000}|{to:0.000}");
        return _faces.GetOrAdd(key, _ => new(() =>
        {
            try { return FaceTracker.Of(path, Counted(path, stamp), film, from, to, facts); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException) { return null; }
        })).Value;
    }

    public void Dispose() { _works.Clear(); _surfaces.Clear(); _faces.Clear(); lock (_order) _order.Clear(); }

    /// <summary>What was worked out for a shot, each part when it is first asked for.</summary>
    internal sealed class Work
    {
        private readonly ClipFrames _clips;
        public Shot Shot { get; }
        public (int Width, int Height, double Seconds, double Rate) Facts { get; }
        public string Stamp { get; }
        public ClipRepair Repair => Shot.Repair;
        /// <summary>The first and last picture that is shown.</summary>
        public int First { get; }
        public int Last { get; }
        /// <summary>The picture's height, in widths.</summary>
        public double Height => Facts.Height / (double)Facts.Width;

        private readonly Lazy<ClipMoves> _moves;
        private readonly Lazy<ClipSteady?> _steady;
        private readonly Lazy<float[][]?> _even, _calm;
        private readonly Lazy<Lens> _lens;
        private readonly Lazy<ClipSky?> _sky;
        /// <summary>The new sky; null without one.</summary>
        public ClipSky? Sky => _sky.Value;

        public Work(ClipFrames clips, Shot shot, (int Width, int Height, double Seconds, double Rate) facts, string stamp)
        {
            (_clips, Shot, Facts, Stamp) = (clips, shot, facts, stamp);
            int end = Math.Max(0, (int)Math.Ceiling(facts.Seconds * facts.Rate) - 1);
            First = Math.Clamp((int)Math.Floor(shot.From * facts.Rate + 1e-4), 0, end);
            Last = Math.Clamp((int)Math.Ceiling(shot.To * facts.Rate - 1e-4), First, end);
            // What lies behind a thing may be seen some seconds before or after what is shown.
            int margin = Repair.Remove is { Count: > 0 } ? (int)(10 * facts.Rate) : Margin;
            _moves = new(() => ClipMoves.Of(shot.Path, stamp, Math.Max(0, First - margin), Math.Min(end, Last + margin)));
            _lens = new(() => Repair.Lens is { Bends: true } lens ? LensOf(lens) : default);
            _steady = new(Geometry);
            _even = new(() => Lights(Repair.Even?.Or(1) ?? 0));
            _calm = new(() => Lights(1));
            _sky = new(() => ClipSky.Of(clips, this));
        }

        /// <summary>How many pictures before and after the shown ones are looked at too: those beside the first and last help as well.</summary>
        private const int Margin = 12;

        /// <summary>How the clip moves.</summary>
        public ClipMoves Moves => _moves.Value;
        /// <summary>Where each picture is shown; null when it stays as it was filmed.</summary>
        public ClipSteady? Steady => _steady.Value;
        public Lens Lens => _lens.Value;

        private ClipSteady? Geometry()
        {
            if (!Repair.Steadies && Lens.Straight) return null;
            // Only the pictures that are shown decide how much is cut off.
            var shown = Repair.Steadies ? Part(Moves, First, Last) : null;
            return ClipSteady.Of(shown, Facts.Rate, Height, Repair.Steady?.Or(0.5) ?? 0, Repair.Steady is { Stand: true }, Repair.Crop ?? 0.2, Lens);
        }

        private static ClipMoves Part(ClipMoves m, int first, int last)
        {
            int a = Math.Clamp(first - m.First, 0, m.Count - 1), n = Math.Clamp(last - first + 1, 1, m.Count - a);
            return new ClipMoves { First = m.First + a, To = m.To[a..(a + n)], Sure = m.Sure[a..(a + n)], Cut = m.Cut[a..(a + n)], Light = m.Light[a..(a + n)] };
        }

        /// <summary>What was worked out from the lines that were given; null when the bend was given as a number.</summary>
        public LensLines.Found? Lines { get; private set; }

        private Lens LensOf(LensBend lens)
        {
            if (lens.Lines is not { Count: > 0 } lines) return new(lens.Bend ?? 0);
            // Looked at a little smaller than full HD: edges are clean there, and grain is less.
            GreyPicture? grey = null;
            if (_clips.Get(Shot.Path, Math.Clamp((int)Math.Round((lens.At ?? Shot.From) * Facts.Rate), 0, int.MaxValue), Math.Min(Facts.Width, 1280)) is { } picture)
            {
                var px = new byte[picture.PixelWidth * picture.PixelHeight * 4];
                picture.CopyPixels(px, picture.PixelWidth * 4, 0);
                grey = GreyPicture.Of(px, picture.PixelWidth, picture.PixelHeight);
            }
            var found = LensLines.Of(lines.Select(l => (IReadOnlyList<(double, double)>)l.Select(p => (p[0] - 0.5, (p[1] - 0.5) * Height)).ToList()).ToList(), Height, grey);
            Lines = found;
            return new(found.Bend);
        }

        // -------------------------------------------------------------- light

        /// <summary>For each picture, what its bands are multiplied by so that the light no longer jumps; null when it stays.</summary>
        private float[][]? Lights(double strength)
        {
            if (strength <= 0) return null;
            var m = Moves;
            var made = Enumerable.Range(0, m.Count).Select(_ => new float[ClipMoves.Bands * 3]).ToArray();
            Parallel.For(0, ClipMoves.Bands * 3, k =>
            {
                var own = m.Light.Select(l => (double)l[k]).ToArray();
                var calm = ClipMoves.Smooth(own, Facts.Rate * 0.5, m.Cut);
                for (int i = 0; i < own.Length; i++) made[i][k] = (float)Math.Exp(Math.Clamp((calm[i] - own[i]) * strength, -0.9, 0.9));
            });
            return made;
        }

        /// <summary>
        /// For each row of a picture what blue, green and red are multiplied by so that its light is that of the pictures
        /// round it; null when it stays as it was filmed.
        /// </summary>
        /// <param name="calm">Fully, also where nobody asked for it: to look for something by its colours.</param>
        internal float[]? Evened(int number, int h, bool calm) =>
            (calm ? _calm : _even).Value is { } lights ? Rows(lights[Math.Clamp(number - Moves.First, 0, lights.Length - 1)], h) : null;

        /// <summary>How much the light jumps from picture to picture before it is made even (a spread; 0.1 is a tenth of the light).</summary>
        public double Flicker
        {
            get
            {
                var m = Moves;
                double sum = 0;
                for (int k = 0; k < ClipMoves.Bands * 3; k++)
                {
                    var own = m.Light.Select(l => (double)l[k]).ToArray();
                    var calm = ClipMoves.Smooth(own, Facts.Rate * 0.5, m.Cut);
                    sum += own.Zip(calm, (a, b) => (a - b) * (a - b)).Average();
                }
                return Math.Sqrt(sum / (ClipMoves.Bands * 3));
            }
        }

        /// <summary>For each row of a picture what blue, green and red are multiplied by: the bands, blending into one another.</summary>
        private static float[] Rows(float[] bands, int h)
        {
            var rows = new float[h * 3];
            for (int y = 0; y < h; y++)
            {
                double at = Math.Clamp((y + 0.5) * ClipMoves.Bands / h - 0.5, 0, ClipMoves.Bands - 1);
                int a = (int)at, b = Math.Min(ClipMoves.Bands - 1, a + 1);
                for (int c = 0; c < 3; c++) rows[y * 3 + c] = (float)(bands[a * 3 + c] + (bands[b * 3 + c] - bands[a * 3 + c]) * (at - a));
            }
            return rows;
        }

        // -------------------------------------------------------------- pictures

        private readonly object _gate = new();
        private readonly Dictionary<(int Number, int Width), Lazy<BitmapSource?>> _made = new();
        private readonly List<(int Number, int Width)> _order = new();
        private readonly Dictionary<(int Number, int Width), ClipClean.Frame> _frames = new();
        private readonly List<(int Number, int Width)> _frameOrder = new();
        private readonly ConcurrentDictionary<int, Lazy<ClipClean.Grain>> _grain = new();

        /// <summary>A picture put right, <paramref name="width"/> pixels wide; null when the clip cannot be read.</summary>
        public BitmapSource? Picture(int number, int width)
        {
            number = Math.Clamp(number, First, Last);
            Lazy<BitmapSource?> one;
            lock (_gate)
            {
                if (!_made.TryGetValue((number, width), out one!))
                {
                    _made[(number, width)] = one = new(() => Make(number, width));
                    _order.Add((number, width));
                    if (_order.Count > 8) { _made.Remove(_order[0]); _order.RemoveAt(0); }
                }
            }
            return one.Value;
        }

        /// <summary>The size the pictures are read at: larger than shown where they are shown larger, so that nothing gets soft.</summary>
        private int Read(int width) => Steady is { Zoom: > 1.01 } s ? Math.Min(Facts.Width, (int)Math.Ceiling(width * s.Zoom / 64) * 64) : width;

        private BitmapSource? Make(int number, int width)
        {
            int wide = Read(width);
            if (FrameOf(number, wide) is not { } frame) return null;
            var (px, w, h) = (frame.Pixels, frame.W, frame.H);
            bool fresh = false;
            if (Repair.Clean is { Value: > 0 } clean) (px, fresh) = (Clean(frame, number, wide, clean.Or(0.5)), true);
            if (_even.Value is { } even)
            {
                if (!fresh) px = (byte[])px.Clone();
                Scale(px, w, h, Rows(even[Math.Clamp(number - Moves.First, 0, even.Length - 1)], h));
                fresh = true;
            }
            if (Removed(wide) is { } removed)
            {
                if (!fresh) px = (byte[])px.Clone();
                removed.Paint(px, number, Moves, Repair.Clean is { Value: > 0 } ? null : GrainAt(wide));
                fresh = true;
            }
            if (Sky is { } sky)
            {
                if (!fresh) px = (byte[])px.Clone();
                sky.Paint(px, w, h, number, wide);
                fresh = true;
            }
            int outW = width, outH = Math.Max(2, (int)Math.Round(width * (double)h / w / 2) * 2);
            if (Steady is { } steady)
            {
                px = ClipPixels.Placed(px, w, h, outW, outH, (y, us, vs) =>
                {
                    double qy = (y + 0.5 - outH / 2.0) / outW;
                    for (int x = 0; x < outW; x++)
                    {
                        var (u, v) = steady.Filmed(number, (x + 0.5) / outW - 0.5, qy);
                        (us[x], vs[x]) = (u * w + w / 2.0, v * w + h / 2.0);
                    }
                });
                (w, h) = (outW, outH);
            }
            var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            made.Freeze();
            Tidy(px.LongLength * 6);
            return made;
        }

        private static long _used;
        /// <summary>
        /// Every step makes a whole picture anew. What is no longer needed is given back when a few hundred megabytes of it
        /// have come together; left alone, that would only happen at some gigabytes in full HD.
        /// </summary>
        private static void Tidy(long bytes)
        {
            if (Interlocked.Add(ref _used, bytes) < 500L << 20) return;
            Interlocked.Exchange(ref _used, 0);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
        }

        /// <summary>A picture as it was filmed; the last ones are kept, as each is asked for by its neighbours too.</summary>
        internal ClipClean.Frame? FrameOf(int number, int width)
        {
            lock (_frames) if (_frames.TryGetValue((number, width), out var kept)) return kept;
            if (_clips.Get(Shot.Path, number, width) is not { } picture) return null;
            var px = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(px, picture.PixelWidth * 4, 0);
            var made = new ClipClean.Frame(px, picture.PixelWidth, picture.PixelHeight);
            lock (_frames)
            {
                if (_frames.TryAdd((number, width), made)) _frameOrder.Add((number, width));
                int most = Math.Clamp((int)((160L << 20) / Math.Max(1, px.Length)), 6, 24);
                while (_frameOrder.Count > most) { _frames.Remove(_frameOrder[0]); _frameOrder.RemoveAt(0); }
            }
            return made;
        }

        private readonly ConcurrentDictionary<int, Lazy<ClipPaintOut?>> _removed = new();
        /// <summary>The things that are taken out, and what lies behind them; null when there are none.</summary>
        public ClipPaintOut? Removed(int width) => Repair.Remove is { Count: > 0 } ? _removed.GetOrAdd(width, _ => new(() => ClipPaintOut.Of(_clips, this, width))).Value : null;
        /// <summary>What was taken out of the pictures made so far; null before the first.</summary>
        public ClipPaintOut? Painted => _removed.Values.FirstOrDefault(v => v.IsValueCreated)?.Value;
        /// <summary>The grain that was measured for the pictures made so far; null before the first.</summary>
        public ClipClean.Grain? GrainSeen => _grain.Values.FirstOrDefault(v => v.IsValueCreated)?.Value;

        private byte[] Clean(ClipClean.Frame frame, int number, int width, double strength)
        {
            int reach = strength < 0.34 ? 1 : strength < 0.67 ? 2 : strength < 0.9 ? 3 : 4;
            var near = new List<ClipClean.Neighbour>();
            for (int d = 1; d <= reach; d++)
                foreach (int n in new[] { number - d, number + d })
                {
                    if (n < Moves.First || n > Moves.First + Moves.Count - 1 || Apart(number, n) || FrameOf(n, width) is not { } other) continue;
                    var (a, b) = (Moves.Light[number - Moves.First], Moves.Light[n - Moves.First]);
                    bool same = true;
                    var light = new float[a.Length];
                    for (int k = 0; k < light.Length; k++) { light[k] = MathF.Exp(Math.Clamp(a[k] - b[k], -0.4f, 0.4f)); same &= Math.Abs(light[k] - 1) < 0.004f; }
                    near.Add(new(other, Moves.Between(number, n), same ? null : Rows(light, frame.H)));
                }
            return near.Count == 0 ? frame.Pixels : ClipClean.Clean(frame, near, GrainAt(width), strength);
        }

        /// <summary>True when another shot starts between two pictures.</summary>
        internal bool Apart(int a, int b)
        {
            for (int i = Math.Min(a, b) + 1; i <= Math.Max(a, b); i++) if (Moves.Cut[Math.Clamp(i - Moves.First, 0, Moves.Count - 1)]) return true;
            return false;
        }

        /// <summary>How much grain the clip has at a size, measured at a few places in it.</summary>
        internal ClipClean.Grain GrainAt(int width) => _grain.GetOrAdd(width, _ => new(() =>
        {
            string key = string.Create(CultureInfo.InvariantCulture, $"grain|1|{Stamp}|{First}|{Last}|{width}");
            if (WorkedOut.Find(key) is { Length: 32 } bytes) return new(Enumerable.Range(0, 8).Select(k => BitConverter.ToSingle(bytes, k * 4)).ToArray());
            var found = new List<ClipClean.Grain>();
            using (var own = new ClipFrames())
                foreach (double part in new[] { 0.08, 0.3, 0.5, 0.7, 0.92 })
                {
                    int n = (int)(First + (Last - 1 - First) * part);
                    if (n < First || Apart(n, n + 1)) continue;
                    if (Pixels(own, n) is { } a && Pixels(own, n + 1) is { } b) found.Add(ClipClean.Measure(a.Px, b.Px, a.W, a.H, Moves.Between(n, n + 1)));
                }
            var made = found.Count == 0 ? new ClipClean.Grain(new float[8]) : ClipClean.Grain.Of(found);
            WorkedOut.Keep(key, made.Spread.SelectMany(BitConverter.GetBytes).ToArray());
            return made;

            (byte[] Px, int W, int H)? Pixels(ClipFrames from, int n)
            {
                if (from.Get(Shot.Path, n, width) is not { } p) return null;
                var px = new byte[p.PixelWidth * p.PixelHeight * 4];
                p.CopyPixels(px, p.PixelWidth * 4, 0);
                return (px, p.PixelWidth, p.PixelHeight);
            }
        })).Value;

        /// <summary>Multiplies each row's blue, green and red.</summary>
        private static unsafe void Scale(byte[] px, int w, int h, float[] rows) => Parallel.For(0, h, y =>
        {
            var tables = stackalloc byte[768];
            for (int c = 0; c < 3; c++) for (int v = 0; v < 256; v++) tables[c * 256 + v] = (byte)Math.Min(255, v * rows[y * 3 + c] + 0.5f);
            fixed (byte* row = &px[y * w * 4])
                for (byte* p = row, end = row + w * 4; p < end; p += 4) (p[0], p[1], p[2]) = (tables[p[0]], tables[256 + p[1]], tables[512 + p[2]]);
        });
    }
}
