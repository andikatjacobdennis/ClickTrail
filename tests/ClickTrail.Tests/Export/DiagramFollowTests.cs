using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Diagrams that follow on from the one before: zooming into a box, out of one, and a new version.</summary>
public sealed class DiagramFollowTests
{
    private static Scene Shop(string title = "The shop") => new()
    {
        Kind = SceneKind.Diagram, Title = title, Seconds = 4,
        Diagram = new DiagramOptions { Direction = DiagramDirection.Right, Text = new() { "Browser", "Api", "Db", "Browser -> Api", "Api -> Db" } },
    };

    private static Scene Follow(Action<DiagramOptions> how, params string[] text)
    {
        var o = new DiagramOptions { Direction = DiagramDirection.Right, Text = text.ToList() };
        how(o);
        return new Scene { Kind = SceneKind.Diagram, Title = "Next", Seconds = 5, Diagram = o };
    }

    [Fact]
    public void Following_on_changes_when_things_are_drawn()
    {
        var shop = Shop();
        var inside = Follow(o => o.Inside = "Api", "Router", "Orders", "Router -> Orders");
        var t = Diagrams.Times(inside, Array.Empty<TimedWord>(), shop);
        Assert.True(t.Nodes[0] >= Diagrams.ZoomSeconds + 0.3 - 1e-9, "drawn after the zoom");
        Assert.Equal(0.3, Diagrams.Times(inside, Array.Empty<TimedWord>()).Nodes[0], 6);   // with nothing before, as usual

        var outOf = Follow(o => o.OutOf = "Api", "Browser", "Api", "Db", "Browser -> Api", "Api -> Db");
        t = Diagrams.Times(outOf, Array.Empty<TimedWord>(), inside);
        Assert.All(t.Nodes, at => Assert.Equal(Diagrams.Already, at));
        Assert.All(t.Edges, at => Assert.Equal(Diagrams.Already, at));
        Assert.True(t.End >= Diagrams.ZoomSeconds);

        var later = Follow(o => o.Changes = true, "Browser", "Phone", "Api", "Db", "Cache", "Browser -> Api", "Phone -> Api", "Api -> Db", "Api -> Cache");
        t = Diagrams.Times(later, Array.Empty<TimedWord>(), shop);
        Assert.Equal(new[] { true, false, true, true, false }, t.Nodes.Select(at => at == Diagrams.Already));
        Assert.True(t.Nodes[1] >= Diagrams.ChangeSeconds + 0.3 - 1e-9 && t.Nodes[4] > t.Nodes[1], "the new boxes are drawn after the glide, in turn");
        Assert.Equal(Diagrams.ChangeSeconds, t.Edges[0], 6);                                // Browser -> Api was there: drawn again at once
        Assert.Equal(Diagrams.ChangeSeconds, t.Edges[2], 6);                                // Api -> Db too
        Assert.True(t.Edges[1] > t.Nodes[1] && t.Edges[3] > t.Nodes[4], "the new arrows after their boxes");
    }

    [Fact]
    public void Following_on_is_checked_and_cuts_in()
    {
        var c = new VideoComposition { Title = "x", Scenes = { Shop(), Follow(o => o.Inside = "Api", "Router"), Follow(o => o.OutOf = "Api", "Api", "Db") } };
        Assert.Empty(c.Validate());
        Assert.Equal(TransitionKind.Cut, c.TransitionInto(1));
        Assert.Equal(TransitionKind.Cut, c.TransitionInto(2));
        c.Scenes[1].Diagram!.Inside = "Nowhere";
        Assert.Contains(c.Validate(), p => p.Contains("\"inside\": \"Nowhere\" is not a box of the diagram before"));
        c.Scenes[1].Diagram!.Inside = "Api";
        c.Scenes[2].Diagram!.OutOf = "Gone";
        Assert.Contains(c.Validate(), p => p.Contains("\"outOf\": \"Gone\" is not a box of this diagram"));
        c.Scenes[2].Diagram!.OutOf = "Api";
        c.Scenes[2].Diagram!.Changes = true;
        Assert.Contains(c.Validate(), p => p.Contains("in one way: \"inside\", \"outOf\" or \"changes\""));

        var first = new VideoComposition { Title = "x", Scenes = { Follow(o => o.Changes = true, "A"), new Scene { Kind = SceneKind.Card, Title = "Hi", Seconds = 2 }, Follow(o => o.Changes = true, "A") } };
        Assert.Equal(2, first.Validate().Count(p => p.Contains("follow on from a diagram in the scene just before")));
        Assert.Equal(TransitionKind.Fade, first.TransitionInto(2));
    }

    [Fact]
    public void The_picture_zooms_into_the_box_and_boxes_glide_to_a_new_version()
    {
        var c = new VideoComposition
        {
            Title = "Zoom", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { Shop(), Follow(o => o.Inside = "Db", "Router", "Orders", "Router -> Orders"), Follow(o => o.Changes = true, "Router", "Orders", "Stock", "Router -> Orders", "Orders -> Stock") },
        };
        Assert.Empty(c.Validate());
        var frames = Drawn(c, t => new[]
        {
            t.Starts[1] - 0.5,                                        // the shop, drawn
            t.Starts[1] + Diagrams.ZoomSeconds * 0.5,                 // half way into Db
            t.Starts[2] + 0.31,                                       // the new version: boxes where they were
            t.Starts[2] + Diagrams.ChangeSeconds + 1.6,               // and where they are now, the new box written in
        });
        Rect Find(int frame, string text) => frames[frame].First(x => x.Text == text).Box;
        Assert.True(Find(1, "Db").Height > Find(0, "Db").Height * 1.8, "the box grows as the picture zooms in");
        var mid = new Point(1280 / 2.0, 720 / 2.0);
        double Off(Rect r) => (new Point(r.X + r.Width / 2, r.Y + r.Height / 2) - mid).Length;
        Assert.True(Off(Find(0, "Db")) > 150 && Off(Find(1, "Db")) < Off(Find(0, "Db")) * 0.8, $"and comes to the middle: {Find(0, "Db")} then {Find(1, "Db")}");
        Assert.True((Find(2, "Orders").TopLeft - Find(3, "Orders").TopLeft).Length > 5, "Orders glides to its new place");
        Assert.True(Find(3, "Stock").Left > Find(3, "Orders").Right, "the new box is drawn after the glide");
    }

    /// <summary>The words drawn in frames of a composition, at the times given (worked out from its timeline).</summary>
    private static List<List<(string Text, Rect Box)>> Drawn(VideoComposition c, Func<CompositionTimeline, double[]> times)
    {
        var frames = new List<List<(string, Rect)>>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            foreach (double at in times(t))
            {
                r.Render(at);
                var found = new List<(string, Rect)>();
                void Walk(Drawing drawing, Matrix m)
                {
                    switch (drawing)
                    {
                        case DrawingGroup g:
                            var inner = g.Transform is { } x ? x.Value * m : m;
                            foreach (var child in g.Children) Walk(child, inner);
                            break;
                        case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                            var box = text.Bounds;
                            box.Transform(m);
                            found.Add((new string(chars.ToArray()).Trim(), box));
                            break;
                    }
                }
                Walk(r.LastDrawing!, Matrix.Identity);
                frames.Add(found);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return frames;
    }
}
