using ClickTrail.Core.Studio;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Where the films of faces lie that are made in the video editor.</summary>
public sealed class FaceFilesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Film(string name, byte mark = 1)
    {
        var path = Path.Combine(_dir.Path, name);
        File.WriteAllBytes(path, new[] { mark });
        return path;
    }

    [Fact]
    public void Each_film_gets_a_file_of_its_own_beside_the_video()
    {
        var video = Path.Combine(_dir.Path, "My lesson.video.json");
        var folder = Path.Combine(_dir.Path, "My lesson faces");
        Assert.Equal(folder, FaceFiles.FolderOf(video));
        Assert.Equal(Path.Combine(_dir.Path, "Talk faces"), FaceFiles.FolderOf(Path.Combine(_dir.Path, "Talk.json")));

        string first = Film("a.mp4", 7);
        Assert.Equal(Path.Combine(folder, "face-1.mp4"), FaceFiles.Keep(video, first));
        Assert.False(File.Exists(first));
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(Path.Combine(folder, "face-1.mp4")));

        // Never in the place of another one, also when one in between was deleted or somebody put a file of their own there.
        File.WriteAllText(Path.Combine(folder, "face-9.mp4"), "");
        File.WriteAllText(Path.Combine(folder, "face-mine.mp4"), "");
        File.WriteAllText(Path.Combine(folder, "face-30.txt"), "");
        Assert.Equal("face-10.mp4", Path.GetFileName(FaceFiles.Keep(video, Film("b.mp4"))));
        File.Delete(Path.Combine(folder, "face-9.mp4"));
        Assert.Equal("face-11.mp4", Path.GetFileName(FaceFiles.Keep(video, Film("c.mp4"))));
        // The drawings of the same video have a folder of their own.
        Assert.NotEqual(folder, DrawingFiles.FolderOf(video));
    }

    [Fact]
    public void A_film_that_cannot_be_put_there_stays_where_it_is()
    {
        var video = Path.Combine(_dir.Path, "Lesson.video.json");
        File.WriteAllText(FaceFiles.FolderOf(video), "a file where the folder should be");
        string film = Film("a.mp4");
        Assert.ThrowsAny<IOException>(() => FaceFiles.Keep(video, film));
        Assert.True(File.Exists(film));
    }

    [Fact]
    public void Films_that_were_left_are_deleted_and_nothing_else()
    {
        string made = Path.GetFileName(FaceFiles.New());
        Assert.NotEqual(made, Path.GetFileName(FaceFiles.New()));
        var now = new DateTime(2026, 5, 4, 12, 0, 0, DateTimeKind.Utc);
        string Aged(string name, double hours) { var path = Film(name); File.SetLastWriteTimeUtc(path, now.AddHours(-hours)); return path; }
        string left = Aged(made, 13), fresh = Aged(Path.GetFileName(FaceFiles.New()), 11), others = Aged("ClickTrail-faces.mp4", 100), mine = Aged("face-1.mp4", 100), text = Aged("ClickTrail-face-notes.txt", 100);
        FaceFiles.Tidy(now, _dir.Path);
        Assert.False(File.Exists(left));
        Assert.All(new[] { fresh, others, mine, text }, f => Assert.True(File.Exists(f), f));
        // One that is still open is left for another time, and a folder that is not there is nothing to talk about.
        string open = Aged(Path.GetFileName(FaceFiles.New()), 20);
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None)) FaceFiles.Tidy(now, _dir.Path);
        Assert.True(File.Exists(open));
        FaceFiles.Tidy(now, Path.Combine(_dir.Path, "nowhere"));
    }
}
