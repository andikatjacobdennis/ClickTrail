using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

public sealed partial class StudioViewModel
{
    private readonly RenderRows _renders;

    public System.Collections.ObjectModel.ObservableCollection<RenderRow> Renders => _renders.Items;
    public bool HasRenders => _renders.Any;
    public bool RendersPaused => _renders.Paused;
    /// <summary>One line about them ("Making 1 of 3: lesson.mp4, 42 %").</summary>
    public string RendersText => _renders.Text;
    /// <summary>Kinds of file a video can be made as, with a name for each.</summary>
    internal static string OutputFilter => FileKinds.Of((T("Video"), "*.mp4"), (T("Sound only, small"), "*.m4a"), (T("Sound only"), "*.wav"));

    private void ShowQueue()
    {
        foreach (var name in new[] { nameof(HasRenders), nameof(RendersPaused), nameof(RendersText) }) RaisePropertyChanged(name);
    }

    /// <summary>
    /// Asks for a file and puts the video into the list. It is made from the file as it is saved, so working on goes on
    /// while it is made.
    /// </summary>
    public bool MakeVideo(string? output = null)
    {
        if (_doc?.Composition is null) return false;
        if (Problem is not null) { _s.Messages.ShowError(T("The video cannot be made yet.\n\n") + Problem); return false; }
        if (_doc.IsChanged || _doc.Path is null) if (!Save()) return false;
        string name = Path.GetFileNameWithoutExtension(_doc.Path!);
        if (name.EndsWith(".video", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
        output ??= _s.Files.ShowSaveFileDialog(OutputFilter, name + ".mp4");
        if (output is null) return false;
        try
        {
            // The file as it is now: what is changed while it waits is for the next one.
            var copy = _s.Work.NewCopy(".json");
            Core.Storage.ResilientIO.WriteText(copy, _doc.Text);
            _s.Queue.Add(_doc.Path!, output, null, copy);
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); return false; }
        Tab = StudioTab.Renders;
        Say(T($"\"{Path.GetFileName(output)}\" is on the list. You can go on working."));
        StartQueue();
        return true;
    }

    /// <summary>Makes the videos that wait, one after another, whatever window is open.</summary>
    public void StartQueue() => _s.Work.Start();

    public void StopRender(RenderRow row) => _renders.Stop(row);
    public void RenderAgain(RenderRow row) => _renders.Again(row);
    public void RenderSooner(RenderRow row) => _renders.Sooner(row);
    public void SaveAnyway(RenderRow row) => _renders.SaveAnyway(row);
    public void ShowRender(RenderRow row) => _renders.Show(row);
    public void PlayRender(RenderRow row) => _renders.Open(row);
    public void ClearRenders() => _renders.Clear();
}
