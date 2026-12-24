using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Old recorder import, logo on title pages, smaller screenshots, richer step names and retaking a screenshot.</summary>
public sealed class FinishingTouchesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static byte[] Jpeg(int w, int h, Color color)
    {
        byte[] bytes = null!;
        StaTest.Run(() =>
        {
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = color.B; px[i + 1] = color.G; px[i + 2] = color.R; px[i + 3] = 255; }
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            bytes = ms.ToArray();
        });
        return bytes;
    }

    /// <summary>A small archive in the shape the old step recorder writes: HTML with the actions as XML, JPEG parts.</summary>
    private string OldRecording(bool zip)
    {
        var html = """
            <html><body><h1>Recorded Steps</h1>
            <xml><Report><System><OSVersion>Windows 10 Pro 10.0.19045</OSVersion></System><UserActionData><RecordSession>
            <EachAction ActionNumber="1" Time="2024-03-05T10:15:02" Pid="4242" ProgramId="x">
              <Description>User left click on "File (menu item)" in "Untitled - Example Editor"</Description>
              <Action>Mouse Left Click</Action><FileName>EDITOR.EXE</FileName><FileVersion>10.0.1</FileVersion>
              <FileDescription>Example Editor</FileDescription><CursorCoordsXY>120,40</CursorCoordsXY>
              <ScreenCoordsXYWH>0,0,64,48</ScreenCoordsXYWH><ScreenshotFileName>screenshot0001.JPEG</ScreenshotFileName>
            </EachAction>
            <EachAction ActionNumber="2" Time="2024-03-05T10:15:09">
              <Description>User keyboard input on "Text Editor" [... Ctrl+S]</Description><Action>Keyboard Input</Action>
              <ScreenshotFileName>screenshot0002.JPEG</ScreenshotFileName>
            </EachAction>
            </RecordSession></UserActionData></Report></xml></body></html>
            """;
        var qp = html.Replace("=", "=3D");
        var sb = new StringBuilder();
        sb.Append("MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"=_NextPart_SMP_1\"; type=\"text/html\"\r\n\r\n");
        sb.Append("--=_NextPart_SMP_1\r\nContent-Type: text/html; charset=\"UTF-8\"\r\nContent-Transfer-Encoding: quoted-printable\r\nContent-Location: main.htm\r\n\r\n");
        sb.Append(qp).Append("\r\n\r\n");
        sb.Append("--=_NextPart_SMP_1\r\nContent-Type: image/jpeg\r\nContent-Transfer-Encoding: base64\r\nContent-Location: screenshot0001.JPEG\r\n\r\n");
        sb.Append(Convert.ToBase64String(Jpeg(64, 48, Colors.Red), Base64FormattingOptions.InsertLineBreaks)).Append("\r\n\r\n");
        sb.Append("--=_NextPart_SMP_1--\r\n"); // the second screenshot is missing on purpose
        var mht = Path.Combine(_dir.Path, "Recording.mht");
        File.WriteAllText(mht, sb.ToString(), Encoding.Latin1);
        if (!zip) return mht;
        var zipPath = Path.Combine(_dir.Path, "Recording.zip");
        using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create)) z.CreateEntryFromFile(mht, "Recording.mht");
        return zipPath;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Old_recorder_files_are_read_with_texts_times_and_screenshots(bool zip)
    {
        var path = OldRecording(zip);
        Assert.True(OldRecorderImport.CanRead(path));
        var r = OldRecorderImport.Read(path);
        Assert.Equal(2, r.Session.Steps.Count);
        var first = r.Session.Steps[0];
        Assert.Equal(ActionKind.LeftClick, first.Action);
        Assert.Equal("User left click on \"File (menu item)\" in \"Untitled - Example Editor\"", first.Description);
        Assert.Equal("Example Editor", first.ApplicationName);
        Assert.Equal("10.0.1", first.ProgramVersion);
        Assert.Equal(new PixelPoint(120, 40), first.Pointer);
        Assert.Equal(ActionKind.KeyPress, r.Session.Steps[1].Action);
        Assert.Equal(TimeSpan.FromSeconds(7), r.Session.Steps[1].Elapsed);
        Assert.Equal("Windows 10 Pro 10.0.19045", r.Session.OperatingSystem);
        Assert.True(r.Images.ContainsKey(1));
        Assert.False(r.Images.ContainsKey(2));
        Assert.Equal(ScreenshotStatus.Failed, r.Session.Steps[1].ScreenshotStatus);

        File.WriteAllText(Path.Combine(_dir.Path, "not.mht"), "hello");
        Assert.Throws<InvalidDataException>(() => OldRecorderImport.Read(Path.Combine(_dir.Path, "not.mht")));
    }

    [Fact]
    public async Task Opening_an_old_recording_brings_it_into_the_review_with_png_screenshots()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var png = new WicPngEncoder();
        var rec = new FakeRecordingService();
        var vm = new RecorderViewModel(rec, new InMemorySettingsService(), new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), new FakeMessages(),
            new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new SessionEditor(store, png, png));
        Assert.True(await vm.OpenProjectAsync(OldRecording(zip: true)));
        Assert.Equal(RecorderState.Review, vm.State);
        var session = rec.Reviewed!;
        Assert.True(session.Steps[0].HasScreenshot);
        Assert.EndsWith(".png", session.Steps[0].ScreenshotFile);
        Assert.Equal(new PixelRect(0, 0, 64, 48), session.Steps[0].ScreenshotBounds);
        Assert.False(session.IsSaved);
    }

    private (FileRecordingStore Store, RecordingSession Session) SessionWithShot(int width)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "s" + width));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        using (var f = CapturedFrame.Allocate(new PixelRect(0, 0, width, width / 2)))
        {
            Array.Fill(f.Pixels, (byte)180);
            using var s = store.CreateScreenshot(session.Id, 1, out var rel);
            new WicPngEncoder().EncodePng(f, s);
            session.Steps[0].ScreenshotFile = rel;
        }
        session.Steps[1].ScreenshotStatus = ScreenshotStatus.Disabled;
        session.Steps[1].ScreenshotFile = null;
        store.Save(session);
        return (store, session);
    }

    private string Logo()
    {
        var path = Path.Combine(_dir.Path, "logo.png");
        using var f = CapturedFrame.Allocate(new PixelRect(0, 0, 200, 60));
        Array.Fill(f.Pixels, (byte)90);
        using var s = File.Create(path);
        new WicPngEncoder().EncodePng(f, s);
        return path;
    }

    [Fact]
    public async Task The_logo_goes_above_the_title_in_every_document_type()
    {
        var (store, session) = SessionWithShot(400);
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var logo = Logo();
        var html = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "g.html"), ExportFormat.Html, Logo: logo));
        var page = File.ReadAllText(html.OutputPath);
        Assert.True(page.IndexOf("alt=\"Logo\"", StringComparison.Ordinal) < page.IndexOf("<h1>", StringComparison.Ordinal));

        var md = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "g.md"), ExportFormat.Markdown, Logo: logo));
        Assert.StartsWith("![Logo](screenshots/logo.png)", File.ReadAllText(md.OutputPath));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "logo.png")));

        var docx = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "g.docx"), ExportFormat.Docx, Logo: logo));
        using (var zip = ZipFile.OpenRead(docx.OutputPath))
        {
            Assert.Equal(2, zip.Entries.Count(e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal))); // logo + one screenshot
            using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
            var xml = r.ReadToEnd();
            Assert.True(xml.IndexOf("descr=\"Logo\"", StringComparison.Ordinal) is >= 0 and var at && at < xml.IndexOf("Title", StringComparison.Ordinal));
        }

        var pdf = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "g.pdf"), ExportFormat.Pdf, Logo: logo));
        Assert.Equal(2, Encoding.Latin1.GetString(File.ReadAllBytes(pdf.OutputPath)).Split("/Subtype /Image").Length - 1);

        var noLogo = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "n.html"), ExportFormat.Html, Logo: Path.Combine(_dir.Path, "missing.png")));
        Assert.DoesNotContain("alt=\"Logo\"", File.ReadAllText(noLogo.OutputPath));
    }

    [Fact]
    public async Task Screenshots_wider_than_the_limit_are_shrunk_in_exports_but_not_in_projects()
    {
        var (store, session) = SessionWithShot(2000);
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var md = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "w.md"), ExportFormat.Markdown, MaxImageWidth: 800));
        var shot = Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "step-0001.png");
        Assert.Equal((800, 400), RecordingExporter.PngSize(shot));

        var project = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "w.ctrail"), ExportFormat.Project, MaxImageWidth: 800));
        using var doc = ProjectFile.Open(project.OutputPath);
        var bytes = doc.ReadScreenshot(1)!;
        var tmp = Path.Combine(_dir.Path, "p.png");
        File.WriteAllBytes(tmp, bytes);
        Assert.Equal((2000, 1000), RecordingExporter.PngSize(tmp)); // projects keep the originals for editing
        // Tests that run beside this one have working folders too, which go away when they are done; one that was left behind would stay.
        var folders = Directory.GetDirectories(Path.GetTempPath(), "ClickTrail-export-*").Where(d => Directory.GetCreationTimeUtc(d) > DateTime.UtcNow.AddMinutes(-1)).ToList();
        for (int i = 0; i < 100 && folders.Any(Directory.Exists); i++) await Task.Delay(100);
        Assert.DoesNotContain(folders, Directory.Exists);
    }

    [Fact]
    public void Step_texts_name_menu_paths_lists_and_check_box_states()
    {
        var menu = new RecordedStep { Action = ActionKind.LeftClick, TargetName = "PDF", TargetPath = "File › Export › PDF", ApplicationName = "Editor" };
        Assert.Equal("User left-clicked “File › Export › PDF” in Editor", StepText.Describe(menu));
        var item = new RecordedStep { Action = ActionKind.DoubleClick, TargetName = "Report.docx", TargetPath = "in “Files”" };
        Assert.Equal("User double-clicked “Report.docx” in “Files”", StepText.Describe(item));
        var box = new RecordedStep { Action = ActionKind.LeftClick, TargetName = "Remember me", TargetState = "not checked" };
        Assert.Equal("User left-clicked “Remember me” (it was not checked)", StepText.Describe(box));
        Assert.Contains(StepDetails.For(box, DateTimeOffset.Now), d => d.Label == "State" && d.Value == "not checked");
    }

    [Fact]
    public async Task Retake_hides_the_window_counts_down_and_replaces_the_screenshot()
    {
        var (store, session) = SessionWithShot(400);
        var png = new WicPngEncoder();
        var rec = new FakeRecordingService();
        var countdown = new CountdownOk();
        var vm = new RecorderViewModel(rec, new InMemorySettingsService(), new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), new FakeMessages(),
            new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new SessionEditor(store, png, png), countdown: countdown);
        rec.OpenForReview(session);
        vm.GetType().GetMethod("BuildReview", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, new object[] { session });
        vm.Machine.Fire(RecorderTrigger.OpenRecovered);
        var visibility = new List<bool>();
        vm.WindowVisibilityRequested += (_, v) => visibility.Add(v);

        Assert.True(await vm.RetakeScreenshotAsync(vm.ReviewSteps[0]));
        Assert.Equal(new[] { false, true }, visibility);
        Assert.Equal(1, countdown.Runs);
        var path = store.ResolveScreenshot(session.Id, session.Steps[0].ScreenshotFile)!;
        Assert.Equal((FakeCapture.Screen.Width, FakeCapture.Screen.Height), RecordingExporter.PngSize(path));
    }

    private sealed class CountdownOk : ICountdownUi
    {
        public int Runs;
        public Task<bool> RunAsync(int seconds) { Runs++; return Task.FromResult(true); }
    }
}
