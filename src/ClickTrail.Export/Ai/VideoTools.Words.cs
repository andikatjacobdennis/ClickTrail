using System.Text;
using System.Text.Json;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>The commands that put a video into another language: its words in one file, and that file's translations back in.</summary>
public sealed partial class VideoTools
{
    private static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";

    private Outcome Words(string input, string? output, Options o, CancellationToken ct)
    {
        if (o["--to"] is not { Length: > 0 } to) return Say("Add --to <language>, such as --to fr.", Usage);
        if (output is null) return Say("Add --out <words.json>.", Usage);
        var path = Path.GetFullPath(output);
        WordsFile? before = null;
        if (File.Exists(path))
        {
            // Made again: the translations it has are kept. Any other file stays unless told.
            try { before = WordsFile.FromFile(path); } catch (InvalidDataException) { }
            if (before is not null && !LanguageCodes.Same(before.To, to)) return Say($"\"{path}\" holds the words in {LanguageCodes.NativeName(before.To)}. Name another file for {LanguageCodes.NativeName(to)}.", Failed);
            if (before is null && !o.Has("--overwrite")) return Say($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
        }
        bool track = o.Has("--track") || before?.Track == true;
        var words = VideoWords.Collect(File.ReadAllText(input), to, track, before);
        if (words.Texts.Count == 0) return Say("This video has no words to translate.", Failed);
        bool fill = o.Has("--fill");
        var filled = fill ? GuideTools.Fill(Helper, words, Tell, ct) : default;
        ResilientIO.WriteAtomic(path, s => s.Write(new UTF8Encoding(false).GetBytes(words.ToJson())));
        var said = new StringBuilder("Saved ").Append(path).Append('\n').Append(Count(words.Texts.Count, "text")).Append(" to put into ").Append(LanguageCodes.NativeName(to));
        if (words.Done > 0) said.Append(", ").Append(words.Done).Append(" of them translated").Append(fill ? "" : " already");
        if (words.Earlier is { Count: > 0 } earlier) said.Append("; ").Append(Count(earlier.Count, "earlier translation")).Append(" no longer in the video ").Append(earlier.Count == 1 ? "is" : "are").Append(" kept at the end");
        said.Append('.').Append(filled.Said).Append(fill ? "\nRead the translations through, then: ClickTrail video translate " : "\nFill in each \"translation\" (leave it empty to keep the text as it is), then: ClickTrail video translate ").Append(Path.GetFileName(input)).Append(' ').Append(Path.GetFileName(path))
            .Append(track ? " --track" : $" --out {Path.GetFileNameWithoutExtension(input)}.{words.To}.json");
        if (TemplateScenes(input) is > 0 and var added) said.Append($"\nIts template adds {Count(added, "card")} whose words are not here: write {(added == 1 ? "it" : "them")} into the composition to translate {(added == 1 ? "it" : "them")} too.");
        return Say(said.ToString(), filled.Stopped ? Failed : 0);
    }

    /// <summary>The text helper, made when it is first needed (it says why when it cannot be used); null where there is none.</summary>
    public Func<ITextHelper>? Helper { get; init; }

    /// <summary>Tells how far the text helper is.</summary>
    public Action<string>? Tell { get; init; }

    /// <summary>How many scenes a composition's template adds to the ones it holds.</summary>
    private static int TemplateScenes(string input)
    {
        try
        {
            using var written = JsonDocument.Parse(File.ReadAllText(input), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!written.RootElement.TryGetProperty("template", out _) || !written.RootElement.TryGetProperty("scenes", out var scenes)) return 0;
            return ReadComposition(input).Scenes.Count - scenes.GetArrayLength();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException) { return 0; }
    }

    private Outcome Translated(string input, string? output, Options o)
    {
        if (o.Files.Count < 2 || !File.Exists(o.Files[1])) return Say(o.Files.Count < 2 ? "Name the words file too (made with \"video words\")." : "The words file does not exist: " + o.Files[1], Usage);
        var words = WordsFile.FromFile(o.Files[1]);
        bool track = o.Has("--track") || words.Track;
        if (track && !o.Has("--track") && output is null) return Say("This words file is for one more language of the same video: add --track to put it in.", Usage);
        if (!track && output is null) return Say($"Add --out <file.json>: the video in {LanguageCodes.NativeName(words.To)} is a file of its own.", Usage);
        if (!track && Path.GetFullPath(output!).Equals(Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase)) return Say("Name a new file with --out: the video it is made from stays as it is.", Usage);
        if (words.Done == 0) return Say("The words file has no translations yet: fill in each \"translation\".", Failed);
        string json = File.ReadAllText(input);
        var made = track ? VideoWords.AddTrack(json, words) : VideoWords.Translate(json, words);
        if (made.Put == 0) return Say("None of the words file's translated texts is in this video.", Failed);
        // Still a composition (or a playlist) that can be read.
        bool playlist = json.Contains(VideoPlaylist.SchemaId, StringComparison.Ordinal);
        var problems = (playlist ? VideoPlaylist.FromJson(made.Json).Validate() : VideoComposition.FromJson(made.Json).Validate()).ToList();
        string saved = SaveChanged(input, output, made.Json, o.Has("--overwrite"));
        var said = new StringBuilder(made.Told(words.To, problems));
        if (output is not null && !Path.GetDirectoryName(Path.GetFullPath(output))!.Equals(Path.GetDirectoryName(Path.GetFullPath(input)), StringComparison.OrdinalIgnoreCase))
            said.Append("\nIt is in another folder: pictures and other files it names are looked for beside it (\"video relink\" finds them again).");
        return Say(said.Append('\n').Append(saved).ToString());
    }
}
