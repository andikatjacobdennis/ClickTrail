using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Windows;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A made recording of a screen: a small program that is drawn here, with its pointer, sounds and camera in files of their own, so that
/// everything done with recordings can be checked against what is known. Nothing of a real screen is recorded.
/// </summary>
internal static class MadeScreen
{
    public const int Width = 1280, Height = 720, Fps = 30;
    public const double Seconds = 16;

    // What is pressed, and when.
    public static readonly double[] New = { 40, 62, 96, 34 }, Field = { 450, 300, 380, 38 }, Create = { 742, 396, 96, 36 };
    public const double PressNew = 2.5, PressField = 4.0, TypeFrom = 4.4, TypeTo = 8.4, PressCreate = 9.5, ScrollFrom = 12.6, ScrollTo = 14.6;
    public const string Typed = "Report for the spring meeting";
    /// <summary>The lines of the list, each 34 pixels high from 200 on; it scrolls up by 238.</summary>
    public static readonly string[] Lines =
    {
        "Meeting notes, week 12", "Room plan and seats", "Travel costs for March", "Contact: anna.berg@example.com", "Agenda, second draft", "Photos of the new hall", "Old price list",
        "Questions for the board", "Key: password=Tr0ub4dor&3", "Lunch order", "Guest list", "Phone list, office", "Map of the site", "Thank-you letters", "Survey results", "Next steps",
    };
    public const double LineHeight = 34, ListTop = 200, ListBottom = 640, Scrolled = 238;

    public static double ScrollAt(double t) => Scrolled * VideoPlan.Ease(Math.Clamp((t - ScrollFrom) / (ScrollTo - ScrollFrom), 0, 1));

