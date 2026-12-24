using System.IO;
using ClickTrail.Core.Text;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The languages of the windows from the command line.</summary>
public sealed class LanguageToolsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private LanguageTools Tools => new() { Folder = Path.Combine(_dir.Path, "Languages") };
    private string At(string name) => Path.Combine(_dir.Path, name);

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void A_language_is_begun_filled_in_checked_and_added()
    {
        var (said, code) = Tools.Run(["words", "nl", "--out", At("nl.json")]);
        Assert.True(code == 0, said);
        Assert.Contains($"0 of {WordFile.Texts.Count} texts", said, StringComparison.Ordinal);
        Assert.Contains("such as {0}", said, StringComparison.Ordinal);
        var text = File.ReadAllText(At("nl.json"));
        Assert.Contains("\"name\": \"Nederlands\"", text, StringComparison.Ordinal);
        Assert.Contains("\"Open file\": \"\"", text, StringComparison.Ordinal);
        // An empty file is of no use yet, and one that is there is not written over without a word.
        Assert.Equal(("Nothing is translated in this file yet.", 2), Tools.Run(["add", At("nl.json")]));
        Assert.Contains("--overwrite", Tools.Run(["words", "nl", "--out", At("nl.json")]).Text, StringComparison.Ordinal);

        File.WriteAllText(At("nl.json"), text.Replace("\"Open file\": \"\"", "\"Open file\": \"Bestand openen\"", StringComparison.Ordinal).Replace("\"_Browse...\": \"\"", "\"_Browse...\": \"Bladeren\"", StringComparison.Ordinal));
        (said, code) = Tools.Run(["check", At("nl.json")]);
        Assert.Equal(2, code);
        Assert.Contains("needs one letter with _", said, StringComparison.Ordinal);
        Assert.Contains("three dots", said, StringComparison.Ordinal);
        Assert.Contains($"2 of {WordFile.Texts.Count} texts are translated, {WordFile.Texts.Count - 2} are open, 2 to look at", said, StringComparison.Ordinal);
        Assert.Contains("open: ", said, StringComparison.Ordinal);

        File.WriteAllText(At("nl.json"), File.ReadAllText(At("nl.json")).Replace("\"Bladeren\"", "\"_Bladeren...\"", StringComparison.Ordinal));
        (said, code) = Tools.Run(["check", At("nl.json")]);
        Assert.True(code == 0 && said.EndsWith("nothing looks wrong.", StringComparison.Ordinal), said);
        (said, code) = Tools.Run(["add", At("nl.json")]);
        Assert.True(code == 0 && said.Contains("Settings, General", StringComparison.Ordinal), said);
        Assert.Contains("nl      Nederlands: 2 of ", Tools.Run(["list"]).Text, StringComparison.Ordinal);
        Assert.Equal(2, Tools.Run(["add", At("nl.json")]).Code);
        Assert.Equal(0, Tools.Run(["add", At("nl.json"), "--overwrite"]).Code);

        // What was done so far is filled in, so that work can go on.
        Assert.Equal(0, Tools.Run(["words", "nl", "--out", At("more.json")]).Code);
        Assert.Equal("Bestand openen", WordFile.Read(At("more.json")).Words["Open file"].For("nl", null));
        // The file that is in use can be checked where it is.
        Assert.Equal(0, Tools.Run(["add", Path.Combine(Tools.Folder, "nl.json")]).Code);
    }

    [Fact]
    public void Words_of_a_language_that_comes_with_the_program_can_be_changed()
    {
        Assert.Equal(0, Tools.Run(["words", "de", "--out", At("de.json")]).Code);
        var words = WordFile.Read(At("de.json"));
        Assert.Equal(WordFile.Texts.Count, words.Count);
        File.WriteAllText(At("de.json"), """{ "language": "de", "words": { "Open file": "Datei zeigen" } }""");
        Assert.Equal(0, Tools.Run(["add", At("de.json")]).Code);
        Assert.Contains("comes with ClickTrail, with changes of your own", Tools.Run(["list"]).Text, StringComparison.Ordinal);
        Assert.Equal(0, Tools.Run(["words", "de", "--out", At("both.json")]).Code);
        words = WordFile.Read(At("both.json"));
        Assert.Equal(WordFile.Texts.Count, words.Count);
        Assert.Equal("Datei zeigen", words.Words["Open file"].For("de", null));
    }

    [Fact]
    public void What_cannot_be_done_is_said()
    {
        Assert.Equal((LanguageTools.Help, 1), Tools.Run([]));
        Assert.Equal(1, Tools.Run(["words", "nl"]).Code);
        Assert.Contains("no code of a language", Tools.Run(["words", "nothing at all", "--out", At("x.json")]).Text, StringComparison.Ordinal);
        Assert.Contains("written in English", Tools.Run(["words", "en-GB", "--out", At("x.json")]).Text, StringComparison.Ordinal);
        Assert.Contains("ends in .json", Tools.Run(["words", "nl", "--out", At("x.txt")]).Text, StringComparison.Ordinal);
        Assert.Contains("Unknown option", Tools.Run(["list", "--what"]).Text, StringComparison.Ordinal);
        File.WriteAllText(At("no.json"), "{}");
        Assert.Contains("no \"words\"", Tools.Run(["check", At("no.json")]).Text, StringComparison.Ordinal);
        Assert.Equal(2, Tools.Run(["check", At("not there.json")]).Code);
        Directory.CreateDirectory(Tools.Folder);
        File.WriteAllText(Path.Combine(Tools.Folder, "sv.json"), "no words");
        Assert.Contains("sv.json cannot be read", Tools.Run(["list"]).Text, StringComparison.Ordinal);
    }
}
