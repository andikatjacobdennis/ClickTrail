using System.Globalization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;

namespace ClickTrail.Core.Video;

/// <summary>Whose voice a video made from a recording has.</summary>
public enum VoiceChoice { Recorded, Computer, None }

/// <summary>What is made of a recording: everything here is written into the composition as plain settings, which the author can change.</summary>
public sealed record RecordingVideoOptions
{
    /// <summary>The size of the video ("Full HD", "4K UHD"); null for the usual one.</summary>
    public string? Resolution { get; init; }
    /// <summary>An upright video (1080 × 1920), whose picture follows the pointer.</summary>
    public bool Upright { get; init; }
    /// <summary>The recorded voice when there is one (else the computer's voice reads the steps), always the computer's voice, or none.</summary>
    public VoiceChoice Voice { get; init; } = VoiceChoice.Recorded;
    /// <summary>Zooms to what is pressed; null for none.</summary>
    public ZoomRules? Zooms { get; init; } = new();
    /// <summary>What is done with stretches in which nothing happens, and with typing.</summary>
    public QuietRules Quiet { get; init; } = new();
    /// <summary>The idle time before the first action and after the last is left out.</summary>
    public bool Trim { get; init; } = true;
    /// <summary>A title card at the start.</summary>
    public bool Titles { get; init; } = true;
    /// <summary>How the camera's picture is shown, when there is one.</summary>
    public WebcamLayout Camera { get; init; } = WebcamLayout.Bubble;
    /// <summary>What is hidden is blurred instead of covered.</summary>
    public bool Blur { get; init; }
    /// <summary>What is said in the recorded voice is written down as the scenes' text; null where this computer can.</summary>
    public bool? WriteDown { get; init; }
}

/// <summary>Makes a composition from a recording of the screen: a scene for each step (or for a few that lie near each other), with zooms, cuts, covers, words and chapters.</summary>
public static class RecordingVideo
{
    /// <summary>What a recording's screen video and tracks are, as a composition names them.</summary>
    /// <exception cref="InvalidDataException">There is no screen video, or it cannot be read.</exception>
    public static ScreenRecording Files(RecordingSession session, string folder)
    {
        string? Whole(string? file) => file is { Length: > 0 } && Path.GetFileName(file) == file && Path.Combine(folder, file) is var path && File.Exists(path) ? path : null;
        if (session.ScreenVideoFile is not { Length: > 0 }) throw new InvalidDataException("This recording has no screen video. Turn on \"Record the screen as a video\" before you record.");
        string clip = Whole(session.ScreenVideoFile) ?? throw new InvalidDataException("The screen video of this recording is no longer there.");
        if (Mp4Facts.Of(clip) is null) throw new InvalidDataException("The screen video of this recording cannot be read.");
        RecordedTrack? Track(TrackKind kind) => session.Tracks.FirstOrDefault(t => t.Kind == kind && Whole(t.File) is not null);
        RecordedSound? Sound(TrackKind kind) => Track(kind) is { } t ? new RecordedSound { File = Whole(t.File)!, Start = Math.Round(t.Start, 3) } : null;
        return new ScreenRecording
        {
            Clip = clip, Pointer = Whole(Track(TrackKind.Pointer)?.File), Microphone = Sound(TrackKind.Microphone), Computer = Sound(TrackKind.System), Program = Sound(TrackKind.App),
            Camera = Track(TrackKind.Camera) is { } camera ? new RecordedCamera { File = Whole(camera.File)!, Start = Math.Round(camera.Start, 3) } : null,
        };
    }

    /// <summary>True when the screen video has to be drawn to be saved: its pointer, its sounds or the camera were recorded apart from it.</summary>
    public static bool NeedsDrawing(RecordingSession session) => session.Tracks.Any(t => t.Kind != TrackKind.Screen);