    private static FormattedText T(string text, double size, Color colour, bool bold = false) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, new SolidColorBrush(colour), 1);

    private static readonly Color Ink = Color.FromRgb(0x1F, 0x29, 0x37), Soft = Color.FromRgb(0x6B, 0x72, 0x80), Blue = Color.FromRgb(0x25, 0x63, 0xEB);

    private static void Button(DrawingContext dc, double[] at, string text, bool main = false)
    {
        var r = new Rect(at[0], at[1], at[2], at[3]);
        dc.DrawRoundedRectangle(new SolidColorBrush(main ? Blue : Color.FromRgb(0xF3, 0xF4, 0xF6)), new Pen(new SolidColorBrush(main ? Blue : Color.FromRgb(0xD1, 0xD5, 0xDB)), 1), r, 5, 5);
        var t = T(text, 16, main ? Colors.White : Ink);
        dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
    }

    /// <summary>Where a word of a line begins and how wide it is, in the screen's pixels.</summary>
    public static (double X, double Width) Word(string line, int index)
    {
        var words = line.Split(' ');
        double from = T(string.Concat(words.Take(index).Select(w => w + " ")), 18, Ink).WidthIncludingTrailingWhitespace;
        return (60 + from, T(words[index], 18, Ink).Width);
    }

    /// <summary>The program at a moment, without a pointer.</summary>
    /// <param name="secrets">False: without the e-mail address and the password.</param>
    public static void Draw(DrawingContext dc, double t, bool secrets = true)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xF1)), null, new Rect(0, 0, Width, Height));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x5F)), null, new Rect(0, 0, Width, 44));
        dc.DrawText(T("Papers", 19, Colors.White, true), new Point(18, 8));
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 44, Width, 70));
        Button(dc, New, "New");
        Button(dc, new[] { 150.0, 62, 96, 34 }, "Save");
        Button(dc, new[] { 260.0, 62, 96, 34 }, "Share");
        dc.DrawRectangle(Brushes.White, null, new Rect(40, 134, 1200, 540));
        dc.DrawText(T(t < PressCreate ? "All papers" : "All papers: \"" + Typed + "\" was added", 20, Ink, true), new Point(60, 152));
        dc.PushClip(new RectangleGeometry(new Rect(40, ListTop, 1200, ListBottom - ListTop)));
        double up = ScrollAt(t);
        for (int i = 0; i < Lines.Length; i++)
        {
            double y = ListTop + i * LineHeight - up;
            if (y < ListTop - LineHeight || y > ListBottom) continue;
            dc.DrawRectangle(new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(0xF9, 0xFA, 0xFB) : Colors.White), null, new Rect(40, y, 1200, LineHeight));
            dc.DrawText(T(secrets || i is not (3 or 8) ? Lines[i] : Lines[i][..(Lines[i].IndexOf(' ') + 1)], 18, Ink), new Point(60, y + 5));
        }
        dc.Pop();
        if (t >= PressNew + 0.05 && t < PressCreate)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), null, new Rect(0, 44, Width, Height - 44));
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(420, 210, 440, 250), 8, 8);
            dc.DrawText(T("A new paper", 21, Ink, true), new Point(450, 230));
            dc.DrawText(T("Name", 16, Soft), new Point(450, 270));
            var field = new Rect(Field[0], Field[1], Field[2], Field[3]);
            bool on = t >= PressField;
            dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(on ? Blue : Color.FromRgb(0x9C, 0xA3, 0xAF)), on ? 2 : 1), field, 4, 4);
            int letters = (int)Math.Clamp(Math.Floor((t - TypeFrom) / (TypeTo - TypeFrom) * Typed.Length), 0, Typed.Length);
            var typed = T(Typed[..letters], 18, Ink);
            dc.DrawText(typed, new Point(field.X + 10, field.Y + 7));
            // The text mark blinks.
            if (on && (int)(t * 2) % 2 == 0) dc.DrawRectangle(new SolidColorBrush(Ink), null, new Rect(field.X + 11 + typed.WidthIncludingTrailingWhitespace, field.Y + 8, 1.5, 22));
            Button(dc, Create, "Create", true);
        }
    }

    public static byte[] Pixels(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[width * height * 4];
        target.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    public static async Task Video(string path, int width, int height, double seconds, Action<DrawingContext, double> draw, int fps = Fps)
    {
        using var fs = File.Create(path);
        await VideoWriter.EncodeMp4Async(fs, width, height, fps, (int)Math.Round(seconds * fps), i => Task.FromResult(Pixels(width, height, dc => draw(dc, i / (double)fps))), null, null, CancellationToken.None);
    }

    private static double Middle(double[] r, bool y) => y ? r[1] + r[3] / 2 : r[0] + r[2] / 2;

    /// <summary>The pointer as a hand would move it, 60 times a second, with a little tremble while it rests.</summary>
    public static PointerTrack Pointer()
    {
        var track = new PointerTrack { Width = Width, Height = Height };
        var stops = new (double At, double X, double Y)[]
        {
            (0, 700, 520), (1.5, 700, 520), (2.3, Middle(New, false) + 6, Middle(New, true) + 3), (3.1, Middle(New, false) + 6, Middle(New, true) + 3), (3.8, 520, Middle(Field, true)), (8.6, 520, Middle(Field, true)),
            (9.3, Middle(Create, false), Middle(Create, true) + 2), (11.8, Middle(Create, false), Middle(Create, true) + 2), (12.4, 900, 420), (Seconds, 900, 420),
        };
        var tremble = new Random(3);
        for (int i = 0; i <= Seconds * 60; i++)
        {
            double t = i / 60.0;
            int k = 1;
            while (k < stops.Length - 1 && stops[k].At < t) k++;
            var (a, b) = (stops[k - 1], stops[k]);
            double share = VideoPlan.Ease(Math.Clamp((t - a.At) / (b.At - a.At), 0, 1)), bow = Math.Sin(share * Math.PI) * 26;
            bool rests = a.X == b.X && a.Y == b.Y;
            track.Add(t, Math.Round(a.X + (b.X - a.X) * share + (rests ? tremble.Next(-1, 2) * (i % 7 == 0 ? 1 : 0) : 0)), Math.Round(a.Y + (b.Y - a.Y) * share - (rests ? 0 : bow)));
        }
        track.Look(0, PointerShape.Arrow);
        track.Look(3.62, PointerShape.Beam);
        track.Look(8.75, PointerShape.Arrow);
        track.Presses.Add(new PointerPress { At = PressNew, X = Middle(New, false) + 6, Y = Middle(New, true) + 3, Bounds = New, Name = "New" });
        track.Presses.Add(new PointerPress { At = PressField, X = 520, Y = Middle(Field, true), Bounds = Field, Name = "Name" });
        track.Presses.Add(new PointerPress { At = PressCreate, X = Middle(Create, false), Y = Middle(Create, true) + 2, Bounds = Create, Name = "Create" });
        return track;
    }

    public const int Rate = 48000;

    /// <summary>A sound made of stretches of a tone, each with the hum of a voice.</summary>
    public static PcmAudio Tones(double seconds, params (double From, double To, double Hertz)[] tones)
    {
        var s = new short[(int)(seconds * Rate)];
        foreach (var (from, to, hertz) in tones)
            for (int i = (int)(from * Rate); i < Math.Min(s.Length, (int)(to * Rate)); i++)
            {
                double t = i / (double)Rate, edge = Math.Min(1, Math.Min(t - from, to - t) / 0.004);
                s[i] = (short)(9000 * edge * (0.75 + 0.25 * Math.Sin(2 * Math.PI * 5 * t)) * Math.Sin(2 * Math.PI * hertz * t));
            }
        return new PcmAudio(Rate, s);
    }

    public const int CameraWidth = 640, CameraHeight = 480;

    /// <summary>A room with a window and a shelf; from the second second on somebody sits in it.</summary>
    public static void Room(DrawingContext dc, double t, bool someone, double light = 1)
    {
        Color L(byte r, byte g, byte b) => Color.FromRgb((byte)Math.Min(255, r * light), (byte)Math.Min(255, g * light), (byte)Math.Min(255, b * light));
        dc.DrawRectangle(new LinearGradientBrush(L(0xC9, 0xBD, 0xA8), L(0xA8, 0x9B, 0x86), 90), null, new Rect(0, 0, CameraWidth, CameraHeight));
        dc.DrawRectangle(new SolidColorBrush(L(0xBF, 0xDB, 0xEE)), new Pen(new SolidColorBrush(L(0xF4, 0xF1, 0xEA)), 10), new Rect(410, 50, 170, 190));
        dc.DrawRectangle(new SolidColorBrush(L(0x7A, 0x5A, 0x3C)), null, new Rect(30, 170, 190, 12));
        for (int i = 0; i < 6; i++) dc.DrawRectangle(new SolidColorBrush(L((byte)(80 + i * 25), (byte)(120 - i * 12), (byte)(90 + i * 14))), null, new Rect(40 + i * 28, 108 + i % 3 * 6, 22, 62 - i % 3 * 6));
        if (!someone) return;
        var (x, y) = PersonAt(t);
        dc.DrawRoundedRectangle(new SolidColorBrush(L(0x2C, 0x4A, 0x7C)), null, new Rect(x - 130, y + 95, 260, 330), 90, 90);
        dc.DrawRectangle(new SolidColorBrush(L(0xD8, 0xA4, 0x80)), null, new Rect(x - 26, y + 60, 52, 50));
        dc.DrawEllipse(new SolidColorBrush(L(0xE2, 0xB0, 0x8C)), null, new Point(x, y), 66, 84);
        dc.DrawGeometry(new SolidColorBrush(L(0x3A, 0x26, 0x1C)), null, Geometry.Parse(FormattableString.Invariant($"M{x - 70},{y - 10} A70,86 0 0 1 {x + 70},{y - 10} L{x + 58},{y - 34} A80,60 0 0 0 {x - 58},{y - 34} Z")));
        dc.DrawEllipse(Brushes.Black, null, new Point(x - 24, y - 4), 6, 6);
        dc.DrawEllipse(Brushes.Black, null, new Point(x + 24, y - 4), 6, 6);
        dc.DrawEllipse(new SolidColorBrush(L(0x9C, 0x3B, 0x3B)), null, new Point(x, y + 40), 20, 3 + 5 * Math.Abs(Math.Sin(t * 9)));
    }

    public static (double X, double Y) PersonAt(double t) => (300 + 22 * Math.Sin(t * 1.1), 190 + 6 * Math.Sin(t * 2.3));

    public static string Pointed(string folder) => Path.Combine(folder, "pointer.json");

    /// <summary>Makes the whole recording in a folder: screen.mp4, pointer.json, voice.wav, computer.wav and, when wanted, camera.mp4.</summary>
    public static async Task Make(string folder, bool camera = true, bool sounds = true)
    {
        Directory.CreateDirectory(folder);
        Pointer().Save(Pointed(folder));
        if (sounds)
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "voice.wav"), Voice().ToWav());
            await File.WriteAllBytesAsync(Path.Combine(folder, "computer.wav"), Computer().ToWav());
        }
        await Video(Path.Combine(folder, "screen.mp4"), Width, Height, Seconds, (dc, t) => Draw(dc, t));
        if (camera) await Video(Path.Combine(folder, "camera.mp4"), CameraWidth, CameraHeight, Seconds, (dc, t) => Room(dc, t, t >= 1.5));
    }

    /// <summary>Spoken from 0.4 to 1.6, 2.7 to 3.5 and 9.7 to 11.2 seconds of the recording.</summary>
    public static PcmAudio Voice() => Tones(Seconds, (0.4, 1.6, 210), (2.7, 3.5, 230), (9.7, 11.2, 200));
    /// <summary>A short beep at each press, and a tune from 13 to 15 seconds.</summary>
    public static PcmAudio Computer() => Tones(Seconds, (PressNew, PressNew + 0.05, 1000), (PressField, PressField + 0.05, 1000), (PressCreate, PressCreate + 0.05, 1000), (13, 15, 600));

    /// <summary>The recording as a composition names it.</summary>
    public static string Recording(string folder, bool camera = true, bool sounds = true, string more = "")
    {
        string f = folder.Replace('\\', '/');
        return $$"""{ "name": "main", "clip": "{{f}}/screen.mp4", "pointer": "{{f}}/pointer.json" """
            + (sounds ? $$""", "microphone": { "file": "{{f}}/voice.wav" }, "computer": { "file": "{{f}}/computer.wav" } """ : "")
            + (camera ? $$""", "camera": { "file": "{{f}}/camera.mp4", "roomAt": [0, 1.2] } """ : "") + $$""", "typing": [[{{TypeFrom.ToString(CultureInfo.InvariantCulture)}}, {{TypeTo.ToString(CultureInfo.InvariantCulture)}}]] {{more}} }""";
    }
}

