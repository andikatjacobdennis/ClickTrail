using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Video templates (designs), playlists, the studio that renders them, and the tools AI assistants use.</summary>
public sealed partial class VideoTests
{
    private const string PatternsPlaylist = """
        {
          "schema": "clicktrail.playlist.v1",
          "title": "Design Patterns",
          "tags": ["designpatterns"],
          "defaults": { "template": "neon-code", "canvas": { "resolution": "VGA", "fps": 15 }, "brand": { "watermark": "Code Class" } },
          "videos": [
            { "title": "Strategy", "description": "Swap algorithms at run time.",
              "scenes": [ { "kind": "code", "title": "Fee.cs", "code": "interface IFee { decimal Apply(decimal a); }", "reveal": true, "seconds": 2 } ] },
            { "title": "Observer", "canvas": { "background": "#000000" },
              "scenes": [ { "kind": "card", "role": "section", "title": "The idea" },
                          { "kind": "diagram", "seconds": 2, "nodes": [ { "id": "s", "title": "Subject", "x": 0.3, "y": 0.5 },
                                                                       { "id": "o", "title": "IObserver", "kind": "interface", "x": 0.7, "y": 0.5, "appear": 0.4 } ],
                            "edges": [ { "from": "s", "to": "o", "style": "uses", "label": "notifies", "appear": 0.8 } ] } ] }
          ]
        }
        """;

