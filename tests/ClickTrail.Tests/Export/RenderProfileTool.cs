using System.Diagnostics;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// With CT_PROFILE_JSON set to a composition, draws runs of frames from across the video and writes where the time
/// goes (building the drawing, keying it, drawing pixels, copying them) by kind of scene, then how fast the encoder
/// takes ready frames, to profile.txt beside the composition.
/// </summary>
public sealed class RenderProfileTool
{
    [Fact]
    public async Task Where_render_time_goes_on_a_real_video()
    {
        if (Environment.GetEnvironmentVariable("CT_PROFILE_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        int runs = int.TryParse(Environment.GetEnvironmentVariable("CT_PROFILE_RUNS"), out var r) ? r : 60;
        var video = VideoComposition.FromJson(File.ReadAllText(json));
        var folder = Path.GetDirectoryName(Path.GetFullPath(json))!;
        video.ResolvePaths(folder);
        var spoken = new Dictionary<int, double>();
        for (int i = 0; i < video.Scenes.Count; i++)
            if (video.Scenes[i].Narration is { Length: > 0 } n) spoken[i] = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / 2.3;
        var t = new CompositionTimeline(video, spoken);
        var speech = new float[t.FrameCount + 1];
        for (int i = 0; i < speech.Length; i++) speech[i] = (float)(0.5 + 0.5 * Math.Sin(i * 0.7));
        var frames = Enumerable.Range(0, runs).SelectMany(k => Enumerable.Range((int)((long)(t.FrameCount - 30) * k / runs), 30)).ToArray();

        var report = new List<string> { $"{frames.Length} frames of {t.FrameCount:N0}, {video.Size.Width} x {video.Size.Height}, {Environment.ProcessorCount} threads" };
        using var renderer = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>(), speech: speech);
        await renderer.RenderAsync(frames[0]);
        var byKind = new Dictionary<string, (int Frames, int Reused, long[] Ticks)>();
        var all = Stopwatch.StartNew();
        var kept = new List<byte[]>();
        var slow = new List<string>();
        foreach (var f in frames)
        {
            var before = renderer.Stages.ToArray();
            int reused = renderer.Reused;
            var (scene, local) = t.At(f / (double)video.Canvas.Fps);
            var s = video.Scenes[scene];
            string kind = s.Kind.ToString();
            if (local < video.Canvas.TransitionSeconds && scene > 0 && s.Transition != TransitionKind.Cut) kind += " (changing)";
            else if (s.Kind == SceneKind.Image && s.Zooms.Count > 0) kind += " (zoomed)";
            var px = await renderer.RenderAsync(f);
            if (kept.Count < 60 && f % 7 == 0) kept.Add(px);
            double buildMs = (renderer.Stages[0] - before[0]) * 1000.0 / Stopwatch.Frequency;
            if (buildMs > 150) slow.Add($"  slow build {buildMs:0} ms: frame {f}, scene {scene} {s.Kind} {Path.GetFileName(s.Image)}");
            if (!byKind.TryGetValue(kind, out var k)) byKind[kind] = k = (0, 0, new long[4]);
            for (int i = 0; i < 4; i++) k.Ticks[i] += renderer.Stages[i] - before[i];
            byKind[kind] = (k.Frames + 1, k.Reused + renderer.Reused - reused, k.Ticks);
        }
        report.Add($"all: {frames.Length / all.Elapsed.TotalSeconds:0.0} frames a second, {renderer.Reused} copied");
        static double Ms(long ticks, int n) => ticks * 1000.0 / Stopwatch.Frequency / Math.Max(1, n);
        report.Add($"{"kind",-22} {"frames",6} {"copied",6}   ms a frame: build   key   draw  copy");
        foreach (var (kind, k) in byKind.OrderByDescending(x => x.Value.Ticks.Sum()))
            report.Add($"{kind,-22} {k.Frames,6} {k.Reused,6}   {Ms(k.Ticks[0], k.Frames),17:0.0} {Ms(k.Ticks[1], k.Frames),5:0.0} {Ms(k.Ticks[2], k.Frames),6:0.0} {Ms(k.Ticks[3], k.Frames),5:0.0}");
        report.AddRange(slow);

        // What each part of a few frames costs to draw: one of each kind, the first drawn afresh.
        renderer.KeepDrawing = true;
        foreach (var kind in byKind.Keys.ToList())
        {
            int f = frames.First(x =>
            {
                var (sc, lo) = t.At(x / (double)video.Canvas.Fps);
                var s = video.Scenes[sc];
                string k = s.Kind.ToString();
                if (lo < video.Canvas.TransitionSeconds && sc > 0 && s.Transition != TransitionKind.Cut) k += " (changing)";
                else if (s.Kind == SceneKind.Image && s.Zooms.Count > 0) k += " (zoomed)";
                return k == kind && x % 30 > 3;
            });
            await renderer.RenderAsync(f);
            var drawing = renderer.LastDrawing!;
            report.Add($"  parts of frame {f} ({kind}):");
            var parts = new List<(double Ms, string What)>();
            var thread = new Thread(() =>
            {
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(video.Size.Width, video.Size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                foreach (var child in drawing.Children)
                {
                    double best = double.MaxValue;
                    for (int run = 0; run < 3; run++)
                    {
                        var v = new System.Windows.Media.DrawingVisual();
                        System.Windows.Media.RenderOptions.SetBitmapScalingMode(v, System.Windows.Media.BitmapScalingMode.HighQuality);
                        using (var dc = v.RenderOpen()) dc.DrawDrawing(child);
                        var clock = Stopwatch.StartNew();
                        rtb.Clear();
                        rtb.Render(v);
                        best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
                    }
                    parts.Add((best, Describe(child)));
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            report.AddRange(parts.OrderByDescending(p => p.Ms).Take(6).Select(p => $"    {p.Ms,6:0.0} ms  {p.What}"));
        }
        renderer.KeepDrawing = false;
        if (Environment.GetEnvironmentVariable("CT_PROFILE_ONLY_ONE") == "1") { File.WriteAllLines(Path.Combine(folder, "profile.txt"), report); return; }

        // Several drawers sharing out the frames, asked for in order with the same look-ahead as the encoder, each
        // frame checked against the one drawer's.
        ulong[]? reference = null;
        foreach (int n in new[] { 1, 2, 3, 4 })
        {
            using var workers = new FrameWorkers(n, () => new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>(), speech: speech));
            var sums = new ulong[frames.Length];
            var pending = new Dictionary<int, Task<byte[]>>();
            int started = -1;
            var clock = Stopwatch.StartNew();
            for (int k = 0; k < frames.Length; k++)
            {
                while (started < Math.Min(frames.Length - 1, k + workers.Ahead)) { started++; pending[started] = workers.RenderAsync(frames[started]); }
                pending.Remove(k, out var task);
                sums[k] = Sum(await task!);
            }
            double fps = frames.Length / clock.Elapsed.TotalSeconds;
            int differ = reference is null ? 0 : Enumerable.Range(0, frames.Length).Count(k => sums[k] != reference[k]);
            report.Add($"{n} drawer(s): {fps:0.0} frames a second, {workers.Reused} copied, frames that differ from one drawer's: {differ}");
            reference ??= sums;
        }

        // The encoder alone, fed frames that are already drawn.
        int count = 600;
        var path = Path.Combine(Path.GetTempPath(), $"ct-profile-{Guid.NewGuid():N}.mp4");
        try
        {
            using var file = File.Create(path);
            var clock = Stopwatch.StartNew();
            await VideoWriter.EncodeMp4Async(file, video.Size.Width, video.Size.Height, video.Canvas.Fps, count,
                i => Task.FromResult(kept[i % kept.Count]), null, null, default);
            report.Add($"encoder alone: {count / clock.Elapsed.TotalSeconds:0.0} frames a second");
        }
        finally { File.Delete(path); }
        File.WriteAllLines(Path.Combine(folder, "profile.txt"), report);
    }

    private static string Describe(System.Windows.Media.Drawing d) => d switch
    {
        System.Windows.Media.DrawingGroup g => $"group of {g.Children.Count} (opacity {g.Opacity:0.00}, {(g.Transform is null ? "" : "transform, ")}{(g.ClipGeometry is null ? "" : "clip, ")}{System.Windows.Media.RenderOptions.GetBitmapScalingMode(g)}) at {Box(g.Bounds)}"
            + (g.Children.Count is > 0 and < 4 ? ": " + string.Join("; ", g.Children.Select(Describe)) : ""),
        System.Windows.Media.ImageDrawing i => $"picture {i.ImageSource.Width:0}x{i.ImageSource.Height:0} into {Box(i.Rect)}",
        System.Windows.Media.GeometryDrawing gd => $"shape {gd.Geometry.GetType().Name} {gd.Brush?.GetType().Name} at {Box(gd.Bounds)}",
        System.Windows.Media.GlyphRunDrawing => "text",
        _ => d.GetType().Name,
    };

    private static string Box(System.Windows.Rect r) => r.IsEmpty ? "nothing" : $"{r.X:0},{r.Y:0} {r.Width:0}x{r.Height:0}";

    /// <summary>A quick fingerprint of a frame's pixels.</summary>
    private static ulong Sum(byte[] pixels)
    {
        ulong h = 1469598103934665603;
        foreach (var v in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(pixels)) h = (h ^ v) * 1099511628211;
        return h;
    }
}
