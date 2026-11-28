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

    public async Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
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
            uint max = OcrEngine.MaxImageDimension;
            double scale = Math.Min(1.0, Math.Min(max / (double)w, max / (double)h));
            var transform = new BitmapTransform();
            if (scale < 1.0)
            {
                transform.ScaledWidth = Math.Max(1, (uint)(w * scale));
                transform.ScaledHeight = Math.Max(1, (uint)(h * scale));
                transform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(cancellationToken).ConfigureAwait(false);
            var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            double back = 1.0 / scale;
            return result.Lines.Select(line => new OcrLine(line.Words.Select(word =>
            {
                var r = word.BoundingRect;
                return new OcrWord(word.Text, new PixelRect((int)Math.Floor(r.X * back), (int)Math.Floor(r.Y * back),
                    (int)Math.Ceiling(r.Width * back), (int)Math.Ceiling(r.Height * back)));
            }).ToList())).ToList();
        }
        finally
        {
            _one.Release();
        }
    }
}
