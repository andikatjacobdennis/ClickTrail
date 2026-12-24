using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export;

/// <summary>The files that go with a course: its page, its map, cards and a page to print, a test, and lists of its mistakes and terms.</summary>
public static class CourseFiles
{
    public const string Page = "course.html", Map = "course-map.svg", Cards = "flashcards.pdf", Test = "course-test.txt", Mistakes = "common-mistakes.md", Glossary = "glossary.md", Finish = "course-finished.pdf";

    /// <summary>Every file a course may write beside its videos (the glossary is a playlist's own).</summary>
    public static readonly IReadOnlyList<string> Names = new[] { Page, Map, Cards, Test, Mistakes, Finish };

    public static IReadOnlyList<(string Name, byte[] Data)> Make(VideoPlaylist playlist, IReadOnlyList<CourseVideo> videos, IPdfFontProvider? fonts, CancellationToken ct = default)
    {
        static byte[] Text(string text) => new UTF8Encoding(false).GetBytes(text);
        var made = new List<(string, byte[])>();
        var links = new List<(string File, string Text)>();
        int first = Math.Max(1, playlist.Course?.First ?? 1);
        string title = TitleMarks.Plain(playlist.Title ?? "Course").Trim();
        var compositions = videos.Select(v => v.Composition).ToList();
        string accent = compositions.Select(c => Colour.Parse(c.Brand.Accent)).FirstOrDefault(c => c is not null) is { } rgb ? $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}" : "#1D4ED8";
        // On white pages a pale accent cannot be read: it is darkened until it can.
        accent = ReadableOnWhite(accent);

        var glossary = Handouts.Glossary(compositions, videos.Select(v => v.Timeline).ToList());
        if (glossary.Count > 0)
        {
            made.Add((Glossary, Text(Handouts.GlossaryMarkdown(playlist.Title, glossary))));
            using var pdf = new MemoryStream();
            PdfDocumentWriter.WriteFlashCards(pdf, title, glossary.OrderBy(g => g.Video).ThenBy(g => g.At ?? 0).Select(g => new FlashCard(g.Term, g.Say, g.Meaning, $"Video {first + g.Video - 1}: {g.VideoTitle}")).ToList(), fonts, ct);
            made.Add((Cards, pdf.ToArray()));
            links.Add((Cards, "Flashcards (PDF)"));
        }
        var test = CoursePage.Test(videos);
        if (test.Count > 0) made.Add((Test, Text(CoursePage.TestText(playlist.Title, videos, test, first))));
        if (videos.Any(v => Handouts.Mistakes(v.Composition).Count > 0)) made.Add((Mistakes, Text(CoursePage.MistakesMarkdown(playlist.Title, videos, first))));
        ct.ThrowIfCancellationRequested();
        using (var pdf = new MemoryStream())
        {
            PdfDocumentWriter.WriteFinishPage(pdf, new FinishPage(title, videos.Select((v, i) => v.Title(first + i)).ToList(), videos.Sum(v => v.Timeline.Duration), accent), fonts);
            made.Add((Finish, pdf.ToArray()));
            links.Add((Finish, "Finished it? Print this page (PDF)"));
        }
        made.Add((Map, Text(CourseMap.Svg(compositions, videos.Select(v => v.Composition.Url).ToList(), accent, first))));
        made.Add((Page, Text(CoursePage.Html(playlist, videos, test, links, accent))));
        return made;
    }

    /// <summary>A colour darkened until text in it can be read on white (4.5 to 1).</summary>
    internal static string ReadableOnWhite(string colour)
    {
        if (Colour.Parse(colour) is not { } c) return "#1D4ED8";
        double r = c.R, g = c.G, b = c.B;
        string made = Written();
        for (int i = 0; i < 40 && FigureInks.Contrast(made, "#FFFFFF") < 4.5; i++)
        {
            (r, g, b) = (r * 0.94, g * 0.94, b * 0.94);
            made = Written();
        }
        return made;

        string Written() => $"#{(int)Math.Round(r):X2}{(int)Math.Round(g):X2}{(int)Math.Round(b):X2}";
    }
}
