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
    /// <param name="text">What was typed or shown, changed; empty takes it out, and null leaves it as it is.</param>
    bool EditStep(RecordingSession session, int stepNumber, string description, string? comment, string? text = null);
    bool EditComment(RecordingSession session, int stepNumber, string? text);
    /// <summary>Moves a step to a new 1-based position and renumbers.</summary>
    bool MoveStep(RecordingSession session, int stepNumber, int newPosition);
    /// <summary>Inserts a text-only note at a 1-based position (1..count+1) and renumbers.</summary>
    RecordedStep? InsertNote(RecordingSession session, int position, string text);
    /// <summary>
    /// Puts steps from elsewhere (the step library, another guide) in at a 1-based position, with their pictures, as one
    /// undoable edit. <paramref name="picture"/> gives a step's picture by the number the step has there. Returns how many
    /// were put in.
    /// </summary>
    int InsertSteps(RecordingSession session, int position, IReadOnlyList<RecordedStep> steps, Func<int, byte[]?> picture) => 0;
    bool EditDetails(RecordingSession session, string? title, string? author, string? summary);
    /// <summary>Joins a step with the one after it: texts are combined, the first screenshot (or else the second) is kept.</summary>
    bool MergeWithNext(RecordingSession session, int stepNumber) => false;
    /// <summary>Splits a step into two identical steps (the screenshot is copied) so each can be edited on its own.</summary>
    RecordedStep? Split(RecordingSession session, int stepNumber) => null;
    /// <summary>Includes a step in exports or leaves it out (it stays in the review).</summary>
    bool SetIncluded(RecordingSession session, int stepNumber, bool included) => false;
    /// <summary>
    /// Rewrites every text of the recording (title, introduction, step texts, notes, window titles, element names)
    /// as one undoable edit. Returns how many texts changed.
    /// </summary>
    int ReplaceText(RecordingSession session, Func<string?, string?> rewrite) => 0;

    /// <summary>Gives several steps a new text as one undoable edit. Returns how many changed.</summary>
    int RewriteSteps(RecordingSession session, IReadOnlyList<(int Number, string Text)> texts) => 0;

    /// <summary>
    /// Gives the steps the names that people and well-known shortcuts have in their programs, as one undoable edit. Texts
    /// written by hand stay. Returns how many steps changed.
    /// </summary>
    int NameSteps(RecordingSession session, StepNaming naming, bool shortcuts = true) => 0;

    /// <summary>
    /// Gives the guide the texts of <paramref name="translated"/> (the same steps in another language, see
    /// <see cref="GuideTexts.Translate"/>) as one undoable edit.
    /// </summary>
    bool PutIntoLanguage(RecordingSession session, RecordingSession translated) => false;

    /// <summary>Records the current state so the next operation (done elsewhere) can be undone.</summary>
    void Checkpoint(RecordingSession session);
    bool CanUndo(RecordingSession session);
    bool CanRedo(RecordingSession session);
    bool Undo(RecordingSession session);
    bool Redo(RecordingSession session);
    void ClearHistory(RecordingSession session);

    /// <summary>The screenshot files that undo or redo could bring back into the recording.</summary>
    IReadOnlyCollection<string> FilesInHistory(RecordingSession session) => Array.Empty<string>();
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

    private sealed record Snapshot(List<RecordedStep> Steps, string? Title, string? Author, string? Summary, int FailedCaptures, string? Language, Dictionary<string, string>? FixedWords);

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
        new(s.Steps.Select(x => x.Clone()).ToList(), s.Title, s.Author, s.Summary, s.FailedCaptures, s.Language, s.FixedWords);

    private static void Restore(RecordingSession s, Snapshot snap)
    {
        // Pictures are not part of this history (image edits have their own way back): a step whose picture is still
        // there keeps what describes the picture as it is now. Restored from before a crop, its old position on the
        // screen and hidden-area count would no longer match the picture.
        var pictures = new Dictionary<string, RecordedStep>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in s.Steps)
            if (x.ScreenshotFile is { } file) pictures.TryAdd(file, x);
        s.Steps = snap.Steps.Select(x => x.Clone()).ToList();
        foreach (var x in s.Steps)
            if (x.ScreenshotFile is { } file && pictures.TryGetValue(file, out var now))
            {
                x.ScreenshotBounds = now.ScreenshotBounds;
                x.RedactedAreas = now.RedactedAreas;
                x.ImageEdits = now.ImageEdits;
            }
        s.Title = snap.Title;
        s.Author = snap.Author;
        s.Summary = snap.Summary;
        s.FailedCaptures = snap.FailedCaptures;
        s.Language = snap.Language;
        s.FixedWords = snap.FixedWords;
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
        var now = Take(session);
        Restore(session, previous);
        SaveOrTakeBack(session, now);
        h.Undo.RemoveLast();
        h.Redo.Push(now);
        return true;
    }

    public bool Redo(RecordingSession session)
    {
        if (!_histories.TryGetValue(session.Id, out var h) || h.Redo.Count == 0) return false;
        var next = h.Redo.Peek();
        var now = Take(session);
        Restore(session, next);
        SaveOrTakeBack(session, now);
        h.Redo.Pop();
        h.Undo.AddLast(now);
        return true;
    }

    public void ClearHistory(RecordingSession session) => _histories.Remove(session.Id);

    public IReadOnlyCollection<string> FilesInHistory(RecordingSession session) =>
        _histories.TryGetValue(session.Id, out var h)
            ? h.Undo.Concat(h.Redo).SelectMany(s => s.Steps).Select(s => s.ScreenshotFile).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase)
            : Array.Empty<string>();

    public bool EditDescription(RecordingSession session, int stepNumber, string text)
    {
        var step = Find(session, stepNumber);
        return step is not null && EditStep(session, stepNumber, text, step.Comment);
    }

    public bool EditStep(RecordingSession session, int stepNumber, string description, string? comment, string? text = null)
    {
        var step = Find(session, stepNumber);
        if (step is null) return false;
        // Notes keep their line breaks; step descriptions are one line.
        var desc = step.IsNote ? NullIfEmpty(UntrustedText.Multiline(description)) : UntrustedText.Sentence(description, MaxDescriptionLength);
        var note = NullIfEmpty(UntrustedText.Multiline(comment));
        bool descChanged = desc is not null && desc != step.Description;
        bool noteChanged = !step.IsNote && note != step.Comment;
        var kept = step.Kept;
        if (kept is not null && text is not null) kept = KeptText.Of(kept.Kind, text, kept.Language);
        // A short text stands in the sentence. When it was taken out there, it must not be kept behind the author's back.
        else if (kept is { IsBlock: false } && descChanged && !desc!.Contains(kept.Text, StringComparison.Ordinal)) kept = null;
        bool keptChanged = kept != step.Kept;
        if (!descChanged && !noteChanged && !keptChanged) return false;
        Checkpoint(session);
        step.Kept = kept;
        if (descChanged) SetText(step, desc!);
        else if (keptChanged && !step.DescriptionEdited) step.Description = StepText.Describe(step);
        if (noteChanged) step.Comment = note;
        Commit(session);
        return true;
    }

    /// <summary>What two steps that become one keep: both texts, unless a short one is in the sentence already.</summary>
    private static KeptText? Joined(KeptText? first, KeptText? second) => (first, second) switch
    {
        (null, var other) => other,
        (var other, null) => other,
        ({ IsBlock: true } a, { IsBlock: true } b) => KeptText.Of(a.Kind, a.Text + "\n" + b.Text, a.Language ?? b.Language),
        ({ IsBlock: false }, { IsBlock: true } b) => b,
        var (a, _) => a,
    };

    /// <summary>A step's new text; its heading is made from it again.</summary>
    private static void SetText(RecordedStep step, string text)
    {
        step.Description = text;
        step.DescriptionEdited = true;
        step.Heading = null;
    }

    public int RewriteSteps(RecordingSession session, IReadOnlyList<(int Number, string Text)> texts)
    {
        var changes = texts.Select(t => (Step: Find(session, t.Number), Text: UntrustedText.Sentence(t.Text, MaxDescriptionLength)))
            .Where(c => c.Step is { IsNote: false } step && c.Text is not null && c.Text != step.Description).ToList();
        if (changes.Count == 0) return 0;
        Checkpoint(session);
        foreach (var (step, text) in changes) SetText(step!, text!);
        Commit(session);
        return changes.Count;
    }

    public int NameSteps(RecordingSession session, StepNaming naming, bool shortcuts = true)
    {
        // Tried on copies first: nothing to undo when nothing changes.
        var named = session.Steps.Select(s => (Step: s, Copy: s.Clone())).Where(s => naming.Rename(s.Copy, shortcuts)).ToList();
        if (named.Count == 0) return 0;
        Checkpoint(session);
        foreach (var (step, copy) in named)
            (step.Command, step.TargetName, step.TargetPath, step.DropTargetName, step.Description) = (copy.Command, copy.TargetName, copy.TargetPath, copy.DropTargetName, copy.Description);
        Commit(session);
        return named.Count;
    }

    public bool PutIntoLanguage(RecordingSession session, RecordingSession translated)
    {
        if (translated.Steps.Count != session.Steps.Count) return false;
        Checkpoint(session);
        (session.Title, session.Summary, session.Language, session.FixedWords) = (translated.Title, translated.Summary, translated.Language, translated.FixedWords);
        foreach (var (step, own) in session.Steps.Zip(translated.Steps))
            (step.Description, step.DescriptionEdited, step.Language, step.Heading, step.Comment) = (own.Description, own.DescriptionEdited, own.Language, own.Heading, own.Comment);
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
            Language = session.Language,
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

    public int InsertSteps(RecordingSession session, int position, IReadOnlyList<RecordedStep> steps, Func<int, byte[]?> picture)
    {
        if (steps.Count == 0) return 0;
        int index = Math.Clamp(position, 1, session.Steps.Count + 1) - 1;
        var anchor = index > 0 ? session.Steps[index - 1] : session.Steps.FirstOrDefault();
        var (made, files) = (new List<RecordedStep>(), new List<string>());
        try
        {
            foreach (var step in steps)
            {
                var copy = step.Clone();
                // They take the time of the step they follow, as a note does, so that the guide stays in the order of time.
                (copy.Timestamp, copy.Elapsed) = (anchor?.Timestamp ?? session.StartedAt, anchor?.Elapsed ?? TimeSpan.Zero);
                copy.ScreenshotFile = null;
                if (step.HasScreenshot)
                {
                    if (_store is not null && picture(step.Number) is { Length: > 0 } bytes)
                    {
                        using var target = _store.CreateUniqueScreenshot(session.Id, out var rel);
                        files.Add(rel);
                        target.Write(bytes);
                        copy.ScreenshotFile = rel;
                    }
                    else (copy.ScreenshotStatus, copy.ScreenshotNote) = (ScreenshotStatus.Failed, "the picture was missing where the step was kept");
                }
                made.Add(copy);
            }
        }
        catch
        {
            foreach (var file in files)
            {
                try { _store!.DeleteScreenshot(session.Id, file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed with the recording */ }
            }
            throw;
        }
        Checkpoint(session);
        session.Steps.InsertRange(index, made);
        session.FailedCaptures += made.Count(s => s.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped);
        Renumber(session);
        Commit(session);
        return made.Count;
    }

    public bool EditDetails(RecordingSession session, string? title, string? author, string? summary)
    {
        var t = UntrustedText.Sentence(title, MaxTitleLength);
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

    public bool MergeWithNext(RecordingSession session, int stepNumber)
    {
        var first = Find(session, stepNumber);
        var second = Find(session, stepNumber + 1);
        if (first is null || second is null) return false;
        Checkpoint(session);
        string a = first.Description, b = second.Description;
        string joined = a.Length == 0 ? b : b.Length == 0 ? a : first.IsNote && second.IsNote ? a + "\n" + b : a + ", then " + Lower(b);
        first.Description = Truncate(UntrustedText.Multiline(joined), first.IsNote ? int.MaxValue : MaxDescriptionLength);
        first.DescriptionEdited = true;
        first.Heading = null;
        first.Comment = (first.Comment, second.Comment) switch
        {
            (null or "", var c) => c,
            (var c, null or "") => c,
            (var x, var y) => x + "\n" + y,
        };
        first.Kept = Joined(first.Kept, second.Kept);
        if (!first.HasScreenshot && second.HasScreenshot)
        {
            first.ScreenshotFile = second.ScreenshotFile;
            first.ScreenshotStatus = second.ScreenshotStatus;
            first.ScreenshotBounds = second.ScreenshotBounds;
            first.ScreenshotNote = second.ScreenshotNote;
            first.RedactedAreas = second.RedactedAreas;
            first.ImageEdits = second.ImageEdits;
            first.Pointer = second.Pointer;
            if (first.IsNote) first.Action = second.Action;
        }
        if (second.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped && session.FailedCaptures > 0) session.FailedCaptures--;
        first.ExcludeFromExport &= second.ExcludeFromExport;
        session.Steps.Remove(second);
        Renumber(session);
        Commit(session);
        return true;
    }

    private static string Lower(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    public RecordedStep? Split(RecordingSession session, int stepNumber)
    {
        var step = Find(session, stepNumber);
        if (step is null) return null;
        var copy = step.Clone();
        if (step.HasScreenshot && _store is not null)
        {
            var source = _store.ResolveScreenshot(session.Id, step.ScreenshotFile);
            if (source is null) return null;
            using var target = _store.CreateUniqueScreenshot(session.Id, out var rel);
            using (var s = File.OpenRead(source)) s.CopyTo(target);
            copy.ScreenshotFile = rel;
        }
        Checkpoint(session);
        session.Steps.Insert(session.Steps.IndexOf(step) + 1, copy);
        Renumber(session);
        Commit(session);
        return copy;
    }

    public bool SetIncluded(RecordingSession session, int stepNumber, bool included)
    {
        var step = Find(session, stepNumber);
        if (step is null || step.ExcludeFromExport == !included) return false;
        Checkpoint(session);
        step.ExcludeFromExport = !included;
        Commit(session);
        return true;
    }

    public int ReplaceText(RecordingSession session, Func<string?, string?> rewrite)
    {
        var before = Take(session);
        int changed = 0;
        string? Apply(string? value)
        {
            var next = rewrite(value);
            if (!string.Equals(next, value, StringComparison.Ordinal)) changed++;
            return next;
        }
        session.Title = Apply(session.Title);
        session.Summary = Apply(session.Summary);
        foreach (var s in session.Steps)
        {
            var d = Apply(s.Description);
            if (!string.Equals(d, s.Description, StringComparison.Ordinal)) { s.Description = d ?? ""; s.DescriptionEdited = true; }
            s.Heading = Apply(s.Heading);
            s.Comment = Apply(s.Comment);
            if (s.Kept is { } kept && Apply(kept.Text) is var text && text != kept.Text) s.Kept = KeptText.Of(kept.Kind, text, kept.Language);
            s.WindowTitle = Apply(s.WindowTitle);
            s.TargetName = Apply(s.TargetName);
            s.TargetPath = Apply(s.TargetPath);
            s.DropTargetName = Apply(s.DropTargetName);
            s.ApplicationName = Apply(s.ApplicationName);
            s.PageAddress = Apply(s.PageAddress);
            s.Transaction = Apply(s.Transaction);
            // Words in the marks are in the picture already; another picture must not bring the old ones back.
            if (s.ImageEdits?.Any(m => m.Edit.Marks.Any(k => k.Text is not null)) == true)
                s.ImageEdits = s.ImageEdits.Select(m => m with { Edit = m.Edit with { Marks = m.Edit.Marks.Select(k => k.Text is null ? k : k with { Text = Apply(k.Text) }).ToList() } }).ToList();
        }
        if (changed == 0) return 0;
        var h = For(session);
        h.Undo.AddLast(before);
        while (h.Undo.Count > MaxHistory) h.Undo.RemoveFirst();
        h.Redo.Clear();
        Commit(session);
        return changed;
    }

    private static RecordedStep? Find(RecordingSession s, int number) => s.Steps.FirstOrDefault(x => x.Number == number);

    private static void Renumber(RecordingSession s)
    {
        for (int i = 0; i < s.Steps.Count; i++) s.Steps[i].Number = i + 1;
    }

    /// <summary>
    /// Saves an edit made after a checkpoint. When saving fails, the edit is taken back (the session and its history
    /// are as before it), so what is shown is what is saved; the failure is passed on to be reported.
    /// </summary>
    private void Commit(RecordingSession session)
    {
        if (!_histories.TryGetValue(session.Id, out var h) || h.Undo.Last is not { } checkpoint)
        {
            session.IsSaved = false;
            _store?.Save(session);
            return;
        }
        try
        {
            SaveOrTakeBack(session, checkpoint.Value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            h.Undo.RemoveLast();   // the edit was taken back: nothing to undo
            throw;
        }
    }

    /// <summary>Saves; when that fails, puts the session back as <paramref name="before"/> and passes the failure on.</summary>
    private void SaveOrTakeBack(RecordingSession session, Snapshot before)
    {
        bool wasSaved = session.IsSaved;
        session.IsSaved = false;
        try
        {
            _store?.Save(session);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Restore(session, before);
            session.IsSaved = wasSaved;
            throw;
        }
    }
}
