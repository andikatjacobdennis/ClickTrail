using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// The film of a person's face that moves a drawn character: its head moves and turns, its eyes close, its brows rise and
/// its mouth opens as theirs do. The name of the film, or its full form. All of it is worked out on this computer.
/// </summary>
[JsonConverter(typeof(FaceFilmConverter))]
public sealed class FaceFilm
{
    /// <summary>What can follow the film.</summary>
    public static readonly IReadOnlyList<string> Parts = new[] { "head", "eyes", "brows", "mouth" };

    /// <summary>The film: one person who looks into the camera, seen from the shoulders up. The camera's film saved from a recording is such a one.</summary>
    public string? Clip { get; set; }
    /// <summary>When the film starts, in seconds of the scene; for the presenter, in seconds of the video.</summary>
    public double Start { get; set; }
    /// <summary>Where in the film to begin, in seconds.</summary>
    public double From { get; set; }
    /// <summary>Where the face is, when it is not found by itself: [x, y, width, height] in shares of the film's picture, from the hairline to the chin and from ear to ear.</summary>
    public double[]? Box { get; set; }
    /// <summary>The second of the film in which the box fits (0, without one): best while the person looks into the camera, the eyes open and the mouth closed.</summary>
    public double? At { get; set; }
    /// <summary>How much of each movement the character makes: 1 as much as the person, 1.5 more, 0.5 half of it.</summary>
    public double Strength { get; set; } = 1;
    /// <summary>What follows the film when not all does: "head", "eyes", "brows", "mouth". The rest moves as it always does: the mouth with the voice, and the eyes blink.</summary>
    public List<string>? Only { get; set; }

    /// <summary>True when a part of the face ("eyes") follows the film.</summary>
    public bool Follows(string part) => Only is not { Count: > 0 } || Only.Contains(part, StringComparer.OrdinalIgnoreCase);

    /// <summary>The second of the film that goes with a second of the scene; null before it starts.</summary>
    public double? Second(double time) => time < Start - 1e-9 ? null : From + (time - Start);
}

/// <summary>Reads and writes a film of a face: "me.mp4", or its full form.</summary>
public sealed class FaceFilmConverter : JsonConverter<FaceFilm>
{
    public override FaceFilm? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return new FaceFilm { Clip = reader.GetString() };
        if (JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("\"face\" is the name of a film of a face (\"me.mp4\"), or { \"clip\": \"me.mp4\", \"from\": 12 }.");
        return FullForm.Read<FaceFilm>(full, options, "\"face\"");
    }

    public override void Write(Utf8JsonWriter writer, FaceFilm value, JsonSerializerOptions options)
    {
        if (value is { Clip: { } clip, Start: 0, From: 0, Box: null, At: null, Strength: 1, Only: null }) writer.WriteStringValue(clip);
        else FullForm.Write(writer, value, options);
    }
}

/// <summary>How a face is held at a moment, against how it usually is: what moves a drawn character.</summary>
/// <param name="Seen">1 while the face is seen, 0 when it is not; in between it goes back to how it usually is.</param>
/// <param name="X">How far the head has moved to the right in the picture, in widths of the head.</param>
/// <param name="Y">How far down.</param>
/// <param name="Near">How large it is seen against how large it usually is: 1.1 is a little nearer.</param>
/// <param name="Tilt">Tilted clockwise, as seen in the picture, in degrees.</param>
/// <param name="Turn">Turned to the right of the picture, in degrees.</param>
/// <param name="Nod">Nodded down, in degrees.</param>
/// <param name="EyeL">How open the eye on the left of the picture is: 0 shut, 1 as usual.</param>
/// <param name="EyeR">The one on the right.</param>
/// <param name="BrowL">The brow on the left: −1 drawn down, 0 as usual, 1 raised high.</param>
/// <param name="BrowR">The one on the right.</param>
/// <param name="Mouth">How far the mouth is open: 0 shut, 1 wide.</param>
public readonly record struct FaceMove(double Seen, double X, double Y, double Near, double Tilt, double Turn, double Nod, double EyeL, double EyeR, double BrowL, double BrowR, double Mouth)
{
    /// <summary>A face as it usually is, that nobody sees.</summary>
    public static readonly FaceMove None = new(0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 0, 0);

    /// <summary>Between two pictures of a film: 0 the first, 1 the second.</summary>
    public static FaceMove Between(FaceMove a, FaceMove b, double t)
    {
        double M(double p, double q) => p + (q - p) * t;
        return new(M(a.Seen, b.Seen), M(a.X, b.X), M(a.Y, b.Y), M(a.Near, b.Near), M(a.Tilt, b.Tilt), M(a.Turn, b.Turn), M(a.Nod, b.Nod), M(a.EyeL, b.EyeL), M(a.EyeR, b.EyeR), M(a.BrowL, b.BrowL), M(a.BrowR, b.BrowR),
            M(a.Mouth, b.Mouth));
    }

    /// <summary>With every movement so many times as large, and what does not follow the film left as it usually is.</summary>
    public FaceMove For(FaceFilm film)
    {
        double k = film.Strength;
        bool head = film.Follows("head"), eyes = film.Follows("eyes"), brows = film.Follows("brows");
        double Eye(double open) => eyes ? Math.Clamp(1 + (open - 1) * Math.Max(1, k), 0, 1.4) : 1;
        double Brow(double up) => brows ? Math.Clamp(up * k, -1.2, 1.4) : 0;
        return new(Seen, head ? X * k : 0, head ? Y * k : 0, head ? 1 + (Near - 1) * k : 1, head ? Tilt * k : 0, head ? Turn * k : 0, head ? Nod * k : 0, Eye(EyeL), Eye(EyeR), Brow(BrowL), Brow(BrowR),
            film.Follows("mouth") ? Math.Clamp(Mouth * k, 0, 1) : 0);
    }
}

