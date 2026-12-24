using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Privacy;

/// <summary>
/// Finds the names of accounts, which have no shape of their own: by the words before them ("Signed in as", "Subscription:"),
/// by their place on a screen (beside or under such words, above an e-mail address), and by the names of this computer's
/// own account.
/// </summary>
public static class AccountNames
{
    private static readonly TimeSpan Limit = PatternTime.Span;
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase;

    // "Account name", "Subscription ID": what follows is always about somebody.
    private static readonly string Exact =
        @"(?:billing[ ]account|account|subscription|tenant|directory|organi[sz]ation|customer|project|management[ ]group|workspace|resource[ ]group)[ ]?(?:name|id|number|alias)"
        + @"|user[ ]?(?:name|id)|sign[ -]?in[ ]name|login[ ]name|(?:account|resource|subscription)[ ]owner|(?:primary|default|initial)[ ]domain|cost[ ]cent(?:er|re)|billed[ ]to|owned[ ]by|created[ ]by|"
        + AccountWords.Exact;
    // "Account", "Directory": only with a colon, because menus say these words too.
    private static readonly string Bare = "billing[ ]account|account|subscription|tenant|directory|organi[sz]ation|customer|user|owner|login|workspace|" + AccountWords.Bare;
    private static readonly string As = "(?:signed|logged|logging)[ -](?:in|on)[ ](?:as|with)|sign[ ]in[ ]as|acting[ ]as|impersonating|" + AccountWords.As;
    private static readonly string Moved = $@"(?:\s*\((?:move|change|edit|switch|{AccountWords.Moved})\))?";
    /// <summary>No letter follows. (The usual sign for the end of a word does not know the vowels of Hindi.)</summary>
    private const string Ends = @"(?![\p{L}\p{M}\p{N}_])";

    /// <summary>The words before a name, and the name itself, in one line of text; in data the words and the name stand in quotes.</summary>
    private static readonly Regex InLine = new(
        $@"(?<![\p{{L}}\p{{M}}\p{{N}}_])(?:(?<as>{As})\s*:?|(?:{Exact}){Moved}(?:""\s*:\s*""|\s*:)|(?:{Bare}){Moved}\s*:)\s*(?<name>[^\s""'“”‘’«»<>|;,()\[\]{{}}=:][^""“”«»<>|;,()\[\]{{}}\r\n:]{{0,63}})",
        Opts, Limit);

    /// <summary>The name before such words, as Hindi has it. (A word has an end: a very long line without a blank would else be read again from each of its signs on.)</summary>
    private static readonly Regex Before = new($@"(?<![\p{{L}}\p{{M}}\p{{N}}_])(?<name>(?:(?>[^\s""“”„‚«»|;,()\[\]{{}}:।]{{1,100}})[ ]){{0,3}}(?>[^\s""“”„‚«»|;,()\[\]{{}}:।]{{1,100}}))\s+(?:{AccountWords.AsBehind})", Opts, Limit);

    /// <summary>"ada @ contoso-prod" and "ada @ 1234-5678-9012": a user of an account.</summary>
    private static readonly Regex AtAccount = new(@"(?<![\w.@-])(?<name>[\p{L}\d][\w.+-]{1,40}\s@\s(?:\d{4}-\d{4}-\d{4}|\d{12}|[\p{L}\d]+(?:-[\p{L}\d]+)+))(?![\w-])", Opts, Limit);

    private static readonly Regex OnlyExact = new($@"^\s*(?:{Exact}){Moved}\s*[*:]?\s*[*]?\s*$", Opts, Limit);
    private static readonly Regex OnlyBare = new($@"^\s*(?:(?:{Bare}){Moved}\s*:|(?:{As})\s*:?)\s*$", Opts, Limit);
    /// <summary>Another heading or a word of the page stands where the name would be.</summary>
    private static readonly Regex AnyLabel = new(
        $@"^\s*(?:{Exact}|{Bare}|{As}|location|region|status|state|type|plan|tags?|created|updated|modified|roles?|service|settings|details|overview|properties|e-?mail(?:[ ]address)?|phone(?:[ ]number)?|address|country|date|time|amount|price|total|offer|currency|{AccountWords.Labels}){Moved}\s*[*:]?\s*$",
        Opts, Limit);
    private static readonly Regex Address = new(@"^[^@\s]{1,64}@[^@\s]+\.[A-Za-z]{2,24}$", Opts, Limit);

