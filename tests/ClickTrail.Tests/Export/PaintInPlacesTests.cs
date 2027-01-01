using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>A frame painted only where it differs from the one before has the very pixels it has when painted whole.</summary>
public sealed class PaintInPlacesTests(ITestOutputHelper output)
{
    private static CompositionRenderer Drawer(CompositionTimeline timeline, bool places) =>
        new(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { PaintInPlaces = places };

    private static VideoComposition Lesson(string scenes, string canvas = "") => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.composition.v1", "title": "T", "canvas": { "width": 960, "height": 540, "fps": 15, "progressBar": false{{canvas}} }, "scenes": [ {{scenes}} ] }
        """);

    private const string Code = """
        { "kind": "code", "title": "Program.cs", "language": "csharp", "reveal": true, "seconds": 5,
          "code": "int total = 0;\nfor (int i = 0; i < 3; i++)\n{\n    total += i;\n}\nConsole.WriteLine(total);" }
        """;
    private const string Card = """{ "kind": "card", "title": "A card", "subtitle": "That fades in", "seconds": 2 }""";
    private const string Text = """, "overlays": [ { "type": "text", "text": "A line that comes and goes", "start": 1, "end": 2 } ] }""";

    private async Task<int> SameAsWhole(VideoComposition c)
    {
        var timeline = new CompositionTimeline(c);
        var fast = Drawer(timeline, true);
        using var whole = Drawer(timeline, false);
        int places = 0;
        (int Frame, byte[] Pixels)? before = null;
        var asked = new List<int>();     // the frames that "fast" has painted
        try
        {
            for (int i = 0; i < timeline.FrameCount; i++)
            {
                // Now and then out of order, as a drawer that takes every fourth run of frames is asked.
                if (i % 40 == 39) i += 7;
                if (i >= timeline.FrameCount) break;
                var a = await fast.RenderAsync(i);
                asked.Add(i);
                var b = await whole.RenderAsync(i);
                if (!a.AsSpan().SequenceEqual(b))
                {
                    // Seen three times in many thousands of pictures, on a busy computer: the system painted one letter a trace differently
                    // (seven dots). So the picture is painted again by a new drawer: what is painted in places must be the one that comes out then.
                    var again = await Whole(i);
                    var wrong = Enumerable.Range(0, a.Length).Where(k => a[k] != again[k]).ToList();
                    if (wrong.Count == 0) output.WriteLine($"frame {i}: the picture to compare with was painted differently once, in {Enumerable.Range(0, b.Length).Count(k => b[k] != again[k])} bytes");
                    // Or the letter was painted in the other way before, and is still there: then the frame before does not come out as it did, either.
                    else if (before is { } last && wrong.All(k => a[k] == last.Pixels[k]) && await Whole(last.Frame) is var now && wrong.All(k => now[k] == again[k]))
                    {
                        output.WriteLine($"frame {i}: {wrong.Count} bytes are painted differently from now on, also in the frame before");
                        places += fast.InPlaces;
                        fast.Dispose();
                        fast = Drawer(timeline, true);
                        asked = new() { i };
                        Assert.True((await fast.RenderAsync(i)).AsSpan().SequenceEqual(again), $"frame {i}, painted anew");
                    }
                    // Or it was painted that way while it was painted in places. A mistake made there comes again when the same frames are painted once more; this does not.
                    else if (await AllAgain() is var (drawer, repeated) && repeated.AsSpan().SequenceEqual(again))
                    {
                        output.WriteLine($"frame {i}: {wrong.Count} bytes were painted differently once, in places");
                        places += fast.InPlaces - drawer.InPlaces;
                        fast.Dispose();
                        fast = drawer;
                    }
                    else
                    {
                        int w = timeline.Composition.Size.Width;
                        Assert.Fail($"frame {i} differs in {wrong.Count} bytes, by up to {wrong.Max(k => Math.Abs(a[k] - again[k]))}, x {wrong.Min(k => k / 4 % w)} to {wrong.Max(k => k / 4 % w)}, y {wrong[0] / 4 / w} to {wrong[^1] / 4 / w}; painted {string.Join(" / ", fast.LastPlaces ?? new())}");
                    }
                    b = again;
                }
                before = (i, b.ToArray());
            }
            places += fast.InPlaces;
        }
        finally { fast.Dispose(); }
        Assert.Equal(0, whole.InPlaces);
        output.WriteLine($"{places} of {timeline.FrameCount} frames painted in places");
        return places;

        async Task<(CompositionRenderer Drawer, byte[] Last)> AllAgain()
        {
            var drawer = Drawer(timeline, true);
            var last = Array.Empty<byte>();
            foreach (int frame in asked) last = await drawer.RenderAsync(frame);
            return (drawer, last.ToArray());
        }

        async Task<byte[]> Whole(int frame)
        {
            using var once = Drawer(timeline, false);
            return (await once.RenderAsync(frame)).ToArray();
        }
    }

    [Fact]
    public async Task Code_being_typed_is_painted_only_where_it_changes_and_looks_the_same() =>
        Assert.True(await SameAsWhole(Lesson(Card + "," + Code)) > 20);

    [Fact]
    public async Task Text_that_comes_and_goes_over_a_card_looks_the_same() =>
        await SameAsWhole(Lesson(Card.Replace("\"seconds\": 2 }", "\"seconds\": 3 " + Text, StringComparison.Ordinal) + "," + Code + "," + Card));

    [Fact]
    public async Task Code_over_a_background_that_lets_something_through_looks_the_same() =>
        Assert.True(await SameAsWhole(Lesson(Code, """, "background": "#801E293B" """)) > 20);

    [Fact]
    public async Task A_frame_described_as_a_repeat_has_the_same_pixels_through_a_change_of_scene()
    {
        var timeline = new CompositionTimeline(Lesson(Card + "," + Code + "," + Card));
        using var describer = Drawer(timeline, true);
        using var painter = Drawer(timeline, false);
        using var again = Drawer(timeline, true);
        byte[]? lastId = null, last = null;
        int repeats = 0;
        for (int i = 0; i < timeline.FrameCount; i++)
        {
            var id = await describer.DescribeAsync(i);
            var pixels = await painter.RenderAsync(i);
            Assert.NotNull(id);
            // The same frame has the same fingerprint whichever frames were described before it.
            if (i % 9 == 0) Assert.Equal(id, await again.DescribeAsync(i));
            if (lastId is not null && id.AsSpan().SequenceEqual(lastId))
            {
                repeats++;
                Assert.True(pixels.AsSpan().SequenceEqual(last), $"frame {i} is not a repeat");
            }
            (lastId, last) = (id, pixels);
        }
        Assert.True(repeats > 10, $"{repeats}");
    }

    [Fact]
    public void A_part_of_a_drawing_holds_what_reaches_into_the_place_and_looks_the_same_there()
    {
        var circle = new GeometryDrawing(new RadialGradientBrush(Colors.Gold, Colors.Navy), new Pen(Brushes.White, 3), new EllipseGeometry(new Point(60.3, 60.7), 40, 30));
        var far = new GeometryDrawing(Brushes.Red, null, new RectangleGeometry(new Rect(150, 150, 20, 20)));
        var turned = new DrawingGroup { Children = { far, circle }, Transform = new RotateTransform(7), Opacity = 0.6 };
        var all = new DrawingGroup { Children = { far, turned } };
        Assert.Null(DrawingPart.Of(all, new List<Int32Rect> { new(0, 190, 5, 5) }));
        var place = new Int32Rect(40, 50, 30, 30);
        var part = Assert.IsType<DrawingGroup>(DrawingPart.Of(all, new List<Int32Rect> { place }));
        Assert.Equal(circle, Assert.Single(Assert.IsType<DrawingGroup>(Assert.Single(part.Children)).Children));
        Assert.Equal(Pixels(all), Pixels(part));

        byte[] Pixels(Drawing d)
        {
            byte[]? pixels = null;
            // Painted on a thread of its own kind, from a copy that any thread may read.
            var copy = d.Clone();
            copy.Freeze();
            var thread = new Thread(() =>
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawDrawing(copy);
                var target = new System.Windows.Media.Imaging.RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                pixels = new byte[place.Width * place.Height * 4];
                target.CopyPixels(place, pixels, place.Width * 4, 0);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return pixels!;
        }
    }
}
