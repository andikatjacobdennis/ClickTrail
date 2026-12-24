using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>
/// Writes down what is said in recordings: as a text or captions of their own, or into the scenes of a video. For the command line, the review, the video editor
/// and assistants. Everything is done on this computer.
/// </summary>
public sealed class SpokenStudio
{
    private readonly ICompositionWriter _writer;

    public SpokenStudio(ICompositionWriter writer) => _writer = writer;

    /// <summary>The kinds of files the words of a recording can be saved as.</summary>
    public static readonly IReadOnlyList<string> Kinds = new[] { ".srt", ".vtt", ".txt", ".json" };

    /// <summary>Why nothing can be written down now; null when it can.</summary>
    /// <param name="language">The language that is spoken, when it is known.</param>
    public string? WhyNot(string? language = null) =>
        _writer.Listener is not { } reader ? T("This computer cannot write down what is said.")
        : !reader.IsInstalled ? T($"To write down what is said, ClickTrail needs a speech model ({reader.SizeText}, downloaded once): Settings > Video > Speech to text.")
        : !reader.IsAvailable ? T("This computer cannot write down what is said.")
        : language is { Length: > 0 } && !reader.Understands(language) ? T($"Speech to text does not understand this language: {LanguageCodes.NativeName(language)}.")
        : null;

    /// <summary>What is worth knowing after something was written down.</summary>
    public static string ReadThrough => T("What is said was written down as the text of the scenes. Read it through: names and rare words are often heard wrongly.");
    public static string TimesSet => T("The words of your text have the times at which they are said.");
    public static string NothingHeard => T("No words were heard in the recorded voice, so nothing was written down.");

    /// <summary>The words of a sound file or a video, with when each is said.</summary>
    /// <param name="start">When the file begins, in seconds of what it belongs to: the words' times are in these seconds.</param>
    /// <param name="within">Only these stretches are read, in the same seconds; null for all of it.</param>
    public IReadOnlyList<TimedWord> Words(string file, double start = 0, IReadOnlyList<(double Start, double End)>? within = null, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        try { return Read(file, start, within, progress is null ? null : new Part(p => progress.Report((int)(p * 100))), ct); }
        finally { _writer.Listener?.Rest(); }
    }

    private IReadOnlyList<TimedWord> Read(string file, double start, IReadOnlyList<(double Start, double End)>? within, IProgress<double>? progress, CancellationToken ct)
    {
        if (WhyNot() is { } why) throw new ExportException(ExportError.WriteFailed, why);
        var sound = _writer.Sound(file, ct) ?? throw new ExportException(ExportError.WriteFailed, T("This computer cannot write down what is said."));
        var words = SpokenWords.Read(sound, _writer.Listener!, progress, ct, within?.Select(w => (w.Start - start, w.End - start)).ToList());
        return start == 0 ? words : words.Select(w => w with { Start = w.Start + start, End = w.End + start }).ToList();
    }

