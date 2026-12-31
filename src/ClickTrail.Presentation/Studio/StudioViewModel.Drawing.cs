using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Studio;

public sealed partial class StudioViewModel
{
    /// <summary>What the board draws for: an element that is there, or a new one in a scene.</summary>
    /// <param name="Path">The element's place in the file; null for a new one.</param>
    /// <param name="Was">Its "drawing" as it is written, to find it again when the file changed meanwhile.</param>
    /// <param name="Inside">Its drawings are written in the video itself, and stay there.</param>
    /// <param name="At">When a new one comes in.</param>
    private sealed record DrawingPlace(int Scene, string? Path, string? Was, bool Inside, JsonNode? At)
    {
        /// <summary>What it is called while it is not finished: a new one has no name yet.</summary>
        public string? Name => Path is null ? null : Inside || Was is null || JsonNode.Parse(Was) is not { } was ? T($"in scene {Scene}")
            : ((was as JsonObject)?["file"] ?? was) is JsonValue v && v.TryGetValue<string>(out var file) ? System.IO.Path.GetFileName(file).Replace(DrawnFilm.Extension, "", StringComparison.OrdinalIgnoreCase) : T($"in scene {Scene}");
    }

    private DrawingPlace? _drawnFor;
    private DrawingViewModel? _drewBefore;
    private object? _drawnKept;
    private DateTime _drawnKeptAt;
    private Task _drawnKeeping = Task.CompletedTask;
    private string? _toSelect;

    /// <summary>The drawing board while something is drawn by hand; null else.</summary>
    public DrawingViewModel? Drawing { get; private set; }
    public bool IsDrawing => Drawing is not null;
    /// <summary>Something lies over the editor: the board, the words that are read out into the microphone, or one's own face before the camera.</summary>
    public bool IsCovered => IsDrawing || IsRecordingTake || IsFilmingFace;

    private void WireDrawing() => Do("draw", OpenBoard, () => IsOpen && SelectedNode is not null && !IsCovered);

    /// <summary>A drawing is selected: the board can go on with it.</summary>
    public bool HasDrawing => SelectedDrawing is not null;

    /// <summary>The drawing that is selected, by its place in the file.</summary>
    private string? SelectedDrawing => _selected is { Track: StudioTrack.Elements, Path: { } path } && (string?)(StudioEdits.Find(Root, path) as JsonObject)?["type"] == "drawing" ? path : null;

    /// <summary>Opens the drawing board: with the drawing that is selected, else for a new one over this scene.</summary>
    private void OpenBoard()
    {
        if (_doc is null || Drawing is not null) return;
        // Drawings are kept beside the video, so it needs a place first.
        if (_doc.Path is null && !SaveAs()) return;
        _shuttle.Stop();
        Sound();
        AfterMove();
        var composition = Laid?.Composition ?? _doc.Composition ?? new VideoComposition();
        var canvas = composition.Canvas;
        var (width, height) = composition.Size;
        double longer = Math.Max(width, height), local = 0;
        var film = new DrawnFilm { Width = Math.Round(1600 * width / longer), Height = Math.Round(1600 * height / longer) };
        string plays = "once";
        Color? own = null;
        DrawingPlace place;
        if (SelectedDrawing is { } path)
        {
            var node = (JsonObject)StudioEdits.Find(Root, path)!;
            var element = Find(_doc.Composition, path);
            if ((element?.Drawing is null ? Problem ?? T("The video cannot be read.") : element.Drawing.Problems().FirstOrDefault()) is { } wrong)
            {
                Say(wrong, true);
                _s.Messages.ShowError(T("The drawing could not be opened.\n\n") + wrong);
                return;
            }
            var kept = element!.Drawing!.File is { Length: > 0 } file ? DrawnFiles.Open(file, out _)! : element.Drawing;
            film = kept.Copy();
            (film.Hold, film.Fps) = (element.Drawing.Hold ?? kept.Hold, element.Drawing.Fps ?? kept.Fps);
            (plays, own) = (element.Play?.Play ?? "once", Shade(element.Color));
            place = new DrawingPlace(_selected!.Scene, path, node["drawing"]?.ToJsonString(), node["drawing"] is JsonObject o && o["frames"] is not null, null);
        }
        else
        {
            JsonNode? at = null;
            if (Laid is { } t && t.At(_shuttle.At) is var (i, seen) && t.NumberOf(i) == _scene && seen > 0.05) at = StudioEdits.Moment(null, t.ActionTime(i, seen), t.Heard(i));
            place = new DrawingPlace(_scene, null, null, false, at);
        }
        if (Laid is { } laid && laid.At(_shuttle.At) is var (shown, now) && laid.NumberOf(shown) == place.Scene) local = now;
        bool brought = Unfinished(ref film, UnfinishedFile(place));
        var paper = Shade(canvas.Background) ?? Colors.Black;
        var board = new DrawingViewModel(new DrawingBoard(film, canvas.Fps) { StartsChanged = brought }, place.Path is null ? T($"A new drawing over scene {place.Scene}") : T($"The drawing in scene {place.Scene}"),
            own ?? CompositionRenderer.InkOn(paper), paper, composition.Brand.Accent, plays, _drewBefore);
        board.Ended += (_, keep) => EndBoard(keep);
        (_drawnFor, _drawnKept, _drawnKeptAt) = (place, null, _s.Now());
        Show(board);
        Say(brought ? T("The drawings that were not finished last time are back.") : "");
        _ = BehindAsync(board, place, local);
    }

