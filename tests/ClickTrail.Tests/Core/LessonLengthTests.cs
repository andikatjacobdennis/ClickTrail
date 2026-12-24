using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Advice on how long a lesson is, how fast it goes and how many new words it brings, for the people it is for.</summary>
public sealed class LessonLengthTests
{
    /// <summary>A lesson of scenes that last a minute each; some start a chapter.</summary>
    private static CompositionTimeline Lesson(string? level, int minutes, Func<int, string?>? chapter = null, Func<int, string?>? says = null, double voice = 40, params KeyTerm[] terms)
    {
        var c = new VideoComposition { Title = "Queues", Level = level, Terms = terms.ToList(), Canvas = { Resolution = "VGA", Fps = 15 } };
        for (int i = 0; i < minutes; i++)
            c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Card " + i, Seconds = 60, Chapter = chapter?.Invoke(i), Narration = says?.Invoke(i), Transition = TransitionKind.Cut });
        return new CompositionTimeline(c, c.Scenes.Select((s, i) => (s, i)).Where(x => x.s.Narration is not null).ToDictionary(x => x.i, _ => voice));
    }

    [Theory]
    [InlineData("Beginner", LessonLevel.Beginner)]
    [InlineData("for beginners", LessonLevel.Beginner)]
    [InlineData("Intermediate", LessonLevel.Middle)]
    [InlineData("ADVANCED", LessonLevel.Advanced)]
    [InlineData("Class 9", LessonLevel.NotSaid)]
    [InlineData(null, LessonLevel.NotSaid)]
    public void The_level_is_read_from_the_video(string? level, LessonLevel read) => Assert.Equal(read, LessonLength.For(level).Level);

    [Fact]
    public void A_long_lesson_is_best_split_where_a_chapter_starts_near_the_middle()
    {
        var t = Lesson("Beginner", 24, i => i switch { 0 => "Start", 6 => "Adding", 13 => "Taking *away*", 21 => "Mistakes", _ => null });
        var note = Assert.Single(LessonLength.Notes(t));
        Assert.Equal((13, "length"), (note.Scene, note.Kind));
        Assert.Equal("The lesson is 24:00 long: beginners follow 12 minutes at a time better. A good place to split it is 13:00, before “Taking away”.", note.Text);
        // The same lesson suits advanced viewers as it is.
        Assert.Empty(LessonLength.Notes(Lesson("Advanced", 24)));
        Assert.Empty(LessonLength.Notes(Lesson("Beginner", 12)));

        // Three parts, one chapter for the first; the second is split before a scene.
        var three = Lesson("Beginner", 36, i => i is 0 or 11 ? "Part " + i : null);
        Assert.Equal(new[] { 11, 24 }, LessonLength.Splits(three, 3));
        Assert.Contains("Good places to split it are 11:00, before “Part 11” and 24:00, before scene 25.", Assert.Single(LessonLength.Notes(three)).Text, StringComparison.Ordinal);
        // A lesson that is one long scene can only be told how to end a part.
        var one = new VideoComposition { Level = "Beginner", Canvas = { Resolution = "VGA", Fps = 15 } };
        for (int i = 0; i < 2; i++) one.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "x", Seconds = i == 0 ? 600 : 599 });
        one.Scenes[1].Role = "outro";
        one.Scenes.Insert(0, new Scene { Kind = SceneKind.Card, Title = "y", Seconds = 30 });
        Assert.Contains("End one part where one idea is finished", Assert.Single(LessonLength.Notes(new CompositionTimeline(one)), n => n.Kind == "length" || true).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_voice_too_fast_for_the_level_is_told_how_much_slower_to_go()
    {
        // 120 words in 40 seconds: 180 words a minute.
        string words = string.Join(" ", Enumerable.Repeat("word", 120)) + ".";
        var fast = Lesson("Beginner", 2, says: _ => words);
        Assert.Equal(180, LessonLength.WordsPerMinute(fast)!.Value, 1);
        var note = Assert.Single(LessonLength.Notes(fast));
        Assert.Equal("The voice goes at about 180 words a minute: for beginners, about 135 is easier to follow (\"voice\": { \"pace\": 0.75 }, or shorter sentences).", note.Text);
        Assert.Empty(LessonLength.Notes(Lesson("Advanced", 2, says: _ => words)));
        // The author's own pace is checked elsewhere, and a few words say nothing about it.
        fast.Composition.Voice.WordsPerMinute = 180;
        Assert.Empty(LessonLength.Notes(fast));
        Assert.Null(LessonLength.WordsPerMinute(Lesson("Beginner", 1, says: _ => "Hello there.")));
    }

    [Fact]
    public void New_words_that_come_all_at_once_are_named()
    {
        var terms = new[] { "queue", "stack", "head", "tail", "node" }.Select(w => new KeyTerm { Term = w, Meaning = "what it is" }).ToArray();
        string Says(int i) => i == 0 ? "A queue is no stack, it has a head and a tail." : i == 3 ? "Each one is a node." : "Nothing new is said here.";
        var note = Assert.Single(LessonLength.Notes(Lesson("Beginner", 4, says: Says, terms: terms)));
        Assert.Equal((0, "terms"), (note.Scene, note.Kind));
        Assert.StartsWith("4 new terms come within a minute, from 0:0", note.Text, StringComparison.Ordinal);
        Assert.Contains("(queue, stack, head and tail): for beginners, 2 at a time is enough.", note.Text, StringComparison.Ordinal);
        Assert.Empty(LessonLength.Notes(Lesson("Advanced", 4, says: Says, terms: terms)));

        var summary = LessonLength.Summary(Lesson("Beginner", 4, says: Says, terms: terms));
        Assert.Equal("4:00 long, 5 new terms — comfortable for beginners (up to 12 min at a time, about 135 words a minute, 2 new terms within a minute)", summary);
        Assert.Contains("give the video a \"level\"", LessonLength.Summary(Lesson(null, 4)), StringComparison.Ordinal);
    }
}
