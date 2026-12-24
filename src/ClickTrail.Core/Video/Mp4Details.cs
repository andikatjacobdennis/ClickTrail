using System.Buffers.Binary;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>What a video says about itself inside its MP4 file: its title, description, key words, chapters and cover picture.</summary>
public sealed class Mp4Info
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Keywords { get; init; }
    /// <summary>Each chapter's start (seconds) and name.</summary>
    public IReadOnlyList<(double Start, string Title)>? Chapters { get; init; }
    /// <summary>The cover picture: PNG or JPEG bytes.</summary>
    public byte[]? Cover { get; init; }
    /// <summary>What made the file.</summary>
    public string? Tool { get; init; }
}

/// <summary>
/// Writes a video's details into its MP4 file, where players, file browsers and video sites read them: the title,
/// description and key words as the usual tags, the chapters as a chapter list, and the cover picture. Writing again
/// replaces the details written before. Small files are rewritten through a copy; large ones are changed in place
/// (the new movie header goes after the file's end, then the old one becomes free space), so a file cut short is put
/// back as it was and still plays.
/// </summary>
public static class Mp4Details
{
    /// <summary>The most chapters and the longest chapter name the chapter list holds.</summary>
    public const int ChaptersMost = 255, ChapterNameMost = 255;

    /// <summary>The short description tag holds this many characters; the full description goes in the long one.</summary>
    public const int ShortDescriptionMost = 255;

    // Data types of tag values: text (UTF-8), a JPEG picture, a PNG picture.
    private const uint Utf8 = 1, Jpeg = 13, Png = 14;

