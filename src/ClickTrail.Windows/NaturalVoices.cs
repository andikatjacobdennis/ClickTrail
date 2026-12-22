using System.Formats.Tar;
using System.Net.Http;
using ClickTrail.Core.Video;
using ICSharpCode.SharpZipLib.BZip2;
using SherpaOnnx;

namespace ClickTrail.Windows;

/// <summary>The English a natural voice speaks.</summary>
public enum VoiceAccent { American, British, Indian }

/// <summary>A natural voice of the model: its speaker number, name, accent and whether it sounds female.</summary>
public sealed record NaturalVoice(int Speaker, string Name, VoiceAccent Accent, bool Female)
{
    /// <summary>How the voice is listed and kept in the settings ("Heart (natural, American, female)").</summary>
    public string Display => $"{Name} (natural, {Accent}, {(Female ? "female" : "male")})";
    /// <summary>British and Indian voices read with the British pronunciation list.</summary>
    public bool BritishWords => Accent != VoiceAccent.American;
}

/// <summary>
/// A natural voice of the model for a language other than English: its speaker number, name, language code, the
/// language as the model's reader knows it, and whether it sounds female.
/// </summary>
public sealed record LanguageVoice(int Speaker, string Name, string Language, string Reader, string Label, bool Female)
{
    /// <summary>How the voice is listed ("Siwis (natural, French, female)").</summary>
    public string Display => $"{Name} (natural, {Label}, {(Female ? "female" : "male")})";
}

/// <summary>
/// Natural-sounding voices made by a neural voice model that runs on this computer. The model (about 330 MB) is
/// downloaded once, on request, into %LOCALAPPDATA%\ClickTrail\Voices; after that no connection is needed and no text
/// leaves the computer.
/// </summary>
public sealed class NaturalVoices : INarrator, IVoiceModel, IDisposable
{
    public const string Archive = "kokoro-multi-lang-v1_0";
    public const long Bytes = 349_886_476;
    public const string InstalledMark = ".installed";
    public const string DefaultVoiceName = "Heart";
    /// <summary>A little slower than the model's own pace: easier to follow while watching code being explained.</summary>
    public const float Pace = 0.92f;
    private static readonly string Url = $"https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/{Archive}.tar.bz2";

    /// <summary>The model's English voices (speaker numbers 0 to 27).</summary>
    public static readonly IReadOnlyList<NaturalVoice> All = new NaturalVoice[]
    {
        new(0, "Alloy", VoiceAccent.American, true), new(1, "Aoede", VoiceAccent.American, true), new(2, "Bella", VoiceAccent.American, true),
        new(3, "Heart", VoiceAccent.American, true), new(4, "Jessica", VoiceAccent.American, true), new(5, "Kore", VoiceAccent.American, true),
        new(6, "Nicole", VoiceAccent.American, true), new(7, "Nova", VoiceAccent.American, true), new(8, "River", VoiceAccent.American, true),
        new(9, "Sarah", VoiceAccent.American, true), new(10, "Sky", VoiceAccent.American, true),
        new(11, "Adam", VoiceAccent.American, false), new(12, "Echo", VoiceAccent.American, false), new(13, "Eric", VoiceAccent.American, false),
        new(14, "Fenrir", VoiceAccent.American, false), new(15, "Liam", VoiceAccent.American, false), new(16, "Michael", VoiceAccent.American, false),
        new(17, "Onyx", VoiceAccent.American, false), new(18, "Puck", VoiceAccent.American, false),
        new(20, "Alice", VoiceAccent.British, true), new(21, "Emma", VoiceAccent.British, true), new(22, "Isabella", VoiceAccent.British, true),
        new(23, "Lily", VoiceAccent.British, true),
        new(24, "Daniel", VoiceAccent.British, false), new(25, "Fable", VoiceAccent.British, false), new(26, "George", VoiceAccent.British, false),
        new(27, "Lewis", VoiceAccent.British, false),
        new(31, "Alpha", VoiceAccent.Indian, true), new(32, "Beta", VoiceAccent.Indian, true),
        new(33, "Omega", VoiceAccent.Indian, false), new(34, "Psi", VoiceAccent.Indian, false),
    };

