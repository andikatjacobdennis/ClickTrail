using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClickTrail.Core.Storage;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Keeps one ClickTrail per user session. A second launch hands its arguments (a project to open, /start, /stop...)
/// to the running copy through a named pipe that only the same user can open, and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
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

    /// <summary>This copy holds the claim: it is the one that runs, and later launches hand over to it.</summary>
    public bool IsFirst { get; private set; }

    internal string PipeName => _pipeName;

    /// <summary>After a listening error, how long to wait before listening again (so an error that repeats does not spin).</summary>
    internal TimeSpan RetryAfter { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Names unique to this user and session, so different users on one computer never meet.</summary>
    public static SingleInstance Claim() => Claim(null);

    /// <param name="name">A name of its own instead of the user's, so tests never meet a running copy.</param>
    internal static SingleInstance Claim(string? name)
    {
        // A portable copy has recordings of its own, so it may run beside the installed one.
        var id = name ?? Environment.UserDomainName + "\\" + Environment.UserName + "|" + System.Diagnostics.Process.GetCurrentProcess().SessionId
            + (AppPaths.IsPortable ? "|" + AppPaths.Root.ToUpperInvariant() : "");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
        var mutex = new Mutex(initiallyOwned: true, @"Local\ClickTrail-" + hash, out bool created);
        return new SingleInstance(mutex, "ClickTrail-" + hash, created);
    }

    /// <summary>Sends arguments to the running copy. False when it did not answer in time.</summary>
    public bool Forward(string[] args, int timeoutMs = 3000)
    {
        try
        {
            AllowSetForegroundWindow(-1); // let the running copy come to the front
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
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

    /// <summary>
    /// The running copy did not answer: waits up to <paramref name="wait"/> for it to close (it may be on its way
    /// out) and claims its place. False when it is still running: it is busy, and a second copy must not start
    /// recording into the same folders beside it.
    /// </summary>
    public bool TakeOver(TimeSpan wait)
    {
        if (IsFirst) return true;
        try
        {
            IsFirst = _mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            IsFirst = true;   // it ended without letting go (a crash): the claim is ours now
        }
        return IsFirst;
    }

    /// <summary>Listens for arguments from later launches; each message is handed to <paramref name="received"/>.</summary>
    public void Listen(Action<string[]> received, Action<string, Exception>? error = null)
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
                    error?.Invoke("Single-instance message", ex);
                    // A pipe that cannot be made now (its name taken, say) will not be made a moment later either:
                    // wait before trying again rather than trying thousands of times a second.
                    try { await Task.Delay(RetryAfter, _stop.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
        });
    }

    [DllImport("user32.dll")]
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
        _stop.Dispose();
    }
}
