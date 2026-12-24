using System.Text.RegularExpressions;
using ClickTrail.Core.Text;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Privacy;

/// <summary>Kinds of private information ClickTrail looks for.</summary>
public enum SensitiveKind
{
    Email,
    Phone,
    IpAddress,
    Identifier,
    BankAccount,
    CardNumber,
    ApiKey,
    AccessToken,
    ConnectionSecret,
    SignedLink,
    CustomTerm,
    PasswordField,
    AccountName,
}

/// <summary>Whether names of accounts are looked for in a text.</summary>
public enum AccountSearch
{
    Off,
    /// <summary>Only the names of this computer's own account: in a program's code, words such as "account" name something else.</summary>
    OwnNames,
    /// <summary>Also what stands after words such as "Signed in as" and "Subscription:".</summary>
    All,
}

/// <summary>A match in a piece of text: where it is and what it looks like.</summary>
public readonly record struct TextFinding(SensitiveKind Kind, int Start, int Length);

/// <summary>
/// Offline pattern checks for private information in text (step text or text read from screenshots). Patterns with
/// a checksum (card numbers, bank accounts) are verified, so ordinary numbers are not reported. Every expression has
/// a time limit, so a hostile text cannot hang the app. A text that cannot be looked through in that time counts as private as a whole.
/// </summary>
public static class SensitiveText
{
    private static readonly TimeSpan Limit = PatternTime.Span;
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static (SensitiveKind, Regex, bool)[] Build() => Raw.Select(r => (r.Kind, r.Pattern, ReferenceEquals(r.Pattern, GenericKey))).ToArray();

    private static readonly Regex GenericKey = new(@"(?i)\b(?:api[_ -]?key|secret|client[_ -]?secret|token|bearer)\b\s*[:=]?\s*[""']?(?<secret>[A-Za-z0-9_\-./+=]{16,})", Opts, Limit);

