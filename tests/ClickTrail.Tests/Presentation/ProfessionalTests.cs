using System.IO.Compression;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Setup;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Microsoft.Win32;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Launch options, organisation policy, diagnostics, program versions, file association and edit recovery.</summary>
public sealed class ProfessionalTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _keyRoot = @"Software\ClickTrailTests\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_keyRoot, throwOnMissingSubKey: false);
        _dir.Dispose();
    }

    [Fact]
    public void Launch_options_of_the_old_recorder_and_project_files_are_understood()
    {
        var a = InstanceArguments.Parse(new[] { "/start", "/sc", "0", "/maxsc", "50", "/gui", "0" });
        Assert.True(a.Start);
        Assert.False(a.ScreenCapture);
        Assert.Equal(50, a.MaxScreenshots);
        Assert.False(a.ShowWindow);
        Assert.Empty(a.Problems);

        var stop = InstanceArguments.Parse(new[] { "/stop", "/output", @"C:\out\steps.zip" });
        Assert.True(stop.Stop);
        Assert.Equal(@"C:\out\steps.zip", stop.Output);

        var open = InstanceArguments.Parse(new[] { @"C:\guides\Report.ctrail" });
        Assert.Equal(@"C:\guides\Report.ctrail", open.OpenFile);
        Assert.True(InstanceArguments.Parse(Array.Empty<string>()).IsEmpty);

        // The video editor: by itself, with a composition or a script, and beside other options.
        var edit = InstanceArguments.Parse(new[] { "/edit" });
        Assert.True(edit is { Edit: true, EditFile: null, EditsOnly: true, IsEmpty: false });
        edit = InstanceArguments.Parse(new[] { "/edit", @"C:\videos\Loops.video.json" });
        Assert.True(edit is { Edit: true, EditFile: @"C:\videos\Loops.video.json", EditsOnly: true });
        Assert.Empty(edit.Problems);
        edit = InstanceArguments.Parse(new[] { "/edit", "/start" });
        Assert.True(edit is { Edit: true, EditFile: null, Start: true, EditsOnly: false });
        Assert.Contains("Loops.mp4", Assert.Single(InstanceArguments.Parse(new[] { "/edit", @"C:\videos\Loops.mp4" }).Problems), StringComparison.Ordinal);

        var bad = InstanceArguments.Parse(new[] { "/maxsc", "5000", "/sc", "maybe", "/frobnicate", "/output", "x.md", "notes.txt" });
        Assert.Equal(5, bad.Problems.Count); // maxsc, sc, unknown option, output without stop, unknown file
    }

    private (RecorderViewModel Vm, FakeRecordingService Rec, FakeExporter Exporter, FakeMessages Messages, InMemorySettingsService Settings) Vm(OrganizationPolicy? policy = null)
    {
        var rec = new FakeRecordingService();
        var exporter = new FakeExporter();
        var messages = new FakeMessages();
        var settings = new InMemorySettingsService();
        var vm = new RecorderViewModel(rec, settings, exporter, new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), messages,
            new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), policy: policy);
        return (vm, rec, exporter, messages, settings);
    }

    [Fact]
    public async Task Start_and_stop_with_output_record_and_save_without_dialogs()
    {
        var (vm, rec, exporter, _, settings) = Vm();
        bool? shown = null;
        vm.WindowVisibilityRequested += (_, s) => shown = s;

        await vm.HandleArgumentsAsync(InstanceArguments.Parse(new[] { "/start", "/sc", "0", "/maxsc", "40", "/gui", "0" }));
        Assert.Equal(RecorderState.Recording, vm.State);
        Assert.False(settings.Current.EnableScreenCapture);
        Assert.Equal(40, settings.Current.RecentScreenCaptureCount);
        Assert.False(shown);

        bool exited = false;
        vm.ExitRequested += (_, _) => exited = true;
        var output = Path.Combine(_dir.Path, "steps.zip");
        File.WriteAllText(output, "old");
        await vm.HandleArgumentsAsync(InstanceArguments.Parse(new[] { "/stop", "/output", output }));
        var request = Assert.Single(exporter.Requests);
        Assert.Equal(ExportFormat.MhtmlZip, request.Format); // .zip is the web archive, as in the old recorder
        Assert.Equal(output, request.DestinationPath);
        Assert.True(request.OverwriteConfirmed);
        Assert.Equal(1, rec.Stops);
        Assert.True(exited); // hidden and saved: closes like the old recorder
    }

    [Fact]
    public void Policy_enforces_rules_on_top_of_the_users_settings()
    {
        var policy = new OrganizationPolicy
        {
            CheckBeforeSaving = true, HidePasswordFields = true, CustomTerms = new[] { "Project Falcon" }, FindAccountNames = false, HideWithoutAsking = true,
            AllowedFormats = new[] { "pdf", "md" }, MaxScreenshots = 10, GlobalHotkeys = false,
        };
        var inner = new InMemorySettingsService();
        var service = new PolicySettingsService(inner, policy);
        Assert.Empty(service.TryUpdate(new RecorderSettings
        {
            RecentScreenCaptureCount = 500,
            Privacy = new PrivacyOptions { CheckBeforeSaving = false, CustomTerms = new[] { "mine" } },
        }));
        var s = service.Current;
        Assert.True(s.Privacy.CheckBeforeSaving);
        Assert.Equal((false, true), (s.Privacy.FindAccountNames, s.Privacy.HideWithoutAsking));
        Assert.Equal((true, false), (inner.Current.Privacy!.FindAccountNames, inner.Current.Privacy.HideWithoutAsking));   // as the user had them
        Assert.Contains(policy.Describe(), d => d.Contains("without asking", StringComparison.Ordinal));
        Assert.Equal(new[] { "Project Falcon", "mine" }, s.Privacy.CustomTerms);   // the rule's words first, never pushed out
        // The user's own file keeps only what is theirs, so nothing stays behind when the rules are lifted.
        Assert.Equal(new[] { "mine" }, inner.Current.Privacy!.CustomTerms);
        Assert.Equal(10, s.RecentScreenCaptureCount);
        Assert.False(s.Recording.GlobalHotkeys);
        Assert.True(policy.AllowsFormat("PDF"));
        Assert.False(policy.AllowsFormat("docx"));
        Assert.True(OrganizationPolicy.None.AllowsFormat("docx"));
        Assert.Contains(policy.Describe(), d => d.Contains("pdf, md"));
        Assert.Same(OrganizationPolicy.None.Enforce(s), s);
    }

    [Fact]
    public void Policy_is_read_from_the_registry_with_machine_rules_first()
    {
        var path = _keyRoot + @"\Policies\ClickTrail";
        using (var user = Registry.CurrentUser.CreateSubKey(path))
        {
            user.SetValue("CheckBeforeSaving", 1, RegistryValueKind.DWord);
            user.SetValue("AllowedFormats", "PDF; md");
            user.SetValue("CustomTerms", new[] { "Falcon", " ", "CUST-1" }, RegistryValueKind.MultiString);
            user.SetValue("DisableAiFeatures", 1, RegistryValueKind.DWord);
            user.SetValue("HideWithoutAsking", 1, RegistryValueKind.DWord);
            user.SetValue("FindAccountNames", 0, RegistryValueKind.DWord);
            user.SetValue("MaxScreenshots", 5000, RegistryValueKind.DWord); // out of range: ignored
        }
        var p = PolicyReader.Read(Registry.CurrentUser, Registry.CurrentUser, path);
        Assert.True(p.CheckBeforeSaving);
        Assert.Equal(new[] { "pdf", "md" }, p.AllowedFormats);
        Assert.Equal(new[] { "Falcon", "CUST-1" }, p.CustomTerms);
        Assert.True(p.DisableAiFeatures);
        Assert.Equal((true, false), (p.HideWithoutAsking, p.FindAccountNames));
        Assert.Equal(0, p.MaxScreenshots);
        Assert.False(PolicyReader.Read(Registry.CurrentUser, Registry.CurrentUser, _keyRoot + @"\Missing").IsManaged);
    }

    [Fact]
    public async Task Policy_blocks_disallowed_save_types_and_ai_features()
    {
        var (vm, _, exporter, messages, _) = Vm(new OrganizationPolicy { AllowedFormats = new[] { "pdf" }, DisableAiFeatures = true });
        await vm.StartAsync();
        await vm.StopAsync();
        Assert.False(vm.CopyForAiCommand.CanExecute(PromptPacksFirst()));
        Assert.False(await vm.SaveToAsync(Path.Combine(_dir.Path, "a.docx")));
        Assert.Contains("does not allow", Assert.Single(messages.Errors));
        Assert.Empty(exporter.Requests);
        Assert.True(await vm.SaveToAsync(Path.Combine(_dir.Path, "a.pdf")));
        Assert.False(await vm.SaveToAsync(Path.Combine(_dir.Path, "a.xyz")));
    }

    private static object PromptPacksFirst() => ClickTrail.Export.Ai.PromptPacks.All[0];

    [Fact]
    public async Task A_new_version_is_told_and_its_page_opened_only_on_yes()
    {
        var (vm, _, _, messages, _) = Vm();
        var shell = new PageShell();
        var own = new RecorderViewModel(new FakeRecordingService(), new InMemorySettingsService(), new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), messages,
            new FakeFiles(), new FakeDialogs(), shell, new FakeClock(), new FakeOverlay(), new FakeEditor()) { OwnVersion = new Version(2, 0, 2, 0) };
        int asked = 0;
        var page = ClickTrail.Core.Updates.UpdateCheck.Home + "/releases/tag/v2.1.0";
        own.NewestVersion = _ => { asked++; return Task.FromResult(new ClickTrail.Core.Updates.PublishedVersion(new Version(2, 1, 0), new[] { "Videos are made faster." }, page, null)); };
        Assert.Equal(0, asked);   // never by itself

        messages.YesNoAnswer = false;
        await own.CheckForUpdateAsync();
        Assert.Equal((1, 0), (asked, shell.Pages.Count));
        string question = Assert.Single(messages.Questions);
        Assert.Contains("ClickTrail 2.1.0 is out. You have 2.0.2.", question);
        Assert.Contains("• Videos are made faster.", question);
        messages.YesNoAnswer = true;
        await own.CheckForUpdateAsync();
        Assert.Equal(new[] { page }, shell.Pages);

        own.OwnVersion = new Version(2, 1, 0, 0);
        await own.CheckForUpdateAsync();
        Assert.Contains("newest version of ClickTrail, 2.1.0", Assert.Single(messages.Told));
        own.NewestVersion = _ => throw new ClickTrail.Core.Updates.UpdateCheckException("The page of versions could not be reached.");
        await own.CheckForUpdateAsync();
        Assert.Contains("could not be reached", Assert.Single(messages.Errors));
        Assert.True(own.CheckForUpdateCommand.CanExecute());

        // An organisation that installs the versions itself turns it off.
        var (managed, _, _, _, _) = Vm(new OrganizationPolicy { DisableUpdateCheck = true });
        managed.NewestVersion = _ => throw new InvalidOperationException("asked");
        Assert.False(managed.CheckForUpdateCommand.CanExecute());
        await managed.CheckForUpdateAsync();
        Assert.NotNull(vm);
    }

    private sealed class PageShell : IShellService
    {
        public List<string> Pages { get; } = new();
        public bool OpenHelp() => true;
        public bool OpenWebPage(string url) { Pages.Add(url); return true; }
    }

    [Fact]
    public void Diagnostics_hold_versions_and_settings_but_nothing_personal()
    {
        var logs = Path.Combine(_dir.Path, "Logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "errors.log"), "2026-01-01 Save: System.IO.IOException 80070020\n");
        var settings = new RecorderSettings
        {
            OutputLocation = @"C:\Users\Someone\Secret Folder\Guide.pdf",
            Privacy = new PrivacyOptions { CustomTerms = new[] { "Project Falcon" } },
            Recording = new RecordingOptions { Scope = RecordScope.OneApp, ScopeApp = "payroll", IgnoredApps = new[] { "vault" } },
        };
        var zipPath = Path.Combine(_dir.Path, "diag.zip");
        Diagnostics.Write(zipPath, new Dictionary<string, string> { ["App version"] = "2.0.0" }, settings, logs, Path.Combine(_dir.Path, "Sessions"));

        using var zip = ZipFile.OpenRead(zipPath);
        var all = string.Concat(zip.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        Assert.Contains("App version: 2.0.0", all);
        Assert.Contains("IOException", all);
        Assert.Contains("\"customTerms\": 1", all);
        foreach (var secret in new[] { "Someone", "Secret Folder", "Falcon", "payroll", "vault" }) Assert.DoesNotContain(secret, all);
    }

    [Fact]
    public async Task Bug_report_mode_records_the_program_version()
    {
        var input = new FakeInputService();
        var windows = new FakeWindows { Context = new WindowContext("Editor", "editor.exe", "Example Editor", "12.4.1") };
        var settings = new InMemorySettingsService();
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Recording = new RecordingOptions { ProgramVersions = true } }));
        var service = new RecordingService(input, windows, new FakeInspector(), new FakeCapture(), new FakeEncoder(), new FileRecordingStore(_dir.Path), settings, new FakeClock());
        try
        {
            await service.StartAsync();
            input.Current.RightClick();
            var session = await service.StopAsync();
            var step = Assert.Single(session.Steps);
            Assert.Equal("12.4.1", step.ProgramVersion);
            Assert.Contains(ClickTrail.Core.Text.StepDetails.For(step, session.StartedAt), d => d.Label == "Version" && d.Value == "12.4.1");
        }
        finally
        {
            await service.ShutdownAsync();
        }
    }

    [Fact]
    public void Setup_registers_and_removes_the_project_file_type()
    {
        var classes = _keyRoot + @"\Classes";
        var env = new InstallEnvironment(Path.Combine(_dir.Path, "Programs", "ClickTrail"), Path.Combine(_dir.Path, "Start"), Path.Combine(_dir.Path, "Desk"),
            _keyRoot + @"\Uninstall", _keyRoot + @"\Install", Path.Combine(_dir.Path, "Data"), classes);
        var core = new InstallerCore(env);
        var payload = new MemoryStream();
        using (var zip = new ZipArchive(payload, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry(InstallEnvironment.AppExe).Open())) w.Write("exe");
            using (var w = new StreamWriter(zip.CreateEntry(InstallEnvironment.UninstallerExe).Open())) w.Write("un");
        }
        payload.Position = 0;
        core.Install(payload, "2.0.0", new InstallOptions(DesktopShortcut: false, StartMenuShortcut: false));

        using (var ext = Registry.CurrentUser.OpenSubKey(classes + @"\.ctrail"))
            Assert.Equal(InstallEnvironment.ProgId, ext!.GetValue(""));
        using (var cmd = Registry.CurrentUser.OpenSubKey(classes + @"\ClickTrail.Project\shell\open\command"))
            Assert.Equal($"\"{Path.Combine(env.InstallDir, InstallEnvironment.AppExe)}\" \"%1\"", cmd!.GetValue(""));

        core.Uninstall(removeUserData: false);
        Assert.Null(Registry.CurrentUser.OpenSubKey(classes + @"\.ctrail"));
        Assert.Null(Registry.CurrentUser.OpenSubKey(classes + @"\ClickTrail.Project"));
    }

    [Fact]
    public void Edits_in_the_review_survive_an_unexpected_exit()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        store.Save(session);
        var review = new ReviewEditor(store);
        Assert.True(review.EditStep(session, 1, "Open the File menu", "edited"));
        Assert.True(review.MoveStep(session, 3, 1));

        // A new process: the store on disk is all that is left.
        var reopened = new FileRecordingStore(Path.Combine(_dir.Path, "store")).Load(session.Id)!;
        Assert.False(reopened.IsSaved); // so the next start offers it for recovery
        Assert.Equal("Open the File menu", reopened.Steps[1].Description);
        Assert.Equal(ActionKind.KeyPress, reopened.Steps[0].Action);
    }
}
