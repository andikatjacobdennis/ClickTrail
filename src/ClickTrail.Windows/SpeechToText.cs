using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using SherpaOnnx;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Writes down what is said in a recording, with a neural model that runs on this computer. The model (about 466 MB) is downloaded once, on request; after that
/// no connection is needed and no sound leaves the computer. It knows 25 languages of Europe and finds out by itself which of them is spoken.
/// <para>
/// The engine needs more than a gigabyte of memory, and it ends its whole program when something is wrong with the model's files. So a second ClickTrail without a
/// window does the work (see <see cref="Helpers"/>): whatever happens there, a recording and an open video go on, it stops the moment it is told to, and its memory is
/// free again when it has done its work.
/// </para>
/// </summary>
public sealed class SpeechToText : ISpeechReader, IDisposable
{
    /// <summary>The word that starts ClickTrail as the helper.</summary>
    public const string Command = "speech-to-text";

    private const string Archive = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8";
    private const long Bytes = 488_251_891, Unpacked = 672_000_000;
    private static readonly string Url = $"https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/{Archive}.tar.bz2";
    private const string Encoder = "encoder.int8.onnx", Decoder = "decoder.int8.onnx", Joiner = "joiner.int8.onnx", Pieces = "tokens.txt";
    private static readonly string[] Files = { Encoder, Decoder, Joiner, Pieces };

    /// <summary>The languages the model was made for.</summary>
    internal static readonly string[] Languages =
        { "en", "de", "fr", "es", "pt", "it", "nl", "pl", "cs", "sk", "sl", "hr", "bg", "uk", "ru", "ro", "hu", "el", "da", "sv", "fi", "et", "lv", "lt", "mt" };

    /// <summary>How many samples a second the model hears.</summary>
    internal const int Rate = 16_000;

    /// <summary>The first piece waits for the model, which is read from the disk.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _folder;
    private readonly Func<(TextWriter Asks, TextReader Answers, Action Stop)?> _start;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (TextWriter Asks, TextReader Answers, Action Stop)? _helper;
    private Engine? _engine;
    private int _number;

    public SpeechToText() : this(null, () => Helpers.Program is { } program ? Helpers.Start(program, Command) : null) { }

    /// <param name="folder">Where the model lives (tests point this at one of their own).</param>
    /// <param name="start">Starts the helper; when there is none, the work is done in this program.</param>
    internal SpeechToText(string? folder, Func<(TextWriter Asks, TextReader Answers, Action Stop)?> start) =>
        (_folder, _start) = (folder ?? Path.Combine(ClickTrail.Core.Storage.AppPaths.Local, "Voices", "speech-to-text-1.0"), start);

    public bool IsInstalled => File.Exists(Path.Combine(_folder, ModelFiles.InstalledMark)) && Files.All(f => File.Exists(Path.Combine(_folder, f)));
    public bool IsAvailable => IsInstalled && Environment.Is64BitProcess;
    public string SizeText => $"{Bytes / 1024.0 / 1024:0} MB";

    public bool Understands(string language) => Languages.Any(l => LanguageCodes.Same(l, language));

    public IReadOnlyList<TimedWord> Read(PcmAudio sound, CancellationToken ct)
    {
        if (!IsAvailable) throw Cannot(Incomplete);
        _gate.Wait(ct);
        bool done = false;
        try
        {
            var samples = ForEngine(sound);
            int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
            var words = _engine is null && (_helper ??= _start()) is { } helper ? Asked(helper, samples, threads, ct) : (_engine ??= new Engine(_folder, threads)).Read(samples);
            done = true;
            return words;
        }
        finally
        {
            if (!done) Stop();   // what it is doing now is no longer wanted, or it is gone
            _gate.Release();
        }
    }

    public void Rest()
    {
        _gate.Wait();
        try { Stop(); }
        finally { _gate.Release(); }
    }

    private void Stop()
    {
        _helper?.Stop();
        _helper = null;
        _engine?.Dispose();
        _engine = null;
    }

    public void Dispose() => Stop();

    public Task DownloadAsync(IProgress<double>? progress, CancellationToken ct) => ModelFiles.DownloadAsync(Url, Bytes, Unpacked, _folder, Rest, progress, ct);

    public void Remove()
    {
        Rest();
        ModelFiles.Remove(_folder);
    }

    private const string Incomplete = "incomplete", Older = "older library";

    /// <summary>What to tell when it did not work.</summary>
    private static ExportException Cannot(string why) => new(ExportError.WriteFailed, why switch
    {
        Incomplete => T("The model that writes down what is said is not complete. Remove it and download it again in Settings > Video."),
        Older => T("What is said cannot be written down now, because an older copy of a part it needs is already in use. Close ClickTrail and start it again."),
        _ => T("What is said could not be written down: that part of ClickTrail has stopped. It needs about 1.5 GB of free memory, so close other programs and try again. If that does not help, remove its model and download it again in Settings > Video."),
    });

    // ------------------------------------------------------------------ this program and its helper

    /// <summary>One question to the helper: where the model is, how many threads it may use, and a piece of sound.</summary>
    private sealed record Question(int Number, string Folder, int Threads, byte[] Samples);

    /// <summary>Its answer to the question of that number: the words, or why there are none.</summary>
    private sealed record Answer(int Number, IReadOnlyList<TimedWord>? Words = null, string? Why = null);

