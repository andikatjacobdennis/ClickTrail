using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What was typed, and what terminals and code editors showed, in everything that is made of a guide.</summary>
public sealed class KeptTextDocumentsTests : IDisposable
{
    private const string Typed = "Dear all,\n\nthe store is closed on Friday.\n    Orders: call 4417.";
    // Signs that end a block in one of the formats, or mean something to it.
    private const string Code = "var s = \"```\";\n    // </pre></code> {noformat} {code} <b>&amp;</b> ~~~~ [[x]] {{y}} ]]> \\n %s\n\n\tif (a < b && c > d) { Swap(a, b); }\n        return $\"{s}\";      // ''done''";
    private static readonly string Shown = Code.Replace("\t", "    ");
    private static readonly string Wide = string.Join('\n', Enumerable.Range(1, 6).Select(i => (i + " " + new string("0123456789"[i], 129))[..131] + "|"));

    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;

    public KeptTextDocumentsTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = new RecordingSession { Id = Guid.NewGuid(), Title = "Close the store", StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddMinutes(2), OperatingSystem = "Windows" };
        _store.Create(_session);
        Add(ActionKind.TypeText, KeptText.Of(KeptTextKind.Typed, "Contoso"), s => (s.TargetName, s.TargetControlType) = ("Name", "edit"));
        Add(ActionKind.TypeText, KeptText.Of(KeptTextKind.Typed, Typed), s => (s.TargetName, s.TargetControlType) = ("Message", "document"));
        Add(ActionKind.LeftClick, KeptText.Of(KeptTextKind.Code, Code, "csharp"), s => (s.TargetName, s.Comment) = ("Build", "Look at the last line."));
        Add(ActionKind.KeyPress, KeptText.Of(KeptTextKind.Terminal, Wide), s => s.KeyChord = "Enter");
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    private RecordedStep Add(ActionKind action, KeptText? kept, Action<RecordedStep>? more = null)
    {
        int n = _session.Steps.Count + 1;
        var step = new RecordedStep
        {
            Number = n, Action = action, Kept = kept, ApplicationName = "Order desk", ProcessName = "orders", WindowTitle = "Orders", Timestamp = SampleSessions.Start.AddSeconds(10 * n), Elapsed = TimeSpan.FromSeconds(10 * n),
            ScreenshotStatus = ScreenshotStatus.Disabled,
        };
        more?.Invoke(step);
        step.Description = StepText.Describe(step);
        _session.Steps.Add(step);
        return step;
    }

    /// <summary>The three texts as they were kept: the tab has become the spaces that the screen shows for it.</summary>
    private static readonly string[] Blocks = { Typed, Shown, Wide };

    private async Task<string> Saved(ExportFormat format, string name, RecordingSession? session = null)
    {
        var made = await new RecordingExporter(_store, fonts: new SystemPdfFonts()).ExportAsync(new ExportRequest(session ?? _session, Path.Combine(_dir.Path, name), format, OverwriteConfirmed: true));
        return made.OutputPath;
    }

    // ------------------------------------------------------------------ documents

    [Fact]
    public async Task Every_saved_document_gives_the_lines_and_columns_back()
    {
        var text = await File.ReadAllTextAsync(await Saved(ExportFormat.Markdown, "g.md"));
        var fences = Regex.Matches(text.ReplaceLineEndings("\n"), @"^(?<f>`{3,})(?<l>\S*)\n(?<t>.*?)\n\k<f>$", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.Equal(Blocks, fences.Select(m => m.Groups["t"].Value));
        Assert.Equal(new[] { "", "csharp", "" }, fences.Select(m => m.Groups["l"].Value));
        Assert.Contains("**Code on the screen**", text);

        foreach (var html in new[] { await File.ReadAllTextAsync(await Saved(ExportFormat.Html, "g.html")), HtmlDocumentWriter.Write(_session, new Dictionary<int, string>()) })
        {
            Assert.Equal(Blocks, Regex.Matches(html.ReplaceLineEndings("\n"), "<pre[^>]*><code>(.*?)</code></pre>", RegexOptions.Singleline).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)));
            Assert.Equal(3, Regex.Matches(html, "</pre>").Count);
            // The sentence of a short text has it; there is nothing under it.
            Assert.Equal(3, Regex.Matches(html, "class=\"kept\"").Count);
            Assert.Contains("“Contoso”", html);
        }

