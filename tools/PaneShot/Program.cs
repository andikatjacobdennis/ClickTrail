using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Windows;

// PaneShot: capture the Claude desktop app's browser pane through the ClickTrail pipeline.
//
//   PaneShot --out step.png --viewport 1280,800 [--click x,y] [--kind left|double|right|middle|none]
//            [--target x,y,w,h] [--redact x,y,w,h]...
//
// All coordinates are the page's CSS pixels (as reported by getBoundingClientRect in the pane).
// Redactions are applied before anything is written to disk.

// Audit mode: PaneShot --verify <file-or-folder>  -> lists images where OCR still finds sensitive text (exit code 1).
if (args.Length == 2 && args[0] == "--verify")
{
    var files = Directory.Exists(args[1])
        ? Directory.GetFiles(args[1], "*.png", SearchOption.AllDirectories)
        : new[] { args[1] };
    int leaks = 0;
    var decoder = new WicPngEncoder();
    foreach (var f in files.OrderBy(x => x))
    {
        CapturedFrame img;
        using (var fs = File.OpenRead(f)) img = decoder.DecodePng(fs);
        using (img)
        {
            var hits = await Ocr.SensitiveAreasAsync(img);
            if (hits.Count > 0) { leaks++; Console.WriteLine($"LEAK {hits.Count / 2,2} area(s): {f}"); }
        }
    }
    Console.WriteLine($"verified {files.Length} image(s), {leaks} with visible sensitive text");
    return leaks == 0 ? 0 : 1;
}

var opts = Args.Parse(args);
var pane = PaneLocator.Find(opts.Viewport) ?? throw new InvalidOperationException("Browser pane window not found. Is the pane visible?");
using var frame = Capture.Window(pane.TopLevel, pane.Rect);
frame.Scale = 1.0;
double sx = pane.Rect.Width / (double)opts.Viewport.W, sy = pane.Rect.Height / (double)opts.Viewport.H;
PixelRect Map(double x, double y, double w, double h) =>
    new((int)Math.Floor(x * sx), (int)Math.Floor(y * sy), (int)Math.Ceiling(w * sx), (int)Math.Ceiling(h * sy));

// 1. Redact first, so nothing sensitive survives in any later step:
//    a) rectangles reported by the page helper, b) the portal header's account area (always),
//    c) anything OCR reads as an email, GUID, tenant domain or the account/directory name (covers iframes).
Redaction.Apply(frame, opts.Redact.Select(r => Map(r.X, r.Y, r.W, r.H)));
Redaction.Apply(frame, new[] { Map(opts.Viewport.W - 230, 0, 230, 44) });
var ocrHits = await Ocr.SensitiveAreasAsync(frame);
Redaction.Apply(frame, ocrHits);

// 2. Target rectangle (green), then the click marker (yellow), exactly as ClickTrail draws them.
if (opts.Target is { } t) FrameAnnotator.DrawRectangle(frame, Map(t.X, t.Y, t.W, t.H).Intersect(new PixelRect(0, 0, frame.Width, frame.Height)));
if (opts.Click is { } c && opts.Kind != "none")
{
    var kind = opts.Kind switch
    {
        "double" => ActionKind.DoubleClick,
        "right" => ActionKind.RightClick,
        "middle" => ActionKind.MiddleClick,
        _ => ActionKind.LeftClick,
    };
    var p = new PixelPoint((int)Math.Round(c.X * sx), (int)Math.Round(c.Y * sy));
    var settings = ClickVisualizationSettings.Defaults with { Size = 28 };
    var plan = ClickAnnotationPlanner.Plan(kind, p, null, new PixelRect(0, 0, frame.Width, frame.Height), Math.Max(sx, 0.75), settings);
    if (plan is not null)
    {
        using var renderer = new WpfClickAnnotationRenderer();
        renderer.Render(frame, plan);
    }
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(opts.Out))!);
using (var fs = File.Create(opts.Out)) new WicPngEncoder().EncodePng(frame, fs);
Console.WriteLine($"{opts.Out} {frame.Width}x{frame.Height} scale={sx:0.###} ocr-redactions={ocrHits.Count}");
return 0;

