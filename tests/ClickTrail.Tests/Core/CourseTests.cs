using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A playlist as a course: each video's place, terms that come back, questions at chapter ends, exercises, and what goes with an upload.</summary>
public class CourseTests
{
    private static readonly string Lesson = """
        {
          "schema": "clicktrail.video.v1", "title": "Value types", "level": "beginner", "url": "https://videos.example/watch?v=abc", "question": "Which one do you use most?",
          "tools": ["A code editor", "Version 10 of the tools"], "needs": ["Variables"],
          "goals": { "items": ["Copy a value", "Find a boxed value"] },
          "terms": [
            { "term": "Boxing", "meaning": "A value copied into an object on the heap." },
            { "term": "Unboxing", "meaning": "The value copied back out of its box." },
            { "term": "Stack", "meaning": "Where a method keeps its own variables." }
          ],
          "exercises": [
            { "title": "Count the boxes", "level": "hard", "task": "Find every box in this loop." },
            { "title": "Copy a struct", "level": "easy", "task": "Copy it and change the copy.", "steps": ["Make a struct.", "Copy it.", "Change the copy."], "start": "struct P { }", "solution": "var b = a;", "language": "csharp", "fileName": "Copy.cs" }
          ],
          "scenes": [
            { "kind": "card", "role": "intro", "title": "Value types", "seconds": 3 },
            { "kind": "code", "chapter": "Boxing", "chapterLevel": "easy", "title": "Program.cs", "language": "csharp", "code": "int n = 5;\nobject o = n;", "seconds": 14,
              "narration": "Boxing copies the number to the heap. Here the stack holds a link.", "links": [ { "text": "Boxing in full", "url": "https://docs.example/boxing" } ] },
            { "kind": "code", "chapter": "Unboxing", "chapterLevel": "hard", "language": "csharp", "code": "long x = (int)o;", "wrong": "long x = (long)o;", "seconds": 14, "mistake": "Unboxing to another type",
              "narration": "Unboxing copies it back. Name the exact type first." },
            { "kind": "card", "role": "outro", "title": "Thanks", "seconds": 3 }
          ]
        }
        """;

    private static VideoComposition Made(string change = "", string with = "") => VideoComposition.FromJson(change.Length == 0 ? Lesson : Lesson.Replace(change, with, StringComparison.Ordinal));

    private static CompositionTimeline Laid(VideoComposition c) => new(Restructure.Apply(c), Pacing.EstimatedNarration(Restructure.Apply(c)));

    private static VideoPlaylist Course(string settings, int videos = 5)
    {
        var all = string.Join(",", Enumerable.Range(1, videos).Select(n => $$"""
            { "title": "Lesson {{n}}", "terms": [ { "term": "Term {{n}}a", "meaning": "Meaning {{n}}a." }, { "term": "Term {{n}}b", "meaning": "Meaning {{n}}b." } ],
              "scenes": [ { "kind": "card", "role": "intro", "title": "Lesson {{n}}", "seconds": 3 }, { "kind": "card", "title": "Body", "chapter": "Body", "narration": "Term {{n}}a and term {{n}}b.", "seconds": 5 } ] }
            """));
        return VideoPlaylist.FromJson($$"""{ "schema": "clicktrail.playlist.v1", "title": "All about terms", "course": {{settings}}, "videos": [ {{all}} ] }""");
    }

    [Fact]
    public void Each_video_of_a_course_says_where_it_is_and_what_is_known()
    {
        var p = Course("""{ "place": true, "known": ["How to start"] }""", 8);
        Assert.Empty(p.Validate());
        Assert.Equal((1, 8), (p.Videos[0].Place!.Number, p.Videos[0].Place!.Of!.Value));
        Assert.Equal(new[] { "How to start" }, p.Videos[0].Place!.Known);
        // The last five videos before it, no more.
        Assert.Equal(new[] { "Lesson 3", "Lesson 4", "Lesson 5", "Lesson 6", "Lesson 7" }, p.Videos[7].Place!.Known);

        var card = Restructure.Apply(p.Videos[7]).Scenes[1];
        Assert.Equal("What you know so far", card.Title);
        Assert.Equal("Video 8 of 8", card.Subtitle);
        Assert.True(card.Ticks);
        Assert.Equal(8, card.Elements!.Count);
        Assert.Empty(Restructure.Apply(p.Videos[7]).Validate());
    }

