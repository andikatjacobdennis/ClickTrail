using ClickTrail.Core.Studio;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

/// <summary>What the video editor works with: drawing, sound, files and the lists it keeps. One for all its windows, so there is one list of videos being made.</summary>
public sealed class StudioServices
{
    /// <param name="sound">Makes a player: each window has its own.</param>
    public StudioServices(IVideoWriter video, ICompositionWriter composer, IMessageService messages, IFileDialogService files, IShellService shell, Func<ISoundPlayer> sound, IVoiceInput microphone)
        : this(video, composer, messages, files, shell, sound, microphone, AppPaths.Root) { }

    /// <param name="folder">Where its lists, drafts and versions are kept (tests give a folder of their own).</param>
    /// <param name="work">What makes the videos, when the rest of ClickTrail has things made there too.</param>
    internal StudioServices(IVideoWriter video, ICompositionWriter composer, IMessageService messages, IFileDialogService files, IShellService shell, Func<ISoundPlayer> sound, IVoiceInput microphone, string folder, BackgroundWork? work = null)
    {
        (Composer, Studio, Messages, Files, Shell, NewSound, Microphone) = (composer, new VideoStudio(video), messages, files, shell, sound, microphone);
        Recent = new RecentFiles(Path.Combine(folder, "recent-videos.json"));
        Drafts = new DraftStore(Path.Combine(folder, "Drafts"));
        Work = work ?? WorkIn(folder, Studio);
        Versions = new VersionHistory(folder == AppPaths.Root ? VersionHistory.DefaultFolder : Path.Combine(folder, "Versions"));
        Templates = folder == AppPaths.Root ? VideoTemplates.DefaultFolder : Path.Combine(folder, "Templates");
    }

    /// <summary>The list of what is made in the background, kept in this folder.</summary>
    internal static BackgroundWork WorkIn(string folder, VideoStudio studio, GuideSaver? guides = null, Core.Settings.ISettingsService? settings = null) =>
        new(new RenderQueue(Path.Combine(folder, "render-queue.json")), Path.Combine(folder, "To make"), studio, guides, settings);

    public ICompositionWriter Composer { get; }
    public VideoStudio Studio { get; }
    public IMessageService Messages { get; }
    public IFileDialogService Files { get; }
    public IShellService Shell { get; }
    public Func<ISoundPlayer> NewSound { get; }
    public IVoiceInput Microphone { get; }
    public RecentFiles Recent { get; }
    public DraftStore Drafts { get; }
    /// <summary>What makes the videos, one after another.</summary>
    public BackgroundWork Work { get; }
    public RenderQueue Queue => Work.Queue;
    public VersionHistory Versions { get; }
    public string Templates { get; }

    /// <summary>The window for putting a video into another language, and the text helper for it; null where there is none.</summary>
    public IGuideTextUi? Texts { get; init; }
    public TextHelpers? Helpers { get; init; }

    /// <summary>Makes a camera that follows a face, for each time one is filmed; null where a camera must not be used.</summary>
    public Func<IFaceCamera>? NewFaceCamera { get; internal set; }

    /// <summary>How long each number stays that is counted before a face is filmed.</summary>
    public TimeSpan Count { get; internal set; } = TimeSpan.FromSeconds(1);

    /// <summary>The user's settings: the keys chosen for commands are in them. Null keeps the usual keys.</summary>
    public Core.Settings.ISettingsService? Settings { get; init; }

    /// <summary>Reads the text of recorded screens; null for the computer's own reader.</summary>
    public ClickTrail.Core.Privacy.ITextRecognizer? TextReader { get; internal set; }

    /// <summary>What a problem report says about the program: versions, settings without personal values, kinds of errors.</summary>
    public Func<SupportFacts> Facts { get; init; } = () => SupportFacts.Basic();

    /// <summary>The videos that are being edited now, one for each window.</summary>
    internal List<StudioViewModel> Editors { get; } = new();

    /// <summary>Brings another window to the front when it has this file open; false when none has.</summary>
    internal Func<StudioViewModel, string, bool>? IsOpenElsewhere { get; set; }

    /// <summary>How long nothing must change before the preview is made again, and before the voice is read for it.</summary>
    public TimeSpan Rest { get; init; } = TimeSpan.FromMilliseconds(120);
    public TimeSpan VoiceRest { get; init; } = TimeSpan.FromMilliseconds(900);
    public Func<DateTime> Now { get; init; } = () => DateTime.UtcNow;
}
