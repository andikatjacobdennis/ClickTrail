using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The camera's picture on a recorded screen: in a corner, beside the screen or over the whole frame, and what is done with its background.</summary>
public sealed partial class CompositionRenderer
{
    private readonly Dictionary<int, (WebcamLayer Layer, WebcamPlan Plan)?> _webcams = new();

    /// <summary>What of the frame a camera's picture may use: clear of the parts video sites cover and of the captions' strip.</summary>
    private ViewRect WebcamRoom
    {
        get
        {
            double top = SafeTop, bottom = SafeBottom;
            if (C.Canvas.Captions && !CaptionsFloat)
            {
                if (CaptionsAllOnTop) top = CaptionTopY + (Shape == VideoShape.Wide ? 114 * U : CaptionRoom - 26 * U);
                else bottom -= Shape == VideoShape.Wide ? 140 * U : CaptionRoom;
            }
            return new ViewRect(0, top, SafeRight, bottom - top);
        }
    }

    /// <summary>The camera's picture in a scene: its settings and where it goes; null when the scene shows none.</summary>
    private (WebcamLayer Layer, WebcamPlan Plan)? WebcamOf(int index)
    {
        if (index < 0 || index >= C.Scenes.Count) return null;
        if (_webcams.TryGetValue(index, out var known)) return known;
        var s = C.Scenes[index];
        if (_timeline.Footage(index) is not { } film || film.Shown.Recording.Camera is not { File.Length: > 0 } camera || WebcamLayer.Of(s.Webcam, C.Webcam) is not { } layer) return _webcams[index] = null;
        // It goes on from where it was in the scene before, when that shows the same camera.
        var last = index > 0 && _timeline.Footage(index - 1)?.Shown.Recording.Camera?.File == camera.File ? WebcamOf(index - 1) : null;
        WebcamState? before = last?.Plan.State(_timeline.Lengths[index - 1]);
        double length = _timeline.Lengths[index];
        var clock = _timeline.Clocks[index];
        var (screenBox, scaleOf) = (new Dictionary<int, IReadOnlyList<ViewRect>>(), 0.0);
        IReadOnlyList<ViewRect> Busy(double seen)
        {
            int key = (int)Math.Round(seen * 20);
            if (screenBox.TryGetValue(key, out var made)) return made;
            double local = _timeline.ActionTime(index, seen), now = film.RecordingAt(local);
            // The screen as it is when nothing stands beside it: a corner is only used then.
            var screen = ScreenRect(film.Width, film.Height, ContentArea(), recorded: true);
            double? shape = CutShape(film.Width, film.Height, ContentArea()) is null ? null : screen.Width / screen.Height;
            var view = _timeline.Camera(index, local, film.Width, film.Height, null, shape);
            scaleOf = screen.Width / view.Width;
            ViewRect On(double x, double y, double w, double h, double room) => new(screen.X + (x - view.X) * scaleOf - room, screen.Y + (y - view.Y) * scaleOf - room, w * scaleOf + room * 2, h * scaleOf + room * 2);
            var places = new List<ViewRect>();
            if (film.At(local) is { } at && film.ShownAt(local) > 0.3) places.Add(On(at.X, at.Y, 0, 0, 34 * U));
            foreach (var p in film.Presses)
            {
                if (now < p.At - 0.5 || now > (p.Until ?? p.At) + 1) continue;
                var (px, py) = film.OnClip(p.X, p.Y);
                places.Add(On(px, py, 0, 0, 40 * U));
                // What was pressed, when it is a thing and not a whole pane.
                if (film.BoundsOf(p) is { } b && b.Width < film.Width * 0.3 && b.Height < film.Height * 0.2) places.Add(On(b.X, b.Y, b.Width, b.Height, 6 * U));
            }
            return screenBox[key] = places;
        }
        var room = WebcamRoom;
        // Corners that are taken for good: the chapter's sign, and a presenter.
        var taken = new List<Corner>();
        if (C.Canvas.ShowsSign && Shape == VideoShape.Wide) taken.Add(Corner.TopLeft);
        if (C.Presenter is { } standing) taken.Add(PresenterCorner(standing));
        // A presenter in the camera's usual corner: the camera's picture goes to the other side, unless its own corner is named.
        if (layer.Corner is null && taken.Contains(Corner.BottomRight)) layer.Corner = Corner.BottomLeft;
        // In a corner with a name or a logo it stands above them, with its shadow, or under them at the top: they keep their place.
        ViewRect RoomFor(WebcamState st)
        {
            // One at the side of a wide frame stands at the middle of its height.
            if (!BrandIn(st.Corner).Any() || st.Layout == WebcamLayout.Side && _width >= _height) return room;
            double top = room.Y, bottom = room.Y + room.Height, margin = Math.Min(_width, _height) * WebcamPlan.Margin;
            foreach (var there in BrandIn(st.Corner))
                if (st.Corner is Corner.TopLeft or Corner.TopRight) top = Math.Max(top, there.Bottom + 10 * U - margin);
                else bottom = Math.Min(bottom, there.Top - 20 * U + margin);
            return new(room.X, top, room.Width, bottom - top);
        }
        var plan = new WebcamPlan(layer, length, st => WebcamPlan.Box(st, _width, _height, RoomFor(st)), film.Track is null ? null : Busy, before, s.Webcam?.Corner is not null || s.Webcam?.Layout is not null, taken,
            layer.Moves?.Select(m => clock?.Seen(m.At) ?? m.At).ToList(), last?.Plan.Going(_timeline.Lengths[index - 1]));
        return _webcams[index] = (layer, plan);
    }