/// <summary>Writes the made recording where a person can look at it, when asked to by CLICKTRAIL_MADE.</summary>
public sealed class MadeScreenFiles
{
    [Xunit.Fact]
    public async Task Written_when_asked_for()
    {
        if (Environment.GetEnvironmentVariable("CLICKTRAIL_MADE") is { Length: > 0 } folder) await MadeScreen.Make(folder);
    }
}

/// <summary>
/// The made screen told slowly: typing takes 12 seconds, and then nothing is done for 8 seconds, in the middle of which somebody says something. The clip is half as large as
/// the screen was, with 15 pictures a second.
/// </summary>
internal static class MadeLong
{
    public const double TypeTo = 16.4, Back = 24.4, Seconds = 31.8, PressCreate = Back + MadeScreen.PressCreate - 8.6, ScrollFrom = Back + MadeScreen.ScrollFrom - 8.6;
    public static readonly (double From, double To)[] Said = { (0.4, 1.6), (2.7, 3.5), (20.2, 21.2), (25.5, 27) };

    /// <summary>The made screen's moment at a second of the long recording.</summary>
    public static double At(double t) => t < MadeScreen.TypeFrom ? t : t < TypeTo ? MadeScreen.TypeFrom + (t - MadeScreen.TypeFrom) / 3
        : t < Back ? (int)(t * 2) % 2 == 0 ? 8.45 : 8.55 : 8.6 + t - Back;

