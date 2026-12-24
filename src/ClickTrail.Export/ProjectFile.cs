using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export;

/// <summary>
/// A ClickTrail project (".ctrail"): a ZIP with "project.json" (the whole recording, including edits) and
/// "img/NNNN.png". Saving a project keeps a recording editable later; opening one imports it into the working store as
/// a new session. Project files are treated as untrusted input: sizes, counts and paths are limited and every text
/// field is cleaned on import.
/// </summary>
public static class ProjectFile
{
    public const string Extension = ".ctrail";
    public const int FormatVersion = 1;
    public const int MaxSteps = 20_000;
    public const long MaxImageBytes = 64L * 1024 * 1024;
    public const long MaxTotalBytes = 4L * 1024 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class Document
    {
        public string Format { get; set; } = "clicktrail.project";
        public int Version { get; set; }
        public RecordingSession? Session { get; set; }
    }

    /// <summary>Writes the project into <paramref name="destination"/> (a ZIP).</summary>
    public static void Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots, CancellationToken ct = default)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        // A copy whose screenshot names follow the step numbers inside the project.
        var copy = JsonSerializer.Deserialize<RecordingSession>(JsonSerializer.Serialize(session, Json), Json)!;
        copy.IsSaved = true;
        // A project holds the steps and their pictures. The screen video and what was recorded beside it stay in the recording's
        // folder, so what they were called (a headset, a program) does not travel either.
        (copy.ScreenVideoFile, copy.ScreenVideoSeconds) = (null, 0);
        copy.VideoPauses.Clear();
        copy.Tracks.Clear();
        foreach (var step in copy.Steps)
        {
            if (screenshots.TryGetValue(step.Number, out var file))
            {
                ct.ThrowIfCancellationRequested();
                var name = $"img/{step.Number:D4}.png";
                var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                using (var es = entry.Open())
                using (var src = File.OpenRead(file))
                    src.CopyTo(es);
                step.ScreenshotFile = name;
            }
            else if (step.HasScreenshot)
            {
                step.ScreenshotFile = null;
                step.ScreenshotStatus = ScreenshotStatus.Failed;
                step.ScreenshotNote = "the screenshot file was missing when the project was saved";
            }
        }
        var doc = zip.CreateEntry("project.json", CompressionLevel.Optimal);
        using var ds = doc.Open();
        JsonSerializer.Serialize(ds, new Document { Version = FormatVersion, Session = copy }, Json);
    }

    /// <summary>Reads and checks project.json: format, version, sizes. Text is cleaned later, per field.</summary>
    private static RecordingSession ReadDocument(ZipArchive zip)
    {
        if (zip.Entries.Sum(e => e.Length) > MaxTotalBytes)
            throw new InvalidDataException(T("The project is too large."));
        var jsonEntry = zip.GetEntry("project.json") ?? throw new InvalidDataException(T("This file is not a ClickTrail project."));
        if (jsonEntry.Length > 256L * 1024 * 1024) throw new InvalidDataException(T("The project description is too large."));
        Document doc;
        try
        {
            using var js = jsonEntry.Open();
            doc = JsonSerializer.Deserialize<Document>(js, Json) ?? throw new InvalidDataException(T("The project is empty."));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(T($"The project's description is damaged ({ex.Message})"), ex);
        }
        if (doc.Format != "clicktrail.project" || doc.Session is null) throw new InvalidDataException(T("This file is not a ClickTrail project."));
        if (doc.Version > FormatVersion) throw new InvalidDataException(T("This project was made with a newer version of ClickTrail."));
        // Lists written as null, or with empty entries, read as empty or without them.
        doc.Session.Steps = (doc.Session.Steps ?? new()).Where(s => s is not null).ToList();
        if (doc.Session.Steps.Count > MaxSteps) throw new InvalidDataException(T("The project has too many steps."));
        return doc.Session;
    }

    /// <summary>
    /// Opens a project for reading without importing it (command line, assistants, indexes). Text is cleaned the same
    /// way as on import; screenshots are read on demand with the same limits.
    /// </summary>
    public static ProjectDocument Open(string path)
    {
        var zip = ZipFile.OpenRead(path);
        try
        {
            var source = ReadDocument(zip);
            var session = new RecordingSession
            {
                Id = Guid.NewGuid(),
                StartedAt = source.StartedAt,
                EndedAt = source.EndedAt,
                OperatingSystem = UntrustedText.SingleLine(source.OperatingSystem),
                Title = UntrustedText.Sentence(source.Title, 200),
                Author = UntrustedText.SingleLine(source.Author, 200),
                Summary = Nullify(UntrustedText.Multiline(source.Summary)),
                Language = CleanLanguage(source.Language),
                FixedWords = CleanWords(source.FixedWords),
                IsSaved = true,
            };
            var images = new Dictionary<int, string>();
            int number = 0;
            foreach (var s in source.Steps.OrderBy(s => s.Number))
            {
                var step = Clean(s, ++number);
                if (s.ScreenshotFile is { } name && s.ScreenshotStatus == ScreenshotStatus.Captured && name.StartsWith("img/", StringComparison.Ordinal)
                    && !name.Contains("..") && zip.GetEntry(name) is { Length: > 8 and <= MaxImageBytes })
                {
                    images[step.Number] = name;
                    step.ScreenshotFile = name;
                    step.ScreenshotStatus = ScreenshotStatus.Captured;
                }
                session.Steps.Add(step);
            }
            return new ProjectDocument(zip, session, images);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    /// <summary>Imports a project into the store as a new, saved session and returns it.</summary>
    public static RecordingSession Import(string path, IRecordingStore store)
    {
        using var zip = ZipFile.OpenRead(path);
        var source = ReadDocument(zip);

        var session = new RecordingSession
        {
            Id = Guid.NewGuid(),
            StartedAt = source.StartedAt,
            EndedAt = source.EndedAt,
            OperatingSystem = UntrustedText.SingleLine(source.OperatingSystem),
            Title = UntrustedText.Sentence(source.Title, 200),
            Author = UntrustedText.SingleLine(source.Author, 200),
            Summary = Nullify(UntrustedText.Multiline(source.Summary)),
            Language = CleanLanguage(source.Language),
            FixedWords = CleanWords(source.FixedWords),
            DroppedInputEvents = Math.Max(0, source.DroppedInputEvents),
            IsSaved = true,
        };
        store.Create(session);
        try
        {
            int number = 0;
            foreach (var s in source.Steps.OrderBy(s => s.Number))
            {
                var step = Clean(s, ++number);
                if (s.ScreenshotFile is { } name && s.ScreenshotStatus == ScreenshotStatus.Captured)
                {
                    var entry = zip.GetEntry(name);
                    bool valid = entry is not null && name.StartsWith("img/", StringComparison.Ordinal) && !name.Contains("..")
                                 && entry.Length is > 8 and <= MaxImageBytes;
                    if (valid)
                    {
                        using var es = entry!.Open();
                        using var target = store.CreateScreenshot(session.Id, step.Number, out var rel);
                        CopyBounded(es, target, MaxImageBytes); // the size in the zip header is only a claim
                        step.ScreenshotFile = rel;
                        step.ScreenshotStatus = ScreenshotStatus.Captured;
                    }
                    else
                    {
                        step.ScreenshotStatus = ScreenshotStatus.Failed;
                        step.ScreenshotNote = "the screenshot was missing from the project file";
                    }
                }
                session.Steps.Add(step);
            }
            session.FailedCaptures = session.Steps.Count(x => x.ScreenshotStatus is ScreenshotStatus.Failed or ScreenshotStatus.Dropped);
            session.IsSaved = true;
            store.Save(session);
            return session;
        }
        catch
        {
            try { store.Delete(session.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string? Nullify(string s) => s.Length == 0 ? null : s;

    private static string? CleanLanguage(string? code) => Core.Video.LanguageCodes.Culture(code)?.Name;

    /// <summary>Only the fixed words documents have, cleaned like any other text of the file.</summary>
    private static Dictionary<string, string>? CleanWords(Dictionary<string, string>? words)
    {
        var kept = words?.Where(p => GuideWords.All.Contains(p.Key)).Select(p => (p.Key, Value: UntrustedText.Sentence(p.Value, 400)))
            .Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value!, StringComparer.Ordinal);
        return kept is { Count: > 0 } ? kept : null;
    }

    internal static void CopyBounded(Stream source, Stream target, long limit)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > limit) throw new InvalidDataException(T("A screenshot in the project is too large."));
            target.Write(buffer, 0, read);
        }
    }

    /// <summary>The edits of a picture as far as they can be made again: all of them or none, for they build on each other.</summary>
    private static List<Core.Editing.MadeEdit>? Clean(List<Core.Editing.MadeEdit>? made)
    {
        const int Widest = 32_000;
        static bool In(PixelRect r) => r is { X: >= 0 and <= Widest, Y: >= 0 and <= Widest, Width: >= 0 and <= Widest, Height: >= 0 and <= Widest };
        static bool At(PixelPoint p) => Math.Abs((long)p.X) <= Widest && Math.Abs((long)p.Y) <= Widest;
        if (made is not { Count: > 0 and <= Core.Editing.MadeEdit.Most }) return null;
        if (made.Any(m => m is not { Width: > 0 and <= Widest, Height: > 0 and <= Widest, Edit.Marks.Count: <= Core.Editing.MadeEdit.MostMarks }
                          || m.Edit.Marks.Any(k => k is null || !Enum.IsDefined(k.Kind) || !At(k.From) || !At(k.To) || k.Number is < 0 or > 9999)
                          || m.Edit.Crop is { } c && !In(c) || m.Edit.CloseUp is { } u && (!In(u.Source) || !In(u.Target)))) return null;
        return made.Select(m => m with { Edit = m.Edit with { Marks = m.Edit.Marks.Select(k => k with { Text = UntrustedText.Sentence(k.Text, Core.Editing.MadeEdit.LongestText) }).ToList() } }).ToList();
    }

    /// <summary>A copy of an imported step with every text field cleaned and numbers renumbered.</summary>
    private static RecordedStep Clean(RecordedStep s, int number) => new()
    {
        Number = number,
        Timestamp = s.Timestamp,
        Elapsed = s.Elapsed < TimeSpan.Zero ? TimeSpan.Zero : s.Elapsed,
        Action = Enum.IsDefined(s.Action) ? s.Action : ActionKind.Note,
        Description = (s.Action == ActionKind.Note ? UntrustedText.Multiline(s.Description) : UntrustedText.Sentence(s.Description, 500)) ?? "",
        DescriptionEdited = s.DescriptionEdited,
        Language = CleanLanguage(s.Language),
        Heading = UntrustedText.Sentence(s.Heading, 200),
        KeyChord = UntrustedText.SingleLine(s.KeyChord, 60),
        UsKeys = UntrustedText.SingleLine(s.UsKeys, 60),
        Command = UntrustedText.SingleLine(s.Command, NamingProfile.LongestName),
        RepeatCount = Math.Clamp(s.RepeatCount, 1, 100_000),
        ScrolledDown = s.ScrolledDown,
        ApplicationName = UntrustedText.SingleLine(s.ApplicationName, 100),
        ProcessName = UntrustedText.SingleLine(s.ProcessName, 100),
        ProcessId = s.ProcessId,
        WindowTitle = UntrustedText.SingleLine(s.WindowTitle),
        TargetName = UntrustedText.SingleLine(s.TargetName, 100),
        TargetControlType = UntrustedText.SingleLine(s.TargetControlType, 40),
        TargetBounds = s.TargetBounds,
        TargetId = UntrustedText.SingleLine(s.TargetId, 200),
        TargetPath = UntrustedText.SingleLine(s.TargetPath, 200),
        TargetState = UntrustedText.SingleLine(s.TargetState, 30),
        Pointer = s.Pointer,
        DragEndPoint = s.DragEndPoint,
        DragPath = s.Action == ActionKind.Drag && s.DragPath is { Count: >= 2 and <= InputGrouper.MaxPathPoints } path
            ? path.Select(p => p with { Ms = Math.Max(0, p.Ms) }).ToList() : null,
        DropTargetName = UntrustedText.SingleLine(s.DropTargetName, 100),
        ScreenshotBounds = s.ScreenshotBounds,
        ScreenshotStatus = s.Action == ActionKind.Note ? ScreenshotStatus.NotApplicable
            : s.ScreenshotStatus == ScreenshotStatus.Captured ? ScreenshotStatus.Failed : s.ScreenshotStatus,
        ScreenshotNote = UntrustedText.SingleLine(s.ScreenshotNote),
        RedactedAreas = Math.Max(0, s.RedactedAreas),
        ImageEdits = Clean(s.ImageEdits),
        Comment = Nullify(UntrustedText.Multiline(s.Comment)),
        Kept = s.Kept is { } kept ? KeptText.Of(kept.Kind, kept.Text, kept.Language) : null,
        CommentRegion = s.CommentRegion,
        InspectionNote = UntrustedText.SingleLine(s.InspectionNote),
        ExcludeFromExport = s.ExcludeFromExport,
        HiddenWhat = UntrustedText.SingleLine(s.HiddenWhat, 300),
        ProgramVersion = UntrustedText.SingleLine(s.ProgramVersion, 60),
        PageAddress = UntrustedText.SingleLine(s.PageAddress, 2048),
        Transaction = UntrustedText.SingleLine(s.Transaction, 100),
    };
}
