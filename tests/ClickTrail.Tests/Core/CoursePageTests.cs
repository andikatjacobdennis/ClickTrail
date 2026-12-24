using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A course's map, its page with the test and the common mistakes, and the page that plays one video.</summary>
public class CoursePageTests
{
    private const string Series = """
        { "schema": "clicktrail.playlist.v1", "title": "Values & references", "description": "Four short lessons.", "course": { "first": 11 }, "videos": [
          { "title": "Variables", "url": "https://videos.example/watch?v=one", "description": "A name for a value.\n\nLinks below.", "tools": ["A code editor"],
            "terms": [ { "term": "Variable", "meaning": "A name for a place that holds a value." }, { "term": "Type", "meaning": "What kind of value it is." } ],
            "scenes": [ { "kind": "card", "role": "intro", "title": "Variables", "seconds": 3 },
              { "kind": "code", "chapter": "A name <for> a value", "language": "csharp", "code": "int age = 30;", "narration": "This variable holds thirty.", "seconds": 5 },
              { "kind": "card", "chapter": "Question", "title": "What does it hold?", "choices": ["A value", "A file"], "answer": 1, "answerNote": "The value itself.", "countdown": 3, "seconds": 6 } ] },
          { "title": "The stack", "needs": ["Variables"], "terms": [ { "term": "Stack", "meaning": "Where a method keeps its own variables." } ],
            "scenes": [ { "kind": "code", "language": "csharp", "code": "int n = 5;", "wrong": "int n = \"5\";", "mistake": "Text in a number", "seconds": 5 } ] },
          { "title": "The heap", "needs": ["video 1", "stack", "Pointers"], "terms": [ { "term": "Heap", "meaning": "Where objects live." } ], "scenes": [ { "kind": "card", "title": "Heap", "seconds": 3 } ] },
          { "title": "Boxing", "needs": ["The heap"], "scenes": [ { "kind": "card", "title": "Boxing", "seconds": 3 } ] },
          { "title": "Next subject", "scenes": [ { "kind": "card", "title": "Next", "seconds": 3 } ] } ] }
        """;

    private static List<CourseVideo> Videos(VideoPlaylist p) => p.Videos.Select((c, i) =>
    {
        var made = Restructure.Apply(c);
        return new CourseVideo(c, new CompositionTimeline(made, Pacing.EstimatedNarration(made)), c.Url ?? $"0{i + 1} - {c.Title}.mp4");
    }).ToList();

    [Fact]
    public void The_map_finds_what_each_video_builds_on()
    {
        var stops = CourseMap.Of(VideoPlaylist.FromJson(Series).Videos);
        Assert.Equal(new[] { 0 }, stops[1].After);
        // A video's number, a key term of the one before, and something no video here explains.
        Assert.Equal(new[] { 0, 1 }, stops[2].After);
        Assert.Equal(new[] { "Pointers" }, stops[2].Outside);
        Assert.Equal(new[] { 2 }, stops[3].After);
        Assert.Empty(stops[4].After);
        Assert.Contains("Video 13 builds on videos 11 and 12.", CourseMap.Words(stops, 11), StringComparison.Ordinal);
    }

    [Fact]
    public void The_map_is_a_drawing_with_a_link_for_each_video()
    {
        var p = VideoPlaylist.FromJson(Series);
        var svg = System.Xml.Linq.XDocument.Parse(CourseMap.Svg(p.Videos, p.Videos.Select((_, i) => (string?)$"#video-{i}").ToList(), "#123456", first: 11, across: 3));
        System.Xml.Linq.XNamespace n = "http://www.w3.org/2000/svg";
        Assert.Equal(5, svg.Descendants(n + "a").Count());
        Assert.Contains(svg.Descendants(n + "text"), t => t.Value == "13");
        // Four arrows of what builds on what, and a lighter one to the video that starts something new.
        var arrows = svg.Descendants(n + "path").Where(x => x.Parent!.Name.LocalName != "marker").ToList();
        Assert.Equal(4, arrows.Count(a => (string?)a.Attribute("stroke") == "#123456"));
        Assert.Single(arrows, a => (string?)a.Attribute("stroke") != "#123456");
        // No box is outside the picture.
        var size = ((string)svg.Root!.Attribute("viewBox")!).Split(' ').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        foreach (var box in svg.Descendants(n + "rect").Where(r => r.Attribute("rx") is not null))
            Assert.InRange((double)box.Attribute("x")! + (double)box.Attribute("width")!, 0, size[2]);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(5)] [InlineData(23)] [InlineData(60)]
    public void A_map_of_any_size_can_be_drawn(int count)
    {
        var videos = Enumerable.Range(1, count).Select(k => new VideoComposition { Title = $"Lesson about something with a long name {k}", Needs = k > 2 ? new() { $"Video {k - 2}", $"Video {Math.Max(1, k / 2)}" } : null }).ToList();
        var svg = System.Xml.Linq.XDocument.Parse(CourseMap.Svg(videos));
        Assert.Equal(count, svg.Descendants().Count(e => e.Name.LocalName == "rect" && e.Attribute("rx") is not null));
    }