    /// <summary>The recording as it is, with nothing added but what was recorded apart: the pointer, the sounds and the camera.</summary>
    public static VideoComposition Plain(RecordingSession session, string folder)
    {
        var recording = Files(session, folder);
        var facts = Mp4Facts.Of(recording.Clip)!;
        var c = new VideoComposition { Title = session.DisplayTitle, ScreenRecordings = new() { recording }, Pointer = new PointerStyle { Size = 1 } };
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.Fps) = (facts.Width / 2 * 2, facts.Height / 2 * 2, facts.Rate > 45 ? 60 : facts.Rate < 20 ? 15 : 30);
        if (recording.Camera is not null) c.Webcam = new WebcamLayer { Layout = WebcamLayout.Bubble };
        const double most = VideoComposition.MaxSceneSeconds - 10;
        for (double from = 0; from < facts.Seconds - 0.05; from += most)
            c.Scenes.Add(new Scene { Kind = SceneKind.Footage, Transition = TransitionKind.Cut, Footage = new FootageStretch { From = Math.Round(from, 3), To = Math.Round(Math.Min(facts.Seconds, from + most), 3) } });
        return c;
    }

    /// <summary>What the steps of a recording say about places to hide: password boxes that were pressed, and areas blacked out in their screenshots.</summary>
    /// <param name="blackened">Where a step's screenshot is black, in the screenshot's pixels; null when it cannot be read.</param>
    public static List<AskedPlace> AskedPlaces(RecordingSession session, string folder, Func<RecordedStep, IReadOnlyList<PixelRect>>? blackened = null)
    {
        var recording = Files(session, folder);
        var facts = Mp4Facts.Of(recording.Clip)!;
        var map = ScreenMap.Of(session, Footages.TrackOf(recording), facts.Width, facts.Height);
        var asked = new List<AskedPlace>();
        string secret = Privacy.SensitiveText.Describe(Privacy.SensitiveKind.PasswordField);
        foreach (var s in session.Steps)
        {
            double at = VideoTimeline.ToVideoTime(s.Elapsed.TotalSeconds, session.VideoPauses);
            // The password field may be another one than what was pressed: then it is one of the black areas.
            bool password = s.HiddenWhat?.Contains(secret, StringComparison.OrdinalIgnoreCase) == true && s.InspectionNote?.Contains(Text.TargetNamePolicy.PasswordNote, StringComparison.Ordinal) == true;
            bool window = s.HiddenWhat?.Contains(Recording.ScreenHiding.ProgramKind, StringComparison.Ordinal) == true;
            if (password && s.TargetBounds is { IsEmpty: false } box) asked.Add(new AskedPlace(at, map.OnClip(box), secret));
            if (s.RedactedAreas <= (password ? 1 : 0) || s.ScreenshotBounds is not { } shot || blackened is null) continue;
            foreach (var area in blackened(s))
            {
                var place = map.OnClip(new PixelRect(shot.X + area.X, shot.Y + area.Y, area.Width, area.Height));
                if (!asked.Any(a => a.At == at && a.Area.X <= place.X + 4 && a.Area.Y <= place.Y + 4 && a.Area.Right >= place.Right - 4 && a.Area.Bottom >= place.Bottom - 4)) asked.Add(new AskedPlace(at, place, "area hidden in the guide", window));
            }
        }
        return asked;
    }

    private sealed record Group(List<RecordedStep> Steps, double First, double Last);

    /// <summary>The composition. Its files are named where they are (see <see cref="FootageFiles.Gather"/> to bring them together).</summary>
    /// <param name="session">The recording.</param>
    /// <param name="folder">The folder its files are in.</param>
    /// <param name="seen">What was seen in the clip: without it, nothing is hidden and no idle time is found.</param>
    /// <param name="voiced">Where the recorded voice speaks, in seconds of the screen's video; null when there is none.</param>
    /// <param name="sentences">Its sentences, when they are known: scenes then begin and end between two of them.</param>
    public static VideoComposition From(RecordingSession session, string folder, RecordingVideoOptions? options = null, WatchedClip? seen = null, IReadOnlyList<(double Start, double End)>? voiced = null,
        IReadOnlyList<(double Start, double End)>? sentences = null)
    {
        var o = options ?? new();
        var recording = Files(session, folder);
        var facts = Mp4Facts.Of(recording.Clip)!;
        double length = facts.Seconds;
        bool speaks = o.Voice == VoiceChoice.Recorded && recording.Microphone is not null;
        if (!speaks) { recording.Microphone = null; (voiced, sentences) = (null, null); }
        var c = new VideoComposition { Title = session.DisplayTitle, Description = session.Summary, Language = session.Language, ScreenRecordings = new() { recording } };
        if (o.Resolution is { } size) c.Canvas.Resolution = size;
        if (o.Upright) (c.Canvas.Width, c.Canvas.Height) = (1080, 1920);
        c.Canvas.Fps = seen?.Rate > 45 ? 60 : 30;
        if (recording.Camera is not null && o.Camera != WebcamLayout.Off) c.Webcam = new WebcamLayer { Layout = o.Camera };

        double When(RecordedStep s) => Math.Clamp(VideoTimeline.ToVideoTime(s.Elapsed.TotalSeconds, session.VideoPauses), 0, length);
        var steps = session.Steps.Where(s => !s.ExcludeFromExport && !s.IsNote).OrderBy(s => s.Elapsed).ToList();
        var track = Footages.TrackOf(recording);
        var quiet = QuietFinder.Find(length, track, seen?.Changes, voiced, steps.Select(When), null, o.Quiet);
        var typing = quiet.Where(q => q.Kind == QuietKind.Typing).Select(q => new[] { q.From, q.To }).ToList();
        if (typing.Count > 0) recording.Typing = typing;
        // A pointer that rests on the text that is being typed is in its way.
        if (typing.Count > 0 && recording.Pointer is not null) c.Pointer = new PointerStyle { HideTyping = true };
        var idle = o.Quiet.Idle == QuietWay.Cut ? quiet.Where(q => q.Kind == QuietKind.Idle).ToList() : new();

        // Where it begins and ends: a little before the first thing that is done or said, and a little after the last.
        var acts = steps.Select(When).Concat(track?.Presses.Select(p => p.At) ?? Array.Empty<double>()).ToList();
        double start = 0, end = length;
        if (o.Trim && idle.FirstOrDefault(q => q.From <= 0.05) is { } before) start = Math.Max(0, before.To - 0.4);
        if (o.Trim && idle.LastOrDefault(q => q.To >= length - 0.15) is { } after && after.From + 1.2 < length) end = after.From + 1.2;

        // Steps that follow each other closely share a scene; when the computer reads them, each has its own as far as there is time.
        double near = speaks ? 4 : 1.2;
        var groups = new List<Group>();
        foreach (var s in steps.Where(s => When(s) >= start - 0.1 && When(s) <= end + 0.1))
        {
            double at = When(s);
            if (groups.Count > 0 && groups[^1] is var g && at - g.Last < near && at - g.First < 25) { g.Steps.Add(s); groups[^1] = g with { Last = at }; }
            else groups.Add(new Group(new() { s }, at, at));
        }
        var parts = new List<(double From, double To, Group? Of)>();
        double from = start;
        for (int i = 0; i < groups.Count; i++)
        {
            double to = end, next = end;
            if (i + 1 < groups.Count)
            {
                double gap = groups[i + 1].First - groups[i].Last;
                to = next = groups[i + 1].First - Math.Min(1.5, gap / 2);
                // Idle time between the two is left out: the first ends a little after it began, the second starts a little before it is over.
                if (idle.FirstOrDefault(q => q.To > groups[i].Last && q.From < groups[i + 1].First) is { } q && Math.Max(from + 0.5, q.From + o.Quiet.Room) is var stop && q.To - 0.4 - stop >= 0.8) (to, next) = (stop, Math.Min(q.To - 0.4, groups[i + 1].First - 0.2));
                else if ((Pause(sentences, to, groups[i].Last + 0.2, groups[i + 1].First - 0.2) ?? Pause(voiced, to, groups[i].Last + 0.2, groups[i + 1].First - 0.2)) is { } pause) to = next = pause;
            }
            if (to - from >= 0.4) parts.Add((from, to, groups[i]));
            from = next;
        }
        if (parts.Count == 0) parts.Add((start, end, null));
        parts = parts.SelectMany(p => Shorter(p)).ToList();

        var map = ScreenMap.Of(session, track, facts.Width, facts.Height);
        var all = Plan(recording, facts, c.Pointer);
        var presses = track is null ? steps.Where(s => s.Pointer is not null).Select(s => map.Press(s, When(s))).ToList() : null;
        double told = -100;
        double begun = 0;
        foreach (var (a, b, g) in parts)
        {
            var scene = new Scene { Kind = SceneKind.Footage, Footage = new FootageStretch { From = Math.Round(a, 2), To = Math.Round(b, 2) } };
            if (c.Scenes.Count > 0 && Math.Abs((c.Scenes[^1].Footage?.To ?? -1) - scene.Footage.From) < 0.002) scene.Transition = TransitionKind.Cut;
            Shape(scene, all, quiet, typing, o, Shaped(c, facts), presses, seen?.Changes);
            var said = (g?.Steps ?? new()).Select(VideoText.Narration).Where(t => t.Length > 0).ToList();
            if (!speaks && o.Voice != VoiceChoice.None && said.Count > 0) scene.Narration = string.Join(" ", said.Select(t => ".!?…".Contains(t[^1]) ? t : t + "."));
            if (g is not null && begun - told >= 10 && Text.StepText.Heading(g.Steps[0]) is { Length: > 0 } heading) { scene.Chapter = heading; told = begun; }
            scene.Overlays.AddRange(Keys(track, steps, When, a, b));
            scene.Overlays.AddRange(HiddenCovers.For(seen?.Hidden ?? Array.Empty<HiddenPlace>(), scene.Footage.From, scene.Footage.To.Value, o.Blur));
            c.Scenes.Add(scene);
            begun += b - a;
        }
        if (o.Titles && session.Title is { Length: > 0 })
        {
            c.Scenes[0].Chapter ??= session.DisplayTitle;
            c.Scenes.Insert(0, new Scene { Kind = SceneKind.Card, Role = "title", Title = session.DisplayTitle, Subtitle = session.Author, Seconds = 2.5, Narration = !speaks && o.Voice != VoiceChoice.None ? session.DisplayTitle.TrimEnd('.') + "." : null });
        }
        return c;
    }

    /// <summary>A scene may last ten minutes at most: a longer part becomes several that go on from each other.</summary>
    private static IEnumerable<(double, double, Group?)> Shorter((double From, double To, Group? Of) p)
    {
        const double most = VideoComposition.MaxSceneSeconds - 10;
        for (double from = p.From; from < p.To - 1e-6; from += most) yield return (from, Math.Min(p.To, from + most), from == p.From ? p.Of : null);
    }

    /// <summary>The middle of the pause in the voice nearest to a moment, between two others; null when it does not pause there.</summary>
    internal static double? Pause(IReadOnlyList<(double Start, double End)>? voiced, double near, double from, double to)
    {
        if (voiced is not { Count: > 0 }) return null;
        double? best = null;
        for (int i = 0; i <= voiced.Count; i++)
        {
            double a = Math.Max(from, i == 0 ? 0 : voiced[i - 1].End), b = Math.Min(to, i == voiced.Count ? double.MaxValue : voiced[i].Start);
            if (b - a < 0.25) continue;
            double at = Math.Clamp(near, a + 0.12, b - 0.12);
            if (best is null || Math.Abs(at - near) < Math.Abs(best.Value - near)) best = at;
        }
        return best;
    }

    /// <summary>A whole recording made ready: its pointer in the clip's pixels.</summary>
    internal static FootagePlan Plan(ScreenRecording recording, Mp4Facts facts, PointerStyle? style) =>
        new(new ShownFootage(recording, 0, facts.Seconds, 0), PointerStyle.Of(null, style), facts.Width, facts.Height);

    /// <summary>The width over the height of the part of the frame that a screen fills.</summary>
    internal static double Shaped(VideoComposition c, Mp4Facts facts)
    {
        var (w, h) = c.Size;
        double frame = w / (double)h, clip = facts.Width / (double)Math.Max(1, facts.Height);
        return frame < clip * 0.8 ? frame * 1.15 : clip;   // an upright frame shows a cut of the screen; others show all of it
    }

    /// <summary>Gives a footage scene the zooms, cuts and faster parts that suit the stretch it shows.</summary>
    internal static void Shape(Scene scene, FootagePlan all, IReadOnlyList<QuietStretch> quiet, IReadOnlyList<double[]> typing, RecordingVideoOptions o, double shape, IReadOnlyList<PointerPress>? presses = null, IReadOnlyList<PictureChange>? changes = null)
    {
        double from = scene.Footage!.From, to = scene.Footage.To ?? all.Shown.To;
        var (cuts, ups) = QuietFinder.Shorten(quiet, from, to, o.Quiet);
        scene.Cuts = cuts.Count > 0 ? cuts : null;
        scene.SpeedUps = ups;
        scene.Zooms = new();
        if (o.Zooms is not { } rules) return;
        var goals = FootageZooms.Opening(FootageZooms.Goals(all, typing, presses).Where(g => g.At >= from - 0.01 && g.At <= to + rules.Lead + rules.Ease), changes);
        double Seen(double t)
        {
            double less = 0;
            foreach (var cut in cuts) less += Math.Clamp(t - from - cut.Start, 0, cut.End - cut.Start);
            foreach (var up in ups) less += Math.Clamp(t - from - up.Start, 0, up.End - up.Start) * (1 - 1 / up.Rate);
            return t - less;
        }
        var zooms = FootageZooms.Slice(FootageZooms.Plan(goals, all.Width, all.Height, shape, rules, Seen), from, to);
        if (zooms.Count > 0) scene.Zooms = zooms;
    }

    /// <summary>The shortcuts pressed in a stretch, as key overlays: named keys and typed letters are not shown.</summary>
    private static IEnumerable<Overlay> Keys(PointerTrack? track, IReadOnlyList<RecordedStep> steps, Func<RecordedStep, double> when, double from, double to)
    {
        var told = steps.Where(s => s.Action == ActionKind.KeyPress && s.KeyChord is { Length: > 0 }).Select(s => (At: when(s), Text: s.KeyChord!, Does: ClickTrail.Core.Text.StepText.Does(s))).ToList();
        var pressed = track is { Keys.Count: > 0 } ? track.Keys.Select(k => (k.At, k.Text, told.FirstOrDefault(s => s.Text == k.Text && Math.Abs(s.At - k.At) < 1.5).Does)) : told;
        double last = -10;
        string? before = null;
        foreach (var (at, text, command) in pressed.Where(k => k.Item1 >= from && k.Item1 < to - 0.2 && Shortcut(k.Item2)).OrderBy(k => k.Item1))
        {
            if (text == before && at - last < 1.6) { last = at; continue; }
            (last, before) = (at, text);
            yield return new Overlay { Type = OverlayType.Keys, Text = text, Command = ClickTrail.Core.Text.ShortcutNames.Caption(command), Start = Math.Round(Math.Max(0, at - from - 0.1), 2), End = Math.Round(Math.Min(to - from, at - from + 1.8), 2) };
        }
    }

    private static bool Shortcut(string keys) =>
        keys.Contains('+') && !(keys.StartsWith("Shift+", StringComparison.OrdinalIgnoreCase) && keys.Length <= 7) || keys.Length is 2 or 3 && keys[0] == 'F' && char.IsDigit(keys[1]);

    // ------------------------------------------------------------------ a video that is brought in

    /// <summary>What is made of a video that already exists.</summary>
    public sealed record ImportOptions
    {
        /// <summary>The words said in it: plain text, or captions with times (.srt, .vtt). A line that starts with "# " names a chapter.</summary>
        public string? Text { get; init; }
        /// <summary>The pointer recorded with it, if there is one.</summary>
        public string? Pointer { get; init; }
        /// <summary>Whether its sound is a voice; null to find out from its pauses.</summary>
        public bool? Voice { get; init; }
        public string? Title { get; init; }
        /// <summary>No scene is shorter than this, and one ends at the first good place after <see cref="Usual"/> seconds.</summary>
        public double Least { get; init; } = 6;
        public double Usual { get; init; } = 25;
        /// <summary>What is said in it is written down as the scenes' text; null where this computer can.</summary>
        public bool? WriteDown { get; init; }
    }

    /// <summary>Whether a sound is somebody speaking, as far as its pauses tell: it comes and goes, and is there for a fair part of the time.</summary>
    public static bool SoundsSpoken(IReadOnlyList<(double Start, double End)> voiced, double seconds)
    {
        double heard = voiced.Sum(v => v.End - v.Start);
        return voiced.Count >= Math.Max(2, seconds / 30) && heard >= 0.12 * seconds && heard <= 0.96 * seconds && voiced.Average(v => v.End - v.Start) is >= 0.25 and < 25;
    }

    /// <summary>
    /// A composition from a video that already exists: scenes where the picture changes or the voice pauses, chapters, its own sound, and captions from
    /// the text the author gives.
    /// </summary>
    /// <param name="heard">The words that are said in it, when they are known: scenes then begin and end between two sentences, and the author's text is where it is said.</param>
    public static VideoComposition Import(string clip, ImportOptions? options, WatchedClip? seen, IReadOnlyList<(double Start, double End)>? voiced, IReadOnlyList<TimedWord>? heard = null)
    {
        var o = options ?? new();
        var facts = Mp4Facts.Of(clip) ?? throw new InvalidDataException($"{Path.GetFileName(clip)} cannot be read: it must be an MP4 video.");
        double length = facts.Seconds;
        bool spoken = facts.Sound && Spoken(o, voiced, length);
        var recording = new ScreenRecording { Clip = clip, Pointer = o.Pointer };
        if (facts.Sound) { if (spoken) recording.Microphone = new RecordedSound { File = clip }; else recording.Computer = new RecordedSound { File = clip }; }
        var c = new VideoComposition { Title = o.Title ?? Path.GetFileNameWithoutExtension(clip), ScreenRecordings = new() { recording } };
        double shape = facts.Width / (double)Math.Max(1, facts.Height);
        if (shape < 0.8) (c.Canvas.Width, c.Canvas.Height) = (1080, 1920);
        else if (shape < 1.2) (c.Canvas.Width, c.Canvas.Height) = (1080, 1080);
        c.Canvas.Fps = seen?.Rate > 45 ? 60 : 30;
        if (!spoken) (voiced, heard) = (null, null);
        // Where the voice pauses, and where a sentence is over too when that is known.
        var pauses = voiced;
        if (voiced is not null && heard is { Count: > 0 }) voiced = SpokenWords.BySentence(voiced, heard);

        // Good places to part it: a new picture, a pause in the voice, best of all both at once.
        var places = new List<(double At, double Worth, bool New)>();
        double before = -10;
        foreach (var change in PictureChange.Together(seen?.Changes))
        {
            if (change.Share < 0.3) continue;
            if (change.At - before > 1.5) places.Add((change.At, change.Share, true));
            before = change.At;
        }
        if (voiced is not null)
        {
            // The voice is not parted in the middle of a sentence: a new picture near a pause takes the pause.
            places = places.Select(p => (Pause(voiced, p.At, p.At - 1.5, p.At + 1.5) ?? Pause(pauses, p.At, p.At - 1.5, p.At + 1.5)) is { } at ? (at, p.Worth, true) : (p.At, p.Worth * 0.5, true)).ToList();
            for (int i = 1; i < voiced.Count; i++)
                if (voiced[i].Start - voiced[i - 1].End is >= 0.6 and var gap && (voiced[i].Start + voiced[i - 1].End) / 2 is var at && !places.Any(p => Math.Abs(p.At - at) < 1.5)) places.Add((at, Math.Min(0.6, gap * 0.35), false));
        }
        // A chapter that the author names begins a scene of its own, in the pause before its first word.
        var (words, titles) = Told(o.Text, length, pauses, heard);
        var chaptersAt = new List<double> { 0 };
        foreach (var (at, _) in titles.OrderBy(t => t.At))
        {
            double begins = Math.Round(Before(at), 2);
            if (begins - chaptersAt[^1] >= 1 && length - begins >= 1) chaptersAt.Add(begins);
        }
        var parts = new List<(double From, bool New)>();
        foreach (var (from, to) in chaptersAt.Zip(chaptersAt.Skip(1).Append(length)))
        {
            parts.Add((from, true));
            foreach (var (at, worth, fresh) in places.Where(p => p.At > from && p.At < to).OrderBy(p => p.At))
            {
                double since = at - parts[^1].From;
                if (since < o.Least || to - at < Math.Min(3, o.Least)) continue;
                if (worth >= 0.45 || since >= o.Usual) parts.Add((Math.Round(at, 2), fresh && worth >= 0.45));
            }
        }

        // Where the scene of a chapter begins: at a new picture in the pause before its words, or in the middle of that pause.
        double Before(double at)
        {
            if (pauses is null) return at;
            int next = Enumerable.Range(0, pauses.Count).Where(i => Math.Abs(pauses[i].Start - 0.3 - at) < 1 && pauses[i].Start - (i > 0 ? pauses[i - 1].End : 0) >= 0.25)
                .OrderBy(i => Math.Abs(pauses[i].Start - 0.3 - at)).FirstOrDefault(-1);
            if (next < 0) return at;
            double from = next > 0 ? pauses[next - 1].End : 0, to = pauses[next].Start;
            return places.Where(p => p.New && p.At > from && p.At < to).OrderByDescending(p => p.Worth).Select(p => p.At).FirstOrDefault((from + to) / 2);
        }

        const double most = VideoComposition.MaxSceneSeconds - 10;
        for (int i = 0; i < parts.Count; i++) if ((i + 1 < parts.Count ? parts[i + 1].From : length) - parts[i].From > most) parts.Insert(i + 1, (parts[i].From + most, false));

        int chapters = 0;
        double named = -100;
        for (int i = 0; i < parts.Count; i++)
        {
            double from = parts[i].From, to = i + 1 < parts.Count ? parts[i + 1].From : Math.Round(length, 3);
            var scene = new Scene { Kind = SceneKind.Footage, Footage = new FootageStretch { From = from, To = to }, Transition = i == 0 ? TransitionKind.Fade : TransitionKind.Cut };
            var said = words.Where(w => (w.Start + w.End) / 2 is var middle && middle >= from && middle < to).ToList();
            if (said.Count > 0) scene.Narration = string.Join(" ", said.Select(w => w.Text));
            string? title = titles.Where(t => t.At >= from - 0.5 && t.At < to - 0.5).Select(t => t.Title).FirstOrDefault();
            if (title is not null) { scene.Chapter = title; named = from; }
            else if (titles.Count == 0 && parts[i].New && from - named >= 30) { scene.Chapter = i == 0 ? c.Title : "Part " + (++chapters + 1).ToString(CultureInfo.InvariantCulture); named = from; }
            c.Scenes.Add(scene);
        }
        return c;
    }

    /// <summary>Whether the sound of a video that is brought in is a voice: as the author says, or as its pauses tell.</summary>
    public static bool Spoken(ImportOptions o, IReadOnlyList<(double Start, double End)>? voiced, double seconds) =>
        o.Voice ?? (o.Text is { Length: > 0 } || voiced is not null && SoundsSpoken(voiced, seconds));

    /// <summary>The author's text put to time: whole sentences where they were heard or between the pauses of the voice, or as captions say; and the chapters it names.</summary>
    private static (List<TimedWord> Words, List<(double At, string Title)> Titles) Told(string? text, double length, IReadOnlyList<(double Start, double End)>? voiced, IReadOnlyList<TimedWord>? heard)
    {
        var titles = new List<(double, string)>();
        if (string.IsNullOrWhiteSpace(text)) return (new(), titles);
        if (text.Contains("-->", StringComparison.Ordinal))
        {
            var cues = Mp4Captions.ParseSrt(text.Replace("WEBVTT", "", StringComparison.Ordinal).Trim());
            return (cues.Select(q => new TimedWord(q.Text.Replace('\n', ' ').Trim(), q.Start, q.End)).ToList(), titles);
        }
        var marks = new List<(int Before, string Title)>();
        var body = new System.Text.StringBuilder();
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal)) marks.Add((SpeechTiming.Words(body.ToString(), 1).Count, line[2..].Trim()));
            else body.Append(line.Trim()).Append(' ');
        }
        var words = SpokenWords.At(body.ToString().Trim(), length, voiced, heard ?? Array.Empty<TimedWord>());
        foreach (var (count, title) in marks) if (title.Length > 0) titles.Add((count == 0 ? 0 : count < words.Count ? Math.Max(0, words[count].Start - 0.3) : length, title));
        // Whole sentences: each is said where most of it is.
        var sentences = new List<TimedWord>();
        var now = new List<TimedWord>();
        void Close() { if (now.Count > 0) sentences.Add(new TimedWord(string.Join(" ", now.Select(w => w.Text)), now[0].Start, now[^1].End)); now.Clear(); }
        foreach (var w in words) { now.Add(w); if (w.Text.TrimEnd('"', '”', '’', ')') is { Length: > 0 } bare && ".!?…".Contains(bare[^1])) Close(); }
        Close();
        return (sentences, titles);
    }
}

