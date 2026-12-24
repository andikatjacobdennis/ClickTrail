using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Videos whose file must not be larger than asked: the quality each piece gets, the sound's share and what is said.</summary>
public sealed class SizeLimitTests
{
    // What three seconds took in Full HD at quality 100, 90, 80 … 10, in kilobytes, as measured with a graphics card's coder.
    private static readonly double[]
        Zoom = { 8475, 2195, 115, 39, 30, 24, 23, 22, 34, 23 },
        Code = { 141, 80, 69, 63, 57, 53, 50, 43, 39, 29 },
        Cards = { 379, 263, 208, 174, 147, 116, 100, 78, 63, 43 },
        Lesson = { 702, 462, 336, 264, 225, 179, 144, 117, 98, 81 };

    /// <summary>A piece as a coder would make it: the measured sizes, in steps of two qualities, and no two pieces quite alike.</summary>
    private static long Coded(double[] kind, double seconds, int piece, int quality)
    {
        quality -= quality % 2;
        double at = (100 - Math.Clamp(quality, 10, 100)) / 10.0;
        int i = Math.Min(8, (int)at);
        double size = Math.Exp(Math.Log(kind[i]) + (at - i) * (Math.Log(kind[i + 1]) - Math.Log(kind[i])));
        double odd = 0.7 + 0.6 * ((piece * 7919 + 13) % 101) / 100, own = 0.9 + 0.2 * ((piece * 31 + quality * 17) % 23) / 22;
        return (long)(size * 1000 * seconds / 3 * odd * own);
    }

    private sealed record Made(SizeFit Fit, IReadOnlyList<int> Planned, int Coded, int Rounds);

    /// <summary>Does what the renderer does: tries, then the pieces in order, each asked for when all but the one before it are made, then the largest once more.</summary>
    /// <param name="off">How far a trial, read back from the finished piece, is from what the piece really takes.</param>
    private static Made Render(IReadOnlyList<(double[] Kind, double Seconds)> video, double share, int usual = 90, bool same = false, Func<int, int, long>? coder = null, double off = 1)
    {
        coder ??= (i, q) => Coded(video[i].Kind, video[i].Seconds, i, q);
        var first = Enumerable.Range(0, video.Count).Select(i => (coder(i, usual), (int)(video[i].Seconds * 30))).ToList();
        var fit = new SizeFit(first, usual, (long)(first.Sum(f => (double)f.Item1) * share)) { Same = same };
        var made = new HashSet<(int, int)>(Enumerable.Range(0, video.Count).Select(i => (i, usual)));
        int coded = 0, rounds = 0;
        long At(int piece, int quality)
        {
            if (made.Add((piece, quality))) coded++;
            return coder(piece, quality);
        }
        while (fit.Next() is { } quality) fit.Tried(quality, fit.Samples.Select(s => (long)(coder(s, quality) * off)).ToList());
        var planned = new List<int>();
        for (int i = 0; i < video.Count; i++)
        {
            if (i >= 2) fit.Done(i - 2, At(i - 2, planned[i - 2]));
            planned.Add(fit.QualityOf(i));
        }
        for (int i = Math.Max(0, video.Count - 2); i < video.Count; i++) fit.Done(i, At(i, planned[i]));
        while (fit.Again() is { Count: > 0 } again)
        {
            Assert.True(++rounds < 20, "It never ends.");
            foreach (var (piece, quality) in again) fit.Done(piece, At(piece, quality));
        }
        return new Made(fit, planned, coded, rounds);
    }

    private static List<(double[] Kind, double Seconds)> Mix(int pieces, params double[][] kinds) =>
        Enumerable.Range(0, pieces).Select(i => (kinds[(i / 3 + i * i) % kinds.Length], 4.0 + i * 5 % 9)).ToList();

    [Theory]
    [InlineData(0.8)]
    [InlineData(0.6)]
    [InlineData(0.45)]
    [InlineData(0.35)]
    public void A_lesson_gets_as_large_as_it_may_and_no_larger(double share)
    {
        foreach (var video in new[] { Mix(12, Lesson, Cards), Mix(60, Lesson, Cards, Code), Mix(300, Cards, Lesson, Code) })
        {
            var made = Render(video, share);
            Assert.True(made.Fit.Fits, $"{video.Count} pieces do not fit in {share:P0}.");
            long room = (long)(Enumerable.Range(0, video.Count).Sum(i => (double)Coded(video[i].Kind, video[i].Seconds, i, 90)) * share);
            Assert.InRange(made.Fit.Total, (long)(room * 0.9), room);
            // One after another they look alike.
            for (int i = 1; i < video.Count; i++) Assert.InRange(Math.Abs(made.Planned[i] - made.Planned[i - 1]), 0, SizeFit.Step);
            // Hardly any piece is made more than once more.
            Assert.InRange(made.Coded, 1, video.Count + 1 + video.Count / 6);
            Assert.InRange(made.Rounds, 0, 2);
        }
    }