    private static Color? Shade(string? value) => Colour.Parse(value) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;

    private static Element? Find(VideoComposition? c, string path)
    {
        var numbers = System.Text.RegularExpressions.Regex.Matches(path, @"\[(\d+)\]").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return c is not null && numbers.Count == 2 && c.SceneInFile(numbers[0] + 1) is >= 0 and var scene && c.Scenes[scene].Elements is { } all && numbers[1] < all.Count ? all[numbers[1]] : null;
    }

    private void Show(DrawingViewModel? board)
    {
        if (Drawing is not null) _drewBefore = Drawing;
        Drawing = board;
        RaisePropertyChanged(nameof(Drawing));
        RaisePropertyChanged(nameof(IsDrawing));
        RaisePropertyChanged(nameof(IsCovered));
        Refresh();
    }

    // ------------------------------------------------------------------ what is behind the paper

    /// <summary>Draws the scene as it is at a moment without the drawing itself, and gives it to the board. Without it one draws on plain paper.</summary>
    private async Task BehindAsync(DrawingViewModel board, DrawingPlace place, double local)
    {
        if (_doc is not { } doc || Problem is not null) return;
        try
        {
            var root = SceneEdits.Read(doc.Text);
            // An empty paper that stays as long keeps everything else where it is.
            if (place.Path is not null && StudioEdits.Find(root, place.Path) is JsonObject node)
                node["drawing"] = JsonNode.Parse("{ \"frames\": [ " + string.Join(", ", Enumerable.Repeat("{ \"hold\": 600 }", Math.Max(1, (int)Math.Ceiling(board.Board.Seconds * board.Board.Rate / 600)))) + " ] }");
            var c = VideoComposition.FromText(SceneEdits.Write(root), doc.Folder);
            using var made = await _previewer.MakeAsync(c, 720, false, _closing.Token);
            var t = made.Timeline;
            int i = Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(k => t.NumberOf(k) == place.Scene, -1);
            if (i < 0) return;
            local = Math.Clamp(local, 0, Math.Max(0, t.Lengths[i] - 1.0 / t.Composition.Canvas.Fps));
            var pixels = await made.FrameAsync(t.Starts[i] + local);
            if (Drawing != board) return;
            var picture = BitmapSource.Create(made.Width, made.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, made.Width * 4);
            picture.Freeze();
            board.Put(picture, FrameOnPaper(t, i, place.Path, local, board.Board.Width / board.Board.Height, board.Board.Width));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException || Usual(ex)) { }
    }