/// <summary>Windows OCR over the captured image to find sensitive text the page helper cannot see (iframes).</summary>
static class Ocr
{
    // Emails and tenant domains, plus private terms (names, handles) kept OUTSIDE the repository, one per line, in
    // %LOCALAPPDATA%\PaneShot\redact-terms.txt or the PANESHOT_REDACT environment variable (separated by ';').
    static readonly System.Text.RegularExpressions.Regex Named = new(
        @"[\w.+-]+@[\w-]+\.\w+|onmicrosoft" + string.Concat(PrivateTerms().Select(t => "|" + System.Text.RegularExpressions.Regex.Escape(t))),
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static IEnumerable<string> PrivateTerms()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaneShot", "redact-terms.txt");
        var fromFile = File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>();
        var fromEnv = (Environment.GetEnvironmentVariable("PANESHOT_REDACT") ?? "").Split(';');
        return fromFile.Concat(fromEnv).Select(t => t.Trim()).Where(t => t.Length >= 3 && !t.StartsWith('#'));
    }

    // GUIDs (subscription and tenant IDs), checked after undoing common OCR confusions (S->5, O->0, I/l->1).
    static readonly System.Text.RegularExpressions.Regex GuidLike = new(
        @"[0-9a-f]{4,}-[0-9a-f]{3,}-[0-9a-f]{3,}|[0-9a-f]{3,}-[0-9a-f]{4}-[0-9a-f]{8,}");

    static string Normalize(string s) => new string(s.ToLowerInvariant().Select(c => c switch
    {
        's' => '5', 'o' => '0', 'i' => '1', 'l' => '1', 'z' => '2', 'q' => '9', 'g' => '9', '—' => '-', '–' => '-',
        _ => c,
    }).ToArray());

    static bool IsSensitive(string text) => Named.IsMatch(text) || GuidLike.IsMatch(Normalize(text));

    sealed class SensitiveMatcher
    {
        public bool IsMatch(string text) => IsSensitive(text);
    }

    static readonly SensitiveMatcher Sensitive = new();

    public static async Task<List<PixelRect>> SensitiveAreasAsync(CapturedFrame frame)
    {
        var hits = new List<PixelRect>();
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
                     ?? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) throw new InvalidOperationException("Windows OCR is not available; refusing to save without OCR redaction.");
        using var bitmap = new Windows.Graphics.Imaging.SoftwareBitmap(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            frame.Width, frame.Height, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
        bitmap.CopyFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(frame.Pixels, 0, frame.Stride * frame.Height));
        var result = await engine.RecognizeAsync(bitmap);
        bool debug = Environment.GetEnvironmentVariable("PANESHOT_DEBUG") == "1";
        foreach (var line in result.Lines)
        {
            if (debug) Console.Error.WriteLine($"OCR [{(Sensitive.IsMatch(line.Text.Replace(" ", "")) ? "X" : " ")}] {line.Text}");
            if (!Sensitive.IsMatch(line.Text.Replace(" ", ""))) continue;
            // Redact matching words; if the match only appears when words are joined (split email), redact the whole line.
            var words = line.Words.Where(w => Sensitive.IsMatch(w.Text)).ToList();
            var source = words.Count > 0 ? words : line.Words.ToList();
            foreach (var w in source)
            {
                var b = w.BoundingRect;
                hits.Add(new PixelRect((int)b.X - 3, (int)b.Y - 3, (int)Math.Ceiling(b.Width) + 6, (int)Math.Ceiling(b.Height) + 6));
            }
            // Parenthesised tenant names and emails often continue across adjacent words: cover to the line end.
            var first = source.Min(w => w.BoundingRect.X);
            var last = line.Words.Max(w => w.BoundingRect.X + w.BoundingRect.Width);
            var top = source.Min(w => w.BoundingRect.Y);
            var bottom = source.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            hits.Add(new PixelRect((int)first - 3, (int)top - 3, (int)Math.Ceiling(last - first) + 6, (int)Math.Ceiling(bottom - top) + 6));
        }
        return hits;
    }
}

record struct Box(double X, double Y, double W, double H);
record struct Pt(double X, double Y);
record struct Size2(int W, int H);

sealed class Args
{
    public string Out = "shot.png";
    public Size2 Viewport = new(1024, 768);
    public Pt? Click;
    public string Kind = "left";
    public Box? Target;
    public List<Box> Redact = new();

