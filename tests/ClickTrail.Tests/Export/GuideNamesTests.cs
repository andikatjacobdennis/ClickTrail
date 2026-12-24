using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Names for shortcuts and controls, put into a saved guide from the command line.</summary>
[Collection("Guide commands")]
public sealed class GuideNamesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private async Task<string> ProjectAsync()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero), Title = "Book an order" };
        store.Create(session);
        foreach (var (action, keys, target) in new[] { (ActionKind.LeftClick, (string?)null, "Text1"), (ActionKind.KeyPress, "F6", null), (ActionKind.KeyPress, "Ctrl+S", null), (ActionKind.LeftClick, null, "Print") })
        {
            var step = new RecordedStep
            {
                Number = session.Steps.Count + 1, Action = action, KeyChord = keys, TargetName = target, ProcessName = "orders", ApplicationName = "Order Desk",
                ScreenshotStatus = ScreenshotStatus.NotApplicable,
            };
            step.Description = StepText.Describe(step);
            session.Steps.Add(step);
        }
        store.Save(session);
        var path = Path.Combine(_dir.Path, "order.ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        return path;
    }

    private static string[] Steps(string project)
    {
        using var doc = ProjectFile.Open(project);
        return doc.Session.Steps.Select(s => s.Description).ToArray();
    }

    [Fact]
    public async Task A_saved_guide_gets_the_names_as_a_project_of_its_own()
    {
        var (project, made, file) = (await ProjectAsync(), Path.Combine(_dir.Path, "named.ctrail"), Path.Combine(_dir.Path, "orders.names.json"));
        var before = Steps(project);
        var tools = new GuideTools();
        // Without names of one's own, only well-known shortcuts.
        var said = tools.Run(new[] { "names", project, "--out", made });
        Assert.Equal(0, said.Code);
        Assert.Contains("3. User pressed Ctrl+S in Order Desk\n   → User pressed Ctrl+S to save in Order Desk", said.Text);
        Assert.Equal("User pressed F6 in Order Desk", Steps(made)[1]);

        NamingProfiles.Write(new NamingProfile { Name = "Order Desk", Programs = new[] { "orders" }, Shortcuts = new Dictionary<string, string> { ["F6"] = "book the order" }, Controls = new Dictionary<string, string> { ["Text1"] = "Customer number" } }, file);
        said = tools.Run(new[] { "names", project, "--out", made });
        Assert.Equal(2, said.Code); // what is there stays
        said = tools.Run(new[] { "names", project, "--names", file, "--out", made, "--overwrite" });
        Assert.Equal(0, said.Code);
        Assert.Equal(new[] { "User left-clicked “Customer number” in Order Desk", "User pressed F6 to book the order in Order Desk", "User pressed Ctrl+S to save in Order Desk", "User left-clicked “Print” in Order Desk" }, Steps(made));
        Assert.Equal(before, Steps(project));

        // The names that are kept in ClickTrail.
        var kept = NamingProfiles.Read(file);
        said = new GuideTools { Names = () => new StepNaming(new[] { kept }) }.Run(new[] { "names", project, "--out", made, "--overwrite" });
        Assert.Contains("book the order", said.Text);
        // Once named, there is nothing more to do.
        said = tools.Run(new[] { "names", made, "--names", file, "--out", Path.Combine(_dir.Path, "again.ctrail") });
        Assert.StartsWith("No step has", said.Text);

        said = tools.Run(new[] { "names", project, "--names", Path.Combine(_dir.Path, "none.names.json"), "--out", made, "--overwrite" });
        Assert.Equal((2, true), (said.Code, said.Text.Contains("does not exist", StringComparison.Ordinal)));
        File.WriteAllText(file, "{}");
        said = tools.Run(new[] { "names", project, "--names", file, "--out", made, "--overwrite" });
        Assert.Equal(2, said.Code);
        Assert.Contains("names", said.Text);
    }
}