/// <summary>Where the places of steps, given in the pixels of the whole desktop, are in a recording's clip.</summary>
internal sealed class ScreenMap
{
    private readonly double _left, _top, _width, _height;
    private readonly (double X, double Y, double Width, double Height) _area;

    private ScreenMap(double left, double top, double width, double height, int clipWidth, int clipHeight)
    {
        (_left, _top, _width, _height) = (left, top, width, height);
        _area = VideoPlan.Letterbox((int)Math.Round(width), (int)Math.Round(height), clipWidth, clipHeight);
    }

    /// <param name="track">The pointer recorded with the clip: its presses tell where the recorded area lies on the desktop.</param>
    public static ScreenMap Of(RecordingSession session, PointerTrack? track, int clipWidth, int clipHeight)
    {
        if (track is { Width: > 0, Height: > 0 })
        {
            var off = new List<(double X, double Y)>();
            foreach (var s in session.Steps)
            {
                if (s.Pointer is not { } p) continue;
                double at = VideoTimeline.ToVideoTime(s.Elapsed.TotalSeconds, session.VideoPauses);
                if (track.Presses.OrderBy(x => Math.Abs(x.At - at)).FirstOrDefault() is { } press && Math.Abs(press.At - at) < 0.6) off.Add((p.X - press.X, p.Y - press.Y));
            }
            double Middle(IEnumerable<double> all) => all.OrderBy(v => v).ToList() is { Count: > 0 } sorted ? sorted[sorted.Count / 2] : 0;
            return new ScreenMap(Middle(off.Select(v => v.X)), Middle(off.Select(v => v.Y)), track.Width, track.Height, clipWidth, clipHeight);
        }
        double shape = clipWidth / (double)Math.Max(1, clipHeight);
        var shot = session.Steps.Select(s => s.ScreenshotBounds).OfType<PixelRect>().Where(b => b.Height > 0 && Math.Abs(b.Width / (double)b.Height - shape) < 0.02 * shape && b.Width >= clipWidth * 0.98)
            .GroupBy(b => b).OrderByDescending(g => g.Count()).Select(g => (PixelRect?)g.Key).FirstOrDefault();
        return shot is { } b ? new ScreenMap(b.X, b.Y, b.Width, b.Height, clipWidth, clipHeight) : new ScreenMap(0, 0, clipWidth, clipHeight, clipWidth, clipHeight);
    }

