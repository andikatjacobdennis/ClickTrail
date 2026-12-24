using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using ICSharpCode.SharpZipLib.BZip2;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The engine that writes down what is said, with a made-up model that always hears the same sentence: what it is given, what comes back from it, the helper program it
/// works in, and what happens when something goes wrong. With the real model, a natural voice is written down too.
/// </summary>
public sealed class SpeechToTextTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Folder(string name = "model") => Path.Combine(_dir.Path, name);

    private static PcmAudio Tone(double seconds, int rate = 48_000, double pitch = 440) =>
        new(rate, Enumerable.Range(0, (int)(seconds * rate)).Select(i => (short)Math.Round(10_000 * Math.Sin(i * pitch * Math.Tau / rate))).ToArray());

    /// <summary>The helper on a thread of this program, with pipes as between two programs; or ClickTrail itself, when its program file is named.</summary>
    private static (TextWriter, TextReader, Action)? Helper()
    {
        if (Environment.GetEnvironmentVariable("CT_PROGRAM") is { Length: > 0 } program) return Helpers.Start(program, SpeechToText.Command);
        var asks = new AnonymousPipeServerStream(PipeDirection.Out);
        var answers = new AnonymousPipeServerStream(PipeDirection.In);
        var asked = new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, asks.ClientSafePipeHandle), new UTF8Encoding(false));
        var told = new StreamWriter(new AnonymousPipeClientStream(PipeDirection.Out, answers.ClientSafePipeHandle), new UTF8Encoding(false));
        var helper = new Thread(() => { SpeechToText.Serve(asked, told); told.Dispose(); }) { IsBackground = true };
        helper.Start();
        var writer = new StreamWriter(asks, new UTF8Encoding(false));
        return (writer, new StreamReader(answers, new UTF8Encoding(false)), () => { writer.Dispose(); helper.Join(3000); });
    }

    private static void Same(IReadOnlyList<TimedWord> words, double from = 0)
    {
        Assert.Equal(MadeModel.Says, string.Join(' ', words.Select(w => w.Text)));
        Assert.Equal(MadeModel.Starts.Select(s => s + from), words.Select(w => w.Start), (a, b) => Math.Abs(a - b) < 0.011);
        for (int i = 0; i < words.Count; i++)
            Assert.InRange(words[i].End, words[i].Start + 0.02, i + 1 < words.Count ? words[i + 1].Start : words[i].Start + 0.5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_words_come_with_their_times_from_a_helper_or_from_this_program(bool helper)
    {
        int started = 0;
        using var reader = new SpeechToText(MadeModel.In(Folder()), () => { if (!helper) return null; started++; return Helper(); });
        Assert.True(reader.IsInstalled);
        Assert.True(reader.IsAvailable);
        Assert.Equal("466 MB", reader.SizeText);
        foreach (int rate in new[] { 48_000, 44_100, 16_000 }) Same(reader.Read(Tone(3, rate), default));
        // Shorter than its sentence: what lies behind the end is not said.
        Assert.Equal("Open the settings,", string.Join(' ', reader.Read(Tone(1), default).Select(w => w.Text)).Replace(" then", "", StringComparison.Ordinal));
        Assert.Equal(helper ? 1 : 0, started);   // one helper for all of them
        reader.Rest();
        Same(reader.Read(Tone(2.4), default));
        Assert.Equal(helper ? 2 : 0, started);
        // Taken away, it is no longer there.
        reader.Remove();
        Assert.False(Directory.Exists(Folder()));
        Assert.False(reader.IsAvailable);
        Assert.Throws<ExportException>(() => reader.Read(Tone(1), default));
    }

    [Fact]
    public void It_knows_which_languages_it_understands()
    {
        using var reader = new SpeechToText(Folder("none"), () => null);
        Assert.All(new[] { "en", "en-IN", "de-AT", "pt-BR", "pt", "uk" }, l => Assert.True(reader.Understands(l), l));
        Assert.All(new[] { "hi", "ar", "ja", "zh-CN", "ta" }, l => Assert.False(reader.Understands(l), l));
        Assert.Equal(25, SpeechToText.Languages.Distinct().Count());
        Assert.False(reader.IsInstalled);
    }

    [Fact]
    public void A_long_recording_is_read_in_parts_and_each_word_has_its_time_in_the_whole()
    {
        // Three times somebody speaks for a quarter of a minute, with a pause between.
        const int rate = 24_000;
        var sound = new short[70 * rate];
        foreach (double from in new[] { 2.0, 21, 47 }) Tone(16, rate).Samples.CopyTo(sound, (int)(from * rate));
        var whole = new PcmAudio(rate, sound);
        using var reader = new SpeechToText(MadeModel.In(Folder()), Helper);
        var words = SpokenWords.Read(whole, reader);
        var parts = SpokenWords.Parts(whole);
        Assert.Equal(3, parts.Count);
        Assert.Equal(3 * 5, words.Count);
        for (int p = 0; p < 3; p++) Same(words.Skip(p * 5).Take(5).ToList(), parts[p].Start);
    }

    // ------------------------------------------------------------------ when something goes wrong

    /// <summary>Answers nothing, for as long as one likes to wait.</summary>
    private sealed class Silent : TextReader
    {
        public override Task<string?> ReadLineAsync() => new TaskCompletionSource<string?>().Task;
    }

    [Theory]
    [InlineData("")]                                                         // it ended at once
    [InlineData("a line of the engine's\n")]                                 // it said something and ended
    [InlineData("{ \"number\": 99, \"words\": [] }\n")]                      // an answer to another question
    [InlineData("{ this is not one }\n")]
    [InlineData("{ \"number\": 1, \"why\": \"nothing\" }\n")]
    public void A_helper_that_fails_takes_nothing_with_it_and_the_next_try_has_a_new_one(string says)
    {
        int started = 0, stopped = 0;
        using var reader = new SpeechToText(MadeModel.In(Folder()), () => ++started == 1 ? (new StringWriter(), new StringReader(says), () => stopped++) : Helper());
        var why = Assert.Throws<ExportException>(() => reader.Read(Tone(3), default)).Message;
        Assert.Contains("that part of ClickTrail has stopped", why, StringComparison.Ordinal);
        Assert.Equal((1, 1), (started, stopped));
        Same(reader.Read(Tone(3), default));
        Assert.Equal(2, started);
    }

    [Fact]
    public void A_helper_whose_input_is_closed_is_told_the_same_way()
    {
        var closed = new StringWriter();
        closed.Dispose();
        using var reader = new SpeechToText(MadeModel.In(Folder()), () => (closed, new Silent(), () => { }));
        Assert.Contains("has stopped", Assert.Throws<ExportException>(() => reader.Read(Tone(1), default)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_stops_at_once_when_it_is_told_to()
    {
        int stopped = 0;
        using var reader = new SpeechToText(MadeModel.In(Folder()), () => (new StringWriter(), new Silent(), () => stopped++));
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => reader.Read(Tone(3), stop.Token));
        await Task.Delay(150);
        Assert.False(reading.IsCompleted);
        var took = Stopwatch.StartNew();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.InRange(took.Elapsed.TotalSeconds, 0, 2);
        Assert.Equal(1, stopped);
    }

    [Fact]
    public void A_model_that_is_not_complete_is_told_and_ends_no_program()
    {
        var folder = MadeModel.In(Folder());
        using var reader = new SpeechToText(folder, Helper);
        Same(reader.Read(Tone(3), default));
        reader.Rest();
        File.Delete(Path.Combine(folder, "joiner.int8.onnx"));
        Assert.False(reader.IsInstalled);
        Assert.Contains("is not complete", Assert.Throws<ExportException>(() => reader.Read(Tone(1), default)).Message, StringComparison.Ordinal);
        // The helper looks for itself: the engine would end it.
        var (asks, answers, close) = Helper()!.Value;
        asks.WriteLine($"{{ \"number\": 7, \"folder\": {System.Text.Json.JsonSerializer.Serialize(folder)}, \"threads\": 1, \"samples\": \"\" }}");
        asks.WriteLine("what is this?");
        asks.Flush();
        Assert.Equal("{\"number\":7,\"why\":\"incomplete\"}", answers.ReadLine());
        Assert.Equal("{\"number\":0,\"why\":\"nothing\"}", answers.ReadLine());
        close();
        // A download that was broken off has no mark.
        MadeModel.In(folder);
        Assert.True(reader.IsInstalled);
        File.Delete(Path.Combine(folder, ModelFiles.InstalledMark));
        Assert.False(reader.IsInstalled);
    }

    /// <summary>Runs with ClickTrail itself as the helper (CT_PROGRAM names its program file): on a thread of this program, the engine would end the tests.</summary>
    [Fact]
    public void A_damaged_model_ends_only_the_helper()
    {
        if (Environment.GetEnvironmentVariable("CT_PROGRAM") is not { Length: > 0 }) return;
        var folder = MadeModel.In(Folder());
        File.WriteAllText(Path.Combine(folder, "encoder.int8.onnx"), "This is not a model.");
        using var reader = new SpeechToText(folder, Helper);
        Assert.Contains("that part of ClickTrail has stopped", Assert.Throws<ExportException>(() => reader.Read(Tone(1), default)).Message, StringComparison.Ordinal);
        MadeModel.In(folder);
        Same(reader.Read(Tone(3), default));
    }

    // ------------------------------------------------------------------ the sound it is given

    [Theory]
    [InlineData(48_000)]
    [InlineData(44_100)]
    [InlineData(24_000)]
    [InlineData(22_050)]
    [InlineData(8_000)]
    public void The_model_hears_a_sound_as_it_was_at_the_same_moments(int rate)
    {
        var heard = SpeechToText.ForEngine(Tone(1, rate, 1000));
        Assert.InRange(heard.Length, SpeechToText.Rate - 1, SpeechToText.Rate + 1);
        for (int i = 100; i < SpeechToText.Rate - 100; i++) Assert.InRange(heard[i] - 10_000 * Math.Sin(i * 1000 * Math.Tau / SpeechToText.Rate), -100, 100);
        var same = Tone(0.1, SpeechToText.Rate);
        Assert.Same(same.Samples, SpeechToText.ForEngine(same));
        Assert.Empty(SpeechToText.ForEngine(new PcmAudio(rate, Array.Empty<short>())));
    }

    [Theory]
    [InlineData(48_000, 10_000)]
    [InlineData(48_000, 15_000)]
    [InlineData(48_000, 20_000)]
    [InlineData(44_100, 12_000)]
    public void What_is_higher_than_it_can_hear_does_not_come_back_as_another_tone(int rate, int pitch) =>
        Assert.All(SpeechToText.ForEngine(Tone(1, rate, pitch)).Skip(100).SkipLast(100), s => Assert.InRange(s, -100, 100));   // a hundredth of what it was

    // ------------------------------------------------------------------ getting it

    /// <summary>A small web page of this computer's own that gives one file, or does something else.</summary>
    private sealed class Site : IDisposable
    {
        private readonly HttpListener _page = new();
        public string Address { get; }

        public Site(Func<HttpListenerContext, Task> answer)
        {
            int port = Enumerable.Range(0, 50).Select(_ => Random.Shared.Next(20_000, 60_000)).First(p =>
            {
                try { _page.Prefixes.Clear(); _page.Prefixes.Add($"http://localhost:{p}/"); _page.Start(); return true; }
                catch (HttpListenerException) { return false; }
            });
            Address = $"http://localhost:{port}/voice-v1.tar.bz2";
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    try { await answer(await _page.GetContextAsync()); }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { if (!_page.IsListening) return; }
                }
            });
        }

        public void Dispose() => _page.Close();
    }

    private static byte[] Packed(string folder)
    {
        var made = new MemoryStream();
        using (var bz = new BZip2OutputStream(made) { IsStreamOwner = false })
        using (var tar = new TarWriter(bz, TarEntryFormat.Pax))
            foreach (var file in Directory.GetFiles(folder).Where(f => !f.EndsWith(ModelFiles.InstalledMark, StringComparison.Ordinal))) tar.WriteEntry(file, "voice-v1/" + Path.GetFileName(file));
        return made.ToArray();
    }

    private sealed class Shares(List<double> to) : IProgress<double> { public void Report(double value) { lock (to) to.Add(value); } }

    [Fact]
    public async Task A_download_takes_the_place_of_what_is_there_only_when_all_of_it_came()
    {
        byte[] archive = Packed(MadeModel.In(Folder("made")));
        string folder = Folder("Voices\\speech"), old = Path.Combine(folder, "old.txt");
        Directory.CreateDirectory(folder);
        File.WriteAllText(old, "old");
        var asked = new TaskCompletionSource();
        string way = "";
        double place = 0;
        using var site = new Site(async c =>
        {
            var r = c.Response;
            if (way == "gone") { r.StatusCode = 404; r.Close(); return; }
            byte[] sent = archive;
            if (way == "damaged") { sent = archive.ToArray(); for (int i = 0; i < 40; i++) sent[(int)(place * (sent.Length - 40)) + i] ^= 0x5A; }
            r.ContentLength64 = sent.Length;
            await r.OutputStream.WriteAsync(sent.AsMemory(0, way is "broken" or "slow" ? sent.Length / 2 : sent.Length));
            await r.OutputStream.FlushAsync();
            if (way == "slow") { asked.TrySetResult(); return; }   // the rest never comes
            if (way == "broken") r.Abort(); else r.Close();
        });
        int letGo = 0;
        var shares = new List<double>();
        Task Get(CancellationToken ct = default) => ModelFiles.DownloadAsync(site.Address, archive.Length, 100_000, folder, () => letGo++, new Shares(shares), ct);
        void NothingChanged()
        {
            Assert.Equal(0, letGo);
            Assert.Equal(new[] { old }, Directory.GetFileSystemEntries(folder));
            Assert.Equal(new[] { folder }, Directory.GetFileSystemEntries(Path.GetDirectoryName(folder)!));
        }

        way = "gone";
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<System.Net.Http.HttpRequestException>(() => Get())).StatusCode);
        NothingChanged();
        way = "broken";
        await Assert.ThrowsAnyAsync<IOException>(() => Get());
        NothingChanged();
        way = "damaged";
        for (place = 0; place <= 1; place += 0.0625)   // wherever it is, also where only the inside of a file changes, and at the very end
        {
            Assert.Contains("is damaged", (await Assert.ThrowsAsync<InvalidDataException>(() => Get())).Message, StringComparison.Ordinal);
            NothingChanged();
        }
        way = "slow";
        using (var stop = new CancellationTokenSource())
        {
            var going = Get(stop.Token);
            await asked.Task;
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => going);
        }
        NothingChanged();

        way = "";
        shares.Clear();
        await Get();
        Assert.Equal(1, letGo);
        Assert.False(File.Exists(old));
        Assert.Equal(new[] { folder }, Directory.GetFileSystemEntries(Path.GetDirectoryName(folder)!));
        Assert.Equal(shares.Order(), shares);
        Assert.Equal(1, shares[^1], 6);
        using var reader = new SpeechToText(folder, () => null);
        Assert.True(reader.IsInstalled);
        Same(reader.Read(Tone(3), default));
    }

    [Fact]
    public void Removing_a_model_waits_for_a_program_that_reads_its_files()
    {
        string file = Path.Combine(Folder(), "inner", "large.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[10]);
        // As a virus scanner does: the file is open for a moment, and nobody may delete it.
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var reads = new Thread(() => { Thread.Sleep(500); held.Dispose(); });
        reads.Start();
        ModelFiles.Remove(Folder());
        Assert.False(Directory.Exists(Folder()));
        reads.Join();
        ModelFiles.Remove(Folder());   // nothing there: nothing to do
    }

    [Fact]
    public void Too_little_room_is_told_before_anything_is_fetched()
    {
        var why = Assert.Throws<IOException>(() => ModelFiles.CheckRoom(1100L << 20, @"C:\Voices\speech", 900L << 20)).Message;
        Assert.Equal("The download needs about 1.4 GB free on C:, and 900 MB is free. Free some space, then try again.", why);
        ModelFiles.CheckRoom(1100L << 20, @"C:\Voices\speech", 1500L << 20);
        ModelFiles.CheckRoom(1100L << 20, @"C:\Voices\speech", null);   // it cannot be told how much is free
    }

    // ------------------------------------------------------------------ the real model

    /// <summary>Runs where both models have been downloaded (ClickTrail's own folder, or CT_SPEECH_TO_TEXT pointing at a copy).</summary>
    [Fact]
    public async Task What_a_natural_voice_says_is_written_down_as_it_was_said_when_the_models_are_present()
    {
        const string text = "Open the settings and choose a folder. Now save the report, and close the window. Then wait until the list is there.";
        var folder = Environment.GetEnvironmentVariable("CT_SPEECH_TO_TEXT");
        using var reader = new SpeechToText(string.IsNullOrEmpty(folder) ? null : folder, Helper);
        using var voices = new NaturalVoices();
        if (!reader.IsAvailable || !voices.IsAvailable) return;
        var said = (await voices.SpeakAsync(text, "Heart (natural, American, female)"))!;
        var words = SpokenWords.Read(said, reader);
        string heard = string.Join(' ', words.Select(w => w.Text));
        var found = SpokenWords.Align(text.Split(' '), words.Select(w => w.Text).ToList());
        Assert.True(found.Count(k => k >= 0) >= found.Length * 0.9, heard);
        Assert.Equal(3, SpokenWords.Sentences(words).Count);
        // Where a sentence begins, somebody begins to speak.
        var voiced = SpeechTiming.Voiced(said);
        foreach (var s in SpokenWords.Sentences(words)) Assert.True(voiced.Min(v => Math.Abs(v.Start - s.Start)) < 0.3, $"\"{s.Text}\" at {s.Start:0.00} s");
    }
}
