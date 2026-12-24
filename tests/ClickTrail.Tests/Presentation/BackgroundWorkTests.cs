using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>What is made while a person works on: the videos of the editor, told truly on the list.</summary>
public sealed class BackgroundWorkTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Lesson(string more = "")
    {
        var file = Path.Combine(_dir.Path, "lesson.video.json");
        File.WriteAllText(file, $$"""
            { "schema": "clicktrail.video.v1", "title": "A lesson", "canvas": { "resolution": "VGA", "fps": 15 }{{more}},
              "scenes": [ { "kind": "card", "title": "One", "narration": "This is the first part.", "seconds": 6 }, { "kind": "card", "title": "Two", "seconds": 8 } ] }
            """);
        return file;
    }

    private async Task<(RenderJob Job, List<double> Shares)> Make(string file, string output)
    {
        var queue = new RenderQueue(Path.Combine(_dir.Path, "queue.json"));
        var work = new BackgroundWork(queue, Path.Combine(_dir.Path, "waiting"), new VideoStudio(new VideoWriter(new ToneNarrator()) { CacheFolder = null }));
        var shares = new List<double>();
        queue.Changed += (_, _) => { lock (shares) if (queue.Share > 0 && (shares.Count == 0 || queue.Share != shares[^1])) shares.Add(queue.Share); };
        queue.Add(file, output);
        work.Start();
        for (var end = DateTime.UtcNow.AddSeconds(90); !queue.Jobs[0].IsOver && DateTime.UtcNow < end;) await Task.Delay(20);
        await work.EndAsync();
        return (queue.Jobs[0], shares);
    }

    [Fact]
    public async Task The_bar_of_a_video_shows_how_much_of_it_is_made()
    {
        var (job, shares) = await Make(Lesson(), Path.Combine(_dir.Path, "lesson.mp4"));
        Assert.Equal((RenderState.Done, null), (job.State, job.State == RenderState.Failed ? job.Message : null));
        // 210 frames. (Read as percent, the bar was full after a hundred of them.)
        Assert.Equal(shares.Order(), shares);
        Assert.Contains(shares, s => s is > 0.1 and < 0.45);
        Assert.Contains(shares, s => s is > 0.5 and < 0.9);
        Assert.Equal(1, shares[^1], 3);
        int full = shares.FindIndex(s => s > 0.999);
        Assert.True(full >= shares.Count - 2, $"full at {full} of {shares.Count}");
    }

    [Fact]
    public async Task The_bar_goes_on_through_the_other_versions()
    {
        var (job, shares) = await Make(Lesson(""", "copies": [ "email", "square" ]"""), Path.Combine(_dir.Path, "lesson.mp4"));
        Assert.Equal(RenderState.Done, job.State);
        Assert.True(File.Exists(Path.Combine(_dir.Path, "lesson.email.mp4")) && File.Exists(Path.Combine(_dir.Path, "lesson.square.mp4")));
        Assert.Equal(shares.Order(), shares);
        foreach (var (from, to) in new[] { (0.05, 0.32), (0.34, 0.65), (0.67, 0.99) }) Assert.Contains(shares, s => s > from && s < to);
        Assert.Contains("lesson.email.mp4", job.Message);
        Assert.Contains("of the 18 MB allowed", job.Message);
    }
}