    /// <summary>Where the video's frame lies on the paper of a drawing: all of it for a new one, else as the element is placed.</summary>
    private static Rect FrameOnPaper(CompositionTimeline t, int scene, string? path, double local, double shape, double paper)
    {
        var (w, h) = t.Composition.Size;
        double wide = Math.Min(w, h * shape), x = 0.5, y = 0.5;
        var own = t.Composition.Scenes[scene].Elements;
        if (path is not null && own is not null && t.Elements(scene) is { } plan && Find(new VideoComposition { Scenes = new() { new Scene { Elements = own } } }, System.Text.RegularExpressions.Regex.Replace(path, @"^scenes\[\d+\]", "scenes[0]")) is { } element
            && plan.Items.FirstOrDefault(p => p.Element == element) is { } planned && element.With is null)
        {
            var s = planned.Motion.At(Math.Max(local, planned.Start));
            wide = (double.IsFinite(s.Width) ? s.Width * w : double.IsFinite(s.Height) ? s.Height * h * shape : wide) * s.Size;
            (x, y) = (s.X, s.Y);
        }
        double k = paper / wide;
        return new Rect(-(x * w - wide / 2) * k, -(y * h - wide / shape / 2) * k, w * k, h * k);
    }

    // ------------------------------------------------------------------ keeping it

    /// <summary>Leaves the board: with <paramref name="keep"/> the drawings go into the video. True when it was left.</summary>
    internal bool EndBoard(bool keep)
    {
        if (Drawing is not { } board) return true;
        board.IsPlaying = false;
        if (board.Board.IsBusy) board.Board.Up();
        if (keep) return KeepDrawing(board);
        if (board.IsChanged && !_s.Messages.AskYesNo(T("Leave without what you drew? It cannot be brought back."))) return false;
        CloseBoard();
        Say(T("The drawing was left as it was."));
        return true;
    }

    private void CloseBoard()
    {
        ForgetUnfinished();
        (_drawnFor, _drawnKept) = (null, null);
        Show((DrawingViewModel?)null);
    }

