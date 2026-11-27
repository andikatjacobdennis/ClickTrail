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
        Author = session.Author;
        Introduction = session.Summary;
        Summary = StepCount == 0
            ? "No steps were recorded."
            : StepCount == 1 ? "1 step was recorded." : $"{StepCount} steps were recorded.";
        if (shownCount is { } shown)
        {
            IsFiltered = true;
            FilterText = shown == 0 ? "No steps match the search." : shown == 1 ? "1 step matches the search." : $"{shown} steps match the search.";
        }
        int failed = session.FailedCaptures, dropped = session.DroppedInputEvents;
        var notes = new List<string>();
        if (failed > 0) notes.Add(failed == 1 ? "1 screenshot could not be captured." : $"{failed} screenshots could not be captured.");
        if (dropped > 0) notes.Add($"{dropped} input events were not recorded because the recorder was overloaded.");
        if (session.RebuiltFromJournal) notes.Add("This recording was rebuilt from its step log because its summary file was damaged; check the title and details.");
        Notes = string.Join(" ", notes);
    }

    public int StepCount { get; }
    public string Title { get; }
    public string? Author { get; }
    public bool HasAuthor => !string.IsNullOrEmpty(Author);
    public string? Introduction { get; }
    public bool HasIntroduction => !string.IsNullOrEmpty(Introduction);
    public bool IsFiltered { get; }
    public string? FilterText { get; }
    public string Summary { get; }
    public string Notes { get; }
    public bool HasNotes => Notes.Length > 0;
}

/// <summary>One step in the review document.</summary>
public sealed class StepViewModel : BindableBase
{
    private readonly Func<string?> _resolvePath;

    public StepViewModel(RecordedStep step, Func<string?> resolvePath)
    {
        Step = step;
        _resolvePath = resolvePath;
    }

    public RecordedStep Step { get; }
    public int Number => Step.Number;
    public string AnchorName => "step" + Step.Number;

    /// <summary>"Step 3: (15/01/2026 10:30:04) User left-clicked “Save” in Notepad"; notes read "Step 4: Note".</summary>
    public string Header => Step.IsNote
        ? $"Step {Step.Number}: Note"
        : $"Step {Step.Number}: ({Step.Timestamp.ToString("G", CultureInfo.CurrentCulture)}) {Step.Description}";

    public bool IsNote => Step.IsNote;
    /// <summary>The text shown in the note box: a note step's text, or a recorded step's comment.</summary>
    public string? Comment => Step.IsNote ? Step.Description : string.IsNullOrEmpty(Step.Comment) ? null : Step.Comment;
    public bool HasComment => Comment is not null;
    /// <summary>"No screenshot" explanation; never shown for notes, which have no screenshot by design.</summary>
    public bool ShowMissingScreenshot => !Step.IsNote && !HasScreenshot;
    public bool HasScreenshot => Step.HasScreenshot && ScreenshotPath is not null;
    public string? ScreenshotPath => Step.HasScreenshot ? _resolvePath() : null;
    public string MissingScreenshotText => "No screenshot is available for this step. " + StepText.ScreenshotUnavailableReason(Step);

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
    }

    public bool IsRedacted => Step.RedactedAreas > 0;

    public string Details
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append($"Step {Step.Number}: {Step.Description}\n");
            void Add(string label, string? value)
            {
                if (!string.IsNullOrEmpty(value)) sb.Append("    ").Append(label).Append(": ").Append(value).Append('\n');
            }
            Add("Time", Step.Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            Add("Elapsed", Step.Elapsed.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
            Add("Application", Step.ApplicationName);
            Add("Process", Step.ProcessName is null ? null : Step.ProcessName + (Step.ProcessId is { } pid ? $" (PID {pid})" : ""));
            Add("Window", Step.WindowTitle);
            Add("UI element", Step.TargetName is null && Step.TargetControlType is null
                ? null
                : $"{Step.TargetName ?? "(no name)"}{(Step.TargetControlType is null ? "" : " (" + Step.TargetControlType + ")")}");
            Add("Element bounds", Step.TargetBounds?.ToString());
            Add("Pointer", Step.Pointer?.ToString());
            Add("Drag end", Step.DragEndPoint is { } de ? de + (Step.DropTargetName is null ? "" : " (" + Step.DropTargetName + ")") : null);
            Add("Keys", Step.KeyChord);
            Add("Comment region", Step.CommentRegion?.ToString());
            Add("Redacted areas", Step.RedactedAreas > 0 ? Step.RedactedAreas.ToString(CultureInfo.InvariantCulture) : null);
            Add("Note", Step.InspectionNote);
            Add("Screenshot", Step.HasScreenshot ? "available" : StepText.ScreenshotUnavailableReason(Step));
            return sb.ToString();
        }
    }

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

/// <summary>The "Additional Details" section at the end of the review document.</summary>
public sealed class ReviewDetailsViewModel
{
    public ReviewDetailsViewModel(RecordingSession session, IEnumerable<StepViewModel> steps)
    {
        var sb = new StringBuilder();
        sb.Append("Recording started: ").Append(session.StartedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("Duration: ").Append(session.Duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)).Append('\n');
        if (session.OperatingSystem is not null) sb.Append("Operating system: ").Append(session.OperatingSystem).Append('\n');
        sb.Append('\n');
        foreach (var s in steps) sb.Append(s.Details).Append('\n');
        Text = sb.ToString().TrimEnd('\n');
    }

    public string Text { get; }
}
