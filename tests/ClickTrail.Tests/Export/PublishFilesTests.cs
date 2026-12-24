using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What a video gives besides itself: sound with chapters, slides, an article, single drawings, the player page, a training package and a course's files.</summary>
[Collection("Kept speech")]   // tests that choose where speech is kept run one after the other
public sealed class PublishFilesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class ToneNarrator : INarrator
    {
        public int Asked;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Asked);
            var samples = new short[22050];
            for (int i = 0; i < samples.Length; i++) samples[i] = (short)(8000 * Math.Sin(i * 0.12));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, samples));
        }
    }

    private const string Lesson = """
        { "schema": "clicktrail.video.v1", "title": "Boxing", "description": "What boxing does.", "canvas": { "resolution": "VGA", "fps": 15 }, "player": true, "scorm": true,
          "tags": ["boxing", "csharp"], "goals": { "items": ["Say what boxing is"] },
          "terms": [ { "term": "Boxing", "meaning": "A value copied into an object." }, { "term": "Heap", "meaning": "Where objects live." } ],
          "scenes": [
            { "kind": "card", "role": "intro", "title": "Boxing", "seconds": 1.2, "narration": "Boxing." },
            { "kind": "code", "chapter": "Copy", "title": "Program.cs", "language": "csharp", "code": "object o = n;", "seconds": 1.5, "narration": "It is copied." },
            { "kind": "diagram", "chapter": "Where", "title": "Two places", "seconds": 1.5, "nodes": [ { "id": "a", "title": "Stack" }, { "id": "b", "title": "Heap" } ], "edges": [ { "from": "a", "to": "b", "label": "link" } ] },
            { "kind": "card", "chapter": "Question", "title": "Where is the box?", "choices": ["Heap", "Stack"], "answer": 1, "answerNote": "It is an object.", "countdown": 1, "seconds": 3 } ] }
        """;

    private string Write(string json, string name = "lesson.json")
    {
        var path = Path.Combine(_dir.Path, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static VideoStudio Studio(INarrator? voice = null) => new(new VideoWriter(voice ?? new ToneNarrator()) { CacheFolder = null }) { Fonts = new SystemPdfFonts() };

    private static (string Text, int Code) Run(string command, params string[] args)
    {
        var o = new VideoTools(() => Studio()).Run(command, args);
        return (o.Text, o.Code);
    }

    // ------------------------------------------------------------------------------------------------ sound for listening

    [Fact]
    public async Task Sound_for_listening_has_its_chapters_title_and_cover()
    {
        var output = Path.Combine(_dir.Path, "talk.m4a");
        await Studio().RenderVideoAsync(VideoComposition.FromJson(Lesson), output, overwrite: false);
        double lasts = (await Studio().TimedAsync(VideoComposition.FromJson(Lesson), new List<string>())).Duration;
        var details = Mp4Details.Read(output);
        Assert.Equal("Boxing", details.Title);
        Assert.Equal(new[] { "Copy", "Where", "Question" }, details.Chapters!.Select(c => c.Title));
        Assert.NotNull(details.Cover);
        // The players that want a chapter track find it: the sound track points to a track of the chapters' names.
        var bytes = File.ReadAllBytes(output);
        Assert.Single(Places(bytes, "chap"));
        Assert.Contains(Places(bytes, "Where"), at => bytes[at - 2] == 0 && bytes[at - 1] == 5);
        // It opens, and lasts as long as the video would.
        var sound = await AudioFiles.ReadAsync(output, default);
        // (A file for listening ends when its last sound has died away.)
        Assert.InRange(sound.Seconds, 7, lasts + 0.3);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "talk.srt")));
    }

    [Fact]
    public async Task A_wav_file_has_a_mark_where_each_chapter_starts()
    {
        var output = Path.Combine(_dir.Path, "talk.wav");
        await Studio().RenderVideoAsync(VideoComposition.FromJson(Lesson), output, overwrite: false);
        var bytes = File.ReadAllBytes(output);
        int cue = Assert.Single(Places(bytes, "cue "));
        Assert.Equal(3, BitConverter.ToInt32(bytes, cue + 8));
        int rate = BitConverter.ToInt32(bytes, 24);
        var starts = Enumerable.Range(0, 3).Select(i => BitConverter.ToInt32(bytes, cue + 12 + i * 24 + 4) / (double)rate).ToList();
        Assert.Equal(0, starts[0]);
        Assert.True(starts[2] > starts[1] && starts[1] > 1);
        Assert.Contains("Question\0", Encoding.UTF8.GetString(bytes[cue..]), StringComparison.Ordinal);
        Assert.Equal(bytes.Length, BitConverter.ToInt32(bytes, 4) + 8);
        Assert.InRange(PcmAudio.FromWav(bytes).Seconds, starts[2] + 2, 20);
    }

    private static List<int> Places(byte[] bytes, string text)
    {
        var find = Encoding.ASCII.GetBytes(text);
        var made = new List<int>();
        for (int at = 0; (at = bytes.AsSpan(at).IndexOf(find) is var k && k < 0 ? -1 : at + k) >= 0; at++) made.Add(at);
        return made;
    }

    // ------------------------------------------------------------------------------------------------ beside the video

    [Fact]
    public async Task A_render_writes_the_player_page_the_package_and_what_to_upload()
    {
        var output = Path.Combine(_dir.Path, "Boxing.mp4");
        await Studio().RenderVideoAsync(VideoComposition.FromJson(Lesson), output, overwrite: false);
        // The page shows the video's thumbnail until it is started; the package brings its own copy.
        Assert.Contains("src=\"Boxing.mp4\" poster=\"Boxing.thumbnail.png\"", File.ReadAllText(Path.Combine(_dir.Path, "Boxing.player.html")), StringComparison.Ordinal);
        using (var zip = ZipFile.OpenRead(Path.Combine(_dir.Path, "Boxing.scorm.zip")))
        {
            Assert.Equal(new[] { "imsmanifest.xml", "index.html", "cover.png", "video.mp4" }, zip.Entries.Select(e => e.FullName));
            Assert.Equal(new FileInfo(Path.Combine(_dir.Path, "Boxing.thumbnail.png")).Length, zip.GetEntry("cover.png")!.Length);
            using (var list = new StreamReader(zip.GetEntry("imsmanifest.xml")!.Open())) Assert.Contains("cover.png", list.ReadToEnd(), StringComparison.Ordinal);
            Assert.Equal(new FileInfo(output).Length, zip.GetEntry("video.mp4")!.Length);
            using var page = new StreamReader(zip.GetEntry("index.html")!.Open());
            string html = page.ReadToEnd();
            Assert.Contains("src=\"video.mp4\" poster=\"cover.png\"", html, StringComparison.Ordinal);
            Assert.Contains("\"scorm\":true", html, StringComparison.Ordinal);
        }
        string sheet = File.ReadAllText(Path.Combine(_dir.Path, "Boxing.publish.txt"));
        Assert.Contains("- [ ] The video: Boxing.mp4 (640 × 480", sheet, StringComparison.Ordinal);
        Assert.Contains("Thumbnail: Boxing.thumbnail.png", sheet, StringComparison.Ordinal);
        Assert.Contains("Captions: Boxing.srt", sheet, StringComparison.Ordinal);
        Assert.Contains("Boxing.comment.txt", sheet, StringComparison.Ordinal);
        Assert.Contains("A) Heap", File.ReadAllText(Path.Combine(_dir.Path, "Boxing.comment.txt")), StringComparison.Ordinal);
        // The video still opens with its chapter track in it, and its chapters are named in both places: the picture and
        // the sound each point to the names.
        Assert.Equal(3, Mp4Details.Read(output).Chapters!.Count);
        Assert.Equal(2, Places(File.ReadAllBytes(output), "chap").Count);
        Assert.Equal(1, (await global::Windows.Storage.StorageFile.GetFileFromPathAsync(output)).Properties is { } p && (await p.GetVideoPropertiesAsync()).Duration.TotalSeconds > 5 ? 1 : 0);
        // Rendered again without them, the page and the package an earlier render left are gone.
        var plain = VideoComposition.FromJson(Lesson);
        plain.Player = plain.Scorm = false;
        await Studio().RenderVideoAsync(plain, output, overwrite: true);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Boxing.player.html")));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Boxing.scorm.zip")));
    }

    // ------------------------------------------------------------------------------------------------ pictures, without speaking

    [Fact]
    public void An_article_is_written_with_its_pictures_and_nothing_is_read_aloud()
    {
        var voice = new ToneNarrator();
        var folder = Path.Combine(_dir.Path, "article");
        var made = new VideoTools(() => Studio(voice)).Run("article", new[] { Write(Lesson), "--out", folder });
        Assert.True(made.Code == 0, made.Text);
        Assert.Equal(0, voice.Asked);
        string md = File.ReadAllText(Path.Combine(folder, "article.md"));
        Assert.Contains("```csharp\nobject o = n;\n```", md, StringComparison.Ordinal);
        var picture = Regex.Match(md, @"\]\((pictures/[^)]+)\)").Groups[1].Value;
        var size = ExportImages.Size(File.ReadAllBytes(Path.Combine(folder, picture)));
        Assert.Equal((640, 480), size);
        Assert.Contains(picture, File.ReadAllText(Path.Combine(folder, "article.html")), StringComparison.Ordinal);
        // It does not write over what is there without being told to.
        Assert.Contains("already exists", new VideoTools(() => Studio(voice)).Run("article", new[] { Write(Lesson), "--out", folder }).Text, StringComparison.Ordinal);
        // With the video's address its headings link to moments, which must be exact: then the words are read.
        Assert.Equal(0, new VideoTools(() => Studio(voice)).Run("article", new[] { Write(Lesson.Replace("\"title\": \"Boxing\", \"desc", "\"title\": \"Boxing\", \"url\": \"https://videos.example/w\", \"desc", StringComparison.Ordinal)), "--out", folder, "--overwrite" }).Code);
        Assert.True(voice.Asked > 0);
        Assert.Contains("https://videos.example/w?t=", File.ReadAllText(Path.Combine(folder, "article.md")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Slides_are_pages_of_the_videos_shape_and_notes_are_upright_pages_with_the_words()
    {
        var input = Write(Lesson);
        var plain = Path.Combine(_dir.Path, "slides.pdf");
        var notes = Path.Combine(_dir.Path, "notes.pdf");
        Assert.Equal(0, Run("slides", input, "--out", plain).Code);
        Assert.Equal(0, Run("slides", input, "--out", notes, "--notes").Code);
        var pdf = await PdfPages.OpenAsync(plain);
        Assert.True(pdf.PageCount >= 4);
        using (var page = pdf.GetPage(1)) Assert.Equal(640 / 480.0, page.Size.Width / page.Size.Height, 2);
        var written = await PdfPages.OpenAsync(notes);
        Assert.Equal(pdf.PageCount, written.PageCount);
        using (var page = written.GetPage(1)) Assert.True(page.Size.Height > page.Size.Width);
        Assert.Equal(1, Run("slides", input, "--out", Path.Combine(_dir.Path, "slides.txt")).Code);
    }

    [Fact]
    public void One_scenes_drawing_is_saved_alone_as_shapes_or_as_a_picture()
    {
        var input = Write(Lesson);
        var svg = Path.Combine(_dir.Path, "drawing.svg");
        var made = Run("picture", input, "--scene", "3", "--out", svg);
        Assert.True(made.Code == 0, made.Text);
        var drawn = System.Xml.Linq.XDocument.Parse(File.ReadAllText(svg));
        Assert.Equal("svg", drawn.Root!.Name.LocalName);
        Assert.Contains("Stack", drawn.Descendants().First(e => e.Name.LocalName == "title").Value, StringComparison.Ordinal);
        Assert.True(drawn.Descendants().Count(e => e.Name.LocalName == "path") > 5);
        // Made of shapes, not of a picture of them.
        Assert.DoesNotContain(drawn.Descendants(), e => e.Name.LocalName == "image");
        var png = Path.Combine(_dir.Path, "drawing.png");
        Assert.Equal(0, Run("picture", input, "--scene", "3", "--out", png, "--background", "#FFFFFF").Code);
        var (width, height) = ExportImages.Size(File.ReadAllBytes(png));
        Assert.InRange(width, 200, 1280);
        Assert.InRange(height, 60, 960);
        Assert.Contains("1 to 4", Run("picture", input, "--scene", "9", "--out", svg, "--overwrite").Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Words_kept_from_a_render_time_the_pictures_exactly()
    {
        SpeechCache.AnyNarrator = true;
        var folder = SpeechCache.Folder;
        SpeechCache.Folder = Path.Combine(_dir.Path, "speech");
        try
        {
            var voice = new ToneNarrator();
            var studio = Studio(voice);
            var c = VideoComposition.FromJson(Lesson);
            Task<StillSet> Drawn() => studio.PicturesAsync(c, t => new[] { 0.1 }, 320, png: true, exact: false, new List<string>());
            Assert.False((await Drawn()).Exact);
            Assert.Equal(0, voice.Asked);
            var exact = await studio.TimedAsync(c, new List<string>());
            int asked = voice.Asked;
            Assert.True(asked > 0);
            var again = await Drawn();
            Assert.True(again.Exact);
            Assert.Equal(asked, voice.Asked);
            Assert.Equal(exact.Duration, again.Timeline.Duration, 3);
            Assert.Equal(320, ExportImages.Size(again.Pictures[0]).Width);
        }
        finally { SpeechCache.AnyNarrator = false; SpeechCache.Folder = folder; }
    }

    // ------------------------------------------------------------------------------------------------ the other commands

    [Fact]
    public void Titles_shorts_and_a_revision_copy_come_from_the_composition()
    {
        var input = Write(Lesson);
        string titles = Run("titles", input).Text;
        Assert.StartsWith("Titles (at most", titles, StringComparison.Ordinal);
        Assert.Contains("First lines for the description", titles, StringComparison.Ordinal);
        var longer = Write("""
            { "title": "Loops", "canvas": { "resolution": "VGA", "fps": 15 }, "scenes": [
              { "kind": "card", "role": "intro", "title": "Loops", "seconds": 3 },
              { "kind": "code", "chapter": "A mistake", "title": "Program.cs", "language": "csharp", "code": "i <= 9", "wrong": "i <= 10", "mistake": "One time too many", "seconds": 20 },
              { "kind": "card", "chapter": "Ask", "title": "How often does it run?", "choices": ["9", "10"], "answer": 2, "seconds": 14, "countdown": 4 },
              { "kind": "card", "role": "outro", "title": "Thanks", "seconds": 3 } ] }
            """, "loops.json");
        var folder = Path.Combine(_dir.Path, "shorts");
        var shorts = Run("shorts", longer, "--out", folder);
        Assert.True(shorts.Code == 0, shorts.Text);
        var files = Directory.GetFiles(folder);
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.Empty(VideoComposition.FromFile(f).Validate()));
        Assert.Contains("0:03", shorts.Text, StringComparison.Ordinal);
        var revision = Path.Combine(_dir.Path, "revision.json");
        var made = Run("revise", longer, "--out", revision);
        Assert.True(made.Code == 0, made.Text);
        Assert.Contains("(revision)", VideoComposition.FromFile(revision).Title, StringComparison.Ordinal);
    }

    [Fact]
    public void The_player_page_of_a_video_names_the_file_beside_it()
    {
        var page = Path.Combine(_dir.Path, "Boxing.player.html");
        var made = Run("player", Write(Lesson), "--out", page);
        Assert.True(made.Code == 0, made.Text);
        Assert.Contains("Boxing.mp4, which is not there yet", made.Text, StringComparison.Ordinal);
        Assert.Contains("src=\"Boxing.mp4\"", File.ReadAllText(page), StringComparison.Ordinal);
        Assert.DoesNotContain("poster=", File.ReadAllText(page), StringComparison.Ordinal);
        // With a thumbnail beside the video, that is shown until the video is started.
        File.WriteAllBytes(Path.Combine(_dir.Path, "Boxing.thumbnail.png"), new byte[] { 1 });
        Assert.Equal(0, Run("player", Write(Lesson), "--out", page, "--overwrite").Code);
        Assert.Contains("poster=\"Boxing.thumbnail.png\"", File.ReadAllText(page), StringComparison.Ordinal);
        Assert.Equal(0, Run("player", Write(Lesson), "--out", page, "--overwrite", "--video", "https://videos.example/boxing.mp4").Code);
        Assert.Contains("src=\"https://videos.example/boxing.mp4\"", File.ReadAllText(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_course_gets_its_page_map_cards_test_and_lists()
    {
        var playlist = Write("""
            { "schema": "clicktrail.playlist.v1", "title": "Money: values & types", "course": {}, "canvas": { "resolution": "VGA", "fps": 15 }, "videos": [
              { "title": "Money", "terms": [ { "term": "decimal", "meaning": "Keeps every paisa." }, { "term": "Größe", "meaning": "Bir ölçü, ğüşı – ₹5 ≤ x." } ], "scenes": [ { "kind": "code", "title": "One", "language": "csharp", "code": "decimal a = 1;", "wrong": "double a = 1;", "mistake": "Money in a double", "seconds": 2 } ] },
              { "title": "Tips", "needs": ["Money"], "scenes": [ { "kind": "card", "title": "Tips", "seconds": 2 } ] } ] }
            """, "course.json");
        var folder = Path.Combine(_dir.Path, "course");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "01 - Money.mp4"), "a video that was rendered before");
        var made = Run("course", playlist, "--out", folder);
        Assert.True(made.Code == 0, made.Text);
        foreach (var name in CourseFiles.Names.Append(CourseFiles.Glossary)) Assert.True(File.Exists(Path.Combine(folder, name)), name);
        Assert.Contains("href=\"01%20-%20Money.mp4\"", File.ReadAllText(Path.Combine(folder, CourseFiles.Page)), StringComparison.Ordinal);
        // Two pages for each eight cards: the terms, and what they mean.
        var cards = await PdfPages.OpenAsync(Path.Combine(folder, CourseFiles.Cards));
        Assert.Equal(2u, cards.PageCount);
        Assert.True(Ink(await PdfPages.PixelsAsync(cards)) > 500 && Ink(await PdfPages.PixelsAsync(cards, 1)) > 500);
        var finish = await PdfPages.OpenAsync(Path.Combine(folder, CourseFiles.Finish));
        Assert.Equal(1u, finish.PageCount);
        using (var page = finish.GetPage(0)) Assert.True(page.Size.Width > page.Size.Height);
        Assert.Contains("already exists", Run("course", playlist, "--out", folder).Text, StringComparison.Ordinal);
        Assert.Equal(0, Run("course", playlist, "--out", folder, "--overwrite").Code);
    }

    private static int Ink(byte[] pixels)
    {
        int dark = 0;
        for (int i = 0; i < pixels.Length; i += 4) if (pixels[i] + pixels[i + 1] + pixels[i + 2] < 380) dark++;
        return dark;
    }

    [Fact]
    public void Links_are_opened_and_those_that_fail_are_named_with_their_place()
    {
        var input = Write("""
            { "title": "Links", "url": "https://good.example/video", "description": "See https words.", "links": [ { "text": "Docs", "url": "https://gone.example/page" }, { "text": "Same", "url": "https://good.example/video" } ],
              "scenes": [ { "kind": "card", "title": "A", "seconds": 2, "links": [ { "text": "Busy", "url": "https://shy.example/" }, { "text": "Head", "url": "https://nohead.example/a" } ] } ] }
            """);
        var site = new Site();
        var said = new VideoTools(() => Studio()) { Http = site }.Run("links", new[] { input });
        Assert.Contains("✓ https://good.example/video", said.Text, StringComparison.Ordinal);
        Assert.Contains("✓ https://nohead.example/a", said.Text, StringComparison.Ordinal);
        Assert.Contains("✗ https://gone.example/page\n    The site answered 404", said.Text, StringComparison.Ordinal);
        Assert.Contains("would not answer a program (403)", said.Text, StringComparison.Ordinal);
        Assert.Contains("2 of 4 links did not open.", said.Text, StringComparison.Ordinal);
        Assert.Equal(2, said.Code);
        // Nothing about who asks or which video is sent along.
        Assert.All(site.Agents, a => Assert.Equal("LinkCheck/1.0", a));
        Assert.Equal("No web links are named in it.", Run("links", Write(Lesson, "none.json")).Text);
    }

    private sealed class Site : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentBag<string> Agents { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(Send(request, ct));
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
        {
            Agents.Add(request.Headers.UserAgent.ToString());
            return new HttpResponseMessage(request.RequestUri!.Host switch
            {
                "gone.example" => HttpStatusCode.NotFound,
                "shy.example" => HttpStatusCode.Forbidden,
                "nohead.example" when request.Method == HttpMethod.Head => HttpStatusCode.MethodNotAllowed,
                _ => HttpStatusCode.OK,
            });
        }
    }
}
