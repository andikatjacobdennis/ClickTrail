using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Xml;

namespace ClickTrail.Core.Video;

/// <summary>How the narration's captions look in the picture.</summary>
public enum CaptionPreset
{
    /// <summary>Light text on a dark rounded box (the usual look).</summary>
    Box,
    /// <summary>White text with a dark outline and no box: the picture shows through.</summary>
    Outline,
    /// <summary>White text with a soft dark shadow and no box.</summary>
    Shadow,
    /// <summary>Each line on its own band of colour, as if marked with a highlighter.</summary>
    Highlight,
    /// <summary>Large outlined capitals, as short vertical videos often have.</summary>
    Bold,
}

/// <summary>Where the narration's captions sit in a scene.</summary>
public enum CaptionPlace
{
    Bottom,
    Top,
    /// <summary>At the bottom, unless they would cover what the scene points at there (a box, a click, a call-out): then at the top.</summary>
    Auto,
}

/// <summary>The look of the narration's captions. Left out, captions are light text on a dark box.</summary>
public sealed class CaptionLook
{
    public CaptionPreset Preset { get; set; } = CaptionPreset.Box;
    /// <summary>The text's colour (light cream unless given).</summary>
    public string? Color { get; set; }
    /// <summary>The colour of the word being said, and of the bands in the highlight look (the accent colour unless given).</summary>
    public string? Highlight { get; set; }
    /// <summary>The box's colour in the box look (a dark, slightly see-through grey unless given).</summary>
    public string? Background { get; set; }
    /// <summary>All capitals; the bold look uses them unless this says otherwise.</summary>
    public bool? Capitals { get; set; }
    /// <summary>How large the captions are (1 = the usual size; 0.7 to 1.6).</summary>
    public double Size { get; set; } = 1;

    [JsonIgnore] public bool AllCapitals => Capitals ?? Preset == CaptionPreset.Bold;
    /// <summary>The size with the bold look's own lift.</summary>
    [JsonIgnore] public double Scale => Math.Clamp(Size, 0.7, 1.6) * (Preset == CaptionPreset.Bold ? 1.15 : 1);
}

/// <summary>One of the voices in a video with more than one: its name (shown in the captions) and how it speaks.</summary>
public sealed class SpeakerLayer
{
    public string Name { get; set; } = "";
    /// <summary>The voice that reads this speaker's scenes (from list_voices); null for the video's voice.</summary>
    public string? Voice { get; set; }
    /// <summary>This speaker's pace (1 = natural); null for the video's.</summary>
    public double? Pace { get; set; }
    /// <summary>The colour of the speaker's name in the captions (the accent colour unless given).</summary>
    public string? Color { get; set; }
}

/// <summary>
/// A language the narration is also spoken in, as an extra sound track: each scene's "translations" give the words,
/// and a voice on this computer that speaks the language reads them.
/// </summary>
public sealed class LanguageLayer
{
    /// <summary>The language ("fr", "es", "pt-BR", …).</summary>
    public string Code { get; set; } = "";
    /// <summary>The track's name as players list it (the language's own name unless given).</summary>
    public string? Name { get; set; }
    /// <summary>The voice that reads it; null to choose one on this computer that speaks the language.</summary>
    public string? Voice { get; set; }
    /// <summary>How fast it is read (1 = natural).</summary>
    public double? Pace { get; set; }
    /// <summary>The video's title in this language, for video sites that show viewers their own.</summary>
    public string? Title { get; set; }
    /// <summary>Its description in this language.</summary>
    public string? Description { get; set; }
    /// <summary>The names of its chapters in this language: each chapter's own name with the one to write instead.</summary>
    public Dictionary<string, string>? Chapters { get; set; }
    /// <summary>ClickTrail's own words in this language ("Chapters", "Links"), as in the video's "phrases".</summary>
    public Dictionary<string, string>? Phrases { get; set; }

    /// <summary>Whether it has a title, a description or chapters of its own.</summary>
    [JsonIgnore]
    public bool HasDetails => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Description) || Chapters is { Count: > 0 };

    /// <summary>The language's own name, first letter capital ("Français"); the code when it is not known.</summary>
    [JsonIgnore]
    public string DisplayName => Name is { Length: > 0 } n ? n : LanguageCodes.NativeName(Code);
}

