using System.Diagnostics;
using System.Runtime.InteropServices;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// The computer's microphones, what it plays, and what one program plays, through the system's own sound functions: 48 000 samples
/// a second of 16 bits, whatever the device has, each piece with the moment it was heard. Looking for devices opens none; they
/// are opened when a source is started, and closed when it is stopped.
/// </summary>
public sealed class SoundDevices : ISoundDevices
{
    private const int Plays = 0, Hears = 1;
    private static string NoMicrophone => T("This computer has no microphone, or it is turned off in the system's sound settings.");
    private static string NothingPlays => T("This computer has nothing to play sound with, so there is no sound to record.");

    public IReadOnlyList<string> Microphones => Devices(Hears).Select(d => d.Name).Distinct().ToList();

    public ISoundSource Microphone(string? name)
    {
        // The chosen one while it is there, else the one the system uses.
        string? Now() => (name is null ? null : Devices(Hears).FirstOrDefault(d => d.Name == name).Id) ?? Usual(Hears);
        string? Named(string? id) => id is null ? null : Devices(Hears).FirstOrDefault(d => d.Id == id).Name;
        return new FollowedSound(Named(Now()) ?? name ?? "Microphone", VideoSources.SoundRate, 1, Now,
            id => new SystemSound(T("The microphone"), 1, 0, () => Client(id)), NoMicrophone);
    }

    public ISoundSource Computer() => new FollowedSound(T("All sound of the computer"), VideoSources.SoundRate, 2, () => Usual(Plays),
        id => new SystemSound(T("The computer's sound"), 2, SystemSound.Loopback, () => Client(id)), NothingPlays);

    public ISoundSource Program(string name) => new FollowedSound(name, VideoSources.SoundRate, 2,
        () => RunningPrograms.Find(name)?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        id => OfProcess(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>What a process and those it has started play.</summary>
    internal static SystemSound OfProcess(int process) => new(T("The program's sound"), 2, SystemSound.Loopback, () => ClientOf(process));

    // ------------------------------------------------------------------ devices

    private static IReadOnlyList<(string Id, string Name)> Devices(int flow)
    {
        var list = new List<(string, string)>();
        IMMDeviceEnumerator? all = null;
        try
        {
            all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (all.EnumAudioEndpoints(flow, 1, out var found) < 0 || found.GetCount(out uint count) < 0) return list;
            for (uint k = 0; k < count; k++)
                if (found.Item(k, out var device) >= 0 && device.GetId(out var id) >= 0) list.Add((id, NameOf(device) ?? T($"Device {(k + 1)}")));
        }
        catch (COMException) { }   // no sound service: there are none
        finally { if (all is not null) Marshal.ReleaseComObject(all); }
        return list;
    }

    private static string? Usual(int flow)
    {
        IMMDeviceEnumerator? all = null;
        try
        {
            all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            return all.GetDefaultAudioEndpoint(flow, 0, out var device) >= 0 && device.GetId(out var id) >= 0 ? id : null;
        }
        catch (COMException) { return null; }
        finally { if (all is not null) Marshal.ReleaseComObject(all); }
    }

    private static string? NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) < 0) return null;
        var key = new PropertyKey { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Number = 14 };
        if (store.GetValue(ref key, out var value) < 0) return null;
        try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer)?.Trim() : null; }
        finally { PropVariantClear(ref value); }
    }

    private static IAudioClient Client(string id)
    {
        var all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            var kind = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(all.GetDevice(id, out var device));
            Marshal.ThrowExceptionForHR(device.Activate(ref kind, 0x17, IntPtr.Zero, out var client));
            return (IAudioClient)client;
        }
        finally { Marshal.ReleaseComObject(all); }
    }

    /// <summary>What one process and those it has started play: a device that the system makes up for it.</summary>
    private static unsafe IAudioClient ClientOf(int process)
    {
        int* wanted = stackalloc int[3];
        (wanted[0], wanted[1], wanted[2]) = (1, process, 0);   // the sound of a process; which one; with those it started
        var parameters = new PropVariant { Type = 65, Size = 12, Pointer2 = (IntPtr)wanted };
        var kind = typeof(IAudioClient).GUID;
        var done = new Activated();
        int result;
        try { result = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref kind, ref parameters, done, out _); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { throw new IOException(SystemSound.NotHere, ex); }
        if (result < 0) throw new IOException(SystemSound.NotHere + " (0x" + result.ToString("X8") + ")");
        if (!done.Ready.WaitOne(5000)) throw new IOException(T("The system did not answer when it was asked for the program's sound."));
        if (done.Result < 0 || done.Client is null) throw new IOException(SystemSound.NotHere + " (0x" + done.Result.ToString("X8") + ")");
        return done.Client;
    }

    private sealed class Activated : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public ManualResetEvent Ready { get; } = new(false);
        public int Result { get; private set; }
        public IAudioClient? Client { get; private set; }
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try { operation.GetActivateResult(out int result, out var made); (Result, Client) = (result, made as IAudioClient); }
            catch (COMException ex) { Result = ex.HResult; }
            Ready.Set();
        }
    }

    // ------------------------------------------------------------------ the system's functions

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint number, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid kind, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint number, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler { void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation { void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object made); }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PropertyKey { public Guid Set; public int Number; }

    /// <summary>A value of any kind: here words (their address at 8) or a block of memory (its size at 8, its address after that).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        private readonly ushort _a, _b, _c;
        private IntPtr _first;
        public IntPtr Pointer2;
        public readonly IntPtr Pointer => _first;
        public int Size { readonly get => (int)_first; set => _first = value; }
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, ref Guid kind, ref PropVariant parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int share, uint flags, long buffer, long period, ref SoundFormat format, IntPtr session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int share, ref SoundFormat format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long usual, out long shortest);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong place, out ulong moment);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct SoundFormat
{
    public short Kind, Channels;
    public int Rate, BytesASecond;
    public short Block, Bits, More;
    public static SoundFormat Pcm(int rate, int channels) => new() { Kind = 1, Channels = (short)channels, Rate = rate, BytesASecond = rate * channels * 2, Block = (short)(channels * 2), Bits = 16 };
}

