using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>What to make from a composition: a preset for where it is going, another shape, or a short cut from it.</summary>
/// <param name="Teaser">Seconds of each chapter in a teaser made from the chapters; null for the whole video.</param>
/// <param name="Megabytes">The most the file may take, in megabytes; null for what the composition says.</param>
public sealed record DeliveryChoice(string? Preset = null, VideoShape? Shape = null, ShortCut? Short = null, double? Teaser = null, double? Megabytes = null);

/// <summary>One video of a rendered playlist: its files.</summary>
public sealed record PlaylistVideo(int Number, string Title, string Video, string Thumbnail, string Description);

/// <summary>
/// Renders composed videos and whole playlists, for the command line and for AI assistants (over the tool server).
/// Each video is made in a private working folder that is removed afterwards; recordings named by a composition are
/// imported there, so the user's own recordings are never changed.
/// </summary>
public sealed class VideoStudio
{
    private readonly IVideoWriter _video;
    private readonly ICompositionWriter _composer;
    internal ICompositionWriter Composer => _composer;

    public VideoStudio(IVideoWriter video)
    {
        _video = video;
        _composer = video as ICompositionWriter ?? throw new ArgumentException("This video writer cannot render compositions.", nameof(video));
    }

    public IReadOnlyList<string> Voices => _composer.Voices;

    /// <summary>
    /// The composition made for where it is going: cut to a short (by chapter, scenes or time, timed with the narration
    /// as it will be heard), in a preset's size, shape and coding, or in another shape. Notes say what to look at.
    /// </summary>
    public VideoComposition ForDelivery(VideoComposition composition, DeliveryChoice choice, out List<string> notes, CancellationToken ct = default)
    {
        notes = new List<string>();
        var c = composition;
        var presets = choice.Preset is { Length: > 0 } id
            ? DeliveryPresets.Several(id) ?? throw new ArgumentException($"Unknown preset \"{id}\". Use one of: {string.Join(", ", DeliveryPresets.All.Select(p => p.Id))} (or two joined with a plus).")
            : Array.Empty<DeliveryPreset>();
        if (choice.Short is { } cut)
        {
            var spoken = cut.From is not null || cut.To is not null ? _composer.NarrationSeconds(composition, ct) : null;
            c = Shorts.Cut(composition, cut, out var cutNotes, spoken);
            notes.AddRange(cutNotes);
            presets = presets.Where(p => p.Id != "short").ToList();
        }
        foreach (var preset in presets) c = DeliveryPresets.Apply(c, preset);
        if (choice.Teaser is { } each) c = Teaser.Cut(c, each, notes);
        if (choice.Shape is { } shape) c = DeliveryPresets.Reshape(c, shape);
        if (choice.Megabytes is { } most)
        {
            if (!(most is >= SizeLimit.Least and <= SizeLimit.Most)) throw new ArgumentException("Give the largest file in megabytes: 0.5 or more, such as 25.");
            if (ReferenceEquals(c, composition)) c = DeliveryPresets.Copy(composition);
            (c.Encoding ??= new EncodingLayer()).Megabytes = most;
        }
        return c;
    }

