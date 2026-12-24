using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>
/// What every kind of scene kept in one place (<see cref="SceneFamilies"/>) has to do: its JSON is read, passes its checks and
/// comes back the same; it is laid out so that everything can be read; its frames are known before they are painted, and
/// its picture changes as its steps come. Each kind's own tests give their samples to it.
/// </summary>
internal static class FamilyCheck
{
    private const int W = 640, H = 360, Fps = 15;

    /// <summary>A composition of these scenes ("{ \"kind\": …, … }"), read and checked.</summary>
    public static VideoComposition Read(params string[] scenes) => Shaped(W, H, scenes);

    private static VideoComposition Shaped(int w, int h, params string[] scenes)
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{w}}, "height": {{h}}, "fps": {{Fps}}, "progressBar": false }, "scenes": [ {{string.Join(",\n", scenes)}} ] }""");
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        return c;
    }

    /// <summary>What is wrong with a scene, as its author is told.</summary>
    public static IReadOnlyList<string> Problems(string scene) =>
        VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{scene}} ] }""").Validate().ToList();

    /// <summary>One problem is found, and it says this. A wrong scene is planned and told in words before its problems are shown, so neither may fail.</summary>
    public static void Wrong(string scene, string says)
    {
        foreach (string canvas in new[] { "\"width\": 640, \"height\": 360", "\"width\": 360, \"height\": 640" })
        {
            var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { {{canvas}} }, "scenes": [ {{scene}} ] }""");
            _ = new CompositionTimeline(c, Pacing.EstimatedNarration(c)).Lesson(0);
            foreach (var s in c.Scenes)
            {
                _ = SceneWords.For(s);
                foreach (var family in SceneFamilies.All) { _ = family.Words(s).Count(); family.Files(s, (_, _, _, _) => { }); }
            }
        }
        var problems = Problems(scene);
        Assert.True(problems.Any(p => p.Contains(says, StringComparison.OrdinalIgnoreCase)), $"Expected \"{says}\" in: {(problems.Count == 0 ? "(no problems)" : string.Join(" | ", problems))}");
    }

    /// <summary>A scene's plan against its narration (its words are timed by how long they are usually said).</summary>
    public static FigurePlan Plan(string scene, bool tall = false)
    {
        var c = tall ? Shaped(360, 640, scene) : Read(scene);
        return Assert.IsType<FigurePlan>(new CompositionTimeline(c, Pacing.EstimatedNarration(c)).Lesson(0)!.Family);
    }

    /// <summary>The figures whose words are seen at a moment, by their names.</summary>
    public static IReadOnlyList<string> Seen(FigurePlan plan, double t) =>
        plan.Sheet.Figures.Where(f => f.Name.Length > 0 && f.At(t).Opacity > 0.5).Select(f => f.Name).ToList();

    /// <summary>What a figure says at a moment.</summary>
    public static string Says(FigurePlan plan, string name, double t) => (plan.Find(name) ?? throw new KeyNotFoundException($"No figure is named \"{name}\": {string.Join(", ", plan.Sheet.Figures.Select(f => f.Name).Where(n => n.Length > 0).Take(80))}")).At(t).Text.To;

    /// <summary>Reads, plans and draws each scene, wide (and upright too when asked), and says everything that is wrong at once.</summary>
    public static async Task AllAsync(IReadOnlyList<string> scenes, bool uprightToo = false)
    {
        await DrawAsync(Read(scenes.ToArray()), scenes, false);
        if (uprightToo) await DrawAsync(Shaped(360, 640, scenes.ToArray()), scenes, true);
    }

    private static async Task DrawAsync(VideoComposition c, IReadOnlyList<string> scenes, bool tall)
    {
        var wrong = new List<string>();
        // Written and read again it is the same video.
        var again = VideoComposition.FromJson(c.ToJson());
        if (again.ToJson() != c.ToJson()) wrong.Add("It does not come back the same from its own JSON.");

        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = " " });
        var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        int Frame(int scene, double at) => (int)Math.Round((t.Starts[scene] + Math.Min(at, t.Lengths[scene] - 1.0 / Fps)) * Fps);
        for (int i = 0; i < scenes.Count; i++)
        {
            string who = $"{(tall ? "upright " : "")}scene {i + 1} ({scenes[i][..Math.Min(60, scenes[i].Length)].Trim()}…)";
            if (t.Lesson(i)?.Family is not { } plan) { wrong.Add($"{who}: has no plan"); continue; }
            foreach (var note in plan.Notes) wrong.Add($"{who}: {note}");
            if (plan is FigurePlan figures) foreach (var note in FigureChecks.Of(figures, tall)) wrong.Add($"{who}: {note}");
            if (plan.End > t.Lengths[i] + 0.01) wrong.Add($"{who}: is not done when it ends ({plan.End:0.0} s of {t.Lengths[i]:0.0} s)");
            for (int k = 1; k < plan.Steps.Count; k++) if (plan.Steps[k] < plan.Steps[k - 1]) wrong.Add($"{who}: step {k + 1} comes before step {k}");
            // From 0.6 s: until then the scene before is still mixed into the picture.
            var moments = plan.Steps.Select(s => s + 0.3).Take(6).Append(0.6).Append(plan.End);
            byte[]? before = null;
            int changes = 0;
            foreach (double at in moments.Select(m => Math.Max(0.6, m)).Distinct().Order())
            {
                var (described, drawn) = await r.BothAsync(Frame(i, at));
                if (described is null || drawn is null) wrong.Add($"{who} at {at:0.0} s: its frame is not known before it is painted");
                else if (!described.AsSpan().SequenceEqual(drawn)) wrong.Add($"{who} at {at:0.0} s: described and painted differ");
                if (drawn is not null && before is not null && !drawn.AsSpan().SequenceEqual(before)) changes++;
                before = drawn;
            }
            if (plan.Steps.Count > 0 && changes == 0) wrong.Add($"{who}: nothing changes with its steps");
            var picture = await r.RenderAsync(Frame(i, plan.End));
            var empty = await r.RenderAsync(Frame(scenes.Count, 0.5));
            int seen = 0;
            for (int k = 0; k < picture.Length; k += 4) if (Math.Abs(picture[k] - empty[k]) + Math.Abs(picture[k + 1] - empty[k + 1]) + Math.Abs(picture[k + 2] - empty[k + 2]) > 12) seen++;
            if (seen < 900) wrong.Add($"{who}: hardly anything is seen at its end ({seen} pixels)");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
