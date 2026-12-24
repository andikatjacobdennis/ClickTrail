using System.IO;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>Scenes with characters as their authors write them: what is wrong is told with what to write, what they do is told in words, and all of it is drawn.</summary>
public sealed class SolidCharacterSceneTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClickTrail.Tests", "characters-" + Guid.NewGuid().ToString("N"));
    public SolidCharacterSceneTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static string P(string path) => path.Replace('\\', '/');
    private string Person() => FigureSamples.Person(_folder, motions: new Dictionary<string, FigureSamples.Recorded> { ["walk"] = FigureSamples.Walk(FigureSamples.Long, 1.4), ["bow"] = FigureSamples.Bends(FigureSamples.Long) }, build: FigureSamples.Long);
    private static string Scene(string solid, double seconds = 10, string narration = "") => $$"""{ "kind": "solid", "seconds": {{seconds}}, {{(narration.Length > 0 ? $"\"narration\": \"{narration}\", " : "")}}"solid": {{solid}} }""";

    [Theory]
    // The characters.
    [InlineData("""{ "characters": { "ann": { "view": "sideways" } } }""", "\"view\" is front, three-quarter, side or back")]
    [InlineData("""{ "characters": { "ann": { "feel": "hapy" } } }""", "did you mean \"happy\"")]
    [InlineData("""{ "characters": { "ann": { "colours": { "shoos": "c1" } } } }""", "did you mean \"shoes\"")]
    [InlineData("""{ "characters": { "ann": { "colours": { "hair": "redish" } } } }""", "is not a colour")]
    [InlineData("""{ "characters": { "ann": { "at": [1] } } }""", "where it stands on the ground: [x, y]")]
    [InlineData("""{ "characters": { "ann": { "size": -2 } } }""", "how tall it is")]
    [InlineData("""{ "characters": { "ann": { "rig": "sample:dog house" } } }""", "sample:grown")]
    [InlineData("""{ "characters": { "ann": { "hair": "bald" } } }""", "short")]
    [InlineData("""{ "characters": { "ann": { "poses": { "salute": { "elbow": 90 } } } } }""", "has no bone \"elbow\"")]
    [InlineData("""{ "characters": { "ann": { "poses": { "salute": { "forearmR": 200 } } } } }""", "more than 180 degrees")]
    [InlineData("""{ "characters": { "box": { } }, "shapes": [{ "shape": "box", "name": "box" }] }""", "a shape is called the same")]
    // What they do.
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "wawe" }] }""", "did you mean \"wave\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "wave", "who": "bob" }] }""", "there is no character \"bob\"")]
    [InlineData("""{ "shapes": [{ "shape": "box" }], "steps": [{ "do": "wave" }] }""", "the scene has none")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "to": [1, 0] }] }""", "write it with \"do\" (\"walk\")")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "walk" }] }""", "needs a place to walk")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "walk", "to": "door" }] }""", "there is nothing called \"door\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "turn" }] }""", "say how ann turns")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "turn", "facing": "north" }] }""", "facing")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "point" }] }""", "say what ann points at")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "reach" }] }""", "say what ann reaches")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "reach", "point": [0, -0.5, 1], "elbow": "north" }] }""", "\"elbow\" points out, in, down, up or back")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "reach", "point": [0, -0.5, 0.2], "foot": "left", "knee": "up" }] }""", "\"knee\" points out, in or front")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "reach", "point": [0, -0.5, 1], "knee": "out" }] }""", "\"knee\" is for a foot")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "reach", "point": [0, -0.5, 1.4], "foot": "left" }] }""", "too high for a foot of ann")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "feel" }] }""", "\"feel\" is an emotion")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "feel", "mix": { "happy": 0.5, "blue": 0.5 } }] }""", "\"blue\" in \"mix\" is not an emotion")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "mouth", "mouth": "x" }] }""", "\"mouth\" is the shape of a sound")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "face" }] }""", "say which \"shapes\" of the face")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "face", "shapes": { "smyle": 1 } }] }""", "did you mean \"smile\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "face", "shapes": { "smile": 40 } }] }""", "0 (none) to 1 (all of it)")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "wave", "shapes": { "smile": 1 } }] }""", "write them with \"do\": \"face\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "pose", "pose": "statue" }] }""", "has no pose \"statue\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "pose" }] }""", "say which \"pose\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "brows", "brows": [3, 0] }] }""", "\"brows\" is how far each goes up")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "jump", "height": 3 }] }""", "\"height\" is how high it jumps")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "hold" }] }""", "\"hold\" needs \"prop\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "put" }] }""", "ann holds nothing to put")]
    [InlineData("""{ "characters": { "ann": { } }, "shapes": [{ "shape": "box", "name": "wall", "size": [3, 0.2, 2], "at": [0, -1, 1] }], "steps": [{ "do": "hold", "prop": "wall" }] }""", "too large for ann to carry")]
    [InlineData("""{ "characters": { "ann": { }, "ben": { } }, "shapes": [{ "shape": "sphere", "name": "ball", "size": 0.05, "at": [0, -0.4, 0.05] }], "steps": [{ "do": "hold", "prop": "ball" }, { "who": "ben", "do": "hold", "prop": "ball" }] }""", "let ann \"give\" it to ben")]
    [InlineData("""{ "characters": { "ann": { } }, "shapes": [{ "shape": "box", "name": "bar", "size": [0.4, 0.4, 1], "at": [0, -1, 0.5] }], "steps": [{ "do": "sit", "target": "bar" }] }""", "too high for ann to sit on")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "colours" }] }""", "say which \"colours\" change")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "motion" }] }""", "has no movements of its own")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "motion", "file": "dance.txt" }] }""", "is no file of recorded movements")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "motion", "file": "sample:danse" }] }""", "did you mean \"sample:dance\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "wave", "file": "dance.bvh" }] }""", "write it with \"do\": \"motion\"")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "move": { "ann": [1, 0] } }] }""", "goes on its own feet")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "together": true, "do": "wave" }] }""", "none before the first")]
    [InlineData("""{ "characters": { "ann": { }, "ben": { } }, "steps": [{ "do": "look", "target": "ben tail" }] }""", "tail")]
    public void What_is_wrong_is_told_with_what_to_write(string solid, string says) => FamilyCheck.Wrong(Scene(solid), says);

    [Fact]
    public void A_model_that_is_no_person_and_a_file_that_is_not_there_are_told()
    {
        FamilyCheck.Wrong(Scene("""{ "characters": { "ann": { "rig": "nowhere/person.glb" } } }"""), "person.glb");
        FamilyCheck.Wrong(Scene($$"""{ "characters": { "max": { "rig": "{{P(FigureSamples.Lamp(_folder))}}" } }, "steps": [{ "do": "wave" }] }"""), "cannot do \"wave\"");
        string person = P(Person()), dance = P(FigureSamples.Bvh(_folder, "dance.bvh", FigureSamples.Long, FigureSamples.Dance(FigureSamples.Long)));
        FamilyCheck.Wrong(Scene($$"""{ "characters": { "max": { "rig": "{{person}}" } }, "steps": [{ "do": "motion", "motion": "somersault" }] }"""), "somersault");
        FamilyCheck.Wrong(Scene($$"""{ "characters": { "max": { "rig": "{{person}}", "hair": "bun" } } }"""), "\"hair\" is for the samples");
        Assert.Empty(FamilyCheck.Problems(Scene($$"""{ "characters": { "max": { "rig": "{{person}}" } }, "steps": [{ "do": "motion", "file": "{{dance}}" }] }""")));
    }

    [Fact]
    public void What_they_do_is_told_in_words()
    {
        string Told(string solid) => SceneWords.For(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(solid)}} ] }""").Scenes[0]) ?? "";
        string told = Told("""
            { "characters": { "ann": { }, "tom": { "rig": "sample:kid" } }, "shapes": [{ "shape": "sphere", "name": "ball", "size": 0.1, "at": [0, -0.4, 0.1] }],
              "steps": [{ "do": "hold", "prop": "ball" }, { "do": "give", "prop": "ball", "target": "tom" }, { "who": "tom", "do": "walk", "to": [2, 0] }, { "do": "wave" }] }
            """);
        Assert.Contains("Ann, a grown person and Tom, a child", told);
        Assert.Contains("Ann takes the ball and gives the ball to Tom.", told);
        Assert.Contains("Tom walks.", told);
        Assert.Contains("Ann waves.", told);
    }

    [Fact]
    public void Every_file_of_a_character_is_known_to_the_video()
    {
        string person = P(Person()), dance = P(FigureSamples.Bvh(_folder, "dance.bvh", FigureSamples.Long, FigureSamples.Dance(FigureSamples.Long)));
        var c = FamilyCheck.Read(Scene($$"""{ "characters": { "max": { "rig": "{{person}}" }, "ann": { } }, "steps": [{ "do": "motion", "file": "{{dance}}" }] }"""));
        var named = CompositionFiles.Of(c).Select(f => P(f.Path)).ToList();
        Assert.Contains(person, named);
        Assert.Contains(dance, named);
        Assert.DoesNotContain(named, n => n.StartsWith("sample:"));
    }

    [Theory]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog" } }, "steps": [{ "do": "clap" }] }""", "rex")]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog" } }, "steps": [{ "do": "fall" }] }""", "rex")]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog", "hair": "bun" } } }""", "\"hair\"")]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog", "wears": ["cape"] } } }""", "\"wears\"")]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog", "colours": { "shirt": "#336699" } } } }""", "coat")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "wag" }] }""", "wag")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "flap" }] }""", "wings")]
    [InlineData("""{ "characters": { "ann": { "wears": ["hat"] } } }""", "cape")]
    [InlineData("""{ "characters": { "ann": { "hair": "pony" } } }""", "ponytail")]
    [InlineData("""{ "characters": { "ann": { "swings": ["tail"] } } }""", "\"swings\"")]
    public void What_a_dog_or_a_garment_cannot_do_is_told(string solid, string says) => FamilyCheck.Wrong(Scene(solid), says);

    [Theory]
    [InlineData("""{ "characters": { "ann": { }, "ben": { "at": [0.9, 0] } }, "steps": [{ "do": "shake-hands", "target": "ben" }] }""", "ann shakes hands with ben")]
    [InlineData("""{ "characters": { "ann": { }, "ben": { "at": [0.9, 0] } }, "steps": [{ "do": "dance", "target": "ben" }] }""", "ann dances with ben")]
    [InlineData("""{ "characters": { "ann": { }, "tom": { "rig": "sample:kid", "at": [0.9, 0] } }, "steps": [{ "do": "lift", "target": "tom" }] }""", "ann lifts tom up")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "fall" }] }""", "ann falls")]
    [InlineData("""{ "characters": { "rex": { "rig": "sample:dog" } }, "steps": [{ "do": "lie" }, { "do": "wag" }] }""", "rex lies down")]
    [InlineData("""{ "characters": { "ann": { "wears": ["wings"] } }, "steps": [{ "do": "flap" }] }""", "wings")]
    public void What_happens_is_said_for_those_who_cannot_see_it(string solid, string says) =>
        Assert.Contains(says, SceneWords.For(FamilyCheck.Read(Scene(solid, 14)).Scenes[0]), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task Every_scene_with_cloth_a_dog_a_fall_or_two_together_is_drawn_as_it_is_described() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "characters": { "ann": { "at": [-1, 0], "hair": "ponytail", "wears": ["cape"], "colours": { "cape": "#B23A48" } } }, "steps": [{ "do": "run", "to": [1, 0] }, { "do": "jump" }] }""", 7),
        Scene("""{ "characters": { "ann": { "wears": ["skirt", "scarf"], "hair": "pigtails" } }, "shapes": [{ "shape": "box", "name": "seat", "size": [0.5, 0.5, 0.44], "at": [0.8, 0, 0.22] }], "steps": [{ "do": "sit", "target": "seat" }] }""", 8),
        Scene("""{ "characters": { "ann": { "wears": ["wings"] } }, "steps": [{ "do": "flap" }] }""", 5),
        Scene("""{ "characters": { "ann": { "at": [-1.4, 0.4] }, "rex": { "rig": "sample:dog", "at": [-1.2, -0.5], "colours": { "coat": "#8A6A4A" } } }, "steps": [{ "do": "walk", "to": [0.2, 0.4] }, { "together": true, "who": "rex", "do": "run", "to": [0.7, -0.5] }, { "who": "rex", "do": "lie" }, { "who": "rex", "do": "wag" }] }""", 9),
        Scene("""{ "characters": { "ann": { "wears": ["skirt"] } }, "steps": [{ "do": "fall", "to": "left" }, { "do": "stand" }] }""", 9),
        Scene("""{ "characters": { "ann": { "at": [-0.8, 0] }, "ben": { "at": [0.6, 0], "hair": "curly" } }, "steps": [{ "do": "shake-hands", "target": "ben" }, { "do": "dance", "target": "ben" }] }""", 20),
        Scene("""{ "characters": { "ann": { "at": [-0.6, 0] }, "tom": { "rig": "sample:kid", "at": [0.4, 0] } }, "steps": [{ "do": "lift", "target": "tom" }] }""", 9),
    }, uprightToo: true);

    [Fact]
    public async Task Every_kind_of_scene_with_characters_is_drawn_as_it_is_described()
    {
        string person = P(Person()), dance = P(FigureSamples.Bvh(_folder, "dance.bvh", FigureSamples.Long, FigureSamples.Dance(FigureSamples.Long))), lamp = P(FigureSamples.Lamp(_folder));
        await FamilyCheck.AllAsync(new[]
        {
            Scene("""{ "characters": { "ann": { "label": "Ann", "feel": "happy" }, "ben": { "hair": "curly", "colours": { "shirt": "c4", "hair": "#2B2118" } } }, "steps": [{ "do": "wave" }, { "who": "ben", "do": "nod" }, { "do": "say", "target": "ben" }] }""", 9, "Hello Ben. Nice to see you. How do you like our new garden?"),
            Scene("""{ "characters": { "tom": { "rig": "sample:kid", "at": [-0.6, 0] }, "ann": { "hair": "bun", "at": [0.6, 0] } }, "shapes": [{ "shape": "sphere", "name": "ball", "size": 0.1, "at": [-0.6, -0.5, 0.1] }], "steps": [{ "do": "hold", "prop": "ball" }, { "do": "give", "prop": "ball", "target": "ann" }, { "who": "ann", "do": "feel", "feel": "grateful" }] }""", 14),
            Scene("""{ "characters": { "ann": { "at": [-1.4, 0], "view": "side" } }, "shapes": [{ "shape": "box", "name": "chair", "size": [0.5, 0.5, 0.44], "at": [0.9, 0, 0.22] }], "steps": [{ "do": "sit", "target": "chair", "note": "She sits down." }, { "do": "think" }, { "do": "stand" }] }""", 16),
            Scene($$"""{ "look": "cartoon", "characters": { "max": { "rig": "{{person}}" } }, "steps": [{ "do": "motion", "motion": "walk" }, { "do": "face", "shapes": { "smile": 1 } }] }""", 9),
            Scene($$"""{ "look": "clay", "characters": { "ann": { } }, "steps": [{ "do": "motion", "file": "{{dance}}" }] }""", 9),
            Scene($$"""{ "characters": { "bulb": { "rig": "{{lamp}}", "size": 1 } }, "steps": [{ "do": "turn", "facing": "left" }, { "do": "jump" }] }""", 8),
            Scene("""{ "characters": { "ann": { "at": [0, 0] } }, "shapes": [{ "shape": "box", "name": "step", "size": [0.7, 0.5, 0.25], "at": [0, -0.8, 0.125] }], "steps": [{ "do": "reach", "target": "step", "foot": "right", "knee": "out" }, { "do": "reach", "point": [0.3, -0.5, 1.8] }] }""", 12),
        }, uprightToo: true);
    }
}