    public static PointerTrack Pointer()
    {
        var made = MadeScreen.Pointer();
        var track = new PointerTrack { Width = MadeScreen.Width, Height = MadeScreen.Height };
        for (int i = 0; i <= Seconds * 60; i++) if (made.At(At(i / 60.0)) is { } p) track.Add(i / 60.0, p.X, p.Y);
        double When(double t) => t < 8.6 ? t : t - 8.6 + Back;
        foreach (var p in made.Presses) track.Presses.Add(new PointerPress { At = When(p.At), X = p.X, Y = p.Y, Bounds = p.Bounds, Name = p.Name });
        return track;
    }

    public static async Task Make(string folder)
    {
        Directory.CreateDirectory(folder);
        Pointer().Save(Path.Combine(folder, "pointer.json"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "voice.wav"), MadeScreen.Tones(Seconds, Said.Select(s => (s.From, s.To, 210.0)).ToArray()).ToWav());
        await File.WriteAllBytesAsync(Path.Combine(folder, "computer.wav"), MadeScreen.Tones(Seconds, Pointer().Presses.Select(p => (p.At, p.At + 0.05, 1000.0)).ToArray()).ToWav());
        await MadeScreen.Video(Path.Combine(folder, "screen.mp4"), MadeScreen.Width / 2, MadeScreen.Height / 2, Seconds, (dc, t) =>
        {
            dc.PushTransform(new ScaleTransform(0.5, 0.5));
            MadeScreen.Draw(dc, At(t));
            dc.Pop();
        }, 15);
    }
}
