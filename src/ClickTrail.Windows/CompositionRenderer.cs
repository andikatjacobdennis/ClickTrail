using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Draws the frames of a <see cref="VideoComposition"/> layer by layer on its own STA thread: the background, the
/// framed screen with its camera move, image overlays (boxes, highlights, spotlights, blur, arrows, ripples, the
/// pointer), screen overlays (text, call-outs, key badges, the caption bar), title and code cards, transitions, and
/// the brand and progress bar on top. Sizes are designed for 1080 lines and scaled to the canvas.
/// </summary>
public sealed partial class CompositionRenderer : IDisposable
{
    private readonly CompositionTimeline _timeline;
    private readonly IReadOnlyDictionary<int, string> _screenshots;
    private readonly IReadOnlyDictionary<int, PixelPoint?> _clicks;
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private readonly Dictionary<string, BitmapSource?> _images = new(StringComparer.OrdinalIgnoreCase);
    private FrameCanvas? _canvas, _sceneCanvas;
    private readonly bool _poster;
    /// <summary>How loud the voice is at each frame (0 to 1), so the presenter moves with it.</summary>
    private readonly float[]? _speech;
    /// <summary>How loud the music is at each frame (0 to 1), for elements that follow it.</summary>
    private readonly float[]? _music;
    private int _width, _height;

