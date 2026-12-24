using System.IO;
using System.Text.Json.Nodes;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What is worked out from a recording: what is hidden, zooms, cuts and faster parts, a whole video, a part put in anew, and a video brought in.</summary>
[Collection("Made screen")]
public class FootageWorkTests : IDisposable
{
    private readonly MadeFiles _files;
    private readonly string _made;
    private readonly TempDir _dir = new();
    public FootageWorkTests(MadeFiles made) => (_files, _made) = (made, made.Folder);
    public void Dispose() => _dir.Dispose();

    private string At(string name) => Path.Combine(_dir.Path, name);
    private static FootageStudio Studio(ClickTrail.Core.Privacy.ITextRecognizer? reader = null) => new(new VideoWriter(new ToneNarrator())) { Reader = reader };

    private static (bool Ok, string Text) Do(VideoTools tools, string command, params string[] args) { var said = tools.Run(command, args); return (said.Code == 0, said.Text); }

    // ------------------------------------------------------------------ what is hidden

    [Fact]
    public async Task Secrets_are_covered_in_every_frame_also_while_the_list_scrolls_and_the_window_is_dimmed()
    {
        var reader = new MadeReader();
        var seen = await ClipWatcher.WatchAsync(Path.Combine(_made, "screen.mp4"), new WatchWish { Hide = true, Reader = reader }, null, default);
        Assert.Equal(2, seen.Hidden.Count);
        Assert.Contains(seen.Hidden, h => h.What == "e-mail address");
        Assert.Contains(seen.Hidden, h => h.What.Contains("password"));
        Assert.Empty(seen.Unread);
        Assert.True(reader.Reads < 40, $"{reader.Reads} times the text was read");
        // Not much more than the words themselves is covered.
        foreach (var (hidden, line) in new[] { (seen.Hidden.Single(h => h.What == "e-mail address"), 3), (seen.Hidden.Single(h => h.What.Contains("password")), 8) })
        {
            double wide = MadeScreen.Word(MadeScreen.Lines[line], 1).Width;
            Assert.InRange(hidden.Width, wide + 4, wide + 40);
            Assert.InRange(hidden.Height, 20, 46);
        }

        var c = FootageTests.Bare(new ScreenRecording { Clip = Path.Combine(_made, "screen.mp4") }, FootageTests.Shot(0, 16));
        c.Scenes[0].Overlays.AddRange(HiddenCovers.For(seen.Hidden, 0, 16));
        using var drawer = FootageTests.Drawer(c);
        int secret = 0;
        for (int f = 0; f < 480; f += 3)
        {
            double t = f / 30.0;
            byte[] with = MadeScreen.Pixels(1280, 720, dc => MadeScreen.Draw(dc, t)), without = MadeScreen.Pixels(1280, 720, dc => MadeScreen.Draw(dc, t, secrets: false)), drawn = await drawer.RenderAsync(f);
            int bare = 0;
            for (int i = 0; i < with.Length; i += 4)
            {
                if (Math.Abs(with[i] - without[i]) + Math.Abs(with[i + 1] - without[i + 1]) + Math.Abs(with[i + 2] - without[i + 2]) < 24) continue;
                secret++;
                if (Math.Abs(drawn[i] - 0x55) + Math.Abs(drawn[i + 1] - 0x41) + Math.Abs(drawn[i + 2] - 0x33) > 12) bare++;
            }
            Assert.True(bare == 0, $"{t:0.00} s: {bare} pixels of what should be hidden can be seen");
        }
        Assert.True(secret > 50_000);
    }

