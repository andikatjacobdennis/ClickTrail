using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What moves is heard when it is asked for, a clip's own sound is heard while the clip shows, and a kind of scene's own sounds with "effects".</summary>
public sealed class MovementSoundTests
{
    private const int Rate = SoundTrack.SampleRate;

    private static VideoComposition Silent(string scene, string voice = "") =>
        VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "voice": { "loudness": false, "compressor": false, "clickSounds": false, "effects": false{{voice}} }, "scenes": [ {{scene}} ] }""");

    /// <summary>How loud it is between two moments.</summary>
    private static double Loud(short[] sound, double from, double to) =>
        sound.Skip((int)(from * Rate)).Take((int)((to - from) * Rate)).Select(s => Math.Abs((double)s)).DefaultIfEmpty(0).Max();

    [Fact]
    public void The_camera_and_labels_are_heard_only_when_movement_sounds_are_on()
    {
        const string scene = """
            { "kind": "card", "title": "Look", "seconds": 6, "camera": { "moves": [ { "at": 2, "seconds": 0.8, "scale": 1.4 } ] },
              "elements": [ { "type": "badge", "text": "1", "at": 4 }, { "type": "badge", "text": "2", "at": 4.05, "x": 0.8 } ] }
            """;
        var off = Silent(scene);
        Assert.Empty(off.Validate());
        Assert.Equal(0, Loud(CompositionSound.Mix(new CompositionTimeline(off), new Dictionary<int, PcmAudio>(), null), 0, 6));

        var on = Silent(scene, ", \"movementSounds\": true");
        var t = new CompositionTimeline(on);
        var heard = CompositionSound.MovementTimes(t, 0).ToList();
        Assert.Single(heard, h => h.Sound == "whoosh");
        Assert.Single(heard, h => h.Sound == "pop");   // two that come in together are one sound
        var mix = CompositionSound.Mix(t, new Dictionary<int, PcmAudio>(), null);
        Assert.Equal(0, Loud(mix, 0, 1.9));
        Assert.True(Loud(mix, 2.1, 2.8) > 200, "the camera's whoosh");
        Assert.True(Loud(mix, 3.95, 4.3) > 200, "the label's pop");
        Assert.Equal(0, Loud(mix, 5, 6));
    }

    [Fact]
    public void A_clip_is_heard_while_it_shows_as_loud_as_it_is_set()
    {
        var c = Silent("""{ "kind": "card", "title": "A clip", "seconds": 5, "elements": [ { "type": "image", "clip": "talk.mp4", "at": 1, "until": 3, "enter": "none", "exit": "none", "play": { "volume": 0.5 } } ] }""");
        var tone = new PcmAudio(16_000, Enumerable.Range(0, 16_000 * 4).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 200 * i / 16_000.0))).ToArray());
        var mix = CompositionSound.Mix(new CompositionTimeline(c), new Dictionary<int, PcmAudio>(), null, null, new Dictionary<string, PcmAudio> { ["talk.mp4"] = tone });
        Assert.Equal(0, Loud(mix, 0, 0.98));
        Assert.InRange(Loud(mix, 1.5, 2.5), 3600, 4400);
        Assert.Equal(0, Loud(mix, 3.1, 5));
    }
}
