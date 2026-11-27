using System.Diagnostics;
using System.Runtime.InteropServices;
using ClickTrail.Core.Recording;

namespace ClickTrail.Windows;

/// <summary>
/// Physical memory (GlobalMemoryStatusEx) and free space on the drive that holds the working data, sampled at most
/// every <see cref="SampleInterval"/> so asking per recorded action costs a few nanoseconds. Never throws: when a
/// value cannot be read it reports plenty, so a broken measurement never stops screenshots.
/// </summary>
public sealed class SystemResourceMonitor : IResourceMonitor
{
    public static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);

    private readonly string _dataPath;
    private readonly object _gate = new();
    private ResourceState _last = ResourceState.Plenty;
    private long _lastSample = long.MinValue;

    public SystemResourceMonitor(string dataPath) => _dataPath = dataPath;

    public ResourceState Current
    {
        get
        {
            long now = Stopwatch.GetTimestamp();
            lock (_gate)
            {
                if (_lastSample != long.MinValue && Stopwatch.GetElapsedTime(_lastSample, now) < SampleInterval) return _last;
                _lastSample = now;
                _last = Sample();
                return _last;
            }
        }
    }

    private ResourceState Sample()
    {
        long availMem = long.MaxValue;
        int load = 0;
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            availMem = (long)Math.Min(status.ullAvailPhys, long.MaxValue);
            load = (int)status.dwMemoryLoad;
        }

        long freeDisk = long.MaxValue;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(_dataPath));
            if (!string.IsNullOrEmpty(root)) freeDisk = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new ResourceState(availMem, load, freeDisk);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