/// <summary>Language codes and names.</summary>
public static class LanguageCodes
{
    /// <summary>The culture for a code; null when it is not a language this computer knows.</summary>
    public static CultureInfo? Culture(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 20) return null;
        try
        {
            var c = CultureInfo.GetCultureInfo(code.Trim());
            return c.ThreeLetterISOLanguageName is { Length: 3 } three && three != "ivl" ? c : null;
        }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>The three-letter code MP4 files keep ("fra" for "fr"); "und" when not known.</summary>
    public static string ThreeLetters(string? code) =>
        Culture(code)?.ThreeLetterISOLanguageName is { Length: 3 } three && three.All(char.IsAsciiLetterLower) ? three : "und";

    /// <summary>The language's name in itself, first letter capital ("Français", "Español").</summary>
    public static string NativeName(string code)
    {
        var c = Culture(code);
        if (c is null) return code;
        var name = (c.IsNeutralCulture ? c : c.Parent).NativeName;
        if (string.IsNullOrEmpty(name)) name = c.NativeName;
        return name.Length > 0 ? char.ToUpper(name[0], c) + name[1..] : code;
    }

    /// <summary>Whether two codes name the same language ("fr" and "fr-FR").</summary>
    public static bool Same(string? a, string? b) =>
        Culture(a) is { } x && Culture(b) is { } y && x.TwoLetterISOLanguageName == y.TwoLetterISOLanguageName;
}

/// <summary>Emoji in narration: shown in the captions, never read aloud.</summary>
public static class EmojiText
{
    /// <summary>
    /// Pictures that are emoji (faces, objects, symbols such as ✅ and ⭐). Arrows, ©, ® and ™ are left as text:
    /// they are used in ordinary writing ("File → Save").
    /// </summary>
    public static bool IsEmoji(Rune r) => r.Value is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF
        or >= 0x2300 and <= 0x23FF or >= 0x2B00 and <= 0x2BFF or 0x3030 or 0x303D or 0x3297 or 0x3299;

    /// <summary>Marks that join or change an emoji: the joiner, the picture and text selectors, skin tones, tags and the keycap.</summary>
    public static bool IsJoiner(Rune r) => r.Value is 0x200D or 0xFE0F or 0xFE0E or 0x20E3 or >= 0x1F3FB and <= 0x1F3FF or >= 0xE0020 and <= 0xE007F;

    public static bool HasEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var r in text.EnumerateRunes()) if (IsEmoji(r)) return true;
        return false;
    }

    /// <summary>A word made only of emoji (and the marks that go with them).</summary>
    public static bool IsEmojiWord(string word)
    {
        bool any = false;
        foreach (var r in word.EnumerateRunes())
        {
            if (IsEmoji(r)) any = true;
            else if (!IsJoiner(r) && !Rune.IsPunctuation(r)) return false;
        }
        return any;
    }

    /// <summary>The text without its emoji, for the voice: "Save it 💾 now" → "Save it now".</summary>
    public static string Strip(string text)
    {
        if (!HasEmoji(text)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
            if (!IsEmoji(r) && !IsJoiner(r)) sb.Append(r.ToString());
        var t = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"[ \t]{2,}", " ");
        return System.Text.RegularExpressions.Regex.Replace(t, @"[ \t]+([.,!?;:])", "$1").Trim();
    }
}

/// <summary>A caption: when it shows, its text, who says it, whether it sits at the top, and whether it is a sound.</summary>
public sealed record CaptionCue(double Start, double End, string Text, string? Speaker = null, bool Top = false, bool Sound = false, int Scene = -1);

/// <summary>
/// The narration as captions, and the caption files made from them: SubRip (.srt), WebVTT with its look (.vtt), TTML
/// (.ttml) and a plain transcript; sound cues for viewers who cannot hear; and a check of how fast captions go by.
/// </summary>
public static class CaptionFiles
{
    /// <summary>Captions faster than this many characters a second are hard to read in time.</summary>
    public const double MostCharactersPerSecond = 17;
    /// <summary>Captions shorter than this flash by.</summary>
    public const double LeastSeconds = 0.8;

