using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClickTrail.Core.Text;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// The list of all texts of the windows, for everybody who translates them. It is made from the built program: run
/// <see cref="The_list_of_texts_is_complete"/> with CT_WORDS_DIR set to src/ClickTrail.Core/Words, and build again.
/// </summary>
public sealed class WordListTests
{
    /// <summary>Where a text is met: a plain name for people who do not know the code, and the classes and files that belong to it.</summary>
    private static readonly (string Place, string Owners)[] Places =
    [
        ("The main window, its menus and messages", "mainwindow MainActions MainWindow RecorderViewModel PillWindow CountdownUi TrackLight ReviewTips CommandPaletteWindow InstanceArguments AppMessages BackgroundWork"),
        ("The review of a guide", "reviewview ReviewView ReviewHeaderViewModel StepViewModel StepEditUi commentdialogwindow CommentOverlayWindow KeptEdits SessionEditor StepNumbers GuideStats GuideCompare ImageImport ReportWindow DragSurface"),
        ("The sentences and the fixed words of saved guides", "StepText TableCell KeyPrints GuideWords ShortcutNames VideoText Composer"),
        ("The settings", "settingsview SettingsViewModel SettingsValidator RecordingOptions PrivacyOptions ClickVisualizationSettings ClickPreview DocumentLook PresetStore GlobalShortcuts TextHelperOptions OrganizationPolicy JsonFileSettingsService Personas"),
        ("Words that find a setting: they are never shown, so write every word that somebody could type", "SettingSearch"),
        ("Keyboard shortcuts", "keysview KeysViewModel shortcutsview ShortcutsViewModel ShortcutCatalog KeyText"),
        ("Names for programs", "namesview NamesViewModel NamesRow NamesUi NamingProfile NamingProfiles"),
        ("The screenshot editor", "screenshotviewerwindow ScreenshotViewerViewModel ScreenshotViewerWindow"),
        ("Saving and opening", "saveseveralview SaveSeveralViewModel SaveSeveralView SaveSeveralUi FormToSave GuideToSave RecordingExporter ExportFormats Win32FileDialogService GuideSaver ProjectFile OldRecorderImport ICompositionWriter"),
        ("Private things in a guide", "PrivacyUi PrivacyFinding SensitiveText PrivacyHiding ScreenHiding"),
        ("A guide or video in other languages", "guidetextview GuideTextViewModel GuideTexts VideoWords"),
        ("The step library", "steplibraryview StepLibraryViewModel KeptStepRow StepLibraryUi StepLibrary KeptSteps"),
        ("The text helper", "TextHelper TextHelpers TextTasks PromptPacks"),
        ("About, the tour and the news", "aboutview AboutViewModel Tour TourWindow WhatsNew UpdateCheck"),
        ("The video editor", "PartNames studioview StudioActions StudioViewModel StudioView TimelineView RenderRows MovementView MovementRow HistoryRow VersionRow SettingRow SceneCard PreviewView StudioWindow StudioKeysWindow KeyRow MoveKeys StudioTimeline StudioEdits CompositionDocument SymbolList Previewer"),
        ("The drawing board", "drawingview DrawingViewModel DrawnRow DrawingPaper DrawingBoard"),
        ("Filming your face, so that a character in the video follows it", "filmingview FilmingViewModel FilmingView FaceCamera"),
        ("Scenes and videos to start from", "SceneGallery VideoTemplates *Family"),
        ("Recording", "RegionPicker ClickOverlayWindow CameraRecorder CameraFile TrackRecorder TrackFiles VideoSources ScreenVideoRecorder ProgramPicture SoundDevices SystemSound WaveInput NoVoiceInput LowLevelInputObservationService ResourcePolicy FootageStudio"),
        ("Making a video", "RenderQueue VideoWriter VideoPieces VideoStudio AnimatedGif RenderProgressWriter RenderProgressText DiskRoom NaturalVoices AudioFiles"),
    ];
    private const string Elsewhere = "Elsewhere";

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Every text once, at the first place where it is met.</summary>
    private static List<(string Place, List<string> Texts)> Listed()
    {
        var places = Places.Select(p => (p.Place, Owners: p.Owners.Split(' '))).Append((Place: Elsewhere, Owners: [])).ToList();
        int Of(string owner)
        {
            int at = places.FindIndex(p => p.Owners.Any(o => o[0] == '*' ? owner.EndsWith(o[1..], StringComparison.Ordinal) : o == owner));
            return at < 0 ? places.Count - 1 : at;
        }
        int Rank(string owner, int place) => Array.IndexOf(places[place].Owners, owner);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var found = AppTexts.All.Select(t => (Place: Of(t.Owner), t.Owner, t.Text)).OrderBy(t => t.Place).ThenBy(t => Rank(t.Owner, t.Place)).Where(t => seen.Add(t.Text)).ToList();
        return places.Select((p, i) => (p.Place, found.Where(t => t.Place == i).Select(t => t.Text).ToList())).Where(p => p.Item2.Count > 0).ToList();
    }

    [Fact]
    public void The_list_of_texts_is_complete()
    {
        var listed = Listed();
        if (Environment.GetEnvironmentVariable("CT_WORDS_DIR") is { Length: > 0 } folder)
        {
            var made = new StringBuilder("{\n  \"schema\": \"clicktrail.words.v1\",\n  \"language\": \"en\",\n  \"name\": \"English\",\n  \"places\": {\n");
            made.AppendJoin(",\n", listed.Select(p => "    " + JsonSerializer.Serialize(p.Place, Plain) + ": [\n" + string.Join(",\n", p.Texts.Select(t => "      " + JsonSerializer.Serialize(t, Plain))) + "\n    ]"));
            File.WriteAllText(Path.Combine(folder, "en.json"), made.Append("\n  }\n}\n").ToString());
            return;
        }
        const string how = " Run this test with CT_WORDS_DIR set to src/ClickTrail.Core/Words, build again, and translate what is new.";
        var kept = WordFile.Texts;
        var texts = listed.SelectMany(p => p.Texts).ToHashSet(StringComparer.Ordinal);
        None("These texts are not in the list for translators yet: ", texts.Except(kept));
        None("These texts are in the list for translators, but the program no longer has them: ", kept.Except(texts));
        static void None(string what, IEnumerable<string> which)
        {
            var all = which.ToList();
            Assert.True(all.Count == 0, what + string.Join(" | ", all.Take(20).Select(t => $"\"{t}\"")) + "." + how);
        }
    }

    [Fact]
    public void No_text_is_translated_that_is_not_in_the_list()
    {
        // These translate a text that is kept in English somewhere else, where it is marked with N. A new one needs that too: then it may stand here.
        string[] known =
        [
            "DocumentLook.get_Title", "GalleryScene.InWords", "HiddenCovers.<Told>b__2_2", "Persona.get_Title", "Preset.get_About", "Preset.get_Title",
            "PrivacyFinding.get_KindText", "PromptPacks.get_Title", "StepText.Describe", "SymbolList.Called", "TExtension.ProvideValue", "VideoTemplate.get_About",
            "VideoTemplate.get_Title",
        ];
        Assert.Equal(known, AppTexts.Unknown.Order(StringComparer.Ordinal));
        Assert.True(AppTexts.All.Count > 2500, $"Only {AppTexts.All.Count} texts were found.");
    }
}
