using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;

namespace ClickTrail.Export;

public enum ExportFormat
{
    /// <summary>The reference format: a ZIP archive containing an MHTML (.mht) document.</summary>
    MhtmlZip,
    /// <summary>A folder "name/" containing "name.md" and "screenshots/step-NNNN.png".</summary>
    Markdown,
    /// <summary>The Markdown folder packaged in a ZIP archive with the same relative paths.</summary>
    MarkdownZip,
    /// <summary>A DOCX word-processing document with the screenshots embedded.</summary>
    Docx,
    /// <summary>A PDF document (A4) with the screenshots embedded.</summary>
    Pdf,
    /// <summary>One self-contained web page (screenshots embedded), viewable offline in any browser.</summary>
    Html,
    /// <summary>A ZIP archive with "name/name.html" and "name/screenshots/step-NNNN.png" (relative links).</summary>
    HtmlZip,
    /// <summary>Plain text (UTF-8) for tickets, chat and e-mail.</summary>
    Text,
    /// <summary>A ClickTrail project (".ctrail") that can be opened again and edited.</summary>
    Project,
    /// <summary>Steps as JSON for AI assistants and scripts (schema clicktrail.steps.v1), without screenshots.</summary>
    Json,
    /// <summary>A video made from the steps (MP4), with chapters and captions next to it.</summary>
    Mp4,
    /// <summary>An animated GIF made from the steps.</summary>
    Gif,
    /// <summary>The sound track of the video made from the steps (narration and click sounds) as a WAV file.</summary>
    Wav,
}

/// <summary>Makes a video or animated GIF from the steps (needs drawing and an encoder, so it lives in the Windows layer).</summary>
public interface IVideoWriter
{
    /// <summary>Writes the video, GIF or sound track; returns the timeline used (steps last longer when narration needs it).</summary>
    Core.Video.VideoPlan Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots, ExportFormat format,
        Core.Video.VideoOptions options, IProgress<int>? progress, CancellationToken ct);
}

/// <summary>Short names of the save types (command line and organisation policy) and the type for a file name.</summary>
public static class ExportFormats
{
    public static string Name(ExportFormat f) => f switch
    {
        ExportFormat.MhtmlZip => "mht",
        ExportFormat.Markdown => "md",
        ExportFormat.MarkdownZip => "mdzip",
        ExportFormat.Docx => "docx",
        ExportFormat.Pdf => "pdf",
        ExportFormat.Html => "html",
        ExportFormat.HtmlZip => "htmlzip",
        ExportFormat.Text => "txt",
        ExportFormat.Project => "ctrail",
        ExportFormat.Json => "json",
        ExportFormat.Mp4 => "mp4",
        ExportFormat.Gif => "gif",
        ExportFormat.Wav => "wav",
        _ => f.ToString().ToLowerInvariant(),
    };

    /// <summary>The type chosen by a file's extension (".zip" is the web archive in a ZIP, as in the old recorder).</summary>
    public static ExportFormat? ForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".zip" => ExportFormat.MhtmlZip,
        ".md" => ExportFormat.Markdown,
        ".docx" => ExportFormat.Docx,
        ".pdf" => ExportFormat.Pdf,
        ".html" or ".htm" => ExportFormat.Html,
        ".txt" => ExportFormat.Text,
        ".json" => ExportFormat.Json,
        ".ctrail" => ExportFormat.Project,
        ".mp4" => ExportFormat.Mp4,
        ".gif" => ExportFormat.Gif,
        ".wav" => ExportFormat.Wav,
        _ => null,
    };
}

/// <param name="DestinationPath">The path chosen in the Save dialog (".zip" or ".md").</param>
/// <param name="OverwriteConfirmed">True only when the user explicitly confirmed replacing an existing file.</param>
/// <param name="Composition">A composed video to render (MP4 or WAV); when null and the video style is "tutorial", one is drafted.</param>
/// <param name="JpegQuality">1–100: screenshots in documents are saved as JPEG with this quality (smaller files); 0 keeps PNG.
/// Projects and videos always use the originals.</param>
/// <param name="Source">The file the composition was read from: never written over, even when it sits where the video's own
/// copy of its composition (name.video.json) would go.</param>
public sealed record ExportRequest(RecordingSession Session, string DestinationPath, ExportFormat Format, bool OverwriteConfirmed = false,
    Core.Video.VideoOptions? Video = null, string? Logo = null, int MaxImageWidth = 0, Core.Settings.MarkdownOptions? Markdown = null,
    Core.Video.VideoComposition? Composition = null, int JpegQuality = 0, string? Source = null);

/// <summary>
/// A composed video's timeline and how long each scene's narration lasts (by scene index); the loudness report of its
/// sound track; the voice, music and effects on their own when they were asked for; for a check render, the text
/// outside the safe areas; how long its sound track is (null for none, to check the finished file against); and how
/// many seconds of it were made before and used again.
/// </summary>
/// <remarks>
/// <c>Extras</c>: the other sound tracks (the narration in other languages, the audio description), coded and ready to
/// add to the video. <c>CaptionsOnTop</c>: the scenes whose captions the picture shows at the top.
/// </remarks>
public sealed record ComposedVideo(Core.Video.CompositionTimeline Timeline, IReadOnlyDictionary<int, double> NarrationSeconds,
    string? Loudness = null, IReadOnlyList<SoundStem>? Stems = null, string? SafeAreas = null, double? SoundSeconds = null, double ReusedSeconds = 0,
    string? Note = null, IReadOnlyList<ExtraSound>? Extras = null, IReadOnlySet<int>? CaptionsOnTop = null);

public enum ExtraSoundKind { Language, Description }

/// <summary>
/// One more sound track for the video: its language code, its name as players list it, what it is, the sound coded
/// as AAC in an .m4a, and (for another language) the captions of what it says.
/// </summary>
public sealed record ExtraSound(string Code, string Name, ExtraSoundKind Kind, byte[] M4a, IReadOnlyList<Core.Video.CaptionCue>? Cues = null);

/// <summary>One part of a sound track on its own ("voice", "music" or "effects"): 16-bit samples, channels interleaved.</summary>
public sealed record SoundStem(string Name, short[] Samples, int Channels);

/// <summary>Renders a <see cref="Core.Video.VideoComposition"/> (layers, voice-over, effects) as MP4, or its sound alone as WAV.</summary>
public interface ICompositionWriter
{
    /// <summary>The voices narration can use.</summary>
    IReadOnlyList<string> Voices { get; }

