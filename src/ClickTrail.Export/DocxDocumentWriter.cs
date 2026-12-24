using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// Writes a DOCX (Office Open XML word-processing document) directly — no third-party library: title, introduction,
/// recording facts, then per step a heading, the action, the note, the screenshot scaled to the page width and a
/// table of additional details directly under it. Opens in every common word processor.
/// </summary>
public static class DocxDocumentWriter
{
    private const long EmuPerPixel = 9525;          // at 96 DPI
    private const long MaxImageWidthEmu = 5943600;  // 6.5 in: A4/Letter width minus 1 in margins
    private const long MaxImageHeightEmu = 7315200; // 8 in

    /// <param name="screenshots">Step number → PNG file to embed.</param>
    /// <param name="look">The template the document is made with; the plain one when not given.</param>
    public static void Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null, CancellationToken ct = default, IProgress<int>? progress = null, DocumentLook? look = null)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        look ??= DocumentLook.Plain;
        bool side = look.Layout == DocumentLayout.Side, ticks = look.Layout == DocumentLayout.Checklist;
        // What a picture may take: the whole width, the column beside the words, or little room under a box to tick.
        long widest = side ? 3_840_000 : ticks ? 3_300_000 : MaxImageWidthEmu, tallest = side ? 5_600_000 : ticks ? 2_400_000 : MaxImageHeightEmu;
        var words = GuideWords.Of(session);
        var body = new StringBuilder();
        var rels = new StringBuilder();
        int imageIndex = 0, done = 0;

        if (screenshots.TryGetValue(0, out var logoPath))
        {
            try
            {
                var logoBytes = File.ReadAllBytes(logoPath);
                var (lw, lh) = ExportImages.Size(logoBytes);
                var logoExt = ExportImages.IsJpeg(logoBytes) ? "jpeg" : "png";
                long cx = lw * EmuPerPixel, cy = lh * EmuPerPixel;
                double scale = Math.Min(1.0, Math.Min(MaxImageWidthEmu / 3.0 / cx, 600_000.0 / cy)); // at most ⅓ of the width, about 1.7 cm high
                cx = (long)(cx * scale);
                cy = (long)(cy * scale);
                imageIndex++;
                var entry = zip.CreateEntry($"word/media/image{imageIndex}.{logoExt}", CompressionLevel.NoCompression);
                using (var es = entry.Open()) es.Write(logoBytes);
                rels.Append($"<Relationship Id=\"rIdImg{imageIndex}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image{imageIndex}.{logoExt}\"/>");
                body.Append("<w:p><w:r>").Append(Drawing("rIdImg" + imageIndex, imageIndex, words["Logo"], cx, cy)).Append("</w:r></w:p>");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        }
        Para(body, session.DisplayTitle, style: look.Cover ? "CoverTitle" : "Title");
        if (session.Author is { Length: > 0 } author) Para(body, words.With("By {0}", author), style: "Subtitle");
        if (session.Summary is { Length: > 0 } summary) foreach (var line in summary.Split('\n')) Para(body, line);
        if (look.Facts)
            Para(body, string.Join("   ·   ", StepDetails.ForRecording(session, words).Select(f => f.Label + ": " + f.Value)
                .Append(words["Steps"] + ": " + session.Steps.Count)), style: "Facts");

        // After a cover, whatever comes first starts a page of its own.
        bool newPage = look.Cover;
        string OnNewPage() { var made = newPage ? "<w:pageBreakBefore/>" : ""; newPage = false; return made; }
        if (look.Contents && session.Steps.Count > 1)
        {
            body.Append(ParaXml(words["Steps"], "ContentsHeading", OnNewPage()));
            foreach (var s in session.Steps.OrderBy(s => s.Number))
                body.Append("<w:p><w:pPr><w:pStyle w:val=\"ContentsLine\"/></w:pPr><w:hyperlink w:anchor=\"step").Append(s.Number).Append("\" w:history=\"1\"><w:r><w:t xml:space=\"preserve\">")
                    .Append(X($"{s.Number}.  {StepText.Heading(s)}")).Append("</w:t></w:r></w:hyperlink></w:p>");
            newPage = look.Cover;
        }

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            ct.ThrowIfCancellationRequested();
            // The bookmark is what the list of steps points at.
            body.Append("<w:p><w:pPr><w:pStyle w:val=\"Heading2\"/>").Append(OnNewPage()).Append("</w:pPr>").Append($"<w:bookmarkStart w:id=\"{s.Number}\" w:name=\"step{s.Number}\"/>")
                .Append(ticks && !s.IsNote ? Tick : "").Append(RunXml(words.With("Step {0} — {1}", s.Number, StepText.Heading(s)))).Append($"<w:bookmarkEnd w:id=\"{s.Number}\"/></w:p>");
            if (s.IsNote)
            {
                foreach (var line in s.Description.Split('\n')) Para(body, line, style: "Note");
                continue;
            }
            if (side)
                body.Append("<w:tbl><w:tblPr><w:tblStyle w:val=\"Side\"/><w:tblW w:w=\"9638\" w:type=\"dxa\"/><w:tblLayout w:type=\"fixed\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"3500\"/><w:gridCol w:w=\"6138\"/></w:tblGrid>")
                    .Append("<w:tr><w:trPr><w:cantSplit/></w:trPr><w:tc><w:tcPr><w:tcW w:w=\"3500\" w:type=\"dxa\"/></w:tcPr>");
            if (s.Action != ActionKind.Comment || side) Para(body, s.Action == ActionKind.Comment ? "" : Scripts.Sentence(s.Description));
            if (s.Kept is { IsBlock: true } kept)
            {
                Para(body, words[kept.Title], style: "DetailsHeading");
                body.Append(CodeXml(kept));
            }
            if (s.Comment is { Length: > 0 } comment) foreach (var line in comment.Split('\n')) Para(body, line, style: "Note");
            if (side) body.Append("</w:tc><w:tc><w:tcPr><w:tcW w:w=\"6138\" w:type=\"dxa\"/></w:tcPr>");

            byte[]? bytes = null;
            long w = 0, h = 0;
            if (screenshots.TryGetValue(s.Number, out var png))
            {
                try
                {
                    bytes = File.ReadAllBytes(png);
                    (w, h) = ExportImages.Size(bytes);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    bytes = null; // a damaged screenshot must not stop the whole document
                }
            }
            if (bytes is not null)
            {
                long cx = w * EmuPerPixel, cy = h * EmuPerPixel;
                double scale = Math.Min(1.0, Math.Min(widest / (double)cx, tallest / (double)cy));
                cx = (long)(cx * scale);
                cy = (long)(cy * scale);
                imageIndex++;
                var rid = "rIdImg" + imageIndex;
                var ext = ExportImages.IsJpeg(bytes) ? "jpeg" : "png";
                var entry = zip.CreateEntry($"word/media/image{imageIndex}.{ext}", CompressionLevel.NoCompression);
                using (var es = entry.Open()) es.Write(bytes);
                rels.Append($"<Relationship Id=\"{rid}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image{imageIndex}.{ext}\"/>");
                body.Append($"<w:p><w:pPr><w:spacing w:before=\"{(side ? 0 : 120)}\" w:after=\"60\"/></w:pPr><w:r>")
                    .Append(Drawing(rid, imageIndex, words.With("Screenshot for step {0}", s.Number), cx, cy, look.Frame)).Append("</w:r></w:p>");
                if (s.RedactedAreas > 0) Para(body, words["Parts of this screenshot were redacted."], style: "Muted");
                progress?.Report(++done);
            }
            else if (png is not null)
            {
                Para(body, words["The screenshot for this step could not be included (the image file is damaged)."], style: "Muted");
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s, words);
                Para(body, words["No screenshot is available for this step."] + " " + reason, style: "Muted");
            }
            // Two tables that touch become one, so a small paragraph parts them.
            if (side) body.Append("</w:tc></w:tr></w:tbl>").Append(ParaXml("", "Gap"));

            var details = look.Details ? StepDetails.For(s, session.StartedAt, words) : Array.Empty<(string, string)>();
            if (details.Count > 0)
            {
                Para(body, words["Additional details"], style: "DetailsHeading");
                body.Append("<w:tbl><w:tblPr><w:tblStyle w:val=\"Details\"/><w:tblW w:w=\"0\" w:type=\"auto\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"2200\"/><w:gridCol w:w=\"7100\"/></w:tblGrid>");
                foreach (var (label, value) in details)
                {
                    body.Append("<w:tr>")
                        .Append("<w:tc><w:tcPr><w:tcW w:w=\"2200\" w:type=\"dxa\"/></w:tcPr>").Append(ParaXml(label, "DetailLabel")).Append("</w:tc>")
                        .Append("<w:tc><w:tcPr><w:tcW w:w=\"7100\" w:type=\"dxa\"/></w:tcPr>").Append(ParaXml(value, "DetailValue")).Append("</w:tc>")
                        .Append("</w:tr>");
                }
                body.Append("</w:tbl>");
            }
        }

        bool header = look.Header is { Length: > 0 };
        Add(zip, "[Content_Types].xml", header ? ContentTypes : ContentTypes.Replace(HeaderType, "", StringComparison.Ordinal));
        Add(zip, "_rels/.rels", RootRels);
        Add(zip, "word/styles.xml", InLanguage(StylesOf(look), words));
        // Without a line of its own, a page ends with its number.
        Add(zip, "word/footer1.xml", PageLine("ftr", "Footer", look.Footer is { Length: > 0 } footer ? footer : "| " + words["Page {0} of {1}"].Replace("|", "/", StringComparison.Ordinal)
            .Replace("{0}", "{page}", StringComparison.Ordinal).Replace("{1}", "{pages}", StringComparison.Ordinal), session));
        if (header) Add(zip, "word/header1.xml", PageLine("hdr", "Header", look.Header, session));
        Add(zip, "word/_rels/document.xml.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rIdStyles\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
            + "<Relationship Id=\"rIdFooter\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer\" Target=\"footer1.xml\"/>"
            + (header ? "<Relationship Id=\"rIdHeader\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/>" : "")
            + rels + "</Relationships>");
        Add(zip, "docProps/core.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" "
            + "xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>" + X(session.DisplayTitle) + "</dc:title>"
            + (session.Author is { Length: > 0 } a ? "<dc:creator>" + X(a) + "</dc:creator>" : "") + "</cp:coreProperties>");
        Add(zip, "word/document.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document " + Namespaces + "><w:body>" + Directed(body.ToString(), words.RightToLeft)
            + "<w:sectPr>" + (header ? "<w:headerReference w:type=\"default\" r:id=\"rIdHeader\"/>" : "") + "<w:footerReference w:type=\"default\" r:id=\"rIdFooter\"/>"
            + "<w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/>"
            // A cover stands alone: no line at its top or bottom.
            + (look.Cover ? "<w:titlePg/>" : "") + "</w:sectPr></w:body></w:document>");
    }

    /// <summary>A header or footer: what stands on the left, in the middle and on the right, with the page numbers as fields.</summary>
    private static string PageLine(string part, string style, string? line, RecordingSession session)
    {
        var (left, middle, right) = DocumentLook.Sides(line);
        var runs = new StringBuilder(Runs(left));
        if (middle.Length > 0 || right.Length > 0) runs.Append("<w:r><w:tab/></w:r>").Append(Runs(middle));
        if (right.Length > 0) runs.Append("<w:r><w:tab/></w:r>").Append(Runs(right));
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:{part} {Namespaces}><w:p><w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>{runs}</w:p></w:{part}>";

        string Runs(string text)
        {
            var made = new StringBuilder();
            foreach (var piece in System.Text.RegularExpressions.Regex.Split(text, @"(\{pages?\})", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                if (piece.Length == 0) continue;
                if (piece.Equals("{page}", StringComparison.OrdinalIgnoreCase)) made.Append("<w:fldSimple w:instr=\" PAGE \"><w:r><w:t>1</w:t></w:r></w:fldSimple>");
                else if (piece.Equals("{pages}", StringComparison.OrdinalIgnoreCase)) made.Append("<w:fldSimple w:instr=\" NUMPAGES \"><w:r><w:t>1</w:t></w:r></w:fldSimple>");
                else made.Append(RunXml((piece.StartsWith(' ') ? " " : "") + DocumentLook.Fill(piece, session.DisplayTitle, session.Author, session.StartedAt) + (piece.EndsWith(' ') && piece.Trim().Length > 0 ? " " : "")));
            }
            return made.ToString();
        }
    }

    /// <summary>Width and height from a PNG's IHDR chunk.</summary>
    internal static (long Width, long Height) PngSize(byte[] png)
    {
        if (png.Length < 24 || png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R')
            throw new InvalidDataException("The screenshot is not a PNG image.");
        return (BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)));
    }

    /// <summary>
    /// The document with the direction of its paragraphs. One that runs the other way than the guide says so itself: Arabic in an English guide stands
    /// on the right, and an English sentence in an Arabic guide keeps its place there. The columns of tables follow the guide.
    /// </summary>
    private static string Directed(string body, bool rightToLeft)
    {
        if (rightToLeft) body = Regex.Replace(body, "(<w:tblStyle [^>]*/>)", "$1<w:bidiVisual/>");
        return Regex.Replace(body, "<w:p>(<w:pPr>(?<about>.*?)</w:pPr>)?(?<rest>.*?)</w:p>", paragraph =>
        {
            var text = WebUtility.HtmlDecode(string.Concat(Regex.Matches(paragraph.Groups["rest"].Value, "<w:t[^>]*>(.*?)</w:t>", RegexOptions.Singleline).Select(t => t.Groups[1].Value)));
            if (Scripts.Other(text, rightToLeft) is not { } way) return paragraph.Value;
            var (about, letters) = way == "rtl" ? ("<w:bidi/>", "<w:rtl/>") : ("<w:bidi w:val=\"0\"/><w:jc w:val=\"right\"/>", "<w:rtl w:val=\"0\"/>");
            return $"<w:p><w:pPr>{paragraph.Groups["about"].Value}{about}</w:pPr>{paragraph.Groups["rest"].Value.Replace("<w:r><w:t", $"<w:r><w:rPr>{letters}</w:rPr><w:t", StringComparison.Ordinal)}</w:p>";
        }, RegexOptions.Singleline);
    }

    /// <summary>
    /// A text with all its spaces and lines as one paragraph in a fixed-width font. It runs from left to right in every guide, which its style says,
    /// so the empty mark keeps <see cref="Directed"/> from turning it round.
    /// </summary>
    private static string CodeXml(KeptText kept) =>
        "<w:p w:rsidR=\"00000000\"><w:pPr><w:pStyle w:val=\"CodeText\"/></w:pPr><w:r>"
        + string.Join("<w:br/>", kept.Lines().Select(l => "<w:t xml:space=\"preserve\">" + X(l.Replace("\t", "    ", StringComparison.Ordinal)) + "</w:t>")) + "</w:r></w:p>";

    private static void Para(StringBuilder body, string text, string? style = null) => body.Append(ParaXml(text, style));

    private static string ParaXml(string text, string? style, string more = "") =>
        "<w:p>" + (style is null && more.Length == 0 ? "" : "<w:pPr>" + (style is null ? "" : $"<w:pStyle w:val=\"{style}\"/>") + more + "</w:pPr>") + RunXml(text) + "</w:p>";

    private static string RunXml(string text) => "<w:r><w:t xml:space=\"preserve\">" + X(text) + "</w:t></w:r>";

    /// <summary>A box that is ticked with a click, or on paper with a pen.</summary>
    private const string Tick =
        "<w:sdt><w:sdtPr><w14:checkbox><w14:checked w14:val=\"0\"/><w14:checkedState w14:val=\"2612\" w14:font=\"Segoe UI Symbol\"/><w14:uncheckedState w14:val=\"2610\" w14:font=\"Segoe UI Symbol\"/></w14:checkbox></w:sdtPr>"
        + "<w:sdtContent><w:r><w:rPr><w:rFonts w:ascii=\"Segoe UI Symbol\" w:hAnsi=\"Segoe UI Symbol\" w:eastAsia=\"Segoe UI Symbol\" w:cs=\"Segoe UI Symbol\"/><w:b w:val=\"0\"/></w:rPr><w:t>\u2610</w:t></w:r></w:sdtContent></w:sdt>"
        + "<w:r><w:t xml:space=\"preserve\">  </w:t></w:r>";

    /// <summary>XML-escapes and drops characters XML 1.0 does not allow (captured text is untrusted).</summary>
    internal static string X(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var clean = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (ch is '\t' or '\n' or '\r' || (ch >= 0x20 && ch != 0xFFFE && ch != 0xFFFF)) clean.Append(ch);
        return SecurityElement.Escape(clean.ToString()) ?? "";
    }

    private static void Add(ZipArchive zip, string name, string xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(xml);
    }

    private static string Drawing(string rid, int id, string alt, long cx, long cy, bool frame = true) =>
        "<w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">"
        + $"<wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{id}\" name=\"Screenshot {id}\" descr=\"{X(alt)}\"/>"
        + "<wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>"
        + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic>"
        + $"<pic:nvPicPr><pic:cNvPr id=\"{id}\" name=\"image{id}.png\" descr=\"{X(alt)}\"/><pic:cNvPicPr/></pic:nvPicPr>"
        + $"<pic:blipFill><a:blip r:embed=\"{rid}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>"
        + $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
        + (frame ? "<a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"C8CDD2\"/></a:solidFill></a:ln>" : "") + "</pic:spPr>"
        + "</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing>";

    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" "
        + "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" "
        + "xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" mc:Ignorable=\"w14\"";

    private const string HeaderType = "<Override PartName=\"/word/header1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml\"/>";

    private const string ContentTypes =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
        + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
        + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>"
        + "<Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>"
        + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
        + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
        + "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/>" + HeaderType
        + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>";

    private const string RootRels =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
        + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>";

    /// <summary>The styles with the guide's language, so its spelling is checked in it; right to left where it is written so.</summary>
    private static string InLanguage(string styles, GuideWords words)
    {
        if (words.Language is not { } language) return styles;
        styles = styles.Replace("</w:rPr></w:rPrDefault>", (words.RightToLeft ? "<w:rtl/>" : "") + $"<w:lang w:val=\"{X(language)}\"{(words.RightToLeft ? $" w:bidi=\"{X(language)}\"" : "")}/></w:rPr></w:rPrDefault>", StringComparison.Ordinal);
        if (!words.RightToLeft) return styles;
        // The bar of a note stands where its lines begin; a border's side is not turned round by itself.
        return styles.Replace("<w:pPrDefault><w:pPr>", "<w:pPrDefault><w:pPr><w:bidi/>", StringComparison.Ordinal).Replace("<w:pBdr><w:left ", "<w:pBdr><w:right ", StringComparison.Ordinal);
    }

    /// <summary>The styles with a template's colours and letters. Words in the brand's colour are dark enough to read on paper.</summary>
    private static string StylesOf(DocumentLook look)
    {
        var made = Styles;
        if (look.AccentOn("#FFFFFF") is { } accent) made = made.Replace("003E92", accent[1..], StringComparison.Ordinal).Replace("005FB8", accent[1..], StringComparison.Ordinal);
        if (look.HeadingsOn("#FFFFFF") is { } headings) made = made.Replace("1A1A1A", headings[1..], StringComparison.Ordinal);
        if (look.Letters == DocumentLetters.Serif) made = made.Replace("Segoe UI", "Georgia", StringComparison.Ordinal);
        // Letters of scripts from right to left, and of others with joined letters, take their size and weight from settings of their own.
        made = Regex.Replace(made, "<w:([bi])/>", "<w:$1/><w:$1Cs/>");
        return Regex.Replace(made, "<w:sz w:val=\"(\\d+)\"/>", "<w:sz w:val=\"$1\"/><w:szCs w:val=\"$1\"/>");
    }

    private const string Styles =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
        + "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\" w:cs=\"Segoe UI\" w:eastAsia=\"Segoe UI\"/><w:sz w:val=\"21\"/></w:rPr></w:rPrDefault>"
        + "<w:pPrDefault><w:pPr><w:spacing w:after=\"80\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>"
        + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"60\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"003E92\"/><w:sz w:val=\"44\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"CoverTitle\"><w:name w:val=\"Cover title\"/><w:basedOn w:val=\"Title\"/><w:pPr><w:pBdr><w:top w:val=\"single\" w:sz=\"48\" w:space=\"22\" w:color=\"005FB8\"/></w:pBdr>"
        + "<w:spacing w:before=\"3200\" w:after=\"240\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:rPr><w:sz w:val=\"64\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"ContentsHeading\"><w:name w:val=\"Contents heading\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"240\" w:after=\"120\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"003E92\"/><w:sz w:val=\"28\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"ContentsLine\"><w:name w:val=\"Contents line\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"60\"/><w:ind w:left=\"480\" w:hanging=\"480\"/></w:pPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Gap\"><w:name w:val=\"Gap\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\" w:line=\"120\" w:lineRule=\"exact\"/></w:pPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Header\"><w:name w:val=\"header\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:tabs><w:tab w:val=\"center\" w:pos=\"4819\"/><w:tab w:val=\"right\" w:pos=\"9638\"/></w:tabs><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"17\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Footer\"><w:name w:val=\"footer\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:tabs><w:tab w:val=\"center\" w:pos=\"4819\"/><w:tab w:val=\"right\" w:pos=\"9638\"/></w:tabs><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"17\"/></w:rPr></w:style>"
        + "<w:style w:type=\"table\" w:styleId=\"Side\"><w:name w:val=\"Side\"/><w:tblPr><w:tblCellMar><w:left w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"140\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:rPr><w:color w:val=\"5C5C5C\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Facts\"><w:name w:val=\"Facts\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"240\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:pPr><w:keepNext/>"
        + "<w:pBdr><w:top w:val=\"single\" w:sz=\"4\" w:space=\"8\" w:color=\"E1E4E8\"/></w:pBdr><w:spacing w:before=\"360\" w:after=\"80\"/><w:outlineLvl w:val=\"1\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"1A1A1A\"/><w:sz w:val=\"26\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Note\"><w:name w:val=\"Note\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:pBdr><w:left w:val=\"single\" w:sz=\"18\" w:space=\"8\" w:color=\"005FB8\"/></w:pBdr>"
        + "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F2F5F9\"/><w:ind w:left=\"160\"/></w:pPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"CodeText\"><w:name w:val=\"Code text\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F4F5F7\"/><w:bidi w:val=\"0\"/><w:spacing w:before=\"40\" w:after=\"140\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr>"
        + "<w:rPr><w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\" w:eastAsia=\"Consolas\" w:cs=\"Consolas\"/><w:noProof/><w:sz w:val=\"17\"/><w:rtl w:val=\"0\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Muted\"><w:name w:val=\"Muted\"/><w:basedOn w:val=\"Normal\"/><w:rPr><w:i/><w:color w:val=\"5C5C5C\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailsHeading\"><w:name w:val=\"Details heading\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"80\" w:after=\"20\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailLabel\"><w:name w:val=\"Detail label\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailValue\"><w:name w:val=\"Detail value\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"table\" w:styleId=\"Details\"><w:name w:val=\"Details\"/><w:tblPr><w:tblCellMar><w:left w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"120\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>"
        + "</w:styles>";
}
