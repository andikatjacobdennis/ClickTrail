using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// The guide as wiki text, to paste into a page of a wiki after its pictures were uploaded: two families of markup, the
/// one with "== Heading ==" and the one with "h2. Heading". Captured text is written so that the wiki shows it as it is:
/// nothing in a window's title or a button's name can become a link, a template or a table. The page's own name is its
/// title, so the text begins with the introduction. Pure and deterministic, like the Markdown writer.
/// </summary>
public static partial class WikiDocumentWriter
{
    /// <summary>The file name of a picture: unique in the whole wiki, because all pages of many wikis share one place for files.</summary>
    public static string PictureName(string guide, int step, string extension)
    {
        var sb = new StringBuilder();
        foreach (var c in guide) sb.Append(char.IsLetterOrDigit(c) ? c : '-');
        var name = Dashes().Replace(sb.ToString(), "-").Trim('-');
        if (name.Length > 60) name = name[..60].TrimEnd('-');
        if (name.Length == 0) name = "guide";
        // Many wikis write the first letter of a file as a capital; so does this, so that the names agree.
        return char.ToUpperInvariant(name[0]) + name[1..] + (step == 0 ? "-logo" : $"-step-{step:D4}") + (extension is ".jpg" or ".webp" ? extension : ".png");
    }