/// <summary>Films of faces: what is wrong with their settings, their files, and how they move a drawn character.</summary>
public static class FaceFilms
{
    /// <summary>Every character of a video that is moved by a film, with where it is; the presenter has no scene.</summary>
    public static IEnumerable<(int? Scene, string Who, FaceFilm Film)> In(VideoComposition c)
    {
        if (c.Presenter?.Face is { } own) yield return (null, "the presenter", own);
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Kind == SceneKind.Stage && c.Scenes[i].Stage is { } stage)
                foreach (var (name, who) in stage.Characters) if (who.Face is { } film) yield return (i, $"\"{name}\"", film);
    }

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Presenter is not { Face: { } film } presenter) yield break;
        if (!string.Equals(presenter.Style, "mascot", StringComparison.OrdinalIgnoreCase)) yield return "\"presenter.face\" moves the 3D presenter: give the presenter \"style\": \"mascot\".";
        foreach (var p in Problems(film)) yield return $"\"presenter\": {p}";
    }

    internal static IEnumerable<string> Problems(Scene s, string at)
    {
        if (s.Stage is not { } stage) yield break;
        foreach (var (name, who) in stage.Characters)
        {
            if (who.Face is not { } film) continue;
            foreach (var p in Problems(film)) yield return $"{at}: character \"{name}\": {p}";
            if (Characters.RigOf(who, who.View ?? "front", out _) is not { } rig) continue;
            if (rig["head"] < 0) yield return $"{at}: character \"{name}\": \"face\" needs a part of its art with the name \"head\".";
            else if (!rig.Sample && film.Only is { } only && only.Any(p => p.ToLowerInvariant() is "eyes" or "brows"))
                yield return $"{at}: character \"{name}\": the eyes and brows of your own art are part of its pictures and cannot follow \"face\"; its \"head\" and its \"mouth\" (with \"mouths\") can.";
        }
    }

    private static IEnumerable<string> Problems(FaceFilm f)
    {
        if (string.IsNullOrWhiteSpace(f.Clip)) { yield return "\"face\" needs the name of a film of a face: \"face\": \"me.mp4\"."; yield break; }
        if (!TextFill.IsClip(f.Clip)) yield return $"\"face\": \"{Path.GetFileName(f.Clip)}\" is not a film; give a video file, such as \"me.mp4\".";
        if (f.Start is < 0 or > 36000 || !double.IsFinite(f.Start)) yield return "\"face.start\" is when the film starts, in seconds, 0 or more; to leave out its beginning give \"from\".";
        if (f.From is < 0 or > 36000 || !double.IsFinite(f.From)) yield return "\"face.from\" is the second of the film to begin at, 0 or more.";
        if (f.Strength is < 0.1 or > 3 || !double.IsFinite(f.Strength)) yield return "\"face.strength\" is 0.1 to 3 (1: the character moves as much as the person).";
        if (f.Only is { } only)
            foreach (var part in only.Where(p => !FaceFilm.Parts.Contains(p, StringComparer.OrdinalIgnoreCase))) yield return $"\"face.only\": \"{part}\" cannot follow a film; these can: {string.Join(", ", FaceFilm.Parts)}.";
        if (f.Box is { } box)
        {
            if (box.Length != 4 || box.Any(v => !double.IsFinite(v))) yield return "\"face.box\" is [x, y, width, height] of the face in shares of the film's picture, such as [0.4, 0.25, 0.2, 0.4].";
            else if (box[2] < 0.02 || box[3] < 0.02) yield return "\"face.box\": the face is too small in the film to see how it moves; it should be at least a fiftieth of the picture wide.";
            else if (box[0] < -0.01 || box[1] < -0.01 || box[0] + box[2] > 1.01 || box[1] + box[3] > 1.01) yield return "\"face.box\" goes outside the film's picture: [x, y, width, height] are shares of it, 0 to 1.";
        }
        else if (f.At is not null) yield return "\"face.at\" says when \"face.box\" fits; give the box, or leave \"at\" out.";
        if (f.At is < 0) yield return "\"face.at\" is a second of the film, 0 or more.";
    }

    internal static void Files(VideoComposition c, int? scene, Action<int?, NamedFileKind, string, string?, Action<string>> add)
    {
        if (scene is not { } at)
        {
            if (c.Presenter?.Face is { } own) add(null, NamedFileKind.Clip, "the film of the presenter's face", own.Clip, p => own.Clip = p);
            return;
        }
        if (c.Scenes[at].Stage is not { } stage) return;
        foreach (var (name, who) in stage.Characters)
            if (who.Face is { } film) add(at, NamedFileKind.Clip, $"the film of {name}'s face", film.Clip, p => film.Clip = p);
    }

    /// <summary>A drawn character that does what a filmed face does. What does not follow the film stays as it was.</summary>
    public static StagePose On(StagePose pose, FaceMove filmed, FaceFilm film)
    {
        double k = Math.Clamp(filmed.Seen, 0, 1);
        if (k <= 0) return pose;
        var now = filmed.For(film);
        var rig = pose.Rig;
        int side = pose.Facing < 0 ? -1 : 1, head = rig["head"], torso = rig["torso"];
        var made = pose;
        if (film.Follows("head") && head >= 0)
        {
            var angles = (double[])pose.Angles.Clone();
            const double degree = Math.PI / 180;
            // The body leans a little to where the head has gone, and the head stays as it was held.
            double lean = 0;
            if (torso >= 0)
            {
                double wide = StagePlan.HeadHalfWidth(rig) is > 0 and var half ? 2 * half : 0.16 * rig.Height;
                double tall = Math.Max(0.05 * rig.Height, Math.Abs(rig.Parts[torso].Pivot.Y - rig.Parts[head].Pivot.Y) + wide / 2);
                lean = Math.Clamp(now.X * wide / tall, -0.12, 0.12) * side * k;
                angles[torso] += lean;
            }
            bool sideways = rig.View == "side";
            // Seen from the side, a nod turns the drawn head, and a tilt is hardly seen.
            double turned = sideways ? Math.Clamp(now.Nod, -30, 30) * 0.8 * degree : Math.Clamp(now.Tilt, -32, 32) * degree * side;
            angles[head] += turned * k - lean;
            made = made with
            {
                Angles = angles,
                Turned = sideways ? (0, 0) : (Math.Sin(Math.Clamp(now.Turn, -55, 55) * degree) * side * k, Math.Sin(Math.Clamp(now.Nod, -40, 40) * degree) * k),
            };
        }
        double Mix(double was, double will) => was + (will - was) * k;
        if (film.Follows("eyes"))
        {
            var (l, r) = side < 0 ? (now.EyeR, now.EyeL) : (now.EyeL, now.EyeR);
            made = made with { EyeL = Mix(pose.EyeL, l), EyeR = Mix(pose.EyeR, r) };
        }
        if (film.Follows("brows"))
        {
            var (l, r) = side < 0 ? (now.BrowR, now.BrowL) : (now.BrowL, now.BrowR);
            made = made with { BrowL = Math.Clamp(pose.BrowL + l * k, -1.2, 1.5), BrowR = Math.Clamp(pose.BrowR + r * k, -1.2, 1.5) };
        }
        if (film.Follows("mouth") && k >= 0.5)
        {
            double open = now.Mouth * k;
            // A character with mouths of its own takes the one that is as open.
            string shape = open < 0.08 ? "rest" : open < 0.3 ? "e" : open < 0.65 ? "o" : "a";
            made = made with { MouthOpen = open, Mouth = shape, Talking = shape != "rest" };
        }
        return made;
    }
}