    private static readonly (SensitiveKind Kind, Regex Pattern)[] Raw =
    {
        (SensitiveKind.Email, new(@"(?<![\w.+-])[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9-]{1,63}(?:\.[A-Za-z0-9-]{1,63})*\.[A-Za-z]{2,24}\b", Opts, Limit)),
        (SensitiveKind.AccessToken, new(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", Opts, Limit)),
        // Well-known key shapes: prefixed secret keys, personal access tokens, cloud access key ids and chat bot tokens.
        (SensitiveKind.ApiKey, new(@"\b(?:(?:sk|rk)-(?:live-|test-|proj-)?[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|AKIA[0-9A-Z]{16}|ASIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35}|xox[abprs]-[A-Za-z0-9-]{10,}|glpat-[A-Za-z0-9_-]{20,})\b", Opts, Limit)),
        (SensitiveKind.ApiKey, GenericKey),
        (SensitiveKind.ConnectionSecret, new(@"(?i)\b(?:password|pwd|passwd|accountkey|sharedaccesskey|client_secret)\s*[=:]\s*[^;\s""']{4,}", Opts, Limit)),
        (SensitiveKind.SignedLink, new(@"(?i)[?&](?:sig|signature|x-amz-signature)=[A-Za-z0-9%/+=_-]{16,}", Opts, Limit)),
        (SensitiveKind.Identifier, new(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", Opts, Limit)),
        (SensitiveKind.IpAddress, new(@"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![\d.])", Opts, Limit)),
        (SensitiveKind.IpAddress, new(@"(?<![\w:])(?:[0-9a-fA-F]{1,4}:){7}[0-9a-fA-F]{1,4}(?![\w:])", Opts, Limit)),
        (SensitiveKind.BankAccount, new(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?\b", Opts, Limit)),
        // Never next to letters (a hex number such as 0x0000000000000190 is not a card).
        (SensitiveKind.CardNumber, new(@"(?<![\w-])(?:\d[ -]?){12,18}\d(?![\w-])", Opts, Limit)),
        (SensitiveKind.Phone, new(@"(?<![\w+])(?:\+\d{1,3}[ .-]?)?(?:\(\d{1,4}\)[ .-]?)?\d{2,5}(?:[ .-]\d{2,5}){1,4}(?!\w)|(?<![\w+])\+\d{9,15}(?!\w)", Opts, Limit)),
    };

    /// <summary>Patterns in order; Generic ones (a keyword followed by a value) lose to any precise finding they overlap.</summary>
    /// <remarks>Declared after <c>Raw</c> and <c>GenericKey</c>: static fields initialise in order.</remarks>
    private static readonly (SensitiveKind Kind, Regex Pattern, bool Generic)[] Patterns = Build();

    public static string Describe(SensitiveKind kind) => kind switch
    {
        SensitiveKind.Email => N("e-mail address"),
        SensitiveKind.Phone => N("phone number"),
        SensitiveKind.IpAddress => N("IP address"),
        SensitiveKind.Identifier => N("identifier (GUID)"),
        SensitiveKind.BankAccount => N("bank account number"),
        SensitiveKind.CardNumber => N("card number"),
        SensitiveKind.ApiKey => N("API key or secret"),
        SensitiveKind.AccessToken => N("access token"),
        SensitiveKind.ConnectionSecret => N("password in a connection string"),
        SensitiveKind.SignedLink => N("signed link"),
        SensitiveKind.CustomTerm => N("word from your list"),
        SensitiveKind.PasswordField => N("password field"),
        SensitiveKind.AccountName => N("account name"),
        _ => N("private information"),
    };

    /// <summary>All findings in <paramref name="text"/>, longest first where they overlap, without duplicates.</summary>
    public static IReadOnlyList<TextFinding> Find(string? text, IReadOnlyList<string>? customTerms = null, AccountSearch accounts = AccountSearch.All)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<TextFinding>();
        var found = Within(text.Length <= Most ? text : text[..Most], customTerms, accounts);
        // The rest of a very long text comes in parts that reach into each other, so that nothing is cut in two.
        for (int from = Most - Shared; from + Shared < text.Length; from += Most - Shared)
            foreach (var (f, generic) in Within(text.Substring(from, Math.Min(Most, text.Length - from)), customTerms, accounts))
                found.Add((f with { Start = f.Start + from }, generic));
        // Keep the longest of overlapping findings (an e-mail inside a connection string is reported once).
        var result = new List<TextFinding>();
        foreach (var f in found.OrderBy(x => x.Generic).ThenByDescending(x => x.F.Length).ThenBy(x => x.F.Start).Select(x => x.F))
            if (!result.Any(r => f.Start < r.Start + r.Length && r.Start < f.Start + f.Length)) result.Add(f);
        return result.OrderBy(f => f.Start).ToList();
    }

    /// <summary>The longest text that is looked through at once, and what two parts of a longer one have in common.</summary>
    private const int Most = 200_000, Shared = 2_000;

    private static List<(TextFinding F, bool Generic)> Within(string text, IReadOnlyList<string>? customTerms, AccountSearch accounts)
    {
        var found = new List<(TextFinding F, bool Generic)>();
        foreach (var (kind, pattern, generic) in Patterns)
        {
            if (Matches(pattern, text) is not { } matches) return Whole(kind);
            foreach (Match m in matches)
                // A keyword and a value: the value alone is weighed, so the letters of "token" do not make
                // "Token: 0000000002000003" (a number a debugger prints) look like a key.
                if (Accept(kind, m.Groups["secret"] is { Success: true } secret ? secret.Value : m.Value, generic))
                    found.Add((new TextFinding(kind, m.Index, m.Length), generic));
        }
        foreach (var term in customTerms ?? Array.Empty<string>())
        {
            if (CustomPattern(term) is not { } re) continue;
            if (Matches(re, text) is not { } matches) return Whole(SensitiveKind.CustomTerm);
            foreach (Match m in matches)
                if (m.Length > 0) found.Add((new TextFinding(SensitiveKind.CustomTerm, m.Index, m.Length), false));
        }
        if (accounts != AccountSearch.Off && AccountNames.In(text, labels: accounts == AccountSearch.All) is { Count: > 0 } names)
        {
            // The number of an account looks like a phone's.
            found.RemoveAll(f => f.F.Kind == SensitiveKind.Phone && names.Any(n => n.Start <= f.F.Start && f.F.Start + f.F.Length <= n.Start + n.Length));
            foreach (var (start, length) in names) found.Add((new TextFinding(SensitiveKind.AccountName, start, length), false));
        }
        return found;

        // Nobody knows what is in a text that cannot be looked through.
        List<(TextFinding, bool)> Whole(SensitiveKind kind) => new() { (new TextFinding(kind, 0, text.Length), false) };
    }

    /// <summary>All places of a pattern in a text; null when the time is not enough for them.</summary>
    private static MatchCollection? Matches(Regex pattern, string text) => PatternTime.Twice<MatchCollection?>(() =>
    {
        var all = pattern.Matches(text);
        _ = all.Count;   // looks for all of them now
        return all;
    }, () => null);

    /// <summary>
    /// Patterns made from custom entries, kept: every piece of text is checked against every entry (up to 200), and
    /// making a pattern costs far more than using one. A pattern is safe to use from several threads at once.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex?> Made = new(StringComparer.Ordinal);

    /// <summary>A custom entry is a plain word or phrase (case-insensitive), or a pattern written as /pattern/.</summary>
    public static Regex? CustomPattern(string? term)
    {
        if (string.IsNullOrWhiteSpace(term)) return null;
        if (Made.TryGetValue(term, out var made)) return made;
        if (Made.Count >= 2048) Made.Clear();   // lists change rarely: far more entries than one list means old ones
        return Made[term] = MakePattern(term);
    }

    private static Regex? MakePattern(string term)
    {
        var t = term.Trim();
        try
        {
            if (t.Length > 2 && t[0] == '/' && t[^1] == '/')
            {
                const RegexOptions own = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
                // Some patterns take for ever on an ordinary sentence. This way of looking never does, but it cannot do all that a pattern may ask.
                try { return new Regex(t[1..^1], own | RegexOptions.NonBacktracking, Limit); }
                catch (NotSupportedException) { return new Regex(t[1..^1], own, TimeSpan.FromSeconds(1)); }
            }
            if (t.Length < 2) return null;
            return new Regex(@"(?<!\w)" + Regex.Escape(t) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Limit);
        }
        catch (ArgumentException)
        {
            return null; // an invalid pattern is ignored (Settings reports it)
        }
    }

    private static bool Accept(SensitiveKind kind, string value, bool generic)
    {
        string digits = new(value.Where(char.IsDigit).ToArray());
        return kind switch
        {
            SensitiveKind.CardNumber => digits.Length is >= 13 and <= 19 && digits[0] != '0' && Luhn(digits) && digits.Distinct().Count() > 1,
            SensitiveKind.BankAccount => IbanValid(value),
            SensitiveKind.Phone => digits.Length is >= 9 and <= 15 && !LooksLikeDateOrVersion(value),
            SensitiveKind.IpAddress => value != "0.0.0.0" && !value.StartsWith("127.", StringComparison.Ordinal),
            SensitiveKind.ApiKey => !generic || (value.Count(char.IsLetter) >= 4 && value.Count(char.IsDigit) >= 2),
            _ => true,
        };
    }

    private static bool LooksLikeDateOrVersion(string v) =>
        Regex.IsMatch(v, @"^\d{1,4}[./-]\d{1,2}[./-]\d{1,4}$", RegexOptions.None, Limit) || v.Count(c => c == '.') >= 3;

    public static bool Luhn(string digits)
    {
        int sum = 0;
        bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (dbl) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
            dbl = !dbl;
        }
        return sum % 10 == 0;
    }

    public static bool IbanValid(string value)
    {
        var s = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (s.Length is < 15 or > 34) return false;
        var rearranged = s[4..] + s[..4];
        int mod = 0;
        foreach (char c in rearranged)
        {
            if (char.IsDigit(c)) mod = (mod * 10 + (c - '0')) % 97;
            else if (c is >= 'A' and <= 'Z') { int n = c - 'A' + 10; mod = (mod * 100 + n) % 97; }
            else return false;
        }
        return mod == 1;
    }

    /// <summary>A hint that shows what was found without repeating it: "jo•••om".</summary>
    public static string Preview(string value)
    {
        var v = value.Trim();
        if (v.Length <= 4) return new string('•', v.Length);
        int keep = v.Length >= 12 ? 2 : 1;
        return v[..keep] + "•••" + v[^keep..];
    }
}
