using StepsRecorder.Core.Model;

namespace StepsRecorder.Core.Recording;

/// <summary>
/// Implements "Number of recent screen captures to store": only the most recent N screenshots are kept.
/// Older steps keep their descriptions and metadata; their screenshot is marked <see cref="ScreenshotStatus.Expired"/>.
/// </summary>
public static class ScreenshotRetention
{
    /// <returns>The session-relative files that are no longer referenced and should be deleted.</returns>
    public static IReadOnlyList<string> Apply(IList<RecordedStep> steps, int keep)
    {
        if (keep < 1) keep = 1;
        var captured = steps.Where(s => s.HasScreenshot).ToList();
        int excess = captured.Count - keep;
        if (excess <= 0) return Array.Empty<string>();
        var released = new List<string>(excess);
        foreach (var step in captured.Take(excess))
        {
            released.Add(step.ScreenshotFile!);
            step.ScreenshotFile = null;
            step.ScreenshotStatus = ScreenshotStatus.Expired;
            step.ScreenshotNote = null;
        }
        return released;
    }
}
