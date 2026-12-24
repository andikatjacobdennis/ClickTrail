using System.Globalization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>The commands for recordings: a video from one or from another video, made shorter, what should not be seen hidden, a part put in anew, and what is said written down.</summary>
public sealed partial class VideoTools
{
    private static readonly HashSet<string> ForFootage = new(StringComparer.OrdinalIgnoreCase) { "from-recording", "import", "tighten", "hide", "retake", "transcribe" };

    /// <summary>Where recordings are kept; null for the usual folder.</summary>
    public string? Recordings { get; init; }
    /// <summary>What reads the text on recorded screens; null for the one built into the computer.</summary>
    public Core.Privacy.ITextRecognizer? TextReader { get; init; }
    /// <summary>What the person wants found when private places are hidden; asked for when it is needed.</summary>
    public Func<Core.Settings.PrivacyOptions?>? Privacy { get; init; }

    private Outcome Footage(string command, string[] args, IRenderProgress? progress, CancellationToken ct)
    {
        var o = Options.Read(args, new[] { "--out", "--resolution", "--voice", "--idle", "--typing", "--zooms", "--camera", "--hide", "--words", "--text", "--pointer", "--title", "--titles", "--trim", "--scene", "--scenes", "--with", "--from", "--to", "--guide", "--step", "--guide-out", "--write-down" },
            new[] { "--overwrite", "--upright", "--blur", "--again" });
        string? input = o.Files.FirstOrDefault(), output = o["--out"];
        bool overwrite = o.Has("--overwrite");
        var studio = new FootageStudio(_studio().Composer, Recordings) { Reader = TextReader, Privacy = Privacy?.Invoke() };
        bool Yes(string name, bool usual) => o[name] switch { null => usual, "yes" or "on" => true, "no" or "off" => false, _ => throw new ArgumentException($"Give {name} as yes or no.") };
        T One<T>(string name, T usual) where T : struct, Enum => o[name] is not { } asked ? usual : Enum.TryParse(asked, ignoreCase: true, out T value) && !char.IsDigit(asked[0]) ? value
            : throw new ArgumentException($"Give {name} as {string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()))}.");
        double? Seconds(string name) => o[name] is not { } asked ? null : double.TryParse(asked, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) ? s : throw new ArgumentException($"Give {name} in seconds: 12.5.");
        var terms = o["--words"]?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        RecordingVideoOptions Wanted() => new()
        {
            Resolution = o["--resolution"] is { } size ? VideoResolution.Presets.FirstOrDefault(p => p.Name.Equals(size, StringComparison.OrdinalIgnoreCase))?.Name
                ?? throw new ArgumentException("Give --resolution as one of: " + string.Join(", ", VideoResolution.Presets.Select(p => p.Name)) + ".") : null,
            Upright = o.Has("--upright"), Voice = One("--voice", VoiceChoice.Recorded), Zooms = Yes("--zooms", true) ? new ZoomRules() : null,
            Quiet = new QuietRules { Idle = One("--idle", QuietWay.Cut), Typing = One("--typing", QuietWay.Faster) }, Trim = Yes("--trim", true), Titles = Yes("--titles", true),
            Camera = One("--camera", WebcamLayout.Bubble), Blur = o.Has("--blur"), WriteDown = o.Has("--write-down") ? Yes("--write-down", true) : null,
        };
        IReadOnlySet<int>? Scenes()
        {
            if (o["--scenes"] is not { } asked) return null;
            var set = new HashSet<int>();
            foreach (var part in asked.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var ends = part.Split('-', 2);
                if (!int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int a) || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int b) || a < 1 || b < a || b > 10_000) throw new ArgumentException("Give --scenes like \"3-7\" or \"1,3,5-6\".");
                for (int i = a; i <= b; i++) set.Add(i);
            }
            return set;
        }

        if (command is "from-recording" or "import")
        {
            if (input is null) return Say(command == "import" ? "Name a video (.mp4)." : "Name a recording: its folder, or \"last\" for the newest one with a screen video.", Usage);
            if (output is null) return Say("Add --out <file.json>.", Usage);
            if (File.Exists(output) && !overwrite) return Say($"\"{Path.GetFullPath(output)}\" already exists. Add --overwrite to replace it.", Failed);
            VideoComposition made;
            List<string> notes;
            if (command == "from-recording")
            {
                var named = studio.Find(input);
                if (named.Session is not { } session) return Say("This video belongs to no recording. Bring it in with: ClickTrail video import", Usage);
                (made, notes) = studio.FromRecordingAsync(session, named.Folder, Wanted(), Yes("--hide", true), terms, progress, ct).GetAwaiter().GetResult();
            }
            else
            {
                if (!File.Exists(input)) return Say("The video does not exist: " + input, Usage);
                if (o["--text"] is { } words && !File.Exists(words)) return Say("The text does not exist: " + words, Usage);
                if (o["--pointer"] is { } way && !File.Exists(way)) return Say("The pointer's file does not exist: " + way, Usage);
                bool hide = Yes("--hide", false);
                var options = new RecordingVideo.ImportOptions { Text = o["--text"] is { } text ? File.ReadAllText(text) : null, Pointer = o["--pointer"] is { } pointer ? Path.GetFullPath(pointer) : null, Title = o["--title"], Voice = o.Has("--voice") ? Yes("--voice", true) : null,
                    WriteDown = o.Has("--write-down") ? Yes("--write-down", true) : null };
                (made, notes) = studio.ImportAsync(input, options, hide, terms, progress, ct).GetAwaiter().GetResult();
            }
            if (made.Validate().FirstOrDefault() is { } problem) return Say(problem, Failed);
            return Say(FootageStudio.Save(made, output, overwrite, ct) + "\n" + string.Join("\n", notes) + "\nChange anything in it, then render it: ClickTrail video render " + Path.GetFileName(output) + " --out <video.mp4>");
        }

        if (command == "transcribe")
        {
            if (input is null) return Say("Name a recording (its folder, or \"last\" for the newest one with a screen video), a sound file, a video (.mp4), or a composition (.json).", Usage);
            if (!input.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(input).Equals(Core.Storage.FileRecordingStore.MetadataFile, StringComparison.OrdinalIgnoreCase)) return Transcribe(studio, input, output, overwrite, progress, ct);
        }
        if (input is null || !File.Exists(input)) return Say(input is null ? "Name an existing composition (.json)." : "The composition does not exist: " + input, Usage);
        string json = File.ReadAllText(input), folder = Path.GetDirectoryName(Path.GetFullPath(input))!;
        string home = Path.GetDirectoryName(Path.GetFullPath(output ?? input))!;
        string Kept(System.Text.Json.Nodes.JsonObject changed, bool moved = false) => SaveChanged(input, output, moved ? JsonPatch.Toward(FootageStudio.At(json, folder, home), changed) : FootageStudio.At(JsonPatch.Toward(json, changed), folder, home), overwrite);
        switch (command)
        {
            case "tighten":
            {
                var (changed, notes) = studio.TightenAsync(json, folder, Wanted(), o.Has("--again"), Scenes(), progress, ct).GetAwaiter().GetResult();
                return Say(string.Join("\n", notes) + "\n" + Kept(changed));
            }
            case "hide":
            {
                var (changed, notes) = studio.HideAsync(json, folder, o.Has("--blur"), terms, progress, ct).GetAwaiter().GetResult();
                return Say(string.Join("\n", notes) + "\n" + Kept(changed));
            }
            case "transcribe":
            {
                var c = VideoComposition.FromText(json, folder);
                bool again = o.Has("--again");
                var asked = Scenes();
                var recorded = Enumerable.Range(0, c.Scenes.Count).Where(i => SpokenScenes.Speaks(c, i)).Select(i => c.PlaceInFile(i)).OfType<int>().Where(n => asked?.Contains(n) != false).ToList();
                if (recorded.Count == 0) return Say((asked is null ? "No scene of this video" : "None of these scenes") + " has a recorded voice: a recording of your own, or a voice recorded with its screen.", Failed);
                var spoken = new SpokenStudio(_studio().Composer);
                var wanted = recorded.Where(n => spoken.Wants(c, n, again, ct)).ToHashSet();
                if (wanted.Count == 0) return Say("Every scene with a recorded voice has its text, and its words have their times. With --again they are replaced by what is said.");
                if (output is not null && File.Exists(output) && !overwrite) return Say($"\"{Path.GetFullPath(output)}\" already exists. Add --overwrite to replace it.", Failed);
                var heard = spoken.Scenes(c, wanted.Contains, progress, ct);
                var written = heard.Select(h => SpokenScenes.Of(h, c.Scenes[c.SceneInFile(h.Scene)], again)).OfType<WrittenDown>().ToList();
                string report = SpokenStudio.Report(heard, written);
                if (written.All(w => w.Differs)) return Say(report);
                var changed = SceneEdits.Read(json);
                foreach (var w in written) SpokenScenes.Put(changed, w);
                return Say(report + (written.Any(w => w.Narration is not null) ? "\n" + SpokenStudio.ReadThrough : "") + "\n" + Kept(changed));
            }
            default:
            {
                if (!o.Has("--scene") || o["--with"] is not { } with) return Say("Say which scene and what goes into it: --scene <n> --with <recording or video.mp4>.", Usage);
                if (o.Has("--guide") != o.Has("--step") || o.Has("--guide") && o["--guide-out"] is null) return Say("To change the guide's step too, give --guide <guide.ctrail> --step <n> --guide-out <new.ctrail>.", Usage);
                if (output is not null && File.Exists(output) && !overwrite) return Say($"\"{Path.GetFullPath(output)}\" already exists. Add --overwrite to replace it.", Failed);
                var named = studio.Find(with);
                var (changed, notes) = studio.RetakeAsync(json, folder, output ?? input, o.Number("--scene"), named, Seconds("--from"), Seconds("--to"), Yes("--hide", named.Session is not null), terms, progress, ct).GetAwaiter().GetResult();
                if (o["--guide"] is { } guide) notes.Add(studio.RetakeStep(guide, o.Number("--step"), named, o["--guide-out"]!, overwrite, ct));
                return Say(string.Join("\n", notes) + "\n" + Kept(changed, moved: true));
            }
        }
    }

    /// <summary>Files with sound alone that can be written down.</summary>
    private static readonly string[] Sounds = { ".wav", ".m4a", ".mp3", ".wma", ".aac" };

    /// <summary>What is said in a recording, a sound file or a video: told, or saved with the times of the words.</summary>
    private Outcome Transcribe(FootageStudio studio, string input, string? output, bool overwrite, IProgress<int>? progress, CancellationToken ct)
    {
        if (output is not null && !SpokenStudio.Kinds.Contains(Path.GetExtension(output), StringComparer.OrdinalIgnoreCase)) return Say($"Give --out as a file that ends in {string.Join(", ", SpokenStudio.Kinds)}.", Usage);
        if (output is not null && File.Exists(output) && !overwrite) return Say($"\"{Path.GetFullPath(output)}\" already exists. Add --overwrite to replace it.", Failed);
        (string File, double Start) voice;
        string? language = null;
        if (File.Exists(input) && Sounds.Contains(Path.GetExtension(input), StringComparer.OrdinalIgnoreCase)) voice = (Path.GetFullPath(input), 0);
        else
        {
            var named = studio.Find(input);
            language = named.Session?.Language;
            if (named.Files.Microphone is { } own) voice = (own.File, own.Start);
            else if (Mp4Facts.Of(named.Files.Clip)?.Sound == true) voice = (named.Files.Clip, 0);
            else return Say(named.Session is null ? "This video has no sound." : "Your voice was not recorded with this recording, so there is nothing to write down.", Failed);
        }
        var spoken = new SpokenStudio(_studio().Composer);
        if (spoken.WhyNot(language) is { } why) return Say(why, Failed);
        var words = spoken.Words(voice.File, voice.Start, null, progress, ct);
        if (words.Count == 0) return Say("Nothing was heard that could be written down.", Failed);
        if (output is null) return Say(SpokenStudio.Shown(words));
        SpokenStudio.Save(words, Path.GetFullPath(output), language);
        return Say($"Saved {Path.GetFullPath(output)} ({words.Count.ToString(CultureInfo.InvariantCulture)} words). Read it through: names and rare words are often heard wrongly.");
    }
}
