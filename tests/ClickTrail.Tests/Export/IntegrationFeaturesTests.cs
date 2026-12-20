using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Statistics, comparing recordings, Markdown for documentation sites, after-save actions and e-mail.</summary>
public sealed class IntegrationFeaturesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static RecordedStep Step(int n, ActionKind kind, string target, string app, double seconds, string? keys = null) => new()
    {
        Number = n, Action = kind, TargetName = target, ApplicationName = app, Elapsed = TimeSpan.FromSeconds(seconds), KeyChord = keys,
        Description = $"User clicked {target}", ScreenshotStatus = ScreenshotStatus.Disabled,
    };

    private static RecordingSession Guide(params RecordedStep[] steps)
    {
        var s = new RecordingSession { StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddSeconds(60), Title = "Pay an invoice" };
        s.Steps.AddRange(steps);
        return s;
    }

    [Fact]
    public void Statistics_show_duration_time_per_step_and_programs()
    {
        var g = Guide(Step(1, ActionKind.LeftClick, "Invoices", "Accounts", 0), Step(2, ActionKind.DoubleClick, "INV-7", "Accounts", 10),
            Step(3, ActionKind.KeyPress, "", "Mail", 40, "Ctrl+Enter"));
        g.Steps.Add(new RecordedStep { Number = 4, Action = ActionKind.Note, Description = "Done" });
        var stats = GuideStats.Of(g);
        Assert.Equal(3, stats.Steps);
        Assert.Equal(1, stats.Notes);
        Assert.Equal(TimeSpan.FromSeconds(60), stats.Duration);
        Assert.Equal(TimeSpan.FromSeconds(20), stats.AverageStep);
        Assert.Equal(2, stats.LongestStepNumber); // 30 s from step 2 to step 3
        Assert.Equal(("Accounts", 2, TimeSpan.FromSeconds(40)), stats.Programs[0]);
        var report = stats.Report();
        Assert.Contains("3 steps and 1 note in 1 min 0 s", report);
        Assert.Contains("Mail: 1 step, 20 s", report);
    }

    [Fact]
    public void Comparing_finds_changed_added_and_removed_steps()
    {
        var before = Guide(Step(1, ActionKind.LeftClick, "Invoices", "Accounts", 0), Step(2, ActionKind.LeftClick, "Approve", "Accounts", 5),
            Step(3, ActionKind.LeftClick, "Print", "Accounts", 9), Step(4, ActionKind.KeyPress, "", "Accounts", 12, "Ctrl+S"));
        var after = Guide(Step(1, ActionKind.LeftClick, "Invoices", "Accounts", 0), Step(2, ActionKind.LeftClick, "Approve and send", "Accounts", 5),
            Step(3, ActionKind.KeyPress, "", "Accounts", 9, "Ctrl+S"), Step(4, ActionKind.LeftClick, "Close", "Accounts", 12));
        var changes = GuideCompare.Compare(before, after);
        Assert.Equal(new[] { GuideCompare.ChangeKind.Same, GuideCompare.ChangeKind.Changed, GuideCompare.ChangeKind.Removed,
            GuideCompare.ChangeKind.Same, GuideCompare.ChangeKind.Added }, changes.Select(c => c.Kind));
        var report = GuideCompare.Report(before, after);
        Assert.Contains("1 changed, 1 added, 1 removed", report);
        Assert.Contains("~ 2. Click “Approve and send”   (was: Click “Approve”)", report);
        Assert.Contains("- Click “Print”   (was step 3, no longer done)", report);
        Assert.Equal("Comparing \"Pay an invoice\" (4 steps) with \"Pay an invoice\" (4 steps).\nThe steps are the same.", GuideCompare.Report(before, before));
    }

    [Fact]
    public void Markdown_for_documentation_sites_has_front_matter_and_note_styles()
    {
        var g = Guide(Step(1, ActionKind.LeftClick, "Invoices", "Accounts", 0));
        g.Author = "Finance \"team\"";
        g.Steps.Add(new RecordedStep { Number = 2, Action = ActionKind.Note, Description = "Check the total.\nThen approve." });
        var plain = MarkdownDocumentWriter.Write(g, new HashSet<int>());
        Assert.StartsWith("# Pay an invoice", plain);
        Assert.Contains("> **Note:** Check the total.", plain);

        var site = MarkdownDocumentWriter.Write(g, new HashSet<int>(), null, new MarkdownOptions { FrontMatter = true, Notes = MarkdownNotes.Alert });
        Assert.StartsWith("---\ntitle: \"Pay an invoice\"\nauthor: \"Finance \\\"team\\\"\"\ndate: 2026-01-15\nsteps: 2\ngenerator: ClickTrail\n---\n\n# Pay an invoice", site);
        Assert.Contains("> [!NOTE]\n> Check the total.\n> Then approve.", site);
        var admonition = MarkdownDocumentWriter.Write(g, new HashSet<int>(), null, new MarkdownOptions { Notes = MarkdownNotes.Admonition });
        Assert.Contains("!!! note\n\n    Check the total.\n    Then approve.", admonition);
    }

    [Theory]
    [InlineData("powershell -File C:\\s\\publish.ps1 {file}", "powershell", "-File C:\\s\\publish.ps1 \"C:\\out\\Guide.pdf\"")]
    [InlineData("\"C:\\Program Files\\Tool\\tool.exe\" --upload \"{file}\" --wiki", "C:\\Program Files\\Tool\\tool.exe", "--upload \"C:\\out\\Guide.pdf\" --wiki")]
    [InlineData("notify.exe", "notify.exe", "\"C:\\out\\Guide.pdf\"")]
    public void After_save_commands_get_the_saved_file(string command, string program, string arguments) =>
        Assert.Equal((program, arguments), RecorderViewModel.AfterSaveCommandLine(command, "C:\\out\\Guide.pdf"));

    [Fact]
    public async Task Saving_copies_to_the_chosen_folder_runs_the_command_and_email_attaches_the_file()
    {
        var shell = new NullShell();
        var settings = new InMemorySettingsService();
        var copyTo = Path.Combine(_dir.Path, "Shared");
        Assert.Empty(settings.TryUpdate(new RecorderSettings { AfterSaveCopyFolder = copyTo, AfterSaveCommand = "notify.exe --done {file}" }));
        var saved = Path.Combine(_dir.Path, "Guide.pdf");
        var files = new FakeFiles { Choice = new SaveChoice(saved, ExportFormat.Pdf, false) };
        var exporter = new WritingExporter();
        var messages = new FakeMessages();
        var vm = new RecorderViewModel(new FakeRecordingService(), settings, exporter, new FileRecordingStore(Path.Combine(_dir.Path, "store")), new FakeCapture(),
            new FakeCommentUi(), messages, files, new FakeDialogs(), shell, new FakeClock(), new FakeOverlay(), new FakeEditor());
        await vm.StartAsync();
        await vm.StopAsync();

        Assert.False(await vm.EmailAsync());                      // nothing saved yet
        Assert.Empty(shell.Mails);
        Assert.True(await vm.SaveAsync());
        Assert.True(File.Exists(Path.Combine(copyTo, "Guide.pdf")));
        Assert.Equal(("notify.exe", $"--done \"{saved}\""), Assert.Single(shell.Runs));
        Assert.True(await vm.EmailAsync());
        Assert.Equal(saved, Assert.Single(shell.Mails).Attachment);

        // While the mail program's message is open, ClickTrail is not waiting on it: only E-mail is greyed out.
        shell.MailWindow = new TaskCompletionSource<bool>();
        var open = vm.EmailAsync();
        Assert.False(open.IsCompleted);
        Assert.False(vm.EmailCommand.CanExecute());
        Assert.True(vm.CopyGuideCommand.CanExecute());
        Assert.False(await vm.EmailAsync());            // a second message is not stacked on the first
        shell.MailWindow.SetResult(true);
        Assert.True(await open);
        Assert.True(vm.EmailCommand.CanExecute());
        Assert.Equal(2, shell.Mails.Count);

        // Help that cannot open says where the guide is, instead of doing nothing.
        shell.HelpWorks = false;
        vm.HelpCommand.Execute();
        Assert.Contains(messages.Errors, e => e.Contains("ClickTrailHelp.html", StringComparison.Ordinal));

        bool reported = false;
        vm.ReportRequested += (_, r) => reported = r.Title == "Guide statistics";
        vm.StatisticsCommand.Execute();
        Assert.True(reported);
    }

    /// <summary>An exporter that writes a small file, so after-save actions have something to copy.</summary>
    private sealed class WritingExporter : IExportService
    {
        public Task<ExportResult> ExportAsync(ExportRequest request, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            File.WriteAllText(request.DestinationPath, "%PDF-1.7");
            return Task.FromResult(new ExportResult(request.DestinationPath, 0, 0));
        }
    }

    [Fact]
    public async Task Compare_reads_a_saved_project_and_reports()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "src"));
        var older = Guide(Step(1, ActionKind.LeftClick, "Invoices", "Accounts", 0), Step(2, ActionKind.LeftClick, "Print", "Accounts", 4));
        older.Id = Guid.NewGuid();
        store.Create(older);
        store.Save(older);
        var project = (await new RecordingExporter(store).ExportAsync(new ExportRequest(older, Path.Combine(_dir.Path, "old.ctrail"), ExportFormat.Project))).OutputPath;

        var rec = new FakeRecordingService();
        var vm = new RecorderViewModel(rec, new InMemorySettingsService(), new FakeExporter(), new FileRecordingStore(Path.Combine(_dir.Path, "s2")), new FakeCapture(),
            new FakeCommentUi(), new FakeMessages(), new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor());
        await vm.StartAsync();
        await vm.StopAsync();
        var report = await vm.CompareWithAsync(project);
        Assert.NotNull(report);
        Assert.Contains("removed", report);
    }
}
