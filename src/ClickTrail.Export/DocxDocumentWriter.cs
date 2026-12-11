using System.Buffers.Binary;
using System.IO.Compression;
using System.Security;
using System.Text;
using ClickTrail.Core.Model;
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
    public static void Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null, CancellationToken ct = default, IProgress<int>? progress = null)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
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
                body.Append("<w:p><w:r>").Append(Drawing("rIdImg" + imageIndex, imageIndex, "Logo", cx, cy)).Append("</w:r></w:p>");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        }
        Para(body, session.DisplayTitle, style: "Title");
        if (session.Author is { Length: > 0 } author) Para(body, "By " + author, style: "Subtitle");
        if (session.Summary is { Length: > 0 } summary) foreach (var line in summary.Split('\n')) Para(body, line);
        Para(body, string.Join("   ·   ", StepDetails.ForRecording(session).Select(f => f.Label + ": " + f.Value)
            .Append("Steps: " + session.Steps.Count)), style: "Facts");

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            ct.ThrowIfCancellationRequested();
            Para(body, $"Step {s.Number} — {StepText.Heading(s)}", style: "Heading2");
            if (s.IsNote)
            {
                foreach (var line in s.Description.Split('\n')) Para(body, line, style: "Note");
                continue;
            }
            if (s.Action != ActionKind.Comment) Para(body, EnsurePeriod(s.Description));
            if (s.Comment is { Length: > 0 } comment) foreach (var line in comment.Split('\n')) Para(body, line, style: "Note");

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
                double scale = Math.Min(1.0, Math.Min(MaxImageWidthEmu / (double)cx, MaxImageHeightEmu / (double)cy));
                cx = (long)(cx * scale);
                cy = (long)(cy * scale);
                imageIndex++;
                var rid = "rIdImg" + imageIndex;
                var ext = ExportImages.IsJpeg(bytes) ? "jpeg" : "png";
                var entry = zip.CreateEntry($"word/media/image{imageIndex}.{ext}", CompressionLevel.NoCompression);
                using (var es = entry.Open()) es.Write(bytes);
                rels.Append($"<Relationship Id=\"{rid}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image{imageIndex}.{ext}\"/>");
                body.Append("<w:p><w:pPr><w:spacing w:before=\"120\" w:after=\"60\"/></w:pPr><w:r>")
                    .Append(Drawing(rid, imageIndex, $"Screenshot for step {s.Number}", cx, cy)).Append("</w:r></w:p>");
                if (s.RedactedAreas > 0) Para(body, "Parts of this screenshot were redacted.", style: "Muted");
                progress?.Report(++done);
            }
            else if (png is not null)
            {
                Para(body, "The screenshot for this step could not be included (the image file is damaged).", style: "Muted");
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s);
                Para(body, "No screenshot is available for this step. " + reason, style: "Muted");
            }

            var details = StepDetails.For(s, session.StartedAt);
            if (details.Count > 0)
            {
                Para(body, "Additional details", style: "DetailsHeading");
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

        Add(zip, "[Content_Types].xml", ContentTypes);
        Add(zip, "_rels/.rels", RootRels);
        Add(zip, "word/styles.xml", Styles);
        Add(zip, "word/_rels/document.xml.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rIdStyles\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
            + rels + "</Relationships>");
        Add(zip, "docProps/core.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" "
            + "xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>" + X(session.DisplayTitle) + "</dc:title>"
            + (session.Author is { Length: > 0 } a ? "<dc:creator>" + X(a) + "</dc:creator>" : "") + "</cp:coreProperties>");
        Add(zip, "word/document.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document " + Namespaces + "><w:body>" + body
            + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/></w:sectPr>"
            + "</w:body></w:document>");
    }

    /// <summary>Width and height from a PNG's IHDR chunk.</summary>
    internal static (long Width, long Height) PngSize(byte[] png)
    {
        if (png.Length < 24 || png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R')
            throw new InvalidDataException("The screenshot is not a PNG image.");
        return (BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)));
    }

    private static void Para(StringBuilder body, string text, string? style = null) => body.Append(ParaXml(text, style));

    private static string ParaXml(string text, string? style) =>
        "<w:p>" + (style is null ? "" : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>")
        + "<w:r><w:t xml:space=\"preserve\">" + X(text) + "</w:t></w:r></w:p>";

    /// <summary>XML-escapes and drops characters XML 1.0 does not allow (captured text is untrusted).</summary>
    internal static string X(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var clean = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (ch is '\t' or '\n' or '\r' || (ch >= 0x20 && ch != 0xFFFE && ch != 0xFFFF)) clean.Append(ch);
        return SecurityElement.Escape(clean.ToString()) ?? "";
    }

    private static string EnsurePeriod(string s) => s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";

    private static void Add(ZipArchive zip, string name, string xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(xml);
    }

    private static string Drawing(string rid, int id, string alt, long cx, long cy) =>
        "<w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">"
        + $"<wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{id}\" name=\"Screenshot {id}\" descr=\"{X(alt)}\"/>"
        + "<wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>"
        + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic>"
        + $"<pic:nvPicPr><pic:cNvPr id=\"{id}\" name=\"image{id}.png\" descr=\"{X(alt)}\"/><pic:cNvPicPr/></pic:nvPicPr>"
        + $"<pic:blipFill><a:blip r:embed=\"{rid}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>"
        + $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
        + "<a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"C8CDD2\"/></a:solidFill></a:ln></pic:spPr>"
        + "</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing>";

    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"";

    private const string ContentTypes =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
        + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
        + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>"
        + "<Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>"
        + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
        + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
        + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>";

    private const string RootRels =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
        + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>";

    private const string Styles =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
        + "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\" w:cs=\"Segoe UI\" w:eastAsia=\"Segoe UI\"/><w:sz w:val=\"21\"/></w:rPr></w:rPrDefault>"
        + "<w:pPrDefault><w:pPr><w:spacing w:after=\"80\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>"
        + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"60\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"003E92\"/><w:sz w:val=\"44\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:rPr><w:color w:val=\"5C5C5C\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Facts\"><w:name w:val=\"Facts\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"240\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"360\" w:after=\"80\"/><w:outlineLvl w:val=\"1\"/>"
        + "<w:pBdr><w:top w:val=\"single\" w:sz=\"4\" w:space=\"8\" w:color=\"E1E4E8\"/></w:pBdr></w:pPr><w:rPr><w:b/><w:color w:val=\"1A1A1A\"/><w:sz w:val=\"26\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Note\"><w:name w:val=\"Note\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:pBdr><w:left w:val=\"single\" w:sz=\"18\" w:space=\"8\" w:color=\"005FB8\"/></w:pBdr>"
        + "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F2F5F9\"/><w:ind w:left=\"160\"/></w:pPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Muted\"><w:name w:val=\"Muted\"/><w:basedOn w:val=\"Normal\"/><w:rPr><w:i/><w:color w:val=\"5C5C5C\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailsHeading\"><w:name w:val=\"Details heading\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"80\" w:after=\"20\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailLabel\"><w:name w:val=\"Detail label\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:color w:val=\"5C5C5C\"/><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"DetailValue\"><w:name w:val=\"Detail value\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"0\"/></w:pPr><w:rPr><w:sz w:val=\"18\"/></w:rPr></w:style>"
        + "<w:style w:type=\"table\" w:styleId=\"Details\"><w:name w:val=\"Details\"/><w:tblPr><w:tblCellMar><w:left w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"120\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>"
        + "</w:styles>";
}
