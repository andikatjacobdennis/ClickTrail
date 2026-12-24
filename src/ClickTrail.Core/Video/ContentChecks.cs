using System.Globalization;
using System.Text.RegularExpressions;
using ClickTrail.Core.Privacy;

namespace ClickTrail.Core.Video;

/// <summary>
/// A finding of a check made before rendering: the scene (from 0, or null for the whole video), what kind, what to do,
/// and when it shows (seconds into the video) when that is known.
/// </summary>
public sealed record ContentNote(int? Scene, string Kind, string Text, double? At = null);

/// <summary>A word a spelling checker does not know: where it is, a better form when it has one, or that it is said twice.</summary>
public sealed record Misspelling(int Start, int Length, string? Suggestion, bool Repeated);

/// <summary>
/// Checks of what a video says and shows, made from the composition before anything is drawn: private details in
/// its code, consoles, words and narration; how soon the opening speaks and changes; and terms written two ways.
/// </summary>
public static partial class ContentChecks
{
    /// <summary>Viewers decide in the first seconds whether to stay: the first words should come by then.</summary>
    public const double FirstWordsSeconds = 3;
    /// <summary>Something new on the screen by this time keeps the opening alive.</summary>
    public const double FirstChangeSeconds = 5;

    // ------------------------------------------------------------------ private details

