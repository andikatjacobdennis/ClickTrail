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

    [Theory]
    [InlineData("frames", "frames", 1240, 5400, 60, "video frame 1,240 of 5,400, 22%, about 3 min left")]
    [InlineData("frames", "frames", 5, 5400, 2, "video frame 5 of 5,400, 0%, working out the time left")]
    [InlineData("frames", "frames", 5400, 5400, 90, "video frame 5,400 of 5,400, 100%, finishing")]
    [InlineData("voice", "scenes", 3, 12, 60, "voice: 3 of 12 scenes, 25%, about 3 min left")]
    [InlineData("frames", "frames", 7, 0, 60, "video frame 7")]
    public void A_window_is_told_how_many_there_are_and_the_time_left(string step, string unit, int done, int total, int seconds, string expected) =>
        Assert.Equal(expected, RenderProgressText.Text(step, unit, done, total, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void A_window_is_told_a_few_times_a_second_and_always_of_the_last_frame()
    {
        var now = TimeSpan.Zero;
        var texts = new List<string>();
        var progress = new RenderProgressText(texts.Add, () => now);
        progress.Begin("frames", "frames", 1000);
        for (int f = 1; f <= 999; f++) { now += TimeSpan.FromMilliseconds(10); progress.Report(f); }
        progress.Report(500); // an earlier frame finishing late does not count back
        Assert.InRange(texts.Count, 35, 45);
        progress.Report(1000);
        Assert.Equal("video frame 1,000 of 1,000, 100%, finishing", texts[^1]);
    }

    private sealed class Bar : IProgress<double>
    {
        public readonly List<double> Seen = new();
        public void Report(double value) => Seen.Add(value);
    }

    [Fact]
    public void A_bar_goes_up_once_from_the_voice_to_the_last_frame()
    {
        var bar = new Bar();
        var share = new RenderShare(bar);
        share.Begin("voice", "scenes", 4);
        share.Report(2);
        Assert.Equal(0.05, bar.Seen[^1], 9);
        share.Begin("sound", "minutes", 20);
        share.Report(10);
        // Frames are counted, not percent: 100 of 5,400 are hardly begun.
        share.Begin("frames", "frames", 5400);
        share.Report(100);
        Assert.Equal(0.1 + 0.9 * 100 / 5400, bar.Seen[^1], 9);
        share.Report(5400);
        share.Report(5399);
        Assert.Equal(1, bar.Seen[^1]);
        Assert.Equal(bar.Seen.Order(), bar.Seen);

        // A document: its pictures, without any steps.
        var pages = new Bar();
        new RenderShare(pages, 8).Report(2);
        Assert.Equal(new[] { 0.25 }, pages.Seen);
    }

    [Fact]
    public void A_bar_keeps_room_for_coding_again_and_for_the_other_versions()
    {
        var bar = new Bar();
        IRenderProgress share = new RenderShare(bar);
        share.Version(1, 2, limited: true);
        share.Begin("frames", "frames", 100);
        share.Report(100);
        Assert.Equal(0.25, bar.Seen[^1], 9);       // half of the first of two
        share.Begin(RenderProgressText.Trying, "frames", 40);
        share.Report(40);
        share.Begin(RenderProgressText.Trying, "frames", 40);
        share.Report(20);                          // a second trial does not take it back
        Assert.Equal(0.275, bar.Seen[^1], 9);
        share.Begin(RenderProgressText.Fitting, "frames", 100);
        share.Report(100);
        Assert.Equal(0.5, bar.Seen[^1], 9);
        share.Version(2, 2, limited: false);
        share.Begin("frames", "frames", 100);
        share.Report(50);
        Assert.Equal((1 + 0.55) / 2, bar.Seen[^1], 9);
        share.Report(100);
        Assert.Equal(1, bar.Seen[^1], 9);
        Assert.Equal(bar.Seen.Order(), bar.Seen);
    }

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
