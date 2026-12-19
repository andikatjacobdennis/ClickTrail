using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Static fields in a memory scene: in a box of their own, outliving every frame, keeping objects alive.</summary>
public sealed class MemoryStaticsTests
{
    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static HeapObject List(int count) => new()
    {
        Id = "l1", Type = "List<string>", Fields = { new MemoryCell { Name = "Count", Type = "int", Value = count.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
    };

    private static Scene Names() => new()
    {
        Kind = SceneKind.Memory, Title = "Names",
        Narration = "The list is made once. Add puts a name in it. Then Add returns.",
        Steps =
        {
            new SceneStep { Statics = new() { new MemoryCell { Name = "all", Type = "List<string>", Ref = "l1" } }, Heap = new() { List(0) } },
            new SceneStep
            {
                Stack = new() { new MemoryFrame { Name = "Add", Variables = { new MemoryCell { Name = "name", Type = "string", Ref = "s1" } } } },
                Heap = new() { List(1), new HeapObject { Id = "s1", Type = "string", Value = "\"Ann\"" } },
            },
            new SceneStep { Stack = new() },
        },
    };

    [Fact]
    public void Static_fields_last_from_step_to_step_and_are_checked()
    {
        var states = MemoryState.Of(Names());
        Assert.All(states, x => Assert.Equal("l1", Assert.Single(x.Statics).Ref));
        Assert.Empty(states[2].Stack);
        // Step 1 may hold static fields alone.
        var c = new VideoComposition { Scenes = { Names() } };
        Assert.Empty(c.Validate());
        // A static field must point at an object on the heap, like any reference, and only a few fit.
        c.Scenes[0].Steps[2].Statics = new() { new MemoryCell { Name = "gone", Ref = "x9" } };
        c.Scenes[0].Steps[1].Statics = Enumerable.Range(1, 7).Select(i => new MemoryCell { Name = $"f{i}", Value = "0" }).ToList();
        var problems = c.Validate().ToList();
        Assert.Contains("Scene 1: step 3: \"gone\" refers to \"x9\", which is not on the heap in this step.", problems);
        Assert.Contains("Scene 1: step 2: up to 6 static fields can be shown.", problems);
        Assert.Contains("Scene 1: step 1 needs a \"stack\", a \"heap\" or \"statics\".",
            new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Memory, Steps = { new SceneStep { Note = "nothing" } } } } }.Validate());
    }

    [Fact]
    public void Static_fields_are_drawn_in_their_own_box_with_an_arrow_to_what_they_hold() => Sta(() =>
    {
        // Static fields' own teal: the dashed box and its words.
        static int Teal(byte[] px)
        {
            int n = 0;
            for (int i = 0; i < px.Length; i += 4) if (px[i + 2] < 110 && px[i + 1] > 215 && px[i] > 195 && px[i + 1] > px[i]) n++;
            return n;
        }
        var c = new VideoComposition { Title = "Statics", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false }, Scenes = { Names() } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var last = r.Render(t.Lesson(0)!.Steps[2] + 0.8);
        Assert.True(Teal(last) > 200, $"{Teal(last)}");
        // The same scene with the list held by a stack variable instead: no static box.
        var plain = Names();
        foreach (var step in plain.Steps) step.Statics = null;
        plain.Steps[0].Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "all", Type = "List<string>", Ref = "l1" } } } };
        plain.Steps[2].Stack = null;
        var c2 = new VideoComposition { Title = "Stack", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false }, Scenes = { plain } };
        var t2 = new CompositionTimeline(c2, new Dictionary<int, double> { [0] = 6.0 });
        using var r2 = new CompositionRenderer(t2, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        Assert.Equal(0, Teal(r2.Render(t2.Lesson(0)!.Steps[2] + 0.8)));
        return 0;
    });
}
