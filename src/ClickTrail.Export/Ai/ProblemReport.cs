using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>
/// A ZIP to send to whoever helps with a video that does not come out right: what the support file always holds (versions,
/// settings without personal values, kinds of errors), and the video itself with every text made up, blank pictures of the
/// same size in the place of its own, and what the check says about that copy. Nothing in it says what the video is about.
/// </summary>
public static class ProblemReport
{
    /// <summary>Writes the report.</summary>
    /// <param name="zip">The file to write.</param>
    /// <param name="json">The video's file as it is now.</param>
    /// <param name="folder">Where the video's own files are.</param>
    /// <returns>What is in it, in plain words.</returns>
    /// <exception cref="IOException">It could not be written.</exception>
    public static string Write(string zip, string json, string folder, VideoStudio studio, SupportFacts facts, CancellationToken ct = default)
    {
        var more = new List<(string Name, byte[] Content)>();
        string said;
        MaskedVideo? masked = null;
        try { masked = VideoMask.Of(json); }
        catch (InvalidDataException ex)
        {
            // What the reader of the file says names a place in it, not what is written there.
            more.Add(("video/check.txt", Bytes("The video's file could not be read, so it is not here.\n" + ex.Message + "\n")));
        }
        if (masked is null) said = "The video's file could not be read, so only the reason is in it.";
        else
        {
            var work = Directory.CreateTempSubdirectory("ClickTrail-report-").FullName;
            try
            {
                var list = new StringBuilder("Each file the video names, by the name it has here.\n\n");
                int blank = 0;
                foreach (var (name, file) in masked.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    var (line, standIn) = About(name, file, folder);
                    list.Append(line).Append('\n');
                    if (standIn is null) continue;
                    blank++;
                    File.WriteAllBytes(Path.Combine(work, name), standIn);
                    more.Add(("video/" + name, standIn));
                }
                var copy = Path.Combine(work, "video.json");
                File.WriteAllText(copy, masked.Json, new UTF8Encoding(false));
                more.Add(("video/video.json", Bytes(masked.Json)));
                if (masked.Files.Count > 0) more.Add(("video/files.txt", Bytes(list.ToString())));
                more.Add(("video/check.txt", Bytes(Checked(copy, masked, studio, ct))));
                said = $"the video with made-up words ({Count(masked.Texts, "text")} changed" + (blank == 0 ? ")" : $", {Count(blank, "blank file")} in the place of its pictures and sounds)");
                said = "It holds the versions, " + (facts.Settings is null ? "" : "your settings without personal values, ") + (facts.Logs is null ? "and " : "the kinds of errors, and ") + said + ".";
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // in the folder for temporary files; the system clears it
            }
        }
        Diagnostics.Write(zip, facts.About, facts.Settings, facts.Logs, facts.Sessions, more,
            "The folder \"video\" holds the video's file with every text in it changed into made-up words of the same length, blank pictures and silent sounds " +
            "in the place of its own, the sizes of its files, and what the check says about this copy. Its times, sizes, colours and other numbers are the real ones.\n");
        return said + " Look through it before you send it, and say what you did, what you expected and what happened.";
    }

    private static string Checked(string copy, MaskedVideo masked, VideoStudio studio, CancellationToken ct)
    {
        var text = new StringBuilder();
        if (masked.LeftOut > 0) text.Append(Count(masked.LeftOut, "setting")).Append(" with a name ClickTrail does not know left out.\n");
        if (masked.Broken.Count > 0) text.Append("Wrong only in this copy, not in the real video:\n").Append(string.Concat(masked.Broken.Select(b => "- " + b + "\n"))).Append('\n');
        try
        {
            if (JsonDocument.Parse(masked.Json).RootElement.TryGetProperty("videos", out _))
            {
                // A playlist: what is wrong with each of its videos.
                var p = VideoPlaylist.FromFile(copy);
                text.Append(Count(p.Videos.Count, "video")).Append(":\n");
                foreach (var (v, i) in p.Videos.Select((v, i) => (v, i + 1)))
                {
                    var wrong = v.Validate().ToList();
                    text.Append($"- video {i}: {Count(v.Scenes.Count, "scene")}, ").Append(wrong.Count == 0 ? "ready to render" : string.Join(" ", wrong)).Append('\n');
                }
            }
            else
            {
                var check = studio.Checked(VideoComposition.FromFile(copy), measure: false, ct);
                text.Append(check.Length).Append('\n');
                if (check.Problems.Count > 0) text.Append("\nTo put right before it can be rendered:\n").Append(string.Concat(check.Problems.Select(p => "- " + p + "\n")));
                foreach (var note in check.Notes) text.Append(note).Append('\n');
                // How made-up words are spelt and said means nothing.
                foreach (var part in check.Sections.Where(s => s.Name is not ("Spelling" or "Words to listen to" or "Plain language")))
                    text.Append('\n').Append(part.Name).Append(part.Found.Count == 0 ? ": " + part.None + ".\n" : ":\n" + string.Concat(part.Found.Select(n => "- " + n.Text + "\n")));
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or ArgumentException or ExportException or UnauthorizedAccessException)
        {
            text.Append("It cannot be laid out: ").Append(ex.Message).Append('\n');
        }
        return text.ToString();
    }

    private static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);
    private static string Count(int n, string what) => string.Create(CultureInfo.InvariantCulture, $"{n} {what}{(n == 1 ? "" : "s")}");

