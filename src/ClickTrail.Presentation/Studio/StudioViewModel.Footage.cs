using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

/// <summary>Recorded screens in the editor: a video made from one, a new recording put into a scene, zooms and cuts worked out, and private places covered.</summary>
public sealed partial class StudioViewModel
{
    private CancellationTokenSource? _looking;
    private string? _lookingFor;

    /// <summary>A recorded screen is being looked through.</summary>
    public bool IsLooking => _looking is not null;

    private FootageStudio Footage => new(_s.Composer) { Reader = _s.TextReader, Privacy = _s.Settings?.Current.Privacy };
    private bool SceneIsFootage => SelectedNode is { } scene && FootageEdits.IsFootage(scene);
    private bool HasFootage => _doc?.Composition?.Scenes.Any(s => s.Kind == Core.Video.SceneKind.Footage) == true;

    private void WireFootage()
    {
        // While one of them works, it can be chosen again, which stops it.
        bool Mine(string id) => _looking is null || _lookingFor == id;
        DoAsync("fromVideo", () => FromVideoAsync(), () => Mine("fromVideo"));
        DoAsync("retake", () => RetakeSceneAsync(), () => IsOpen && Mine("retake") && (IsLooking || SceneIsFootage));
        DoAsync("tighten", TightenAsync, () => IsOpen && Mine("tighten") && (IsLooking || SceneIsFootage));
        DoAsync("hidePlaces", HidePlacesAsync, () => IsOpen && Mine("hidePlaces") && (IsLooking || HasFootage));
        DoAsync("writeDown", WriteDownAsync, () => IsOpen && Mine("writeDown") && (IsLooking || MayHaveVoice));
    }

    /// <summary>A scene may have a recorded voice. Whether there is one is seen when it is looked for: this is asked often, and does not read the disk.</summary>
    private bool MayHaveVoice => _doc?.Composition is { } c && (c.Voice.Recordings is { Length: > 0 }
        || c.Scenes.Any(s => s.NarrationFile is { Length: > 0 } || s.Kind == Core.Video.SceneKind.Footage && s.Footage is { Voice: true }));

    /// <summary>Runs something that looks through a recorded screen. The line at the bottom says how far it is; choosing it again stops it.</summary>
    private async Task LookAsync(string id, Func<IProgress<int>, CancellationToken, Task> run)
    {
        if (_looking is { } going) { going.Cancel(); return; }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        (_looking, _lookingFor) = (stop, id);
        Refresh();
        string name = StudioActions.Of(id).Title.TrimEnd('.');
        var progress = new Progress<int>(p => { if (_looking == stop && !_over) Say(T($"Looking through the recording: {p}%. Choose \"{name}\" again to stop.")); });
        try { await run(progress, stop.Token); }
        catch (OperationCanceledException) { if (!_over) Say(T("Stopped. Nothing was changed.")); }
        finally
        {
            (_looking, _lookingFor) = (null, null);
            if (!_over) Refresh();
        }
    }

    /// <summary>Makes a video from one that exists (an .mp4), or from a recording's screen video, saves it where the user says, and opens it.</summary>
    public Task FromVideoAsync(string? file = null) => LookAsync("fromVideo", async (progress, stop) =>
    {
        file ??= _s.Files.ShowOpenDialog(FileKinds.Of(T("Video"), "*.mp4"));
        if (file is null) return;
        var studio = Footage;
        var found = studio.Find(file);
        var name = found.Session?.DisplayTitle ?? Path.GetFileNameWithoutExtension(file);
        if (_s.Files.ShowSaveFileDialog(VideoFilter, Named(name)) is not { } path) return;
        if (_s.IsOpenElsewhere?.Invoke(this, path) == true) return;
        var notes = new List<string>();
        await Task.Run(async () =>
        {
            var made = found.Session is { } session ? await studio.FromRecordingAsync(session, found.Folder, new RecordingVideoOptions(), hide: true, null, progress, stop).ConfigureAwait(false)
                : await studio.ImportAsync(found.Files.Clip, new RecordingVideo.ImportOptions(), hide: false, null, progress, stop).ConfigureAwait(false);
            notes.Add(FootageStudio.Save(made.Video, path, overwrite: true, stop));
            notes.AddRange(made.Notes);
        }, stop);
        if (_over || !OpenFile(path)) return;
        Tell(notes);
    });

    /// <summary>Makes a video from a file that was dropped on the window or named on the command line.</summary>
    public void OpenVideo(string file) => _ = Safely(() => FromVideoAsync(file));

