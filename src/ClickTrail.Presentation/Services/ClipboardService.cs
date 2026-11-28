using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ClickTrail.Presentation.Services;

/// <summary>Puts guides and steps on the clipboard in several formats so every kind of app can paste something useful.</summary>
public interface IClipboardService
{
    /// <summary>Rich text (HTML with images) for word processors and e-mail, plus plain text for everything else.</summary>
    bool SetGuide(string html, string text);
    /// <summary>One step: the screenshot as an image (chat apps, tickets), plus HTML and plain text.</summary>
    bool SetStep(BitmapSource? image, string html, string text);
    /// <summary>The picture on the clipboard, if there is one (to use as a step's screenshot).</summary>
    BitmapSource? GetImage() => null;
    /// <summary>Plain text only (prompts for AI assistants).</summary>
    bool SetText(string text) => false;
}

public sealed class ClipboardService : IClipboardService
{
    public bool SetGuide(string html, string text) => Set(data =>
    {
        data.SetData(DataFormats.Html, ClipboardHtml.Wrap(html));
        data.SetData(DataFormats.UnicodeText, text);
    });

    public bool SetStep(BitmapSource? image, string html, string text) => Set(data =>
    {
        if (image is not null) data.SetImage(image);
        data.SetData(DataFormats.Html, ClipboardHtml.Wrap(html));
        data.SetData(DataFormats.UnicodeText, text);
    });

    public bool SetText(string text) => Set(data => data.SetData(DataFormats.UnicodeText, text));

    public BitmapSource? GetImage()
    {
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try { return Clipboard.ContainsImage() ? Clipboard.GetImage() : null; }
            catch (System.Runtime.InteropServices.ExternalException) when (attempt < 5) { Thread.Sleep(40 * attempt); }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
        }
        return null;
    }

    /// <summary>The clipboard is often busy for a moment (another app reading it): retry briefly instead of failing.</summary>
    private static bool Set(Action<DataObject> fill)
    {
        var data = new DataObject();
        fill(data);
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (System.Runtime.InteropServices.ExternalException) when (attempt < 8)
            {
                Thread.Sleep(40 * attempt);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return false;
            }
        }
        return false;
    }
}

/// <summary>
/// The clipboard's HTML format: a small header with byte offsets of the HTML and of the fragment that is pasted.
/// Offsets are UTF-8 byte positions, which is why they are computed here rather than by hand.
/// </summary>
public static class ClipboardHtml
{
    private const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
    private const string FragmentStart = "<!--StartFragment-->", FragmentEnd = "<!--EndFragment-->";

    public static string Wrap(string html)
    {
        // Use the body of a full document as the fragment; otherwise the whole input.
        int bodyOpen = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        int bodyStart = bodyOpen < 0 ? -1 : html.IndexOf('>', bodyOpen) + 1;
        int bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        string document = bodyStart > 0 && bodyEnd > bodyStart
            ? html[..bodyStart] + FragmentStart + html[bodyStart..bodyEnd] + FragmentEnd + html[bodyEnd..]
            : "<html><body>" + FragmentStart + html + FragmentEnd + "</body></html>";

        int headerLength = Encoding.UTF8.GetByteCount(string.Format(System.Globalization.CultureInfo.InvariantCulture, Header, 0, 0, 0, 0));
        int startHtml = headerLength;
        int startFragment = startHtml + Encoding.UTF8.GetByteCount(document[..(document.IndexOf(FragmentStart, StringComparison.Ordinal) + FragmentStart.Length)]);
        int endFragment = startHtml + Encoding.UTF8.GetByteCount(document[..document.IndexOf(FragmentEnd, StringComparison.Ordinal)]);
        int endHtml = startHtml + Encoding.UTF8.GetByteCount(document);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, Header, startHtml, endHtml, startFragment, endFragment) + document;
    }
}
