using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export;

/// <summary>
/// Reads recordings saved by the step recorder that came with Windows: a ZIP holding an .mht web archive, or the
/// .mht itself. The archive's HTML carries each action as XML (description, action, time, screenshot name) and the
/// screenshots as JPEG parts. Everything in the file is untrusted: sizes are limited and text is cleaned.
/// </summary>
public static class OldRecorderImport
{
    public const long MaxArchiveBytes = 512L * 1024 * 1024;
    public const int MaxSteps = 20_000;
    private static readonly TimeSpan Limit = PatternTime.Span;

    public sealed record Result(RecordingSession Session, IReadOnlyDictionary<int, byte[]> Images);

    public static bool CanRead(string path) =>
        path.EndsWith(".mht", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mhtml", StringComparison.OrdinalIgnoreCase)
        || (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && ZipHasMht(path));

    private static bool ZipHasMht(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Any(e => e.FullName.EndsWith(".mht", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return false; }
    }

    public static Result Read(string path)
    {
        string mht;
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".mht", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException(T("This ZIP file does not contain a recording."));
            using var s = entry.Open();
            mht = ReadLatin1(s, entry.Length);
        }
        else
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            mht = ReadLatin1(s, s.Length);
        }
        try { return Parse(mht); }
        catch (RegexMatchTimeoutException ex) { throw new InvalidDataException(T("This file is not a recording from the step recorder."), ex); }
    }

    /// <summary>
    /// Reads at most <paramref name="claimed"/> bytes as text (one character per byte). The size a ZIP gives is only
    /// a claim: a small file that unpacks to far more is refused once it passes it, never read whole.
    /// </summary>
    internal static string ReadLatin1(Stream stream, long claimed)
    {
        if (claimed > MaxArchiveBytes || claimed < 0) throw new InvalidDataException(T("The recording is too large."));
        var bytes = new byte[claimed];
        int read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (stream.ReadByte() >= 0) throw new InvalidDataException(T("The recording is damaged: it holds more than its archive says."));
        return Encoding.Latin1.GetString(bytes, 0, read);
    }