    /// <summary>
    /// The model's voices for other languages, read with its own pronunciation rules: Spanish, French, Italian,
    /// Brazilian Portuguese and Hindi. (Its Japanese and Chinese voices need word lists this model does not come with.)
    /// </summary>
    public static readonly IReadOnlyList<LanguageVoice> OtherLanguages = new LanguageVoice[]
    {
        new(28, "Dora", "es", "es", "Spanish", true), new(29, "Alex", "es", "es", "Spanish", false),
        new(30, "Siwis", "fr", "fr", "French", true),
        new(35, "Sara", "it", "it", "Italian", true), new(36, "Nicola", "it", "it", "Italian", false),
        new(42, "Dora", "pt-BR", "pt-br", "Brazilian Portuguese", true), new(43, "Alex", "pt-BR", "pt-br", "Brazilian Portuguese", false),
        new(44, "Santa", "pt-BR", "pt-br", "Brazilian Portuguese", false),
        new(31, "Alpha", "hi", "hi", "Hindi", true), new(32, "Beta", "hi", "hi", "Hindi", true),
        new(33, "Omega", "hi", "hi", "Hindi", false), new(34, "Psi", "hi", "hi", "Hindi", false),
    };

    private readonly string _folder;
    private readonly Dictionary<bool, OfflineTts> _engines = new();
    /// <summary>The engine for the last other language spoken: one at a time, as each holds the whole model in memory.</summary>
    private (string Reader, OfflineTts Engine)? _other;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <param name="folder">Where the model lives (tests point this at a prepared copy).</param>
    public NaturalVoices(string? folder = null) =>
        _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClickTrail", "Voices", "natural-1.0");

    public string Folder => _folder;

    /// <summary>How many processor threads one voice engine uses: half the processors, at most four.</summary>
    internal int Threads { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    public bool IsInstalled => File.Exists(Path.Combine(_folder, InstalledMark)) && File.Exists(Path.Combine(_folder, "voices.bin"));
    public string SizeText => $"{Bytes / 1024.0 / 1024:0} MB";
    public bool IsAvailable => IsInstalled && Environment.Is64BitProcess;
    public IReadOnlyList<string> Voices => IsAvailable ? All.Select(v => v.Display).Concat(OtherLanguages.Select(v => v.Display)).ToList() : Array.Empty<string>();

    public static NaturalVoice? Find(string? display) =>
        display is null ? null : All.FirstOrDefault(v => string.Equals(v.Display, display, StringComparison.OrdinalIgnoreCase));

    public static LanguageVoice? FindOther(string? display) =>
        display is null ? null : OtherLanguages.FirstOrDefault(v => string.Equals(v.Display, display, StringComparison.OrdinalIgnoreCase));

    /// <summary>The voices that speak <paramref name="language"/>: for English, British voices first for British English.</summary>
    public IReadOnlyList<string> VoicesFor(string language)
    {
        if (!IsAvailable) return Array.Empty<string>();
        if (LanguageCodes.Same(language, "en"))
        {
            bool british = LanguageCodes.Culture(language)?.Name is "en-GB" or "en-IE" or "en-AU" or "en-NZ";
            bool indian = LanguageCodes.Culture(language)?.Name == "en-IN";
            return All.OrderBy(v => indian ? (v.Accent == VoiceAccent.Indian ? 0 : 1) : british ? (v.Accent == VoiceAccent.British ? 0 : 1) : (v.Accent == VoiceAccent.American ? 0 : 1))
                .Select(v => v.Display).ToList();
        }
        return OtherLanguages.Where(v => LanguageCodes.Same(v.Language, language)).Select(v => v.Display).ToList();
    }

    public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);

