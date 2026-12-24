using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>What an element is.</summary>
public enum ElementType
{
    /// <summary>Words, whole or arriving by the letter, word or line; lit phrase by phrase; or word by word as they are said.</summary>
    Text,
    /// <summary>A speech bubble whose tail points at toX, toY.</summary>
    Bubble,
    /// <summary>A number or a letter on a disc or tile: steps and counts.</summary>
    Badge,
    /// <summary>Short labels that pop in one by one, each when its words are said.</summary>
    Chips,
    /// <summary>A frosted-glass panel: what lies under it shows through softly; with words, or behind other elements.</summary>
    Panel,
    /// <summary>A line icon (tick, warning, idea …), sharp at any size.</summary>
    Icon,
    /// <summary>A number that counts to its value.</summary>
    Counter,
    /// <summary>A clock that counts up or down.</summary>
    Timer,
    /// <summary>How full or how far, as a bar, a ring or a gauge.</summary>
    Meter,
    /// <summary>A drawn shape: a rectangle, circle, arrow, star, underline, or a path of your own.</summary>
    Shape,
    /// <summary>A picture, another step's screen or a clip: plain, in a laptop, phone, monitor or browser window, or tilted in depth.</summary>
    Image,
    /// <summary>Two pictures of the same thing with a line between them that slides across: before and after.</summary>
    Compare,
    /// <summary>A name with a role and a link, low on the screen.</summary>
    LowerThird,
    /// <summary>A small like-and-subscribe reminder.</summary>
    Reminder,
    /// <summary>An emoji, or a picture from the stickers folder.</summary>
    Sticker,
    /// <summary>The brand's logo coming in with a scale, a reveal and a glow.</summary>
    Logo,
    /// <summary>Small things in the air: sparkles, confetti, snow, rain, dust, sparks, or your own.</summary>
    Particles,
    /// <summary>Changes everything beneath it: a blur, a zoom, a colour look, a dimming.</summary>
    Adjust,
    /// <summary>Things that fall, bounce, roll and stack by their weight: blocks, balls or the letters of a word.</summary>
    Bodies,
    /// <summary>A rope or strands that swing.</summary>
    Rope,
    /// <summary>A flag or curtain in the wind.</summary>
    Flag,
    /// <summary>Drawn by hand, frame by frame: each drawing held for two or three of the video's pictures.</summary>
    Drawing,
}

/// <summary>How an element's colours are put onto what is beneath it.</summary>
public enum ElementBlend { Normal, Screen, Multiply, Overlay, Add, Darken, Lighten, Difference, SoftLight }

/// <summary>By what an entrance goes: the whole element, or each line, word or letter of its text in turn.</summary>
public enum PieceBy { Whole, Line, Word, Letter }

/// <summary>
/// How an element comes in or leaves: a name ("rise"), a name and what it goes by ("rise letters"), or the full form
/// ({ "kind": "rise", "by": "letter", "seconds": 0.5, "gap": 0.03, "ease": "back" }).
/// </summary>
[JsonConverter(typeof(EntranceConverter))]
public sealed class Entrance
{
    public string Kind { get; set; } = "fade";
    public PieceBy By { get; set; }
    /// <summary>How long the whole, or each piece, takes.</summary>
    public double? Seconds { get; set; }
    /// <summary>The time from one piece to the next.</summary>
    public double? Gap { get; set; }
    public Ease? Ease { get; set; }

    /// <summary>
    /// fade; pop (grows with a small overshoot); rise, drop, left, right (from below, above, the left, the right); zoom;
    /// spin; swing (from its top, as on a hinge); flip; blur; bounce (drops and bounces); draw (its line draws itself);
    /// wipe (uncovered from the left); type (letter by letter, with a cursor); none.
    /// </summary>
    public static readonly IReadOnlyList<string> Kinds = new[] { "fade", "pop", "rise", "drop", "left", "right", "zoom", "spin", "swing", "flip", "blur", "bounce", "draw", "wipe", "type", "none" };

    internal string? Problem() =>
        !Kinds.Contains(Kind, StringComparer.OrdinalIgnoreCase) ? $"\"{Kind}\" is not a way to come in or leave; use {string.Join(", ", Kinds)} (and \"letters\", \"words\" or \"lines\" after it for text)"
        : Seconds is < 0 or > 30 ? "an entrance's \"seconds\" must be 0 to 30"
        : Gap is < 0 or > 5 ? "an entrance's \"gap\" must be 0 to 5 seconds"
        : Ease?.Problem();
}

public sealed class EntranceConverter : JsonConverter<Entrance>
{
    public override Entrance? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String)
        {
            var words = (reader.GetString() ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var e = new Entrance { Kind = words.Length > 0 ? words[0].ToLowerInvariant() : "fade" };
            // "letters" alone is "rise letters".
            if (words.Length == 1 && By(words[0]) is { } alone) (e.Kind, e.By) = ("rise", alone);
            else if (words.Length > 1) e.By = By(words[1]) ?? throw new JsonException($"An entrance goes by \"letters\", \"words\" or \"lines\", not \"{words[1]}\".");
            return e;
        }
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("An entrance is a name (\"rise\") or { \"kind\": \"rise\", \"by\": \"letter\", \"seconds\": 0.5 }.");
        var made = new Entrance();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()?.ToLowerInvariant();
            reader.Read();
            switch (name)
            {
                case "kind": made.Kind = (reader.GetString() ?? "fade").ToLowerInvariant(); break;
                case "by": made.By = By(reader.GetString() ?? "") ?? PieceBy.Whole; break;
                case "seconds": made.Seconds = reader.GetDouble(); break;
                case "gap": made.Gap = reader.GetDouble(); break;
                case "ease": made.Ease = JsonSerializer.Deserialize<Ease>(ref reader, options); break;
                default: reader.Skip(); break;
            }
        }
        return made;
    }

    private static PieceBy? By(string word) => word.ToLowerInvariant() switch
    {
        "letter" or "letters" => PieceBy.Letter, "word" or "words" => PieceBy.Word, "line" or "lines" => PieceBy.Line, "whole" => PieceBy.Whole, _ => null,
    };

    public override void Write(Utf8JsonWriter writer, Entrance value, JsonSerializerOptions options)
    {
        if (value.Seconds is null && value.Gap is null && value.Ease is null)
        {
            writer.WriteStringValue(value.By == PieceBy.Whole ? value.Kind : value.Kind + " " + value.By.ToString().ToLowerInvariant() + "s");
            return;
        }
        writer.WriteStartObject();
        writer.WriteString("kind", value.Kind);
        if (value.By != PieceBy.Whole) writer.WriteString("by", value.By.ToString().ToLowerInvariant());
        if (value.Seconds is { } s) writer.WriteNumber("seconds", s);
        if (value.Gap is { } g) writer.WriteNumber("gap", g);
        if (value.Ease is { } e) { writer.WritePropertyName("ease"); JsonSerializer.Serialize(writer, e, options); }
        writer.WriteEndObject();
    }
}

/// <summary>A phrase of a text element drawn out for a while: lit, underlined, boxed, lifted, or all the rest dimmed.</summary>
public sealed class TextPhrase
{
    /// <summary>The words, as they stand in the text.</summary>
    public string Text { get; set; } = "";
    public Moment? At { get; set; }
    public Moment? Until { get; set; }
    /// <summary>"light" (its colour, the usual), "underline", "box", "lift" (a little larger and higher), "glow" (a soft light round it) or "alone" (the rest dims).</summary>
    public string? How { get; set; }
    public string? Color { get; set; }

    public static readonly IReadOnlyList<string> Hows = new[] { "light", "underline", "box", "lift", "glow", "alone" };
}

