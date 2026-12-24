using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// What letters are filled with: a picture or a clip, seen through them as through a window. Its file name is enough
/// ("sea.jpg", "sea.mp4"); in full, { "clip": "sea.mp4", "zoom": 1.4 }.
/// </summary>
[JsonConverter(typeof(TextFillConverter))]
public sealed class TextFill
{
    /// <summary>A picture (PNG or JPEG) seen through the letters.</summary>
    public string? Image { get; set; }
    /// <summary>In place of a picture: a clip that plays inside the letters, again and again.</summary>
    public string? Clip { get; set; }
    /// <summary>Which part of the clip plays, and how: as "play" of an image element.</summary>
    public ClipPlay? Play { get; set; }
    /// <summary>Which part of a picture wider than the words is seen: 0 (its left) to 1 (its right).</summary>
    public double X { get; set; } = 0.5;
    /// <summary>Which part of a picture higher than the words is seen: 0 (its top) to 1 (its bottom).</summary>
    public double Y { get; set; } = 0.5;
    /// <summary>How large the picture is: 1 just covers the words (usual), 2 shows half of it, twice as large.</summary>
    public double Zoom { get; set; } = 1;
    /// <summary>How far a picture moves behind the letters while they show, in widths of the words: 0.2 to the right, -0.2 to the left.</summary>
    public double Drift { get; set; }
    /// <summary>Where the picture is as dark (or as light) as what is behind the letters, it is made lighter (or darker), just enough to be read; false shows it as it is.</summary>
    public bool Readable { get; set; } = true;
    /// <summary>The picture made sharper, cleaner or like another in its colours, as "fix" of an image element.</summary>
    public PictureFix? Fix { get; set; }
    /// <summary>A shaky, grainy or flickering clip put right, as "repair" of an image element.</summary>
    public ClipRepair? Repair { get; set; }

    /// <summary>How a clip plays inside letters: again and again, unless its author says how.</summary>
    [JsonIgnore] public ClipPlay Playing => Play ?? Usual;
    private static readonly ClipPlay Usual = new() { Play = "loop" };

    /// <summary>True for the name of a file that is a clip.</summary>
    internal static bool IsClip(string? file) => file is not null && Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v" or ".wmv" or ".avi" or ".mkv" or ".webm";
}

public sealed class TextFillConverter : JsonConverter<TextFill>
{
    public override TextFill? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return reader.GetString() is { } file && TextFill.IsClip(file) ? new TextFill { Clip = file } : new TextFill { Image = reader.GetString() };
        if (JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("What letters are filled with is the name of a picture or a clip (\"sea.jpg\"), or { \"clip\": \"sea.mp4\", \"zoom\": 1.4 }.");
        // A clip in letters plays on, also when only its start or its speed is given.
        if (full["play"] is JsonObject play && play["play"] is null) play["play"] = "loop";
        return FullForm.Read<TextFill>(full, options, "What letters are filled with");
    }

    public override void Write(Utf8JsonWriter writer, TextFill value, JsonSerializerOptions options)
    {
        bool plain = value is { Play: null, X: 0.5, Y: 0.5, Zoom: 1, Drift: 0, Readable: true, Fix: null, Repair: null };
        if (plain && value.Clip is null && value.Image is { } image && !TextFill.IsClip(image)) writer.WriteStringValue(image);
        else if (plain && value.Image is null && value.Clip is { } clip && TextFill.IsClip(clip)) writer.WriteStringValue(clip);
        else FullForm.Write(writer, value, options);
    }
}

public sealed partial class CanvasLayer
{
    /// <summary>A picture or a clip that every card's title is filled with: "sea.jpg", "sea.mp4", or { "clip": "sea.mp4", "zoom": 1.4 }.</summary>
    public TextFill? TitleFill { get; set; }
}

public sealed partial class Scene
{
    /// <summary>A picture or a clip that this card's title is filled with; left out: "canvas.titleFill". On a "centered" or "left" card the letters are then as large as the words allow.</summary>
    public TextFill? TitleFill { get; set; }
}