    public async Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsAvailable) return null;
        float speed = (float)Math.Clamp(Pace * pace, 0.5, 2.0);
        var other = FindOther(voice);
        var chosen = Find(voice) ?? All.First(v => v.Name == DefaultVoiceName);
        int speaker = other?.Speaker ?? chosen.Speaker;
        return await Task.Run(async () =>
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Spoken one complete thought at a time, so the voice carries through to its important word; the dead
                // air at each thought's edges trimmed, then a pause that suits what comes next: short when the next
                // thought carries on, longer after a question or before a new point, a real beat at each [pause].
                var engine = other is not null ? LanguageEngine(other.Reader) : Engine(chosen.BritishWords);
                var thoughts = new List<(float[] Samples, double Pause)>();
                int rate = 24_000;
                foreach (var (phrase, pause) in SpeechPhrasing.Thoughts(text))
                {
                    ct.ThrowIfCancellationRequested();
                    var audio = engine.Generate(phrase, speed, speaker);
                    float[] samples;
                    try
                    {
                        samples = audio.Samples;
                        rate = audio.SampleRate;
                    }
                    finally
                    {
                        audio.Dispose();
                    }
                    thoughts.Add((samples, pause));
                }
                return Joined(thoughts, rate);
            }
            finally
            {
                _gate.Release();
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The version of what is done to the sound after the model has made it (<see cref="Joined"/>). Raise it whenever
    /// that changes how speech sounds, so speech kept from before is spoken again. A test fails when it is forgotten.
    /// </summary>
    internal const int Finish = 1;

    /// <summary>The thoughts as one clip: each trimmed, with its pause after it, then all brought to an even level. Null when silent.</summary>
    internal static PcmAudio? Joined(IEnumerable<(float[] Samples, double Pause)> thoughts, int rate)
    {
        var speech = new List<float>();
        foreach (var (samples, pause) in thoughts)
        {
            speech.AddRange(SpeechPhrasing.Trim(samples, rate));
            speech.AddRange(new float[(int)(pause * rate)]);
        }
        var all = SpeechPhrasing.Trim(speech.ToArray(), rate);
        return all.Length == 0 ? null : new PcmAudio(rate, Level(all));
    }

    /// <summary>
    /// The model's files, the engine that runs it, the voice and speed, the words as they are handed to it with their
    /// pauses, and what is done to the sound afterwards.
    /// </summary>
    public string? Recipe(string text, string? voice, double pace)
    {
        if (!IsAvailable) return null;
        var other = FindOther(voice);
        var chosen = Find(voice) ?? All.First(v => v.Name == DefaultVoiceName);
        var recipe = new System.Text.StringBuilder();
        recipe.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"natural|{Archive}|{Model}|{typeof(OfflineTts).Assembly.ManifestModule.ModuleVersionId}|finish {Finish}|");
        recipe.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"speaker {other?.Speaker ?? chosen.Speaker}|{other?.Reader ?? (chosen.BritishWords ? "en-gb" : "en-us")}|speed {(float)Math.Clamp(Pace * pace, 0.5, 2.0):R}");
        foreach (var (phrase, pause) in SpeechPhrasing.Thoughts(text))
            recipe.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n{pause:R}|{phrase}");
        return recipe.ToString();
    }

    private string? _model;

    /// <summary>The sizes of the model's files and when they were last changed: another model gives other speech.</summary>
    private string Model => _model ??= string.Join(",", new DirectoryInfo(_folder).GetFiles().Where(f => f.Extension is ".onnx" or ".bin" or ".txt")
        .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => FormattableString.Invariant($"{f.Name}:{f.Length}@{f.LastWriteTimeUtc.Ticks}")));

    /// <summary>
    /// 16-bit samples at a clear, even level: the voiced part's loudness raised to about −18 dBFS; peaks above 0.8 are
    /// rounded off softly so nothing clips.
    /// </summary>
    internal static short[] Level(float[] samples)
    {
        double sum = 0;
        int voiced = 0;
        foreach (var s in samples)
            if (Math.Abs(s) > 0.01f) { sum += s * s; voiced++; }
        double gain = voiced == 0 ? 1 : Math.Clamp(0.125 / Math.Sqrt(sum / voiced), 0.5, 10);
        var output = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            double v = samples[i] * gain, a = Math.Abs(v);
            if (a > 0.8) v = Math.Sign(v) * (0.8 + 0.2 * Math.Tanh((a - 0.8) / 0.2));
            output[i] = (short)Math.Round(Math.Clamp(v, -1, 1) * short.MaxValue);
        }
        return output;
    }

    /// <summary>The engine for another language, read by the model's own rules for it (no English word list).</summary>
    private OfflineTts LanguageEngine(string reader)
    {
        if (_other is { } kept && kept.Reader == reader) return kept.Engine;
        _other?.Engine.Dispose();
        _other = null;
        var engine = new OfflineTts(Config("", reader));
        _other = (reader, engine);
        return engine;
    }

    private OfflineTts Engine(bool british)
    {
        if (_engines.TryGetValue(british, out var engine)) return engine;
        var lexicon = Path.Combine(_folder, british ? "lexicon-gb-en.txt" : "lexicon-us-en.txt");
        engine = new OfflineTts(Config(File.Exists(lexicon) ? lexicon : "", null));
        _engines[british] = engine;
        return engine;
    }

    private OfflineTtsConfig Config(string lexicon, string? language)
    {
        string Need(string name) => File.Exists(Path.Combine(_folder, name)) ? Path.Combine(_folder, name)
            : throw new FileNotFoundException($"The natural voices are incomplete ({name} is missing). Remove them and download them again in Settings > Video.");
        var onnx = Directory.GetFiles(_folder, "*.onnx").OrderByDescending(f => Path.GetFileName(f).Contains("model", StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
                   ?? throw new FileNotFoundException("The natural voices are incomplete. Remove them and download them again in Settings > Video.");
        var config = new OfflineTtsConfig();
        config.Model.Kokoro.Model = onnx;
        config.Model.Kokoro.Voices = Need("voices.bin");
        config.Model.Kokoro.Tokens = Need("tokens.txt");
        config.Model.Kokoro.DataDir = Path.Combine(_folder, "espeak-ng-data");
        config.Model.Kokoro.Lexicon = lexicon;
        if (language is not null) config.Model.Kokoro.Lang = language;
        config.Model.NumThreads = Threads;
        config.Model.Provider = "cpu";
        config.Model.Debug = 0;
        config.MaxNumSentences = 1;
        return config;
    }

    // ------------------------------------------------------------------ download and removal

    public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(_folder)!;
        Directory.CreateDirectory(parent);
        var archive = _folder + ".tar.bz2.download";
        var unpacking = _folder + ".unpacking";
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(60) })
            using (var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? Bytes;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var target = File.Create(archive);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    progress?.Report(Math.Min(1, (double)done / total) * 0.85);
                }
            }
            await Task.Run(() => Unpack(archive, unpacking, p => progress?.Report(0.85 + p * 0.15), ct), ct).ConfigureAwait(false);
            Unload();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
            Directory.Move(unpacking, _folder);
            await File.WriteAllTextAsync(Path.Combine(_folder, InstalledMark), Archive, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(archive); } catch (IOException) { }
            if (Directory.Exists(unpacking))
                try { Directory.Delete(unpacking, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Unpacks the .tar.bz2 into <paramref name="folder"/> without its top folder; nothing is written outside it.</summary>
    internal static void Unpack(string archive, string folder, Action<double> progress, CancellationToken ct)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        using var file = File.OpenRead(archive);
        using var bzip = new BZip2InputStream(file) { IsStreamOwner = false };
        using var tar = new TarReader(bzip);
        while (tar.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            progress(file.Length > 0 ? (double)file.Position / file.Length : 0);
            var name = entry.Name.Replace('\\', '/').TrimStart('/');
            int slash = name.IndexOf('/');
            var relative = slash >= 0 ? name[(slash + 1)..] : "";
            if (relative.Length == 0) continue;
            var target = Path.GetFullPath(Path.Combine(folder, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // a path that would leave the folder
            if (entry.EntryType is TarEntryType.Directory) Directory.CreateDirectory(target);
            else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }
        progress(1);
    }

    public void Remove()
    {
        _gate.Wait();
        try { Unload(); }
        finally { _gate.Release(); }
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private void Unload()
    {
        _model = null;
        foreach (var e in _engines.Values) e.Dispose();
        _engines.Clear();
        _other?.Engine.Dispose();
        _other = null;
    }

    public void Dispose() => Unload();
}

/// <summary>
/// Every voice on this computer: the natural voices when they are downloaded, then the voices installed with Windows.
/// With no voice chosen, a natural voice is used when there is one.
/// </summary>
public sealed class ComputerVoices : INarrator
{
    private readonly NaturalVoices _natural;
    private readonly SystemNarrator _system;

    public ComputerVoices(NaturalVoices natural, SystemNarrator system)
    {
        _natural = natural;
        _system = system;
    }

    public bool IsAvailable => _natural.IsAvailable || _system.IsAvailable;
    public IReadOnlyList<string> Voices => _natural.Voices.Concat(_system.Voices).ToList();

    public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);

    public IReadOnlyList<string> VoicesFor(string language) => _natural.VoicesFor(language).Concat(_system.VoicesFor(language)).ToList();

    public string? Recipe(string text, string? voice, double pace) => IsNatural(voice) && _natural.IsAvailable ? _natural.Recipe(text, voice, pace) : null;

    private bool IsNatural(string? voice) =>
        NaturalVoices.Find(voice) is not null || NaturalVoices.FindOther(voice) is not null || (string.IsNullOrEmpty(voice) && _natural.IsAvailable);

    public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct)
    {
        bool natural = IsNatural(voice);
        return natural && _natural.IsAvailable ? _natural.SpeakAsync(text, voice, pace, ct) : _system.SpeakAsync(text, natural ? null : voice, ct);
    }
}