/// <summary>Copies of an element in a line, a ring or a grid, each a little later than the one before when "delay" is given.</summary>
public sealed class ElementRepeat
{
    public int Count { get; set; } = 3;
    /// <summary>"line", "ring" or "grid".</summary>
    public string In { get; set; } = "line";
    /// <summary>Line and grid: from one to the next across and down, in shares of the frame.</summary>
    public double? Dx { get; set; }
    public double? Dy { get; set; }
    /// <summary>Grid: how many in a row.</summary>
    public int? Columns { get; set; }
    /// <summary>Ring: how far from the middle, in shares of the frame's height.</summary>
    public double? Radius { get; set; }
    /// <summary>Ring: the angle of the first (0 is the top) and how far round they go, in degrees (360: all the way).</summary>
    public double From { get; set; }
    public double Sweep { get; set; } = 360;
    /// <summary>Ring: each is turned to face outwards.</summary>
    public bool Turn { get; set; } = true;
    public double Delay { get; set; }
    /// <summary>The last one's size and strength against the first's.</summary>
    public double EndScale { get; set; } = 1;
    public double EndOpacity { get; set; } = 1;
}

/// <summary>Faint copies of where a moving thing has just been.</summary>
public sealed class ElementTrail
{
    public int Copies { get; set; } = 6;
    /// <summary>How long ago each copy was, in seconds.</summary>
    public double Gap { get; set; } = 0.035;
    /// <summary>The nearest copy's strength; they fade to nothing.</summary>
    public double Strength { get; set; } = 0.45;
}

/// <summary>The part of an element that shows: inside a shape with soft or hard edges, or only where another element is drawn.</summary>
public sealed class ElementMask
{
    /// <summary>"circle", "round", "rect", "star", "triangle", "hexagon", "left", "right", "top" or "bottom" (fading out towards that side).</summary>
    public string? Shape { get; set; }
    /// <summary>The mask's middle and size, in shares of the element's own box (0.5, 0.5, 1 and 1 cover it).</summary>
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    public double Width { get; set; } = 1;
    public double Height { get; set; } = 1;
    /// <summary>How soft its edge is, as a share of its smaller side.</summary>
    public double Soft { get; set; }
    /// <summary>What is outside the shape shows instead.</summary>
    public bool Outside { get; set; }
    /// <summary>Another element's id: this one shows only where that one is drawn (words filled with a picture).</summary>
    public string? With { get; set; }

    public static readonly IReadOnlyList<string> Shapes = new[] { "circle", "round", "rect", "star", "triangle", "hexagon", "left", "right", "top", "bottom" };
}

/// <summary>How a clip plays inside an image element.</summary>
public sealed class ClipPlay
{
    /// <summary>Where in the clip it starts, in seconds.</summary>
    public double From { get; set; }
    /// <summary>Where it stops (its end without one).</summary>
    public double? To { get; set; }
    /// <summary>1 as filmed; 0.25 is slow motion.</summary>
    public double Speed { get; set; } = 1;
    /// <summary>"once" (then its last picture stays), "loop", "reverse", "back-and-forth", "stutter" (short runs said again) or "hold" (one picture).</summary>
    public string Play { get; set; } = "once";
    /// <summary>Slow motion: pictures made in between by mixing the two either side (smooth), or each held.</summary>
    public bool Between { get; set; } = true;
    /// <summary>A stop-motion look: each picture held for this many frames (2 or 3).</summary>
    public int? Hold { get; set; }
    /// <summary>The clip's own sound, 0 (silent, the usual) to 1.</summary>
    public double Volume { get; set; }

    public static readonly IReadOnlyList<string> Plays = new[] { "once", "loop", "reverse", "back-and-forth", "stutter", "hold" };

    /// <summary>
    /// The clip's sound as it plays for <paramref name="seconds"/>: from its start, at its speed (slow motion sounds lower, as
    /// film does), again and again when it loops. Null for a clip whose sound would make no sense (backward or stuttering).
    /// </summary>
    internal float[]? Sound(float[] own, int rate, double seconds)
    {
        string how = Play.ToLowerInvariant();
        if (how is not ("once" or "loop") || Speed <= 0 || own.Length == 0 || seconds <= 0) return null;
        int from = (int)Math.Clamp(From * rate, 0, own.Length), to = To is { } end ? (int)Math.Clamp(end * rate, from, own.Length) : own.Length, run = to - from;
        if (run < rate / 50) return null;
        int n = (int)Math.Min(seconds * rate, how == "loop" ? double.MaxValue : run / Speed), edge = rate / 100;
        var made = new float[n];
        for (int k = 0; k < n; k++)
        {
            double p = k * Speed % run;
            int i = from + (int)p;
            float v = own[i] + (own[Math.Min(to - 1, i + 1)] - own[i]) * (float)(p - (int)p);
            made[k] = v * Math.Min(1, Math.Min(k, n - 1 - k) / (float)edge);   // no click at its start and end
        }
        return made;
    }

    /// <summary>The run a stutter says again, and how often each run is shown.</summary>
    private const double Run = 0.24;
    private const int Again = 3;

    /// <summary>
    /// Which moment of the clip shows <paramref name="age"/> seconds after it came in: the number of a picture, and how
    /// far on the way to the next one it is (0 unless pictures in between are made).
    /// </summary>
    /// <param name="seconds">The clip's length.</param>
    /// <param name="rate">Its pictures a second.</param>
    public (int Picture, double Between) At(double age, double seconds, double rate)
    {
        age = Math.Max(0, age);
        if (Hold is > 1 and var held) age = Math.Floor(age * 24 / held + 1e-6) * held / 24;   // on twos or threes, as drawn films are
        double end = Math.Min(To ?? double.PositiveInfinity, seconds > 0 ? seconds : double.PositiveInfinity), one = 1 / Math.Max(1, rate);
        double long_ = double.IsInfinity(end) ? double.PositiveInfinity : Math.Max(one, end - From), last = long_ - one, p = age * Speed;
        double at = Play.ToLowerInvariant() switch
        {
            "hold" => 0,
            // A round that is over to the last digit but one is over: its last picture must not stay one longer.
            "loop" when !double.IsInfinity(long_) => p % long_ is var round && long_ - round < 1e-6 ? 0 : round,
            "reverse" when !double.IsInfinity(long_) => last - p,
            "back-and-forth" when !double.IsInfinity(long_) && last > 0 => p % (2 * last) is var q && q > last ? 2 * last - q : q,
            "stutter" => Math.Floor(p / (Run * Again)) * Run + p % Run,
            _ => p,
        };
        double place = (From + Math.Clamp(at, 0, Math.Max(0, last))) * rate;
        int picture = (int)Math.Floor(place + 1e-4);
        double between = Between && Speed < 1 && Hold is null or 1 ? Math.Round(Math.Clamp(place - picture, 0, 1) * 32) / 32 : 0;
        return between >= 1 ? (picture + 1, 0) : (picture, between);
    }

    /// <summary>The end of what it shows, seen from when it came in; infinity when it goes on.</summary>
    public double Lasts(double seconds) => Play.ToLowerInvariant() is "loop" or "back-and-forth" or "hold" || seconds <= 0 && To is null ? double.PositiveInfinity
        : (Math.Min(To ?? double.PositiveInfinity, seconds > 0 ? seconds : double.PositiveInfinity) - From) / Speed * (Play.Equals("stutter", StringComparison.OrdinalIgnoreCase) ? Again : 1);
}

/// <summary>
/// One thing drawn on a scene, on top of (or behind) what the scene shows: placed by its middle in shares of the frame
/// (0.5, 0.5 is the centre), coming in when its words are said, moving, and leaving. Works on every kind of scene.
/// </summary>
public sealed class Element
{
    /// <summary>A name others can use ("with", masks, formulas).</summary>
    public string? Id { get; set; }
    public ElementType Type { get; set; }