    /// <summary>Values that say nothing about anybody.</summary>
    private static readonly HashSet<string> Nobody = new(AccountWords.Nobody, StringComparer.OrdinalIgnoreCase)
    {
        "none", "all", "any", "n/a", "na", "new", "free", "basic", "standard", "premium", "pro", "trial", "active", "enabled", "disabled", "yes", "no", "on", "off", "true", "false", "null",
        "undefined", "unknown", "default", "required", "optional", "string", "int", "integer", "guid", "object", "text", "number", "personal", "business", "enterprise", "team", "shared", "global",
        "all accounts", "all subscriptions", "all directories", "all users", "no subscription", "not set", "not signed in", "guest", "anonymous", "everyone", "me", "you", "self",
        "settings", "details", "overview", "profile", "password", "sign out", "sign in", "log out", "log in", "manage", "change", "edit", "switch", "add", "create", "select", "search", "help", "name", "type", "id",
    };
    /// <summary>What asks for a name, and what is a file or a piece of code.</summary>
    private static readonly Regex Asking = new(
        $@"^(?:select|choose|enter|type|search|filter|add|create|pick|please|your|the|a|an|this|my|{AccountWords.Asking}){Ends}|(?:^|\s)(?:{AccountWords.AskingAtEnd})$|\.\.\.|…|[(){{}}$<>=/\\]|^\W+$", Opts, Limit);
    /// <summary>Lines of an account's menu that stand next to an address and are no names.</summary>
    private static readonly Regex Menu = new(
        @"\b(?:sign|log)[ -]?(?:in|out|off|on)\b|\b(?:accounts?|profile|settings?|preferences|password|security|billing|manage|switch|change|view|edit|add|help|support|contact|e-?mail|send|reply|invite|copy|from|to|cc|bcc|subject|address|role|status|directory|privacy|terms|language|theme|notifications?|sent|new|or|with|continue|next|back|welcome|hello|hi)\b"
        + $@"|(?<![\p{{L}}\p{{M}}\p{{N}}_])(?:{AccountWords.Menu}){Ends}",
        Opts, Limit);

    /// <summary>Where names of accounts stand in a text; the whole text when it cannot be looked through (see <see cref="PatternTime"/>).</summary>
    /// <param name="labels">Also after words such as "Account:"; off for a program's code, where such words name something else.</param>
    public static IReadOnlyList<(int Start, int Length)> In(string? text, bool labels = true) => string.IsNullOrWhiteSpace(text)
        ? Array.Empty<(int, int)>() : PatternTime.Twice<IReadOnlyList<(int, int)>>(() => Named(text, labels), () => new[] { (0, text.Length) });

    private static List<(int Start, int Length)> Named(string text, bool labels)
    {
        var found = new List<(int Start, int Length)>();
        foreach (Match m in AtAccount.Matches(text)) found.Add((m.Groups["name"].Index, m.Groups["name"].Length));
        if (labels)
            foreach (Match m in InLine.Matches(text))
            {
                var g = m.Groups["name"];
                string value = Cut(g.Value, sentence: m.Groups["as"].Success);
                // What a colon follows announces something itself.
                if (IsName(value) && !AnyLabel.IsMatch(value) && !(g.Index + value.Length < text.Length && text[g.Index + value.Length] == ':')) found.Add((g.Index, value.Length));
            }
        if (labels && text.AsSpan().ContainsAnyInRange('\u0900', '\u097F'))
            foreach (Match m in Before.Matches(text))
                if (IsName(m.Groups["name"].Value)) found.Add((m.Groups["name"].Index, m.Groups["name"].Length));
        foreach (var own in Own)
            if (SensitiveText.CustomPattern(own) is { } word)
                foreach (Match m in word.Matches(text)) found.Add((m.Index, m.Length));
        return found;
    }