    [Fact]
    public void A_playlist_that_is_part_of_a_longer_course_counts_on()
    {
        var p = Course("""{ "place": true, "first": 11, "of": 40 }""", 3);
        Assert.Equal(new[] { 11, 12, 13 }, p.Videos.Select(v => v.Place!.Number));
        Assert.Equal("Video 11 of 40", Restructure.Apply(p.Videos[0]).Scenes[1].Title);
        Assert.Contains(Course("""{ "place": true, "first": 39, "of": 40 }""", 3).Validate(), m => m.Contains("course.of"));
    }

    [Fact]
    public void Terms_come_back_after_one_three_and_seven_videos()
    {
        var p = Course("""{ "recall": true }""", 9);
        Assert.Null(p.Videos[0].Recall);
        Assert.Equal(new[] { "Term 1a" }, p.Videos[1].Recall!.Terms.Select(t => t.Term));
        // Video 9: one from video 8, another from video 6, a third from video 2; each time a video comes back, its next term.
        Assert.Equal(new[] { "Term 8a", "Term 6b", "Term 2a" }, p.Videos[8].Recall!.Terms.Select(t => t.Term));
        Assert.Equal("Video 6: Lesson 6", p.Videos[8].Recall!.Terms[1].From);
        Assert.All(p.Videos.Skip(1), v => Assert.All(v.Recall!.Terms, t => Assert.DoesNotContain(t.Meaning, t.Others!)));

        var made = Restructure.Apply(p.Videos[8]);
        var asked = made.Scenes.Where(s => s.Choices is { Count: > 0 }).ToList();
        Assert.Equal(3, asked.Count);
        Assert.StartsWith("Do you remember?", asked[0].Subtitle);
        Assert.All(asked, s => Assert.InRange(s.Answer!.Value, 1, s.Choices!.Count));
        Assert.Empty(made.Validate());
        // The right answer is not always in the same place.
        Assert.True(asked.Select(s => s.Answer).Distinct().Count() > 1);
    }

    [Fact]
    public void What_a_video_sets_itself_stays()
    {
        var p = VideoPlaylist.FromJson("""
            { "course": { "place": true, "recall": true, "quizzes": true }, "videos": [
              { "title": "One", "terms": [ { "term": "A", "meaning": "a." }, { "term": "B", "meaning": "b." } ], "scenes": [ { "kind": "card", "title": "x", "seconds": 3 } ] },
              { "title": "Two", "place": { "number": 7 }, "recall": { "terms": [ { "term": "C", "meaning": "c.", "others": ["d."] } ], "at": "start" }, "scenes": [ { "kind": "card", "role": "intro", "title": "Two", "seconds": 3 }, { "kind": "card", "title": "y", "seconds": 3 } ] } ] }
            """);
        Assert.Equal(7, p.Videos[1].Place!.Number);
        Assert.Equal("C", Assert.Single(p.Videos[1].Recall!.Terms).Term);
        Assert.NotNull(p.Videos[0].Quizzes);
        Assert.Null(p.Videos[1].Quizzes);   // no terms to ask about
        // Asked at the start: after the intro and the place card.
        var scenes = Restructure.Apply(p.Videos[1]).Scenes;
        Assert.Equal(new[] { "Two", "Video 7", "What does *C* mean?", "y" }, scenes.Select(s => s.Title));
    }

    [Fact]
    public void A_question_ends_each_chapter_with_its_own_terms()
    {
        var c = Made("\"goals\"", "\"quizzes\": { \"say\": true }, \"goals\"");
        var made = Restructure.Apply(c);
        Assert.Empty(made.Validate());
        var cards = made.Scenes.Where(s => s.Subtitle?.StartsWith("Quick check", StringComparison.Ordinal) == true).ToList();
        Assert.Equal(new[] { "What does *Boxing* mean?", "What does *Unboxing* mean?" }, cards.Select(s => s.Title));
        Assert.Equal("Quick check · Boxing", cards[0].Subtitle);
        Assert.Equal("A value copied into an object on the heap.", cards[0].Choices![cards[0].Answer!.Value - 1]);
        Assert.Equal("What does Boxing mean?", cards[0].Narration);
        // The question is before the next chapter starts.
        Assert.Equal(made.Scenes.FindIndex(s => s.Chapter == "Unboxing") - 1, made.Scenes.IndexOf(cards[0]));
        // Made again, it is the same.
        Assert.Equal(cards.Select(s => s.Answer), Restructure.Apply(c).Scenes.Where(s => s.Choices is not null).Select(s => s.Answer));
    }

