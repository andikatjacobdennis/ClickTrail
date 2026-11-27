using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Editing;

/// <summary>
/// Text and structure edits made in the review, with undo/redo. Every edit (and every <see cref="Checkpoint"/>
/// taken before an <see cref="ISessionEditor"/> operation such as Remove) stores a snapshot of the step list and the
/// document details, so undo restores exactly what was there. Pixel redaction is deliberately not undoable: the
/// caller clears the history after it.
/// </summary>
public interface IReviewEditor
{
    bool EditDescription(RecordingSession session, int stepNumber, string text);
    /// <summary>Changes description and note of one step as a single undoable edit.</summary>
    bool EditStep(RecordingSession session, int stepNumber, string description, string? comment);
    bool EditComment(RecordingSession session, int stepNumber, string? text);
    /// <summary>Moves a step to a new 1-based position and renumbers.</summary>
    bool MoveStep(RecordingSession session, int stepNumber, int newPosition);
    /// <summary>Inserts a text-only note at a 1-based position (1..count+1) and renumbers.</summary>
    RecordedStep? InsertNote(RecordingSession session, int position, string text);
    bool EditDetails(RecordingSession session, string? title, string? author, string? summary);

    /// <summary>Records the current state so the next operation (done elsewhere) can be undone.</summary>
    void Checkpoint(RecordingSession session);
    bool CanUndo(RecordingSession session);
    bool CanRedo(RecordingSession session);
    bool Undo(RecordingSession session);
    bool Redo(RecordingSession session);
    void ClearHistory(RecordingSession session);
}

public sealed class ReviewEditor : IReviewEditor
{
    public const int MaxHistory = 100;
    public const int MaxDescriptionLength = 500;
    public const int MaxTitleLength = 200;

    private readonly IRecordingStore? _store;
    private readonly Dictionary<Guid, History> _histories = new();

    /// <param name="store">Saves the session after each edit (null in tests that only check the model).</param>
    public ReviewEditor(IRecordingStore? store = null) => _store = store;

    private sealed record Snapshot(List<RecordedStep> Steps, string? Title, string? Author, string? Summary, int FailedCaptures);

    private sealed class History
    {
        public LinkedList<Snapshot> Undo { get; } = new();
        public Stack<Snapshot> Redo { get; } = new();
    }

    private History For(RecordingSession s)
    {
        if (!_histories.TryGetValue(s.Id, out var h)) _histories[s.Id] = h = new History();
        return h;
    }

    private static Snapshot Take(RecordingSession s) =>
        new(s.Steps.Select(x => x.Clone()).ToList(), s.Title, s.Author, s.Summary, s.FailedCaptures);

    private static void Restore(RecordingSession s, Snapshot snap)
    {
        s.Steps = snap.Steps.Select(x => x.Clone()).ToList();
        s.Title = snap.Title;
        s.Author = snap.Author;
        s.Summary = snap.Summary;
        s.FailedCaptures = snap.FailedCaptures;
    }

    public void Checkpoint(RecordingSession session)
    {
        var h = For(session);
        h.Undo.AddLast(Take(session));
        while (h.Undo.Count > MaxHistory) h.Undo.RemoveFirst();
        h.Redo.Clear();
    }

    public bool CanUndo(RecordingSession session) => _histories.TryGetValue(session.Id, out var h) && h.Undo.Count > 0;
    public bool CanRedo(RecordingSession session) => _histories.TryGetValue(session.Id, out var h) && h.Redo.Count > 0;

    public bool Undo(RecordingSession session)
    {
        if (!_histories.TryGetValue(session.Id, out var h) || h.Undo.Count == 0) return false;
        var previous = h.Undo.Last!.Value;
        h.Undo.RemoveLast();
        h.Redo.Push(Take(session));
        Restore(session, previous);
        Commit(session);
        return true;
    }

    public bool Redo(RecordingSession session)
    {
        if (!_histories.TryGetValue(session.Id, out var h) || h.Redo.Count == 0) return false;
        var next = h.Redo.Pop();
        h.Undo.AddLast(Take(session));
        Restore(session, next);
        Commit(session);
        return true;
    }

