using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ formulae that stand in a line of words

    /// <summary>A formula in a text that is set: the signs that keep its room, its picture, and how much of it has come (typed so far).</summary>
    private sealed class MathSpot
    {
        public required int Index { get; init; }
        public required int Length { get; init; }
        public required string Tex { get; init; }
        public required double Size { get; init; }
        /// <summary>How wide the blank signs are for each unit of their size.</summary>
        public required double Blank { get; init; }
        public required MathPicture Picture { get; set; }
        public required double Room { get; set; }
        public required double Share { get; init; }
        public required Brush Ink { get; set; }
    }

    private static readonly ConditionalWeakTable<FormattedText, List<MathSpot>> MathIn = new();
    private static readonly ConcurrentDictionary<(string Tex, double Size, NumberStyle Numbers), MathPicture> LineFormulae = new();

    /// <summary>A formula as it stands in a line with letters of a size: set small, as printed books do, and never much taller than the line.</summary>
    private static MathPicture InLine(string tex, double size)
    {
        var numbers = _numbersNow ?? NumberStyle.Plain;
        if (LineFormulae.TryGetValue((tex, size, numbers), out var known)) return known;
        var row = NumbersWritten.In(MathNotation.Parse(tex), numbers);
        var made = MathLayout.Build(row, size, inLine: true);
        double fit = Math.Max(0.62, Math.Min(1, Math.Min(1.12 * size / Math.Max(1, made.Ascent), 0.56 * size / Math.Max(1, made.Descent))));
        if (fit < 0.995) made = MathLayout.Build(row, size * fit, inLine: true);
        if (LineFormulae.Count > 3000) LineFormulae.Clear();
        return LineFormulae[(tex, size, numbers)] = made;
    }

    private static bool IsCode(Typeface face) => ReferenceEquals(face, Code) || ReferenceEquals(face, PlainCode);

    /// <summary>
    /// Words set for drawing, with the room of the formulae between dollar signs in them ("The area is $\pi r^2$"): draw it with
    /// <see cref="Put"/>, which draws the formulae too. Code keeps its dollar signs; only its comments may hold formulae.
    /// </summary>
    internal static FormattedText Lettered(string text, double size, Typeface face, Brush brush)
    {
        bool code = IsCode(face);
        if (!code) text = Units.Spaced(MathInText.Held(text));
        if (!MathInText.Holds(text)) return new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _fonts?.For(face) ?? face, size, brush, 1.0);
        // The sign without width at the end keeps the line as high as its letters are, also where all of it is a formula.
        var t = new FormattedText(MathInText.Blanked(text) + "\u200B", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _fonts?.For(face) ?? face, size, brush, 1.0);
        var spots = new List<MathSpot>();
        double blank = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (MathInText.At(text, i) is not { } f) continue;
            var picture = InLine(f.Tex, size);
            if (blank == 0) blank = new FormattedText(new string('\u2800', 10), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _fonts?.For(face) ?? face, size, brush, 1.0).WidthIncludingTrailingWhitespace / 10;
            // In code every letter has a place of its own: a formula takes whole ones, so that what follows stands where it should.
            double room = code ? Math.Ceiling(picture.Width / (size * 0.55) - 0.05) * new FormattedText("0", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _fonts?.For(face) ?? face, size, brush, 1.0).Width : picture.Width;
            t.SetFontSize(Math.Max(0.5, size * room / Math.Max(1, blank * f.Whole)), i, f.Length);
            spots.Add(new MathSpot { Index = i, Length = f.Length, Tex = f.Tex, Size = size, Blank = blank * f.Whole / size, Picture = picture, Room = room, Share = f.Length / (double)f.Whole, Ink = brush });
            i += f.Length - 1;
        }
        if (spots.Count > 0) MathIn.Add(t, spots);
        return t;
    }

    /// <summary>A formula wider than the room its line has is set smaller, for it cannot go on in the next line.</summary>
    private static void Narrowed(FormattedText t, double most)
    {
        if (!MathIn.TryGetValue(t, out var spots)) return;
        foreach (var s in spots)
        {
            if (s.Room <= most - 1) continue;
            s.Picture = InLine(s.Tex, s.Size * Math.Max(0.3, (most - 1) / s.Room));
            s.Room = Math.Min(most - 1, s.Picture.Width);
            t.SetFontSize(Math.Max(0.5, s.Room / s.Blank), s.Index, s.Length);
        }
    }

    /// <summary>Draws words with the formulae in them.</summary>
    private static void Put(DrawingContext dc, FormattedText t, Point at)
    {
        dc.DrawText(t, at);
        PutFormulae(dc, t, at, (picture, ink) => PutMaths(dc, picture, ink));
    }

    /// <summary>Goes to where each formula of a text stands, its baseline on the line's.</summary>
    private static void PutFormulae(DrawingContext dc, FormattedText t, Point at, Action<MathPicture, Brush> draw)
    {
        if (!MathIn.TryGetValue(t, out var spots)) return;
        foreach (var spot in spots)
        {
            if (t.BuildHighlightGeometry(at, spot.Index, spot.Length) is not { } area || area.Bounds is not { IsEmpty: false } room) continue;   // left out where the text was cut short
            dc.PushTransform(new TranslateTransform(room.X + (spot.Room - spot.Picture.Width) / 2, room.Y + t.Baseline));
            bool part = spot.Share < 0.999;
            if (part) dc.PushClip(new RectangleGeometry(new Rect(-spot.Room, -spot.Picture.Ascent * 2, spot.Room + spot.Picture.Width * spot.Share, (spot.Picture.Ascent + spot.Picture.Descent) * 3)));
            draw(spot.Picture, InPlace(spot.Ink, room.X + (spot.Room - spot.Picture.Width) / 2, room.Y + t.Baseline));
            if (part) dc.Pop();
            dc.Pop();
        }
    }

    /// <summary>An ink that runs over the whole text (two colours, a picture), for a part that is drawn from a corner of its own.</summary>
    private static Brush InPlace(Brush ink, double x, double y)
    {
        if (ink is not (GradientBrush { MappingMode: BrushMappingMode.Absolute } or TileBrush { ViewportUnits: BrushMappingMode.Absolute })) return ink;
        var own = ink.Clone();
        own.Transform = new TranslateTransform(-x, -y);
        own.Freeze();
        return own;
    }

    /// <summary>A laid-out formula in one ink; parts with a colour of their own keep it.</summary>
    private static void PutMaths(DrawingContext dc, MathPicture picture, Brush ink)
    {
        foreach (var one in picture.Ink)
        {
            var brush = one.Colour is { } own ? new SolidColorBrush(own) : ink;
            dc.DrawGeometry(one.Stroke ? null : brush, one.Stroke ? new Pen(brush, one.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round } : null, one.Shape);
        }
    }

    /// <summary>The formulae in a stretch of a text get another ink (an accent word's).</summary>
    private static void InkFormulae(FormattedText t, Brush ink, int start = 0, int length = int.MaxValue)
    {
        if (MathIn.TryGetValue(t, out var spots))
            foreach (var s in spots) if (s.Index >= start && s.Index - start < length) s.Ink = ink;
    }

    /// <summary>The words of drawn letters, for checks of what is on a frame: the room of formulae is no word, and a narrow space is a space.</summary>
    internal static string WordsOf(GlyphRun run) =>
        run.Characters is { } letters ? new string(letters.Where(ch => ch is not ('\u2800' or '\u200B')).ToArray()).Replace('\u202F', ' ').Trim() : "";

    /// <summary>A title as it is drawn: without its marks, the places of its formulae held.</summary>
    private static string TitleWords(string? title) => TitleMarks.Plain(MathInText.Held(title));

    /// <summary>A title and its marks, the places of its formulae held.</summary>
    private static (string Text, IReadOnlyList<TitleMarks.Span> Spans) MarkedTitle(string? title) => TitleMarks.Parse(MathInText.Held(title));

    // ------------------------------------------------------------------ in captions and in comments of code

    [GeneratedRegex("`([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();

    /// <summary>A caption with the formulae of the scene's narration ("a² + b²") held, to be laid out as maths.</summary>
    private string WithFormulae(string caption, int scene)
    {
        if (scene < 0 || scene >= C.Scenes.Count || C.Scenes[scene].Narration is not { } said || !said.Contains('`')) return caption;
        foreach (Match m in Quoted().Matches(said))
        {
            string shown = m.Groups[1].Value;
            if (shown.Length < 3 || !SpokenMath.Is(shown)) continue;
            string tex = SpokenMath.OfShown(shown);
            if (MathNotation.Problem(tex) is not null) continue;
            for (int at = 0; (at = caption.IndexOf(shown, at, StringComparison.Ordinal)) >= 0; at += shown.Length)
            {
                // Not inside a longer word.
                if (at > 0 && char.IsLetterOrDigit(caption[at - 1]) || at + shown.Length < caption.Length && char.IsLetterOrDigit(caption[at + shown.Length])) continue;
                caption = MathInText.Hold(caption, at, shown.Length, tex);
            }
        }
        return caption;
    }

    private static readonly ConcurrentDictionary<(string Line, HashSet<string> Words), string> Comments = new();

    /// <summary>A line of code with the formulae in its comment held; the code itself stays as it is.</summary>
    internal static string WithMathsInComment(string line, HashSet<string> keywords)
    {
        if (!line.Contains('$')) return line;
        if (Comments.TryGetValue((line, keywords), out var known)) return known;
        string made = line;
        int at = 0;
        foreach (var (text, colour) in Tokens(line, keywords))
        {
            if (colour == CodeComment && at + text.Length <= line.Length && string.CompareOrdinal(line, at, text, 0, text.Length) == 0)
                made = made[..at] + MathInText.Held(text) + made[(at + text.Length)..];
            at += text.Length;
        }
        if (Comments.Count > 3000) Comments.Clear();
        return Comments[(line, keywords)] = made.Length == line.Length ? made : line;
    }
}
