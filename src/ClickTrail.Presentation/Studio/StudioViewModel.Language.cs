using System.IO;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Studio;

/// <summary>The video's words in another language.</summary>
public sealed partial class StudioViewModel
{
    /// <summary>
    /// Opens the window with all words of the video. Their translations become a video of its own, or one more sound track
    /// and captions of this one (an edit that Undo takes back). True when something came of it.
    /// </summary>
    public bool Translate()
    {
        if (_doc?.Composition is not { } c || _s.Texts is null) return false;
        var doc = _doc;
        string text = doc.Text;
        try
        {
            using var texts = GuideTextViewModel.ForLanguage(c.Language, (to, before) => VideoWords.Collect(text, to, false, before), _s.Helpers, _s.Files, T("_Add to this video"), T("Save as a _video of its own..."),
                T("One more sound track with captions for this video, from what is said, the title and the chapters. Its pictures stay as they are. Undo (Ctrl+Z) takes it back."),
                T("A second video whose pictures are in the other language too. This one stays as it is."));
            var use = _s.Texts.Show(texts);
            if (use == GuideTextUse.None || texts.Words is not { } words || !ReferenceEquals(doc, _doc)) return false;
            string language = LanguageCodes.NativeName(words.To);
            var made = use == GuideTextUse.Here ? VideoWords.AddTrack(text, words) : VideoWords.Translate(text, words);
            if (made.Put == 0)
            {
                Say(use == GuideTextUse.Here ? T("Nothing that is said has a translation yet: only what is said, the title and the chapters go into a sound track.") : T("No text has a translation yet."), true);
                return false;
            }
            if (use == GuideTextUse.Here)
            {
                // Something else may have changed the video meanwhile (its file was read again).
                if (doc.Text != text) made = VideoWords.AddTrack(doc.Text, words);
                doc.Put(T($"Sound track in {language}"), made.Json);
                Say(made.Told(words.To, null, 6).Split('\n')[0] + T(" It is one more sound track of this video, with captions."));
                return true;
            }
            var name = (doc.Path is null ? Named(c.Title) : doc.Name).Replace(".video.json", "", StringComparison.OrdinalIgnoreCase).Replace(".json", "", StringComparison.OrdinalIgnoreCase);
            if (_s.Files.ShowSaveFileDialog(VideoFilter, $"{name}.{words.To}.video.json") is not { } path) return false;
            if (string.Equals(Path.GetFullPath(path), doc.Path, StringComparison.OrdinalIgnoreCase)) { _s.Messages.ShowError(T("Choose another name: the video it is made from stays as it is.")); return false; }
            var copy = new CompositionDocument(made.Json, doc.Path, _s.Now);
            copy.Save(path);
            _s.Versions.Keep(copy.Path!, _s.Now());
            _s.Recent.Add(copy.Path!);
            Say(T($"The video in {language} is saved as {copy.Name}."));
            if (_s.Messages.AskYesNo(T($"{made.Told(words.To, copy.Composition?.Validate(), 6)}\n\nThe video is saved as {copy.Name}. Open it here now?"))) OpenFile(copy.Path!);
            return true;
        }
        catch (Exception ex) when (Usual(ex))
        {
            Say(ex.Message, true);
            _s.Messages.ShowError(T("The video could not be put into another language.\n\n") + ex.Message);
            return false;
        }
    }
}