    [Fact]
    public void A_chapter_that_already_asks_gets_no_second_question()
    {
        var c = Made("\"goals\"", "\"quizzes\": {}, \"goals\"");
        c.Scenes[1].Choices = null;
        c.Scenes.Insert(2, new Scene { Kind = SceneKind.Card, Title = "Ready?", Choices = new() { "Yes", "No" }, Answer = 1, Seconds = 4 });
        Assert.Equal(new[] { "Ready?", "What does *Unboxing* mean?" }, Restructure.Apply(c).Scenes.Where(s => s.Choices is not null).Select(s => s.Title));
    }

    [Fact]
    public void Exercises_are_listed_easiest_first_before_the_end()
    {
        var c = Made();
        Assert.Equal(new[] { "Copy a struct", "Count the boxes" }, Courses.Graded(c).Select(e => e.Title));
        var made = Restructure.Apply(c);
        var card = Assert.Single(made.Scenes, s => s.Title == "Your turn");
        Assert.Equal(new[] { "Copy a struct (easy)", "Count the boxes (hard)" }, card.Points.Select(p => p.Text));
        Assert.Equal("Exercises", card.Chapter);
        Assert.Equal(made.Scenes.Count - 1, made.Scenes.FindIndex(s => s.Role == "outro"));
        Assert.Equal(made.Scenes.FindLastIndex(s => s.Kind == SceneKind.Code) + 1, made.Scenes.IndexOf(card));
        // In a video without chapters it starts none: one chapter alone is worse than none.
        foreach (var s in c.Scenes) (s.Chapter, s.ChapterLevel, s.Links) = (null, null, null);
        Assert.Null(Restructure.Apply(c).Scenes.Single(s => s.Title == "Your turn").Chapter);
    }

    [Fact]
    public void Chapters_say_how_hard_they_are()
    {
        var t = Laid(Made());
        Assert.Contains("Boxing (easy)", t.Timestamps());
        Assert.Contains("Unboxing (hard)", t.Timestamps());
        Assert.Contains(Made("\"chapterLevel\": \"easy\"", "\"chapterLevel\": \"tricky\"").Validate(), p => p.Contains("chapterLevel"));
    }

    [Fact]
    public void The_description_says_what_is_needed_and_what_to_read()
    {
        var c = Made();
        string text = PublishSheet.Description(c, Laid(c));
        Assert.Contains("What you need\n- A code editor\n- Version 10 of the tools\n- To know first: Variables", text);
        Assert.Contains("To read\nBoxing, Boxing in full: https://docs.example/boxing", text);
        Assert.True(text.IndexOf("Chapters", StringComparison.Ordinal) < text.IndexOf("To read", StringComparison.Ordinal));
    }

    [Fact]
    public void The_comment_to_pin_has_chapters_answers_and_the_question()
    {
        var c = Made("\"goals\"", "\"quizzes\": {}, \"goals\"");
        var t = Laid(c);
        string comment = PublishSheet.Comment(t.Composition, t)!;
        Assert.StartsWith("Chapters\n", comment);
        Assert.Contains("Answers to the questions (try them first)\n1. ", comment);
        Assert.Contains("A value copied into an object on the heap.", comment);
        Assert.EndsWith("Which one do you use most?\n", comment);
        // Nothing beyond the chapters: no comment.
        var plain = VideoComposition.FromJson("""{ "title": "Plain", "scenes": [ { "kind": "card", "title": "x", "chapter": "One", "seconds": 12 } ] }""");
        Assert.Null(PublishSheet.Comment(plain, Laid(plain)));
    }

    [Fact]
    public void A_link_opens_the_video_at_its_moment()
    {
        Assert.Equal("https://videos.example/watch?v=abc&t=125s", Courses.LinkAt("https://videos.example/watch?v=abc", 125.8));
        Assert.Equal("https://videos.example/abc?t=0s", Courses.LinkAt("https://videos.example/abc", -1));
        Assert.Null(Courses.LinkAt(null, 5));
    }