    /// <summary>Only the name: two blanks or a dash between blanks end it, and in a sentence the first small word.</summary>
    private static string Cut(string value, bool sentence)
    {
        value = Regex.Split(value, @"\s{2,}|\s[-–—·•]\s|\t", RegexOptions.None, Limit)[0];
        if (sentence)
        {
            var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int n = 1;
            for (int next = 1; next < words.Length && next < 6; next++)
            {
                if (char.IsUpper(words[next][0]) || char.IsDigit(words[next][0])) n = next + 1;
                else if (!Between.Contains(words[next])) break;
            }
            value = string.Join(' ', words.Take(n));
        }
        return value.TrimEnd(' ', '.', ',', '\'', '’', '!', '?');
    }

    /// <summary>Small words inside people's names.</summary>
    private static readonly HashSet<string> Between = new(StringComparer.Ordinal) { "van", "von", "der", "den", "de", "da", "di", "du", "la", "le", "bin", "al", "el", "dos", "das", "del", "ten", "ter", "zu", "af", "av", "y", "e" };

    private static bool IsName(string value) =>
        value.Length is >= 2 and <= 64 && !Nobody.Contains(value) && !Asking.IsMatch(value) && value.Any(char.IsLetterOrDigit) && value.Split(' ').Length <= 7;

    /// <summary>
    /// Names of accounts on a screen: in its lines, right of or under the words before them, and right above an e-mail address
    /// that stands alone, as in the corner of a portal.
    /// </summary>
    public static IReadOnlyList<(PixelRect Area, string Text)> OnScreen(IReadOnlyList<OcrLine> lines)
    {
        // Words far apart are different things on a page, also when they were read as one line.
        var parts = lines.SelectMany(Apart).ToList();
        return PatternTime.Twice<IReadOnlyList<(PixelRect, string)>>(() => OnScreen(parts), () => parts.Select(p => (p.Box, p.Text)).ToList());
    }

    private static List<(PixelRect Area, string Text)> OnScreen(List<Piece> parts)
    {
        var given = new List<(PixelRect Area, string Text)>();
        foreach (var p in parts)
            foreach (var (start, length) in In(p.Text))
                Give(p.Place(start, length), p.Text.Substring(start, length));
        foreach (var label in parts)
        {
            bool address = Address.IsMatch(label.Text);
            if (!address && !OnlyExact.IsMatch(label.Text) && !OnlyBare.IsMatch(label.Text)) continue;
            double high = label.Box.Height;
            bool Near(double a, double b) => Math.Abs(a - b) <= high * 0.8;
            if (address)
            {
                // Above the address, on the same left or right edge or in its middle, about as large, and at most a line's height away.
                var above = parts.Where(p => p != label && p.Box.Bottom <= label.Box.Y + high * 0.4 && label.Box.Y - p.Box.Bottom <= high * 1.3
                        && (Near(p.Box.X, label.Box.X) || Near(p.Box.Right, label.Box.Right) || Near(p.Box.X + p.Box.Width / 2, label.Box.X + label.Box.Width / 2))
                        && p.Box.Height <= high * 2 && p.Box.Height >= high * 0.5)
                    .OrderByDescending(p => p.Box.Bottom).FirstOrDefault();
                if (above is not null && IsPerson(above.Text)) Give(above.Box, above.Text);
                // Under it, in capitals: the directory that a portal writes there.
                var below = parts.Where(p => p != label && p.Box.Y >= label.Box.Bottom - high * 0.4 && p.Box.Y - label.Box.Bottom <= high * 1.3
                        && (Near(p.Box.X, label.Box.X) || Near(p.Box.Right, label.Box.Right)) && p.Box.Height <= high * 1.5)
                    .OrderBy(p => p.Box.Y).FirstOrDefault();
                if (below is not null && below.Text.Split('(')[0].Trim() is var directory && IsPerson(directory) && directory.Any(char.IsUpper) && !directory.Any(char.IsLower)) Give(below.Box, below.Text);
                continue;
            }
            // First what stands to the right on the same line, then what stands under it: the headings of a table have other
            // headings beside them and their values under them.
            var right = parts.Where(p => p != label && p.Box.X >= label.Box.Right && p.Box.X - label.Box.Right <= high * 22
                    && Math.Abs(p.Box.Y + p.Box.Height / 2.0 - (label.Box.Y + high / 2)) <= high * 0.6)
                .OrderBy(p => p.Box.X).FirstOrDefault();
            var under = parts.Where(p => p != label && p.Box.Y >= label.Box.Bottom - high * 0.3 && p.Box.Y - label.Box.Bottom <= high * 1.6
                    && p.Box.X >= label.Box.X - high && p.Box.X <= label.Box.X + high * 2.5)
                .OrderBy(p => p.Box.Y).FirstOrDefault();
            if (right is not null && IsValue(right.Text)) Give(right.Box, right.Text);
            else if (under is not null && IsValue(under.Text)) Give(under.Box, under.Text);
        }
        return given;

        void Give(PixelRect area, string text)
        {
            if (!area.IsEmpty && !given.Any(g => g.Area.Union(area) == g.Area)) given.Add((area, text));
        }
        static bool IsValue(string text) => text.TrimStart(':', ' ') is var value && IsName(value) && !AnyLabel.IsMatch(value) && !OnlyExact.IsMatch(value);
        static bool IsPerson(string text) => IsName(text) && text.Length <= 40 && text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 4
            && !text.Contains('@') && !Menu.IsMatch(text) && !AnyLabel.IsMatch(text) && text.Any(char.IsLetter);
    }