    /// <summary>Times (seconds of the scene) at which the camera's picture covers the pointer or what is pressed; empty when it never does.</summary>
    internal IReadOnlyList<double> WebcamCovers(int index) => WebcamOf(index)?.Plan.Covers ?? Array.Empty<double>();

    private ViewRect WholeFrame => new(0, 0, _width, _height);

    /// <summary>The room for a scene's screen: all of it, or less while the camera's picture stands beside it.</summary>
    private Rect RoomBeside(int index, double seen)
    {
        var area = ContentArea();
        if (WebcamOf(index) is not { } w || w.Plan.At(seen).Screen is var r && r == WholeFrame) return area;
        return new Rect(r.X + area.X / _width * r.Width, r.Y + area.Y / _height * r.Height, area.Width / _width * r.Width, area.Height / _height * r.Height);
    }

    /// <summary>Whether a scene's screen is always in its usual place, so that its shadow can be made once.</summary>
    private bool ScreenStays(int index) => WebcamOf(index) is not { } w || w.Plan.Changes.Select(c => c.To).Append(w.Plan.First).All(s => s.Layout != WebcamLayout.Side);

    /// <summary>Draws the camera's picture where it is at this moment.</summary>
    private void DrawWebcam(DrawingContext dc, int index, FootagePlan film, double local, double seen)
    {
        if (WebcamOf(index) is not { } w || film.Shown.Recording.Camera is not { } camera) return;
        var now = w.Plan.At(seen);
        if (now.Show <= 0.004 || now.Box.Width < 4 || Clips.Facts(camera.File) is not { } facts) return;
        double at = film.RecordingAt(local) - camera.Start;
        if (at < 0 || facts.Seconds > 0 && at > facts.Seconds + 0.5) return;
        int number = (int)Math.Floor(Math.Max(0, at) * facts.Rate + 1e-6);
        var box = new Rect(now.Box.X, now.Box.Y, now.Box.Width, now.Box.Height);
        double shape = facts.Width / (double)Math.Max(1, facts.Height);
        int wide = (int)Math.Clamp(Math.Ceiling(Math.Max(WidestWebcam(camera), 1) / 64) * 64, 64, Math.Max(64, Math.Min(facts.Width, 1920)));
        var background = w.Layer.Background ?? WebcamBackground.Keep;
        if (background != WebcamBackground.Keep && RoomName(camera) is null) background = WebcamBackground.Keep;
        if (CameraPicture(camera, number, wide, background, w.Layer.Mirror == true) is not { } picture) return;

        double k = Math.Max(box.Width / shape, box.Height), pw = k * shape, ph = k;
        // The head is in the upper part of the picture: a square cut keeps more of the top than of the bottom.
        var shown = new Rect(box.X + (box.Width - pw) / 2, box.Y + (box.Height - ph) * 0.35, pw, ph);
        double radius = now.Round * Math.Min(box.Width, box.Height) / 2;
        dc.PushOpacity(now.Show);
        bool cutOut = background == WebcamBackground.Remove && now.Frameless < 1;
        if (!cutOut && w.Layer.Shadow != false && now.Frameless < 1)
        {
            for (int i = 4; i >= 1; i--)
            {
                var shade = box;
                shade.Offset(0, 5 * U);
                shade.Inflate(i * 3.5 * U, i * 3.5 * U);
                dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb((byte)(22 * (1 - now.Frameless)), 0, 0, 0))), null, shade, radius + i * 3.5 * U, radius + i * 3.5 * U);
            }
        }
        dc.PushClip(cutOut ? new RectangleGeometry(new Rect(box.X, box.Y, box.Width, box.Height)) : new RectangleGeometry(box, radius, radius));
        dc.DrawImage(picture, shown);
        dc.Pop();
        if (!cutOut && now.Frameless < 1 && !string.Equals(w.Layer.Border, "none", StringComparison.OrdinalIgnoreCase))
        {
            dc.PushOpacity(1 - now.Frameless);
            dc.DrawRoundedRectangle(null, new Pen(Frozen(new SolidColorBrush(ColourOf(w.Layer.Border, Colors.White))), 5 * U), box, radius, radius);
            dc.Pop();
        }
        dc.Pop();
    }

    private readonly Dictionary<string, double> _webcamWidths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The widest a camera's whole picture is shown in the video: it is read at that size in all its scenes, so that it looks the same in them.</summary>
    private double WidestWebcam(RecordedCamera camera)
    {
        if (_webcamWidths.TryGetValue(camera.File, out double known)) return known;
        double widest = 0;
        if (Clips.Facts(camera.File) is { } facts)
            for (int i = 0; i < C.Scenes.Count; i++)
            {
                if (_timeline.Footage(i)?.Shown.Recording.Camera?.File != camera.File || WebcamOf(i) is not { } w) continue;
                foreach (var state in w.Plan.Changes.Select(c => c.To).Append(w.Plan.First))
                    if (WebcamPlan.Box(state, _width, _height, WebcamRoom).Box is { Width: > 0 } b) widest = Math.Max(widest, Math.Max(b.Width, b.Height * facts.Width / Math.Max(1, facts.Height)));
            }
        return _webcamWidths[camera.File] = widest;
    }

    /// <summary>What the picture of the empty room is known by; null when the recording has none.</summary>
    private static string? RoomName(RecordedCamera camera) => camera.Room is { Length: > 0 } still ? FileName(still)
        : camera.RoomAt is { Length: 2 } at ? string.Create(CultureInfo.InvariantCulture, $"{FileName(camera.File)}|{at[0]:R}|{at[1]:R}") : null;

    private readonly List<(string Name, BitmapSource Picture)> _cameraShown = new();
    private readonly Dictionary<string, WebcamMatte?> _mattes = new(StringComparer.Ordinal);

    /// <summary>A picture of the camera with its background kept, blurred or taken out.</summary>
    private BitmapSource? CameraPicture(RecordedCamera camera, int number, int width, WebcamBackground background, bool mirror)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"webcam|{FileName(camera.File)}|{width}|{number}|{background}|{(background == WebcamBackground.Keep ? "" : RoomName(camera))}|{mirror}");
        if (_describing)
        {
            _standIn = true;
            return PictureFingerprint.StandIn(name);
        }
        int known = _cameraShown.FindIndex(c => c.Name == name);
        if (known >= 0) return _cameraShown[known].Picture;
        if (Clips.Get(camera.File, number, width) is not { } picture) return null;
        if (background != WebcamBackground.Keep && MatteFor(camera, width, picture.PixelWidth, picture.PixelHeight) is { } matte)
        {
            // The person's outline is worked out from this picture and the two before and after it, so that it does not flicker.
            var near = new List<(byte[] Pixels, double Weight)>();
            foreach (var (step, weight) in new[] { (-2, 1.0), (-1, 2.0), (0, 3.0), (1, 2.0), (2, 1.0) })
                if (number + step >= 0 && Clips.Get(camera.File, number + step, width) is { } other) near.Add((step == 0 ? Bytes(picture) : Bytes(other), weight));
            var now = Bytes(picture);
            var made = matte.Apply(now, near, background);
            picture = BitmapSource.Create(picture.PixelWidth, picture.PixelHeight, 96, 96, background == WebcamBackground.Remove ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, made, picture.PixelWidth * 4);
            picture.Freeze();
        }
        if (mirror)
        {
            picture = new WriteableBitmap(new TransformedBitmap(picture, new ScaleTransform(-1, 1)));
            picture.Freeze();
        }
        _cameraShown.Insert(0, (name, picture = PictureFingerprint.Named(picture, name)));
        if (_cameraShown.Count > 3) _cameraShown.RemoveAt(3);
        return picture;
    }

    private static byte[] Bytes(BitmapSource picture)
    {
        var straight = picture.Format == PixelFormats.Bgr32 || picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        var pixels = new byte[straight.PixelWidth * straight.PixelHeight * 4];
        straight.CopyPixels(pixels, straight.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>What tells a person from the empty room in this camera's pictures; null when there is no picture of the room.</summary>
    private WebcamMatte? MatteFor(RecordedCamera camera, int width, int w, int h)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"{RoomName(camera)}|{w}|{h}");
        if (_mattes.TryGetValue(name, out var known)) return known;
        WebcamMatte? made = null;
        if (camera.Room is { Length: > 0 } still)
        {
            if (Image(still) is { } picture && File.Exists(still))
            {
                var sized = new TransformedBitmap(new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0), new ScaleTransform(w / (double)picture.PixelWidth, h / (double)picture.PixelHeight));
                made = new WebcamMatte(Bytes(sized), sized.PixelWidth, sized.PixelHeight);
                if (sized.PixelWidth != w || sized.PixelHeight != h) made = null;
            }
        }
        else if (camera.RoomAt is { Length: 2 } at && Clips.Facts(camera.File) is { } facts)
        {
            // The mean of up to twelve pictures of the empty room has less noise than one.
            var many = new List<byte[]>();
            int first = (int)(at[0] * facts.Rate), last = Math.Max(first, (int)(at[1] * facts.Rate) - 1), count = Math.Min(12, last - first + 1);
            for (int i = 0; i < count; i++) if (Clips.Get(camera.File, first + (count == 1 ? 0 : (last - first) * i / (count - 1)), width) is { } p) many.Add(Bytes(p));
            if (many.Count > 0) made = new WebcamMatte(WebcamMatte.Mean(many), w, h);
        }
        return _mattes[name] = made;
    }
}
