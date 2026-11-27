using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using Xunit;

namespace ClickTrail.Tests.Core;

public sealed class ReviewEditorTests
{
    private readonly ReviewEditor _editor = new();
    private readonly RecordingSession _s = new() { StartedAt = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), IsSaved = true };

    public ReviewEditorTests()
    {
        for (int n = 1; n <= 3; n++)
            _s.Steps.Add(new RecordedStep { Number = n, Description = "step " + n, Action = ActionKind.LeftClick, Timestamp = _s.StartedAt.AddSeconds(n) });
    }

    private string[] Texts() => _s.Steps.Select(x => x.Description).ToArray();

    [Fact]
    public void Edit_description_marks_it_as_edited_and_changes_the_heading()
    {
        Assert.True(_editor.EditDescription(_s, 2, "  Open the   Settings page  "));
        var step = _s.Steps[1];
        Assert.Equal("Open the Settings page", step.Description);
        Assert.True(step.DescriptionEdited);
        Assert.Equal("Open the Settings page", StepText.Heading(step));
        Assert.False(_s.IsSaved);
    }

    [Fact]
    public void Unchanged_or_empty_edits_are_ignored_and_not_put_on_the_undo_stack()
    {
        Assert.False(_editor.EditDescription(_s, 1, "step 1"));
        Assert.False(_editor.EditDescription(_s, 1, "   "));
        Assert.False(_editor.EditStep(_s, 99, "x", null));
        Assert.False(_editor.CanUndo(_s));
        Assert.True(_s.IsSaved);
    }

    [Fact]
    public void Description_and_note_change_together_as_one_undo_step()
    {
        Assert.True(_editor.EditStep(_s, 1, "Click Start", "Use the left button"));
        Assert.Equal("Use the left button", _s.Steps[0].Comment);
        Assert.True(_editor.Undo(_s));
        Assert.Equal("step 1", _s.Steps[0].Description);
        Assert.Null(_s.Steps[0].Comment);
        Assert.False(_s.Steps[0].DescriptionEdited);
        Assert.False(_editor.CanUndo(_s));
    }

    [Fact]
    public void Clearing_a_note_removes_it()
    {
        _s.Steps[0].Comment = "old";
        Assert.True(_editor.EditComment(_s, 1, "  \n "));
        Assert.Null(_s.Steps[0].Comment);
    }

    [Fact]
    public void Move_reorders_and_renumbers()
    {
        Assert.True(_editor.MoveStep(_s, 3, 1));
        Assert.Equal(new[] { "step 3", "step 1", "step 2" }, Texts());
        Assert.Equal(new[] { 1, 2, 3 }, _s.Steps.Select(x => x.Number));
        Assert.False(_editor.MoveStep(_s, 1, 0 + 1)); // already first
        Assert.True(_editor.MoveStep(_s, 1, 99));      // clamped to last
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, Texts());
    }

    [Fact]
    public void Insert_note_adds_a_text_only_step_without_screenshot()
    {
        var note = _editor.InsertNote(_s, 2, "Tip:\nsave often");
        Assert.NotNull(note);
        Assert.Equal(ActionKind.Note, note!.Action);
        Assert.Equal(2, note.Number);
        Assert.Equal("Tip:\nsave often", note.Description);
        Assert.Equal(ScreenshotStatus.NotApplicable, note.ScreenshotStatus);
        Assert.False(note.HasScreenshot);
        Assert.Equal(_s.Steps[0].Timestamp, note.Timestamp);
        Assert.Equal(4, _s.Steps.Count);
        Assert.Equal("Tip:", StepText.Heading(note));
        Assert.Null(_editor.InsertNote(_s, 1, "   "));
    }

    [Fact]
    public void Notes_keep_line_breaks_when_edited()
    {
        var note = _editor.InsertNote(_s, 1, "a")!;
        Assert.True(_editor.EditStep(_s, note.Number, "line 1\nline 2", "ignored"));
        Assert.Equal("line 1\nline 2", note.Description);
        Assert.Null(note.Comment);
    }

    [Fact]
    public void Details_are_sanitised_and_undoable()
    {
        Assert.True(_editor.EditDetails(_s, "  Install‮the app ", "Docs team", "Line 1\n\nLine 3"));
        Assert.Equal("Installthe app", _s.Title);
        Assert.Equal("Docs team", _s.Author);
        Assert.Equal("Line 1\n\nLine 3", _s.Summary);
        Assert.Equal("Installthe app", _s.DisplayTitle);
        Assert.True(_editor.Undo(_s));
        Assert.Null(_s.Title);
        Assert.Equal(RecordingSession.DefaultTitle, _s.DisplayTitle);
    }

    [Fact]
    public void Undo_and_redo_walk_the_history_and_a_new_edit_clears_redo()
    {
        _editor.EditDescription(_s, 1, "a");
        _editor.EditDescription(_s, 1, "b");
        Assert.True(_editor.Undo(_s));
        Assert.Equal("a", _s.Steps[0].Description);
        Assert.True(_editor.Redo(_s));
        Assert.Equal("b", _s.Steps[0].Description);
        Assert.True(_editor.Undo(_s));
        _editor.EditDescription(_s, 2, "c");
        Assert.False(_editor.CanRedo(_s));
        Assert.True(_editor.Undo(_s));
        Assert.True(_editor.Undo(_s));
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, Texts());
        Assert.False(_editor.Undo(_s));
    }

    [Fact]
    public void Checkpoint_makes_an_outside_removal_undoable()
    {
        _editor.Checkpoint(_s);
        _s.Steps.RemoveAt(0);
        Assert.True(_editor.Undo(_s));
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, Texts());
    }

    [Fact]
    public void Undo_snapshots_are_independent_of_later_edits()
    {
        _editor.EditDescription(_s, 1, "a");
        _s.Steps[0].Comment = "changed directly";
        Assert.True(_editor.Undo(_s));
        Assert.Null(_s.Steps[0].Comment);
    }

    [Fact]
    public void History_is_bounded()
    {
        for (int i = 0; i < ReviewEditor.MaxHistory + 20; i++) _editor.EditDescription(_s, 1, "v" + i);
        int undone = 0;
        while (_editor.Undo(_s)) undone++;
        Assert.Equal(ReviewEditor.MaxHistory, undone);
    }

    [Fact]
    public void Clear_history_forgets_everything()
    {
        _editor.EditDescription(_s, 1, "a");
        _editor.ClearHistory(_s);
        Assert.False(_editor.CanUndo(_s));
    }

    [Fact]
    public void Edits_are_saved_to_the_store_and_survive_reload()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ct-review-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(dir);
            store.Create(_s);
            var editor = new ReviewEditor(store);
            editor.EditDetails(_s, "My guide", null, null);
            editor.InsertNote(_s, 1, "Before you start");
            var loaded = store.Load(_s.Id)!;
            Assert.Equal("My guide", loaded.Title);
            Assert.Equal(ActionKind.Note, loaded.Steps[0].Action);
            Assert.Equal(ScreenshotStatus.NotApplicable, loaded.Steps[0].ScreenshotStatus);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Markdown_uses_title_author_summary_and_renders_notes()
    {
        _editor.EditDetails(_s, "Reset a password", "IT desk", "For new staff.");
        _editor.InsertNote(_s, 2, "Warning:\nthis logs you out");
        var md = MarkdownDocumentWriter.Write(_s, new HashSet<int>());
        Assert.StartsWith("# Reset a password\n\nFor new staff.\n\n- Author: IT desk\n", md);
        Assert.Contains("## Step 2 — Warning:\n\n> **Note:** Warning:\n> this logs you out\n", md);
        Assert.Contains("- Steps without a screenshot: 3", md); // the note is not counted
    }
}