    [Fact]
    public async Task What_could_not_be_read_is_said_and_places_the_steps_know_are_covered()
    {
        string clip = Path.Combine(_made, "screen.mp4");
        Task<WatchedClip> Watch(MadeReader reader, params AskedPlace[] asked) => ClipWatcher.WatchAsync(clip, new WatchWish { Hide = true, Reader = reader, Asked = asked }, null, default);
        var some = await Watch(new MadeReader { Fails = t => t is > 2 and < 3.5 });
        Assert.NotEmpty(some.Unread);
        Assert.All(some.Unread, t => Assert.InRange(t, 2, 3.5));
        var told = FootageStudio.HiddenTold(some, true).ToList();
        Assert.Contains(told, n => n.Contains("could not be read at 0:02"));
        Assert.Contains(told, n => n.StartsWith("Covered: ") && n.Contains("e-mail address"));
        Assert.Contains("Look through the whole video before you publish it", told[^1]);
        var none = FootageStudio.HiddenTold(await Watch(new MadeReader { Fails = _ => true }), true).ToList();
        Assert.Contains(none, n => n.Contains("could not be read on this computer"));

        // A password box that was clicked, and an area that was blacked out in the guide's screenshot.
        var (session, folder, _) = MadeSession.Make(At("rec"), _made);
        (session.Steps[1].HiddenWhat, session.Steps[1].InspectionNote) = ("password field", ClickTrail.Core.Text.TargetNamePolicy.PasswordNote);
        session.Steps[2].RedactedAreas = 1;
        session.Steps[2].ScreenshotFile = "shot.png";
        session.Steps[2].ScreenshotBounds = new PixelRect(MadeSession.Left, MadeSession.Top, 1280, 720);
        var asked = RecordingVideo.AskedPlaces(session, folder, _ => new[] { new PixelRect(60, 150, 200, 26) });
        Assert.Equal(2, asked.Count);
        Assert.Equal(new PixelRect(450, 300, 380, 38), asked[0].Area);
        Assert.Equal(new PixelRect(60, 150, 200, 26), asked[1].Area);
        var covered = (await Watch(new MadeReader(), asked.ToArray())).Hidden;
        var box = covered.Single(h => h.What.Contains("password field"));
        // It is covered from when the dialog opens (or a little later, when it is all there) until it closes.
        Assert.InRange(box.From, 2.2, 2.9);
        Assert.InRange(box.To, 9.4, 10.1);
        Assert.InRange(box.Way[0][0], 435, 450);
        Assert.True(box.Width >= 380 && box.Height >= 38);
    }

    // ------------------------------------------------------------------ zooms

    private static FootageZooms.Goal Pressed(double at, double x, double y, double w = 96, double h = 34, bool opens = false) => new(at, at, new ViewRect(x, y, w, h), opens);
    private static List<Zoom> Zooms(params FootageZooms.Goal[] goals) => FootageZooms.Plan(goals, 1280, 720, 16 / 9.0);

    [Fact]
    public void Zooms_go_to_what_was_pressed_with_room_round_it_and_not_too_often()
    {
        var one = Assert.Single(Zooms(Pressed(5, 40, 62)));
        Assert.Equal((3.95, 6.5), (one.Start, one.End));                 // there 0.35 s before the press, and 1.5 s after it
        Assert.Equal(1280 / 2.2, one.Width!.Value, 0);
        Assert.Equal((0.0, 0.0), (one.X, one.Y));                        // at the edge of the picture, not over it
        Assert.Equal(5.4, Assert.Single(Zooms(Pressed(5, 40, 62, opens: true))).End);   // a window opens: soon the whole is seen
        Assert.Empty(Zooms(Pressed(5, 200, 100, 900, 480)));             // large already
        // Near each other in time and place: one for both.
        var both = Assert.Single(Zooms(Pressed(5, 300, 200), Pressed(8, 520, 260)));
        Assert.True(both.X <= 300 && both.X + both.Width >= 616 && both.Y <= 200 && both.Y + both.Height >= 294);
        Assert.Equal(9.5, both.End);
        // Far apart and at once: moving there and back would be hectic, so the picture stays.
        Assert.Empty(Zooms(Pressed(5, 40, 62), Pressed(6.5, 1100, 640)));
        // But when text is typed at the second for a while, the picture goes there.
        var typed = Assert.Single(Zooms(Pressed(5, 40, 62), Pressed(6.5, 1100, 640) with { Until = 14 }));
        Assert.Equal((5.45, 15.5), (typed.Start, typed.End));
        // Far apart with time between them: two, and the picture goes straight from one to the other.
        var two = Zooms(Pressed(5, 40, 62), Pressed(9.5, 1100, 640));
        Assert.Equal(2, two.Count);
        Assert.True(two[1].Start - two[0].Start >= 3 && two[0].End >= two[1].Start);

        // Any presses at all: calm, inside the picture, in its shape, and on what was pressed.
        var chance = new Random(11);
        for (int round = 0; round < 60; round++)
        {
            double at = 0;
            var goals = Enumerable.Range(0, 14).Select(_ => Pressed(at += 0.3 + chance.NextDouble() * 6, chance.Next(0, 1180), chance.Next(0, 680), chance.Next(20, 100), chance.Next(16, 40))).ToArray();
            var zooms = Zooms(goals);
            for (int i = 0; i < zooms.Count; i++)
            {
                var z = zooms[i];
                double apart = i == 0 ? 99 : z.Start - zooms[i - 1].Start;
                Assert.True(apart >= 3 - 0.011, $"two moves {apart:0.00} s apart");
                Assert.True(z.X >= 0 && z.Y >= 0 && z.X + z.Width <= 1281 && z.Y + z.Height <= 721 && z.End > z.Start);
                Assert.Equal(16 / 9.0, z.Width!.Value / z.Height!.Value, 1);
                // What is pressed while the picture is there is in it.
                foreach (var g in goals.Where(g => g.At >= z.Start + z.Ease && g.At <= z.End - 0.2 && !(i + 1 < zooms.Count && g.At > zooms[i + 1].Start)))
                    Assert.True(g.Area.X >= z.X - 1 && g.Area.X + g.Area.Width <= z.X + z.Width + 1 && g.Area.Y >= z.Y - 1 && g.Area.Y + g.Area.Height <= z.Y + z.Height + 1, $"round {round}: the press at {g.At:0.0} is outside the zoom from {z.Start} to {z.End}\n{string.Join("\n", goals.Select(q => $"{q.At:0.00} {q.Area.X},{q.Area.Y} {q.Area.Width}x{q.Area.Height}"))}\n{string.Join("\n", zooms.Select(q => $"{q.Start}-{q.End} {q.X},{q.Y} {q.Width}x{q.Height}"))}");
            }
        }
    }