    /// <param name="session">The recording the step scenes come from (null when there are none).</param>
    /// <param name="screenshots">Screenshot files by step number.</param>
    /// <param name="watch">Where to keep the video made so far while the rest is made (deleted at the end); null for nowhere.</param>
    ComposedVideo WriteComposition(Stream destination, Core.Video.VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, bool soundOnly, IProgress<int>? progress, CancellationToken ct, string? watch = null);

    /// <summary>A 1280 × 720 PNG thumbnail in the composition's look: a large title (and a smaller line above it).</summary>
    void WriteThumbnail(Stream png, Core.Video.VideoComposition composition, string title, string? subtitle);

    /// <summary>How long each scene's narration lasts, in seconds, as it will be heard; null when not known.</summary>
    IReadOnlyDictionary<int, double>? NarrationSeconds(Core.Video.VideoComposition composition, CancellationToken ct) => null;

    /// <summary>
    /// Makes the composition's speech ahead of its render and keeps it, so the render finds it ready. Can run while
    /// another video is being rendered. Writers that keep no speech do nothing.
    /// </summary>
    void PrepareSpeech(Core.Video.VideoComposition composition, CancellationToken ct) { }

    /// <summary>
    /// The thumbnails the composition asks for (1280 × 720 PNGs, in order), adding to <paramref name="notes"/> any that
    /// will be hard to read at list size; none when it asks for none.
    /// </summary>
    IReadOnlyList<byte[]> MakeThumbnails(Core.Video.VideoComposition composition, RecordingSession? session,
        IReadOnlyDictionary<int, string> screenshots, List<string> notes) => Array.Empty<byte[]>();

    /// <summary>A PNG showing thumbnails side by side at the sizes they are seen at in lists; null when it cannot be made.</summary>
    byte[]? CompareSheet(IReadOnlyList<byte[]> thumbnails) => null;

    /// <summary>
    /// How the video's text will read, from frames drawn at a few moments of each scene (without rendering the video):
    /// text too small for a phone, covered by something drawn over it, or too faint, and code made small by one long
    /// line. One finding each, with its scene and time; none when nothing is wrong or this writer cannot draw.
    /// </summary>
    IReadOnlyList<Core.Video.ContentNote> CheckLook(Core.Video.CompositionTimeline timeline, CancellationToken ct) => Array.Empty<Core.Video.ContentNote>();

    /// <summary>Stills of the video at <paramref name="times"/> (seconds), <paramref name="width"/> wide, as JPEG; null where one cannot be drawn.</summary>
    IReadOnlyList<byte[]?> Stills(Core.Video.CompositionTimeline timeline, IReadOnlyList<double> times, int width, CancellationToken ct) =>
        times.Select(_ => (byte[]?)null).ToList();

    /// <summary>The spelling checker of this computer for a language (a tag such as "en-IN"); null when there is none.</summary>
    Func<string, IReadOnlyList<Core.Video.Misspelling>>? Spelling(string? language) => null;
}

/// <summary>Shrinks a PNG to a maximum width (keeps its proportions); returns false when it could not.</summary>
public interface IImageResizer
{
    bool Resize(string sourcePng, int maxWidth, string targetPng);

    /// <summary>
    /// Writes <paramref name="sourcePng"/> to <paramref name="target"/>, no wider than <paramref name="maxWidth"/> (0: any
    /// width), as JPEG with <paramref name="jpegQuality"/> (1–100) or, when it is 0, as PNG. Returns false when it could not.
    /// </summary>
    bool Encode(string sourcePng, int maxWidth, int jpegQuality, string target) => jpegQuality <= 0 && maxWidth > 0 && Resize(sourcePng, maxWidth, target);
}

/// <param name="OutputPath">The Markdown file, ZIP file, or MHT ZIP that was created.</param>
/// <param name="Note">Something worth knowing about how the file was made, in a sentence (part of a video used again, say).</param>
/// <param name="Files">For a video: the files written beside it, in the order written.</param>
public sealed record ExportResult(string OutputPath, int ScreenshotsWritten, int StepsWithoutScreenshot, string? Note = null,
    IReadOnlyList<string>? Files = null);

public enum ExportError { DestinationExists, FolderUnavailable, AccessDenied, DiskFull, InvalidName, WriteFailed }

public sealed class ExportException : Exception
{
    public ExportException(ExportError error, string message, Exception? inner = null) : base(message, inner) => Error = error;
    public ExportError Error { get; }
}

public interface IExportService
{
    /// <summary>
    /// Exports to a staging location next to the destination and commits only after the output is complete and
    /// verified. On cancellation or failure the staging data is removed and nothing is left at the destination.
    /// Session assets are never modified.
    /// </summary>
    Task<ExportResult> ExportAsync(ExportRequest request, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}

public sealed class RecordingExporter : IExportService
{
    private readonly IRecordingStore _store;

    private readonly IVideoWriter? _video;
    private readonly IImageResizer? _resizer;
    private readonly IPdfFontProvider? _fonts;

    public RecordingExporter(IRecordingStore store, IVideoWriter? video = null, IImageResizer? resizer = null, IPdfFontProvider? fonts = null)
    {
        _store = store;
        _video = video;
        _resizer = resizer;
        _fonts = fonts;
    }