    static double[] Nums(string s) => s.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    public static Args Parse(string[] a)
    {
        var o = new Args();
        for (int i = 0; i < a.Length; i++)
        {
            string v() => a[++i];
            switch (a[i])
            {
                case "--out": o.Out = v(); break;
                case "--viewport": { var n = Nums(v()); o.Viewport = new((int)n[0], (int)n[1]); break; }
                case "--click": { var n = Nums(v()); o.Click = new(n[0], n[1]); break; }
                case "--kind": o.Kind = v(); break;
                case "--target": { var n = Nums(v()); o.Target = new(n[0], n[1], n[2], n[3]); break; }
                case "--redact": { var n = Nums(v()); if (n.Length == 4) o.Redact.Add(new(n[0], n[1], n[2], n[3])); break; }
                default: throw new ArgumentException("Unknown argument " + a[i]);
            }
        }
        return o;
    }
}

/// <summary>Finds the browser pane: a Chromium render widget inside the Claude window whose aspect matches the page viewport.</summary>
static class PaneLocator
{
    public sealed record Pane(IntPtr TopLevel, PixelRect Rect);

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
    struct R { public int L, T, Rt, B; }

    public static Pane? Find(Size2 viewport)
    {
        var pids = System.Diagnostics.Process.GetProcessesByName("claude").Select(p => p.Id).ToHashSet();
        Pane? best = null;
        double bestScore = double.MaxValue;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out int pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            GetWindowRect(h, out var top);
            EnumChildWindows(h, (c, _) =>
            {
                var cls = new StringBuilder(64);
                GetClassName(c, cls, 64);
                if (cls.ToString() != "Chrome_RenderWidgetHostHWND" || !IsWindowVisible(c)) return true;
                GetWindowRect(c, out var r);
                int w = r.Rt - r.L, hh = r.B - r.T;
                if (w < 200 || hh < 200) return true;
                if (w >= (top.Rt - top.L) - 40) return true; // the main app view, not the pane
                double aspect = Math.Abs(w / (double)hh - viewport.W / (double)viewport.H);
                if (aspect < bestScore)
                {
                    bestScore = aspect;
                    best = new Pane(h, new PixelRect(r.L, r.T, w, hh));
                }
                return true;
            }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return best ?? FindByAutomation(pids, viewport);
    }

    /// <summary>
    /// Fallback when the app renders without child HWNDs: the pane's page is a UI Automation Document whose
    /// bounds are smaller than the window and closest to the viewport's aspect ratio.
    /// </summary>
    static Pane? FindByAutomation(HashSet<int> pids, Size2 viewport)
    {
        Pane? best = null;
        double bestScore = double.MaxValue;
        var docType = new System.Windows.Automation.PropertyCondition(
            System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Document);
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out int pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            GetWindowRect(h, out var top);
            var root = System.Windows.Automation.AutomationElement.FromHandle(h);
            foreach (System.Windows.Automation.AutomationElement d in root.FindAll(System.Windows.Automation.TreeScope.Descendants, docType))
            {
                var r = d.Current.BoundingRectangle;
                if (r.IsEmpty || r.Width < 200 || r.Height < 200 || r.Width >= (top.Rt - top.L) - 40) continue;
                double aspect = Math.Abs(r.Width / r.Height - viewport.W / (double)viewport.H);
                if (aspect < bestScore)
                {
                    bestScore = aspect;
                    best = new Pane(h, new PixelRect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
                }
            }
            return true;
        }, IntPtr.Zero);
        return best;
    }
}

static class Capture
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
    struct R { public int L, T, Rt, B; }

    /// <summary>Renders the top-level window (works even if partly covered) and crops the pane area.</summary>
    public static CapturedFrame Window(IntPtr topLevel, PixelRect paneScreenRect)
    {
        GetWindowRect(topLevel, out var w);
        int ww = w.Rt - w.L, wh = w.B - w.T;
        using var bmp = new System.Drawing.Bitmap(ww, wh, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(topLevel, hdc, 2 /* PW_RENDERFULLCONTENT */);
            g.ReleaseHdc(hdc);
        }
        var crop = new PixelRect(paneScreenRect.X - w.L, paneScreenRect.Y - w.T, paneScreenRect.Width, paneScreenRect.Height)
            .Intersect(new PixelRect(0, 0, ww, wh));
        var frame = CapturedFrame.Allocate(new PixelRect(0, 0, crop.Width, crop.Height));
        var data = bmp.LockBits(new System.Drawing.Rectangle(crop.X, crop.Y, crop.Width, crop.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        for (int y = 0; y < crop.Height; y++)
            Marshal.Copy(data.Scan0 + y * data.Stride, frame.Pixels, y * frame.Stride, crop.Width * 4);
        bmp.UnlockBits(data);
        return frame;
    }
}
