using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>What to make from a composition: a preset for where it is going, another shape, or a short cut from it.</summary>
/// <param name="Teaser">Seconds of each chapter in a teaser made from the chapters; null for the whole video.</param>
public sealed record DeliveryChoice(string? Preset = null, VideoShape? Shape = null, ShortCut? Short = null, double? Teaser = null);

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
        var preset = choice.Preset is { Length: > 0 } id
            ? DeliveryPresets.Find(id) ?? throw new ArgumentException($"Unknown preset \"{id}\". Use one of: {string.Join(", ", DeliveryPresets.All.Select(p => p.Id))}.")
            : null;
        if (choice.Short is { } cut)
        {
            var spoken = cut.From is not null || cut.To is not null ? _composer.NarrationSeconds(composition, ct) : null;
            c = Shorts.Cut(composition, cut, out var cutNotes, spoken);
            notes.AddRange(cutNotes);
            if (preset is not null && preset.Id != "short") c = DeliveryPresets.Apply(c, preset);
        }
        else if (preset is not null) c = DeliveryPresets.Apply(c, preset);
        if (choice.Teaser is { } each) c = Teaser.Cut(c, each, notes);
        if (choice.Shape is { } shape) c = DeliveryPresets.Reshape(c, shape);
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
        var problems = composition.Validate().ToList();
        if (problems.Count > 0) sb.Append("Problems to fix:\n• ").Append(string.Join("\n• ", problems)).Append("\n\n");
        var notes = new List<string>();
        VideoComposition c;
        try { c = Restructure.Apply(composition, notes); }
        catch (InvalidDataException ex) { return sb.Append(ex.Message).ToString(); }
        IReadOnlyDictionary<int, double> spoken = measure && problems.Count == 0
            ? _composer.NarrationSeconds(c, ct) ?? new Dictionary<int, double>()
            : Pacing.EstimatedNarration(c);
        var t = new CompositionTimeline(c, spoken);
        string length = string.Create(CultureInfo.InvariantCulture, $"about {(int)(t.Duration / 60)} min {(int)(t.Duration % 60)} s, {c.Scenes.Count} scenes");
        sb.Append("Length: ").Append(length)
          .Append(measure ? " (narration timed by speaking it).\n" : " (narration timed from its words; measure: true speaks it for exact times).\n");
        foreach (var n in notes) sb.Append(n).Append("\n");

        var sections = new List<CheckSection>
        {
            new("Pace", Pacing.Check(t).Select(p => new ContentNote(p.Scene, p.Kind, p.Text, p.At)).ToList(), "nothing to change"),
            new("Plain language", PlainLanguage.Check(c).Select(p => new ContentNote(p.Scene, p.Kind, p.Text)).ToList(), "nothing to change"),
            new("Opening", ContentChecks.Opening(t), "nothing to change"),
            new("Too much at once", ContentChecks.Busy(t), "never more than " + ContentChecks.MostAtOnce + " things move at once"),
            new("Colours", ContentChecks.ColourBlind(c), "the marks of each scene can be told apart by people with colour blindness too"),
        };
        if (c.Scenes.Any(x => x.Kind == SceneKind.Chart))
            sections.Add(new("Charts", ContentChecks.ChartNotes(c), "each chart reads clearly"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Structure))
            sections.Add(new("Structures", ContentChecks.StructureNotes(c), "each structure is easy to follow"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Plot))
            sections.Add(new("Plots", ContentChecks.PlotNotes(c), "each curve is on its plot and can be told apart"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Game))
            sections.Add(new("Games", ContentChecks.GameNotes(t), "every sprite gets where it is sent"));
        if (c.Scenes.Any(s => s.Kind == SceneKind.Stage))
            sections.Add(new("Characters", ContentChecks.StageNotes(t), "every character can reach what it is asked to"));
        if (c.Scenes.Any(x => x.Overlays.Any(o => o.Type == OverlayType.Keys)))
            sections.Add(new("Shortcuts", ContentChecks.Shortcuts(t), "each shortcut has time to be seen"));
        var spelling = _composer.Spelling(c.Language);
        sections.Add(new("Spelling", ContentChecks.Spellings(c).Concat(ContentChecks.Misspellings(c, spelling)).ToList(),
            spelling is null ? "every word is written one way (no spelling checker for the language on this computer)" : "every word is known and written one way"));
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
            File.WriteAllText(full, CheckPage.Html(c.Title ?? "Video", length, problems, sections, t, byTime), new UTF8Encoding(false));
            sb.Append("\nAll checks, with a still for each, are on ").Append(full).Append('\n');
        }
        return sb.ToString();
    }
    /// <summary>Renders one composition to an .mp4 (with chapters, subtitles, description times and its .video.json beside it) or a .wav.</summary>
    /// <param name="source">The file the composition was read from, if any: never written over.</param>
    public async Task<ExportResult> RenderVideoAsync(VideoComposition composition, string output, bool overwrite,
        IProgress<int>? progress = null, CancellationToken ct = default, string? source = null)
    {
        var format = Path.GetExtension(output).ToLowerInvariant() switch
        {
            ".mp4" => ExportFormat.Mp4,
            ".wav" => ExportFormat.Wav,
            _ => throw new ArgumentException("The output must be an .mp4 video or a .wav sound file."),
        };
        var work = Path.Combine(Path.GetTempPath(), "ClickTrail-studio-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(work);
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
            var exporter = new RecordingExporter(store, _video);
            return await exporter.ExportAsync(new ExportRequest(session, output, format, overwrite, Composition: composition, Source: source), progress, ct).ConfigureAwait(false);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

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
                .Append(Path.Combine(full, "playlist.md")).Append(Path.Combine(full, "glossary.md")).FirstOrDefault(File.Exists);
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