    /// <summary>
    /// What is said in the scenes of a video that have a recorded voice: your own recording, or the voice recorded with a screen. Scenes in which nothing is heard
    /// are among them, without words.
    /// </summary>
    /// <param name="which">Only these scenes (by their numbers in the file, from 1); null for all. Scenes that come from another file are written down there.</param>
    public IReadOnlyList<HeardScene> Scenes(VideoComposition c, Func<int, bool>? which = null, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (WhyNot(c.Language) is { } why) throw new ExportException(ExportError.WriteFailed, why);
        var wanted = Enumerable.Range(0, c.Scenes.Count).Where(i => c.PlaceInFile(i) is { } n && (which is null || which(n)) && SpokenScenes.Speaks(c, i)).ToList();
        int Number(int i) => c.PlaceInFile(i)!.Value;
        var jobs = new List<(double Seconds, Func<IProgress<double>, IEnumerable<HeardScene>> Do)>();
        var own = wanted.Any(i => c.RecordingParts(i).Count > 0) ? _writer.Recordings(c, ct) : null;
        foreach (int i in wanted)
            if (own?.GetValueOrDefault(i) is { } sound)
                jobs.Add((sound.Seconds, p => new[] { SpokenScenes.InRecording(Number(i), SpokenWords.Read(sound, _writer.Listener!, p, ct), sound, c.Scenes[i], c.Voice) }));
        // A voice recorded with a screen goes on from scene to scene, so what they show of it is read together.
        var screens = wanted.Where(i => Footages.Speaks(c, i)).Select(i => (Scene: i, Shown: Footages.Of(c, c.Scenes[i])!)).ToList();
        foreach (var group in screens.GroupBy(s => (File: s.Shown.Recording.Microphone!.File.ToUpperInvariant(), s.Shown.Recording.Microphone.Start)))
        {
            var voice = group.First().Shown.Recording.Microphone!;
            var shown = Joined(group.Select(s => (s.Shown.From - 0.3, s.Shown.To + 0.3)));
            jobs.Add((shown.Sum(s => s.End - s.Start), p =>
            {
                var words = Read(voice.File, voice.Start, shown, p, ct);
                var voiced = Voiced(voice, ct);
                return group.Select(s => SpokenScenes.OnScreen(Number(s.Scene), words, voiced, s.Shown, SceneClock.For(c.Scenes[s.Scene]))).ToList();
            }));
        }
        double all = Math.Max(0.1, jobs.Sum(j => j.Seconds)), done = 0;
        var heard = new List<HeardScene>();
        try
        {
            foreach (var (seconds, work) in jobs)
            {
                ct.ThrowIfCancellationRequested();
                double before = done;
                heard.AddRange(work(new Part(p => progress?.Report((int)((before + p * seconds) / all * 100)))));
                done += seconds;
                progress?.Report((int)(done / all * 100));
            }
        }
        finally { _writer.Listener!.Rest(); }
        return heard.OrderBy(h => h.Scene).ToList();
    }

    /// <summary>Where a recorded voice speaks, in seconds of the screen's video.</summary>
    private IReadOnlyList<(double Start, double End)> Voiced(RecordedSound voice, CancellationToken ct) =>
        (_writer.Heard(voice.File, ct) ?? Array.Empty<(double, double)>()).Select(h => (h.Start + voice.Start, h.End + voice.Start)).ToList();

    private static List<(double Start, double End)> Joined(IEnumerable<(double Start, double End)> stretches)
    {
        var made = new List<(double Start, double End)>();
        foreach (var s in stretches.OrderBy(s => s.Start))
            if (made.Count > 0 && s.Start <= made[^1].End) made[^1] = (made[^1].Start, Math.Max(made[^1].End, s.End));
            else made.Add(s);
        return made;
    }

    private sealed class Part(Action<double> tell) : IProgress<double> { public void Report(double value) => tell(value); }