    private double Scale => _area.Width / _width;

    public PixelRect OnClip(PixelRect r)
    {
        double x = _area.X + (r.X - _left) * Scale, y = _area.Y + (r.Y - _top) * Scale;
        return new PixelRect((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Ceiling(r.Width * Scale), (int)Math.Ceiling(r.Height * Scale));
    }

    /// <summary>A step as a press, in the clip's pixels.</summary>
    public PointerPress Press(RecordedStep s, double at)
    {
        var p = OnClip(new PixelRect(s.Pointer!.Value.X, s.Pointer.Value.Y, 1, 1));
        double[]? bounds = s.TargetBounds is { IsEmpty: false } b && OnClip(b) is var r ? new double[] { r.X, r.Y, r.Width, r.Height } : null;
        return new PointerPress { At = at, X = p.X, Y = p.Y, Bounds = bounds, Name = s.TargetName };
    }
}

/// <summary>Brings the files of a composition together beside it.</summary>
public static class FootageFiles
{
    /// <summary>
    /// Copies the files a composition names into a folder of its own beside the file it is saved as ("Name files"), and makes it name the copies. Files that are
    /// already beside it stay where they are. Returns the folder's name, how many were copied and how large they are.
    /// </summary>
    public static (string? Folder, int Files, long Bytes) Gather(VideoComposition c, string output, CancellationToken ct = default)
    {
        string home = Path.GetDirectoryName(Path.GetFullPath(output))!, name = Path.GetFileNameWithoutExtension(output) + " files", folder = Path.Combine(home, name);
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        int files = 0;
        foreach (var f in CompositionFiles.Of(c))
        {
            ct.ThrowIfCancellationRequested();
            if (!f.Exists || f.Kind is NamedFileKind.Folder or NamedFileKind.Repository) continue;
            string from = Path.GetFullPath(f.Path);
            if (!copies.TryGetValue(from, out var to))
            {
                if (from.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) to = Path.GetRelativePath(home, from).Replace('\\', '/');
                else
                {
                    string stem = Path.GetFileNameWithoutExtension(from), own = stem + Path.GetExtension(from);
                    for (int k = 2; !taken.Add(own); k++) own = $"{stem} ({k}){Path.GetExtension(from)}";
                    Directory.CreateDirectory(folder);
                    var source = new FileInfo(from);
                    // One of that name that is there already is kept, unless it is this very file from an earlier time.
                    bool Same(string path) => new FileInfo(path) is var old && old.Length == source.Length && old.LastWriteTimeUtc == source.LastWriteTimeUtc;
                    for (int k = 2; File.Exists(Path.Combine(folder, own)) && !Same(Path.Combine(folder, own)); k++) own = $"{stem} ({k}){Path.GetExtension(from)}";
                    var target = Path.Combine(folder, own);
                    try { File.Copy(from, target, overwrite: true); }
                    catch (IOException) when (!ct.IsCancellationRequested) { try { File.Delete(target); } catch (IOException) { } throw; }
                    bytes += new FileInfo(target).Length;
                    files++;
                    to = name + "/" + own;
                }
                copies[from] = to;
            }
            f.Set(to);
        }
        return (files > 0 ? name : null, files, bytes);
    }