    // ------------------------------------------------------------------ quiet stretches

    [Fact]
    public void Waiting_and_typing_are_found_but_never_where_somebody_speaks()
    {
        var track = new PointerTrack { Width = 1920, Height = 1080 };
        for (int i = 0; i <= 22 * 60; i++) { double t = i / 60.0; track.Add(t, 500 + 200 * Math.Min(t, 3) + (t > 20 ? (t - 20) * 100 : 0), 400); }
        // A text mark blinks all the time.
        var blinks = Enumerable.Range(0, 44).Select(i => new PictureChange(i * 0.5 + 0.03, 0.0001, new ViewRect(0.4, 0.4, 0.001, 0.02))).ToList();
        var quiet = QuietFinder.Find(22, track, blinks, new[] { (10.0, 12.0) });
        Assert.Equal(new[] { (3.0, 9.8, QuietKind.Idle), (12.2, 20.0, QuietKind.Idle) }, quiet.Select(q => (Math.Round(q.From, 1), Math.Round(q.To, 1), q.Kind)).ToArray(), new Close(0.25));
        var (cuts, ups) = QuietFinder.Shorten(quiet, 0, 22);
        Assert.Empty(ups);
        Assert.Equal(2, cuts.Count);
        Assert.All(cuts, c => Assert.True(c.End <= 9.85 || c.Start >= 12.15, "the voice is cut"));
        Assert.True(cuts[0].Start >= 3.5 - 0.11 && cuts[0].End <= 9.5);                          // half a second is left on each side
        // Played faster instead, or left alone.
        var faster = QuietFinder.Shorten(quiet, 0, 22, new QuietRules { Idle = QuietWay.Faster });
        Assert.Empty(faster.Cuts);
        Assert.All(faster.SpeedUps, u => Assert.InRange(u.Rate, 1.4, 8));
        Assert.Equal((0, 0), QuietFinder.Shorten(quiet, 0, 22, new QuietRules { Idle = QuietWay.Keep, Typing = QuietWay.Keep }) is var kept ? (kept.Cuts.Count, kept.SpeedUps.Count) : default);
        // Without a look at the picture nothing is taken for quiet: a film might be playing.
        Assert.Empty(QuietFinder.Find(22, track, null, null));

        // Letters: seven a second along a line, then on the next one.
        var letters = Enumerable.Range(0, 60).Select(i => new PictureChange(5 + i * 0.15, 0.0003, new ViewRect(0.2 + i % 40 * 0.006, 0.3 + i / 40 * 0.03, 0.007, 0.02))).ToList();
        var typing = Assert.Single(QuietFinder.Find(15, null, letters, null), q => q.Kind == QuietKind.Typing);
        Assert.InRange(typing.From, 4.8, 5.3);
        Assert.InRange(typing.To, 13.4, 14.1);
        var up = Assert.Single(QuietFinder.Shorten(new[] { typing }, 0, 15).SpeedUps);
        Assert.InRange((up.End - up.Start) / up.Rate, 2, 4);
        // A clock that ticks somewhere else changes nothing about it.
        var ticking = letters.Concat(Enumerable.Range(0, 15).Select(i => new PictureChange(i + 0.04, 0.0002, new ViewRect(0.95 + i % 2 * 0.002, 0.97, 0.005, 0.014)))).OrderBy(q => q.At).ToList();
        var same = QuietFinder.Find(15, null, ticking, null);
        Assert.Equal(typing, Assert.Single(same, q => q.Kind == QuietKind.Typing));
        Assert.Contains(same, q => q.Kind == QuietKind.Idle && q.To < 5.3);
        // A pointer in the picture that is moved slowly is neither typing nor nothing.
        var moved = Enumerable.Range(0, 100).Select(i => new PictureChange(i * 0.1, 0.0004, new ViewRect(0.3 + 0.2 * Math.Sin(i * 0.1), 0.4 + 0.2 * Math.Cos(i * 0.13), 0.02, 0.03))).ToList();
        Assert.Empty(QuietFinder.Find(10, null, moved, null));
        // The same where a scene ends in the middle of it.
        var (part, _) = QuietFinder.Shorten(new[] { new QuietStretch(4, 12, QuietKind.Idle) }, 0, 8);
        Assert.Equal((4.8, 8.0), (part[0].Start, part[0].End));
    }

