using System.IO;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>The pointer kept as numbers beside a recorded screen.</summary>
public sealed class PointerTrackTests
{
    [Fact]
    public void A_pointer_that_rests_does_not_creep()
    {
        var track = new PointerTrack { Width = 1920, Height = 1080 };
        track.Add(0, 100, 100);
        for (int k = 1; k <= 300; k++) track.Add(k / 60.0, 100, 100);   // five seconds of rest
        track.Add(5.0167, 130, 100);
        track.Add(5.0333, 160, 100);
        Assert.Equal(4, track.Path.Count);
        Assert.Equal((100, 100), track.At(2.5));
        Assert.Equal((100, 100), track.At(4.99));
        Assert.Equal((130, 100), track.At(5.017));   // times are kept to a thousandth of a second
        Assert.Equal(145, track.At(5.025)!.Value.X, 0);
        Assert.Equal((160, 100), track.At(99));
        Assert.Equal((100, 100), track.At(-1));
        Assert.Null(new PointerTrack().At(1));
        track.Add(5.0, 0, 0);   // out of order: not kept
        Assert.Equal(4, track.Path.Count);
    }

    [Fact]
    public void Its_look_changes_only_when_it_changes()
    {
        var track = new PointerTrack();
        Assert.Equal(PointerShape.Arrow, track.ShapeAt(3));
        foreach (var (at, shape) in new[] { (0.0, PointerShape.Arrow), (0.5, PointerShape.Arrow), (1.0, PointerShape.Hand), (1.5, PointerShape.Hand), (2.0, PointerShape.Beam) }) track.Look(at, shape);
        Assert.Equal(3, track.Looks.Count);
        Assert.Equal(PointerShape.Hand, track.ShapeAt(1.99));
        Assert.Equal(PointerShape.Beam, track.ShapeAt(2));
    }

    [Fact]
    public void It_is_kept_as_a_file_and_read_again()
    {
        using var dir = new TempDir();
        var track = new PointerTrack { Width = 1280, Height = 720 };
        track.Add(0, 10, 20);
        track.Add(0.0166, 11.26, 20);
        track.Look(0, PointerShape.SizeWide);
        track.Presses.Add(new PointerPress { At = 1, X = 40, Y = 50, Times = 2, Bounds = new[] { 30.0, 40, 100, 24 }, Name = "Save" });
        track.Keys.Add(new PointerKeys(2, "Ctrl+S"));
        string file = Path.Combine(dir.Path, "pointer.json");
        track.Save(file);
        string text = File.ReadAllText(file);
        Assert.Contains("\"size-wide\"", text);
        Assert.Contains("Ctrl+S", text);
        Assert.DoesNotContain("until", text);
        var again = PointerTrack.Load(file);
        Assert.Equal(track.ToJson(), again.ToJson());
        Assert.Equal((1280, 720), (again.Width, again.Height));
    }

    [Fact]
    public void A_damaged_file_gives_what_can_be_used()
    {
        var track = PointerTrack.FromJson("""
            { "schema": "clicktrail.pointer.v1", "width": 100, "height": -5,
              "path": [[2, 5, 5], null, [1, 4, 4], [3], [-1, 0, 0], [1e99, 0, 0]],
              "looks": [null, { "at": 1, "shape": "hand" }],
              "presses": [null, { "at": 1, "x": 2, "y": 3, "until": 0.5, "times": 40, "button": "sideways", "bounds": [1, 2] }],
              "keys": [{ "at": 1, "text": " " }, { "at": 1, "text": "Enter" }] }
            """);
        Assert.Equal(new[] { 1.0, 2.0 }, track.Path.Select(p => p[0]));
        Assert.Equal(0, track.Height);
        var press = Assert.Single(track.Presses);
        Assert.Equal((null, 3, "left", null), (press.Until, press.Times, press.Button, press.Bounds));
        Assert.Equal("Enter", Assert.Single(track.Keys).Text);
        Assert.Contains("schema", Assert.Throws<InvalidDataException>(() => PointerTrack.FromJson("{ \"schema\": \"x\" }")).Message);
        Assert.Throws<InvalidDataException>(() => PointerTrack.FromJson("[]"));
        Assert.Throws<InvalidDataException>(() => PointerTrack.FromJson("no"));
        Assert.Throws<InvalidDataException>(() => PointerTrack.FromJson("{ \"schema\": \"clicktrail.pointer.v1\", \"looks\": [{ \"at\": 1, \"shape\": \"dog\" }] }"));
    }
}
