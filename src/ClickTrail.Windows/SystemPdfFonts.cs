using System.Windows.Media;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>
/// The fonts installed with Windows that PDFs embed for text beyond the Western European character set: the user
/// interface font first, then fonts for symbols, Indic, East Asian, African and other scripts. Only fonts that exist
/// and allow embedding are used.
/// </summary>
public sealed class SystemPdfFonts : IPdfFontProvider
{
    private static readonly string[][] Files =
    {
        new[] { "segoeui.ttf", "seguisym.ttf", "Nirmala.ttf", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf", "taile.ttf", "himalaya.ttf", "mmrtext.ttf", "javatext.ttf", "phagspa.ttf", "monbaiti.ttf", "msyi.ttf", "ntailu.ttf", "segoeuihis.ttf" },
        new[] { "segoeuib.ttf", "seguisym.ttf", "NirmalaB.ttf", "msyhbd.ttc", "YuGothB.ttc", "malgunbd.ttf", "ebrimabd.ttf", "taileb.ttf" },
        new[] { "segoeuii.ttf", "seguisym.ttf", "Nirmala.ttf", "msyh.ttc", "YuGothR.ttc", "malgun.ttf", "ebrima.ttf" },
        // Code: a fixed-width face first, then the others for what it lacks (the rupee sign, Indic and East Asian text).
        new[] { "CascadiaMono.ttf", "consola.ttf", "cour.ttf", "segoeui.ttf", "seguisym.ttf", "Nirmala.ttf", "msyh.ttc" },
    };

    private readonly Lazy<IReadOnlyList<PdfFontFace>>[] _faces;

    public SystemPdfFonts() : this(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)) { }

    public SystemPdfFonts(string fontsFolder)
    {
        _faces = Files.Select(list => new Lazy<IReadOnlyList<PdfFontFace>>(() => Load(fontsFolder, list))).ToArray();
    }

    public IReadOnlyList<PdfFontFace> Faces(int style) => _faces[Math.Clamp(style, 0, 3)].Value;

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

    private sealed class Face : PdfFontFace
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
        public override double Ascent => _font.Baseline;
        public override double Descent => _font.Height - _font.Baseline;

        public override ushort? Glyph(int codePoint)
        {
            lock (_gate) return _font.CharacterToGlyphMap.TryGetValue(codePoint, out var g) ? g : null;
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