    /// <summary>A line on a file (what it is, in which scene, how large) and, for a picture or a WAV, one of the same size with nothing on it.</summary>
    private static (string Line, byte[]? StandIn) About(string name, NamedFile file, string folder)
    {
        string what = file.Kind switch
        {
            NamedFileKind.Picture => "a picture", NamedFileKind.Sound => "a sound", NamedFileKind.Voice => "a recording of the voice", NamedFileKind.Music => "music", NamedFileKind.Look => "a look file",
            NamedFileKind.Text => "a text file", NamedFileKind.Recording => "a recording", NamedFileKind.Folder => "a folder", NamedFileKind.Clip => "a video clip", NamedFileKind.Font => "a font", NamedFileKind.Repository => "a repository", NamedFileKind.Model => "a 3D model", NamedFileKind.Shader => "a shader file", NamedFileKind.Drawing => "a drawing", _ => "a file",
        } + (file.Scene is { } scene ? $" of scene {scene + 1}" : "");
        try
        {
            var path = Path.GetFullPath(Path.Combine(folder, file.Path));
            if (file.Kind is NamedFileKind.Folder or NamedFileKind.Repository) return ($"{name}: {what}, {(Directory.Exists(path) ? "there" : "not there")}", null);
            if (!File.Exists(path)) return ($"{name}: {what}, not there", null);
            long size = new FileInfo(path).Length;
            string line = string.Create(CultureInfo.InvariantCulture, $"{name}: {what}, {size / 1024.0:0.#} KB");
            if (size > 200L * 1024 * 1024) return (line, null);
            if (file.Kind == NamedFileKind.Picture)
            {
                var (w, h) = ExportImages.Size(File.ReadAllBytes(path));
                return (string.Create(CultureInfo.InvariantCulture, $"{line}, {w} x {h} pixels"), w is > 0 and <= 16384 && h is > 0 and <= 16384 ? BlankPicture(w, h) : null);
            }
            if (file.Kind == NamedFileKind.Drawing)
            {
                // As many drawings, held as long, with lines that say nothing.
                if (DrawnFiles.Open(path, out _) is not { } film) return (line + ", could not be read", null);
                return (string.Create(CultureInfo.InvariantCulture, $"{line}, {Count(film.Frames?.Count ?? 0, "drawing")}"), Bytes(DrawnFiles.Write(film.Masked())));
            }
            if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                var sound = PcmAudio.FromWav(File.ReadAllBytes(path));
                return (string.Create(CultureInfo.InvariantCulture, $"{line}, {sound.Seconds:0.00} s"), sound.Seconds <= 600 ? new PcmAudio(8000, new short[(int)(sound.Seconds * 8000)]).ToWav() : null);
            }
            return (line, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or ExportException)
        {
            return ($"{name}: {what}, could not be read ({ex.GetType().Name})", null);
        }
    }

    /// <summary>A PNG of one light colour with a darker edge, so its place and size can be seen: a few hundred bytes at any size.</summary>
    internal static byte[] BlankPicture(int width, int height)
    {
        using var file = new MemoryStream();
        file.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A });
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        head[8] = 1;                                                      // one bit a pixel: which of two colours
        head[9] = 3;
        Chunk("IHDR", head);
        Chunk("PLTE", new byte[] { 0xDD, 0xE3, 0xEA, 0x7A, 0x87, 0x96 });
        using (var rows = new MemoryStream())
        {
            using (var z = new ZLibStream(rows, CompressionLevel.Optimal, leaveOpen: true))
            {
                int bytes = (width + 7) / 8, edge = Math.Max(1, Math.Min(width, height) / 200);
                byte[] Row(Func<int, bool> dark)
                {
                    var row = new byte[bytes + 1];
                    for (int x = 0; x < width; x++) if (dark(x)) row[1 + x / 8] |= (byte)(0x80 >> (x % 8));
                    return row;
                }
                byte[] full = Row(_ => true), inside = Row(x => x < edge || x >= width - edge);
                for (int y = 0; y < height; y++) z.Write(y < edge || y >= height - edge ? full : inside);
            }
            Chunk("IDAT", rows.ToArray());
        }
        Chunk("IEND", Array.Empty<byte>());
        return file.ToArray();

        void Chunk(string kind, byte[] content)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, content.Length);
            file.Write(number);
            var named = Encoding.ASCII.GetBytes(kind).Concat(content).ToArray();
            file.Write(named);
            uint sum = 0xFFFFFFFF;
            foreach (byte b in named)
            {
                sum ^= b;
                for (int k = 0; k < 8; k++) sum = (sum & 1) != 0 ? (sum >> 1) ^ 0xEDB88320 : sum >> 1;
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~sum);
            file.Write(number);
        }
    }
}

/// <summary>What the support file says about the program itself.</summary>
/// <param name="About">Versions and the like, by name.</param>
/// <param name="Settings">The settings; only what is not personal goes in.</param>
/// <param name="Logs">The folder of the error logs, which hold kinds of errors only.</param>
/// <param name="Sessions">The folder of recordings that are not saved yet: only their number goes in.</param>
public sealed record SupportFacts(IReadOnlyDictionary<string, string> About, RecorderSettings? Settings = null, string? Logs = null, string? Sessions = null)
{
    /// <summary>What can be told anywhere: the program's version, the system's, and the language it is used in.</summary>
    public static SupportFacts Basic(RecorderSettings? settings = null, string? logs = null, string? sessions = null) => new(new Dictionary<string, string>
    {
        ["App version"] = typeof(SupportFacts).Assembly.GetName().Version?.ToString(3) ?? "?",
        ["Operating system"] = Environment.OSVersion.VersionString,
        ["64-bit"] = Environment.Is64BitProcess.ToString(),
        [".NET"] = Environment.Version.ToString(),
        ["Culture"] = CultureInfo.CurrentUICulture.Name,
        ["Processors"] = Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture),
        ["Memory (GB)"] = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e9).ToString(CultureInfo.InvariantCulture),
    }, settings, logs, sessions);
}