    /// <summary>
    /// When each caption-sized piece of one scene's narration shows (seconds into the scene): following the voice word
    /// by word when its timing (<paramref name="voiced"/>) is known, otherwise each piece for its share of the spoken
    /// time by length.
    /// </summary>
    public static List<(string Text, double Start, double End)> PieceTimes(string? narration, double narrationStart, double spoken,
        IReadOnlyList<(double Start, double End)>? voiced = null, IReadOnlyList<WordTime>? set = null)
    {
        var list = new List<(string, double, double)>();
        if (string.IsNullOrWhiteSpace(narration) || spoken <= 0) return list;
        var pieces = CompositionTimeline.CaptionPieces(VoiceMarks.Words(narration));
        if (voiced is not null || set is { Count: > 0 })
        {
            var words = SpeechTiming.Words(narration, spoken, voiced, set).Select(w => w with { Start = w.Start + narrationStart, End = w.End + narrationStart }).ToList();
            int first = 0;
            for (int p = 0; p < pieces.Count && first < words.Count; p++)
            {
                int count = pieces[p].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                if (count == 0) continue;
                int last = Math.Min(words.Count, first + count) - 1;
                double end = last + 1 < words.Count ? words[last + 1].Start : words[last].End + 0.3;
                list.Add((pieces[p], words[first].Start, Math.Max(end, words[last].End)));
                first = last + 1;
            }
            return list;
        }
        double total = pieces.Sum(p => p.Length + 1.0), at = narrationStart;
        foreach (var p in pieces)
        {
            double length = spoken * (p.Length + 1.0) / total;
            list.Add((p, at, at + length));
            at += length;
        }
        return list;
    }

