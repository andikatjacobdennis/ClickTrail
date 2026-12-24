using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Updates;

/// <summary>A version that was published: its number, what is new in it (plain text) and its page.</summary>
public sealed record PublishedVersion(Version Number, IReadOnlyList<string> News, string Page, DateTimeOffset? When)
{
    /// <summary>Whether it comes after the version in use.</summary>
    public bool IsAfter(Version mine) => Number.CompareTo(new Version(mine.Major, mine.Minor, Math.Max(0, mine.Build))) > 0;
}

/// <summary>
/// Looks up the newest published version of ClickTrail, only when it is asked to. The request says nothing about the
/// computer or its user. Nothing is downloaded and nothing is installed: the answer is a number, what is new, and a page.
/// </summary>
public static partial class UpdateCheck
{
    /// <summary>The project's page of versions; the only pages an answer may lead to are under it.</summary>
    public const string Home = "https://github.com/andikatjacobdennis/ClickTrail";
    public const string LatestPage = Home + "/releases/latest";
    public static readonly Uri Address = new("https://api.github.com/repos/andikatjacobdennis/ClickTrail/releases/latest");

    /// <summary>At most this many points of what is new are shown.</summary>
    public const int MostNews = 12;
    private const int MostBytes = 512 * 1024;

    /// <exception cref="UpdateCheckException">It could not be found out; the message says why in plain words.</exception>
    public static async Task<PublishedVersion> LatestAsync(HttpClient http, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, Address);
            ask.Headers.UserAgent.Add(new ProductInfoHeaderValue("ClickTrail", null));
            ask.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode) throw new UpdateCheckException(T($"The page of versions answered with {(int)answer.StatusCode}. Try again later."));
            using var from = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var all = new MemoryStream();
            var part = new byte[16 * 1024];
            for (int n; (n = await from.ReadAsync(part, limit.Token).ConfigureAwait(false)) > 0;)
            {
                all.Write(part, 0, n);
                if (all.Length > MostBytes) throw new UpdateCheckException(T("The page of versions sent more than was asked for."));
            }
            return Read(Encoding.UTF8.GetString(all.ToArray()));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UpdateCheckException(T("The page of versions did not answer in time. Try again later.")); }
        catch (Exception ex) when (ex is HttpRequestException or IOException) { throw new UpdateCheckException(T("The page of versions could not be reached. Is this computer connected to the internet?"), ex); }
    }

    /// <summary>Reads the answer: the name of the version is "v2.1.0".</summary>
    /// <exception cref="UpdateCheckException">It is not what is expected.</exception>
    public static PublishedVersion Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? Text(string name) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Text("tag_name") is not { } tag || Number().Match(tag) is not { Success: true } m || !Version.TryParse(m.Value, out var number)) throw new UpdateCheckException(T("The page of versions sent something that could not be read."));
            // A page somewhere else is never opened, whatever the answer says.
            var page = Text("html_url") is { } url && url.StartsWith(Home + "/", StringComparison.Ordinal) && Uri.TryCreate(url, UriKind.Absolute, out _) ? url : LatestPage;
            return new PublishedVersion(new Version(number.Major, number.Minor, Math.Max(0, number.Build)), News(Text("body") ?? ""), page,
                DateTimeOffset.TryParse(Text("published_at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : null);
        }
        catch (JsonException ex) { throw new UpdateCheckException(T("The page of versions sent something that could not be read."), ex); }
    }

    /// <summary>
    /// What is new, a point a line. Notes also say how to install and check the files, so it is the list under the heading
    /// that says "new", or the first list, or the first paragraphs when there is no list. Marks and links become plain text.
    /// </summary>
    internal static IReadOnlyList<string> News(string notes)
    {
        // The parts of the notes: a heading, whether there is a list under it, and its points or paragraphs.
        var parts = new List<(string Heading, bool List, List<string> Points)> { ("", false, new List<string>()) };
        bool code = false, open = false;
        foreach (var line in notes.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { code = !code; open = false; continue; }
            if (code) continue;
            if (line.StartsWith('#')) { parts.Add((Plain(line.TrimStart('#')), false, new List<string>())); open = false; continue; }
            if (string.IsNullOrWhiteSpace(line)) { open = false; continue; }
            var (heading, list, points) = parts[^1];
            bool point = Bullet().IsMatch(line);
            string text = Plain(Bullet().Replace(line, ""));
            if (text.Length == 0) continue;
            if (point && !list) { points.Clear(); parts[^1] = (heading, true, points); }
            // A point's text goes on over the lines after it.
            if (!point && open && points.Count > 0) points[^1] += " " + text;
            else if (point || !list) { points.Add(text); open = true; }
        }
        parts.RemoveAll(p => p.Points.Count == 0);
        if (parts.Count == 0) return Array.Empty<string>();
        int at = parts.FindIndex(p => p.List && NewWord().IsMatch(p.Heading));
        if (at < 0) at = Math.Max(0, parts.FindIndex(p => p.List));
        return parts[at].Points.Take(MostNews).Select(p => p.Length <= 240 ? p : p[..Math.Max(1, p.LastIndexOf(' ', 236))] + " …").ToList();
    }

    private static string Plain(string text) => Space().Replace(Marks().Replace(Tag().Replace(Link().Replace(text, "$1"), ""), ""), " ").Trim();

    [GeneratedRegex(@"\d+(?:\.\d+){1,3}", RegexOptions.CultureInvariant)] private static partial Regex Number();
    [GeneratedRegex(@"^\s*(?:[-*+]|\d+[.)])\s+", RegexOptions.CultureInvariant)] private static partial Regex Bullet();
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant)] private static partial Regex Link();
    [GeneratedRegex(@"<[^<>]{1,200}>", RegexOptions.CultureInvariant)] private static partial Regex Tag();
    [GeneratedRegex(@"\*\*|__|`|(?<!\w)[*_](?=\w)|(?<=\w)[*_](?!\w)", RegexOptions.CultureInvariant)] private static partial Regex Marks();
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)] private static partial Regex Space();
    [GeneratedRegex(@"\bnew\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex NewWord();
}

/// <summary>The newest version could not be found out.</summary>
public sealed class UpdateCheckException : Exception
{
    public UpdateCheckException(string message, Exception? inner = null) : base(message, inner) { }
}