    /// <param name="pictures">Step number → the picture's file name; steps that are not in it have none.</param>
    /// <param name="missingNotes">Explanations for steps whose stored screenshot could not be exported.</param>
    public static string Write(RecordingSession session, IReadOnlyDictionary<int, string> pictures, IReadOnlyDictionary<int, string>? missingNotes = null,
        WikiMarkup markup = WikiMarkup.Equals, bool details = true)
    {
        var words = GuideWords.Of(session);
        Markup m = markup == WikiMarkup.Numbered ? new Numbered() : new Signs();
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');

        if (pictures.TryGetValue(0, out var logo)) { Line(m.Picture(logo, words["Logo"], 200)); Line(); }
        if (session.Summary is { Length: > 0 } summary) { Line(m.Text(summary)); Line(); }
        if (session.Author is { Length: > 0 } author) Line(m.Fact(words["Author"], author));
        foreach (var (label, value) in StepDetails.ForRecording(session, words)) Line(m.Fact(label, value));
        Line(m.Fact(words["Steps"], session.Steps.Count.ToString(CultureInfo.InvariantCulture)));

        foreach (var step in session.Steps.OrderBy(s => s.Number))
        {
            Line();
            Line(m.Heading(words.With("Step {0} — {1}", step.Number, StepText.Heading(step))));
            Line();
            if (step.IsNote) { Line(m.Note(words["Note"], step.Description)); continue; }
            if (step.Action != ActionKind.Comment) { Line(m.Text(Scripts.Sentence(step.Description))); Line(); }
            if (step.Kept is { IsBlock: true } kept)
            {
                Line(m.Strong(words[kept.Title]));
                Line();
                foreach (var l in m.Code(kept.Text)) Line(l);
                Line();
            }
            if (step.Comment is { Length: > 0 } comment) { Line(m.Note(words["Comment"], comment)); Line(); }

            if (pictures.TryGetValue(step.Number, out var picture))
            {
                Line(m.Picture(picture, words.With("Screenshot for step {0}", step.Number), 800));
                if (step.RedactedAreas > 0) { Line(); Line(m.Slanted(words["Parts of this screenshot were redacted."])); }
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(step.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(step, words);
                Line(m.Slanted(words["No screenshot is available for this step."]) + " " + m.Text(reason));
            }

            if (details && StepDetails.For(step, session.StartedAt, words) is { Count: > 0 } facts)
            {
                Line();
                foreach (var l in m.Table(words["Additional details"], facts)) Line(l);
            }
        }
        return sb.ToString();
    }

    [GeneratedRegex("-{2,}")] private static partial Regex Dashes();

    /// <summary>How one family of wikis writes the few things a guide needs.</summary>
    private abstract class Markup
    {
        /// <summary>Text shown as it is; its line breaks stay.</summary>
        public abstract string Text(string text);
        public abstract string Heading(string text);
        public abstract string Fact(string label, string value);
        public abstract string Note(string label, string text);
        public abstract string Slanted(string text);
        public abstract string Strong(string text);
        /// <summary>A text whose signs mean nothing and whose spaces stay.</summary>
        public abstract IEnumerable<string> Code(string text);
        public abstract string Picture(string file, string alt, int width);
        public abstract IEnumerable<string> Table(string title, IReadOnlyList<(string Label, string Value)> rows);

        protected static IEnumerable<string> LinesOf(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n').Split('\n').Select(l => l.TrimEnd());
    }

    /// <summary>"== Heading ==", '''bold''', [[File:…]] and {| tables |}.</summary>
    private sealed partial class Signs : Markup
    {
        // Letters, numbers and quiet punctuation go as they are. Anything the wiki could read as a sign is written
        // inside nowiki, where only the codes for < > and & are still read.
        [GeneratedRegex(@"[\[\]{}|<>&=*#;~\\_]|''|:/|^[ :!\-+]|\b(?:RFC|PMID|ISBN)\b|mailto:", RegexOptions.IgnoreCase)] private static partial Regex Signed();

        private static string One(string line) => Signed().IsMatch(line) ? "<nowiki>" + WebUtility.HtmlEncode(line) + "</nowiki>" : line;

        public override string Text(string text) => string.Join("<br>\n", LinesOf(text).Select(One));
        private static string Inline(string text) => string.Join("<br>", LinesOf(text).Select(One));
        public override string Heading(string text) => "== " + One(string.Join(" ", LinesOf(text))) + " ==";
        public override string Fact(string label, string value) => $"* '''{One(label)}:''' {Inline(value)}";
        public override string Note(string label, string text) => $"<blockquote>'''{One(label)}:''' {Inline(text)}</blockquote>";
        public override string Slanted(string text) => $"''{One(text)}''";
        public override string Strong(string text) => $"'''{One(text)}'''";
        // Between these a wiki reads no links, no templates and no signatures, only the codes for < > and &. All other letters stay readable in the page's text.
        public override IEnumerable<string> Code(string text) => new[] { "<pre>" }.Concat(text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal).Split('\n')).Append("</pre>");
        public override string Picture(string file, string alt, int width) => $"[[File:{file}|{(width > 300 ? "border|" : "")}frameless|none|{width}px|alt={One(alt).Replace("|", "&#124;", StringComparison.Ordinal)}]]";

        public override IEnumerable<string> Table(string title, IReadOnlyList<(string Label, string Value)> rows)
        {
            yield return "{| class=\"wikitable mw-collapsible mw-collapsed\"";
            yield return "! colspan=\"2\" | " + One(title);
            foreach (var (label, value) in rows)
            {
                yield return "|-";
                yield return "! scope=\"row\" | " + One(label);
                yield return "| " + Inline(value);
            }
            yield return "|}";
        }
    }

    /// <summary>"h2. Heading", *bold*, !picture.png! and ||tables||.</summary>
    private sealed partial class Numbered : Markup
    {
        // The signs that mean something anywhere in a line are written with a backslash before them. A backslash of the
        // text itself is a code, or it would take the sign after it away (and two of them would be a new line).
        [GeneratedRegex(@"[{}\[\]|!*_^~]")] private static partial Regex Signs();
        [GeneratedRegex(@"(?<![\w\\])[-+](?=\S)|\?\?")] private static partial Regex WordSigns();
        // Small pictures: (i), (x), (!), (on), :), ;) and the like.
        [GeneratedRegex(@"\((?=(?:[ynixYNIX/?+\-]|\\[!*]|on|off|\*[rgby])\))|(?<=[:;])[()DP](?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Faces();
        [GeneratedRegex(@"^(\s*)(#+|h[1-6]\.|bq\.|bc\.)")] private static partial Regex Starts();

        private static string One(string line)
        {
            var made = line.Replace("\\", "\u0001", StringComparison.Ordinal);
            made = Signs().Replace(made, m => "\\" + m.Value);
            made = WordSigns().Replace(made, m => m.Value == "??" ? "\\?\\?" : "\\" + m.Value);
            made = Faces().Replace(made, m => "\\" + m.Value);
            made = Starts().Replace(made, m => m.Groups[1].Value + "\\" + m.Groups[2].Value);
            return made.Replace("\u0001", "&#92;", StringComparison.Ordinal);
        }

        public override string Text(string text) => string.Join("\n", LinesOf(text).Select(One));
        private static string Inline(string text) => string.Join(" ", LinesOf(text).Select(One));
        public override string Heading(string text) => "h2. " + Inline(text);
        public override string Fact(string label, string value) => $"* *{One(label)}:* {Inline(value)}";
        public override string Note(string label, string text) => $"{{panel:title={One(label)}}}\n{Text(text)}\n{{panel}}";
        public override string Slanted(string text) => $"_{One(text)}_";
        public override string Strong(string text) => $"*{One(text)}*";
        // Only the word that begins the block could end it.
        public override IEnumerable<string> Code(string text) =>
            new[] { "{noformat}" }.Concat(text.Replace("{noformat", "{ noformat", StringComparison.OrdinalIgnoreCase).Split('\n')).Append("{noformat}");
        public override string Picture(string file, string alt, int width) => $"!{file}|width={width}!";

        public override IEnumerable<string> Table(string title, IReadOnlyList<(string Label, string Value)> rows)
        {
            yield return "*" + One(title) + "*";
            foreach (var (label, value) in rows) yield return $"||{One(label)}|{Inline(value)}|";
        }
    }
}
