using System.Buffers.Binary;

namespace ClickTrail.Export;

/// <summary>What kind of picture a screenshot file is (PNG, JPEG or WebP), told from its first bytes, not its name.</summary>
public static class ExportImages
{
    /// <summary>The quality used when the user turns JPEG on without choosing one.</summary>
    public const int DefaultJpegQuality = 85;

    public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    public static bool IsJpeg(string path) => Extension(path) == ".jpg";

    public static bool IsWebP(ReadOnlySpan<byte> data) => data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8);

    /// <summary>".jpg" for a JPEG file, ".webp" for a WebP file, otherwise ".png".</summary>
    public static string Extension(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[12];
            head = head[..fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
            return IsJpeg(head) ? ".jpg" : IsWebP(head) ? ".webp" : ".png";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ".png";
        }
    }

    public static string MimeType(string path) => Extension(path) switch { ".jpg" => "image/jpeg", ".webp" => "image/webp", _ => "image/png" };

    /// <summary>Whether a file's name says that it is a picture that is already packed.</summary>
    internal static bool IsPacked(string name) => Path.GetExtension(name) is ".png" or ".jpg" or ".webp";

    /// <summary>Width and height of a PNG (IHDR), a JPEG (start-of-frame marker) or a lossless WebP.</summary>
    /// <exception cref="InvalidDataException">The data is no picture of these kinds that can be read.</exception>
    public static (int Width, int Height) Size(ReadOnlySpan<byte> data)
    {
        if (IsJpeg(data))
        {
            var (w, h, _) = JpegFrame(data);
            return (w, h);
        }
        if (IsWebP(data))
        {
            if (data.Length < 25 || !data[12..16].SequenceEqual("VP8L"u8) || data[20] != 0x2F) throw new InvalidDataException("The WebP image has no readable size.");
            uint both = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
            return ((int)(both & 0x3FFF) + 1, (int)(both >> 14 & 0x3FFF) + 1);
        }
        if (data.Length < 24 || data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
            throw new InvalidDataException("The screenshot is neither a PNG nor a JPEG image.");
        return ((int)BinaryPrimitives.ReadUInt32BigEndian(data[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(data[20..]));
    }

    /// <summary>Width, height and number of colour components (1 grey, 3 colour, 4 CMYK) from a JPEG's frame header.</summary>
    /// <exception cref="InvalidDataException">No frame header was found.</exception>
    public static (int Width, int Height, int Components) JpegFrame(ReadOnlySpan<byte> jpeg)
    {
        int pos = 2;
        while (pos + 4 <= jpeg.Length)
        {
            if (jpeg[pos] != 0xFF) throw new InvalidDataException("The JPEG image is damaged.");
            byte marker = jpeg[pos + 1];
            if (marker == 0xFF) { pos++; continue; }                       // fill byte
            if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) { pos += 2; continue; } // no length
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(pos + 2)..]);
            if (length < 2 || pos + 2 + length > jpeg.Length) break;
            // Start-of-frame markers: C0–CF except C4 (Huffman tables), C8 (reserved) and CC (arithmetic tables).
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (length < 8) break;
                int height = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(pos + 5)..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(pos + 7)..]);
                int components = jpeg[pos + 9];
                if (width == 0 || height == 0 || components is not (1 or 3 or 4)) break;
                return (width, height, components);
            }
            if (marker == 0xDA) break; // start of scan without a frame header
            pos += 2 + length;
        }
        throw new InvalidDataException("The JPEG image has no readable size.");
    }
}
