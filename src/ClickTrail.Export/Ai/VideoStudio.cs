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
    /// for a break, words a minute) and plain language. Narration is timed from its words unless <paramref name="measure"/>
    /// says to speak it (slower, exact).
    /// </summary>
    public string Check(VideoComposition composition, bool measure, CancellationToken ct = default)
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
            : Enumerable.Range(0, c.Scenes.Count).Where(i => !string.IsNullOrWhiteSpace(c.Scenes[i].Narration))
                .ToDictionary(i => i, i => Pacing.ReadingSeconds(c.Scenes[i].Narration, c.Voice.WordsPerMinute ?? Pacing.UsualWordsPerMinute) / Math.Clamp(c.Scenes[i].Pace ?? c.Voice.Pace, 0.5, 2));
        var t = new CompositionTimeline(c, spoken);
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"Length: about {(int)(t.Duration / 60)} min {(int)(t.Duration % 60)} s, {c.Scenes.Count} scenes"))
          .Append(measure ? " (narration timed by speaking it).\n" : " (narration timed from its words; measure: true speaks it for exact times).\n");
        foreach (var n in notes) sb.Append(n).Append("\n");
        var pacing = Pacing.Check(t);
        sb.Append(pacing.Count == 0 ? "\nPace: nothing to change.\n" : "\nPace:\n• " + string.Join("\n• ", pacing.Select(p => p.Text)) + "\n");
        var plain = PlainLanguage.Check(c);
        sb.Append(plain.Count == 0 ? "\nPlain language: nothing to change.\n" : "\nPlain language:\n• " + string.Join("\n• ", plain.Select(p => p.Text)) + "\n");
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
                .Append(Path.Combine(full, "playlist.md")).FirstOrDefault(File.Exists);
            if (taken is not null)
                throw new ExportException(ExportError.DestinationExists, $"\"{taken}\" already exists. Choose another folder, or allow replacing files.");
        }
        Directory.CreateDirectory(full);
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
        var index = new StringBuilder();
        index.Append("# ").Append(playlist.Title ?? "Playlist").Append("\n\n");
        if (playlist.Description is { Length: > 0 } d) index.Append(d.Trim()).Append("\n\n");
        foreach (var v in made)
            index.Append(v.Number.ToString(CultureInfo.InvariantCulture)).Append(". **").Append(v.Title).Append("** — ")
                 .Append(Path.GetFileName(v.Video)).Append(" (thumbnail ").Append(Path.GetFileName(v.Thumbnail)).Append(")\n");
        await File.WriteAllTextAsync(Path.Combine(full, "playlist.md"), index.ToString(), new UTF8Encoding(false), ct).ConfigureAwait(false);
        return made;
    }
}
