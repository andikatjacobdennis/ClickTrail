using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClickTrail.App;

/// <summary>
/// Keeps one ClickTrail per user session. A second launch hands its arguments (a project to open, /start, /stop...)
/// to the running copy through a named pipe that only the same user can open, and exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private Task? _server;

    private SingleInstance(Mutex mutex, string pipeName, bool isFirst)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        IsFirst = isFirst;
    }

    public bool IsFirst { get; }

    /// <summary>Names unique to this user and session, so different users on one computer never meet.</summary>
    public static SingleInstance Claim()
    {
        var id = Environment.UserDomainName + "\\" + Environment.UserName + "|" + System.Diagnostics.Process.GetCurrentProcess().SessionId;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
        var mutex = new Mutex(initiallyOwned: true, @"Local\ClickTrail-" + hash, out bool created);
        return new SingleInstance(mutex, "ClickTrail-" + hash, created);
    }

    /// <summary>Sends arguments to the running copy. False when it did not answer in time.</summary>
    public bool Forward(string[] args)
    {
        try
        {
            AllowSetForegroundWindow(-1); // let the running copy come to the front
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(3000);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(args);
            client.Write(bytes);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Listens for arguments from later launches; each message is handed to <paramref name="received"/>.</summary>
    public void Listen(Action<string[]> received)
    {
        _server = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                    using var buffer = new MemoryStream();
                    var chunk = new byte[4096];
                    int read;
                    while ((read = await server.ReadAsync(chunk, _stop.Token).ConfigureAwait(false)) > 0)
                    {
                        buffer.Write(chunk, 0, read);
                        if (buffer.Length > 64 * 1024) break; // arguments are short; ignore anything larger
                    }
                    if (buffer.Length is > 0 and <= 64 * 1024)
                    {
                        var args = JsonSerializer.Deserialize<string[]>(buffer.ToArray());
                        if (args is not null) received(args);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    AppLog.Error("Single-instance message", ex);
                }
            }
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    public void Dispose()
    {
        _stop.Cancel();
        try { _server?.Wait(1000); } catch (AggregateException) { }
        if (IsFirst)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
    }
}
