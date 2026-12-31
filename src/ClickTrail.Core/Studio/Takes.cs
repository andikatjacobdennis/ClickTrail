using System.Globalization;
using ClickTrail.Core.Video;

namespace ClickTrail.Core.Studio;

/// <summary>
/// A whole sound to play: its samples (one after the other for each channel), how many a second, and the channels. The
/// sound of a long video lies in a file, which goes when this is let go.
/// </summary>
public sealed class PlayableSound(SoundSamples samples, int rate, int channels, IDisposable? room = null) : IDisposable
{
    public SoundSamples Samples => samples;
    public int Rate => rate;
    public int Channels => channels;
    public void Dispose() => room?.Dispose();
}

/// <summary>Plays the sound of the editor from any moment, slower or faster.</summary>
public interface ISoundPlayer : IDisposable
{
    /// <summary>The sound to play; null for none. The player lets it go when it gets another one or is itself let go.</summary>
    void Load(PlayableSound? sound);
    /// <summary>Plays from a moment. Backwards, or faster than twice, nothing is heard.</summary>
    void Play(double from, double speed);
    void Stop();
    /// <summary>The moment that is heard now; null when nothing plays.</summary>
    double? At { get; }
}

/// <summary>Gives what the microphone hears, a small block at a time, from a thread of its own.</summary>
public interface IVoiceInput
{
    /// <summary>The microphones there are, by name; the first is the system's usual one.</summary>
    IReadOnlyList<string> Microphones { get; }
    int Rate { get; }
    /// <summary>Starts listening. Throws an <see cref="IOException"/> that says why when it cannot.</summary>
    void Start(string? microphone, Action<short[]> heard);
    void Stop();
}

/// <summary>One take while it is recorded: how long it is, how loud, and whether it was too loud.</summary>
public sealed class TakeRecorder(IVoiceInput input)
{
    private readonly object _lock = new();
    private readonly List<short> _samples = new();
    private double _level;

    public bool IsRecording { get; private set; }
    public double Seconds { get { lock (_lock) return _samples.Count / (double)input.Rate; } }
    /// <summary>How loud it is now, from 0 (silence, −60 dB) to 1 (as loud as can be), falling slowly like a meter.</summary>
    public double Level { get { lock (_lock) return _level; } }
    /// <summary>Part of it is louder than can be recorded, which crackles.</summary>
    public bool TooLoud { get; private set; }
    /// <summary>Longer than this, a take ends by itself.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(20);

    public void Start(string? microphone = null)
    {
        if (IsRecording) return;
        lock (_lock) { _samples.Clear(); _level = 0; TooLoud = false; }
        input.Start(microphone, Heard);
        IsRecording = true;
    }

    private void Heard(short[] block)
    {
        lock (_lock)
        {
            if (_samples.Count >= Longest.TotalSeconds * input.Rate) return;
            _samples.AddRange(block);
            int peak = 0, clipped = 0;
            foreach (var x in block) { int a = Math.Abs((int)x); peak = Math.Max(peak, a); if (a >= 32_600) clipped++; }
            if (clipped > 2) TooLoud = true;
            double now = Math.Clamp(1 + 20 * Math.Log10(Math.Max(1, peak) / 32768.0) / 60, 0, 1);
            _level = Math.Max(now, _level - block.Length / (double)input.Rate * 0.9);
        }
    }

    /// <summary>Ends the take and gives it, with the silence at both its ends cut off; null when nothing was said.</summary>
    public PcmAudio? Stop()
    {
        if (!IsRecording) return null;
        IsRecording = false;
        input.Stop();
        short[] all;
        lock (_lock) { all = _samples.ToArray(); _samples.Clear(); _level = 0; }
        var sound = new PcmAudio(input.Rate, all);
        var voiced = SpeechTiming.Voiced(sound);
        if (voiced.Count == 0) return null;
        int from = Math.Max(0, (int)((voiced[0].Start - 0.15) * input.Rate)), to = Math.Min(all.Length, (int)((voiced[^1].End + 0.25) * input.Rate));
        return new PcmAudio(input.Rate, all[from..to]);
    }
}

/// <summary>The files of a scene's takes: scene-03.wav, then scene-03-take2.wav and so on; -best marks the one to keep.</summary>
public static class TakeFiles
{
    /// <summary>The folder of a video's own recordings: the one it names, else one beside it.</summary>
    public static string FolderOf(VideoComposition c, string videoFile) => c.Voice.Recordings is { Length: > 0 } own ? own
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(videoFile))!, Plain(videoFile) + " voice");

    private static string Plain(string videoFile)
    {
        var name = Path.GetFileNameWithoutExtension(videoFile);
        return name.EndsWith(".video", StringComparison.OrdinalIgnoreCase) ? name[..^6] : name;
    }

    /// <summary>Saves a take as the scene's next one, and makes it the one that is used. Returns its file.</summary>
    public static string Save(string folder, int scene, PcmAudio take, int? sentence = null)
    {
        Directory.CreateDirectory(folder);
        string stem = "scene-" + scene.ToString("00", CultureInfo.InvariantCulture) + (sentence is { } s ? "-" + s.ToString(CultureInfo.InvariantCulture) : "");
        int next = 1 + All(folder, scene).Where(t => t.Sentence == (sentence ?? 0)).Select(t => t.Take.Number).DefaultIfEmpty(0).Max();
        var file = Path.Combine(folder, stem + (next == 1 ? "" : "-take" + next.ToString(CultureInfo.InvariantCulture)) + ".wav");
        Storage.ResilientIO.WriteAtomic(file, s => s.Write(take.ToWav()));
        return Use(folder, scene, file);
    }

    /// <summary>Every take there is of a scene, of the whole or of a sentence (0 for the whole).</summary>
    public static IReadOnlyList<(int Sentence, Take Take)> All(string folder, int scene) => !Directory.Exists(folder) ? Array.Empty<(int, Take)>()
        : Retakes.Find(folder, scene).SelectMany(p => p.Takes.Select(t => (p.Sentence, t))).ToList();

    /// <summary>Makes a take the one that is used: it is marked, and the mark of the one before goes. Returns its file.</summary>
    public static string Use(string folder, int scene, string file)
    {
        var all = All(folder, scene);
        if (all.FirstOrDefault(t => string.Equals(t.Take.Path, file, StringComparison.OrdinalIgnoreCase)) is not { Take: { } wanted } chosen) return file;
        foreach (var other in all.Where(t => t.Sentence == chosen.Sentence && t.Take.Best && t.Take != wanted)) Rename(other.Take.Path, false);
        // The only take needs no mark.
        return wanted.Best || all.Count(t => t.Sentence == chosen.Sentence) == 1 ? file : Rename(file, true);
    }

    private static string Rename(string file, bool best)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        name = best ? name + "-best" : name.EndsWith("-best", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        var to = Path.Combine(Path.GetDirectoryName(file)!, name + Path.GetExtension(file));
        if (!string.Equals(to, file, StringComparison.OrdinalIgnoreCase)) File.Move(file, to);
        return to;
    }
}