    public void ClearHistory(RecordingSession session) => _histories.Remove(session.Id);

    public bool EditDescription(RecordingSession session, int stepNumber, string text)
    {
        var step = Find(session, stepNumber);
        return step is not null && EditStep(session, stepNumber, text, step.Comment);
    }

    public bool EditStep(RecordingSession session, int stepNumber, string description, string? comment)
    {
        var step = Find(session, stepNumber);
        if (step is null) return false;
        // Notes keep their line breaks; step descriptions are one line.
        var desc = step.IsNote ? NullIfEmpty(UntrustedText.Multiline(description)) : UntrustedText.SingleLine(description, MaxDescriptionLength);
        var note = NullIfEmpty(UntrustedText.Multiline(comment));
        bool descChanged = desc is not null && desc != step.Description;
        bool noteChanged = !step.IsNote && note != step.Comment;
        if (!descChanged && !noteChanged) return false;
        Checkpoint(session);
        if (descChanged)
        {
            step.Description = desc!;
            step.DescriptionEdited = true;
        }
        if (noteChanged) step.Comment = note;
        Commit(session);
        return true;
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    public bool EditComment(RecordingSession session, int stepNumber, string? text)
    {
        var step = Find(session, stepNumber);
        if (step is null) return false;
        var clean = UntrustedText.Multiline(text);
        string? value = clean.Length == 0 ? null : clean;
        if (value == step.Comment) return false;
        Checkpoint(session);
        step.Comment = value;
        Commit(session);
        return true;
    }

    public bool MoveStep(RecordingSession session, int stepNumber, int newPosition)
    {
        var step = Find(session, stepNumber);
        if (step is null) return false;
        int from = session.Steps.IndexOf(step);
        int to = Math.Clamp(newPosition, 1, session.Steps.Count) - 1;
        if (from == to) return false;
        Checkpoint(session);
        session.Steps.RemoveAt(from);
        session.Steps.Insert(to, step);
        Renumber(session);
        Commit(session);
        return true;
    }

    public RecordedStep? InsertNote(RecordingSession session, int position, string text)
    {
        var clean = UntrustedText.Multiline(text);
        if (clean.Length == 0) return null;
        int index = Math.Clamp(position, 1, session.Steps.Count + 1) - 1;
        // A note takes the time of the step it follows so exports stay in chronological order.
        var anchor = index > 0 ? session.Steps[index - 1] : session.Steps.FirstOrDefault();
        Checkpoint(session);
        var note = new RecordedStep
        {
            Action = ActionKind.Note,
            Description = clean,
            DescriptionEdited = true,
            Timestamp = anchor?.Timestamp ?? session.StartedAt,
            Elapsed = anchor?.Elapsed ?? TimeSpan.Zero,
            ScreenshotStatus = ScreenshotStatus.NotApplicable,
        };
        session.Steps.Insert(index, note);
        Renumber(session);
        Commit(session);
        return note;
    }

    public bool EditDetails(RecordingSession session, string? title, string? author, string? summary)
    {
        var t = UntrustedText.SingleLine(title, MaxTitleLength);
        var a = UntrustedText.SingleLine(author, MaxTitleLength);
        var s = UntrustedText.Multiline(summary);
        string? sum = s.Length == 0 ? null : s;
        if (t == session.Title && a == session.Author && sum == session.Summary) return false;
        Checkpoint(session);
        session.Title = t;
        session.Author = a;
        session.Summary = sum;
        Commit(session);
        return true;
    }

    private static RecordedStep? Find(RecordingSession s, int number) => s.Steps.FirstOrDefault(x => x.Number == number);

    private static void Renumber(RecordingSession s)
    {
        for (int i = 0; i < s.Steps.Count; i++) s.Steps[i].Number = i + 1;
    }

    private void Commit(RecordingSession session)
    {
        session.IsSaved = false;
        _store?.Save(session);
    }
}