    /// <summary>Parses the MIME archive text (read as Latin-1 so bytes survive until each part is decoded).</summary>
    public static Result Parse(string mht)
    {
        var boundary = Regex.Match(mht, @"boundary=""?([^""\r\n;]+)""?", RegexOptions.IgnoreCase, Limit);
        if (!boundary.Success) throw new InvalidDataException(T("This file is not a recording from the step recorder."));
        var marker = "--" + boundary.Groups[1].Value;
        string? html = null;
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        // Each part is looked at where it is in the text, one at a time: no copy of the whole archive is made
        // (a large recording was held three times over before).
        for (int from = 0; from <= mht.Length;)
        {
            int next = mht.IndexOf(marker, from, StringComparison.Ordinal);
            var part = mht.AsSpan(from, (next < 0 ? mht.Length : next) - from);
            from = next < 0 ? mht.Length + 1 : next + marker.Length;
            int split = part.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int sepLen = 4;
            if (split < 0) { split = part.IndexOf("\n\n", StringComparison.Ordinal); sepLen = 2; }
            if (split < 0) continue;
            var headers = part[..split].ToString();
            var content = part[(split + sepLen)..];
            string Header(string name) => Regex.Match(headers, @"^" + name + @":\s*(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline, Limit).Groups[1].Value;
            var type = Header("Content-Type");
            var encoding = Header("Content-Transfer-Encoding").ToLowerInvariant();
            var location = Header("Content-Location");
            byte[] bytes = encoding switch
            {
                "base64" => Base64(content),
                "quoted-printable" => QuotedPrintable(content),
                _ => Latin1Bytes(content),
            };
            if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) && html is null)
            {
                var charset = Regex.Match(type, @"charset=""?([\w-]+)", RegexOptions.IgnoreCase, Limit).Groups[1].Value;
                Encoding enc;
                try { enc = charset.Length > 0 ? Encoding.GetEncoding(charset) : Encoding.UTF8; }
                catch (ArgumentException) { enc = Encoding.UTF8; }
                html = enc.GetString(bytes);
            }
            else if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && location.Length > 0 && bytes.Length > 8)
            {
                images[Path.GetFileName(location.Replace('\\', '/'))] = bytes;
            }
        }
        if (html is null) throw new InvalidDataException(T("This file is not a recording from the step recorder."));
        return Build(html, images);
    }

    private static Result Build(string html, IReadOnlyDictionary<string, byte[]> images)
    {
        var actions = Regex.Matches(html, @"<EachAction\b([^>]*)>(.*?)</EachAction>", RegexOptions.Singleline | RegexOptions.IgnoreCase, Limit);
        if (actions.Count == 0) throw new InvalidDataException(T("No steps were found in this recording."));
        var session = new RecordingSession { Id = Guid.NewGuid(), IsSaved = false };
        var stepImages = new Dictionary<int, byte[]>();
        DateTimeOffset? first = null;
        foreach (Match m in actions)
        {
            if (session.Steps.Count >= MaxSteps) break;
            string Attr(string name) => Decode(Regex.Match(m.Groups[1].Value, name + @"=""([^""]*)""", RegexOptions.IgnoreCase, Limit).Groups[1].Value);
            string Child(string name) => Decode(Regex.Match(m.Groups[2].Value, "<" + name + @"\b[^>]*>(.*?)</" + name + ">", RegexOptions.Singleline | RegexOptions.IgnoreCase, Limit).Groups[1].Value);
            var description = UntrustedText.SingleLine(Child("Description"), 500) ?? "";
            var action = Child("Action");
            var step = new RecordedStep
            {
                Number = session.Steps.Count + 1,
                Action = KindOf(action, description),
                Description = description.Length > 0 ? description : "User action",
                DescriptionEdited = description.Length > 0,
                ApplicationName = UntrustedText.SingleLine(Child("FileDescription"), 100) ?? UntrustedText.SingleLine(Child("FileName"), 100),
                ProcessName = UntrustedText.SingleLine(Child("FileName"), 100),
                ProgramVersion = UntrustedText.SingleLine(Child("FileVersion"), 60),
                ScreenshotStatus = ScreenshotStatus.Disabled,
            };
            if (DateTimeOffset.TryParse(Attr("Time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time))
            {
                first ??= time;
                step.Timestamp = time;
                step.Elapsed = time - first.Value;
                if (step.Elapsed < TimeSpan.Zero) step.Elapsed = TimeSpan.Zero;
            }
            if (Regex.Match(Child("CursorCoordsXY"), @"(-?\d+)\s*,\s*(-?\d+)", RegexOptions.None, Limit) is { Success: true } xy)
                step.Pointer = new PixelPoint(int.Parse(xy.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(xy.Groups[2].Value, CultureInfo.InvariantCulture));
            if (Regex.Match(Child("ScreenCoordsXYWH"), @"(-?\d+)\s*,\s*(-?\d+)\s*,\s*(\d+)\s*,\s*(\d+)", RegexOptions.None, Limit) is { Success: true } r)
                step.ScreenshotBounds = new PixelRect(int.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(r.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(r.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(r.Groups[4].Value, CultureInfo.InvariantCulture));
            if (step.Action == ActionKind.Comment) step.Comment = UntrustedText.Multiline(Child("Comment")) is { Length: > 0 } c ? c : null;
            var imageName = Path.GetFileName(Child("ScreenshotFileName").Replace('\\', '/'));
            if (imageName.Length > 0 && images.TryGetValue(imageName, out var jpeg) && jpeg.Length <= ProjectFile.MaxImageBytes)
                stepImages[step.Number] = jpeg;
            else if (imageName.Length > 0)
            {
                step.ScreenshotStatus = ScreenshotStatus.Failed;
                step.ScreenshotNote = "the screenshot was missing from the imported file";
            }
            session.Steps.Add(step);
        }
        session.StartedAt = first ?? DateTimeOffset.Now;
        session.EndedAt = session.Steps.Count > 0 && session.Steps[^1].Timestamp != default ? session.Steps[^1].Timestamp : null;
        session.Title = "Imported recording";
        session.OperatingSystem = UntrustedText.SingleLine(Regex.Match(html, @"<OSVersion>(.*?)</OSVersion>", RegexOptions.Singleline | RegexOptions.IgnoreCase, Limit).Groups[1].Value);
        return new Result(session, stepImages);
    }

    private static ActionKind KindOf(string action, string description)
    {
        var a = (action + " " + description).ToLowerInvariant();
        return a.Contains("comment") ? ActionKind.Comment
            : a.Contains("double") ? ActionKind.DoubleClick
            : a.Contains("right") ? ActionKind.RightClick
            : a.Contains("drag") ? ActionKind.Drag
            : a.Contains("wheel") || a.Contains("scroll") ? ActionKind.MouseWheel
            : a.Contains("keyboard") || a.Contains("key") ? ActionKind.KeyPress
            : ActionKind.LeftClick;
    }

    private static string Decode(string xml) =>
        System.Net.WebUtility.HtmlDecode(Regex.Replace(xml, @"<!\[CDATA\[(.*?)\]\]>", "$1", RegexOptions.Singleline, Limit)).Trim();

    private static byte[] Latin1Bytes(ReadOnlySpan<char> text)
    {
        var bytes = new byte[text.Length];
        Encoding.Latin1.GetBytes(text, bytes);
        return bytes;
    }

    private static byte[] Base64(ReadOnlySpan<char> text)
    {
        // Only base64 characters are kept (line breaks and spaces go); ASCII only, as letters from other
        // alphabets are not part of it.
        var clean = new char[text.Length];
        int n = 0;
        foreach (char c in text) if (char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=') clean[n++] = c;
        var bytes = new byte[n / 4 * 3 + 3];
        return Convert.TryFromBase64Chars(clean.AsSpan(0, n), bytes, out int written) ? bytes[..written] : Array.Empty<byte>();
    }

    private static byte[] QuotedPrintable(ReadOnlySpan<char> text)
    {
        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '=')
            {
                // A soft line break ("=" at a line's end) joins lines, also on the very last line.
                if (i + 2 < text.Length && text[i + 1] == '\r' && text[i + 2] == '\n') { i += 2; continue; }
                if (i + 1 < text.Length && text[i + 1] == '\n') { i += 1; continue; }
                if (i + 2 < text.Length && byte.TryParse(text.Slice(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) { bytes.Add(b); i += 2; continue; }
            }
            bytes.Add((byte)c);
        }
        return bytes.ToArray();
    }
}