    private sealed record Piece(string Text, PixelRect Box, IReadOnlyList<OcrWord> Words)
    {
        /// <summary>Where a part of the text stands.</summary>
        public PixelRect Place(int start, int length)
        {
            PixelRect area = default;
            int at = 0;
            foreach (var w in Words)
            {
                if (at < start + length && start < at + w.Text.Length) area = area.Union(w.Bounds);
                at += w.Text.Length + 1;
            }
            return area;
        }
    }

    /// <summary>A line cut where a wide gap is: a table's columns, a label and its value.</summary>
    private static IEnumerable<Piece> Apart(OcrLine line)
    {
        var words = new List<OcrWord>();
        foreach (var word in line.Words)
        {
            if (words.Count > 0 && word.Bounds.X - words[^1].Bounds.Right > Math.Max(word.Bounds.Height, words[^1].Bounds.Height) * 1.6)
            {
                yield return Made(words);
                words = new();
            }
            words.Add(word);
        }
        if (words.Count > 0) yield return Made(words);
        static Piece Made(List<OcrWord> words) => new(string.Join(' ', words.Select(w => w.Text)), words.Select(w => w.Bounds).Aggregate((a, b) => a.Union(b)), words);
    }

    // ------------------------------------------------------------ this computer's own names

    /// <summary>Names that half of all computers have: they stand in texts that are about nobody.</summary>
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "user", "users", "guest", "test", "tester", "owner", "root", "default", "public", "system", "service", "local", "runner", "build", "agent", "home", "office",
        "work", "worker", "pc", "computer", "laptop", "desktop", "windows", "server", "client", "student", "teacher", "demo", "dev", "developer", "support", "info", "main", "container",
        "account", "name", "team", "data", "step", "steps", "click", "open", "save", "file", "hidden",
    };

    /// <summary>Tells the full name of the person signed in to this computer; given by the part of the program that can ask for it.</summary>
    public static Func<string?>? FullName { get; set; }

    private static IReadOnlyList<string>? _own;

    /// <summary>This computer's own names, asked for once: the sign-in name, the person's full name, and the computer's name.</summary>
    public static IReadOnlyList<string> Own
    {
        get => _own ??= Usable(new[] { Environment.UserName, Environment.MachineName, FullName?.Invoke() });
        internal set => _own = value;
    }

    /// <summary>Names worth looking for: not too short, and none that is also an everyday word on a screen.</summary>
    internal static IReadOnlyList<string> Usable(IEnumerable<string?> names) =>
        names.Select(n => n?.Trim() ?? "").Where(n => n.Length >= 3 && n[0] != '/' && n.Any(char.IsLetter) && !Common.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