    [Fact]
    public void The_test_asks_each_videos_questions_and_its_terms_with_the_answers_at_the_end()
    {
        var p = VideoPlaylist.FromJson(Series);
        var videos = Videos(p);
        var test = CoursePage.Test(videos);
        Assert.Equal("What does it hold?", test[0].Question);
        Assert.Equal("A) A value", test[0].Answer);
        Assert.Contains(test, q => q.Question == "What does \"Stack\" mean?" && q.Video == 1);
        Assert.Equal(test.Count, test.Select(q => q.Question).Distinct().Count());
        Assert.All(test, q => { Assert.InRange(q.Right, 0, q.Choices.Count - 1); Assert.Equal(q.Choices.Count, q.Choices.Distinct().Count()); });
        string text = CoursePage.TestText(p.Title, videos, test, 11);
        Assert.StartsWith("Values & references: test yourself (", text, StringComparison.Ordinal);
        int answers = text.IndexOf("\nAnswers\n", StringComparison.Ordinal);
        Assert.True(answers > text.LastIndexOf("What does", StringComparison.Ordinal));
        Assert.Matches(new Regex(@"1\. A\) A value\. The value itself\. Video 11 at \d:\d\d: https://videos\.example/watch\?v=one&t=\d+s"), text[answers..]);
        Assert.DoesNotContain("..", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_common_mistakes_name_the_video_and_show_both_ways()
    {
        var p = VideoPlaylist.FromJson(Series);
        string md = CoursePage.MistakesMarkdown(p.Title, Videos(p), 11);
        Assert.Contains("## 12. The stack", md, StringComparison.Ordinal);
        Assert.Contains("### Text in a number", md, StringComparison.Ordinal);
        Assert.Contains("[Video 12 at 0:00](02%20-%20The%20stack.mp4#t=0)", md, StringComparison.Ordinal);
        Assert.Contains("```csharp\nint n = \"5\";\n```", md, StringComparison.Ordinal);
        Assert.DoesNotContain("## 11.", md, StringComparison.Ordinal);
    }

    [Fact]
    public void The_course_page_holds_everything_and_its_links_lead_somewhere()
    {
        var p = VideoPlaylist.FromJson(Series);
        var videos = Videos(p);
        string html = CoursePage.Html(p, videos, CoursePage.Test(videos), new[] { ("flashcards.pdf", "Flashcards (PDF)") });
        Assert.Contains("<h1>Values &amp; references</h1>", html, StringComparison.Ordinal);
        Assert.Contains("A name &lt;for&gt; a value", html, StringComparison.Ordinal);
        Assert.DoesNotContain("A name <for>", html, StringComparison.Ordinal);
        Assert.Contains("Watch first: <a href=\"#video-11\">Variables</a>, <a href=\"#video-12\">The stack</a>", html, StringComparison.Ordinal);
        Assert.Contains("You need: Pointers", html, StringComparison.Ordinal);
        Assert.Contains("href=\"02%20-%20The%20stack.mp4\"", html, StringComparison.Ordinal);
        var ids = Regex.Matches(html, "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.All(Regex.Matches(html, "href=\"#([^\"]+)\"").Select(m => m.Groups[1].Value), id => Assert.Contains(id, ids));
        // It works from a folder with no connection: nothing is fetched.
        Assert.DoesNotContain("src=\"http", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<link", html, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------ the player page

    private const string Lesson = """
        { "title": "Press & see", "player": true, "terms": [ { "term": "Box", "meaning": "An object that holds a value." } ], "scenes": [
          { "kind": "card", "role": "intro", "title": "Start", "seconds": 3, "narration": "Welcome to this lesson. It is short." },
          { "kind": "code", "chapter": "Code", "language": "csharp", "code": "object o = 5;", "seconds": 8, "narration": "The five is copied into a box </script> now.",
            "hotspots": [ { "x": 0.1, "y": 0.2, "width": 0.3, "height": 0.1, "text": "To the question", "to": "question" },
                          { "x": 0.5, "y": 0.2, "text": "Go on", "at": 2, "until": 4, "wait": true }, { "x": 0.5, "y": 0.5, "text": "Read more", "link": "https://docs.example/box" } ] },
          { "kind": "card", "chapter": "Question", "title": "Where is it?", "choices": ["Heap", "Stack"], "answer": 1, "countdown": 3, "seconds": 7 } ] }
        """;

    private static (string Html, JsonNode Data, CompositionTimeline T) Player(string json, bool scorm = false)
    {
        var made = Restructure.Apply(VideoComposition.FromJson(json));
        var t = new CompositionTimeline(made, Pacing.EstimatedNarration(made));
        string html = PlayerPage.Html(t, "My lesson #1.mp4", CaptionFiles.Cues(t, t.NarrationSeconds), scorm);
        int from = html.IndexOf("id=\"data\">", StringComparison.Ordinal) + 10, to = html.IndexOf("</script>", from, StringComparison.Ordinal);
        return (html, JsonNode.Parse(html[from..to])!, t);
    }

    [Fact]
    public void The_player_page_holds_the_chapters_words_questions_and_places_to_press()
    {
        var (html, data, t) = Player(Lesson);
        Assert.Contains("<title>Press &amp; see</title>", html, StringComparison.Ordinal);
        Assert.Contains("src=\"My%20lesson%20%231.mp4\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("%DATA%", html, StringComparison.Ordinal);
        Assert.Equal(new[] { "Code", "Question" }, data["chapters"]!.AsArray().Select(c => (string)c!["text"]!));
        // The narration may hold anything: it cannot end the page's script.
        Assert.Contains(data["lines"]!.AsArray(), l => ((string)l!["text"]!).Contains("</script>", StringComparison.Ordinal));
        var ask = Assert.Single(data["asks"]!.AsArray())!;
        Assert.Equal("Where is it?", (string)ask["question"]!);
        // It stops before the answer shows, and goes on from there.
        Assert.InRange((double)ask["at"]!, t.Starts[2] + 0.3, t.Starts[2] + t.Lengths[2]);
        Assert.True((double)ask["answer"]! > (double)ask["at"]!);
        var spots = data["spots"]!.AsArray();
        Assert.Equal(3, spots.Count);
        Assert.Equal(Math.Round(t.Starts[2], 2), Math.Round((double)spots[0]!["to"]!, 2));
        Assert.Equal(2, (double)spots[1]!["until"]! - (double)spots[1]!["at"]!, 1);
        Assert.True((bool)spots[1]!["wait"]!);
        Assert.Equal("https://docs.example/box", (string)spots[2]!["link"]!);
        Assert.False((bool)data["scorm"]!);
        Assert.True((bool)Player(Lesson, scorm: true).Data["scorm"]!);
    }

    [Theory]
    [InlineData("\"to\": \"question\"", "\"to\": \"nowhere\"", "\"nowhere\"")]
    [InlineData("\"x\": 0.1,", "\"x\": 0.9,", "inside the frame")]
    [InlineData("\"link\": \"https://docs.example/box\"", "\"link\": \"docs.example\"", "full web address")]
    [InlineData("\"link\": \"https://docs.example/box\"", "\"link\": \"https://docs.example/box\", \"to\": \"1:20\"", "give one")]
    [InlineData("\"text\": \"Go on\", ", "", "needs \"text\"")]
    public void A_place_to_press_that_cannot_work_is_named(string change, string with, string says)
    {
        Assert.Empty(VideoComposition.FromJson(Lesson).Validate());
        var problems = VideoComposition.FromJson(Lesson.Replace(change, with, StringComparison.Ordinal)).Validate().ToList();
        Assert.Contains(problems, p => p.Contains(says, StringComparison.Ordinal) && p.StartsWith("Scene 2, hotspot", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("scene 3", 2)] [InlineData("Question", 2)] [InlineData("code", 1)]
    public void A_place_leads_to_a_chapter_or_a_scene(string to, int scene)
    {
        var (_, _, t) = Player(Lesson);
        Assert.Equal(t.Starts[scene], PlayerPage.Goes(t, to));
        Assert.Equal(4, PlayerPage.Goes(t, "0:04"));
        Assert.Null(PlayerPage.Goes(t, "9:00"));
        Assert.Null(PlayerPage.Goes(t, "scene 9"));
    }

    [Fact]
    public void The_training_packages_list_can_be_read()
    {
        var made = System.Xml.Linq.XDocument.Parse(PlayerPage.Manifest(VideoComposition.FromJson(Lesson), "index.html", new[] { "index.html", "video.mp4" }));
        System.Xml.Linq.XNamespace n = "http://www.imsproject.org/xsd/imscp_rootv1p1p2", a = "http://www.adlnet.org/xsd/adlcp_rootv1p2";
        Assert.Equal("Press & see", made.Descendants(n + "item").Single().Element(n + "title")!.Value);
        var resource = made.Descendants(n + "resource").Single();
        Assert.Equal("sco", (string)resource.Attribute(a + "scormtype")!);
        Assert.Equal((string)made.Descendants(n + "item").Single().Attribute("identifierref")!, (string)resource.Attribute("identifier")!);
        Assert.Equal(2, resource.Elements(n + "file").Count());
        Assert.Equal((string)made.Descendants(n + "organizations").Single().Attribute("default")!, (string)made.Descendants(n + "organization").Single().Attribute("identifier")!);
    }
}