    private sealed class Close(double by) : IEqualityComparer<(double, double, QuietKind)>
    {
        public bool Equals((double, double, QuietKind) a, (double, double, QuietKind) b) => Math.Abs(a.Item1 - b.Item1) <= by && Math.Abs(a.Item2 - b.Item2) <= by && a.Item3 == b.Item3;
        public int GetHashCode((double, double, QuietKind) x) => 0;
    }

    // ------------------------------------------------------------------ a video from a recording

    /// <summary>The first moment (in seconds of the recording) at which a scene shows a private word that no cover lies on; null when there is none.</summary>
    private static double? Bare(VideoComposition c)
    {
        var t = new CompositionTimeline(c);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (Footages.Of(c, c.Scenes[i]) is not { } shown) continue;
            for (double seen = 0; seen < t.Lengths[i] - 0.001; seen += 1 / 30.0)
            {
                double local = t.ActionTime(i, seen), at = Math.Min(shown.To, shown.From + local);
                foreach (var (line, word) in new[] { (3, 1), (8, 1) })
                {
                    double top = MadeScreen.ListTop + line * MadeScreen.LineHeight - MadeScreen.ScrollAt(at);
                    if (top < MadeScreen.ListTop - MadeScreen.LineHeight + 8 || top > MadeScreen.ListBottom - 8) continue;
                    var (x, width) = MadeScreen.Word(MadeScreen.Lines[line], word);
                    // The word itself, as far as the list shows it.
                    double from = Math.Max(MadeScreen.ListTop, top + 10), to = Math.Min(MadeScreen.ListBottom, top + 26);
                    if (to - from < 3) continue;
                    if (!c.Scenes[i].Overlays.Any(o => o.Type is OverlayType.Cover or OverlayType.Blur && t.OverlayOpacity(i, o, local) > 0 && t.Moved(o, local).Overlay is var q
                        && q.X <= x + 1 && q.X + q.Width >= x + width - 1 && q.Y <= from && q.Y + q.Height >= to)) return at;
                }
            }
        }
        return null;
    }

    [Fact]
    public async Task The_persons_own_words_and_their_wish_about_names_hold_for_recorded_screens_too()
    {
        string json = $$"""
            { "schema": "clicktrail.video.v1", "title": "Papers", "canvas": { "resolution": "VGA" }, "screenRecordings": [{ "clip": "{{Path.Combine(_made, "screen.mp4").Replace('\\', '/')}}" }],
              "scenes": [ { "kind": "footage", "footage": { "from": 0, "to": 3 } } ] }
            """;
        async Task<string> Covered(PrivacyOptions? privacy, params string[] words)
        {
            var studio = new FootageStudio(new VideoWriter()) { Reader = new MadeReader(), Privacy = privacy };
            var (hidden, _) = await studio.HideAsync(json, _made, blur: false, words, null, default);
            // Where on the screen something is covered at the beginning, as lines of the list.
            return string.Join(" ", VideoComposition.FromJson(hidden.ToJsonString()).Scenes[0].Overlays.Where(o => o.Type == OverlayType.Cover)
                .Select(o => (int)Math.Floor((o.Y!.Value + o.Height!.Value / 2 - MadeScreen.ListTop) / MadeScreen.LineHeight)).Order());
        }
        Assert.Equal("3 8", await Covered(null));                                                             // the address and the password
        Assert.Equal("1 3 8", await Covered(null, "Room plan"));                                              // a word given for this once
        Assert.Equal("0 3 8", await Covered(new PrivacyOptions { CustomTerms = new[] { "Meeting notes" } })); // the words of Settings
        Assert.Equal("0 1 3 8", await Covered(new PrivacyOptions { CustomTerms = new[] { "Meeting notes" } }, "Room plan"));
    }

    [Fact]
    public async Task Covers_stay_with_the_private_text_when_scenes_are_cut_anew_and_what_nobody_looked_through_is_named()
    {
        string At(string f) => Path.Combine(_made, f).Replace('\\', '/');
        string json = $$"""
            { "schema": "clicktrail.video.v1", "title": "Papers", "canvas": { "resolution": "VGA" }, "screenRecordings": [{ "clip": "{{At("screen.mp4")}}", "pointer": "{{At("pointer.json")}}" }],
              "scenes": [ { "kind": "footage", "footage": { "from": 1, "to": 13.4 } }, { "kind": "footage", "transition": "cut", "footage": { "from": 13.4, "to": 15 } } ] }
            """;
        var studio = new FootageStudio(new VideoWriter()) { Reader = new MadeReader() };
        var (hidden, _) = await studio.HideAsync(json, _made, blur: false, null, null, default);
        VideoComposition Read(System.Text.Json.Nodes.JsonObject o) { var c = VideoComposition.FromJson(o.ToJsonString()); Assert.Empty(c.Validate()); return c; }
        System.Text.Json.Nodes.JsonObject Changed(System.Text.Json.Nodes.JsonObject o, Action<System.Text.Json.Nodes.JsonObject, CompositionTimeline> change) { var n = (System.Text.Json.Nodes.JsonObject)o.DeepClone(); change(n, new CompositionTimeline(Read(o))); return n; }
        Assert.NotNull(Bare(VideoComposition.FromJson(json)));               // the test sees what is bare
        Assert.Null(Bare(Read(hidden)));
        // The address leaves the list while it scrolls, before the second scene begins: when that begins earlier, its cover is there too.
        foreach (double by in new[] { -9.0, -1.2, -0.4, 0.7 })
        {
            var rolled = Read(Changed(hidden, (o, t) => global::ClickTrail.Core.Studio.Trims.Roll(o, 1, by, t)));
            Assert.Equal(13.4 + by, rolled.Scenes[1].Footage!.From, 2);
            Assert.True(Bare(rolled) is null, $"bare at {Bare(rolled):0.00} s after the cut moved by {by}");
            Assert.All(new[] { 0, 1 }, i => Assert.Null(Footages.NotLooked(rolled, i)));
        }
        // Split, and the halves cut anew.
        var split = Changed(hidden, (o, t) => StudioEdits.SplitAt(o, 5, t));
        Assert.Null(Bare(Read(split)));
        Assert.Null(Bare(Read(Changed(split, (o, t) => global::ClickTrail.Core.Studio.Trims.Roll(o, 2, -4, t)))));
        // A scene that shows more of the recording than was looked through is named, one that shows less is not.
        var longer = Read(Changed(split, (o, t) => global::ClickTrail.Core.Studio.Trims.Ripple(o, 1, t.Lengths[0] + 2, t)));
        Assert.Equal((6.0, 8.0), Footages.NotLooked(longer, 0) is var (from, to) ? (Math.Round(from, 1), Math.Round(to, 1)) : default);
        Assert.Null(Footages.NotLooked(longer, 1));
        Assert.Null(Footages.NotLooked(Read(Changed(split, (o, t) => global::ClickTrail.Core.Studio.Trims.Ripple(o, 1, 3, t))), 0));
        // Once more looked through, it is covered.
        var (again, _) = await studio.HideAsync(longer.ToJson(), _made, blur: false, null, null, default);
        Assert.Null(Footages.NotLooked(Read(again), 0));
        Assert.Null(Bare(Read(again)));

        // A video that is brought in is covered when that is asked for.
        var (brought, notes) = await studio.ImportAsync(Path.Combine(_made, "screen.mp4"), new RecordingVideo.ImportOptions(), hide: true, null, null, default);
        Assert.Contains(notes, n => n.StartsWith("Covered:", StringComparison.Ordinal));
        Assert.Null(Bare(brought));

        // A thumbnail made from a scene does not show what the scene hides.
        var timeline = new CompositionTimeline(Read(hidden));
        string still = VideoWriter.FootageStill(timeline, 0, out _)!, open = VideoWriter.FootageStill(new CompositionTimeline(VideoComposition.FromJson(json)), 0, out _)!;
        try
        {
            var (wordX, wordWidth) = MadeScreen.Word(MadeScreen.Lines[3], 1);
            int Shades(string file)
            {
                var picture = new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(file), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad), System.Windows.Media.PixelFormats.Gray8, null, 0);
                var place = new byte[(int)wordWidth * 20];
                picture.CopyPixels(new System.Windows.Int32Rect((int)wordX, (int)(MadeScreen.ListTop + 3 * MadeScreen.LineHeight) + 8, (int)wordWidth, 20), place, (int)wordWidth, 0);
                return place.Max() - place.Min();
            }
            Assert.True(Shades(open) > 60);
            Assert.True(Shades(still) < 4, "the address shows in the thumbnail");
        }
        finally { File.Delete(still); File.Delete(open); }
    }

    [Theory]
    [InlineData(true)]     // the shortcut is in the pointer's file, what it does is in the step
    [InlineData(false)]
    public async Task Shortcuts_are_shown_with_what_they_do(bool pointer)
    {
        var (session, folder, _) = MadeSession.Make(At("keys"), _files.Folder, pointer: pointer, more: s => s.Steps.Add(new RecordedStep
        {
            Number = 5, Elapsed = TimeSpan.FromSeconds(11.2), Timestamp = s.StartedAt.AddSeconds(11.2), Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", Command = "save the report", Description = "Press Ctrl+S to save the report",
        }));
        if (pointer)
        {
            var track = PointerTrack.Load(Path.Combine(folder, "pointer.json"));
            track.Keys.Add(new PointerKeys(11.25, "Ctrl+S"));
            track.Save(Path.Combine(folder, "pointer.json"));
        }
        var (c, _) = await Studio().FromRecordingAsync(session, folder, new RecordingVideoOptions { Titles = false }, hide: false, null, null, default);
        var shown = Assert.Single(c.Scenes.SelectMany(s => s.Overlays), o => o.Type == OverlayType.Keys);
        Assert.Equal(("Ctrl+S", "Save the report"), (shown.Text, shown.Command));
    }

    [Fact]
    public async Task A_recording_becomes_a_video_with_its_waiting_left_out_and_every_word_kept()
    {
        var (session, folder, _) = MadeSession.MakeLong(At("rec"), await _files.Long);
        var (c, notes) = await Studio().FromRecordingAsync(session, folder, new RecordingVideoOptions { Titles = false }, hide: false, null, null, default);
        Assert.Empty(c.Validate());
        if (Environment.GetEnvironmentVariable("CLICKTRAIL_LONG") is { Length: > 0 } look)
        {
            foreach (var f in Directory.GetFiles(folder)) File.Copy(f, Path.Combine(look, Path.GetFileName(f)), true);
            File.WriteAllText(Path.Combine(look, "made.json"), FootageFiles.Written(c));
            var watched = await ClipWatcher.WatchAsync(Path.Combine(folder, "screen.mp4"), new WatchWish(), null, default);
            File.WriteAllLines(Path.Combine(look, "changes.txt"), watched.Changes.Select(q => FormattableString.Invariant($"{q.At:0.00} {q.Share:0.00000} x {q.Where.X * 640:0.0} y {q.Where.Y * 360:0.0} w {q.Where.Width * 640:0.0} h {q.Where.Height * 360:0.0}")));
        }
        Assert.Contains("of waiting left out", notes[0]);
        string written = FootageFiles.Written(c), whole = c.ToJson();
        var shots = c.Scenes.Select(s => s.Footage!).ToList();
        Assert.True(shots.Count >= 2);
        Assert.Equal("Click “New”", c.Scenes[0].Chapter);
        double Kept(double from, double to) => c.Scenes.Sum(s =>
        {
            double a = Math.Max(from, s.Footage!.From), b = Math.Min(to, s.Footage.To!.Value);
            return b <= a ? 0 : b - a - (s.Cuts ?? new()).Sum(x => Math.Max(0, Math.Min(b, s.Footage.From + x.End) - Math.Max(a, s.Footage.From + x.Start)));
        });
        // Every word is there whole, and none is played faster.
        foreach (var (from, to) in MadeLong.Said)
        {
            Assert.Contains(shots, f => f.From <= from + 0.001 && f.To >= to - 0.001);
            Assert.Equal(to - from, Kept(from, to), 2);
            Assert.All(c.Scenes, s => Assert.All(s.SpeedUps, u => Assert.True(s.Footage!.From + u.End <= from || s.Footage.From + u.Start >= to)));
        }
        foreach (var p in MadeLong.Pointer().Presses) Assert.Equal(1.2, Kept(p.At - 0.6, p.At + 0.6), 2);
        Assert.InRange(Kept(MadeLong.TypeTo, 20), 0, 1.8);                // 3.6 s of waiting
        Assert.InRange(Kept(21.4, MadeLong.Back), 0, 1.6);                // 3 s
        var typed = Assert.Single(c.Scenes.SelectMany(s => s.SpeedUps.Select(u => (From: s.Footage!.From + u.Start, To: s.Footage.From + u.End, u.Rate))));
        Assert.True(typed.From >= MadeScreen.TypeFrom && typed.To <= MadeLong.TypeTo + 0.8 && typed.Rate >= 2, typed.ToString());

        // What is heard is in step with what is seen: a beep at each press, the voice where it was said.
        var t = new CompositionTimeline(c, null);
        double Seen(double at) { int i = shots.FindIndex(f => f.From <= at && f.To > at); return t.Starts[i] + t.SeenTime(i, at - shots[i].From); }
        var sound = FootageTests.Heard(c);
        FootageTests.Near(MadeLong.Pointer().Presses.Select(p => Seen(p.At)).ToArray(), FootageTests.Begins(sound, 1000, 0.02), 0.02, "beeps");
        FootageTests.Near(MadeLong.Said.Select(s => Seen(s.From)).ToArray(), FootageTests.Begins(sound, 210, 0.05), 0.03, "words");
        Assert.True(t.Duration < MadeLong.Seconds - 3 - 6, $"{t.Duration:0.0} s");

        // The file says no more than it must, and means the same.
        Assert.Equal(whole, VideoComposition.FromJson(written).ToJson());
        Assert.DoesNotContain("\"anchor\"", written);
        var file = JsonNode.Parse(written)!.AsObject();
        Assert.Equal(new[] { "schema", "title", "scenes", "screenRecordings", "pointer" }, file.Select(p => p.Key));
        Assert.Equal(new[] { "hideTyping" }, file["pointer"]!.AsObject().Select(p => p.Key));
        Assert.Subset(new HashSet<string> { "kind", "transition", "chapter", "footage", "zooms", "speedUps", "cuts" }, file["scenes"]!.AsArray().SelectMany(s => s!.AsObject().Select(p => p.Key)).ToHashSet());
        Assert.True(c.Pointer!.HideTyping);                               // a pointer that rests on the typed text is in its way
    }

    [Fact]
    public async Task Without_a_microphone_the_steps_are_read_and_an_upright_video_follows_the_pointer()
    {
        var (session, folder, _) = MadeSession.Make(At("rec"), _made, voice: false, computer: false, camera: true);
        var (c, _) = await Studio().FromRecordingAsync(session, folder, new RecordingVideoOptions { Upright = true }, hide: false, null, null, default);
        Assert.Empty(c.Validate());
        Assert.Equal("Write a report", c.Scenes[0].Title);
        var words = string.Join(" ", c.Scenes.Select(s => s.Narration));
        foreach (var name in new[] { "New", "Name", "Create" }) Assert.Contains(name, words);
        Assert.Equal((1080, 1920), c.Size);
        Assert.Equal(WebcamLayout.Bubble, c.Webcam!.Layout);
        // A recording without any track of its own is only copied when it is saved; with one it has to be drawn.
        Assert.True(RecordingVideo.NeedsDrawing(session));
        session.Tracks.Clear();
        Assert.False(RecordingVideo.NeedsDrawing(session));
        // What a recording has none of is said.
        session.ScreenVideoFile = "gone.mp4";
        Assert.Contains("no longer there", Assert.Throws<InvalidDataException>(() => RecordingVideo.Files(session, folder)).Message);
        session.ScreenVideoFile = null;
        Assert.Contains("has no screen video", Assert.Throws<InvalidDataException>(() => RecordingVideo.Files(session, folder)).Message);
    }

    [Fact]
    public void Files_are_gathered_beside_the_video_and_none_takes_the_place_of_another()
    {
        VideoComposition Of(string folder) => new() { ScreenRecordings = new() { new ScreenRecording { Clip = Path.Combine(folder, "screen.mp4"), Pointer = Path.Combine(folder, "pointer.json") } }, Scenes = { FootageTests.Shot(0, 5) } };
        Directory.CreateDirectory(At("a"));
        Directory.CreateDirectory(At("b"));
        foreach (var f in new[] { "screen.mp4", "pointer.json" }) { File.Copy(Path.Combine(_made, f), At("a/" + f)); File.Copy(Path.Combine(_made, f), At("b/" + f)); }
        File.AppendAllText(At("b/pointer.json"), " ");
        File.SetLastWriteTimeUtc(At("b/screen.mp4"), new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var first = Of(At("a"));
        Directory.CreateDirectory(At("home"));
        var (folder, files, bytes) = FootageFiles.Gather(first, At("home/video.json"), default);
        Assert.Equal(("video files", 2), (Path.GetFileName(folder), files));
        Assert.Equal(new FileInfo(At("a/screen.mp4")).Length + new FileInfo(At("a/pointer.json")).Length, bytes);
        Assert.Equal("video files/screen.mp4", first.ScreenRecordings![0].Clip);
        var second = Of(At("b"));
        FootageFiles.Gather(second, At("home/video.json"), default);
        Assert.Equal(("video files/screen (2).mp4", "video files/pointer (2).json"), (second.ScreenRecordings![0].Clip, second.ScreenRecordings[0].Pointer));
        // Done again, nothing is copied twice.
        var again = Of(At("a"));
        FootageFiles.Gather(again, At("home/video.json"), default);
        Assert.Equal("video files/screen.mp4", again.ScreenRecordings![0].Clip);
        Assert.Equal(4, Directory.GetFiles(At("home/video files")).Length);
        Assert.Equal(File.ReadAllBytes(At("a/screen.mp4")), File.ReadAllBytes(At("home/video files/screen.mp4")));
        // What lies beside the video already stays where it is.
        var near = Of(At("home/video files"));
        Assert.Equal(0, FootageFiles.Gather(near, At("home/video.json"), default).Files);
    }

    // ------------------------------------------------------------------ one part put in anew

    [Fact]
    public async Task One_scene_gets_a_new_recording_and_the_guide_its_step()
    {
        var (old, folder, store) = MadeSession.Make(At("old"), _made);
        var tools = new VideoTools(() => new VideoStudio(new VideoWriter(new ToneNarrator()))) { TextReader = new MadeReader(), Recordings = At("old") };
        string video = At("guide.video.json");
        var made = Do(tools, "from-recording", folder, "--out", video, "--titles", "no");
        Assert.True(made.Ok, made.Text);
        Assert.Contains("Look through the whole video before you publish it", made.Text);
        var before = VideoComposition.FromFile(video);
        int count = before.Scenes.Count;
        Assert.True(count >= 2);

        // The new recording lies in another folder and its files have the same names.
        var (fresh, freshFolder, _) = MadeSession.Make(At("new"), _made, more: s => { s.Title = "Again"; s.Steps.RemoveRange(1, 3); });
        File.SetLastWriteTimeUtc(Path.Combine(freshFolder, "screen.mp4"), new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var project = At("guide.ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(old, project, ExportFormat.Project, true));
        var done = Do(tools, "retake", video, "--scene", "1", "--with", freshFolder, "--from", "1", "--to", "6", "--out", At("second.video.json"), "--guide", project, "--step", "1", "--guide-out", At("second.ctrail"));
        Assert.True(done.Ok, done.Text);
        Assert.Contains("Scene 1 now shows", done.Text);
        var after = VideoComposition.FromFile(At("second.video.json"));
        Assert.Empty(after.Validate());
        Assert.Equal(count, after.Scenes.Count);
        Assert.Equal((1.0, 6.0), (after.Scenes[0].Footage!.From, after.Scenes[0].Footage!.To));
        Assert.Equal(2, after.ScreenRecordings!.Count);
        var clips = after.Scenes.Select(s => Footages.RecordingOf(after, s)!.Clip).ToList();
        Assert.NotEqual(clips[0], clips[1]);
        Assert.All(clips, c => Assert.True(File.Exists(c), c));
        Assert.All(clips, c => Assert.StartsWith(_dir.Path, c));
        Assert.Equal(before.Scenes[1].Footage!.From, after.Scenes[1].Footage!.From);
        // The guide: its first step is the new one; the rest stays.
        var read = new FileRecordingStore(At("read"));
        var guide = ProjectFile.Import(At("second.ctrail"), read);
        Assert.Equal(old.Steps.Count, guide.Steps.Count);
        Assert.Equal(Enumerable.Range(1, guide.Steps.Count), guide.Steps.Select(s => s.Number));
        Assert.Equal(fresh.Steps[0].Description, guide.Steps[0].Description);

        // What cannot be done is said, and nothing is changed.
        string kept = File.ReadAllText(video);
        Assert.Contains("There is no scene 9", Do(tools, "retake", video, "--scene", "9", "--with", freshFolder).Text);
        Assert.Contains("There is no recording or video", Do(tools, "retake", video, "--scene", "1", "--with", At("nothing")).Text);
        Assert.Equal(kept, File.ReadAllText(video));
    }

    [Fact]
    public async Task A_file_is_tightened_and_its_secrets_covered_and_both_can_be_done_again()
    {
        string f = _made.Replace('\\', '/');
        string video = At("plain.video.json");
        File.WriteAllText(video, $$"""
            { "schema": "clicktrail.video.v1", "title": "Papers", // my remark
              "screenRecordings": [{ "clip": "{{f}}/screen.mp4", "pointer": "{{f}}/pointer.json", "microphone": { "file": "{{f}}/voice.wav" } }],
              "scenes": [ { "kind": "footage", "footage": { "from": 0, "to": 9 } }, { "kind": "footage", "footage": { "from": 9 } } ] }
            """);
        var tools = new VideoTools(() => new VideoStudio(new VideoWriter(new ToneNarrator()))) { TextReader = new MadeReader() };
        var hidden = Do(tools, "hide", video, "--overwrite");
        Assert.True(hidden.Ok, hidden.Text);
        Assert.Contains("4 covers added", hidden.Text);
        var c = VideoComposition.FromFile(video);
        Assert.All(c.Scenes, s => Assert.Equal(2, s.Overlays.Count(o => o.Type == OverlayType.Cover)));
        // Again: nothing is covered twice.
        Do(tools, "hide", video, "--overwrite");
        Assert.Equal(4, VideoComposition.FromFile(video).Scenes.Sum(s => s.Overlays.Count));
        var tightened = Do(tools, "tighten", video, "--overwrite");
        Assert.True(tightened.Ok, tightened.Text);
        c = VideoComposition.FromFile(video);
        Assert.Empty(c.Validate());
        Assert.NotEmpty(c.Scenes[1].Zooms);
        Assert.Equal(4, c.Scenes.Sum(s => s.Overlays.Count));
        Assert.Contains("// my remark", File.ReadAllText(video));
        await Task.CompletedTask;
    }
}
