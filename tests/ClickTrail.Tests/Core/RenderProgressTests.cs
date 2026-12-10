using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

public sealed class RenderProgressTests
{
    [Fact]
    public void A_line_shows_the_count_the_percentage_and_the_time_left()
    {
        Assert.Equal("Frames: 12,345 of 200,000 frames (6%), about 2 h 17 min left",
            RenderProgressWriter.Line("frames", "frames", 12_345, 200_000, TimeSpan.FromMinutes(9)));
        Assert.Equal("Voice: 393 of 786 scenes (50%), about 20 min left",
            RenderProgressWriter.Line("voice", "scenes", 393, 786, TimeSpan.FromMinutes(20)));
    }

    [Theory]
    [InlineData(0, 100, 60, "working out the time left")]
    [InlineData(5, 100, 5, "working out the time left")]
    [InlineData(99, 100, 60, "less than a minute left")]
    [InlineData(100, 100, 60, "done")]
    public void The_time_left_is_plain(int done, int total, int seconds, string expected) =>
        Assert.Equal(expected, RenderProgressWriter.TimeLeft(done, total, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void It_writes_once_per_percent_and_restarts_the_clock_for_each_step()
    {
        var now = TimeSpan.Zero;
        var lines = new List<string>();
        var progress = new RenderProgressWriter(lines.Add, () => now);

        progress.Begin("voice", "scenes", 4);
        for (int i = 1; i <= 4; i++) { now += TimeSpan.FromMinutes(1); progress.Report(i); }
        Assert.Equal(5, lines.Count); // the start, then each scene is a new percent
        Assert.Equal("Voice: 1 of 4 scenes (25%), about 3 min left", lines[1]);
        Assert.Equal("Voice: 4 of 4 scenes (100%), done", lines[4]);

        lines.Clear();
        progress.Begin("frames", "frames", 1000);
        for (int f = 1; f <= 9; f++) progress.Report(f); // all under 1%: no new line
        progress.Report(5);                               // an earlier frame finishing late does not count back
        Assert.Single(lines);
        now += TimeSpan.FromMinutes(1);
        progress.Report(10);                              // 1%, a minute after the step began
        Assert.Equal("Frames: 10 of 1,000 frames (1%), about 1 h 39 min left", lines[^1]);
        progress.Report(11);                              // still 1%: quiet
        Assert.Equal(2, lines.Count);
        now += TimeSpan.FromSeconds(31);
        progress.Report(12);                              // still 1%, but half a minute has passed
        Assert.Equal(3, lines.Count);
    }
}
