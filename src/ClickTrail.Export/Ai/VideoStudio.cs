using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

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

    /// <summary>Renders one composition to an .mp4 (with chapters, subtitles, description times and its .video.json beside it) or a .wav.</summary>
    public async Task<ExportResult> RenderVideoAsync(VideoComposition composition, string output, bool overwrite,
        IProgress<int>? progress = null, CancellationToken ct = default)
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
            return await exporter.ExportAsync(new ExportRequest(session, output, format, overwrite, Composition: composition), progress, ct).ConfigureAwait(false);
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
            var result = await RenderVideoAsync(video, Path.Combine(full, stem + ".mp4"), overwrite, steps, ct).ConfigureAwait(false);

            var thumbnail = Path.Combine(full, stem + ".thumbnail.png");
            using (var fs = new FileStream(thumbnail, FileMode.Create, FileAccess.Write, FileShare.None))
                _composer.WriteThumbnail(fs, video, video.Title ?? "", playlist.Title is { Length: > 0 } series ? $"{series} · Part {i + 1}" : null);

            var chapters = Path.Combine(full, stem + ".chapters.txt");
            var description = Path.Combine(full, stem + ".description.txt");
            await File.WriteAllTextAsync(description, Description(video, File.Exists(chapters) ? await File.ReadAllTextAsync(chapters, ct).ConfigureAwait(false) : "",
                playlist.Tags), new UTF8Encoding(false), ct).ConfigureAwait(false);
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

    /// <summary>A video description: its text, the chapter times (video sites turn them into chapters), and hashtags.</summary>
    public static string Description(VideoComposition video, string chapterTimes, IReadOnlyList<string>? playlistTags)
    {
        var sb = new StringBuilder();
        if (video.Description is { Length: > 0 } d) sb.Append(d.Trim()).Append("\n\n");
        if (chapterTimes.Trim().Length > 0) sb.Append("Chapters\n").Append(chapterTimes.Trim()).Append("\n\n");
        var tags = (video.Tags ?? new List<string>()).Concat(playlistTags ?? Array.Empty<string>())
            .Select(t => new string(t.Where(char.IsLetterOrDigit).ToArray())).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(15).ToList();
        if (tags.Count > 0) sb.Append(string.Join(" ", tags.Select(t => "#" + t))).Append('\n');
        return sb.ToString();
    }
}