    [Theory]
    [InlineData(0.85)]
    [InlineData(0.93)]
    [InlineData(1.1)]
    public void Trials_that_come_out_too_small_or_too_large_are_put_right_by_the_pieces_themselves(double off)
    {
        foreach (var video in new[] { Mix(2, Lesson, Code), Mix(12, Lesson, Cards), Mix(100, Cards, Lesson, Code) })
            foreach (double share in new[] { 0.7, 0.4 })
            {
                var made = Render(video, share, off: off);
                Assert.True(made.Fit.Fits, $"{video.Count} pieces do not fit in {share:P0}.");
                double room = Enumerable.Range(0, video.Count).Sum(i => (double)Coded(video[i].Kind, video[i].Seconds, i, 90)) * share;
                Assert.InRange(made.Fit.Total, room * 0.82, room);
                Assert.InRange(made.Coded, 1, video.Count * 1.6 + 2);
            }
    }

    [Theory]
    [InlineData(0.7)]
    [InlineData(0.5)]
    [InlineData(0.35)]
    public void After_a_small_change_most_pieces_keep_their_quality_so_they_are_used_again(double share)
    {
        var video = Mix(60, Lesson, Cards, Code);
        double kept = 0;
        const int changes = 12;
        for (int change = 0; change < changes; change++)
        {
            int changed = change * 5 + 2;
            // One piece is drawn anew and takes a little more or less. The room stays what it was.
            double all = Enumerable.Range(0, video.Count).Sum(i => (double)Coded(video[i].Kind, video[i].Seconds, i, 90)), more = change % 2 == 0 ? 1.3 : 0.8;
            long Before(int i, int q) => Coded(video[i].Kind, video[i].Seconds, i, q);
            long After(int i, int q) => (long)(Before(i, q) * (i == changed ? more : 1));
            var was = Render(video, share, coder: Before);
            var now = Render(video, share * all / (all + Before(changed, 90) * (more - 1)), coder: After);
            Assert.True(was.Fit.Fits && now.Fit.Fits);
            kept += Enumerable.Range(0, video.Count).Count(i => i != changed && was.Fit[i] == now.Fit[i]) / (video.Count - 1.0) / changes;
        }
        Assert.True(kept > 0.7, $"{kept:P0} of the pieces kept their quality. {string.Join(" ", Render(video, share).Planned)}");
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.2)]
    [InlineData(0.1)]
    public void Slow_zooms_that_shrink_to_a_twentieth_stay_as_good_as_they_can_be(double share)
    {
        // Between two qualities next to each other, what the zooms take falls to a third.
        foreach (var video in new[] { Mix(3, Zoom), Mix(20, Zoom, Code), Mix(80, Lesson, Zoom, Cards, Code) })
        {
            var made = Render(video, share);
            double At(int quality) => Enumerable.Range(0, video.Count).Sum(i => (double)Coded(video[i].Kind, video[i].Seconds, i, quality));
            // It fits whenever it can, and never far below what fits: at the best quality for all of them that does, less a few steps.
            Assert.True(made.Fit.Fits == At(25) <= At(90) * share, $"{video.Count} pieces in {share:P0} (at the lowest quality {At(25) / At(90):P1}): {string.Join(" ", made.Planned)}");
            int best = Enumerable.Range(25, 66).Where(q => At(q) <= At(90) * share).DefaultIfEmpty(25).Max();
            Assert.InRange(made.Planned.Average(), best - 8, 90);
        }
    }

    [Fact]
    public void All_pieces_of_a_short_video_are_tried_and_each_is_made_once_more()
    {
        var video = Mix(3, Lesson, Cards);
        var made = Render(video, 0.6);
        Assert.Equal(new[] { 0, 1, 2 }, made.Fit.Samples.OrderBy(s => s));
        Assert.True(made.Fit.Fits);
        Assert.InRange(made.Planned.Max() - made.Planned.Min(), 0, SizeFit.Step);
        Assert.Equal((3, 0), (made.Coded, made.Rounds));
    }

    [Fact]
    public void Qualities_go_in_steps_from_the_lowest_one_up()
    {
        for (double share = 0.95; share > 0.2; share -= 0.05)
            Assert.All(Render(Mix(20, Lesson, Cards), share).Planned, q => Assert.True(q == 90 || (q - 25) % SizeFit.Step == 0, $"{q}"));
    }

    [Fact]
    public void What_cannot_fit_is_made_at_the_lowest_quality_and_that_is_said()
    {
        var made = Render(Mix(10, Lesson, Code), 0.1);
        Assert.False(made.Fit.Fits);
        Assert.All(Enumerable.Range(0, 10), i => Assert.Equal(25, made.Fit[i]));
        Assert.Equal((25, 25), made.Fit.Used);
        Assert.Contains("Even at quality 25", SizeLimit.Quality(8, 90, 25, 25, fits: false));
        // A video made at a lower quality from the start never gets a better one, nor a lower.
        Assert.Equal((20, 20), Render(Mix(6, Lesson), 0.5, usual: 20).Fit.Used);
    }

    [Fact]
    public void A_coder_whose_pieces_say_their_quality_gets_one_quality_for_all()
    {
        foreach (int pieces in new[] { 3, 9, 50 })
        {
            var made = Render(Mix(pieces, Lesson, Cards, Code), 0.55, same: true);
            Assert.True(made.Fit.Fits);
            Assert.Single(Enumerable.Range(0, pieces).Select(i => made.Fit[i]).Distinct());
        }
    }

    [Fact]
    public void Odd_coders_do_not_keep_it_busy_for_ever()
    {
        var video = Mix(8, Lesson);
        // One that takes no notice of the quality, and one that makes lower qualities larger now and then.
        Assert.False(Render(video, 0.5, coder: (i, _) => 100_000 + i).Fit.Fits);
        var odd = Render(video, 0.5, coder: (i, q) => (long)(Coded(Lesson, 6, i, q) * (q % 7 == 0 ? 1.6 : 1)));
        Assert.True(odd.Fit.Fits);
        // Empty pieces and hardly any room.
        Assert.False(Render(video, 0, coder: (_, _) => 0).Fit.Fits);
        Assert.Throws<ArgumentException>(() => new SizeFit(Array.Empty<(long, int)>(), 90, 1));
    }

    [Theory]
    [InlineData(null, 600, 1, 2, 192_000u)]
    [InlineData(null, 600, 1, 1, 128_000u)]
    [InlineData(100.0, 600, 1, 2, 192_000u)]   // 14 of 100 MB
    [InlineData(38.0, 600, 1, 2, 160_000u)]
    [InlineData(30.0, 600, 1, 2, 128_000u)]
    [InlineData(10.0, 600, 1, 2, 96_000u)]
    [InlineData(10.0, 600, 1, 1, 96_000u)]
    [InlineData(100.0, 600, 3, 2, 128_000u)]   // three languages share the third
    public void The_sound_takes_a_third_of_the_file_at_most_while_speech_stays_clear(double? megabytes, double seconds, int tracks, int channels, uint rate) =>
        Assert.Equal(rate, SizeLimit.SoundRate(megabytes, seconds, tracks, channels));

    [Fact]
    public void A_file_for_listening_gives_all_its_room_to_the_sound() =>
        Assert.Equal(160_000u, SizeLimit.SoundRate(13, 600, 1, 2, 0.95));

    [Fact]
    public void Sizes_are_told_so_that_a_file_over_the_limit_never_looks_like_the_limit()
    {
        Assert.Equal("25 MB", SizeLimit.Size(25_000_000));
        Assert.Equal("25.1 MB", SizeLimit.Size(25_000_001));
        Assert.Equal("24.7 MB", SizeLimit.Size(24_612_000));
        Assert.Equal("7.95 MB", SizeLimit.Size(7_945_000));
        Assert.Equal("0.5 MB", SizeLimit.Size(500_000));
        Assert.Equal("The file takes 24.7 MB of the 25 MB allowed.", SizeLimit.Result(24_612_000, 25));
        Assert.Equal("The file takes 25.1 MB, more than the 25 MB allowed.", SizeLimit.Result(25_000_001, 25));
        Assert.Equal("To stay within 25 MB, the picture was coded at quality 62 to 66 instead of 90.", SizeLimit.Quality(25, 90, 62, 66, true));
        Assert.Contains("quality 31 instead of 90. Soft backgrounds may show blocks", SizeLimit.Quality(25, 90, 31, 31, true));
    }

    private static VideoComposition Read(string encoding, string more = "") => VideoComposition.FromJson(
        $$"""{ "schema": "clicktrail.video.v1", "title": "A small file", "encoding": {{encoding}}, "scenes": [ { "kind": "card", "title": "One", "narration": "Hello." } ]{{more}} }""");

    [Fact]
    public void The_size_is_read_from_the_file_checked_and_kept_by_the_ready_made_versions()
    {
        var c = Read("""{ "megabytes": 25 }""");
        Assert.Equal(25, c.Encoding!.Megabytes);
        Assert.DoesNotContain(c.Validate(), p => p.Contains("encoding"));
        foreach (var wrong in new[] { "0", "-3", "0.4", "1e9" })
            Assert.Contains(Read($$"""{ "megabytes": {{wrong}} }""").Validate(), p => p.StartsWith("\"encoding.megabytes\""));
        Assert.Equal(25, DeliveryPresets.Apply(c, DeliveryPresets.Find("square")!).Encoding!.Megabytes);
        Assert.Equal(25, DeliveryPresets.Apply(c, DeliveryPresets.Find("slower")!).Encoding!.Megabytes);
        Assert.Null(DeliveryPresets.Apply(Read("{}"), DeliveryPresets.Find("long")!).Encoding!.Megabytes);
    }

    [Fact]
    public void The_version_for_a_mail_is_small_in_size_and_picture_and_keeps_its_shape()
    {
        var mail = DeliveryPresets.Find("email")!;
        var c = DeliveryPresets.Apply(Read("""{ "codec": "hevc", "quality": 80 }"""), mail);
        Assert.Equal(((1280, 720), VideoCodec.H264, 80, 18.0), (c.Size, c.Encoding!.Codec, c.Encoding.Quality, c.Encoding.Megabytes));
        var upright = DeliveryPresets.Apply(DeliveryPresets.Apply(Read("""{ "megabytes": 9 }"""), DeliveryPresets.Find("portrait")!), mail);
        Assert.Equal(((720, 900), 9.0), (upright.Size, upright.Encoding!.Megabytes));
        // One that is small already keeps its size.
        Assert.Equal((640, 480), DeliveryPresets.Apply(Read("{}", """, "canvas": { "resolution": "VGA" }"""), mail).Size);
        Assert.DoesNotContain(c.Validate(), p => p.Contains("canvas"));
    }

    [Fact]
    public void A_sound_that_leaves_no_room_for_the_picture_is_told_before_anything_is_made()
    {
        Assert.Null(SizeLimit.Problem(Read("{}"), 7200));
        Assert.Null(SizeLimit.Problem(Read("""{ "megabytes": 25 }"""), 600));
        string wrong = SizeLimit.Problem(Read("""{ "megabytes": 10 }"""), 600)!;
        Assert.Contains("The file may take 10 MB, and its sound alone needs about 7.2 MB: ", wrong);
        Assert.EndsWith("make a shorter video.", wrong);
        Assert.Contains("for 3 sound tracks", SizeLimit.Problem(Read("""{ "megabytes": 25 }""", """, "languages": [ { "code": "fr" }, { "code": "de" } ]"""), 600));
    }

    [Fact]
    public void A_playlist_can_ask_for_it_once_for_all_its_videos()
    {
        var list = VideoPlaylist.FromJson("""
            { "schema": "clicktrail.playlist.v1", "defaults": { "encoding": { "megabytes": 40, "quality": 80 } }, "videos": [
              { "title": "One", "scenes": [ { "kind": "card", "title": "One" } ] },
              { "title": "Two", "encoding": { "megabytes": 20 }, "scenes": [ { "kind": "card", "title": "Two" } ] } ] }
            """);
        Assert.Equal((40.0, 80), (list.Videos[0].Encoding!.Megabytes, list.Videos[0].Encoding!.Quality));
        Assert.Equal((20.0, 80), (list.Videos[1].Encoding!.Megabytes, list.Videos[1].Encoding!.Quality));
    }

    [Fact]
    public void The_window_and_the_command_line_say_when_a_video_is_being_made_to_fit()
    {
        Assert.Equal("fitting the file size: frame 1,200 of 3,000, 40%, about 3 min left", RenderProgressText.Text(RenderProgressText.Fitting, "frames", 1200, 3000, TimeSpan.FromSeconds(120)));
        Assert.StartsWith("Fitting the file size: 1,200 of 3,000 frames (40%)", RenderProgressWriter.Line(RenderProgressText.Fitting, "frames", 1200, 3000, TimeSpan.FromSeconds(120)));
    }
}