    /// <summary>
    /// Puts the words of a screen's recorded voice into the scenes that play it. A text the author gave stays as it is. Returns how many scenes took the words as
    /// their text, and how many have a text of which less than half was heard.
    /// </summary>
    /// <param name="words">The words, in seconds of the screen's video.</param>
    /// <param name="voiced">Where somebody speaks, in the same seconds.</param>
    internal static (int Written, int Differ) Fill(VideoComposition c, IReadOnlyList<TimedWord> words, IReadOnlyList<(double Start, double End)> voiced)
    {
        int scenes = 0, differ = 0;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (!Footages.Speaks(c, i) || Footages.Of(c, c.Scenes[i]) is not { } shown) continue;
            if (SpokenScenes.Of(SpokenScenes.OnScreen(i + 1, words, voiced, shown, SceneClock.For(c.Scenes[i])), c.Scenes[i], complete: false) is not { } written) continue;
            SpokenScenes.Put(c.Scenes[i], written);
            if (written.Narration is not null) scenes++;
            if (written.Differs) differ++;
        }
        return (scenes, differ);
    }

    /// <summary>
    /// Whether a scene could take something from what is said in it: it has no text yet, its words have no times of their own, or it shows more of its recording than its
    /// text says.
    /// </summary>
    /// <param name="scene">Its number in the file, from 1.</param>
    public bool Wants(VideoComposition c, int scene, bool again, CancellationToken ct = default)
    {
        if (c.SceneInFile(scene) is not (>= 0 and var i) || !SpokenScenes.Speaks(c, i)) return false;
        var s = c.Scenes[i];
        if (again || string.IsNullOrWhiteSpace(s.Narration) || s.WordTimes is not { Count: > 0 }) return true;
        if (!Footages.Speaks(c, i) || Footages.Of(c, s) is not { Recording.Microphone: { } voice } shown) return false;
        var clock = SceneClock.For(s);
        return SpokenScenes.Unwritten(s, shown.Lasts(clock), SpokenScenes.OnScreen(scene, Array.Empty<TimedWord>(), Voiced(voice, ct), shown, clock).Voiced).Count > 0;
    }

    // ------------------------------------------------------------------ told and saved

    /// <summary>What was heard in each scene and what is done with it, in words.</summary>
    public static string Report(IReadOnlyList<HeardScene> heard, IReadOnlyList<WrittenDown> written)
    {
        var lines = new List<string>();
        foreach (var h in heard)
        {
            var w = written.FirstOrDefault(x => x.Scene == h.Scene);
            lines.Add($"Scene {h.Scene}: " + (h.Words.Count == 0 ? "nothing was heard that could be written down."
                : w is null ? "its text and the times of its words fit what is said."
                : w.Differs ? $"something else is said than its text (only {Math.Round(w.Share * 100)}% of the text was heard). With --again it takes what is said: \"{Short(h.Text)}\""
                : w.Narration is { } text ? $"\"{Short(text)}\""
                : $"it keeps its text; {Many(w.Times.Count, "word")} {(w.Times.Count == 1 ? "has" : "have")} now the time at which {(w.Times.Count == 1 ? "it is" : "they are")} said."));
        }
        return string.Join("\n", lines);
    }

    /// <summary>The beginning of a long text.</summary>
    public static string Short(string text) => text.Length <= 160 ? text : text[..(text.LastIndexOf(' ', 157) is > 0 and var at ? at : 157)] + "…";

    private static string Many(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? "" : "s")}";

    /// <summary>The words of a recording to be read in a window: a paragraph a line, with when it begins.</summary>
    public static string Shown(IReadOnlyList<TimedWord> words)
    {
        var text = new StringBuilder();
        var sentences = SpokenWords.Sentences(words);
        int line = 0;
        for (int i = 0; i < sentences.Count; i++)
        {
            var s = sentences[i];
            // A new line after a longer pause, and now and then so that a place is easily found.
            if (i > 0 && s.Start - sentences[i - 1].End <= 1.5 && text.Length - line <= 300) { text.Append(' ').Append(s.Text); continue; }
            if (i > 0) text.Append('\n');
            line = text.Length;
            text.Append(CultureInfo.InvariantCulture, $"{(int)(s.Start / 60)}:{(int)(s.Start % 60):00}  ").Append(s.Text);
        }
        return text.ToString();
    }

    /// <summary>Saves the words of a recording as captions (.srt, .vtt), as text (.txt) or as data (.json), by the ending of the file's name.</summary>
    public static void Save(IReadOnlyList<TimedWord> words, string path, string? language)
    {
        string text = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".srt" => CaptionFiles.Srt(SpokenWords.Captions(words)),
            ".vtt" => CaptionFiles.WebVtt(SpokenWords.Captions(words), new VideoComposition { Language = language }),
            ".txt" => SpokenWords.Text(words) + "\n",
            ".json" => "[" + string.Join(",", words.Select(w => "\n  " + JsonSerializer.Serialize(new { word = w.Text, start = Math.Round(w.Start, 2), end = Math.Round(w.End, 2) }, Plain))) + "\n]\n",
            _ => throw new ArgumentException($"Give --out as one of: {string.Join(", ", Kinds)}."),
        };
        ResilientIO.WriteAtomic(path, s => s.Write(new UTF8Encoding(false).GetBytes(text)));
    }

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