    [Fact]
    public void A_template_fills_in_the_design_and_adds_opening_and_closing_cards()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "Generics", "template": "classroom",
              "brand": { "accent": "#00FF00", "watermark": "My channel" },
              "scenes": [ { "kind": "card", "title": "Why generics?" }, { "kind": "card", "title": "Recap", "transition": "cut" } ] }
            """, new TemplateContext("C# basics", 3, "Delegates"));
        Assert.Equal("classroom", c.Template);
        Assert.Equal("#1F2937", c.Canvas.Background);           // from the template
        Assert.Equal(CardAnimation.Typewriter, c.Canvas.CardAnimation);
        Assert.Equal("#00FF00", c.Brand.Accent);                // the composition's own setting wins
        Assert.Equal(4, c.Scenes.Count);
        Assert.Equal(("intro", "Generics", "C# basics"), (c.Scenes[0].Role, c.Scenes[0].Title, c.Scenes[0].Subtitle));
        Assert.Equal(("outro", "Now try it yourself", "Next class: Delegates"), (c.Scenes[^1].Role, c.Scenes[^1].Title, c.Scenes[^1].Subtitle));
        Assert.Equal(TransitionKind.Slide, c.Scenes[1].Transition);  // the template's transition
        Assert.Equal(TransitionKind.Cut, c.Scenes[2].Transition);    // unless the scene chose one

        // Applying again (a saved .video.json is read back) adds nothing twice.
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(4, again.Scenes.Count);

        // Without a next video the "Next" line is left out; unknown templates are named.
        var last = VideoComposition.FromJson("""{ "title": "Last", "template": "midnight", "scenes": [ { "kind": "card", "title": "x" } ] }""");
        Assert.Null(last.Scenes[^1].Subtitle);
        Assert.Contains("no video template", Assert.Throws<InvalidDataException>(() =>
            VideoComposition.FromJson("""{ "template": "nope", "scenes": [] }""")).Message);
    }

    [Fact]
    public void Users_save_their_own_templates_from_a_video_they_like()
    {
        var folder = Path.Combine(_dir.Path, "templates");
        var liked = VideoComposition.FromJson("""
            { "title": "Mine", "canvas": { "background": "#FFFFFF", "cardLayout": "split" }, "brand": { "accent": "#FF0000" },
              "scenes": [ { "kind": "card", "role": "intro", "title": "{title}", "subtitle": "by {channel}", "animation": "wipe" },
                          { "kind": "card", "title": "a", "transition": "zoom" }, { "kind": "card", "title": "b", "transition": "zoom" } ] }
            """);
        var template = VideoTemplates.FromComposition(liked, "my-brand", "My brand");
        Assert.Equal(TransitionKind.Zoom, template.Transition);
        Assert.Equal(CardAnimation.Wipe, template.Intro?.Animation);
        var path = VideoTemplates.Save(template, folder, overwrite: false);
        Assert.True(File.Exists(path));
        Assert.Throws<IOException>(() => VideoTemplates.Save(template, folder, overwrite: false));
        Assert.Throws<ArgumentException>(() => VideoTemplates.Save(new VideoTemplate { Id = "midnight" }, folder, false));
        Assert.Throws<ArgumentException>(() => VideoTemplates.Save(new VideoTemplate { Id = "../evil" }, folder, false));

        var mine = VideoTemplates.Load(folder);
        var used = VideoComposition.FromJson("""{ "title": "Next video", "brand": { "watermark": "Studio" }, "template": "my-brand", "scenes": [ { "kind": "card", "title": "x" } ] }""",
            null, mine);
        Assert.Equal("#FFFFFF", used.Canvas.Background);
        Assert.Equal(CardLayout.Split, used.Canvas.CardLayout);
        Assert.Equal(("Next video", "by Studio"), (used.Scenes[0].Title, used.Scenes[0].Subtitle));
    }

    [Fact]
    public void A_playlist_shares_its_defaults_and_numbers_its_videos()
    {
        var p = VideoPlaylist.FromJson(PatternsPlaylist);
        Assert.Empty(p.Validate());
        Assert.Equal(2, p.Videos.Count);
        var first = p.Videos[0];
        Assert.Equal(("VGA", 15, "Code Class"), (first.Canvas.Resolution, first.Canvas.Fps, first.Brand.Watermark));
        Assert.Equal("#22D3EE", first.Brand.Accent);                          // from the template named in the defaults
        Assert.Equal("Design Patterns · Part 1", first.Scenes[0].Subtitle);   // intro: {series} · Part {part}
        Assert.Equal("Next: Observer", first.Scenes[^1].Subtitle);
        Assert.Equal("#000000", p.Videos[1].Canvas.Background);               // a video's own setting wins
        Assert.Equal(CardAnimation.Zoom, p.Videos[1].Scenes[1].Animation);     // the section divider's look
        Assert.Contains(VideoPlaylist.FromJson("""{ "schema": "clicktrail.playlist.v1", "videos": [ { "scenes": [] } ] }""").Validate(),
            m => m.Contains("give it a \"title\""));
    }

    [Fact]
    public async Task A_whole_playlist_is_rendered_with_thumbnails_and_descriptions()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()));
        var folder = Path.Combine(_dir.Path, "Design Patterns");
        var made = await studio.RenderPlaylistAsync(VideoPlaylist.FromJson(PatternsPlaylist), folder, overwrite: false);
        Assert.Equal(2, made.Count);
        Assert.Equal(Path.Combine(folder, "01 - Strategy.mp4"), made[0].Video);
        Assert.True(File.Exists(Path.Combine(folder, "02 - Observer.mp4")));
        var thumb = BitmapDecoder.Create(new Uri(made[0].Thumbnail), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((1280, 720), (thumb.PixelWidth, thumb.PixelHeight));
        var description = File.ReadAllText(made[0].Description);
        Assert.StartsWith("Swap algorithms at run time.", description);
        Assert.Contains("Chapters\n0:00 Strategy", description);
        Assert.Contains("#designpatterns", description);
        Assert.Contains("1. **Strategy**", File.ReadAllText(Path.Combine(folder, "playlist.md")));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
            foreach (var f in Directory.GetFiles(folder, "*.png").Concat(Directory.GetFiles(folder, "*.mp4"))) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);

        // Rendering again does not replace the videos unless asked.
        await Assert.ThrowsAsync<ExportException>(() => studio.RenderPlaylistAsync(VideoPlaylist.FromJson(PatternsPlaylist), folder, overwrite: false));
    }

    [Fact]
    public async Task Template_designs_draw_as_they_say()
    {
        foreach (var (id, layout) in new[] { ("studio-light", "left"), ("corporate", "split"), ("neon-code", "type") })
        {
            var c = VideoComposition.FromJson($$"""
                { "title": "Observer pattern", "template": "{{id}}", "canvas": { "resolution": "HD", "fps": 15 },
                  "scenes": [ { "kind": "step", "step": 1, "caption": "Click File", "seconds": 2 } ] }
                """, new TemplateContext("Design Patterns", 2, "Factory"));
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, Shots(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
            var intro = await r.RenderAsync((int)(1.4 * 15));
            var step = await r.RenderAsync((int)((t.Starts[1] + 1.2) * 15));
            var wipe = await r.RenderAsync((int)((t.Starts[1] + 0.2) * 15));
            if (id == "studio-light")
            {
                int i = (5 * 1280 + 5) * 4;
                Assert.True(intro[i] > 200 && intro[i + 2] > 200, "light background");
            }
            if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
            {
                void Save(string name, byte[] px)
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
                    using var fs = File.Create(Path.Combine(dir, name));
                    enc.Save(fs);
                }
                Save($"tpl-{id}-intro.png", intro);
                Save($"tpl-{id}-step.png", step);
                Save($"tpl-{id}-transition.png", wipe);
            }
            _ = layout;
        }
    }

    [Fact]
    public async Task The_guide_s_example_is_valid_and_its_diagram_and_code_draw()
    {
        var example = VideoAuthoring.Example();
        Assert.Empty(example.Validate());
        Assert.Equal(example.Scenes.Count, VideoComposition.FromJson(example.ToJson()).Scenes.Count);
        example.Canvas = new CanvasLayer { Resolution = "HD", Fps = 15 };
        var t = new CompositionTimeline(example);
        Assert.True(t.KeyTimes(3).Count > 20);   // the typed-in code has key sounds
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        var diagramEarly = await r.RenderAsync((int)((t.Starts[2] + 1.0) * 15));
        var diagram = await r.RenderAsync((int)((t.Starts[2] + 4.5) * 15));
        var typing = await r.RenderAsync((int)((t.Starts[3] + 2.5) * 15));
        Assert.False(diagramEarly.AsSpan().SequenceEqual(diagram));   // boxes and arrows appear over time
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            void Save(string name, byte[] px)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
                using var fs = File.Create(Path.Combine(dir, name));
                enc.Save(fs);
            }
            Save("example-diagram-early.png", diagramEarly);
            Save("example-diagram.png", diagram);
            Save("example-typing.png", typing);
        }
    }

    [Fact]
    public async Task Assistants_read_the_guide_and_render_videos_through_the_tool_server()
    {
        var project = Path.Combine(_dir.Path, "Guide.ctrail");
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, project, ExportFormat.Project));
        var templates = Path.Combine(_dir.Path, "tpl");
        var server = new McpServer(null, () => new[] { project }, studio: new VideoStudio(new VideoWriter(new ToneNarrator())), templateFolder: templates);

        async Task<JsonObject> Call(string tool, JsonObject args)
        {
            var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args } };
            var response = (await server.HandleLineAsync(request.ToJsonString()))!;
            return (response["result"] ?? response["error"])!.AsObject();   // invalid arguments are protocol errors
        }
        string TextOf(JsonObject result) => result["content"]?[0]?["text"]?.GetValue<string>() ?? result["message"]!.GetValue<string>();

        var tools = (await server.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>()).ToList();
        foreach (var name in new[] { "get_video_guide", "list_personas", "list_templates", "save_template", "draft_video", "render_video", "render_playlist", "read_screen_text" })
            Assert.Contains(name, tools);

        var guide = TextOf(await Call("get_video_guide", new JsonObject { ["persona"] = "friendly-teacher" }));
        Assert.Contains("clicktrail.playlist.v1", guide);
        Assert.Contains("Friendly teacher (Indian English) (\"friendly-teacher\") — chosen", guide);
        Assert.Contains("\"neon-code\"", guide);
        Assert.Contains("\"kind\": \"diagram\"", guide);   // the example

        var draft = TextOf(await Call("draft_video", new JsonObject { ["path"] = project, ["persona"] = "friendly-teacher" }));
        var composition = VideoComposition.FromJson(draft);
        Assert.Equal(Path.GetFullPath(project), composition.Recording);
        Assert.Equal("First of all, click File", composition.Scenes[1].Narration);

        var output = Path.Combine(_dir.Path, "FromAssistant.mp4");
        var rendered = await Call("render_video", new JsonObject { ["composition"] = JsonNode.Parse(draft), ["output"] = output });
        Assert.Null(rendered["isError"]);
        Assert.True(File.Exists(output));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "FromAssistant.srt")));

        var broken = await Call("render_video", new JsonObject { ["composition"] = """{ "scenes": [ { "kind": "code" } ] }""", ["output"] = Path.Combine(_dir.Path, "x.mp4") });
        Assert.True(broken["isError"]!.GetValue<bool>());
        Assert.Contains("needs \"code\"", TextOf(broken));
        var relative = await Call("render_video", new JsonObject { ["composition"] = draft, ["output"] = "x.mp4" });
        Assert.Contains("full path", TextOf(relative));
        var wrongType = await Call("render_video", new JsonObject { ["composition"] = draft, ["output"] = Path.Combine(_dir.Path, "x.exe") });
        Assert.Contains(".mp4, .m4a or .wav", TextOf(wrongType));
        var wrongShape = await Call("render_video", new JsonObject { ["composition"] = draft, ["output"] = Path.Combine(_dir.Path, "x.mp4"), ["shape"] = "round" });
        Assert.Contains("wide, square, portrait or vertical", TextOf(wrongShape));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "x.mp4")));
        var square = Path.Combine(_dir.Path, "Square.mp4");
        var squared = await Call("render_video", new JsonObject { ["composition"] = draft, ["output"] = square, ["shape"] = "square" });
        Assert.Null(squared["isError"]);
        Assert.Contains("Square.publish.txt", TextOf(squared));
        var (squareWidth, squareHeight) = VideoComposition.FromJson(File.ReadAllText(Path.Combine(_dir.Path, "Square.video.json"))).Size;
        Assert.Equal(squareWidth, squareHeight);

        var saved = await Call("save_template", new JsonObject { ["template"] = """{ "id": "ai-made", "canvas": { "background": "#123456" } }""" });
        Assert.Contains("ai-made", TextOf(saved));
        Assert.Contains("ai-made", TextOf(await Call("list_templates", new JsonObject())));
    }
}