    /// <summary>Its words (*accent* and ==highlight== marks work); a badge's number; an emoji for a sticker.</summary>
    public string? Text { get; set; }
    /// <summary>Chips: the labels. Lower third: the role, then the link.</summary>
    public List<string>? Items { get; set; }
    /// <summary>An icon's name (see <see cref="Icons.Names"/>), alone or in front of a badge's, bubble's or panel's words.</summary>
    public string? Icon { get; set; }
    /// <summary>A picture (PNG, JPEG, SVG).</summary>
    public string? Image { get; set; }
    /// <summary>Compare: the picture after the change.</summary>
    public string? Image2 { get; set; }
    /// <summary>Another step's screenshot as the picture.</summary>
    public int? Step { get; set; }
    public int? Step2 { get; set; }
    /// <summary>Fixes for the picture: light, colour, sharpness, a tilt straightened, corners pulled square.</summary>
    public PictureFix? Fix { get; set; }
    /// <summary>A video file (MP4) as the picture.</summary>
    public string? Clip { get; set; }
    /// <summary>How the clip plays (or a drawing): from where, how fast, once or again and again.</summary>
    public ClipPlay? Play { get; set; }
    /// <summary>Drawing: the name of its file (".drawing.json", drawn in the video editor), or its "frames", each with its "strokes".</summary>
    public DrawnFilm? Drawing { get; set; }
    /// <summary>What is put right in the clip: "steady", "clean", "even" (or several: "steady clean"), or in full: { "steady": 0.8, "lens": 0.2, "remove": [{ "box": [0.4, 0.3, 0.1, 0.2] }], "sky": "sunset.jpg" }.</summary>
    public ClipRepair? Repair { get; set; }
    /// <summary>Shape: rect, round, circle, line, arrow, triangle, star, hexagon, cross, tick, underline, strike, circled, bracket or path. Badge: circle (the usual), square or hexagon.</summary>
    public string? Shape { get; set; }
    /// <summary>A path's points, in shares of the frame.</summary>
    public List<double[]>? Points { get; set; }
    /// <summary>A path's points are joined by a smooth curve.</summary>
    public bool Smooth { get; set; }
    /// <summary>A path is closed and can be filled.</summary>
    public bool Closed { get; set; }

    /// <summary>Its middle, in shares of the frame. With "with": from the other element's middle.</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    /// <summary>1 is the usual size of its kind; 2 twice as large.</summary>
    public double? Size { get; set; }
    /// <summary>
    /// A line's or bubble's far end, in shares of the frame. With "with" or "track": from that one's middle (a bubble that
    /// tracks something points at it without them).
    /// </summary>
    public double? ToX { get; set; }
    public double? ToY { get; set; }
    public double? Rotation { get; set; }
    public double? Opacity { get; set; }
    /// <summary>Turned in depth about its upright middle, in degrees.</summary>
    public double? Tilt { get; set; }
    /// <summary>Leaned back in depth, in degrees.</summary>
    public double? Lean { get; set; }
    public double? Blur { get; set; }
    /// <summary>Its line's or text's colour (the accent, or the text colour, without one).</summary>
    public string? Color { get; set; }
    /// <summary>What it is filled with ("none" for only a line).</summary>
    public string? Fill { get; set; }
    /// <summary>A second colour: text and shapes then blend from "color" (or "fill") to it.</summary>
    public string? Color2 { get; set; }
    /// <summary>A line's width in pixels at full HD.</summary>
    public double? Thickness { get; set; }
    /// <summary>A line of dashes.</summary>
    public bool Dashed { get; set; }
    /// <summary>Corners, in pixels at full HD.</summary>
    public double? Radius { get; set; }
    /// <summary>"regular", "semibold", "bold", "code" or "hand"; or a name from the canvas's "fonts".</summary>
    public string? Font { get; set; }
    /// <summary>Text: "left", "center" (the usual) or "right".</summary>
    public string? Align { get; set; }
    /// <summary>
    /// Text: "plain", "panel" (on a dark pill), "outline", "shadow" or "big" (a key sentence, large). Lower third: "bar",
    /// "box" or "line". Meter: "bar", "ring" or "gauge". Chips: "row" or "column". Counter, timer: "plain" or "tile".
    /// Picture: "full" (over the whole frame, a cut-away). Flag: "curtain".
    /// </summary>
    public string? Style { get; set; }
    /// <summary>A frame round a picture: browser, window, laptop, monitor, phone or tablet.</summary>
    public string? Frame { get; set; }
    /// <summary>The address in a browser frame, or a window frame's title.</summary>
    public string? Title { get; set; }
    /// <summary>Compare: the words on either side ("Before", "After").</summary>
    public List<string>? Labels { get; set; }

    /// <summary>When it comes in: seconds or a word (the scene's start without one).</summary>
    public Moment? At { get; set; }
    /// <summary>When it has left (the scene's end without one).</summary>
    public Moment? Until { get; set; }
    public Entrance? Enter { get; set; }
    public Entrance? Exit { get; set; }
    public List<ElementMove>? Moves { get; set; }
    /// <summary>
    /// The point it turns and grows from: center, left, right, top, bottom, top-left, top-right, bottom-left,
    /// bottom-right, or [x, y] in shares of its own box.
    /// </summary>
    public ElementOrigin? Origin { get; set; }
    public MotionDrift? Drift { get; set; }
    public List<MotionFollow>? Follow { get; set; }
    /// <summary>Values worked out from others: { "rotation": "wheel.rotation * 2" }.</summary>
    public Dictionary<string, string>? Formulas { get; set; }
    /// <summary>
    /// It goes where the element with this id goes; its x and y are then from that one's middle. "pointer" is the scene's own
    /// pointer: a lens, a ring or a label that goes with it, and is gone when the pointer is.
    /// </summary>
    public string? With { get; set; }
    /// <summary>It goes with something that moves in a clip; its x and y are then from that thing (0, 0: on it).</summary>
    public ElementTrack? Track { get; set; }
    /// <summary>With "with": it follows this many seconds behind, and swings a little when the other stops.</summary>
    public double Lag { get; set; }
    /// <summary>It stretches along the way it goes and squashes when it lands (0 to 1).</summary>
    public double Squash { get; set; }
    public ElementRepeat? Repeat { get; set; }
    public ElementTrail? Trail { get; set; }
    public ElementMask? Mask { get; set; }
    public ElementBlend Blend { get; set; }
    /// <summary>What it stands behind: true for all that the scene shows, "subject" for what stands in front in the scene's picture, or the id of a picture element that has a "subject".</summary>
    public ElementBehind Behind { get; set; }
    /// <summary>Text: its letters filled with a picture or a clip, seen through them: "sea.jpg", "sea.mp4", or { "clip": "sea.mp4", "zoom": 1.4 }.</summary>
    public TextFill? TextFill { get; set; }
    /// <summary>What stands in front in its picture, so that text can stand behind it: a box round it as [x, y, width, height] in shares of the picture, or a mask picture.</summary>
    public PictureSubject? Subject { get; set; }
    /// <summary>How near it is: with a scene camera, what is nearer (above 0, up to 1) moves more and what is further (below 0) less.</summary>
    public double Depth { get; set; }
    /// <summary>It keeps its place on the screen while the scene's camera moves (a lower third and a reminder do unless told not to).</summary>
    public bool? Fixed { get; set; }
    public bool Shadow { get; set; }
    /// <summary>A soft light round it (0 to 1).</summary>
    public double Glow { get; set; }

    /// <summary>
    /// Counter and meter: the number it goes to (a meter from 0 to 1, or to "max"); compare: where the line rests (0 to 1);
    /// particles and effects: how much of it there is (0 to 1; 1 is usual).
    /// </summary>
    public double? Value { get; set; }
    /// <summary>Counter and meter: the number it starts from (0).</summary>
    public double? Start { get; set; }
    public double? Max { get; set; }
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    public int? Decimals { get; set; }
    /// <summary>Counter: how long it counts; timer: how many seconds are on the clock (counting down), or up to which it counts with "up".</summary>
    public double? Seconds { get; set; }
    /// <summary>Timer: it counts up.</summary>
    public bool Up { get; set; }

    /// <summary>Text: phrases drawn out while they are talked about.</summary>
    public List<TextPhrase>? Phrases { get; set; }
    /// <summary>Text: each word comes in as the voice says it.</summary>
    public bool Spoken { get; set; }
    /// <summary>Text: a band of light passes over it as it lands.</summary>
    public bool Sweep { get; set; }

    /// <summary>
    /// Adjust: what is done to everything beneath, by how much ("value", 0 to 1): blur, zoom, dim, look, grey, warm, cool,
    /// or another effect of <see cref="PixelEffects.Names"/>.
    /// </summary>
    public string? Effect { get; set; }
    /// <summary>Adjust with "look": the colour look.</summary>
    public LookLayer? Look { get; set; }
    /// <summary>An effect's own settings by name ({ "angle": 30 }). Without its "x" and "y", an effect with a point has it where the element is.</summary>
    public Dictionary<string, double>? Settings { get; set; }
    /// <summary>For an "adjust" with the effect "shader": a shader file of your own (HLSL). Its values go into "settings", so that "moves" can change them.</summary>
    public OwnShader? Shader { get; set; }