/// <summary>Letters filled with a picture or a clip: what is wrong with the settings, and their files.</summary>
internal static class TextFills
{
    private static IEnumerable<string> Problems(TextFill f, string name)
    {
        if (string.IsNullOrWhiteSpace(f.Image) && string.IsNullOrWhiteSpace(f.Clip)) { yield return $"\"{name}\" needs the name of a picture or a clip: \"{name[(name.IndexOf('.') + 1)..]}\": \"sea.jpg\"."; yield break; }
        if (f.Image is not null && f.Clip is not null) yield return $"\"{name}\": give an \"image\" or a \"clip\", not both.";
        if (f.Play is not null && f.Clip is null) yield return $"\"{name}.play\" is for a \"clip\"; a picture does not play (\"drift\": 0.2 moves it slowly).";
        if (f.Play is { } play)
        {
            if (!ClipPlay.Plays.Contains(play.Play, StringComparer.OrdinalIgnoreCase)) yield return $"\"{name}.play.play\" must be one of: {string.Join(", ", ClipPlay.Plays)}.";
            if (play.Speed is < 0.05 or > 20) yield return $"\"{name}.play.speed\" must be 0.05 to 20 (1 is as filmed).";
            if (play.From < 0 || play.To is { } to && to <= play.From) yield return $"\"{name}.play\": \"from\" is at least 0, and \"to\" after it.";
            if (play.Volume != 0) yield return $"\"{name}.play.volume\": a clip in letters is silent; give the scene a \"sounds\" entry for its sound.";
        }
        if (f.X is < 0 or > 1 || f.Y is < 0 or > 1) yield return $"\"{name}\": \"x\" and \"y\" say which part of the picture is seen, 0 (left, top) to 1 (right, bottom).";
        if (f.Zoom is < 1 or > 8 || !double.IsFinite(f.Zoom)) yield return $"\"{name}.zoom\" must be 1 (it just covers the words) to 8.";
        if (f.Drift is < -1 or > 1 || !double.IsFinite(f.Drift)) yield return $"\"{name}.drift\" must be -1 to 1 widths of the words (0.2 is a slow, calm movement).";
        else if (f.Drift != 0 && f.Clip is not null) yield return $"\"{name}.drift\" is for a picture; a clip moves by itself.";
        if (f.Repair is not { } repair) yield break;
        if (f.Clip is null) yield return $"\"{name}.repair\" is for a \"clip\"; a picture is put right with \"fix\".";
        foreach (var p in repair.Problems(name + ".repair")) yield return p;
    }

    public static IEnumerable<string> Problems(VideoComposition c, Scene s, string at)
    {
        if (s.TitleFill is { } title)
        {
            if (s.Kind != SceneKind.Card) yield return $"{at}: \"titleFill\" is for a card's title; here a text element can be filled (\"textFill\").";
            else if (s.TitleColors is not null) yield return $"{at}: a title has \"titleFill\" or \"titleColors\", not both.";
            else if ((s.Layout ?? c.Canvas.CardLayout) == CardLayout.Split) yield return $"{at}: \"titleFill\": the title of a card with \"layout\": \"split\" stands on the accent colour; use \"centered\" or \"left\".";
            foreach (var p in Problems(title, "titleFill")) yield return $"{at}: {p}";
        }
        var all = s.Elements ?? new();
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].TextFill is not { } fill) continue;
            string where = $"{at}: element {i + 1} ({JsonNamingPolicy.KebabCaseLower.ConvertName(all[i].Type.ToString())})";
            if (all[i].Type != ElementType.Text) { yield return $"{where}: \"textFill\" is for the letters of a \"text\" element."; continue; }
            if (all[i].Color2 is not null) yield return $"{where}: its letters have \"textFill\" or a blend of two colours (\"color2\"), not both.";
            foreach (var p in Problems(fill, "textFill")) yield return $"{where}: {p}";
        }
    }

    public static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Canvas.TitleFill is not { } fill) yield break;
        if (c.Canvas.TitleColors is not null) yield return "\"canvas\": titles have \"titleFill\" or \"titleColors\", not both.";
        foreach (var p in Problems(fill, "canvas.titleFill")) yield return p;
    }

    public static void Files(int? scene, TextFill? f, Action<int?, NamedFileKind, string, string?, Action<string>> add)
    {
        if (f is null) return;
        add(scene, NamedFileKind.Picture, "the picture in the letters", f.Image, p => f.Image = p);
        add(scene, NamedFileKind.Clip, "the clip in the letters", f.Clip, p => f.Clip = p);
        if (f.Fix is { } fix) add(scene, NamedFileKind.Picture, "the picture whose colours are matched", fix.Match, p => fix.Match = p);
        ClipRepairs.Files(scene, f.Repair, add);
    }
}