    /// <summary>
    /// What to look at before rendering: the problems to fix, the pace (still pictures, a long intro, silences, places
    /// for a break, words a minute), the opening, plain language, words written two ways, private details, and how the
    /// text will read on a phone (from a few drawn frames of each scene), and code whose brackets or quotes do not pair
    /// up. Narration is timed from its words unless <paramref name="measure"/> says to speak it (slower, exact);
    /// <paramref name="build"/> also builds the C# code of code scenes with this computer's C# build tools (slower).
    /// </summary>
    public string Check(VideoComposition composition, bool measure, CancellationToken ct = default, bool build = false, string? page = null)
    {
        var sb = new StringBuilder();
        var found = Checked(composition, measure, ct, build);
        var (problems, sections) = (found.Problems, found.Sections);
        if (problems.Count > 0) sb.Append("Problems to fix:\n• ").Append(string.Join("\n• ", problems)).Append("\n\n");
        if (found.Timeline is not { } t) return sb.Append(string.Join("\n", found.Notes)).ToString();
        var (c, length) = (t.Composition, found.Length);
        sb.Append("Length: ").Append(length)
          .Append(measure ? " (narration timed by speaking it).\n" : " (narration timed from its words; measure: true speaks it for exact times).\n");
        foreach (var n in found.Notes) sb.Append(n).Append("\n");
        foreach (var s in sections)
            sb.Append(s.Found.Count == 0 ? $"\n{s.Name}: {s.None}.\n" : $"\n{s.Name}:\n• " + string.Join("\n• ", s.Found.Select(n => n.Text)) + "\n");

        if (page is { Length: > 0 })
        {
            if (!page.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && !page.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The page must be an .html file.");
            var full = Path.GetFullPath(page);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            // A still for each finding with a scene or a time (the first ones, to keep the page light).
            var wanted = sections.SelectMany(s => s.Found).Where(n => n.At is not null || n.Scene is not null).Take(CheckPage.MostStills)
                .Select(n => CheckPage.When(n, t).Time).Distinct().ToList();
            IReadOnlyList<byte[]?> stills;
            try { stills = problems.Count == 0 ? _composer.Stills(t, wanted, CheckPage.StillWidth, ct) : Array.Empty<byte[]?>(); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or ArgumentException) { stills = Array.Empty<byte[]?>(); }
            var byTime = wanted.Select((w, k) => (w, k)).Where(x => x.k < stills.Count && stills[x.k] is not null).ToDictionary(x => x.w, x => stills[x.k]!);
            File.WriteAllText(full, CheckPage.Html(c.Title ?? "Video", length, problems, sections, t, byTime, problems.Count == 0 ? Shapes(c, t, ct) : null, problems.Count == 0 ? Layers(t, ct) : null), new UTF8Encoding(false));
            sb.Append("\nThe page of checks also shows the video in its other shapes and the way moving things take.")
              .Append("\nAll checks, with a still for each, are on ").Append(full).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The same checks as findings: each with the scene it is in (its place in the timeline, from 0) and its time when it
    /// has one. Without a timeline, the video cannot be laid out and the notes say why.
    /// </summary>
    public VideoCheck Checked(VideoComposition composition, bool measure, CancellationToken ct = default, bool build = false)
    {
        var problems = composition.Validate().ToList();
        var notes = new List<string>();
        VideoComposition c;
        try { c = Restructure.Apply(composition, notes); }
        catch (InvalidDataException ex) { return new VideoCheck("", problems, new[] { ex.Message }, Array.Empty<CheckSection>(), null); }
        IReadOnlyDictionary<int, double> spoken = measure && problems.Count == 0
            ? _composer.NarrationSeconds(c, ct) ?? new Dictionary<int, double>()
            : Pacing.EstimatedNarration(c);
        var t = new CompositionTimeline(c, spoken);
        int minutes = (int)(t.Duration / 60), seconds = (int)(t.Duration % 60);
        string length = T(c.Scenes.Count, $"about {minutes} min {seconds} s, 1 scene", $"about {minutes} min {seconds} s, {c.Scenes.Count} scenes");
        // Notes made from the author's own scenes name the place each has once cards are added.
        bool moved = c.Scenes.Any(s => s.Number is not null);
        int? Place(int? own) => own is { } k && Enumerable.Range(0, c.Scenes.Count).Where(i => (c.Scenes[i].Number ?? (moved ? 0 : i + 1)) == k + 1).Select(i => (int?)i).FirstOrDefault() is { } at ? at : null;

        var sections = new List<CheckSection>
        {
            new("Pace", Pacing.Check(t).Select(p => new ContentNote(p.Scene, p.Kind, p.Text, p.At)).ToList(), "nothing to change"),
            new("Length and pace for its level", LessonLength.Notes(t), LessonLength.Summary(t)),
            new("Plain language", PlainLanguage.Check(c).Select(p => new ContentNote(p.Scene, p.Kind, p.Text)).ToList(), "nothing to change"),
            new("Opening", ContentChecks.Opening(t), "nothing to change"),
            new("Too much at once", ContentChecks.Busy(t), "never more than " + ContentChecks.MostAtOnce + " things move at once"),
            new("Colours", ContentChecks.ColourBlind(c), "the marks of each scene can be told apart by people with colour blindness too"),
        };
        if (composition.Encoding?.Megabytes is { } most)
            sections.Add(new("File size", SizeLimit.Problem(composition, t.Duration) is { } narrow ? new[] { new ContentNote(null, "size", narrow) } : Array.Empty<ContentNote>(),
                $"at most {SizeLimit.Size(most * SizeLimit.Megabyte)}: the picture gets the best quality that fits when it is rendered"));
        if (c.Scenes.Any(x => x.Kind == SceneKind.Chart))
            sections.Add(new("Charts", ContentChecks.ChartNotes(c), "each chart reads clearly"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Structure))
            sections.Add(new("Structures", ContentChecks.StructureNotes(c), "each structure is easy to follow"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Plot))
            sections.Add(new("Plots", ContentChecks.PlotNotes(c), "each curve is on its plot and can be told apart"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Game))
            sections.Add(new("Games", ContentChecks.GameNotes(t), "every sprite gets where it is sent"));
        if (c.Scenes.Any(s => SceneFamilies.Of(s.Kind) is not null))
            sections.Add(new("Lesson scenes", ContentChecks.PlanNotes(t), "everything on them can be read and nothing lies over anything else"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Stage))
            sections.Add(new("Characters", ContentChecks.StageNotes(t), "every character can reach what it is asked to"));
        if (c.Scenes.Any(x => x.Overlays.Count > 0))
            sections.Add(new("Overlays", ContentChecks.Overlays(c), "each one shows where it should"));
        if (c.Scenes.Any(x => x.Overlays.Any(o => o.Type == OverlayType.Keys)))
            sections.Add(new("Shortcuts", ContentChecks.Shortcuts(t), "each shortcut has time to be seen"));
        if (c.Scenes.Any(s => s.WordTimes is { Count: > 0 } || Moments.Of(s).Any(m => m.Word is { Length: > 0 })))
            sections.Add(new("Words that something waits for", ContentChecks.Unsaid(t), "each one is said"));
        // Files the video names that are not there: drawn as a placeholder, or left out, when it is rendered.
        if (CompositionFiles.Of(composition) is { Count: > 0 } files)
            sections.Add(new("Files", CompositionFiles.Missing(composition).Select(f => new ContentNote(Place(f.Scene), "file", CompositionFiles.Sentence(f, there: false))).ToList(),
                files.Count == 1 ? "the one file it names is there" : $"all {files.Count} files it names are there"));
        if (problems.Count == 0) sections.AddRange(PictureSections.Of(composition, t, i => Place(i), ct));
        if (problems.Count == 0 && CompositionFiles.Of(composition).Any(f => f.Kind == NamedFileKind.Shader))
            sections.Add(new("Shader files", ShaderFile.Slow(c), "they are built, come to an end, and are quick enough"));
        if (composition.Scenes.Any(s => s.Hotspots is { Count: > 0 }))
            sections.Add(new("Player page", composition.Player || composition.Scorm ? Array.Empty<ContentNote>()
                : new[] { new ContentNote(Place(composition.Scenes.FindIndex(s => s.Hotspots is { Count: > 0 })), "player", "The scenes have places to press (\"hotspots\"), which work only on the player page: add \"player\": true to have it saved beside the video.") }, "its places to press are on the page saved beside the video"));
        if (composition.Unknown.Count > 0)
            sections.Add(new("Names not known", composition.Unknown.Select(u => new ContentNote(null, "name", u)).ToList(), "none"));
        if (composition.Scenes.Any(s => s.AuthorNote is { Length: > 0 }))
            sections.Add(new("Your notes", composition.Scenes.Select((s, i) => (s, i)).Where(x => x.s.AuthorNote is { Length: > 0 })
                .Select(x => new ContentNote(Place(x.i), "note", $"Scene {x.i + 1}: {x.s.AuthorNote!.Trim()}")).ToList(), "none"));
        if (VoiceNames.Unknown(c, _composer.Voices) is { Count: > 0 } voices)
            sections.Add(new("Voices", voices, "each one is on this computer"));
        if (c.Scenes.Any(s => !string.IsNullOrWhiteSpace(s.Narration)) && VoiceWords.Notes(c) is { Count: > 0 } said)
            sections.Add(new("Words to listen to", said, "none"));
        var spelling = _composer.Spelling(c.Language);
        sections.Add(new("Spelling", ContentChecks.Spellings(c).Concat(ContentChecks.Misspellings(c, spelling)).ToList(),
            spelling is null ? "every word is written one way (no spelling checker for the language on this computer)" : "every word is known and written one way"));
        if (NumbersWritten.Mixed(c) is { Count: > 0 } numbers) sections.Add(new("Numbers and units", numbers, "written one way"));
        sections.Add(new("Private details", ContentChecks.PrivateDetails(c, t), "none found"));
        var code = ContentChecks.Brackets(c).ToList();
        if (build) code.AddRange(CodeBuild.CheckAsync(c, ct).GetAwaiter().GetResult());
        if (code.Count > 0 || c.Scenes.Any(x => x.Kind == SceneKind.Code))
            sections.Add(new("Code", code, build ? "the brackets and quotes pair up, and the C# code builds" : "the brackets and quotes pair up (build: true also builds C# code)"));
        if (problems.Count == 0)
        {
            IReadOnlyList<ContentNote> look;
            try { look = _composer.CheckLook(t, ct); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or ArgumentException)
            {
                look = new[] { new ContentNote(null, "look", "Frames could not be drawn to check: " + ex.Message) };
            }
            sections.Add(new("How it reads on a phone", look, "nothing to change"));
        }
        return new VideoCheck(length, problems, notes, sections, t);
    }

    /// <summary>The same moments of the video wide, square and vertical, for the page of checks: one of each chapter, or a few through the video.</summary>
    private List<ShapeRow> Shapes(VideoComposition c, CompositionTimeline t, CancellationToken ct)
    {
        const int rows = 5;
        var starts = Enumerable.Range(0, c.Scenes.Count).Where(i => c.Scenes[i].Chapter is { Length: > 0 }).ToList();
        if (starts.Count is < 2 or > rows) starts = Enumerable.Range(0, Math.Min(rows, c.Scenes.Count)).Select(k => k * c.Scenes.Count / Math.Min(rows, c.Scenes.Count)).ToList();
        var made = starts.Select(i => new ShapeRow(i, t.Starts[i] + t.Lengths[i] * 0.6, new List<(string, byte[])>())).ToList();
        foreach (var (name, shape) in new[] { ("Wide", VideoShape.Wide), ("Square", VideoShape.Square), ("Vertical", VideoShape.Vertical) })
        {
            try
            {
                var other = new CompositionTimeline(DeliveryPresets.Reshape(c, shape));
                var stills = _composer.Stills(other, starts.Select(i => other.Starts[i] + other.Lengths[i] * 0.6).ToList(), CheckPage.StillWidth, ct);
                for (int k = 0; k < made.Count; k++) if (k < stills.Count && stills[k] is { } jpeg) made[k].Frames.Add((name, jpeg));
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or ArgumentException) { }
        }
        return made.Where(r => r.Frames.Count > 0).ToList();
    }

    private IReadOnlyList<LayerPicture> Layers(CompositionTimeline t, CancellationToken ct)
    {
        try { return _composer.LayerPictures(t, CheckPage.MostLayers, CheckPage.StillWidth, ct); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or ArgumentException) { return Array.Empty<LayerPicture>(); }
    }

    /// <summary>Where in a scene's own recording one of its sentences ends (the scene's place, from 0; the sentence from 1); null for a scene that the computer reads.</summary>
    public double? RecordingAfter(Core.Video.VideoComposition composition, int scene, int sentence, CancellationToken ct = default) =>
        composition.RecordingParts(scene).Count > 0 && _composer.Recordings(composition, ct)?.GetValueOrDefault(scene) is { } sound
            ? Core.Video.RecordingTidy.After(composition.Scenes[scene], sound, sentence, composition.Voice) : null;

    /// <summary>What could be tidied in the narration: long pauses and sounds in your recordings, and words that say nothing.</summary>
    /// <returns>What was found, whether there are recordings, and those whose words have times, by the scene's number in the file.</returns>
    public (IReadOnlyList<Core.Video.TidyFinding> Found, bool Recordings, IReadOnlyDictionary<int, Core.Video.PcmAudio> Timed) Tidy(Core.Video.VideoComposition composition, double pause, CancellationToken ct = default)
    {
        var recordings = _composer.Recordings(composition, ct) ?? new Dictionary<int, Core.Video.PcmAudio>();
        var timed = recordings.Where(r => composition.Scenes[r.Key].WordTimes is { Count: > 0 } && composition.PlaceInFile(r.Key) is not null).ToDictionary(r => composition.PlaceInFile(r.Key)!.Value, r => r.Value);
        return (Core.Video.RecordingTidy.Look(composition, recordings, pause), recordings.Count > 0, timed);
    }

    /// <summary>The accent colour of the composition's logo, and what to say about it.</summary>
    public (string? Accent, string Note) AccentOf(VideoComposition composition) => _composer.AccentOf(composition);

    /// <summary>Renders one composition to an .mp4 (with chapters, subtitles, description times and its .video.json beside it) or a .wav.</summary>
    /// <param name="source">The file the composition was read from, if any: never written over.</param>
    public async Task<ExportResult> RenderVideoAsync(VideoComposition composition, string output, bool overwrite,
        IProgress<int>? progress = null, CancellationToken ct = default, string? source = null)
    {
        var format = Path.GetExtension(output).ToLowerInvariant() switch
        {
            ".mp4" => ExportFormat.Mp4,
            ".wav" => ExportFormat.Wav,
            ".m4a" => ExportFormat.M4a,
            _ => throw new ArgumentException("The output must be an .mp4 video, or its sound as .m4a (small, with chapters) or .wav."),
        };
        // The other versions it asks for ("copies") are saved beside it, each named after the version. A file already
        // there is found before anything is made.
        var copies = (composition.Copies ?? new()).Where(k => DeliveryPresets.Several(k) is not null)
            .Select(k => (Choice: k, File: Path.ChangeExtension(output, null) + "." + DeliveryPresets.FileTag(k) + Path.GetExtension(output))).ToList();
        if (!overwrite && copies.Select(k => k.File).FirstOrDefault(File.Exists) is { } taken)
            throw new ExportException(ExportError.DestinationExists, T($"\"{taken}\" already exists. Choose another name, or allow replacing files."));
        var steps = progress as IRenderProgress;
        steps?.Version(1, 1 + copies.Count, composition.Encoding?.Megabytes is not null);
        // One version of it.
        Task<ExportResult> Make(VideoComposition c, string file, string? from) => WithRecording(c, (session, exporter) =>
            exporter.ExportAsync(new ExportRequest(session, file, format, overwrite, Composition: c, Source: from), progress, ct));
        var result = await Make(composition, output, source).ConfigureAwait(false);
        if (copies.Count == 0) return result;
        // What is said of the video itself is not said again of each copy.
        var said = new List<string>();
        for (int i = 0; i < copies.Count; i++)
        {
            var (choice, file) = copies[i];
            var copy = ForDelivery(composition, new DeliveryChoice(choice), out _, ct);
            copy.Copies = null;
            steps?.Version(i + 2, 1 + copies.Count, copy.Encoding?.Megabytes is not null);
            var made = await Make(copy, file, null).ConfigureAwait(false);
            if (made.Note is { Length: > 0 } note && note != result.Note && !said.Contains($"{Path.GetFileName(file)}: {note}")) said.Add($"{Path.GetFileName(file)}: {note}");
        }
        string saved = "Also saved: " + string.Join(", ", copies.Select(k => Path.GetFileName(k.File))) + ".";
        return result with { Note = string.Join(" ", new[] { result.Note, saved }.Concat(said).OfType<string>()) };
    }

    /// <summary>
    /// Does <paramref name="work"/> with the recording the composition names opened in a private folder, removed afterwards
    /// (an empty recording when it names none).
    /// </summary>
    private async Task<T> WithRecording<T>(VideoComposition composition, Func<RecordingSession, RecordingExporter, Task<T>> work)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-studio-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(folder);
            RecordingSession session;
            if (composition.Recording is { Length: > 0 } recording)
            {
                if (!recording.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) || !File.Exists(recording))
                    throw new ArgumentException("\"recording\" must be an existing ClickTrail project (" + ProjectFile.Extension + "): " + recording);
                session = ProjectFile.Import(recording, store);
            }
            else
            {
                session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now, Title = composition.Title };
                store.Create(session);
            }
            return await work(session, new RecordingExporter(store, _video, fonts: Fonts)).ConfigureAwait(false);
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>One picture (PNG) with a frame of every scene, to see the look of the whole video at a glance.</summary>
    public Task<byte[]> ContactSheetAsync(VideoComposition composition, List<string> notes, IProgress<int>? progress = null, CancellationToken ct = default) =>
        WithRecording(composition, (session, exporter) => Task.Run(() =>
            _composer.MakeContactSheet(composition, session, exporter.Screenshots(session), notes, progress, ct)
            ?? throw new ExportException(ExportError.WriteFailed, "This computer cannot draw the contact sheet."), ct));

    /// <summary>One picture (PNG) with every effect, change of scene and thing in the air on the same sample scene, each with its name and settings.</summary>
    public Task<byte[]> EffectSheetAsync(IProgress<int>? progress = null, CancellationToken ct = default) =>
        Task.Run(() => _composer.MakeEffectSheet(progress, ct) ?? throw new ExportException(ExportError.WriteFailed, "This computer cannot draw the effects."), ct);

    /// <summary>
    /// Pictures of the video at moments chosen once it is laid out and timed with its narration (as PNG or JPEG, at most
    /// <paramref name="width"/> wide), with that timeline. With <paramref name="exact"/>, the narration is read first, for times as in the finished video.
    /// </summary>
    public Task<StillSet> PicturesAsync(VideoComposition composition, Func<CompositionTimeline, IReadOnlyList<double>> choose, int width, bool png, bool exact, List<string> notes,
        IProgress<int>? progress = null, CancellationToken ct = default) =>
        WithRecording(composition, (session, exporter) => Task.Run(() =>
            _composer.Pictures(composition, session, exporter.Screenshots(session), choose, width, png, exact, notes, progress, ct)
            ?? throw new ExportException(ExportError.WriteFailed, "This computer cannot draw the video's pictures."), ct));

    /// <summary>The video laid out and timed with its narration, without drawing it.</summary>
    public Task<CompositionTimeline> TimedAsync(VideoComposition composition, List<string> notes, CancellationToken ct = default) =>
        WithRecording(composition, (session, exporter) => Task.Run<CompositionTimeline>(() =>
        {
            var made = Restructure.Apply(composition);
            return _composer.Timed(composition, session, exporter.Screenshots(session), notes, ct) ?? new CompositionTimeline(made, Pacing.EstimatedNarration(made));
        }, ct));

    /// <summary>One scene's drawing on its own, as SVG or PNG.</summary>
    public Task<byte[]> SharpPictureAsync(VideoComposition composition, PictureWanted wanted, List<string> notes, CancellationToken ct = default) =>
        WithRecording(composition, (session, exporter) => Task.Run(() =>
            _composer.SharpPicture(composition, session, exporter.Screenshots(session), wanted, notes, ct)
            ?? throw new ExportException(ExportError.WriteFailed, T("This computer cannot draw the picture.")), ct));


    /// <summary>The fonts of this computer for documents in alphabets the standard fonts do not have.</summary>
    public IPdfFontProvider? Fonts { get; init; }

    /// <summary>
    /// A playlist's course files in <paramref name="folder"/>: its page, map, flashcards, test, common mistakes, glossary and the
    /// page to print at the end. Videos of the playlist already in the folder, their thumbnails and practice files are linked.
    /// </summary>
    public async Task<IReadOnlyList<string>> WriteCourseAsync(VideoPlaylist playlist, string folder, List<string> notes, IReadOnlyList<CompositionTimeline>? timelines = null, CancellationToken ct = default)
    {
        var videos = new List<CourseVideo>();
        for (int i = 0; i < playlist.Videos.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var c = playlist.Videos[i];
            string stem = $"{i + 1:00} - {ExportNaming.SafeName(c.Title)}";
            string? Beside(string name) => File.Exists(Path.Combine(folder, name)) ? name : null;
            var practice = Directory.Exists(Path.Combine(folder, stem + ".practice"))
                ? Handouts.Practice(c).Select(f => stem + ".practice/" + f.Path).Where(f => File.Exists(Path.Combine(folder, f.Replace('/', Path.DirectorySeparatorChar)))).ToList() : new List<string>();
            videos.Add(new CourseVideo(c, timelines is not null ? timelines[i] : await TimedAsync(c, notes, ct).ConfigureAwait(false),
                c.Url is { Length: > 0 } url ? url : Beside(stem + ".mp4"), Beside(stem + ".thumbnail.png"), practice));
        }
        Directory.CreateDirectory(folder);
        var made = new List<string>();
        foreach (var (name, data) in CourseFiles.Make(playlist, videos, Fonts, ct))
        {
            var path = Path.Combine(folder, name);
            Core.Storage.ResilientIO.WriteAtomic(path, s => s.Write(data));
            made.Add(path);
        }
        return made;
    }

    /// <summary>Saves frames as numbered pictures in <paramref name="folder"/>; returns how many.</summary>
    public Task<int> FramesAsync(VideoComposition composition, string folder, double? from, double? to, int every, List<string> notes,
        IProgress<int>? progress = null, CancellationToken ct = default) =>
        WithRecording(composition, (session, exporter) => Task.Run(() =>
            _composer.WriteFrames(composition, session, exporter.Screenshots(session), folder, from, to, every, notes, progress, ct), ct));

    /// <summary>
    /// Renders every video of a playlist into <paramref name="folder"/>: "01 - Title.mp4" with its extras, a thumbnail
    /// (1280 × 720 PNG), a description ready to paste (with chapter times and tags), and playlist.md listing them all.
    /// While one video's frames are drawn, the narration of the videos after it is spoken.
    /// </summary>
    public async Task<IReadOnlyList<PlaylistVideo>> RenderPlaylistAsync(VideoPlaylist playlist, string folder, bool overwrite,
        IProgress<string>? progress = null, IRenderProgress? steps = null, CancellationToken ct = default)
    {
        var problems = playlist.Validate().ToList();
        if (problems.Count > 0) throw new ArgumentException("The playlist has problems:\n• " + string.Join("\n• ", problems));
        var full = Path.GetFullPath(folder);
        if (Path.GetDirectoryName(full) is not { } parent || !Directory.Exists(parent))
            throw new ArgumentException("The folder to save the playlist in must be inside an existing folder.");
        if (!overwrite)
        {
            // Every file the playlist writes, checked before any video is made: a file already there is never
            // replaced without leave, and no render time is spent first.
            var stems = playlist.Videos.Select((v, i) => Path.Combine(full, $"{i + 1:00} - {ExportNaming.SafeName(v.Title)}"));
            var taken = stems.SelectMany(s => new[] { s + ".mp4", s + ".thumbnail.png", s + ".description.txt" })
                .Append(Path.Combine(full, "playlist.md")).Append(Path.Combine(full, "glossary.md"))
                .Concat(playlist.Course is null ? Array.Empty<string>() : CourseFiles.Names.Select(n => Path.Combine(full, n))).FirstOrDefault(File.Exists);
            if (taken is not null)
                throw new ExportException(ExportError.DestinationExists, $"\"{taken}\" already exists. Choose another folder, or allow replacing files.");
        }
        Directory.CreateDirectory(full);
        // Speaking takes longer than drawing, and drawing leaves the processor room: the voice carries on through the
        // playlist beside the renders. Each render finds its words ready, or waits for those being spoken.
        using var stopSpeaking = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var speaking = Task.Run(() => SpeakAhead(playlist.Videos.ToList(), stopSpeaking.Token), CancellationToken.None);
        List<PlaylistVideo> made;
        try { made = await RenderEachAsync(playlist, full, overwrite, progress, steps, ct).ConfigureAwait(false); }
        finally
        {
            stopSpeaking.Cancel();
            await speaking.ConfigureAwait(false);
        }
        var index = new StringBuilder();
        index.Append("# ").Append(playlist.Title ?? "Playlist").Append("\n\n");
        if (playlist.Description is { Length: > 0 } d) index.Append(d.Trim()).Append("\n\n");
        foreach (var v in made)
            index.Append(v.Number.ToString(CultureInfo.InvariantCulture)).Append(". **").Append(v.Title).Append("** — ")
                 .Append(Path.GetFileName(v.Video)).Append(" (thumbnail ").Append(Path.GetFileName(v.Thumbnail)).Append(")\n");
        // Every key term of the playlist, with the video and time that explains it.
        if (Handouts.Glossary(playlist.Videos) is { Count: > 0 } glossary)
        {
            index.Append("\nKey terms: glossary.md\n");
            await File.WriteAllTextAsync(Path.Combine(full, "glossary.md"), Handouts.GlossaryMarkdown(playlist.Title, glossary), new UTF8Encoding(false), ct).ConfigureAwait(false);
        }
        // A course: its page, map, flashcards, test and the rest (the narration is kept, so its times are exact and quick).
        if (playlist.Course is not null)
        {
            progress?.Report("The course's page, map, flashcards and test");
            await WriteCourseAsync(playlist, full, new List<string>(), ct: ct).ConfigureAwait(false);
            index.Append("\nThe course's page: course.html\n");
        }
        await File.WriteAllTextAsync(Path.Combine(full, "playlist.md"), index.ToString(), new UTF8Encoding(false), ct).ConfigureAwait(false);
        return made;
    }

    /// <summary>
    /// Speaks the videos' narration in order. A video whose words cannot be spoken is left to its own render, which
    /// says what is wrong.
    /// </summary>
    private void SpeakAhead(IReadOnlyList<VideoComposition> videos, CancellationToken ct)
    {
        foreach (var video in videos)
        {
            if (ct.IsCancellationRequested) return;
            try { _composer.PrepareSpeech(video, ct); }
            catch (Exception) { }
        }
    }

    private async Task<List<PlaylistVideo>> RenderEachAsync(VideoPlaylist playlist, string full, bool overwrite,
        IProgress<string>? progress, IRenderProgress? steps, CancellationToken ct)
    {
        var made = new List<PlaylistVideo>();
        for (int i = 0; i < playlist.Videos.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var video = playlist.Videos[i];
            var stem = $"{i + 1:00} - {ExportNaming.SafeName(video.Title)}";
            progress?.Report($"Video {i + 1} of {playlist.Videos.Count}: {video.Title}");
            // The playlist's tags join the video's own, for its description's hashtags and the key words in the file.
            if (playlist.Tags is { Count: > 0 } shared)
                video.Tags = (video.Tags ?? new List<string>()).Concat(shared).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var result = await RenderVideoAsync(video, Path.Combine(full, stem + ".mp4"), overwrite, steps, ct).ConfigureAwait(false);

            // The title card with the series and part, unless the video has thumbnails of its own.
            var thumbnail = Path.Combine(full, stem + ".thumbnail.png");
            if (video.Thumbnails is not { Count: > 0 })
                using (var fs = new FileStream(thumbnail, FileMode.Create, FileAccess.Write, FileShare.None))
                    _composer.WriteThumbnail(fs, video, video.Title ?? "", playlist.Title is { Length: > 0 } series ? $"{series} · Part {i + 1}" : null);

            // The description to paste was written with the video (chapters, links, credits and hashtags).
            var description = Path.Combine(full, stem + ".description.txt");
            made.Add(new PlaylistVideo(i + 1, video.Title ?? stem, result.OutputPath, thumbnail, description));
        }
        return made;
    }
}
