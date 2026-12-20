using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Hand-drawn charts, and the source line any scene can carry.</summary>
public sealed class SketchAndSourceTests
{
    private const string Json = """
        { "title": "Sketch", "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "captions": false, "background": "#FBF7EE", "background2": "#F1EADB" },
          "scenes": [ { "kind": "chart", "title": "A cat's day", "seconds": 4, "source": "Watching one cat for a week",
            "chart": { "type": "column", "style": "sketch", "labels": ["Sleep", "Eat", "Play"],
              "series": [ { "name": "Hours", "values": [14, 1.5, 2] } ] } } ] }
        """;

    /// <summary>The words drawn in a frame with where they are, and how many shapes.</summary>
    private static (List<(string Text, Rect Box)> Words, int Shapes) Drawn(VideoComposition c, double at)
    {
        var words = new List<(string, Rect)>();
        int shapes = 0;
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at);
            void Walk(Drawing d, Matrix m)
            {
                switch (d)
                {
                    case DrawingGroup g:
                        var inner = g.Transform is { } tr ? tr.Value * m : m;
                        foreach (var child in g.Children) Walk(child, inner);
                        break;
                    case GeometryDrawing:
                        shapes++;
                        break;
                    case GlyphRunDrawing { GlyphRun.Characters: { } chars } text:
                        var box = text.Bounds;
                        box.Transform(m);
                        words.Add((new string(chars.ToArray()).Trim(), box));
                        break;
                }
            }
            Walk(r.LastDrawing!, Matrix.Identity);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return (words, shapes);
    }

    [Fact]
    public void A_source_is_shown_under_the_chart_in_room_kept_for_it()
    {
        Assert.Equal("Source: A survey", CompositionRenderer.SourceWords("source:  A survey "));
        Assert.Equal("Source: Shop records", CompositionRenderer.SourceWords("Shop records"));
        var c = VideoComposition.FromJson(Json);
        Assert.Empty(c.Validate());
        Assert.Equal("Watching one cat for a week", VideoComposition.FromJson(c.ToJson()).Scenes[0].Source);
        var (words, _) = Drawn(c, 3);
        var source = Assert.Single(words, w => w.Text == "Source: Watching one cat for a week");
        // Below every word of the chart itself (the names under the columns included).
        foreach (var w in words.Where(w => w.Text is "Sleep" or "Eat" or "Play" or "0"))
            Assert.True(source.Box.Top >= w.Box.Bottom - 0.5, $"\"{w.Text}\" ends at {w.Box.Bottom:0}, the source starts at {source.Box.Top:0}");

        c.Scenes[0].Source = new string('x', 170);
        Assert.Contains(c.Validate(), p => p.Contains("\"source\" is one short line"));
        // The spelling check reads it.
        c.Scenes[0].Source = "A data-base of homes";
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "The database", Seconds = 2 });
        Assert.Contains(ContentChecks.Spellings(c), n => n.Text.Contains("\"data-base\" (scene 1)"));
    }

    [Fact]
    public void A_caption_bar_stays_clear_of_a_chart_and_its_source()
    {
        var c = VideoComposition.FromJson(Json);
        c.Scenes[0].Caption = "Drawn by hand, with its source";
        var (words, _) = Drawn(c, 3);
        var caption = Assert.Single(words, w => w.Text == "Drawn by hand, with its source");
        var source = Assert.Single(words, w => w.Text == "Source: Watching one cat for a week");
        // The chart (its names under the columns) and then the source line, both above the bar.
        foreach (var w in words.Where(w => w.Text is "Sleep" or "Eat" or "Play" or "0"))
            Assert.True(w.Box.Bottom <= source.Box.Top + 0.5, $"\"{w.Text}\" ends at {w.Box.Bottom:0}, the source starts at {source.Box.Top:0}");
        Assert.True(source.Box.Bottom <= caption.Box.Top, $"the source ends at {source.Box.Bottom:0}, the caption starts at {caption.Box.Top:0}");
    }

    [Fact]
    public void A_sketched_chart_keeps_its_words_draws_by_hand_and_stays_still()
    {
        var sketched = VideoComposition.FromJson(Json);
        var plain = VideoComposition.FromJson(Json);
        plain.Scenes[0].Chart!.Style = null;
        var (handWords, handShapes) = Drawn(sketched, 3);
        var (plainWords, plainShapes) = Drawn(plain, 3);
        // Every word is still there, in the same place.
        foreach (var w in plainWords)
            Assert.Contains(handWords, h => h.Text == w.Text && Math.Abs(h.Box.X - w.Box.X) < 0.5 && Math.Abs(h.Box.Y - w.Box.Y) < 0.5);
        // Pencil strokes and lines drawn twice: many more shapes.
        Assert.True(handShapes > plainShapes * 3, $"{handShapes} shapes drawn by hand against {plainShapes}");
        // The same moment is drawn the same way every time: the strokes do not flicker.
        Assert.Equal(handShapes, Drawn(sketched, 3).Shapes);

        sketched.Scenes[0].Chart!.Style = "chalk";
        Assert.Contains(sketched.Validate(), p => p.Contains("the chart's \"style\" is \"sketch\""));
    }
}
