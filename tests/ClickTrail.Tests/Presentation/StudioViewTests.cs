using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Studio;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The editor's window: drawn off screen, and worked by points and keys instead of a real mouse.</summary>
public sealed class StudioViewTests
{
    /// <summary>A lesson with something on every track.</summary>
    internal const string Rich = """
        {
          "schema": "clicktrail.video.v1",
          "title": "How a loop works",
          "canvas": { "resolution": "HD", "fps": 30 },
          "voice": { "effects": true },
          "music": { "style": "calm" },
          "scenes": [
            { "kind": "card", "role": "intro", "chapter": "Start", "title": "How a *loop* works", "subtitle": "C# step by step",
              "narration": "A loop does the same steps again and again, um, until it is told to stop." },
            { "kind": "code", "chapter": "The code", "title": "Counting to three", "language": "csharp",
              "code": "for (int i = 1; i <= 3; i++)\n{\n    Console.WriteLine(i);\n}",
              "narration": "First the loop sets i to one. Then it checks the limit. Each time round it prints the number.",
              "focus": [ { "lines": "1", "at": { "word": "sets" } }, { "lines": "3", "at": { "word": "prints" } } ],
              "markers": [ { "name": "limit", "at": { "word": "limit" } } ],
              "overlays": [ { "type": "text", "text": "Three times", "x": 860, "y": 560, "at": "Each", "end": 7 } ] },
            { "kind": "card", "title": "Round and *round*", "seconds": 6, "narration": "Look how it goes round. And round. Until it stops.",
              "elements": [
                { "id": "ball", "type": "shape", "shape": "circle", "x": 0.25, "y": 0.62, "width": 0.09, "height": 0.16, "moves": [ { "at": 0.8, "seconds": 1, "x": 0.7, "ease": "back" }, { "at": 3, "seconds": 1.2, "y": 0.35 } ] },
                { "id": "label", "type": "text", "text": "step", "x": 0.5, "y": 0.85, "at": 1, "until": 5 } ],
              "sounds": [ { "at": 1.2, "effect": "pop" } ] },
            { "kind": "card", "chapter": "Look back", "title": "What to keep", "points": [ { "text": "It starts at one" }, { "text": "It checks before each round" }, { "text": "It stops by itself" } ],
              "narration": "Let us look back. It starts at one. It checks before each round. And it stops by itself." }
          ]
        }
        """;

    internal sealed class Shown(StudioDesk desk, StudioView view, Border host) : IDisposable
    {
        public StudioDesk Desk => desk;
        public StudioView View => view;
        public StudioViewModel Vm => desk.Vm;

        public T Named<T>(string name) where T : class => (T)view.FindName(name);

        /// <summary>Lays the window out again, after something changed.</summary>
        public void Lay()
        {
            host.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
        }

        public void Snapshot(string name, ThemeVariant variant)
        {
            Lay();
            Dressed.Settle(host, variant);
            var picture = new RenderTargetBitmap((int)host.Width, (int)host.Height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(host);
            var px = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(px, picture.PixelWidth * 4, 0);
            var colours = new HashSet<int>();
            for (int i = 0; i < px.Length; i += 4 * 7) colours.Add(BitConverter.ToInt32(px, i));
            Assert.True(colours.Count > 12, $"{variant} {name}: almost blank ({colours.Count} colours)");
            AccessAudit.Look(host, $"studio-{name} ({variant})");
            if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            var file = new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(picture));
            using var to = File.Create(Path.Combine(dir, $"studio-{name}-{variant}.png"));
            file.Save(to);
        }

        public void Save(string path, double times)
        {
            var picture = new RenderTargetBitmap((int)(host.Width * times), (int)(host.Height * times), 96 * times, 96 * times, PixelFormats.Pbgra32);
            picture.Render(host);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var file = new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(picture));
            using var to = File.Create(path);
            file.Save(to);
        }

