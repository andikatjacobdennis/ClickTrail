namespace ClickTrail.Core.Storage;

/// <summary>
/// Retries file operations that fail for short-lived reasons — another process (antivirus, search indexer, backup or
/// cloud-sync client) briefly holding the file — with a short exponential back-off. Permanent problems (disk full,
/// path not found, invalid names) are not retried, so callers still see them at once.
/// </summary>
public static class ResilientIO
{
    public const int DefaultAttempts = 6;

    /// <summary>For a file that took long to make (a finished video): tried for about four seconds, as looking through a large file takes a scanner longer.</summary>
    public const int PatientAttempts = 12;

    /// <summary>Delay before retry number <paramref name="attempt"/> (1-based): 15, 30, 60, 120, 240 ms ... capped at 500 ms.</summary>
    public static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(Math.Min(500, 15 * (1 << Math.Min(attempt - 1, 6))));

    public static bool IsTransient(Exception ex) => ex switch
    {
        // ERROR_SHARING_VIOLATION (32), ERROR_LOCK_VIOLATION (33), ERROR_DIR_NOT_EMPTY (145: a deleted file in it is still open somewhere), ERROR_USER_MAPPED_FILE (1224)
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 or 145 or 1224 => true,
        // Often a file that is being deleted or scanned at this moment; a retry decides.
        UnauthorizedAccessException => true,
        _ => false,
    };

    public static bool IsDiskFull(Exception ex) => ex is IOException io && (io.HResult & 0xFFFF) is 0x70 or 0x27;

    public static void Run(Action action, int attempts = DefaultAttempts, Action<TimeSpan>? sleep = null)
        => Run<object?>(() => { action(); return null; }, attempts, sleep);

    public static T Run<T>(Func<T> action, int attempts = DefaultAttempts, Action<TimeSpan>? sleep = null)
    {
        sleep ??= Thread.Sleep;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (attempt < attempts && IsTransient(ex))
            {
                sleep(Backoff(attempt));
            }
        }
    }

    /// <summary>Writes a file atomically: a temporary file in the same folder, flushed to disk, then renamed over the target.</summary>
    public static void WriteAtomic(string path, Action<Stream> write)
    {
        var temp = path + ".tmp";
        try
        {
            Run(() =>
            {
                using var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
                write(fs);
                fs.Flush(flushToDisk: true);
            });
            Run(() => File.Move(temp, path, overwrite: true));
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed next time */ }
        }
    }

    /// <summary>Writes a text (UTF-8) as <see cref="WriteAtomic"/> does: neither a full disk nor a power cut leaves half of it, or nothing, where a whole file was.</summary>
    public static void WriteText(string path, string text) => WriteAtomic(path, fs => fs.Write(new System.Text.UTF8Encoding(false).GetBytes(text)));

    /// <summary>
    /// Copies a file through a temporary file beside the target, so a copy that fails part way (a full disk, a
    /// removed drive) never leaves half a file under the target's name, and an older target stays whole.
    /// </summary>
    public static void CopyAtomic(string source, string target) =>
        WriteAtomic(target, fs => { using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20); from.CopyTo(fs, 1 << 20); });

    /// <summary>Deletes a file if it exists, retrying transient failures; returns false if it is still there.</summary>
    public static bool TryDelete(string path)
    {
        try
        {
            Run(() => { if (File.Exists(path)) File.Delete(path); });
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
