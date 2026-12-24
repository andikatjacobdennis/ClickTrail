using System.IO;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Guides that ClickTrail writes in another language than English: the sentences of the steps, their details, the documents and the videos.</summary>
public sealed class GuideLanguageTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static RecordedStep Step(string? language, ActionKind action, Action<RecordedStep>? with = null)
    {
        var s = new RecordedStep { Number = 1, Action = action, Language = language, Timestamp = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero) };
        with?.Invoke(s);
        s.Description = StepText.Describe(s);
        return s;
    }

    /// <summary>One step of every kind that has a sentence of its own, with names that no language changes.</summary>
    public static IEnumerable<RecordedStep> EveryKind(string? language)
    {
        foreach (var action in Enum.GetValues<ActionKind>())
        {
            yield return Step(language, action, s => s.KeyChord = "F5");
            yield return Step(language, action, s => (s.KeyChord, s.ApplicationName, s.TargetName, s.TargetPath, s.TargetState, s.DropTargetName) = ("Ctrl+S", "Qqapp", "Qqone", "in “Qqlist”", "not checked", "Qqtwo"));
            yield return Step(language, action, s => (s.KeyChord, s.Command, s.RepeatCount, s.ApplicationName, s.ScrolledDown) = ("Ctrl+S", "save", 3, "Qqapp", true));
        }
        yield return Step(language, ActionKind.Drag, s => s.TargetName = "Qqone");
        yield return Step(language, ActionKind.Drag, s => s.DropTargetName = "Qqtwo");
        yield return Step(language, ActionKind.TypeText, s => s.InspectionNote = TargetNamePolicy.PasswordNote);
        yield return Step(language, ActionKind.TypeText, s => (s.Kept, s.TargetName) = (KeptText.Of(KeptTextKind.Typed, "Qqwords"), "Qqone"));
        yield return Step(language, ActionKind.TypeText, s => s.Kept = KeptText.Of(KeptTextKind.Typed, "Qqwords\nin two lines"));
    }

    // ------------------------------------------------------------------ the sentences

    [Theory]
    [InlineData(ActionKind.LeftClick, "User left-clicked “Save”", "Click “Save”")]
    [InlineData(ActionKind.RightClick, "User right-clicked “Save”", "Right-click “Save”")]
    [InlineData(ActionKind.MiddleClick, "User middle-clicked “Save”", "Middle-click “Save”")]
    [InlineData(ActionKind.DoubleClick, "User double-clicked “Save”", "Double-click “Save”")]
    [InlineData(ActionKind.Drag, "User dragged from “Save”", "Drag “Save”")]
    [InlineData(ActionKind.TypeText, "User typed text in “Save”", "Type text in “Save”")]
    public void English_sentences_are_what_they_were(ActionKind action, string description, string heading)
    {
        var s = Step(null, action, s => (s.TargetName, s.ApplicationName) = ("Save", "Order Desk"));
        Assert.Equal((description + " in Order Desk", heading), (StepText.Describe(s), StepText.Heading(s)));
        // A recording that says it is English is the same.
        s.Language = "en";
        Assert.Equal((description + " in Order Desk", heading), (StepText.Describe(s), StepText.Heading(s)));
    }

    [Fact]
    public void English_puts_the_state_the_times_the_purpose_and_the_place_behind_each_other()
    {
        Assert.Equal("User left-clicked “Bold” in “Format” (it was checked) in Order Desk",
            Step(null, ActionKind.LeftClick, s => (s.TargetName, s.TargetPath, s.TargetState, s.ApplicationName) = ("Bold", "in “Format”", "checked", "Order Desk")).Description);
        Assert.Equal("User left-clicked “File › Save As” in Order Desk",
            Step(null, ActionKind.LeftClick, s => (s.TargetName, s.TargetPath, s.ApplicationName) = ("Save As", "File › Save As", "Order Desk")).Description);
        Assert.Equal("User pressed Ctrl+S 3 times to save in Order Desk",
            Step(null, ActionKind.KeyPress, s => (s.KeyChord, s.RepeatCount, s.Command, s.ApplicationName) = ("Ctrl+S", 3, "Save", "Order Desk")).Description);
        Assert.Equal("Press Ctrl+S to save", StepText.Heading(Step(null, ActionKind.KeyPress, s => (s.KeyChord, s.RepeatCount, s.Command) = ("Ctrl+S", 3, "Save"))));
        Assert.Equal("Scroll down in Order Desk", StepText.Heading(Step(null, ActionKind.MouseWheel, s => (s.ScrolledDown, s.ApplicationName) = (true, "Order Desk"))));
        Assert.Equal("Click in Order Desk", StepText.Heading(Step(null, ActionKind.LeftClick, s => s.ApplicationName = "Order Desk")));
        // What a program calls its own command stands as it is, and a name of its own is not put into small letters.
        Assert.Equal("Press Ctrl+P to PDF", StepText.Heading(Step(null, ActionKind.KeyPress, s => (s.KeyChord, s.Command) = ("Ctrl+P", "PDF"))));
    }

    [Fact]
    public void German_sentences_are_whole_german_sentences()
    {
        static void Says(string description, string heading, ActionKind action, Action<RecordedStep> with)
        {
            var s = Step("de", action, with);
            Assert.Equal((description, heading), (s.Description, StepText.Heading(s)));
        }
        Says("Der Benutzer klickte auf „Save“ in Order Desk", "Klicken Sie auf „Save“", ActionKind.LeftClick, s => (s.TargetName, s.ApplicationName) = ("Save", "Order Desk"));
        Says("Der Benutzer klickte auf „Bold“ in „Format“ (vorher: aktiviert) in Order Desk", "Klicken Sie auf „Bold“", ActionKind.LeftClick,
            s => (s.TargetName, s.TargetPath, s.TargetState, s.ApplicationName) = ("Bold", "in “Format”", "checked", "Order Desk"));
        Says("Der Benutzer drückte Strg+S 3-mal (speichern) in Order Desk", "Drücken Sie Strg+S (speichern)", ActionKind.KeyPress,
            s => (s.KeyChord, s.RepeatCount, s.Command, s.ApplicationName) = ("Ctrl+S", 3, "save", "Order Desk"));
        Says("Der Benutzer tippte „Hello“ in „Name“ in Order Desk", "Tippen Sie „Hello“ in „Name“", ActionKind.TypeText,
            s => (s.Kept, s.TargetName, s.ApplicationName) = (KeptText.Of(KeptTextKind.Typed, "Hello"), "Name", "Order Desk"));
        // A name that somebody gave a command stays; one that ClickTrail knows only in English is left out.
        Says("Der Benutzer drückte F9 (Auftrag buchen)", "Drücken Sie F9 (Auftrag buchen)", ActionKind.KeyPress, s => (s.KeyChord, s.Command) = ("F9", "Auftrag buchen"));
        string rare = ShortcutNames.For(ProgramKind.ClassicIde).Values.First(does => !ShortcutNames.InEveryLanguage.Contains(does));
        Says("Der Benutzer drückte F9", "Drücken Sie F9", ActionKind.KeyPress, s => (s.KeyChord, s.Command) = ("F9", rare));
    }

    public static TheoryData<string> Shipped() => new(WordFile.Shipped);

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Every_kind_of_step_has_a_sentence_in_every_language(string language)
    {
        string[] english = ["User", "Click", "Press", "Type", "Drag", "Scroll", "clicked", "pressed", "typed", "dragged", "scrolled", "times", "Note", "Action", "checked", "it was", "text", "password", "save"];
        foreach (var (here, there) in EveryKind(language).Zip(EveryKind(null)))
        {
            foreach (var (own, plain) in new[] { (here.Description, there.Description), (StepText.Heading(here), StepText.Heading(there)) })
            {
                // "Note" and "Action" are French words too.
                if (language != "fr" || plain is not ("Note" or "Action")) Assert.NotEqual(plain, own);
                // The names stay, each once, and so does the number of times.
                foreach (var name in new[] { "Qqapp", "Qqone", "Qqtwo", "Qqlist", "Qqwords", "F5", "3" }) Assert.True(plain.Split(name).Length == own.Split(name).Length, $"\"{name}\" is not in \"{own}\" as it is in \"{plain}\".");
                Assert.DoesNotContain(english, e => own.Split(' ', '(', ')', ',', '.', '\u00A0').Contains(e, StringComparer.Ordinal) && !(language == "fr" && e is "Note" or "Action") && !(e is "Action" or "text"));
                Assert.DoesNotContain("“Q", language is "de" ? own : "", StringComparison.Ordinal);
                Assert.DoesNotContain("{", own, StringComparison.Ordinal);
                Assert.DoesNotContain("  ", own, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void What_the_recorder_notes_is_shown_in_the_guides_language(string language)
    {
        var session = new RecordingSession { StartedAt = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero), Language = language };
        var words = GuideWords.Of(session);
        Assert.Equal(language, words.Language);
        foreach (var text in GuideWords.Notes.Where(n => n.Length > 8)) Assert.NotEqual(text, words[text]);
        var s = Step(language, ActionKind.LeftClick, s =>
            (s.TargetName, s.TargetControlType, s.TargetPath, s.TargetState, s.RedactedAreas, s.HiddenWhat, s.InspectionNote) =
            ("Qqone", "cell", "in “Qqlist”", "not selected", 2, "field from your list, window of a blacked-out program", "name read from the screen; UI Automation was busy"));
        var told = string.Join("\n", StepDetails.For(s, session.StartedAt, words).Select(d => d.Label + "\t" + d.Value));
        foreach (var english in new[] { "UI element", "(cell)", "in “", "not selected", "field from", "window of", "read from", "was busy", "Pointer", "State", "Redacted" }) Assert.DoesNotContain(english, told, StringComparison.Ordinal);
        Assert.Contains("Qqlist", told, StringComparison.Ordinal);
        // Without words of a language they are what the recorder wrote.
        Assert.Contains("name read from the screen; UI Automation was busy", string.Join("\n", StepDetails.For(s, session.StartedAt).Select(d => d.Value)), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ keys

    [Fact]
    public void Keys_are_written_as_on_the_keyboards_of_the_language()
    {
        var german = LanguageWords.Of("de");
        Assert.Equal("Strg+Umschalt+Entf", KeyPrints.Chord("Ctrl+Shift+Delete", german));
        Assert.Equal("Strg+K, Strg+C", KeyPrints.Chord("Ctrl+K, Ctrl+C", german));
        Assert.Equal("Alt+F4", KeyPrints.Chord("Alt+F4", german));
        Assert.Equal("Win+Druck", KeyPrints.Chord("Win+Print Screen", german));
        Assert.Equal("Bild auf", KeyPrints.Chord("Page Up", german));
        Assert.Equal("Steuerung Umschalt S", KeyPrints.Say("Ctrl+Shift+S", german));
        // In English every name stays, whatever it is.
        Assert.Equal("Ctrl+Endx, Menuet", KeyPrints.Chord("Ctrl+Endx, Menuet", LanguageWords.English));
        Assert.Equal("Strg+Endx, Menuet", KeyPrints.Chord("Ctrl+Endx, Menuet", german));
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void What_the_best_known_keys_do_is_said_in_every_language(string language)
    {
        var words = LanguageWords.Of(language);
        foreach (var kind in new[] { ProgramKind.Other, ProgramKind.Browser, ProgramKind.Files })
            foreach (var (keys, does) in ShortcutNames.For(kind))
            {
                Assert.Contains(does, ShortcutNames.InEveryLanguage);
                Assert.True(words.Find(does) is { Length: > 0 }, $"\"{does}\" ({keys}) has no words in \"{language}\".");
            }
    }

    [Fact]
    public void Every_known_caption_is_met_somewhere() =>
        Assert.DoesNotContain(ShortcutNames.InEveryLanguage, does => !ShortcutNames.IsOurs(does));

    // ------------------------------------------------------------------ a recording

    private async Task<(RecordingSession Session, FileRecordingStore Store)> Recorded(RecorderSettings settings)
    {
        var store = new FileRecordingStore(_dir.Path);
        var chosen = new InMemorySettingsService();
        Assert.Empty(chosen.TryUpdate(settings));
        var input = new FakeInputService();
        var service = new RecordingService(input, new FakeWindows(), new FakeInspector(), new FakeCapture(), new FakeEncoder(), store, chosen, new FakeClock());
        try
        {
            await service.StartAsync();
            input.Current.RightClick();
            return (await service.StopAsync(), store);
        }
        finally { await service.ShutdownAsync(); }
    }

    [Fact]
    public async Task A_recording_is_written_in_the_language_that_is_chosen_for_guides()
    {
        var (session, _) = await Recorded(new RecorderSettings { GuideLanguage = "de" });
        Assert.Equal(("de", "de"), (session.Language, session.Steps[0].Language));
        Assert.Equal("Der Benutzer klickte mit der rechten Maustaste auf „Save“ in Example Editor", session.Steps[0].Description);
        Assert.Equal("Aufgenommene Schritte", session.DisplayTitle);
        // The words come with ClickTrail, so the guide does not have to bring them.
        Assert.Null(session.FixedWords);
    }

    [Fact]
    public async Task Without_a_choice_guides_follow_the_windows_and_english_is_a_choice()
    {
        Assert.Null((await Recorded(new RecorderSettings())).Session.Language);
        try
        {
            AppWords.Try("fr");
            Assert.Equal("fr", new RecorderSettings().LanguageOfGuides);
            Assert.Null(new RecorderSettings { GuideLanguage = "en" }.LanguageOfGuides);
            // A language there are no words for is no reason to write nothing.
            Assert.Null(new RecorderSettings { GuideLanguage = "ja" }.LanguageOfGuides);
        }
        finally { AppWords.Try((string?)null); }
    }

    [Fact]
    public void A_recording_that_ended_with_the_program_keeps_its_language()
    {
        var store = new FileRecordingStore(_dir.Path);
        var session = German();
        store.Create(session);
        foreach (var s in session.Steps) store.AppendStep(session.Id, s);
        File.WriteAllText(Path.Combine(store.SessionFolder(session.Id), FileRecordingStore.MetadataFile), "{\"id\": \"trunc");
        var again = store.Load(session.Id)!;
        Assert.Equal(("de", true), (again.Language, again.RebuiltFromJournal));
        Assert.Equal("Aufgenommene Schritte", again.DisplayTitle);
        Assert.Equal("Drücken Sie Strg+S (speichern)", StepText.Heading(again.Steps[2]));
    }

    // ------------------------------------------------------------------ editing, saving, translating

    private static RecordingSession German()
    {
        var session = new RecordingSession { StartedAt = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero), EndedAt = new DateTimeOffset(2026, 7, 1, 10, 1, 0, TimeSpan.Zero), Language = "de" };
        foreach (var (action, name) in new[] { (ActionKind.LeftClick, "Bestellungen"), (ActionKind.DoubleClick, "Müller"), (ActionKind.KeyPress, "") })
        {
            var s = Step("de", action, s =>
            {
                (s.ApplicationName, s.TargetName) = ("Order Desk", name.Length > 0 ? name : null);
                if (action == ActionKind.KeyPress) (s.KeyChord, s.Command) = ("Ctrl+S", "save");
            });
            s.Number = session.Steps.Count + 1;
            session.Steps.Add(s);
        }
        return session;
    }

    [Fact]
    public void Documents_have_the_words_of_the_guides_language_without_bringing_them()
    {
        var session = German();
        var html = HtmlDocumentWriter.Write(session, new Dictionary<int, string>());
        Assert.Contains("lang=\"de\"", html, StringComparison.Ordinal);
        foreach (var text in new[] { "Aufgenommene Schritte", "Klicken Sie auf „Bestellungen“", "Doppelklicken Sie auf „Müller“", "Drücken Sie Strg+S (speichern)", "Weitere Details" }) Assert.Contains(text, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        var said = System.Net.WebUtility.HtmlDecode(html).Replace("ClickTrail", "", StringComparison.Ordinal);
        foreach (var english in new[] { "Recorded Steps", "User ", "Click", "Additional details", "Screenshot for", "No screenshot", "Made with" }) Assert.DoesNotContain(english, said, StringComparison.Ordinal);
        Assert.False(PdfDocumentWriter.NeedsUnicode(session));
        session.Language = "hi";
        Assert.True(PdfDocumentWriter.NeedsUnicode(session));
    }

    [Fact]
    public void A_note_and_a_changed_text_are_in_the_guides_language()
    {
        var session = German();
        Assert.Equal("de", new ReviewEditor().InsertNote(session, 0, "Achtung")!.Language);
        // The kept text is taken out: the sentence is written again, in German.
        var s = Step("de", ActionKind.TypeText, s => (s.Kept, s.TargetName) = (KeptText.Of(KeptTextKind.Typed, "Hello"), "Name"));
        s.Kept = null;
        Assert.Equal("Der Benutzer tippte Text in „Name“", StepText.Describe(s));
    }

    [Fact]
    public void A_guide_that_is_put_into_a_language_of_clicktrail_is_filled_in_as_far_as_clicktrail_wrote_it()
    {
        var session = German();
        session.Steps[1].Comment = "Mit einem Doppelklick.";
        session.Steps[2].Description = "Nun wird gespeichert.";
        session.Steps[2].DescriptionEdited = true;
        var words = GuideTexts.Collect(session, "fr");
        string Of(string text) => words.Texts.Single(t => t.Text == text).Translation;
        Assert.Equal("Étapes capturées", Of("Recorded Steps"));
        Assert.Equal("Cliquez sur «\u00A0Bestellungen\u00A0»", Of("Klicken Sie auf „Bestellungen“"));
        Assert.Equal("L'utilisateur a double-cliqué sur «\u00A0Müller\u00A0» dans Order Desk", Of("Der Benutzer doppelklickte auf „Müller“ in Order Desk"));
        Assert.Equal("Détails supplémentaires", Of("Additional details"));
        // What a person wrote waits for a person.
        Assert.Equal(("", ""), (Of("Mit einem Doppelklick."), Of("Nun wird gespeichert.")));

        var french = GuideTexts.Translate(session, words);
        Assert.Equal(("fr", "fr", "fr"), (french.Session.Language, french.Session.Steps[0].Language, french.Session.Steps[1].Language));
        Assert.Equal(new[] { "step 2: comment", "step 3: heading", "step 3: what is done" }, french.Left);
        // Back into English, and to a language ClickTrail does not speak.
        Assert.Equal("Click “Bestellungen”", GuideTexts.Collect(session, "en").Texts.Single(t => t.Text == "Klicken Sie auf „Bestellungen“").Translation);
        Assert.All(GuideTexts.Collect(session, "sv").Texts, t => Assert.Equal("", t.Translation));
    }

    // ------------------------------------------------------------------ videos

    [Fact]
    public void A_video_of_a_guide_is_told_in_its_language()
    {
        var session = German();
        Assert.Equal(new[] { "Klicken Sie auf Bestellungen", "Doppelklicken Sie auf Müller", "Drücken Sie Steuerung S (speichern)" }, session.Steps.Select(VideoText.Narration));
        var plan = VideoPlan.Build(session, VideoOptions.Defaults, _ => null);
        Assert.Contains("Schritt 1 – Klicken Sie auf „Bestellungen“", VideoText.Timestamps(plan), StringComparison.Ordinal);

        var draft = Composer.Draft(session, _ => null);
        Assert.Equal("de", draft.Language);
        var told = string.Join("\n", draft.Scenes.SelectMany(s => new[] { s.Title, s.Subtitle, s.Narration }).OfType<string>());
        foreach (var english in new[] { "Step", "That's it", "Click", "Press", "Now", "Next", "First" }) Assert.DoesNotContain(english, told, StringComparison.Ordinal);
        Assert.Contains("Das war's!", told, StringComparison.Ordinal);
        // In English it is told as before, in the presenter's own words.
        session.Language = null;
        Assert.Equal(Personas.Default.Greeting, Composer.Draft(session, _ => null).Scenes[0].Narration);
    }

    [Fact]
    public void A_translated_guides_own_heading_is_what_is_said_for_its_keys()
    {
        var s = Step(null, ActionKind.KeyPress, s => s.KeyChord = "Ctrl+S");
        Assert.Equal("Press Control S", VideoText.Narration(s));
        s.Heading = "Tryck på Ctrl+S";
        Assert.Equal("Tryck på Ctrl+S", VideoText.Narration(s));
    }
}
