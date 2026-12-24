using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;

namespace ClickTrail.Tests;

/// <summary>
/// Opens a PDF with the reader built into Windows, to check that the PDFs ClickTrail writes open and look right.
/// <para>That reader draws with the graphics card and lets go of it only while the program is closing, when the card's
/// driver may wait for ever for a thread that has already ended: the test program then stays behind, using a whole
/// processor and gigabytes of memory until the computer restarts. So a test program that has used the reader ends
/// itself at the very end, without that last step.</para>
/// </summary>
internal static class PdfPages
{
    private static int _used;

    internal static async Task<global::Windows.Data.Pdf.PdfDocument> OpenAsync(string path)
    {
        if (Interlocked.Exchange(ref _used, 1) == 0)
            AppDomain.CurrentDomain.ProcessExit += (_, _) => TerminateProcess(GetCurrentProcess(), (uint)Environment.ExitCode);
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        return await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
    }

    /// <summary>A page (0 = the first) as a PNG.</summary>
    internal static async Task<byte[]> PngAsync(global::Windows.Data.Pdf.PdfDocument pdf, uint page = 0)
    {
        using var shown = pdf.GetPage(page);
        using var output = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        await shown.RenderToStreamAsync(output);
        output.Seek(0);
        using var png = WindowsRuntimeStreamExtensions.AsStreamForRead(output);
        var bytes = new MemoryStream();
        await png.CopyToAsync(bytes);
        return bytes.ToArray();
    }

    /// <summary>A page's pixels: blue, green, red and alpha for each, row by row.</summary>
    internal static async Task<byte[]> PixelsAsync(global::Windows.Data.Pdf.PdfDocument pdf, uint page = 0)
    {
        using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        await stream.WriteAsync((await PngAsync(pdf, page)).AsBuffer());
        stream.Seek(0);
        var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var pixels = new byte[4 * bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        return pixels;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
}