/// <summary>One sound of the system while it is listened to, on a thread of its own.</summary>
internal sealed class SystemSound(string what, int channels, uint flags, Func<IAudioClient> open) : ISoundSource
{
    /// <summary>What a device plays, instead of what it hears.</summary>
    public const uint Loopback = 0x20000;
    private const uint Tells = 0x40000, Converts = 0x80000000, Well = 0x08000000;
    public static string NotHere => T("This version of the system cannot record the sound of one program. It needs version 2004 of Windows 10, or Windows 11. You can record everything the computer plays instead.");

    private Thread? _thread;
    private volatile bool _over;

    public int Rate => VideoSources.SoundRate;
    public int Channels => channels;
    public string Name => what;

    public void Start(Action<SoundBlock> heard, Action<Exception> failed)
    {
        var opened = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _over = false;
        _thread = new Thread(() => Work(heard, failed, opened)) { IsBackground = true, Name = "ClickTrail sound", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        if (opened.Task.GetAwaiter().GetResult() is not { } problem) return;
        _thread.Join();
        _thread = null;
        throw problem as IOException ?? new IOException(problem.Message, problem);
    }

    public void Stop()
    {
        _over = true;
        _thread?.Join(3000);
        _thread = null;
    }

    public void Dispose() => Stop();

    private void Work(Action<SoundBlock> heard, Action<Exception> failed, TaskCompletionSource<Exception?> opened)
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        using var ready = new AutoResetEvent(false);
        try
        {
            client = open();
            var format = SoundFormat.Pcm(Rate, channels);
            // Room for a fifth of a second, should this thread have to wait. The system changes the device's own form into ours.
            Check(client.Initialize(0, flags | Tells | Converts | Well, 2_000_000, 0, ref format, IntPtr.Zero));
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            var kind = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref kind, out var service));
            capture = (IAudioCaptureClient)service;
            Check(client.Start());
        }
        catch (Exception ex) when (ex is COMException or IOException or InvalidCastException or UnauthorizedAccessException or ArgumentException or NotImplementedException)
        {
            Release(client, capture);
            opened.SetResult(ex is IOException ? ex : new IOException(Told(ex.HResult), ex));
            return;
        }
        opened.SetResult(null);
        try
        {
            var samples = new short[Rate / 10 * channels];
            long last = TrackClock.Now, half = Stopwatch.Frequency / 2;
            while (!_over)
            {
                ready.WaitOne(50);
                if (Take(capture, heard, ref samples)) last = TrackClock.Now;
                else if (TrackClock.Now - last > half) heard(new(samples, 0, last = TrackClock.Now));   // it plays nothing
            }
            client.Stop();
            Take(capture, heard, ref samples);
        }
        catch (Exception ex) when (ex is COMException or IOException) { failed(ex is IOException ? ex : new IOException(Told(ex.HResult), ex)); }
        finally { Release(client, capture); }
    }

    /// <summary>All that has been heard since the last time.</summary>
    private bool Take(IAudioCaptureClient capture, Action<SoundBlock> heard, ref short[] samples)
    {
        const uint Gap = 1, Silent = 2, NoMoment = 4;
        bool any = false;
        while (true)
        {
            Check(capture.GetNextPacketSize(out uint waiting));
            if (waiting == 0) return any;
            int got = capture.GetBuffer(out var data, out uint frames, out uint state, out _, out ulong moment);
            Check(got);
            if (frames == 0) { capture.ReleaseBuffer(0); return any; }
            int count = (int)frames * channels;
            if (samples.Length < count) samples = new short[count];
            if ((state & Silent) != 0 || data == IntPtr.Zero) Array.Clear(samples, 0, count);
            else Marshal.Copy(data, samples, 0, count);
            Check(capture.ReleaseBuffer(frames));
            // The moment is in ten-millionths of a second. A device that does not know it: just now, less what it holds.
            long at = (state & NoMoment) != 0 || moment == 0 ? TrackClock.Now - (long)(frames * (double)Stopwatch.Frequency / Rate)
                : Stopwatch.Frequency == 10_000_000 ? (long)moment : (long)(moment * (Stopwatch.Frequency / 1e7));
            heard(new(samples, count, at, (state & Gap) != 0));
            any = true;
        }
    }

    private static void Release(IAudioClient? client, IAudioCaptureClient? capture)
    {
        if (capture is not null) Marshal.ReleaseComObject(capture);
        if (client is not null) Marshal.ReleaseComObject(client);
    }

    private static void Check(int result) { if (result < 0) throw new COMException(null, result); }

    /// <summary>What a result of the system means to the user.</summary>
    internal string Told(int result) => unchecked((uint)result) switch
    {
        0x80070005 => T("The system does not let programs on the desktop use the microphone. Turn it on in the system's settings, under Privacy, Microphone."),
        0x88890004 => T($"{what} was unplugged or turned off."),
        0x8889000A or 0x88890017 => T($"{what} is used by another program that lets no other use it."),
        0x88890008 => T($"{what} has a form that cannot be recorded."),
        0x88890010 => T("The system's sound service does not run."),
        0x80070490 => T($"{what} is not there any more."),
        _ => T($"{what} could not be opened (0x{unchecked((uint)result):X8})."),
    };
}