    private bool KeepDrawing(DrawingViewModel board)
    {
        if (_doc?.Path is not { } video || _drawnFor is not { } place) return false;
        var film = board.Board.Film();
        bool empty = film.Frames!.All(f => f.Strokes is null);
        if (!board.IsChanged || empty && place.Path is null) { CloseBoard(); Say(place.Path is null ? T("Nothing was drawn, so nothing was added.") : ""); return true; }
        string? made = null;
        try
        {
            // Every state has a file of its own, so that undo in the video brings back the one before. Only how it plays needs none.
            bool drawn = board.Board.IsChanged;
            if (drawn && !place.Inside) made = DrawingFiles.Save(video, film);
            JsonNode? drawing = made is not null ? JsonValue.Create(Path.GetRelativePath(Path.GetDirectoryName(video)!, made).Replace('\\', '/')) : drawn ? JsonSerializer.SerializeToNode(film, VideoComposition.Json) : null;
            string at = "";
            if (!Edit(place.Path is null ? T("Draw an animation") : T("Change the drawing"), c => at = PutDrawing(c, place, drawing, board.PlaysNow)))
            {
                if (made is not null) ResilientIO.TryDelete(made);
                _s.Messages.ShowError(T("The drawing could not be put into the video, so the board stays open.\n\n") + Status);
                return false;
            }
            board.Board.Saved();
            _toSelect = at;
            CloseBoard();
            Say(T(film.Frames!.Count, $"{film.Frames.Count} drawing is in the scene. Select it and press {Keys["draw"]} to go on with it.", $"{film.Frames.Count} drawings are in the scene. Select it and press {Keys["draw"]} to go on with it."));
            return true;
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); _s.Messages.ShowError(T("The drawing could not be saved, so the board stays open.\n\n") + ex.Message); return false; }
    }

    /// <summary>Puts a drawing into its element, or into a new one; returns the element's place in the file.</summary>
    /// <param name="drawing">Null when only the way it plays changed.</param>
    private static string PutDrawing(JsonObject c, DrawingPlace place, JsonNode? drawing, string? plays)
    {
        var scenes = c["scenes"] as JsonArray ?? new JsonArray();
        JsonObject? made = null;
        if (place.Path is not null)
        {
            // Where it was, unless the file was changed meanwhile: then the one that shows the same drawing.
            made = StudioEdits.Find(c, place.Path) as JsonObject;
            if (made?["drawing"]?.ToJsonString() != place.Was) made = scenes.OfType<JsonObject>().SelectMany(s => (s["elements"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>()).FirstOrDefault(e => e["drawing"]?.ToJsonString() == place.Was);
        }
        if (made is null)
        {
            if (drawing is null) throw new InvalidOperationException(T("The drawing is not in the video any more."));
            if (place.Scene > scenes.Count || scenes[place.Scene - 1] is not JsonObject scene) throw new InvalidOperationException(T($"There is no scene {place.Scene} any more."));
            if (scene["elements"] is not JsonArray list) scene["elements"] = list = new JsonArray();
            if (list.Count >= Elements.Most) throw new InvalidOperationException(T($"The scene has {Elements.Most} elements already, which are the most it can have."));
            made = new JsonObject { ["type"] = "drawing", ["drawing"] = null };
            if (place.At is not null) made["at"] = place.At.DeepClone();
            list.Add(made);
        }
        if (drawing is not null) made["drawing"] = drawing;
        if (plays is not null)
        {
            var play = made["play"] as JsonObject;
            if (plays != "once") { if (play is null) made["play"] = play = new JsonObject(); play["play"] = plays; }
            else if (play is not null) { play.Remove("play"); if (play.Count == 0) made.Remove("play"); }
        }
        var elements = (JsonArray)made.Parent!;
        return $"scenes[{scenes.IndexOf(elements.Parent)}].elements[{elements.IndexOf(made)}]";
    }

    /// <summary>What was just drawn is selected once it is laid out, so that it can be moved, and opened again.</summary>
    private void SelectDrawn()
    {
        if (_toSelect is not { } path || !IsLaid || Tracks?.Items.FirstOrDefault(x => x.Track == StudioTrack.Elements && x.Path == path) is not { } item) return;
        _toSelect = null;
        Select(item);
    }

    // ------------------------------------------------------------------ nothing is lost

    private string? UnfinishedFile(DrawingPlace? place) => _doc?.Path is { } video && place is not null ? DrawingFiles.UnfinishedOf(video, place.Name) : null;

    /// <summary>What was on the board when ClickTrail ended last time, when there is something and it is wanted.</summary>
    private bool Unfinished(ref DrawnFilm film, string? file)
    {
        if (file is null || !File.Exists(file)) return false;
        var kept = DrawnFiles.Open(file, out _);
        if (kept?.Frames is not { Count: > 0 } frames) { ResilientIO.TryDelete(file); return false; }
        string when = File.GetLastWriteTime(file).ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        if (_s.Messages.AskYesNo(T(frames.Count, $"ClickTrail ended last time before this was put into the video: {frames.Count} drawing, {when}. Go on with it? No throws it away.", $"ClickTrail ended last time before this was put into the video: {frames.Count} drawings, {when}. Go on with it? No throws it away."))) { film = kept.Copy(); return true; }
        ResilientIO.TryDelete(file);
        return false;
    }

    /// <summary>Called about once a second: what is on the board is saved beside the video every few seconds, in case ClickTrail ends.</summary>
    private void KeepUnfinished()
    {
        if (Drawing is not { } board || !board.Board.IsChanged || UnfinishedFile(_drawnFor) is not { } file || !_drawnKeeping.IsCompleted) return;
        if (_s.Now() - _drawnKeptAt < TimeSpan.FromSeconds(5) || ReferenceEquals(_drawnKept, board.Board.Pages)) return;
        (_drawnKept, _drawnKeptAt) = (board.Board.Pages, _s.Now());
        var film = board.Board.Film();
        _drawnKeeping = Task.Run(() => { try { DrawnFiles.Save(file, film); } catch (Exception ex) when (Usual(ex)) { } });
    }

    private void ForgetUnfinished()
    {
        // The last save may still run; it takes a moment at most.
        _drawnKeeping.Wait(TimeSpan.FromSeconds(5));
        if (UnfinishedFile(_drawnFor) is not { } file || !File.Exists(file)) return;
        ResilientIO.TryDelete(file);
        // A folder that was only made for it goes too.
        try { if (Path.GetDirectoryName(file) is { } folder && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception ex) when (Usual(ex)) { }
    }

    /// <summary>The video is left while something is drawn: is it to go into the video first? False when the person wants to stay.</summary>
    private bool LeaveBoard()
    {
        if (Drawing is not { } board) return true;
        if (!board.IsChanged) { CloseBoard(); return true; }
        switch (_s.Messages.AskYesNoCancel(T("Put what you drew into the video?")))
        {
            case PromptResult.Yes: return EndBoard(true);
            case PromptResult.No: CloseBoard(); return true;
            default: return false;
        }
    }
}
