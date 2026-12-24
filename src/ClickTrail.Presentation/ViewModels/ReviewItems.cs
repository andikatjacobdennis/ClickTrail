using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Prism.Mvvm;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The introduction at the top of the review document.</summary>
public sealed class ReviewHeaderViewModel
{
    /// <param name="shownCount">Number of steps that match the search, or null when the review is not filtered.</param>
    public ReviewHeaderViewModel(RecordingSession session, int? shownCount = null)
    {
        StepCount = session.Steps.Count;
        Title = session.DisplayTitle;
        Facts = string.Join("  ·  ", StepDetails.ForRecording(session, GuideWords.OfWindows).Select(f => f.Label + ": " + f.Value));
        Author = session.Author;
        Introduction = session.Summary;
        Summary = StepCount == 0
            ? T("No steps were recorded.")
            : T(StepCount, "1 step was recorded.", $"{StepCount} steps were recorded.");
        if (shownCount is { } shown)
        {
            IsFiltered = true;
            FilterText = shown == 0 ? T("No steps match the search.") : T(shown, "1 step matches the search.", $"{shown} steps match the search.");
        }
        int failed = session.FailedCaptures, dropped = session.DroppedInputEvents;
        var notes = new List<string>();
        if (failed > 0) notes.Add(T(failed, "1 screenshot could not be captured.", $"{failed} screenshots could not be captured."));
        if (dropped > 0) notes.Add(T(dropped, "1 input event was not recorded because the recorder was overloaded.", $"{dropped} input events were not recorded because the recorder was overloaded."));
        if (session.RebuiltFromJournal) notes.Add(T("This recording was rebuilt from its step log because its summary file was damaged; check the title and details."));
        Notes = string.Join(" ", notes);
    }

    public int StepCount { get; }
    public string Title { get; }
    /// <summary>"Started: … · Duration: … · Operating system: …" (formerly at the end of the review).</summary>
    public string Facts { get; }
    public string? Author { get; }
    public bool HasAuthor => !string.IsNullOrEmpty(Author);
    public string? Introduction { get; }
    public bool HasIntroduction => !string.IsNullOrEmpty(Introduction);
    public bool IsFiltered { get; }
    public string? FilterText { get; }
    public string Summary { get; }
    public string Notes { get; }
    public bool HasNotes => Notes.Length > 0;
    /// <summary>What a screen reader says in the list of small pictures.</summary>
    public override string ToString() => T("Overview");
}

/// <summary>One step in the review document.</summary>
public sealed class StepViewModel : BindableBase
{
    private readonly Func<string?> _resolvePath;

    private readonly DateTimeOffset _sessionStart;

    /// <param name="sessionStart">Start of the recording (times on other days then include the date).</param>
    /// <summary>The recording this step belongs to (empty when not known).</summary>
    public Guid SessionId { get; init; }

    public StepViewModel(RecordedStep step, Func<string?> resolvePath, DateTimeOffset? sessionStart = null)
    {
        Step = step;
        _resolvePath = resolvePath;
        _sessionStart = sessionStart ?? step.Timestamp - step.Elapsed;
    }

    public RecordedStep Step { get; }
    public int Number => Step.Number;
    public string AnchorName => "step" + Step.Number;

    /// <summary>"Step 3: (15/01/2026 10:30:04) User left-clicked “Save” in Example Editor"; notes read "Step 4: Note".</summary>
    public string Header => Step.IsNote
        ? T($"Step {Step.Number}: Note")
        : T($"Step {Step.Number}: ({Step.Timestamp.ToString("G", CultureInfo.CurrentCulture)}) {Step.Description}");

    public bool IsNote => Step.IsNote;

    /// <summary>What a screen reader says in the list of small pictures.</summary>
    public override string ToString() => T($"Step {Step.Number}: {Step.Description}");

    private bool _hasPrevious;
    private bool _hasNext;

    /// <summary>A step is shown above this one (the Previous link has somewhere to go).</summary>
    public bool HasPrevious { get => _hasPrevious; set => SetProperty(ref _hasPrevious, value); }

    /// <summary>A step is shown below this one (the Next link has somewhere to go).</summary>
    public bool HasNext { get => _hasNext; set => SetProperty(ref _hasNext, value); }

    /// <summary>The text shown in the note box: a note step's text, or a recorded step's comment.</summary>
    public string? Comment => Step.IsNote ? Step.Description : string.IsNullOrEmpty(Step.Comment) ? null : Step.Comment;
    public bool HasComment => Comment is not null;
    /// <summary>A text stands under the step: a long one that was typed, or what a terminal or code editor showed.</summary>
    public bool HasKept => Step.Kept is { IsBlock: true };
    public string? KeptTitle => Step.Kept is { } kept ? GuideWords.OfWindows[kept.Title] : null;
    public string? KeptWords => Step.Kept?.Text;
    /// <summary>"No screenshot" explanation; never shown for notes, which have no screenshot by design.</summary>
    public bool ShowMissingScreenshot => !Step.IsNote && !HasScreenshot;
    public bool HasScreenshot => Step.HasScreenshot && ScreenshotPath is not null;
    public string? ScreenshotPath => Step.HasScreenshot ? _resolvePath() : null;
    public string MissingScreenshotText => GuideWords.OfWindows is var words ? words["No screenshot is available for this step."] + " " + StepText.ScreenshotUnavailableReason(Step, words) : "";

    /// <summary>
    /// Review-sized image, decoded lazily, bounded in width, and held in a shared LRU cache so memory stays flat for
    /// long recordings (the step itself keeps no reference to the pixels).
    /// </summary>
    public ImageSource? Thumbnail => Services.ThumbnailCache.Shared.Get(ScreenshotPath, p => LoadImage(p, maxWidth: 1280));

    /// <summary>Reloads the review image after the screenshot file changed (redaction).</summary>
    public void ReloadScreenshot()
    {
        RaisePropertyChanged(nameof(Thumbnail));
        RaisePropertyChanged(nameof(HasScreenshot));
        RaisePropertyChanged(nameof(IsRedacted));
        RaisePropertyChanged(nameof(Details));
        RaisePropertyChanged(nameof(DetailItems));
    }

    public bool IsRedacted => Step.RedactedAreas > 0;

    private string? _outsideNote;
    /// <summary>What is going on with the screenshot in another program; null when it is not open there.</summary>
    public string? OutsideNote { get => _outsideNote; set => SetProperty(ref _outsideNote, value); }

    /// <summary>False when the user left this step out of exports.</summary>
    public bool IsIncluded => !Step.ExcludeFromExport;

    /// <summary>The step's additional details, shown directly under its screenshot (same list as the exports).</summary>
    public IReadOnlyList<DetailItem> DetailItems =>
        StepDetails.For(Step, _sessionStart, GuideWords.OfWindows).Select(d => new DetailItem(d.Label, d.Value)).ToList();

    public bool HasDetails => !Step.IsNote;

    /// <summary>The details as plain "Label: value" lines (for copying and tests).</summary>
    public string Details => string.Join("\n", DetailItems.Select(d => d.Label + ": " + d.Value));

    public static BitmapSource? LoadImage(string? path, int maxWidth)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            int width;
            using (var fs = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.None);
                width = decoder.Frames[0].PixelWidth;
            }
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            if (maxWidth > 0 && width > maxWidth) image.DecodePixelWidth = maxWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException or FileFormatException)
        {
            return null;
        }
    }
}

/// <summary>One "label: value" row of a step's additional details.</summary>
public sealed record DetailItem(string Label, string Value);
