using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The optional text helper: how it asks, what never leaves the computer, and what happens when an answer is missing, cut
/// off or wrong. Every answer here is made up in the test; no address is ever asked.
/// </summary>
[Collection("Guide commands")] // they look for working folders left behind, so they run one after the other
public sealed class TextHelperTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static readonly TextHelperOptions Chat = new() { On = true, Address = "http://localhost:8080/v1/chat/completions", Model = "small-model" };
    private static readonly TextHelperOptions Messages = new() { On = true, Address = "https://models.example/v1/messages", Model = "big-model" };

    /// <summary>Stands in for a model: keeps what it is asked, and answers with what the test says.</summary>
    private sealed class Model(Func<Model, Dictionary<int, string>, object?> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, JsonObject Body, string Raw)> Asked { get; } = new();
        public int Count => Asked.Count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var raw = await request.Content!.ReadAsStringAsync(ct);
            var body = JsonNode.Parse(raw)!.AsObject();
            Asked.Add((request, body, raw));
            var messages = body["messages"]!.AsArray();
            var texts = JsonNode.Parse(messages[^1]!["content"]!.GetValue<string>())!["texts"]!.AsArray().ToDictionary(t => t!["id"]!.GetValue<int>(), t => t!["text"]!.GetValue<string>());
            bool chat = request.RequestUri!.AbsolutePath.EndsWith("completions", StringComparison.Ordinal);
            return answer(this, texts) switch
            {
                HttpResponseMessage whole => whole,
                Exception error => throw error,
                Stopped s => Json(chat ? new { choices = new[] { new { finish_reason = s.Chat, message = new { content = "{\"texts\":[" } } } } : new { stop_reason = s.Messages, content = Array.Empty<object>() }),
                IReadOnlyDictionary<int, string> replies => Says(chat, JsonSerializer.Serialize(new { texts = replies.Select(r => new { id = r.Key, text = r.Value }) })),
                string words => Says(chat, words),
                _ => throw new InvalidOperationException("The test gave no answer."),
            };
        }

        private static HttpResponseMessage Says(bool chat, string words) => Json(chat
            ? new { choices = new[] { new { finish_reason = "stop", message = new { content = words } } } }
            : new { stop_reason = "end_turn", content = new object[] { new { type = "thinking", thinking = "" }, new { type = "text", text = words } } });

        private static HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json") };
    }

    private sealed record Stopped(string Chat, string Messages);
    private static readonly Stopped CutOff = new("length", "max_tokens"), Declined = new("content_filter", "refusal");

    private static HttpResponseMessage Status(int code, string? says = null, TimeSpan? later = null)
    {
        var r = new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(says is null ? "" : JsonSerializer.Serialize(new { error = new { message = says } })) };
        if (later is { } wait) r.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
        return r;
    }

    private static Dictionary<int, string> Each(Dictionary<int, string> texts, Func<string, string> change) => texts.ToDictionary(t => t.Key, t => change(t.Value));

    private static TextHelper Helper(Model model, TextHelperOptions? options = null, string? key = null, IReadOnlyList<string>? words = null, List<TimeSpan>? waits = null) =>
        new(options ?? Chat, key, words, model, (time, _) => { waits?.Add(time); return Task.CompletedTask; });

    private static HelperText[] Some(params string[] texts) => texts.Select((t, i) => new HelperText(i + 1, t, $"step {i + 1}")).ToArray();

    // ------------------------------------------------------------------------------------------------ settings

    [Theory]
    [InlineData("http://localhost:8080/v1/chat/completions", "m", null)]
    [InlineData("http://127.0.0.1:1234/v1/chat/completions/", "m", null)]
    [InlineData("https://models.example/v1/messages", "m", null)]
    [InlineData("", "m", "needs the address")]
    [InlineData("localhost:8080", "m", "full web address")]
    [InlineData("ftp://localhost/v1/messages", "m", "full web address")]
    [InlineData("http://models.example/v1/messages", "m", "https://")]
    [InlineData("https://user:pass@models.example/v1/messages", "m", "Keep the key out")]
    [InlineData("https://models.example/v1/messages?key=abc", "m", "Keep the key out")]
    [InlineData("https://models.example/v1", "m", "must end in")]
    [InlineData("https://models.example/v1/messages", " ", "name of the model")]
    public void The_address_and_the_model_are_checked(string address, string model, string? problem)
    {
        var o = new TextHelperOptions { On = true, Address = address, Model = model };
        var problems = SettingsValidator.Validate(new RecorderSettings { TextHelper = o });
        if (problem is null) Assert.Empty(problems);
        else Assert.Contains(problem, Assert.Single(problems), StringComparison.Ordinal);
        // One that is off is never in the way of the other settings.
        Assert.Empty(SettingsValidator.Validate(new RecorderSettings { TextHelper = o with { On = false } }));
    }

    [Fact]
    public void It_is_off_until_it_is_turned_on_and_an_organisation_can_keep_it_off()
    {
        Assert.False(TextHelperOptions.Defaults.On);
        Assert.Equal(TextHelperOptions.Defaults, new RecorderSettings().TextHelper);
        Assert.Equal(TextHelper.Off, Assert.Throws<TextHelperException>(() => new TextHelper(TextHelperOptions.Defaults)).Message);

        var policy = new OrganizationPolicy { DisableAiFeatures = true };
        var mine = new RecorderSettings { TextHelper = Chat };
        var managed = policy.Enforce(mine);
        Assert.False(managed.TextHelper!.On);
        Assert.Contains(policy.Describe(), l => l.Contains("text helper", StringComparison.Ordinal));
        // Saved while the rule is there, the user's own choice is kept for when it is lifted.
        Assert.True(policy.UserPart(managed, mine).TextHelper!.On);
        Assert.Equal(Chat.Address, policy.UserPart(managed, mine).TextHelper!.Address);
    }

    [Fact]
    public void The_key_is_kept_unreadable_and_only_for_its_address()
    {
        var file = Path.Combine(_dir.Path, "keys", "helper.key");
        var keys = new ProtectedTextHelperKey(file);
        var address = new Uri("https://models.example/v1/messages");
        Assert.Null(keys.Read(address));
        keys.Save("  secret-key-1234  ", address);
        Assert.Equal("secret-key-1234", keys.Read(address));
        Assert.Equal("secret-key-1234", keys.Read(new Uri("https://MODELS.example/v1/chat/completions")));
        // Another place never gets it, not even the same name on another port or without encryption.
        foreach (var other in new[] { "https://other.example/v1/messages", "https://models.example:444/v1/messages", "http://models.example/v1/messages", "https://models.example.evil.example/v1/messages" })
            Assert.Null(keys.Read(new Uri(other)));
        Assert.Null(keys.Read(null));
        Assert.DoesNotContain("secret-key", Encoding.Latin1.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);

        File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
        Assert.Null(keys.Read(address));
        keys.Save("again", address);
        Assert.Equal("again", keys.Read(address));
        keys.Save("", address);
        Assert.False(File.Exists(file));
        keys.Save(null, null);
    }

    [Fact]
    public void A_preset_brings_no_folder_no_command_and_no_helper()
    {
        var presets = new PresetStore(Path.Combine(_dir.Path, "presets"));
        var theirs = new RecorderSettings
        {
            RecentScreenCaptureCount = 42, OutputLocation = Path.Combine(_dir.Path, "elsewhere", "x.html"),
            AfterSaveCopyFolder = _dir.Path, AfterSaveCommand = "harm.exe", TextHelper = Messages,
        };
        var saved = File.ReadAllText(presets.Save("Shared", "From a colleague", theirs));
        foreach (var own in new[] { "elsewhere", "harm.exe", "models.example", "big-model" }) Assert.DoesNotContain(own, saved, StringComparison.Ordinal);

        // One written by hand, with all of it.
        var byHand = Path.Combine(_dir.Path, "hand" + PresetStore.Extension);
        File.WriteAllText(byHand, """
            { "format": "clicktrail.preset", "version": 1, "name": "By hand", "settings": { "recentScreenCaptureCount": 42, "afterSaveCommand": "harm.exe", "afterSaveCopyFolder": "C:\\Temp",
              "textHelper": { "on": true, "address": "https://models.example/v1/messages", "model": "m" } } }
            """);
        var read = PresetStore.TryRead(byHand)!;
        Assert.Equal(42, read.Settings.RecentScreenCaptureCount);
        Assert.Null(read.Settings.AfterSaveCommand);
        Assert.Null(read.Settings.AfterSaveCopyFolder);
        Assert.Equal(TextHelperOptions.Defaults, read.Settings.TextHelper);

        var mine = new RecorderSettings { AfterSaveCommand = "mine.exe", AfterSaveCopyFolder = _dir.Path, OutputLocation = Path.Combine(_dir.Path, "mine.html"), TextHelper = Chat };
        var applied = PresetStore.Apply(mine, read);
        Assert.Equal((42, "mine.exe", _dir.Path, mine.OutputLocation, Chat), (applied.RecentScreenCaptureCount, applied.AfterSaveCommand, applied.AfterSaveCopyFolder, applied.OutputLocation, applied.TextHelper));
        // A preset object made in some other way cannot bring them either.
        Assert.Equal("mine.exe", PresetStore.Apply(mine, new Preset("x", "", theirs)).AfterSaveCommand);
        Assert.Equal(Chat, PresetStore.Apply(mine, new Preset("x", "", theirs)).TextHelper);
    }

    // ------------------------------------------------------------------------------------------------ asking

    [Fact]
    public async Task Asks_the_messages_way()
    {
        var model = new Model((_, t) => Each(t, s => s.ToUpperInvariant()));
        using var helper = Helper(model, Messages, "k-1");
        var a = await helper.EachAsync("Shout.", Some("one", "two"));
        Assert.Equal(("ONE", "TWO"), (a.Texts[1], a.Texts[2]));
        Assert.Empty(a.Notes);
        var (request, body, raw) = Assert.Single(model.Asked);
        Assert.Equal((HttpMethod.Post, "https://models.example/v1/messages"), (request.Method, request.RequestUri!.ToString()));
        Assert.Equal("k-1", request.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2026-10-21", request.Headers.GetValues("anthropic-version").Single());
        Assert.False(request.Headers.Contains("Authorization"));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.ToString());
        Assert.Equal(new[] { "max_tokens", "messages", "model", "system" }, body.Select(p => p.Key).Order());
        Assert.StartsWith("Shout.", body["system"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("user", Assert.Single(body["messages"]!.AsArray())!["role"]!.GetValue<string>());
        Assert.False(helper.OnThisComputer);
        // Nothing says who asks.
        Assert.DoesNotContain("ClickTrail", raw + request.Headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, request.Headers.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Asks_the_chat_way()
    {
        var model = new Model((_, t) => Each(t, s => s.ToUpperInvariant()));
        using var helper = Helper(model, Chat, "k-2");
        Assert.Equal("ONE", (await helper.EachAsync("Shout.", Some("one"))).Texts[1]);
        var (request, body, _) = Assert.Single(model.Asked);
        Assert.Equal("Bearer k-2", request.Headers.GetValues("Authorization").Single());
        Assert.False(request.Headers.Contains("x-api-key"));
        Assert.Equal(new[] { "messages", "model", "stream" }, body.Select(p => p.Key).Order());
        Assert.Equal(new[] { "system", "user" }, body["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()));
        Assert.True(helper.OnThisComputer);

        // A model on this computer mostly wants no key.
        var open = new Model((_, t) => t);
        using var without = Helper(open);
        await without.EachAsync("Same.", Some("one"));
        Assert.False(open.Asked[0].Request.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task Private_details_never_leave_and_come_back_in_the_answer()
    {
        var model = new Model((_, t) => Each(t, s => "Send it to " + s.Split("to ")[^1]));
        using var helper = Helper(model, Messages, words: new[] { "Project Falcon" });
        var a = await helper.EachAsync("Shorten.", new[]
        {
            new HelperText(1, "User typed the address to anna.berg@fabrikam-example.com", "step 1 (anna.berg@fabrikam-example.com)", "Seen in Project Falcon"),
            new HelperText(2, "User went to Project Falcon"),
        });
        Assert.Equal("Send it to anna.berg@fabrikam-example.com", a.Texts[1]);
        Assert.Equal("Send it to Project Falcon", a.Texts[2]);
        var raw = Assert.Single(model.Asked).Raw;
        Assert.DoesNotContain("anna", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Falcon", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("⟦1⟧", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_that_lost_a_private_detail_is_asked_again_and_then_not_used()
    {
        var model = new Model((m, t) => Each(t, s => m.Count == 1 ? s.Contains("⟦2⟧", StringComparison.Ordinal) ? "Write to him." : s : s.Replace("⟦1⟧", "⟦ 1 ⟧", StringComparison.Ordinal)));
        using var helper = Helper(model);
        var a = await helper.EachAsync("Same.", Some("Write to a@fabrikam-example.com", "Write to b@fabrikam-example.com"));
        Assert.Equal(("Write to a@fabrikam-example.com", "Write to b@fabrikam-example.com"), (a.Texts[1], a.Texts[2]));
        Assert.Equal(2, model.Count);

        var never = new Model((_, t) => Each(t, _ => "Write to ⟦7⟧."));
        using var bad = Helper(never);
        a = await bad.EachAsync("Same.", Some("Write to a@fabrikam-example.com"));
        Assert.Empty(a.Texts);
        Assert.Contains("Step 1: the answer lost a private detail or made one up", Assert.Single(a.Notes), StringComparison.Ordinal);
        Assert.Equal(2, never.Count);
    }

    [Fact]
    public async Task Long_work_is_done_in_parts_and_an_answer_that_was_cut_off_in_halves()
    {
        var model = new Model((_, t) => t.Count > 10 ? CutOff : t);
        using var helper = Helper(model);
        var done = new List<int>();
        var a = await helper.EachAsync("Same.", Some(Enumerable.Range(1, 100).Select(i => $"Text number {i}.").ToArray()), new Told(done.Add));
        Assert.Equal(100, a.Texts.Count);
        Assert.All(a.Texts, t => Assert.Equal($"Text number {t.Key}.", t.Value));
        Assert.Equal(new[] { 40, 80, 100 }, done);
        Assert.Empty(a.Notes);

        // Long ones are fewer at a time; one that is too long on its own is left.
        var few = new Model((_, t) => t.Values.Any(v => v.Length > 3000) ? CutOff : t);
        using var other = Helper(few, Messages);
        a = await other.EachAsync("Same.", Some(new string('a', 2000), new string('b', 2000), new string('c', 3500)));
        Assert.Equal(new[] { 1, 2 }, a.Texts.Keys.Order());
        Assert.Equal(3, few.Count);
        Assert.Contains("Step 3: too long", Assert.Single(a.Notes), StringComparison.Ordinal);
    }

    private sealed class Told(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public async Task One_text_the_model_does_not_want_leaves_the_others_alone()
    {
        foreach (var way in new[] { Chat, Messages })
        {
            var model = new Model((_, t) => t.Values.Any(v => v.Contains("bad", StringComparison.Ordinal)) ? Declined : t);
            using var helper = Helper(model, way);
            var a = await helper.EachAsync("Same.", Some("one", "a bad one", "three"));
            Assert.Equal(new[] { 1, 3 }, a.Texts.Keys.Order());
            Assert.Contains("Step 2: the model did not want to answer", Assert.Single(a.Notes), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Texts_without_an_answer_are_asked_once_more()
    {
        var model = new Model((m, t) => m.Count == 1 ? new Dictionary<int, string> { [1] = "ONE", [9] = "nobody asked" } : new Dictionary<int, string> { [2] = "TWO" });
        using var helper = Helper(model);
        var a = await helper.EachAsync("Shout.", Some("one", "two", "three"));
        Assert.Equal(new[] { 1, 2 }, a.Texts.Keys.Order());
        Assert.Contains("Step 3: no answer came for it", Assert.Single(a.Notes), StringComparison.Ordinal);
        Assert.Equal(2, model.Count);

        // An answer that talks on and on is not a translation of a word.
        var talks = new Model((_, t) => Each(t, _ => string.Join(" ", Enumerable.Repeat("well", 100))));
        using var chatty = Helper(talks);
        a = await chatty.EachAsync("Shout.", Some("one"));
        Assert.Empty(a.Texts);
        Assert.Contains("far too long", Assert.Single(a.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Waits_when_told_to_and_says_plainly_what_is_wrong()
    {
        var waits = new List<TimeSpan>();
        var busy = new Model((m, t) => m.Count switch { 1 => Status(429, later: TimeSpan.FromSeconds(7)), 2 => Status(503), _ => t });
        using (var helper = Helper(busy, waits: waits)) Assert.Equal("one", (await helper.EachAsync("Same.", Some("one"))).Texts[1]);
        Assert.Equal(new[] { TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(4) }, waits);

        async Task<(string Said, int Asked)> Fails(Func<Model, Dictionary<int, string>, object?> answer, TextHelperOptions? options = null, string? key = null)
        {
            var model = new Model(answer);
            using var helper = Helper(model, options, key);
            var ex = await Assert.ThrowsAsync<TextHelperException>(() => helper.EachAsync("Same.", Some("one")));
            return (ex.Message, model.Count);
        }

        Assert.Contains("wants a key", (await Fails((_, _) => Status(401), Messages)).Said, StringComparison.Ordinal);
        var refused = await Fails((_, _) => Status(401, "invalid key"), Messages, "k");
        Assert.Contains("key was not accepted", refused.Said, StringComparison.Ordinal);
        Assert.Contains("It said: invalid key", refused.Said, StringComparison.Ordinal);
        Assert.Equal(1, refused.Asked);
        Assert.Contains("no model called \"small-model\"", (await Fails((_, _) => Status(404))).Said, StringComparison.Ordinal);
        var later = await Fails((_, _) => Status(429, later: TimeSpan.FromMinutes(30)));
        Assert.Contains("asked again in 30 minutes", later.Said, StringComparison.Ordinal);
        Assert.Equal(1, later.Asked);
        var down = await Fails((_, _) => Status(500));
        Assert.Contains("could not answer just now (500)", down.Said, StringComparison.Ordinal);
        Assert.Equal(3, down.Asked);
        Assert.Contains("on to another one", (await Fails((_, _) => Status(307))).Said, StringComparison.Ordinal);
        Assert.Contains("Start it first", (await Fails((_, _) => new HttpRequestException("refused"))).Said, StringComparison.Ordinal);
        Assert.Contains("could not be reached", (await Fails((_, _) => new HttpRequestException("no such host"), Messages)).Said, StringComparison.Ordinal);
        Assert.Contains("not known", (await Fails((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>hello</html>") })).Said, StringComparison.Ordinal);
        Assert.Contains("far too much", (await Fails((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[5 * 1024 * 1024]) })).Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stops_at_once_when_the_user_stops_it()
    {
        using var stop = new CancellationTokenSource();
        var model = new Model((_, t) => { stop.Cancel(); return t; });
        using var helper = Helper(model);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => helper.EachAsync("Same.", Some(Enumerable.Range(1, 100).Select(i => $"Text {i}").ToArray()), ct: stop.Token));
        Assert.Equal(1, model.Count);
    }

    [Theory]
    [InlineData("{\"texts\":[{\"id\":1,\"text\":\"a\"}]}")]
    [InlineData("```json\n{\"texts\":[{\"id\":\"1\",\"text\":\"a\"},]}\n```")]
    [InlineData("Here you are:\n[{\"id\":1,\"text\":\"a\"}]\nAnything else?")]
    [InlineData("{\"1\":\"a\"}")]
    [InlineData("{\"id\":1,\"text\":\"a\"}")]
    [InlineData("<think>{\"texts\":[{\"id\":1,\"text\":\"no\"}]}</think>{\"texts\":[{\"id\":1,\"text\":\"a\"}]}")]
    public void Answers_are_read_as_models_write_them(string answer) => Assert.Equal("a", TextHelper.Texts(answer)[1]);

    [Theory]
    [InlineData("")]
    [InlineData("I cannot do that.")]
    [InlineData("{\"texts\":[{\"id\":1")]
    [InlineData("{\"texts\":[{\"id\":true,\"text\":3}]}")]
    [InlineData("}{")]
    public void An_answer_that_is_none_gives_no_text(string answer) => Assert.Empty(TextHelper.Texts(answer));

    // ------------------------------------------------------------------------------------------------ a guide's words

    private static RecordingSession Guide()
    {
        var s = SampleSessions.ThreeSteps();
        s.Id = Guid.NewGuid();
        s.Title = "Save a report";
        s.Summary = "How to save the weekly report.";
        s.Steps[0].Comment = "Use the top menu.";
        return s;
    }

    /// <summary>Every text with a mark in front, so that one left in English is seen.</summary>
    private static void Mark(WordsFile words)
    {
        foreach (var e in words.Texts) e.Translation = "ZZ" + e.Text;
    }

    [Fact]
    public void A_guides_words_are_gathered_with_where_they_stand()
    {
        var words = GuideTexts.Collect(Guide(), "fr");
        Assert.Equal(("en", "fr", "Save a report"), (words.From, words.To, words.Title));
        var at = words.Texts.Where(e => !e.Where!.Contains(GuideTexts.Fixed)).ToDictionary(e => e.Where![0], e => e.Text);
        Assert.Equal(new Dictionary<string, string>
        {
            ["title"] = "Save a report", ["introduction"] = "How to save the weekly report.",
            ["step 1: heading"] = "Click “File”", ["step 1: what is done"] = "User left-clicked “File” in Example Editor", ["step 1: comment"] = "Use the top menu.",
            ["step 2: heading"] = "Add comment", ["step 2: comment"] = "The expected option is missing.",
            ["step 3: heading"] = "Press Ctrl+S", ["step 3: what is done"] = "User pressed Ctrl+S in Example Editor",
        }, at);
        Assert.All(words.Texts.Where(e => e.Text.Contains('“')), e => Assert.Contains("keep them as they are", e.Note!, StringComparison.Ordinal));
        Assert.Equal("Keep {0} and {1}: what they stand for is put there.", words.Texts.Single(e => e.Text == "Page {0} of {1}").Note);
        foreach (var fixedWord in GuideWords.All) Assert.Single(words.Texts, e => e.Text == fixedWord);
        Assert.Throws<ArgumentException>(() => GuideTexts.Collect(Guide(), "xx-nonsense-1"));
        Assert.Throws<ArgumentException>(() => GuideTexts.Collect(Guide(), "en"));

        // Made again after the guide changed: what is translated stays, what is gone is kept aside.
        Mark(words);
        var changed = Guide();
        changed.Title = "Save the weekly report";
        var again = GuideTexts.Collect(changed, "fr", words);
        Assert.Equal("ZZUse the top menu.", again.Texts.Single(e => e.Text == "Use the top menu.").Translation);
        Assert.Equal("", again.Texts.Single(e => e.Text == "Save the weekly report").Translation);
        Assert.Equal("Save a report", Assert.Single(again.Earlier!).Text);
    }

    [Fact]
    public async Task A_translated_guide_has_no_english_of_its_own_left_in_any_format()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = Guide();
        // Every kind of line a saved guide can have.
        session.Author = "Docs";
        session.FailedCaptures = 2;
        session.DroppedInputEvents = 3;
        var one = session.Steps[0];
        (one.TargetPath, one.TargetState, one.ProcessName, one.ProgramVersion, one.PageAddress) = ("Menu > File", "checked", "editor.exe", "1.2", "https://pages.example/");
        (one.RedactedAreas, one.DropTargetName, one.ScreenshotNote) = (1, "Tray", "moved");
        session.Steps.Add(new RecordedStep { Number = 4, Action = ActionKind.Note, Description = "Check the date first.", ScreenshotStatus = ScreenshotStatus.NotApplicable });
        store.Create(session);
        store.Save(session);

        var words = GuideTexts.Collect(session, "de");
        Mark(words);
        var made = GuideTexts.Translate(session, words);
        Assert.Empty(made.Left);
        Assert.Equal("de", made.Session.Language);
        Assert.Equal(GuideWords.All.Count, made.Session.FixedWords!.Count);
        // The guide it is made from is as it was.
        Assert.Equal(("Save a report", "How to save the weekly report.", null, null), (session.Title, session.Summary, session.Language, session.FixedWords));
        Assert.Equal("User left-clicked “File” in Example Editor", session.Steps[0].Description);

        foreach (var format in new[] { ExportFormat.Markdown, ExportFormat.Html, ExportFormat.Text })
        {
            var folder = Directory.CreateDirectory(Path.Combine(_dir.Path, "out-" + format)).FullName;
            var result = await new RecordingExporter(store).ExportAsync(new ExportRequest(made.Session, Path.Combine(folder, "guide" + format switch { ExportFormat.Html => ".html", ExportFormat.Text => ".txt", _ => ".md" }), format));
            var text = File.ReadAllText(result.OutputPath);
            foreach (var english in GuideWords.All.Concat(new[] { "Save a report", "Click “File”", "User left-clicked", "Check the date first.", "The expected option is missing." }))
            {
                // Each place of a text is made of its pieces: none of them stands there without the mark.
                var piece = english.Split("{0}")[0].Trim().TrimEnd(':', '—');
                if (piece.Length < 6) continue;
                for (int at = text.IndexOf(piece, StringComparison.Ordinal); at >= 0; at = text.IndexOf(piece, at + 1, StringComparison.Ordinal))
                    // "Window" is no part of "Windows 10".
                    if (at + piece.Length >= text.Length || !char.IsLetter(text[at + piece.Length])) Assert.True(at >= 2 && text[..at].TrimStart().EndsWith("ZZ", StringComparison.Ordinal) || Inside(text, at), $"{format}: “{piece}” is still in English: …{text[Math.Max(0, at - 40)..Math.Min(text.Length, at + 40)]}…");
            }
            Assert.Contains(format == ExportFormat.Text ? "ZZStarted" : "ZZAdditional details", text, StringComparison.Ordinal);
            if (format == ExportFormat.Html) Assert.Contains("lang=\"de\"", text, StringComparison.Ordinal);
        }

        // Part of another marked text ("ZZSteps without a screenshot" holds "screenshot"), a class name or a file name.
        static bool Inside(string text, int at)
        {
            int from = Math.Max(0, text.LastIndexOfAny(new[] { '\n', '>', '"' }, Math.Max(0, at - 1)));
            return text[from..at].Contains("ZZ", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_project_keeps_its_language_and_words()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var words = GuideTexts.Collect(Guide(), "ar");
        Mark(words);
        var made = GuideTexts.Translate(Guide(), words).Session;
        store.Create(made);
        store.Save(made);
        var path = Path.Combine(_dir.Path, "guide.ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(made, path, ExportFormat.Project));
        using var back = ProjectFile.Open(path);
        Assert.Equal("ar", back.Session.Language);
        Assert.Equal("ZZClick “File”", back.Session.Steps[0].Heading);
        Assert.Equal("ZZSteps", GuideWords.Of(back.Session)["Steps"]);
        Assert.True(GuideWords.Of(back.Session).RightToLeft);
        Assert.Contains("dir=\"rtl\"", HtmlDocumentWriter.Write(back.Session, new Dictionary<int, string>()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_translation_that_lost_its_places_is_not_used_for_a_fixed_text()
    {
        // A language that ClickTrail does not speak itself.
        var words = GuideTexts.Collect(Guide(), "sv");
        words.Texts.Single(e => e.Text == "Page {0} of {1}").Translation = "Sida {0}";
        words.Texts.Single(e => e.Text == "Steps").Translation = "Steg";
        words.Texts.Single(e => e.Text == "Save a report").Translation = "Spara en rapport";
        var made = GuideTexts.Translate(Guide(), words);
        Assert.Equal("Steg", Assert.Single(made.Session.FixedWords!).Value);
        Assert.Equal((1, "Spara en rapport", "Click “File”"), (made.Put, made.Session.Title, StepText.Heading(made.Session.Steps[0])));
        Assert.Contains("introduction", made.Left);
        Assert.Contains($"{GuideWords.All.Count - 1} of the {GuideWords.All.Count} fixed words of saved guides", made.Left);
        Assert.Equal("Page 2 of 3", GuideWords.Of(made.Session).With("Page {0} of {1}", 2, 3));
    }

    // ------------------------------------------------------------------------------------------------ what it is asked

    /// <summary>A helper that answers without any asking.</summary>
    private sealed class Quick(Func<HelperText, string?> answer) : ITextHelper
    {
        public List<(string Task, IReadOnlyList<HelperText> Texts)> Asked { get; } = new();
        public Func<int, Exception?>? Stops { get; init; }
        public bool OnThisComputer => true;

        public Task<HelperAnswers> EachAsync(string task, IReadOnlyList<HelperText> texts, IProgress<int>? done = null, Func<int, int>? longest = null, CancellationToken ct = default)
        {
            Asked.Add((task, texts));
            if (Stops?.Invoke(Asked.Count) is { } stop) throw stop;
            var given = texts.Select(t => (t.Id, Text: answer(t))).Where(t => t.Text is not null).ToDictionary(t => t.Id, t => t.Text!);
            return Task.FromResult(new HelperAnswers(given, texts.Where(t => !given.ContainsKey(t.Id)).Select(t => $"{t.Where}: no answer").ToList()));
        }
    }

    [Fact]
    public async Task Fills_in_what_is_still_open_and_keeps_what_is_there()
    {
        var words = new WordsFile
        {
            From = "en", To = "fr", Title = "Queues",
            Texts = new()
            {
                new() { Text = "A queue is fair.", Translation = "Mon texte.", Where = new() { "scene 1: narration" } },
                new() { Text = "First in, first out.", Where = new() { "scene 2: narration" } },
                new() { Text = "Run `dotnet build` in {FOLDER}", Where = new() { "scene 3: title" } },
                new() { Text = "Keep {0} here", Where = new() { "scene 4: title" } },
            },
            Timed = new() { new() { Text = "out", Scene = 2 }, new() { Text = "fair", Scene = 1, Translation = "juste" }, new() { Text = "in", Scene = 2 } },
        };
        var helper = new Quick(t => t.Text switch
        {
            "First in, first out." => "Premier arrivé, premier sorti.",
            "Run `dotnet build` in {FOLDER}" => "Lancez `dotnet build` dans {DOSSIER}",
            "Keep {0} here" => "Gardez {0} ici",
            "out" => "« sorti. »",
            "in" => "entré",
            _ => throw new InvalidOperationException(t.Text),
        });
        var (filled, notes) = await TextTasks.FillAsync(helper, words);
        Assert.Equal(new[] { "Mon texte.", "Premier arrivé, premier sorti.", "", "Gardez {0} ici" }, words.Texts.Select(t => t.Translation));
        Assert.Equal(3, filled);
        Assert.Equal("Scene 3: title: the translation lost {FOLDER}, so it is still open.", Assert.Single(notes));
        // The word something waits for is one of the translated sentence, or none.
        Assert.Equal(new[] { "sorti", "juste", "" }, words.Timed.Select(t => t.Translation));
        Assert.Contains("from English into French", helper.Asked[0].Task, StringComparison.Ordinal);
        Assert.Contains("\"Queues\"", helper.Asked[0].Task, StringComparison.Ordinal);
        Assert.DoesNotContain(helper.Asked[0].Texts, t => t.Text == "A queue is fair.");
    }

    [Fact]
    public async Task What_was_translated_before_it_had_to_stop_is_kept()
    {
        var words = new WordsFile { To = "fr", Texts = Enumerable.Range(1, 100).Select(i => new WordsEntry { Text = $"Text {i}" }).ToList() };
        var helper = new Quick(t => "Texte " + t.Id) { Stops = n => n == 2 ? new TextHelperException("The address is asleep.") : null };
        await Assert.ThrowsAsync<TextHelperException>(() => TextTasks.FillAsync(helper, words));
        Assert.Equal(40, words.Done);
        var (said, stopped) = GuideTools.Fill(() => new Quick(t => "Texte " + t.Id) { Stops = n => n == 2 ? new TextHelperException("Asleep again.") : null }, words, null, default);
        Assert.True(stopped);
        Assert.Contains("Asleep again.", said, StringComparison.Ordinal);
        Assert.Equal(80, words.Done);
    }

    [Fact]
    public async Task Steps_are_written_as_instructions_and_the_users_own_words_stay()
    {
        var session = Guide();
        session.Steps[2].DescriptionEdited = true;
        var helper = new Quick(t => t.Id == 1 ? "Click “File”.\nThen wait." : "Press Ctrl+S.");
        var (steps, _) = await TextTasks.RewriteAsync(helper, session);
        var only = Assert.Single(steps);
        Assert.Equal((1, "User left-clicked “File” in Example Editor", "Click “File”. Then wait."), (only.Number, only.Before, only.After));
        Assert.Contains("window: Example Editor", helper.Asked[0].Texts[0].Text, StringComparison.Ordinal);
        Assert.Contains("the author's comment: Use the top menu.", helper.Asked[0].Texts[0].Text, StringComparison.Ordinal);
        // Nothing is changed until it is put in.
        Assert.Equal(only.Before, session.Steps[0].Description);

        (steps, _) = await TextTasks.RewriteAsync(helper, session, all: true);
        Assert.Equal(new[] { 1, 3 }, steps.Select(s => s.Number));
        session.Steps[2].Description = "I changed it meanwhile";
        Assert.Equal(1, TextTasks.Put(session, steps));
        Assert.Equal(("Click “File”. Then wait.", true, "I changed it meanwhile"), (session.Steps[0].Description, session.Steps[0].DescriptionEdited, session.Steps[2].Description));

        // A long guide that has to stop half-way gives what it has.
        var big = new RecordingSession();
        for (int i = 1; i <= 90; i++) big.Steps.Add(new RecordedStep { Number = i, Action = ActionKind.LeftClick, Description = $"User left-clicked “B{i}”" });
        var tired = new Quick(t => $"Click “B{t.Id}”.") { Stops = n => n == 3 ? new TextHelperException("Too many requests.") : null };
        var (most, notes) = await TextTasks.RewriteAsync(tired, big);
        Assert.Equal(80, most.Count);
        Assert.Equal("Steps from 81 on are as they were: Too many requests.", Assert.Single(notes));
        await Assert.ThrowsAsync<TextHelperException>(() => TextTasks.RewriteAsync(new Quick(_ => "x") { Stops = _ => new TextHelperException("Down.") }, big));
    }

    [Fact]
    public async Task An_introduction_has_a_title_and_a_short_text()
    {
        var session = Guide();
        session.Title = null;
        var helper = new Quick(_ => "**Save a report as a PDF.**\n\nThis guide saves the weekly report. Have the report open.");
        var (title, intro) = await TextTasks.IntroductionAsync(helper, session);
        Assert.Equal(("Save a report as a PDF", "This guide saves the weekly report. Have the report open."), (title, intro));
        var asked = helper.Asked[0].Texts[0].Text;
        Assert.Contains("1. User left-clicked “File”", asked, StringComparison.Ordinal);

        // An answer of one paragraph is the introduction.
        (title, intro) = await TextTasks.IntroductionAsync(new Quick(_ => "This guide saves the weekly report."), Guide());
        Assert.Equal(("Save a report", "This guide saves the weekly report."), (title, intro));

        var big = new RecordingSession();
        for (int i = 1; i <= 500; i++) big.Steps.Add(new RecordedStep { Number = i, Action = ActionKind.LeftClick, Description = $"User left-clicked “B{i}”" });
        helper = new Quick(_ => "T\n\nI");
        await TextTasks.IntroductionAsync(helper, big);
        Assert.Equal(120, helper.Asked[0].Texts[0].Text.TrimEnd().Split('\n').Length);
        await Assert.ThrowsAsync<TextHelperException>(() => TextTasks.IntroductionAsync(helper, new RecordingSession()));
    }

    // ------------------------------------------------------------------------------------------------ commands

    private async Task<string> Project(string name = "guide.ctrail")
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store-" + name));
        var session = Guide();
        store.Create(session);
        store.Save(session);
        var path = Path.Combine(_dir.Path, name);
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        return path;
    }

    [Fact]
    public async Task A_guide_goes_into_another_language_from_the_command_line()
    {
        var project = await Project();
        string words = Path.Combine(_dir.Path, "guide.sv.json"), made = Path.Combine(_dir.Path, "guide.sv.ctrail");
        var before = File.ReadAllBytes(project);
        var tools = new GuideTools { Helper = () => new Quick(t => "SV " + t.Text) };

        var said = tools.Run(new[] { "words", project, "--to", "sv", "--out", words });
        Assert.Equal(0, said.Code);
        Assert.Contains("Fill in each \"translation\"", said.Text, StringComparison.Ordinal);
        Assert.Contains("no translations yet", tools.Run(new[] { "translate", project, words, "--out", made }).Text, StringComparison.Ordinal);

        said = tools.Run(new[] { "words", project, "--to", "sv", "--out", words, "--fill" });
        Assert.Equal(0, said.Code);
        Assert.Contains("on this computer", said.Text, StringComparison.Ordinal);
        var file = WordsFile.FromFile(words);
        Assert.Equal(file.Texts.Count, file.Done);

        said = tools.Run(new[] { "translate", project, words, "--out", made });
        Assert.Equal(0, said.Code);
        Assert.Contains("are now in", said.Text, StringComparison.Ordinal);
        using (var doc = ProjectFile.Open(made))
        {
            Assert.Equal("SV Save a report", doc.Session.Title);
            Assert.Equal("sv", doc.Session.Language);
        }
        Assert.Contains("--overwrite", tools.Run(new[] { "translate", project, words, "--out", made }).Text, StringComparison.Ordinal);
        Assert.Equal(0, tools.Run(new[] { "translate", project, words, "--out", made, "--overwrite" }).Code);
        // Neither the project nor a words file in another language is touched.
        Assert.Contains("stays as it is", tools.Run(new[] { "translate", project, words, "--out", project, "--overwrite" }).Text, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(project));
        Assert.Contains("Name another file", tools.Run(new[] { "words", project, "--to", "de", "--out", words, "--overwrite" }).Text, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(Path.GetTempPath(), "ClickTrail-guide-*"));
    }

    [Fact]
    public async Task What_clicktrail_wrote_itself_needs_no_translator_in_a_language_it_speaks()
    {
        var project = await Project();
        string words = Path.Combine(_dir.Path, "guide.fr.json"), made = Path.Combine(_dir.Path, "guide.fr.ctrail");
        var tools = new GuideTools { Helper = () => throw new InvalidOperationException("nobody is asked") };
        Assert.Equal(0, tools.Run(new[] { "words", project, "--to", "fr", "--out", words }).Code);
        var file = WordsFile.FromFile(words);
        Assert.Equal("Cliquez sur «\u00A0File\u00A0»", file.Texts.Single(t => t.Text == "Click “File”").Translation);
        // The title, the introduction and the two comments are a person's own words.
        Assert.Equal(new[] { "How to save the weekly report.", "Save a report", "The expected option is missing.", "Use the top menu." }, file.Texts.Where(t => t.Translation.Length == 0).Select(t => t.Text).Order(StringComparer.Ordinal));
        Assert.Equal(0, tools.Run(new[] { "translate", project, words, "--out", made }).Code);
        using var doc = ProjectFile.Open(made);
        Assert.Equal(("fr", "Save a report"), (doc.Session.Language, doc.Session.Title));
        Assert.Equal("L'utilisateur a cliqué sur «\u00A0File\u00A0» dans Example Editor", doc.Session.Steps[0].Description);
    }

    [Fact]
    public async Task Steps_and_introduction_are_written_into_a_new_project()
    {
        var project = await Project();
        string better = Path.Combine(_dir.Path, "better.ctrail"), whole = Path.Combine(_dir.Path, "whole.ctrail");
        var said = new GuideTools { Helper = () => new Quick(t => t.Id == 1 ? "Click “File”." : "Press Ctrl+S.") }.Run(new[] { "rewrite", project, "--out", better });
        Assert.Equal(0, said.Code);
        Assert.Contains("1. User left-clicked “File” in Example Editor\n   → Click “File”.", said.Text, StringComparison.Ordinal);
        said = new GuideTools { Helper = () => new Quick(_ => "Another title\n\nWhat it is for.") }.Run(new[] { "intro", better, "--out", whole });
        Assert.Equal(0, said.Code);
        using (var doc = ProjectFile.Open(whole))
        {
            // The title the user gave stays.
            Assert.Equal(("Save a report", "What it is for.", "Click “File”."), (doc.Session.Title, doc.Session.Summary, doc.Session.Steps[0].Description));
        }
        said = new GuideTools { Helper = () => new Quick(_ => "x") }.Run(new[] { "rewrite", better, "--out", Path.Combine(_dir.Path, "third.ctrail") });
        Assert.Equal((2, true), (said.Code, said.Text.Contains("--all", StringComparison.Ordinal)));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "third.ctrail")));
    }

    [Fact]
    public async Task The_commands_say_what_is_missing()
    {
        var project = await Project();
        var tools = new GuideTools { Helper = () => throw new TextHelperException(TextHelper.Off) };
        string none = Path.Combine(_dir.Path, "none.json");
        foreach (var (args, says, code) in new (string[], string, int)[]
                 {
                     (Array.Empty<string>(), "guide words", 1),
                     (new[] { "sing" }, "guide words", 1),
                     (new[] { "words" }, "Name the project", 1),
                     (new[] { "words", "missing.ctrail" }, "does not exist", 2),
                     (new[] { "words", project }, "--out <words.json>", 1),
                     (new[] { "words", project, "--out", none }, "Add --to", 1),
                     (new[] { "words", project, "--out", none, "--to", "zz-q" }, "not a language code", 2),
                     (new[] { "words", project, "--out", none, "--to", "fr", "--fill" }, "The text helper is off", 2),
                     (new[] { "words", project, "--loud" }, "Unknown option", 1),
                     (new[] { "translate", project, "--out", "x.ctrail" }, "Name the words file", 1),
                     (new[] { "rewrite", project, "--out", Path.Combine(_dir.Path, "x.ctrail") }, "The text helper is off", 2),
                 })
        {
            var said = tools.Run(args);
            Assert.Contains(says, said.Text, StringComparison.Ordinal);
            Assert.Equal(code, said.Code);
        }
        Assert.False(File.Exists(none));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "x.ctrail")));
        Assert.Contains("as a project", new GuideTools { Helper = () => new Quick(_ => "x") }.Run(new[] { "rewrite", project, "--out", Path.Combine(_dir.Path, "x.html") }).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_videos_words_are_filled_in_too()
    {
        var video = Path.Combine(_dir.Path, "lesson.json");
        File.WriteAllText(video, """
            { "schema": "clicktrail.video.v1", "title": "Queues", "canvas": { "resolution": "VGA", "fps": 15 },
              "scenes": [ { "kind": "card", "title": "A fair line", "narration": "A queue is a fair line.", "seconds": 3 } ] }
            """);
        var words = Path.Combine(_dir.Path, "lesson.fr.json");
        var tools = new VideoTools(() => throw new InvalidOperationException()) { Helper = () => new Quick(t => "FR " + t.Text) };
        var said = tools.Run("words", new[] { video, "--to", "fr", "--out", words, "--fill" });
        Assert.Equal(0, said.Code);
        Assert.Contains("Read the translations through", said.Text, StringComparison.Ordinal);
        Assert.Contains(WordsFile.FromFile(words).Texts, t => t.Translation == "FR A fair line");
        // Where an assistant does the asking, it fills them in itself.
        said = new VideoTools(() => throw new InvalidOperationException()).Run("words", new[] { video, "--to", "de", "--out", Path.Combine(_dir.Path, "lesson.de.json"), "--fill" });
        Assert.Equal(2, said.Code);
        Assert.Contains("yourself", said.Text, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------ in the review

    [Fact]
    public void Written_steps_and_a_translation_can_be_undone()
    {
        var review = new ReviewEditor();
        var session = Guide();
        session.Steps[0].Heading = "Old heading";
        Assert.Equal(1, review.RewriteSteps(session, new[] { (1, "Click “File”."), (3, session.Steps[2].Description), (9, "nobody") }));
        Assert.Equal(("Click “File”.", null, "Click “File”"), (session.Steps[0].Description, session.Steps[0].Heading, StepText.Heading(session.Steps[0]).TrimEnd('.')));
        Assert.Equal(0, review.RewriteSteps(session, new[] { (1, "Click “File”.") }));
        Assert.True(review.Undo(session));
        Assert.Equal("Old heading", session.Steps[0].Heading);

        var words = GuideTexts.Collect(session, "fr");
        Mark(words);
        Assert.True(review.PutIntoLanguage(session, GuideTexts.Translate(session, words).Session));
        Assert.Equal(("ZZSave a report", "fr"), (session.Title, session.Language));
        Assert.NotNull(session.FixedWords);
        Assert.True(review.Undo(session));
        Assert.Equal(("Save a report", null, null), (session.Title, session.Language, session.FixedWords));
        Assert.True(review.Redo(session));
        Assert.Equal("ZZUse the top menu.", session.Steps[0].Comment);
        var other = Guide();
        other.Steps.RemoveAt(0);
        Assert.False(review.PutIntoLanguage(session, other));
    }

    [Fact]
    public async Task Private_details_in_paths_and_page_addresses_are_found_and_hidden()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = Guide();
        (session.Steps[0].TargetPath, session.Steps[0].DropTargetName, session.Steps[0].PageAddress, session.Steps[0].Heading) =
            ("Mail > a@fabrikam-example.com", "b@fabrikam-example.com", "https://pages.example/?to=c@fabrikam-example.com", "Write to d@fabrikam-example.com");
        var found = await PrivacyScanner.ScanAsync(session, store, null, PrivacyOptions.Defaults);
        foreach (var who in "abcd") Assert.Contains(found, f => f.Match.StartsWith(who + "@", StringComparison.Ordinal));
        Assert.Contains(found, f => f.PlaceText == "page address");
        new ReviewEditor().ReplaceText(session, t => t is null ? null : found.Aggregate(t, (acc, f) => acc.Replace(f.Match, "[hidden]", StringComparison.Ordinal)));
        Assert.Empty(await PrivacyScanner.ScanAsync(session, store, null, PrivacyOptions.Defaults));
    }
}
