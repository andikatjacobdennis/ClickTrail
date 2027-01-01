using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Features for teaching code: countdowns on any scene, terminal scenes, memory diagrams, changes to code, key terms,
/// videos joined from parts of others, and highlights that do not rest on colour alone.
/// </summary>
public sealed class LessonFeaturesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    public LessonFeaturesTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    private sealed class ToneVoice : INarrator
    {
        public bool IsAvailable => true;
        IReadOnlyList<string> INarrator.Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
        {
            int rate = 22050, n = rate * Math.Max(1, text.Length / 12);
            var s = new short[n];
            for (int i = 0; i < n; i++) s[i] = (short)(3000 * Math.Sin(2 * Math.PI * 330 * i / rate));
            return Task.FromResult<PcmAudio?>(new PcmAudio(rate, s));
        }
    }

    private static CompositionRenderer Renderer(CompositionTimeline t) => new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());

    private const int W = 1280, H = 720;

    /// <summary>How many pixels in a part of a frame (given as parts of its width and height) pass a test.</summary>
    private static int Count(byte[] frame, double x0, double y0, double x1, double y1, Func<byte, byte, byte, bool> test)
    {
        int n = 0;
        for (int y = (int)(y0 * H); y < (int)(y1 * H); y++)
            for (int x = (int)(x0 * W); x < (int)(x1 * W); x++)
            {
                int i = (y * W + x) * 4;
                if (test(frame[i + 2], frame[i + 1], frame[i])) n++;
            }
        return n;
    }

    private static int Count(byte[] frame, Func<byte, byte, byte, bool> test) => Count(frame, 0, 0, 1, 1, test);

    private static VideoComposition Small(params Scene[] scenes) => new()
    {
        Title = "Lesson",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false },
        Scenes = scenes.ToList(),
    };

    private static double Loudness(SoundSamples mix, int channels, double from, double to)
    {
        int rate = SoundTrack.SampleRate;
        int a = (int)(from * rate) * channels, b = Math.Min(mix.Length, (int)(to * rate) * channels);
        double sum = 0;
        for (int k = a; k < b; k++) sum += (double)mix[k] * mix[k];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    // ------------------------------------------------------------------ countdowns

    [Fact]
    public async Task A_countdown_overlay_keeps_the_code_on_screen_while_the_viewer_thinks()
    {
        var c = Small(new Scene
        {
            Kind = SceneKind.Code, Title = "Guess.cs", Language = "csharp", Code = "int x = 1 + 2;", Narration = "What will this print?",
            Overlays = { new Overlay { Type = OverlayType.Countdown, Seconds = 5, Text = "Guess, and say how sure you are", Place = TextPlace.TopRight } },
        });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 });
        var mark = Assert.Single(t.Countdowns(0));
        Assert.Equal(0.35 + 2 + 0.3, mark.Start, 6);                    // just after the words
        Assert.Equal(t.From(mark.Start + 5 + c.Voice.Pause), t.Lengths[0], 6);   // the scene waits for it
        Assert.Equal(5, t.CountdownAt(mark.Start + 0.2)!.Value.Left);
        Assert.Equal(1, t.CountdownAt(mark.Start + 4.5)!.Value.Left);
        // It ticks, and the sound captions say so.
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio>(), null, stems: true);
        Assert.True(Loudness(mix.Effects!, mix.Channels, mark.Start, mark.Start + 0.08) > 30);
        Assert.Contains(CaptionFiles.Cues(t, soundCues: true), q => q.Text == "[clock ticking]" && Math.Abs(q.Start - mark.Start) < 0.01);
        // The ring is at the top right while it runs, with the code still drawn; not before.
        using var r = Renderer(t);
        bool Ring(byte rr, byte g, byte b) => rr > 200 && g > 150 && b < 100;
        var running = await r.RenderAsync((int)((mark.Start + 1.5) * 15));
        var before = await r.RenderAsync((int)((mark.Start - 1.2) * 15));
        int ring = Count(running, 0.76, 0, 1, 0.45, Ring), early = Count(before, 0.76, 0, 1, 0.45, Ring);
        _output.WriteLine($"ring pixels: {ring} running, {early} before");
        Assert.True(ring > 300);
        Assert.True(early < ring / 4);
        // A countdown needs its seconds.
        c.Scenes[0].Overlays[0].Seconds = null;
        Assert.Contains("Scene 1: a countdown overlay needs \"seconds\": 1 to 60.", c.Validate());
    }

    [Fact]
    public async Task A_question_card_shows_its_ring_on_every_layout_with_its_own_words()
    {
        var c = Small(new Scene { Kind = SceneKind.Card, Title = "Quick check", Countdown = 4, CountdownLabel = "Say it out loud", Narration = "What is a class?" });
        Assert.Equal(CardLayout.Centered, c.Canvas.CardLayout);
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1.5 });
        var mark = Assert.Single(t.Countdowns(0));
        Assert.True(mark.Card);
        Assert.Equal("Say it out loud", mark.Label);
        using var r = Renderer(t);
        var frame = await r.RenderAsync((int)((mark.Start + 1) * 15));
        int ring = Count(frame, 0.76, 0.5, 1, 1, (rr, g, b) => rr > 200 && g > 150 && b < 100);
        _output.WriteLine($"ring pixels at the bottom right: {ring}");
        Assert.True(ring > 300);
    }

    [Fact]
    public void Short_clips_of_a_scene_leave_its_countdown_out()
    {
        var c = Small(
            new Scene { Kind = SceneKind.Card, Title = "Intro", Chapter = "Intro", Seconds = 2 },
            new Scene
            {
                Kind = SceneKind.Code, Title = "Guess.cs", Code = "int x = 1;", Chapter = "Guess", Narration = "What will this print?",
                Overlays = { new Overlay { Type = OverlayType.Countdown, Seconds = 6 } },
            });
        c.ColdOpen = new ColdOpen { Scene = 2, Seconds = 3 };
        var opened = Restructure.Apply(c);
        Assert.DoesNotContain(opened.Scenes[0].Overlays, o => o.Type == OverlayType.Countdown);   // the hook: 3 s, no ticking
        Assert.Contains(opened.Scenes[^1].Overlays, o => o.Type == OverlayType.Countdown);       // the scene itself keeps it
        var teaser = Teaser.Cut(c, 2.5);
        Assert.All(teaser.Scenes, s => Assert.DoesNotContain(s.Overlays, o => o.Type == OverlayType.Countdown));
        var clips = new CompositionTimeline(teaser);
        Assert.All(Enumerable.Range(0, teaser.Scenes.Count), i => Assert.Empty(clips.Countdowns(i)));
    }

    // ------------------------------------------------------------------ terminal

    private Scene Terminal()
    {
        var file = Path.Combine(_dir.Path, "run.txt");
        File.WriteAllText(file, "\u001b[32mHello\u001b[0m\r\nWorld\r\n\r\n");
        return new Scene
        {
            Kind = SceneKind.Terminal, Title = "Console", Prompt = @"C:\cap>",
            Narration = "First we build the program. Then we run it and read what it prints.",
            Steps =
            {
                new SceneStep { Command = "build hello", Output = new() { "Build succeeded.", "0 warnings" } },
                new SceneStep { Command = "hello", OutputFile = file },
            },
        };
    }

    [Fact]
    public void A_terminal_types_each_command_with_its_sentence_and_prints_what_it_printed()
    {
        var c = Small(Terminal());
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 });
        var plan = t.Lesson(0)!;
        var sentences = LessonSchedule.SentenceStarts(t.NarrationWords(0));
        Assert.Equal(2, sentences.Count);
        Assert.Equal(sentences[0], plan.Steps[0], 6);
        Assert.Equal(sentences[1], plan.Steps[1], 6);
        Assert.Equal(new[] { "build hello", "Build succeeded.", "0 warnings", "hello", "Hello", "World", "" }, plan.Rows.Select(r => r.Text));
        Assert.Equal(@"C:\cap> ", plan.Rows[0].Prompt);
        // Typed at a steady pace, then printed after the key that runs it.
        Assert.Equal(plan.Steps[0] + 11 * LessonSchedule.KeySeconds, plan.Rows[0].TypeEnd, 6);
        Assert.True(plan.Rows[1].Appear > plan.Rows[0].TypeEnd);
        Assert.InRange(t.KeyTimes(0).Count, 8, 16);
        Assert.True(t.Lengths[0] >= plan.End + 1.2 - 1e-9);
        // A step can come with a word instead: "run".
        c.Scenes[0].Steps[1].At = new Moment { Word = "run" };
        var byWord = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 });
        Assert.Equal(LessonSchedule.WordTime(byWord.NarrationWords(0), "run"), byWord.Lesson(0)!.Steps[1]);
        // Mistakes are found before rendering.
        c.Scenes[0].Steps[1].OutputFile = Path.Combine(_dir.Path, "missing.txt");
        c.Scenes[0].Focus.Add(new LineFocus { Step = 3 });
        c.Scenes[0].Focus.Add(new LineFocus { Step = 1, Lines = "5" });
        var problems = string.Join("\n", c.Validate());
        Assert.Contains("Scene 1: step 2: \"outputFile\" was not found", problems);
        Assert.Contains("Scene 1: a focus's \"step\" must be 1 to 2.", problems);
        Assert.Contains("within step 1's 2 lines", problems);
    }

    [Fact]
    public async Task A_terminal_scrolls_marks_and_zooms_on_lines_and_has_a_light_look()
    {
        var scene = Terminal();
        scene.Steps.Add(new SceneStep { Command = "count", Output = Enumerable.Range(1, 60).Select(i => $"line {i}").ToList() });
        scene.Focus.Add(new LineFocus { Step = 1, Lines = "1-2" });
        scene.Focus.Add(new LineFocus { Step = 3, Lines = "1-2" });
        var c = Small(scene);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6 });
        var plan = t.Lesson(0)!;
        Assert.Equal(2, plan.Focus.Count);
        Assert.Equal(plan.Steps[1], plan.Focus[0].End);                 // a focus ends when the next command starts
        Assert.True(double.IsPositiveInfinity(plan.Focus[1].End));        // the last one stays to the end
        Assert.Equal("line 1", plan.Rows[plan.Focus[1].From].Text);
        Assert.Equal("line 2", plan.Rows[plan.Focus[1].To].Text);
        // The mark: an amber tint over the dark window, with an edge and a bar.
        using var r = Renderer(t);
        bool Tint(byte rr, byte g, byte b) => rr is > 40 and < 66 && g is > 32 and < 54 && b < 30;
        var first = await r.RenderAsync((int)((plan.Focus[0].Start + 0.4) * 15));
        var between = await r.RenderAsync((int)((plan.Steps[1] + 0.5) * 15));
        // Sixty lines push lines 1 and 2 out of the window; it scrolls back to them, so they are still marked at the end.
        var end = await r.RenderAsync(t.FrameCount - 2);
        _output.WriteLine($"tint pixels: {Count(first, Tint)} first focus, {Count(between, Tint)} after it, {Count(end, Tint)} at the end");
        Assert.True(Count(first, Tint) > 2000);
        Assert.True(Count(between, Tint) < 200);
        Assert.True(Count(end, Tint) > 2000);
        // Light: dark words on white.
        scene.Theme = "light";
        using var lightRenderer = Renderer(new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 }));
        var light = await lightRenderer.RenderAsync(15);
        int white = Count(light, 0.31, 0.42, 0.69, 0.69, (rr, g, b) => rr > 240 && g > 240 && b > 240);
        _output.WriteLine($"light pixels: {white}");
        Assert.True(white > 40000);
        scene.Theme = "blue";
        Assert.Contains("Scene 1: \"theme\" must be \"dark\" or \"light\".", c.Validate());
    }

    [Fact]
    public void Printed_lines_from_a_file_lose_colour_codes_and_trailing_blank_lines()
    {
        var file = Path.Combine(_dir.Path, "out.txt");
        File.WriteAllText(file, "\u001b[1;31mError\u001b[0m:\tbad\n\n\n");
        Assert.Equal(new[] { "Error:    bad" }, new SceneStep { OutputFile = file }.OutputLines());
        Assert.Empty(new SceneStep { OutputFile = Path.Combine(_dir.Path, "none.txt") }.OutputLines());
    }

    // ------------------------------------------------------------------ memory

    private static Scene Memory() => new()
    {
        Kind = SceneKind.Memory, Title = "Memory", Language = "csharp",
        Code = "int a = 1;\nvar p = new Person(\"Ann\");\np = null;",
        Narration = "We make a number. Then we make a person. Then we let the person go.",
        Steps =
        {
            new SceneStep { CodeLine = 1, Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "a", Type = "int", Value = "1" } } } } },
            new SceneStep
            {
                CodeLine = 2, Note = "A class lives on the heap; p holds where.",
                Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "a", Type = "int", Value = "1" }, new MemoryCell { Name = "p", Type = "Person", Ref = "p1" } } } },
                Heap = new()
                {
                    new HeapObject { Id = "p1", Type = "Person", Fields = { new MemoryCell { Name = "Name", Type = "string", Ref = "s1" } } },
                    new HeapObject { Id = "s1", Type = "string", Value = "\"Ann\"" },
                },
            },
            new SceneStep
            {
                CodeLine = 3,
                Stack = new() { new MemoryFrame { Name = "Main", Variables = { new MemoryCell { Name = "a", Type = "int", Value = "1" }, new MemoryCell { Name = "p", Type = "Person", Ref = "null" } } } },
                Heap = new(),
            },
        },
    };

    [Fact]
    public async Task A_memory_diagram_shows_each_step_with_its_sentence_and_flashes_what_changed()
    {
        var c = Small(Memory());
        Assert.Empty(c.Validate());
        var states = MemoryState.Of(c.Scenes[0]);
        Assert.Equal(new[] { 0, 2, 0 }, states.Select(x => x.Heap.Count));
        Assert.Equal(new[] { "p1", "s1" }, MemoryState.Places(states));
        Assert.True(states[2].Stack[0].Variables[1].IsNull);
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 });
        var plan = t.Lesson(0)!;
        var sentences = LessonSchedule.SentenceStarts(t.NarrationWords(0));
        Assert.Equal(0, plan.Steps[0]);
        Assert.Equal(sentences[1], plan.Steps[1], 6);
        Assert.Equal(sentences[2], plan.Steps[2], 6);
        Assert.Equal(1, plan.StepAt(plan.Steps[1] + 0.1));
        using var r = Renderer(t);
        // The changed cell flashes with an amber outline (and its new arrow is amber too); before it, only the
        // frame name is amber on the diagram side.
        bool Flash(byte rr, byte g, byte b) => rr > 230 && g > 170 && g < 205 && b < 70;
        var fresh = await r.RenderAsync((int)((plan.Steps[1] + 0.4) * 15));
        var calm = await r.RenderAsync((int)((plan.Steps[1] - 0.1) * 15));
        int lit = Count(fresh, 0.4, 0, 1, 1, Flash), still = Count(calm, 0.4, 0, 1, 1, Flash);
        _output.WriteLine($"flash pixels: {lit} just after, {still} before");
        Assert.True(lit > still + 300);
        Assert.NotEqual(await r.RenderAsync((int)((plan.Steps[2] + 1) * 15)), fresh);
        // A reference to an object not on the heap is found before rendering.
        c.Scenes[0].Steps[1].Stack![0].Variables[1].Ref = "p9";
        Assert.Contains("Scene 1: step 2: \"p\" refers to \"p9\", which is not on the heap in this step.", c.Validate());
        c.Scenes[0].Steps[0].CodeLine = 9;
        Assert.Contains("Scene 1: step 1: \"codeLine\" must be 1 to 3.", c.Validate());
    }

    // ------------------------------------------------------------------ a change to code

    [Fact]
    public void A_code_change_is_found_line_by_line()
    {
        var lines = CodeDiff.Of(new[] { "int Total(int a, int b)", "{", "    return a - b;", "}" },
            new[] { "int Total(int a, int b)", "{", "    // Add, not take away.", "    return a + b;", "}" });
        Assert.Equal(new[] { DiffKind.Same, DiffKind.Same, DiffKind.Removed, DiffKind.Added, DiffKind.Added, DiffKind.Same }, lines.Select(l => l.Kind));
        var plan = CodeDiff.Plan(lines, 2);
        Assert.Equal(2 + CodeDiff.MarkSeconds + CodeDiff.HoldSeconds, plan.CloseAt, 6);
        Assert.Equal(plan.CloseAt + CodeDiff.CloseSeconds, plan.Grow[3], 6);
        Assert.True(plan.Grow[4] > plan.Typed[3]);
        Assert.Equal(plan.Typed[4] + 0.1, plan.End, 6);
        // Nothing in common: all out, then all in; very long files are not compared line by line.
        Assert.Equal(new[] { DiffKind.Removed, DiffKind.Added }, CodeDiff.Of(new[] { "a" }, new[] { "b" }).Select(l => l.Kind));
        var watch = Stopwatch.StartNew();
        var big = CodeDiff.Of(Enumerable.Range(0, 1500).Select(i => $"line {i}").ToArray(), Enumerable.Range(0, 1500).Select(i => i % 7 == 0 ? "changed" : $"line {i}").ToArray());
        _output.WriteLine($"1500 lines compared in {watch.ElapsedMilliseconds} ms");
        Assert.Equal(1500 - 215, big.Count(l => l.Kind == DiffKind.Same));   // every seventh line of 1500 changed
        Assert.True(watch.ElapsedMilliseconds < 1500);
    }

    [Fact]
    public async Task A_code_change_marks_the_old_lines_in_orange_and_types_the_new_in_blue()
    {
        var c = Small(new Scene
        {
            Kind = SceneKind.Code, Title = "Total.cs", Language = "csharp",
            Before = "int Total(int a, int b)\n{\n    return a - b;\n}",
            Code = "int Total(int a, int b)\n{\n    // Add, not take away.\n    return a + b;\n}",
            Narration = "This should add two numbers. But it takes one away. So we change the sign.",
        });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 });
        var diff = t.Lesson(0)!.Diff!;
        Assert.Equal(LessonSchedule.SentenceStarts(t.NarrationWords(0))[1], diff.ChangeAt, 6);
        Assert.True(t.Lengths[0] >= diff.End + 1.2 - 1e-9);
        Assert.All(t.KeyTimes(0), k => Assert.True(k >= diff.Grow[3]));
        Assert.True(t.KeyTimes(0).Count > 10);
        using var r = Renderer(t);
        bool Orange(byte rr, byte g, byte b) => rr > 220 && g > 90 && g < 150 && b < 60;
        bool Blue(byte rr, byte g, byte b) => rr < 90 && g > 110 && g < 150 && b > 220;
        var first = await r.RenderAsync(15);                            // in place, before the change
        var marked = await r.RenderAsync((int)((diff.ChangeAt + 0.8) * 15));
        var done = await r.RenderAsync(t.FrameCount - 2);
        // Below the title bar (its file sign is blue too).
        int Code(byte[] frame, Func<byte, byte, byte, bool> test) => Count(frame, 0, 0.31, 1, 1, test);
        _output.WriteLine($"orange {Code(first, Orange)} / {Code(marked, Orange)} / {Code(done, Orange)}; " +
                          $"blue {Code(first, Blue)} / {Code(marked, Blue)} / {Code(done, Blue)}");
        Assert.True(Code(marked, Orange) > 150);
        Assert.True(Code(first, Orange) < 5);
        Assert.True(Code(done, Orange) < 5);
        Assert.True(Code(done, Blue) > 60);
        Assert.True(Code(first, Blue) < 5);
        // Wrong uses are found.
        c.Scenes[0].Reveal = true;
        Assert.Contains("Scene 1: \"before\" and \"reveal\" cannot be used together: the change types the new lines in.", c.Validate());
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "x", ChangeAt = new Moment { Seconds = 1 } });
        Assert.Contains("Scene 2: \"changeAt\" needs \"before\" (the code before the change).", c.Validate());
    }

    [Fact]
    public void Moments_are_read_as_seconds_or_words_and_written_back()
    {
        const string json = """
            { "scenes": [
              { "kind": "code", "code": "b", "before": "a", "changeAt": { "word": "now", "occurrence": 2 } },
              { "kind": "terminal", "steps": [ { "command": "x", "at": 2.5 }, { "command": "y", "at": "go" } ] } ] }
            """;
        var c = VideoComposition.FromJson(json);
        Assert.Equal("now", c.Scenes[0].ChangeAt!.Word);
        Assert.Equal(2, c.Scenes[0].ChangeAt!.Occurrence);
        Assert.Equal(2.5, c.Scenes[1].Steps[0].At!.Seconds);
        Assert.Equal("go", c.Scenes[1].Steps[1].At!.Word);
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(2, again.Scenes[0].ChangeAt!.Occurrence);
        Assert.Equal(2.5, again.Scenes[1].Steps[0].At!.Seconds);
        Assert.Equal("go", again.Scenes[1].Steps[1].At!.Word);
        Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson("""{ "scenes": [ { "kind": "code", "code": "b", "before": "a", "changeAt": { "word": 3 } } ] }"""));
        Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson("""{ "scenes": [ { "kind": "code", "code": "b", "before": "a", "changeAt": [1] } ] }"""));
    }

    // ------------------------------------------------------------------ key terms

    [Fact]
    public async Task A_key_term_shows_the_first_time_it_is_said_and_goes_in_the_glossary()
    {
        var c = Small(
            new Scene { Kind = SceneKind.Card, Title = "Classes", Narration = "A class is a plan for objects. Every class has members." },
            new Scene { Kind = SceneKind.Card, Title = "Lists", Narration = "A list of T grows as you add to it." });
        c.Terms = new()
        {
            new KeyTerm { Term = "class", Meaning = "a plan for objects" },
            new KeyTerm { Term = "List<T>", Meaning = "a list that grows", Say = "list of T" },
            new KeyTerm { Term = "record", Meaning = "a class compared by value" },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4, [1] = 3 });
        var times = t.TermTimes();
        Assert.Equal(t.NarrationWords(0)[1].Start, times[0].At);
        Assert.Equal(t.Starts[1] + t.NarrationWords(1)[1].Start, times[1].At!.Value, 6);
        Assert.Null(times[2].At);
        double at = times[0].At!.Value;
        Assert.Equal("class", Assert.Single(t.TermsAt(at + 1)).Term.Term);
        Assert.Empty(t.TermsAt(at + KeyTerms.ShowSeconds + 0.1));
        // A longer meaning stays on long enough to read: about a second, then three and a half words a second.
        Assert.Equal(KeyTerms.ShowSeconds, KeyTerms.Seconds(new KeyTerm { Term = "class", Meaning = "a plan for objects" }));
        var wordy = new KeyTerm { Term = "garbage collector", Meaning = "the part of the runtime that frees memory no variable can reach any more" };
        Assert.InRange(KeyTerms.Seconds(wordy), 4.5, KeyTerms.LongestSeconds);
        Assert.Equal(KeyTerms.LongestSeconds, KeyTerms.Seconds(new KeyTerm { Term = "x", Meaning = string.Join(" ", Enumerable.Repeat("word", 30)) }));
        Assert.Equal("class — a plan for objects\nList<T> — a list that grows\nrecord — a class compared by value\n", KeyTerms.Glossary(times));
        using var r = Renderer(t);
        bool Label(byte rr, byte g, byte b) => rr > 240 && g > 240 && b > 240;
        var shown = await r.RenderAsync((int)((at + 1) * 15));
        var gone = await r.RenderAsync((int)((at + 3.2) * 15));
        int on = Count(shown, 0, 0, 0.4, 0.25, Label), off = Count(gone, 0, 0, 0.4, 0.25, Label);
        _output.WriteLine($"label pixels: {on} shown, {off} after");
        Assert.True(on > off + 120);
        c.Terms.Add(new KeyTerm { Term = "Class", Meaning = "again" });
        Assert.Contains("The key term \"Class\" is listed twice.", c.Validate());
    }

    // ------------------------------------------------------------------ compile

    private string Lesson(string folder, string title, KeyTerm? term = null)
    {
        Directory.CreateDirectory(Path.Combine(_dir.Path, folder));
        var png = Path.Combine(_dir.Path, folder, "pic.png");
        var bmp = BitmapSource.Create(64, 36, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(unchecked((int)0xFF3366CC), 64 * 36).ToArray(), 64 * 4);
        using (var fs = File.Create(png)) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(bmp)); e.Save(fs); }
        var c = Small(
            new Scene { Kind = SceneKind.Card, Role = "intro", Title = title, Seconds = 1 },
            new Scene { Kind = SceneKind.Card, Title = "Basics", Chapter = "Basics", Seconds = 1, Narration = "A value is copied when you pass it." },
            new Scene { Kind = SceneKind.Image, Image = "pic.png", Seconds = 1 },
            new Scene { Kind = SceneKind.Card, Title = "Recap", Chapter = "Recap in 60 seconds", Seconds = 1, Narration = "Values copy. References share." },
            new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thanks", Seconds = 1 });
        c.Title = title;
        if (term is not null) c.Terms = new() { term };
        var path = Path.Combine(_dir.Path, folder, "video.json");
        File.WriteAllText(path, c.ToJson());
        return path;
    }

    [Fact]
    public void Videos_are_joined_from_chapters_and_scenes_of_others()
    {
        Lesson("a", "Values");
        Lesson("b", "References", new KeyTerm { Term = "value", Meaning = "data copied when passed" });
        var list = CompileList.FromJson("""
            { "title": "Full course", "sources": [
              { "video": "a/video.json", "chapters": ["Recap in 60 seconds"], "id": "A-01" },
              { "video": "b/video.json", "scenes": "2-3", "id": "B-02", "title": "Second lesson" } ] }
            """);
        var notes = new List<string>();
        var c = Compiler.Join(list, _dir.Path, notes);
        Assert.Empty(c.Validate());
        Assert.Equal("Full course", c.Title);
        Assert.Equal(new[] { "Values", "Recap", "Second lesson", "Basics", null }, c.Scenes.Select(s => s.Title));
        Assert.Equal(new[] { "A-01 Recap in 60 seconds", null, "B-02 Basics", null, null }, c.Scenes.Select(s => s.Chapter));
        Assert.Equal("section", c.Scenes[0].Role);
        Assert.Equal("A-01", c.Scenes[0].Subtitle);
        Assert.Equal(Path.Combine(_dir.Path, "b", "pic.png"), c.Scenes[4].Image);
        Assert.Equal("value", Assert.Single(c.Terms!).Term);
        Assert.Contains("Joined 2 videos: 5 scenes.", notes);
        // Without title cards each part starts its own chapter.
        list.TitleCards = false;
        var plain = Compiler.Join(list, _dir.Path, new List<string>());
        Assert.Equal(new[] { "A-01 Recap in 60 seconds", "B-02 Basics", null }, plain.Scenes.Select(s => s.Chapter));
        // Mistakes say what is there.
        list.Sources[0].Chapters = new() { "Nope" };
        var missing = Assert.Throws<InvalidDataException>(() => Compiler.Join(list, _dir.Path, new List<string>()));
        Assert.Contains("Source 1 has no chapter \"Nope\". Its chapters: \"Basics\", \"Recap in 60 seconds\".", missing.Message);
        list.Sources[0].Chapters = null;
        list.Sources[0].Scenes = "4-9";
        Assert.Contains("within its 5 scenes", Assert.Throws<InvalidDataException>(() => Compiler.Join(list, _dir.Path, new List<string>())).Message);
        list.Sources[0].Video = "none/video.json";
        Assert.Contains("was not found", Assert.Throws<InvalidDataException>(() => Compiler.Join(list, _dir.Path, new List<string>())).Message);
    }

    [Fact]
    public async Task A_joined_video_renders_with_its_parts_chapters_and_glossary()
    {
        Lesson("a", "Values");
        Lesson("b", "References", new KeyTerm { Term = "value", Meaning = "data copied when passed" });
        var list = CompileList.FromJson("""
            { "title": "Every recap", "sources": [
              { "video": "a/video.json", "chapters": ["Recap in 60 seconds"], "id": "A-01" },
              { "video": "b/video.json", "chapters": ["Basics"], "id": "B-02" } ] }
            """);
        var c = Compiler.Join(list, _dir.Path, new List<string>());
        var studio = new VideoStudio(new VideoWriter(new ToneVoice()) { CacheFolder = null });
        Directory.CreateDirectory(Path.Combine(_dir.Path, "out"));
        var result = await studio.RenderVideoAsync(c, Path.Combine(_dir.Path, "out", "All.mp4"), false);
        var chapters = File.ReadAllText(Path.ChangeExtension(result.OutputPath, ".chapters.txt"));
        _output.WriteLine(chapters);
        Assert.Contains("A-01 Recap in 60 seconds", chapters);
        Assert.Contains("B-02 Basics", chapters);
        Assert.Equal("value — data copied when passed\n", File.ReadAllText(Path.ChangeExtension(result.OutputPath, ".glossary.txt")));
    }

    [Fact]
    public async Task An_assistant_can_join_videos_from_a_file_or_from_full_paths()
    {
        Lesson("a", "Values");
        Lesson("b", "References");
        var server = new McpServer(null, () => Array.Empty<string>(), studio: new VideoStudio(new VideoWriter(new ToneVoice()) { CacheFolder = null }));
        async Task<JsonObject> Call(JsonObject args)
        {
            var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "compile_video", ["arguments"] = args } };
            var response = (await server.HandleLineAsync(request.ToJsonString()))!;
            return (response["result"] ?? response["error"])!.AsObject();
        }
        string TextOf(JsonObject result) => result["content"]?[0]?["text"]?.GetValue<string>() ?? result["message"]!.GetValue<string>();
        var tools = (await server.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["name"]!.GetValue<string>() == "compile_video");

        // From a file: relative paths are found next to it.
        var file = Path.Combine(_dir.Path, "course.json");
        File.WriteAllText(file, """{ "title": "Course", "sources": [ { "video": "a/video.json", "chapters": ["Basics"], "id": "A-01" }, { "video": "b/video.json", "scenes": "4" } ] }""");
        var output = Path.Combine(_dir.Path, "Course.mp4");
        var made = await Call(new JsonObject { ["compilation_file"] = file, ["output"] = output });
        Assert.Null(made["isError"]);
        Assert.Contains("Joined 2 videos", TextOf(made));
        Assert.True(File.Exists(output));
        Assert.Contains("A-01 Basics", File.ReadAllText(Path.ChangeExtension(output, ".chapters.txt")));

        // Given as JSON, each video needs its full path.
        var loose = await Call(new JsonObject { ["compilation"] = JsonNode.Parse("""{ "sources": [ { "video": "a/video.json" } ] }"""), ["output"] = Path.Combine(_dir.Path, "x.mp4") });
        Assert.True(loose["isError"]!.GetValue<bool>());
        Assert.Contains("full path", TextOf(loose));
        var wrong = await Call(new JsonObject
        {
            ["compilation"] = new JsonObject { ["sources"] = new JsonArray(new JsonObject { ["video"] = Path.Combine(_dir.Path, "a", "video.json"), ["chapters"] = new JsonArray("Nope") }) },
            ["output"] = Path.Combine(_dir.Path, "x.mp4"),
        });
        Assert.True(wrong["isError"]!.GetValue<bool>());
        Assert.Contains("no chapter \"Nope\"", TextOf(wrong));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "x.mp4")));
    }

    [Fact]
    public void The_schemas_and_the_guide_describe_these_features()
    {
        string docs = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "schema");
        var schema = File.ReadAllText(Path.Combine(docs, "clicktrail.video.v1.json"));
        foreach (var name in new[] { "terms", "countdownLabel", "before", "changeAt", "prompt", "theme", "steps", "focus", "outputFile",
                                     "codeLine", "memoryCell", "heapObject", "moment", "terminal", "memory", "countdown", "top-right", "bottom-right",
                                     "choices", "answer", "answerNote", "gap", "bug", "level", "needs", "goals", "ticks", "chapterTitle", "wrong", "try", "asked", "cheatSheet", "practice", "math", "tex", "parts", "markEnd", "circle", "numbered", "write", "board", "wipes", "lines", "duster", "smoke", "statics", "keyboard", "command", "chart", "chartSeries", "chartCallout", "stacked", "depth", "zTitle", "trendAt", "callouts", "structure", "structureStep", "structureValue", "sortAt", "enqueue", "dequeue", "reverse", "buckets", "probe", "balance", "rotateLeft", "rotateRight", "build", "tableFill", "structurePair", "structureSet", "solveAt", "memo", "pairs", "light", "graphEdge", "directed", "positions", "visit", "look", "take", "dijkstra", "prim", "plot", "plotStep", "tangent", "jump", "interval", "guides", "direction", "pen", "aggregates\", \"line", "boxes\", \"sequence\", \"state\", \"flow\", \"useCase", "decision\", \"bar\", \"useCase\", \"actor", "lane", "system", "icon", "moves", "table", "useCase\", \"er", "zone", "zones", "component\", \"package\", \"provided", "line\", \"requires", "inside", "outOf", "changes", "game", "spriteMove", "sheet", "pickup", "health", "follow", "holds", "view", "above", "block", "directions", "foot", "together", "cell", "stage", "backdrop", "rig", "pivot", "swaps", "soft", "mouths", "holding", "mirror", "facing", "brows" })
            Assert.Contains($"\"{name}\"", schema);
        var compile = File.ReadAllText(Path.Combine(docs, "clicktrail.compile.v1.json"));
        foreach (var name in new[] { "clicktrail.compile.v1", "titleCards", "sources", "chapters", "scenes", "id" })
            Assert.Contains($"\"{name}\"", compile);
        var guide = VideoAuthoring.Guide(Personas.BuiltIn, Array.Empty<string>());
        foreach (var words in new[] { "terminal scenes", "memory scenes", "\"type\": \"countdown\"", "countdownLabel", "changeAt", "terms [{ term", "clicktrail.compile.v1",
                                      "a card with choices", "gap { line, text }", "bug: true", "goals { items", "chapters: true", "wrong: \"the code done", "try: true", "asked: \"Priya\"", "cheatSheet: true", "math scenes: math [{ tex", "\\class{name}", "write: \"type\"", "board: \"chalkboard\"", "wipes [{ at, lines }]", "\"duster\"", "\"type\": \"smoke\"", "statics: [{ name", "[{ lines (\"4-6\"), at, end, zoom (true) }]", "sequence \"Ctrl+K, Ctrl+C\"", "keyboard (\"pc\"", "chart scenes: chart { type", "callouts [{ label | point", "structure scenes: structure { type", "sort: \"bubble\"", "type \"hash\" (buckets", "balance: true keeps it an AVL tree", "type \"table\" (rows", "solve \"lcs\"", "type \"graph\": items are the nodes", "solve \"bfs\"", "plot scenes: plot { type", "tangent (an x on the curve", "or simply diagram { text:", "Kind \"box\" is a plain box", "A sequence diagram: diagram { type: \"sequence\"", "Also type \"state\"", "\"useCase\"", "\"er\"", "diagram { moves:", "zone Cloud: Web, Api", "Orders provides IOrders", "diagram { inside: \"Api\" }", "{ changes: true }", "game scenes: game { map", "sample:runner", "a jump to a column lands on what is there", "\"above\" shows a map from above at an angle", "the shortest way round water, trees and rocks", "do: \"build\" makes a", "together: true starts a step", "stage scenes: stage { backdrop", "\"sample:kid\"", "bending for one on the floor", "Mouths take the shape of each sound" })
            Assert.Contains(words, guide);
    }

    // ------------------------------------------------------------------ highlights

    [Fact]
    public async Task A_highlight_has_an_outline_as_well_as_its_tint()
    {
        var png = Path.Combine(_dir.Path, "white.png");
        var bmp = BitmapSource.Create(800, 450, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(-1, 800 * 450).ToArray(), 800 * 4);
        using (var fs = File.Create(png)) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(bmp)); e.Save(fs); }
        var c = Small(new Scene
        {
            Kind = SceneKind.Image, Image = png, Seconds = 2,
            Overlays = { new Overlay { Type = OverlayType.Highlight, X = 200, Y = 150, Width = 400, Height = 100 } },
        });
        using var r = Renderer(new CompositionTimeline(c));
        var frame = await r.RenderAsync(15);
        // The accent darkened to 70% for the edge (about 171, 136, 43); the tint is a pale yellow.
        int edge = Count(frame, (rr, g, b) => rr is > 140 and < 205 && g is > 105 and < 170 && b < 90);
        _output.WriteLine($"edge pixels: {edge}");
        Assert.True(edge > 500);
    }

    // ------------------------------------------------------------------ speed

    [Fact]
    public async Task Long_terminals_and_memory_diagrams_stay_quick_to_draw()
    {
        // A terminal that printed 1500 lines draws about as fast as one that printed 15: both are timed side by side,
        // so a busy computer slows both alike. A loose limit on its own catches anything that hangs.
        VideoComposition Console(int lines)
        {
            var scene = Terminal();
            scene.Steps.Add(new SceneStep { Command = "log", Output = Enumerable.Range(1, lines).Select(i => $"entry {i}: something happened at step {i}").ToList() });
            var c = Small(scene, Memory());
            c.Canvas.Resolution = "Full HD";
            return c;
        }
        var (shortOne, longOne) = (Console(15), Console(1500));
        var clock = Stopwatch.StartNew();
        var longTimeline = new CompositionTimeline(longOne, new Dictionary<int, double> { [0] = 5, [1] = 5 });
        double built = clock.Elapsed.TotalMilliseconds;
        var shortTimeline = new CompositionTimeline(shortOne, new Dictionary<int, double> { [0] = 5, [1] = 5 });
        using var fewR = Renderer(shortTimeline);
        using var manyR = Renderer(longTimeline);
        fewR.ReuseRepeats = manyR.ReuseRepeats = false;   // every frame drawn, none taken from the last one
        await fewR.RenderAsync(1);
        await manyR.RenderAsync(1);
        // The same moments of each, one frame of one then the same frame of the other, so both see the same load;
        // each frame's quickest of three counts. The middle ratio of the 24 is the one judged, so a moment when another
        // program is busy can't decide it; a long console that really drew slowly would raise every ratio.
        double few = 0, many = 0;
        var ratios = new List<double>();
        for (int k = 0; k < 24; k++)
        {
            double bestFew = double.MaxValue, bestMany = double.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                var watch = Stopwatch.StartNew();
                await fewR.RenderAsync((int)(shortTimeline.Duration * k / 24 * shortOne.Canvas.Fps));
                bestFew = Math.Min(bestFew, watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                await manyR.RenderAsync((int)(longTimeline.Duration * k / 24 * longOne.Canvas.Fps));
                bestMany = Math.Min(bestMany, watch.Elapsed.TotalMilliseconds);
            }
            few += bestFew / 24;
            many += bestMany / 24;
            ratios.Add((bestMany - 5) / bestFew);
        }
        ratios.Sort();
        double middle = (ratios[11] + ratios[12]) / 2;
        _output.WriteLine($"timeline {built:0} ms; at 1080p {few:0.0} ms a frame with 15 lines, {many:0.0} ms with 1500; middle ratio {middle:0.00}");
        Assert.True(built < 500);
        Assert.True(middle < 1.6, $"{many:0.0} ms against {few:0.0} ms, middle ratio {middle:0.00}");
        Assert.True(many < 400, $"{many:0.0} ms a frame");
    }

    // ------------------------------------------------------------------ found in review

    [Fact]
    public async Task A_full_heap_still_draws_and_a_heap_too_big_to_read_is_refused()
    {
        HeapObject Big(string id, int fields) => new()
        {
            Id = id, Type = "Node",
            Fields = Enumerable.Range(1, fields).Select(f => new MemoryCell { Name = "f" + f, Type = "int", Value = f.ToString(System.Globalization.CultureInfo.InvariantCulture) }).ToList(),
        };
        var scene = new Scene
        {
            Kind = SceneKind.Memory, Title = "Heap", Narration = "Many objects.",
            Steps = { new SceneStep { Stack = new() { new MemoryFrame { Name = "Main" } }, Heap = Enumerable.Range(1, 12).Select(i => Big("n" + i, i == 1 ? 12 : 1)).ToList() } },
        };
        var c = Small(scene);
        Assert.Contains("Scene 1: the heap needs 78 lines to show its 12 objects, too many to read (up to 24). Show fewer objects or fields, or split the scene.", c.Validate());
        // Not checked first (an older file, a program building it), it still draws: small, but no failed frame.
        using (var r = Renderer(new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1 })))
            Assert.NotEmpty(await r.RenderAsync(10));
        // At the limit it is allowed: six objects of three fields in two columns.
        scene.Steps[0].Heap = Enumerable.Range(1, 6).Select(i => Big("n" + i, 3)).ToList();
        Assert.Empty(c.Validate());
    }

    [Fact]
    public void A_method_calling_itself_keeps_each_frames_values_apart()
    {
        var state = new MemoryState(
            new[]
            {
                new MemoryFrame { Name = "Visit", Variables = { new MemoryCell { Name = "node", Ref = "a" } } },
                new MemoryFrame { Name = "Visit", Variables = { new MemoryCell { Name = "node", Ref = "b" } } },
            },
            new[] { new HeapObject { Id = "a", Type = "Node", Fields = { new MemoryCell { Name = "", Value = "1" }, new MemoryCell { Name = "", Value = "2" } } }, new HeapObject { Id = "b", Type = "Node" } });
        var keys = CompositionRenderer.Cells(state).Select(x => x.Key).ToList();
        Assert.Equal(4, keys.Count);
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Steps_wait_through_a_freeze_like_the_words_do()
    {
        var scene = Terminal();
        scene.Narration = "First we build the program and look at what it says back to us here. Then we run it.";
        var c = Small(scene);
        var plain = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 }).Lesson(0)!;
        // The picture stops for a second early on, while the voice goes on.
        scene.Freezes.Add(new FreezeFrame { At = 0.2, Seconds = 1, Text = "Look" });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 5 });
        var frozen = t.Lesson(0)!;
        var sentences = LessonSchedule.SentenceStarts(t.NarrationWords(0));
        // The second command still comes with its sentence as the viewer hears it: a second earlier in the action.
        Assert.Equal(sentences[1], plain.Steps[1], 2);
        Assert.Equal(sentences[1], t.SeenTime(0, frozen.Steps[1]), 2);
        Assert.Equal(plain.Steps[1] - 1, frozen.Steps[1], 2);
    }

    [Fact]
    public void Odd_moments_and_odd_console_output_are_handled()
    {
        Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson("""{ "scenes": [ { "kind": "terminal", "steps": [ { "command": "x", "at": "NaN" } ] } ] }"""));
        Assert.Contains("Scene 1: step 1's \"at\" must be 0 to 600 seconds.",
            Small(new Scene { Kind = SceneKind.Terminal, Steps = { new SceneStep { Command = "x", At = new Moment { Seconds = double.NaN } } } }).Validate());
        // A word with seconds to fall back on keeps both through a copy.
        var c = VideoComposition.FromJson("""{ "scenes": [ { "kind": "code", "code": "b", "before": "a", "changeAt": { "word": "now", "seconds": 4 } } ] }""");
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(("now", 4.0), (again.Scenes[0].ChangeAt!.Word, again.Scenes[0].ChangeAt!.Seconds!.Value));
        // A progress bar rewritten with carriage returns shows as its last state; links and charset codes are taken out.
        var file = Path.Combine(_dir.Path, "progress.txt");
        File.WriteAllText(file, "Copying 10%\rCopying 50%\rCopying 100%\r\nSee \u001b]8;;https://example.test/a\u001b\\the docs\u001b]8;;\u001b\\ \u001b(Bnow\n");
        Assert.Equal(new[] { "Copying 100%", "See the docs now" }, new SceneStep { OutputFile = file }.OutputLines());
    }

    [Fact]
    public void Compiling_handles_repeated_chapter_names_part_edges_and_mistakes()
    {
        Lesson("a", "Values");
        var path = Path.Combine(_dir.Path, "a", "video.json");
        var c = VideoComposition.FromJson(File.ReadAllText(path));
        c.Scenes[2].Chapter = "Basics";               // the picture names its own chapter again: still part of Basics
        c.Scenes[2].Narration = "See the picture.";
        c.Scenes[2].VoiceCarry = 1;                     // into the recap, which is not taken
        File.WriteAllText(path, c.ToJson());
        var list = CompileList.FromJson("""{ "sources": [ { "video": "a/video.json", "chapters": ["Basics"] } ] }""");
        var joined = Compiler.Join(list, _dir.Path, new List<string>());
        Assert.Equal(new[] { "Values", "Basics", null }, joined.Scenes.Select(s => s.Title));
        Assert.Null(joined.Scenes[^1].VoiceCarry);
        Assert.Empty(joined.Validate());
        list.Sources[0].Chapters = null;
        list.Sources[0].Scenes = " , ";
        Assert.Contains("no scenes were picked", Assert.Throws<InvalidDataException>(() => Compiler.Join(list, _dir.Path, new List<string>())).Message);
    }

    [Fact]
    public async Task A_countdown_on_a_code_scene_shows_on_a_canvas_of_picture_cards()
    {
        var c = Small(new Scene { Kind = SceneKind.Code, Title = "Guess.cs", Code = "int x = 1;", Countdown = 4, Narration = "Guess." });
        c.Canvas.CardLayout = CardLayout.Picture;
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1 });
        var mark = Assert.Single(t.Countdowns(0));
        using var r = Renderer(t);
        var frame = await r.RenderAsync((int)((mark.Start + 1) * 15));
        Assert.True(Count(frame, 0.76, 0.5, 1, 1, (rr, g, b) => rr > 200 && g > 150 && b < 100) > 300);
    }

    [Fact]
    public async Task A_card_has_one_countdown_in_every_layout()
    {
        async Task<byte[]> Drawn(Action<Scene> more, CardLayout? layout, CardLayout canvas = CardLayout.Centered)
        {
            var s = new Scene { Kind = SceneKind.Card, Title = "Think first", Seconds = 1, Countdown = 4, Layout = layout };
            more(s);
            var c = Small(s);
            c.Canvas.CardLayout = canvas;
            var t = new CompositionTimeline(c);
            using var r = Renderer(t);
            return await r.RenderAsync((int)((Assert.Single(t.Countdowns(0)).Start + 1) * 15));
        }
        static int Ring(byte[] frame, double x0, double y0) => Count(frame, x0, y0, 1, 1, (rr, g, b) => rr > 200 && g > 150 && b < 100);
        static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

        // Points stand in a column of their own in every layout: a large ring beside them, and none in the corner.
        Action<Scene> points = s => s.Points = new() { new CardPoint { Text = "What is an order?", Start = 0 }, new CardPoint { Text = "Who pays for it?", Start = 0.2 } };
        var beside = await Drawn(points, CardLayout.Picture);
        Assert.True(Ring(beside, 0.5, 0) > 3000);
        Assert.Equal(0, Ring(beside, 0.9, 0.75));
        foreach (var layout in new CardLayout?[] { null, CardLayout.Centered, CardLayout.Left, CardLayout.Split, CardLayout.Chapter })
            Assert.True(Same(beside, await Drawn(points, layout)), $"points, layout {layout}");
        Assert.True(Same(beside, await Drawn(points, CardLayout.Left, CardLayout.Picture)));

        // A question looks the same in every layout: its ring is in the corner, and the choices leave room for it.
        foreach (Action<Scene> question in new Action<Scene>[]
                 {
                     s => (s.Choices, s.Answer) = (new() { "A number", "A customer", "What is bought" }, 3),
                     s => s.Asked = "Priya",
                 })
        {
            var usual = await Drawn(question, null);
            Assert.True(Ring(usual, 0.85, 0.7) > 300);
            Assert.True(Same(usual, await Drawn(question, CardLayout.Picture)));
            Assert.True(Same(usual, await Drawn(question, null, CardLayout.Picture)));
        }

        // A card with only its title has the ring of its layout: beside it in the picture layout, in the corner in the others.
        Assert.Equal(0, Ring(await Drawn(_ => { }, CardLayout.Picture), 0.9, 0.75));
        Assert.True(Ring(await Drawn(_ => { }, CardLayout.Left), 0.85, 0.7) > 300);
        // And one that only shows its elements has it in the corner, also where cards are picture cards.
        Assert.True(Ring(await Drawn(s => s.Title = null, null, CardLayout.Picture), 0.85, 0.7) > 300);
    }
}
