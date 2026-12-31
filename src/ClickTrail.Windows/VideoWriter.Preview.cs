using ClickTrail.Core.Model;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;

namespace ClickTrail.Windows;

public sealed partial class VideoWriter
{
    /// <summary>Makes a composition ready to be looked at in the editor.</summary>
    public IVideoPreview Preview(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots,
        Func<VideoComposition, IReadOnlyDictionary<int, double>>? guess, CancellationToken ct)
    {
        var notes = new List<string>();
        return new ReadyPreview(Prepare(composition, session, screenshots, false, notes, null, ct, guess), notes, guess is null);
    }

    private sealed class ReadyPreview(Ready ready, List<string> notes, bool spoken) : IVideoPreview
    {
        private readonly object _lock = new();
        private CompositionRenderer? _frames, _stills;
        private bool _over;

        public CompositionTimeline Timeline => ready.Timeline;
        public int Width => ready.Timeline.Composition.Size.Width;
        public int Height => ready.Timeline.Composition.Size.Height;
        public bool Spoken => spoken;
        public IReadOnlyDictionary<int, PcmAudio> Voices => ready.Narrations;
        public IReadOnlyDictionary<int, RecordingMap> Recordings => ready.Maps;
        public IReadOnlyList<string> Notes => notes;

        public LiveCharacter? Live { get; set; }

        private Task<byte[]> Draw(ref CompositionRenderer? drawer, double time, LiveCharacter? live)
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_over, this);
                drawer ??= ready.Drawer();
                drawer.Live = live;
                return drawer.RenderAsync(Math.Clamp((int)Math.Floor(time * Timeline.Composition.Canvas.Fps + 1e-6), 0, Math.Max(0, Timeline.FrameCount - 1)));
            }
        }

        public Task<byte[]> FrameAsync(double time) => Draw(ref _frames, time, Live);

        // Near its end a scene has shown all it has; the very last moments may already fade.
        public Task<byte[]> StillAsync(int scene) => Draw(ref _stills, Timeline.Starts[scene] + Math.Max(Timeline.Lengths[scene] * 0.5, Timeline.Lengths[scene] - 0.8), null);

        public PlayableSound Sound()
        {
            var mix = CompositionSound.MixAll(Timeline, ready.Narrations, ready.Music, ready.AsRecorded, ready.SoundFiles, stems: false);
            return new PlayableSound(mix.Mix, SoundTrack.SampleRate, mix.Channels, mix);
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_over) return;
                _over = true;
                _frames?.Dispose();
                _stills?.Dispose();
                ready.Dispose();
            }
        }
    }
}