/// <summary>
/// A picture as the ink of letters. How light a colour is runs from 0 (black) to 1 (white), and how well it stands out on
/// another is a ratio of 1 to 21, both as the rules for readable text work them out.
/// </summary>
public static class PictureInk
{
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(v => v / 255.0).Select(s => (float)(s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4))).ToArray();
    private static readonly byte[] Coded = Enumerable.Range(0, 4096).Select(i => i / 4095.0).Select(v => (byte)Math.Round(255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055))).ToArray();

    public static double Light(byte r, byte g, byte b) => 0.2126 * Linear[r] + 0.7152 * Linear[g] + 0.0722 * Linear[b];

    /// <summary>
    /// How light ink has to be on a ground to stand out by <paramref name="contrast"/>: at least that light when
    /// <c>Up</c>, else at most.
    /// </summary>
    public static (bool Up, double Limit) On(double ground, double contrast)
    {
        double up = contrast * (ground + 0.05) - 0.05, down = (ground + 0.05) / contrast - 0.05;
        // Light letters on a dark ground and dark ones on a light ground, as plain letters would be.
        bool lighter = 1.05 / (ground + 0.05) >= (ground + 0.05) / 0.05;
        return lighter ? (true, Math.Min(1, up)) : (false, Math.Max(0, down));
    }

    /// <summary>
    /// Changes the parts of a picture that are too dark (or too light) to be read as letters: gently, so that its shapes
    /// stay, and nothing else. Clear parts take the colour given. The pixels are blue, green, red and clearness, straight.
    /// </summary>
    public static void Keep(byte[] pixels, bool up, double limit, byte r, byte g, byte b)
    {
        // Up: unchanged from one and a half times the limit on; below, black comes to the limit, and all between keeps its
        // order. Down: unchanged up to half the limit; above, ever nearer to the limit.
        const int steps = 1024;
        bool room = 1.5 * limit <= 1;
        double knee = up ? Math.Min(1, 1.5 * limit) : limit / 2;
        var to = new float[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double l = i / (double)steps, k = l / Math.Max(1e-6, knee);
            to[i] = (float)(up
                ? !room ? limit + (1 - limit) * l : l >= knee ? l : limit + (knee - limit) * k * k * k
                : l <= knee ? l : knee + (limit - knee) * (1 - Math.Exp(-(l - knee) / Math.Max(1e-6, limit - knee))));
        }
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a < 255)
            {
                pixels[i] = (byte)((pixels[i] * a + b * (255 - a)) / 255);
                pixels[i + 1] = (byte)((pixels[i + 1] * a + g * (255 - a)) / 255);
                pixels[i + 2] = (byte)((pixels[i + 2] * a + r * (255 - a)) / 255);
                pixels[i + 3] = 255;
            }
            float bl = Linear[pixels[i]], gl = Linear[pixels[i + 1]], rl = Linear[pixels[i + 2]], l = 0.2126f * rl + 0.7152f * gl + 0.0722f * bl;
            if (up ? room && l >= knee : l <= knee) continue;
            float want = to[(int)(l * steps + 0.5f)];
            if (up)
            {
                // Its own colour made stronger as far as that goes, and then paler.
                float most = Math.Max(rl, Math.Max(gl, bl)), k = Math.Min(want / Math.Max(l, 0.02f), 1 / Math.Max(most, 1e-4f)), white = Math.Max(0, (want - k * l) / Math.Max(1e-4f, 1 - k * l));
                (rl, gl, bl) = (rl * k + (1 - rl * k) * white, gl * k + (1 - gl * k) * white, bl * k + (1 - bl * k) * white);
            }
            else
            {
                float k = want / Math.Max(l, 1e-4f);
                (rl, gl, bl) = (rl * k, gl * k, bl * k);
            }
            pixels[i] = Coded[(int)(Math.Clamp(bl, 0, 1) * 4095 + 0.5f)];
            pixels[i + 1] = Coded[(int)(Math.Clamp(gl, 0, 1) * 4095 + 0.5f)];
            pixels[i + 2] = Coded[(int)(Math.Clamp(rl, 0, 1) * 4095 + 0.5f)];
        }
    }

    /// <summary>Clear parts of a picture take the colour given.</summary>
    public static void Under(byte[] pixels, byte r, byte g, byte b)
    {
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 255) continue;
            pixels[i] = (byte)((pixels[i] * a + b * (255 - a)) / 255);
            pixels[i + 1] = (byte)((pixels[i + 1] * a + g * (255 - a)) / 255);
            pixels[i + 2] = (byte)((pixels[i + 2] * a + r * (255 - a)) / 255);
            pixels[i + 3] = 255;
        }
    }
}
