using System.Collections.ObjectModel;
using System.Globalization;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>The Screen video page: what is recorded with the steps, and what becomes of the pointer.</summary>
public sealed partial class SettingsViewModel
{
    /// <summary>The page of the screen video.</summary>
    public const int ScreenVideoPage = 7;
    public static string UsualMicrophone => T("The usual microphone");
    public static string UsualCamera => T("The first camera");

    private readonly ISoundDevices? _soundDevices;
    private readonly ICameraRecorder? _cameras;

    private VideoPointer _pointerInVideo;
    private VideoQuality _quality = VideoQuality.Balanced;
    private bool _recordMicrophone, _recordSound, _recordCamera;
    private ComputerSound _soundChoice = ComputerSound.Everything;
    private string _microphone = UsualMicrophone, _camera = UsualCamera, _cameraSize = "HD";

    // ------------------------------------------------------------ the picture

    public static IReadOnlyList<ScreenPointerChoice> PointerChoices => new ScreenPointerChoice[]
    {
        new(VideoPointer.InPicture, T("In the picture")), new(VideoPointer.Apart, T("Kept apart, to change it afterwards")), new(VideoPointer.Hidden, T("Not shown")),
    };

    public VideoPointer PointerInVideo
    {
        get => _pointerInVideo;
        set { if (SetProperty(ref _pointerInVideo, value)) { RaisePropertyChanged(nameof(PointerText)); RaisePropertyChanged(nameof(ScreenVideoSizeText)); } }
    }

    public string PointerText => PointerInVideo switch
    {
        VideoPointer.Apart => T("The pointer's way, its presses and shortcuts are kept beside the video, never typed text. The video has the size of what is recorded, with no bars."),
        VideoPointer.Hidden => T("The pointer is not recorded."),
        _ => T("The pointer is a part of the video, as you see it on the screen."),
    };

    public static IReadOnlyList<QualityChoice> Qualities => new QualityChoice[]
    {
        new(VideoQuality.Small, T("Small file")), new(VideoQuality.Balanced, T("Balanced")), new(VideoQuality.Sharp, T("Sharp text, larger file")),
    };

    public VideoQuality Quality { get => _quality; set { if (SetProperty(ref _quality, value)) RaiseVideoSizes(); } }

    private void RaiseVideoSizes() { RaisePropertyChanged(nameof(QualityText)); RaisePropertyChanged(nameof(ScreenVideoSizeText)); }

    /// <summary>What is in the picture: what the Recording page says.</summary>
    public string WhatIsRecordedText => Scope switch
    {
        RecordScope.OneApp when string.IsNullOrWhiteSpace(ScopeApp) => T("Only the windows of the program are recorded, also when others lie over them. That is chosen on the Recording page."),
        RecordScope.OneApp => T($"Only the windows of {ScopeApp.Trim()} are recorded, also when others lie over them. That is chosen on the Recording page."),
        RecordScope.Region => T("The area chosen on the Recording page is recorded."),
        RecordScope.Monitor => T("The screen chosen on the Recording page is recorded."),
        _ => T("The screen that the pointer is on at the start is recorded. The Recording page has other choices: one program only, an area, or another screen."),
    };

    /// <summary>What a minute of a video takes with the size, frame rate and quality chosen.</summary>
    public string QualityText => Minute(VideoSize.Width, VideoSize.Height) is var (calm, busy)
        ? T($"About {calm} a minute while you type and click, and up to {busy} when most of the screen moves all the time.") : "";

    public string ScreenVideoSizeText
    {
        get
        {
            var quality = Qualities.First(q => q.Value == Quality).Label;
            if (PointerInVideo == VideoPointer.Apart)
            {
                var (still, moving) = Minute(1920, 1080);
                return T($"Frame rate and quality are those of the Video page: {FramesPerSecond} frames a second, \"{quality}\". For a screen of 1920 x 1080 that takes about {still} a minute while you type and click, and up to {moving} when most of the screen moves all the time.");
            }
            var (calm, busy) = Minute(VideoSize.Width, VideoSize.Height);
            return T($"Size, frame rate and quality are those of the Video page: {VideoSize.Name}, {FramesPerSecond} frames a second, \"{quality}\". That takes about {calm} a minute while you type and click, and up to {busy} when most of the screen moves all the time.");
        }
    }

    /// <summary>What a minute takes: while somebody types and clicks, and while everything moves.</summary>
    private (string Calm, string Busy) Minute(int width, int height)
    {
        var (calm, busy) = Quality.MegabytesPerMinute(width, height, FramesPerSecond);
        return (Room(calm), Room(busy));
    }

