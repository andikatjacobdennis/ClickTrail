using System.Security.Cryptography;
using System.Text;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Keeps the spoken narration of rendered videos, so a video made again speaks only the scenes whose words changed.
/// A saved clip is used only for the same words, voice and pace, made the same way (see <see cref="INarrator.Recipe"/>;
/// for a narrator that cannot say how, by the same build of the voice code); any change there speaks the words afresh.
/// Words two renders want at the same moment are spoken once: the second waits for the first. Clips live in %LOCALAPPDATA%\ClickTrail\Cache\Speech and are removed after 30 days unused.
/// A clip keeps when each thought begins in it, as the file's marks: a sound editor shows them.
/// </summary>
internal static class SpeechCache
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);
    private static int _tidied;

    /// <summary>Where clips are kept; tests point it at a folder of their own, or null to turn the cache off.</summary>
    internal static string? Folder { get => _chosen ? _own : Path.Combine(ClickTrail.Core.Storage.AppPaths.Local, "Cache", "Speech"); set => (_own, _chosen) = (value, true); }
    private static string? _own;
    private static bool _chosen;

    /// <summary>Tests: keep clips from any narrator, not just this computer's voices.</summary>
    internal static bool AnyNarrator { get; set; }

    /// <summary>
    /// Whether this narrator's speech is kept. Only this computer's own voices are: other narrators (such as test ones)
    /// may not say the same words the same way.
    /// </summary>
    public static bool Keeps(INarrator narrator) => Folder is not null && narrator is not QuietNarrator && (narrator.GetType().Assembly == typeof(SpeechCache).Assembly || AnyNarrator);

    /// <summary>Words this narrator has read before in this voice and pace, when they are still kept.</summary>
    public static PcmAudio? Kept(INarrator narrator, string text, string? voice, double pace)
    {
        if (!Keeps(narrator) || Folder is not { } folder) return null;
        try
        {
            var file = Path.Combine(folder, Key(narrator, text, voice, pace) + ".wav");
            return File.Exists(file) ? Read(file, narrator, text, voice) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>One lock for each clip being spoken or read.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Busy = new(StringComparer.OrdinalIgnoreCase);

    public static PcmAudio? Speak(INarrator narrator, string text, string? voice, double pace, CancellationToken ct)
    {
        if (!Keeps(narrator) || Folder is not { } folder) return narrator.SpeakAsync(text, voice, pace, ct).GetAwaiter().GetResult();
        Tidy(folder);
        var file = Path.Combine(folder, Key(narrator, text, voice, pace) + ".wav");
        var turn = Busy.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        turn.Wait(ct);
        try { return ReadOrSpeak(file, folder, narrator, text, voice, pace, ct); }
        finally { turn.Release(); }
    }

    private static PcmAudio? ReadOrSpeak(string file, string folder, INarrator narrator, string text, string? voice, double pace, CancellationToken ct)
    {
        try
        {
            if (File.Exists(file) && Read(file, narrator, text, voice) is { } saved)
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                return saved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { } // speak it again

        var speech = narrator.SpeakAsync(text, voice, pace, ct).GetAwaiter().GetResult();
        if (speech is { Samples.Length: > 0 })
        {
            try
            {
                Directory.CreateDirectory(folder);
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                // All of it on the disk before it gets its name: after a power cut its end would be silence, and nothing would tell.
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    PcmAudio.WriteWav(fs, speech.Samples, speech.SampleRate, 1, speech.Thoughts?.Select(t => (t.Start, t.Text)).ToList());
                    fs.Flush(flushToDisk: true);
                }
                ResilientIO.Run(() => File.Move(temp, file, overwrite: true));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // only a cache
        }
        return speech;
    }

    /// <summary>A clip with when each thought begins in it. Null when that is not known and cannot be found out: then the words are spoken again.</summary>
    private static PcmAudio? Read(string file, INarrator narrator, string text, string? voice)
    {
        var wav = File.ReadAllBytes(file);
        var speech = PcmAudio.FromWav(wav);
        return PcmAudio.MarksOf(wav) is { Count: > 0 } marks ? speech with { Thoughts = marks.Select(m => new SpokenThought(m.Name, m.At)).ToList() }
            : narrator.WithThoughts(speech, text, voice);
    }

    /// <summary>
    /// The clip's name: a hash of the words, voice, pace and how the narrator makes them into speech, so a new build of
    /// ClickTrail that speaks the same way uses the clips again. For a narrator that cannot say how, the builds of the
    /// code that turns words into speech instead (a rebuilt voice or phrasing step changes the build).
    /// </summary>
    internal static string Key(INarrator narrator, string text, string? voice, double pace)
    {
        var how = narrator.Recipe(text, voice, pace) is { } recipe ? "recipe 1|" + recipe : string.Join(",", new[] { narrator.GetType().Assembly, typeof(PcmAudio).Assembly }.Distinct().Select(a => a.ManifestModule.ModuleVersionId));
        var all = string.Join("\n", narrator.GetType().FullName, how, voice ?? "", pace.ToString("R", System.Globalization.CultureInfo.InvariantCulture), text);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..32].ToLowerInvariant();
    }

    /// <summary>Once per run: removes clips not used for 30 days.</summary>
    private static void Tidy(string folder)
    {
        if (Interlocked.Exchange(ref _tidied, 1) == 1 || !Directory.Exists(folder)) return;
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > KeepFor) File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
