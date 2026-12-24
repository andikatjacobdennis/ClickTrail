using System.Formats.Tar;
using System.Net.Http;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ICSharpCode.SharpZipLib.BZip2;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>A model that is downloaded once, on request: fetched as one archive, unpacked beside its folder, and put in place when all of it is there.</summary>
internal static class ModelFiles
{
    /// <summary>The file that is written last: without it, a model counts as not there.</summary>
    public const string InstalledMark = ".installed";

    /// <summary>What a download leaves free on the disk.</summary>
    private const long Spare = 300L << 20;

    /// <param name="bytes">The size of the archive.</param>
    /// <param name="unpacked">About how much its files take.</param>
    /// <param name="folder">Where the model lives. What is there is only replaced once the new one is complete.</param>
    /// <param name="letGo">Closes the files of a model that is in use, just before they are replaced.</param>
    public static async Task DownloadAsync(string url, long bytes, long unpacked, string folder, Action letGo, IProgress<double>? progress, CancellationToken ct)
    {
        CheckRoom(bytes + unpacked, folder, DiskRoom.Free(folder));
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        var archive = folder + ".tar.bz2.download";
        var unpacking = folder + ".unpacking";
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(60) })
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? bytes;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var target = File.Create(archive);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    progress?.Report(Math.Min(1, (double)done / total) * 0.85);
                }
            }
            try { await Task.Run(() => Unpack(archive, unpacking, p => progress?.Report(0.85 + p * 0.15), ct), ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is ICSharpCode.SharpZipLib.SharpZipBaseException or InvalidDataException or EndOfStreamException or IndexOutOfRangeException
                                           or ArgumentException or FormatException or OverflowException or NotSupportedException)
            {
                throw new InvalidDataException(T("The downloaded file is damaged. Download it again."), ex);
            }
            letGo();
            Remove(folder);
            ResilientIO.Run(() => Directory.Move(unpacking, folder), ResilientIO.PatientAttempts);
            await File.WriteAllTextAsync(Path.Combine(folder, InstalledMark), Path.GetFileName(url), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(archive); } catch (IOException) { }
            if (Directory.Exists(unpacking))
                try { Directory.Delete(unpacking, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Deletes a model whose files are closed. A program that looks through large files just then, such as a virus scanner, is waited for.</summary>
    public static void Remove(string folder) =>
        ResilientIO.Run(() => { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, ResilientIO.PatientAttempts);

    /// <summary>Says how much room is missing before anything is fetched.</summary>
    /// <param name="free">What is free on the folder's drive; null when it cannot be told.</param>
    internal static void CheckRoom(long needed, string folder, long? free)
    {
        if (free is { } room && room < needed + Spare)
            throw new IOException(T($"The download needs about {DiskRoom.Size(needed + Spare)} free on {(Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder).TrimEnd('\\')}, and {DiskRoom.Size(room)} is free. Free some space, then try again."));
    }

    /// <summary>Unpacks a .tar.bz2 into <paramref name="folder"/> without its top folder; nothing is written outside it.</summary>
    internal static void Unpack(string archive, string folder, Action<double> progress, CancellationToken ct)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        using var file = File.OpenRead(archive);
        using var bzip = new BZip2InputStream(file) { IsStreamOwner = false };
        using var tar = new TarReader(bzip);
        while (tar.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            progress(file.Length > 0 ? (double)file.Position / file.Length : 0);
            var name = entry.Name.Replace('\\', '/').TrimStart('/');
            int slash = name.IndexOf('/');
            var relative = slash >= 0 ? name[(slash + 1)..] : "";
            if (relative.Length == 0) continue;
            var target = Path.GetFullPath(Path.Combine(folder, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // a path that would leave the folder
            if (entry.EntryType is TarEntryType.Directory) Directory.CreateDirectory(target);
            else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }
        // The files are all there, but the checksum of the last part is only compared when it has been read to its end.
        var rest = new byte[1 << 14];
        while (bzip.Read(rest, 0, rest.Length) > 0) ct.ThrowIfCancellationRequested();
        progress(1);
    }
}
