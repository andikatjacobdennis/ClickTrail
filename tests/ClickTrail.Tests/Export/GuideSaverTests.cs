using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Tests.Core;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Guides that are saved from their files: the names they get, the privacy check, and the export command.</summary>
public sealed class GuideSaverTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();
    private string At(params string[] names) => Path.Combine([_dir.Path, .. names]);

    internal static async Task<string> Project(string path, params string[] steps)
    {
        using var folder = new TempDir();
        var store = new FileRecordingStore(folder.Path);
        var session = StepLibraryTests.Recording(store, 80, steps);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project, OverwriteConfirmed: true));
        return path;
    }

    private static GuideSaver Saver(ITextRecognizer? words = null) =>
        new(ClickTrail.Presentation.Services.GuideFiles.Open, words: words, editor: ClickTrail.Presentation.Services.GuideFiles.Editor);

    /// <summary>Reads the same words from every screenshot.</summary>
    private sealed class SameWords(params OcrWord[] words) : ITextRecognizer
    {
        public bool IsAvailable => true;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<OcrLine>>(new[] { new OcrLine(words) });
    }

    [Fact]
    public async Task What_looks_private_is_hidden_in_the_file_that_is_made_and_the_guide_stays_as_it_is()
    {
        var guide = await Project(At("Order.ctrail"), "Write to kim.lee@example.com", "Choose “Subscription: Contoso Production”", "Choose Save");
        var before = await File.ReadAllBytesAsync(guide);
        var hiding = new RecorderSettings { Privacy = new PrivacyOptions { HideWithoutAsking = true } };
        // On each picture (80 points wide): a name, beside the words that announce it.
        var words = new SameWords(new OcrWord("User", new PixelRect(2, 10, 12, 6)), new OcrWord("name:", new PixelRect(16, 10, 14, 6)), new OcrWord("ada.example", new PixelRect(34, 10, 30, 6)));
        var order = new SaveOrder(guide, At("Order.zip"), ExportFormat.MarkdownZip);
        var (made, _) = await Saver(words).SaveAsync(order, hiding, true, check: true);
        Assert.Contains("Hidden: ", made.Note);
        Assert.Contains("e-mail address (the title or introduction, step 1)", made.Note);
        Assert.Contains("account name (steps 1, 2 and 3)", made.Note);
        Assert.DoesNotContain("Contoso", made.Note);
        Assert.Equal(before, await File.ReadAllBytesAsync(guide));

        using var zip = System.IO.Compression.ZipFile.OpenRead(made.OutputPath);
        string text = new StreamReader(zip.Entries.Single(e => e.Name.EndsWith(".md", StringComparison.Ordinal)).Open()).ReadToEnd();
        Assert.DoesNotContain("kim.lee", text);
        Assert.DoesNotContain("Contoso", text);
        Assert.Contains("hidden", text);
        Assert.Contains("Choose Save", text);

        // Without that wish it is not saved, and not with a picture that cannot be changed.
        await Assert.ThrowsAsync<LookFirstException>(() => Saver(words).SaveAsync(order, new RecorderSettings(), true, check: true));
        var saver = new GuideSaver(ClickTrail.Presentation.Services.GuideFiles.Open, words: words, editor: _ => new Stubborn());
        Assert.Contains("could not be hidden", (await Assert.ThrowsAsync<LookFirstException>(() => saver.SaveAsync(order, hiding, true, check: true))).Message);

        // On the command line it is an option; an organisation's rule for it holds without the option.
        var (said, code) = Tool().Run([guide, "--format", "txt", "--hide", "--overwrite"]);
        Assert.Equal(0, code);
        Assert.Contains("Hidden: ", said);
        Assert.DoesNotContain("kim.lee", await File.ReadAllTextAsync(At("Order.txt")));
        var rule = new OrganizationPolicy { CheckBeforeSaving = true, HideWithoutAsking = true };
        var tool = new ExportTool(Saver(), rule.Enforce(new RecorderSettings()), rule, At("templates"));
        Assert.Contains("Hidden: ", tool.Run([guide, "--format", "txt", "--out", At("two.txt")]).Text);
    }

    /// <summary>Cannot read these screenshots.</summary>
    private sealed class NoWords : ITextRecognizer
    {
        public bool IsAvailable => true;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default) => throw new System.Runtime.InteropServices.COMException("The picture cannot be read.");
    }

    [Fact]
    public async Task Screenshots_that_could_not_be_looked_at_are_told()
    {
        const string unseen = "These screenshots could not be looked at: steps 1 and 2. Look through them yourself before sharing.";
        var guide = await Project(At("Order.ctrail"), "Choose New", "Choose Save");
        var hiding = new RecorderSettings { Privacy = new PrivacyOptions { HideWithoutAsking = true } };
        Assert.Equal(unseen, (await Saver(new NoWords()).SaveAsync(new SaveOrder(guide, At("one.zip"), ExportFormat.MarkdownZip), hiding, true, check: true)).Result.Note);
        // There is no picture in a text.
        Assert.Null((await Saver(new NoWords()).SaveAsync(new SaveOrder(guide, At("one.txt"), ExportFormat.Text), hiding, true, check: true)).Result.Note);
        // Not asked for: not told.
        Assert.Null((await Saver(new NoWords()).SaveAsync(new SaveOrder(guide, At("two.zip"), ExportFormat.MarkdownZip), hiding, true)).Result.Note);

        string Say(ITextRecognizer? words, OrganizationPolicy policy, params string[] more)
        {
            var (text, code) = new ExportTool(Saver(words), policy.Enforce(new RecorderSettings()), policy, At("templates")).Run(new[] { guide, "--format", "mdzip", "--overwrite", "--out", At("three.zip") }.Concat(more).ToArray());
            Assert.True(code == 0, text);
            return text;
        }
        Assert.EndsWith("\n" + unseen, Say(new NoWords(), OrganizationPolicy.None, "--hide"));
        Assert.EndsWith("\n" + unseen, Say(new NoWords(), new OrganizationPolicy { CheckBeforeSaving = true }));
        Assert.DoesNotContain("could not", Say(new NoWords(), OrganizationPolicy.None));
        Assert.Contains("could not be read on this computer", Say(null, OrganizationPolicy.None, "--hide"));
        Assert.EndsWith("Nothing private was found.", Say(new SameWords(new OcrWord("Save", new PixelRect(2, 10, 12, 6))), OrganizationPolicy.None, "--hide"));
    }

    private sealed class Stubborn : ClickTrail.Core.Editing.ISessionEditor
    {
        public bool RemoveStep(RecordingSession session, int stepNumber) => false;
        public bool Redact(RecordingSession session, int stepNumber, IReadOnlyList<PixelRect> imageRects) => false;
        public bool EditImage(RecordingSession session, int stepNumber, ClickTrail.Core.Editing.ImageEdit edit) => throw new IOException("The picture is damaged.");
    }
    private ExportTool Tool(OrganizationPolicy? policy = null, List<string>? told = null) =>
        new(Saver(), new RecorderSettings(), policy ?? OrganizationPolicy.None, At("templates")) { Tell = told is null ? null : told.Add };

    [Fact]
    public void No_two_files_get_the_same_name()
    {
        var folder = At("out");
        Directory.CreateDirectory(folder);
        IReadOnlyList<string> Names(IReadOnlyList<(string, string)> guides, Func<string, bool>? taken, params ExportFormat[] forms) =>
            GuideSaver.Plan(guides, forms, folder, taken).Select(o => Path.GetRelativePath(folder, o.Output)).ToList();
        (string, string)[] two = { (At("a", "Order.ctrail"), "Order"), (At("b", "Order.ctrail"), "Order") };
        Assert.Equal(new[] { "Order.pdf", "Order.docx", "Order (2).pdf", "Order (2).docx" }, Names(two, null, ExportFormat.Pdf, ExportFormat.Docx, ExportFormat.Pdf));
        // Files that must stay are left alone.
        Assert.Equal(new[] { "Order (3).pdf", "Order (4).pdf" }, Names(two, p => Path.GetFileName(p) is "Order.pdf" or "Order (2).pdf", ExportFormat.Pdf));
        // Three kinds end with .zip, and two make a folder with the guide's name.
        var one = two[..1];
        var zips = Names(one, null, ExportFormat.HtmlZip, ExportFormat.MarkdownZip, ExportFormat.MhtmlZip);
        Assert.Equal(3, zips.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var folders = GuideSaver.Plan(one, new[] { ExportFormat.Markdown, ExportFormat.Wiki }, folder).Select(o => RecordingExporter.FolderTarget(o.Output, ExportFormats.Extension(o.Format)).Folder).ToList();
        Assert.Equal(2, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // A folder that is there is never written into.
        var plain = GuideSaver.Plan(one, new[] { ExportFormat.Markdown }, folder).Single().Output;
        Directory.CreateDirectory(RecordingExporter.FolderTarget(plain, ".md").Folder);
        Assert.NotEqual(plain, GuideSaver.Plan(one, new[] { ExportFormat.Markdown }, folder).Single().Output);
        // Signs that no file may have go; without a folder each file goes beside its guide.
        Assert.Equal("Orders_ new.pdf", Names(new[] { (At("x.ctrail"), "Orders: new") }, null, ExportFormat.Pdf).Single().Replace("-", "_", StringComparison.Ordinal));
        Assert.Equal(At("b", "Order.pdf"), GuideSaver.Plan(two[1..], new[] { ExportFormat.Pdf }, null).Single().Output);
    }

    [Fact]
    public async Task A_guide_is_saved_from_its_file_and_stays_as_it_is()
    {
        var guide = await Project(At("Order.ctrail"), "Open the page", "Choose Save");
        var before = await File.ReadAllBytesAsync(guide);
        var shares = new List<double>();
        foreach (var form in new[] { ExportFormat.Text, ExportFormat.Docx, ExportFormat.Pdf, ExportFormat.HtmlZip, ExportFormat.Markdown })
        {
            var order = GuideSaver.Plan(new[] { (guide, "Order") }, new[] { form }, At("out")).Single();
            Directory.CreateDirectory(At("out"));
            var (made, steps) = await Saver().SaveAsync(order, new RecorderSettings(), replace: false, progress: new Direct(shares.Add));
            Assert.Equal(2, steps);
            Assert.True(File.Exists(made.OutputPath), made.OutputPath);
        }
        Assert.Contains("Choose Save", await File.ReadAllTextAsync(At("out", "Order.txt")));
        Assert.True(shares.Count > 0 && shares.All(s => s is >= 0 and <= 1), string.Join(", ", shares));
        Assert.Equal(before, await File.ReadAllBytesAsync(guide));
        // What is there is only replaced when that was said.
        var text = new SaveOrder(guide, At("out", "Order.txt"), ExportFormat.Text);
        await Assert.ThrowsAnyAsync<Exception>(() => Saver().SaveAsync(text, new RecorderSettings(), replace: false));
        await Saver().SaveAsync(text, new RecorderSettings(), replace: true);
    }

    private sealed class Direct(Action<double> then) : IProgress<double> { public void Report(double value) => then(value); }

    [Fact]
    public async Task Private_places_are_told_by_kind_and_step_but_never_repeated()
    {
        var guide = await Project(At("Mail.ctrail"), "Open the page", "Write to kim.lee@example.com", "Then to kim.lee@example.com again");
        var order = new SaveOrder(guide, At("Mail.txt"), ExportFormat.Text);
        var said = (await Assert.ThrowsAsync<LookFirstException>(() => Saver().SaveAsync(order, new RecorderSettings(), true, check: true))).Message;
        Assert.Contains("places look private", said);
        Assert.Contains("steps 2 and 3", said);
        Assert.DoesNotContain("kim", said);
        Assert.False(File.Exists(order.Output));
        Assert.Equal(3, (await Saver().SaveAsync(order, new RecorderSettings(), true)).Steps);
        Assert.Contains("kim.lee", await File.ReadAllTextAsync(order.Output));
        // Nothing private: nothing to look at.
        var plain = await Project(At("Plain.ctrail"), "Open the page");
        Assert.Equal(1, (await Saver().SaveAsync(new SaveOrder(plain, At("Plain.txt"), ExportFormat.Text), new RecorderSettings(), true, check: true)).Steps);
    }

    [Fact]
    public async Task The_command_saves_one_guide_or_a_whole_folder_in_several_forms()
    {
        await Project(At("guides", "Order.ctrail"), "Open the page", "Choose Save");
        await Project(At("guides", "Invoice.ctrail"), "Open the list");
        await File.WriteAllTextAsync(At("guides", "notes.txt"), "no guide");
        var told = new List<string>();
        var (text, code) = Tool(told: told).Run([At("guides"), "--format", "docx, txt", "--folder", At("new", "out")]);
        Assert.True(code == 0, text);
        Assert.Contains("4 files saved.", text);
        Assert.Equal(new[] { "Invoice.docx", "Invoice.txt", "Order.docx", "Order.txt" }, Directory.GetFiles(At("new", "out")).Select(Path.GetFileName).Order());
        Assert.StartsWith("1 of 4: ", told[0]);
        Assert.Contains("Order.txt (2 steps).", text);
        Assert.Contains("Order.docx (2 steps, 2 screenshots).", text);

        // One that cannot be read stops no other; what is there stays unless --overwrite is given.
        await File.WriteAllTextAsync(At("guides", "Broken.ctrail"), "no project");
        File.Delete(At("new", "out", "Invoice.txt"));
        (text, code) = Tool().Run([Path.Combine(At("guides"), "*.ctrail"), "--format", "txt", "--folder", At("new", "out")]);
        Assert.Equal(2, code);
        Assert.Contains("1 of 3 files saved.", text);
        Assert.Contains("Not saved: " + At("new", "out", "Broken.txt"), text);
        Assert.Contains("--overwrite", text);
        Assert.True(File.Exists(At("new", "out", "Invoice.txt")));

        // One file, as ever: Markdown beside the guide, or where --out says.
        (text, code) = Tool().Run([At("guides", "Order.ctrail")]);
        Assert.True(code == 0, text);
        Assert.StartsWith("Saved " + At("guides"), text);
        (text, code) = Tool().Run([At("guides", "Order.ctrail"), "--format", "pdf", "--out", At("deep", "er", "mine.pdf")]);
        Assert.True(code == 0 && File.Exists(At("deep", "er", "mine.pdf")), text);
        Assert.Equal(2, Tool().Run([At("guides", "Order.ctrail"), "--format", "pdf", "--out", At("deep", "er", "mine.pdf")]).Code);
        Assert.Equal(0, Tool().Run([At("guides", "Order.ctrail"), "--format", "pdf", "--out", At("deep", "er", "mine.pdf"), "--overwrite"]).Code);
    }

    [Fact]
    public async Task The_command_says_what_is_wrong()
    {
        var guide = await Project(At("Order.ctrail"), "Write to kim.lee@example.com");
        await Project(At("Two.ctrail"), "Open the page");
        Directory.CreateDirectory(At("empty"));
        void Says(string part, int code, OrganizationPolicy? policy, params string[] args)
        {
            var (text, got) = Tool(policy).Run(args);
            Assert.Contains(part, text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(code, got);
        }
        Says("Name the project", 1, null);
        Says("Unknown option", 1, null, guide, "--fromat", "pdf");
        Says("Unknown format \"xyz\"", 1, null, guide, "--format", "pdf,xyz");
        Says("does not exist", 2, null, At("none.ctrail"));
        Says("does not exist", 2, null, At("none", "*.ctrail"));
        Says("no projects", 2, null, At("empty"));
        Says("--folder", 1, null, guide, At("Two.ctrail"), "--out", At("x.md"));
        Says("--folder", 1, null, guide, "--format", "pdf,docx", "--out", At("x.pdf"));
        Says("not both", 1, null, guide, "--folder", At("y"), "--out", At("x.md"));
        Says("equals", 1, null, guide, "--format", "wiki", "--wiki", "other");
        Says("template", 1, null, guide, "--format", "pdf", "--template", "No such look");
        Says("does not allow", 2, new OrganizationPolicy { AllowedFormats = new[] { "docx" } }, guide, "--format", "docx,pdf");
        // An organisation that wants guides checked gets them checked, also from here.
        var rule = new OrganizationPolicy { CheckBeforeSaving = true };
        Says("private", 2, rule, guide, "--format", "txt");
        Says("open the project", 2, rule, guide, "--format", "txt");
        Assert.False(File.Exists(At("Order.txt")));
        Assert.Equal(0, Tool(rule).Run([At("Two.ctrail"), "--format", "txt"]).Code);
        Assert.Equal(0, Tool().Run([guide, "--format", "txt"]).Code);
    }
}