    private IReadOnlyList<TimedWord> Asked((TextWriter Asks, TextReader Answers, Action Stop) helper, short[] samples, int threads, CancellationToken ct)
    {
        try
        {
            helper.Asks.WriteLine(JsonSerializer.Serialize(new Question(++_number, _folder, threads, MemoryMarshal.AsBytes(samples.AsSpan()).ToArray()), Json));
            helper.Asks.Flush();
            long start = Stopwatch.GetTimestamp();
            while (Patience - Stopwatch.GetElapsedTime(start) is { Ticks: > 0 } left)
            {
                if (helper.Answers.ReadLineAsync().WaitAsync(left, ct).GetAwaiter().GetResult() is not { } line) break;
                if (!line.StartsWith('{') || JsonSerializer.Deserialize<Answer>(line, Json) is not { } answer || answer.Number != _number) continue;
                return answer.Words ?? throw Cannot(answer.Why ?? "");
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or TimeoutException or ObjectDisposedException or InvalidOperationException) { }
        throw Cannot("");
    }

    /// <summary>The helper: writes down one piece of sound for each line it is asked, until there are no more.</summary>
    public static int Serve(TextReader asked, TextWriter told)
    {
        Engine? engine = null;
        try
        {
            while (asked.ReadLine() is { } line)
            {
                told.WriteLine(JsonSerializer.Serialize(Reply(line, ref engine), Json));
                told.Flush();
            }
        }
        catch (IOException) { /* the one who asked is gone */ }
        finally { engine?.Dispose(); }
        return 0;
    }

    private static Answer Reply(string line, ref Engine? engine)
    {
        int number = 0;
        try
        {
            if (JsonSerializer.Deserialize<Question>(line, Json) is not { } question) return new Answer(number, Why: "nothing");
            number = question.Number;
            engine ??= new Engine(question.Folder, question.Threads);
            return new Answer(number, engine.Read(MemoryMarshal.Cast<byte, short>(question.Samples).ToArray()));
        }
        catch (Exception ex) when (ex is JsonException or DllNotFoundException or BadImageFormatException) { return new Answer(number, Why: "nothing"); }
        catch (NotReady ex) { return new Answer(number, Why: ex.Message); }
    }

    private sealed class NotReady(string why) : Exception(why);

    // ------------------------------------------------------------------ the engine

    private sealed class Engine : IDisposable
    {
        private readonly OfflineRecognizer _reader;

        public Engine(string folder, int threads)
        {
            // The engine ends the program when a file is not there.
            if (!Files.All(f => File.Exists(Path.Combine(folder, f)))) throw new NotReady(Incomplete);
            if (!VoiceLibrary.Load()) throw new NotReady(Older);
            var config = new OfflineRecognizerConfig();
            config.FeatConfig.SampleRate = Rate;
            config.FeatConfig.FeatureDim = 80;
            config.ModelConfig.Transducer.Encoder = Path.Combine(folder, Encoder);
            config.ModelConfig.Transducer.Decoder = Path.Combine(folder, Decoder);
            config.ModelConfig.Transducer.Joiner = Path.Combine(folder, Joiner);
            config.ModelConfig.Tokens = Path.Combine(folder, Pieces);
            config.ModelConfig.ModelType = "nemo_transducer";
            config.ModelConfig.NumThreads = threads;
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.Debug = 0;
            config.DecodingMethod = "greedy_search";
            _reader = new OfflineRecognizer(config);
        }

        public IReadOnlyList<TimedWord> Read(short[] samples)
        {
            // A little quiet after the last word, so that it is heard to its end.
            var heard = new float[samples.Length + Rate * 2 / 5];
            for (int i = 0; i < samples.Length; i++) heard[i] = samples[i] / 32768f;
            using var stream = _reader.CreateStream();
            stream.AcceptWaveform(Rate, heard);
            _reader.Decode(stream);
            var said = stream.Result;
            return SpokenWords.FromPieces(said.Tokens, said.Timestamps, said.Durations, samples.Length / (double)Rate);
        }

        public void Dispose() => _reader.Dispose();
    }

    /// <summary>
    /// A sound with as many samples a second as the model hears. What is higher than such a sound can hold is taken out first: it would come back as other tones.
    /// </summary>
    internal static short[] ForEngine(PcmAudio sound)
    {
        var from = sound.Samples;
        int rate = sound.SampleRate;
        if (rate == Rate || from.Length == 0) return from;
        int common = (int)System.Numerics.BigInteger.GreatestCommonDivisor(rate, Rate), up = Rate / common, down = rate / common;
        double cut = Math.Min(1, Rate / (double)rate) * 0.94;
        int half = (int)Math.Ceiling(12 / cut);
        // A new sample lies at one of a few places between two old ones: for each, how much the old ones around it count.
        var share = new float[up][];
        for (int p = 0; p < up; p++)
        {
            var row = new double[2 * half];
            for (int k = 0; k < row.Length; k++)
            {
                double x = k - half + 1 - p / (double)up, a = Math.PI * cut * x;
                row[k] = Math.Abs(x) >= half ? 0 : (Math.Abs(a) < 1e-9 ? 1 : Math.Sin(a) / a) * (0.5 + 0.5 * Math.Cos(Math.PI * x / half));
            }
            double all = row.Sum();
            share[p] = Array.ConvertAll(row, v => (float)(v / all));
        }
        var made = new short[(int)(((long)from.Length * up + down - 1) / down)];
        for (int n = 0; n < made.Length; n++)
        {
            long at = (long)n * down;
            int first = (int)(at / up) - half + 1;
            var row = share[(int)(at % up)];
            float sum = 0;
            for (int k = Math.Max(0, -first), end = Math.Min(row.Length, from.Length - first); k < end; k++) sum += from[first + k] * row[k];
            made[n] = (short)Math.Clamp(MathF.Round(sum), short.MinValue, short.MaxValue);
        }
        return made;
    }
}
