using System.IO;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Services;

/// <summary>Reads a guide from its file: a ClickTrail project, or a recording of the old step recorder.</summary>
public static class GuideFiles
{
    /// <summary>Puts the guide into <paramref name="store"/> as a recording of its own.</summary>
    public static RecordingSession Open(string path, IRecordingStore store) => OldRecorderImport.CanRead(path) ? OpenOld(path, store) : ProjectFile.Import(path, store);

    /// <summary>What changes the screenshots of guides in <paramref name="store"/> (blacking places out needs no more than reading and writing pictures).</summary>
    public static ISessionEditor Editor(IRecordingStore store) => new SessionEditor(store, new WicPngEncoder(), new WicPngEncoder());

    /// <summary>
    /// A recording from the old step recorder becomes a new, unsaved ClickTrail recording: steps, times and texts as
    /// they were, JPEG screenshots stored as PNG.
    /// </summary>
    private static RecordingSession OpenOld(string path, IRecordingStore store)
    {
        var imported = OldRecorderImport.Read(path);
        var session = imported.Session;
        store.Create(session);
        try
        {
            var png = new WicPngEncoder();
            var editor = new SessionEditor(store, png, png);
            foreach (var (number, jpeg) in imported.Images)
            {
                var step = session.Steps.First(s => s.Number == number);
                CapturedFrame frame;
                try
                {
                    var decoder = BitmapDecoder.Create(new MemoryStream(jpeg), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    frame = ImageImport.FromBitmap(decoder.Frames[0]);
                }
                catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidDataException or ArgumentException
                                               or System.Runtime.InteropServices.COMException)
                {
                    step.ScreenshotStatus = ScreenshotStatus.Failed;
                    step.ScreenshotNote = "the screenshot in the imported file could not be read";
                    continue;
                }
                using (frame)
                {
                    var bounds = step.ScreenshotBounds;
                    editor.PutScreenshot(session, number, frame); // saved once, below, not once per picture
                    session.Steps.First(s => s.Number == number).ScreenshotBounds = bounds; // keep the click position usable
                }
            }
            session.FailedCaptures = session.Steps.Count(s => s.ScreenshotStatus is ScreenshotStatus.Failed);
            session.IsSaved = false;
            store.Save(session);
            return session;
        }
        catch
        {
            try { store.Delete(session.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
