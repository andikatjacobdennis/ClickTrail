using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>The settings of a film of a face, what is wrong with them, and how what was found moves a drawn character.</summary>
public class FaceFilmTests
{
    private static VideoComposition Stage(string face, string character = "\"rig\": \"sample:grown\"") => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "stage", "seconds": 3, "stage": {
          "characters": { "maya": { {{character}}, "x": 0.5, "face": {{face}} } }, "steps": [ { "at": 0.5, "who": "maya", "do": "nod" } ] } } ] }
        """);

    [Fact]
    public void A_film_is_given_by_its_name_or_in_full_and_written_back_as_short_as_it_can_be()
    {
        var c = Stage("\"me.mp4\"");
        Assert.Empty(c.Validate());
        var film = c.Scenes[0].Stage!.Characters["maya"].Face!;
        Assert.Equal(("me.mp4", 0.0, 0.0, 1.0), (film.Clip, film.Start, film.From, film.Strength));
        Assert.True(film.Follows("mouth"));
        Assert.Contains("\"face\": \"me.mp4\"", c.ToJson());
        var full = Stage("{ \"clip\": \"me.mp4\", \"start\": 1, \"from\": 12, \"strength\": 1.5, \"only\": [\"head\", \"eyes\"] }");
        Assert.Empty(full.Validate());
        film = VideoComposition.FromJson(full.ToJson()).Scenes[0].Stage!.Characters["maya"].Face!;
        Assert.Equal((1.0, 12.0, 1.5), (film.Start, film.From, film.Strength));
        Assert.False(film.Follows("mouth"));
        // The first second of the scene is before the film; then it begins at its own twelfth.
        Assert.Null(film.Second(0.5));
        Assert.Equal(12.5, film.Second(1.5)!.Value, 9);
        Assert.Contains("\"film\"", Assert.Throws<InvalidDataException>(() => Stage("{ \"film\": \"me.mp4\" }")).Message);
    }

    [Theory]
    [InlineData("{ \"from\": 3 }", "needs the name of a film")]
    [InlineData("\"me.png\"", "is not a film")]
    [InlineData("{ \"clip\": \"me.mp4\", \"from\": -1 }", "\"face.from\"")]
    [InlineData("{ \"clip\": \"me.mp4\", \"start\": -1 }", "\"face.start\"")]
    [InlineData("{ \"clip\": \"me.mp4\", \"strength\": 9 }", "\"face.strength\"")]
    [InlineData("{ \"clip\": \"me.mp4\", \"only\": [\"ears\"] }", "\"ears\" cannot follow a film; these can: head, eyes, brows, mouth")]
    [InlineData("{ \"clip\": \"me.mp4\", \"box\": [0.4, 0.2] }", "[x, y, width, height]")]
    [InlineData("{ \"clip\": \"me.mp4\", \"box\": [0.8, 0.2, 0.4, 0.4] }", "goes outside")]
    [InlineData("{ \"clip\": \"me.mp4\", \"box\": [0.4, 0.2, 0.005, 0.4] }", "too small")]
    [InlineData("{ \"clip\": \"me.mp4\", \"at\": 2 }", "give the box")]
    public void What_is_wrong_is_said_with_what_to_write(string face, string says)
    {
        var problem = Assert.Single(Stage(face).Validate());
        Assert.StartsWith("Scene 1", problem);
        Assert.Contains("\"maya\"", problem);
        Assert.Contains(says, problem);
    }

    [Fact]
    public void Only_the_3D_presenter_can_follow_a_film_and_its_file_is_known()
    {
        static VideoComposition With(string presenter) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "presenter": { {{presenter}} }, "scenes": [ { "kind": "card", "title": "Hello" } ] }""");
        Assert.Contains(With("\"image\": \"me.png\", \"face\": \"me.mp4\"").Validate(), p => p.Contains("\"style\": \"mascot\""));
        var c = With("\"style\": \"mascot\", \"face\": \"me.mp4\"");
        Assert.Empty(c.Validate());
        Assert.Contains(CompositionFiles.Of(c), f => f.Path == "me.mp4");
        Assert.Contains(CompositionFiles.Of(Stage("\"me.mp4\"")), f => f.Path == "me.mp4");
    }

    private static StagePose Pose(string rig = "sample:grown", string view = "front", int facing = 1)
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "stage", "seconds": 3, "stage": { "characters": { "maya": { "rig": "{{rig}}", "view": "{{view}}", "facing": "{{(facing < 0 ? "left" : "right")}}" } },
              "steps": [ { "at": 2.5, "who": "maya", "do": "nod" } ] } } ] }
            """);
        Assert.Empty(c.Validate());
        return new CompositionTimeline(c).Lesson(0)!.Stage!.Pose(0, 1);
    }

    private static readonly FaceMove Move = new(1, 0.1, 0, 1, Tilt: 10, Turn: 20, Nod: 8, EyeL: 0, EyeR: 1, BrowL: 1, BrowR: 0, Mouth: 0.8);

    [Fact]
    public void A_character_does_what_the_face_does()
    {
        var (was, film) = (Pose(), new FaceFilm { Clip = "me.mp4" });
        var now = FaceFilms.On(was, Move, film);
        int head = was.Rig["head"];
        Assert.Equal(10 * Math.PI / 180, now.Angles[head] - was.Angles[head] + (now.Angles[was.Rig["torso"]] - was.Angles[was.Rig["torso"]]), 6);
        Assert.Equal(Math.Sin(20 * Math.PI / 180), now.Turned.X, 6);
        Assert.True(now.Turned.Y > 0);
        Assert.Equal((0.0, 1.0), (now.EyeL, now.EyeR));
        Assert.True(now.BrowL > was.BrowL + 0.9 && now.BrowR == was.BrowR);
        Assert.Equal(0.8, now.MouthOpen!.Value, 6);
        Assert.True(now.Talking);
        // Not seen, nothing changes; half seen, half of it.
        Assert.Same(was, FaceFilms.On(was, Move with { Seen = 0 }, film));
        Assert.Equal(was.EyeL / 2, FaceFilms.On(was, Move with { Seen = 0.5 }, film).EyeL, 6);
        // What does not follow the film stays as it was.
        var only = FaceFilms.On(was, Move, new FaceFilm { Clip = "me.mp4", Only = new() { "eyes" } });
        Assert.Equal((0.0, was.BrowL, was.Mouth), (only.EyeL, only.BrowL, only.Mouth));
        Assert.Null(only.MouthOpen);
        Assert.Equal(was.Angles[head], only.Angles[head]);
        // Twice as strong, everything goes twice as far.
        Assert.Equal(Math.Sin(40 * Math.PI / 180), FaceFilms.On(was, Move, new FaceFilm { Clip = "me.mp4", Strength = 2 }).Turned.X, 6);
    }

    [Fact]
    public void One_that_looks_the_other_way_does_it_as_seen_in_the_film()
    {
        var was = Pose(facing: -1);
        // Only a character whose drawing is mirrored is asked about here.
        if (was.Facing > 0) return;
        var now = FaceFilms.On(was, Move, new FaceFilm { Clip = "me.mp4" });
        // Drawn mirrored, the left eye of the picture is the drawing's right one.
        Assert.Equal((1.0, 0.0), (now.EyeL, now.EyeR));
        Assert.True(now.Turned.X < 0);
        Assert.True(now.Angles[was.Rig["head"]] < was.Angles[was.Rig["head"]]);
    }

    [Fact]
    public void Between_two_pictures_it_is_between_what_they_show()
    {
        var b = FaceMove.Between(FaceMove.None, Move, 0.25);
        Assert.Equal((0.25, 5.0, 0.75, 0.2), (b.Seen, b.Turn, b.EyeL, b.Mouth));
    }
}