        // The bindings of a window that was taken away would go on answering the video.
        public void Dispose() { host.Child = null; view.DataContext = null; }
    }

    internal static Shown Show(StudioDesk d, ThemeVariant variant = ThemeVariant.ModernLight, int width = 1440, int height = 900, bool light = false)
    {
        var host = new Border { Width = width, Height = height };
        Dressed.Dress(host, variant, light);
        var view = new StudioView(d.Vm);
        host.Child = view;
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        var shown = new Shown(d, view, host);
        shown.Lay();
        return shown;
    }

    internal static async Task DrawnAsync(StudioDesk d)
    {
        await d.SettleAsync();
        await d.UntilAsync(() => d.Vm.Cards.Count > 0 && d.Vm.Cards.All(c => c.Picture is not null && !c.IsOld), "the pictures of the scenes");
        await d.UntilAsync(() => d.Drawn.Count > 0, "the picture of the moment");
    }

    /// <summary>
    /// For the README: the editor with a video open, in the light and the dark theme, half as large again for sharp text. Runs only when a
    /// folder is named (CT_README_DIR) and a composition (CT_README_VIDEO), with the scene to stand on (CT_README_SCENE).
    /// </summary>
    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    public void Editor_pictures_for_the_readme(ThemeVariant variant)
    {
        if (Environment.GetEnvironmentVariable("CT_README_DIR") is not { Length: > 0 } folder || Environment.GetEnvironmentVariable("CT_README_VIDEO") is not { Length: > 0 } video || !File.Exists(video)) return;
        int scene = int.TryParse(Environment.GetEnvironmentVariable("CT_README_SCENE"), out int n) ? n : 1;
        StudioDesk.Run(async d =>
        {
            Assert.True(d.Vm.OpenFile(video), string.Join("; ", d.Messages.Errors));
            using var w = Show(d, variant, 1440, 860);
            await DrawnAsync(d);
            d.Vm.Quality = 1;
            d.Vm.JumpTo(d.Vm.Laid!.Starts[scene - 1] + Math.Min(d.Vm.Laid.Lengths[scene - 1] * 0.8, 6));
            await d.SettleAsync();
            await Task.Delay(1500);
            w.Lay();
            w.Save(Path.Combine(folder, $"editor-{(variant == ThemeVariant.ModernDark ? "dark" : "light")}.png"), 1.5);
        });
    }

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void The_window_draws_itself_in_every_theme(ThemeVariant variant) => StudioDesk.Run(async d =>
    {
        var vm = d.Vm;
        using (var start = Show(d, variant)) start.Snapshot("start", variant);
        using var w = Show(d, variant);
        await d.OpenAsync(Rich);
        await DrawnAsync(d);
        vm.JumpTo(vm.Laid!.Starts[1] + 3.2);
        await Task.Delay(200);
        w.Snapshot("scenes", variant);

        vm.Tab = StudioTab.Words;
        w.Lay();
        var said = vm.Transcript.First(t => t.Number == 2).Words;
        vm.SelectWords(said[2], said[5]);
        d.Do("tidy");
        await d.UntilAsync(() => vm.TidyText is not null, "the filler words");
        w.Snapshot("words", variant);
        vm.ClearWords();
        vm.ForgetTidied();

        vm.Tab = StudioTab.Checks;
        d.Do("check");
        await d.UntilAsync(() => vm.HasFindings && !vm.IsChecking, "the checks");
        vm.Select(vm.Tracks!.Items.First(x => x.Track == StudioTrack.Overlays));
        w.Snapshot("checks", variant);
        vm.Select(null);

        vm.Tab = StudioTab.Gallery;
        vm.SelectScene(3);
        vm.JumpTo(vm.Laid!.Starts[2] + 2.0);
        vm.ShowMovement = true;
        await Task.Delay(200);
        w.Snapshot("movement", variant);

        vm.ShowMovement = false;
        vm.Tab = StudioTab.History;
        vm.SceneTitle = "Round and round again";
        vm.SceneNote = "Show the wheel.";
        d.Do("undo");
        vm.Side = StudioSide.Text;
        await DrawnAsync(d);
        w.Snapshot("history", variant);

        vm.Side = StudioSide.Scene;
        d.Do("save");
        d.Do("record");
        d.Microphone.Say(1, 9000);
        vm.Tick(0.1);
        w.Snapshot("record", variant);
        d.Do("cancelTake");
    });

    [Fact]
    public void Everything_that_can_be_pressed_has_a_name_and_says_what_it_does() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        void Look(string where)
        {
            w.Lay();
            foreach (var c in Below(w.View).OfType<Control>().Where(c => c is ButtonBase or TextBox or ComboBox && c.IsVisible && c.TemplatedParent is null))
            {
                string name = AutomationProperties.GetName(c) is { Length: > 0 } given ? given : c is ContentControl { Content: string said } ? said : "";
                Assert.True(name.Length > 0 || c is ButtonBase && Below(c).OfType<TextBlock>().Any(t => t.Text.Length > 0), $"{where}: a {c.GetType().Name} ({c.Name}, {c.DataContext}) has no name");
                if (c is Button or ToggleButton and not CheckBox) Assert.True(c.ToolTip is string { Length: > 0 } || c.DataContext is HistoryRow or StudioFinding, $"{where}: \"{name}\" ({c.Name}) does not say what it does");
            }
        }
        Look("the start page");
        await d.OpenAsync(Rich);
        foreach (var tab in Enum.GetValues<StudioTab>()) { d.Vm.Tab = tab; Look("the page " + tab); }
        foreach (var side in Enum.GetValues<StudioSide>()) { d.Vm.Side = side; Look("the side " + side); }
        // A box whose entries change goes on showing what is chosen.
        d.Vm.Side = StudioSide.Scene;
        d.Vm.SelectScene(2);
        d.Vm.Select(d.Vm.Tracks!.Items.First(x => x.Track == StudioTrack.Overlays));
        w.Lay();
        string Said(string box) => string.Join("|", Below(w.Named<ComboBox>(box)).OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains("Text: Three times", Said("PartBox"), StringComparison.Ordinal);
        w.Named<ComboBox>("PartBox").SelectedItem = d.Vm.Parts.First(p => p.Path == "voice");
        w.Lay();
        Assert.Equal("voice", d.Vm.Part!.Path);
        Assert.Contains("Video: voice", Said("PartBox"), StringComparison.Ordinal);
        d.Vm.Select(null);
        // A scene starts with a picture of its own: the one before still belongs to the scene before.
        double third = d.Vm.Laid!.Starts[2] * 30;
        Assert.Equal(Math.Round(third), third, 6);
        d.Vm.SelectScene(3);
        Assert.Equal(3, d.Vm.Scene_);
        d.Do("previous");
        d.Do("next");
        Assert.Equal(3, d.Vm.Scene_);
        d.Vm.JumpToAction(0);
        Assert.Equal(3, d.Vm.Scene_);
        w.Lay();
        Assert.Contains("The computer's microphone", Said("MicrophoneBox"), StringComparison.Ordinal);
        d.Vm.ReadMicrophones();
        w.Lay();
        Assert.Contains("The computer's microphone", Said("MicrophoneBox"), StringComparison.Ordinal);
        d.Vm.ShowMovement = true;
        w.Lay();
        Assert.Contains("x", Said("GraphBox"), StringComparison.Ordinal);
        // Each menu holds its part of the list of actions.
        var menus = w.Named<Menu>("Menus").Items.Cast<MenuItem>().ToList();
        Assert.Equal(StudioActions.All.Select(a => a.Group).Distinct().Count(), menus.Count);
        var entries = menus.SelectMany(m => m.Items.OfType<MenuItem>()).ToList();
        Assert.Equal(StudioActions.All.Select(a => a.Id), entries.Select(m => (string)m.Tag));
        Assert.All(entries, m => Assert.NotNull(m.Command));
        Assert.Equal("Ctrl+S", entries.First(m => (string)m.Tag == "save").InputGestureText);
        Assert.True(w.View.IsOn("snap"));
        Assert.True(w.View.IsOn("select"));
        Assert.False(w.View.IsOn("loop"));
        Assert.False(w.View.IsOn("save"));
        using var keys = d.Vm.KeysPage();
        Assert.Equal(3, keys.Columns.Count);
        Assert.Equal(StudioActions.All.Where(a => a.Keys.Length > 0).Select(a => a.Id).Order(), keys.Columns.SelectMany(c => c).SelectMany(g => g.Rows).Select(r => r.Id).Order());
        Assert.Same(keys, StudioKeysWindow.Page(keys).DataContext);
    });

    [Fact]
    public void Keys_reach_the_video_except_where_a_box_or_a_list_needs_them() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        await d.OpenAsync(StudioViewModelTests.Lesson);
        w.Lay();
        var vm = d.Vm;
        var (view, title, words) = (w.View, w.Named<TextBox>("TitleBox"), w.Named<TextBox>("WordsBox"));
        // Nothing has the focus: letters are commands.
        vm.JumpTo(vm.Tracks!.Items.First(x => x.Track == StudioTrack.Words && x.Text == "Then").Start + 0.1);
        Assert.True(view.Press(Key.S, ModifierKeys.None, null));
        Assert.Equal(4, vm.SceneCount);
        Assert.True(view.Press(Key.Z, ModifierKeys.Control, null));
        Assert.Equal(3, vm.SceneCount);
        await d.SettleAsync();
        // In a box they are letters, and what was typed is taken over before a command.
        vm.SelectScene(1);
        w.Lay();
        Assert.Equal("Loops", title.Text);
        Assert.False(view.Press(Key.S, ModifierKeys.None, title));
        Assert.False(view.Press(Key.Delete, ModifierKeys.None, title));
        title.Text = "Loops again";
        Assert.Equal("Loops", vm.SceneTitle);
        Assert.True(view.Press(Key.S, ModifierKeys.Control, title));
        Assert.Equal("Loops again", vm.SceneTitle);
        Assert.Contains("Loops again", File.ReadAllText(d.At("lesson.video.json")), StringComparison.Ordinal);
        // Enter takes over a line; in the words it is a new line.
        title.Text = "Loops once more";
        Assert.True(view.Press(Key.Enter, ModifierKeys.None, title));
        Assert.Equal("Loops once more", vm.SceneTitle);
        Assert.False(view.Press(Key.Enter, ModifierKeys.None, words));
        // Undo is the video's when the box has nothing of its own to undo.
        Assert.False(title.CanUndo);
        Assert.True(view.Press(Key.Z, ModifierKeys.Control, title));
        Assert.Equal("Loops again", vm.SceneTitle);
        // Esc leaves a box and keeps what was typed.
        words.Text = "A loop repeats.";
        Assert.True(view.Press(Key.Escape, ModifierKeys.None, words));
        Assert.Equal("A loop repeats.", vm.SceneWords);
        // Buttons and lists keep theirs.
        Assert.False(view.Press(Key.Space, ModifierKeys.None, new Button()));
        Assert.False(view.Press(Key.Down, ModifierKeys.None, w.Named<ListBox>("Storyboard")));
        Assert.True(view.Press(Key.J, ModifierKeys.None, w.Named<ListBox>("Storyboard")));
        Assert.True(view.Press(Key.K, ModifierKeys.None, null));
        Assert.False(view.Press(Key.S, ModifierKeys.None, new MenuItem()));
        // Esc lets go of what is selected.
        await d.SettleAsync();
        vm.Select(vm.Tracks!.Items.First(x => x.Track == StudioTrack.Overlays));
        Assert.Equal(StudioSide.Settings, vm.Side);
        Assert.True(view.Press(Key.Escape, ModifierKeys.None, null));
        Assert.False(vm.HasSelected);
        Assert.Equal(StudioSide.Scene, vm.Side);
        // While words are read aloud only its own keys work.
        Assert.True(view.Press(Key.R, ModifierKeys.None, null));
        Assert.True(vm.IsRecordingTake);
        int scenes = vm.SceneCount;
        Assert.True(view.Press(Key.S, ModifierKeys.None, null));
        Assert.Equal(scenes, vm.SceneCount);
        Assert.False(view.Press(Key.Space, ModifierKeys.None, w.Named<Button>("TakeKeep")));
        Assert.True(view.Press(Key.Escape, ModifierKeys.None, w.Named<Button>("TakeKeep")));
        Assert.False(vm.IsRecordingTake);
    });

    [Fact]
    public void A_scene_is_dragged_to_another_place_on_the_storyboard() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        await d.OpenAsync(Rich);
        await DrawnAsync(d);
        w.Lay();
        var (board, line) = (w.Named<ListBox>("Storyboard"), w.Named<FrameworkElement>("DropLine"));
        Rect Of(int i) { var c = (FrameworkElement)board.ItemContainerGenerator.ContainerFromIndex(i); return c.TransformToAncestor(board).TransformBounds(new Rect(c.RenderSize)); }
        Assert.Equal(4, board.Items.Count);
        Assert.Equal(Of(0).Top, Of(1).Top);                                         // two beside each other
        Assert.True(Of(2).Top > Of(0).Bottom - 1);
        // The third in front of the first.
        w.View.TakeCard(d.Vm.Cards[2]);
        w.View.ShowDrop(new Point(Of(0).Left + 10, Of(0).Top + 30));
        Assert.Equal(Visibility.Visible, line.Visibility);
        Assert.Equal(Of(0).Left, Canvas.GetLeft(line), 5.0);
        w.View.DropCard(true);
        Assert.Equal(Visibility.Collapsed, line.Visibility);
        Assert.Equal("Round and *round*", d.Vm.SceneTitle);
        Assert.Equal(1, d.Vm.Scene_);
        await DrawnAsync(d);
        w.Lay();
        Assert.Equal(new[] { "Round and round", "How a loop works", "Counting to three", "What to keep" }, d.Vm.Cards.Select(c => c.Name));
        // And behind the last; let go with Esc nothing happens.
        w.View.TakeCard(d.Vm.Cards[0]);
        w.View.ShowDrop(new Point(Of(3).Right - 5, Of(3).Bottom + 60));
        w.View.DropCard(false);
        Assert.Equal("Round and *round*", d.Vm.SceneTitle);
        Assert.Equal(1, d.Vm.Scene_);
        w.View.TakeCard(d.Vm.Cards[0]);
        w.View.ShowDrop(new Point(Of(3).Right - 5, Of(3).Bottom + 60));
        w.View.DropCard(true);
        Assert.Equal(4, d.Vm.Scene_);
    });

    [Fact]
    public void Things_are_dragged_on_the_timeline_with_a_shadow_and_snap_to_words() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        await d.OpenAsync(Rich);
        w.Lay();
        var (vm, line) = (d.Vm, w.Named<TimelineView>("Timeline"));
        StudioItem Overlay() => vm.Tracks!.Items.Single(x => x.Track == StudioTrack.Overlays);
        // A click selects it and shows its settings; the video did not change.
        line.Down(line.PlaceOf(Overlay()));
        line.Up(line.PlaceOf(Overlay()));
        Assert.Equal(Overlay(), vm.Selected);
        Assert.False(vm.Document!.IsChanged);
        Assert.Equal("scenes[1].overlays[0]", vm.Part!.Path);
        // Dragged near a word it takes the word's time.
        var word = vm.Tracks!.Items.Last(x => x.Track == StudioTrack.Words && x.Place == 1 && x.Text.StartsWith("prints", StringComparison.Ordinal));
        var at = line.PlaceOf(Overlay());
        double wide = line.PlaceOf(Overlay(), 1).X - line.PlaceOf(Overlay(), 0).X, scale = wide / (Overlay().End - Overlay().Start);
        double by = (word.Start - Overlay().Start) * scale;
        line.Down(at);
        line.Over(new Point(at.X + by / 2, at.Y));
        Assert.True(line.IsDragging);
        line.Over(new Point(at.X + by + 4, at.Y));
        line.Up(new Point(at.X + by + 4, at.Y));
        Assert.False(line.IsDragging);
        Assert.True(vm.Document!.IsChanged);
        await d.SettleAsync();
        Assert.Equal(word.Start, Overlay().Start, 2);
        // Esc puts it back.
        string text = vm.Document!.Text;
        at = line.PlaceOf(Overlay());
        line.Down(at);
        line.Over(new Point(at.X + 60, at.Y));
        Assert.True(w.View.Press(Key.Escape, ModifierKeys.None, line));
        line.Up(new Point(at.X + 60, at.Y));
        Assert.Equal(text, vm.Document!.Text);
        // Its end, earlier; and beyond the scene's end it simply stays until then.
        var end = line.PlaceOf(Overlay(), 1);
        double was = Overlay().End;
        vm.Snaps = false;
        line.Down(new Point(end.X - 2, end.Y));
        line.Over(new Point(end.X - 52, end.Y));
        line.Up(new Point(end.X - 52, end.Y));
        await d.SettleAsync();
        Assert.Equal(was - 50 / scale, Overlay().End, 1);
        end = line.PlaceOf(Overlay(), 1);
        line.Down(new Point(end.X - 2, end.Y));
        line.Over(new Point(end.X + 150, end.Y));
        line.Up(new Point(end.X + 150, end.Y));
        await d.SettleAsync();
        Assert.Equal(vm.Laid!.Starts[2], Overlay().End, 2);
        Assert.Null(StudioEdits.Find(ClickTrail.Core.Video.SceneEdits.Read(vm.Document!.Text), "scenes[1].overlays[0]")!["end"]);
        // The cut between two scenes, with the tool for it.
        vm.Tool = TrimTool.Ripple;
        var last = vm.Tracks!.Items.Last(x => x.Track == StudioTrack.Scenes);
        end = line.PlaceOf(last, 0.6);
        line.Down(end);
        line.Over(new Point(end.X + 25, end.Y));
        line.Up(new Point(end.X + 25, end.Y));
        await d.SettleAsync();
        Assert.True(vm.Laid!.Lengths[^1] > last.End - last.Start + 0.1);
        // Beside everything the playhead comes along.
        vm.Tool = TrimTool.Select;
        line.Down(new Point(400, 10));
        line.Over(new Point(700, 10));
        double there = vm.Shuttle.At;
        line.Up(new Point(700, 10));
        Assert.InRange(there, 0.5, vm.Laid.Duration);
        Assert.Equal(there, vm.Shuttle.At);
        // Zoomed in, only a part is seen, and the scroll bar tells which.
        double seen = line.Seen;
        d.Do("zoomIn");
        d.Do("zoomIn");
        w.Lay();
        Assert.True(line.Seen < seen / 2);
        Assert.True(w.Named<ScrollBar>("TimelineAlong").Maximum > 0);
        w.Named<ScrollBar>("TimelineAlong").Value = 2;
        Assert.Equal(2, line.Left, 3);
        d.Do("zoomAll");
        Assert.Equal(0, line.Left);
    });

    [Fact]
    public void Keys_of_a_movement_are_dragged_and_a_thing_is_moved_in_the_picture() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        await d.OpenAsync(StudioViewModelTests.Lesson);
        await DrawnAsync(d);
        var (vm, moves, picture) = (d.Vm, w.Named<MovementView>("Movement"), w.Named<PreviewView>("Preview"));
        vm.SelectScene(3);
        vm.ShowMovement = true;
        vm.Snaps = false;
        w.Lay();
        var key = vm.KeyRow!.Row.Keys[0];
        Assert.Equal(1, key.Start, 2);
        double scale = moves.PlaceOf(key, true).X - moves.PlaceOf(key, false).X;    // the first move takes one second
        var at = moves.PlaceOf(key, false);
        moves.Down(at);
        moves.Over(new Point(at.X + scale / 2, at.Y));
        Assert.True(moves.IsDragging);
        moves.Up();
        await d.SettleAsync();
        w.Lay();
        key = vm.KeyRow!.Row.Keys[0];
        Assert.Equal(1.5, key.Start, 1);
        // Its end: the move takes longer.
        at = moves.PlaceOf(key, true);
        moves.Down(at);
        moves.Over(new Point(at.X + scale / 2, at.Y));
        moves.Up();
        await d.SettleAsync();
        w.Lay();
        key = vm.KeyRow!.Row.Keys[0];
        Assert.Equal(1.5, key.End - key.Start, 1);
        // The arrows go from key to key, Delete takes one out.
        Assert.True(w.View.Press(Key.Right, ModifierKeys.None, moves));
        int keys = vm.KeyRow!.Row.Keys.Count;
        Assert.True(w.View.Press(Key.Delete, ModifierKeys.None, moves));
        await d.SettleAsync();
        w.Lay();
        Assert.Equal(keys - 1, vm.KeyRow!.Row.Keys.Count);

        // In the picture: the ring of the ball, before it moved.
        vm.JumpToAction(0.2);
        await Task.Delay(100);
        w.Lay();
        var (row, x, y) = vm.Handles().Single(h => h.Row.Row.Path.EndsWith("elements[0]", StringComparison.Ordinal));
        var ring = picture.Place(x, y);
        Assert.Equal(row, picture.RingAt(ring));
        Assert.Null(picture.RingAt(new Point(ring.X + 40, ring.Y)));
        picture.Down(ring);
        var to = picture.Place(0.3, 0.7);
        picture.Over(to);
        Assert.True(picture.IsDragging);
        picture.Up();
        await d.SettleAsync();
        var ball = StudioEdits.Find(ClickTrail.Core.Video.SceneEdits.Read(vm.Document!.Text), "scenes[2].elements[0]")!;
        Assert.Equal(0.3, (double)ball["x"]!, 2);
        Assert.Equal(0.7, (double)ball["y"]!, 2);
        // Near the middle of the frame it goes to the middle.
        ring = picture.Place(0.3, 0.7);
        picture.Down(ring);
        var middle = picture.Place(0.5, 0.5);
        picture.Over(new Point(middle.X + 3, middle.Y - 4));
        picture.Up();
        await d.SettleAsync();
        ball = StudioEdits.Find(ClickTrail.Core.Video.SceneEdits.Read(vm.Document!.Text), "scenes[2].elements[0]")!;
        Assert.Equal(0.5, (double)ball["x"]!);
        Assert.Equal(0.5, (double)ball["y"]!);
    });

    [Fact]
    public void Signs_are_put_where_the_cursor_is() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        await d.OpenAsync(StudioViewModelTests.Lesson);
        w.Lay();
        var (words, formula) = (w.Named<TextBox>("WordsBox"), w.Named<CheckBox>("SymbolAsFormula"));
        var alpha = SymbolList.Find("alpha").First();
        words.CaretIndex = 2;
        formula.IsChecked = false;
        w.View.PutSymbol(alpha);
        Assert.Equal("A αloop repeats its steps.", d.Vm.SceneWords);
        Assert.Equal(3, words.CaretIndex);
        words.Select(2, 1);
        formula.IsChecked = true;
        w.View.PutSymbol(alpha);
        Assert.Equal("A \\alpha loop repeats its steps.", d.Vm.SceneWords);
        // In the file's own text a backslash is written twice, so that it is read back as one.
        d.Vm.Side = StudioSide.Text;
        w.Lay();
        var text = w.Named<TextBox>("TextBoxOfScene");
        text.CaretIndex = text.Text.IndexOf("Loops", StringComparison.Ordinal);
        w.View.PutSymbol(alpha);
        Assert.Equal("\\alpha Loops", d.Vm.SceneTitle);
        // The picker shows what is looked for.
        w.Named<TextBox>("SymbolFind").Text = "arrow";
        Assert.All(w.Named<ItemsControl>("SymbolGroups").Items.Cast<IEnumerable<PickedSymbol>>(), g => Assert.NotEmpty(g));
        Assert.Contains(w.Named<ItemsControl>("SymbolGroups").Items.Cast<IEnumerable<PickedSymbol>>(), g => g.Any(s => s.Text == "→"));
    });

    [Fact]
    public void Each_video_has_one_window_and_they_share_one_list_of_videos_to_make() => StudioDesk.Run(async d =>
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var front = new List<Window>();
        int gone = 0;
        var windows = new StudioWindows(() => d.Services) { Front = front.Add };
        windows.AllClosed += (_, _) => gone++;
        Assert.False(windows.IsOpen);
        windows.Show();
        var first = Assert.Single(windows.Open);
        Assert.Same(first, Assert.Single(front));
        Assert.Contains("ClickTrail", first.Title, StringComparison.Ordinal);
        windows.Show();                                                             // still at its start: no second one
        Assert.Single(windows.Open);
        string a = d.Saved("a.video.json", StudioViewModelTests.Lesson), b = d.Saved("b.video.json", StudioViewModelTests.Lesson);
        windows.Show(a);
        Assert.Equal(a, Assert.Single(windows.Open).Vm.Document!.Path);
        Assert.StartsWith("a.video", first.Title, StringComparison.Ordinal);
        windows.Show(b);
        Assert.Equal(2, windows.Open.Count);
        var second = windows.Open[1];
        Assert.Equal(b, second.Vm.Document!.Path);
        front.Clear();
        windows.Show(a);
        Assert.Same(first, Assert.Single(front));
        // Opened from inside the other window too: the one that has it comes forward, and this one keeps its own.
        front.Clear();
        Assert.False(second.Vm.OpenFile(a));
        Assert.Same(first, Assert.Single(front));
        Assert.Equal(b, second.Vm.Document!.Path);
        Assert.Same(first.Vm.Renders.GetType(), second.Vm.Renders.GetType());
        // What one window is working on is not shown to the next as lost.
        first.Vm.SceneTitle = "Changed";
        d.Now = d.Now.AddSeconds(5);
        first.Vm.Watch();
        d.Now = d.Now.AddSeconds(5);
        first.Vm.Watch();
        Assert.Single(d.Services.Drafts.All());
        second.Vm.CloseVideo();
        Assert.True(second.Vm.IsStart);
        Assert.False(second.Vm.HasUnsaved);
        d.Messages.Answers.Enqueue(PromptResult.No);
        await Task.Delay(50);
        first.Close();
        Assert.Empty(d.Services.Drafts.All());
        Assert.True(windows.IsOpen);
        Assert.Equal(0, gone);
        second.Close();
        Assert.False(windows.IsOpen);
        Assert.Equal(1, gone);
    });

    [Fact]
    public void A_video_is_opened_by_dropping_it_and_a_script_becomes_a_draft() => StudioDesk.Run(async d =>
    {
        using var w = Show(d);
        w.View.Open(d.Saved("a.video.json", StudioViewModelTests.Lesson));
        await d.SettleAsync();
        Assert.StartsWith("a.video", d.Vm.Title);
        w.View.Open(d.Saved("script.md", "# Start\n\nThis is the first part.\n\n# Next\n\nAnd this is the second."));
        await d.SettleAsync();
        Assert.True(d.Vm.IsOpen);
        Assert.Null(d.Vm.Document!.Path);
        Assert.True(d.Vm.SceneCount >= 2);
    });

    private static IEnumerable<DependencyObject> Below(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            yield return child;
            foreach (var more in Below(child)) yield return more;
        }
    }
}