    /// <summary>Per export: the logo, the width limit and a folder for shrunk copies (one export runs on one thread).</summary>
    private sealed class ExportContext
    {
        public string? Logo;
        public int MaxWidth;
        public int JpegQuality;
        public Core.Settings.MarkdownOptions? Markdown;
        public string? TempFolder;
        public Dictionary<string, string> Resized { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    [ThreadStatic] private static ExportContext? _context;

    /// <summary>Test hook: called after staging is complete and before commit.</summary>
    internal Action<string>? BeforeCommit { get; set; }

    public Task<ExportResult> ExportAsync(ExportRequest request, IProgress<int>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Export(request, progress, cancellationToken), CancellationToken.None);

    /// <summary>Where a Markdown export for the chosen path will be written (folder and .md file).</summary>
    public static (string Folder, string MarkdownFile, string Name) MarkdownTarget(string chosenPath)
    {
        var full = Path.GetFullPath(chosenPath);
        var dir = Path.GetDirectoryName(full) ?? throw new ExportException(ExportError.InvalidName, "The destination is not valid.");
        var name = ExportNaming.SafeName(Path.GetFileNameWithoutExtension(full));
        var folder = Path.Combine(dir, name);
        return (folder, Path.Combine(folder, name + ".md"), name);
    }

    /// <summary>Formats whose screenshots are pictures in a document (where a size limit and JPEG make sense).</summary>
    internal static bool ForDocuments(ExportFormat f) =>
        f is not (ExportFormat.Project or ExportFormat.Mp4 or ExportFormat.Gif or ExportFormat.Wav or ExportFormat.Json or ExportFormat.Text);

    private ExportResult Export(ExportRequest request, IProgress<int>? progress, CancellationToken ct)
    {
        _context = new ExportContext
        {
            Logo = request.Logo is { } logo && File.Exists(logo) && logo.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                   && request.Format is not (ExportFormat.Project or ExportFormat.Mp4 or ExportFormat.Gif or ExportFormat.Wav) ? logo : null,
            // Smaller pictures are for documents. A video is drawn from the full screenshots (shrunk ones look soft
            // when the video is larger), a project keeps them as recorded, and text has none.
            MaxWidth = ForDocuments(request.Format) ? request.MaxImageWidth : 0,
            JpegQuality = ForDocuments(request.Format) ? Math.Clamp(request.JpegQuality, 0, 100) : 0,
            Markdown = request.Markdown,
        };
        try
        {
            return ExportCore(request, progress, ct);
        }
        finally
        {
            if (_context.TempFolder is { } t)
            {
                try { Directory.Delete(t, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _context = null;
        }
    }

    /// <summary>
    /// A copy no wider than the limit (and JPEG when asked), made once per export; the original when no change is needed
    /// or possible. Writers tell PNG from JPEG by the file's content (<see cref="ExportImages"/>).
    /// </summary>
    private string Shrunk(string path, int maxWidth, int jpegQuality = 0)
    {
        var ctx = _context;
        if (ctx is null || _resizer is null || ExportImages.IsJpeg(path)) return path;
        bool shrink = maxWidth > 0 && PngSize(path) is { } size && size.Width > maxWidth;
        if (!shrink && jpegQuality <= 0) return path;
        if (ctx.Resized.TryGetValue(path, out var done)) return done;
        ctx.TempFolder ??= Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ClickTrail-export-" + Guid.NewGuid().ToString("N"))).FullName;
        var target = Path.Combine(ctx.TempFolder, ctx.Resized.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (jpegQuality > 0 ? ".jpg" : ".png"));
        var result = _resizer.Encode(path, shrink ? maxWidth : 0, jpegQuality, target) ? target : path;
        ctx.Resized[path] = result;
        return result;
    }

    private ExportResult ExportCore(ExportRequest request, IProgress<int>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string full;
        try
        {
            full = Path.GetFullPath(request.DestinationPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ExportException(ExportError.InvalidName, "The file name is not valid.", ex);
        }
        var dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            throw new ExportException(ExportError.FolderUnavailable, "The destination folder does not exist or is not available.");

        // Steps the user left out are not part of any export; a project keeps everything (it is for editing later).
        if (request.Format != ExportFormat.Project) request = request with { Session = request.Session.ForExport() };

        try
        {
            return request.Format switch
            {
                ExportFormat.Markdown => ExportMarkdownFolder(request.Session, full, progress, ct),
                ExportFormat.MarkdownZip => ExportZip(request.Session, full, request.OverwriteConfirmed, markdown: true, progress, ct),
                ExportFormat.Docx => ExportSingleFile(request.Session, full, ".docx", request.OverwriteConfirmed,
                    (stream, sources, notes) => DocxDocumentWriter.Write(stream, request.Session, sources, notes, ct, progress), ct),
                ExportFormat.Pdf => ExportSingleFile(request.Session, full, ".pdf", request.OverwriteConfirmed,
                    (stream, sources, notes) => PdfDocumentWriter.Write(stream, request.Session, sources, notes, ct, progress, _fonts), ct),
                ExportFormat.Html => ExportSingleFile(request.Session, full, ".html", request.OverwriteConfirmed,
                    (stream, sources, notes) => WriteSelfContainedHtml(stream, request.Session, sources, notes, ct, progress), ct),
                ExportFormat.Text => ExportSingleFile(request.Session, full, ".txt", request.OverwriteConfirmed,
                    (stream, _, _) => stream.Write(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(PlainTextDocumentWriter.Write(request.Session))).ToArray()), ct),
                ExportFormat.Mp4 or ExportFormat.Gif or ExportFormat.Wav => ExportVideo(request, full, progress, ct),
                ExportFormat.Json => ExportSingleFile(request.Session, full, ".json", request.OverwriteConfirmed,
                    (stream, _, _) => stream.Write(Encoding.UTF8.GetBytes(Ai.StepsJson.Write(request.Session))), ct),
                ExportFormat.Project => ExportSingleFile(request.Session, full, ProjectFile.Extension, request.OverwriteConfirmed,
                    (stream, sources, _) => ProjectFile.Write(stream, request.Session, sources, ct), ct),
                ExportFormat.HtmlZip => ExportSingleFile(request.Session, full, ".zip", request.OverwriteConfirmed,
                    (stream, sources, notes) => WriteHtmlZip(stream, request.Session, ExportNaming.SafeName(Path.GetFileNameWithoutExtension(full)),
                        sources, notes, ct, progress), ct),
                _ => ExportZip(request.Session, full, request.OverwriteConfirmed, markdown: false, progress, ct),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ExportException)
        {
            throw Translate(ex);
        }
    }

    internal static ExportException Translate(Exception ex) => ex switch
    {
        UnauthorizedAccessException => new(ExportError.AccessDenied, "You do not have permission to save in this location.", ex),
        IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 => new(ExportError.DiskFull, "There is not enough space on the disk.", ex),
        DirectoryNotFoundException or DriveNotFoundException => new(ExportError.FolderUnavailable, "The destination folder is not available.", ex),
        _ => new(ExportError.WriteFailed, "The recording could not be saved: " + ex.Message, ex),
    };

    // ------------------------------------------------------------------ source screenshots

    /// <summary>Collects the screenshots that really exist in the session store, with explanations for any that vanished.</summary>
    private (Dictionary<int, string> Files, Dictionary<int, string> MissingNotes) CollectScreenshots(RecordingSession session)
    {
        var files = new Dictionary<int, string>();
        var missing = new Dictionary<int, string>();
        foreach (var s in session.Steps)
        {
            if (!s.HasScreenshot) continue;
            var path = _store.ResolveScreenshot(session.Id, s.ScreenshotFile);
            if (path is not null && new FileInfo(path).Length > 0)
                files[s.Number] = Shrunk(path, _context?.MaxWidth ?? 0, _context?.JpegQuality ?? 0);
            else
                missing[s.Number] = "The screenshot file was missing from the recorder's session store when the recording was saved.";
        }
        // The logo travels as image 0: writers that have a title page put it above the title.
        if (_context?.Logo is { } logo) files[0] = Shrunk(logo, 600);
        return (files, missing);
    }

    // ------------------------------------------------------------------ Markdown folder

    private ExportResult ExportMarkdownFolder(RecordingSession session, string chosenPath, IProgress<int>? progress, CancellationToken ct)
    {
        var (folder, mdFile, name) = MarkdownTarget(chosenPath);
        var parent = Path.GetDirectoryName(folder)!;
        if (Directory.Exists(folder) || File.Exists(folder))
            throw new ExportException(ExportError.DestinationExists,
                $"A file or folder named \"{name}\" already exists in this location. Choose a different name.");

        var staging = Path.Combine(parent, $".{name}.partial-{Guid.NewGuid():N}");
        try
        {
            var stagedDir = Directory.CreateDirectory(staging);
            stagedDir.Attributes |= FileAttributes.Hidden;
            var (written, notes) = StageMarkdown(session, staging, name, progress, ct);

            ct.ThrowIfCancellationRequested();
            Verify(staging, name, written);
            BeforeCommit?.Invoke(staging);
            ct.ThrowIfCancellationRequested();

            if (Directory.Exists(folder) || File.Exists(folder))
                throw new ExportException(ExportError.DestinationExists,
                    $"A file or folder named \"{name}\" was created in this location while saving. Choose a different name.");
            ClickTrail.Core.Storage.ResilientIO.Run(() => Directory.Move(staging, folder));
            new DirectoryInfo(folder).Attributes &= ~FileAttributes.Hidden;
            return new ExportResult(mdFile, written.Count, session.Steps.Count - written.Count);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    /// <summary>Writes "name.md" and "screenshots/" into <paramref name="root"/>. Returns the step numbers written.</summary>
    private (Dictionary<int, (long Length, string Name)> Written, Dictionary<int, string> Notes) StageMarkdown(RecordingSession session, string root, string name,
        IProgress<int>? progress, CancellationToken ct)
    {
        var (sources, notes) = CollectScreenshots(session);
        var written = new Dictionary<int, (long Length, string Name)>();
        if (sources.Count > 0) Directory.CreateDirectory(Path.Combine(root, ExportNaming.ScreenshotFolder));
        int done = 0;
        foreach (var (number, source) in sources.OrderBy(p => p.Key))
        {
            ct.ThrowIfCancellationRequested();
            var fileName = ExportNaming.ScreenshotFileName(number, ExportImages.Extension(source));
            var target = ExportNaming.EnsureInside(root, Path.Combine(root, ExportNaming.ScreenshotFolder, fileName));
            ClickTrail.Core.Storage.ResilientIO.Run(() => File.Copy(source, target, overwrite: false));
            written[number] = (new FileInfo(source).Length, fileName);
            progress?.Report(++done);
        }
        var markdown = MarkdownDocumentWriter.Write(session, written.Keys.ToHashSet(), notes, _context?.Markdown,
            written.ToDictionary(p => p.Key, p => ExportNaming.ScreenshotFolder + "/" + p.Value.Name));
        var mdPath = ExportNaming.EnsureInside(root, Path.Combine(root, name + ".md"));
        WriteAllTextDurable(mdPath, markdown);
        // The same steps as structured data next to the Markdown, for assistants and scripts.
        var json = Ai.StepsJson.Write(session, s => written.TryGetValue(s.Number, out var shot)
            ? ExportNaming.ScreenshotFolder + "/" + shot.Name : null);
        WriteAllTextDurable(ExportNaming.EnsureInside(root, Path.Combine(root, name + ".steps.json")), json);
        return (written, notes);
    }

    private static void Verify(string root, string name, IReadOnlyDictionary<int, (long Length, string Name)> written)
    {
        var md = Path.Combine(root, name + ".md");
        if (!File.Exists(md) || new FileInfo(md).Length == 0)
            throw new ExportException(ExportError.WriteFailed, "The Markdown file could not be verified after writing.");
        foreach (var (number, (length, fileName)) in written)
        {
            var img = Path.Combine(root, ExportNaming.ScreenshotFolder, fileName);
            var info = new FileInfo(img);
            if (!info.Exists || info.Length != length)
                throw new ExportException(ExportError.WriteFailed, $"The screenshot for step {number} could not be verified after writing.");
        }
    }

    // ------------------------------------------------------------------ ZIP (Markdown or MHTML)

    private ExportResult ExportZip(RecordingSession session, string zipPath, bool overwriteConfirmed, bool markdown,
        IProgress<int>? progress, CancellationToken ct)
    {
        if (!zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) zipPath += ".zip";
        if (Directory.Exists(zipPath))
            throw new ExportException(ExportError.DestinationExists, "A folder with this name already exists. Choose a different name.");
        if (File.Exists(zipPath) && !overwriteConfirmed)
            throw new ExportException(ExportError.DestinationExists, "A file with this name already exists. Choose a different name.");

        var dir = Path.GetDirectoryName(zipPath)!;
        var name = ExportNaming.SafeName(Path.GetFileNameWithoutExtension(zipPath));
        var temp = Path.Combine(dir, $".{name}.partial-{Guid.NewGuid():N}.zip");
        try
        {
            int screenshots, without;
            var entryTime = session.StartedAt;
            if (entryTime.Year < 1980) entryTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

            if (markdown)
            {
                // Straight into the archive: each screenshot is read once, not copied to a folder first and again
                // from there. The same files as a Markdown folder, the steps as data included.
                var (sources, notes) = CollectScreenshots(session);
                var files = sources.ToDictionary(p => p.Key, p => ExportNaming.ScreenshotFileName(p.Key, ExportImages.Extension(p.Value)));
                screenshots = sources.Count;
                without = session.Steps.Count - sources.Count;
                using var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    AddText(zip, name + "/" + name + ".md", MarkdownDocumentWriter.Write(session, files.Keys.ToHashSet(), notes, _context?.Markdown,
                        files.ToDictionary(p => p.Key, p => ExportNaming.ScreenshotFolder + "/" + p.Value)), entryTime);
                    AddText(zip, name + "/" + name + ".steps.json", Ai.StepsJson.Write(session, s => files.TryGetValue(s.Number, out var shot)
                        ? ExportNaming.ScreenshotFolder + "/" + shot : null), entryTime);
                    int done = 0;
                    foreach (var (number, source) in sources.OrderBy(p => p.Key))
                    {
                        ct.ThrowIfCancellationRequested();
                        AddFile(zip, name + "/" + ExportNaming.ScreenshotFolder + "/" + files[number], source, entryTime);
                        progress?.Report(++done);
                    }
                }
                fs.Flush(flushToDisk: true);
            }
            else
            {
                var (sources, _) = CollectScreenshots(session);
                screenshots = sources.Count;
                without = session.Steps.Count - sources.Count;
                using var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = zip.CreateEntry(name + ".mht", CompressionLevel.Optimal);
                    entry.LastWriteTime = entryTime;
                    using var es = entry.Open();
                    MhtmlDocumentWriter.Write(es, session, sources, ct, progress);
                }
                fs.Flush(flushToDisk: true);
            }

            ct.ThrowIfCancellationRequested();
            using (var check = ZipFile.OpenRead(temp))
            {
                if (check.Entries.Count == 0) throw new ExportException(ExportError.WriteFailed, "The archive could not be verified after writing.");
            }
            BeforeCommit?.Invoke(temp);
            ct.ThrowIfCancellationRequested();
            if (File.Exists(zipPath) && !overwriteConfirmed)
                throw new ExportException(ExportError.DestinationExists, "A file with this name was created while saving. Choose a different name.");
            ClickTrail.Core.Storage.ResilientIO.Run(() => File.Move(temp, zipPath, overwrite: overwriteConfirmed));
            return new ExportResult(zipPath, screenshots, without);
        }
        catch
        {
            TryDeleteFile(temp);
            throw;
        }
    }

    // ------------------------------------------------------------------ single-file formats (DOCX, PDF, HTML, HTML ZIP)

    /// <summary>
    /// Writes one output file through a hidden temporary file next to the destination, verifies it, and commits it with
    /// a single rename — the same guarantees as the other formats: nothing half-written is ever left at the destination.
    /// </summary>
    /// <summary>The video (or GIF, or sound track), plus for MP4: chapters (.chapters.vtt), captions (.srt) and chapter timestamps (.chapters.txt).</summary>
    private ExportResult ExportVideo(ExportRequest request, string path, IProgress<int>? progress, CancellationToken ct)
    {
        if (_video is null) throw new ExportException(ExportError.WriteFailed, "Videos cannot be made here.");
        var options = request.Video ?? Core.Video.VideoOptions.Defaults;
        string ext = request.Format switch { ExportFormat.Gif => ".gif", ExportFormat.Wav => ".wav", _ => ".mp4" };
        if (_video is ICompositionWriter composer && request.Format is ExportFormat.Mp4 or ExportFormat.Wav
            && (request.Composition is not null || options.Style == Core.Video.VideoStyle.Tutorial))
            return ExportComposition(composer, request, options, path, ext, progress, ct);
        Core.Video.VideoPlan? plan = null;
        var result = ExportSingleFile(request.Session, path, ext, request.OverwriteConfirmed,
            (stream, sources, _) => plan = _video.Write(stream, request.Session, sources, request.Format, options, progress, ct), ct,
            temp => { if (request.Format == ExportFormat.Mp4 && plan is not null) AddCaptionTrack(temp, Core.Video.VideoText.Captions(plan), showByDefault: false); });
        if (request.Format == ExportFormat.Mp4 && plan is not null)
        {
            var stem = Path.Combine(Path.GetDirectoryName(result.OutputPath)!, Path.GetFileNameWithoutExtension(result.OutputPath));
            try
            {
                WriteCompanion(stem + ".chapters.vtt", Core.Video.VideoText.Chapters(plan));
                WriteCompanion(stem + ".srt", Core.Video.VideoText.Captions(plan));
                WriteCompanion(stem + ".chapters.txt", Core.Video.VideoText.Timestamps(plan));
            }
            catch (IOException) { /* the video itself is saved; the extras are a bonus */ }
        }
        return result;
    }

    /// <summary>
    /// A composed video: drafted from the steps in the chosen persona when none is given. Beside an MP4: chapters,
    /// subtitles of what the voice says, chapter times for a video description, and the composition itself
    /// (.video.json) so it can be changed and made again.
    /// </summary>
    private ExportResult ExportComposition(ICompositionWriter composer, ExportRequest request, Core.Video.VideoOptions options, string path, string ext,
        IProgress<int>? progress, CancellationToken ct)
    {
        var composition = request.Composition;
        if (composition is null)
        {
            var (shots, _) = CollectScreenshots(request.Session);
            var persona = Core.Video.Personas.Find(options.Persona, Core.Video.Personas.Load(Core.Video.Personas.DefaultFolder)) ?? Core.Video.Personas.Default;
            composition = Core.Video.Composer.Draft(request.Session, s => shots.TryGetValue(s.Number, out var f) ? PngSize(f) : null, persona, options,
                options.Voice ?? (persona.Voice is { } v && composer.Voices.Contains(v) ? v : null));
            if (options.Template is { Length: > 0 } template)
            {
                try { composition = Core.Video.Composer.WithTemplate(composition, template); }
                catch (InvalidDataException ex) { throw new ExportException(ExportError.WriteFailed, ex.Message, ex); }
            }
        }
        ComposedVideo? made = null;
        IReadOnlyList<byte[]> thumbnails = Array.Empty<byte[]>();
        byte[]? cover = null;
        var notes = new List<string>();
        var target = path.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? path : path + ext;
        var watch = request.Format == ExportFormat.Mp4
            ? Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".so-far.mp4") : null;
        // The files beside the video an earlier one of this name left (not the composition this one is made from):
        // replaced only with leave, like the video itself; and those this render does not make again are taken away
        // after it, so none is taken for this video's.
        string? source = request.Source is { Length: > 0 } from ? Path.GetFullPath(from) : null;
        var older = SideFiles(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, Path.GetFileNameWithoutExtension(target)), composition,
                request.Format == ExportFormat.Mp4)
            .Where(f => File.Exists(f) && !string.Equals(f, source, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!request.OverwriteConfirmed && older.Count > 0)
            throw new ExportException(ExportError.DestinationExists,
                $"\"{Path.GetFileName(older[0])}\"{(older.Count > 1 ? $" and {older.Count - 1} more files" : "")} from an earlier video of this name would be replaced. " +
                "Choose a different name, or allow replacing files.");
        var written = new List<string>();
        void Companion(string file, string text) { WriteCompanion(file, text); written.Add(file); }
        void Bytes(string file, byte[] data) { WriteBytes(file, data); written.Add(file); }
        var result = ExportSingleFile(request.Session, path, ext, request.OverwriteConfirmed,
            (stream, sources, _) =>
            {
                made = composer.WriteComposition(stream, composition, request.Session, sources, request.Format == ExportFormat.Wav, progress, ct, watch);
                if (request.Format == ExportFormat.Mp4) (thumbnails, cover) = Thumbnails(composer, composition, request.Session, sources, notes);
            }, ct,
            temp =>
            {
                if (request.Format != ExportFormat.Mp4 || made is null) return;
                AddCaptionTrack(temp, Core.Video.CaptionFiles.Srt(Cues(made)), showByDefault: !composition.Canvas.Captions,
                    Core.Video.LanguageCodes.ThreeLetters(composition.Language ?? "en"));
                AddDetails(temp, composition, made, cover);
                // Sound and picture checked in the file as it will be saved: every frame there, and the sound as long as made.
                if (Core.Video.Mp4Pieces.SyncProblem(temp, made.Timeline.FrameCount, composition.Canvas.Fps, made.SoundSeconds) is { } problem)
                    throw new ExportException(ExportError.WriteFailed, "The video was made but failed its final check: " + problem);
                AddExtraSounds(temp, made, notes);
            });
        if (made is { ReusedSeconds: > 0 } again)
            result = result with { Note = string.Create(CultureInfo.InvariantCulture,
                $"{Math.Round(again.ReusedSeconds):0} of {Math.Round(again.Timeline.FrameCount / (double)composition.Canvas.Fps):0} seconds of the video were already made and were used again.") };
        if (made?.Note is { } coded) notes.Insert(0, coded);
        if (made is not null && request.Format == ExportFormat.Mp4 && Core.Video.CaptionFiles.ReadingNote(Cues(made)) is { } reading) notes.Add(reading);
        // Private details a viewer would see or hear: said every time, as the video is about to be shared.
        if (made is not null && Core.Video.ContentChecks.PrivateDetails(composition, made.Timeline) is { Count: > 0 } secret)
            notes.Add(secret.Count == 1 ? "Check before sharing: " + secret[0].Text
                : string.Create(CultureInfo.InvariantCulture, $"Check before sharing: {secret[0].Text} ({secret.Count} private details in all; check_video lists them)."));
        if (notes.Count > 0) result = result with { Note = string.Join(" ", new[] { result.Note }.OfType<string>().Concat(notes)) };
        if (made is not null)
        {
            var stem = Path.Combine(Path.GetDirectoryName(result.OutputPath)!, Path.GetFileNameWithoutExtension(result.OutputPath));
            try
            {
                if (request.Format == ExportFormat.Mp4)
                {
                    Companion(stem + ".chapters.vtt", made.Timeline.Chapters());
                    // The captions as files: SubRip, WebVTT with their look, TTML, and the narration as plain text.
                    var cues = Cues(made);
                    Companion(stem + ".srt", Core.Video.CaptionFiles.Srt(cues));
                    Companion(stem + ".vtt", Core.Video.CaptionFiles.WebVtt(cues, composition));
                    Companion(stem + ".ttml", Core.Video.CaptionFiles.Ttml(cues, composition));
                    Companion(stem + ".transcript.txt", Core.Video.CaptionFiles.Transcript(made.Timeline));
                    // The key terms and what they mean, for the description.
                    if (composition.Terms is { Count: > 0 })
                        Companion(stem + ".glossary.txt", Core.Video.KeyTerms.Glossary(made.Timeline.TermTimes()));
                    // Handouts for viewers: a cheat sheet and practice files, when the composition asks for them.
                    if (composition.CheatSheet)
                    {
                        using var handout = new MemoryStream();
                        PdfDocumentWriter.WriteSheet(handout, composition.Title ?? "Cheat sheet", Core.Video.Handouts.SheetLine(composition), Core.Video.Handouts.CheatSheet(composition), _fonts, ct);
                        Bytes(stem + ".cheatsheet.pdf", handout.ToArray());
                    }
                    if (composition.Practice)
                        foreach (var file in Core.Video.Handouts.Practice(composition))
                        {
                            var place = Path.GetFullPath(Path.Combine(stem + ".practice", file.Path));
                            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                            Companion(place, file.Text);
                        }
                    // Each other sound track as a file of its own too (video sites take extra languages as separate
                    // sound files), with its captions.
                    foreach (var extra in made.Extras ?? Array.Empty<ExtraSound>())
                    {
                        string tag = extra.Kind == ExtraSoundKind.Description ? "described" : extra.Code;
                        Bytes(stem + "." + tag + ".m4a", extra.M4a);
                        if (extra.Cues is { Count: > 0 } said)
                        {
                            Companion(stem + "." + tag + ".srt", Core.Video.CaptionFiles.Srt(said));
                            Companion(stem + "." + tag + ".vtt", Core.Video.CaptionFiles.WebVtt(said, composition, extra.Code));
                        }
                    }
                    Companion(stem + ".chapters.txt", made.Timeline.Timestamps());
                    // A copy of the composition, unless that is where the one it was made from is kept.
                    if (!string.Equals(Path.GetFullPath(stem + ".video.json"), source, StringComparison.OrdinalIgnoreCase))
                        Companion(stem + ".video.json", composition.ToJson());
                    if (made.SafeAreas is { } safe) Companion(stem + ".safe-areas.txt", safe);
                    // For putting it on a video site: the description to paste, and the checks, card times and credits.
                    var description = Core.Video.PublishSheet.Description(composition, made.Timeline);
                    Companion(stem + ".description.txt", description);
                    Companion(stem + ".publish.txt", Core.Video.PublishSheet.Sheet(composition, made.Timeline, description, Path.GetFileName(stem) + ".description.txt"));
                    // The thumbnails asked for, and a sheet comparing them at list sizes; otherwise the title card.
                    for (int i = 0; i < thumbnails.Count; i++)
                        Bytes(stem + (i == 0 ? ".thumbnail.png" : string.Create(CultureInfo.InvariantCulture, $".thumbnail-{i + 1}.png")), thumbnails[i]);
                    if (thumbnails.Count > 0 && composer.CompareSheet(thumbnails) is { } sheet) Bytes(stem + ".thumbnails.png", sheet);
                    else if (thumbnails.Count == 0 && cover is not null) Bytes(stem + ".thumbnail.png", cover);
                }
                // How loud each chapter is, and the voice, music and effects on their own when asked for.
                if (made.Loudness is { } loudness) Companion(stem + ".loudness.txt", loudness);
                foreach (var part in made.Stems ?? Array.Empty<SoundStem>())
                {
                    ResilientIO.WriteAtomic(stem + "." + part.Name + ".wav", s => Core.Video.PcmAudio.WriteWav(s, part.Samples, Core.Video.SoundTrack.SampleRate, part.Channels));
                    written.Add(stem + "." + part.Name + ".wav");
                }
                // Made again with fewer extras: what the earlier render left and this one did not make goes.
                foreach (var old in older)
                    if (!written.Any(w => string.Equals(Path.GetFullPath(w), old, StringComparison.OrdinalIgnoreCase))) TryDeleteFile(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the video itself is saved; the extras are a bonus */ }
            result = result with { Files = written };
        }
        return result;
    }

    /// <summary>
    /// The thumbnails the composition asks for and the cover picture (the first of them, or else the title card in the
    /// video's look). A thumbnail that cannot be made leaves a note; the video is saved all the same.
    /// </summary>
    private static (IReadOnlyList<byte[]> All, byte[]? Cover) Thumbnails(ICompositionWriter composer, Core.Video.VideoComposition composition,
        RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, List<string> notes)
    {
        try
        {
            var made = composition.Thumbnails is { Count: > 0 } ? composer.MakeThumbnails(composition, session, screenshots, notes) : Array.Empty<byte[]>();
            if (made.Count > 0) return (made, made[0]);
            if (composition.PlainTitle is not { Length: > 0 } title) return (made, null);
            using var png = new MemoryStream();
            composer.WriteThumbnail(png, composition, title, null);
            return (made, png.Length > 0 ? png.ToArray() : null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or ArgumentException or UnauthorizedAccessException
                                       or FormatException or System.Runtime.InteropServices.COMException)
        {
            notes.Add("The thumbnails could not be made (" + ex.Message + ").");
            return (Array.Empty<byte[]>(), null);
        }
    }

    /// <summary>
    /// Writes the video's details into the MP4: title, description, key words, chapters and cover picture. A video that
    /// can't take them is still saved without them.
    /// </summary>
    private static void AddDetails(string mp4, Core.Video.VideoComposition composition, ComposedVideo made, byte[]? cover)
    {
        try
        {
            Core.Video.Mp4Details.Write(mp4, new Core.Video.Mp4Info
            {
                Title = composition.PlainTitle,
                Description = Core.Video.PublishSheet.Description(composition, made.Timeline),
                Keywords = composition.Tags,
                Chapters = made.Timeline.ChapterList().Select(c => (c.Start, c.Label)).ToList(),
                Cover = cover,
                Tool = "ClickTrail",
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    private static void WriteBytes(string path, byte[] bytes) => ResilientIO.WriteAtomic(path, s => s.Write(bytes));

    /// <summary>
    /// Every file a render of this name may write beside the video (<paramref name="stem"/> is its path without the
    /// extension): for an .mp4 its captions, chapters, copies and thumbnails, and a sound track and captions for each
    /// language this composition or the earlier one (its .video.json) has; for either, the loudness and the stems.
    /// </summary>
    internal static List<string> SideFiles(string stem, Core.Video.VideoComposition now, bool mp4)
    {
        var names = new List<string> { ".loudness.txt", ".voice.wav", ".music.wav", ".effects.wav" };
        if (mp4)
        {
            names.AddRange(new[] { ".chapters.vtt", ".srt", ".vtt", ".ttml", ".transcript.txt", ".glossary.txt", ".chapters.txt", ".video.json", ".safe-areas.txt",
                                   ".description.txt", ".publish.txt", ".thumbnail.png", ".thumbnail-2.png", ".thumbnail-3.png", ".thumbnails.png",
                                   ".cheatsheet.pdf" });
            // The practice files this composition writes (paths made here, never taken from outside the folder).
            if (now.Practice)
                names.AddRange(Core.Video.Handouts.Practice(now).Select(f => ".practice" + Path.DirectorySeparatorChar + f.Path.Replace('/', Path.DirectorySeparatorChar)));
            var tags = new List<string> { "described" };
            tags.AddRange((now.Languages ?? new()).Select(l => l.Code));
            try
            {
                if (File.Exists(stem + ".video.json"))
                    tags.AddRange((Core.Video.VideoComposition.FromJson(File.ReadAllText(stem + ".video.json")).Languages ?? new()).Select(l => l.Code));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
            // Only what looks like a language code ("fr", "pt-BR"): a name from a file never reaches another folder.
            foreach (var tag in tags.Where(t => t is not null && LanguageTag.IsMatch(t)).Distinct(StringComparer.OrdinalIgnoreCase))
                names.AddRange(new[] { "." + tag + ".m4a", "." + tag + ".srt", "." + tag + ".vtt" });
        }
        return names.Select(n => Path.GetFullPath(stem + n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly System.Text.RegularExpressions.Regex LanguageTag = new(@"^(described|[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*)$");

    /// <summary>
    /// Adds the captions to the video as a track viewers can turn on, off or resize; shown at first only when the picture
    /// has no captions of its own. A video that can't take the track is still saved without it.
    /// </summary>
    private static void AddCaptionTrack(string mp4, string srt, bool showByDefault, string language = "eng")
    {
        try { Core.Video.Mp4Captions.Embed(mp4, Core.Video.Mp4Captions.ParseSrt(srt), showByDefault, language); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    /// <summary>The composed video's captions: the narration (named by speaker, placed where the picture shows them) and any sound cues.</summary>
    private static IReadOnlyList<Core.Video.CaptionCue> Cues(ComposedVideo made) =>
        Core.Video.CaptionFiles.Cues(made.Timeline, made.NarrationSeconds, top: made.CaptionsOnTop is { Count: > 0 } top ? i => top.Contains(i) : null);

    /// <summary>
    /// The other sound tracks go into the video, each in its language and with its name, and each language's captions
    /// as a caption track of its own. One that cannot be added is noted; the video is kept, and the sound is saved beside it.
    /// </summary>
    private static void AddExtraSounds(string mp4, ComposedVideo made, List<string> notes)
    {
        foreach (var extra in made.Extras ?? Array.Empty<ExtraSound>())
        {
            var m4a = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mp4))!, "." + Path.GetFileName(mp4) + "." + Guid.NewGuid().ToString("N") + ".m4a");
            try
            {
                File.WriteAllBytes(m4a, extra.M4a);
                string language = Core.Video.LanguageCodes.ThreeLetters(extra.Code);
                Core.Video.Mp4Pieces.AddSound(mp4, m4a, language, extra.Name);
                if (extra.Cues is { Count: > 0 } cues)
                    Core.Video.Mp4Captions.Embed(mp4, Core.Video.Mp4Captions.ParseSrt(Core.Video.CaptionFiles.Srt(cues)), showByDefault: false, language, extra.Name);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                notes.Add($"The {extra.Name} sound track could not be added to the video ({ex.Message}); it is saved beside it.");
            }
            finally
            {
                try { File.Delete(m4a); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Width and height from a PNG header (bytes 16-23), without decoding.</summary>
    internal static (int Width, int Height)? PngSize(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[24];
            if (fs.Read(head) != 24 || head[0] != 0x89 || head[1] != (byte)'P') return null;
            int w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[16..20]);
            int h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[20..24]);
            return w > 0 && h > 0 ? (w, h) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private ExportResult ExportSingleFile(RecordingSession session, string path, string extension, bool overwriteConfirmed,
        Action<Stream, IReadOnlyDictionary<int, string>, IReadOnlyDictionary<int, string>> write, CancellationToken ct,
        Action<string>? finish = null)
    {
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) path += extension;
        if (Directory.Exists(path))
            throw new ExportException(ExportError.DestinationExists, "A folder with this name already exists. Choose a different name.");
        if (File.Exists(path) && !overwriteConfirmed)
            throw new ExportException(ExportError.DestinationExists, "A file with this name already exists. Choose a different name.");

        var dir = Path.GetDirectoryName(path)!;
        var name = ExportNaming.SafeName(Path.GetFileNameWithoutExtension(path));
        var temp = Path.Combine(dir, $".{name}.partial-{Guid.NewGuid():N}{extension}");
        var (sources, notes) = CollectScreenshots(session);
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(fs, sources, notes);
                fs.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(temp);
            if (!info.Exists || info.Length == 0)
                throw new ExportException(ExportError.WriteFailed, "The file could not be verified after writing.");
            if (extension is ".docx" or ".zip" or ProjectFile.Extension)
            {
                using var check = ZipFile.OpenRead(temp);
                if (check.Entries.Count == 0) throw new ExportException(ExportError.WriteFailed, "The file could not be verified after writing.");
            }
            finish?.Invoke(temp);
            BeforeCommit?.Invoke(temp);
            ct.ThrowIfCancellationRequested();
            if (File.Exists(path) && !overwriteConfirmed)
                throw new ExportException(ExportError.DestinationExists, "A file with this name was created while saving. Choose a different name.");
            ClickTrail.Core.Storage.ResilientIO.Run(() => File.Move(temp, path, overwrite: overwriteConfirmed));
            return new ExportResult(path, sources.Count, session.Steps.Count - sources.Count);
        }
        catch
        {
            TryDeleteFile(temp);
            throw;
        }
    }

    private static void WriteSelfContainedHtml(Stream stream, RecordingSession session, IReadOnlyDictionary<int, string> sources,
        IReadOnlyDictionary<int, string> notes, CancellationToken ct, IProgress<int>? progress)
    {
        var images = new Dictionary<int, string>();
        int done = 0;
        foreach (var (number, file) in sources)
        {
            ct.ThrowIfCancellationRequested();
            images[number] = "data:" + ExportImages.MimeType(file) + ";base64," + Convert.ToBase64String(File.ReadAllBytes(file));
            progress?.Report(++done);
        }
        var bytes = new UTF8Encoding(false).GetBytes(HtmlDocumentWriter.Write(session, images, notes));
        stream.Write(bytes);
    }

    private static void WriteHtmlZip(Stream stream, RecordingSession session, string name, IReadOnlyDictionary<int, string> sources,
        IReadOnlyDictionary<int, string> notes, CancellationToken ct, IProgress<int>? progress)
    {
        var entryTime = session.StartedAt.Year < 1980 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero) : session.StartedAt;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var images = sources.ToDictionary(p => p.Key, p => ExportNaming.ScreenshotRelativePath(p.Key, ExportImages.Extension(p.Value)));
        var html = zip.CreateEntry(name + "/" + name + ".html", CompressionLevel.Optimal);
        html.LastWriteTime = entryTime;
        using (var es = html.Open())
            es.Write(new UTF8Encoding(false).GetBytes(HtmlDocumentWriter.Write(session, images, notes)));
        int done = 0;
        foreach (var (number, file) in sources.OrderBy(p => p.Key))
        {
            ct.ThrowIfCancellationRequested();
            AddFile(zip, name + "/" + images[number], file, entryTime);
            progress?.Report(++done);
        }
    }

    private static void AddText(ZipArchive zip, string entryName, string text, DateTimeOffset time)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        entry.LastWriteTime = time;
        using var es = entry.Open();
        var bytes = new System.Text.UTF8Encoding(false).GetBytes(text);
        es.Write(bytes);
    }

    private static void AddFile(ZipArchive zip, string entryName, string source, DateTimeOffset time)
    {
        // Pictures are already compressed; compressing them again only costs time.
        var entry = zip.CreateEntry(entryName, entryName.EndsWith(".png", StringComparison.Ordinal) || entryName.EndsWith(".jpg", StringComparison.Ordinal)
            ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        entry.LastWriteTime = time;
        using var es = entry.Open();
        using var src = File.OpenRead(source);
        src.CopyTo(es);
    }

    /// <summary>
    /// Writes a file that belongs to a video just saved beside it (chapters, subtitles, its composition): replaced
    /// whole when it exists, so it always matches the video, never half-written (a temporary file is renamed over it).
    /// </summary>
    private static void WriteCompanion(string path, string text)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            WriteAllTextDurable(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDeleteFile(temp);
        }
    }

    private static void WriteAllTextDurable(string path, string text)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        fs.Write(bytes);
        fs.Flush(flushToDisk: true);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
