using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ClickTrail.Core.Updates;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Looking for a new version: what is asked, what is read from the answer, and what is said when it fails.</summary>
public sealed class UpdateCheckTests
{
    private sealed class Answers : HttpMessageHandler
    {
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Give = null!;
        public List<HttpRequestMessage> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked.Add(request); return Give(request, ct); }
        public static Answers Of(string body, HttpStatusCode code = HttpStatusCode.OK) => new() { Give = (_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") }) };
    }

    private static string Entry(string tag, string notes = "", string? page = null) => JsonSerializer.Serialize(new
    {
        html_url = page ?? UpdateCheck.Home + "/releases/tag/" + tag, tag_name = tag, published_at = "2026-12-22T20:15:50Z", body = notes, draft = false,
    });

    private const string Notes = """
        A release about speed. Videos are made faster.

        ## What's new in 2.3.0

        * **Videos are made faster**, most of all lessons with code and text. Only what changes
          is drawn again.
        * Playlists too, see the [user guide](https://example.com/guide).
        * `video check` looks at *more* places, and `file_name_two` stays as it is.

        ## Install or update

        1. Download one of the two files below.
           * **Setup-2.3.0.exe**, the setup program.

        ```
        Setup-2.3.0.exe --silent
        * not a point
        ```

        ## Check the download

        * `Setup-2.3.0.exe`: `a62dee74`
        """;

    [Fact]
    public async Task The_newest_version_is_read_with_what_is_new_in_it()
    {
        var answers = Answers.Of(Entry("v2.3.0", Notes));
        using var http = new HttpClient(answers);
        var newest = await UpdateCheck.LatestAsync(http);
        Assert.Equal(new Version(2, 3, 0), newest.Number);
        Assert.Equal(UpdateCheck.Home + "/releases/tag/v2.3.0", newest.Page);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 20, 15, 50, TimeSpan.Zero), newest.When);
        Assert.Equal(new[]
        {
            "Videos are made faster, most of all lessons with code and text. Only what changes is drawn again.",
            "Playlists too, see the user guide.",
            "video check looks at more places, and file_name_two stays as it is.",
        }, newest.News);
        Assert.True(newest.IsAfter(new Version(2, 0, 2, 0)));
        Assert.True(newest.IsAfter(new Version(2, 2, 9)));
        Assert.False(newest.IsAfter(new Version(2, 3, 0, 7)));   // the last number is only the build
        Assert.False(newest.IsAfter(new Version(3, 0)));
    }

    [Fact]
    public async Task The_question_says_nothing_about_the_person_or_the_computer()
    {
        var answers = Answers.Of(Entry("v1.0.0"));
        using var http = new HttpClient(answers);
        await UpdateCheck.LatestAsync(http);
        var asked = Assert.Single(answers.Asked);
        Assert.Equal(HttpMethod.Get, asked.Method);
        Assert.Equal("https", asked.RequestUri!.Scheme);
        Assert.Equal("", asked.RequestUri.Query);
        Assert.Null(asked.Content);
        // No version, no system, no name: only what the page needs to answer at all.
        Assert.Equal("ClickTrail", asked.Headers.UserAgent.ToString());
        Assert.Equal(new[] { "Accept", "User-Agent" }, asked.Headers.Select(h => h.Key).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("No list here. Only words.\n\nAnd a second paragraph.", "No list here. Only words.|And a second paragraph.")]
    [InlineData("Hello.\n\n## Fixed\n- One\n- Two\n\n## Thanks\n- To all", "One|Two")]
    [InlineData("## Fixed\n- One\n\n## New things\n1. First\n2. Second", "First|Second")]
    [InlineData("## What's new\n\nSome words first:\n\n* Only this", "Only this")]
    [InlineData("", "")]
    [InlineData("```\ncode\n```", "")]
    [InlineData("* <b>Bold</b> and ![a picture](x.png)", "Bold and a picture")]
    public void What_is_new_is_plain_text(string notes, string expected) => Assert.Equal(expected, string.Join("|", UpdateCheck.News(notes)));

    [Fact]
    public void Long_news_are_cut_to_what_a_window_can_show()
    {
        var news = UpdateCheck.News(string.Join("\n", Enumerable.Range(1, 40).Select(n => $"* Point {n} " + string.Join(" ", Enumerable.Repeat("word", 80)))) + "\n* " + new string('x', 400));
        Assert.Equal(UpdateCheck.MostNews, news.Count);
        Assert.All(news, n => { Assert.InRange(n.Length, 1, 240); Assert.EndsWith("word …", n); });
        Assert.InRange(UpdateCheck.News("* " + new string('x', 400))[0].Length, 1, 240);
    }

    [Theory]
    [InlineData("https://example.com/bad")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("https://github.com/someone-else/ClickTrail/releases/tag/v9.0.0")]
    [InlineData("https://github.com/andikatjacobdennis/ClickTrailFake/releases")]
    public void An_answer_never_leads_to_another_page(string page) => Assert.Equal(UpdateCheck.LatestPage, UpdateCheck.Read(Entry("v9.0.0", "", page)).Page);

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\":7}")]
    [InlineData("{\"tag_name\":\"newest\"}")]
    [InlineData("{\"tag_name\":\"v99999999999.1\"}")]
    public void An_answer_that_is_something_else_is_said_plainly(string json) =>
        Assert.Contains("could not be read", Assert.Throws<UpdateCheckException>(() => UpdateCheck.Read(json)).Message);

    [Fact]
    public async Task What_goes_wrong_is_said_in_plain_words()
    {
        async Task<string> Fails(Answers answers)
        {
            using var http = new HttpClient(answers);
            return (await Assert.ThrowsAsync<UpdateCheckException>(() => UpdateCheck.LatestAsync(http))).Message;
        }
        Assert.Contains("answered with 403", await Fails(Answers.Of("{}", HttpStatusCode.Forbidden)));
        Assert.Contains("connected to the internet", await Fails(new Answers { Give = (_, _) => throw new HttpRequestException("No such host is known") }));
        Assert.Contains("more than was asked for", await Fails(Answers.Of(new string(' ', 600 * 1024))));
        // Cancelling is not a fault.
        using var stop = new CancellationTokenSource();
        using var waiting = new HttpClient(new Answers { Give = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); } });
        var asking = UpdateCheck.LatestAsync(waiting, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
    }
}