    /// <summary>Names that are clearly not a person's, in a home folder.</summary>
    private static readonly HashSet<string> NeutralUsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "All Users", "Default User", "you", "your-name", "yourname", "your_name", "user", "username",
        "me", "name", "student", "dev", "demo", "learner", "admin", "%USERNAME%", "$USER", "<you>", "<user>", "<name>",
    };

    /// <summary>Card numbers published for testing payments: shown on purpose in lessons.</summary>
    private static readonly HashSet<string> TestCards = new(StringComparer.Ordinal)
    {
        "4111111111111111", "4242424242424242", "5555555555554444", "378282246310005", "4000056655665556", "6011111111111117", "5105105105105100",
    };

    [GeneratedRegex(@"(?i)\b[a-z]:\\users\\([^\\/\s""'<>|:*?]+)|(?<![\w.])/(?:home|Users)/([^/\s""'<>|:*?]+)", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex HomeFolder();

    /// <summary>
    /// Private details anywhere a viewer would see or hear them: e-mail addresses, keys and tokens, passwords in
    /// connection strings, signed links, card and bank account numbers, real-looking ids and addresses, and home
    /// folders named after a person. What lessons show on purpose is left alone: example domains, loopback and
    /// private network addresses, placeholders such as "your-password", and the card numbers published for testing.
    /// </summary>
    public static IReadOnlyList<ContentNote> PrivateDetails(VideoComposition c, CompositionTimeline? timeline = null)
    {
        var notes = new List<ContentNote>();
        var said = new HashSet<string>(StringComparer.Ordinal);
        void Look(int? scene, string where, string? text, bool spoken = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // Names in a lesson are made up, or meant to be there.
            foreach (var f in SensitiveText.Find(text, accounts: AccountSearch.Off))
            {
                string value = text.Substring(f.Start, f.Length);
                if (!Private(f.Kind, value)) continue;
                if (said.Add(scene + "|" + value))
                    notes.Add(new(scene, "private", $"{Where(scene, where)}: {Article(SensitiveText.Describe(f.Kind))} ({Masked(value)}) is {(spoken ? "said" : "shown")}. {Fix(f.Kind)}"));
            }
            try
            {
                foreach (Match m in HomeFolder().Matches(text))
                {
                    string user = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                    if (NeutralUsers.Contains(user) || user.StartsWith('%') || user.StartsWith('$') || user.StartsWith('<')) continue;
                    if (said.Add(scene + "|home|" + user))
                        notes.Add(new(scene, "private", $"{Where(scene, where)}: a home folder ({m.Value[..^user.Length]}{user[0]}…) shows a person's user name. Use a neutral one, such as \"you\"."));
                }
            }
            catch (RegexMatchTimeoutException) { }
        }

        Look(null, "the title", c.Title);
        Look(null, "the description", c.Description);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            Look(i, "title", s.Title);
            Look(i, "subtitle", s.Subtitle);
            Look(i, "rule", s.Rule);
            Look(i, "caption", s.Caption);
            Look(i, "narration", VoiceMarks.Words(s.Narration), spoken: true);
            Look(i, "description", s.Description, spoken: true);
            Look(i, "code", s.Code);
            Look(i, "code before the change", s.Before);
            Look(i, "prompt", s.Prompt);
            foreach (var p in s.Points) Look(i, "point", p.Text);
            foreach (var o in s.Overlays) Look(i, "overlay", o.Text);
            foreach (var step in s.Steps)
            {
                Look(i, "command", step.Command);
                Look(i, "note", step.Note);
                if (step.Output is { } lines) Look(i, "output", string.Join("\n", lines));
            }
            // A console's printed lines as they will show, also those read from a file.
            if (timeline?.Lesson(i) is { } plan && plan.Rows.Count > 0)
                Look(i, "console", string.Join("\n", plan.Rows.Select(r => r.Prompt + r.Text)));
        }
        foreach (var term in c.Terms ?? new()) Look(null, "a key term", term.Term + " " + term.Meaning);
        return notes;
    }

    private static bool Private(SensitiveKind kind, string value)
    {
        string lower = value.ToLowerInvariant();
        bool placeholder = lower.Contains("your", StringComparison.Ordinal) || lower.Contains("xxx", StringComparison.Ordinal) || lower.Contains('<')
            || lower.Contains('{') || lower.Contains("***", StringComparison.Ordinal) || lower.Contains("example", StringComparison.Ordinal)
            || lower.Contains("changeme", StringComparison.Ordinal) || lower.Contains("placeholder", StringComparison.Ordinal) || lower.Contains("...", StringComparison.Ordinal);
        switch (kind)
        {
            case SensitiveKind.Phone:
                return false;   // too like the sums and amounts of a lesson
            case SensitiveKind.Email:
                string domain = lower[(lower.LastIndexOf('@') + 1)..];
                return !(domain is "example.com" or "example.org" or "example.net" or "localhost" || domain.EndsWith(".example", StringComparison.Ordinal)
                    || domain.EndsWith(".test", StringComparison.Ordinal) || domain.EndsWith(".invalid", StringComparison.Ordinal) || domain.EndsWith(".local", StringComparison.Ordinal));
            case SensitiveKind.IpAddress:
                if (value.Contains(':')) return !lower.StartsWith("fe80:", StringComparison.Ordinal) && !lower.StartsWith("2001:db8:", StringComparison.Ordinal);
                var parts = value.Split('.').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
                if (parts.Length != 4) return false;
                if (value is "8.8.8.8" or "8.8.4.4" or "1.1.1.1" or "1.0.0.1" or "9.9.9.9") return false;   // public name servers every lesson uses
                return !(parts[0] is 10 or 127 or 0 or 255 || parts[0] == 192 && parts[1] == 168 || parts[0] == 172 && parts[1] is >= 16 and <= 31
                    || parts[0] == 169 && parts[1] == 254 || parts[0] == 192 && parts[1] == 0 && parts[2] == 2
                    || parts[0] == 198 && parts[1] == 51 && parts[2] == 100 || parts[0] == 203 && parts[1] == 0 && parts[2] == 113);
            case SensitiveKind.CardNumber:
                return !TestCards.Contains(new string(value.Where(char.IsDigit).ToArray()));
            case SensitiveKind.Identifier:
                return value.Any(ch => ch is not ('0' or '-'));
            case SensitiveKind.ApiKey or SensitiveKind.ConnectionSecret or SensitiveKind.AccessToken or SensitiveKind.SignedLink:
                return !placeholder && !Regex.IsMatch(value, @"(?i)[=:]\s*[""']?(?:password|secret|pass|pwd|test|demo|sample)\b", RegexOptions.CultureInvariant, Text.PatternTime.Span);
            default:
                return !placeholder;
        }
    }

    private static string Fix(SensitiveKind kind) => kind switch
    {
        SensitiveKind.Email => "Use name@example.com, or blur it.",
        SensitiveKind.IpAddress => "Use an address kept for examples (192.0.2.10), or blur it.",
        SensitiveKind.Identifier => "If it is a real id, use a made-up one.",
        SensitiveKind.CardNumber or SensitiveKind.BankAccount => "Use a test number, or blur it.",
        _ => "Use a placeholder such as \"your-key\", and change the real one if it was ever shown.",
    };

    private static string Where(int? scene, string where) =>
        scene is { } i ? $"Scene {i + 1}, {where}" : char.ToUpperInvariant(where[0]) + where[1..];

    private static string Article(string what) => ("aeiou".Contains(char.ToLowerInvariant(what[0])) ? "an " : "a ") + what;

    /// <summary>Enough of a value to find it, not enough to use it.</summary>
    private static string Masked(string value)
    {
        value = value.Trim();
        return value.Length <= 6 ? new string('•', value.Length) : value[..Math.Min(6, value.Length / 3)] + "…";
    }

    // ------------------------------------------------------------------ what is laid over a scene

    /// <summary>Overlays that cannot show where they are put: marks for a screenshot in a scene that has none, and texts placed by pixels there.</summary>
    public static IReadOnlyList<ContentNote> Overlays(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind is SceneKind.Step or SceneKind.Image or SceneKind.Footage) continue;
            foreach (var kind in s.Overlays.Where(o => NeedsScreen(o.Type)).Select(o => o.Type).Distinct())
                notes.Add(new ContentNote(i, "overlay", $"Scene {i + 1}: a {kind.ToString().ToLowerInvariant()} overlay marks a place on a screenshot. This scene has none, so it does not show: use \"elements\" (a shape, an arrow, a text), which can stand on any scene."));
            foreach (var o in s.Overlays.Where(o => o is { Type: OverlayType.Text, X: { } x, Y: { } y } && !(IsShare(x) && IsShare(y))))
                notes.Add(new ContentNote(i, "overlay", $"Scene {i + 1}: \"{Text.UntrustedText.SingleLine(o.Text ?? "", 40)}\" is placed by pixels, but this scene has no screenshot: write shares of the frame (\"x\": 0.5, \"y\": 0.5 is its middle), or leave them out and use \"place\"."));
        }
        return notes;
    }

    /// <summary>Whether a number is a share of the frame: from its left or top edge (0) to the other (1).</summary>
    public static bool IsShare(double place) => place is >= 0 and <= 1;

    /// <summary>Overlays that mark something on a screenshot, and so need one.</summary>
    private static bool NeedsScreen(OverlayType type) => type is OverlayType.Box or OverlayType.Highlight or OverlayType.Arrow or OverlayType.Spotlight or OverlayType.Blur or OverlayType.Callout
        or OverlayType.Ripple or OverlayType.Pointer or OverlayType.Typing or OverlayType.Draw or OverlayType.Cover or OverlayType.Magnifier;

    // ------------------------------------------------------------------ words that something waits for

    /// <summary>
    /// Words that something waits for, or that have a time of their own, and that the scene's narration does not say: it was changed since, or
    /// has them in another form. A moment that has seconds too goes by those, so it is left alone.
    /// </summary>
    public static IReadOnlyList<ContentNote> Unsaid(CompositionTimeline t)
    {
        var notes = new List<ContentNote>();
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
        {
            var s = t.Composition.Scenes[i];
            var heard = t.Heard(i);
            foreach (var (word, which) in Moments.Of(s).Where(m => m.Seconds is null && !string.IsNullOrWhiteSpace(m.Word)).Select(m => (m.Word!.Trim(), Math.Max(1, m.Occurrence))).Distinct())
                if (Times(word, which) is { } times)
                    notes.Add(new(i, "unsaid", $"Scene {i + 1}: something waits for \"{word}\"{(times.Length > 0 ? $" number {which}" : "")}, but {(heard.Count == 0 ? "the scene has no narration" : $"the narration {(times.Length > 0 ? times : "does not say it")}")}: it comes at another time, or not at all. Name words as they stand in the narration, or give seconds."));
            foreach (var (word, which) in (s.WordTimes ?? new()).Select(w => (w.Word.Trim(), Math.Max(1, w.Occurrence))).Distinct())
                if (Times(word, which) is { } times)
                    notes.Add(new(i, "unsaid", $"Scene {i + 1}: \"wordTimes\" has a time for \"{word}\"{(times.Length > 0 ? $" number {which}" : "")}, but the narration {(times.Length > 0 ? times : "does not say it")}: the time changes nothing. Write the word as it stands in the narration, or take its time out."));

            // How often a word is said when that is not often enough: "" for never, null when it is said.
            string? Times(string word, int which)
            {
                if (LessonSchedule.WordTime(heard, word, which) is not null) return null;
                int said = 0;
                while (said < which && LessonSchedule.WordTime(heard, word, said + 1) is not null) said++;
                return said switch { 0 => "", 1 => "says it only once", _ => $"says it only {said} times" };
            }
        }
        return notes;
    }

    // ------------------------------------------------------------------ the opening

    /// <summary>
    /// How soon the opening speaks and changes: the first words should come within <see cref="FirstWordsSeconds"/>
    /// and something new on the screen within <see cref="FirstChangeSeconds"/>, or viewers leave before it starts.
    /// </summary>
    public static IReadOnlyList<ContentNote> Opening(CompositionTimeline t)
    {
        var notes = new List<ContentNote>();
        var c = t.Composition;
        double? words = null;
        for (int i = 0; i < c.Scenes.Count && words is null; i++)
            if (!string.IsNullOrWhiteSpace(c.Scenes[i].Narration) || c.Scenes[i].NarrationFile is { Length: > 0 })
                words = t.Starts[i] + Math.Max(0, t.VoiceStart(i));
        if (words is { } first && first > FirstWordsSeconds)
            notes.Add(new(null, "opening", string.Create(CultureInfo.InvariantCulture,
                $"The first words come at {first:0.0} s: speak within {FirstWordsSeconds:0} s (a shorter opening card, or narration on it), as viewers decide in the first seconds whether to stay.")));
        double? change = Pacing.FirstChange(t, 0.6);
        if (change is { } next && next > FirstChangeSeconds && t.Duration > FirstChangeSeconds * 2)
            notes.Add(new(0, "opening", string.Create(CultureInfo.InvariantCulture,
                $"Nothing new shows until {next:0.0} s: a point, a zoom or the next scene within {FirstChangeSeconds:0} s keeps the opening alive.")));
        return notes;
    }

    // ------------------------------------------------------------------ code that cannot be right

    /// <summary>Languages whose brackets and quotes are checked, by the names scenes give them.</summary>
    private static readonly Dictionary<string, (bool Hash, bool Backtick, bool Verbatim, bool SingleQuoteStrings)> Syntax = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = (false, false, true, false), ["cs"] = (false, false, true, false), ["c#"] = (false, false, true, false),
        ["java"] = (false, false, false, false), ["kotlin"] = (false, false, false, false), ["c"] = (false, false, false, false),
        ["cpp"] = (false, false, false, false), ["c++"] = (false, false, false, false), ["go"] = (false, true, false, false),
        ["rust"] = (false, false, false, false), ["swift"] = (false, false, false, false), ["dart"] = (false, false, false, true),
        ["javascript"] = (false, true, false, true), ["js"] = (false, true, false, true), ["typescript"] = (false, true, false, true),
        ["ts"] = (false, true, false, true), ["json"] = (false, false, false, false), ["python"] = (true, false, false, true),
        ["py"] = (true, false, false, true), ["ruby"] = (true, false, false, true), ["php"] = (true, false, false, true),
    };

    /// <summary>
    /// Code whose brackets or quotes do not pair up: a bracket never closed, one closed that was never opened, or a
    /// string or comment that never ends, with the line. Comments and strings are read as such, so brackets inside them
    /// do not count. Only languages known by name are checked; a scene meant to show broken code can say so in its words.
    /// </summary>
    public static IReadOnlyList<ContentNote> Brackets(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind != SceneKind.Code || s.Language is not { } language || !Syntax.TryGetValue(language, out var rules)) continue;
            foreach (var (code, which) in new[] { (s.Code, "code"), (s.Before, "code before the change") })
                if (!string.IsNullOrEmpty(code) && Unpaired(code, rules) is { } problem)
                    notes.Add(new(i, "code", $"Scene {i + 1}, {which}, line {problem.Line}: {problem.Text}"));
        }
        return notes;
    }

    private static (int Line, string Text)? Unpaired(string code, (bool Hash, bool Backtick, bool Verbatim, bool SingleQuoteStrings) rules)
    {
        var open = new Stack<(char Ch, int Line)>();
        int line = 1, n = code.Length;
        for (int k = 0; k < n; k++)
        {
            char ch = code[k];
            if (ch == '\n') { line++; continue; }
            // Comments.
            if (ch == '/' && k + 1 < n && code[k + 1] == '/' || rules.Hash && ch == '#')
            {
                while (k < n && code[k] != '\n') k++;
                k--;
                continue;
            }
            if (ch == '/' && k + 1 < n && code[k + 1] == '*')
            {
                int from = line, end = code.IndexOf("*/", k + 2, StringComparison.Ordinal);
                if (end < 0) return (from, "a comment that starts with /* never ends (*/).");
                line += code.AsSpan(k, end - k).Count('\n');
                k = end + 1;
                continue;
            }
            // Strings: triple-quoted, verbatim (doubled quotes inside), then ordinary ones with escapes.
            if ((ch == '"' || ch == '\'' && rules.SingleQuoteStrings) && k + 2 < n && code[k + 1] == ch && code[k + 2] == ch)
            {
                string three = new(ch, 3);
                int from = line, end = code.IndexOf(three, k + 3, StringComparison.Ordinal);
                if (end < 0) return (from, $"a string that starts with {three} never ends.");
                line += code.AsSpan(k, end - k).Count('\n');
                k = end + 2;
                while (k + 1 < n && code[k + 1] == ch) k++;
                continue;
            }
            bool verbatim = rules.Verbatim && ch == '"' && k > 0 && (code[k - 1] == '@' || k > 1 && code[k - 1] == '$' && code[k - 2] == '@' || k > 1 && code[k - 1] == '@' && code[k - 2] == '$');
            if (ch == '"' || ch == '`' && rules.Backtick || ch == '\'' && rules.SingleQuoteStrings)
            {
                int from = line;
                char quote = ch;
                bool closed = false;
                for (k++; k < n; k++)
                {
                    char d = code[k];
                    if (d == '\n')
                    {
                        if (!verbatim && quote != '`') break;
                        line++;
                        continue;
                    }
                    if (d == '\\' && !verbatim) { k++; continue; }
                    if (d == quote)
                    {
                        if (verbatim && k + 1 < n && code[k + 1] == quote) { k++; continue; }
                        closed = true;
                        break;
                    }
                }
                if (!closed) return (from, "a string is never closed: a quote is missing.");
                continue;
            }
            // A character in single quotes (C-like languages): skipped, with its escape.
            if (ch == '\'' && !rules.SingleQuoteStrings)
            {
                int end = code.IndexOf('\'', k + 1 + (k + 1 < n && code[k + 1] == '\\' ? 2 : 1));
                if (end > k && end - k <= 10 && !code.AsSpan(k, end - k).Contains('\n')) { k = end; continue; }
                continue;   // a quote used otherwise (a digit separator, a lifetime): left alone
            }
            if (ch is '(' or '[' or '{') open.Push((ch, line));
            else if (ch is ')' or ']' or '}')
            {
                char want = ch == ')' ? '(' : ch == ']' ? '[' : '{';
                if (open.Count == 0) return (line, $"a \"{ch}\" closes a \"{want}\" that was never opened.");
                var (got, at) = open.Pop();
                if (got != want) return (line, $"a \"{ch}\" closes the \"{got}\" opened on line {at}: a \"{Closer(got)}\" is missing.");
            }
        }
        if (open.Count > 0)
        {
            var first = open.Last();   // the earliest still open
            return (first.Line, $"a \"{first.Ch}\" is never closed: a \"{Closer(first.Ch)}\" is missing.");
        }
        return null;
    }

    private static char Closer(char open) => open == '(' ? ')' : open == '[' ? ']' : '}';

    // ------------------------------------------------------------------ colours that look alike

    /// <summary>The common kinds of colour blindness: a name for people, and the matrix (linear RGB) that shows what they see.</summary>
    /// <remarks>
    /// Two colours "look alike" to them when what they see differs by under <c>Alike</c> (ΔE) and by under a quarter of
    /// what most people see; the blue–green kind is rare (about 1 in 10,000), so only near-equal colours count for it.
    /// </remarks>
    private static readonly (string Who, double Alike, double[] M)[] Sight =
    {
        ("people who cannot tell red from green (the most common kind)", 30, new[] { 0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881 }),
        ("people who see red as dark", 30, new[] { 0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998 }),
        ("people who cannot tell blue from green", 12, new[] { 1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900 }),
    };

    /// <summary>
    /// Marks of a scene (boxes, highlights, arrows, callouts, diagram boxes) in colours that differ for most viewers but
    /// look alike to people with a common kind of colour blindness: their meaning should not rest on colour alone.
    /// </summary>
    public static IReadOnlyList<ContentNote> ColourBlind(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        string accent = c.Brand.Accent is { Length: > 0 } a ? a : "#F5C23D";
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            var colours = s.Overlays.Where(o => o.Type is OverlayType.Box or OverlayType.Highlight or OverlayType.Arrow or OverlayType.Callout or OverlayType.Draw)
                .Select(o => o.Color ?? accent).Concat(s.Nodes.Select(n => n.Color).OfType<string>())
                .Select(Rgb).OfType<(double R, double G, double B)>().Distinct().ToList();
            var said = new HashSet<string>(StringComparer.Ordinal);
            for (int x = 0; x < colours.Count; x++)
                for (int y = x + 1; y < colours.Count; y++)
                {
                    double most = DeltaE(colours[x], colours[y]);
                    if (most < 20) continue;   // alike for everyone: one meaning, most likely
                    foreach (var (who, alike, m) in Sight)
                    {
                        double seen = DeltaE(Seen(colours[x], m), Seen(colours[y], m));
                        if (seen >= alike || seen >= most * 0.25) continue;
                        string pair = Hex(colours[x]) + " and " + Hex(colours[y]);
                        if (said.Add(pair))
                            notes.Add(new(i, "colour", $"Scene {i + 1}: marks in {pair} look alike to {who}. Add words or shapes, or use colours that also differ in lightness (orange and blue)."));
                        break;
                    }
                }
        }
        return notes;
    }

    /// <summary>How different two colours look (ΔE) to most people, then to each kind of colour blindness in turn.</summary>
    internal static double[] Apart(string a, string b)
    {
        if (Rgb(a) is not { } x || Rgb(b) is not { } y) return Array.Empty<double>();
        return new[] { DeltaE(x, y) }.Concat(Sight.Select(s => DeltaE(Seen(x, s.M), Seen(y, s.M)))).ToArray();
    }

    private static (double R, double G, double B)? Rgb(string? hex)
    {
        if (hex is null) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 8) h = h[2..];   // #AARRGGBB
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return (((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0);
    }

    private static string Hex((double R, double G, double B) c) =>
        string.Create(CultureInfo.InvariantCulture, $"#{(int)Math.Round(c.R * 255):X2}{(int)Math.Round(c.G * 255):X2}{(int)Math.Round(c.B * 255):X2}");

    private static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    private static double Encoded(double v) => v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;

    /// <summary>A colour as people with the given kind of colour blindness see it.</summary>
    private static (double R, double G, double B) Seen((double R, double G, double B) c, double[] m)
    {
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        return (Encoded(Math.Clamp(m[0] * r + m[1] * g + m[2] * b, 0, 1)), Encoded(Math.Clamp(m[3] * r + m[4] * g + m[5] * b, 0, 1)), Encoded(Math.Clamp(m[6] * r + m[7] * g + m[8] * b, 0, 1)));
    }

    /// <summary>How different two colours look (CIE 1976 ΔE in Lab): under 10 is alike at a glance, over 20 is clearly different.</summary>
    internal static double DeltaE((double R, double G, double B) a, (double R, double G, double B) b)
    {
        var (l1, a1, b1) = Lab(a);
        var (l2, a2, b2) = Lab(b);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    private static (double L, double A, double B) Lab((double R, double G, double B) c)
    {
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        double x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047, y = 0.2126 * r + 0.7152 * g + 0.0722 * b, z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        return (116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }

    // ------------------------------------------------------------------ charts

    /// <summary>
    /// Charts that will read badly: a pie of many slices, a bar axis that does not start at zero, labels along the
    /// bottom that cannot fit side by side, series colours that look alike, one number drawn as a chart, and a chart in
    /// depth with nothing called out.
    /// </summary>
    public static IReadOnlyList<ContentNote> ChartNotes(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        var (w, h) = c.Size;
        double wide = w * 1080.0 / Math.Min(w, h);   // the frame's width at 1080 high
        bool light = Rgb(c.Canvas.Background) is { } back && back.R * 0.2126 + back.G * 0.7152 + back.B * 0.0722 > 0.5;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (c.Scenes[i].Kind != SceneKind.Chart || c.Scenes[i].Chart is not { } chart) continue;
            var f = Charts.Figures(chart);
            if (f.Series.Count == 0) continue;
            string at = $"Scene {i + 1}";
            int labels = f.Labels.Count;
            if (chart.Type is ChartKind.Pie or ChartKind.Donut)
            {
                if (labels > Charts.MostSlices)
                    notes.Add(new(i, "chart", $"{at}: a pie of {labels} slices is hard to read. Show the largest {Charts.MostSlices - 1} and put the rest together as \"Other\", or use a bar chart."));
                else if (labels <= 2)
                    notes.Add(new(i, "chart", $"{at}: a pie of {labels} slices says one number: it reads better as words on a card (\"62% chose A\")."));
            }
            if (chart.Type is ChartKind.Column or ChartKind.Bar && labels == 1 && f.Series.Count == 1)
                notes.Add(new(i, "chart", $"{at}: one bar says one number: it reads better as words on a card."));
            if (chart.Type is ChartKind.Column or ChartKind.Bar or ChartKind.Histogram && chart.Min is > 0)
                notes.Add(new(i, "chart", string.Create(CultureInfo.InvariantCulture,
                    $"{at}: the value axis starts at {chart.Min}, not zero: bars then make small differences look large. Start it at zero, or use a line chart.")));
            if (chart.Type == ChartKind.Scatter && f.Series.Count > 3)
                notes.Add(new(i, "chart", $"{at}: more than three series of points are hard to tell apart: show three, or a chart each."));
            if (chart.Type is ChartKind.Column or ChartKind.Line or ChartKind.Area or ChartKind.Histogram && labels > 0)
            {
                // Labels 26 high (the size that reads on a phone) are about 0.55 of that wide a letter; the plot is about 0.8 of the frame.
                double room = wide * 0.8 / labels;
                var longest = f.Labels.MaxBy(x => x.Length) ?? "";
                if (longest.Length * 0.55 * 26 > room * 0.95)
                    notes.Add(new(i, "chart", $"{at}: the labels along the bottom (\"{longest}\") do not fit side by side. Use a bar chart, whose labels go down the side, or shorter labels."));
            }
            // Series side by side (or slices next to one another) must look different to everyone.
            var colours = chart.Type is ChartKind.Pie or ChartKind.Donut
                ? Enumerable.Range(0, labels).Select(k => (light ? Charts.LightPalette : Charts.Palette)[k % Charts.Palette.Count]).ToList()
                : Enumerable.Range(0, f.Series.Count).Select(k => Charts.ColourOf(f, k, light)).ToList();
            for (int k = 1; k < colours.Count; k++)
            {
                var apart = Apart(colours[k - 1], colours[k]);
                if (apart.Length == 0) continue;
                if (apart[0] < 15)
                    notes.Add(new(i, "chart", $"{at}: {colours[k - 1]} and {colours[k]} side by side look alike. Leave the colours out to use the chart colours, which are told apart easily."));
                else if (apart.Skip(1).Min() < 8)
                    notes.Add(new(i, "chart", $"{at}: {colours[k - 1]} and {colours[k]} side by side look alike to people with colour blindness. Leave the colours out to use the chart colours."));
            }
            if (chart.Depth && chart.Callouts.Count == 0 && !chart.Values)
                notes.Add(new(i, "chart", $"{at}: in depth, values are harder to compare by eye. Call out the values you talk about, or write every value (\"values\": true)."));
        }
        return notes;
    }

    /// <summary>
    /// Stage scenes that will not go as written: a character asked to reach, pick up, pass or shake hands with
    /// something too far away, a prop given by someone who does not hold it, a step held up because the character is
    /// still busy.
    /// </summary>
    public static IReadOnlyList<ContentNote> StageNotes(CompositionTimeline t) =>
        Enumerable.Range(0, t.Composition.Scenes.Count)
            .SelectMany(i => (t.Lesson(i)?.Stage?.Notes ?? Array.Empty<string>()).Select(n => new ContentNote(i, "stage", $"Scene {i + 1}: {char.ToUpperInvariant(n[0])}{n[1..]}")))
            .ToList();

    /// <summary>
    /// Game scenes that will not go as written: a walk stopped by a wall, a jump that lands short, a sprite that falls
    /// off the map, a step that starts well after its word because the sprite is still busy.
    /// </summary>
    public static IReadOnlyList<ContentNote> GameNotes(CompositionTimeline t) =>
        Enumerable.Range(0, t.Composition.Scenes.Count)
            .SelectMany(i => (t.Lesson(i)?.Game?.Notes ?? Array.Empty<string>()).Select(n => new ContentNote(i, "game", $"Scene {i + 1}: {char.ToUpperInvariant(n[0])}{n[1..]}")))
            .ToList();

    /// <summary>
    /// What scenes of the <see cref="SceneFamilies"/> say about themselves once they are worked out, and what a viewer would
    /// trip over in how they are laid out (words too small, words over words).
    /// </summary>
    public static IReadOnlyList<ContentNote> PlanNotes(CompositionTimeline t)
    {
        bool tall = t.Composition.Canvas.Width < t.Composition.Canvas.Height;
        return Enumerable.Range(0, t.Composition.Scenes.Count)
            .SelectMany(i => (t.Lesson(i)?.Family is { } plan ? plan.Notes.Concat(plan is FigurePlan figures ? FigureChecks.Of(figures, tall) : Array.Empty<string>()) : Array.Empty<string>())
                .Select(n => new ContentNote(i, SceneFamilies.Of(t.Composition.Scenes[i].Kind)?.Name ?? "scene", $"Scene {i + 1}: {char.ToUpperInvariant(n[0])}{n[1..]}")))
            .ToList();
    }

    /// <summary>
    /// Plot scenes that will mislead or be hard to read: a curve that is on the plot for less than a quarter of its
    /// width (a "y" range that cuts it off), or two curves that lie on top of each other, so that only one is seen.
    /// </summary>
    public static IReadOnlyList<ContentNote> PlotNotes(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (c.Scenes[i].Kind != SceneKind.Plot || c.Scenes[i].Plot is not { Type: PlotKind.Axes } p || Plots.Problems(p, "").Any()) continue;
            var (x, y, _, _) = Plots.Ranges(p);
            var curves = Plots.Curves(p);
            const int Samples = 200;
            double[] Xs() => Enumerable.Range(0, Samples + 1).Select(k => x.Min + (x.Max - x.Min) * k / Samples).ToArray();
            var xs = Xs();
            for (int k = 0; k < curves.Count; k++)
            {
                if (curves[k] is not { } f) continue;
                int on = xs.Count(v => f.At(v) is var w && double.IsFinite(w) && w >= y.Min && w <= y.Max);
                if (on < Samples / 4)
                    notes.Add(new(i, "plot", string.Create(CultureInfo.InvariantCulture,
                        $"Scene {i + 1}: curve {k + 1} is on the plot for only {100.0 * on / (Samples + 1):0}% of its width. Widen \"y\", or leave it out to fit the curves.")));
                for (int j = 0; j < k; j++)
                {
                    if (curves[j] is not { } g) continue;
                    var gaps = xs.Select(v => Math.Abs(f.At(v) - g.At(v))).Where(double.IsFinite).ToList();
                    if (gaps.Count > Samples / 2 && gaps.Max() < (y.Max - y.Min) * 0.01)
                        notes.Add(new(i, "plot", $"Scene {i + 1}: curves {j + 1} and {k + 1} lie on top of each other, so only one is seen. Say they are the same, or draw just one."));
                }
            }
        }
        return notes;
    }

    /// <summary>A sort longer than this loses viewers: fewer items, or a faster speed.</summary>
    public const double LongestSort = 45;

    /// <summary>Structure scenes that will be hard to follow: a sort that runs too long, or cells too many to read.</summary>
    public static IReadOnlyList<ContentNote> StructureNotes(VideoComposition c)
    {
        var notes = new List<ContentNote>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (c.Scenes[i].Kind != SceneKind.Structure || c.Scenes[i].Structure is not { } st || Structures.Problems(st, "").Any()) continue;
            string at = $"Scene {i + 1}";
            if (st.Solve is { } solve && st.Type is StructureKind.Table or StructureKind.Calls or StructureKind.Graph)
            {
                var plan = Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());
                double seconds = plan.Moves.Count == 0 ? 0 : plan.Last - plan.Moves[0].Start;
                string shorter = st.Type == StructureKind.Graph ? "Use fewer nodes and edges" : "Use shorter words or a smaller \"n\"";
                if (seconds > LongestSort)
                    notes.Add(new(i, "structure", string.Create(CultureInfo.InvariantCulture,
                        $"{at}: solving \"{solve.ToString().ToLowerInvariant()}\" takes {seconds:0} s ({plan.Moves.Count} steps). {shorter}, or give \"speed\" a smaller number of seconds.")));
            }
            if (st.Sort is { } sort)
            {
                var plan = Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());
                double seconds = plan.Moves.Count == 0 ? 0 : plan.Last - plan.Moves[0].Start;
                if (seconds > LongestSort)
                    notes.Add(new(i, "structure", string.Create(CultureInfo.InvariantCulture,
                        $"{at}: the {sort.ToString().ToLowerInvariant()} sort of {st.Items.Count} items takes {seconds:0} s ({plan.Moves.Count(m => m.Action == StructureAction.Compare)} comparisons). Sort 6 to 8 items, or give \"speed\" a smaller number of seconds.")));
            }
            if (st.Items.Count > 12 && st.Type is StructureKind.Array or StructureKind.Queue or StructureKind.List)
                notes.Add(new(i, "structure", $"{at}: {st.Items.Count} items in a row make small cells, hard to read on a phone. Show 12 or fewer."));
        }
        return notes;
    }

    // ------------------------------------------------------------------ too much at once

    /// <summary>More than this many things moving at once is hard to follow.</summary>
    public const int MostAtOnce = 3;

    /// <summary>
    /// Moments when more than <see cref="MostAtOnce"/> things move or appear at once (a change of scene, a zoom, the
    /// pointer, typing, points, labels, countdowns, console lines, a code change): the eye cannot follow them all. The
    /// busiest few are listed, with what moves.
    /// </summary>
    public static IReadOnlyList<ContentNote> Busy(CompositionTimeline t) => BusyMoments(t).Concat(Celebrations(t.Composition)).ToList();

    /// <summary>A tick or sparkles for the best moments, in so many scenes that they no longer mean anything.</summary>
    private static IEnumerable<ContentNote> Celebrations(VideoComposition c)
    {
        var scenes = Enumerable.Range(0, c.Scenes.Count).Where(i => c.Scenes[i].Celebrate is { Length: > 0 }).ToList();
        if (scenes.Count <= Math.Max(3, c.Scenes.Count / 15)) yield break;
        yield return new(scenes[0], "celebrate", $"{scenes.Count} scenes celebrate with a tick or sparkles ({string.Join(", ", scenes.Take(8).Select(i => i + 1))}{(scenes.Count > 8 ? " …" : "")}): keep it for the two or three best moments.");
    }

    /// <summary>The most shortcuts shown at once in one place (the renderer leaves older ones out).</summary>
    public const int MostShortcuts = 3;

    /// <summary>
    /// Shortcuts that come too fast to follow: one that starts before the keys of the one before are all pressed, and
    /// moments when more than <see cref="MostShortcuts"/> show at once in one place (the oldest are left out).
    /// </summary>
    public static IReadOnlyList<ContentNote> Shortcuts(CompositionTimeline t)
    {
        var notes = new List<ContentNote>();
        var c = t.Composition;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var keys = c.Scenes[i].Overlays.Where(o => o.Type == OverlayType.Keys && !string.IsNullOrWhiteSpace(o.Text)).ToList();
            foreach (var o in keys.Where(o => o.Command is null && o.Program is not null && Text.ShortcutNames.Under(o) is null))
                notes.Add(new(i, "shortcuts", $"What \"{o.Text}\" does in \"{o.Program}\" is not known, so nothing stands under the keys: write its \"command\"."
                                              + (Text.ShortcutNames.Known(o.Program) is null ? $" Of this program only the shortcuts of all programs are known; the kinds are {string.Join(", ", Text.ShortcutNames.Named.Keys)}." : ""), o.Start));
            foreach (var place in keys.GroupBy(o => o.Place is TextPlace.Bottom or TextPlace.BottomRight or TextPlace.Center or TextPlace.Pointer ? o.Place : TextPlace.TopRight))
            {
                var list = place.OrderBy(o => o.Start).ToList();
                for (int k = 1; k < list.Count; k++)
                    if (list[k].Start < KeyStrokes.Done(list[k - 1].Text, list[k - 1].Start))
                        notes.Add(new(i, "shortcuts", $"\"{list[k].Text}\" starts before the keys of \"{list[k - 1].Text}\" are all pressed: leave about a second between shortcuts.", list[k].Start));
                foreach (var o in list)
                {
                    int together = list.Count(x => x.Start <= o.Start && t.OverlayEnd(i, x) > o.Start);
                    if (together > MostShortcuts)
                    {
                        notes.Add(new(i, "shortcuts", $"{together} shortcuts show at once when \"{o.Text}\" comes: only the newest {MostShortcuts} are shown. Give the others an \"end\".", o.Start));
                        break;
                    }
                }
            }
        }
        return notes;
    }

    private static IReadOnlyList<ContentNote> BusyMoments(CompositionTimeline t)
    {
        var c = t.Composition;
        var spans = new List<(double From, double To, string What)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            double start = t.Starts[i];
            double Seen(double action) => start + t.SeenTime(i, action);
            if (i > 0 && c.TransitionInto(i) != TransitionKind.Cut) spans.Add((start, start + t.TransitionLength(i), "the change of scene"));
            foreach (var z in s.Zooms)
            {
                spans.Add((Seen(Math.Max(0, z.Start)), Seen(Math.Max(0, z.Start)) + z.Ease, "a zoom"));
                if (z.End is { } e) spans.Add((Seen(e), Seen(e) + z.Ease, "a zoom"));
            }
            foreach (var o in s.Overlays.Where(o => o.Type is not (OverlayType.Blur or OverlayType.Pointer or OverlayType.Draw)))
                spans.Add((Seen(o.Start), Seen(o.Start) + (o.Type == OverlayType.Typing && o.Seconds is { } typing ? typing : 0.5),
                    o.Type switch { OverlayType.Countdown => "a countdown", OverlayType.Typing => "typing", OverlayType.Arrow => "an arrow", _ => "a label or mark" }));
            if (t.Hands[i] is { Visible: true } hand && !double.IsNaN(hand.Appear) && hand.Busy > hand.Appear)
                spans.Add((Seen(hand.Appear), Seen(hand.Busy), "the pointer"));
            if (s.Reveal && s.TypingSeconds is { } typed) spans.Add((Seen(0.3), Seen(0.3 + typed), "the code being typed"));
            for (int k = 0; k < s.Points.Count; k++) spans.Add((start + t.PointStart(i, k), start + t.PointStart(i, k) + 0.5, "a point"));
            if (t.Lesson(i)?.Diagram is { } drawn)
            {
                bool sequence = drawn.Rows.Count > 0;
                foreach (var at in drawn.Nodes)
                    spans.Add((Seen(at), Seen(at) + (sequence ? Sequences.ParticipantSeconds : drawn.Pen ? Diagrams.BoxSeconds : 0.5), sequence ? "a participant" : "a box of the diagram"));
                foreach (var at in drawn.Rows.Distinct()) spans.Add((Seen(at), Seen(at) + Sequences.MessageSeconds, "a message"));
                if (drawn.Pen) foreach (var at in drawn.Edges) spans.Add((Seen(at), Seen(at) + Diagrams.ArrowSeconds, "an arrow of the diagram"));
            }
            if (s.PunchIn is { } punch) spans.Add((Seen(punch.At), Seen(punch.At) + 0.5, "a punch-in"));
            if (t.Lesson(i) is { } lesson)
            {
                foreach (var row in lesson.Rows.Where(r => r.TypeEnd > r.TypeStart)) spans.Add((Seen(row.TypeStart), Seen(row.TypeEnd), "a command being typed"));
                foreach (var filter in lesson.Filters) spans.Add((Seen(filter.TypeStart), Seen(filter.Fold + LessonSchedule.FoldSeconds), "a filter being typed"));
                if (lesson.Family is FigurePlan sheet) foreach (var (from, to) in sheet.Sheet.Busy) spans.Add((Seen(from), Seen(to), $"a step of the {SceneFamilies.Of(s.Kind)?.Name} scene"));
                if (s.Kind == SceneKind.Memory) foreach (var at in lesson.Steps.Skip(1)) spans.Add((Seen(at), Seen(at) + 0.6, "the memory diagram"));
                if (lesson.Structure is { } structurePlan)
                    foreach (var move in structurePlan.Moves) spans.Add((Seen(move.Start), Seen(move.End), "the structure changing"));
                if (lesson.Chart is { } chartTimes)
                {
                    spans.Add((Seen(chartTimes.BuildStart), Seen(chartTimes.BuildEnd), "the chart building in"));
                    foreach (var (from, _) in chartTimes.Callouts) spans.Add((Seen(from), Seen(from) + 0.5, "a value called out"));
                    if (chartTimes.Trend is { } trendAt) spans.Add((Seen(trendAt), Seen(trendAt) + ChartTimes.TrendSeconds, "the trend line"));
                }
                if (s.Kind == SceneKind.Math)
                {
                    foreach (var at in lesson.Steps.Skip(1)) spans.Add((Seen(at), Seen(at) + 0.8, "a line of working"));
                    foreach (var p in lesson.Parts)
                    {
                        if (p.Show is { } shown) spans.Add((Seen(shown), Seen(shown) + 0.5, "a part of the formula"));
                        if (p.Mark is { } marked) spans.Add((Seen(marked), Seen(marked) + 0.5, "a part of the formula being marked"));
                    }
                    foreach (var w in lesson.Wipes) spans.Add((Seen(w.At), Seen(w.At) + CompositionTimeline.WipeSeconds, "the duster wiping the board"));
                }
                foreach (var f in lesson.Focus) spans.Add((Seen(f.Start), Seen(f.Start) + 0.6, "a line being marked"));
                if (lesson.Diff is { } diff) spans.Add((Seen(diff.ChangeAt), Seen(diff.ChangeAt) + 1.2, "the code change"));
            }
        }
        foreach (var (_, at) in t.TermTimes()) if (at is { } when) spans.Add((when, when + 0.5, "a key term label"));
        if (spans.Count == 0) return Array.Empty<ContentNote>();

        // Every tenth of a second: what moves. Runs of too much are kept, the busiest first.
        var runs = new List<(double From, double To, List<string> What)>();
        double end = spans.Max(x => x.To);
        for (double now = 0; now <= end; now += 0.1)
        {
            var moving = spans.Where(x => x.From <= now && now < x.To).Select(x => x.What).ToList();
            if (moving.Count <= MostAtOnce) continue;
            if (runs.Count > 0 && now - runs[^1].To < 0.15)
            {
                var last = runs[^1];
                runs[^1] = (last.From, now, moving.Count > last.What.Count ? moving : last.What);
            }
            else runs.Add((now, now, moving));
        }
        var notes = new List<ContentNote>();
        foreach (var (from, _, what) in runs.OrderByDescending(r => r.What.Count).ThenBy(r => r.From).Take(5).OrderBy(r => r.From))
        {
            int scene = 0;
            while (scene + 1 < t.Starts.Count && t.Starts[scene + 1] <= from) scene++;
            var named = what.GroupBy(w => w).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} × {g.Key.Replace("a ", "", StringComparison.Ordinal)}").ToList();
            string list = named.Count == 1 ? named[0] : string.Join(", ", named.Take(named.Count - 1)) + " and " + named[^1];
            notes.Add(new(scene, "busy", string.Create(CultureInfo.InvariantCulture,
                $"At {(int)(from / 60)}:{from % 60:00.0} (scene {scene + 1}), {what.Count} things move at once: {list}. Let one finish before the next starts."), from));
        }
        return notes;
    }

    // ------------------------------------------------------------------ spelling

    /// <summary>
    /// Words the viewer reads or hears that the spelling checker does not know (titles, captions, points, labels,
    /// notes, narration and key term meanings), each once with the scenes it is in and a better form. Code and what
    /// is shown in consoles are left out, and so are the words they use (names in the code), key terms, words with
    /// how they are said, names in capitals, and words with digits or capitals inside (WriteLine, UTF8).
    /// </summary>
    /// <param name="check">The spelling checker; null when there is none (nothing is reported).</param>
    public static IReadOnlyList<ContentNote> Misspellings(VideoComposition c, Func<string, IReadOnlyList<Misspelling>>? check, int most = 15)
    {
        if (check is null) return Array.Empty<ContentNote>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Know(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { foreach (Match m in Word().Matches(text)) foreach (var part in m.Value.Split('-', '.')) known.Add(part); }
            catch (RegexMatchTimeoutException) { }
        }
        foreach (var s in c.Scenes)
        {
            Know(s.Code); Know(s.Before); Know(s.Prompt);
            foreach (var step in s.Steps) { Know(step.Command); if (step.Output is { } lines) Know(string.Join("\n", lines)); }
            foreach (var n in s.Nodes) { Know(n.Title); foreach (var l in n.Lines) Know(l); }
            if (s.Kind is SceneKind.Code or SceneKind.Terminal) Know(s.Title);   // a file or window name
        }
        foreach (var term in c.Terms ?? new()) { Know(term.Term); Know(term.Say); }
        foreach (var word in c.Voice.Pronounce?.Keys ?? Enumerable.Empty<string>()) Know(word);

        var found = new Dictionary<string, (string? Better, bool Repeated, SortedSet<int> Scenes)>(StringComparer.Ordinal);
        void Read(int? scene, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = Regex.Replace(MathInText.Without(text), @"\[[^\]]*\]|`[^`]*`|" + Link, m => new string(' ', m.Length), RegexOptions.CultureInvariant, Text.PatternTime.Span);
            IReadOnlyList<Misspelling> slips;
            try { slips = check(text); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return; }
            foreach (var slip in slips)
            {
                if (slip.Start < 0 || slip.Start + slip.Length > text.Length) continue;
                string word = text.Substring(slip.Start, slip.Length);
                if (!slip.Repeated && (Ignored(word, known) || Command(text, slip.Start))) continue;
                // Letters spelled out ("D D", "S L H") and operators said aloud ("b plus plus") are said twice on purpose.
                if (slip.Repeated && (word.Length == 1 || word.Equals("plus", StringComparison.OrdinalIgnoreCase) || word.Equals("minus", StringComparison.OrdinalIgnoreCase))) continue;
                string key = slip.Repeated ? word.ToLowerInvariant() + " " + word.ToLowerInvariant() : word;
                if (!found.TryGetValue(key, out var seen)) found[key] = seen = (slip.Suggestion, slip.Repeated, new SortedSet<int>());
                seen.Scenes.Add(scene is { } i ? i + 1 : 0);
            }
        }
        Read(null, c.Title);
        Read(null, c.Description);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind is not (SceneKind.Code or SceneKind.Terminal)) Read(i, s.Title);
            Read(i, s.Rule); Read(i, s.Subtitle); Read(i, s.Caption); Read(i, VoiceMarks.Words(s.Narration)); Read(i, s.Description); Read(i, s.Chapter);
            foreach (var p in s.Points) Read(i, p.Text);
            foreach (var o in s.Overlays.Where(o => o.Type != OverlayType.Typing)) Read(i, o.Text);
            foreach (var step in s.Steps) Read(i, step.Note);
        }
        foreach (var term in c.Terms ?? new()) Read(null, term.Meaning);

        var notes = new List<ContentNote>();
        foreach (var (word, (better, repeated, scenes)) in found.OrderBy(x => x.Value.Scenes.Min()).ThenBy(x => x.Key, StringComparer.Ordinal).Take(most))
        {
            string where = string.Join(", ", scenes.Select(n => n == 0 ? "the title or terms" : "scene " + n.ToString(CultureInfo.InvariantCulture)));
            int? first = scenes.Min() is > 0 and var n0 ? n0 - 1 : null;
            notes.Add(new(first, "spelling", repeated ? $"\"{word}\" ({where}): a word is written twice."
                : better is { Length: > 0 } ? $"\"{word}\" ({where}): did you mean \"{better}\"?" : $"\"{word}\" ({where}) is not a word the spelling checker knows."));
        }
        if (found.Count > most) notes.Add(new(null, "spelling", $"…and {found.Count - most} more words like these."));
        return notes;
    }

    /// <summary>A link: its parts are not words of the video's prose.</summary>
    private const string Link = @"(?i)\b(?:https?://|www\.)\S+";

    /// <summary>A command or an option, not a word: "!gcroot", "$HOME", "%PATH%", " -stat".</summary>
    private static bool Command(string text, int start) =>
        start > 0 && (text[start - 1] is '!' or '$' or '%' or '\\'
            || text[start - 1] == '-' && (start == 1 || char.IsWhiteSpace(text[start - 2])));

    private static bool Ignored(string word, HashSet<string> known)
    {
        if (known.Contains(word) || word.Any(char.IsDigit) || word.Any(ch => ch is '_' or '#' or '+' or '.' or '/' or '\\' or '@')) return true;
        // A name from the code said as a plural or with "'s": "ints", "structs", "the struct's fields".
        foreach (var ending in new[] { "'s", "\u2019s", "es", "s" })
            if (word.Length > ending.Length + 1 && word.EndsWith(ending, StringComparison.OrdinalIgnoreCase) && known.Contains(word[..^ending.Length])) return true;
        if (word.Length > 1 && word.All(ch => !char.IsLetter(ch) || char.IsUpper(ch))) return true;   // a name in capitals (HTML)
        return word.Skip(1).Any(char.IsUpper);                                                          // capitals inside (WriteLine, eBook)
    }

    // ------------------------------------------------------------------ terms written two ways

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}\-.#+]*[\p{L}\p{N}#+]|[\p{L}\p{N}]", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Word();

    /// <summary>
    /// A form of a word written so for weight, not a second spelling: a long word in capitals; a short one ("KIND
    /// decides WHERE") when the word is written in small letters at least as often (if not, it may be a name such as
    /// JSON, and two ways of it count); and a word with one capital near its start, a memory hook that spells a word ("eXtra" for the
    /// X of B.O.X.). A capital further in ("dataBase") is still a second spelling.
    /// </summary>
    private static bool ForWeight(string form, Dictionary<string, SortedSet<int>> seen)
    {
        var others = seen.Keys.Where(o => o != form && string.Equals(o, form, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count == 0) return false;
        var letters = form.Where(char.IsLetter).ToList();
        if (letters.All(char.IsUpper))
        {
            if (form.Length > 5) return true;
            int small = others.Where(o => o.Skip(1).All(ch => !char.IsLetter(ch) || char.IsLower(ch))).Select(o => seen[o].Count).DefaultIfEmpty(0).Max();
            return letters.Count >= 2 && small >= seen[form].Count;
        }
        int capital = form.Select((ch, k) => char.IsUpper(ch) ? k : -1).Where(k => k >= 0).DefaultIfEmpty(-1).Max();
        return form.Count(char.IsUpper) == 1 && capital is 1 or 2 && others.Any(o => !o.Any(char.IsUpper));
    }

    /// <summary>
    /// Words written two ways in the video's words (titles, captions, narration, notes and key terms; never code):
    /// "UTF-8" and "UTF8", "JavaScript" and "Javascript", "e-mail" and "email". A capital at the start of a sentence
    /// and words in capitals for weight are not counted.
    /// </summary>
    public static IReadOnlyList<ContentNote> Spellings(VideoComposition c)
    {
        var forms = new Dictionary<string, Dictionary<string, SortedSet<int>>>(StringComparer.Ordinal);
        void Read(int? scene, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = Regex.Replace(MathInText.Without(text), @"\[[^\]]*\]|" + Link, " ", RegexOptions.CultureInvariant, Text.PatternTime.Span);   // [pause] and the like, and links
            try
            {
                foreach (Match m in Word().Matches(text))
                {
                    string form = m.Value.TrimEnd('.');
                    string key = new(form.ToLowerInvariant().Where(ch => ch is not ('-' or '.')).ToArray());
                    if (key.Length < 4 || !key.Any(char.IsLetter)) continue;
                    if (!forms.TryGetValue(key, out var seen)) forms[key] = seen = new(StringComparer.Ordinal);
                    if (!seen.TryGetValue(form, out var scenes)) seen[form] = scenes = new();
                    scenes.Add(scene is { } i ? i + 1 : 0);
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        Read(null, c.Title);
        Read(null, c.Description);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            Read(i, s.Title); Read(i, s.Rule); Read(i, s.Subtitle); Read(i, s.Caption); Read(i, s.Source); Read(i, VoiceMarks.Words(s.Narration)); Read(i, s.Description); Read(i, s.Chapter);
            foreach (var p in s.Points) Read(i, p.Text);
            foreach (var o in s.Overlays) Read(i, o.Text);
            foreach (var step in s.Steps) Read(i, step.Note);
            foreach (var layer in s.Layers?.Items ?? new()) { Read(i, layer.Name); Read(i, layer.Note); }
            Read(i, s.Layers?.Request?.Text); Read(i, s.Layers?.Request?.Answer);
            foreach (var station in s.Flow?.Stations ?? new()) Read(i, station.Name);
            Read(i, s.Flow?.Unit);
            foreach (var family in SceneFamilies.All) foreach (var words in family.Words(s)) Read(i, words);
        }
        foreach (var term in c.Terms ?? new()) { Read(null, term.Term); Read(null, term.Meaning); }

        var notes = new List<ContentNote>();
        foreach (var (_, seen) in forms.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            // The same word with only its first letter changed (a sentence's start), or in capitals for weight, is one form.
            var distinct = seen.Keys.Where(f => !ForWeight(f, seen))
                .GroupBy(f => char.ToLowerInvariant(f[0]) + f[1..], StringComparer.Ordinal).Select(g => g.OrderByDescending(f => seen[f].Count).First()).ToList();
            if (distinct.Count < 2) continue;
            var order = distinct.OrderByDescending(f => seen[f].Count).ToList();
            string Scenes(string f) => string.Join(", ", seen[f].Select(n => n == 0 ? "the title or terms" : "scene " + n.ToString(CultureInfo.InvariantCulture)));
            notes.Add(new(null, "spelling", $"\"{order[0]}\" ({Scenes(order[0])}) is also written " +
                string.Join(" and ", order.Skip(1).Select(f => $"\"{f}\" ({Scenes(f)})")) + ": choose one way."));
        }
        return notes;
    }
}
