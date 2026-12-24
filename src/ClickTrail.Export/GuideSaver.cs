using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export;

/// <summary>One file to be saved from a guide that lies on the disk.</summary>
public sealed record SaveOrder(string Guide, string Output, ExportFormat Format);

/// <summary>
/// Saves guides from their files, without opening them in the app: for the list that is worked through in the background,
/// and for the command line. The guides themselves are never changed.
/// </summary>
/// <param name="open">Reads a guide's file into a store.</param>
/// <param name="words">Reads the words in screenshots, for the privacy check; null when this computer cannot.</param>
/// <param name="editor">Blacks out places in the screenshots of the copy that is saved.</param>
public sealed class GuideSaver(Func<string, IRecordingStore, RecordingSession> open, IVideoWriter? video = null, IImageResizer? resizer = null,
    IPdfFontProvider? fonts = null, ITextRecognizer? words = null, Func<IRecordingStore, ISessionEditor>? editor = null)
{
    /// <summary>What a guide's file ends with: a project, or a recording of the old step recorder.</summary>
    public static bool IsGuide(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ctrail" or ".zip" or ".mht" or ".mhtml";

    /// <summary>
    /// The files that several guides become, each guide in each form, in one folder. No two get the same name, and what
    /// must not be replaced is left alone: the new file is called "Guide (2).pdf" then.
    /// </summary>
    /// <param name="guides">The file of each guide, and the name its files get.</param>
    /// <param name="folder">Where they go; null for beside each guide.</param>
    /// <param name="taken">True for a name that must not be used, because the file there stays; null when files may be replaced.</param>
    public static IReadOnlyList<SaveOrder> Plan(IReadOnlyList<(string Guide, string Name)> guides, IReadOnlyList<ExportFormat> forms, string? folder, Func<string, bool>? taken = null)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orders = new List<SaveOrder>();
        foreach (var (guide, given) in guides)
        foreach (var form in forms.Distinct())
        {
            var into = folder ?? Path.GetDirectoryName(Path.GetFullPath(guide))!;
            string ending = ExportFormats.Extension(form), name = ExportNaming.SafeName(given);
            // Two kinds of ZIP file, or two that make a folder, need names that tell them apart.
            if (forms.Distinct().Count(f => f != form && (ExportFormats.Extension(f) == ending || RecordingExporter.MakesFolder(f) && RecordingExporter.MakesFolder(form))) > 0)
                name += form switch { ExportFormat.MhtmlZip => T(" (web archive)"), ExportFormat.HtmlZip => T(" (web page)"), ExportFormat.Wiki => T(" (wiki)"), _ => T(" (Markdown)") };
            string path = Path.Combine(into, name + ending);
            for (int n = 2; !used.Add(path) || Stays(path); n++) path = Path.Combine(into, $"{name} ({n}){ending}");
            orders.Add(new SaveOrder(guide, path, form));

            // A folder that is there is never written into.
            bool Stays(string file) => taken?.Invoke(file) == true || RecordingExporter.MakesFolder(form) && Directory.Exists(RecordingExporter.FolderTarget(file, ending).Folder);
        }
        return orders;
    }

    /// <summary>Saves one file.</summary>
    /// <param name="settings">How guides are saved: the template, the size of pictures, the video.</param>
    /// <param name="check">
    /// Look for private information first. What is found is hidden in the file that is made, when the settings say so;
    /// otherwise nothing is saved (<see cref="LookFirstException"/>).
    /// </param>
    /// <returns>What was made, and how many steps the guide has.</returns>
    public async Task<(ExportResult Result, int Steps)> SaveAsync(SaveOrder order, RecorderSettings settings, bool replace, bool check = false,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        // The guide is read into a private working folder that is removed afterwards.
        var work = Path.Combine(Path.GetTempPath(), "ClickTrail-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(work);
            var session = await Task.Run(() => open(order.Guide, store), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var told = new List<string>();
            if (check)
            {
                var privacy = settings.Privacy ?? PrivacyOptions.Defaults;
                var unseen = new List<int>();
                var found = await PrivacyScanner.ScanAsync(session, store, words, privacy, null, ct, unseen).ConfigureAwait(false);
                if (found.Count > 0 && (editor is null || !privacy.HideWithoutAsking)) throw new LookFirstException(Told(found));
                if (found.Count > 0)
                {
                    var done = await Task.Run(() => PrivacyHiding.Hide(session, found, editor!(store), new ReviewEditor(store).ReplaceText), ct).ConfigureAwait(false);
                    if (done.Failed.Count > 0) throw new LookFirstException(T($"Something private could not be hidden ({string.Join("; ", done.Failed.Take(3))})"));
                    told.Add(T($"Hidden: {PrivacyHiding.Places(found)}."));
                }
                if (ShowsPictures(order.Format) && PrivacyHiding.Unseen(unseen, words is { IsAvailable: true }) is { } say) told.Add(say);
            }
            var result = await new RecordingExporter(store, video, resizer, fonts).ExportAsync(new ExportRequest(session, order.Output, order.Format, replace,
                settings.Video ?? VideoOptions.Defaults, settings.LogoPath, settings.MaxImageWidth, settings.Markdown ?? MarkdownOptions.Defaults,
                JpegQuality: settings.JpegQuality, Look: settings.Look, WebP: settings.WebPImages), progress is null ? null
                    : new RenderShare(progress, session.Steps.Count(s => s.HasScreenshot), order.Format == ExportFormat.Mp4 && settings.Video?.Megabytes is not null), ct).ConfigureAwait(false);
            if (told.Count > 0) result = result with { Note = string.Join('\n', new[] { result.Note }.Where(n => !string.IsNullOrEmpty(n)).Concat(told)) };
            return (result, session.Steps.Count);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>A guide saved like this shows its screenshots.</summary>
    internal static bool ShowsPictures(ExportFormat form) => form is not (ExportFormat.Text or ExportFormat.Json or ExportFormat.Automation or ExportFormat.Wav or ExportFormat.M4a);

    /// <summary>"3 places look private: e-mail address (step 2), word from your list (steps 4 and 7)". What was found is not repeated.</summary>
    internal static string Told(IReadOnlyList<PrivacyFinding> found) =>
        T(found.Count, $"1 place looks private: {PrivacyHiding.Places(found)}", $"{found.Count} places look private: {PrivacyHiding.Places(found)}");

}
