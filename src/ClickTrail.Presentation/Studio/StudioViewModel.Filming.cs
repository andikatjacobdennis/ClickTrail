using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

public sealed partial class StudioViewModel
{
    // ------------------------------------------------------------------ filming one's face

    /// <summary>Who does what a face before the camera does; null while nobody does.</summary>
    internal LiveCharacter? Live { get; private set; }
    /// <summary>The camera and the choice of the last time.</summary>
    private (string? Camera, bool Mouth)? _filmedWith;

    /// <summary>The layer in which one films one's face for a character; null while it is not open.</summary>
    public FilmingViewModel? Filming { get; private set; }
    public bool IsFilmingFace => Filming is not null;

    private void WireFilming() => Do("filmFace", OpenFilming, () => IsOpen && SelectedNode is not null && !IsCovered);

    private static bool IsMascot(PresenterLayer? p) => string.Equals(p?.Style, "mascot", StringComparison.OrdinalIgnoreCase);

    /// <summary>The settings that are shown are those of somebody who can follow a face: a stage with drawn characters, or the 3D presenter.</summary>
    public bool OffersFilming => Part?.Path is { } path && (path == "presenter" ? IsMascot(_doc?.Composition?.Presenter)
        : path.StartsWith("scenes[", StringComparison.Ordinal) && SceneKind == Core.Video.SceneKind.Stage);

    /// <summary>Who in a scene can do what a face does: its drawn characters that have a head, and the 3D presenter where it is seen.</summary>
    internal static IReadOnlyList<FaceFollower> FollowersIn(VideoComposition c, int scene)
    {
        var (s, all) = (c.Scenes[scene], new List<FaceFollower>());
        if (s.Kind == Core.Video.SceneKind.Stage && s.Stage is { } stage)
            foreach (var (name, who) in stage.Characters)
                if (Characters.RigOf(who, who.View ?? "front", out _) is { } rig && rig["head"] >= 0)
                    all.Add(new(name, name, rig.Sample ? FaceFilm.Parts : FaceFilm.Parts.Where(p => p is not ("eyes" or "brows")).ToList(), who.Face));
        if (IsMascot(c.Presenter) && PresenterDirector.Shows(c, s)) all.Add(new(null, T("The presenter"), FaceFilm.Parts, c.Presenter!.Face));
        return all;
    }

    private void OpenFilming()
    {
        if (_doc is null || Filming is not null) return;
        if (_s.NewFaceCamera is not { } camera) { Tell(T("Your organisation has turned off recording a camera.")); return; }
        if (_doc.Composition is not { } c || c.SceneInFile(_scene) is not (>= 0 and var at)) { Tell(Problem ?? T("The video cannot be read.")); return; }
        var who = FollowersIn(c, at);
        if (who.Count == 0) { Tell(T("Nobody in this scene can follow your face. It needs a drawn character on a stage, or the 3D presenter.")); return; }
        // Whose settings are looked at is the one that is meant.
        if (_side == StudioSide.Settings && Part?.Path == "presenter") who = who.OrderBy(w => w.Name is null ? 0 : 1).ToList();
        // The film is kept beside the video, so it needs a place first.
        if (_doc.Path is null && !SaveAs()) return;
        if (IsRecordingMove) EndMove();
        _shuttle.Stop();
        Sound();
        // Marks and playing over and over belong to the editor under it.
        _shuttle.Whole = true;
        var now = _s.Now();
        _ = Task.Run(() => FaceFiles.Tidy(now));
        var filming = new FilmingViewModel(this, camera(), _scene, who, _filmedWith?.Camera ?? _s.Settings?.Current.Video.Sources.CameraName, _filmedWith?.Mouth, _s.Count);
        filming.Left += (_, _) => { if (LeaveFilming()) Say(T("The video is as it was.")); };
        Show(filming);
        RestAt(_scene, who[0].Name);
        filming.Open(filming.Camera);
        void Tell(string why) { Say(why, true); _s.Messages.ShowInformation(why); }
    }

    private void Show(FilmingViewModel? filming)
    {
        Filming = filming;
        foreach (var name in new[] { nameof(Filming), nameof(IsFilmingFace), nameof(IsCovered) }) RaisePropertyChanged(name);
        Refresh();
    }

    /// <summary>Turns the camera off and goes back to the editor; what was filmed and is not in the video goes.</summary>
    private void CloseFilming()
    {
        if (Filming is not { } filming) return;
        _filmedWith = (filming.Camera, filming.Mouth);
        filming.Close();
        ShowLive(null);
        (_shuttle.Whole, _filmingEnds) = (false, filming.Closed);
        Halt();
        Show((FilmingViewModel?)null);
    }

    private Task _filmingEnds = Task.CompletedTask;
    /// <summary>Finished when the camera of the last film is off, and nothing of it is left behind.</summary>
    internal Task FilmingEnds => _filmingEnds;

    /// <summary>The layer is left: what was filmed goes only when that is wanted. False when the person wants to stay.</summary>
    private bool LeaveFilming()
    {
        if (Filming is not { } filming) return true;
        if (filming.HasFilm && !_s.Messages.AskYesNo(T("Leave without what you filmed? It cannot be brought back."))) return false;
        CloseFilming();
        return true;
    }

