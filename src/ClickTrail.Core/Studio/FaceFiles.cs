using System.Globalization;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Studio;

/// <summary>What the video editor makes for a video is kept in folders beside it, a new file each time, so an older video still finds its own.</summary>
internal static class BesideVideo
{
    /// <param name="what">What is in the folder: "drawings" makes "My lesson drawings" beside "My lesson.video.json".</param>
    public static string Folder(string videoFile, string what)
    {
        var name = Path.GetFileNameWithoutExtension(videoFile);
        if (name.EndsWith(".video", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(videoFile))!, name + " " + what);
    }

    /// <summary>The next file of its kind in a folder, which need not be there yet: "drawing-3.drawing.json" after "drawing-2.drawing.json".</summary>
    public static string Next(string folder, string name, string extension)
    {
        int next = 1;
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, name + "-*" + extension))
                if (int.TryParse(Path.GetFileName(file).AsSpan()[(name.Length + 1)..^extension.Length], NumberStyles.None, CultureInfo.InvariantCulture, out int number)) next = Math.Max(next, number + 1);
        return Path.Combine(folder, name + "-" + next.ToString(CultureInfo.InvariantCulture) + extension);
    }
}

/// <summary>Where the video editor keeps the films of faces that are made in it. Until one is put into a video, it lies among the temporary files.</summary>
public static class FaceFiles
{
    private const string Waiting = "ClickTrail-face-", Extension = ".mp4";

    /// <summary>The folder of a video's films.</summary>
    public static string FolderOf(string videoFile) => BesideVideo.Folder(videoFile, "faces");

    /// <summary>A place for the next film, until it is known whether it is wanted.</summary>
    public static string New() => Path.Combine(Path.GetTempPath(), Waiting + Guid.NewGuid().ToString("N") + Extension);

    /// <summary>Puts a film with the others of a video; returns its new place.</summary>
    public static string Keep(string videoFile, string film)
    {
        string folder = FolderOf(videoFile);
        Directory.CreateDirectory(folder);
        string path = BesideVideo.Next(folder, "face", Extension);
        ResilientIO.Run(() => File.Move(film, path));
        return path;
    }

    /// <summary>Deletes films that nobody wanted and that were left, as ClickTrail ended meanwhile. Those of the last hours may still be in use.</summary>
    public static void Tidy(DateTime utcNow, string? folder = null)
    {
        try
        {
            foreach (var file in new DirectoryInfo(folder ?? Path.GetTempPath()).EnumerateFiles(Waiting + "*" + Extension))
                if (utcNow - file.LastWriteTimeUtc > TimeSpan.FromHours(12)) ResilientIO.TryDelete(file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* another time */ }
    }
}
