using System.Globalization;
using System.Text.Json.Nodes;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>
/// What is done with recorded screens after recording: a video is made from a recording or from a video that exists, made shorter and calmer, what should not be seen is hidden,
/// and a part is put in anew. For the command line, the review and the video editor.
/// </summary>
public sealed class FootageStudio
{
    private readonly ICompositionWriter _writer;
    private readonly FileRecordingStore _recordings;

    /// <param name="recordings">Where recordings are kept; null for the usual folder.</param>
    public FootageStudio(ICompositionWriter writer, string? recordings = null)
    {
        _writer = writer;
        _recordings = new FileRecordingStore(recordings ?? FileRecordingStore.DefaultRoot);
    }

    /// <summary>A recording or a video that was named.</summary>
    /// <param name="Session">The recording with its steps; null for a video of its own.</param>
    public sealed record Named(RecordingSession? Session, string Folder, ScreenRecording Files);

    /// <summary>Finds a recording by its folder, its session file, its video or its number, or the last one that has a screen video ("last"); or takes any other .mp4 as it is.</summary>
    public Named Find(string what)
    {
        RecordingSession? Load(string folder) => Guid.TryParse(Path.GetFileName(folder.TrimEnd('\\', '/')), out var id) && Path.GetDirectoryName(Path.GetFullPath(folder.TrimEnd('\\', '/'))) is { } root
            && File.Exists(Path.Combine(folder, FileRecordingStore.MetadataFile)) ? new FileRecordingStore(root).Load(id) : null;
        Named Of(RecordingSession s, string folder) => new(s, folder, RecordingVideo.Files(s, folder));
        if (what.Equals("last", StringComparison.OrdinalIgnoreCase))
        {
            var newest = _recordings.ListSessions().Select(id => _recordings.Load(id)).OfType<RecordingSession>().Where(s => s.ScreenVideoFile is { } file && File.Exists(Path.Combine(_recordings.SessionFolder(s.Id), file)))
                .OrderByDescending(s => s.StartedAt).FirstOrDefault() ?? throw new ArgumentException("No recording on this computer has a screen video.");
            return Of(newest, _recordings.SessionFolder(newest.Id));
        }
        if (Directory.Exists(what)) return Load(what) is { } s ? Of(s, Path.GetFullPath(what)) : throw new ArgumentException($"\"{what}\" is not the folder of a recording.");
        if (File.Exists(what))
        {
            var full = Path.GetFullPath(what);
            string folder = Path.GetDirectoryName(full)!;
            if (Path.GetExtension(full).Equals(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("A saved guide holds no screen video. Name the recording itself: its folder, or \"last\" for the newest.");
            if (Load(folder) is { } near && (Path.GetFileName(full) == FileRecordingStore.MetadataFile || string.Equals(near.ScreenVideoFile, Path.GetFileName(full), StringComparison.OrdinalIgnoreCase))) return Of(near, folder);
            if (!Path.GetExtension(full).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"\"{Path.GetFileName(full)}\" is neither a recording nor an .mp4 video.");
            if (Mp4Facts.Of(full) is null) throw new InvalidDataException(T($"\"{Path.GetFileName(full)}\" cannot be read as a video."));
            return new(null, folder, new ScreenRecording { Clip = full });
        }
        if (Guid.TryParse(what, out var known) && _recordings.Load(known) is { } kept) return Of(kept, _recordings.SessionFolder(known));
        throw new ArgumentException($"There is no recording or video \"{what}\". Name a recording's folder, an .mp4 file, or \"last\" for the newest recording with a screen video.");
    }

    /// <summary>Where a recorded voice speaks, in seconds of the screen's video; null when there is none or it cannot be read.</summary>
    private IReadOnlyList<(double Start, double End)>? Voiced(RecordedSound? voice, CancellationToken ct) =>
        voice is { Heard: true } && _writer.Heard(voice.File, ct) is { } heard ? heard.Select(h => (h.Start + voice.Start, h.End + voice.Start)).ToList() : null;

    private async Task<WatchedClip?> Watch(string clip, bool hide, IReadOnlyList<string>? terms, IReadOnlyList<AskedPlace>? asked, Core.Privacy.ITextRecognizer? reader, IProgress<int>? progress, CancellationToken ct) =>
        await _writer.WatchClipAsync(clip, new WatchWish
        {
            Hide = hide, Terms = (terms ?? Array.Empty<string>()).Concat(Privacy?.CustomTerms ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Accounts = Privacy?.FindAccountNames ?? true, Asked = asked ?? Array.Empty<AskedPlace>(), Reader = reader,
        }, progress, ct).ConfigureAwait(false);

    private List<AskedPlace> Asked(RecordingSession session, string folder) => RecordingVideo.AskedPlaces(session, folder, s =>
        s.ScreenshotFile is { } file && Path.Combine(folder, file) is var png && File.Exists(png) ? _writer.Blackened(png, Math.Clamp(s.RedactedAreas, 1, 40)) : Array.Empty<PixelRect>());

    private SpokenStudio Spoken => new(_writer);

    /// <summary>Whether what a recorded voice says is written down, and why not when that is worth telling.</summary>
    /// <param name="wish">As it is asked for; null for where this computer can.</param>
    private (bool Now, string? WhyNot) Writes(bool? wish, string? language)
    {
        if (wish == false) return (false, null);
        string? why = Spoken.WhyNot(language);
        if (why is not null && wish == true) throw new ArgumentException(why);
        return (why is null, _writer.Listener is null ? null : why);
    }

    /// <summary>One half of the way: the pictures are looked through in the first, the voice is written down in the second.</summary>
    private static IProgress<int>? Half(IProgress<int>? progress, int half) => progress is null ? null : new Shared(p => progress.Report(half * 50 + p / 2));


    /// <summary>What text could not tell on its own: a reader for tests, or null for the computer's.</summary>
    public Core.Privacy.ITextRecognizer? Reader { get; init; }

    /// <summary>What the person has looked for in guides is hidden in recorded screens too: their own words, and names of accounts unless they are left out.</summary>
    public Core.Settings.PrivacyOptions? Privacy { get; init; }

    /// <summary>A composition from a recording, with what is worth knowing about it.</summary>
    public async Task<(VideoComposition Video, List<string> Notes)> FromRecordingAsync(RecordingSession session, string folder, RecordingVideoOptions options, bool hide, IReadOnlyList<string>? terms, IProgress<int>? progress, CancellationToken ct)
    {
        var files = RecordingVideo.Files(session, folder);
        var voice = options.Voice == VoiceChoice.Recorded && files.Microphone is { Heard: true } own ? own : null;
        if (voice is null && options.WriteDown == true) throw new ArgumentException("This recording has no voice of yours to write down.");
        var (writes, whyNot) = voice is null ? (false, null) : Writes(options.WriteDown, session.Language);
        var seen = await Watch(files.Clip, hide, terms, hide ? Asked(session, folder) : null, Reader, writes ? Half(progress, 0) : progress, ct).ConfigureAwait(false);
        var voiced = Voiced(voice, ct);
        var words = writes ? Spoken.Words(voice!.File, voice.Start, null, Half(progress, 1), ct) : Array.Empty<TimedWord>();
        var c = RecordingVideo.From(session, folder, options, seen, voiced, voiced is not null && words.Count > 0 ? SpokenWords.BySentence(voiced, words) : null);
        if (hide && seen is { Looked: true }) foreach (var f in c.Scenes.Select(s => s.Footage).OfType<FootageStretch>()) f.Looked = new() { new[] { f.From, f.To ?? seen.Seconds } };
        if (words.Count > 0) SpokenStudio.Fill(c, words, voiced ?? Array.Empty<(double, double)>());
        var notes = new List<string> { Told(c, files) };
        if (writes) notes.Add(words.Count > 0 ? SpokenStudio.ReadThrough : SpokenStudio.NothingHeard); else if (whyNot is not null) notes.Add(whyNot);
        notes.AddRange(HiddenTold(seen, hide));
        return (c, notes);
    }

    /// <summary>A composition from a video that exists, with what is worth knowing about it.</summary>
    public async Task<(VideoComposition Video, List<string> Notes)> ImportAsync(string clip, RecordingVideo.ImportOptions options, bool hide, IReadOnlyList<string>? terms, IProgress<int>? progress, CancellationToken ct)
    {
        clip = Path.GetFullPath(clip);
        var facts = Mp4Facts.Of(clip) ?? throw new InvalidDataException(T($"\"{Path.GetFileName(clip)}\" cannot be read as a video: it must be an .mp4 file."));
        var voiced = facts.Sound && options.Voice != false ? _writer.Heard(clip, ct) : null;
        bool speaks = facts.Sound && RecordingVideo.Spoken(options, voiced, facts.Seconds);
        if (!speaks && options.WriteDown == true) throw new ArgumentException(facts.Sound ? "No speaking was found in this video. Add --voice yes when somebody speaks in it." : "This video has no sound, so there is nothing to write down.");
        var (writes, whyNot) = speaks ? Writes(options.WriteDown, null) : (false, null);
        var seen = await Watch(clip, hide, terms, null, Reader, writes ? Half(progress, 0) : progress, ct).ConfigureAwait(false);
        var words = writes ? Spoken.Words(clip, 0, null, Half(progress, 1), ct) : Array.Empty<TimedWord>();
        var c = RecordingVideo.Import(clip, options, seen, voiced, words.Count > 0 ? words : null);
        var (_, differ) = words.Count > 0 ? SpokenStudio.Fill(c, words, voiced ?? Array.Empty<(double, double)>()) : (0, 0);
        if (hide && seen is not null)
            foreach (var s in c.Scenes.Where(s => s.Footage is not null))
            {
                double end = s.Footage!.To ?? facts.Seconds;
                s.Overlays.AddRange(HiddenCovers.For(seen.Hidden, s.Footage.From, end));
                if (seen.Looked) s.Footage.Looked = new() { new[] { s.Footage.From, end } };
            }
        var own = c.ScreenRecordings![0];
        var notes = new List<string>
        {
            Told(c, own),
            !facts.Sound ? "It has no sound." : own.Microphone is not null ? "Its sound is taken as a voice, which other sounds and music make room for. With --voice no it is taken as the computer's sound."
                : "Its sound is taken as the computer's sound (no speaking was found in it). With --voice yes it is taken as a voice.",
        };
        if (writes)
            notes.Add(words.Count == 0 ? SpokenStudio.NothingHeard : string.IsNullOrWhiteSpace(options.Text) ? SpokenStudio.ReadThrough
                : differ > 0 ? T("The text you gave is not what is said in the video, as far as it was heard: see that its captions come at the right time.") : SpokenStudio.TimesSet);
        else if (whyNot is not null) notes.Add(whyNot);
        if (seen is not null || hide) notes.AddRange(HiddenTold(seen, hide));
        return (c, notes);
    }

    private static string Time(double t) => string.Create(CultureInfo.InvariantCulture, $"{(int)(t / 60)}:{(int)(t % 60):00}");
    private static string Many(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? "" : "s")}";

    private static string Told(VideoComposition c, ScreenRecording files)
    {
        var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
        var cuts = c.Scenes.SelectMany(s => s.Cuts ?? new()).ToList();
        var parts = new List<string> { Many(c.Scenes.Count, "scene"), "about " + Time(t.Duration) + " long (the recording lasts " + Time(Mp4Facts.Of(files.Clip)?.Seconds ?? 0) + ")" };
        if (c.Scenes.Sum(s => s.Zooms.Count) is > 0 and var zooms) parts.Add(Many(zooms, "zoom"));
        if (cuts.Count > 0) parts.Add($"{Many(cuts.Count, "cut")} ({cuts.Sum(x => x.End - x.Start).ToString("0.0", CultureInfo.InvariantCulture)} s of waiting left out)");
        if (c.Scenes.Sum(s => s.SpeedUps.Count) is > 0 and var ups) parts.Add(Many(ups, "faster part"));
        return string.Join(", ", parts) + ".";
    }

    /// <summary>What was hidden and what could not be checked: always with the advice to look the video through.</summary>
    internal static IEnumerable<string> HiddenTold(WatchedClip? seen, bool asked)
    {
        if (!asked) yield break;
        if (seen is null) { yield return T("Nothing was hidden: this computer cannot look through the video."); yield break; }
        if (seen.Unread.Count > 0)
        {
            var shown = seen.Unread.Take(6).Select(Time).Distinct().ToList();
            yield return seen.Unread.Count >= seen.Read ? T("The text on the screen could not be read on this computer, so nothing was looked for in it. Hide what should not be seen by hand.")
                : seen.Unread.Count > shown.Count ? T($"The text could not be read at {string.Join(", ", shown)} and later: look there yourself.")
                : T($"The text could not be read at {string.Join(", ", shown)}: look there yourself.");
        }
        yield return seen.Hidden.Count > 0
            ? T($"Covered: {HiddenCovers.Told(seen.Hidden.ToList())} ({string.Join(", ", seen.Hidden.Select(h => Time(h.From)).Distinct().Take(8))}).")
            : T("Nothing that should be hidden was found.");
        yield return T("Look through the whole video before you publish it: names, pictures, and text that is small or goes by quickly are not found.");
    }

    /// <summary>Saves a new composition with its files beside it; returns what was saved, in words.</summary>
    public static string Save(VideoComposition c, string output, bool overwrite, CancellationToken ct)
    {
        var path = Path.GetFullPath(output);
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Give --out as a composition (.json).");
        if (File.Exists(path) && !overwrite) throw new IOException($"\"{path}\" already exists. Add --overwrite to replace it.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var (folder, files, bytes) = FootageFiles.Gather(c, path, ct);
        ResilientIO.WriteAtomic(path, s => s.Write(new System.Text.UTF8Encoding(false).GetBytes(FootageFiles.Written(c))));
        return $"Saved {path}." + (folder is null ? "" : $"\nIts files are beside it in \"{folder}\": {Many(files, "file")}, {FootageFiles.Size(bytes)}. Keep the two together.");
    }

    // ------------------------------------------------------------------ changing one that is there

    private async Task<Dictionary<string, WatchedClip>> WatchAll(VideoComposition read, bool hide, IReadOnlyList<string>? terms, IReadOnlySet<int>? which, IProgress<int>? progress, CancellationToken ct, IReadOnlyDictionary<string, IReadOnlyList<AskedPlace>>? asked = null)
    {
        var clips = read.Scenes.Where((s, i) => read.PlaceInFile(i) is { } n && (which is null || which.Contains(n))).Select(s => Footages.RecordingOf(read, s)?.Clip).OfType<string>().Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (clips.Count == 0) throw new ArgumentException("No scene of this video shows a recorded screen (\"kind\": \"footage\").");
        var found = new Dictionary<string, WatchedClip>(StringComparer.OrdinalIgnoreCase);
        for (int k = 0; k < clips.Count; k++)
        {
            int at = k;
            var part = progress is null ? null : new Shared(p => progress.Report((at * 100 + p) / clips.Count));
            if (await Watch(clips[k], hide, terms, asked?.GetValueOrDefault(clips[k]), Reader, part, ct).ConfigureAwait(false) is { } seen) found[clips[k]] = seen;
        }
        return found;
    }

    private sealed class Shared(Action<int> tell) : IProgress<int> { public void Report(int value) => tell(value); }

    /// <summary>Works out zooms, cuts and faster parts for the footage scenes of a file; returns the changed file and what was done.</summary>
    public async Task<(JsonObject File, List<string> Notes)> TightenAsync(string json, string folder, RecordingVideoOptions options, bool again, IReadOnlySet<int>? which, IProgress<int>? progress, CancellationToken ct)
    {
        var c = SceneEdits.Read(json);
        var read = VideoComposition.FromText(json, folder);
        var seen = await WatchAll(read, false, null, which, progress, ct).ConfigureAwait(false);
        var told = FootageEdits.Tighten(c, read, r => seen.GetValueOrDefault(r.Clip), r => Voiced(r.Microphone, ct), options, again, which);
        return (c, told.ToList());
    }

    /// <summary>Finds what should not be seen in the recorded screens of a file and covers it; returns the changed file and what was found.</summary>
    public async Task<(JsonObject File, List<string> Notes)> HideAsync(string json, string folder, bool blur, IReadOnlyList<string>? terms, IProgress<int>? progress, CancellationToken ct)
    {
        var c = SceneEdits.Read(json);
        var read = VideoComposition.FromText(json, folder);
        var seen = await WatchAll(read, true, terms, null, progress, ct).ConfigureAwait(false);
        int written = FootageEdits.Hide(c, read, r => seen.GetValueOrDefault(r.Clip), blur);
        var notes = new List<string>();
        foreach (var (clip, found) in seen) { if (seen.Count > 1) notes.Add(Path.GetFileName(clip) + ":"); notes.AddRange(HiddenTold(found, true)); }
        if (seen.Count == 0) notes.AddRange(HiddenTold(null, true));
        notes.Insert(0, written > 0 ? $"{Many(written, blur ? "blur" : "cover")} added to the scenes' \"overlays\"." : "Nothing was added.");
        return (c, notes);
    }

    /// <summary>
    /// Puts a new recording in the place of one scene's: its files are copied beside the composition, its idle start and end are left out, and zooms, cuts and covers are worked out for it.
    /// </summary>
    /// <param name="output">Where the composition will be saved: its files go beside it.</param>
    public async Task<(JsonObject File, List<string> Notes)> RetakeAsync(string json, string folder, string output, int scene, Named with, double? from, double? to, bool hide, IReadOnlyList<string>? terms, IProgress<int>? progress, CancellationToken ct)
    {
        string home = Path.GetDirectoryName(Path.GetFullPath(output))!;
        json = At(json, folder, home);
        var c = SceneEdits.Read(json);
        if (scene < 1 || scene > ((JsonArray)c["scenes"]!).Count) throw new ArgumentException($"There is no scene {scene}.");
        if (!FootageEdits.IsFootage((JsonObject)((JsonArray)c["scenes"]!)[scene - 1]!)) throw new ArgumentException($"Scene {scene} shows no recorded screen (\"kind\": \"footage\"), so nothing can be put in its place.");
        var facts = Mp4Facts.Of(with.Files.Clip)!;
        double start = Math.Clamp(from ?? 0, 0, Math.Max(0, facts.Seconds - 0.1)), end = Math.Clamp(to ?? facts.Seconds, start + 0.1, facts.Seconds);
        var own = with.Files;
        if (with.Session is null && facts.Sound && own.Microphone is null) { if (_writer.Heard(own.Clip, ct) is { } heard && RecordingVideo.SoundsSpoken(heard, facts.Seconds)) own.Microphone = new RecordedSound { File = own.Clip }; else own.Computer = new RecordedSound { File = own.Clip }; }
        var carried = new VideoComposition { ScreenRecordings = new() { own } };
        var (_, files, bytes) = FootageFiles.Gather(carried, output, ct);
        var asked = hide && with.Session is { } session ? Asked(session, with.Folder) : null;
        var (name, marks) = FootageEdits.Retake(c, scene, own, start, end);
        var read = VideoComposition.FromText(c.ToJsonString(), home);
        int place = read.SceneInFile(scene);
        // The times of its words were those of the old recording.
        bool speaks = Footages.Speaks(read, place);
        if (speaks) { ((JsonObject)((JsonArray)c["scenes"]!)[scene - 1]!).Remove("wordTimes"); read.Scenes[place].WordTimes = null; }
        var (writes, whyNot) = speaks ? Writes(null, read.Language) : (false, null);
        var which = new HashSet<int> { scene };
        string clip = Footages.RecordingOf(read, read.Scenes[place])!.Clip;
        var seen = await WatchAll(read, hide, terms, which, writes ? Half(progress, 0) : progress, ct, asked is null ? null : new Dictionary<string, IReadOnlyList<AskedPlace>>(StringComparer.OrdinalIgnoreCase) { [clip] = asked }).ConfigureAwait(false);
        var notes = new List<string> { $"Scene {scene} now shows \"{name}\" ({Time(end - start)} long; {Many(files, "file")} copied, {FootageFiles.Size(bytes)})." };
        notes.AddRange(FootageEdits.Tighten(c, read, r => seen.GetValueOrDefault(r.Clip), r => Voiced(r.Microphone, ct), new RecordingVideoOptions(), again: true, which));
        if (hide)
        {
            FootageEdits.Hide(c, new VideoComposition { ScreenRecordings = read.ScreenRecordings, Scenes = read.Scenes.Select((s, i) => i == place ? s : new Scene { InFile = s.InFile }).ToList() }, r => seen.GetValueOrDefault(r.Clip), blur: false);
            notes.AddRange(HiddenTold(seen.GetValueOrDefault(clip), true));
        }
        if (writes) notes.Add(WriteAnew(c, home, scene, Half(progress, 1), ct));
        else if (speaks && !string.IsNullOrWhiteSpace(read.Scenes[place].Narration))
            notes.Add(T($"The text of scene {scene} is still that of the old recording: change it where something else is said now.") + (whyNot is null ? "" : " " + whyNot));
        if (marks > 0) notes.Add($"{Many(marks, "mark")} of the scene (boxes, arrows and the like) stayed where they were: see that they still fit the new picture.");
        return (c, notes);
    }

    /// <summary>The text of a scene that has a new recorded voice: it stays when that is what is said again, otherwise what is said takes its place.</summary>
    private string WriteAnew(JsonObject c, string home, int scene, IProgress<int>? progress, CancellationToken ct)
    {
        var read = VideoComposition.FromText(c.ToJsonString(), home);
        var its = read.Scenes[read.SceneInFile(scene)];
        if (Spoken.Scenes(read, n => n == scene, progress, ct).FirstOrDefault() is not { Words.Count: > 0 } heard) return SpokenStudio.NothingHeard;
        var written = SpokenScenes.Of(heard, its);
        if (written?.Differs == true) written = SpokenScenes.Of(heard, its, again: true);
        if (written is not null) SpokenScenes.Put(c, written);
        return written?.Narration is not null && !string.IsNullOrWhiteSpace(its.Narration) ? T($"Something else is said now, so the text of scene {scene} was written down anew. Read it through: names and rare words are often heard wrongly.")
            : string.IsNullOrWhiteSpace(its.Narration) ? SpokenStudio.ReadThrough : T($"The text of scene {scene} stays: it is what is said in the new recording too.");
    }

    /// <summary>The text of a composition that is saved in another folder: what it names beside its old place is found from the new one.</summary>
    internal static string At(string json, string folder, string home) => CompositionFiles.Moved(json, folder, home, CompositionFiles.Beside(VideoComposition.FromJson(json)));

    /// <summary>
    /// Puts the steps of a recording in the place of one step of a saved guide, and saves it as another guide. Its number, and those after it, follow on.
    /// </summary>
    public string RetakeStep(string project, int step, Named with, string output, bool overwrite, CancellationToken ct)
    {
        if (with.Session is not { } taken) throw new ArgumentException("A video of its own has no steps: name a recording to change the guide's step too.");
        var fresh = taken.Steps.Where(s => !s.ExcludeFromExport && !s.IsNote).ToList();
        if (fresh.Count == 0) throw new ArgumentException("The recording has no steps to put into the guide.");
        var path = Path.GetFullPath(output);
        if (!path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"Give --guide-out as a guide ({ProjectFile.Extension}).");
        if (path.Equals(Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Name a new file with --guide-out: the guide it is made from stays as it is.");
        if (File.Exists(path) && !overwrite) throw new IOException($"\"{path}\" already exists. Add --overwrite to replace it.");
        var work = Path.Combine(Path.GetTempPath(), "ClickTrail-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(work);
            var session = ProjectFile.Import(project, store);
            int at = session.Steps.FindIndex(s => s.Number == step);
            if (at < 0) throw new ArgumentException($"The guide has no step {step}.");
            var old = session.Steps[at];
            session.Steps.RemoveAt(at);
            int free = session.Steps.Select(s => s.Number).Append(step).Max() + 1;
            for (int k = 0; k < fresh.Count; k++)
            {
                ct.ThrowIfCancellationRequested();
                var now = fresh[k].Clone();
                now.Number = free++;
                now.Elapsed = old.Elapsed + (fresh[k].Elapsed - fresh[0].Elapsed);
                if (k == 0 && string.IsNullOrWhiteSpace(now.Comment)) now.Comment = old.Comment;   // what the author wrote about the step stays
                if (fresh[k].HasScreenshot && fresh[k].ScreenshotFile is { } file && Path.Combine(with.Folder, file) is var png && File.Exists(png))
                {
                    using var into = store.CreateScreenshot(session.Id, now.Number, out var name);
                    using var picture = File.OpenRead(png);
                    picture.CopyTo(into);
                    now.ScreenshotFile = name;
                }
                else if (now.HasScreenshot) (now.ScreenshotFile, now.ScreenshotStatus) = (null, ScreenshotStatus.Failed);
                session.Steps.Insert(at + k, now);
            }
            for (int k = 0; k < session.Steps.Count; k++) session.Steps[k].Number = k + 1;
            store.Save(session);
            var result = new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project, overwrite), cancellationToken: ct).GetAwaiter().GetResult();
            return $"Step {step} of the guide was recorded anew ({Many(fresh.Count, "step")}). Saved {result.OutputPath}";
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
