using System.Globalization;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Text;

/// <summary>
/// The fixed words of a saved guide ("Additional details", "Step 3 — …"), looked up by their English text: those a guide brings along because it
/// was put into another language, or else ClickTrail's own in the guide's language.
/// </summary>
public sealed partial class GuideWords
{
    /// <summary>Every fixed text of the saved documents; <c>{0}</c> stands for a number, a name or another text.</summary>
    public static IReadOnlyList<string> All { get; } = new[]
    {
        N("Recorded Steps"), N("By {0}"), N("Author"), N("Started"), N("Duration"), N("Operating system"), N("Steps"), N("Step {0} — {1}"), N("Step {0}: {1}"), N("Note"), N("Action"), N("Comment"),
        N("(no comment text)"), N("Additional details"), N("Logo"), N("Screenshot for step {0}"), N("Open screenshot"), N("Page {0} of {1}"), N("Review the recorded steps"),
        N("Steps without a screenshot"), N("Input events not recorded because the recorder was overloaded"),
        N("Parts of this screenshot were redacted."),
        N("No screenshot is available for this step."),
        N("(No screenshot: {0})"),
        N("The screenshot for this step could not be included (the image file is damaged)."),
        N("Made with ClickTrail. Screenshots show what was on the screen; review before sharing."),
        N("This document contains the steps recorded on this computer, with screenshots where available. Screenshots may show other information that was visible on the screen; review them before sharing."),
        N("Screen capture was turned off when this step was recorded."),
        N("This screenshot was not kept because only the most recent screenshots are stored (see Settings)."),
        N("The screenshot was skipped because the recorder was busy processing earlier steps."),
        N("The screen could not be captured."),
        N("The screen could not be captured: {0}."),
        N("Time"), N("Application"), N("Page"), N("Transaction"), N("Version"), N("Process"), N("Window"), N("UI element"), N("(no name)"), N("Path"), N("State"), N("Keys"), N("Command"), N("Drag"),
        N("from {0} to {1}"), N("(onto {0})"), N("Pointer"),
        N("Element id"), N("Element bounds"), N("Highlighted area"), N("Redacted areas"), N("Recorder note"),
        N("Typed text"), N("Code on the screen"), N("Text in the terminal"),
    };

    /// <summary>
    /// What the recorder itself notes in a step. A recording keeps it in English, and a guide shows it in its own language. A guide does not
    /// bring these words along.
    /// </summary>
    public static IReadOnlyList<string> Notes { get; } = new[]
    {
        N("checked"), N("not checked"), N("partly checked"), N("selected"), N("not selected"), N("cell"), N("in {0}"), N("“{0}”"),
        N(TargetNamePolicy.EditableNote), N(TargetNamePolicy.PasswordNote), N(TargetNamePolicy.SecretNote), N(TargetNamePolicy.NoNameNote),
        N("what was typed could not be read"), N("name read from the screen"), N("row and column read from the screen"), N("the table's rows and columns could not be found"),
        N("UI Automation did not respond in time"), N("UI Automation is not available"), N("UI Automation was busy"), N("no accessible element at this point"),
        N("the element disappeared before it could be inspected"), N("the application runs with higher privileges"), N("recorder window"),
        N("a window could not be looked into in time for the fields to black out, so all of it is black"),
        N("this Java program does not tell the names of its controls: turn on the Java Access Bridge (jabswitch -enable) and start the program again"),
        N("this business program does not answer scripts: scripting must be allowed in its own settings and by its server"),
        N("the screenshot file is missing from the session store"), N("the screenshot was missing from the imported file"), N("the screenshot in the imported file could not be read"),
        N("the screenshot file was missing when the project was saved"), N("the screenshot was missing from the project file"),
        N("the disk is full"), N("the computer ran out of memory while saving the screenshot"), N("access to the session folder was denied"), N("the screenshot file could not be written"),
        N("the display could not be identified"), N("the capture area is empty"), N("not enough memory to capture the screen"), N("the screen device context is unavailable"),
        N("a secure desktop (for example a User Account Control prompt or the lock screen) was active"),
    };

    /// <summary>"Comment" is a command of the windows too, and most languages have another word there.</summary>
    private static readonly string Comment = N("Comment (what somebody wrote to a step)");

    /// <summary>A fixed text in ClickTrail's own words of a language.</summary>
    internal static string In(LanguageWords words, string english) => words.Find(english == "Comment" ? Comment : english) ?? english;

    private static readonly GuideWords English = new(null, null, LanguageWords.English);

    private readonly IReadOnlyDictionary<string, string>? _own;

    private GuideWords(string? language, IReadOnlyDictionary<string, string>? own, LanguageWords shipped)
    {
        Language = language;
        _own = own;
        Shipped = shipped;
    }

    /// <summary>The words a guide's documents are written with.</summary>
    public static GuideWords Of(RecordingSession session)
    {
        var culture = LanguageCodes.Culture(session.Language);
        if (culture is null && session.FixedWords is not { Count: > 0 }) return English;
        var own = session.FixedWords?.Where(p => Fits(p.Key, p.Value)).ToDictionary(p => p.Key, p => p.Value.Trim(), StringComparer.Ordinal);
        return new GuideWords(culture?.Name, own, LanguageWords.Of(culture?.Name));
    }

    /// <summary>The fixed words of a language that are there, to go along with a guide; null when there are none.</summary>
    internal static Dictionary<string, string>? InItself(string language)
    {
        var words = LanguageWords.Of(language);
        var found = All.Select(t => (Text: t, Own: In(words, t))).Where(t => t.Own != t.Text && Fits(t.Text, t.Own)).ToDictionary(t => t.Text, t => t.Own, StringComparer.Ordinal);
        return found.Count > 0 ? found : null;
    }

    /// <summary>The words that ClickTrail's own windows show a guide with.</summary>
    public static GuideWords OfWindows => AppWords.Words is { IsEnglish: false } words ? new(words.Language, null, words) : English;

    /// <summary>ClickTrail's own words in the language of the guide.</summary>
    internal LanguageWords Shipped { get; }

    /// <summary>The language the guide is in, as a code for web pages and documents ("en" unless it says another).</summary>
    public string? Language { get; }

    public string Code => Language ?? "en";

    /// <summary>Whether the language is written from right to left.</summary>
    public bool RightToLeft => LanguageCodes.Culture(Language)?.TextInfo.IsRightToLeft == true;

    public string this[string english] => _own is not null && _own.TryGetValue(english, out var own) ? own : In(Shipped, english);

    /// <summary>A fixed text with its places filled in.</summary>
    public string With(string english, params object?[] values)
    {
        var text = this[english];
        bool toTheLeft = RightToLeft && Scripts.RunsRightToLeft(text);
        return Place().Replace(text, m => int.Parse(m.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) is var i && i < values.Length
            ? Convert.ToString(values[i], CultureInfo.InvariantCulture) is { } value ? toTheLeft ? Scripts.Within(value) : value : "" : m.Value);
    }

    /// <summary>Whether a translation can stand in for a fixed text: it has the same places to fill in.</summary>
    internal static bool Fits(string? english, string? own) =>
        !string.IsNullOrWhiteSpace(english) && !string.IsNullOrWhiteSpace(own) && Places(english).SetEquals(Places(own));

    private static HashSet<string> Places(string text) => Place().Matches(text).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"\{(\d)\}")]
    private static partial Regex Place();
}