    /// <summary>Puts a new recording in the place of the selected scene's.</summary>
    public Task RetakeSceneAsync(string? file = null) => LookAsync("retake", async (progress, stop) =>
    {
        if (_doc is not { } doc) return;
        // Its files go beside the composition, so it needs a place first.
        if (doc.Path is null && !SaveAs()) return;
        file ??= _s.Files.ShowOpenDialog(FileKinds.Of(T("The new recording"), "*.mp4"));
        if (file is null) return;
        int scene = _scene;
        var studio = Footage;
        var with = studio.Find(file);
        string text = doc.Text, home = Path.GetDirectoryName(Path.GetFullPath(doc.Path!))!;
        var (made, notes) = await Task.Run(() => studio.RetakeAsync(text, home, doc.Path!, scene, with, null, null, hide: true, null, progress, stop), stop);
        PutFootage(doc, text, T($"New recording in scene {scene}"), made, notes);
    });

    /// <summary>Works out zooms, cuts and faster parts for the selected scene anew.</summary>
    private Task TightenAsync() => LookAsync("tighten", async (progress, stop) =>
    {
        if (_doc is not { } doc) return;
        int scene = _scene;
        var studio = Footage;
        string text = doc.Text, home = Home(doc);
        var (made, notes) = await Task.Run(() => studio.TightenAsync(text, home, new RecordingVideoOptions(), again: true, new HashSet<int> { scene }, progress, stop), stop);
        PutFootage(doc, text, T($"Zooms and cuts of scene {scene}"), made, notes);
    });

    /// <summary>Covers private places in all recorded screens of the video.</summary>
    private Task HidePlacesAsync() => LookAsync("hidePlaces", async (progress, stop) =>
    {
        if (_doc is not { } doc) return;
        var studio = Footage;
        string text = doc.Text, home = Home(doc);
        var (made, notes) = await Task.Run(() => studio.HideAsync(text, home, blur: false, null, progress, stop), stop);
        PutFootage(doc, text, T("Hide private places"), made, notes);
    });

    /// <summary>Writes down what the recorded voices of the video say: as the text of scenes that have none, and as the times at which the words of the others are said.</summary>
    private Task WriteDownAsync() => LookAsync("writeDown", async (progress, stop) =>
    {
        if (_doc is not { Composition: { } c } doc) return;
        var spoken = new SpokenStudio(_s.Composer);
        if (spoken.WhyNot(c.Language) is { } why) { Tell(new() { why }); return; }
        string text = doc.Text;
        var heard = await Task.Run(() => spoken.Scenes(c, n => spoken.Wants(c, n, again: false, stop), progress, stop), stop);
        if (_over) return;
        if (heard.Count == 0) { Tell(new() { T("There is no scene whose recorded voice still has to be written down.") }); return; }
        Scene Its(int scene) => c.Scenes[c.SceneInFile(scene)];
        var written = heard.Select(h => SpokenScenes.Of(h, Its(h.Scene))).OfType<WrittenDown>().ToList();
        var others = heard.Where(h => written.Any(w => w.Scene == h.Scene && w.Differs)).ToList();
        if (others.Count > 0 && _s.Messages.AskYesNo(T(others.Count,
            $"In scene {others[0].Scene} something else is said than its text:\n\n\"{SpokenStudio.Short(others[0].Text)}\"\n\nPut what is said in the place of the text?",
            $"In {others.Count} scenes something else is said than their texts (scenes {string.Join(", ", others.Select(h => h.Scene))}).\n\nPut what is said in the place of the texts?")))
            foreach (var h in others) written[written.FindIndex(w => w.Scene == h.Scene)] = SpokenScenes.Of(h, Its(h.Scene), again: true)!;
        written.RemoveAll(w => w.Differs);
        var made = SceneEdits.Read(text);
        foreach (var w in written) SpokenScenes.Put(made, w);
        var notes = new List<string>();
        if (written.Any(w => w.Narration is not null)) notes.Add(SpokenStudio.ReadThrough);
        if (written.Any(w => w.Narration is null)) notes.Add(SpokenStudio.TimesSet);
        if (notes.Count == 0) notes.Add(heard.All(h => h.Words.Count == 0) ? SpokenStudio.NothingHeard : T("Nothing was changed."));
        PutFootage(doc, text, T("Write down what is said"), made, notes);
    });

    private static string Home(CompositionDocument doc) => doc.Path is { } path ? Path.GetDirectoryName(Path.GetFullPath(path))! : Environment.CurrentDirectory;

    /// <summary>One change that can be undone, unless the video was changed or closed in the meantime.</summary>
    private void PutFootage(CompositionDocument doc, string before, string name, JsonObject made, List<string> notes)
    {
        if (_over || _doc != doc) return;
        if (doc.Text != before)
        {
            Say(T("The video was changed while the recording was looked through, so nothing was put in. Do it again."), true);
            return;
        }
        doc.Put(name, JsonPatch.Toward(before, made));   // only what is different: remarks and layout stay
        Tell(notes);
    }

    private void Tell(List<string> notes)
    {
        Say(notes.Count == 0 ? T("Done.") : notes[0].Split('\n')[0]);
        if (notes.Count > 0) _s.Messages.ShowInformation(string.Join("\n\n", notes));
    }
}