    [Fact]
    public void Common_mistakes_and_exercises_are_on_the_cheat_sheet()
    {
        var c = Made();
        var mistake = Assert.Single(Handouts.Mistakes(c));
        Assert.Equal("Unboxing to another type", mistake.What);
        Assert.Equal("long x = (long)o;", mistake.Wrong);
        var sheet = Handouts.CheatSheet(c);
        string all = string.Join("\n", sheet.Select(s => s.Heading + "\n" + string.Join("\n", s.Items.Select(i => i.Label + "\n" + i.Text + "\n" + i.Code))));
        Assert.Contains("Common mistakes", all);
        Assert.Contains("Exercises", all);
        Assert.Contains("Copy a struct", all);
        // The first one is worked through; the others only ask.
        Assert.Contains("Change the copy.", all);
    }

    [Fact]
    public void Wrong_course_settings_are_named()
    {
        Assert.Contains(Made("https://videos.example/watch?v=abc", "videos.example").Validate(), p => p.Contains("\"url\""));
        Assert.Contains(Made("\"level\": \"hard\", \"task\"", "\"level\": \"nasty\", \"task\"").Validate(), p => p.Contains("Exercise 1"));
        Assert.Contains(Made("https://docs.example/boxing", "docs/boxing").Validate(), p => p.Contains("not a full web address"));
        Assert.Contains(Made("\"goals\"", "\"place\": { \"number\": 5, \"of\": 2 }, \"goals\"").Validate(), p => p.Contains("\"place\""));
        Assert.Contains(Made("\"goals\"", "\"recall\": { \"terms\": [ { \"term\": \"A\", \"meaning\": \"b\" } ] }, \"goals\"").Validate(), p => p.Contains("others"));
        Assert.Empty(Made().Validate());
    }

    // ------------------------------------------------------------------------------------------------ titles, shorts, revision

    [Fact]
    public void Titles_to_choose_from_are_short_and_say_the_subject_first()
    {
        var c = Made();
        var ideas = TitleIdeas.For(c, Laid(c));
        Assert.True(ideas.Titles.Count >= 4);
        Assert.All(ideas.Titles, t => Assert.InRange(t.Length, 10, PublishSheet.TitleShown));
        Assert.Contains("Value types in C#, explained step by step", ideas.Titles);
        Assert.Contains("Value types in C# for beginners", ideas.Titles);
        Assert.Contains("How to copy a value in C#", ideas.Titles);
        Assert.All(ideas.Openings, o => Assert.InRange(o.Length, 10, PublishSheet.AboveMore));
        Assert.Contains("Value types in C#, step by step: copy a value and find a boxed value.", ideas.Openings);
        // "Lesson 4: Value types" is about value types, not about lesson 4.
        c.Title = "Lesson 4: Value types";
        Assert.All(TitleIdeas.For(c, Laid(c)).Titles.Where(t => !t.StartsWith("How", StringComparison.Ordinal)), t => Assert.StartsWith("Value types", t));
    }

    [Fact]
    public void The_publish_sheet_offers_the_other_titles_and_checks_the_files()
    {
        var c = Made();
        var t = Laid(c);
        string sheet = PublishSheet.Sheet(c, t, PublishSheet.Description(c, t), "lesson.description.txt", new[]
        {
            new PublishSheet.UploadFile("lesson.mp4", "video", 50_000_000), new PublishSheet.UploadFile("lesson.thumbnail.png", "thumbnail", 3_000_000, 640, 360), new PublishSheet.UploadFile("lesson.srt", "captions", 2000),
        });
        Assert.Contains("Upload checklist", sheet);
        Assert.Contains("Other titles to choose from", sheet);
        Assert.Contains("lesson.thumbnail.png", sheet);
        Assert.Contains("Value types in C# for beginners", sheet);
    }

