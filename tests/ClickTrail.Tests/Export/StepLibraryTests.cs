using System.IO;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Steps kept once and put into other guides.</summary>
[Collection("Guide commands")]
public sealed class StepLibraryTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string Library => Path.Combine(_dir.Path, "library");

    public void Dispose() => _dir.Dispose();

    /// <summary>A recording with a picture of its own for every step but the notes; the picture's width tells which it is.</summary>
    internal static RecordingSession Recording(FileRecordingStore store, int width, params string[] steps)
    {
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero), Title = steps[0] };
        store.Create(session);
        for (int i = 0; i < steps.Length; i++)
        {
            bool note = steps[i].StartsWith("Note: ", StringComparison.Ordinal);
            var step = new RecordedStep
            {
                Number = i + 1, Action = note ? ActionKind.Note : ActionKind.LeftClick, Description = note ? steps[i][6..] : steps[i], ApplicationName = "Example Editor", TargetName = "Name " + (i + 1),
                Timestamp = session.StartedAt.AddSeconds(10 * i), Elapsed = TimeSpan.FromSeconds(10 * i), ScreenshotStatus = note ? ScreenshotStatus.NotApplicable : ScreenshotStatus.Captured,
            };
            if (!note)
            {
                using var target = store.CreateScreenshot(session.Id, i + 1, out var rel);
                using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, width + i, 40));
                new WicPngEncoder().EncodePng(frame, target);
                step.ScreenshotFile = rel;
            }
            session.Steps.Add(step);
        }
        store.Save(session);
        return session;
    }

    private async Task<string> Project(string name, int width, params string[] steps)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var session = Recording(store, width, steps);
        var path = Path.Combine(_dir.Path, name + ".ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        return path;
    }

    [Theory]
    [InlineData("3", "3")]
    [InlineData("2-5", "2,3,4,5")]
    [InlineData("1, 4–6", "1,4,5,6")]
    [InlineData("5-4;1,1", "1,4,5")]
    public void Step_numbers_are_read_as_people_write_them(string text, string numbers)
    {
        Assert.True(StepNumbers.TryParse(text, 6, out var read, out _));
        Assert.Equal(numbers, string.Join(",", read));
    }

    [Theory]
    [InlineData("", "Write which steps")]
    [InlineData("two", "is not a step number")]
    [InlineData("1-2-3", "is not a step number")]
    [InlineData("0", "the steps 1 to 6")]
    [InlineData("4-7", "the steps 1 to 6")]
    [InlineData("99999999999", "is not a step number")]
    public void Wrong_step_numbers_say_why(string text, string says)
    {
        Assert.False(StepNumbers.TryParse(text, 6, out var read, out var problem));
        Assert.Contains(says, problem, StringComparison.Ordinal);
        Assert.Empty(read);
    }

    [Fact]
    public async Task Steps_are_kept_and_put_into_another_guide()
    {
        var first = await Project("first", 100, "Open the page", "Click “Sign in”", "Note: Use your work account", "Type your name", "Save the report");
        var second = await Project("second", 200, "Start the program", "Close the program");
        var tools = new GuideTools { Library = () => Library };
        Assert.Contains("Nothing is kept", tools.Run(new[] { "library" }).Text, StringComparison.Ordinal);

        var said = tools.Run(new[] { "keep", first, "--steps", "2-4", "--name", "Sign in / out" });
        Assert.Equal(0, said.Code);
        Assert.Contains("3 steps, 2 pictures", said.Text, StringComparison.Ordinal);
        Assert.Contains("Sign in / out (3 steps, 2 pictures) Click “Sign in”", tools.Run(new[] { "library" }).Text, StringComparison.Ordinal);
        // Not replaced unless asked.
        said = tools.Run(new[] { "keep", first, "--steps", "2", "--name", "sign in / out" });
        Assert.Equal(2, said.Code);
        Assert.Contains("--overwrite", said.Text, StringComparison.Ordinal);

        var made = Path.Combine(_dir.Path, "made.ctrail");
        said = tools.Run(new[] { "insert", second, "sign in / out", "--after", "1", "--out", made });
        Assert.Equal(0, said.Code);
        Assert.Contains("Put in 3 steps", said.Text, StringComparison.Ordinal);
        using (var doc = ProjectFile.Open(made))
        {
            var s = doc.Session;
            Assert.Equal(new[] { "Start the program", "Click “Sign in”", "Use your work account", "Type your name", "Close the program" }, s.Steps.Select(x => x.Description));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, s.Steps.Select(x => x.Number));
            // Each with its own picture, and in the order of time.
            Assert.Equal(new int?[] { 200, 101, null, 103, 201 }, s.Steps.Select(x => doc.ScreenshotSize(x.Number)?.Width));
            Assert.Equal(s.Steps.Select(x => x.Timestamp).Order(), s.Steps.Select(x => x.Timestamp));
            Assert.Equal(ActionKind.Note, s.Steps[2].Action);
            Assert.Equal("Start the program", s.Title);
        }
        // At the start, and at the end; a whole guide can be put in as well.
        said = tools.Run(new[] { "insert", second, first, "--after", "0", "--out", made, "--overwrite" });
        Assert.Contains("Put in 5 steps", said.Text, StringComparison.Ordinal);
        using (var doc = ProjectFile.Open(made)) Assert.Equal(("Open the page", "Close the program", 7), (doc.Session.Steps[0].Description, doc.Session.Steps[^1].Description, doc.Session.Steps.Count));
        Assert.Equal(0, tools.Run(new[] { "insert", second, "Sign in / out", "--out", made, "--overwrite" }).Code);
        using (var doc = ProjectFile.Open(made)) Assert.Equal("Type your name", doc.Session.Steps[^1].Description);
        Assert.Empty(Directory.EnumerateDirectories(Path.GetTempPath(), "ClickTrail-guide-*"));
    }

    [Fact]
    public async Task The_commands_say_what_is_missing()
    {
        var project = await Project("guide", 100, "One", "Two");
        var other = Path.Combine(_dir.Path, "x.ctrail");
        var tools = new GuideTools();
        foreach (var (args, says, code) in new (string[], string, int)[]
                 {
                     (new[] { "keep", project }, "--steps 2-5", 1),
                     (new[] { "keep", project, "--steps", "1" }, "Give them a name", 1),
                     (new[] { "keep", project, "--steps", "3", "--name", "A" }, "the steps 1 to 2", 1),
                     (new[] { "insert", project, "--out", other }, "Say what to put in", 1),
                     (new[] { "insert", project, "A", "--out", other }, "Nothing is kept", 2),
                     (new[] { "insert", project, project, "--out", other, "--after", "x" }, "number of a step", 1),
                     (new[] { "insert", project, project, "--out", other, "--after", "3" }, "The guide has 2 steps", 2),
                 })
        {
            var said = tools.Run(args.Concat(new[] { "--library", Library }).ToArray());
            Assert.Contains(says, said.Text, StringComparison.Ordinal);
            Assert.Equal(code, said.Code);
        }
        Assert.False(File.Exists(other));
        Assert.False(Directory.Exists(Library));
        Assert.Contains("organisation", new GuideTools { Allows = _ => false }.Run(new[] { "keep", project, "--steps", "1", "--name", "A", "--library", Library }).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Steps_left_out_of_the_guide_are_not_kept_and_a_file_with_a_new_name_goes_by_it()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var session = Recording(store, 60, "One", "Two", "Three");
        session.Steps[1].ExcludeFromExport = true;
        var library = new StepLibrary(Library);
        string? Picture(RecordedStep s) => store.ResolveScreenshot(session.Id, s.ScreenshotFile);
        var kept = library.Keep(session, new[] { 1, 2, 3 }, "Two of three", Picture);
        Assert.Equal(new[] { "One", "Three" }, kept.Texts);
        Assert.Contains("nothing to keep", Assert.Throws<ArgumentException>(() => library.Keep(session, new[] { 2 }, "None", Picture)).Message, StringComparison.Ordinal);

        File.Move(kept.File, Path.Combine(Library, "Renamed.ctrail"));
        File.WriteAllText(Path.Combine(Library, "Broken.ctrail"), "no project");
        Assert.Equal("Renamed", Assert.Single(library.List(out int unread)).Name);
        Assert.Equal(1, unread);
        Assert.NotNull(library.Find("renamed"));
    }

    [Fact]
    public void Putting_steps_in_is_one_edit_and_nothing_is_left_when_it_fails()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var (guide, from) = (Recording(store, 60, "One", "Two"), Recording(store, 90, "A", "B"));
        var review = new ReviewEditor(store);
        byte[]? Picture(int n) => File.ReadAllBytes(store.ResolveScreenshot(from.Id, from.Steps[n - 1].ScreenshotFile)!);

        Assert.Equal(2, review.InsertSteps(guide, 2, from.Steps, Picture));
        Assert.Equal(new[] { "One", "A", "B", "Two" }, guide.Steps.Select(s => s.Description));
        Assert.All(guide.Steps, s => Assert.NotNull(store.ResolveScreenshot(guide.Id, s.ScreenshotFile)));
        Assert.Equal(new[] { "A", "B" }, from.Steps.Select(s => s.Description));
        Assert.True(review.Undo(guide));
        Assert.Equal(new[] { "One", "Two" }, guide.Steps.Select(s => s.Description));
        Assert.True(review.Redo(guide));
        Assert.Equal(new[] { "One", "A", "B", "Two" }, store.Load(guide.Id)!.Steps.Select(s => s.Description));

        // A picture that is gone: the step says so. One that cannot be read: nothing is put in.
        Assert.Equal(1, review.InsertSteps(guide, 99, from.Steps.Take(1).ToList(), _ => null));
        Assert.Equal(ScreenshotStatus.Failed, guide.Steps[^1].ScreenshotStatus);
        int pictures = Directory.GetFiles(store.FolderOf(guide.Id)!, "*.png", SearchOption.AllDirectories).Length;
        Assert.Throws<IOException>(() => review.InsertSteps(guide, 1, from.Steps, n => n == 1 ? Picture(1) : throw new IOException("gone")));
        Assert.Equal(5, guide.Steps.Count);
        Assert.Equal(pictures, Directory.GetFiles(store.FolderOf(guide.Id)!, "*.png", SearchOption.AllDirectories).Length);
    }
}
