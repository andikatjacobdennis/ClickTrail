using System.Diagnostics;

namespace ClickTrail.Core.Video;

/// <summary>
/// While one of these is held, the work of this program comes after that of other programs, so the computer stays usable
/// while a video is made; on a computer with nothing else to do it is as fast as ever. What was before comes back when
/// the last one is let go.
/// </summary>
public sealed class LowPriority : IDisposable
{
    private static readonly object Gate = new();
    private static int _held;
    private static ProcessPriorityClass? _before;
    private bool _over;

    public LowPriority()
    {
        lock (Gate)
        {
            if (_held++ > 0) return;
            _before = Change(ProcessPriorityClass.BelowNormal);
        }
    }

    /// <summary>Gives the program this priority, and tells the one it had; null when that is not allowed, or when it is low already.</summary>
    private static ProcessPriorityClass? Change(ProcessPriorityClass to)
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var was = me.PriorityClass;
            if (was == to || was == ProcessPriorityClass.Idle) return null;
            me.PriorityClass = to;
            return was;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_over) return;
            _over = true;
            if (--_held > 0 || _before is not { } before) return;
            _before = null;
            Change(before);
        }
    }
}