        using (var zip = ZipFile.OpenRead(await Saved(ExportFormat.MhtmlZip, "g.zip")))
        {
            using var r = new StreamReader(zip.Entries.Single(e => e.Name.EndsWith(".mht", StringComparison.Ordinal)).Open());
            var part = Regex.Match(r.ReadToEnd(), @"Content-Location: recording\.htm\r?\n\r?\n(?<b>[A-Za-z0-9+/=\r\n]+)").Groups["b"].Value;
            var page = Encoding.UTF8.GetString(Convert.FromBase64String(Regex.Replace(part, @"\s", ""))).ReplaceLineEndings("\n");
            Assert.Equal(Blocks, Regex.Matches(page, "<pre[^>]*>(.*?)</pre>", RegexOptions.Singleline).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)));
        }

        var lines = (await File.ReadAllLinesAsync(await Saved(ExportFormat.Text, "g.txt"))).ToList();
        foreach (var block in Blocks)
        {
            var given = block.Split('\n');
            int at = lines.IndexOf("      " + given[0]);
            Assert.True(at > 0, given[0]);
            Assert.Equal(given.Select(l => l.Length == 0 ? "" : "      " + l), lines.Skip(at).Take(given.Length));
        }

        using (var zip = ZipFile.OpenRead(await Saved(ExportFormat.Docx, "g.docx")))
        {
            using var stream = zip.GetEntry("word/document.xml")!.Open();
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var kept = XDocument.Load(stream).Descendants(w + "p").Where(p => p.Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val")?.Value == "CodeText");
            Assert.Equal(Blocks, kept.Select(p => string.Concat(p.Descendants().Select(e => e.Name == w + "br" ? "\n" : e.Name == w + "t" ? e.Value : ""))));
        }

        using var back = ProjectFile.Open(await Saved(ExportFormat.Project, "g.ctrail"));
        Assert.Equal(_session.Steps.Select(s => s.Kept), back.Session.Steps.Select(s => s.Kept));
    }

    [Fact]
    public void Wiki_text_keeps_it_in_both_ways_of_writing()
    {
        var signs = WikiDocumentWriter.Write(_session, new Dictionary<int, string>());
        Assert.Equal(Blocks, Regex.Matches(signs, "<pre>(.*?)</pre>", RegexOptions.Singleline).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim('\n')));
        // Nothing in it ends the block, and all signs but the three that must be coded can be read in the page's text.
        Assert.Equal(3, Regex.Matches(signs, "</pre>").Count);
        Assert.Contains("    // &lt;/pre&gt;&lt;/code&gt; {noformat} {code} &lt;b&gt;&amp;amp;&lt;/b&gt; ~~~~ [[x]] {{y}} ]]&gt; \\n %s\n", signs);
        Assert.Contains("return $\"{s}\";", signs);

        var numbered = WikiDocumentWriter.Write(_session, new Dictionary<int, string>(), null, WikiMarkup.Numbered);
        var kept = Regex.Matches(numbered, @"^\{noformat\}\n(.*?)\n\{noformat\}$", RegexOptions.Singleline | RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, kept.Count);
        Assert.Equal((Typed, Wide), (kept[0], kept[2]));
        // The one word that would end the block early is broken up; all else is as it was.
        Assert.Equal(Shown.Split('\n').Length, kept[1].Split('\n').Length);
        Assert.DoesNotContain("{noformat}", kept[1]);
        Assert.Contains("if (a < b && c > d) { Swap(a, b); }", kept[1]);
    }

    /// <summary>What the fixed-width font writes on each page, line by line, with the place where it begins.</summary>
    private static List<List<(string Text, double X, double Size)>> CodeOf(byte[] pdf)
    {
        var raw = Encoding.Latin1.GetString(pdf);
        var objects = Regex.Matches(raw, @"(?<n>\d+) 0 obj\n(?<body>.*?)\nendobj\n", RegexOptions.Singleline).ToDictionary(m => int.Parse(m.Groups["n"].Value), m => m.Groups["body"].Value);
        return Regex.Matches(Regex.Match(objects[2], @"/Kids \[(.*?)\]").Groups[1].Value, @"(\d+) 0 R").Select(k => objects[int.Parse(k.Groups[1].Value)]).Select(page =>
        {
            var body = objects[int.Parse(Regex.Match(page, @"/Contents (\d+) 0 R").Groups[1].Value)];
            int at = body.IndexOf("stream\n", StringComparison.Ordinal) + 7;
            using var z = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(body[at..body.LastIndexOf("\nendstream", StringComparison.Ordinal)])), CompressionMode.Decompress);
            using var r = new StreamReader(z, Encoding.Latin1);
            return Regex.Matches(r.ReadToEnd(), @"(?<x>[\d.]+) [\d.]+ Td /F4 (?<s>[\d.]+) Tf \((?<t>(?:\\.|[^\\)])*)\) Tj")
                .Select(m => (Regex.Replace(m.Groups["t"].Value, @"\\(.)", "$1"), double.Parse(m.Groups["x"].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(m.Groups["s"].Value, System.Globalization.CultureInfo.InvariantCulture))).ToList();
        }).ToList();
    }

    [Fact]
    public void A_pdf_keeps_every_line_with_its_margin_over_several_pages_and_132_columns_in_a_line()
    {
        var listing = Enumerable.Range(1, 160).Select(i => new string(' ', i % 5 * 4) + "line " + i).ToList();
        Add(ActionKind.LeftClick, KeptText.Of(KeptTextKind.Code, string.Join('\n', listing), "csharp"));
        using var made = new MemoryStream();
        PdfDocumentWriter.Write(made, _session, new Dictionary<int, string>());
        var pages = CodeOf(made.ToArray());
        var all = pages.SelectMany(p => p).ToList();
        Assert.Equal(listing, all.Where(l => l.Text.TrimStart().StartsWith("line ", StringComparison.Ordinal)).Select(l => l.Text));
        Assert.True(pages.Count(p => p.Any(l => l.Text.TrimStart().StartsWith("line ", StringComparison.Ordinal))) >= 2);
        Assert.Single(all.Select(l => l.X).Distinct());                 // the margin is made of the text's own spaces
        // The screen of a large computer is 132 letters wide: smaller letters, and no line is broken.
        var wide = all.Where(l => l.Text.EndsWith('|')).ToList();
        Assert.Equal(Wide.Split('\n'), wide.Select(l => l.Text));
        Assert.All(wide, l => Assert.InRange(l.Size, 6, 8.9));
        Assert.Contains(all, l => l.Text == "    // </pre></code> {noformat} {code} <b>&amp;</b> ~~~~ [[x]] {{y}} ]]> \\n %s" && l.Size > 7);
    }

    [Fact]
    public void Code_in_a_cheat_sheet_keeps_its_margin_too()
    {
        var lesson = VideoComposition.FromJson("""
            { "title": "Loops", "scenes": [
              { "kind": "card", "title": "Loops", "seconds": 2 },
              { "kind": "code", "seconds": 4, "title": "Program.cs", "code": "for (int i = 0; i < 3; i++)\n{\n    if (i == 1)\n        continue;\n}" } ] }
            """);
        using var made = new MemoryStream();
        PdfDocumentWriter.WriteSheet(made, "Loops", null, Handouts.CheatSheet(lesson));
        Assert.Equal(new[] { "for (int i = 0; i < 3; i++)", "{", "    if (i == 1)", "        continue;", "}" }, CodeOf(made.ToArray()).SelectMany(p => p).Select(l => l.Text));
    }

    /// <summary>Set CT_SNAPSHOT_DIR to look at the pages.</summary>
    [Fact]
    public async Task Pages_with_pictures_line_drawing_and_a_guide_from_right_to_left_open_and_have_the_text()
    {
        using (var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 1280, 720)))
        {
            for (int i = 0; i < frame.Pixels.Length; i += 4) (frame.Pixels[i], frame.Pixels[i + 1], frame.Pixels[i + 2], frame.Pixels[i + 3]) = ((byte)(i / 5120 % 60 < 30 ? 250 : 225), 236, 230, 255);
            foreach (var step in _session.Steps)
            {
                using var s = _store.CreateScreenshot(_session.Id, step.Number, out var file);
                new WicPngEncoder().EncodePng(frame, s);
                (step.ScreenshotFile, step.ScreenshotStatus) = (file, ScreenshotStatus.Captured);
            }
        }
        _session.Steps[3].Kept = KeptText.Of(KeptTextKind.Terminal, "┌──────────────┬─────────┐\n│ Order        │ State   │\n├──────────────┼─────────┤\n│ 4417         │ geöffnet│\n│ 4418 ₹ 1 200 │ ✓ done  │\n└──────────────┴─────────┘");
        _session.IsSaved = false;
        _store.Save(_session);
        var keep = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        foreach (var (name, look) in new[] { ("text", DocumentLook.Plain), ("text-side", DocumentLook.BuiltIn.First(l => l.Name.Contains("instruction", StringComparison.OrdinalIgnoreCase))) })
            foreach (var arabic in new[] { false, true })
            {
                if (arabic && look != DocumentLook.Plain) continue;
                _session.Language = arabic ? "ar" : null;
                _session.Steps[2].Comment = arabic ? "انظر إلى السطر الأخير." : "Look at the last line.";
                var path = Path.Combine(_dir.Path, name + (arabic ? "-ar" : "") + ".pdf");
                foreach (var format in new[] { ExportFormat.Pdf, ExportFormat.Docx, ExportFormat.Html })
                {
                    var made = await new RecordingExporter(_store, fonts: new SystemPdfFonts()).ExportAsync(new ExportRequest(_session, Path.ChangeExtension(path, format.ToString().ToLowerInvariant()), format, OverwriteConfirmed: true, Look: look));
                    if (keep is { Length: > 0 }) File.Copy(made.OutputPath, Path.Combine(keep, Path.GetFileName(made.OutputPath)), true);
                }
                var pdf = await PdfPages.OpenAsync(path);
                Assert.InRange((int)pdf.PageCount, 2, 6);
                if (arabic)
                {
                    using var zip = ZipFile.OpenRead(Path.ChangeExtension(path, "docx"));
                    using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                    var code = Regex.Matches(r.ReadToEnd(), "<w:p[^>]*><w:pPr><w:pStyle w:val=\"CodeText\"/>.*?</w:pPr>", RegexOptions.Singleline);
                    Assert.Equal(3, code.Count);
                    Assert.All(code, m => Assert.DoesNotContain("w:bidi", m.Value));
                    // In a web page other texts from left to right stand on the right there. Code would lose its margin.
                    Assert.Contains("main pre[dir=ltr]{text-align:left}", await File.ReadAllTextAsync(Path.ChangeExtension(path, "html")));
                }
            }
    }

    // ------------------------------------------------------------------ for assistants, and as a script

    [Fact]
    public async Task Assistants_get_it_without_what_is_private()
    {
        _session.Steps[1].Kept = KeptText.Of(KeptTextKind.Typed, "Write to someone@example.com\nor call the desk.");
        var steps = JsonDocument.Parse(StepsJson(true)).RootElement.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal("type", steps[0].GetProperty("kind").GetString());
        Assert.Equal(("typed", "Contoso"), (steps[0].GetProperty("text").GetProperty("kind").GetString(), steps[0].GetProperty("text").GetProperty("content").GetString()));
        Assert.DoesNotContain("someone@example.com", steps[1].GetProperty("text").GetProperty("content").GetString());
        Assert.Contains("or call the desk.", steps[1].GetProperty("text").GetProperty("content").GetString());
        Assert.Equal(("code", "csharp", Shown), (steps[2].GetProperty("text").GetProperty("kind").GetString(), steps[2].GetProperty("text").GetProperty("language").GetString(), steps[2].GetProperty("text").GetProperty("content").GetString()));
        Assert.Contains("someone@example.com", StepsJson(false));

        var project = await Saved(ExportFormat.Project, "find.ctrail");
        var server = new ClickTrail.Export.Ai.McpServer(null, () => new[] { project });
        var found = (await server.HandleLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "search_steps", arguments = new { query = "Swap( return", folder = Path.GetDirectoryName(project) } } })))!.ToJsonString();
        Assert.Contains("find.ctrail", found);
        Assert.Contains("\\u0022step\\u0022: 3", found);
    }

    private string StepsJson(bool mask) => ClickTrail.Export.Ai.StepsJson.Write(_session, maskPrivate: mask);

    [Fact]
    public void A_draft_of_a_script_writes_what_was_typed_and_never_a_password()
    {
        _session.Steps.Clear();
        Add(ActionKind.LeftClick, null, s => (s.TargetName, s.TargetControlType, s.Pointer) = ("Name", "edit", new PixelPoint(5, 5)));
        Add(ActionKind.TypeText, KeptText.Of(KeptTextKind.Typed, "O’Neil's $(calc)"), s => (s.TargetName, s.TargetControlType) = ("Name", "edit"));
        Add(ActionKind.TypeText, KeptText.Of(KeptTextKind.Typed, "One\n'@\nTwo"), s => (s.TargetName, s.TargetControlType) = ("Message", "document"));
        Add(ActionKind.TypeText, null, s => (s.TargetName, s.TargetControlType, s.InspectionNote) = ("Password", "edit", TargetNamePolicy.PasswordNote));
        Add(ActionKind.TypeText, null, s => (s.TargetName, s.TargetControlType) = ("Code", "edit"));
        var draft = AutomationDraftWriter.Write(_session);
        Assert.Contains("Set-Text $field 'O’’Neil''s $(calc)'      # this replaces everything in the field", draft);
        Assert.Contains("# TODO: a password goes here.", draft);
        Assert.Contains("# TODO: what was typed here was not kept. Write it in:", draft);
        Assert.Single(Regex.Matches(draft, "typed text was not kept|was not kept"));      // the click into “Name” is followed by its text
        Assert.Empty(Problems(draft, out var texts));
        Assert.Equal(new[] { "O’Neil's $(calc)", "One\r\n'@\r\nTwo" }, texts);

        foreach (var s in _session.Steps) (s.ProcessName, s.PageAddress) = ("chrome", "https://example.com/orders");
        draft = AutomationDraftWriter.Write(_session);
        Assert.Contains("Set-PageText $field 'O’’Neil''s $(calc)'", draft);
        Assert.Empty(Problems(draft, out texts));
        Assert.Equal(new[] { "O’Neil's $(calc)", "One\r\n'@\r\nTwo" }, texts);
    }

    /// <summary>
    /// What the shell's own reader says about a script, and the texts that the script would type. The script is not run:
    /// only the part that says a text is worked out, and only when nothing but texts is in it.
    /// </summary>
    private List<string> Problems(string script, out List<string> texts)
    {
        var (file, reader) = (Path.Combine(_dir.Path, "draft.ps1"), Path.Combine(_dir.Path, "read.ps1"));
        File.WriteAllText(file, script, new UTF8Encoding(true));
        File.WriteAllText(reader, """
            param($file, $out)
            $tokens = $null; $errors = $null
            $tree = [System.Management.Automation.Language.Parser]::ParseFile($file, [ref]$tokens, [ref]$errors)
            $typed = $tree.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -in 'Set-Text', 'Set-PageText' }, $true) | % { $_.CommandElements[2] }
            $texts = @($typed | % {
                $other = $_.FindAll({ param($n) $n.GetType().Name -notin 'StringConstantExpressionAst', 'ParenExpressionAst', 'PipelineAst', 'CommandExpressionAst', 'BinaryExpressionAst', 'ArrayExpressionAst', 'ArrayLiteralAst', 'StatementBlockAst' }, $true)
                $text = if (@($other).Count) { 'more than a text: ' + $_.Extent.Text } else { & ([scriptblock]::Create($_.Extent.Text)) }
                [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)) })
            [IO.File]::WriteAllLines($out, [string[]](@($errors | % { 'E' + $_.Message }) + @($texts | % { 'T' + $_ })))
            """);
        var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", reader, file, file + ".txt" }) start.ArgumentList.Add(a);
        using (var p = System.Diagnostics.Process.Start(start)!) Assert.True(p.WaitForExit(60_000));
        var said = File.ReadAllLines(file + ".txt");
        texts = said.Where(l => l.StartsWith('T')).Select(l => Encoding.UTF8.GetString(Convert.FromBase64String(l[1..]))).ToList();
        return said.Where(l => l.StartsWith('E')).ToList();
    }

    // ------------------------------------------------------------------ in the review

    [Fact]
    public void Steps_that_become_one_keep_both_texts_and_hiding_a_word_reaches_them()
    {
        var editor = new ReviewEditor();
        Assert.True(editor.MergeWithNext(_session, 2));
        Assert.Equal(Typed + "\n" + Shown, _session.Steps[1].Kept!.Text);
        Assert.True(editor.Undo(_session));
        Assert.Equal(Typed, _session.Steps[1].Kept!.Text);
        // A short text is in the sentence already.
        Assert.True(editor.MergeWithNext(_session, 1));
        Assert.Equal(Typed, _session.Steps[0].Kept!.Text);
        Assert.True(editor.Undo(_session));

        Assert.True(editor.ReplaceText(_session, t => t?.Replace("4417", "[hidden]")) > 0);
        Assert.Contains("call [hidden]", _session.Steps[1].Kept!.Text);
        Assert.True(editor.ReplaceText(_session, t => t?.Replace("Contoso", "[name]")) > 0);
        Assert.Equal("[name]", _session.Steps[0].Kept!.Text);
        Assert.Contains("“[name]”", _session.Steps[0].Description);

        // The sentence without the text: it is not kept behind the author's back.
        Assert.True(editor.EditStep(_session, 1, "Type the name of the company", null));
        Assert.Null(_session.Steps[0].Kept);
    }

    [Fact]
    public async Task The_privacy_check_reads_it_and_names_the_place()
    {
        _session.Steps[1].Kept = KeptText.Of(KeptTextKind.Typed, "Write to someone@example.com\nor call the desk.");
        _session.Steps[0].Kept = KeptText.Of(KeptTextKind.Typed, "me@example.com");
        _session.Steps[0].Description = StepText.Describe(_session.Steps[0]);
        var found = await PrivacyScanner.ScanAsync(_session, _store, null, PrivacyOptions.Defaults);
        Assert.Equal(new[] { (1, FindingPlace.Description), (2, FindingPlace.Text) }, found.Where(f => f.Kind == SensitiveKind.Email).Select(f => (f.StepNumber, f.Place)).OrderBy(f => f.StepNumber));
    }

    [Fact]
    public void Two_recordings_are_compared_by_what_was_typed()
    {
        var other = new RecordingSession { Id = Guid.NewGuid(), StartedAt = _session.StartedAt };
        other.Steps.AddRange(_session.Steps.Select(s => s.Clone()));
        Assert.DoesNotContain(GuideCompare.Compare(_session, other), c => c.ToString().Contains("Contoso", StringComparison.Ordinal) && !c.ToString().Contains("Same", StringComparison.OrdinalIgnoreCase));
        other.Steps[0].Kept = KeptText.Of(KeptTextKind.Typed, "Fabrikam");
        other.Steps[0].Description = StepText.Describe(other.Steps[0]);
        var report = GuideCompare.Report(_session, other);
        Assert.Contains("Fabrikam", report);
        Assert.Contains("Contoso", report);
    }

    [Fact]
    public void A_video_drafted_from_the_guide_goes_to_the_field()
    {
        var step = _session.Steps[0];
        (step.ScreenshotStatus, step.ScreenshotFile, step.ScreenshotBounds, step.TargetBounds) = (ScreenshotStatus.Captured, "x.png", new PixelRect(100, 0, 1920, 1080), new PixelRect(500, 300, 240, 30));
        var draft = Composer.Draft(_session, s => s.HasScreenshot ? (1920, 1080) : null);
        var scene = draft.Scenes.Single(s => s.Kind == SceneKind.Step);
        var box = Assert.Single(scene.Overlays, o => o.Type == OverlayType.Box);
        Assert.Equal((400d, 300d, 240d, 30d), (box.X!.Value, box.Y!.Value, box.Width!.Value, box.Height!.Value));
        var zoom = Assert.Single(scene.Zooms);
        Assert.True(zoom.X <= 400 && zoom.X + zoom.Width >= 640 && zoom.Y <= 300 && zoom.Y + zoom.Height >= 330);
        Assert.Contains("Contoso", scene.Narration);
        Assert.Empty(draft.Validate());
        // A page that fills the window is not marked.
        step.TargetBounds = new PixelRect(150, 100, 1800, 900);
        Assert.Empty(Composer.Draft(_session, s => s.HasScreenshot ? (1920, 1080) : null).Scenes.Single(s => s.Kind == SceneKind.Step).Overlays);
    }
}