    /// <summary>
    /// The video's captions: the narration piece by piece (with each scene's speaker and place), and with
    /// <paramref name="soundCues"/> (or the canvas's "soundCues") the sounds that matter, such as music starting or a click.
    /// <paramref name="top"/> says which scenes' captions sit at the top (by default those placed there).
    /// </summary>
    public static IReadOnlyList<CaptionCue> Cues(CompositionTimeline t, IReadOnlyDictionary<int, double>? narrationSeconds = null,
        bool? soundCues = null, Func<int, bool>? top = null)
    {
        var c = t.Composition;
        var list = new List<CaptionCue>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            bool atTop = top?.Invoke(i) ?? (c.Scenes[i].CaptionPlace ?? c.Canvas.CaptionPlace) == CaptionPlace.Top;
            foreach (var (text, start, end) in t.CaptionTimes(i, narrationSeconds))
                list.Add(new CaptionCue(t.Starts[i] + start, t.Starts[i] + end, text, c.Scenes[i].Speaker, atTop, false, i));
        }
        if (soundCues ?? c.Canvas.SoundCues) Merge(list, SoundCues.Find(t, narrationSeconds ?? t.NarrationSeconds));
        return list;
    }

    /// <summary>
    /// Captions for the narration in another language: each scene's words from <paramref name="narration"/>, timed to
    /// that language's voice (<paramref name="spoken"/> seconds, and where its voice is heard when known).
    /// </summary>
    public static IReadOnlyList<CaptionCue> CuesFor(CompositionTimeline t, Func<int, string?> narration, IReadOnlyDictionary<int, double> spoken,
        IReadOnlyDictionary<int, IReadOnlyList<(double Start, double End)>>? voiced = null)
    {
        var c = t.Composition;
        var list = new List<CaptionCue>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (!spoken.TryGetValue(i, out var seconds)) continue;
            bool atTop = (c.Scenes[i].CaptionPlace ?? c.Canvas.CaptionPlace) == CaptionPlace.Top;
            foreach (var (text, start, end) in PieceTimes(narration(i), t.VoiceStart(i), seconds, voiced?.GetValueOrDefault(i)))
                list.Add(new CaptionCue(t.Starts[i] + start, t.Starts[i] + end, text, c.Scenes[i].Speaker, atTop, false, i));
        }
        return list;
    }

    /// <summary>
    /// Sound cues go into the narration caption showing at their moment, on a line of their own above it; between
    /// captions they show by themselves for up to two seconds.
    /// </summary>
    private static void Merge(List<CaptionCue> cues, IReadOnlyList<(double At, string Label)> sounds)
    {
        var alone = new List<CaptionCue>();
        var labelled = new Dictionary<int, List<string>>();
        foreach (var (at, label) in sounds)
        {
            // A sound just before a caption (music starting as the scene opens) goes with it.
            int over = cues.FindIndex(q => !q.Sound && at >= q.Start - 0.5 && at < q.End);
            if (over >= 0)
            {
                if (!labelled.TryGetValue(over, out var labels)) labelled[over] = labels = new List<string>();
                if (!labels.Contains(label)) labels.Add(label);
                continue;
            }
            double next = cues.Where(q => q.Start > at).Select(q => q.Start).DefaultIfEmpty(double.MaxValue).Min();
            double end = Math.Min(at + 2, next - 0.05);
            if (end - at < 0.5) end = at + 0.5;
            if (alone.Count > 0 && alone[^1].End > at)
            {
                // Two sounds together share one caption.
                var last = alone[^1];
                if (!last.Text.Contains(label, StringComparison.Ordinal)) alone[^1] = last with { Text = last.Text + " " + label, End = Math.Max(last.End, end) };
                continue;
            }
            alone.Add(new CaptionCue(at, end, label, null, false, true));
        }
        foreach (var (index, labels) in labelled)
            cues[index] = cues[index] with { Text = string.Join(" ", labels) + "\n" + cues[index].Text };
        cues.AddRange(alone);
        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    /// <summary>Colours for speakers not given one: the accent colour for the first, then sky blue, pink, green and orange.</summary>
    private static readonly string[] SpeakerColours = { "", "#7DD3FC", "#F9A8D4", "#86EFAC", "#FDBA74" };

    /// <summary>The colour of a speaker's name: their own, or one of a few by their place in the list (the accent colour for the first).</summary>
    public static string SpeakerColour(VideoComposition c, string? name)
    {
        var speakers = c.Speakers ?? new List<SpeakerLayer>();
        int index = speakers.FindIndex(s => string.Equals(s.Name.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && Colour.Parse(speakers[index].Color) is not null) return speakers[index].Color!;
        string accent = Colour.Parse(c.Brand.Accent) is not null ? c.Brand.Accent! : "#F5C23D";
        return index <= 0 ? accent : SpeakerColours[index % SpeakerColours.Length] is { Length: > 0 } own ? own : accent;
    }

    /// <summary>Whether captions name their speakers: when more than one voice speaks.</summary>
    public static bool NamesSpeakers(IEnumerable<CaptionCue> cues) => cues.Where(q => !q.Sound).Select(q => q.Speaker ?? "").Distinct().Count() > 1;

    /// <summary>The text of each cue with the speaker's name where a new speaker begins ("Asha: …"), when speakers are named.</summary>
    private static IEnumerable<(CaptionCue Cue, string? NewSpeaker)> Turns(IReadOnlyList<CaptionCue> cues)
    {
        bool named = NamesSpeakers(cues);
        string? previous = "\0";
        foreach (var q in cues)
        {
            if (q.Sound) { yield return (q, null); continue; }
            string? turn = named && q.Speaker != previous && q.Speaker is { Length: > 0 } ? q.Speaker : null;
            previous = q.Speaker;
            yield return (q, turn);
        }
    }

    /// <summary>SubRip (.srt) captions.</summary>
    public static string Srt(IReadOnlyList<CaptionCue> cues)
    {
        var sb = new StringBuilder();
        int n = 1;
        foreach (var (q, speaker) in Turns(cues))
        {
            string text = (speaker is null ? q.Text : InsertSpeaker(q.Text, speaker + ": ")).Replace("-->", "->");
            sb.Append(n++).Append('\n').Append(VideoText.Time(q.Start, false)).Append(" --> ").Append(VideoText.Time(q.End, false))
              .Append('\n').Append(text).Append("\n\n");
        }
        return sb.ToString();
    }

    /// <summary>Puts a speaker's name before the spoken words, after any sound line above them.</summary>
    private static string InsertSpeaker(string text, string name)
    {
        int line = text.LastIndexOf('\n');
        return line < 0 ? name + text : text[..(line + 1)] + name + text[(line + 1)..];
    }

    /// <summary>
    /// WebVTT (.vtt) captions with their look (colours, a box or an outline), each speaker's words marked as theirs
    /// and coloured, sound cues in italics, and captions placed at the top where the video has them there.
    /// </summary>
    public static string WebVtt(IReadOnlyList<CaptionCue> cues, VideoComposition c, string? language = null)
    {
        var look = c.Canvas.CaptionLook ?? new CaptionLook();
        string text = Css(look.Color, "#FAF7EE"), accent = Css(look.Highlight ?? c.Brand.Accent, "#F5C23D");
        var sb = new StringBuilder("WEBVTT\nKind: captions\nLanguage: ").Append(language ?? c.Language ?? "en").Append("\n\nSTYLE\n::cue {\n  color: ").Append(text).Append(";\n");
        if (look.Preset == CaptionPreset.Box) sb.Append("  background-color: ").Append(CssBackground(look.Background)).Append(";\n");
        else if (look.Preset == CaptionPreset.Highlight) sb.Append("  background-color: ").Append(accent).Append(";\n  color: #111111;\n");
        else sb.Append("  background-color: transparent;\n  text-shadow: 0 0 3px #000000, 0 0 2px #000000, 1px 1px 2px #000000;\n");
        sb.Append("  font-family: sans-serif;\n}\n::cue(i) {\n  color: #CBD5E1;\n}\n");
        foreach (var s in c.Speakers ?? new List<SpeakerLayer>())
            if (s.Name.Length > 0)
                sb.Append("::cue(v[voice=\"").Append(CssString(s.Name)).Append("\"]) {\n  color: ").Append(Css(SpeakerColour(c, s.Name), accent)).Append(";\n}\n");
        sb.Append('\n');
        int n = 1;
        bool named = NamesSpeakers(cues);
        foreach (var q in cues)
        {
            sb.Append(n++).Append('\n').Append(VideoText.Time(q.Start, true)).Append(" --> ").Append(VideoText.Time(q.End, true));
            if (q.Top) sb.Append(" line:5% position:50% align:center");
            sb.Append('\n');
            var lines = q.Text.Split('\n');
            for (int l = 0; l < lines.Length; l++)
            {
                bool soundLine = q.Sound || l < lines.Length - 1;
                string escaped = Escape(lines[l].Replace("-->", "->"));
                if (soundLine) sb.Append("<i>").Append(escaped).Append("</i>");
                else if (named && q.Speaker is { Length: > 0 } who) sb.Append("<v ").Append(Escape(who)).Append('>').Append(escaped).Append("</v>");
                else sb.Append(escaped);
                sb.Append('\n');
            }
            sb.Append('\n');
        }
        return sb.ToString();

        static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        static string CssString(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    /// <summary>TTML (.ttml) captions: the same captions as XML, with their look and a region at the bottom and at the top.</summary>
    public static string Ttml(IReadOnlyList<CaptionCue> cues, VideoComposition c, string? language = null)
    {
        var look = c.Canvas.CaptionLook ?? new CaptionLook();
        const string tt = "http://www.w3.org/ns/ttml", tts = "http://www.w3.org/ns/ttml#styling", ttm = "http://www.w3.org/ns/ttml#metadata", ttp = "http://www.w3.org/ns/ttml#parameter";
        var output = new StringBuilder();
        using (var w = XmlWriter.Create(output, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false }))
        {
            w.WriteStartDocument();
            w.WriteStartElement("tt", tt);
            w.WriteAttributeString("xmlns", "tts", null, tts);
            w.WriteAttributeString("xmlns", "ttm", null, ttm);
            w.WriteAttributeString("xmlns", "ttp", null, ttp);
            w.WriteAttributeString("xml", "lang", null, language ?? c.Language ?? "en");
            w.WriteAttributeString("timeBase", ttp, "media");
            w.WriteStartElement("head", tt);
            w.WriteStartElement("metadata", tt);
            if (c.PlainTitle is { Length: > 0 } title) w.WriteElementString("title", ttm, title);
            w.WriteEndElement();
            w.WriteStartElement("styling", tt);
            w.WriteStartElement("style", tt);
            w.WriteAttributeString("xml", "id", null, "caption");
            w.WriteAttributeString("color", tts, look.Preset == CaptionPreset.Highlight ? "#111111" : Css(look.Color, "#FAF7EE"));
            w.WriteAttributeString("backgroundColor", tts, look.Preset switch
            {
                CaptionPreset.Box => TtmlColour(look.Background, "#14171FD9"),
                CaptionPreset.Highlight => Css(look.Highlight ?? c.Brand.Accent, "#F5C23D"),
                _ => "transparent",
            });
            if (look.Preset is CaptionPreset.Outline or CaptionPreset.Bold or CaptionPreset.Shadow) w.WriteAttributeString("textOutline", tts, "#000000 2px");
            w.WriteAttributeString("fontFamily", tts, "proportionalSansSerif");
            w.WriteAttributeString("fontSize", tts, (100 * look.Scale).ToString("0", CultureInfo.InvariantCulture) + "%");
            w.WriteAttributeString("textAlign", tts, "center");
            w.WriteEndElement();
            w.WriteStartElement("style", tt);
            w.WriteAttributeString("xml", "id", null, "sound");
            w.WriteAttributeString("fontStyle", tts, "italic");
            w.WriteEndElement();
            w.WriteEndElement(); // styling
            w.WriteStartElement("layout", tt);
            foreach (var (id, origin, align) in new[] { ("bottom", "10% 75%", "after"), ("top", "10% 5%", "before") })
            {
                w.WriteStartElement("region", tt);
                w.WriteAttributeString("xml", "id", null, id);
                w.WriteAttributeString("origin", tts, origin);
                w.WriteAttributeString("extent", tts, "80% 20%");
                w.WriteAttributeString("displayAlign", tts, align);
                w.WriteEndElement();
            }
            w.WriteEndElement(); // layout
            w.WriteEndElement(); // head
            w.WriteStartElement("body", tt);
            w.WriteAttributeString("style", "caption");
            w.WriteStartElement("div", tt);
            var colours = (c.Speakers ?? new List<SpeakerLayer>()).Where(s => s.Name.Length > 0)
                .GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Css(SpeakerColour(c, g.Key), "#F5C23D"), StringComparer.Ordinal);
            foreach (var (q, speaker) in Turns(cues))
            {
                w.WriteStartElement("p", tt);
                w.WriteAttributeString("begin", VideoText.Time(q.Start, true));
                w.WriteAttributeString("end", VideoText.Time(q.End, true));
                w.WriteAttributeString("region", q.Top ? "top" : "bottom");
                if (q.Speaker is { Length: > 0 } agent) w.WriteAttributeString("agent", ttm, agent);
                var lines = q.Text.Split('\n');
                for (int l = 0; l < lines.Length; l++)
                {
                    if (l > 0) w.WriteElementString("br", tt, null);
                    bool soundLine = q.Sound || l < lines.Length - 1;
                    if (soundLine)
                    {
                        w.WriteStartElement("span", tt);
                        w.WriteAttributeString("style", "sound");
                        w.WriteString(lines[l]);
                        w.WriteEndElement();
                        continue;
                    }
                    if (speaker is not null)
                    {
                        w.WriteStartElement("span", tt);
                        if (colours.TryGetValue(speaker, out var colour)) w.WriteAttributeString("color", tts, colour);
                        w.WriteString(speaker + ": ");
                        w.WriteEndElement();
                    }
                    w.WriteString(lines[l]);
                }
                w.WriteEndElement();
            }
            w.WriteEndElement(); // div
            w.WriteEndElement(); // body
            w.WriteEndElement(); // tt
            w.WriteEndDocument();
        }
        // StringBuilder output says UTF-16 in its declaration; the file is saved as UTF-8.
        return output.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }

    /// <summary>
    /// The narration as plain text to read or search: the title, then each chapter with its time, what each speaker
    /// says (named when there is more than one), and what is on the screen where the video describes it.
    /// </summary>
    public static string Transcript(CompositionTimeline t)
    {
        var c = t.Composition;
        var sb = new StringBuilder();
        if (c.PlainTitle is { Length: > 0 } title) sb.Append(title).Append("\n\n");
        var chapters = t.ChapterList();
        bool named = c.Scenes.Where(s => !string.IsNullOrWhiteSpace(s.Narration)).Select(s => s.Speaker ?? "").Distinct().Count() > 1;
        string? previous = "\0";
        bool open = false;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (chapters.FirstOrDefault(ch => Math.Abs(ch.Start - t.Starts[i]) < 0.001) is { Label: { Length: > 0 } label } chapter)
            {
                if (open) sb.Append("\n\n");
                sb.Append(Clock(chapter.Start)).Append(' ').Append(label).Append('\n');
                open = false;
                previous = "\0";
            }
            if (!string.IsNullOrWhiteSpace(s.Narration))
            {
                string words = System.Text.RegularExpressions.Regex.Replace(VoiceMarks.Words(s.Narration), @"\s+", " ").Trim();
                if (named && s.Speaker != previous)
                {
                    if (open) sb.Append('\n');
                    sb.Append(s.Speaker is { Length: > 0 } who ? who + ": " : "");
                }
                else if (open) sb.Append(' ');
                sb.Append(words);
                previous = s.Speaker;
                open = true;
            }
            if (!string.IsNullOrWhiteSpace(s.Description))
            {
                if (open) sb.Append('\n');
                sb.Append("[On screen: ").Append(s.Description.Trim()).Append(']');
                open = true;
                previous = "\0";
            }
        }
        if (open) sb.Append('\n');
        return sb.ToString();
    }

    /// <summary>Captions that go by too fast to read in time: more than 17 characters a second, or shown under 0.8 s.</summary>
    public static IReadOnlyList<(CaptionCue Cue, string Problem)> TooFast(IEnumerable<CaptionCue> cues)
    {
        var found = new List<(CaptionCue, string)>();
        foreach (var q in cues)
        {
            if (q.Sound) continue;
            double seconds = q.End - q.Start;
            if (seconds <= 0) continue;
            // Only the words read count, not a sound line above them.
            string words = q.Text.Contains('\n') ? q.Text[(q.Text.LastIndexOf('\n') + 1)..] : q.Text;
            double perSecond = words.Length / seconds;
            if (seconds < LeastSeconds)
                found.Add((q, string.Create(CultureInfo.InvariantCulture, $"shows for only {seconds:0.0} s")));
            else if (perSecond > MostCharactersPerSecond)
                found.Add((q, string.Create(CultureInfo.InvariantCulture, $"goes by at {perSecond:0} characters a second")));
        }
        return found;
    }

    /// <summary>A note about the captions that go by too fast, or null when all can be read in time.</summary>
    public static string? ReadingNote(IEnumerable<CaptionCue> cues)
    {
        var fast = TooFast(cues);
        if (fast.Count == 0) return null;
        var first = fast[0];
        return string.Create(CultureInfo.InvariantCulture,
            $"{fast.Count} caption{(fast.Count == 1 ? "" : "s")} may go by too fast to read (more than {MostCharactersPerSecond:0} characters a second, or under {LeastSeconds:0.0} s); the first, at {Clock(first.Cue.Start)}, {first.Problem}. A slower pace or fewer words there will help.");
    }

    internal static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private static string Css(string? colour, string fallback) =>
        Colour.Parse(colour) is { } p ? $"#{p.R:X2}{p.G:X2}{p.B:X2}" : fallback;

    private static string CssBackground(string? colour) =>
        Colour.Parse(colour) is { } p ? string.Create(CultureInfo.InvariantCulture, $"rgba({p.R}, {p.G}, {p.B}, {p.A / 255.0:0.##})") : "rgba(20, 23, 31, 0.85)";

    private static string TtmlColour(string? colour, string fallback) =>
        Colour.Parse(colour) is { } p ? $"#{p.R:X2}{p.G:X2}{p.B:X2}{p.A:X2}" : fallback;
}