    private static readonly FontFamily Ui = new("Segoe UI");
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    private static readonly Typeface Regular = new(Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Bold = new(Ui, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Code = new(Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <param name="screenshots">Screenshot files by step number.</param>
    /// <param name="clicks">Where each step's click is in its screenshot (for zooms to the click).</param>
    /// <param name="poster">Draw cards larger, for a thumbnail.</param>
    /// <param name="looks">The composition's looks made ready once for every drawer (made here when not given).</param>
    public CompositionRenderer(CompositionTimeline timeline, IReadOnlyDictionary<int, string> screenshots, IReadOnlyDictionary<int, PixelPoint?> clicks,
        bool poster = false, float[]? speech = null, LookBook? looks = null, float[]? music = null)
    {
        _poster = poster;
        _speech = speech;
        _music = music;
        _timeline = timeline;
        _looks = looks ?? LookBook.Prepare(timeline.Composition);
        _screenshots = screenshots;
        _clicks = clicks;
        (_frameWidth, _frameHeight) = timeline.Composition.Size;
        // With a signer beside it, the picture is drawn at a smaller size of its own, then put in its place on the frame.
        _signer = poster ? null : SignerLayer.Of(timeline.Composition);
        _place = _signer?.Layout(_frameWidth, _frameHeight, 1).Picture ?? new FrameCell(0, 0, _frameWidth, _frameHeight);
        (_width, _height) = (_place.Width, _place.Height);
        SceneTicks = new long[timeline.Composition.Scenes.Count];
        SceneFrames = new int[timeline.Composition.Scenes.Count];
        _thread = StaThreads.Start(_work, "ClickTrail composition renderer");
    }

    /// <summary>Time spent on each scene's frames (stopwatch ticks), and how many of its frames were painted.</summary>
    internal readonly long[] SceneTicks;
    internal readonly int[] SceneFrames;

    public int Width => _frameWidth;
    public int Height => _frameHeight;

    /// <summary>
    /// The frame's pixels (premultiplied BGRA, top row first). Read them only: a frame that repeats the one before
    /// is the very same array.
    /// </summary>
    public Task<byte[]> RenderAsync(int frame)
    {
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryQueue(() =>
        {
            // Stopping: frames still queued are given up rather than drawn for nobody.
            if (_stopping) { tcs.SetCanceled(); return; }
            try
            {
                double time = frame / (double)_timeline.Composition.Canvas.Fps;
                // A frame described a moment ago is painted from the drawing kept then, not drawn again.
                Built? built = null;
                if (_kept.Remove(frame, out var kept)) (built, _keptBytes) = (kept.Built, _keptBytes - kept.Bytes);
                tcs.SetResult(Paint(built ?? Build(time, ReuseRepeats), time));
            }
            catch (Exception ex) { tcs.SetException(ex); }
        })) tcs.TrySetCanceled();
        return tcs.Task;
    }

    /// <summary>
    /// The frame's fingerprint, the same in every run for the same picture (its drawing, its pictures by their pixels,
    /// the look, and the frame number where grain or light leaks move), or null when it cannot be known exactly. The
    /// drawing is kept for <see cref="RenderAsync"/>, unless it holds large pictures of its own (a scene change drawn
    /// as pictures): that frame is drawn again when it is painted, so memory stays low.
    /// </summary>
    public Task<byte[]?> DescribeAsync(int frame)
    {
        var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryQueue(() =>
        {
            if (_stopping) { tcs.SetCanceled(); return; }
            try { tcs.SetResult(Describe(frame)); }
            catch (Exception ex) { tcs.SetException(ex); }
        })) tcs.TrySetCanceled();
        return tcs.Task;
    }

    /// <summary>
    /// Hands a job to the drawer's thread; false once it has been told to stop (a render cancelled while the encoder
    /// was still asking for frames): the frame is then cancelled, not failed.
    /// </summary>
    private bool TryQueue(Action job)
    {
        if (_stopping) return false;
        try { _work.Add(job); return true; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Lets go of drawings kept for frames <paramref name="from"/> to <paramref name="to"/> (not included): they will not be painted.</summary>
    public void Forget(int from, int to)
    {
        if (_stopping) return;
        try
        {
            _work.Add(() =>
            {
                foreach (var f in _kept.Keys.Where(f => f >= from && f < to).ToList())
                    if (_kept.Remove(f, out var kept)) _keptBytes -= kept.Bytes;
            });
        }
        catch (InvalidOperationException) { } // stopping
    }

    /// <summary>Drawings described and waiting to be painted, by frame.</summary>
    private readonly Dictionary<int, (Built Built, long Bytes)> _kept = new();

    /// <summary>Bytes of pictures made for kept drawings alone; kept below <see cref="KeepAtMost"/>.</summary>
    private long _keptBytes;

    /// <summary>
    /// The most memory a drawer gives to pictures of kept drawings: two frames' worth (see <see cref="FrameWorkers.For"/>).
    /// Past it, a described frame is drawn again when it is painted.
    /// </summary>
    private long KeepAtMost => 2L * _width * _height * 4;

    /// <summary>Pictures larger than this, made for one frame alone, are not kept with its drawing.</summary>
    private const long KeepPicturesUpTo = 4L << 20;

    private byte[]? Describe(int frame)
    {
        double time = frame / (double)C.Canvas.Fps;
        Built built;
        (_describing, _standIn) = (true, false);
        try { built = Build(time, wantKey: true); }
        finally { _describing = false; }
        byte[]? id = null;
        long fresh = 0;
        if (built.Key?.Fingerprint(ref fresh) is { } drawing)
        {
            var look = LookAt(time);

            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            hash.AppendData(drawing);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(look.Id + "|" + Moving(look, time)));
            if (_signer is not null) hash.AppendData(System.Text.Encoding.UTF8.GetBytes("|" + SignerAt(time)?.Name));
            id = hash.GetHashAndReset();
        }
        // A drawing with a stand-in for the presenter cannot be painted: that frame is drawn again when it is painted.
        if (!_standIn && fresh <= KeepPicturesUpTo && _keptBytes + fresh <= KeepAtMost)
        {
            if (_kept.Remove(frame, out var old)) _keptBytes -= old.Bytes;
            _kept[frame] = (built, fresh);
            _keptBytes += fresh;
        }
        return id;
    }

    /// <summary>
    /// For the tests: a frame's drawing as it is described and as it is painted. The two must be the same, or pieces kept
    /// from an earlier render would show the wrong picture.
    /// </summary>
    internal Task<(byte[]? Described, byte[]? Drawn)> BothAsync(int frame)
    {
        var tcs = new TaskCompletionSource<(byte[]?, byte[]?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryQueue(() =>
        {
            try
            {
                double time = frame / (double)C.Canvas.Fps;
                byte[]? Id(bool describing)
                {
                    (_describing, _standIn) = (describing, false);
                    long fresh = 0;
                    try { return Build(time, wantKey: true).Key?.Fingerprint(ref fresh); }
                    finally { _describing = false; }
                }
                tcs.SetResult((Id(true), Id(false)));
            }
            catch (Exception ex) { tcs.SetException(ex); }
        })) tcs.TrySetCanceled();
        return tcs.Task;
    }

    /// <summary>A frame's drawing, and its key when one was wanted (null when it cannot be compared exactly).</summary>
    private sealed record Built(DrawingVisual Visual, DrawingKey? Key);

    /// <summary>
    /// True while a frame is only being described: the 3D presenter, which takes most of the time of building a frame,
    /// is then not drawn. A stand-in takes its place, known by everything the presenter's picture is made from.
    /// </summary>
    private bool _describing;

    /// <summary>True when the frame just described used a stand-in for the presenter.</summary>
    private bool _standIn;

    private volatile bool _stopping;

    /// <summary>Asks the drawer to stop without waiting for it: frames not yet begun are given up.</summary>
    public void BeginStop()
    {
        _stopping = true;
        _work.CompleteAdding();
    }

    public void Dispose()
    {
        BeginStop();
        _thread.Join(TimeSpan.FromSeconds(5));
        _ownClips?.Dispose();
    }

    // ------------------------------------------------------------------ frame

    private VideoComposition C => _timeline.Composition;
    private Color Accent => ColourOf(C.Brand.Accent, Color.FromRgb(0xF5, 0xC2, 0x3D));

    internal byte[] Render(double time) => Paint(Build(time, ReuseRepeats), time);

    private Built Build(double time, bool wantKey)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        _shadowDrawn = null;
        _base = null;
        if (!_fontsRead) (_videoFonts, _fontsRead) = (VideoFonts.Load(C.Canvas.Fonts), true);
        _fonts = _videoFonts;
        _numbersNow = Numbers;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            var (scene, local) = _timeline.At(time);
            var s = C.Scenes[scene];
            _drift = DriftAt(time);
            // The presenter's pose decides some screen effects (a shake when something goes wrong).
            PresenterPose? pose = IsMascot ? Director.At(time) : null;
            bool shaking = pose is { Action: PresenterAction.Facepalm, ActionTime: < 0.5 } shake && shake.Face.Sweat > 0.3;
            double t = Math.Min(1, local / Math.Max(0.05, _timeline.TransitionLength(scene)));
            var into = C.TransitionInto(scene);
            bool changing = scene > 0 && into != TransitionKind.Cut && t < 1;
            // A fade or a slide is made from the two scenes each drawn whole on the background, as pictures.
            bool layered = changing && !shaking && (GridPictures && into is TransitionKind.Fade or TransitionKind.Slide or TransitionKind.Focus || SceneChanges.OfPixels(into));
            // Pictures line up with the frame's pixels only while nothing moves or scales the whole scene.
            _offGrid = !layered && (shaking || changing && into is TransitionKind.Slide or TransitionKind.Zoom) ? 1 : 0;
            if (layered)
            {
                int prev = scene - 1;
                double e = VideoPlan.Ease(t);
                if (SceneChanges.OfPixels(into))
                {
                    DrawExact(dc, Changed(prev, _timeline.Lengths[prev], scene, local, t), new Int32Rect(0, 0, _width, _height));
                }
                else if (into == TransitionKind.Fade)
                {
                    // Mixed pixel by pixel.
                    DrawExact(dc, Mixed(prev, _timeline.Lengths[prev], scene, local, e), new Int32Rect(0, 0, _width, _height));
                }
                else if (into == TransitionKind.Focus)
                {
                    // A focus pull: the old scene softens, the new one takes over at the softest moment and sharpens.
                    double soft = FocusBlur * Math.Sin(Math.PI * t);
                    double share = VideoPlan.Ease(Math.Clamp((t - 0.35) / 0.3, 0, 1));
                    DrawExact(dc, Mixed(prev, _timeline.Lengths[prev], scene, local, share, soft), new Int32Rect(0, 0, _width, _height));
                }
                else
                {
                    // Side by side, moved a whole pixel at a time: the background is the same all along each row, so
                    // it looks as if both scenes slide over it.
                    int dx = (int)Math.Round(_width * e);
                    DrawExact(dc, SceneStandIn(prev, _timeline.Lengths[prev]) ?? SceneBefore(prev, _timeline.Lengths[prev]).Picture, new Int32Rect(-dx, 0, _width, _height));
                    DrawExact(dc, SceneStandIn(scene, local) ?? Picture(ScenePixels(scene, local)), new Int32Rect(_width - dx, 0, _width, _height));
                }
            }
            else if (changing || shaking)
            {
                DrawBackground(dc);
            }
            else
            {
                DrawBase(dc, scene);
            }
            if (shaking) dc.PushTransform(new TranslateTransform(Math.Sin(time * 70) * 6 * U, Math.Cos(time * 55) * 3 * U));
            if (layered)
            {
                // Both scenes are already in the pictures drawn above.
            }
            else if (changing)
            {
                double e = VideoPlan.Ease(t);
                int prev = scene - 1;
                double prevLocal = _timeline.Lengths[prev];
                switch (into)
                {
                    case TransitionKind.Slide:
                        dc.PushTransform(new TranslateTransform(-_width * e, 0));
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        dc.PushTransform(new TranslateTransform(_width * (1 - e), 0));
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        break;
                    case TransitionKind.Zoom:
                        dc.PushOpacity(1 - e);
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        double k = 1.12 - 0.12 * e;
                        dc.PushTransform(new ScaleTransform(k, k, _width / 2.0, _height / 2.0));
                        dc.PushOpacity(e);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        dc.Pop();
                        break;
                    case TransitionKind.Duster:
                        DrawDusterChange(dc, prev, prevLocal, scene, local, t);
                        break;
                    case TransitionKind.Wipe:
                        // A band of the accent colour sweeps across: the new scene behind it, the old one ahead of it.
                        double band = _width * 0.12;
                        double x = -band + (_width + 2 * band) * e;
                        dc.PushClip(new RectangleGeometry(new Rect(Math.Max(0, x), 0, _width, _height)));
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Math.Max(0, x), _height)));
                        DrawBackground(dc);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(x - band / 2, 0, band / 2, _height));
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x80, Accent.R, Accent.G, Accent.B)), null, new Rect(x - band, 0, band / 2, _height));
                        break;
                    default:
                        DrawScene(dc, prev, prevLocal);
                        dc.PushOpacity(e);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        break;
                }
            }
            else
            {
                DrawScene(dc, scene, local);
            }
            if (shaking) dc.Pop();
            double presence = PresenterPresence(scene, local);
            if (presence > 0)
            {
                DrawPresenter(dc, s, time, local, pose, presence, scene);
                if (pose is { } effects && C.Presenter is { } pen) DrawEffects(dc, pen, effects, time);
            }
            DrawBrand(dc);
            if (C.Canvas.ShowsSign && !OpeningOrClosing(scene)) DrawSignpost(dc, time);
            if (C.Terms is { Count: > 0 }) DrawTerms(dc, time, scene);
            if (C.Canvas.Captions && C.Canvas.CaptionWords && !C.Canvas.EasyCaptions)
            {
                // With a J-cut or L-cut the words may be the next or the scene before's: their speaker is that scene's.
                if (_timeline.CaptionWordsAndSceneAt(time) is { } words) DrawWordCaption(dc, (words.Words, words.Spoken, words.SpokenFor), PresenterSpan(scene, CaptionOnTop(scene)), scene, words.Scene);
            }
            else if (C.Canvas.Captions && _timeline.CaptionPieceAt(time) is { } caption) DrawSubtitle(dc, caption.Text, PresenterSpan(scene, CaptionOnTop(scene)), scene, caption.Scene);
            // A vertical video gets none: video sites draw their own over the bottom of it.
            if (C.Canvas.ProgressBar && C.Canvas.Progress != ProgressStyle.Ring && _timeline.Duration > 0 && !Vertical) DrawProgress(dc, time);
            if (C.Canvas.SafeAreas && Guides) DrawSafeAreas(dc);
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Stages[0] += t0 - start;
        SceneTicks[_timeline.At(time).Scene] += t0 - start;
        if (KeepDrawing && VisualTreeHelper.GetDrawing(visual) is { } kept)
        {
            if (kept.CanFreeze) kept.Freeze();
            LastDrawing = _signer is null ? kept : OnFrame(kept);
        }
        var key = wantKey ? DrawingKey.Of(VisualTreeHelper.GetDrawing(visual)) : null;
        Stages[1] += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return new Built(visual, key);
    }

    private byte[] Paint(Built built, double time)
    {
        var (visual, key) = built;
        var look = LookAt(time);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        byte[] pixels;
        // A frame drawn from exactly the same instructions as the one before is the same picture: copy it.
        if (ReuseRepeats && key is not null && key.Equals(_lastKey) && _lastPixels is not null && look.SameStill(_lastLook))
        {
            // The same array again: frames handed out are only read, never changed.
            Reused++;
            pixels = _lastPixels;
        }
        else
        {
            pixels = (_canvas ??= new FrameCanvas(_width, _height)).Paint(visual, PaintInPlaces ? key : null);
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            Stages[2] += t2 - t1;
            // The next frame is made from these pixels: a look is put on a copy.
            if (look.Curves is not null || look.Table is not null || look.Vignette > 0) pixels = (byte[])pixels.Clone();
            // The look: colour first, then the vignette (both the same on every frame of a still scene, so kept with it).
            if (look.Curves is { } curves) _grader.Apply(pixels, curves);
            else if (look.Table is { } table) _grader.Apply(pixels, table);
            if (look.Vignette > 0) Finish.Vignette(pixels, look.Vignette);
            (_lastKey, _lastPixels, _lastLook) = key is null ? (null, null, default) : (key, pixels, look);
            Stages[3] += System.Diagnostics.Stopwatch.GetTimestamp() - t2;
        }
        // Grain and light leaks move on every frame: a new frame each time, over the still picture.
        if (FrameFinish.Moves(look.Grain, look.Leaks))
        {
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            pixels = Finish.Moving(pixels, time, GrainAt(time), look.Grain, look.Leaks);
            Stages[3] += System.Diagnostics.Stopwatch.GetTimestamp() - t3;
        }
        if (_signer is not null) pixels = Beside(pixels, time);
        int scene = _timeline.At(time).Scene;
        SceneTicks[scene] += System.Diagnostics.Stopwatch.GetTimestamp() - t1;
        SceneFrames[scene]++;
        return pixels;
    }

    // ------------------------------------------------------------------ the look

    /// <summary>Which of the grain's pictures a frame gets: counted from its scene's start, so a scene looks the same wherever it stands.</summary>
    private int GrainAt(double time) => (int)Math.Round(_timeline.At(time).Local * C.Canvas.Fps);

    /// <summary>What a frame's grain and light leaks depend on: light leaks wander through the whole video, grain starts again with each scene.</summary>
    private string Moving(FrameLook look, double time) =>
        !FrameFinish.Moves(look.Grain, look.Leaks) ? "still"
        : look.Leaks > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{time:R}|{GrainAt(time)}")
        : GrainAt(time).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private readonly LookBook _looks;
    private readonly FrameGrader _grader = new();
    private FrameFinish? _finish;
    private FrameFinish Finish => _finish ??= new FrameFinish(_width, _height);
    private FrameLook _lastLook;
    private ColourLut? _blend;
    private readonly Dictionary<int, ColourLut> _identity = new();
    private readonly Dictionary<(ColourLut, int), ColourLut> _resized = new();

    /// <summary>
    /// What the look does to one frame: its colour (curves, or a table and the table's version), and the finishing touches.
    /// </summary>
    private readonly record struct FrameLook(ColourLut? Table, int Version, double Vignette, double Grain, double Leaks, ToneCurves? Curves = null, string Id = "")
    {
        /// <summary>True when a still frame drawn under <paramref name="other"/> looks the same under this.</summary>
        public bool SameStill(FrameLook other) =>
            ReferenceEquals(Table, other.Table) && ReferenceEquals(Curves, other.Curves) && Version == other.Version && Vignette == other.Vignette;
    }

    /// <summary>
    /// The look at <paramref name="time"/>: the scene's own or the video's; across a transition into a scene with
    /// another look, part way from the one before to the new one.
    /// </summary>
    private FrameLook LookAt(double time)
    {
        var (scene, local) = _timeline.At(time);
        var now = _looks.LookOf(scene);
        var s = C.Scenes[scene];
        double t = Math.Min(1, local / Math.Max(0.05, _timeline.TransitionLength(scene)));
        if (scene > 0 && C.TransitionInto(scene) != TransitionKind.Cut && t < 1 && _looks.LookOf(scene - 1) is var before && !ReferenceEquals(before, now))
        {
            double e = VideoPlan.Ease(t);
            ColourLut? from = _looks.TableOf(before), to = _looks.TableOf(now), table = null;
            if (from is not null || to is not null)
            {
                int size = Math.Max(from?.Size ?? 0, to?.Size ?? 0);
                from = SizedTo(from, size);
                to = SizedTo(to, size);
                if (_blend?.Size != size) _blend = from.Blank();
                _blend.BlendOf(from, to, e);
                table = _blend;
            }
            double Mix(double a, double b) => a + (b - a) * e;
            return new FrameLook(table, table?.Version ?? 0, Mix(before?.Vignette ?? 0, now?.Vignette ?? 0),
                Mix(before?.Grain ?? 0, now?.Grain ?? 0), Mix(before?.LightLeaks ?? 0, now?.LightLeaks ?? 0),
                Id: _looks.IdOf(before) + ">" + _looks.IdOf(now) + "@" + e.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        // Within one look: its curves when it has no look file (quicker, and exact), otherwise its table.
        var curves = _looks.CurvesOf(now);
        var own = curves is null ? _looks.TableOf(now) : null;
        return new FrameLook(own, own?.Version ?? 0, now?.Vignette ?? 0, now?.Grain ?? 0, now?.LightLeaks ?? 0, curves, _looks.IdOf(now));
    }

    /// <summary>A table of the given size that does what <paramref name="table"/> does (no change for none), made once.</summary>
    private ColourLut SizedTo(ColourLut? table, int size)
    {
        if (table is null) return _identity.TryGetValue(size, out var plain) ? plain : _identity[size] = ColourLut.Identity(size);
        if (table.Size == size) return table;
        if (!_resized.TryGetValue((table, size), out var resized)) _resized[(table, size)] = resized = ColourLut.Build(size, table.Apply);
        return resized;
    }

    /// <summary>The fix for scene <paramref name="index"/>'s screenshot or picture: its own, or the video's.</summary>
    private PictureFix? FixOf(Scene s) => s.Fix ?? C.Fix;

    /// <summary>The fix of the scene being drawn (a screen after a click is fixed as the screen before it is).</summary>
    private PictureFix? _drawingFix;

    /// <summary>Draw the safe-area guides when the composition asks for them (off while the text is being checked).</summary>
    internal bool Guides { get; set; } = true;

    /// <summary>
    /// The guides for a check render: a dashed line 5% in from each edge (titles inside it are safe on every screen)
    /// and, on vertical videos, the parts video sites cover with their own buttons and text, tinted red.
    /// </summary>
    private void DrawSafeAreas(DrawingContext dc)
    {
        foreach (var c in SafeAreas.Covered(_width, _height))
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0xEF, 0x44, 0x44)), new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), 2 * U),
                new Rect(c.X, c.Y, c.Width, c.Height));
        var t = SafeAreas.Title(_width, _height);
        // Whole pixels wide and on the pixel grid, so the line is crisp: it covers the pixels from the guide inwards.
        double line = Math.Max(1, Math.Round(2 * U)), x0 = Math.Round(t.X), y0 = Math.Round(t.Y), x1 = Math.Round(t.X + t.Width), y1 = Math.Round(t.Y + t.Height);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15)), line) { DashStyle = new DashStyle(new double[] { 6, 4 }, 0) };
        dc.DrawRectangle(null, pen, new Rect(x0 + line / 2, y0 + line / 2, x1 - x0 - line, y1 - y0 - line));
    }

    /// <summary>Keep each frame's drawing in <see cref="LastDrawing"/>, to see what it is made of.</summary>
    internal bool KeepDrawing { get; set; }
    internal DrawingGroup? LastDrawing { get; private set; }

    /// <summary>Time spent (stopwatch ticks) building the drawing, keying it, drawing pixels, and copying them.</summary>
    internal readonly long[] Stages = new long[4];

    private DrawingKey? _lastKey;
    private byte[]? _lastPixels;

    /// <summary>Copy a frame that repeats the one before instead of drawing it again (on unless a test turns it off).</summary>
    internal bool ReuseRepeats { get; set; } = true;

    /// <summary>
    /// Paint only the places where a frame differs from the one before (on unless a test turns it off).
    /// </summary>
    internal bool PaintInPlaces { get; set; } = true;

    /// <summary>How many frames were painted only in the places that differ from the frame before.</summary>
    internal int InPlaces => _canvas?.InPlaces ?? 0;
    internal List<Int32Rect>? LastPlaces => _canvas?.LastPlaces;

    /// <summary>How many frames were copied from the frame before.</summary>
    internal int Reused { get; private set; }

    private void DrawBackground(DrawingContext dc)
    {
        if (C.Canvas.Transparent) return;
        var top = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        Brush brush = C.Canvas.Background2 is { } b2 && Colour.Parse(b2) is not null
            ? new LinearGradientBrush(top, ColourOf(b2, top), 90)
            : new SolidColorBrush(top);
        dc.DrawRectangle(brush, null, new Rect(0, 0, _width, _height));
        if (C.Canvas.Backdrop == Backdrop.Mesh) DrawMesh(dc);
        else if (C.Canvas.Backdrop == Backdrop.Dots) DrawDots(dc);
        else if (C.Canvas.Backdrop == Backdrop.Stage) DrawStage(dc);
    }

    private void DrawScene(DrawingContext dc, int index, double local)
    {
        var s = C.Scenes[index];
        // A code window or a console is the first thing drawn on its base: its shadow is made with it.
        (_under, _base) = (s.Kind == SceneKind.Terminal || s.Kind == SceneKind.Code && s.Wrong is null ? _base : null, null);
        _pointerTip = null;
        _codeZoom = 0;
        LastCodeScale = 1;
        _drawingFix = FixOf(s);
        // The scene's action runs on its own clock when it is frozen or sped up; the scene's caption keeps the viewer's time.
        double seen = _seenNow = local;
        local = _timeline.ActionTime(index, seen);
        _actionRate = _timeline.Clocks[index]?.Rate(seen) ?? 1;
        _screenMap = null;
        _sceneView = Matrix.Identity;
        if (_timeline.Elements(index) is { } plan) DrawLayeredScene(dc, index, s, local, seen, plan);
        else DrawContent(dc, index, s, local);
        DrawShortcuts(dc, index, s, local);
        DrawCountdowns(dc, index, s, seen);
        if (s.Source is { Length: > 0 } source) DrawSource(dc, index, s, source, seen);
        if (s.Caption is { Length: > 0 } caption && s.Kind != SceneKind.Card)
        {
            double a = Math.Clamp(seen / 0.3, 0, 1) * Math.Clamp((_timeline.Lengths[index] - seen) / 0.3, 0, 1);
            dc.PushOpacity(a);
            DrawCaption(dc, caption);
            dc.Pop();
        }
        if (_timeline.Clocks[index] is { } clock) DrawClockMarks(dc, index, clock, seen);
        if (TagOf(index) is { } tag) DrawSceneLabel(dc, index, tag, seen);
    }

    private VideoFonts? _videoFonts;
    private bool _fontsRead;

    /// <summary>The ways a card is drawn.</summary>
    private enum CardForm { OnlyElements, ViewerQuestion, PauseAndTry, Quiz, Behind, Chapter, Columns, EndScreen, Plain }

    /// <summary>
    /// How a card is drawn. Its layout alone does not say: a question with choices looks the same in every layout, and
    /// points need a column of their own, so a card with points is drawn in columns on any layout but the end screen (the
    /// recap card is one), with the full width when it has no picture.
    /// </summary>
    private CardForm FormOf(Scene s) =>
        string.IsNullOrWhiteSpace(s.Title) && string.IsNullOrWhiteSpace(s.Subtitle) && s.Points.Count == 0 && s.Choices is not { Count: > 0 } && s.Asked is null && !s.Try && s.Layout is not (CardLayout.EndScreen or CardLayout.Picture)
            ? CardForm.OnlyElements
        : s.Asked is not null ? CardForm.ViewerQuestion
        : s.Try ? CardForm.PauseAndTry
        : s.Choices is { Count: > 0 } ? CardForm.Quiz
        : s.Layout == CardLayout.Behind ? CardForm.Behind
        : s.Layout == CardLayout.Chapter && s.Points.Count == 0 ? CardForm.Chapter
        : (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Picture || s.Points.Count > 0 && s.Layout != CardLayout.EndScreen ? CardForm.Columns
        // Vertical videos get no end screen on video sites: a closing card is drawn plainly there.
        : s.Layout == CardLayout.EndScreen && !Vertical ? CardForm.EndScreen
        : CardForm.Plain;

    private void DrawCardScene(DrawingContext dc, int index, Scene s, double local)
    {
        switch (FormOf(s))
        {
            case CardForm.OnlyElements: break;
            case CardForm.ViewerQuestion: DrawViewerQuestion(dc, s, local); break;
            case CardForm.PauseAndTry: DrawPauseAndTry(dc, index, s, local); break;
            case CardForm.Quiz: DrawQuiz(dc, index, s, local); break;
            case CardForm.Behind: DrawBehindCard(dc, s, local); break;
            case CardForm.Chapter: DrawChapterCard(dc, index, s, local); break;
            case CardForm.Columns:
                DrawPictureCard(dc, index, s, local);
                if (index == OpeningCard) DrawOpeningFacts(dc, s, local);
                break;
            case CardForm.EndScreen: DrawEndScreen(dc, s, local); break;
            default:
                DrawCard(dc, s, local);
                if (index == OpeningCard) DrawOpeningFacts(dc, s, local);
                break;
        }
    }

    /// <summary>What the scene's kind shows, with the pictures, smoke and text laid over it.</summary>
    private void DrawContent(DrawingContext dc, int index, Scene s, double local)
    {
        switch (s.Kind)
        {
            case SceneKind.Card:
                DrawCardScene(dc, index, s, local);
                break;
            case SceneKind.Code when s.Wrong is not null:
                DrawWrongAndRight(dc, index, s, local);
                break;
            case SceneKind.Code:
                DrawCode(dc, index, s, local);
                break;
            case SceneKind.Structure:
                DrawStructure(dc, index, s, local);
                break;
            case SceneKind.Chart when string.Equals(s.Chart?.Style, "sketch", StringComparison.OrdinalIgnoreCase):
                DrawSketched(dc, into => DrawChart(into, index, s, local));
                break;
            case SceneKind.Chart:
                DrawChart(dc, index, s, local);
                break;
            case SceneKind.Plot:
                DrawPlot(dc, index, s, local);
                break;
            case SceneKind.Game:
                DrawGame(dc, index, s, local);
                break;
            case SceneKind.Stage:
                DrawStage(dc, index, s, local);
                break;
            case SceneKind.Layers:
                DrawLayers(dc, index, s, local);
                break;
            case SceneKind.Flow:
                DrawFlow(dc, index, s, local);
                break;
            case SceneKind.Diagram:
                DrawDiagram(dc, index, s, local);
                break;
            case SceneKind.Terminal:
                DrawTerminal(dc, index, s, local);
                break;
            case SceneKind.Memory:
                DrawMemory(dc, index, s, local);
                break;
            case SceneKind.Math:
                DrawMath(dc, index, s, local);
                break;
            case SceneKind.Footage when FootageAt(index, local) is { } film:
                DrawScreen(dc, index, s, film.Picture, local, film);
                break;
            case SceneKind.Footage:
                DrawCard(dc, new Scene { Title = s.Caption ?? s.Title ?? "", Subtitle = s.Subtitle }, local);
                break;
            case var kind when SceneFamilies.Of(kind) is not null:
                DrawFamily(dc, index, s, local);
                break;
            default:
                var image = s.Kind == SceneKind.Step
                    ? (s.Step is { } n && _screenshots.TryGetValue(n, out var path) ? Image(path, fix: FixOf(s)) : null)
                    : Image(s.Image, fix: FixOf(s));
                if (image is null) DrawCard(dc, new Scene { Title = s.Caption ?? s.Title ?? "", Subtitle = s.Subtitle }, local);
                else DrawScreen(dc, index, s, image, local);
                break;
        }
        if (_part == 1) return;   // what stands behind the subject comes next
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Image))
        {
            var (moved, state) = _timeline.Moved(o, local);
            Turned(dc, state, new Point(_width * (moved.X ?? 0.5), _height * (moved.Y ?? 0.5)), () => DrawPicture(dc, index, moved, local));
        }
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Smoke)) DrawSmokeOverlay(dc, index, _timeline.Moved(o, local).Overlay, local);
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Text))
        {
            double a = _timeline.OverlayOpacity(index, o, local);
            if (a <= 0) continue;
            var (moved, state) = _timeline.Moved(o, local);
            var at = TextPoint(moved);
            dc.PushOpacity(a);
            Turned(dc, state, at ?? new Point(_width / 2.0, _height / 2.0), () => DrawBanner(dc, moved, at, local));
            dc.Pop();
        }
    }

    /// <summary>
    /// Where the middle of a text overlay is: a pixel of the screenshot, which follows the camera, or a share of the frame
    /// in a scene that has none. Null when it sits at its "place".
    /// </summary>
    private Point? TextPoint(Overlay o)
    {
        if (o is not { X: { } x, Y: { } y }) return null;
        if (_screenMap is { } map) return map(x, y);
        return ContentChecks.IsShare(x) && ContentChecks.IsShare(y) ? new Point(_width * x, _height * y) : null;
    }

    /// <summary>Draws an overlay with the size, turn and strength its moves give it, about a point.</summary>
    private static void Turned(DrawingContext dc, MotionState? state, Point about, Action draw)
    {
        if (state is not { } s || s.Scale == 1 && s.ScaleX == 1 && s.ScaleY == 1 && s.Rotation == 0 && s.Opacity >= 1) { draw(); return; }
        var m = Matrix.Identity;
        m.ScaleAt(Math.Max(1e-3, s.Scale * s.ScaleX), Math.Max(1e-3, s.Scale * s.ScaleY), about.X, about.Y);
        m.RotateAt(s.Rotation, about.X, about.Y);
        dc.PushTransform(new MatrixTransform(m));
        dc.PushOpacity(Math.Clamp(s.Opacity, 0, 1));
        draw();
        dc.Pop();
        dc.Pop();
    }

    /// <summary>
    /// A scene's tag: null when it has none, and when the chapter's sign, which is above it, says the same words. A scene
    /// with a close-up of code keeps it, because the sign makes way there.
    /// </summary>
    private string? TagOf(int scene) => C.Scenes[scene].Label is { Length: > 0 } tag
        && !(C.Canvas.ShowsSign && !OpeningOrClosing(scene) && _timeline.ChapterAt(_timeline.Starts[scene])?.Label == tag
             && _timeline.Lesson(scene)?.Focus.Any(f => f.Zoom) != true) ? tag : null;

    /// <summary>A small tag at the top left while a clip plays: "Coming up" on a cold open, the chapter in a teaser.</summary>
    private void DrawSceneLabel(DrawingContext dc, int index, string label, double seen)
    {
        double a = Math.Clamp(seen / 0.25, 0, 1) * Math.Clamp((_timeline.Lengths[index] - seen) / 0.25, 0, 1);
        if (a <= 0) return;
        var t = Text(label, 28 * U, Brushes.White, SemiBold, _width * 0.5, 1);
        double pad = 16 * U, dot = 10 * U;
        var box = new Rect(40 * U, TopLeftFrom(_timeline.Starts[index] + seen, index, TopMargin(36 * U)), pad + dot + 10 * U + t.Width + pad, t.Height + pad);
        box.Offset(BesidePresenter(index, box));
        dc.PushOpacity(a);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, box, box.Height / 2, box.Height / 2);
        dc.DrawEllipse(new SolidColorBrush(Accent), null, new Point(box.X + pad + dot / 2, box.Y + box.Height / 2), dot / 2, dot / 2);
        Put(dc, t, new Point(box.X + pad + dot + 10 * U, box.Y + pad / 2));
        dc.Pop();
    }

    /// <summary>Where a screenshot pixel is in the frame, for the screen scene being drawn (null for other scenes).</summary>
    private Func<double, double, Point>? _screenMap;
    /// <summary>The scene's own camera at the moment drawn last: from a place in the scene to its place in the frame.</summary>
    private Matrix _sceneView = Matrix.Identity;
    /// <summary>How fast the scene being drawn plays its action (0 frozen, 4 four times faster): a moving hand blurs by as much.</summary>
    private double _actionRate = 1;

    /// <summary>
    /// A freeze: a soft flash as the picture stops, the picture dimmed a little, a pause mark, and the call-out
    /// pointing at its place on the screen. A speed-up: a small badge with how much faster it plays.
    /// </summary>
    private void DrawClockMarks(DrawingContext dc, int index, SceneClock clock, double seen)
    {
        var whole = new Rect(0, 0, _width, _height);
        if (clock.FrozenAt(seen) is var (freeze, since))
        {
            double a = Math.Clamp(since / 0.25, 0, 1) * Math.Clamp((freeze.Seconds - since) / 0.25, 0, 1);
            if (since < 0.2) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(80 * (1 - since / 0.2)), 255, 255, 255)), null, whole);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(56 * a), 0, 0, 0)), null, whole);
            dc.PushOpacity(a);
            // Two bars, as on a paused player.
            double bar = 9 * U, tall = 30 * U, x = SafeRight - 70 * U, y = TopRightFrom(index, new Rect(x - 16 * U, TopMargin(40 * U), bar * 2 + 41 * U, tall));
            var pill = new Rect(x - 16 * U, y - 12 * U, bar * 2 + 9 * U + 32 * U, tall + 24 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, pill, 12 * U, 12 * U);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(x, y, bar, tall), 2 * U, 2 * U);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(x + bar + 9 * U, y, bar, tall), 2 * U, 2 * U);
            if (freeze.Text is { Length: > 0 } text)
            {
                if (freeze.X is { } fx && freeze.Y is { } fy && _screenMap is { } map) DrawCallout(dc, map(fx, fy), text, Accent);
                else DrawBanner(dc, new Overlay { Type = OverlayType.Text, Text = text, Place = TextPlace.Bottom }, null);
            }
            dc.Pop();
        }
        else if (clock.SpeedUpAt(seen) is { Badge: true } up)
        {
            // The badge comes in with the speed and goes with it.
            double a = Math.Clamp((clock.Rate(seen) - 1) / Math.Max(0.1, up.Rate - 1) * 2, 0, 1);
            if (a <= 0.02) return;
            var t = Text(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{up.Rate:0.#}×"), 34 * U, Brushes.White, Bold, _width * 0.2, 1);
            double tri = 16 * U, pad = 16 * U;
            double w = pad + t.Width + 10 * U + tri * 2 + pad, h = t.Height + pad;
            double left = SafeRight - w - 40 * U;
            var box = new Rect(left, TopRightFrom(index, new Rect(left, TopMargin(36 * U), w, h)), w, h);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, box, h / 2, h / 2);
            Put(dc, t, new Point(box.X + pad, box.Y + pad / 2));
            // Two arrowheads: fast forward.
            double ax = box.X + pad + t.Width + 10 * U, cy = box.Y + h / 2;
            var arrows = new StreamGeometry();
            using (var g = arrows.Open())
                for (int k = 0; k < 2; k++)
                {
                    double x0 = ax + k * tri;
                    g.BeginFigure(new Point(x0, cy - tri * 0.7), true, true);
                    g.LineTo(new Point(x0 + tri, cy), true, false);
                    g.LineTo(new Point(x0, cy + tri * 0.7), true, false);
                }
            arrows.Freeze();
            dc.DrawGeometry(new SolidColorBrush(Accent), null, arrows);
            dc.Pop();
        }
    }

    /// <summary>A picture placed in shares of the frame: it pops in with a little overshoot, floats gently, and fades out.</summary>
    private void DrawPicture(DrawingContext dc, int index, Overlay o, double local)
    {
        double a = _timeline.OverlayOpacity(index, o, local);
        if (a <= 0 || Image(o.Image) is not { } picture) return;
        double pop = Math.Clamp((local - o.Start) / 0.45, 0, 1);
        double scale = pop < 1 ? 0.6 + 0.4 * (1 + 2.2 * Math.Pow(pop - 1, 3) + 1.2 * Math.Pow(pop - 1, 2)) : 1; // ease-out with overshoot
        double w = _width * (o.Width ?? 0.2);
        double h = o.Height is > 0 and <= 1 ? _height * o.Height.Value : w * picture.PixelHeight / Math.Max(1, picture.PixelWidth);
        double cx = _width * (o.X ?? 0.5), cy = _height * (o.Y ?? 0.5) + Math.Sin((local - o.Start) * 1.8) * 6 * U;
        dc.PushOpacity(a);
        dc.PushTransform(new ScaleTransform(scale, scale, cx, cy));
        dc.DrawImage(picture, new Rect(cx - w / 2, cy - h / 2, w, h));
        dc.Pop();
        dc.Pop();
    }

    /// <summary>
    /// How much of the presenter is in the picture (0 to 1): it pops in when a scene it belongs to begins after one
    /// without it, and shrinks away before a scene without it.
    /// </summary>
    private double PresenterPresence(int index, double local)
    {
        if (C.Presenter is null || !PresenterDirector.Shows(C, C.Scenes[index])) return 0;
        double length = _timeline.Lengths[index];
        bool before = index > 0 && PresenterDirector.Shows(C, C.Scenes[index - 1]);
        bool after = index < C.Scenes.Count - 1 && PresenterDirector.Shows(C, C.Scenes[index + 1]);
        double enter = before ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.5, 0, 1));
        double leave = after ? 1 : VideoPlan.Ease(Math.Clamp((length - local) / 0.4, 0, 1));
        return Math.Min(enter, leave);
    }

    /// <summary>
    /// How a presenter that is a picture moves: how high it hops on a new scene, bounces with the voice and breathes (in
    /// units of the layout), how far it leans while it listens and how much more while it speaks (in degrees), and how
    /// much it stretches.
    /// </summary>
    private const double PictureHop = 16, PictureBounce = 9, PictureBreath = 2.5, PictureLean = 2, PictureSpokenLean = 4, PictureStretch = 0.04;

    /// <summary>
    /// The presenter character, animated: it pops in at the start, hops when a new scene begins, bounces in a
    /// syllable-like rhythm and tilts while the voice speaks, and breathes and sways gently while it listens. Its
    /// shadow shrinks as it rises.
    /// </summary>
    private void DrawPresenter(DrawingContext dc, Scene scene, double time, double local, PresenterPose? pose, double presence, int index)
    {
        if (C.Presenter is not { } p) return;
        int frame = (int)(time * C.Canvas.Fps);
        double speaking = _speech is { Length: > 0 } s ? s[Math.Clamp(frame, 0, s.Length - 1)] : 0;
        if (p.IsMascot)
        {
            DrawMascot(dc, p, time, local, speaking, pose ?? default, presence, MouthShapeAt(index, local));
            return;
        }
        if (Image(p.Image, fix: p.Fix) is not { } picture) return;
        double h = PresenterHeight(p), w = h * picture.PixelWidth / Math.Max(1, picture.PixelHeight);
        var corner = PresenterCorner(p);

        double entrance = (time < 0.6 ? VideoPlan.Ease(time / 0.6) : 1) * presence;          // pops in at the start
        double hop = local < 0.45 && time > 0.6 ? Math.Sin(Math.PI * local / 0.45) * PictureHop * U : 0; // a little hop on each new scene
        double talk = speaking * Math.Abs(Math.Sin(time * 9.5)) * PictureBounce * U;            // bounces with the syllables
        double breathe = Math.Sin(time * 2.1) * PictureBreath * U;
        double lift = hop + talk + breathe;
        double tilt = Math.Sin(time * 1.3) * PictureLean + speaking * Math.Sin(time * 6.5) * PictureSpokenLean;
        double squash = 1 + speaking * PictureStretch * Math.Sin(time * 9.5);

        double margin = 26 * U;
        double x = corner is Corner.BottomLeft or Corner.TopLeft ? margin : _width - w - margin, y = PresenterTop(p);
        var feet = new Point(x + w / 2, y + h);
        double shadow = Math.Clamp(1 - lift / (40 * U), 0.6, 1);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(0x55 * entrance), 0, 0, 0)), null, new Point(feet.X, feet.Y - 2 * U), w * 0.3 * shadow, 6 * U * shadow);
        dc.PushTransform(new ScaleTransform(entrance * (2 - squash), entrance * squash, feet.X, feet.Y));
        dc.PushTransform(new RotateTransform(tilt, feet.X, feet.Y));
        dc.DrawImage(picture, new Rect(x, y - lift, w, h));
        dc.Pop();
        dc.Pop();
    }

    private readonly Dictionary<int, (double Left, double Right)?> _presenterSpans = new();

    /// <summary>
    /// Where across the frame the presenter stands at any moment of a scene (it may walk), when it stands at the
    /// bottom: the captions keep clear of it. The same for the whole scene, so captions do not slide as it walks.
    /// </summary>
    /// <param name="top">When it stands at the top instead.</param>
    private (double Left, double Right)? PresenterSpan(int index, bool top = false)
    {
        if (C.Presenter is not { } p || (PresenterCorner(p) is Corner.TopLeft or Corner.TopRight) != top) return null;
        if (_presenterSpans.TryGetValue(index, out var known)) return known;
        (double Left, double Right)? span = null;
        if (PresenterDirector.Shows(C, C.Scenes[index]))
        {
            double h = PresenterHeight(p);
            if (IsMascot)
            {
                double start = _timeline.Starts[index], end = start + _timeline.Lengths[index];
                var xs = new List<double> { Director.At(start).X };
                xs.AddRange(Director.Cues.Where(c => c.At >= start && c.At < end && c.Cue.X is not null).Select(c => c.Cue.X!.Value));
                double reach = h * MascotReach;
                span = (Math.Max(0, xs.Min(x => MascotCentre(p, x)) - reach), Math.Min(_width, xs.Max(x => MascotCentre(p, x)) + reach));
            }
            else if (Image(p.Image, fix: p.Fix) is { } picture)
            {
                double w = h * picture.PixelWidth / Math.Max(1, picture.PixelHeight), margin = 26 * U;
                span = PresenterCorner(p) is Corner.BottomLeft or Corner.TopLeft ? (margin, margin + w) : (_width - w - margin, _width - margin);
            }
        }
        _presenterSpans[index] = span;
        return span;
    }

    private Mascot3D? _mascot;
    private readonly Dictionary<int, List<(double At, string Shape)>> _presenterMouths = new();

    /// <summary>
    /// The presenter's mouth shape at a moment of a scene, from the sounds of the words being said (closed lips for m,
    /// b and p); null when the scene's words have no times, and the mouth opens with the loudness of the voice instead.
    /// </summary>
    private string? MouthShapeAt(int index, double local)
    {
        if (!_presenterMouths.TryGetValue(index, out var shapes))
        {
            var words = _timeline.NarrationWords(index);
            _presenterMouths[index] = shapes = words.Count == 0 ? new() : Characters.MouthShapes(words);
        }
        if (shapes.Count == 0) return null;
        string shape = "rest";
        foreach (var (at, s) in shapes)
        {
            if (at > local) break;
            shape = s;
        }
        return shape;
    }
    private PresenterDirector? _director;
    private PresenterDirector Director => _director ??= new PresenterDirector(_timeline, C.Presenter is { } p ? PresenterCorner(p) : null);
    private bool IsMascot => C.Presenter?.IsMascot == true;

    /// <summary>How far the 3D presenter reaches to each side with its arms out, as a share of its height.</summary>
    private const double MascotReach = 0.34;

    /// <summary>The middle of the 3D presenter across the frame, for a place of its director: a large one stands further in, so that all of it is in the picture.</summary>
    private double MascotCentre(PresenterLayer p, double place)
    {
        double half = PresenterHeight(p) / 2;
        return Math.Clamp(place > 0 ? place * _width : 18 * U + half, half, _width - half);
    }

    /// <summary>
    /// The top of the presenter. The name and the logo keep their place in a corner, and a presenter in the same corner
    /// stands above them, or under them at the top of the frame: beside them, a wide name would be in its way, and a small
    /// 3D presenter would put its hand on the first letters. At the top left it stands under the chapter's sign too, in the
    /// whole video: it does not jump where no sign shows.
    /// </summary>
    private double PresenterTop(PresenterLayer p)
    {
        if (_presenterTop is { } known) return known;
        double h = PresenterHeight(p), margin = (p.IsMascot ? 18 : 26) * U;
        var corner = PresenterCorner(p);
        bool top = corner is Corner.TopLeft or Corner.TopRight;
        double y = top ? TopMargin(margin) : SafeBottom - h - margin - (p.IsMascot ? 6 : 12) * U;
        var (above, below) = PresenterRoom(p);
        foreach (var there in BrandIn(corner)) y = top ? Math.Max(y, there.Bottom + 6 * U + above) : Math.Min(y, there.Top - h - below);
        if (corner == Corner.TopLeft && SignBottom() is { } sign) y = Math.Max(y, sign + 6 * U + above);
        _presenterTop = y;
        return y;
    }

    private double? _presenterTop;

    /// <summary>
    /// The room that a presenter who is a picture takes above its place and below it: it hops, bounces, leans and has a
    /// shadow. The 3D presenter does all that inside its own picture.
    /// </summary>
    private (double Above, double Below) PresenterRoom(PresenterLayer p)
    {
        if (p.IsMascot || Image(p.Image, fix: p.Fix) is not { } picture) return default;
        double h = PresenterHeight(p), lean = h * picture.PixelWidth / Math.Max(1, picture.PixelHeight) / 2 * Math.Sin((PictureLean + PictureSpokenLean) * Math.PI / 180);
        return ((h + lean + (PictureHop + PictureBounce + PictureBreath) * U) * (1 + PictureStretch) - h, (lean + PictureBreath * U) * (1 + PictureStretch) + 6 * U);
    }

    /// <summary>
    /// The top of a sign at the top right: where it usually is, under a name or a logo that it would be on, and under the
    /// presenter when that stands there in this scene.
    /// </summary>
    /// <param name="usual">Where the sign is when nothing else is there, at its widest.</param>
    private double TopRightFrom(int index, Rect usual)
    {
        double y = UnderBrand(Corner.TopRight, usual);
        return PresenterBehind(index, usual.Left, Corner.TopRight) is { } p ? Math.Max(y, PresenterTop(p) + PresenterHeight(p) + PresenterRoom(p).Below + 28 * U) : y;
    }

    /// <summary>The top of a sign at the top of the frame: as usual, or under the name and the logo of its corner when it would be on them. They keep their place.</summary>
    private double UnderBrand(Corner corner, Rect usual)
    {
        double y = usual.Y;
        foreach (var there in BrandIn(corner))
            if (usual.Left < there.Right && usual.Right > there.Left && y < there.Bottom && y + usual.Height > there.Top) y = there.Bottom + 20 * U;
        return y;
    }

    /// <summary>
    /// The top of a scene's first sign at the top left (its tag, a key term or the score): where it usually is, under the
    /// chapter's sign while that shows, and under a name or a logo there.
    /// </summary>
    private double TopLeftFrom(double time, int scene, double usual)
    {
        bool sign = C.Canvas.ShowsSign && !OpeningOrClosing(scene) && (SignHasRing || _timeline.ChapterAt(time) is not null);
        return UnderBrand(Corner.TopLeft, new Rect(16 * U, sign ? TopMargin(90 * U) : usual, _width * 0.3, 50 * U));
    }

    /// <summary>
    /// How far a sign at the top left moves to keep clear of the presenter when that stands there in this scene: to its
    /// side, or under it where the frame has no room beside it.
    /// </summary>
    /// <param name="usual">Where the sign is without a presenter there, at its widest.</param>
    private Vector BesidePresenter(int index, Rect usual)
    {
        if (C.Presenter is not { } p || PresenterCorner(p) != Corner.TopLeft || PresenterSpan(index, top: true) is not { } span || span.Left >= usual.Right) return default;
        double side = Math.Max(0, span.Right + 16 * U - usual.X);
        if (usual.Right + side <= _width - 26 * U) return new Vector(side, 0);
        return new Vector(0, Math.Max(0, PresenterTop(p) + PresenterHeight(p) + PresenterRoom(p).Below + 12 * U - usual.Y));
    }

    /// <summary>
    /// How low a sign at the bottom right reaches: as low as usual, to a logo or a name that it would be on, and to the top
    /// of the presenter when that stands there in this scene.
    /// </summary>
    private double BottomRightTo(int index, double left, double usual)
    {
        double y = usual;
        // The letters of a name begin a little under the top of their line: a sign that ends there is not on them.
        foreach (var there in BrandIn(Corner.BottomRight)) if (left < there.Right && SafeRight - 40 * U > there.Left && y > there.Top + 8 * U) y = there.Top - 12 * U;
        return PresenterBehind(index, left, Corner.BottomRight) is { } p ? Math.Min(y, PresenterTop(p) - PresenterRoom(p).Above) : y;
    }

    /// <summary>The presenter, when it stands in this corner and a sign from "left" to the edge would be over it in this scene.</summary>
    private PresenterLayer? PresenterBehind(int index, double left, Corner corner) =>
        C.Presenter is { } p && PresenterCorner(p) == corner && PresenterSpan(index, corner is Corner.TopLeft or Corner.TopRight) is { } span && span.Right > left ? p : null;

    /// <summary>
    /// The built-in 3D presenter: rendered in 3D each frame. The director decides where it stands (it walks between
    /// spots), what it does and how it feels; the model adds talking, blinking and breathing.
    /// </summary>
    private void DrawMascot(DrawingContext dc, PresenterLayer p, double time, double local, double speaking, PresenterPose pose, double presence, string? mouth)
    {
        double h = PresenterHeight(p);
        int pixels = (int)Math.Clamp(Math.Round(h * 1.2), 96, 720);
        double entrance = (time < 0.6 ? VideoPlan.Ease(time / 0.6) : 1) * presence;
        double hop = local < 0.45 && time > 0.6 && !pose.Walking ? Math.Sin(Math.PI * local / 0.45) : 0;
        var film = Live is { Scene: null } live ? live.Film : p.Face;
        var filmed = film is null ? (FaceMove?)null : Live is { Scene: null } now ? now.Now(time) : FaceAt(film, time, _timeline.Duration);
        BitmapSource frame;
        if (_describing)
        {
            // The presenter's picture follows from these alone (the 3D presenter keeps nothing from frame to frame).
            var f = pose.Face;
            frame = PictureFingerprint.StandIn(FormattableString.Invariant(
                $"presenter 3d|{ColourOf(p.Shirt, Accent)}|{Accent}|{p.Label}|{pixels}|{time:R}|{speaking:R}|{hop:R}|{mouth}|") +
                FormattableString.Invariant($"{pose.X:R}|{pose.Walking}|{pose.WalkPhase:R}|{pose.Facing}|{pose.Action}|{pose.ActionTime:R}|{pose.Emotion}|") +
                FormattableString.Invariant($"{f.BrowY:R}|{f.BrowTilt:R}|{f.EyeOpen:R}|{f.Pupil:R}|{f.Smile:R}|{f.MouthO:R}|{f.Blush:R}|{f.Sweat:R}|{f.Wink}|{f.Energy:R}|{filmed}") +
                (pose.Mirrored ? "|mirrored" : ""));
            _standIn = true;
        }
        else frame = (_mascot ??= new Mascot3D(ColourOf(p.Shirt, Accent), Accent, p.Label)).Render(pixels, time, speaking, hop, pose, mouth, filmed, film);
        double w = h;
        double x = MascotCentre(p, pose.X) - w / 2, y = PresenterTop(p);
        var feet = new Point(x + w / 2, y + h);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(0x50 * entrance), 0, 0, 0)), null, new Point(feet.X, feet.Y - 4 * U), w * 0.32, 6 * U);
        dc.PushTransform(new ScaleTransform(entrance, entrance, feet.X, feet.Y));
        dc.DrawImage(frame, new Rect(x, y, w, h));
        dc.Pop();
    }

    // ------------------------------------------------------------------ effects, signposts and captions

    private static readonly Color[] Confetti =
    {
        Color.FromRgb(0xF5, 0xC2, 0x3D), Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0xF4, 0x72, 0xB6),
        Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0xA7, 0x8B, 0xFA), Color.FromRgb(0xFB, 0x92, 0x3C),
    };

    /// <summary>
    /// Effects that go with what the presenter does: a burst of confetti when it celebrates or cheers, and twinkling
    /// sparkles around it when it is impressed or inspired.
    /// </summary>
    private void DrawEffects(DrawingContext dc, PresenterLayer p, PresenterPose pose, double time)
    {
        double ox = MascotCentre(p, pose.X);
        double oy = PresenterCorner(p) is Corner.TopLeft or Corner.TopRight ? PresenterTop(p) + PresenterHeight(p) * 0.15
            : Vertical ? SafeBottom - PresenterHeight(p) - 24 * U : _height * 0.78;
        if (pose.Action is PresenterAction.Celebrate or PresenterAction.Cheer && pose.ActionTime < 2.2)
        {
            double t = pose.ActionTime;
            var random = new Random(7);
            for (int i = 0; i < 70; i++)
            {
                double angle = -Math.PI / 2 + (random.NextDouble() - 0.5) * 2.2;
                double speed = (380 + random.NextDouble() * 520) * U;
                double px = ox + Math.Cos(angle) * speed * t;
                double py = oy + Math.Sin(angle) * speed * t + 700 * U * t * t;
                double spin = t * (4 + random.NextDouble() * 6) + i;
                double fade = Math.Clamp(1 - (t - 1.5) / 0.7, 0, 1);
                var colour = Confetti[i % Confetti.Length];
                dc.PushTransform(new RotateTransform(spin * 57.3, px, py));
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(230 * fade), colour.R, colour.G, colour.B)), null,
                    new Rect(px - 6 * U, py - 3 * U, 12 * U, 6 * U));
                dc.Pop();
            }
        }
        if (pose.Emotion is Emotion.Impressed or Emotion.Inspired or Emotion.Excited or Emotion.Proud)
        {
            var random = new Random(3);
            for (int i = 0; i < 7; i++)
            {
                double a = random.NextDouble() * Math.PI * 2, r = (70 + random.NextDouble() * 60) * U;
                double twinkle = Math.Max(0, Math.Sin(time * 4 + i * 1.7));
                if (twinkle <= 0.05) continue;
                double sx = ox + Math.Cos(a) * r, sy = oy - 60 * U + Math.Sin(a) * r * 0.7;
                double size = 10 * U * twinkle;
                var star = new StreamGeometry();
                using (var g = star.Open())
                {
                    g.BeginFigure(new Point(sx, sy - size), true, true);
                    g.LineTo(new Point(sx + size * 0.25, sy - size * 0.25), true, true);
                    g.LineTo(new Point(sx + size, sy), true, true);
                    g.LineTo(new Point(sx + size * 0.25, sy + size * 0.25), true, true);
                    g.LineTo(new Point(sx, sy + size), true, true);
                    g.LineTo(new Point(sx - size * 0.25, sy + size * 0.25), true, true);
                    g.LineTo(new Point(sx - size, sy), true, true);
                    g.LineTo(new Point(sx - size * 0.25, sy - size * 0.25), true, true);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(240 * twinkle), 0xFF, 0xE8, 0x8A)), null, star);
            }
        }
    }

    private Typeface SignFace => C.Canvas.ReadableFont ? new Typeface(new FontFamily("Verdana"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : SemiBold;

    /// <summary>
    /// Whether the scene is the video's opening or closing card. These stand for the whole video, so no chapter's name
    /// is shown on them.
    /// </summary>
    private bool OpeningOrClosing(int scene) => _timeline.Opens(scene) || _timeline.Closes(scene);

    /// <summary>The chapter's name at the top left, large and calm, with a short accent bar before it.</summary>
    private void DrawSignpost(DrawingContext dc, double time)
    {
        // The ring shows also in a video without chapters.
        bool ring = SignHasRing;
        if ((_timeline.ChapterAt(time) ?? (ring ? ("", 1, 1) : null)) is not { } chapter || _codeZoom >= 0.999) return;
        dc.PushOpacity(1 - _codeZoom);
        DrawSign(dc, chapter, ring ? time : null);
        dc.Pop();
    }

    /// <summary>How far a code close-up is pushed in, in the frame being drawn (0 to 1): the chapter sign fades as it does.</summary>
    private double _codeZoom;

    /// <summary>How much the code is enlarged by a close-up in the frame last drawn (1: not at all). For the look check.</summary>
    internal double LastCodeScale { get; private set; } = 1;

    /// <summary>Whether the ring of how far the video is stands in the chapter's sign.</summary>
    private bool SignHasRing => C.Canvas.ProgressBar && C.Canvas.Progress == ProgressStyle.Ring;

    /// <summary>
    /// A chapter's sign: its words and its box, with room before the words for the ring when it has one, or for the accent
    /// bar. It stands beside a name or a logo at the top left, so that all that comes under it keeps its height.
    /// </summary>
    private (FormattedText Text, Rect Box) Sign(string label, bool ring)
    {
        double left = 24 * U, top = TopMargin(22 * U);
        foreach (var there in BrandIn(Corner.TopLeft)) if (there.Top < top + 58 * U) left = Math.Max(left, there.Right + 16 * U);
        var text = Text(label, 26 * U, new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)), SignFace, Math.Clamp(_width - left - 90 * U, _width * 0.1, _width * 0.5), 1);
        double pad = 16 * U, bar = 6 * U, round = 13 * U, tall = 26 * U * 1.36;
        return (text, ring
            ? new Rect(left, top, pad * 2 + round * 2.34 + (label.Length > 0 ? text.Width + 14 * U : 0), Math.Max(text.Height, tall) + pad)
            : new Rect(left, top, text.Width + pad * 2 + bar + 12 * U, text.Height + pad));
    }

    /// <summary>How low the chapters' signs reach, the lowest of the video; null in a video that shows none.</summary>
    private double? SignBottom()
    {
        if (!C.Canvas.ShowsSign) return null;
        var labels = _timeline.ChapterList().Select(x => x.Label).Concat(SignHasRing ? new[] { "" } : Array.Empty<string>());
        return labels.Distinct().Select(x => (double?)Sign(x, SignHasRing).Box.Bottom).Max();
    }

    private void DrawSign(DrawingContext dc, (string Label, int Number, int Count) chapter, double? ringAt = null)
    {
        var (text, box) = Sign(chapter.Label, ringAt is not null);
        double pad = 16 * U, bar = 6 * U;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xC8, 0x0B, 0x11, 0x1C)), null, box, 10 * U, 10 * U);
        if (ringAt is { } at)
        {
            double round = 13 * U;
            DrawProgressRing(dc, new Point(box.X + pad + round * 1.17, box.Y + box.Height / 2), round, at);
            if (chapter.Label.Length > 0) Put(dc, text, new Point(box.X + pad + round * 2.34 + 14 * U, box.Y + (box.Height - text.Height) / 2));
            return;
        }
        dc.DrawRoundedRectangle(new SolidColorBrush(Accent), null, new Rect(box.X + pad, box.Y + pad * 0.6, bar, box.Height - pad * 1.2), bar / 2, bar / 2);
        Put(dc, text, new Point(box.X + pad + bar + 12 * U, box.Y + pad * 0.5));
    }


    // ------------------------------------------------------------------ the framed screen

    /// <summary>Where screens, code and diagrams go: inside the padding and, with captions, above their strip.</summary>
    private Rect ContentArea()
    {
        double pad = Math.Clamp(C.Canvas.Padding, 0, 0.3);
        if (Shape != VideoShape.Wide)
        {
            // Below the chapter sign and above the captions (and, on a vertical video, clear of the covered bands and
            // above a presenter standing at the bottom), so the larger text on these shapes covers none of the screen.
            double top = SafeTop + (C.Canvas.ShowsSign ? 90 * U : Vertical ? 30 * U : _height * pad);
            double bottom = SafeBottom - (C.Canvas.Captions && !CaptionsAllOnTop && !CaptionsFloat ? CaptionRoom : Vertical ? 40 * U : _height * pad);
            // Captions at the top in every scene take their room there instead.
            if (CaptionsAllOnTop) top = CaptionTopY + CaptionRoom - 26 * U;
            if (Vertical && C.Presenter is { } p && PresenterCorner(p) is Corner.BottomLeft or Corner.BottomRight)
            {
                bottom = Math.Min(bottom, SafeBottom - PresenterHeight(p) - 24 * U);
                // It stands higher on a logo in its corner.
                if (BrandIn(PresenterCorner(p)).Any()) bottom = Math.Min(bottom, PresenterTop(p));
            }
            return new Rect(_width * pad, top, _width * (1 - 2 * pad), Math.Max(_height * 0.3, bottom - top));
        }
        var area = new Rect(_width * pad, _height * pad, _width * (1 - 2 * pad), _height * (1 - 2 * pad));
        if (CaptionsAllOnTop)
        {
            double below = area.Bottom;
            area.Y = Math.Max(area.Y, CaptionTopY + 114 * U);
            area.Height = Math.Max(_height * 0.4, below - area.Y);
        }
        else if (C.Canvas.Captions && !CaptionsFloat) area.Height = Math.Max(_height * 0.4, Math.Min(area.Height, _height - 140 * U - area.Y));
        return area;
    }

    /// <summary>
    /// Pictures made ready to draw on the frame's pixel grid, and the last few drawn with them (most recent first), so
    /// a picture that has not moved is the very same picture again and the frame can be copied.
    /// </summary>
    private readonly List<(BitmapSource Image, GridPicture Grid)> _grids = new();
    private readonly List<(GridPicture Grid, Rect Placed, Rect Within, (BitmapSource Picture, Int32Rect At)? Drawn)> _onGrid = new();

    /// <summary>
    /// How many transforms that move or scale the whole scene are in force: while one is, pictures cannot be lined
    /// up with the frame's pixels and are drawn the usual way.
    /// </summary>
    private int _offGrid;

    /// <summary>Use pictures drawn straight onto the frame's pixel grid (on unless a test compares with the old way).</summary>
    internal bool GridPictures { get; set; } = true;

    /// <summary>
    /// Draws a picture whose whole area is placed at <paramref name="placed"/>, cut to <paramref name="within"/>, made
    /// on the frame's own pixel grid (see <see cref="GridPicture"/>). False when it cannot be, and the caller draws it.
    /// </summary>
    private bool DrawOnGrid(DrawingContext dc, BitmapSource image, Rect placed, Rect within)
    {
        if (!GridPictures || _offGrid > 0) return false;
        within.Intersect(new Rect(0, 0, _width, _height));
        int g = _grids.FindIndex(e => ReferenceEquals(e.Image, image));
        GridPicture grid;
        if (g >= 0) grid = _grids[g].Grid;
        else
        {
            grid = new GridPicture(image);
            _grids.Insert(0, (image, grid));
            if (_grids.Count > 3) _grids.RemoveAt(3);
        }
        int d = _onGrid.FindIndex(e => ReferenceEquals(e.Grid, grid) && e.Placed == placed && e.Within == within);
        (BitmapSource Picture, Int32Rect At)? drawn;
        if (d >= 0) drawn = _onGrid[d].Drawn;
        else
        {
            drawn = grid.Draw(placed, within);
            _onGrid.Insert(0, (grid, placed, within, drawn));
            if (_onGrid.Count > 3) _onGrid.RemoveAt(3);
        }
        if (drawn is { } p) DrawExact(dc, p.Picture, p.At);
        return true;
    }

    /// <summary>The last few enlarged copies, most recent first.</summary>
    private readonly List<(BitmapSource From, int By, BitmapSource Big)> _enlarged = new();

    /// <summary>
    /// The screenshot with every pixel copied into a k by k block. When the camera moves closer, a screenshot is drawn
    /// larger than its own pixels, and smooth scaling then blurs the edges of letters. Drawn from this copy instead,
    /// the image is scaled down, not up, so each letter keeps hard edges at any zoom. The last three copies are kept:
    /// a zoom lasts many frames, and while one screenshot fades into the next both are drawn in every frame.
    /// </summary>
    public BitmapSource Enlarged(BitmapSource image, int k)
    {
        // Within a memory budget: no copy over MaxEnlargedBytes (a 4K screenshot is enlarged at most twice), and the
        // copies kept add up to at most twice that. Drawn in the same place, a smaller copy is only a little softer.
        long each = (long)image.PixelWidth * image.PixelHeight * 4;
        while (k >= 2 && each * k * k > EnlargedBudget) k--;
        if (k < 2) return image;
        int found = _enlarged.FindIndex(e => ReferenceEquals(e.From, image) && e.By == k);
        if (found >= 0)
        {
            var hit = _enlarged[found];
            _enlarged.RemoveAt(found);
            _enlarged.Insert(0, hit);
            return hit.Big;
        }
        var src = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, W = w * k;
        var from = new int[w * h];
        src.CopyPixels(from, w * 4, 0);
        var to = new int[W * h * k];
        for (int y = 0; y < h; y++)
        {
            int row = y * k * W;
            for (int x = 0; x < w; x++)
            {
                int c = from[y * w + x];
                for (int dx = 0; dx < k; dx++) to[row + x * k + dx] = c;
            }
            for (int dy = 1; dy < k; dy++) Array.Copy(to, row, to, row + dy * W, W);
        }
        var big = BitmapSource.Create(W, h * k, image.DpiX * k, image.DpiY * k, src.Format, null, to, W * 4);
        big.Freeze();
        _enlarged.Insert(0, (image, k, big));
        long kept = 0;
        for (int i = 0; i < _enlarged.Count; i++)
        {
            kept += (long)_enlarged[i].Big.PixelWidth * _enlarged[i].Big.PixelHeight * 4;
            if (i >= 3 || (i > 0 && kept > 2 * EnlargedBudget))
            {
                _enlarged.RemoveRange(i, _enlarged.Count - i);
                break;
            }
        }
        return big;
    }

    /// <summary>The largest enlarged copy of a screenshot made (bytes).</summary>
    internal const long MaxEnlargedBytes = 160L * 1024 * 1024;

    /// <summary>The largest enlarged copy allowed (bytes); <see cref="MaxEnlargedBytes"/> unless a test sets it lower.</summary>
    internal long EnlargedBudget { get; set; } = MaxEnlargedBytes;

    /// <summary>
    /// Where a line meets the side of a box: kept 8 pixels inside its top and bottom edges, or in its middle when the
    /// box is shorter than that (a small canvas).
    /// </summary>
    internal static double EdgeInside(double y, Rect box)
    {
        double m = Math.Min(8, box.Height / 2);
        return Math.Clamp(y, box.Top + m, box.Bottom - m);
    }

    /// <summary>How many enlarged copies are kept now, and their bytes (for tests).</summary>
    internal (int Count, long Bytes) EnlargedKept => (_enlarged.Count, _enlarged.Sum(e => (long)e.Big.PixelWidth * e.Big.PixelHeight * 4));

    /// <summary>The most a screenshot is enlarged (at 1080p) before its text starts to look soft.</summary>
    public const double MaxEnlarge = 1.25;

    /// <summary>Where a screenshot sits in the frame.</summary>
    private Rect ScreenRect(int width, int height, Rect area, bool recorded = false)
    {
        // A recorded screen is never made smaller than its own pixels for this: as large as it was, it is sharp.
        double largest = recorded ? Math.Max(1, MaxEnlarge * U) : MaxEnlarge * U;
        if (CutShape(width, height, area) is { } cut)
        {
            // Cut to the room's shape (no narrower than the screenshot allows): the camera shows the part around the focus.
            double cw = area.Width, ch = area.Height;
            if (cw / ch > cut) cw = ch * cut; else ch = cw / cut;
            double tallest = Math.Min(height, width / cut) * largest;
            if (ch > tallest) (cw, ch) = (cw * tallest / ch, tallest);
            return new Rect(Math.Round(area.X + (area.Width - cw) / 2), Math.Round(area.Y + (area.Height - ch) / 2), Math.Round(cw), Math.Round(ch));
        }
        var (x, y, w, h) = VideoPlan.Letterbox(width, height, (int)area.Width, (int)area.Height);
        // A small screenshot (a console window cropped to its text) is not blown up to fill the frame: stretched to
        // more than MaxEnlarge times its own pixels (at 1080p) its text turns soft, so it sits smaller and stays sharp.
        double most = width * largest;
        if (w > most)
        {
            double k = most / w;
            x += (w - w * k) / 2; y += (h - h * k) / 2;
            w *= k; h *= k;
        }
        return new Rect(area.X + x, area.Y + y, w, h);
    }

    private double ScreenRadius => C.Canvas.Padding > 0 ? C.Canvas.CornerRadius * U : 0;

    /// <summary>The soft shadow under the screen: rounded rectangles, each a little larger, lower and fainter.</summary>
    private void DrawShadow(DrawingContext dc, Rect screen, double radius)
    {
        for (int i = 1; i <= 8; i++)
        {
            var r = screen;
            r.Inflate(i * 3 * U, i * 3 * U);
            var (dx, dy) = LightFall(i * 1.5 * U);
            r.Offset(dx, dy);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)), null, r, radius + i * 3 * U, radius + i * 3 * U);
        }
    }

    private static readonly Brush ShadowLayer = Frozen(new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)));

    /// <summary>
    /// The soft shadow under a window that covers its own area (a code editor, a console): the same layers as
    /// <see cref="DrawShadow"/>, but each drawn only as a ring outside the window, reaching just under its soft edge.
    /// The window hides the rest, so a large window costs a few rings rather than eight see-through layers over its
    /// whole area (most of a frame's drawing time before).
    /// </summary>
    /// <param name="still">The window stays where it is: its shadow is drawn once, into a picture copied into each frame.</param>
    private void DrawWindowShadow(DrawingContext dc, Rect panel, double corner, bool still)
    {
        var under = _under;
        _under = null;
        if (!still || under is null || _offGrid > 0 || !Solid)
        {
            DrawShadowRings(dc, panel, corner);
            return;
        }
        int found = _windowShadows.FindIndex(w => ReferenceEquals(w.Under, under) && w.Panel == panel && w.Corner == corner);
        if (found < 0)
        {
            // Drawn at its place in a whole frame, over what is under it, so the pixels are the ones it has when drawn there.
            var pixels = Pixels(d =>
            {
                DrawExact(d, under, new Int32Rect(0, 0, _width, _height));
                DrawShadowRings(d, panel, corner);
            });
            var reach = panel;
            reach.Inflate(24 * U + 2, 24 * U + 2);
            reach.Union(new Rect(reach.X, reach.Y, reach.Width, reach.Height + 12 * U));
            if (C.Canvas.Light is not null) reach.Inflate(12 * U, 0);
            reach.Intersect(new Rect(0, 0, _width, _height));
            int x0 = (int)Math.Floor(reach.Left), y0 = (int)Math.Floor(reach.Top);
            var at = new Int32Rect(x0, y0, Math.Min(_width, (int)Math.Ceiling(reach.Right)) - x0, Math.Min(_height, (int)Math.Ceiling(reach.Bottom)) - y0);
            var part = new byte[at.Width * at.Height * 4];
            for (int y = 0; y < at.Height; y++) Buffer.BlockCopy(pixels, ((at.Y + y) * _width + at.X) * 4, part, y * at.Width * 4, at.Width * 4);
            var picture = BitmapSource.Create(at.Width, at.Height, 96, 96, PixelFormats.Pbgra32, null, part, at.Width * 4);
            picture.Freeze();
            _windowShadows.Insert(0, (under, panel, corner, picture, at));
            if (_windowShadows.Count > 3) _windowShadows.RemoveAt(3);
            found = 0;
        }
        DrawExact(dc, _windowShadows[found].Picture, _windowShadows[found].At);
    }

    /// <summary>
    /// Nothing shows through the background. (A picture of a see-through one, laid over the same background, would show
    /// it twice.)
    /// </summary>
    private bool Solid => _solid ??= ColourOf(C.Canvas.Background, Colors.Black).A == 255 && ColourOf(C.Canvas.Background2, Colors.Black).A == 255;
    private bool? _solid;

    /// <summary>Windows' shadows on what is under them, each made once.</summary>
    private readonly List<(BitmapSource Under, Rect Panel, double Corner, BitmapSource Picture, Int32Rect At)> _windowShadows = new();

    /// <summary>The picture the scene being drawn stands on, while nothing else has been drawn over it; otherwise null.</summary>
    private BitmapSource? _base, _under;

    private void DrawShadowRings(DrawingContext dc, Rect panel, double corner)
    {
        var hole = panel;
        hole.Inflate(-1.5 * U, -1.5 * U);
        if (hole.Width <= 0 || hole.Height <= 0)
        {
            DrawShadow(dc, panel, corner);
            return;
        }
        double inner = Math.Max(0, corner - 1.5 * U);
        var under = new RectangleGeometry(hole, inner, inner);
        under.Freeze();
        for (int i = 1; i <= 8; i++)
        {
            var r = panel;
            r.Inflate(i * 3 * U, i * 3 * U);
            var (dx, dy) = LightFall(i * 1.5 * U);
            r.Offset(dx, dy);
            var ring = new GeometryGroup { FillRule = FillRule.EvenOdd };
            ring.Children.Add(new RectangleGeometry(r, corner + i * 3 * U, corner + i * 3 * U));
            ring.Children.Add(under);
            ring.Freeze();
            dc.DrawGeometry(ShadowLayer, null, ring);
        }
    }

    /// <summary>The screenshot a scene shows, if it shows one.</summary>
    private BitmapSource? ScreenImage(Scene s) => s.Kind switch
    {
        SceneKind.Card or SceneKind.Code or SceneKind.Diagram or SceneKind.Math or SceneKind.Chart or SceneKind.Structure or SceneKind.Plot or SceneKind.Game or SceneKind.Stage or SceneKind.Layers or SceneKind.Flow => null,
        SceneKind.Step => s.Step is { } n && _screenshots.TryGetValue(n, out var path) ? Image(path, fix: FixOf(s)) : null,
        _ when SceneFamilies.Of(s.Kind) is not null => null,
        _ => Image(s.Image, fix: FixOf(s)),
    };

    /// <summary>The screen whose shadow is already in the picture drawn under the scene (see <see cref="DrawBase"/>).</summary>
    private Rect? _shadowDrawn;

    /// <summary>The background with a screen's shadow on it, made once for each place a screen sits.</summary>
    private readonly List<(Rect Screen, int Drift, BitmapSource Picture)> _backdrops = new();

    /// <summary>How far the backdrop's pattern has drifted in this frame (whole pixels; 0 unless the canvas drifts).</summary>
    private int _drift;

    /// <summary>The drift at <paramref name="time"/>: 6 pixels a second at full HD, a whole pixel at a time.</summary>
    private int DriftAt(double time) => C.Canvas.Drift && C.Canvas.Backdrop is Backdrop.Dots or Backdrop.Stage ? (int)Math.Floor(time * 6 * U) : 0;

    /// <summary>
    /// What a scene is drawn on: the background and, under a screenshot, its shadow. Both are the same in every frame
    /// of a screen of that size, and the shadow alone (eight large see-through shapes) costs more to draw than the
    /// rest of the frame, so they are drawn once into a picture that is copied into each frame pixel for pixel.
    /// </summary>
    private void DrawBase(DrawingContext dc, int index)
    {
        if (!GridPictures)
        {
            DrawBackground(dc);
            return;
        }
        // Rect.Empty stands for the background alone.
        var screen = C.Canvas.Shadow && C.Canvas.Padding > 0 && ScreenSize(index) is { } size && ScreenStays(index) ? ScreenRect(size.Width, size.Height, ContentArea(), C.Scenes[index].Kind == SceneKind.Footage) : Rect.Empty;
        int found = _backdrops.FindIndex(b => b.Screen == screen && b.Drift == _drift);
        BitmapSource picture;
        if (found >= 0) picture = _backdrops[found].Picture;
        else
        {
            picture = Snapshot(d =>
            {
                DrawBackground(d);
                if (!screen.IsEmpty) DrawShadow(d, screen, ScreenRadius);
            });
            _backdrops.Insert(0, (screen, _drift, picture));
            if (_backdrops.Count > 4) _backdrops.RemoveAt(4);
        }
        DrawExact(dc, picture, new Int32Rect(0, 0, _width, _height));
        if (!screen.IsEmpty) _shadowDrawn = screen;
        _base = picture;
    }

    private (DrawingKey Key, BitmapSource Picture, Int32Rect At)? _flat;

    /// <summary>
    /// Draws what <paramref name="draw"/> draws, made into a picture of just the pixels it covers. While a later frame
    /// draws exactly the same, the picture is copied in again: parts drawn see-through (dimmed points, say) each
    /// need a layer of their own, which costs far more than copying their pixels.
    /// </summary>
    private void DrawFlattened(DrawingContext dc, Action<DrawingContext> draw)
    {
        var group = new DrawingGroup();
        using (var g = group.Open()) draw(g);
        if (!GridPictures || _offGrid > 0 || DrawingKey.Of(group) is not { } key)
        {
            dc.DrawDrawing(group);
            return;
        }
        if (_flat is not { } f || !f.Key.Equals(key))
        {
            var bounds = group.Bounds;
            bounds.Intersect(new Rect(0, 0, _width, _height));
            if (bounds.IsEmpty)
            {
                _flat = null;
                return;
            }
            // A little room around it for the soft edges of shapes and letters.
            int x0 = Math.Max(0, (int)Math.Floor(bounds.Left) - 2), y0 = Math.Max(0, (int)Math.Floor(bounds.Top) - 2);
            int x1 = Math.Min(_width, (int)Math.Ceiling(bounds.Right) + 2), y1 = Math.Min(_height, (int)Math.Ceiling(bounds.Bottom) + 2);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var v = visual.RenderOpen())
            {
                v.PushTransform(new TranslateTransform(-x0, -y0));
                v.DrawDrawing(group);
                v.Pop();
            }
            var target = new RenderTargetBitmap(x1 - x0, y1 - y0, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            _flat = f = (key, target, new Int32Rect(x0, y0, x1 - x0, y1 - y0));
        }
        DrawExact(dc, f.Picture, f.At);
    }

    /// <summary>A picture whose pixels line up with the frame's, copied into it exactly (no smoothing to do).</summary>
    private static void DrawExact(DrawingContext dc, BitmapSource picture, Int32Rect at)
    {
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        using (var g = group.Open()) g.DrawImage(picture, new Rect(at.X, at.Y, at.Width, at.Height));
        dc.DrawDrawing(group);
    }

    private RenderTargetBitmap? _layer;

    /// <summary>Draws into a picture the size of the frame and keeps its pixels.</summary>
    private BitmapSource Snapshot(Action<DrawingContext> draw)
    {
        var pixels = Pixels(draw);
        var picture = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Pbgra32, null, pixels, _width * 4);
        picture.Freeze();
        return picture;
    }

    private byte[] Pixels(Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) draw(dc);
        if (_layer is null) _layer = new RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
        else _layer.Clear();
        _layer.Render(visual);
        var pixels = GC.AllocateUninitializedArray<byte>(_width * _height * 4);
        _layer.CopyPixels(pixels, _width * 4, 0);
        return pixels;
    }

    /// <summary>A scene drawn whole on its background, as its pixels.</summary>
    private byte[] ScenePixels(int index, double local)
    {
        var visual = SceneDrawing(index, local);
        var key = PaintInPlaces ? DrawingKey.Of(VisualTreeHelper.GetDrawing(visual)) : null;
        return (_sceneCanvas ??= new FrameCanvas(_width, _height)).Paint(visual, key);
    }

    private DrawingVisual SceneDrawing(int index, double local)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using var dc = visual.RenderOpen();
        _shadowDrawn = null;
        DrawBase(dc, index);
        DrawScene(dc, index, local);
        _shadowDrawn = null;
        return visual;
    }

    private (int Index, double Local, string? Id)? _beforeId;

    /// <summary>
    /// What a scene drawn whole looks like, as a fingerprint of its drawing, without painting it; null when the drawing
    /// cannot be known exactly.
    /// </summary>
    private string? SceneId(int index, double local, bool last)
    {
        if (last && _beforeId is { } kept && kept.Index == index && kept.Local == local) return kept.Id;
        long fresh = 0;
        var id = DrawingKey.Of(VisualTreeHelper.GetDrawing(SceneDrawing(index, local)))?.Fingerprint(ref fresh) is { } known ? Convert.ToHexString(known) : null;
        if (last) _beforeId = (index, local, id);
        return id;
    }

    /// <summary>While a frame is only being described: a stand-in for the picture of a whole scene. Null otherwise.</summary>
    private BitmapSource? SceneStandIn(int index, double local)
    {
        if (!_describing || SceneId(index, local, last: local == _timeline.Lengths[index]) is not { } id) return null;
        _standIn = true;
        return PictureFingerprint.StandIn("scene|" + id);
    }

    /// <summary>One scene fading into the next, or a stand-in for the picture while the frame is only being described.</summary>
    private BitmapSource Mixed(int from, double fromLocal, int to, double toLocal, double share, double blur = 0)
    {
        if (_describing && SceneId(from, fromLocal, last: true) is { } a && SceneId(to, toLocal, last: false) is { } b)
        {
            _standIn = true;
            return PictureFingerprint.StandIn(FormattableString.Invariant($"mixed|{a}|{b}|{share:R}|{blur:R}"));
        }
        return Faded(from, fromLocal, to, toLocal, share, blur);
    }

    private BitmapSource Picture(byte[] pixels)
    {
        var picture = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Pbgra32, null, pixels, _width * 4);
        picture.Freeze();
        return picture;
    }

    private (int Index, double Local, byte[] Pixels, BitmapSource Picture)? _sceneBefore;

    /// <summary>The scene being left, in its last frame: the same all through a change of scene, so drawn once.</summary>
    private (byte[] Pixels, BitmapSource Picture) SceneBefore(int index, double local)
    {
        if (_sceneBefore is not { } f || f.Index != index || f.Local != local)
        {
            var pixels = ScenePixels(index, local);
            _sceneBefore = f = (index, local, pixels, Picture(pixels));
        }
        return (f.Pixels, f.Picture);
    }

    /// <summary>
    /// One scene fading into the next: each drawn whole on the background, then mixed pixel by pixel, the new one
    /// <paramref name="share"/> of the way in.
    /// </summary>
    /// <summary>The softest a focus pull makes the picture: 14 pixels at full HD.</summary>
    private double FocusBlur => 14 * U;

    private BitmapSource Faded(int from, double fromLocal, int to, double toLocal, double share, double blur = 0)
    {
        var a = SceneBefore(from, fromLocal).Pixels;
        var b = ScenePixels(to, toLocal);
        if (blur >= 1)
        {
            // Only the scenes in view are blurred: the old one until the new one starts to show, the new one after.
            if (share < 1) a = PixelBlur.Blur(a, _width, _height, blur);
            if (share > 0) b = PixelBlur.Blur(b, _width, _height, blur);
        }
        int k = (int)Math.Round(Math.Clamp(share, 0, 1) * 256);
        var mixed = GC.AllocateUninitializedArray<byte>(a.Length);
        int rows = _height, stride = _width * 4;
        Parallel.For(0, rows, y =>
        {
            for (int i = y * stride, end = i + stride; i < end; i++)
                mixed[i] = (byte)(a[i] + (((b[i] - a[i]) * k + 128) >> 8));
        });
        var picture = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Pbgra32, null, mixed, stride);
        picture.Freeze();
        return picture;
    }

    /// <summary>Where a pointer overlay is on its way (screenshot pixels), and whether it presses.</summary>
    private (double X, double Y, bool Pressed) PointerWay(Overlay o, int index, double local)
    {
        double moveEnd = Math.Max(o.Start + 0.1, _timeline.OverlayEnd(index, o) - 0.3), p = VideoPlan.Ease(Math.Clamp((local - o.Start) / (moveEnd - o.Start), 0, 1));
        return ((o.X ?? 0) + ((o.ToX ?? o.X ?? 0) - (o.X ?? 0)) * p, (o.Y ?? 0) + ((o.ToY ?? o.Y ?? 0) - (o.Y ?? 0)) * p, local > moveEnd && local < moveEnd + 0.15);
    }

    /// <param name="moving">The recording's picture when the screen is a recorded one; <paramref name="image"/> is its picture then, and may be a stand-in without a size of its own.</param>
    private void DrawScreen(DrawingContext dc, int index, Scene s, BitmapSource image, double local, FootageNow? moving = null)
    {
        int wide = moving?.Width ?? image.PixelWidth, high = moving?.Height ?? image.PixelHeight;
        var room = moving is null ? ContentArea() : RoomBeside(index, _seenNow);
        var screen = ScreenRect(wide, high, room, moving is not null);
        double radius = ScreenRadius;
        if (C.Canvas.Shadow && C.Canvas.Padding > 0 && _shadowDrawn != screen && _part != 2) DrawShadow(dc, screen, radius);
        PixelPoint? click = s.Step is { } n && _clicks.TryGetValue(n, out var c) ? c : null;
        double? shape = CutShape(wide, high, room) is null ? null : screen.Width / screen.Height;
        var view = _timeline.Camera(index, local, wide, high, click, shape);
        double scale = screen.Width / view.Width;
        Point Map(double px, double py) => new(screen.X + (px - view.X) * scale, screen.Y + (py - view.Y) * scale);
        _screenMap = Map;

        dc.PushClip(new RectangleGeometry(screen, radius, radius));
        var placed = new Rect(screen.X - view.X * scale, screen.Y - view.Y * scale, wide * scale, high * scale);
        // The screen as the clicks so far left it, with what the hand has drawn so far.
        var hand = _timeline.Hands.Count > index ? _timeline.Hands[index] : null;
        var shownNow = ScreenNow(hand, image, local);
        if (_part != 2)
        {
            if (moving is { } film) DrawFootage(dc, film, placed, screen);
            else DrawScreenPicture(dc, shownNow, placed, screen, scale);
            // On a recorded screen a drawing is ink: there is no finished picture to bring out.
            if (hand is { Strokes.Count: > 0 } && (moving is null || hand.Strokes.All(x => x.Overlay is { Image: null, Step: null }))) DrawStrokes(dc, hand, image, placed, screen, scale, local);
        }
        if (_part != 0 && moving is null && DrawPart(dc, s, shownNow, image, placed, screen, radius)) { dc.Pop(); return; }

        // Image overlays, in the order given, following the camera.
        foreach (var given in s.Overlays)
        {
            var (o, moved) = _timeline.Moved(given, OnPicture(given, moving, local));
            if (o.Type == OverlayType.Typing)
            {
                // The letters not yet typed, and the output under them until the typing ends, are covered.
                int letters = o.Text?.Length ?? 0, shown = CompositionTimeline.TypedLetters(o, local);
                if (letters == 0 || shown >= letters) continue;
                var paper = ColourOf(o.Color, Color.FromRgb(12, 12, 12));
                var cover = new SolidColorBrush(paper);
                var ink = paper.R + paper.G + paper.B > 384 ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xCC, 0xCC, 0xCC);
                double tx = o.X ?? 0, ty = o.Y ?? 0, tw = o.Width ?? 0, th = o.Height ?? 0, from = tx + tw * shown / letters;
                dc.DrawRectangle(cover, null, new Rect(Map(from, ty), Map(tx + tw, ty + th)));
                if (o.ToY is { } below && below > ty + th)
                    dc.DrawRectangle(cover, null, new Rect(Map(0, ty + th), Map(wide, below)));
                // A cursor after the last letter typed.
                if ((int)(local * 2.5) % 2 == 0 || shown > 0)
                    dc.DrawRectangle(new SolidColorBrush(ink), null,
                        new Rect(Map(from, ty + th * 0.82), Map(from + tw / letters, ty + th * 0.92)));
                continue;
            }
            double a = _timeline.OverlayOpacity(index, o, local);
            if (a <= 0) continue;
            var accent = ColourOf(o.Color, Accent);
            double ox = o.X ?? 0, oy = o.Y ?? 0;
            var rect = new Rect(Map(ox, oy), Map(ox + (o.Width ?? 0), oy + (o.Height ?? 0)));
            var stands = moved ?? new MotionState { Scale = 1, ScaleX = 1, ScaleY = 1, Opacity = 1 };
            bool turned = stands.Scale != 1 || stands.ScaleX != 1 || stands.ScaleY != 1 || stands.Rotation != 0;
            if (stands.Opacity < 1) a *= Math.Max(0, stands.Opacity);
            if (turned)
            {
                var m = Matrix.Identity;
                double mx = rect.X + rect.Width / 2, my = rect.Y + rect.Height / 2;
                m.ScaleAt(Math.Max(1e-3, stands.Scale * stands.ScaleX), Math.Max(1e-3, stands.Scale * stands.ScaleY), mx, my);
                m.RotateAt(stands.Rotation, mx, my);
                dc.PushTransform(new MatrixTransform(m));
            }
            if (ByHand.Is(o.Write) && DrawOverlayByHand(dc, o, rect, Map, accent, a, local))
            {
                if (turned) dc.Pop();
                continue;
            }
            switch (o.Type)
            {
                case OverlayType.Box:
                    dc.PushOpacity(a);
                    var glow = rect;
                    glow.Inflate(4 * U, 4 * U);
                    dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)), 10 * U), glow, 10 * U, 10 * U);
                    dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(accent), 5 * U), rect, 8 * U, 8 * U);
                    dc.Pop();
                    break;
                case OverlayType.Highlight:
                    // A tint and a darker edge: the mark is seen by its outline, not only its colour.
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(80 * a), accent.R, accent.G, accent.B)),
                        new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * a), (byte)(accent.R * 0.7), (byte)(accent.G * 0.7), (byte)(accent.B * 0.7))), 2 * U),
                        rect, 6 * U, 6 * U);
                    break;
                case OverlayType.Spotlight:
                    var hole = rect;
                    hole.Inflate(10 * U, 10 * U);
                    var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(screen), new RectangleGeometry(hole, 14 * U, 14 * U));
                    dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(150 * a), 0, 0, 0)), null, shade);
                    break;
                case OverlayType.Blur:
                    if ((moving is { } live ? PixelatedFootage(live, ox, oy, o.Width ?? 0, o.Height ?? 0) : Pixelated(image, ox, oy, o.Width ?? 0, o.Height ?? 0)) is { } pix)
                    {
                        var group = new DrawingGroup();
                        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                        using (var g = group.Open()) g.DrawImage(pix, rect);
                        dc.PushOpacity(a);
                        dc.DrawDrawing(group);
                        dc.Pop();
                    }
                    break;
                case OverlayType.Cover:
                    DrawCover(dc, o, rect);
                    break;
                case OverlayType.Arrow when o.ToX is { } tx && o.ToY is { } ty:
                    double grow = Math.Clamp((local - o.Start) / 0.35, 0, 1);
                    var tail = Map(ox, oy);
                    var tip = Map(tx, ty);
                    var end = new Point(tail.X + (tip.X - tail.X) * VideoPlan.Ease(grow), tail.Y + (tip.Y - tail.Y) * VideoPlan.Ease(grow));
                    dc.PushOpacity(a);
                    DrawArrow(dc, tail, end, accent);
                    dc.Pop();
                    break;
                case OverlayType.Ripple:
                    double span = Math.Max(0.2, _timeline.OverlayEnd(index, o) - o.Start);
                    double r = Math.Clamp((local - o.Start) / span, 0, 1);
                    if (r is > 0 and < 1)
                    {
                        var at = Map(ox, oy);
                        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 * (1 - r)), accent.R, accent.G, accent.B)), 6 * U), at, (14 + 70 * r) * U, (14 + 70 * r) * U);
                        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(170 * (1 - r)), accent.R, accent.G, accent.B)), null, at, 11 * U, 11 * U);
                    }
                    break;
            }
            if (turned) dc.Pop();
        }
        bool hands = hand is { Visible: true };
        if (moving is { } seenFilm) DrawRecordedPointer(dc, seenFilm.Plan, Map, scale, local);
        if (hands) DrawHandClicks(dc, hand!, Map, local);
        dc.Pop();
        double frame = 1.5 * U;
        if (C.Canvas.Padding > 0)
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), frame), screen, radius, radius);

        // The pointer and call-outs sit above the screen (call-outs may reach past its edge); the hand's pointer is on top.
        foreach (var given in s.Overlays.Where(o => o.Type is OverlayType.Pointer or OverlayType.Callout))
        {
            var (o, moved) = _timeline.Moved(given, local);
            double a = _timeline.OverlayOpacity(index, o, local) * Math.Clamp(moved?.Opacity ?? 1, 0, 1);
            if (a <= 0) continue;
            if (o.Type == OverlayType.Pointer)
            {
                if (hands) continue;
                var (px, py, pressed) = PointerWay(o, index, local);
                dc.PushOpacity(a);
                _pointerTip = Map(px, py);
                DrawPointer(dc, _pointerTip.Value, pressed ? 0.85 : 1);
                dc.Pop();
            }
            else
            {
                dc.PushOpacity(a);
                DrawCallout(dc, Map(o.X ?? 0, o.Y ?? 0), o.Text ?? "", ColourOf(o.Color, Accent), o, local);
                dc.Pop();
            }
        }
        if (hands && hand!.At(local) is { } state)
        {
            if (C.Canvas.MotionBlur) DrawHandBlur(dc, hand, state, local, Map);
            _pointerTip = Map(state.X, state.Y);
            DrawHand(dc, state, _pointerTip.Value);
        }
        foreach (var o in s.Overlays.Where(o => o.Type == OverlayType.Magnifier))
            if (_timeline.OverlayOpacity(index, o, local) is > 0 and var strength) DrawMagnifier(dc, index, s, _timeline.Moved(o, local).Overlay, moving, moving is null ? ScreenNow(hand, image, local) : image, placed, screen, Map, scale, local, strength);
        if (moving is { } beside) DrawWebcam(dc, index, beside.Plan, local, _seenNow);
    }

    /// <summary>
    /// A blurred (pixelated) part of a picture, made once and kept: the same picture object frame after frame lets a
    /// still frame be found the same as the one before and reused, instead of drawn again.
    /// </summary>
    private BitmapSource? Pixelated(BitmapSource image, double x, double y, double w, double h)
    {
        var r = new Int32Rect((int)Math.Max(0, x), (int)Math.Max(0, y), 0, 0);
        r.Width = (int)Math.Min(image.PixelWidth - r.X, w);
        r.Height = (int)Math.Min(image.PixelHeight - r.Y, h);
        if (r.Width < 2 || r.Height < 2) return null;
        foreach (var (source, area, made) in _pixelated)
            if (ReferenceEquals(source, image) && area == r) return made;
        var crop = new CroppedBitmap(image, r);
        double k = Math.Max(1.0 / Math.Max(r.Width, r.Height), 1.0 / 14); // blocks of about 14 pixels
        var small = new TransformedBitmap(crop, new ScaleTransform(Math.Max(k, 2.0 / r.Width), Math.Max(k, 2.0 / r.Height)));
        small.Freeze();
        if (_pixelated.Count >= 8) _pixelated.RemoveAt(0);
        _pixelated.Add((image, r, small));
        return small;
    }

    private readonly List<(BitmapSource Source, Int32Rect Area, BitmapSource Made)> _pixelated = new();

    // ------------------------------------------------------------------ overlays drawn in frame space

    private void DrawArrow(DrawingContext dc, Point tail, Point tip, Color colour)
    {
        var d = tip - tail;
        if (d.Length < 2) return;
        d.Normalize();
        var side = new Vector(-d.Y, d.X);
        double head = 26 * U;
        var basePoint = tip - d * head;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(basePoint + side * head * 0.55, true, true);
            g.LineTo(basePoint - side * head * 0.55, true, true);
        }
        var outline = new Pen(Brushes.White, 12 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var line = new Pen(new SolidColorBrush(colour), 6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(outline, tail, basePoint);
        dc.DrawGeometry(Brushes.White, new Pen(Brushes.White, 6 * U) { LineJoin = PenLineJoin.Round }, geometry);
        dc.DrawLine(line, tail, basePoint);
        dc.DrawGeometry(new SolidColorBrush(colour), null, geometry);
    }

    /// <summary>A pointer arrow (white with a dark outline), its tip at <paramref name="tip"/>.</summary>
    private void DrawPointer(DrawingContext dc, Point tip, double scale)
    {
        double k = 1.6 * U * scale;
        var pts = new[] { (0, 0), (0, 25), (6, 19.5), (10.5, 29.5), (14.5, 27.7), (10.2, 18), (18, 18) };
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(tip.X, tip.Y), true, true);
            foreach (var (px, py) in pts.Skip(1)) g.LineTo(new Point(tip.X + px * k, tip.Y + py * k), true, true);
        }
        var shadow = geometry.Clone();
        shadow.Transform = new TranslateTransform(2 * U, 3 * U);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), null, shadow);
        dc.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)), 1.6 * U) { LineJoin = PenLineJoin.Round }, geometry);
    }

    private void DrawCallout(DrawingContext dc, Point at, string text, Color colour, Overlay? o = null, double local = 1e6)
    {
        var t = Text(text, 30 * U, Brushes.White, SemiBold, _width * 0.35, 3);
        var hand = ByHand.Is(o?.Write) && !PrintHands ? LabelWords(o!, 34 * U, _width * 0.35) : null;
        double pad = 16 * U, wide = hand?.Width ?? t.Width, high = hand?.Height ?? t.Height;
        var box = new Rect(at.X + 36 * U, at.Y - high - pad * 2 - 30 * U, wide + pad * 2, high + pad * 1.6);
        if (box.Right > _width - 20 * U) box.X = at.X - 36 * U - box.Width;
        if (box.Top < 20 * U) box.Y = at.Y + 30 * U;
        var anchor = new Point(box.X < at.X ? box.Right : box.X, box.Y + box.Height / 2);
        if (hand is not null) { DrawLabelByHand(dc, box, hand, colour, o!, local, (at, anchor)); return; }
        dc.DrawLine(new Pen(new SolidColorBrush(colour), 3 * U), at, anchor);
        dc.DrawEllipse(new SolidColorBrush(colour), new Pen(Brushes.White, 2.5 * U), at, 8 * U, 8 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xEE, 0x11, 0x18, 0x27)), new Pen(new SolidColorBrush(colour), 2.5 * U), box, 12 * U, 12 * U);
        Put(dc, t, new Point(box.X + pad, box.Y + pad * 0.8));
    }

    private void DrawBanner(DrawingContext dc, Overlay o, Point? at, double local = 1e6)
    {
        var t = Text(o.Text ?? "", 40 * U, Brushes.White, Bold, _width * 0.7, 3);
        var hand = ByHand.Is(o.Write) && !PrintHands ? LabelWords(o, 44 * U, _width * 0.7) : null;
        double pad = 22 * U;
        double w = (hand?.Width ?? t.Width) + pad * 2 + 8 * U, h = (hand?.Height ?? t.Height) + pad * 1.4;
        double x = (_width - w) / 2;
        double y = o.Place switch
        {
            TextPlace.Center => SafeTop + (SafeBottom - SafeTop - h) / 2,
            TextPlace.Bottom => SafeBottom - h - (C.Canvas.Captions ? CaptionRoom : 140 * U), // above two lines of captions
            _ => TopMargin(48 * U),
        };
        // Beside the edge it stays whole.
        if (at is { } p) (x, y) = (Math.Clamp(p.X - w / 2, 12 * U, Math.Max(12 * U, _width - w - 12 * U)), Math.Clamp(p.Y - h / 2, 12 * U, Math.Max(12 * U, _height - h - 12 * U)));
        var box = new Rect(x, y, w, h);
        if (hand is not null) { DrawLabelByHand(dc, box, hand, ColourOf(o.Color, Accent), o, local); return; }
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, box, 14 * U, 14 * U);
        dc.DrawRectangle(new SolidColorBrush(ColourOf(o.Color, Accent)), null, new Rect(box.X, box.Y + 10 * U, 6 * U, box.Height - 20 * U));
        Put(dc, t, new Point(box.X + pad + 8 * U, box.Y + pad * 0.7));
    }

    /// <summary>Where a scene's caption bar starts (its top edge) in the caption style chosen: content is kept above it.</summary>
    private double CaptionTop(string caption) => C.Canvas.CaptionStyle switch
    {
        CaptionStyle.Pill => SafeBottom - Text(caption, 32 * U, Brushes.White, SemiBold, BesideLogo(CaptionWidest, 84 * U, centred: true).Widest, 2).Height - 28 * U - (C.Canvas.Captions ? CaptionRoom : 50 * U),
        CaptionStyle.Minimal => SafeBottom - Text(caption, 36 * U, Brushes.White, Bold, BesideLogo(CaptionWidest, 0).Widest, 2).Height - (C.Canvas.Captions ? CaptionRoom + 10 * U : 64 * U),
        _ => SafeBottom - Text(caption, 34 * U, Brushes.White, SemiBold, BesideLogo(CaptionBarWidest, 54 * U).Widest, 2).Height - 22 * U * 1.4 - (C.Canvas.Captions ? CaptionRoom : 54 * U),
    };

    /// <summary>The widest the words of a caption bar are. Other shapes than the wide one keep the bar, with its padding, clear of the buttons down the right of a vertical video.</summary>
    private double CaptionBarWidest => Shape == VideoShape.Wide ? _width * 0.8 : CaptionWidest - 32 * U;

    /// <summary>
    /// Where a scene's own line begins and how wide its words may be: as usual, or beside a logo that stands at the
    /// bottom. With captions the line is higher than a logo reaches.
    /// </summary>
    /// <param name="round">How much wider than its words the line is, with what is drawn round them.</param>
    private (double Left, double Widest) BesideLogo(double widest, double round, bool centred = false)
    {
        double left = _width * 0.06;
        if (C.Canvas.Captions || C.Brand.LogoCorner is not (Corner.BottomLeft or Corner.BottomRight) || Logo() is not { } logo) return (left, widest);
        bool atLeft = C.Brand.LogoCorner == Corner.BottomLeft;
        double from = atLeft && !centred ? Math.Max(left, logo.At.Right + 16 * U) : left;
        // One in the middle keeps as much room at its other side, so that it stays in the middle.
        double room = centred ? _width - 2 * (atLeft ? logo.At.Right + 16 * U : _width - logo.At.Left + 16 * U) - round
            : atLeft ? widest - (from - left) : logo.At.Left - 16 * U - left - round;
        // A logo across most of the frame leaves no room beside it.
        return room < _width * 0.25 ? (left, widest) : (from, Math.Min(widest, room));
    }

    private void DrawCaption(DrawingContext dc, string caption)
    {
        if (C.Canvas.CaptionStyle == CaptionStyle.Pill)
        {
            var p = Text(caption, 32 * U, Brushes.White, SemiBold, BesideLogo(CaptionWidest, 84 * U, centred: true).Widest, 2);
            double padX = 30 * U, padY = 14 * U;
            var pill = new Rect((_width - p.Width) / 2 - padX - 12 * U, SafeBottom - p.Height - padY * 2 - (C.Canvas.Captions ? CaptionRoom : 50 * U), p.Width + padX * 2 + 24 * U, p.Height + padY * 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), new Pen(new SolidColorBrush(Accent), 2 * U), pill, pill.Height / 2, pill.Height / 2);
            dc.DrawEllipse(new SolidColorBrush(Accent), null, new Point(pill.X + padX * 0.7, pill.Y + pill.Height / 2), 6 * U, 6 * U);
            Put(dc, p, new Point(pill.X + padX + 12 * U, pill.Y + padY));
            return;
        }
        if (C.Canvas.CaptionStyle == CaptionStyle.Minimal)
        {
            var (from, room) = BesideLogo(CaptionWidest, 0);
            var m = Text(caption, 36 * U, Brushes.White, Bold, room, 2);
            var at = new Point(from, SafeBottom - m.Height - (C.Canvas.Captions ? CaptionRoom + 10 * U : 64 * U));
            var shade = Text(caption, 36 * U, new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), Bold, room, 2);
            Put(dc, shade, new Point(at.X + 2 * U, at.Y + 3 * U));
            Put(dc, m, at);
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(at.X, at.Y + m.Height + 8 * U, Math.Min(m.Width, 120 * U), 5 * U));
            return;
        }
        var (left, widest) = BesideLogo(CaptionBarWidest, 54 * U);
        var t = Text(caption, 34 * U, Brushes.White, SemiBold, widest, 2);
        double pad = 22 * U;
        var bar = new Rect(left, SafeBottom - t.Height - pad * 1.4 - (C.Canvas.Captions ? CaptionRoom : 54 * U),Math.Min(_width * 0.88, t.Width + pad * 2 + 10 * U), t.Height + pad * 1.4);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x0B, 0x11, 0x1C)), null, bar, 12 * U, 12 * U);
        dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(bar.X, bar.Y, 7 * U, bar.Height));
        Put(dc, t, new Point(bar.X + pad + 10 * U, bar.Y + pad * 0.7));
    }

    private void DrawBrand(DrawingContext dc)
    {
        if (Logo() is { } logo)
        {
            dc.PushOpacity(0.9);
            dc.DrawImage(logo.Picture, logo.At);
            dc.Pop();
        }
        if (ChannelName() is { } name) Put(dc, name.Text, name.At.TopLeft);
    }

    /// <summary>The logo and where it is drawn; null for a video without one.</summary>
    private (BitmapSource Picture, Rect At)? Logo()
    {
        if (Image(C.Brand.Logo, LogoSize, standIn: false) is not { } logo) return null;
        double h = 64 * U, w = h * logo.PixelWidth / Math.Max(1, logo.PixelHeight);
        return (logo, new Rect(CornerPoint(C.Brand.LogoCorner, w, h, 30 * U), new Size(w, h)));
    }

    /// <summary>The channel's name and where it is drawn; null for a video without one.</summary>
    private (FormattedText Text, Rect At)? ChannelName()
    {
        if (C.Brand.Watermark is not { Length: > 0 } mark) return null;
        var t = Text(mark, 24 * U, new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), SemiBold, _width * 0.4, 1);
        var p = CornerPoint(WatermarkCorner, t.Width, t.Height, 26 * U);
        // A logo in the same corner keeps its place: the name goes under it at the top (also when a vertical video has moved the name there), and above it at the bottom.
        if (WatermarkCorner == C.Brand.LogoCorner && Logo() is { } logo)
            p.Y = WatermarkCorner is Corner.TopLeft or Corner.TopRight ? Math.Max(p.Y, logo.At.Bottom + 10 * U) : Math.Min(p.Y, logo.At.Top - t.Height - 10 * U);
        return (t, new Rect(p, new Size(t.Width, t.Height)));
    }

    /// <summary>Where the logo and the channel's name are in a corner: none, one or both, the logo first.</summary>
    private IEnumerable<Rect> BrandIn(Corner corner)
    {
        var (logo, name) = _brandAt ??= new(Logo()?.At, ChannelName()?.At);
        if (C.Brand.LogoCorner == corner && logo is { } picture) yield return picture;
        if (WatermarkCorner == corner && name is { } words) yield return words;
    }

    private sealed record BrandPlaces(Rect? Logo, Rect? Name);
    private BrandPlaces? _brandAt;

    private Point CornerPoint(Corner corner, double w, double h, double margin) => corner switch
    {
        Corner.TopLeft => new Point(margin, TopMargin(margin)),
        Corner.BottomLeft => new Point(margin, SafeBottom - h - margin - 8 * U),
        Corner.BottomRight => new Point(_width - w - margin, SafeBottom - h - margin - 8 * U),
        _ => new Point(_width - w - margin, TopMargin(margin)),
    };

    // ------------------------------------------------------------------ cards

    /// <summary>Dark text on light backgrounds, white on dark ones (whichever reads better).</summary>
    private Brush CardText => ContrastOn(ColourOf(C.Canvas.Background, Colors.Black));

    /// <summary>
    /// The accent colour for words on the background: the accent itself when it reads (3 : 1 or more for large text,
    /// 4.5 : 1 for small), otherwise the accent taken toward the card text's colour until it does, so its hue stays.
    /// The background is judged where it is lightest (its top or, for a gradient, its bottom), so it reads all the way.
    /// </summary>
    private Brush AccentOn(double need = 3)
    {
        var back = ColourOf(C.Canvas.Background, Colors.Black);
        var other = C.Canvas.Background2 is { Length: > 0 } second ? ColourOf(second, back) : back;
        var toward = ((SolidColorBrush)CardText).Color;
        var c = Accent;
        double Worst(Color x) => Math.Min(LookCheck.Contrast(x, back), LookCheck.Contrast(x, other));
        for (double k = 0.1; Worst(c) < need && k <= 1.001; k += 0.1)
            c = Color.FromRgb((byte)(Accent.R + (toward.R - Accent.R) * k), (byte)(Accent.G + (toward.G - Accent.G) * k), (byte)(Accent.B + (toward.B - Accent.B) * k));
        return new SolidColorBrush(c);
    }

    private Brush AccentOnBackground => AccentOn();

    /// <summary>
    /// The ink for text on <paramref name="c"/>: white or near-black, whichever has the higher contrast ratio with it
    /// (a mid blue takes dark text: white on it would be 3.5 : 1, too faint for small numbers and labels).
    /// </summary>
    private static Brush ContrastOn(Color c) => InkOn(c) == Ink ? InkBrush : Brushes.White;

    /// <summary>The colour of text on a background: dark on a light one, white on a dark one.</summary>
    public static Color InkOn(Color background) => LookCheck.Contrast(background, Ink) > LookCheck.Contrast(background, Colors.White) ? Ink : Colors.White;

    private static readonly Color Ink = Color.FromRgb(0x0F, 0x17, 0x2A);
    private static readonly Brush InkBrush = Frozen(new SolidColorBrush(Ink));

    /// <summary>A title card in the canvas's (or the scene's) layout and animation.</summary>
    private void DrawCard(DrawingContext dc, Scene s, double local)
    {
        var layout = s.Layout ?? C.Canvas.CardLayout;
        var animation = s.Animation ?? C.Canvas.CardAnimation;
        double appear = VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
        var (full, marks) = MarkedTitle(s.Title);
        var shownTitle = animation == CardAnimation.Typewriter && !_poster
            ? full[..(int)Math.Round(full.Length * Math.Clamp((local - 0.15) / Math.Min(1.2, 0.05 * full.Length + 0.3), 0, 1))]
            : full;
        bool split = layout == CardLayout.Split;
        double textWidth = _width * (split ? 0.5 : layout == CardLayout.Left ? 0.72 : _poster ? 0.86 : 0.8);
        var onPanel = ContrastOn(Accent);
        // The accent word: in the accent colour, or on the accent panel in the panel's text colour.
        var accentText = split ? onPanel : new SolidColorBrush(Accent);
        // A title with a picture in its letters is as large as its words allow.
        bool filled = TitleFillOf(s) is not null;
        var titleFace = filled ? HeavyFace : Bold;
        double titleSize = (_poster ? 120 : 72) * U;
        if (filled) titleSize = FilledSize(full, marks, textWidth, (SafeBottom - SafeTop) * (s.Subtitle is { Length: > 0 } ? 0.54 : 0.64), titleSize);
        var measure = Marked(Text(full.Length == 0 ? " " : full, titleSize, Brushes.White, titleFace, textWidth, 3), marks, accentText);
        var titleInk = split ? onPanel : TitleInk(s, CardText, layout == CardLayout.Centered ? (_width - measure.Width) / 2 : _width * 0.08, measure.Width);
        var title = Marked(Text(shownTitle.Length == 0 ? " " : shownTitle, titleSize, titleInk, titleFace, textWidth, 3), marks, accentText);
        var subtitle = s.Subtitle is { Length: > 0 } sub ? Text(TitleWords(sub), (_poster ? 44 : 34) * U, split ? onPanel : AccentOnBackground, SemiBold, textWidth, 2) : null;
        // Centred words that need more than one line: each line in the middle, and the lines about as long as each other.
        // (Typed words grow from the left, so theirs stay lined up at the left.)
        if (layout == CardLayout.Centered)
        {
            if (animation != CardAnimation.Typewriter || _poster) { InTheMiddle(measure, full); InTheMiddle(title, full); }
            if (subtitle is not null) InTheMiddle(subtitle, s.Subtitle!);
        }
        double gap = 28 * U;
        double total = measure.Height + (subtitle is null ? 0 : subtitle.Height + gap) + 40 * U;

        if (split)
        {
            // An accent panel slides in from the left and holds the text; the rest stays the background.
            double panel = _width * 0.58 * (animation == CardAnimation.Wipe || animation == CardAnimation.Rise ? VideoPlan.Ease(Math.Clamp(local / 0.5, 0, 1)) : 1);
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(0, 0, panel, _height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), null, new Rect(panel - 10 * U, 0, 10 * U, _height));
        }

        double x0 = layout == CardLayout.Centered ? 0 : _width * 0.08;
        double y = SafeTop + (SafeBottom - SafeTop - total) / 2;
        double opacity = appear, dy = 0, scale = 1;
        switch (animation)
        {
            case CardAnimation.Rise: dy = (1 - appear) * 30 * U; break;
            case CardAnimation.Zoom: scale = 0.8 + 0.2 * appear; break;
            case CardAnimation.Wipe: opacity = 1; break;
            case CardAnimation.Typewriter: opacity = 1; break;
            case CardAnimation.Words: opacity = 1; break;
        }
        bool words = animation == CardAnimation.Words && !_poster;
        if (_poster) (opacity, dy, scale) = (1, 0, 1);
        double X(FormattedText t) => layout == CardLayout.Centered ? (_width - (t.TextAlignment == TextAlignment.Center ? t.MaxTextWidth : t.Width)) / 2 : x0;

        dc.PushOpacity(opacity);
        dc.PushTransform(new ScaleTransform(scale, scale, _width / 2.0, _height / 2.0));
        if (animation == CardAnimation.Wipe && !_poster)
        {
            double reveal = VideoPlan.Ease(Math.Clamp(local / 0.7, 0, 1));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, _width * reveal, _height)));
        }
        y += dy;
        if (subtitle is not null)
        {
            // Words: the small line above the title fades up first.
            double first = words ? VideoPlan.Ease(Math.Clamp(local / 0.45, 0, 1)) : 1;
            if (words) dc.PushOpacity(first);
            Put(dc, subtitle, new Point(X(subtitle), y + (1 - first) * 14 * U));
            if (words) dc.Pop();
            y += subtitle.Height + gap;
        }
        int wordCount = full.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        double landed = words ? 0.35 + 0.075 * wordCount : animation == CardAnimation.Typewriter ? 0.3 + Math.Min(1.2, 0.05 * full.Length + 0.3) : 0.6;
        titleInk = FillTitle(s, measure, new Point(X(measure), y), titleSize, local, title, marks, accentText) ?? titleInk;
        DrawTitleLight(dc, s, measure, new Point(X(measure), y), local - landed);
        if (words) DrawRisingWords(dc, full, titleSize, titleInk, titleFace, textWidth,
            layout == CardLayout.Centered, layout == CardLayout.Centered ? (_width - textWidth) / 2 : x0, y, local - 0.15, 3, marks, accentText);
        else
        {
            // Highlighter strokes wipe in once the title has arrived (typed: once the marked words are typed).
            DrawHighlights(dc, title, new Point(X(measure), y), marks, HighlightIn(local, 3));
            Put(dc, title, new Point(X(measure), y));
        }
        if (animation == CardAnimation.Typewriter && shownTitle.Length < full.Length && !_poster && (int)(local * 3) % 2 == 0)
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(X(measure) + title.WidthIncludingTrailingWhitespace + 4 * U, y + 10 * U, 6 * U, title.Height - 20 * U));
        // The letters stand where the whole title does, however they arrived.
        DrawTitleSweep(dc, s, measure, new Point(X(measure), y), local - landed);
        y += measure.Height + gap;
        double line = 160 * U * (_poster ? 1 : words ? VideoPlan.Ease(Math.Clamp((local - 0.3 - 0.075 * wordCount) / 0.5, 0, 1)) : appear);
        double lineX = layout == CardLayout.Centered ? (_width - line) / 2 : x0;
        dc.DrawRoundedRectangle(split ? onPanel : new SolidColorBrush(Accent), null, new Rect(lineX, y, line, 7 * U), 3.5 * U, 3.5 * U);
        if (animation == CardAnimation.Wipe && !_poster) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private readonly Dictionary<(string Text, double Width, double Height), double> _balanced = new();

    /// <summary>
    /// Puts each line of wrapped words in the middle, and makes the room narrower until just before one more line would
    /// be needed, so no line holds a lonely word. Words on one line are left as they are.
    /// </summary>
    private void InTheMiddle(FormattedText t, string words)
    {
        double widest = t.MaxTextWidth, height = t.Height;
        var key = (words, widest, height);
        if (!_balanced.TryGetValue(key, out double room))
        {
            // Tried without a limit to the lines: a narrower room must never cost the last words.
            int most = t.MaxLineCount;
            (t.MaxLineCount, t.MaxTextWidth) = (int.MaxValue, 100_000);
            bool wraps = t.Height < height * 0.9;
            double whole = t.Width;
            room = widest;
            if (wraps)
                for (double tried = Math.Max(widest * 0.3, whole / Math.Max(2, Math.Round(height / t.Height)) * 0.96); tried < widest; tried += widest * 0.02)
                {
                    t.MaxTextWidth = tried;
                    if (t.Height <= height * 1.02 && t.MinWidth <= tried) { room = tried; break; }
                }
            t.MaxLineCount = most;
            if (_balanced.Count > 200) _balanced.Clear();
            _balanced[key] = wraps ? room : room = 0;
        }
        t.MaxTextWidth = room > 0 ? room : widest;
        if (room > 0) t.TextAlignment = TextAlignment.Center;
    }

    /// <summary>
    /// A card in two columns: a small heading, the title and its points on the left, the points appearing one at a
    /// time (the latest bright, earlier ones dimmed so the eye knows where to look); the scene's picture on the
    /// right, popping in on a soft glow and floating gently. Without a picture the text takes the width.
    /// </summary>
    private void DrawPictureCard(DrawingContext dc, int index, Scene s, double local)
    {
        var picture = Image(s.Image, fix: FixOf(s));
        double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
        bool countdown = s.Countdown is > 0;
        double left = _width * 0.07, column = _width * (picture is null && !countdown ? 0.78 : 0.43);
        var accent = new SolidColorBrush(Accent);
        var eyebrow = s.Subtitle is { Length: > 0 } sub ? Text(sub.ToUpperInvariant(), 26 * U, AccentOn(4.5), Bold, column, 2) : null;   // small: it needs 4.5 : 1
        var (titleText, titleMarks) = MarkedTitle(s.Title);
        var title = Marked(Text(titleText.Length > 0 ? titleText : " ", 62 * U, CardText, TitleFillOf(s) is null ? Bold : HeavyFace, column, 3), titleMarks, new SolidColorBrush(Accent));
        if ((s.TitleColors ?? C.Canvas.TitleColors) is { Count: 2 }) title = Marked(Text(titleText.Length > 0 ? titleText : " ", 62 * U, TitleInk(s, CardText, left, title.Width), Bold, column, 3), titleMarks, new SolidColorBrush(Accent));
        var points = s.Points.Select(p => Text(p.Text, 34 * U, CardText, SemiBold, column - 64 * U, 3)).ToList();

        double gap = 20 * U, pointGap = 26 * U;
        double total = (eyebrow is null ? 0 : eyebrow.Height + gap) + title.Height + 40 * U + points.Sum(p => p.Height + pointGap);
        double top = SafeTop + (C.Canvas.Captions ? 120 * U : 90 * U), bottom = SafeBottom - (C.Canvas.Captions ? 150 * U : 90 * U);
        // Below the key-term labels that show over this card, when the words still fit there; else they stay, under a
        // label for a moment.
        var terms = TermRoom(index);
        if (!terms.IsEmpty && terms.Right + 24 * U > left && terms.Bottom + 24 * U + total <= bottom)
            top = Math.Max(top, terms.Bottom + 24 * U);
        double y = Math.Max(top, top + (bottom - top - total) / 2);

        // The words change only while they appear, but the picture beside them floats in every frame: they are kept
        // as a picture and drawn again only when they change.
        DrawFlattened(dc, dc =>
        {
            dc.PushOpacity(appear);
            dc.PushTransform(new TranslateTransform(0, (1 - appear) * 24 * U));
            if (eyebrow is not null)
            {
                dc.DrawRoundedRectangle(accent, null, new Rect(left, y + 4 * U, 6 * U, eyebrow.Height - 8 * U), 3 * U, 3 * U);
                Put(dc, eyebrow, new Point(left + 20 * U, y));
                y += eyebrow.Height + gap;
            }
            FillTitle(s, title, new Point(left, y), 62 * U, local, title, titleMarks, accent);
            DrawTitleLight(dc, s, title, new Point(left, y), local - 0.6);
            DrawHighlights(dc, title, new Point(left, y), titleMarks, HighlightIn(local, 3));
            Put(dc, title, new Point(left, y));
            DrawTitleSweep(dc, s, title, new Point(left, y), local - 0.6);
            y += title.Height + 18 * U;
            dc.DrawRoundedRectangle(accent, null, new Rect(left, y, 120 * U * appear, 6 * U), 3 * U, 3 * U);
            y += 40 * U;
            dc.Pop();
            dc.Pop();

            int latest = -1;
            for (int i = 0; i < points.Count; i++) if (_poster || local >= _timeline.PointStart(index, i)) latest = i;
            for (int i = 0; i < points.Count; i++)
            {
                double a = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - _timeline.PointStart(index, i)) / 0.45, 0, 1));
                if (a > 0)
                {
                    double focus = i == latest || _poster ? 1 : 0.5;
                    double x = left + (1 - a) * 36 * U;
                    dc.PushOpacity(a * focus);
                    double r = 19 * U, cy = y + Math.Min(points[i].Height / 2, 26 * U);
                    // Ticked off: a ✓ on green in place of the number, so a goal reads as done without its colour too.
                    // A point gone by is a ring with its number in the text's colour: a dark number on a dimmed disc
                    // would be too faint to read.
                    var badge = s.Ticks ? Right : Accent;
                    bool past = focus < 1;
                    if (past) dc.DrawEllipse(null, new Pen(new SolidColorBrush(badge), 2.5 * U), new Point(x + r, cy), r - 1.25 * U, r - 1.25 * U);
                    else dc.DrawEllipse(s.Ticks ? new SolidColorBrush(badge) : accent, null, new Point(x + r, cy), r, r);
                    var number = Text(s.Ticks ? "✓" : (i + (s.FirstLineNumber ?? 1)).ToString(CultureInfo.InvariantCulture), 22 * U, past ? CardText : ContrastOn(badge), Bold, 60 * U, 1);
                    Put(dc, number, new Point(x + r - number.Width / 2, cy - number.Height / 2));
                    Put(dc, points[i], new Point(x + 64 * U, y));
                    dc.Pop();
                }
                y += points[i].Height + pointGap;
            }
        });

        if (countdown)
        {
            DrawCountdown(dc, index, s, local, new Rect(_width * 0.53, top, _width * 0.41, bottom - top));
            return;
        }
        if (picture is null) return;
        var area = new Rect(_width * 0.53, top, _width * 0.41, bottom - top);
        double scale = Math.Min(area.Width / picture.PixelWidth, area.Height / picture.PixelHeight);
        double w = picture.PixelWidth * scale, h = picture.PixelHeight * scale;
        double pop = _poster ? 1 : Math.Clamp((local - 0.15) / 0.6, 0, 1);
        double grow = pop < 1 ? 0.9 + 0.1 * (1 + 2.2 * Math.Pow(pop - 1, 3) + 1.2 * Math.Pow(pop - 1, 2)) : 1; // eases out with a little overshoot
        double cx = area.X + area.Width / 2, cyPic = area.Y + area.Height / 2 + (_poster ? 0 : Math.Sin(local * 1.4) * 5 * U);
        var glow = new RadialGradientBrush(Color.FromArgb(0x38, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B));
        dc.PushOpacity(Math.Min(1, pop * 1.5));
        dc.DrawEllipse(glow, null, new Point(cx, cyPic), w * 0.62, h * 0.62);
        var placed = new Rect(cx - w * grow / 2, cyPic - h * grow / 2, w * grow, h * grow);
        if (!DrawOnGrid(dc, picture, placed, placed))
        {
            dc.PushTransform(new ScaleTransform(grow, grow, cx, cyPic));
            dc.DrawImage(picture, new Rect(cx - w / 2, cyPic - h / 2, w, h));
            dc.Pop();
        }
        dc.Pop();
    }

    /// <summary>Thinking time on a card in two columns: a large ring beside the words.</summary>
    private void DrawCountdown(DrawingContext dc, int index, Scene s, double local, Rect area)
    {
        double total = s.Countdown ?? 0;
        double elapsed = _poster ? -1 : local - _timeline.CountdownStart(index);
        double r = Math.Min(area.Width, area.Height) * 0.32;
        var centre = new Point(area.X + area.Width / 2, area.Y + area.Height / 2 - 20 * U);
        double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - 0.2) / 0.6, 0, 1));
        DrawCountdownRing(dc, total, elapsed, s.CountdownLabel, centre, r, appear, area.Width, 30 * U);
    }

    private static readonly Color CodeBack = Color.FromRgb(0x0D, 0x11, 0x17);
    private static readonly Color CodeText = Color.FromRgb(0xE6, 0xED, 0xF3);
    private static readonly Color CodeKeyword = Color.FromRgb(0xFF, 0x7B, 0x72);
    private static readonly Color CodeType = Color.FromRgb(0x79, 0xC0, 0xFF);
    private static readonly Color CodeString = Color.FromRgb(0xA5, 0xD6, 0xFF);
    // Comments: quieter than the code, yet 4.5 : 1 or better on a marked line's amber tint as well as on the window.
    private static readonly Color CodeComment = Color.FromRgb(0x95, 0x9E, 0xA8);
    private static readonly Color CodeNumber = Color.FromRgb(0xF2, 0xCC, 0x60);
    private static readonly Color CodeMethod = Color.FromRgb(0xD2, 0xA8, 0xFF);

    private static readonly Typeface PlainCode = new(new FontFamily("Consolas, Cascadia Mono, Courier New"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>
    /// Where a code scene's window goes in <paramref name="area"/> and how large its text is: as large as its longest
    /// line and its number of lines allow, and no larger than reads well. A picture beside the code takes the right.
    /// </summary>
    private (Rect Panel, double Size, Rect PictureArea, string[] Lines) CodeWindowIn(int index, Scene s, Rect area, string[]? fit = null)
    {
        var lines = CompositionTimeline.CodeLines(s);
        // A change to the code: room for the lines before and after, as they show while it happens.
        var diff = s.Before is not null ? _timeline.Lesson(index)?.Diff : null;
        if (diff is not null) lines = diff.Lines.Select(l => l.Text).ToArray();
        var (panel, size, pictureArea) = CodeWindowFor(s, fit ?? lines, area);
        return (panel, size, pictureArea, lines);
    }

    /// <summary>The code window for <paramref name="lines"/> of a scene's code in <paramref name="area"/> (see <see cref="CodeWindowIn"/>).</summary>
    private (Rect Panel, double Size, Rect PictureArea) CodeWindowFor(Scene s, string[] lines, Rect area)
    {
        bool console = ReferenceEquals(Keywords(s.Language), ConsoleWords);
        bool plain = C.Canvas.CodeWindow == CodeWindow.Plain && !console;
        // A picture beside the code (the screen the code makes, say): the code takes the left, the picture the right.
        Rect pictureArea = default;
        if (Image(s.Image, fix: FixOf(s)) is not null)
        {
            double gap = 30 * U, share = 0.36;
            pictureArea = new Rect(area.Right - area.Width * share, area.Y, area.Width * share, area.Height);
            area = new Rect(area.X, area.Y, Math.Max(1, area.Width * (1 - share) - gap), area.Height);
        }
        bool menus = plain && C.Canvas.CodeMenus;
        double chrome = 44 * U + (menus ? 36 * U : 0), statusBar = menus ? 32 * U : 0;
        int longest = Math.Max(24, lines.Max(l => l.Length) + (plain ? 3 : 5));
        double size = Math.Min(46 * U, Math.Min((area.Height - chrome - statusBar - 40 * U) / (lines.Length * 1.5), (area.Width - 60 * U) / (longest * 0.6)));
        size = Math.Max(10 * U, size);
        double panelW = Math.Min(area.Width, longest * size * 0.6 + (plain ? 50 : 100) * U);
        double panelH = Math.Min(area.Height, chrome + lines.Length * size * 1.5 + 40 * U + statusBar);
        return (new Rect(area.X + (area.Width - panelW) / 2, area.Y + (area.Height - panelH) / 2, panelW, panelH), size, pictureArea);
    }

    /// <summary>
    /// For checks: a code scene's text size (at 1080 high), and the size it would have with its longest line broken in
    /// two near its middle, with the line's number and length. Null for other scenes and for code of one line.
    /// </summary>
    internal (double Size, double Broken, int Line, int Length, string BreakAfter)? LongestLine(int index)
    {
        var s = C.Scenes[index];
        if (s.Kind != SceneKind.Code) return null;
        var area = LessonArea(index);
        string[]? fit = null;
        if (s.Wrong is not null) (area, _, fit) = WrongAndRight(index, s);
        var (_, size, _, lines) = CodeWindowIn(index, s, area, fit);
        if (lines.Length == 0) return null;
        int at = 0;
        for (int i = 1; i < lines.Length; i++) if (lines[i].Length > lines[at].Length) at = i;
        string line = lines[at];
        // Where a person would break it: after a comma, an opening bracket or an operator, nearest the middle.
        int cut = -1;
        for (int k = 1; k < line.Length - 1; k++)
            if ((line[k - 1] is ',' or '(' or '=' or '+' or '&' or '|' or '?' or ':') && line[k] == ' '
                && (cut < 0 || Math.Abs(k - line.Length / 2) < Math.Abs(cut - line.Length / 2)))
                cut = k;
        if (cut < 0) return null;
        string indent = new string(' ', line.Length - line.TrimStart().Length + 4);
        var broken = lines.Take(at).Append(line[..cut].TrimEnd()).Append(indent + line[cut..].TrimStart()).Concat(lines.Skip(at + 1)).ToArray();
        double after = CodeWindowFor(s, broken, area).Size;
        double toHd = 1080.0 / Math.Min(_width, _height);
        return (size * toHd, after * toHd, at + 1, line.Length, line[..cut].TrimEnd() is var head && head.Length > 0 ? head[^1].ToString() : "");
    }

    /// <summary>
    /// A code window in a desktop look: a title bar with the file name and the minimise, maximise and close buttons.
    /// "Dark": a dark editor with line numbers and syntax colours. "Plain": the light plain-text editor look — menu bar
    /// (File, Edit, View), black text on white, no colours, and a status bar with the caret's line and column.
    /// Code is typed in line by line when revealing, with a blinking caret.
    /// </summary>
    /// <summary>
    /// Draws a scene's code window and returns where it is. <paramref name="area"/> places it (the scene's lesson area
    /// unless given); <paramref name="fit"/> sizes it as if it held those lines (two windows side by side get one text
    /// size); <paramref name="whole"/> shows every line at once.
    /// </summary>
    private Rect DrawCode(DrawingContext dc, int index, Scene s, double local, Rect? area = null, string[]? fit = null, bool whole = false)
    {
        var diff = s.Before is not null ? _timeline.Lesson(index)?.Diff : null;
        bool console = ReferenceEquals(Keywords(s.Language), ConsoleWords);
        bool plain = C.Canvas.CodeWindow == CodeWindow.Plain && !console;
        var picture = Image(s.Image, fix: FixOf(s));
        var (panel, size, pictureArea, lines) = CodeWindowIn(index, s, area ?? LessonAreaAt(index, local), fit);
        bool menus = plain && C.Canvas.CodeMenus;
        double titleBar = 44 * U, menuBar = menus ? 36 * U : 0, statusBar = menus ? 32 * U : 0;
        double chrome = titleBar + menuBar;
        double lineHeight = size * 1.5;
        double corner = 8 * U;
        // The text, typed in when revealing.
        double shown = whole ? lines.Length : _timeline.CodeShown(index, local);
        double top = panel.Y + chrome + 20 * U;
        double codeX = plain ? panel.X + 22 * U : panel.X + 20 * U + size * 0.6 * 4;

        // In focus: each span's share (0 to 1), faded in and out; spans back to back cross over, so the camera moves
        // straight from one to the next. Its lines are marked and, with zoom, the camera moves in on them until they
        // fill about half the frame, as a person leans in to read. Code typed in waits for the lines first.
        var spans = diff is null ? _timeline.Lesson(index)?.Focus ?? [] : [];
        var shares = new double[spans.Count];
        for (int j = 0; j < spans.Count; j++)
        {
            var f = spans[j];
            if (f.To >= lines.Length || shown < f.To + 1) continue;
            bool joinedBefore = j > 0 && spans[j - 1].End >= f.Start - 0.05;
            bool joinedAfter = j + 1 < spans.Count && spans[j + 1].Start <= f.End + 0.05;
            double rise = joinedBefore ? Math.Clamp((local - f.Start + 0.25) / 0.5, 0, 1) : Math.Clamp((local - f.Start) / 0.35, 0, 1);
            double fall = double.IsPositiveInfinity(f.End) ? 1
                : joinedAfter ? Math.Clamp((f.End + 0.25 - local) / 0.5, 0, 1) : Math.Clamp((f.End - local) / 0.35, 0, 1);
            shares[j] = Math.Min(rise, fall);
        }
        // The camera: a blend of each span's close-up by its share (the whole window where no span is shown).
        double scale = 1, moveX = 0, moveY = 0, pushed = 0;
        if (area is null && s.Wrong is null)
            for (int j = 0; j < spans.Count; j++)
            {
                if (shares[j] <= 0 || !spans[j].Zoom) continue;
                var f = spans[j];
                int widest = 1;
                for (int i = f.From; i <= f.To; i++) widest = Math.Max(widest, lines[i].TrimEnd().Length);
                var box = new Rect(panel.X, top + f.From * lineHeight - size * 0.15,
                    Math.Min(panel.Width, codeX + widest * size * 0.6 + size - panel.X), (f.To - f.From + 1) * lineHeight);
                var stage = LessonArea(index);
                double z = Math.Clamp(Math.Min(stage.Height * 0.5 / box.Height, stage.Width * 0.9 / box.Width), 1, 2.2);
                double e = VideoPlan.Ease(shares[j]);
                pushed += e;
                scale += e * (z - 1);
                moveX += e * (stage.X + stage.Width / 2 - (box.X + box.Width / 2) * z);
                moveY += e * (stage.Y + stage.Height / 2 - (box.Y + box.Height / 2) * z);
            }
        bool zoomed = scale > 1.0001;
        // The close-up reaches the corners: the chapter sign makes way while it is on.
        _codeZoom = Math.Max(_codeZoom, Math.Min(1, pushed));
        LastCodeScale = Math.Max(LastCodeScale, scale);
        if (zoomed) dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, moveX, moveY));

        DrawWindowShadow(dc, panel, corner, still: !zoomed && area is null && LessonAreaAt(index, local) == LessonArea(index));
        var light = LitLines(s, spans, shares, diff is null ? lines.Length : 0, panel, top, size, lineHeight);
        DrawLineLight(dc, light, lineHeight, plain, inside: false);
        var frameColour = plain ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1F, 0x1F, 0x1F);
        var editorColour = plain ? Colors.White : CodeBack;
        var chromeText = plain ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Color.FromRgb(0xE8, 0xE8, 0xE8);
        dc.PushClip(new RectangleGeometry(panel, corner, corner));
        dc.DrawRectangle(new SolidColorBrush(frameColour), null, panel);
        var editor = new Rect(panel.X, panel.Y + chrome, panel.Width, panel.Height - chrome - statusBar);
        dc.DrawRectangle(new SolidColorBrush(editorColour), null, editor);
        if (light.Count > 0)
        {
            dc.PushClip(new RectangleGeometry(editor));
            DrawLineLight(dc, light, lineHeight, plain, inside: true);
            dc.Pop();
        }

        // Title bar: a document icon and the file name on the left, window buttons on the right.
        double iconX = panel.X + 18 * U, iconY = panel.Y + (titleBar - 20 * U) / 2;
        var page = new StreamGeometry();
        using (var g = page.Open())
        {
            g.BeginFigure(new Point(iconX, iconY), true, true);
            g.LineTo(new Point(iconX + 11 * U, iconY), true, true);
            g.LineTo(new Point(iconX + 16 * U, iconY + 5 * U), true, true);
            g.LineTo(new Point(iconX + 16 * U, iconY + 20 * U), true, true);
            g.LineTo(new Point(iconX, iconY + 20 * U), true, true);
        }
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)), null, page);
        for (int i = 0; i < 3; i++)
            dc.DrawRectangle(Brushes.White, null, new Rect(iconX + 3 * U, iconY + 8 * U + i * 4 * U, 10 * U, 1.6 * U));
        var title = Text(s.Title is { Length: > 0 } n ? TitleWords(n) : console ? "Terminal" : "Untitled", 20 * U, new SolidColorBrush(chromeText), Regular, panel.Width * 0.6, 1);
        Put(dc, title, new Point(iconX + 28 * U, panel.Y + (titleBar - title.Height) / 2));
        var glyph = new Pen(new SolidColorBrush(chromeText), 1.4 * U);
        double bw = 46 * U, cy = panel.Y + titleBar / 2, right = panel.Right;
        double bx = right - bw * 3 + bw / 2;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy), new Point(bx + 6 * U, cy));                                   // minimise
        bx += bw;
        dc.DrawRectangle(null, glyph, new Rect(bx - 6 * U, cy - 6 * U, 12 * U, 12 * U));                           // maximise
        bx += bw;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy - 6 * U), new Point(bx + 6 * U, cy + 6 * U));                  // close
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy + 6 * U), new Point(bx + 6 * U, cy - 6 * U));

        if (menus)
        {
            double mx = panel.X + 18 * U;
            foreach (var item in new[] { "File", "Edit", "View" })
            {
                var m = Text(item, 18 * U, new SolidColorBrush(chromeText), Regular, 200 * U, 1);
                Put(dc, m, new Point(mx, panel.Y + titleBar + (menuBar - m.Height) / 2));
                mx += m.Width + 26 * U;
            }
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), 1 * U), new Point(panel.X, editor.Y), new Point(panel.Right, editor.Y));
        }

        var highlight = s.HighlightLines ?? new List<int>();
        var keywords = Keywords(s.Language);
        int caretLine = 1, caretCol = 1;
        if (diff is not null)
        {
            DrawDiffLines(dc, diff, local, panel, top, codeX, size, lineHeight, plain, keywords, s.FirstLineNumber ?? 1);
            (caretLine, caretCol) = (CompositionTimeline.CodeLines(s).Length, CompositionTimeline.CodeLines(s)[^1].Length + 1);
        }
        for (int i = 0; i < (diff is null ? lines.Length : 0); i++)
        {
            double y = top + i * lineHeight;
            double mark = highlight.Contains(i + 1) ? 1 : 0;
            for (int j = 0; j < spans.Count; j++)
                if (i >= spans[j].From && i <= spans[j].To) mark = Math.Max(mark, shares[j]);
            if (mark > 0)
            {
                var band = plain ? Color.FromArgb((byte)(255 * mark), 0xFF, 0xF1, 0xB8) : Color.FromArgb((byte)(MarkTintAlpha * mark), 0xFB, 0xBF, 0x24);
                var bar = plain ? Accent : Color.FromRgb(0xFB, 0xBF, 0x24);
                dc.DrawRectangle(new SolidColorBrush(band), null, new Rect(panel.X, y - size * 0.15, panel.Width, lineHeight));
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(255 * mark), bar.R, bar.G, bar.B)), null, new Rect(panel.X, y - size * 0.15, 6 * U, lineHeight));
            }
            if (i >= Math.Ceiling(shown)) continue;
            if (!plain)
            {
                var digits = (i + (s.FirstLineNumber ?? 1)).ToString(CultureInfo.InvariantCulture);
                var number = Laid(("#" + digits, size, false, null), () => [(Text(digits, size, LineNumberInk, Code, 200, 1), 0)]);
                DrawLaid(dc, number, new Point(codeX - number.Width - size, y));
            }
            var line = WithMathsInComment(lines[i], keywords);
            // A gap to fill: its text is drawn as spaces (the code font keeps every letter the same width), with a box over them.
            int gapAt = s.Gap is { } gap && gap.Line == i + 1 ? line.IndexOf(gap.Text, StringComparison.Ordinal) : -1;
            if (gapAt >= 0) line = line[..gapAt] + new string(' ', s.Gap!.Text.Length) + line[(gapAt + s.Gap.Text.Length)..];
            int visible = i < Math.Floor(shown) ? line.Length : (int)(line.Length * (shown - Math.Floor(shown)));
            var part = line[..Math.Clamp(visible, 0, line.Length)];
            double endX = plain ? DrawPlainLine(dc, part, new Point(codeX, y), size) : DrawCodeLine(dc, part, new Point(codeX, y), size, keywords);
            if (gapAt >= 0 && visible > gapAt) DrawGap(dc, index, s, lines[i], codeX, y, size, local, plain);
            bool typing = s.Reveal && shown < lines.Length && i == (int)Math.Floor(shown);
            if (typing)
            {
                (caretLine, caretCol) = (i + 1, part.Length + 1);
                if ((int)(local * 2.5) % 2 == 0)
                    dc.DrawRectangle(plain ? new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)) : new SolidColorBrush(Accent), null,
                        new Rect(endX + 1 * U, y + size * 0.05, (plain ? 1.6 : 2.5) * U, size * 1.2));
            }
            else if (i == lines.Length - 1) (caretLine, caretCol) = (i + 1, part.Length + 1);
        }

        if (menus)
        {
            var bar = new Rect(panel.X, panel.Bottom - statusBar, panel.Width, statusBar);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), 1 * U), bar.TopLeft, bar.TopRight);
            var status = Text($"Ln {caretLine}, Col {caretCol}        100%        CRLF        UTF-8", 16 * U,
                new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A)), Regular, panel.Width, 1);
            Put(dc, status, new Point(bar.Right - status.Width - 20 * U, bar.Y + (statusBar - status.Height) / 2));
        }
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(plain ? Color.FromRgb(0xC8, 0xC8, 0xC8) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1.2 * U), panel, corner, corner);
        if (s.Bug) DrawBugTag(dc, index, panel, local);
        if (picture is not null) DrawSidePicture(dc, picture, pictureArea, local - (s.ImageAt ?? 0.4));
        if (zoomed) dc.Pop();
        return panel;
    }

    /// <summary>A picture beside code or a diagram: it pops in with a soft glow once <paramref name="since"/> passes 0.</summary>
    private void DrawSidePicture(DrawingContext dc, BitmapSource picture, Rect box, double since)
    {
        if (since < 0 && !_poster) return;
        double pop = _poster ? 1 : Math.Clamp(since / 0.5, 0, 1);
        double grow = pop < 1 ? 0.9 + 0.1 * (1 + 2.2 * Math.Pow(pop - 1, 3) + 1.2 * Math.Pow(pop - 1, 2)) : 1;
        double aspect = picture.PixelWidth / (double)Math.Max(1, picture.PixelHeight);
        double w = Math.Min(box.Width, box.Height * aspect) * grow, h = w / aspect;
        double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        var glow = new RadialGradientBrush(Color.FromArgb(0x30, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B));
        dc.PushOpacity(Math.Min(1, pop * 1.5));
        dc.DrawEllipse(glow, null, new Point(cx, cy), w * 0.62, h * 0.62);
        dc.DrawImage(picture, new Rect(cx - w / 2, cy - h / 2, w, h));
        dc.Pop();
    }

    /// <summary>Plain-editor text: one colour, no highlighting. Returns where the line ends (for the caret).</summary>
    private double DrawPlainLine(DrawingContext dc, string line, Point at, double size)
    {
        if (line.Length == 0) return at.X;
        var laid = Laid((line, size, true, null), () =>
        {
            var t = Text(line, size, new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)), PlainCode, 10000, 1);
            t.Trimming = TextTrimming.None;
            return [(t, 0)];
        });
        return DrawLaid(dc, laid, at);
    }

    /// <summary>
    /// A line of code drawn once and kept: the drawing of its pieces of text (glyphs already placed) and its width.
    /// Code stands still for most of a scene, and laying out and shaping every piece of every line again on every
    /// frame was most of the work of drawing it.
    /// </summary>
    private (Drawing Drawing, double Width) Laid((string Line, double Size, bool Plain, HashSet<string>? Words) key,
        Func<List<(FormattedText Text, double X)>> layOut)
    {
        if (_laid.TryGetValue(key, out var laid)) return laid;
        var pieces = layOut();
        double width = pieces.Count == 0 ? 0 : pieces[^1].X + pieces[^1].Text.WidthIncludingTrailingWhitespace;
        var group = new DrawingGroup();
        using (var g = group.Open())
            foreach (var (text, x) in pieces) Put(g, text, new Point(x, 0));
        group.Freeze();
        if (_laid.Count >= 2000) _laid.Clear();   // more lines than any scene shows: start again
        return _laid[key] = (group, width);
    }

    private static double DrawLaid(DrawingContext dc, (Drawing Drawing, double Width) laid, Point at)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawDrawing(laid.Drawing);
        dc.Pop();
        return at.X + laid.Width;
    }

    private readonly Dictionary<(string Line, double Size, bool Plain, HashSet<string>? Words), (Drawing Drawing, double Width)> _laid = new();

    /// <summary>A prompt line: "> …", "$ …", "C:\folder> …" or "PS C:\folder> …".</summary>
    internal static bool IsPrompt(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith('>') || t.StartsWith('$') || Regex.IsMatch(t, @"^(PS )?[A-Za-z]:\\[^>]*>");
    }

    /// <returns>Where the line ends (for the caret).</returns>
    private double DrawCodeLine(DrawingContext dc, string line, Point at, double size, HashSet<string> keywords)
    {
        var laid = Laid((line, size, false, keywords), () =>
        {
            // Console output: plain terminal text, the prompt line ("> …" or "$ …") in the accent colour.
            var pieces = ReferenceEquals(keywords, ConsoleWords)
                ? new[] { (line, IsPrompt(line) ? Accent : CodeConsole) }
                : Tokens(line, keywords);
            var list = new List<(FormattedText, double)>();
            double x = 0;
            foreach (var (text, colour) in pieces)
            {
                var t = Text(text, size, new SolidColorBrush(colour), Code, 10000, 1);
                t.Trimming = TextTrimming.None;
                list.Add((t, x));
                x += t.WidthIncludingTrailingWhitespace;
            }
            return list;
        });
        return DrawLaid(dc, laid, at);
    }

    // ------------------------------------------------------------------ diagrams

    private static readonly Color NodeBack = Color.FromRgb(0x0F, 0x17, 0x2A);
    private static readonly Color NodeInterface = Color.FromRgb(0x38, 0xBD, 0xF8);
    private static readonly Color NodeAbstract = Color.FromRgb(0xA7, 0x8B, 0xFA);
    private static readonly Color NodeObject = Color.FromRgb(0x34, 0xD3, 0x99);
    private static readonly Color NodeNote = Color.FromRgb(0xFD, 0xE6, 0x8A);

    /// <summary>A class's relationship to itself (a chain's next handler, a node's children): a loop on its right side.</summary>
    private void DrawSelfEdge(DrawingContext dc, DiagramEdge e, Rect box, double grow, Color colour)
    {
        var start = new Point(box.Right, box.Y + box.Height * 0.3);
        var end = new Point(box.Right, box.Y + box.Height * 0.72);
        double reach = 70 * U;
        var loop = new StreamGeometry();
        using (var g = loop.Open())
        {
            g.BeginFigure(start, false, false);
            g.BezierTo(new Point(start.X + reach, start.Y - 30 * U), new Point(end.X + reach, end.Y + 30 * U), end, true, true);
        }
        bool dashed = e.Style is EdgeStyle.Implements or EdgeStyle.Creates or EdgeStyle.Depends or EdgeStyle.Calls;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * grow), colour.R, colour.G, colour.B)), 2.5 * U)
        {
            DashStyle = dashed ? new DashStyle(new double[] { 4, 3 }, 0) : DashStyles.Solid,
        };
        dc.DrawGeometry(null, pen, loop);
        // The arrowhead arrives from the right, pointing into the box; a diamond sits at the owner's end.
        double head = 18 * U;
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            if (e.Style is EdgeStyle.Contains or EdgeStyle.Aggregates)
            {
                g.BeginFigure(start, true, true);
                g.LineTo(new Point(start.X + head * 0.8, start.Y - head * 0.45), true, true);
                g.LineTo(new Point(start.X + head * 1.6, start.Y), true, true);
                g.LineTo(new Point(start.X + head * 0.8, start.Y + head * 0.45), true, true);
            }
            g.BeginFigure(new Point(end.X + head, end.Y - head * 0.55), false, false);
            g.LineTo(end, true, true);
            g.LineTo(new Point(end.X + head, end.Y + head * 0.55), true, true);
        }
        dc.DrawGeometry(e.Style == EdgeStyle.Contains ? new SolidColorBrush(colour) : null, new Pen(pen.Brush, 2.5 * U) { LineJoin = PenLineJoin.Miter }, arrow);
        var label = e.Label ?? (e.Style == EdgeStyle.Creates ? "«create»" : null);
        var text = string.Join("  ", new[] { label, e.ToMultiplicity }.Where(x => !string.IsNullOrEmpty(x)));
        if (text.Length > 0)
        {
            var t = Text(text, 19 * U, new SolidColorBrush(colour), SemiBold, 300 * U, 1);
            Put(dc, t, new Point(box.Right + reach * 0.75 + 6 * U, box.Y + box.Height / 2 - t.Height / 2));
        }
    }

    private static Point Centre(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>
    /// A right-angled route from one box to another, leaving and arriving square to the edges: straight across or
    /// up and down when the boxes face each other, through a shared trunk when one is given (children to a parent),
    /// otherwise one bend. <paramref name="offset"/> spaces out relationships between the same two boxes.
    /// </summary>
    internal static List<Point> Route(Rect from, Rect to, double? trunk, double offset)
    {
        var f = Centre(from);
        var t = Centre(to);
        if (trunk is { } y && from.Top > to.Bottom)
        {
            double x = f.X + offset;
            return x == t.X
                ? new List<Point> { new(x, from.Top), new(t.X, to.Bottom) }
                : new List<Point> { new(x, from.Top), new(x, y), new(t.X, y), new(t.X, to.Bottom) };
        }
        if (trunk is { } y2 && from.Bottom < to.Top)
        {
            double x = f.X + offset;
            return x == t.X
                ? new List<Point> { new(x, from.Bottom), new(t.X, to.Top) }
                : new List<Point> { new(x, from.Bottom), new(x, y2), new(t.X, y2), new(t.X, to.Top) };
        }
        double overlapTop = Math.Max(from.Top, to.Top), overlapBottom = Math.Min(from.Bottom, to.Bottom);
        if (overlapBottom - overlapTop > 20)
        {
            // Side by side: one straight horizontal line through the middle of what they share.
            double y0 = Math.Clamp((overlapTop + overlapBottom) / 2 + offset, overlapTop + 8, overlapBottom - 8);
            return t.X > f.X
                ? new List<Point> { new(from.Right, y0), new(to.Left, y0) }
                : new List<Point> { new(from.Left, y0), new(to.Right, y0) };
        }
        double overlapLeft = Math.Max(from.Left, to.Left), overlapRight = Math.Min(from.Right, to.Right);
        if (overlapRight - overlapLeft > 20)
        {
            // One above the other: one straight vertical line.
            double x0 = Math.Clamp((overlapLeft + overlapRight) / 2 + offset, overlapLeft + 8, overlapRight - 8);
            return t.Y > f.Y
                ? new List<Point> { new(x0, from.Bottom), new(x0, to.Top) }
                : new List<Point> { new(x0, from.Top), new(x0, to.Bottom) };
        }
        if (Math.Abs(t.Y - f.Y) > Math.Abs(t.X - f.X))
        {
            // Mostly above or below: down (or up), across at half way, then into the other box.
            double x0 = f.X + offset, x1 = t.X + offset;
            double y0 = t.Y > f.Y ? from.Bottom : from.Top, y1 = t.Y > f.Y ? to.Top : to.Bottom;
            double mid = (y0 + y1) / 2;
            return new List<Point> { new(x0, y0), new(x0, mid), new(x1, mid), new(x1, y1) };
        }
        // Mostly beside: out of the side, across to half way, up or down, then into the side of the other box. Lines to
        // a column of boxes share the same upright, like a bus, and never cut through a box in the column.
        double yStart = EdgeInside(f.Y + offset, from);
        double yEnd = EdgeInside(t.Y + offset, to);
        double xStart = t.X > f.X ? from.Right : from.Left;
        double xEnd = t.X > f.X ? to.Left : to.Right;
        double midX = (xStart + xEnd) / 2;
        return new List<Point> { new(xStart, yStart), new(midX, yStart), new(midX, yEnd), new(xEnd, yEnd) };
    }

    /// <summary>The first <paramref name="fraction"/> of a polyline (for arrows that grow).</summary>
    private static List<Point> Along(List<Point> path, double fraction)
    {
        double total = 0;
        for (int i = 1; i < path.Count; i++) total += (path[i] - path[i - 1]).Length;
        double left = total * Math.Clamp(fraction, 0, 1);
        var shown = new List<Point> { path[0] };
        for (int i = 1; i < path.Count && left > 0; i++)
        {
            var step = path[i] - path[i - 1];
            if (step.Length <= left) { shown.Add(path[i]); left -= step.Length; }
            else { shown.Add(path[i - 1] + step * (left / step.Length)); left = 0; }
        }
        if (shown.Count == 1) shown.Add(path[0]);
        return shown;
    }

    /// <summary>Where the line from the box's centre towards <paramref name="toward"/> leaves the box.</summary>
    private Point Edge(Rect box, Point toward)
    {
        var c = Centre(box);
        var d = toward - c;
        if (Math.Abs(d.X) < 1e-6 && Math.Abs(d.Y) < 1e-6) return c;
        double sx = d.X == 0 ? double.MaxValue : (box.Width / 2 + 4 * U) / Math.Abs(d.X);
        double sy = d.Y == 0 ? double.MaxValue : (box.Height / 2 + 4 * U) / Math.Abs(d.Y);
        double s = Math.Min(sx, sy);
        return c + d * s;
    }

    [GeneratedRegex(@"(?<comment>//.*$|#(?![a-z]).*$|--\s.*$)|(?<string>@?""(?:[^""\\]|\\.)*""?|'(?:[^'\\]|\\.)*'?)|(?<number>\b\d+(?:\.\d+)?[fdmlu]?\b)|(?<word>[A-Za-z_][A-Za-z0-9_]*)|(?<space>\s+)|(?<other>.)", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    /// <summary>Splits a line into coloured pieces: comments, strings, numbers, keywords, types (capitalised names), method calls.</summary>
    internal static IEnumerable<(string Text, Color Colour)> Tokens(string line, HashSet<string> keywords)
    {
        if (SystemTokens(keywords, line) is { } pieces) { foreach (var piece in pieces) yield return piece; yield break; }
        var matches = TokenPattern().Matches(line);
        for (int i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            if (m.Groups["comment"].Success) yield return (m.Value, CodeComment);
            else if (m.Groups["string"].Success) yield return (m.Value, CodeString);
            else if (m.Groups["number"].Success) yield return (m.Value, CodeNumber);
            else if (m.Groups["word"].Success)
            {
                bool call = i + 1 < matches.Count && matches[i + 1].Value == "(";
                yield return (m.Value, keywords.Contains(m.Value) ? CodeKeyword
                    : call ? CodeMethod
                    : char.IsUpper(m.Value[0]) ? CodeType
                    : CodeText);
            }
            else yield return (m.Value, CodeText);
        }
    }

    private static readonly HashSet<string> CStyle = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char", "class", "const", "continue",
        "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extends", "false", "final", "finally",
        "float", "for", "foreach", "function", "get", "if", "implements", "implicit", "import", "in", "init", "int", "interface",
        "internal", "is", "let", "long", "namespace", "new", "notnull", "null", "object", "out", "override", "package", "params",
        "private", "protected", "public", "readonly", "record", "ref", "required", "return", "sealed", "set", "short", "static",
        "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unmanaged", "using", "var",
        "virtual", "void", "where", "while", "yield", "const", "export", "from", "type", "extends", "implements", "fn", "pub",
        "impl", "match", "mut", "self", "use", "mod", "trait", "func", "go", "defer", "chan", "select",
    };

    private static readonly HashSet<string> PythonWords = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif", "else", "except", "False",
        "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "None", "nonlocal", "not", "or", "pass", "raise",
        "return", "True", "try", "while", "with", "yield", "self",
    };

    private static readonly HashSet<string> SqlWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "join", "inner", "left", "right", "outer", "on", "group", "by", "order", "having", "insert",
        "into", "values", "update", "set", "delete", "create", "table", "alter", "drop", "index", "and", "or", "not", "null", "as",
        "distinct", "count", "sum", "avg", "min", "max", "limit", "top", "union", "all", "case", "when", "then", "else", "end",
    };

    private static readonly HashSet<string> ConsoleWords = new();
    private static readonly Color CodeConsole = Color.FromRgb(0xC9, 0xF2, 0xC7);

    private static HashSet<string> Keywords(string? language) => language?.ToLowerInvariant() switch
    {
        "console" or "output" or "terminal" or "shell" or "text" => ConsoleWords,
        "python" or "py" => PythonWords,
        "sql" => SqlWords,
        "yaml" or "yml" => IndentedWords,
        "containerfile" or "dockerfile" => ImageFileWords,
        _ => CStyle,
    };

    // ------------------------------------------------------------------ helpers

    /// <summary>The longest side a diagram node's picture is drawn at.</summary>
    private double IconSize => 46 * U;

    /// <summary>The longest side a logo may be drawn at: 64 high and up to eight times as wide.</summary>
    private double LogoSize => 64 * U * 8;

    /// <summary>Pictures kept decoded, the ones used least recently let go first.</summary>
    private const int ImagesKept = 24;

    /// <summary>
    /// A picture from a file, decoded once and kept. An SVG is drawn into pixels at <paramref name="longestSide"/> (the
    /// size it is shown at; the frame's size when not given), not larger: a small icon does not cost a frame of memory.
    /// </summary>
    /// <param name="standIn">A picture that is missing or broken is drawn as a placeholder with its name (null when false).</param>
    private BitmapSource? Image(string? path, double? longestSide = null, PictureFix? fix = null, bool standIn = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        bool svg = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        int side = (int)Math.Ceiling(Math.Min(longestSide ?? double.MaxValue, Math.Max(_width, _height)));
        string key = svg && longestSide is not null ? path + "|" + side : path;
        if (fix is { Any: true }) key += "|fix " + fix.Signature;
        _imageUse[key] = ++_imageClock;
        if (_images.TryGetValue(key, out var cached)) return cached;
        BitmapSource? bmp = null;
        try
        {
            if (File.Exists(path) && svg)
            {
                bmp = SvgPicture.Load(path, Math.Max(16, side));   // drawn sharp at the size it is shown
            }
            else if (File.Exists(path))
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.UriSource = new Uri(Path.GetFullPath(path));
                b.EndInit();
                b.Freeze();
                bmp = b;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException
                                       or System.Xml.XmlException or FormatException) { }
        if (bmp is not null && fix is { Any: true }) bmp = Fixed(bmp, fix);
        if (bmp is null && standIn) bmp = Placeholder(path, side);
        // Too many: the one used longest ago goes. (Emptying the whole store would decode every picture again on
        // every frame of a scene that shows more pictures than it holds.)
        while (_images.Count >= ImagesKept)
        {
            var oldest = _imageUse.MinBy(u => u.Value).Key;
            _images.Remove(oldest);
            _imageUse.Remove(oldest);
        }
        _images[key] = bmp;
        return bmp;
    }

    /// <summary>
    /// Stands in for a picture that is missing or cannot be read, so the rest of the video can still be made and the gap
    /// is easy to see: a dashed frame, a crossed-out picture, and the file's name.
    /// </summary>
    private static BitmapSource Placeholder(string path, int side)
    {
        // As a screen when it is drawn large, as a small square beside a label.
        int w = side < 400 ? Math.Max(16, side) : 1280, h = side < 400 ? w : 720;
        double u = Math.Min(w, h) / 720.0;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x27, 0x30, 0x40)), null, new Rect(0, 0, w, h));
            var grey = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            double line = Math.Max(1, 6 * u);
            dc.DrawRectangle(null, new Pen(grey, line) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) }, new Rect(line * 2, line * 2, Math.Max(1, w - line * 4), Math.Max(1, h - line * 4)));
            double iw = w == h ? w * 0.6 : 220 * u, ih = iw * 0.72, x = (w - iw) / 2, y = w == h ? (h - ih) / 2 : 170 * u;
            var pen = new Pen(grey, Math.Max(1, iw / 26)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawRoundedRectangle(null, pen, new Rect(x, y, iw, ih), iw / 14, iw / 14);
            dc.DrawEllipse(grey, null, new Point(x + iw * 0.3, y + ih * 0.32), iw * 0.07, iw * 0.07);
            dc.DrawLine(pen, new Point(x + iw * 0.12, y + ih * 0.86), new Point(x + iw * 0.44, y + ih * 0.52));
            dc.DrawLine(pen, new Point(x + iw * 0.44, y + ih * 0.52), new Point(x + iw * 0.6, y + ih * 0.7));
            dc.DrawLine(pen, new Point(x + iw * 0.6, y + ih * 0.7), new Point(x + iw * 0.72, y + ih * 0.56));
            dc.DrawLine(pen, new Point(x + iw * 0.72, y + ih * 0.56), new Point(x + iw * 0.88, y + ih * 0.76));
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)), pen.Thickness * 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                new Point(x - iw * 0.06, y + ih * 1.06), new Point(x + iw * 1.06, y - ih * 0.06));
            if (w != h)
            {
                var title = Text("Picture not found", 54 * u, Brushes.White, SemiBold, w - 160 * u, 1);
                Put(dc, title, new Point((w - title.Width) / 2, 390 * u));
                var name = Text(Path.GetFileName(path), 38 * u, grey, Code, w - 160 * u, 2);
                name.TextAlignment = TextAlignment.Center;
                Put(dc, name, new Point(80 * u, 478 * u));
            }
        }
        var made = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        made.Render(visual);
        made.Freeze();
        return made;
    }

    /// <summary>A picture's pixels, not multiplied by how solid they are.</summary>
    private static (byte[] Pixels, int Width, int Height) StraightPixels(BitmapSource picture)
    {
        BitmapSource source = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight;
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    /// <summary>What the pictures that others are matched to are like, by their files.</summary>
    private readonly Dictionary<string, PictureColours?> _colours = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What brings a picture's pixels to the colours of the picture its fix names (null when that one is not there).</summary>
    private PictureMatch? MatchFor(PictureFix fix, byte[] pixels, int width, int height)
    {
        if (!_colours.TryGetValue(fix.Match!, out var like))
        {
            like = null;
            if (Image(fix.Match, standIn: false) is { } other)
            {
                var (p, w, h) = StraightPixels(other);
                like = PictureColours.Of(p, w, h);
            }
            _colours[fix.Match!] = like;
        }
        return like is null ? null : PictureMatch.Make(pixels, width, height, like, fix.MatchStrength);
    }

    /// <summary>The picture with its fixes made: its pixels changed once, here, and kept with the picture.</summary>
    /// <param name="match">For a picture of a clip: what brings the clip's pictures to the colours of another, the same for all of them.</param>
    private BitmapSource Fixed(BitmapSource picture, PictureFix fix, Func<PictureMatch?>? match = null)
    {
        var (pixels, w, h) = StraightPixels(picture);
        if (fix.Squared(w, h) is var (corners, width, height)) (pixels, w, h) = (PerspectiveWarp.Square(pixels, w, h, corners, width, height), width, height);
        PictureFixer.Apply(pixels, w, h, fix, (p, pw, ph) => match is null ? MatchFor(fix, p, pw, ph) : match());
        var made = BitmapSource.Create(w, h, picture.DpiX > 0 ? picture.DpiX : 96, picture.DpiY > 0 ? picture.DpiY : 96, PixelFormats.Bgra32, null, pixels, w * 4);
        made.Freeze();
        return made;
    }

    private readonly Dictionary<string, long> _imageUse = new(StringComparer.OrdinalIgnoreCase);
    private long _imageClock;

    private static Color ColourOf(string? value, Color fallback) => Colour.Parse(value) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : fallback;

    private static FormattedText Text(string text, double size, Brush brush, Typeface face, double maxWidth, int lines) =>
        Within(Lettered(text, Math.Max(6, size), face, brush), maxWidth, lines);

    internal static FormattedText Within(FormattedText t, double maxWidth, int lines)
    {
        (t.MaxTextWidth, t.MaxLineCount, t.Trimming) = (Math.Max(50, maxWidth), lines, TextTrimming.CharacterEllipsis);
        Narrowed(t, t.MaxTextWidth);
        return t;
    }
}
