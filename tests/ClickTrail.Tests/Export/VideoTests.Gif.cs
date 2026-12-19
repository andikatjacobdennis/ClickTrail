using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

public sealed partial class VideoTests
{
    [Fact]
    public async Task A_gif_lasts_as_long_as_the_video_it_comes_from()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter());
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Timed.gif"), ExportFormat.Gif, false, Small));
        using var fs = File.OpenRead(result.OutputPath);
        var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        int hundredths = decoder.Frames.Sum(f => Convert.ToInt32(((BitmapMetadata)f.Metadata).GetQuery("/grctlext/Delay")));
        double seconds = Plan(Small).FrameCount / (double)Small.FramesPerSecond;
        // Each frame's delay is rounded to hundredths, but the roundings do not add up: one hundredth at most in all.
        Assert.InRange(hundredths, Math.Round(seconds * 100) - 1, Math.Round(seconds * 100) + 1);
    }
}