    /// <summary>A size in words, rounded to what an estimate can say: "8 MB", "1.9 GB".</summary>
    internal static string Room(double megabytes)
    {
        if (megabytes >= 1000) return T($"{((megabytes / 1000).ToString(megabytes >= 10_000 ? "0" : "0.#", CultureInfo.CurrentCulture))} GB");
        double step = megabytes >= 100 ? 10 : megabytes >= 20 ? 5 : 1;
        return T($"{Math.Max(1, Math.Round(megabytes / step) * step).ToString("0", CultureInfo.CurrentCulture)} MB");
    }

    // ------------------------------------------------------------ what is recorded with it

    public bool RecordMicrophone { get => _recordMicrophone; set => SetProperty(ref _recordMicrophone, value); }
    public bool RecordSound { get => _recordSound; set { if (SetProperty(ref _recordSound, value)) RaisePropertyChanged(nameof(HasProgramSoundNote)); } }
    public bool RecordCamera { get => _recordCamera; set => SetProperty(ref _recordCamera, value); }

    /// <summary>Filled when a list is opened, and only added to: a list that is changed for another forgets what was chosen.</summary>
    public ObservableCollection<string> Microphones { get; } = new() { UsualMicrophone };
    public ObservableCollection<string> Cameras { get; } = new() { UsualCamera };
    public string Microphone { get => _microphone; set => SetProperty(ref _microphone, string.IsNullOrEmpty(value) ? UsualMicrophone : value); }
    public string Camera { get => _camera; set => SetProperty(ref _camera, string.IsNullOrEmpty(value) ? UsualCamera : value); }

    public static IReadOnlyList<SoundChoice> SoundChoices => new SoundChoice[]
    {
        new(ComputerSound.Everything, T("Everything it plays")), new(ComputerSound.OneProgram, T("Only the recorded program")),
    };
    public ComputerSound SoundFrom { get => _soundChoice; set { if (SetProperty(ref _soundChoice, value)) RaisePropertyChanged(nameof(HasProgramSoundNote)); } }

    /// <summary>The sound of one program needs a recording of one program.</summary>
    public bool HasProgramSoundNote => RecordSound && SoundFrom == ComputerSound.OneProgram && Scope != RecordScope.OneApp;

    public static IReadOnlyList<Choice> CameraSizeChoices { get; } = VideoSources.CameraSizes.Select(s => new Choice(s.Name, s.Name)).ToList();
    public static string CameraSizeTip => T($"The size of the camera's picture: {string.Join(", ", VideoSources.CameraSizes.Select(s => $"{s.Name} = {s.Width} x {s.Height}"))}. The camera gives the nearest it has.");
    public string CameraSize { get => _cameraSize; set { if (value is not null && SetProperty(ref _cameraSize, value)) RaisePropertyChanged(nameof(CameraRoom)); } }

    public string MicrophoneRoom => T($"About {Room(VideoSources.MegabytesPerHour(1))} an hour.");
    public string SoundRoom => T($"About {Room(VideoSources.MegabytesPerHour(2))} an hour.");
    public string CameraRoom
    {
        get
        {
            var size = VideoResolution.Find(CameraSize);
            return T($"Up to {Room(VideoSources.CameraBits(size.Width, size.Height) / 8e6 * 3600)} an hour.");
        }
    }

    private OrganizationPolicy Rules => (_settings as PolicySettingsService)?.Policy ?? OrganizationPolicy.None;
    public bool SoundAllowed => !Rules.DisableSoundRecording;
    public bool CameraAllowed => !Rules.DisableCameraRecording;
    public bool SomeForbidden => !SoundAllowed || !CameraAllowed;
    public string ForbiddenText => (SoundAllowed, CameraAllowed) switch
    {
        (false, false) => T("Your organisation has turned off recording sound and a camera."),
        (false, _) => T("Your organisation has turned off recording a microphone and the computer's sound."),
        (_, false) => T("Your organisation has turned off recording a camera."),
        _ => "",
    };

    /// <summary>Looks which microphones there are. None is opened for this.</summary>
    public void ReadMicrophones() { if (_soundDevices is not null) Add(Microphones, _soundDevices.Microphones); }

    /// <summary>Looks which cameras there are. None is opened for this.</summary>
    public async Task ReadCamerasAsync() { if (_cameras is not null) Add(Cameras, await _cameras.CamerasAsync()); }

    private static void Add(ObservableCollection<string> list, IEnumerable<string> names)
    {
        foreach (var name in names) if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name)) list.Add(name);
    }

    private void LoadScreenVideo(VideoOptions o)
    {
        (RecordScreen, PointerInVideo, Quality) = (o.RecordScreen, o.Pointer, o.Quality);
        var s = o.Sources ?? VideoSources.None;
        if (s.MicrophoneName is { Length: > 0 } microphone) Add(Microphones, new[] { microphone });
        if (s.CameraName is { Length: > 0 } camera) Add(Cameras, new[] { camera });
        (RecordMicrophone, Microphone) = (s.Microphone, s.MicrophoneName ?? UsualMicrophone);
        (RecordSound, SoundFrom) = (s.Sound != ComputerSound.None, s.Sound == ComputerSound.OneProgram ? ComputerSound.OneProgram : ComputerSound.Everything);
        (RecordCamera, Camera, CameraSize) = (s.Camera, s.CameraName ?? UsualCamera, s.CameraSize);
    }

    private VideoOptions WithScreenVideo(VideoOptions o) => o with { RecordScreen = RecordScreen, Pointer = PointerInVideo, Quality = Quality, Sources = EnteredSources() };

    private VideoSources EnteredSources() => new()
    {
        Microphone = RecordMicrophone, MicrophoneName = Microphone == UsualMicrophone ? null : Microphone, Sound = RecordSound ? SoundFrom : ComputerSound.None,
        Camera = RecordCamera, CameraName = Camera == UsualCamera ? null : Camera, CameraSize = CameraSize,
    };
}

public sealed record ScreenPointerChoice(VideoPointer Value, string Label);
public sealed record QualityChoice(VideoQuality Value, string Label);
public sealed record SoundChoice(ComputerSound Value, string Label);