    public static void Write(string path, Mp4Info info)
    {
        long length = new FileInfo(path).Length;
        var (moovAt, moovSize) = Mp4Captions.FindMoov(path, length);
        var moov = new byte[moovSize];
        using (var fs = File.OpenRead(path))
        {
            fs.Position = moovAt;
            fs.ReadExactly(moov);
        }
        if (BinaryPrimitives.ReadUInt32BigEndian(moov) != moovSize) throw new InvalidDataException("The movie header is too large to change.");

        // The movie header's boxes, with the user data (where details live) rebuilt: what other programs put there is
        // kept, the tags and chapter list are replaced.
        var body = new MemoryStream();
        var keep = new MemoryStream();
        for (int at = 8; at < moov.Length;)
        {
            var (size, type) = Mp4Captions.Header(moov, at, moov.Length);
            if (type == "udta")
            {
                for (int inner = at + 8; inner < at + size;)
                {
                    var (s, t) = Mp4Captions.Header(moov, inner, at + size);
                    if (t is not ("meta" or "chpl")) keep.Write(moov, inner, s);
                    inner += s;
                }
            }
            else body.Write(moov, at, size);
            at += size;
        }
        var udta = new Mp4Captions.Writer();
        var kept = keep.ToArray();
        var details = new Mp4Captions.Writer();
        if (kept.Length > 0) details.Bytes(kept);
        if (info.Chapters is { Count: > 0 } chapters) details.Box("chpl", ChapterList(chapters));
        details.Box("meta", Meta(info));
        udta.Box("udta", details);
        var udtaBytes = udta.ToArray();

        long newSize = 8 + body.Length + udtaBytes.Length;
        if (newSize > int.MaxValue / 2) throw new InvalidDataException("The movie header is too large to change.");
        var updated = new byte[newSize];
        moov.AsSpan(0, 8).CopyTo(updated);
        BinaryPrimitives.WriteUInt32BigEndian(updated, (uint)newSize);
        body.ToArray().CopyTo(updated, 8);
        udtaBytes.CopyTo(updated, 8 + (int)body.Length);

        if (length > Mp4Captions.RewriteUpTo)
        {
            InPlace(path, length, moovAt, updated);
            return;
        }
        // Rewritten: everything after the header moves by the change in its size.
        int delta = (int)(newSize - moovSize);
        Mp4Captions.ShiftChunkOffsets(updated, 8, updated.Length, moovAt, delta);
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "." + Path.GetFileName(path) + ".details-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var src = File.OpenRead(path))
            using (var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Mp4Captions.Copy(src, dst, 0, moovAt);
                dst.Write(updated);
                Mp4Captions.Copy(src, dst, moovAt + moovSize, length - moovAt - moovSize);
                dst.Flush(flushToDisk: true);
            }
            Storage.ResilientIO.Run(() => File.Move(temp, path, overwrite: true), Storage.ResilientIO.PatientAttempts);
        }
        catch
        {
            Storage.ResilientIO.TryDelete(temp);
            throw;
        }
    }

    private static void InPlace(string path, long length, long moovAt, byte[] moov)
    {
        using var fs = Storage.ResilientIO.Run(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None), Storage.ResilientIO.PatientAttempts);
        try
        {
            fs.Position = length;
            fs.Write(moov);
            fs.Flush(flushToDisk: true);
        }
        catch
        {
            try { fs.SetLength(length); } catch (IOException) { }
            throw;
        }
        fs.Position = moovAt + 4;
        fs.Write("free"u8);
        fs.Flush(flushToDisk: true);
    }

    /// <summary>The chapter list: each chapter's start (in 100-nanosecond units) and name.</summary>
    private static Mp4Captions.Writer ChapterList(IReadOnlyList<(double Start, string Title)> chapters)
    {
        var w = new Mp4Captions.Writer().Full(1, 0).U32(0);
        var list = chapters.Take(ChaptersMost).ToList();
        w.U8((byte)list.Count);
        foreach (var (start, title) in list)
        {
            var name = Cut(Encoding.UTF8.GetBytes(title.Trim()), ChapterNameMost);
            w.U64((ulong)Math.Max(0, Math.Round(start * 10_000_000))).U8((byte)name.Length).Bytes(name);
        }
        return w;
    }

    private static Mp4Captions.Writer Meta(Mp4Info info)
    {
        var tags = new Mp4Captions.Writer();
        void Text(string type, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            tags.Box(type, new Mp4Captions.Writer().Box("data", new Mp4Captions.Writer().U32(Utf8).U32(0).Bytes(Encoding.UTF8.GetBytes(value.Trim()))));
        }
        Text("\u00A9nam", info.Title);
        if (info.Description is { Length: > 0 } d)
        {
            Text("desc", Shorter(d.Trim(), ShortDescriptionMost));
            Text("ldes", d);
        }
        if (info.Keywords is { Count: > 0 } k) Text("keyw", string.Join(", ", k.Select(x => x.Trim()).Where(x => x.Length > 0)));
        Text("\u00A9too", info.Tool);
        if (info.Cover is { Length: > 8 } cover)
            tags.Box("covr", new Mp4Captions.Writer().Box("data", new Mp4Captions.Writer().U32(IsPng(cover) ? Png : Jpeg).U32(0).Bytes(cover)));
        // The handler that says the tags are the usual kind; then the tags.
        var hdlr = new Mp4Captions.Writer().Full(0, 0).U32(0).Ascii("mdir").Ascii("appl").U32(0).U32(0).U8(0);
        return new Mp4Captions.Writer().Full(0, 0).Box("hdlr", hdlr).Box("ilst", tags);
    }

    /// <summary>The details written in the MP4 at <paramref name="path"/> (what <see cref="Write"/> writes).</summary>
    public static Mp4Info Read(string path)
    {
        long length = new FileInfo(path).Length;
        var (moovAt, moovSize) = Mp4Captions.FindMoov(path, length);
        var moov = new byte[moovSize];
        using (var fs = File.OpenRead(path))
        {
            fs.Position = moovAt;
            fs.ReadExactly(moov);
        }
        string? title = null, desc = null, ldes = null, tool = null;
        List<string>? keywords = null;
        List<(double, string)>? chapters = null;
        byte[]? cover = null;
        foreach (var (uType, uAt, uSize) in Children(moov, 8, moov.Length))
        {
            if (uType != "udta") continue;
            foreach (var (type, at, size) in Children(moov, uAt + 8, uAt + uSize))
            {
                if (type == "chpl")
                {
                    int p = at + 8 + (moov[at + 8] == 1 ? 8 : 4);
                    int count = moov[p++];
                    chapters = new List<(double, string)>();
                    for (int i = 0; i < count && p + 9 <= at + size; i++)
                    {
                        double start = BinaryPrimitives.ReadUInt64BigEndian(moov.AsSpan(p)) / 10_000_000.0;
                        int n = moov[p + 8];
                        chapters.Add((start, Encoding.UTF8.GetString(moov, p + 9, n)));
                        p += 9 + n;
                    }
                }
                if (type != "meta") continue;
                foreach (var (mType, mAt, mSize) in Children(moov, at + 12, at + size))
                {
                    if (mType != "ilst") continue;
                    foreach (var (tag, tAt, tSize) in Children(moov, mAt + 8, mAt + mSize))
                    {
                        foreach (var (dType, dAt, dSize) in Children(moov, tAt + 8, tAt + tSize))
                        {
                            if (dType != "data") continue;
                            var value = moov.AsSpan(dAt + 16, dSize - 16);
                            string text = Encoding.UTF8.GetString(value);
                            switch (tag)
                            {
                                case "\u00A9nam": title = text; break;
                                case "desc": desc = text; break;
                                case "ldes": ldes = text; break;
                                case "\u00A9too": tool = text; break;
                                case "keyw": keywords = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList(); break;
                                case "covr": cover = value.ToArray(); break;
                            }
                        }
                    }
                }
            }
        }
        return new Mp4Info { Title = title, Description = ldes ?? desc, Keywords = keywords, Chapters = chapters, Cover = cover, Tool = tool };
    }

    /// <summary>The boxes directly inside [start, end), with their types read as written (a © is kept).</summary>
    private static IEnumerable<(string Type, int At, int Size)> Children(byte[] b, int start, int end)
    {
        var found = new List<(string, int, int)>();
        for (int at = start; at + 8 <= end;)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
            if (size < 8 || at + size > end) break;
            found.Add((Encoding.Latin1.GetString(b, at + 4, 4), at, (int)size));
            at += (int)size;
        }
        return found;
    }

    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';

    private static byte[] Cut(byte[] utf8, int most)
    {
        if (utf8.Length <= most) return utf8;
        int n = most;
        while (n > 0 && (utf8[n] & 0xC0) == 0x80) n--; // not in the middle of a letter
        return utf8[..n];
    }

    private static string Shorter(string text, int most)
    {
        if (text.Length <= most) return text;
        int cut = text.LastIndexOf(' ', most - 1);
        return text[..(cut > most / 2 ? cut : most - 1)].TrimEnd() + "…";
    }
}