/// <summary>
/// The sounds a viewer who cannot hear should know about, as caption cues: music starting, changing or stopping,
/// typing, a countdown's ticking and its chime, effects placed by hand, and clicks heard while nobody is speaking.
/// </summary>
public static class SoundCues
{
    public static IReadOnlyList<(double At, string Label)> Find(CompositionTimeline t, IReadOnlyDictionary<int, double>? narrationSeconds = null)
    {
        var c = t.Composition;
        var spoken = narrationSeconds ?? t.NarrationSeconds;
        var cues = new List<(double At, string Label)>();

        // Music: as the mix chooses it scene by scene (the video's own, a scene's own style, or quiet).
        string? playing = null;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            string? now = MusicAt(c, i);
            if (now != playing)
            {
                if (now is not null) cues.Add((t.Starts[i], playing is null ? now : "[music changes]"));
                else cues.Add((t.Starts[i], "[music stops]"));
                playing = now;
            }
        }

        // Speech in each scene, so clicks heard under it are left out (the words say what happens).
        bool Speaking(int scene, double local) =>
            spoken.TryGetValue(scene, out var s) && local >= t.VoiceStart(scene) - 0.2 && local <= t.VoiceStart(scene) + s + 0.2;
        double lastClick = double.MinValue;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            double start = t.Starts[i];
            if (t.KeyTimes(i) is { Count: > 0 } keys) cues.Add((start + t.SeenTime(i, keys[0]), "[typing]"));
            foreach (var mark in t.Countdowns(i))
            {
                double from = start + mark.Start;
                cues.Add((from, "[clock ticking]"));
                cues.Add((from + mark.Seconds, "[chime]"));
            }
            foreach (var placed in s.Sounds)
                cues.Add((start + t.SeenTime(i, placed.At), placed.Effect is { Length: > 0 } name ? EffectLabel(name) : "[sound effect]"));
            if (!c.Voice.ClickSounds || c.Voice.ClickVolume <= 0) continue;
            foreach (var at in t.ClickTimes(i).Select(x => t.SeenTime(i, x)).OrderBy(x => x))
            {
                if (Speaking(i, at)) continue;
                double when = start + at;
                if (when - lastClick < 1.5) continue;
                cues.Add((when, "[click]"));
                lastClick = when;
            }
        }
        cues.Sort((a, b) => a.At.CompareTo(b.At));
        return cues;
    }

    /// <summary>What music plays in a scene, as a caption label; null for none.</summary>
    private static string? MusicAt(VideoComposition c, int scene)
    {
        if (c.Scenes[scene].Music is { } own && !string.IsNullOrWhiteSpace(own))
            return MusicLayer.IsNone(own) ? null : StyleLabel(own.Trim());
        if (c.Music is null) return null;
        if (c.Music.File is { Length: > 0 }) return "[music]";
        return c.Music.Style is { Length: > 0 } style ? StyleLabel(style) : null;
    }

    private static string StyleLabel(string style) => style.ToLowerInvariant() switch
    {
        "calm" => "[calm music]",
        "bright" => "[bright music]",
        "upbeat" => "[upbeat music]",
        "focused" => "[soft music]",
        _ => "[music]",
    };

    private static string EffectLabel(string effect) => effect.Trim().ToLowerInvariant() switch
    {
        "click" => "[click]",
        "pop" => "[pop]",
        "whoosh" or "swish" => "[whoosh]",
        "riser" => "[rising sound]",
        "hit" => "[thud]",
        "ding" => "[ding]",
        "chime" => "[chime]",
        "tick" or "tock" => "[clock ticking]",
        "chalk" or "scratch" => "[chalk on a board]",
        "marker" => "[a marker writes]",
        "glitch" => "[crackling]",
        "page" => "[page turning]",
        _ => "[sound effect]",
    };
}

/// <summary>
/// Speech heard besides the narration, by scene: how long the narration lasts in the longest of the other languages,
/// and how long each scene's audio description lasts. Scenes last long enough for both.
/// </summary>
public sealed record ExtraSpeech(IReadOnlyDictionary<int, double>? Longest = null, IReadOnlyDictionary<int, double>? Described = null);