    [Fact]
    public void Good_shorts_are_a_mistake_a_question_or_an_idea_drawn()
    {
        var c = VideoComposition.FromJson("""
            { "title": "Loops", "scenes": [
              { "kind": "card", "role": "intro", "title": "Loops", "seconds": 4 },
              { "kind": "card", "title": "Why loops", "chapter": "Why", "narration": "Work that repeats is what computers do best.", "seconds": 20 },
              { "kind": "code", "title": "Off by one", "chapter": "Mistakes", "language": "csharp", "code": "i < n", "wrong": "i <= n", "mistake": "One step too many", "narration": "A loop that runs once too often reads past the end.", "seconds": 24 },
              { "kind": "diagram", "title": "The loop", "chapter": "Inside", "nodes": [ { "id": "a", "title": "Test" }, { "id": "b", "title": "Work" } ], "edges": [ { "from": "a", "to": "b" } ], "narration": "Every loop tests, works and moves on.", "seconds": 25 },
              { "kind": "code", "language": "csharp", "code": "while (true) { }", "narration": "So this one never ends.", "seconds": 70 },
              { "kind": "card", "role": "outro", "title": "Thanks", "seconds": 4 } ] }
            """);
        var found = ShortIdeas.Find(Laid(c));
        Assert.Equal((3, 3), (found[0].FirstScene, found[0].LastScene));
        Assert.Equal("One step too many", found[0].Title);
        Assert.Contains("mistake", found[0].Why);
        Assert.Contains(found, f => f.FirstScene == 4 && f.Why == "an idea drawn");
        Assert.All(found, f => Assert.InRange(f.Seconds, ShortIdeas.Least, ShortIdeas.Most));
        Assert.DoesNotContain(found, f => f.LastScene == 5);     // too long, and "So this one" needs what came before
        // None share a scene.
        Assert.Equal(found.Count, found.SelectMany(f => Enumerable.Range(f.FirstScene, f.LastScene - f.FirstScene + 1)).GroupBy(n => n).Count(g => g.Count() == 1) - found.Sum(f => f.LastScene - f.FirstScene));
    }

    [Fact]
    public void A_revision_copy_keeps_each_chapters_key_scenes()
    {
        var c = VideoComposition.FromJson("""
            { "title": "Lists", "terms": [ { "term": "Capacity", "meaning": "The room a list has." }, { "term": "Count", "meaning": "The items it holds." } ], "goals": { "items": ["Use a list"] }, "cheatSheet": true, "scenes": [
              { "kind": "card", "role": "intro", "title": "Lists", "seconds": 4 },
              { "kind": "card", "title": "Think back", "chapter": "Room", "narration": "Remember arrays?", "seconds": 20 },
              { "kind": "code", "language": "csharp", "code": "var a = new List<int>();", "narration": "Make a list.", "seconds": 20 },
              { "kind": "code", "language": "csharp", "code": "var a = new List<int>();\na.Add(5);", "narration": "Its capacity grows, and its count too.", "seconds": 20 },
              { "kind": "card", "title": "Which is bigger?", "choices": ["Count", "Capacity"], "answer": 2, "seconds": 10 },
              { "kind": "card", "title": "Speed", "chapter": "Speed", "narration": "Adding is quick.", "seconds": 20 },
              { "kind": "structure", "structure": { "type": "list", "items": ["1", "2"] }, "narration": "The items stand side by side.", "seconds": 20 },
              { "kind": "card", "role": "outro", "title": "Thanks", "seconds": 4 } ] }
            """);
        var notes = new List<string>();
        var short_ = Revision.Cut(c, notes);
        Assert.Empty(short_.Validate());
        Assert.Equal("Lists (revision)", short_.Title);
        // The finished code and the picture, each the start of its chapter now; no question, no unfinished code.
        Assert.Equal(new[] { 4, 7 }, short_.Scenes.Where(s => s.Number is not null).Select(s => s.Number!.Value));
        Assert.Equal(new[] { "Room", "Speed" }, short_.Scenes.Where(s => s.Chapter is not null).Select(s => s.Chapter));
        Assert.NotNull(short_.Recap);
        Assert.Null(short_.Goals);
        Assert.False(short_.CheatSheet);
        Assert.Contains("2 of 8 scenes", Assert.Single(notes));
        Assert.True(Laid(short_).Duration < Laid(c).Duration * 0.6);
        // The composition it was made from is as it was.
        Assert.Null(c.Recap);
        Assert.Equal(8, c.Scenes.Count);
        Assert.Throws<InvalidDataException>(() => Revision.Cut(VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "seconds": 3 } ] }"""), notes));
    }
}
