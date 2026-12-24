using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>
/// The fonts installed with Windows that PDFs embed for text beyond the Western European character set: the user
/// interface font first, then fonts for symbols, Indic, East Asian, African and other scripts. Only fonts that exist
/// and allow embedding are used. Lines with letters that join, change or run from right to left are shaped by the text engine of the
/// system, which also finds the font for each script.
/// </summary>
public sealed class SystemPdfFonts : IPdfFontProvider
{
    private static readonly string[][] Files =
    {
        new[] { "segoeui.ttf", "seguisym.ttf", "Nirmala.ttf", "Nirmala.ttc", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf", "taile.ttf", "himalaya.ttf", "mmrtext.ttf", "javatext.ttf", "phagspa.ttf", "monbaiti.ttf", "msyi.ttf", "ntailu.ttf", "segoeuihis.ttf" },
        new[] { "segoeuib.ttf", "seguisym.ttf", "NirmalaB.ttf", "Nirmala.ttc", "msyhbd.ttc", "YuGothB.ttc", "malgunbd.ttf", "ebrimabd.ttf", "taileb.ttf" },
        new[] { "segoeuii.ttf", "seguisym.ttf", "Nirmala.ttf", "Nirmala.ttc", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf" },
        // Code: a fixed-width face first, then the others for what it lacks (the rupee sign, Indic and East Asian text).
        new[] { "CascadiaMono.ttf", "consola.ttf", "cour.ttf", "segoeui.ttf", "seguisym.ttf", "Nirmala.ttf", "Nirmala.ttc", "msyh.ttc" },
        // Serif: regular, bold and italic, and the others for what they lack.
        new[] { "times.ttf", "segoeui.ttf", "seguisym.ttf", "Nirmala.ttf", "Nirmala.ttc", "simsun.ttc", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf" },
        new[] { "timesbd.ttf", "segoeuib.ttf", "seguisym.ttf", "NirmalaB.ttf", "Nirmala.ttc", "msyhbd.ttc", "YuGothB.ttc", "malgunbd.ttf", "ebrimabd.ttf" },
        new[] { "timesi.ttf", "segoeuii.ttf", "seguisym.ttf", "Nirmala.ttf", "Nirmala.ttc", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf" },
    };

    private readonly Lazy<IReadOnlyList<PdfFontFace>>[] _faces;

    public SystemPdfFonts() : this(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)) { }

    public SystemPdfFonts(string fontsFolder)
    {
        _faces = Files.Select(list => new Lazy<IReadOnlyList<PdfFontFace>>(() => Load(fontsFolder, list))).ToArray();
    }

    public IReadOnlyList<PdfFontFace> Faces(int style) => _faces[Math.Clamp(style, 0, _faces.Length - 1)].Value;

    private static readonly Lazy<Typeface[]> Typefaces = new(() =>
    {
        Typeface Of(string family, bool bold = false, bool italic = false) =>
            new(new FontFamily(family), italic ? FontStyles.Italic : FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        const string plain = "Segoe UI", serif = "Times New Roman";
        return new[] { Of(plain), Of(plain, bold: true), Of(plain, italic: true), Of("Cascadia Mono, Consolas, Courier New"), Of(serif), Of(serif, bold: true), Of(serif, italic: true) };
    });

    /// <summary>The fonts the text engine chose, each once: their glyphs are gathered over the whole document.</summary>
    private readonly ConcurrentDictionary<string, Face> _chosen = new(StringComparer.OrdinalIgnoreCase);

    public ShapedLine? Shape(string line, int style, bool rightToLeft)
    {
        var parts = Parts(line, rightToLeft);
        if (parts.Count == 1) return ShapeOne(parts[0].Text, style, parts[0].RightToLeft);
        // The first part stands on the right, the next ones to the left of it.
        var shaped = parts.Select(p => ShapeOne(p.Text, style, p.RightToLeft)).ToList();
        if (shaped.Any(s => s is null)) return null;
        double from = 0;
        var clusters = new List<GlyphCluster>();
        foreach (var part in Enumerable.Reverse(shaped))
        {
            foreach (var c in part!.Clusters) clusters.Add(c with { Glyphs = c.Glyphs.Select(g => g with { X = g.X + from }).ToList() });
            from += part.Width;
        }
        return new ShapedLine(clusters, from);
    }

    /// <summary>
    /// The parts of a line from right to left that are kept together as text from left to right (see <see cref="Core.Text.Scripts.Within"/>): the
    /// system's text engine passes over the signs for that. A part can begin on the line before, or go on over the next.
    /// </summary>
    private static List<(string Text, bool RightToLeft)> Parts(string line, bool rightToLeft)
    {
        const char begin = '\u202A', end = '\u202C';
        if (!rightToLeft || line.IndexOfAny([begin, end]) < 0) return [(line, rightToLeft)];
        var parts = new List<(string, bool)>();
        int from = 0;
        bool inside = line.IndexOf(end) is >= 0 and var first && line.IndexOf(begin) is var other && (other < 0 || other > first);
        for (int at = 0; at <= line.Length; at++)
        {
            if (at < line.Length && line[at] is not (begin or end)) continue;
            if (at > from) parts.Add((line[from..at], !inside));
            from = at + 1;
            if (at < line.Length) inside = line[at] == begin;
        }
        return parts.Count > 0 ? parts : [("", rightToLeft)];
    }

    private ShapedLine? ShapeOne(string line, int style, bool rightToLeft)
    {
        try
        {
            const double em = 100;
            // Digits stay as they are written, whatever the country.
            var text = new FormattedText(line, CultureInfo.InvariantCulture, rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                Typefaces.Value[Math.Clamp(style, 0, Typefaces.Value.Length - 1)], em, Brushes.Black, null, TextFormattingMode.Ideal, 1);
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) dc.DrawText(text, new Point(0, 0));
            double width = text.WidthIncludingTrailingWhitespace, start = rightToLeft ? -width : 0;
            var runs = new List<(double Left, List<GlyphCluster> Clusters)>();
            foreach (var run in RunsOf(drawing))
            {
                if (run.GlyphTypeface.EmbeddingRights is FontEmbeddingRight.RestrictedLicense) return null;
                // One file can hold several fonts, told apart by what follows the "#"; comparing addresses would leave that out.
                var at = run.GlyphTypeface.FontUri;
                var face = _chosen.GetOrAdd(at.AbsoluteUri + "|" + run.GlyphTypeface.StyleSimulations, _ => new Face(run.GlyphTypeface, Path.GetFileNameWithoutExtension(at.LocalPath) + at.Fragment));
                runs.Add(ClustersOf(run, face, start, text.Baseline, em));
            }
            return new ShapedLine(runs.OrderBy(r => r.Left).SelectMany(r => r.Clusters).ToList(), width / em);
        }
        catch (Exception ex) when (ex is IOException or FileFormatException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IEnumerable<GlyphRun> RunsOf(DrawingGroup group)
    {
        foreach (var part in group.Children)
        {
            if (part is GlyphRunDrawing { GlyphRun: { GlyphIndices.Count: > 0 } run }) yield return run;
            else if (part is DrawingGroup inner) foreach (var r in RunsOf(inner)) yield return r;
        }
    }

    /// <summary>The letters of a run with their glyphs, from left to right, in em from the start of the line and from its baseline.</summary>
    private static (double Left, List<GlyphCluster> Clusters) ClustersOf(GlyphRun run, Face face, double start, double baseline, double em)
    {
        int count = run.GlyphIndices.Count;
        bool rightToLeft = (run.BidiLevel & 1) == 1;
        double size = run.FontRenderingEmSize, x = run.BaselineOrigin.X - start, up = baseline - run.BaselineOrigin.Y;
        var places = new PlacedGlyph[count];
        for (int i = 0; i < count; i++)
        {
            ushort glyph = run.GlyphIndices[i];
            var offset = run.GlyphOffsets is { Count: > 0 } offsets ? offsets[i] : default;
            double at = rightToLeft ? x - face.Advance(glyph) * size - offset.X : x + offset.X;
            places[i] = new PlacedGlyph(glyph, at / em, (up + offset.Y) / em);
            x += rightToLeft ? -run.AdvanceWidths[i] : run.AdvanceWidths[i];
        }
        var letters = run.Characters is { } characters ? new string(characters.ToArray()) : "";
        var clusters = new List<GlyphCluster>();
        for (int from = 0; from < letters.Length;)
        {
            int glyph = run.ClusterMap is { Count: > 0 } map ? map[from] : from, to = from + 1;
            while (to < letters.Length && (run.ClusterMap is { Count: > 0 } same ? same[to] : to) == glyph) to++;
            int end = to < letters.Length ? run.ClusterMap is { Count: > 0 } next ? next[to] : to : count;
            string text = letters[from..to];
            from = to;
            // Signs that only steer the shaping leave nothing to see.
            if (text.All(c => char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control)) continue;
            clusters.Add(new GlyphCluster(face, places[Math.Min(glyph, count)..Math.Clamp(end, Math.Min(glyph, count), count)], text));
        }
        if (rightToLeft) clusters.Reverse();
        clusters.RemoveAll(c => c.Glyphs.Count == 0);
        return ((rightToLeft ? x : run.BaselineOrigin.X - start) / em, clusters);
    }
    private static IReadOnlyList<PdfFontFace> Load(string folder, IEnumerable<string> names)
    {
        var faces = new List<PdfFontFace>();
        foreach (var name in names)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;
            try
            {
                var typeface = new GlyphTypeface(new Uri(path));
                if (typeface.EmbeddingRights is FontEmbeddingRight.RestrictedLicense) continue;
                faces.Add(new Face(typeface, Path.GetFileNameWithoutExtension(name)));
            }
            catch (Exception ex) when (ex is IOException or FileFormatException or NotSupportedException or UnauthorizedAccessException or ArgumentException) { }
        }
        return faces;
    }

    internal sealed class Face : PdfFontFace
    {
        private readonly GlyphTypeface _font;
        private readonly object _gate = new();

        public Face(GlyphTypeface font, string fileName)
        {
            _font = font;
            var family = font.FamilyNames.Values.FirstOrDefault() ?? fileName;
            Name = new string((family + "-" + fileName).Where(char.IsAsciiLetterOrDigit).ToArray());
        }

        public override string Name { get; }
        public override bool Thickened => _font.StyleSimulations.HasFlag(StyleSimulations.BoldSimulation);
        public override bool Slanted => _font.StyleSimulations.HasFlag(StyleSimulations.ItalicSimulation);
        public override double Ascent => _font.Baseline;
        public override double Descent => _font.Height - _font.Baseline;

        public override ushort? Glyph(int codePoint)
        {
            lock (_gate) return _font.CharacterToGlyphMap.TryGetValue(codePoint, out var g) ? g : null;
        }

        /// <summary>A glyph as a shape, with its baseline at the top edge.</summary>
        internal Geometry Outline(ushort glyph, double size)
        {
            lock (_gate) return _font.GetGlyphOutline(glyph, size, size);
        }

        public override double Advance(ushort glyph)
        {
            lock (_gate) return _font.AdvanceWidths.TryGetValue(glyph, out var w) ? w : 0.5;
        }

        public override byte[] Subset(IReadOnlyCollection<ushort> glyphs)
        {
            lock (_gate)
            {
                try
                {
                    // Keeps glyph numbers, so the PDF can address glyphs directly (CIDToGIDMap /Identity).
                    return _font.ComputeSubset(glyphs.ToList());
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or FileFormatException)
                {
                    using var stream = _font.GetFontStream();
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }
    }
}