    public ParticleSettings? Particles { get; set; }
    public BodySettings? Bodies { get; set; }
    /// <summary>Rope, flag: how strong the wind is (0 to 3; 1 is a breeze).</summary>
    public double? Wind { get; set; }
    /// <summary>A note for whoever writes the video.</summary>
    public string? Note { get; set; }
}

/// <summary>A point of an element's own box: a name ("top-left") or shares ([0, 0]).</summary>
[JsonConverter(typeof(OriginConverter))]
public sealed record ElementOrigin(double X, double Y)
{
    public static readonly ElementOrigin Center = new(0.5, 0.5);
    internal static readonly Dictionary<string, ElementOrigin> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["center"] = Center, ["left"] = new(0, 0.5), ["right"] = new(1, 0.5), ["top"] = new(0.5, 0), ["bottom"] = new(0.5, 1),
        ["top-left"] = new(0, 0), ["top-right"] = new(1, 0), ["bottom-left"] = new(0, 1), ["bottom-right"] = new(1, 1),
    };
}

public sealed class OriginConverter : JsonConverter<ElementOrigin>
{
    public override ElementOrigin? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String)
            return ElementOrigin.Named.TryGetValue(reader.GetString() ?? "", out var named) ? named
                : throw new JsonException("An origin is " + string.Join(", ", ElementOrigin.Named.Keys) + ", or [x, y] in shares of the element's box.");
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("An origin is a name (\"top-left\") or [x, y].");
        var n = new List<double>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) n.Add(reader.GetDouble());
        return n.Count == 2 ? new ElementOrigin(n[0], n[1]) : throw new JsonException("An origin has two numbers, [x, y].");
    }

    public override void Write(Utf8JsonWriter writer, ElementOrigin value, JsonSerializerOptions options)
    {
        if (ElementOrigin.Named.FirstOrDefault(n => n.Value == value).Key is { } name) { writer.WriteStringValue(name); return; }
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteEndArray();
    }
}

/// <summary>A move of a scene's own camera: closer to a point, along a way, or turned.</summary>
public sealed class SceneCamera
{
    /// <summary>Its moves: x and y are the point it looks at (0.5, 0.5 is the middle), scale how close it is.</summary>
    public List<ElementMove>? Moves { get; set; }
    /// <summary>A slow push in through the whole scene: 0.06 ends 6 % closer.</summary>
    public double Push { get; set; }
    /// <summary>How much depth the camera shows (0 to 1): the backdrop moves less than the content, near elements more.</summary>
    public double Depth { get; set; }
    /// <summary>Held by hand: a slow drift (0 to 1; 0.3 is subtle).</summary>
    public double Handheld { get; set; }
    /// <summary>Jolts, as when something heavy lands.</summary>
    public List<CameraJolt>? Jolts { get; set; }
}

public sealed class CameraJolt
{
    public Moment? At { get; set; }
    /// <summary>0 to 1 (0.4 is felt but calm).</summary>
    public double Strength { get; set; } = 0.4;
    public double Seconds { get; set; } = 0.45;
}

/// <summary>A named moment of a scene with a note: other moments can be set from it ({ "marker": "drop", "after": 0.5 }).</summary>
public sealed class SceneMarker
{
    public string Name { get; set; } = "";
    public Moment? At { get; set; }
    public string? Note { get; set; }
}

/// <summary>A short hold of the picture on a strong moment, while the voice goes on.</summary>
public sealed class HitStop
{
    public Moment? At { get; set; }
    /// <summary>0.05 to 0.4 seconds (0.12 without one).</summary>
    public double Seconds { get; set; } = 0.12;
}

public sealed partial class Scene
{
    /// <summary>Things drawn on the scene, in order (the last on top): text, icons, shapes, pictures, clips, effects (see <see cref="Element"/>).</summary>
    public List<Element>? Elements { get; set; }
    /// <summary>The scene's camera: moves, a slow push in, depth, a handheld drift and jolts.</summary>
    public SceneCamera? Camera { get; set; }
    /// <summary>Named moments with notes.</summary>
    public List<SceneMarker>? Markers { get; set; }
    /// <summary>Short holds on strong moments: at most a few in a video.</summary>
    public List<HitStop>? HitStops { get; set; }
    /// <summary>A ready-made shot made into elements for you (see <see cref="Shots"/>).</summary>
    public Shot? Shot { get; set; }
}

/// <summary>When an element comes, moves and goes, worked out from the narration.</summary>
public sealed class PlannedElement
{
    public required Element Element { get; init; }
    public double Start { get; init; }
    /// <summary>When it has left; infinity for the end of the scene.</summary>
    public double End { get; init; } = double.PositiveInfinity;
    public required Motion Motion { get; init; }
    public double EnterSeconds { get; init; }
    public double ExitSeconds { get; init; }
    public double Gap { get; init; }
    /// <summary>When each chip, or each spoken word, comes in.</summary>
    public IReadOnlyList<double> ItemTimes { get; init; } = Array.Empty<double>();
    public IReadOnlyList<(TextPhrase Phrase, double From, double To)> Phrases { get; init; } = Array.Empty<(TextPhrase, double, double)>();
    public IReadOnlyDictionary<MotionValue, ValueFormula>? Formulas { get; init; }
    public PlannedElement? Leader { get; internal set; }
    /// <summary>When its counter or slider has got where it goes.</summary>
    public double Busy { get; init; }
}

/// <summary>A scene's elements, camera and markers worked out.</summary>
public sealed class ElementPlan
{
    public IReadOnlyList<PlannedElement> Items { get; init; } = Array.Empty<PlannedElement>();
    public Motion? Camera { get; init; }
    public IReadOnlyList<(double At, double Strength, double Seconds)> Jolts { get; init; } = Array.Empty<(double, double, double)>();
    /// <summary>When the last of it has happened.</summary>
    public double End { get; init; }

    public PlannedElement? Find(string? id) => id is null ? null : Items.FirstOrDefault(p => string.Equals(p.Element.Id, id, StringComparison.Ordinal));
}

public static class Elements
{
    /// <summary>The most elements one scene may have.</summary>
    public const int Most = 60;

    private static readonly string[] Shapes = { "rect", "round", "circle", "line", "arrow", "triangle", "star", "hexagon", "cross", "tick", "underline", "strike", "circled", "bracket", "path" };
    private static readonly string[] Frames = { "browser", "window", "laptop", "monitor", "phone", "tablet" };
    private static readonly string[] Fonts = { "regular", "semibold", "bold", "code", "hand" };

    /// <summary>The scene's own elements and those its shot makes (none from a shot with something missing).</summary>
    public static IReadOnlyList<Element> Of(Scene s) =>
        s.Shot is null || Shots.Problems(s.Shot).Any() ? s.Elements ?? (IReadOnlyList<Element>)Array.Empty<Element>() : Shots.Make(s.Shot).Concat(s.Elements ?? new()).ToList();

    // ------------------------------------------------------------------ checks