    // ------------------------------------------------------------------ the scene that is filmed to

    /// <summary>Where a scene of the file is in the video as it is laid out; null while it is not there.</summary>
    internal (int Place, double Start, double Length, double Duration)? SpanOf(int number)
    {
        if (Laid is not { } t) return null;
        int place = Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(i => t.NumberOf(i) == number, -1);
        return place < 0 ? null : (place, t.Starts[place], t.Lengths[place], t.Duration);
    }

    /// <summary>What is seen and heard is the video as it is written, with the voice if that is wanted and there is one: nothing of its times changes any more.</summary>
    internal bool IsSceneReady => IsLaid && !_again && (!_voice || _preview!.Spoken || !_making);

    /// <summary>Plays a scene from its start.</summary>
    internal void PlayScene(int number)
    {
        if (SpanOf(number) is not { } s) return;
        Transport(p => { p.Stop(); p.JumpTo(s.Start, s.Start, s.Start + s.Length); p.Toggle(); });
    }

    /// <summary>Stands still at a moment of a scene.</summary>
    internal void HoldScene(int number, double local)
    {
        Halt();
        if (SpanOf(number) is { } s) JumpInScene(s.Place, local);
    }

    internal void Halt() { if (_shuttle.Playing) Transport(p => p.Stop()); }

    /// <summary>Stands still where somebody is seen: where the playhead is, if that is in the scene, else at the next such moment.</summary>
    /// <param name="name">A character of the scene; null for the presenter.</param>
    internal void RestAt(int number, string? name)
    {
        if (Laid is not { } t || SpanOf(number) is not { } s) return;
        // Never in the change from the scene before, nor while the presenter pops in.
        double first = Math.Min(t.TransitionLength(s.Place) + 0.6, s.Length / 2), here = Math.Clamp(_shuttle.At - s.Start, first, Math.Max(first, s.Length - 0.1));
        if (name is not null && t.Lesson(s.Place)?.Stage is { } plan && plan.Names.ToList().FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var who)
        {
            bool Seen(double local) => plan.Pose(who, t.ActionTime(s.Place, local)).X is > 0.06 and < 0.94;
            var moments = Enumerable.Range(0, (int)(s.Length / 0.25) + 1).Select(i => i * 0.25).Where(m => m >= first && m < s.Length).ToList();
            if (!Seen(here)) here = moments.Where(m => m > here).Concat(moments).Where(Seen).DefaultIfEmpty(here).First();
        }
        HoldScene(number, here);
    }

    /// <summary>A character does what a face before the camera does; null: nobody does.</summary>
    internal void ShowLive(LiveCharacter? live)
    {
        Live = live;
        if (_preview is not { } preview || _over) return;
        preview.Live = live;
        Show();
    }

    /// <summary>Draws the picture of the moment again: what is seen in it changed, though the time did not.</summary>
    internal void ShowNow() => Show();

    // ------------------------------------------------------------------ into the video

    /// <summary>Puts a film with the others of the video, and lets a character follow it there. True when it is done and the layer is closed.</summary>
    /// <param name="film">Its settings, with the film where it is now.</param>
    internal async Task<bool> PutFilmAsync(int scene, FaceFollower who, FaceFilm film)
    {
        if (_doc?.Path is not { } video || film.Clip is not { } made) return false;
        string? kept = null;
        try
        {
            kept = await Task.Run(() => FaceFiles.Keep(video, made));
            if (_doc?.Path != video) throw new InvalidOperationException(T("The video was closed meanwhile."));
            film.Clip = Path.GetRelativePath(Path.GetDirectoryName(video)!, kept).Replace('\\', '/');
            if (!Edit(T("Film your face"), c => PutFilm(c, scene, who.Name, film))) throw new InvalidOperationException(Status);
            CloseFilming();
            Say(T($"{who.Told} follows your face in the video now. The film is in the folder \"{Path.GetFileName(Path.GetDirectoryName(kept))}\" beside the video."));
            return true;
        }
        catch (Exception ex) when (Usual(ex))
        {
            // It stays where it was, so that it can be tried again.
            if (kept is not null) try { ResilientIO.Run(() => File.Move(kept, made, overwrite: true)); } catch (Exception e) when (Usual(e)) { }
            Say(ex.Message, true);
            _s.Messages.ShowError(T("The film could not be put into the video.\n\n") + ex.Message);
            return false;
        }
    }

    private static void PutFilm(JsonObject c, int scene, string? name, FaceFilm film)
    {
        JsonObject? who = c["presenter"] as JsonObject;
        if (name is not null)
        {
            var characters = (c["scenes"] as JsonArray)?.ElementAtOrDefault(scene - 1)?["stage"]?["characters"] as JsonObject;
            who = characters?.FirstOrDefault(x => x.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
        }
        if (who is null) throw new InvalidOperationException(name is null ? T("The presenter is not in the video any more.") : T($"\"{name}\" is not in the scene any more."));
        who["face"] = JsonSerializer.SerializeToNode(film, VideoComposition.Json);
    }
}