    /// <summary>A composition as an author would write it: what is as usual is left out.</summary>
    public static string Written(VideoComposition c)
    {
        var all = (System.Text.Json.Nodes.JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(c, VideoComposition.Json)!;
        void Short(System.Text.Json.Nodes.JsonNode? node, object usual, params string[] keep)
        {
            if (node is not System.Text.Json.Nodes.JsonObject o) return;
            var d = System.Text.Json.JsonSerializer.SerializeToNode(usual, VideoComposition.Json)!.AsObject();
            foreach (var (name, value) in o.ToList())
                if (!keep.Contains(name) && (value is System.Text.Json.Nodes.JsonArray { Count: 0 } || System.Text.Json.Nodes.JsonNode.DeepEquals(value, d[name]))) o.Remove(name);
        }
        void Each(System.Text.Json.Nodes.JsonNode? list, object usual, params string[] keep) { if (list is System.Text.Json.Nodes.JsonArray items) foreach (var item in items) Short(item, usual, keep); }
        Short(all["canvas"], new CanvasLayer());
        Short(all["voice"], new VoiceLayer());
        Short(all["brand"], new BrandLayer());
        foreach (var name in new[] { "canvas", "voice", "brand" }) if (all[name] is System.Text.Json.Nodes.JsonObject { Count: 0 }) all.Remove(name);
        Short(all, new VideoComposition(), "schema", "scenes", "canvas", "voice", "brand");
        foreach (var s in (System.Text.Json.Nodes.JsonArray)all["scenes"]!)
        {
            Short(s!["footage"], new FootageStretch(), "from");
            Each(s["overlays"], new Overlay(), "type", "start");
            Each(s["zooms"], new Zoom(), "start");
            Each(s["speedUps"], new SpeedUp(), "start", "end", "rate");
            Each(s["wordTimes"], new WordTime(), "word", "at");
            // What it shows comes before how it is shown.
            var o = (System.Text.Json.Nodes.JsonObject)s;
            Short(o, new Scene(), "kind", "footage");
            foreach (var name in new[] { "overlays" }) if (o[name] is { } last) { o.Remove(name); o[name] = last; }
        }
        var text = all.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // A few numbers that belong together stand on one line.
        return System.Text.RegularExpressions.Regex.Replace(text, @"\[\r?\n\s*(-?[\d.]+(?:,\r?\n\s*-?[\d.]+)*)\r?\n\s*\]", m => "[" + System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"\s+", " ") + "]");
    }

    /// <summary>A size in words: "312 MB".</summary>
    public static string Size(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
        : bytes >= 1L << 20 ? Math.Round(bytes / (double)(1L << 20)).ToString(CultureInfo.InvariantCulture) + " MB" : Math.Max(1, bytes >> 10).ToString(CultureInfo.InvariantCulture) + " KB";
}