    public static IEnumerable<string> Problems(VideoComposition c, Scene s, string at, Func<int, bool>? stepHasScreenshot)
    {
        if (s.Shot is { } shot) foreach (var p in Shots.Problems(shot)) yield return $"{at}: {p}";
        var all = s.Elements ?? new();
        if (all.Count > Most) yield return $"{at}: a scene can have up to {Most} elements; this one has {all.Count}.";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in all)
            if (e.Id is { } id && (id.Length == 0 || id.Contains(' ') || id.Contains('.') || !ids.Add(id))) yield return $"{at}: an element's \"id\" (\"{id}\") must be one word of its own.";
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i];
            string where = $"{at}: element {i + 1} ({JsonNamingPolicy.KebabCaseLower.ConvertName(e.Type.ToString())})";
            string? needs = e.Type switch
            {
                ElementType.Text or ElementType.Bubble or ElementType.LowerThird when string.IsNullOrWhiteSpace(e.Text) => "\"text\"",
                ElementType.Badge when string.IsNullOrWhiteSpace(e.Text) && e.Icon is null => "\"text\" (a number or a letter) or an \"icon\"",
                ElementType.Chips when e.Items is not { Count: > 0 and <= 12 } || e.Items.Any(string.IsNullOrWhiteSpace) => "\"items\": 1 to 12 short labels",
                ElementType.Icon when e.Icon is null => "\"icon\": its name",
                ElementType.Counter when e.Value is null => "\"value\": the number it counts to",
                ElementType.Timer when e.Seconds is not (> 0 and <= 36000) => "\"seconds\": the time on its clock",
                ElementType.Meter when e.Value is null => "\"value\": how full it is, 0 to 1 (or up to \"max\")",
                ElementType.Image when (e.Image is null ? 0 : 1) + (e.Step is null ? 0 : 1) + (e.Clip is null ? 0 : 1) != 1 => "one of \"image\" (a file), \"step\" (another step's screenshot) or \"clip\" (a video file)",
                ElementType.Compare when (e.Image is null) == (e.Step is null) || (e.Image2 is null) == (e.Step2 is null) => "two pictures: \"image\" or \"step\", and \"image2\" or \"step2\"",
                ElementType.Sticker when string.IsNullOrWhiteSpace(e.Text) && e.Image is null => "\"text\" (an emoji or a sticker's name) or an \"image\"",
                ElementType.Logo when e.Image is null && string.IsNullOrWhiteSpace(c.Brand.Logo) => "the brand's \"logo\", or an \"image\" of its own",
                ElementType.Shape when (e.Shape ?? "rect") == "path" && e.Points is not { Count: >= 2 and <= 2000 } => "\"points\": 2 to 2000 [x, y] shares of the frame",
                ElementType.Shape when (e.Shape ?? "rect") is "line" or "arrow" && (e.ToX is null || e.ToY is null) => "x, y (its start) and toX, toY (its end)",
                ElementType.Adjust when e.Effect is null => "\"effect\": blur, zoom, dim, look or another",
                ElementType.Bodies when e.Bodies is null => "\"bodies\": what falls",
                ElementType.Drawing when e.Drawing is null => "\"drawing\": the name of its file, or its \"frames\"",
                _ => null,
            };
            if (needs is not null) { yield return $"{where} needs {needs}."; continue; }
            if (e.Icon is { } icon && !Icons.Has(icon)) yield return $"{where}: there is no icon \"{icon}\"{(Icons.Near(icon) is { } near ? $"; did you mean \"{near}\"?" : "")}. Icons: {string.Join(", ", Icons.Names)}.";
            if (e.Type == ElementType.Shape && e.Shape is { } shape && !Shapes.Contains(shape)) yield return $"{where}: \"{shape}\" is not a shape; use {string.Join(", ", Shapes)}.";
            if (e.Type == ElementType.Shape && e.Shape is "path" && e.Points!.Any(p => p is not { Length: 2 })) yield return $"{where}: each of a path's \"points\" is [x, y].";
            if (e.Type == ElementType.Badge && e.Shape is { } tile && tile is not ("circle" or "square" or "hexagon")) yield return $"{where}: a badge's \"shape\" is circle, square or hexagon.";
            if (e.Frame is { } frame && !Frames.Contains(frame)) yield return $"{where}: \"{frame}\" is not a frame; use {string.Join(", ", Frames)}.";
            if (e.Font is { } font && !Fonts.Contains(font) && c.Canvas.Fonts?.ContainsKey(font) != true) yield return $"{where}: \"{font}\" is not a font; use {string.Join(", ", Fonts)}, or name one in \"canvas.fonts\".";
            if (e.Align is { } align && align is not ("left" or "center" or "right")) yield return $"{where}: \"align\" is left, center or right.";
            foreach (var (colour, name) in new[] { (e.Color, "color"), (e.Fill, "fill"), (e.Color2, "color2") })
                if (colour is not null && !(name == "fill" && colour == "none") && Colour.Parse(colour) is null) yield return $"{where}: \"{name}\": \"{colour}\" is not a colour like \"#F5C23D\".";
            if (e.Opacity is < 0 or > 1) yield return $"{where}: \"opacity\" must be 0 to 1.";
            if (e.Size is <= 0 or > 20) yield return $"{where}: \"size\" must be above 0 and up to 20 (1 is the usual size).";
            if (e.Width is <= 0 or > 3 || e.Height is <= 0 or > 3) yield return $"{where}: \"width\" and \"height\" are shares of the frame: above 0, up to 3.";
            if (e.X is < -3 or > 4 || e.Y is < -3 or > 4) yield return $"{where}: \"x\" and \"y\" are shares of the frame (0.5, 0.5 is the middle).";
            if (e.Blur is < 0 or > 200) yield return $"{where}: \"blur\" must be 0 to 200.";
            if (e.Tilt is < -80 or > 80 || e.Lean is < -80 or > 80) yield return $"{where}: \"tilt\" and \"lean\" must be -80 to 80 degrees.";
            if (e.Thickness is <= 0 or > 200) yield return $"{where}: \"thickness\" must be above 0 and up to 200.";
            if (e.Squash is < 0 or > 1 || e.Glow is < 0 or > 1) yield return $"{where}: \"squash\" and \"glow\" must be 0 to 1.";
            if (e.Depth is < -1 or > 1) yield return $"{where}: \"depth\" must be -1 (far) to 1 (near).";
            if (e.Lag is < 0 or > 5) yield return $"{where}: \"lag\" must be 0 to 5 seconds.";
            if (e.Decimals is < 0 or > 6) yield return $"{where}: \"decimals\" must be 0 to 6.";
            if (e.Wind is < 0 or > 3) yield return $"{where}: \"wind\" must be 0 to 3.";
            if (e.Max is <= 0) yield return $"{where}: \"max\" must be above 0.";
            foreach (var (m, name) in new[] { (e.At, "at"), (e.Until, "until") })
                if (VideoComposition.MomentProblem(m, $"{where}: \"{name}\"") is { } moment) yield return moment;
            if (e.At?.Seconds is { } from && e.Until?.Seconds is { } to && to <= from) yield return $"{where}: it must leave after it comes in.";
            foreach (var entrance in new[] { e.Enter, e.Exit }) if (entrance?.Problem() is { } entry) yield return $"{where}: {entry}.";
            for (int k = 0; k < (e.Moves?.Count ?? 0); k++)
            {
                foreach (var p in e.Moves![k].Problems($"{where}, move {k + 1}")) yield return p;
                if (VideoComposition.MomentProblem(e.Moves[k].At, $"{where}, move {k + 1}: \"at\"") is { } moment) yield return moment;
            }
            if (e.With is { } with && !ids.Contains(with))
            {
                if (with != Pointer) yield return $"{where}: \"with\": there is no element \"{with}\" in this scene.";
                else if (!HasPointer(s)) yield return $"{where}: \"with\": \"pointer\" goes where the pointer goes, and this scene has none (an overlay of type \"pointer\").";
                else if (e.Behind) yield return $"{where}: what goes with the pointer cannot be \"behind\" the scene.";
            }
            if (e.With is not null && Circle(all, e)) yield return $"{where}: \"with\" goes round in a circle.";
            foreach (var p in e.Track?.Problems(all) ?? Array.Empty<string>()) yield return $"{where}: {p}";
            if (e.Track is not null && e.With is not null) yield return $"{where}: give \"track\" or \"with\", not both.";
            if (e.Mask is { } mask)
            {
                if (mask.With is null && mask.Shape is null) yield return $"{where}: a mask needs a \"shape\" or \"with\" (another element's id).";
                if (mask.Shape is { } cut && !ElementMask.Shapes.Contains(cut)) yield return $"{where}: \"{cut}\" is not a mask's shape; use {string.Join(", ", ElementMask.Shapes)}.";
                if (mask.With is { } by && (!ids.Contains(by) || by == e.Id)) yield return $"{where}: its mask's \"with\": there is no other element \"{by}\" in this scene.";
                if (mask.Soft is < 0 or > 1 || mask.Width is <= 0 or > 4 || mask.Height is <= 0 or > 4) yield return $"{where}: a mask's \"soft\" is 0 to 1, and its sizes are above 0.";
            }
            if (e.Repeat is { } r)
            {
                if (r.Count is < 1 or > 400) yield return $"{where}: a repeat's \"count\" must be 1 to 400.";
                if (r.In is not ("line" or "ring" or "grid")) yield return $"{where}: a repeat is \"in\" a line, ring or grid.";
                if (r.Columns is < 1) yield return $"{where}: a grid needs at least one column.";
                if (r.Delay is < 0 or > 10) yield return $"{where}: a repeat's \"delay\" must be 0 to 10 seconds.";
            }
            if (e.Trail is { } trail && (trail.Copies is < 1 or > 30 || trail.Gap is <= 0 or > 1 || trail.Strength is <= 0 or > 1)) yield return $"{where}: a trail has 1 to 30 copies, a \"gap\" up to 1 second and a \"strength\" up to 1.";
            foreach (var f in e.Follow ?? new())
                if (f.Sound is not ("voice" or "music" or "beat")) yield return $"{where}: \"follow\" follows \"voice\", \"music\" or \"beat\", not \"{f.Sound}\".";
                else if (f.Sound != "voice" && c.Music is null && c.Scenes.All(x => string.IsNullOrWhiteSpace(x.Music))) yield return $"{where}: it follows the music, and the video has none.";
            foreach (var (name, text) in e.Formulas ?? new())
            {
                if (!Enum.TryParse<MotionValue>(name, ignoreCase: true, out _)) yield return $"{where}: \"{name}\" is not a value a formula can set.";
                var formula = ValueFormula.Read(text ?? "", out var unread);
                if (unread is not null) { yield return $"{where}: {unread}."; continue; }
                foreach (var used in formula!.Names)
                {
                    int dot = used.LastIndexOf('.');
                    if (!ids.Contains(used[..dot])) yield return $"{where}: the formula for \"{name}\" uses \"{used}\", and there is no element \"{used[..dot]}\" in this scene.";
                    else if (!Enum.TryParse<MotionValue>(used[(dot + 1)..], ignoreCase: true, out _)) yield return $"{where}: the formula for \"{name}\" uses \"{used}\": \"{used[(dot + 1)..]}\" is not a value.";
                }
            }
            foreach (var p in e.Phrases ?? new())
            {
                if (string.IsNullOrWhiteSpace(p.Text) || TitleMarks.Plain(MathInText.Held(e.Text ?? "")).IndexOf(p.Text, StringComparison.OrdinalIgnoreCase) < 0) yield return $"{where}: the phrase \"{p.Text}\" is not in its text.";
                if (p.How is { } how && !TextPhrase.Hows.Contains(how)) yield return $"{where}: a phrase is drawn out by {string.Join(", ", TextPhrase.Hows)}, not \"{how}\".";
                foreach (var m in new[] { p.At, p.Until }) if (VideoComposition.MomentProblem(m, $"{where}: a phrase's moment") is { } moment) yield return moment;
            }
            if (e.Spoken && string.IsNullOrWhiteSpace(s.Narration)) yield return $"{where}: \"spoken\" brings each word in as the voice says it, and this scene has no narration.";
            if (e.Type == ElementType.Adjust && e.Effect is { } effect && !PixelEffects.Has(effect)) yield return $"{where}: there is no effect \"{effect}\". Effects: {string.Join(", ", PixelEffects.Names)}.";
            if (e.Type == ElementType.Adjust && e.Effect is "look" && e.Look is null) yield return $"{where}: the effect \"look\" needs \"look\": the colour look.";
            bool shaded = e.Type == ElementType.Adjust && e.Effect?.ToLowerInvariant() == "shader";
            if (shaded && e.Shader is null) yield return $"{where}: the effect \"shader\" needs \"shader\": a shader file of your own (.hlsl).";
            else if (!shaded && e.Shader is not null) yield return $"{where}: \"shader\" is for an \"adjust\" with \"effect\": \"shader\".";
            else if (shaded) foreach (var p in ShaderFile.Problems(ShaderUse.Effect, e.Shader!, ShaderFile.Given2(e.Settings).Concat((e.Moves ?? new()).SelectMany(m => ShaderFile.Given2(m.Settings))))) yield return $"{where}: {p}";
            if (e.Type == ElementType.Adjust && !shaded && PixelEffects.Problem(e.Effect, e.Settings) is { } setting) yield return $"{where}: {setting}.";
            for (int k = 0; k < (e.Moves?.Count ?? 0); k++)
                if (e.Moves![k].Settings is { Count: > 0 } turned)
                {
                    if (e.Type != ElementType.Adjust) yield return $"{where}, move {k + 1}: \"settings\" are those of an effect: they are for an \"adjust\".";
                    else if (!shaded && PixelEffects.Problem(e.Effect, turned) is { } wrong) yield return $"{where}, move {k + 1}: {wrong}.";
                }
            if (e.Play is { } play)
            {
                bool drawn = e.Type == ElementType.Drawing;
                if (e.Clip is null && !drawn) yield return $"{where}: \"play\" is for a \"clip\" or a \"drawing\".";
                if (!ClipPlay.Plays.Contains(play.Play)) yield return $"{where}: a clip plays {string.Join(", ", ClipPlay.Plays)}, not \"{play.Play}\".";
                if (drawn && play.Hold is not null) yield return $"{where}: how long each drawing stays is the \"hold\" of \"drawing\", not of \"play\".";
                if (drawn && play.Volume != 0) yield return $"{where}: a drawing has no sound: \"volume\" is for a clip.";
                if (play.Speed is <= 0 or > 16) yield return $"{where}: a clip's \"speed\" must be above 0 and up to 16.";
                if (play.From < 0 || play.To is { } stop && stop <= play.From) yield return $"{where}: a clip's \"from\" must come before its \"to\".";
                if (play.Hold is < 1 or > 12) yield return $"{where}: a clip's \"hold\" must be 1 to 12 frames.";
                if (play.Volume is < 0 or > 1) yield return $"{where}: a clip's \"volume\" must be 0 to 1.";
            }
            if (e.Drawing is { } film)
            {
                if (e.Type != ElementType.Drawing) yield return $"{where}: \"drawing\" is for an element of the type \"drawing\".";
                else foreach (var p in film.Problems()) yield return $"{where}: {p}.";
            }
            foreach (var step in new[] { e.Step, e.Step2 })
                if (step is { } n && stepHasScreenshot is not null && !stepHasScreenshot(n)) yield return $"{where}: step {n} has no screenshot.";
            foreach (var p in VideoComposition.FixProblems("fix", e.Fix)) yield return $"{where}: {p}";
            if (e.Particles is { } air) foreach (var p in air.Problems()) yield return $"{where}: {p}";
            if (e.Particles?.Of is { } whom)
            {
                var source = s.Elements?.FirstOrDefault(x => string.Equals(x.Id, whom, StringComparison.Ordinal));
                if (source is null && !(whom.Equals("title", StringComparison.OrdinalIgnoreCase) && s.Kind == SceneKind.Card && !string.IsNullOrWhiteSpace(s.Title)))
                    yield return $"{where}: particles start \"of\" the \"id\" of an element of this scene, or \"title\" for the title of a card; there is no \"{whom}\" here.";
                else if (source?.Type is ElementType.Particles or ElementType.Bodies or ElementType.Adjust)
                    yield return $"{where}: particles start \"of\" something with letters or an outline, not of {(source.Type == ElementType.Adjust ? "an effect" : "other things in the air")}.";
            }
            if (e.Bodies is { } fall) foreach (var p in fall.Problems()) yield return $"{where}: {p}";
        }
        if (s.Camera is { } camera)
        {
            for (int k = 0; k < (camera.Moves?.Count ?? 0); k++)
            {
                foreach (var p in camera.Moves![k].Problems($"{at}: the camera's move {k + 1}")) yield return p;
                if (VideoComposition.MomentProblem(camera.Moves[k].At, $"{at}: the camera's move {k + 1}: \"at\"") is { } moment) yield return moment;
                if (camera.Moves[k].Scale is < 1 or > 8) yield return $"{at}: the camera's \"scale\" must be 1 (the whole scene) to 8.";
            }
            if (camera.Push is < -0.3 or > 0.5) yield return $"{at}: the camera's \"push\" must be -0.3 to 0.5 (0.06 is a gentle push in).";
            if (camera.Depth is < 0 or > 1 || camera.Handheld is < 0 or > 1) yield return $"{at}: the camera's \"depth\" and \"handheld\" must be 0 to 1.";
            foreach (var j in camera.Jolts ?? new())
            {
                if (j.Strength is <= 0 or > 1 || j.Seconds is < 0.1 or > 3) yield return $"{at}: a jolt's \"strength\" must be above 0 and up to 1, its \"seconds\" 0.1 to 3.";
                if (VideoComposition.MomentProblem(j.At, $"{at}: a jolt's \"at\"") is { } moment) yield return moment;
            }
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in s.Markers ?? new())
        {
            if (string.IsNullOrWhiteSpace(m.Name) || !names.Add(m.Name.Trim())) yield return $"{at}: every marker needs a \"name\" of its own.";
            if (m.At is null) yield return $"{at}: the marker \"{m.Name}\" needs \"at\": when it is.";
            else if (VideoComposition.MomentProblem(m.At, $"{at}: the marker \"{m.Name}\"") is { } moment) yield return moment;
        }
        foreach (var h in s.HitStops ?? new())
        {
            if (h.Seconds is < 0.05 or > 0.4) yield return $"{at}: a hit-stop's \"seconds\" must be 0.05 to 0.4.";
            if (VideoComposition.MomentProblem(h.At, $"{at}: a hit-stop's \"at\"") is { } moment) yield return moment;
        }
    }

    /// <summary>What "with" calls the scene's own pointer.</summary>
    public const string Pointer = "pointer";

    /// <summary>True for a scene with a pointer: a screenshot or picture with a pointer overlay.</summary>
    public static bool HasPointer(Scene s) => s.Kind is SceneKind.Step or SceneKind.Image or SceneKind.Footage && s.Overlays.Any(o => o.Type == OverlayType.Pointer);

    private static bool Circle(List<Element> all, Element e)
    {
        var seen = new HashSet<Element>();
        for (Element? at = e; at?.With is { } with; at = all.FirstOrDefault(x => x.Id == with)) if (!seen.Add(at)) return true;
        return false;
    }

    // ------------------------------------------------------------------ timing

    /// <summary>The first values of an element: where it is before it moves.</summary>
    private static MotionState First(Element e) => new()
    {
        X = e.X ?? (e.With is null && e.Track is null or { OnSurface: true } ? e.Type switch { ElementType.LowerThird => 0.06, ElementType.Reminder => 0.84, _ => 0.5 } : 0),
        Y = e.Y ?? (e.With is null && e.Track is null or { OnSurface: true } ? e.Type switch { ElementType.LowerThird => 0.8, ElementType.Reminder => 0.84, _ => 0.5 } : 0),
        Width = e.Width ?? double.NaN, Height = e.Height ?? double.NaN, Size = e.Size ?? 1,
        Scale = 1, ScaleX = 1, ScaleY = 1, Rotation = e.Rotation ?? 0, Opacity = e.Opacity ?? 1, Blur = e.Blur ?? 0, Tilt = e.Tilt ?? 0, Lean = e.Lean ?? 0,
        Value = e.Type is ElementType.Counter or ElementType.Meter ? e.Start ?? 0 : e.Value ?? (e.Type == ElementType.Compare ? 0.5 : 1),
    };

    /// <summary>Everything about a scene's elements and camera in seconds.</summary>
    /// <param name="aspect">The frame's width over its height.</param>
    /// <param name="usual">How things move that do not say it themselves; null: smooth.</param>
    /// <param name="right">When the program runs right, for a scene that celebrates it.</param>
    /// <param name="fps">The video's pictures a second, which the holds of a drawing count.</param>
    public static ElementPlan? Plan(Scene s, IReadOnlyList<TimedWord> words, double aspect, Ease? usual = null, double? right = null, double fps = 30)
    {
        var all = Of(s);
        if (right is { } done) all = all.Concat(SceneExtras.Celebrate(s, done)).ToList();
        if (all.Count == 0 && s.Camera is null) return null;
        double? Time(Moment m) => LessonSchedule.Time(m, words);
        var items = new List<PlannedElement>();
        double end = 0;
        foreach (var e in all)
        {
            double start = Math.Max(0, e.At is { } at ? Time(at) ?? 0 : 0);
            double leave = e.Until is { } until ? Time(until) ?? double.PositiveInfinity : double.PositiveInfinity;
            var enter = e.Enter ?? Usual(e.Type);
            var exit = e.Exit;
            double enterSeconds = enter.Kind == "none" ? 0 : enter.Ease?.Lasts(enter.Seconds ?? Seconds(enter.Kind)) ?? enter.Seconds ?? Seconds(enter.Kind);
            double exitSeconds = exit is null ? double.IsInfinity(leave) ? 0 : 0.25 : exit.Kind == "none" ? 0 : exit.Seconds ?? Seconds(exit.Kind) * 0.7;
            double gap = enter.Gap ?? enter.By switch { PieceBy.Letter => 0.03, PieceBy.Word => 0.08, PieceBy.Line => 0.16, _ => 0 };
            int pieces = enter.By switch
            {
                PieceBy.Letter => TitleMarks.Plain(MathInText.Held(e.Text ?? "")).Count(ch => !char.IsWhiteSpace(ch)), PieceBy.Word => TitleMarks.Plain(MathInText.Held(e.Text ?? "")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length, _ => 1,
            };
            if (enter.Kind == "type") enterSeconds = enter.Seconds ?? Math.Clamp(0.045 * TitleMarks.Plain(MathInText.Held(e.Text ?? "")).Length, 0.3, 6);
            var reel = e.Type == ElementType.Drawing ? e.Drawing?.Open(out _) : null;
            if (reel is not null && enter is { Kind: "draw", Seconds: null }) enterSeconds = reel.DrawSeconds;
            double arrived = start + enterSeconds + gap * Math.Max(0, pieces - 1);

            var times = new List<double>();
            if (e.Type == ElementType.Chips)
            {
                // Each when its first words are said; one that is not said follows the one before.
                double last = start;
                for (int k = 0; k < e.Items!.Count; k++)
                {
                    double? said = Said(words, e.Items[k], times.Count > 0 ? last + 0.05 : start - 0.01);
                    last = said ?? (k == 0 ? start : last + 0.35);
                    times.Add(last);
                }
                arrived = last + enterSeconds;
            }
            else if (e.Spoken && e.Text is { } spoken)
            {
                double last = start;
                foreach (var w in TitleMarks.Plain(MathInText.Held(spoken)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    double? said = Said(words, w, times.Count > 0 ? last + 0.01 : start - 0.01, near: 4);
                    last = said ?? (times.Count == 0 ? start : last + 0.22);
                    times.Add(last);
                }
                arrived = last + enterSeconds;
            }

            // A counter and a meter go to their value once they are in; a compare's line comes in from the left.
            var moves = e.Moves?.ToList() ?? new();
            double busy = arrived;
            if (e.Type is ElementType.Counter or ElementType.Meter && e.Value is { } goal && !moves.Any(m => m.Value is not null))
            {
                double takes = e.Seconds ?? 1.2;
                moves.Insert(0, new ElementMove { At = new Moment { Seconds = start + Math.Min(0.15, enterSeconds) }, Seconds = takes, Value = goal, Ease = new Ease { Name = "out" } });
                busy = Math.Max(busy, start + takes);
            }
            var motion = new Motion(First(e), moves, arrived, Time, aspect, Colour.Parse(e.Color) is { } rgb ? (rgb.A, rgb.R, rgb.G, rgb.B) : null, usual,
                e.Effect is { } worked ? name => e.Shader is { } own ? ShaderFile.Usual(own, e.Settings, name) : PixelEffects.Setting(worked, e.Settings, name) : null);
            var phrases = new List<(TextPhrase, double, double)>();
            for (int k = 0; k < (e.Phrases?.Count ?? 0); k++)
            {
                var p = e.Phrases![k];
                double from = p.At is { } on ? Time(on) ?? arrived : Said(words, p.Text, start) ?? arrived + k * 1.2;
                double to = p.Until is { } off ? Time(off) ?? double.PositiveInfinity : double.PositiveInfinity;
                phrases.Add((p, from, to));
                busy = Math.Max(busy, from + 0.3);
            }
            // A drawing is seen to its end; one that goes round and round is not waited for.
            if (reel is not null && (e.Play ?? new()).Lasts(reel.Seconds(fps)) is var run && !double.IsInfinity(run)) busy = Math.Max(busy, start + (enter.Kind == "draw" ? enterSeconds : 0) + run);
            // A countdown is waited for; a clock that counts up runs beside what is said.
            if (e.Type == ElementType.Timer && !e.Up) busy = Math.Max(busy, start + (e.Seconds ?? 0));
            if (e.Repeat is { Delay: > 0 } r) busy += r.Delay * (r.Count - 1);
            if (e.Type == ElementType.Bodies) busy = Math.Max(busy, start + Math.Min(6, e.Bodies!.Seconds ?? 3));
            Dictionary<MotionValue, ValueFormula>? formulas = null;
            foreach (var (name, text) in e.Formulas ?? new())
                if (Enum.TryParse<MotionValue>(name, ignoreCase: true, out var v) && ValueFormula.Read(text, out _) is { } f) (formulas ??= new())[v] = f;
            items.Add(new PlannedElement
            {
                Element = e, Start = start, End = leave, Motion = motion, EnterSeconds = enterSeconds, ExitSeconds = Math.Min(exitSeconds, double.IsInfinity(leave) ? 0 : Math.Max(0, leave - start)),
                Gap = gap, ItemTimes = times, Phrases = phrases, Formulas = formulas, Busy = busy,
            });
            end = Math.Max(end, Math.Max(busy, motion.End) + (double.IsInfinity(leave) ? 0.4 : 0));
            if (!double.IsInfinity(leave)) end = Math.Max(end, leave);
        }
        foreach (var p in items) p.Leader = p.Element.With is { } with ? items.FirstOrDefault(x => x.Element.Id == with && !ReferenceEquals(x, p)) : null;
        Motion? camera = null;
        if (s.Camera is { Moves.Count: > 0 } cam)
        {
            camera = new Motion(new MotionState { X = 0.5, Y = 0.5 }, cam.Moves, 0, Time, aspect, usual: usual);
            end = Math.Max(end, camera.End);
        }
        var jolts = (s.Camera?.Jolts ?? new()).Select(j => (At: j.At is { } at ? Time(at) ?? 0 : 0, j.Strength, j.Seconds)).ToList();
        if (jolts.Count > 0) end = Math.Max(end, jolts.Max(j => j.At + j.Seconds));
        return new ElementPlan { Items = items, Camera = camera, Jolts = jolts, End = end };
    }

    /// <summary>The movements of an overlay, in its own units.</summary>
    internal static Motion OverlayMotion(Overlay o, IReadOnlyList<TimedWord> words)
    {
        var first = new MotionState { X = o.X ?? 0, Y = o.Y ?? 0, Width = o.Width ?? 0, Height = o.Height ?? 0, Scale = 1, ScaleX = 1, ScaleY = 1, Opacity = 1, Size = 1 };
        return new Motion(first, o.Moves, o.Start, m => LessonSchedule.Time(m, words), 1, Colour.Parse(o.Color) is { } c ? (c.A, c.R, c.G, c.B) : null);
    }

    /// <summary>When the first words of a label are said, at or after a time; for single words, only among the next few.</summary>
    private static double? Said(IReadOnlyList<TimedWord> words, string label, double after, int near = int.MaxValue)
    {
        var wanted = label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(LessonSchedule.Plain).Where(w => w.Length > 0).Take(3).ToArray();
        if (wanted.Length == 0) return null;
        int looked = 0;
        for (int i = 0; i < words.Count && looked < near; i++)
        {
            if (words[i].Start < after || words[i].Text.Length > 0 && words[i].Text[0] < ' ') continue;
            looked++;
            bool match = true;
            for (int k = 0; k < wanted.Length && match; k++) match = i + k < words.Count && LessonSchedule.Plain(words[i + k].Text) == wanted[k];
            if (match) return words[i].Start;
        }
        // A label of several words may be said in another form: its first word is enough.
        return wanted.Length > 1 && wanted[0].Length > 3 ? Said(words, wanted[0], after) : null;
    }

    private static readonly Entrance Fade = new() { Kind = "fade" }, Pop = new() { Kind = "pop" }, None = new() { Kind = "none" }, Draw = new() { Kind = "draw" }, Left = new() { Kind = "left" };

    /// <summary>How a kind of element comes in when it is not said.</summary>
    public static Entrance Usual(ElementType type) => type switch
    {
        ElementType.Bubble or ElementType.Badge or ElementType.Chips or ElementType.Icon or ElementType.Sticker => Pop,
        ElementType.Shape => Draw,
        ElementType.LowerThird or ElementType.Reminder => Left,
        ElementType.Particles or ElementType.Bodies or ElementType.Adjust or ElementType.Drawing => None,
        _ => Fade,
    };

    private static double Seconds(string kind) => kind switch { "pop" => 0.45, "bounce" => 0.9, "spin" or "swing" or "draw" or "wipe" => 0.7, "fade" => 0.3, _ => 0.5 };

    /// <summary>What viewers read in a scene's elements.</summary>
    public static IEnumerable<string> Words(Scene s)
    {
        foreach (var e in Of(s))
        {
            if (e.Type != ElementType.Sticker && e.Text is { Length: > 0 } text) yield return TitleMarks.Plain(text);
            foreach (var item in e.Items ?? new()) if (item is { Length: > 0 }) yield return item;
            foreach (var label in e.Labels ?? new()) if (label is { Length: > 0 }) yield return label;
            if (e.Bodies?.Text is { Length: > 0 } fall) yield return fall;
        }
    }

    /// <summary>A number as it is shown: with its decimals and its thousands apart.</summary>
    public static string Number(double value, int decimals, string? prefix, string? suffix, NumberStyle? style = null) =>
        (value < 0 && prefix is { Length: > 0 } ? "−" + prefix + (style ?? NumberStyle.Plain).Write(-value, decimals) : prefix + (style ?? NumberStyle.Plain).Write(value, decimals)) + suffix;

    /// <summary>A clock's face: 0:07, 12:30, 1:05:00.</summary>
    public static string Clock(double seconds)
    {
        int s = (int)Math.Max(0, Math.Floor(seconds + 1e-6));
        return s >= 3600 ? string.Create(CultureInfo.InvariantCulture, $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}") : string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
    }
}

/// <summary>How numbers are written for the viewers: how digits are grouped and the decimal mark ("1,234.5", "12,34,567", "1 234,5").</summary>
public sealed record NumberStyle(string Group, string Decimal, bool Indian)
{
    public static readonly NumberStyle Plain = new(",", ".", false);

    /// <summary>"1,234.5" (the usual), "12,34,567.8" (lakhs and crores), "1.234,5", "1 234,5" or "1234.5".</summary>
    public static NumberStyle? Read(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        null or "" or "comma" or "1,234.5" => Plain,
        "indian" or "lakh" or "12,34,567" or "12,34,567.8" => new(",", ".", true),
        "dot" or "1.234,5" => new(".", ",", false),
        "space" or "1 234,5" => new("\u00A0", ",", false),
        "none" or "1234.5" => new("", ".", false),
        _ => null,
    };

    public static readonly IReadOnlyList<string> Names = new[] { "comma", "indian", "dot", "space", "none" };

    public string Write(double value, int decimals)
    {
        bool minus = value < 0;
        string plain = Math.Abs(value).ToString("F" + Math.Clamp(decimals, 0, 10), CultureInfo.InvariantCulture);
        int point = plain.IndexOf('.');
        string whole = point < 0 ? plain : plain[..point], rest = point < 0 ? "" : Decimal + plain[(point + 1)..];
        if (Group.Length > 0 && whole.Length > 3)
        {
            var parts = new List<string> { whole[^3..] };
            string left = whole[..^3];
            int size = Indian ? 2 : 3;
            while (left.Length > size) { parts.Insert(0, left[^size..]); left = left[..^size]; }
            parts.Insert(0, left);
            whole = string.Join(Group, parts);
        }
        return (minus && plain.Any(ch => ch is >= '1' and <= '9') ? "−" : "") + whole + rest;
    }
}
