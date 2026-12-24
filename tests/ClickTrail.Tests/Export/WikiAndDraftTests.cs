using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Guides saved as wiki text, and as drafts of scripts that do the steps.</summary>
public sealed class WikiAndDraftTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>Names a window or a button could have, each of which means something to a wiki or a shell.</summary>
    private static readonly string[] Hostile =
    {
        "[[File:x.png]] {{template}}", "|| a | b ||", "''slanted'' <b>x</b> & </nowiki>", "== Not a heading ==", "* item", "# item", "h2. heading", "https://example.com/a?b=1", "~~~~",
        "{panel}x{panel}", "!picture.png!", "*bold* _low_ -gone- +in+", @"C:\new\{x}", "(i) :) ;)", "it's; Remove-Item x", "it’s; ‘x’ ‚y‛", "$(calc) `n $env:PATH", "#> calc <#", "\"q\" 'q'", "a\r\nb; calc", "—", "",
    };

    private static RecordingSession Session(Func<int, string, RecordedStep> step)
    {
        var s = new RecordingSession { Id = Guid.NewGuid(), Title = "Names that mean something [[x]] #> '’", StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddMinutes(1), OperatingSystem = "Windows" };
        for (int i = 0; i < Hostile.Length; i++) s.Steps.Add(step(i + 1, Hostile[i]));
        return s;
    }

    private static RecordedStep Click(int n, string name, string kind = "button") => new()
    {
        Number = n, Action = ActionKind.LeftClick, TargetName = name.Length == 0 ? null : name, TargetControlType = kind, WindowTitle = name, ProcessName = "program", ApplicationName = name,
        Description = "User left-clicked “" + name + "”", Comment = n % 3 == 0 ? name : null, ScreenshotStatus = ScreenshotStatus.NotApplicable, Timestamp = SampleSessions.Start.AddSeconds(n), Pointer = new PixelPoint(n, 2 * n),
    };

    // ------------------------------------------------------------------ wiki text

    [Fact]
    public void Wiki_text_shows_the_guide()
    {
        var session = SampleSessions.ThreeSteps();
        session.Title = "Save a file";
        session.Author = "Docs team";
        session.Summary = "Two lines.\nOf introduction.";
        var pictures = new Dictionary<int, string> { [1] = WikiDocumentWriter.PictureName("Save a file", 1, ".png") };
        var signs = WikiDocumentWriter.Write(session, pictures);
        Assert.StartsWith("Two lines.<br>\nOf introduction.\n\n* '''Author:''' Docs team\n* '''Started:''' 2026-01-15", signs);
        Assert.Contains("\n== Step 1 — Click “File” ==\n\nUser left-clicked “File” in Example Editor.\n\n[[File:Save-a-file-step-0001.png|border|frameless|none|800px|alt=Screenshot for step 1]]\n", signs);
        Assert.Contains("<blockquote>'''Comment:''' The expected option is missing.</blockquote>", signs);
        Assert.Contains("{| class=\"wikitable mw-collapsible mw-collapsed\"\n! colspan=\"2\" | Additional details\n|-\n! scope=\"row\" | Time\n| 10:30:04\n", signs);
        Assert.Equal(Regex.Matches(signs, @"^\{\|", RegexOptions.Multiline).Count, Regex.Matches(signs, @"^\|\}$", RegexOptions.Multiline).Count);
        Assert.DoesNotContain("Save a file\n", signs);   // the page's own name is its title

        var numbered = WikiDocumentWriter.Write(session, pictures, null, WikiMarkup.Numbered);
        Assert.Contains("\nh2. Step 1 — Click “File”\n\nUser left-clicked “File” in Example Editor.\n\n!Save-a-file-step-0001.png|width=800!\n", numbered);
        Assert.Contains("{panel:title=Comment}\nThe expected option is missing.\n{panel}", numbered);
        Assert.Contains("*Additional details*\n||Time|10:30:04|\n", numbered);
        Assert.Contains("_No screenshot is available for this step._ ", numbered);
        Assert.DoesNotContain("Additional details", WikiDocumentWriter.Write(session, pictures, details: false));
    }

    [Fact]
    public void Nothing_in_a_name_becomes_a_link_a_template_or_a_table()
    {
        var session = Session((n, name) => Click(n, name));
        var signs = WikiDocumentWriter.Write(session, new Dictionary<int, string>());
        // Outside nowiki only the writer's own signs are left.
        var own = Regex.Replace(signs, "<nowiki>[^<>]*</nowiki>", "");
        Assert.DoesNotMatch(@"\[\[|\{\{|https?:|~~|=== |<b>|</nowiki>", own);
        Assert.All(own.Split('\n').Where(l => l.StartsWith('=')), l => Assert.Matches("^== .* ==$", l));
        Assert.Equal(Regex.Matches(own, @"^\{\|", RegexOptions.Multiline).Count, Regex.Matches(own, @"^\|\}$", RegexOptions.Multiline).Count);
        // Read the way the wiki reads it, every name is there as it was.
        var read = WebUtility.HtmlDecode(Regex.Replace(signs, "</?nowiki>|<br>\n?", ""));
        foreach (var name in Hostile.Where(n => n.Length > 0 && !n.Contains('\r'))) Assert.Contains("“" + name.Replace("</nowiki>", "", StringComparison.Ordinal), read.Replace("</nowiki>", "", StringComparison.Ordinal));

        var numbered = WikiDocumentWriter.Write(session, new Dictionary<int, string>(), null, WikiMarkup.Numbered);
        foreach (var line in numbered.Split('\n'))
        {
            // Every sign is either the writer's own or has a backslash before it.
            var rest = Regex.Replace(line, @"\\.", "");
            rest = Regex.Replace(rest, @"^\{panel(:title=\w+)?\}$|^h2\. |^\* \*[^*]*:\*|^\*[^*]*\*$|^_[^_]*_|^\|\||\|", "");
            Assert.DoesNotMatch(@"[{}\[\]!*_^~]|\?\?|^h\d\.|^#", rest);
        }
    }

    [Theory]
    [InlineData("Save a file", 3, ".png", "Save-a-file-step-0003.png")]
    [InlineData("  über: Größe / Maß?  ", 12, ".jpg", "Über-Größe-Maß-step-0012.jpg")]
    [InlineData("???", 0, ".png", "Guide-logo.png")]
    public void A_picture_has_a_name_of_its_own_in_the_whole_wiki(string guide, int step, string extension, string expected) => Assert.Equal(expected, WikiDocumentWriter.PictureName(guide, step, extension));

    [Fact]
    public async Task A_wiki_folder_holds_the_text_and_its_pictures()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        session.Title = "Save a file";
        store.Create(session);
        using (var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 60, 40)))
        {
            Array.Fill(frame.Pixels, (byte)255);
            using var s = store.CreateScreenshot(session.Id, 1, out var rel);
            new WicPngEncoder().EncodePng(frame, s);
            session.Steps[0].ScreenshotFile = rel;
        }
        session.Steps[1].ScreenshotFile = null;
        store.Save(session);
        var exporter = new RecordingExporter(store);
        var result = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Guide.wiki"), ExportFormat.Wiki, Markdown: new MarkdownOptions { Wiki = WikiMarkup.Numbered }));
        Assert.Equal(Path.Combine(_dir.Path, "Guide", "Guide.wiki"), result.OutputPath);
        var text = await File.ReadAllTextAsync(result.OutputPath);
        Assert.Contains("h2. Step 1", text);
        var picture = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(result.OutputPath)!, "*.png", SearchOption.AllDirectories));
        Assert.Contains("!" + Path.GetFileName(picture), text);
        Assert.Equal(1, result.ScreenshotsWritten);
    }

    // ------------------------------------------------------------------ drafts

    private string Draft(RecordingSession session)
    {
        var path = Path.Combine(_dir.Path, "Draft.ps1");
        File.WriteAllText(path, AutomationDraftWriter.Write(session, "Draft.ps1"), new UTF8Encoding(true));
        return path;
    }

    private static async Task<(int Code, string Out, string Error)> RunAsync(string file, params string[] args)
    {
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file }.Concat(args)) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var (o, e) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await p.WaitForExitAsync(stop.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new TimeoutException(await e); }
        return (p.ExitCode, await o, await e);
    }

    [Fact]
    public async Task A_name_stays_a_text_in_the_script()
    {
        var session = Session((n, name) =>
        {
            var s = Click(n, name, n % 2 == 0 ? name : "button");
            if (n % 4 == 0) s.PageAddress = "example.com/" + name.Replace("\r\n", "", StringComparison.Ordinal);
            if (n % 5 == 0) { s.Action = ActionKind.Drag; s.DropTargetName = name; }
            return s;
        });
        var draft = Draft(session);
        // The shell's own reader says what each text is, without running anything.
        var check = Path.Combine(_dir.Path, "check.ps1");
        File.WriteAllText(check, """
            param($file, $out)
            $errors = $null; $tokens = $null
            $tree = [Management.Automation.Language.Parser]::ParseFile($file, [ref] $tokens, [ref] $errors)
            $texts = @($tree.FindAll({ $args[0] -is [Management.Automation.Language.StringConstantExpressionAst] -and $args[0].StringConstantType -eq 'SingleQuoted' }, $true) | ForEach-Object { $_.Value })
            $calls = @($tree.FindAll({ $args[0] -is [Management.Automation.Language.CommandAst] }, $true) | ForEach-Object { $_.GetCommandName() } | Sort-Object -Unique)
            [IO.File]::WriteAllText($out, (ConvertTo-Json @{ errors = @($errors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" }); texts = $texts; calls = $calls } -Depth 4), [Text.Encoding]::UTF8)
            """, new UTF8Encoding(true));
        var said = Path.Combine(_dir.Path, "said.json");
        var (code, _, error) = await RunAsync(check, draft, said);
        Assert.True(code == 0, error);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(said));
        Assert.Empty(json.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        var texts = json.RootElement.GetProperty("texts").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        foreach (var name in Hostile.Where(n => n.Length > 0)) Assert.Contains(name.Replace("\r\n", "  ", StringComparison.Ordinal), texts);
        var calls = json.RootElement.GetProperty("calls").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.DoesNotContain("calc", calls);
        Assert.DoesNotContain("Remove-Item", calls);

        // Without -Run it says what it would do.
        var (ran, output, wrong) = await RunAsync(draft);
        Assert.True(ran == 0, wrong);
        Assert.Contains("  1  Click ", output);   // (the console may write other quotes)
        Assert.Equal(Hostile.Length, output.Split('\n').Count(l => l.Trim().Length > 0));
        var (_, some, _) = await RunAsync(draft, "-From", "4", "-To", "6");
        Assert.Equal(3, some.Split('\n').Count(l => l.Trim().Length > 0));
    }

    [Fact]
    public async Task Steps_in_web_pages_drive_a_browser_by_the_standard()
    {
        var session = new RecordingSession { Id = Guid.NewGuid(), Title = "Order", StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddMinutes(1) };
        void Add(RecordedStep s, string address) { s.Number = session.Steps.Count + 1; s.PageAddress = address; session.Steps.Add(s); }
        Add(Click(0, "Orders", "link"), "shop.example/start");
        Add(Click(0, "Say \"yes\" to 'all'"), "shop.example/orders");
        Add(new RecordedStep { Action = ActionKind.LeftClick, TargetName = "Amount", TargetControlType = "edit", Description = "x" }, "shop.example/orders");
        Add(new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "Ctrl+Enter", Description = "x" }, "shop.example/orders");
        Add(new RecordedStep { Action = ActionKind.MouseWheel, ScrolledDown = true, RepeatCount = 3, Description = "x" }, "shop.example/orders");
        Add(new RecordedStep { Action = ActionKind.RightClick, TargetName = "Row 2", TargetControlType = "row", Description = "x" }, "shop.example/orders");
        Add(new RecordedStep { Action = ActionKind.Drag, TargetName = "Card", TargetControlType = "list item", DropTargetName = "Done", Description = "x" }, "shop.example/orders");

        using var driver = new HttpListener();
        int port = Enumerable.Range(0, 50).Select(_ => Random.Shared.Next(20000, 60000)).First(p => { try { driver.Prefixes.Clear(); driver.Prefixes.Add($"http://localhost:{p}/"); driver.Start(); return true; } catch (HttpListenerException) { return false; } });
        var asked = new List<(string Method, string Path, JsonElement? Body)>();
        string page = "";
        int element = 0;
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext c;
                try { c = await driver.GetContextAsync(); } catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                using var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync();
                string path = c.Request.Url!.AbsolutePath;
                asked.Add((c.Request.HttpMethod, path, body.Length == 0 ? null : JsonDocument.Parse(body).RootElement));
                if (path.EndsWith("/url", StringComparison.Ordinal) && c.Request.HttpMethod == "POST") page = asked[^1].Body!.Value.GetProperty("url").GetString()!;
                object? value = path switch
                {
                    "/session" => new { sessionId = "s1", capabilities = new { } },
                    "/session/s1/url" when c.Request.HttpMethod == "GET" => page,
                    // A click on the first element opens the next page, as a link would.
                    "/session/s1/elements" => new[] { new Dictionary<string, string> { ["element-6066-11e4-a52e-4f735466cecf"] = "outer" + ++element }, new Dictionary<string, string> { ["element-6066-11e4-a52e-4f735466cecf"] = "e" + element } },
                    _ => null,
                };
                if (path == "/session/s1/element/e1/click") page = "https://shop.example/orders?x=1";
                var answer = JsonSerializer.SerializeToUtf8Bytes(new { value });
                c.Response.ContentType = "application/json; charset=utf-8";
                await c.Response.OutputStream.WriteAsync(answer);
                c.Response.Close();
            }
        });
        var (code, output, error) = await RunAsync(Draft(session), "-Run", "-Wait", "5", "-Driver", $"http://localhost:{port}/");
        driver.Stop();
        await serving;
        Assert.True(code == 0, error + output);

        Assert.Equal(new[]
        {
            "POST /session", "POST /session/s1/url", "POST /session/s1/elements", "POST /session/s1/element/e1/click",
            "GET /session/s1/url", "POST /session/s1/elements", "POST /session/s1/element/e2/click",
            "POST /session/s1/elements", "POST /session/s1/element/e3/click",
            "POST /session/s1/actions", "POST /session/s1/actions",
            "POST /session/s1/elements", "POST /session/s1/actions",
            "POST /session/s1/elements", "POST /session/s1/elements", "POST /session/s1/actions",
            "DELETE /session/s1",
        }, asked.Select(a => a.Method + " " + a.Path));
        Assert.Equal("https://shop.example/start", asked[1].Body!.Value.GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Object, asked[0].Body!.Value.GetProperty("capabilities").GetProperty("alwaysMatch").ValueKind);

        // The paths find what they should in a page.
        var doc = new System.Xml.XmlDocument();
        doc.LoadXml("<html><body><a>Orders</a><label for='amount'>Amount</label><input id='amount'/><button>Say \"yes\" to 'all'</button><div><span>Orders</span></div></body></html>");
        string Found(int at) => doc.DocumentElement!.SelectNodes(asked[at].Body!.Value.GetProperty("value").GetString()!)!.Cast<System.Xml.XmlElement>().Last().Name;
        Assert.Equal("a", Found(2));
        Assert.Equal("button", Found(5));
        Assert.Equal("input", Found(7));

        var keys = asked[9].Body!.Value.GetProperty("actions")[0];
        Assert.Equal("key", keys.GetProperty("type").GetString());
        Assert.Equal(new[] { "keyDown \uE009", "keyDown \uE007", "keyUp \uE007", "keyUp \uE009" }, keys.GetProperty("actions").EnumerateArray().Select(k => k.GetProperty("type").GetString() + " " + k.GetProperty("value").GetString()));
        Assert.Equal(300, asked[10].Body!.Value.GetProperty("actions")[0].GetProperty("actions")[0].GetProperty("deltaY").GetInt32());
        Assert.Equal(2, asked[12].Body!.Value.GetProperty("actions")[0].GetProperty("actions")[1].GetProperty("button").GetInt32());
        var drag = asked[15].Body!.Value.GetProperty("actions")[0].GetProperty("actions").EnumerateArray().ToList();
        Assert.Equal(new[] { "pointerMove", "pointerDown", "pointerMove", "pointerUp" }, drag.Select(d => d.GetProperty("type").GetString()));
        Assert.Equal("e6", drag[2].GetProperty("origin").GetProperty("element-6066-11e4-a52e-4f735466cecf").GetString());
    }

    [Fact]
    public void A_draft_says_what_it_cannot_know()
    {
        var session = new RecordingSession { Id = Guid.NewGuid(), Title = "Sign in", StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddMinutes(1) };
        session.Steps.Add(new RecordedStep { Number = 1, Action = ActionKind.LeftClick, TargetControlType = "edit", InspectionNote = TargetNamePolicy.PasswordNote, WindowTitle = "Sign in", ProcessName = "program.exe", Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 2, Action = ActionKind.LeftClick, WindowTitle = "Sign in", Pointer = new PixelPoint(12, 34), Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 3, Action = ActionKind.Note, Description = "First line\nSecond #> line", DescriptionEdited = true });
        session.Steps.Add(new RecordedStep { Number = 4, Action = ActionKind.KeyPress, KeyChord = "Ctrl+Shift+F5", RepeatCount = 2, Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 5, Action = ActionKind.KeyPress, KeyChord = "Unheard-of", Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 6, Action = ActionKind.LeftClick, TargetName = "Secret", Description = "x", ExcludeFromExport = true });
        var draft = AutomationDraftWriter.Write(session);
        Assert.Contains("Get-AppWindow 'program' 'Sign in'", draft);
        Assert.Contains("# TODO: a password goes here.", draft);
        Assert.Contains("# TODO: find the element; it had no name when it was recorded (it was at 12, 34 on the screen)", draft);
        Assert.Contains("# First line\r\n# Second # > line\r\n", draft);
        Assert.Contains("foreach ($n in 1..2) { Send-Keys 0x11, 0x10, 0x74 }      # Ctrl+Shift+F5", draft);
        Assert.Contains("# TODO: press Unheard-of", draft);
        Assert.DoesNotContain("Secret", draft);
        Assert.DoesNotContain("Invoke-Driver", draft);
        Assert.DoesNotMatch("(?<!\r)\n", draft);
    }

    [Theory]
    [InlineData("Ctrl", 0x11, 0xE009)]
    [InlineData("a", 0x41, 'a')]
    [InlineData("F12", 0x7B, 0xE03C)]
    [InlineData("Page Down", 0x22, 0xE00F)]
    [InlineData("Num 7", 0x67, 0xE021)]
    [InlineData("Esc", 0x1B, 0xE00C)]
    public void Keys_have_their_numbers(string name, int window, int page) => Assert.Equal((window, page), (AutomationDraftWriter.KeyCode(name), AutomationDraftWriter.PageKeyCode(name)));
}
