using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What the scenes about systems need of the figures they share with the others: windows that cut off what is in them, and the shape of the frame.</summary>
public sealed class FigureWindowTests
{
    [Fact]
    public void A_box_covers_words_only_where_it_is_seen()
    {
        // A long box in a window: what the window cuts off lies over the words beside it, and is not seen there.
        FigurePlan Sheet(bool clips)
        {
            var sheet = new FigureSheet(800, 400);
            var window = sheet.Area(40, 40, 300, 100, "", "none", "none");
            window.Clips = clips;
            var words = sheet.Label(500, 90, 300, "Words beside the window");
            sheet.Area(60, 60, 700, 60, "", "accent").On(window).Layer = words.Layer + 1;
            return new FigurePlan(sheet) { End = 1 };
        }
        Assert.Contains("partly behind another box", Assert.Single(FigureChecks.Of(Sheet(false))));
        Assert.Empty(FigureChecks.Of(Sheet(true)));
    }

    [Theory]
    [InlineData("\"width\": 1920, \"height\": 1080", false)]
    [InlineData("\"width\": 1080, \"height\": 1920", true)]
    [InlineData("\"width\": 1080, \"height\": 1080", false)]
    [InlineData("\"resolution\": \"HD\"", false)]
    [InlineData("\"resolution\": \"VGA\"", false)]
    public void A_scene_is_laid_out_for_the_frame_it_is_shown_in(string canvas, bool tall)
    {
        const string stages = """{ "kind": "pipeline", "title": "Pipeline", "pipeline": { "stages": [ { "name": "Build", "seconds": 5 }, { "name": "Test", "seconds": 5 }, { "name": "Pack", "seconds": 5 }, { "name": "Deploy", "seconds": 5 } ] } }""";
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { {{canvas}} }, "scenes": [ {{stages}} ] }""");
        Assert.Empty(c.Validate());
        var sheet = Assert.IsType<FigurePlan>(new CompositionTimeline(c).Lesson(0)!.Family).Sheet;
        Assert.True(tall == sheet.Width <= 1000, $"{canvas}: {sheet.Width:0} × {sheet.Height:0}");
    }
}
