using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using OcrLine = ClickTrail.Core.Privacy.OcrLine;
using OcrWord = ClickTrail.Core.Privacy.OcrWord;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ClickTrail.Windows;

/// <summary>
/// Reads text from screenshots with the text recognition built into Windows, for the languages installed for the
/// user. It runs entirely on this computer. Large images are scaled down to the engine's limit and the word boxes
/// scaled back, so positions are always in the screenshot's own pixels.
/// </summary>
public sealed class SystemTextRecognizer : ITextRecognizer
{
    private readonly Lazy<OcrEngine?> _engine = new(CreateEngine);
    private readonly SemaphoreSlim _one = new(1, 1); // the engine is not meant for parallel use

    public bool IsAvailable => _engine.Value is not null;

    private static OcrEngine? CreateEngine()
    {
        try
        {
            return OcrEngine.TryCreateFromUserProfileLanguages()
                   ?? OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("en-US"));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or TypeLoadException or PlatformNotSupportedException
                                       or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default) =>
        RecognizeAsync(imagePath, null, cancellationToken);

    public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, PixelRect area, CancellationToken cancellationToken = default) =>
        RecognizeAsync(imagePath, (PixelRect?)area, cancellationToken);

    private async Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, PixelRect? area, CancellationToken cancellationToken)
    {
        var engine = _engine.Value;
        if (engine is null) return Array.Empty<OcrLine>();
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var file = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
            uint w = decoder.PixelWidth, h = decoder.PixelHeight;
            // Only the area asked for (cut while decoding), or the whole image.
            var clip = area is { } a ? a.Intersect(new PixelRect(0, 0, (int)w, (int)h)) : new PixelRect(0, 0, (int)w, (int)h);
            if (clip.IsEmpty) return Array.Empty<OcrLine>();
            uint max = OcrEngine.MaxImageDimension;
            double scale = Math.Min(1.0, Math.Min(max / (double)clip.Width, max / (double)clip.Height));
            var transform = new BitmapTransform();
            if (scale < 1.0)
            {
                transform.ScaledWidth = Math.Max(1, (uint)(w * scale));
                transform.ScaledHeight = Math.Max(1, (uint)(h * scale));
                transform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
            if (area is not null)
                transform.Bounds = new BitmapBounds
                {
                    X = (uint)(clip.X * scale), Y = (uint)(clip.Y * scale),
                    Width = Math.Max(1, (uint)(clip.Width * scale)), Height = Math.Max(1, (uint)(clip.Height * scale)),
                };
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(cancellationToken).ConfigureAwait(false);
            var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            double back = 1.0 / scale;
            return result.Lines.Select(line => new OcrLine(line.Words.Select(word =>
            {
                var r = word.BoundingRect;
                return new OcrWord(word.Text, new PixelRect(clip.X + (int)Math.Floor(r.X * back), clip.Y + (int)Math.Floor(r.Y * back),
                    (int)Math.Ceiling(r.Width * back), (int)Math.Ceiling(r.Height * back)));
            }).ToList())).ToList();
        }
        finally
        {
            _one.Release();
        }
    }
}
