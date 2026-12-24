using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>A video's file for a problem report: it works like the real one, and says nothing.</summary>
public sealed partial class VideoMaskTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    public VideoMaskTests(ITestOutputHelper output) => _output = output;

    public static TheoryData<string> Pages() => new(GuideTopics.All.Select(t => t.Id));

    [GeneratedRegex(@"```json\s*(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Example();

    /// <summary>The examples of a page of the guide, and of a kind of scene the example its family gives.</summary>
    private static IEnumerable<string> Examples(string page)
    {
        foreach (Match m in Example().Matches(GuideTopics.Read(page)))
            yield return JsonNode.Parse(m.Groups[1].Value)!["schema"] is not null || JsonNode.Parse(m.Groups[1].Value)!["scenes"] is not null ? m.Groups[1].Value
                : $$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{m.Groups[1].Value}} ] }""";
    }

    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private const string Private = """
        {
          "schema": "clicktrail.video.v1",
          "title": "Payroll for Fabrikam", "description": "Ask Priya at priya.nair@fabrikam.example or call +91 98450 11223.",
          "remark": "never show this to Oskar",
          "canvas": { "resolution": "hd", "fps": 30, "background": "#101828" },
          "voice": { "name": "Priya's voice", "pronounce": { "Fabrikam": "fab ri kam" } },
          "scenes": [
            { "kind": "card", "title": "Payroll *step 1*", "narration": "Open the payroll. [pause] Then copy the salary of Priya.", "chapter": "Salaries",
              "overlays": [ { "type": "text", "text": "Salary of Priya", "at": "salary" }, { "type": "keys", "text": "Ctrl+Shift+P", "start": 1 } ] },
            { "kind": "code", "title": "Payroll.cs", "language": "csharp", "code": "// Priya's salary\nreturn salary * 1.05m + 4500123;", "highlightLines": [ 2 ] },
            { "kind": "image", "image": "Salaries/Priya.png", "alt": "x", "seconds": 3, "sounds": [ { "file": "Oskar says hi.wav", "at": 0.5 } ] },
            { "kind": "diagram", "nodes": [ { "id": "payroll", "title": "Payroll" }, { "id": "ledger", "title": "Ledger of Priya" } ], "edges": [ { "from": "payroll", "to": "ledger", "label": "salary" } ] },
            { "kind": "terminal", "steps": [ { "command": "git commit -am \"Raise the salary\"", "output": "[main 4f2a9c1] Raise the salary" }, { "command": "ping 93.184.216.34", "output": "on 2026-12-23 from 192.168.0.12" } ] }
          ]
        }
        """;

    private static readonly string[] Secrets = { "payroll", "fabrikam", "priya", "nair", "98450", "11223", "salar", "oskar", "ledger", "4500123", "4f2a9c1", "93.184", "2026-12-23", "remark", "copy the", "says hi" };

    [Fact]
    public void Nothing_private_stays_but_what_the_video_does_does()
    {
        var masked = VideoMask.Of(Private);
        foreach (var secret in Secrets) Assert.DoesNotContain(secret, masked.Json, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(masked.Broken);
        Assert.Equal(2, masked.LeftOut);                                             // "remark" and "alt" are no settings
        var (was, now) = (VideoComposition.FromText(Private), VideoComposition.FromText(masked.Json));
        Assert.Equal(("hd", 30, "#101828"), (now.Canvas.Resolution, now.Canvas.Fps, now.Canvas.Background));
        Assert.Equal("Ctrl+Shift+P", now.Scenes[0].Overlays[1].Text);
        Assert.Contains(" [pause] ", now.Scenes[0].Narration);
        Assert.Equal(was.Scenes[0].Narration!.Length, now.Scenes[0].Narration!.Length);
        // What waits for a word still waits for it, at the same moment.
        Assert.Contains(now.Scenes[0].Overlays[0].At!.Word!, now.Scenes[0].Narration!);
        double At(VideoComposition c) => new CompositionTimeline(c, Pacing.EstimatedNarration(c)).When(0, c.Scenes[0].Overlays[0].At) ?? -1;
        Assert.InRange(Math.Abs(At(was) - At(now)), 0, 0.4);
        Assert.StartsWith("// ", now.Scenes[1].Code);
        Assert.Contains("\nreturn ", now.Scenes[1].Code);
        Assert.Contains(" * 1.05m + ", now.Scenes[1].Code!);
        Assert.Equal((now.Scenes[3].Nodes[0].Id, now.Scenes[3].Nodes[1].Id), (now.Scenes[3].Edges[0].From, now.Scenes[3].Edges[0].To));
        Assert.StartsWith("git commit -am \"", now.Scenes[4].Steps[0].Command!);
        Assert.Contains("192.168.0.12", now.Scenes[4].Steps[1].Output![0]);
        Assert.Contains("203.0.113.", now.Scenes[4].Steps[1].Command!);
        Assert.Equal(new[] { "file-01.png", "file-02.wav" }, masked.Files.Select(f => f.Name));
        Assert.Equal("file-01.png", now.Scenes[2].Image);
        // The made-up words are drawn by chance: a second copy has others.
        Assert.NotEqual(masked.Json, VideoMask.Of(Private).Json);
    }

    [Fact]
    public void Other_scripts_stay_in_their_script_and_a_playlist_works_too()
    {
        var masked = VideoMask.Of("""
            { "schema": "clicktrail.playlist.v1", "title": "वेतन की कक्षा", "defaults": { "canvas": { "fps": 30 } }, "videos": [
              { "title": "Зарплата сотрудников", "scenes": [ { "kind": "card", "title": "工资表单", "narration": "給料の計算" } ] },
              { "title": "Μισθός", "scenes": [ { "kind": "card", "title": "Café après midi", "narration": "Café." } ] } ] }
            """);
        Assert.Empty(masked.Broken);
        var p = VideoPlaylist.FromJson(masked.Json);
        Assert.Equal(2, p.Videos.Count);
        foreach (var secret in new[] { "वेतन", "Зарплата", "工资", "給料", "Μισθός", "Café" }) Assert.DoesNotContain(secret, masked.Json);
        Assert.All(p.Videos[0].Title!.Where(char.IsLetter), c => Assert.InRange(c, 'А', 'я'));
        Assert.All(p.Videos[0].Scenes[0].Title!, c => Assert.InRange(c, '\u4E00', '\u9FFF'));
        Assert.All(p.Title!.Where(char.IsLetter), c => Assert.InRange(c, '\u0900', '\u097F'));
        Assert.Equal(p.Videos[1].Scenes[0].Title!.Split(' ')[0] + ".", p.Videos[1].Scenes[0].Narration);
    }

    private string Folder()
    {
        Directory.CreateDirectory(Path.Combine(_dir.Path, "Salaries"));
        File.WriteAllBytes(Path.Combine(_dir.Path, "Salaries", "Priya.png"), ProblemReport.BlankPicture(1280, 720));
        File.WriteAllBytes(Path.Combine(_dir.Path, "Oskar says hi.wav"), new PcmAudio(16000, Enumerable.Range(0, 16000).Select(i => (short)(9000 * Math.Sin(i / 7.0))).ToArray()).ToWav());
        return _dir.Path;
    }

    [Fact]
    public void The_report_holds_a_copy_that_opens_and_nothing_private()
    {
        string file = Path.Combine(Folder(), "lesson.json"), zip = Path.Combine(_dir.Path, "report.zip");
        File.WriteAllText(file, Private);
        var tools = new VideoTools(() => new VideoStudio(new VideoWriter())) { Facts = () => SupportFacts.Basic(new RecorderSettings { OutputLocation = @"C:\Users\Priya\Payroll.pdf" }) };
        Assert.Equal(1, tools.Run("report", new[] { file }).Code);
        var (text, code) = tools.Run("report", new[] { file, "--out", zip });
        Assert.True(code == 0, text);
        Assert.Contains("made-up words", text);
        Assert.Contains("2 blank files", text);
        Assert.Equal(2, tools.Run("report", new[] { file, "--out", zip }).Code);

        string opened = Path.Combine(_dir.Path, "opened");
        ZipFile.ExtractToDirectory(zip, opened);
        Assert.Equal(new[] { "README.txt", "about.txt", "settings.json", "video/check.txt", "video/file-01.png", "video/file-02.wav", "video/files.txt", "video/video.json" },
            Directory.EnumerateFiles(opened, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(opened, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal));
        foreach (var part in Directory.EnumerateFiles(opened, "*", SearchOption.AllDirectories))
            foreach (var secret in Secrets) Assert.DoesNotContain(secret, System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(part)), StringComparison.OrdinalIgnoreCase);
        string files = File.ReadAllText(Path.Combine(opened, "video", "files.txt"));
        Assert.Contains("file-01.png: a picture of scene 3", files);
        Assert.Contains("1280 x 720 pixels", files);
        Assert.Contains("1.00 s", files);
        var copy = VideoComposition.FromFile(Path.Combine(opened, "video", "video.json"));
        Assert.Empty(copy.Validate());
        Assert.Empty(CompositionFiles.Missing(copy));
        var picture = ClickTrail.Export.ExportImages.Size(File.ReadAllBytes(Path.Combine(opened, "video", "file-01.png")));
        Assert.Equal((1280, 720), picture);
        string check = File.ReadAllText(Path.Combine(opened, "video", "check.txt"));
        Assert.Contains("5 scenes", check);
        Assert.Contains("2 settings with a name ClickTrail does not know left out", check);
        Assert.Contains("Pace:", check);
        Assert.DoesNotContain("Spelling", check);
    }

    [Fact]
    public void A_file_that_cannot_be_read_still_gives_a_report()
    {
        string zip = Path.Combine(_dir.Path, "report.zip");
        var studio = new VideoStudio(new VideoWriter());
        Assert.Contains("could not be read", ProblemReport.Write(zip, "{ \"title\": \"Payroll\", ", _dir.Path, studio, SupportFacts.Basic()));
        using (var z = ZipFile.OpenRead(zip))
        using (var r = new StreamReader(z.GetEntry("video/check.txt")!.Open()))
        {
            string said = r.ReadToEnd();
            Assert.Contains("not valid JSON", said);
            Assert.DoesNotContain("Payroll", said);
        }
        // JSON, but not a video that can be read: the copy is there, with the reason.
        ProblemReport.Write(zip, """{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "payroll", "title": "Payroll" } ] }""", _dir.Path, studio, SupportFacts.Basic());
        using var again = ZipFile.OpenRead(zip);
        using var check = new StreamReader(again.GetEntry("video/check.txt")!.Open());
        Assert.Contains("It cannot be laid out", check.ReadToEnd());
        Assert.NotNull(again.GetEntry("video/video.json"));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Every_example_still_works_with_made_up_words(string page)
    {
        foreach (var json in Examples(page))
        {
            var masked = VideoMask.Of(json);
            if (masked.Broken.Count > 0) _output.WriteLine(masked.Json);
            Assert.True(masked.Broken.Count == 0, string.Join("\n", masked.Broken));
            Assert.Equal(0, masked.LeftOut);
        }
    }
}
