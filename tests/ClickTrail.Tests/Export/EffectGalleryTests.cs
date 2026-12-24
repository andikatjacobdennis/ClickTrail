using ClickTrail.Core.Model;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>The sheet of effects: everything there is, on one sample scene, with its name and settings.</summary>
public sealed class EffectGalleryTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public EffectGalleryTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Everything_there_is_is_on_the_sheet_once_with_settings_that_work()
    {
        var picture = Path.Combine(_dir.Path, "sample.png");
        File.WriteAllBytes(picture, new byte[] { 1 });
        Assert.DoesNotContain(EffectGallery.Make(picture.Replace('\\', '/')).Samples, s => s.Name == "shader");
        var shader = Path.Combine(_dir.Path, "own.hlsl");
        File.WriteAllText(shader, ShaderFile.Sample);
        var (video, samples) = EffectGallery.Make(picture.Replace('\\', '/'), shader.Replace('\\', '/'));
        Assert.Empty(video.Unknown);
        Assert.Empty(video.Validate());
        IEnumerable<string> On(string group) => samples.Where(s => s.Group == group).Select(s => s.Name);
        Assert.Equal(PixelEffects.All.Select(e => e.Name).Prepend("no effect"), On(EffectGallery.Effects));
        Assert.Equal(Enum.GetValues<TransitionKind>().Where(k => k != TransitionKind.Cut).Select(k => System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(k.ToString())), On(EffectGallery.Changes));
        Assert.Equal(ParticleSettings.Kinds, On(EffectGallery.Air));
        var t = new CompositionTimeline(video);
        Assert.All(samples, s => Assert.InRange(s.At, 0, t.Lengths[s.Scene]));
        // A change of scene is seen while it happens.
        Assert.All(samples.Where(s => s.Group == EffectGallery.Changes), s => Assert.InRange(s.At / t.TransitionLength(s.Scene), 0.3, 0.6));
        // What is written under a tile is what is used: the usual value, unless the scene gives another.
        Assert.Equal("angle 12, x 0.7, y 0.27", samples.Single(s => s.Name == "spin-blur").Settings);
        Assert.StartsWith("rate 40, life 9", samples.Single(s => s.Name == "snow").Settings, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_saves_one_picture_and_says_what_is_wrong()
    {
        var tools = new VideoTools(() => new VideoStudio(new VideoWriter { CacheFolder = null }));
        Assert.True(VideoTools.Has("effects") && VideoTools.HasForAssistants("effects"));
        Assert.Contains("Add --out", tools.Run("effects", Array.Empty<string>()).Text, StringComparison.Ordinal);
        Assert.Contains("needs no composition", tools.Run("effects", new[] { "a.json", "--out", "b.png" }).Text, StringComparison.Ordinal);
        string sheet = Path.Combine(_dir.Path, "effects.png");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var said = tools.Run("effects", new[] { "--out", sheet });
        _output.WriteLine($"{watch.Elapsed.TotalSeconds:0.0} s: {said.Text}");
        Assert.Equal(0, said.Code);
        using (var s = File.OpenRead(sheet))
        {
            var picture = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            Assert.InRange(picture.PixelWidth, 2500, 3500);
            Assert.InRange(picture.PixelHeight, 2500, 5000);
        }
        Assert.Contains("already exists", tools.Run("effects", new[] { "--out", sheet }).Text, StringComparison.Ordinal);
        // The sample it was made from is not left behind.
        Assert.DoesNotContain(Directory.EnumerateDirectories(Path.GetTempPath(), "clicktrail-effects-*"), d => Directory.GetCreationTimeUtc(d) > DateTime.UtcNow - watch.Elapsed);
    }

    [Fact]
    public void The_scenes_to_start_from_have_a_group_of_effects()
    {
        var group = SceneGallery.All.Where(g => g.Group == "Effects").ToList();
        Assert.InRange(group.Count, 6, 8);
        Assert.All(group, g => Assert.Contains(new[] { "adjust", "particles", "accentGlow", "\"page\"" }, w => g.Json.Contains(w, StringComparison.Ordinal)));
    }
}
